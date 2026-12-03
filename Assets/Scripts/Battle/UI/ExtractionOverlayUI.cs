using System;
using Rouge.Battle.Extraction;
using Rouge.Battle.Run;
using Rouge.Core.Data;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rouge.Battle.UI
{
    /// <summary>
    /// ▸ 模块：ExtractionOverlayUI（独立顶层撤离覆盖 UI）
    ///   是什么：挂在 SortingOrder >= 200 的 ExtractionOverlayCanvas 上的独立覆盖层，
    ///           即使玩家打开背包 / 搜刮面板（SortingOrder 100）也全程可见。
    ///
    ///   负责显示：
    ///     · 屏幕顶部居中的撤离读条进度条 + 剩余秒数 + 撤离类型提示；
    ///     · 受击 / 出圈中断时的醒目红字「撤离读条已中断！」（默认 2s 自动隐藏）；
    ///     · 实时双轴状态（腐化 / 理智真实数值，HUD 里那两个是占位文本）。
    ///
    ///   数据来源：自动监听 <see cref="ExtractionPoint.ActiveChannelingChanged"/> 等静态事件，
    ///   并轮询 <see cref="ExtractionPoint.CurrentChannelingPoint"/> 的进度（事件只在开始 / 结束时发）。
    ///   双轴订阅 <see cref="RunAxesController.Active"/> 的 AxesChanged。
    ///
    ///   所有序列化字段都可以在检视器里绑定；<see cref="Configure"/> 供 Task E 的场景构建器一次性注入。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ExtractionOverlayUI : MonoBehaviour
    {
        // ───────────────────────────── 序列化：根与面板 ─────────────────────────────

        [Header("根节点")]
        [Tooltip("覆盖 UI 的根节点（未读条时也保持激活，用于常驻显示双轴）。")]
        [SerializeField] private GameObject root;

        [Tooltip("读条面板（仅读条期间显示）。")]
        [SerializeField] private GameObject channelPanel;

        [Header("读条文本")]
        [Tooltip("标题：常规撤离中 / 快速撤离中。")]
        [SerializeField] private TextMeshProUGUI titleText;

        [Tooltip("副标题：可整理背包，出圈/受击中断 / 仅保安全格，随身槽将丢失。")]
        [SerializeField] private TextMeshProUGUI hintText;

        [Tooltip("剩余秒数。")]
        [SerializeField] private TextMeshProUGUI countdownText;

        [Tooltip("百分比读数（可选）。")]
        [SerializeField] private TextMeshProUGUI progressText;

        [Header("进度条")]
        [Tooltip("Image.Type = Filled / FillMethod = Horizontal 的填充图。")]
        [SerializeField] private Image progressFill;

        [Header("中断红字")]
        [Tooltip("中断提示面板（默认隐藏，中断时显示）。")]
        [SerializeField] private GameObject interruptPanel;

        [Tooltip("中断提示文本。")]
        [SerializeField] private TextMeshProUGUI interruptText;

        [Header("双轴状态")]
        [Tooltip("腐化数值文本。")]
        [SerializeField] private TextMeshProUGUI corruptionText;

        [Tooltip("理智数值文本。")]
        [SerializeField] private TextMeshProUGUI sanityText;

        // ───────────────────────────── 序列化：样式与行为 ─────────────────────────────

        [Header("文案")]
        [SerializeField] private string countdownFormat = ConfigUITexts.Extraction.CountdownFormat;
        [SerializeField] private string progressFormat = ConfigUITexts.Common.PercentFormat;
        [SerializeField] private string interruptMessageFormat = ConfigUITexts.Extraction.Interrupted;
        [SerializeField] private string corruptionFormat = ConfigUITexts.Hud.CorruptionFormat;
        [SerializeField] private string sanityFormat = ConfigUITexts.Hud.SanityFormat;

        [Tooltip("中断红字是否追加具体原因（受到伤害 / 离开了撤离区域 …）。")]
        [SerializeField] private bool appendInterruptReason = true;

        [Header("样式")]
        [Tooltip("常规撤离的读条颜色。")]
        [SerializeField] private Color normalBarColor = new Color(0.36f, 0.85f, 0.45f, 1f);

        [Tooltip("快速撤离的读条颜色（更警示）。")]
        [SerializeField] private Color quickBarColor = new Color(1f, 0.73f, 0.25f, 1f);

        [Tooltip("中断红字颜色。")]
        [SerializeField] private Color interruptColor = new Color(1f, 0.28f, 0.28f, 1f);

        [Tooltip("中断红字停留时长（秒，不受 timeScale 影响）。")]
        [SerializeField] private float interruptDisplaySeconds = 2f;

        [Tooltip("腐化 / 理智到达危险值时变红：腐化 >= dangerHigh，理智 <= dangerLow。")]
        [Range(50, 100)]
        [SerializeField] private int dangerHigh = 80;

        [Range(0, 50)]
        [SerializeField] private int dangerLow = 20;

        [Tooltip("危险值颜色。")]
        [SerializeField] private Color dangerColor = new Color(1f, 0.35f, 0.35f, 1f);

        [Tooltip("安全值颜色。")]
        [SerializeField] private Color safeColor = new Color(0.86f, 0.9f, 0.93f, 1f);

        [Header("排序保证")]
        [Tooltip("强制把所在 Canvas 的 SortingOrder 提升到 >= minSortingOrder，保证背包面板（100）盖不住本覆盖层。")]
        [SerializeField] private bool enforceSortingOrder = true;

        [Tooltip("覆盖层最低 SortingOrder。")]
        [SerializeField] private int minSortingOrder = 200;

        [Tooltip("自建 Canvas 时使用的 SortingOrder。")]
        [SerializeField] private int fallbackSortingOrder = 220;

        [Header("自建兜底")]
        [Tooltip("场景里没有绑定任何子节点时，运行时自动生成一套最小可用的覆盖 UI。\n" +
                 "已关闭：静默重建画布会让场景与预制体分叉，请用场景构建器修复，缺配置时报错而不是自建。")]
        [SerializeField] private bool autoBuildOverlayIfMissing;

        [Header("调试")]
        [SerializeField] private bool logOverlay;

        // ───────────────────────────── 运行期状态 ─────────────────────────────

        private RunAxesController _boundAxes;
        private ExtractionPoint _lastPoint;
        private float _interruptHideAt = -1f;
        private bool _built;

        // ───────────────────────────── 公开属性 ─────────────────────────────

        /// <summary>中断红字是否正在显示。</summary>
        public bool IsInterruptVisible
        {
            get { return interruptPanel != null && interruptPanel.activeSelf; }
        }

        /// <summary>读条面板是否正在显示。</summary>
        public bool IsChannelPanelVisible
        {
            get { return channelPanel != null && channelPanel.activeSelf; }
        }

        /// <summary>覆盖层根节点（探针用来断言它挂在主画布的 LayerOverlay 下）。</summary>
        public GameObject Root
        {
            get { return root; }
        }

        // ───────────────────────────── 生命周期 ─────────────────────────────

        private void Awake()
        {
            EnsureSortingOrder();

            if (NeedsAutoBuild())
            {
                if (autoBuildOverlayIfMissing)
                {
                    BuildOverlay();
                }
                else
                {
                    Debug.LogError("[ExtractionOverlayUI] 场景里没有绑定任何覆盖 UI 节点（根/读条面板/进度条/标题/双轴全为空），"
                                   + "静默自建画布的兜底已关闭（autoBuildOverlayIfMissing=false）。"
                                   + "请重新执行「Rouge/T5/② 搭建战斗场景 UI」或「Rouge/Phase 2.2/② 搭建开放地图场景」修复：" + name, this);
                }
            }

            ApplyStaticColors();
            HideChannelPanel();
            HideInterrupt();
        }

        private void OnEnable()
        {
            ExtractionPoint.ActiveChannelingChanged += HandleChannelingChanged;
            ExtractionPoint.ChannelInterrupted += HandleChannelInterrupted;
            ExtractionPoint.ChannelCompleted += HandleChannelCompleted;

            RunAxesController axes = RunAxesController.Active;
            if (axes != null)
            {
                BindAxes(axes);
            }
        }

        private void OnDisable()
        {
            ExtractionPoint.ActiveChannelingChanged -= HandleChannelingChanged;
            ExtractionPoint.ChannelInterrupted -= HandleChannelInterrupted;
            ExtractionPoint.ChannelCompleted -= HandleChannelCompleted;

            UnbindAxes();
            _lastPoint = null;
        }

        private void Update()
        {
            EnsureAxesBinding();
            RefreshChannelPanel();
            TickInterruptTimer();
        }

        // ───────────────────────────── 读条面板 ─────────────────────────────

        private void HandleChannelingChanged(ExtractionPoint point)
        {
            if (point == null)
            {
                HideChannelPanel();
                return;
            }

            if (channelPanel != null && !channelPanel.activeSelf)
            {
                channelPanel.SetActive(true);
            }

            _lastPoint = point;
            RefreshChannelPanel();
        }

        private void HandleChannelInterrupted(ExtractionPoint point, ExtractionInterruptReason reason)
        {
            HideChannelPanel();
            ShowInterrupt(reason);

            if (logOverlay)
            {
                Debug.Log("[ExtractionOverlayUI] 收到中断事件：" + ExtractionPoint.DescribeInterruptReason(reason));
            }
        }

        private void HandleChannelCompleted(ExtractionPoint point)
        {
            HideChannelPanel();
        }

        private void RefreshChannelPanel()
        {
            ExtractionPoint point = ExtractionPoint.CurrentChannelingPoint;

            if (point == null)
            {
                if (_lastPoint != null)
                {
                    _lastPoint = null;
                    HideChannelPanel();
                }

                return;
            }

            _lastPoint = point;

            if (channelPanel != null && !channelPanel.activeSelf)
            {
                channelPanel.SetActive(true);
            }

            float progress = Mathf.Clamp01(point.ChannelProgress);

            if (titleText != null)
            {
                titleText.text = point.ChannelTypeLabel;
            }

            if (hintText != null)
            {
                hintText.text = UIText.Format(ConfigUITexts.Common.Parenthesized, point.ChannelHint);
            }

            if (progressFill != null)
            {
                progressFill.fillAmount = progress;
                progressFill.color = point.IsQuickExtraction ? quickBarColor : normalBarColor;
            }

            if (progressText != null)
            {
                progressText.text = UIText.Format(progressFormat, Mathf.RoundToInt(progress * 100f));
            }

            if (countdownText != null)
            {
                countdownText.text = UIText.Format(countdownFormat, Mathf.Max(0f, point.ChannelRemaining));
            }
        }

        private void HideChannelPanel()
        {
            if (channelPanel != null && channelPanel.activeSelf)
            {
                channelPanel.SetActive(false);
            }
        }

        // ───────────────────────────── 中断红字 ─────────────────────────────

        private void ShowInterrupt(ExtractionInterruptReason reason)
        {
            if (interruptText != null)
            {
                interruptText.color = interruptColor;
                interruptText.text = appendInterruptReason
                    ? UIText.Format(
                        ConfigUITexts.Extraction.InterruptedWithReason,
                        ExtractionPoint.DescribeInterruptReason(reason))
                    : interruptMessageFormat;
            }

            if (interruptPanel != null)
            {
                interruptPanel.SetActive(true);
            }
            else if (interruptText != null)
            {
                interruptText.gameObject.SetActive(true);
            }

            _interruptHideAt = Time.unscaledTime + Mathf.Max(0.1f, interruptDisplaySeconds);
        }

        private void HideInterrupt()
        {
            _interruptHideAt = -1f;

            if (interruptPanel != null)
            {
                interruptPanel.SetActive(false);
            }
            else if (interruptText != null)
            {
                interruptText.gameObject.SetActive(false);
            }
        }

        private void TickInterruptTimer()
        {
            if (_interruptHideAt < 0f)
            {
                return;
            }

            if (Time.unscaledTime < _interruptHideAt)
            {
                return;
            }

            HideInterrupt();
        }

        // ───────────────────────────── 双轴状态 ─────────────────────────────

        private void EnsureAxesBinding()
        {
            RunAxesController axes = RunAxesController.Active;

            if (axes == null)
            {
                if (_boundAxes != null)
                {
                    UnbindAxes();
                }

                return;
            }

            if (!ReferenceEquals(axes, _boundAxes))
            {
                BindAxes(axes);
            }
        }

        private void BindAxes(RunAxesController axes)
        {
            if (axes == null)
            {
                return;
            }

            UnbindAxes();

            _boundAxes = axes;
            _boundAxes.AxesChanged += HandleAxesChanged;
            RefreshAxesText(_boundAxes.Corruption, _boundAxes.Sanity);
        }

        private void UnbindAxes()
        {
            if (_boundAxes == null)
            {
                return;
            }

            _boundAxes.AxesChanged -= HandleAxesChanged;
            _boundAxes = null;
        }

        private void HandleAxesChanged(int corruption, int sanity)
        {
            RefreshAxesText(corruption, sanity);
        }

        private void RefreshAxesText(int corruption, int sanity)
        {
            if (corruptionText != null)
            {
                corruptionText.text = UIText.Format(corruptionFormat, corruption);
                corruptionText.color = corruption >= dangerHigh ? dangerColor : safeColor;
            }

            if (sanityText != null)
            {
                sanityText.text = UIText.Format(sanityFormat, sanity);
                sanityText.color = sanity <= dangerLow ? dangerColor : safeColor;
            }
        }

        private void ApplyStaticColors()
        {
            if (interruptText != null)
            {
                interruptText.color = interruptColor;
            }
        }

        // ───────────────────────────── SortingOrder 保证 ─────────────────────────────

        /// <summary>
        /// 只调整「本组件自己的 Canvas」，绝不修改父级共享画布
        /// （战斗 UI 画布「背包与搜刮」排序 100，改它会连累背包 / 搜刮面板）。
        ///
        /// 迁移说明：Phase 2.3 起覆盖层并入主画布的 LayerOverlay（画布最后一个子节点），
        /// 自身没有 Canvas，渲染顺序由「同一画布内的层级顺序」保证 —— 这是预期形态，不再报错；
        /// 只有连父画布都找不到（挂成了孤立物体）才提示配置错误。
        /// </summary>
        private void EnsureSortingOrder()
        {
            if (!enforceSortingOrder)
            {
                return;
            }

            Canvas own = GetComponent<Canvas>();
            if (own != null)
            {
                // 嵌套在其它画布下时，必须开启 overrideSorting，自己的「排序顺序」才会生效。
                if (HasParentCanvas(own))
                {
                    own.overrideSorting = true;
                }

                if (own.sortingOrder < minSortingOrder)
                {
                    Debug.LogWarning("[ExtractionOverlayUI] 画布「排序顺序」=" + own.sortingOrder
                                     + " 低于 " + minSortingOrder + "，已提升到 " + fallbackSortingOrder
                                     + "（否则会被背包面板盖住）：" + own.name);
                    own.sortingOrder = fallbackSortingOrder;
                }

                return;
            }

            Canvas inherited = GetComponentInParent<Canvas>();
            if (inherited != null)
            {
                if (logOverlay)
                {
                    Debug.Log("[ExtractionOverlayUI] 已并入主画布「" + inherited.name
                              + "」，由同画布内的层级顺序（最后一个子节点 LayerOverlay）保证置顶：" + name);
                }

                return;
            }

            Debug.LogError("[ExtractionOverlayUI] 找不到任何 Canvas 父级，覆盖层无法参与 UI 渲染。"
                           + "请把本组件挂到战斗 UI 画布（背包与搜刮）的 LayerOverlay 下：" + name);
        }

        private static bool HasParentCanvas(Canvas canvas)
        {
            Transform parent = canvas.transform.parent;
            return parent != null && parent.GetComponentInParent<Canvas>() != null;
        }

        // ───────────────────────────── 自建兜底 UI ─────────────────────────────

        private bool NeedsAutoBuild()
        {
            return root == null && channelPanel == null && progressFill == null
                   && titleText == null && corruptionText == null;
        }

        private void BuildOverlay()
        {
            if (_built)
            {
                return;
            }

            _built = true;

            Canvas canvas = GetComponent<Canvas>();
            if (canvas == null)
            {
                canvas = gameObject.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = fallbackSortingOrder;

                // 自建画布若仍嵌在父画布下，只有 overrideSorting 才能让本画布的排序真正生效。
                if (HasParentCanvas(canvas))
                {
                    canvas.overrideSorting = true;
                }

                CanvasScaler scaler = gameObject.GetComponent<CanvasScaler>();
                if (scaler == null)
                {
                    scaler = gameObject.AddComponent<CanvasScaler>();
                }

                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.matchWidthOrHeight = 0.5f;

                if (gameObject.GetComponent<GraphicRaycaster>() == null)
                {
                    gameObject.AddComponent<GraphicRaycaster>();
                }
            }

            root = CreateRect("Root", transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            // ── 读条面板（顶部居中） ──
            channelPanel = CreateRect("ChannelPanel", root.transform,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f));
            RectTransform channelRect = channelPanel.GetComponent<RectTransform>();
            channelRect.anchoredPosition = new Vector2(0f, -28f);
            channelRect.sizeDelta = new Vector2(640f, 132f);

            Image backdrop = channelPanel.AddComponent<Image>();
            backdrop.color = new Color(0.03f, 0.04f, 0.06f, 0.62f);
            backdrop.raycastTarget = false;

            titleText = CreateText("Title", channelPanel.transform, 32, TextAlignmentOptions.Center,
                new Vector2(0f, -10f), new Vector2(620f, 42f), new Vector2(0.5f, 1f));
            titleText.fontStyle = FontStyles.Bold;

            hintText = CreateText("Hint", channelPanel.transform, 20, TextAlignmentOptions.Center,
                new Vector2(0f, -52f), new Vector2(620f, 30f), new Vector2(0.5f, 1f));
            hintText.color = new Color(0.8f, 0.84f, 0.88f, 1f);

            countdownText = CreateText("Countdown", channelPanel.transform, 22, TextAlignmentOptions.Center,
                new Vector2(0f, -82f), new Vector2(300f, 30f), new Vector2(0.5f, 1f));

            progressText = CreateText("Progress", channelPanel.transform, 20, TextAlignmentOptions.Center,
                new Vector2(0f, -110f), new Vector2(200f, 26f), new Vector2(0.5f, 1f));

            // ── 进度条（面板底部，左右各留 40） ──
            GameObject barRoot = CreateRect("ProgressBar", channelPanel.transform,
                new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f));
            RectTransform barRect = barRoot.GetComponent<RectTransform>();
            barRect.anchoredPosition = new Vector2(0f, 12f);
            barRect.sizeDelta = new Vector2(-80f, 12f);

            Image barBack = barRoot.AddComponent<Image>();
            barBack.color = new Color(0.15f, 0.16f, 0.19f, 0.95f);
            barBack.raycastTarget = false;

            GameObject fillObject = CreateRect("Fill", barRoot.transform, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
            RectTransform fillRect = fillObject.GetComponent<RectTransform>();
            fillRect.anchoredPosition = Vector2.zero;
            fillRect.sizeDelta = Vector2.zero;

            progressFill = fillObject.AddComponent<Image>();
            progressFill.color = normalBarColor;
            progressFill.raycastTarget = false;
            progressFill.type = Image.Type.Filled;
            progressFill.fillMethod = Image.FillMethod.Horizontal;
            progressFill.fillOrigin = 0;
            progressFill.fillAmount = 0f;

            // ── 中断红字（读条面板下方） ──
            interruptPanel = CreateRect("InterruptPanel", root.transform,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f));
            RectTransform interruptRect = interruptPanel.GetComponent<RectTransform>();
            interruptRect.anchoredPosition = new Vector2(0f, -176f);
            interruptRect.sizeDelta = new Vector2(720f, 48f);

            interruptText = interruptPanel.AddComponent<TextMeshProUGUI>();
            SetupText(interruptText, 34, TextAlignmentOptions.Center);
            interruptText.fontStyle = FontStyles.Bold;
            interruptText.color = interruptColor;
            interruptText.text = interruptMessageFormat;

            // ── 双轴状态（右上角常驻） ──
            GameObject axesRoot = CreateRect("Axes", root.transform,
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f));
            RectTransform axesRect = axesRoot.GetComponent<RectTransform>();
            axesRect.anchoredPosition = new Vector2(-24f, -24f);
            axesRect.sizeDelta = new Vector2(240f, 66f);

            corruptionText = CreateText("Corruption", axesRoot.transform, 20, TextAlignmentOptions.Right,
                new Vector2(-118f, -6f), new Vector2(236f, 28f), new Vector2(0.5f, 1f));
            corruptionText.text = UIText.Format(corruptionFormat, 0);

            sanityText = CreateText("Sanity", axesRoot.transform, 20, TextAlignmentOptions.Right,
                new Vector2(-118f, -38f), new Vector2(236f, 28f), new Vector2(0.5f, 1f));
            sanityText.text = UIText.Format(sanityFormat, 100);

            HideChannelPanel();
            HideInterrupt();

            if (logOverlay)
            {
                Debug.Log("[ExtractionOverlayUI] 已自动生成覆盖 UI（" + fallbackSortingOrder + " 层）。");
            }
        }

        private static GameObject CreateRect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax,
            Vector2 pivot, Vector2 anchoredPosition)
        {
            GameObject gameObject = new GameObject(name, typeof(RectTransform));
            RectTransform rect = gameObject.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = pivot;
            rect.anchoredPosition = anchoredPosition;
            rect.localScale = Vector3.one;
            return gameObject;
        }

        private static TextMeshProUGUI CreateText(string name, Transform parent, float fontSize,
            TextAlignmentOptions alignment, Vector2 anchoredPosition, Vector2 size, Vector2 pivot)
        {
            GameObject gameObject = CreateRect(name, parent,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), pivot, anchoredPosition);

            RectTransform rect = gameObject.GetComponent<RectTransform>();
            rect.sizeDelta = size;

            TextMeshProUGUI text = gameObject.AddComponent<TextMeshProUGUI>();
            SetupText(text, fontSize, alignment);
            return text;
        }

        private static void SetupText(TextMeshProUGUI text, float fontSize, TextAlignmentOptions alignment)
        {
            text.font = TMP_Settings.defaultFontAsset;
            text.fontSize = fontSize;
            text.alignment = alignment;
            text.color = Color.white;
            text.raycastTarget = false;
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Overflow;
        }

        // ───────────────────────────── 对外配置 ─────────────────────────────

        /// <summary>Task E 场景构建器一次性绑定所有关键引用（未传的参数保持原值）。</summary>
        public void Configure(GameObject rootObject, GameObject channel, Image fill, TextMeshProUGUI progress,
            TextMeshProUGUI countdown, TextMeshProUGUI title, TextMeshProUGUI hint, GameObject interrupt,
            TextMeshProUGUI interruptLabel, TextMeshProUGUI corruption, TextMeshProUGUI sanity)
        {
            if (rootObject != null)
            {
                root = rootObject;
            }

            if (channel != null)
            {
                channelPanel = channel;
            }

            if (fill != null)
            {
                progressFill = fill;
            }

            if (progress != null)
            {
                progressText = progress;
            }

            if (countdown != null)
            {
                countdownText = countdown;
            }

            if (title != null)
            {
                titleText = title;
            }

            if (hint != null)
            {
                hintText = hint;
            }

            if (interrupt != null)
            {
                interruptPanel = interrupt;
            }

            if (interruptLabel != null)
            {
                interruptText = interruptLabel;
            }

            if (corruption != null)
            {
                corruptionText = corruption;
            }

            if (sanity != null)
            {
                sanityText = sanity;
            }

            if (progressFill != null)
            {
                progressFill.type = Image.Type.Filled;
                progressFill.fillMethod = Image.FillMethod.Horizontal;
                progressFill.fillOrigin = 0;
            }

            HideChannelPanel();
            HideInterrupt();
        }

        /// <summary>整体显隐（调试 / 结算面板弹出时可关掉，避免遮挡）。</summary>
        public void SetVisible(bool visible)
        {
            if (root != null)
            {
                root.SetActive(visible);
            }
            else
            {
                gameObject.SetActive(visible);
            }
        }
    }
}
