using System;
using Rouge.Core.Data;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rouge.Hub.UI
{
    /// <summary>
    /// ▸ 模块：HubConfirmDialogUI（据点二次确认弹窗）。
    ///   为什么需要：购物（随身槽满 → 是否放入主背包）、解雇佣兵、放弃除名属于不可逆或高代价操作，
    ///   本组件提供统一的中文确认文案与两个按钮，并在 Esc 时按「取消」处理（先关弹窗，不影响页签）。
    ///   Z 序：<see cref="Show"/> 时把自己 SetAsLastSibling，保证压在所有页面上方；
    ///         隐藏时整棵 overlay 直接 SetActive(false)，绝不留下透明挡板（历史事故）。
    ///   双通道：构建器可绑定全部引用；缺失时 <see cref="EnsureBuiltLayout"/> 代码构建。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HubConfirmDialogUI : MonoBehaviour
    {
        [Header("绑定（构建器绑定；留空时自动构建）")]
        [SerializeField] private GameObject overlayRoot;
        [SerializeField] private Image backdrop;
        [SerializeField] private RectTransform dialogRoot;
        [SerializeField] private Image dialogBackground;
        [SerializeField] private TextMeshProUGUI titleText;
        [SerializeField] private TextMeshProUGUI bodyText;
        [SerializeField] private Button confirmButton;
        [SerializeField] private TextMeshProUGUI confirmLabel;
        [SerializeField] private Button cancelButton;
        [SerializeField] private TextMeshProUGUI cancelLabel;

        [Tooltip("中文 TMP 字体；留空时自动解析（优先 cat SDF）。")]
        [SerializeField] private TMP_FontAsset fontAsset;

        [Header("配色")]
        [SerializeField] private Color backdropColor = new Color(0f, 0f, 0f, 0.72f);
        [SerializeField] private Color dialogColor = new Color(0.137f, 0.118f, 0.1f, 1f);
        [SerializeField] private Color accentColor = new Color(0.97f, 0.82f, 0.45f, 1f);

        [Header("行为")]
        [Tooltip("缺少引用时，是否在运行时用代码补建。")]
        [SerializeField] private bool autoBuildIfMissing = true;

        private Action onConfirm;
        private Action onCancel;

        /// <summary>弹窗是否打开（探针 / Esc 仲裁用）。</summary>
        public bool IsOpen { get; private set; }

        /// <summary>当前标题（探针断言用）。</summary>
        public string CurrentTitle { get; private set; }

        /// <summary>当前正文（探针断言用）。</summary>
        public string CurrentBody { get; private set; }

        /// <summary>确认按钮（探针用）。</summary>
        public Button ConfirmButton { get { return confirmButton; } }

        /// <summary>取消按钮（探针用）。</summary>
        public Button CancelButton { get { return cancelButton; } }

        private void Awake()
        {
            EnsureBuiltLayout();
            BindButtons();
            Hide();
        }

        /// <summary>缺少引用时补建弹窗结构。</summary>
        public void EnsureBuiltLayout()
        {
            if (overlayRoot == null)
            {
                overlayRoot = gameObject;
            }

            if (backdrop == null)
            {
                backdrop = gameObject.GetComponent<Image>();
                if (backdrop == null)
                {
                    backdrop = gameObject.AddComponent<Image>();
                }

                backdrop.color = backdropColor;
                backdrop.raycastTarget = true;

                var backdropButton = gameObject.GetComponent<Button>();
                if (backdropButton == null)
                {
                    backdropButton = gameObject.AddComponent<Button>();
                }

                backdropButton.transition = Selectable.Transition.None;
                backdropButton.onClick.AddListener(Cancel);
            }

            if (dialogRoot != null && bodyText != null && confirmButton != null && cancelButton != null)
            {
                return;
            }

            if (!autoBuildIfMissing)
            {
                return;
            }

            if (dialogRoot == null)
            {
                dialogRoot = HubUIFactory.CreateAnchored(
                    "ConfirmDialog",
                    transform,
                    new Vector2(0.5f, 0.5f),
                    new Vector2(0.5f, 0.5f),
                    Vector2.zero,
                    new Vector2(780f, 420f));
            }

            if (dialogBackground == null)
            {
                dialogBackground = dialogRoot.gameObject.GetComponent<Image>();
                if (dialogBackground == null)
                {
                    dialogBackground = dialogRoot.gameObject.AddComponent<Image>();
                }
            }

            dialogBackground.color = dialogColor;
            dialogBackground.raycastTarget = true;

            if (titleText == null)
            {
                titleText = HubUIFactory.CreateText(
                    "Title",
                    dialogRoot,
                    ConfigUITexts.Common.ConfirmRequired,
                    HubPalette.PageTitleSize,
                    TextAlignmentOptions.Left,
                    accentColor,
                    fontAsset);
            }

            RectTransform titleRect = titleText.rectTransform;
            titleRect.anchorMin = new Vector2(0f, 1f);
            titleRect.anchorMax = new Vector2(1f, 1f);
            titleRect.pivot = new Vector2(0.5f, 1f);
            titleRect.offsetMin = new Vector2(32f, -76f);
            titleRect.offsetMax = new Vector2(-32f, -28f);

            if (bodyText == null)
            {
                bodyText = HubUIFactory.CreateText(
                    "Body",
                    dialogRoot,
                    string.Empty,
                    HubPalette.BodySize,
                    TextAlignmentOptions.TopLeft,
                    HubPalette.Text,
                    fontAsset);
            }

            bodyText.enableWordWrapping = true;
            RectTransform bodyRect = bodyText.rectTransform;
            bodyRect.anchorMin = new Vector2(0f, 0f);
            bodyRect.anchorMax = new Vector2(1f, 1f);
            bodyRect.offsetMin = new Vector2(32f, 96f);
            bodyRect.offsetMax = new Vector2(-32f, -88f);

            if (cancelButton == null)
            {
                cancelButton = HubUIFactory.CreateButton(
                    "CancelButton",
                    dialogRoot,
                    ConfigUITexts.Common.Cancel,
                    HubPalette.ButtonNormal,
                    fontAsset,
                    out cancelLabel);
            }

            RectTransform cancelRect = (RectTransform)cancelButton.transform;
            cancelRect.anchorMin = new Vector2(0f, 0f);
            cancelRect.anchorMax = new Vector2(0f, 0f);
            cancelRect.pivot = new Vector2(0f, 0f);
            cancelRect.anchoredPosition = new Vector2(32f, 28f);
            cancelRect.sizeDelta = new Vector2(220f, 54f);

            if (confirmButton == null)
            {
                confirmButton = HubUIFactory.CreateButton(
                    "ConfirmButton",
                    dialogRoot,
                    ConfigUITexts.Common.Confirm,
                    HubPalette.ButtonAccent,
                    fontAsset,
                    out confirmLabel);
            }

            RectTransform confirmRect = (RectTransform)confirmButton.transform;
            confirmRect.anchorMin = new Vector2(1f, 0f);
            confirmRect.anchorMax = new Vector2(1f, 0f);
            confirmRect.pivot = new Vector2(1f, 0f);
            confirmRect.anchoredPosition = new Vector2(-32f, 28f);
            confirmRect.sizeDelta = new Vector2(220f, 54f);

            if (confirmLabel != null)
            {
                confirmLabel.color = new Color(0.12f, 0.09f, 0.05f, 1f);
            }
        }

        /// <summary>弹出确认框；onConfirm 在弹窗关闭后回调。</summary>
        public void Show(
            string title,
            string body,
            string confirmLabelText,
            string cancelLabelText,
            Action confirm,
            Action cancel = null)
        {
            EnsureBuiltLayout();
            BindButtons();

            if (overlayRoot == null)
            {
                overlayRoot = gameObject;
            }

            onConfirm = confirm;
            onCancel = cancel;
            CurrentTitle = title;
            CurrentBody = body;
            IsOpen = true;

            if (titleText != null)
            {
                titleText.text = string.IsNullOrEmpty(title) ? ConfigUITexts.Common.ConfirmRequired : title;
            }

            if (bodyText != null)
            {
                bodyText.text = body ?? string.Empty;
            }

            if (confirmLabel != null && !string.IsNullOrEmpty(confirmLabelText))
            {
                confirmLabel.text = confirmLabelText;
            }
            else if (confirmLabel != null && string.IsNullOrEmpty(confirmLabel.text))
            {
                confirmLabel.text = ConfigUITexts.Common.Confirm;
            }

            if (cancelLabel != null && !string.IsNullOrEmpty(cancelLabelText))
            {
                cancelLabel.text = cancelLabelText;
            }
            else if (cancelLabel != null && string.IsNullOrEmpty(cancelLabel.text))
            {
                cancelLabel.text = ConfigUITexts.Common.Cancel;
            }

            overlayRoot.SetActive(true);
            overlayRoot.transform.SetAsLastSibling();
        }

        /// <summary>确认（供按钮与自动化探针调用）。</summary>
        public void Confirm()
        {
            Action callback = onConfirm;
            onConfirm = null;
            onCancel = null;
            IsOpen = false;
            Hide();

            if (callback != null)
            {
                callback();
            }
        }

        /// <summary>取消（背景点击 / Esc / 取消按钮都走这里）。</summary>
        public void Cancel()
        {
            Action callback = onCancel;
            onConfirm = null;
            onCancel = null;
            IsOpen = false;
            Hide();

            if (callback != null)
            {
                callback();
            }
        }

        /// <summary>直接隐藏（不触发任何回调）。</summary>
        public void Hide()
        {
            onConfirm = null;
            onCancel = null;
            IsOpen = false;

            if (overlayRoot == null)
            {
                overlayRoot = gameObject;
            }

            overlayRoot.SetActive(false);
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

        private void Update()
        {
            if (!IsOpen)
            {
                return;
            }

            bool escapePressed = false;
#if ENABLE_INPUT_SYSTEM
            if (UnityEngine.InputSystem.Keyboard.current != null)
            {
                escapePressed = UnityEngine.InputSystem.Keyboard.current.escapeKey.wasPressedThisFrame;
            }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            escapePressed = escapePressed || Input.GetKeyDown(KeyCode.Escape);
#endif
            if (escapePressed)
            {
                Cancel();
            }
        }
    }
}
