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
    ///   M3 #45 / #48 卡面表现：
    ///     1. 按阵营分色——正神系「金蓝 / 圣洁」（蓝底 + 金色描边与【正神】角标），
    ///        邪神系「暗紫红」（血紫底 + 红色描边与【邪神】角标），标题与描述同步换色；
    ///     2. 邪神腐化代价用 TMP 富文本红字（&lt;color=#FF4D4D&gt;代价：腐化 +N&lt;/color&gt;），
    ///        与普通描述文本在同一文本框内也能一眼看出代价；
    ///     3. 悬停高亮：指针进入卡片时平滑放大到 <see cref="hoverScale"/>（默认 1.05 倍），
    ///        移出回落到 1.0 倍；动画一律用 <see cref="Time.unscaledDeltaTime"/>，
    ///        因此赐福面板把 timeScale 冻成 0 时悬停照样有反馈。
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

        // ── M3 #45 阵营配色（TMP 富文本用 #RRGGBB，与 Image 用的 Color 分开维护）──
        /// <summary>正神系角标 / 描边色（金）。</summary>
        private const string HolyAccentHex = "#F2C14E";
        /// <summary>邪神系角标色（偏亮的红，压在暗紫底上仍可读）。</summary>
        private const string EvilAccentHex = "#FF6B6B";
        /// <summary>邪神腐化代价色（需求指定的红：<c>&lt;color=#FF4D4D&gt;代价：腐化 +N&lt;/color&gt;</c>）。</summary>
        private const string CorruptionCostHex = "#FF4D4D";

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

        [Header("卡面表现（M3 #45：阵营分色 + 悬停放大）")]
        [Tooltip("悬停卡片放大倍率（1 = 不放大；建议 1.03 ~ 1.08）。")]
        [Range(1f, 1.2f)]
        [SerializeField] private float hoverScale = 1.05f;

        [Tooltip("悬停放大 / 回落的平滑速度（越大越快；使用 unscaledDeltaTime，timeScale=0 时仍然生效）。")]
        [Min(0.01f)]
        [SerializeField] private float hoverLerpSpeed = 14f;

        [Tooltip("是否给卡片加一圈阵营描边（正神金 / 邪神红）。")]
        [SerializeField] private bool factionOutline = true;

        private BlessingOffer _currentOffer;
        private bool _shown;

        // ── 悬停状态（M3 #48）──
        /// <summary>每张卡片的悬停插值权重：0 = 原尺寸，1 = 完全放大。</summary>
        private readonly float[] _hoverFactor = new float[CardCount];
        private int _pointerHoverIndex = -1;
        private int _forcedHoverIndex = -1;
        private int _hoveredIndex = -1;
        private Camera _eventCamera;
        private bool _eventCameraResolved;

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
        /// M3 #48：每帧推进悬停插值。Update 不受 timeScale 影响（暂停时仍会跑），
        /// 配合 <see cref="Time.unscaledDeltaTime"/> 保证赐福面板冻结战斗时间后，
        /// 玩家把鼠标移到卡片上仍然能看到放大反馈。
        /// </summary>
        private void Update()
        {
            UpdateHoverVisuals();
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
                    ConfigUITexts.Blessing.Title,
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
                    ConfigUITexts.Blessing.Hint,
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
                    ConfigUITexts.Blessing.RejectAll,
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
                    ConfigUITexts.Blessing.FooterHint,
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
            // 面板可能在上一轮被外部把缩放写成 0（历史事故），展示前先自愈；
            // 同时清掉上一轮的悬停残留，避免新一批卡一出现就带着放大。
            EnsureVisibleScale();
            _currentOffer = offer;
            _eventCameraResolved = false;
            ResetHoverVisuals();

            int count = offer.Options != null ? offer.Options.Length : 0;
            for (int i = 0; i < cards.Length; i++)
            {
                CardView card = cards[i];
                bool active = i < count && offer.Options[i] != null;
                if (card.root != null)
                {
                    card.root.SetActive(active);
                    if (active)
                    {
                        // 历史事故：有场景实例把卡片根缩放写成 0，导致卡面全黑/不可见。
                        EnsureCardScale(card);
                    }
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
                footerText.text = UIText.Format(ConfigUITexts.Blessing.FooterRegion, offer.SegmentIndex);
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
                _eventCameraResolved = false;
            }
            else
            {
                ResetHoverVisuals();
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

        /// <summary>当前悬停的卡片下标（-1 表示没有悬停）；供探针断言。</summary>
        public int HoveredCardIndex
        {
            get { return _hoveredIndex; }
        }

        /// <summary>
        /// 程序化指定悬停卡片（探针 / 演示录制用；传 -1 交回给鼠标检测）。
        /// 与鼠标悬停不同，这里立即跳到目标缩放，方便断言。
        /// </summary>
        public void SetHoveredCard(int index)
        {
            if (index < -1 || index >= CardCount)
            {
                index = -1;
            }

            _forcedHoverIndex = index;
            _hoveredIndex = index;
            for (int i = 0; i < _hoverFactor.Length; i++)
            {
                _hoverFactor[i] = i == index ? 1f : 0f;
                ApplyCardScale(i);
            }
        }

        /// <summary>第 index 张卡片当前的悬停缩放系数（1 = 原尺寸，hoverScale = 完全悬停）。</summary>
        public float GetCardHoverScale(int index)
        {
            float factor = index >= 0 && index < _hoverFactor.Length ? Mathf.Clamp01(_hoverFactor[index]) : 0f;
            return 1f + (Mathf.Clamp(hoverScale, 1f, 1.2f) - 1f) * factor;
        }

        /// <summary>每帧推进悬停插值（unscaledDeltaTime，面板冻结战斗时间后仍平滑）。</summary>
        private void UpdateHoverVisuals()
        {
            int count = cards != null ? Mathf.Min(CardCount, cards.Length) : 0;
            int hovered = -1;
            if (_shown && count > 0)
            {
                if (_forcedHoverIndex >= 0)
                {
                    hovered = _forcedHoverIndex;
                }
                else
                {
                    ResolveEventCamera();
                    _pointerHoverIndex = DetectHoveredCard(count);
                    hovered = _pointerHoverIndex;
                }
            }
            else
            {
                _pointerHoverIndex = -1;
            }

            _hoveredIndex = hovered >= count ? -1 : hovered;

            float blend = 1f;
            if (Time.unscaledDeltaTime > 0f)
            {
                blend = 1f - Mathf.Exp(-Mathf.Max(0.01f, hoverLerpSpeed) * Time.unscaledDeltaTime);
            }

            blend = Mathf.Clamp01(blend);
            for (int i = 0; i < _hoverFactor.Length; i++)
            {
                float target = i == _hoveredIndex ? 1f : 0f;
                float next = Mathf.Lerp(_hoverFactor[i], target, blend);
                if (Mathf.Abs(next - target) < 0.002f)
                {
                    next = target;
                }

                _hoverFactor[i] = next;
                ApplyCardScale(i);
            }
        }

        /// <summary>指针当前压在哪个卡片上；不依赖 EventSystem 的选中态，timeScale=0 也能用。</summary>
        private int DetectHoveredCard(int count)
        {
            Vector2 screen;
            if (!TryGetPointerPosition(out screen))
            {
                return -1;
            }

            for (int i = 0; i < count; i++)
            {
                CardView card = cards[i];
                if (card == null || card.root == null || !card.root.activeInHierarchy)
                {
                    continue;
                }

                RectTransform rect = card.root.transform as RectTransform;
                if (rect != null && RectTransformUtility.RectangleContainsScreenPoint(rect, screen, _eventCamera))
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>
        /// 取指针屏幕坐标：新输入系统优先，回落到旧 Input（工程 activeInputHandler=2，两套都可用）；
        /// 两者都拿不到时（无鼠标设备 / 非播放模式）返回 false，面板退化为「无悬停」而不是报错。
        /// </summary>
        private static bool TryGetPointerPosition(out Vector2 position)
        {
            position = Vector2.zero;
#if ENABLE_INPUT_SYSTEM
            if (UnityEngine.InputSystem.Mouse.current != null)
            {
                position = UnityEngine.InputSystem.Mouse.current.position.ReadValue();
                return true;
            }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            Vector3 legacy = Input.mousePosition;
            if (legacy.x >= 0f || legacy.y >= 0f)
            {
                position = legacy;
                return true;
            }
#endif
            return false;
        }

        /// <summary>Overlay 画布传 null；ScreenSpaceCamera / World 用画布相机，缺省回落到主相机。</summary>
        private void ResolveEventCamera()
        {
            if (_eventCameraResolved)
            {
                return;
            }

            _eventCameraResolved = true;
            _eventCamera = null;

            Canvas canvas = GetComponent<Canvas>();
            if (canvas == null)
            {
                canvas = GetComponentInParent<Canvas>();
            }

            if (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay)
            {
                _eventCamera = canvas.worldCamera != null ? canvas.worldCamera : Camera.main;
            }
        }

        private void ApplyCardScale(int index)
        {
            if (cards == null || index < 0 || index >= cards.Length)
            {
                return;
            }

            CardView card = cards[index];
            if (card == null || card.root == null)
            {
                return;
            }

            float scale = GetCardHoverScale(index);
            Transform cardTransform = card.root.transform;
            Vector3 current = cardTransform.localScale;
            if (Mathf.Abs(current.x - scale) < 0.0005f && Mathf.Abs(current.y - scale) < 0.0005f &&
                Mathf.Abs(current.z - 1f) < 0.0005f)
            {
                return;
            }

            cardTransform.localScale = new Vector3(scale, scale, 1f);
        }

        /// <summary>隐藏 / 重新展示前把悬停状态归零，避免下次打开时残留放大。</summary>
        private void ResetHoverVisuals()
        {
            _hoveredIndex = -1;
            _pointerHoverIndex = -1;
            _forcedHoverIndex = -1;
            for (int i = 0; i < _hoverFactor.Length; i++)
            {
                _hoverFactor[i] = 0f;
                ApplyCardScale(i);
            }
        }

        /// <summary>卡片根节点缩放被外部写成 0 时自愈（与面板级 <see cref="EnsureVisibleScale"/> 同思路）。</summary>
        private static void EnsureCardScale(CardView card)
        {
            if (card == null || card.root == null)
            {
                return;
            }

            Vector3 scale = card.root.transform.localScale;
            if (Mathf.Abs(scale.x) > 0.001f && Mathf.Abs(scale.y) > 0.001f)
            {
                return;
            }

            Debug.LogWarning("[赐福] 卡片「" + card.root.name + "」缩放含 0 分量，已重置为 (1,1,1)。", card.root);
            card.root.transform.localScale = Vector3.one;
        }

        /// <summary>第 index 张候选的标题，例如「【邪神】1. 深渊呼唤」；品阶移到描述首行。</summary>
        public string GetOptionTitle(int index)
        {
            if (!IsValidIndex(index))
            {
                return string.Empty;
            }

            BlessingDefinitionSO blessing = _currentOffer.Options[index];
            string factionTag = blessing.IsEvilPantheon
                ? "<color=" + EvilAccentHex + ">" + ConfigUITexts.Blessing.FactionEvil + "</color>"
                : "<color=" + HolyAccentHex + ">" + ConfigUITexts.Blessing.FactionHoly + "</color>";
            return factionTag + (index + 1) + ". " + blessing.DisplayName;
        }

        /// <summary>
        /// 第 index 张候选的描述：首行是「[品阶] · 阵营」副标，正文之后附邪神腐化代价（TMP 富文本红字）。
        /// 邪神代价固定用 #FF4D4D，与正神描述形成明确对比。
        /// </summary>
        public string GetOptionDescription(int index)
        {
            if (!IsValidIndex(index))
            {
                return string.Empty;
            }

            BlessingDefinitionSO blessing = _currentOffer.Options[index];
            string text = "<color=" + GetRarityTextHex(blessing.Rarity) + ">"
                          + UIText.Format(ConfigUITexts.Blessing.RarityBadge, GetRarityLabel(blessing.Rarity))
                          + "</color>"
                          + (blessing.IsEvilPantheon
                              ? ConfigUITexts.Blessing.PantheonEvilSuffix
                              : ConfigUITexts.Blessing.PantheonHolySuffix);

            if (!string.IsNullOrEmpty(blessing.Description))
            {
                text += "\n" + blessing.Description;
            }

            if (blessing.IsEvilPantheon && blessing.CorruptionGain > 0)
            {
                text += "<color=" + CorruptionCostHex + ">"
                        + UIText.Format(ConfigUITexts.Blessing.CorruptionCost, blessing.CorruptionGain)
                        + "</color>";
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

        /// <summary>
        /// M3 #45：按「阵营优先、品阶次之」的规则给卡面上色。
        /// 正神系 = 金蓝 / 圣洁底色 + 金色描边；邪神系 = 暗紫红底色 + 红色描边。
        /// 品阶只在同阵营内做明度 / 饱和度分层，避免「邪神史诗卡」看起来像正神卡。
        /// </summary>
        private void ApplyCardVisual(CardView card, BlessingDefinitionSO blessing)
        {
            if (card == null || blessing == null)
            {
                return;
            }

            if (card.background != null)
            {
                // 底图保持白色，颜色交给 Button 的 ColorTint（CrossFadeColor 用 unscaled 时间，
                // 面板把 timeScale 冻成 0 时高亮过渡也不会卡住）。
                card.background.color = Color.white;
            }

            bool evil = blessing.IsEvilPantheon;
            Color normal = GetCardColor(blessing);
            if (card.button != null)
            {
                ColorBlock colors = card.button.colors;
                colors.normalColor = normal;
                colors.highlightedColor = Color.Lerp(normal, Color.white, evil ? 0.30f : 0.26f);
                colors.pressedColor = Color.Lerp(normal, Color.black, evil ? 0.30f : 0.24f);
                colors.selectedColor = normal;
                colors.disabledColor = new Color(normal.r, normal.g, normal.b, 0.35f);
                card.button.colors = colors;
            }

            if (card.title != null)
            {
                card.title.color = evil ? new Color(1f, 0.90f, 0.91f, 1f) : new Color(0.97f, 0.99f, 1f, 1f);
            }

            if (card.description != null)
            {
                card.description.color = evil
                    ? new Color(0.95f, 0.85f, 0.87f, 1f)
                    : new Color(0.88f, 0.91f, 0.97f, 1f);
            }

            ApplyFactionOutline(card, evil);
        }

        /// <summary>正神 / 邪神的底色；品阶只在同阵营内提亮（邪神往血红加深，正神往圣蓝提亮）。</summary>
        private static Color GetCardColor(BlessingDefinitionSO blessing)
        {
            float tier = GetRarityLift(blessing.Rarity);
            Color color = blessing.IsEvilPantheon
                ? Color.Lerp(new Color(0.36f, 0.11f, 0.22f, 0.97f), new Color(0.62f, 0.12f, 0.26f, 0.97f), tier)
                : Color.Lerp(new Color(0.14f, 0.24f, 0.42f, 0.97f), new Color(0.30f, 0.48f, 0.72f, 0.97f), tier);
            color.a = 0.97f;
            return color;
        }

        private static float GetRarityLift(BlessingRarity rarity)
        {
            switch (rarity)
            {
                case BlessingRarity.Epic:
                    return 0.9f;
                case BlessingRarity.Rare:
                    return 0.45f;
                default:
                    return 0f;
            }
        }

        /// <summary>阵营描边：正神金、邪神红；懒挂 Outline（不写预制体，避免污染共享资产）。</summary>
        private void ApplyFactionOutline(CardView card, bool evil)
        {
            if (card.background == null)
            {
                return;
            }

            Outline outline = card.background.GetComponent<Outline>();
            if (!factionOutline)
            {
                if (outline != null)
                {
                    outline.enabled = false;
                }

                return;
            }

            if (outline == null)
            {
                outline = card.background.gameObject.AddComponent<Outline>();
            }

            outline.enabled = true;
            outline.effectColor = evil
                ? new Color(1f, 0.30f, 0.34f, 0.90f)
                : new Color(0.95f, 0.77f, 0.34f, 0.85f);
            outline.effectDistance = new Vector2(2f, -2f);
            outline.useGraphicAlpha = false;
        }

        /// <summary>品阶文字色（深色卡面上的可读版本）。</summary>
        private static string GetRarityTextHex(BlessingRarity rarity)
        {
            switch (rarity)
            {
                case BlessingRarity.Epic:
                    return "#C08CFF";
                case BlessingRarity.Rare:
                    return "#7FC8FF";
                default:
                    return "#B9C2CC";
            }
        }

        private static string GetRarityLabel(BlessingRarity rarity)
        {
            switch (rarity)
            {
                case BlessingRarity.Epic:
                    return ConfigUITexts.Common.RarityEpic;
                case BlessingRarity.Rare:
                    return ConfigUITexts.Common.RarityRare;
                default:
                    return ConfigUITexts.Common.RarityCommon;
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
