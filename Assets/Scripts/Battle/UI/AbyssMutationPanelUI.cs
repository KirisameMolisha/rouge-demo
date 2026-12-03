using System;
using System.Collections.Generic;
using Rouge.Battle.Run;
using Rouge.Core.Data;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rouge.Battle.UI
{
    /// <summary>
    /// ▸ 模块：AbyssMutationPanelUI（深渊突变三选一面板）
    ///   是什么：腐化 85% 时弹出的「回响 / 裂界 / 饥渴」三选一面板（用户 A3 / B2 拍板：开局已 ≥85% 也直接弹，
    ///           且不可拒绝——没有"拒绝 / 稍后"出口，必须选一条）。
    ///   怎么用：由 <see cref="CorruptionErosionDriver"/> 调 <see cref="Present"/> 展示，玩家点卡片后
    ///           本类广播 <see cref="OptionSelected"/> 并自行收起；探针可调 <see cref="SelectOption"/> 程序化选择。
    ///   约束：
    ///     1. 不新建根画布——构建器把本节点追加到主画布 <c>战斗UI画布（背包与搜刮）</c> 的 LayerOverlay 同级；
    ///     2. <see cref="IsShown"/> 期间全屏遮罩接收射线，封锁其它 UI 点击；
    ///     3. 引用留空时运行时自建（仅兜底，正式场景由构建器装配）；
    ///     4. M3 #46：展示期间默认冻结战斗时间，且必须走 <see cref="BattleTimeScaleLock"/>（全局引用计数），
    ///        禁止再自缓存 Time.timeScale——多模态叠开时自缓存会互相覆盖导致永久冻结。
    /// </summary>
    [AddComponentMenu("Rouge/UI/深渊突变面板")]
    [DisallowMultipleComponent]
    public sealed class AbyssMutationPanelUI : MonoBehaviour
    {
        private const int OptionCount = 3;

        [Header("引用（留空时运行时自建）")]
        [SerializeField]
        [Tooltip("显示组根节点（本组件的子节点，整体显隐）。")]
        private GameObject rootObject;

        [SerializeField]
        [Tooltip("全屏遮罩（显示期间接收射线，封锁其它 UI 点击）。")]
        private Image backdrop;

        [SerializeField]
        [Tooltip("标题文本。")]
        private TextMeshProUGUI titleText;

        [SerializeField]
        [Tooltip("提示文本。")]
        private TextMeshProUGUI hintText;

        [SerializeField]
        [Tooltip("三张卡片的选择按钮。")]
        private Button[] optionButtons = new Button[OptionCount];

        [SerializeField]
        [Tooltip("三张卡片的突变名称。")]
        private TextMeshProUGUI[] optionNameTexts = new TextMeshProUGUI[OptionCount];

        [SerializeField]
        [Tooltip("三张卡片的效果说明。")]
        private TextMeshProUGUI[] optionEffectTexts = new TextMeshProUGUI[OptionCount];

        [SerializeField]
        [Tooltip("三张卡片底部的「选择」标签。")]
        private TextMeshProUGUI[] optionSelectLabels = new TextMeshProUGUI[OptionCount];

        [Header("表现")]
        [SerializeField]
        [Tooltip("显示期间是否冻结战斗时间（默认开启；走 BattleTimeScaleLock 全局引用计数，可与赐福三选一等其它模态叠开）。")]
        private bool freezeTimeWhileShown = true;

        // 兼容字段：Phase23SceneBuilder.cs 仍会 SetSerialized(panel, "pauseTimeWhileShown", false)，
        // 而该构建器不在本任务写域内；若删除或改名，构建器每次刷新都会打一条 "MISSING FIELD" 日志。
        // 语义降级为「额外的强制冻结位」：任一为真即冻结（新开关默认真，因此实际恒冻结）。
        [SerializeField]
        [HideInInspector]
        [Tooltip("（已废弃）旧版冻结开关，仅保留序列化兼容；冻结逻辑请看 freezeTimeWhileShown。")]
        private bool pauseTimeWhileShown;

        [SerializeField]
        [Tooltip("遮罩透明度。")]
        private float backdropAlpha = 0.86f;

        private readonly List<AbyssMutationSO> _currentOptions = new List<AbyssMutationSO>(OptionCount);
        private bool _built;
        private bool _listenersBound;
        private bool _freezeHeld;

        /// <summary>玩家选定某个选项（下标 0 ~ 2）。</summary>
        public event Action<int> OptionSelected;

        /// <summary>面板是否正在展示。</summary>
        public bool IsShown { get; private set; }

        /// <summary>当前展示的三选一（只读）。</summary>
        public IReadOnlyList<AbyssMutationSO> CurrentOptions
        {
            get { return _currentOptions; }
        }

        /// <summary>遮罩（探针校验射线封锁用）。</summary>
        public Graphic Backdrop
        {
            get { return backdrop; }
        }

        /// <summary>展示三选一（重复调用只刷新文案，不重复弹）。</summary>
        public void Present(AbyssMutationSO[] options)
        {
            if (options == null || options.Length == 0)
            {
                Debug.LogWarning("[深渊突变面板] 选项为空，忽略展示请求。");
                return;
            }

            EnsureBuilt();
            BindListeners();

            _currentOptions.Clear();
            for (int i = 0; i < options.Length && _currentOptions.Count < OptionCount; i++)
            {
                _currentOptions.Add(options[i]);
            }

            if (options.Length > OptionCount)
            {
                Debug.LogWarning("[深渊突变面板] 选项多于 " + OptionCount + " 条，已截断展示。");
            }

            RefreshLabels();
            if (!IsShown)
            {
                Show();
            }
        }

        /// <summary>程序化选择（探针 / 手柄确认用）。</summary>
        public void SelectOption(int index)
        {
            if (!IsShown)
            {
                Debug.LogWarning("[深渊突变面板] 面板未展示，忽略选择请求。");
                return;
            }

            if (index < 0 || index >= _currentOptions.Count)
            {
                Debug.LogWarning("[深渊突变面板] 选项下标越界：" + index + "（可选 0 ~ " + (_currentOptions.Count - 1) + "）。");
                return;
            }

            Action<int> handler = OptionSelected;
            Hide();
            if (handler != null)
            {
                handler(index);
            }
        }

        /// <summary>收起面板（不触发选择，供换局 / 结算打断用）。</summary>
        public void Hide()
        {
            if (rootObject != null)
            {
                rootObject.SetActive(false);
            }

            IsShown = false;
            ReleaseTimeFreeze();
        }

        /// <summary>装配引用（构建器用；幂等）。</summary>
        public void Configure(
            GameObject displayRoot,
            Image backdropImage,
            TextMeshProUGUI title,
            TextMeshProUGUI hint,
            Button[] buttons,
            TextMeshProUGUI[] nameTexts,
            TextMeshProUGUI[] effectTexts,
            TextMeshProUGUI[] selectLabels)
        {
            rootObject = displayRoot;
            backdrop = backdropImage;
            titleText = title;
            hintText = hint;
            optionButtons = buttons;
            optionNameTexts = nameTexts;
            optionEffectTexts = effectTexts;
            optionSelectLabels = selectLabels;
            _built = true;
            BindListeners();
            Hide();
        }

        private void Awake()
        {
            EnsureBuilt();
            Hide();
        }

        private void OnDisable()
        {
            ReleaseTimeFreeze();
        }

        private void OnDestroy()
        {
            UnbindListeners();
            ReleaseTimeFreeze();
        }

        private void Show()
        {
            if (rootObject == null)
            {
                return;
            }

            rootObject.SetActive(true);
            rootObject.transform.SetAsLastSibling();
            IsShown = true;

            if (ShouldFreezeWhileShown())
            {
                // M3 #46：改走全局 BattleTimeScaleLock，不再自缓存 _cachedTimeScale。
                // 以前赐福三选一面板与突变面板各存一份 timeScale，在「邪神赐福触发 85% 突变」
                // 的叠开场景会互相覆盖：先关的写回 1、后关的写回 0，最终永久冻结或带面板开打。
                BattleTimeScaleLock.Acquire(this);
                _freezeHeld = true;
            }

            if (hintText != null)
            {
                hintText.text = UIText.Format(
                    ConfigUITexts.Mutation.Hint,
                    CorruptionErosionDriver.TierMutation);
            }
        }

        /// <summary>释放本面板持有的时间冻结（幂等；未持锁时什么都不做）。</summary>
        private void ReleaseTimeFreeze()
        {
            if (!_freezeHeld)
            {
                return;
            }

            _freezeHeld = false;
            BattleTimeScaleLock.Release(this);
        }

        /// <summary>
        /// 展示期间是否冻结战斗时间：新开关默认开启；旧开关 pauseTimeWhileShown 降级为「强制开启位」，
        /// 保证旧序列化数据 / 旧构建器写入的 false 不会把冻结关掉。
        /// </summary>
        private bool ShouldFreezeWhileShown()
        {
            return freezeTimeWhileShown || pauseTimeWhileShown;
        }

        private void RefreshLabels()
        {
            if (titleText != null)
            {
                titleText.text = ConfigUITexts.Mutation.Title;
            }

            if (hintText != null)
            {
                hintText.text = UIText.Format(
                    ConfigUITexts.Mutation.Hint,
                    CorruptionErosionDriver.TierMutation);
            }

            for (int i = 0; i < OptionCount; i++)
            {
                bool has = i < _currentOptions.Count;
                if (optionButtons != null && optionButtons.Length > i && optionButtons[i] != null)
                {
                    optionButtons[i].gameObject.SetActive(has);
                    optionButtons[i].interactable = has;
                }

                if (!has)
                {
                    continue;
                }

                AbyssMutationSO mutation = _currentOptions[i];
                if (optionNameTexts != null && optionNameTexts.Length > i && optionNameTexts[i] != null)
                {
                    optionNameTexts[i].text = mutation != null ? mutation.DisplayName : ConfigUITexts.Mutation.Unknown;
                }

                if (optionEffectTexts != null && optionEffectTexts.Length > i && optionEffectTexts[i] != null)
                {
                    optionEffectTexts[i].text = mutation != null ? mutation.BuildEffectText() : string.Empty;
                }

                if (optionSelectLabels != null && optionSelectLabels.Length > i && optionSelectLabels[i] != null)
                {
                    optionSelectLabels[i].text = ConfigUITexts.Mutation.Select;
                }
            }
        }

        private void BindListeners()
        {
            if (_listenersBound || optionButtons == null)
            {
                return;
            }

            for (int i = 0; i < optionButtons.Length && i < OptionCount; i++)
            {
                Button button = optionButtons[i];
                if (button == null)
                {
                    continue;
                }

                button.onClick.RemoveAllListeners();
                int index = i;
                button.onClick.AddListener(delegate { SelectOption(index); });
            }

            _listenersBound = true;
        }

        private void UnbindListeners()
        {
            if (!_listenersBound || optionButtons == null)
            {
                return;
            }

            for (int i = 0; i < optionButtons.Length && i < OptionCount; i++)
            {
                if (optionButtons[i] != null)
                {
                    optionButtons[i].onClick.RemoveAllListeners();
                }
            }

            _listenersBound = false;
        }

        private void EnsureBuilt()
        {
            if (_built && rootObject != null)
            {
                return;
            }

            if (rootObject != null)
            {
                // 构建器（Phase23SceneBuilder）已经把引用序列化进场景：这里只需补绑按钮监听。
                _built = true;
                BindListeners();
                return;
            }

            BuildDefaultHierarchy();
            _built = true;
        }

        private void BuildDefaultHierarchy()
        {
            rootObject = new GameObject("显示组", typeof(RectTransform));
            rootObject.transform.SetParent(transform, false);
            RectTransform rootRect = (RectTransform)rootObject.transform;
            Stretch(rootRect);

            backdrop = rootObject.AddComponent<Image>();
            backdrop.color = new Color(0f, 0f, 0f, Mathf.Clamp01(backdropAlpha));
            backdrop.raycastTarget = true;

            GameObject panel = new GameObject("面板", typeof(RectTransform), typeof(Image));
            panel.transform.SetParent(rootObject.transform, false);
            RectTransform panelRect = (RectTransform)panel.transform;
            panelRect.sizeDelta = new Vector2(1240f, 700f);
            panelRect.anchoredPosition = Vector2.zero;
            Image panelImage = panel.GetComponent<Image>();
            panelImage.color = new Color(0.09f, 0.07f, 0.13f, 0.97f);
            panelImage.raycastTarget = true;

            titleText = CreateText(panel.transform, "标题", ConfigUITexts.Mutation.Title, 40f,
                new Color(1f, 0.85f, 0.95f, 1f), new Vector2(800f, 60f), new Vector2(0f, 285f),
                TextAlignmentOptions.Center);

            hintText = CreateText(
                panel.transform,
                "提示",
                UIText.Format(ConfigUITexts.Mutation.Hint, CorruptionErosionDriver.TierMutation),
                22f,
                new Color(0.86f, 0.82f, 0.92f, 1f), new Vector2(1080f, 40f), new Vector2(0f, 232f),
                TextAlignmentOptions.Center);

            optionButtons = new Button[OptionCount];
            optionNameTexts = new TextMeshProUGUI[OptionCount];
            optionEffectTexts = new TextMeshProUGUI[OptionCount];
            optionSelectLabels = new TextMeshProUGUI[OptionCount];

            for (int i = 0; i < OptionCount; i++)
            {
                float x = (i - 1) * 400f;
                GameObject card = new GameObject("选项" + (i + 1), typeof(RectTransform), typeof(Image), typeof(Button));
                card.transform.SetParent(panel.transform, false);
                RectTransform cardRect = (RectTransform)card.transform;
                cardRect.sizeDelta = new Vector2(360f, 420f);
                cardRect.anchoredPosition = new Vector2(x, -40f);
                Image cardImage = card.GetComponent<Image>();
                cardImage.color = new Color(0.17f, 0.13f, 0.24f, 1f);
                cardImage.raycastTarget = true;

                Button button = card.GetComponent<Button>();
                button.targetGraphic = cardImage;
                ColorBlock colors = button.colors;
                colors.normalColor = Color.white;
                colors.highlightedColor = new Color(1.15f, 1.05f, 1.25f, 1f);
                colors.pressedColor = new Color(0.82f, 0.7f, 0.95f, 1f);
                button.colors = colors;

                optionButtons[i] = button;
                optionNameTexts[i] = CreateText(card.transform, "名称", "回响", 34f,
                    new Color(1f, 0.9f, 0.98f, 1f), new Vector2(320f, 60f), new Vector2(0f, 150f),
                    TextAlignmentOptions.Center);
                optionEffectTexts[i] = CreateText(card.transform, "效果", string.Empty, 20f,
                    new Color(0.84f, 0.82f, 0.9f, 1f), new Vector2(310f, 220f), new Vector2(0f, 10f),
                    TextAlignmentOptions.Top);
                optionSelectLabels[i] = CreateText(card.transform, "选择", ConfigUITexts.Mutation.Select, 24f,
                    new Color(0.65f, 1f, 0.85f, 1f), new Vector2(200f, 40f), new Vector2(0f, -160f),
                    TextAlignmentOptions.Center);
            }

            BindListeners();
        }

        private static TextMeshProUGUI CreateText(
            Transform parent,
            string name,
            string content,
            float fontSize,
            Color color,
            Vector2 size,
            Vector2 position,
            TextAlignmentOptions alignment)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            RectTransform rect = (RectTransform)go.transform;
            rect.sizeDelta = size;
            rect.anchoredPosition = position;

            TextMeshProUGUI text = go.GetComponent<TextMeshProUGUI>();
            text.text = content;
            text.fontSize = fontSize;
            text.color = color;
            text.alignment = alignment;
            text.raycastTarget = false;
            text.enableWordWrapping = true;
            if (TMP_Settings.defaultFontAsset != null)
            {
                text.font = TMP_Settings.defaultFontAsset;
            }

            return text;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }
    }
}
