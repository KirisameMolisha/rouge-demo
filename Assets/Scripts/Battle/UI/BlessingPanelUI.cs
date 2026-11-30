using System;
using Rouge.Battle.Blessing;
using Rouge.Core.Data;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rouge.Battle.UI
{
    /// <summary>
    /// ▸ 模块：BlessingPanelUI（赐福三选一弹窗）
    ///   是什么：最简可用的 uGUI + TextMeshPro 三卡弹窗，支持鼠标点击与 1 / 2 / 3 / 0 快捷键。
    ///   怎么用：由 BattleBlessingCoordinator 调 <see cref="Present"/> 注入 BlessingOffer；
    ///           玩家选择后广播 <see cref="OptionClicked"/> / <see cref="RejectClicked"/>，
    ///           实际接受 / 拒绝由协调器转交 <see cref="Blessing.BlessingRunState"/>。
    ///   约束：面板自身不读写任何战斗数值，只做展示与点击转发；
    ///         引用的子节点留空时 <see cref="BuildIfMissing"/> 会构建一套临时可读样式。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BlessingPanelUI : MonoBehaviour
    {
        /// <summary>单张卡片的三件套引用（按钮、底图、标题、描述）。</summary>
        [Serializable]
        public sealed class CardView
        {
            public GameObject root;
            public Button button;
            public Image background;
            public TextMeshProUGUI title;
            public TextMeshProUGUI description;
        }

        private const int CardCount = 3;
        private const float CardWidth = 300f;
        private const float CardHeight = 380f;
        private const float CardSpacing = 330f;

        [Header("引用（留空时自动构建最简 UI）")]
        [SerializeField] private CanvasGroup canvasGroup;
        [SerializeField] private RectTransform panelRoot;
        [SerializeField] private Image backdrop;
        [SerializeField] private TextMeshProUGUI titleText;
        [SerializeField] private TextMeshProUGUI hintText;
        [SerializeField] private TextMeshProUGUI footerText;
        [SerializeField] private CardView[] cards = new CardView[0];
        [SerializeField] private Button rejectButton;
        [SerializeField] private TextMeshProUGUI rejectLabel;

        [Header("字体与启动")]
        [Tooltip("TextMeshPro 字体；留空时使用 TMP 默认字体或内置 LiberationSans。")]
        [SerializeField] private TMP_FontAsset fontAsset;

        [Tooltip("启动时隐藏面板；由协调器 Present 时再显示。")]
        [SerializeField] private bool hideOnAwake = true;

        private BlessingOffer _currentOffer;
        private bool _shown;

        /// <summary>玩家点击了第 index 张候选（0 基）。</summary>
        public event Action<int> OptionClicked;

        /// <summary>玩家点击了「全部拒绝」。</summary>
        public event Action RejectClicked;

        /// <summary>面板当前是否显示。</summary>
        public bool IsShown
        {
            get { return _shown; }
        }

        /// <summary>当前三选一的候选数量。</summary>
        public int OptionCount
        {
            get { return _currentOffer.Options != null ? _currentOffer.Options.Length : 0; }
        }

        /// <summary>当前展示的三选一内容。</summary>
        public BlessingOffer CurrentOffer
        {
            get { return _currentOffer; }
        }

        private void Awake()
        {
            BuildIfMissing();
            EnsureInteractionWiring();
            if (hideOnAwake && !_shown)
            {
                SetShown(false);
            }
        }

        /// <summary>
        /// 构建最简可读 UI（幂等）。预制体已配置引用时不会重复创建。
        /// 单独给一个空物体挂本组件时也能在运行时得到可点击的三卡布局。
        /// </summary>
        public void BuildIfMissing()
        {
            if (fontAsset == null)
            {
                fontAsset = ResolveFont();
            }

            if (canvasGroup == null)
            {
                canvasGroup = GetComponent<CanvasGroup>();
                if (canvasGroup == null)
                {
                    canvasGroup = gameObject.AddComponent<CanvasGroup>();
                }
            }

            if (panelRoot == null)
            {
                panelRoot = GetComponent<RectTransform>();
                if (panelRoot == null)
                {
                    GameObject content = new GameObject("BlessingPanelContent", typeof(RectTransform));
                    content.transform.SetParent(transform, false);
                    panelRoot = content.GetComponent<RectTransform>();
                    Stretch(panelRoot, 0f);
                }
            }

            if (backdrop == null)
            {
                backdrop = CreateImage("Backdrop", panelRoot, new Color(0.03f, 0.03f, 0.05f, 0.78f), true);
                Stretch(backdrop.rectTransform, 0f);
                backdrop.transform.SetAsFirstSibling();
            }

            if (titleText == null)
            {
                titleText = CreateText(
                    "Title",
                    panelRoot,
                    "赐福三选一",
                    36f,
                    TextAlignmentOptions.Center,
                    Color.white,
                    new Vector2(900f, 56f),
                    new Vector2(0f, -48f),
                    new Vector2(0.5f, 1f),
                    new Vector2(0.5f, 1f));
            }

            if (hintText == null)
            {
                hintText = CreateText(
                    "Hint",
                    panelRoot,
                    "按 1 / 2 / 3 选择，按 0 全部拒绝",
                    18f,
                    TextAlignmentOptions.Center,
                    new Color(0.78f, 0.80f, 0.84f, 1f),
                    new Vector2(900f, 32f),
                    new Vector2(0f, -112f),
                    new Vector2(0.5f, 1f),
                    new Vector2(0.5f, 1f));
            }

            if (cards == null || cards.Length < CardCount)
            {
                CardView[] rebuilt = new CardView[CardCount];
                for (int i = 0; i < CardCount; i++)
                {
                    rebuilt[i] = cards != null && i < cards.Length ? cards[i] : null;
                }

                cards = rebuilt;
            }

            for (int i = 0; i < cards.Length; i++)
            {
                if (cards[i] == null || cards[i].root == null || cards[i].button == null)
                {
                    cards[i] = BuildCard(i);
                }
            }

            if (rejectButton == null)
            {
                GameObject buttonObject = new GameObject(
                    "RejectButton",
                    typeof(RectTransform),
                    typeof(CanvasRenderer),
                    typeof(Image),
                    typeof(Button));
                buttonObject.transform.SetParent(panelRoot, false);

                RectTransform rect = buttonObject.GetComponent<RectTransform>();
                rect.anchorMin = new Vector2(0.5f, 0f);
                rect.anchorMax = new Vector2(0.5f, 0f);
                rect.pivot = new Vector2(0.5f, 0f);
                rect.sizeDelta = new Vector2(260f, 56f);
                rect.anchoredPosition = new Vector2(0f, 76f);

                Image image = buttonObject.GetComponent<Image>();
                image.color = new Color(0.42f, 0.15f, 0.15f, 0.96f);
                image.raycastTarget = true;

                rejectButton = buttonObject.GetComponent<Button>();
                rejectButton.targetGraphic = image;
                rejectButton.onClick.AddListener(() => SelectRejectAll());

                rejectLabel = CreateText(
                    "Label",
                    rect,
                    "全部拒绝（0）",
                    22f,
                    TextAlignmentOptions.Center,
                    Color.white,
                    Vector2.zero,
                    Vector2.zero,
                    Vector2.zero,
                    Vector2.one,
                    Vector2.zero,
                    Vector2.one);
            }

            if (footerText == null)
            {
                footerText = CreateText(
                    "Footer",
                    panelRoot,
                    "接受后立即生效；全部拒绝只关闭本次，不拉黑这些赐福",
                    14f,
                    TextAlignmentOptions.Center,
                    new Color(0.62f, 0.64f, 0.70f, 1f),
                    new Vector2(1000f, 24f),
                    new Vector2(0f, 32f),
                    new Vector2(0.5f, 0f),
                    new Vector2(0.5f, 0f));
            }
        }

        /// <summary>
        /// 幂等补齐鼠标点击链路：预制体上的卡片 Button 可能没有任何持久化 onClick
        /// （BuildIfMissing 只在引用缺失时重建，故不会补监听），这里统一重绑，
        /// 保证「面板能显示 = 卡片能点」。同时兜底 targetGraphic / raycastTarget /
        /// CanvasGroup 以及承载画布的 GraphicRaycaster（Overlay 画布缺它永远收不到点击）。
        /// </summary>
        public void EnsureInteractionWiring()
        {
            if (canvasGroup == null)
            {
                canvasGroup = GetComponent<CanvasGroup>();
            }

            if (canvasGroup != null)
            {
                canvasGroup.interactable = true;
                canvasGroup.blocksRaycasts = true;
            }

            if (rejectButton != null)
            {
                Image rejectImage = rejectButton.targetGraphic as Image;
                if (rejectImage == null)
                {
                    rejectImage = rejectButton.GetComponent<Image>();
                }

                if (rejectImage != null)
                {
                    rejectImage.raycastTarget = true;
                    if (rejectButton.targetGraphic == null)
                    {
                        rejectButton.targetGraphic = rejectImage;
                    }
                }

                rejectButton.interactable = true;
                rejectButton.onClick.RemoveAllListeners();
                rejectButton.onClick.AddListener(() => SelectRejectAll());
            }

            if (cards != null)
            {
                for (int i = 0; i < cards.Length; i++)
                {
                    CardView card = cards[i];
                    if (card == null || card.button == null)
                    {
                        continue;
                    }

                    Image background = card.background != null
                        ? card.background
                        : card.button.targetGraphic as Image;
                    if (background == null)
                    {
                        background = card.button.GetComponent<Image>();
                    }

                    card.background = background;
                    if (background != null)
                    {
                        background.raycastTarget = true;
                        if (card.button.targetGraphic == null)
                        {
                            card.button.targetGraphic = background;
                        }
                    }

                    card.button.interactable = true;
                    card.button.onClick.RemoveAllListeners();
                    int capturedIndex = i;
                    card.button.onClick.AddListener(() => SelectOption(capturedIndex));
                }
            }

            EnsureCanvasRaycaster();
        }

        /// <summary>兜底给面板所在 Canvas 补 GraphicRaycaster；已存在时不做任何事。</summary>
        private void EnsureCanvasRaycaster()
        {
            Canvas canvas = GetComponent<Canvas>();
            if (canvas == null)
            {
                canvas = GetComponentInParent<Canvas>();
            }

            if (canvas == null || canvas.GetComponent<GraphicRaycaster>() != null)
            {
                return;
            }

            canvas.gameObject.AddComponent<GraphicRaycaster>();
            Debug.LogWarning("[赐福] 面板画布缺少 GraphicRaycaster，已自动补挂：" + canvas.name, canvas);
        }

        /// <summary>展示一次三选一（会先构建缺失的 UI）。</summary>
        public void Present(BlessingOffer offer)
        {
            BuildIfMissing();
            EnsureInteractionWiring();
            _currentOffer = offer;

            int count = offer.Options != null ? offer.Options.Length : 0;
            for (int i = 0; i < cards.Length; i++)
            {
                CardView card = cards[i];
                bool active = i < count && offer.Options[i] != null;
                if (card.root != null)
                {
                    card.root.SetActive(active);
                }

                if (!active)
                {
                    continue;
                }

                BlessingDefinitionSO blessing = offer.Options[i];
                if (card.title != null)
                {
                    card.title.text = GetOptionTitle(i);
                }

                if (card.description != null)
                {
                    card.description.text = GetOptionDescription(i);
                }

                ApplyCardVisual(card, blessing);
            }

            if (footerText != null)
            {
                footerText.text = "区域 " + offer.SegmentIndex + " · 接受后立即生效；全部拒绝只关闭本次";
            }

            SetShown(true);
        }

        /// <summary>显示 / 隐藏面板（隐藏时同时关闭 CanvasGroup 交互）。</summary>
        public void SetShown(bool shown)
        {
            _shown = shown;
            if (shown)
            {
                EnsureVisibleScale();
            }

            if (canvasGroup != null)
            {
                canvasGroup.alpha = shown ? 1f : 0f;
                canvasGroup.interactable = shown;
                canvasGroup.blocksRaycasts = shown;
            }

            if (gameObject.activeSelf != shown)
            {
                gameObject.SetActive(shown);
            }
        }

        /// <summary>
        /// 运行期防御：v2.3 早期的 BlessingPanel.prefab 根节点被写成 m_LocalScale=(0,0,0)，
        /// 且场景实例把根 RectTransform 覆写成 0×0；此时 SetActive(true) 生效、玩家被模态冻结，
        /// 但面板完全不可见。显示前若发现缩放含 0 分量，强制归一为 (1,1,1) 并留一条警告便于定位。
        /// </summary>
        private void EnsureVisibleScale()
        {
            Vector3 scale = transform.localScale;
            if (Mathf.Abs(scale.x) > 0.001f && Mathf.Abs(scale.y) > 0.001f && Mathf.Abs(scale.z) > 0.001f)
            {
                return;
            }

            Debug.LogWarning("[赐福] 三选一面板根节点缩放含 0 分量（localScale=" + scale.ToString("F3") +
                             "），已强制重置为 (1,1,1)。请检查预制体 BlessingPanel.prefab 根节点与场景实例覆写。", this);
            transform.localScale = Vector3.one;
        }

        /// <summary>第 index 张候选的标题，例如「1. 石心  [普通]」。</summary>
        public string GetOptionTitle(int index)
        {
            if (!IsValidIndex(index))
            {
                return string.Empty;
            }

            BlessingDefinitionSO blessing = _currentOffer.Options[index];
            return (index + 1) + ". " + blessing.DisplayName + "  [" + GetRarityLabel(blessing.Rarity) + "]";
        }

        /// <summary>第 index 张候选的描述；邪神赐福会额外显示腐化代价。</summary>
        public string GetOptionDescription(int index)
        {
            if (!IsValidIndex(index))
            {
                return string.Empty;
            }

            BlessingDefinitionSO blessing = _currentOffer.Options[index];
            string text = blessing.Description;
            if (blessing.IsEvilPantheon && blessing.CorruptionGain > 0)
            {
                if (!string.IsNullOrEmpty(text))
                {
                    text += "\n";
                }

                text += "代价：腐化 +" + blessing.CorruptionGain;
            }

            return text;
        }

        /// <summary>模拟点击第 index 张候选（鼠标 / 快捷键共用）。</summary>
        public bool SelectOption(int index)
        {
            if (!_shown || !IsValidIndex(index))
            {
                return false;
            }

            Action<int> handler = OptionClicked;
            if (handler != null)
            {
                handler(index);
            }

            return true;
        }

        /// <summary>模拟点击「全部拒绝」。</summary>
        public bool SelectRejectAll()
        {
            if (!_shown)
            {
                return false;
            }

            Action handler = RejectClicked;
            if (handler != null)
            {
                handler();
            }

            return true;
        }

        private bool IsValidIndex(int index)
        {
            return _currentOffer.Options != null && index >= 0 && index < _currentOffer.Options.Length;
        }

        private CardView BuildCard(int index)
        {
            GameObject cardObject = new GameObject(
                "BlessingCard" + (index + 1),
                typeof(RectTransform),
                typeof(CanvasRenderer),
                typeof(Image),
                typeof(Button));
            cardObject.transform.SetParent(panelRoot, false);

            RectTransform rect = cardObject.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(CardWidth, CardHeight);
            rect.anchoredPosition = new Vector2((index - 1) * CardSpacing, 10f);

            Image background = cardObject.GetComponent<Image>();
            background.color = Color.white;
            background.raycastTarget = true;

            Button button = cardObject.GetComponent<Button>();
            button.targetGraphic = background;
            button.transition = Selectable.Transition.ColorTint;
            int capturedIndex = index;
            button.onClick.AddListener(() => SelectOption(capturedIndex));

            TextMeshProUGUI title = CreateText(
                "Title",
                rect,
                string.Empty,
                23f,
                TextAlignmentOptions.Left,
                Color.white,
                new Vector2(CardWidth - 36f, 44f),
                new Vector2(18f, -16f),
                new Vector2(0f, 1f),
                new Vector2(0f, 1f));

            TextMeshProUGUI description = CreateText(
                "Description",
                rect,
                string.Empty,
                17f,
                TextAlignmentOptions.TopLeft,
                new Color(0.88f, 0.89f, 0.92f, 1f),
                Vector2.zero,
                Vector2.zero,
                Vector2.zero,
                Vector2.one,
                new Vector2(18f, 18f),
                new Vector2(-18f, -78f));

            return new CardView
            {
                root = cardObject,
                button = button,
                background = background,
                title = title,
                description = description,
            };
        }

        private void ApplyCardVisual(CardView card, BlessingDefinitionSO blessing)
        {
            if (card.background != null)
            {
                card.background.color = Color.white;
            }

            if (card.button == null)
            {
                return;
            }

            Color normal = GetRarityColor(blessing.Rarity);
            ColorBlock colors = card.button.colors;
            colors.normalColor = normal;
            colors.highlightedColor = Color.Lerp(normal, Color.white, 0.22f);
            colors.pressedColor = Color.Lerp(normal, Color.black, 0.25f);
            colors.selectedColor = normal;
            colors.disabledColor = new Color(normal.r, normal.g, normal.b, 0.35f);
            card.button.colors = colors;
        }

        private static Color GetRarityColor(BlessingRarity rarity)
        {
            switch (rarity)
            {
                case BlessingRarity.Epic:
                    return new Color(0.38f, 0.20f, 0.50f, 0.97f);
                case BlessingRarity.Rare:
                    return new Color(0.16f, 0.30f, 0.50f, 0.97f);
                default:
                    return new Color(0.24f, 0.26f, 0.31f, 0.97f);
            }
        }

        private static string GetRarityLabel(BlessingRarity rarity)
        {
            switch (rarity)
            {
                case BlessingRarity.Epic:
                    return "史诗";
                case BlessingRarity.Rare:
                    return "稀有";
                default:
                    return "普通";
            }
        }

        private static TMP_FontAsset ResolveFont()
        {
            TMP_FontAsset font = TMP_Settings.defaultFontAsset;
            if (font == null)
            {
                font = Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF");
            }

            return font;
        }

        private static Image CreateImage(string name, Transform parent, Color color, bool raycastTarget)
        {
            GameObject imageObject = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            imageObject.transform.SetParent(parent, false);
            Image image = imageObject.GetComponent<Image>();
            image.color = color;
            image.raycastTarget = raycastTarget;
            return image;
        }

        private TextMeshProUGUI CreateText(
            string name,
            Transform parent,
            string content,
            float fontSize,
            TextAlignmentOptions alignment,
            Color color,
            Vector2 size,
            Vector2 anchoredPosition,
            Vector2 anchor,
            Vector2 pivot)
        {
            return CreateText(name, parent, content, fontSize, alignment, color, size, anchoredPosition, anchor, pivot, Vector2.zero, Vector2.zero);
        }

        private TextMeshProUGUI CreateText(
            string name,
            Transform parent,
            string content,
            float fontSize,
            TextAlignmentOptions alignment,
            Color color,
            Vector2 size,
            Vector2 anchoredPosition,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 offsetMin,
            Vector2 offsetMax)
        {
            GameObject textObject = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            textObject.transform.SetParent(parent, false);

            RectTransform rect = textObject.GetComponent<RectTransform>();
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;
            if (size != Vector2.zero)
            {
                rect.sizeDelta = size;
                rect.anchoredPosition = anchoredPosition;
                rect.pivot = anchorMin;
            }

            TextMeshProUGUI text = textObject.GetComponent<TextMeshProUGUI>();
            text.font = fontAsset;
            text.text = content;
            text.fontSize = fontSize;
            text.alignment = alignment;
            text.color = color;
            text.raycastTarget = false;
            text.enableWordWrapping = true;
            text.overflowMode = TextOverflowModes.Overflow;
            return text;
        }

        private static void Stretch(RectTransform rect, float inset)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(inset, inset);
            rect.offsetMax = new Vector2(-inset, -inset);
        }
    }
}
