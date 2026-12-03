using System;
using Rouge.Core.Data;
using Rouge.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rouge.Battle.UI
{
    /// <summary>
    /// ▸ 模块：ConfirmDialogUI（战斗内通用二次确认弹窗）
    ///   是什么：暂停菜单「放弃撤离」等高风险操作的两段式确认层，标题/正文/按钮文案
    ///           都在 <see cref="Show"/> 时注入，不绑定任何具体业务流程。
    ///   为什么：直接按钮即结算会让误触代价过高；确认层叠在暂停菜单之上，
    ///           取消后回到暂停菜单而不是直接回到游戏。
    ///   路由：继承 <see cref="UIPanel"/>，默认分组 <see cref="UIPanelGroup.None"/>，
    ///         打开时不会关掉底下的暂停菜单（否则取消后就解冻了）。
    ///   Esc ：由 UIPanel 基类统一处理（仅栈顶响应），<see cref="HandleBack"/> 走取消回调。
    ///         暂停菜单在协调器模式下同样不处理本地 Esc（见 PausePanelUI.Update），所以这里不会同帧双触发。
    ///
    /// ▸ Phase24SceneBuilder 接入约定：
    ///   · 字段全部为可序列化引用，构建器可直接在预制体里绑定；
    ///   · 也可只挂组件，调用 <see cref="BuildRuntimeUI"/> 用代码生成一套最小界面；
    ///   · 面板物体需要位于 Canvas 之下（UIPanel 会兜底补 CanvasGroup）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ConfirmDialogUI : UIPanel
    {
        [Header("面板结构（构建器绑定；留空时自动查找 / 兜底构建）")]
        [Tooltip("弹窗内容根节点（Plate）。仅用于构建期定位；显隐由 UIPanel 控制整个面板物体。")]
        [SerializeField] private GameObject panelRoot;

        [Tooltip("全屏半透明遮罩；负责拦截背后点击，避免点到暂停菜单按钮。")]
        [SerializeField] private Image backdrop;

        [Tooltip("标题文本。")]
        [SerializeField] private TextMeshProUGUI titleText;

        [Tooltip("正文文本（支持多行）。")]
        [SerializeField] private TextMeshProUGUI bodyText;

        [Tooltip("确认按钮。")]
        [SerializeField] private Button confirmButton;

        [Tooltip("取消按钮。")]
        [SerializeField] private Button cancelButton;

        [Tooltip("确认按钮文案（可留空，运行时按参数覆盖）。")]
        [SerializeField] private TextMeshProUGUI confirmLabelText;

        [Tooltip("取消按钮文案（可留空，运行时按参数覆盖）。")]
        [SerializeField] private TextMeshProUGUI cancelLabelText;

        [Header("默认文案")]
        [Tooltip("未传 title 时的兜底标题。")]
        [SerializeField] private string defaultTitle = ConfigUITexts.Common.Confirm;

        [Tooltip("未传 confirmLabel 时的兜底按钮文案。")]
        [SerializeField] private string defaultConfirmLabel = ConfigUITexts.Common.Confirm;

        [Tooltip("未传 cancelLabel 时的兜底按钮文案。")]
        [SerializeField] private string defaultCancelLabel = ConfigUITexts.Common.Cancel;

        [Header("行为")]
        [Tooltip("返回键（Esc）是否等同「取消」。")]
        [SerializeField] private bool cancelOnBack = true;

        [Tooltip("显示时遮罩是否拦截鼠标点击。")]
        [SerializeField] private bool blockRaycastsBehind = true;

        [Tooltip("缺少界面引用时，是否在运行时用代码构建一套最小弹窗（构建器接管后可关掉）。")]
        [SerializeField] private bool autoBuildIfMissing = true;

        private Action onConfirm;
        private Action onCancel;
        private bool hasPendingChoice;
        private string pendingTitle;
        private string pendingBody;
        private string pendingConfirmLabel;
        private string pendingCancelLabel;

        /// <summary>当前是否正在显示（等价于面板已打开）。</summary>
        public bool IsShowing { get { return IsOpen; } }

        /// <summary>是否还有未消费的确认/取消回调。</summary>
        public bool HasPendingChoice { get { return hasPendingChoice; } }

        /// <summary>内容根节点（供构建器/探针读取）。</summary>
        public GameObject PanelRoot { get { return panelRoot; } }

        protected override void OnInitialize()
        {
            base.OnInitialize();
            ResolveRefs();

            if (autoBuildIfMissing && NeedsBuild())
            {
                BuildRuntimeUI();
            }

            BindButtons();
        }

        protected override void OnWillShow()
        {
            base.OnWillShow();
            ResolveRefs();
            RefreshTexts();

            // 二次确认必须盖在暂停菜单 / 战斗内设置面板之上：
            // 同一画布内的 UGUI 按层级（hierarchy）从后往前绘制，弹窗若仍是先创建的旧节点就会被压在下层。
            BringToFront();

            if (backdrop != null)
            {
                backdrop.raycastTarget = blockRaycastsBehind;
            }
        }

        /// <summary>
        /// 把弹窗提到同级最后一个绘制（盖住暂停菜单 / 设置面板）。
        /// 构建器在打完所有面板后也会调用一次，保证静态场景里的层级顺序同样正确。
        /// </summary>
        public void BringToFront()
        {
            transform.SetAsLastSibling();
        }

        protected override void OnDidHide()
        {
            base.OnDidHide();

            // 被外部强制关闭（结算 / CloseAll）时静默丢弃回调，不再向上层补发取消，
            // 避免结算流程里又弹出一次“取消后回到暂停”的二次动作。
            ClearPending();
        }

        /// <summary>
        /// 打开确认弹窗并注册回调。重复调用会覆盖上一次未消费的回调（不会叠加）。
        /// </summary>
        /// <param name="title">标题；为空时用 <see cref="defaultTitle"/>。</param>
        /// <param name="body">正文，支持 \n 多行。</param>
        /// <param name="onConfirmCallback">点击确认后的回调。</param>
        /// <param name="onCancelCallback">点击取消 / 按 Esc 后的回调，可为 null。</param>
        /// <param name="confirmLabel">确认按钮文案，为空时用默认值。</param>
        /// <param name="cancelLabel">取消按钮文案，为空时用默认值。</param>
        public void Show(
            string title,
            string body,
            Action onConfirmCallback,
            Action onCancelCallback = null,
            string confirmLabel = null,
            string cancelLabel = null)
        {
            EnsureInitialized();

            onConfirm = onConfirmCallback;
            onCancel = onCancelCallback;
            hasPendingChoice = true;
            pendingTitle = title;
            pendingBody = body;
            pendingConfirmLabel = confirmLabel;
            pendingCancelLabel = cancelLabel;

            // 已经打开时再次 Show（例如连续点两次「放弃撤离」）不会触发 OnWillShow，
            // 这里显式刷一次文案与层级，避免第二次请求沿用上一次的标题/正文或被上层面板遮住。
            RefreshTexts();
            BringToFront();
            Open();
        }

        /// <summary>确认：先关闭面板再回调，保证回调里触发的结算/CloseAll 不会重入本弹窗。</summary>
        public void Confirm()
        {
            if (!hasPendingChoice)
            {
                Close();
                return;
            }

            Action callback = onConfirm;
            ClearPending();
            Close();

            if (callback != null)
            {
                callback();
            }
        }

        /// <summary>取消：先关闭面板再回调。</summary>
        public void Cancel()
        {
            if (!hasPendingChoice)
            {
                Close();
                return;
            }

            Action callback = onCancel;
            ClearPending();
            Close();

            if (callback != null)
            {
                callback();
            }
        }

        /// <summary>不触发任何回调地收起弹窗（被外部强制关闭时使用）。</summary>
        public void Hide()
        {
            ClearPending();
            Close();
        }

        protected override bool HandleBack()
        {
            if (cancelOnBack)
            {
                Cancel();
            }
            else
            {
                ClearPending();
                Close();
            }

            return true;
        }

        /// <summary>
        /// 构建器注入入口：一次性绑定所有控件。字段语义与序列化字段一一对应。
        /// </summary>
        public void ConfigureBindings(
            GameObject root,
            Image backdropImage,
            TextMeshProUGUI title,
            TextMeshProUGUI body,
            Button confirm,
            Button cancel,
            TextMeshProUGUI confirmLabel,
            TextMeshProUGUI cancelLabel)
        {
            panelRoot = root;
            backdrop = backdropImage;
            titleText = title;
            bodyText = body;
            confirmButton = confirm;
            cancelButton = cancel;
            confirmLabelText = confirmLabel;
            cancelLabelText = cancelLabel;

            EnsureInitialized();
            BindButtons();
            RefreshTexts();
        }

        /// <summary>
        /// 用代码构建一套最小可用的确认弹窗（全屏遮罩 + 居中 Plate + 标题/正文/两个按钮）。
        /// 构建器接管预制体后不要再调用；已有界面引用时本方法直接返回。
        /// </summary>
        [ContextMenu("构建最小确认弹窗")]
        public void BuildRuntimeUI()
        {
            if (!NeedsBuild())
            {
                return;
            }

            // 与 PausePanelUI 一致：仅在宿主不在 Canvas 下时补画布（排序高于暂停面板）。
            BattleSystemPanelBuilder.EnsureCanvas(gameObject, 60);

            if (GetComponent<CanvasGroup>() == null)
            {
                gameObject.AddComponent<CanvasGroup>();
            }

            RectTransform self = transform as RectTransform;
            if (self != null)
            {
                self.anchorMin = Vector2.zero;
                self.anchorMax = Vector2.one;
                self.offsetMin = Vector2.zero;
                self.offsetMax = Vector2.zero;
            }

            if (backdrop == null)
            {
                backdrop = BattleSystemPanelBuilder.CreateBackdrop(transform, 0.55f);
            }

            RectTransform plate = BattleSystemPanelBuilder.CreatePlate(
                transform,
                new Vector2(920f, 480f),
                new Color(0.06f, 0.07f, 0.09f, 0.98f));
            panelRoot = plate.gameObject;

            titleText = BattleSystemPanelBuilder.CreateText(
                "Title",
                plate,
                40f,
                TextAlignmentOptions.Center,
                new Vector2(0f, 176f),
                new Vector2(810f, 58f),
                Color.white);

            bodyText = BattleSystemPanelBuilder.CreateText(
                "Body",
                plate,
                24f,
                TextAlignmentOptions.TopLeft,
                new Vector2(0f, 16f),
                new Vector2(830f, 250f),
                new Color(0.88f, 0.9f, 0.94f, 1f));

            confirmButton = BattleSystemPanelBuilder.CreateButton(
                "Btn_Confirm",
                plate,
                new Vector2(150f, -176f),
                new Vector2(260f, 64f),
                defaultConfirmLabel,
                new Color(0.45f, 0.21f, 0.2f, 1f),
                out confirmLabelText);

            cancelButton = BattleSystemPanelBuilder.CreateButton(
                "Btn_Cancel",
                plate,
                new Vector2(-150f, -176f),
                new Vector2(260f, 64f),
                defaultCancelLabel,
                new Color(0.22f, 0.26f, 0.32f, 1f),
                out cancelLabelText);

            RefreshTexts();
            BindButtons();

            // 兜底构建后先收起，避免探针把组件挂到活动对象时弹窗一开场就盖住画面。
            if (!IsOpen)
            {
                CanvasGroup group = GetComponent<CanvasGroup>();
                if (group != null)
                {
                    group.alpha = 0f;
                    group.interactable = false;
                    group.blocksRaycasts = false;
                }

                gameObject.SetActive(false);
            }
        }

        private bool NeedsBuild()
        {
            return backdrop == null
                && titleText == null
                && bodyText == null
                && confirmButton == null
                && cancelButton == null;
        }

        private void ResolveRefs()
        {
            if (backdrop == null) backdrop = FindDescendant<Image>("Backdrop");
            if (titleText == null) titleText = FindDescendant<TextMeshProUGUI>("Title");
            if (bodyText == null) bodyText = FindDescendant<TextMeshProUGUI>("Body");
            if (confirmButton == null) confirmButton = FindDescendant<Button>("Btn_Confirm");
            if (cancelButton == null) cancelButton = FindDescendant<Button>("Btn_Cancel");

            if (confirmLabelText == null && confirmButton != null)
            {
                confirmLabelText = confirmButton.GetComponentInChildren<TextMeshProUGUI>(true);
            }

            if (cancelLabelText == null && cancelButton != null)
            {
                cancelLabelText = cancelButton.GetComponentInChildren<TextMeshProUGUI>(true);
            }
        }

        private T FindDescendant<T>(string objectName) where T : Component
        {
            T[] components = GetComponentsInChildren<T>(true);
            for (int i = 0; i < components.Length; i++)
            {
                if (components[i] != null && components[i].name == objectName)
                {
                    return components[i];
                }
            }

            return null;
        }

        private void BindButtons()
        {
            if (confirmButton != null)
            {
                confirmButton.onClick.RemoveListener(Confirm);
                confirmButton.onClick.AddListener(Confirm);
            }

            if (cancelButton != null)
            {
                cancelButton.onClick.RemoveListener(Cancel);
                cancelButton.onClick.AddListener(Cancel);
            }
        }

        private void RefreshTexts()
        {
            SetText(titleText, string.IsNullOrEmpty(pendingTitle) ? defaultTitle : pendingTitle);
            SetText(bodyText, pendingBody);
            SetText(
                confirmLabelText,
                string.IsNullOrEmpty(pendingConfirmLabel) ? defaultConfirmLabel : pendingConfirmLabel);
            SetText(
                cancelLabelText,
                string.IsNullOrEmpty(pendingCancelLabel) ? defaultCancelLabel : pendingCancelLabel);
        }

        private void ClearPending()
        {
            onConfirm = null;
            onCancel = null;
            hasPendingChoice = false;
            pendingTitle = null;
            pendingBody = null;
            pendingConfirmLabel = null;
            pendingCancelLabel = null;
        }

        private static void SetText(TextMeshProUGUI target, string value)
        {
            if (target != null)
            {
                target.text = value ?? string.Empty;
            }
        }
    }

    /// <summary>
    /// 战斗系统面板的代码化构建原语（暂停菜单 / 确认弹窗共用）。
    ///
    /// 仅供 Phase24SceneBuilder 或运行时兜底使用；预制体接管的正式界面不需要调用。
    /// 约定：所有文本使用 TextMeshProUGUI，父节点必须位于 Canvas 之下。
    /// </summary>
    public static class BattleSystemPanelBuilder
    {
        /// <summary>创建一个居中锚点的 RectTransform 子节点。</summary>
        public static RectTransform CreateRect(
            string name,
            Transform parent,
            Vector2 anchor,
            Vector2 anchoredPosition,
            Vector2 size)
        {
            var gameObject = new GameObject(name, typeof(RectTransform));
            var rect = (RectTransform)gameObject.transform;
            rect.SetParent(parent, false);
            rect.localScale = Vector3.one;
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = anchoredPosition;
            rect.sizeDelta = size;
            return rect;
        }

        /// <summary>
        /// 兜底画布：只有宿主不在任何 Canvas 之下时才补一个全屏 Overlay 画布，
        /// 让「运行时只挂组件」的探针/测试场景也能看到界面；正式预制体位于 Canvas 下时是空操作。
        /// </summary>
        public static Canvas EnsureCanvas(GameObject host, int sortingOrder)
        {
            if (host == null)
            {
                return null;
            }

            Canvas existing = host.GetComponentInParent<Canvas>(true);
            if (existing != null)
            {
                return existing;
            }

            Canvas canvas = host.GetComponent<Canvas>();
            if (canvas == null)
            {
                canvas = host.AddComponent<Canvas>();
            }

            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;

            CanvasScaler scaler = host.GetComponent<CanvasScaler>();
            if (scaler == null)
            {
                scaler = host.AddComponent<CanvasScaler>();
            }

            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            if (host.GetComponent<GraphicRaycaster>() == null)
            {
                host.AddComponent<GraphicRaycaster>();
            }

            return canvas;
        }

        /// <summary>全屏半透明遮罩（拦截点击）。</summary>
        public static Image CreateBackdrop(Transform parent, float alpha)
        {
            RectTransform rect = CreateRect("Backdrop", parent, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            var image = rect.gameObject.AddComponent<Image>();
            image.color = new Color(0.01f, 0.015f, 0.02f, Mathf.Clamp01(alpha));
            image.raycastTarget = true;
            return image;
        }

        /// <summary>居中窗口底板。</summary>
        public static RectTransform CreatePlate(Transform parent, Vector2 size, Color color)
        {
            RectTransform rect = CreateRect("Plate", parent, new Vector2(0.5f, 0.5f), Vector2.zero, size);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = true;
            return rect;
        }

        /// <summary>创建一段 TMP 文本（不拦截点击）。</summary>
        public static TextMeshProUGUI CreateText(
            string name,
            RectTransform parent,
            float fontSize,
            TextAlignmentOptions alignment,
            Vector2 anchoredPosition,
            Vector2 size,
            Color color)
        {
            RectTransform rect = CreateRect(name, parent, new Vector2(0.5f, 0.5f), anchoredPosition, size);
            var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            text.text = string.Empty;
            text.fontSize = fontSize;
            text.alignment = alignment;
            text.color = color;
            text.raycastTarget = false;
            text.enableWordWrapping = true;

            TMP_FontAsset font = TMP_Settings.defaultFontAsset;
            if (font != null)
            {
                text.font = font;
            }

            return text;
        }

        /// <summary>创建一个带 TMP 文案的按钮。</summary>
        public static Button CreateButton(
            string name,
            RectTransform parent,
            Vector2 anchoredPosition,
            Vector2 size,
            string label,
            Color backgroundColor,
            out TextMeshProUGUI labelText)
        {
            RectTransform rect = CreateRect(name, parent, new Vector2(0.5f, 0.5f), anchoredPosition, size);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = backgroundColor;

            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;

            labelText = CreateText(
                "Label",
                rect,
                24f,
                TextAlignmentOptions.Center,
                Vector2.zero,
                new Vector2(size.x - 24f, size.y - 8f),
                Color.white);
            labelText.text = label ?? string.Empty;

            return button;
        }
    }
}
