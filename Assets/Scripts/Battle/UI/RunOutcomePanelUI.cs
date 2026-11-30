using System;
using System.Collections.Generic;
using System.Text;
using Rouge.Battle.Player;
using Rouge.Battle.Run;
using Rouge.Core.Data;
using Rouge.Save;
using Rouge.UI;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Rouge.Battle.UI
{
    /// <summary>
    /// ▸ 模块：RunOutcomePanelUI（独立终局结算面板）
    ///   是什么：监听 <see cref="RunOutcomeArbitrator.RunEnded"/>，一次性弹出全屏只读结算面板：
    ///           结局中文标题、带出 / 丢失物品清单、最终腐化与理智、经验结算、存档写入状态。
    ///
    ///   红线：面板上**只有「返回主菜单」一个按钮**，严禁出现「重新挑战 / 原地重开」。
    ///   结局判定与存档写入全部由 RunOutcomeArbitrator 完成，本组件只做展示，不参与任何结算逻辑。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RunOutcomePanelUI : MonoBehaviour
    {
        // ───────────────────────────── 序列化：面板引用 ─────────────────────────────

        [Header("面板根节点")]
        [Tooltip("全屏结算面板根节点（初始隐藏；若与本物体同物体则用 CanvasGroup 控制显隐）。")]
        [SerializeField] private GameObject root;

        [Tooltip("全屏结算遮罩（半透明底图）：仅在展开时拦截点击，收起后必须放行底层。")]
        [SerializeField] private Graphic backdropMask;

        [Header("标题与摘要")]
        [Tooltip("结局部落标题（常规撤离成功 / 阵亡 …）。")]
        [SerializeField] private TextMeshProUGUI titleText;

        [Tooltip("副标题：直接显示 RunEndReport.SummaryText。")]
        [SerializeField] private TextMeshProUGUI summaryText;

        [Header("物品清单")]
        [Tooltip("「带出物品」标题。")]
        [SerializeField] private TextMeshProUGUI extractedTitleText;

        [Tooltip("「带出物品」正文。")]
        [SerializeField] private TextMeshProUGUI extractedListText;

        [Tooltip("「丢失物品」标题。")]
        [SerializeField] private TextMeshProUGUI lostTitleText;

        [Tooltip("「丢失物品」正文。")]
        [SerializeField] private TextMeshProUGUI lostListText;

        [Header("数值结算")]
        [Tooltip("腐化 / 理智 / 经验 / 佣兵 / 存档位汇总文本。")]
        [SerializeField] private TextMeshProUGUI statsText;

        [Tooltip("存档写入状态文本。")]
        [SerializeField] private TextMeshProUGUI saveStatusText;

        [Header("返回主菜单")]
        [Tooltip("唯一的按钮：返回主菜单。")]
        [SerializeField] private Button mainMenuButton;

        [Tooltip("按钮文字。")]
        [SerializeField] private TextMeshProUGUI mainMenuButtonText;

        [Tooltip("主菜单场景名（Project Settings > Build Settings 里必须包含）。")]
        [SerializeField] private string mainMenuSceneName = "MainMenu";

        // ───────────────────────────── 序列化：文案与样式 ─────────────────────────────

        [Header("文案")]
        [SerializeField] private string emptyExtractedText = "（无）";
        [SerializeField] private string emptyLostText = "（无）";
        [SerializeField] private string extractedTitle = "带出物品";
        [SerializeField] private string lostTitle = "丢失物品";
        [SerializeField] private string returnButtonLabel = "返回主菜单";

        [Header("样式")]
        [Tooltip("撤离成功标题色。")]
        [SerializeField] private Color successColor = new Color(0.4f, 0.86f, 0.5f, 1f);

        [Tooltip("阵亡标题色。")]
        [SerializeField] private Color deathColor = new Color(0.95f, 0.32f, 0.32f, 1f);

        [Tooltip("疯狂标题色。")]
        [SerializeField] private Color insaneColor = new Color(0.7f, 0.52f, 1f, 1f);

        [Tooltip("篡夺标题色。")]
        [SerializeField] private Color usurpedColor = new Color(0.87f, 0.36f, 0.72f, 1f);

        [Tooltip("存档成功色。")]
        [SerializeField] private Color saveOkColor = new Color(0.55f, 0.86f, 0.6f, 1f);

        [Tooltip("存档失败色。")]
        [SerializeField] private Color saveFailColor = new Color(1f, 0.4f, 0.4f, 1f);

        // ───────────────────────────── 序列化：行为 ─────────────────────────────

        [Header("行为")]
        [Tooltip("弹出时禁用 JoannaPlayer（停止战斗输入）。")]
        [SerializeField] private bool suspendPlayerOnShow = true;

        [Tooltip("弹出时显示鼠标指针（本工程无其它代码改 Cursor，这里统一收口）。")]
        [SerializeField] private bool showCursorOnShow = true;

        [Tooltip("弹出时冻结时间（Time.timeScale = 0）。默认关闭：留一帧让终局特效播完。")]
        [SerializeField] private bool freezeTimeOnShow;

        [Tooltip("弹出时顺带隐藏撤离覆盖 UI（避免两层 HUD 叠在一起）。")]
        [SerializeField] private ExtractionOverlayUI extractionOverlay;

        [Header("物品名解析（可选）")]
        [Tooltip("把 SaveItemStack.itemId 解析成中文名用的物品定义表；留空时直接显示 itemId。\n" +
                 "Task E 的场景构建器可把 T5AssetBuilder 生成的 4 个 ItemDefinitionSO 绑进来。")]
        [SerializeField] private ItemDefinitionSO[] itemDefinitions = Array.Empty<ItemDefinitionSO>();

        [Header("自建兜底")]
        [Tooltip("没有绑定任何结算节点时，运行时自建一套最小可用的全屏结算 UI。\n" +
                 "已关闭：静默重建画布会让场景与预制体分叉，请用 Phase22 场景构建器重建，缺配置时报错而不是自建。")]
        [SerializeField] private bool autoBuildIfMissing;

        [Tooltip("自建画布的「排序顺序」：必须高于背包画布（100）与撤离覆盖层（220）。")]
        [SerializeField] private int outcomeSortingOrder = 240;

        [Header("调试")]
        [SerializeField] private bool logOutcome;

        // ───────────────────────────── 运行期状态 ─────────────────────────────

        private readonly Dictionary<string, ItemDefinitionSO> _itemLookup =
            new Dictionary<string, ItemDefinitionSO>(StringComparer.Ordinal);

        private RunOutcomeArbitrator _boundArbitrator;
        private RunEndReport _shownReport;
        private CanvasGroup _canvasGroup;
        private JoannaPlayer _suspendedPlayer;
        private bool _buttonWired;
        private bool _built;

        // ───────────────────────────── 公开属性 ─────────────────────────────

        /// <summary>结算面板是否正在显示。</summary>
        public bool IsShown
        {
            get
            {
                if (root != null && !ReferenceEquals(root, gameObject))
                {
                    return root.activeSelf;
                }

                return _canvasGroup != null && _canvasGroup.alpha > 0.99f;
            }
        }

        /// <summary>当前展示的结算报告。</summary>
        public RunEndReport ShownReport { get { return _shownReport; } }

        /// <summary>全屏遮罩的图形组件（探针用它断言「收起时不阻挡点击」）。</summary>
        public Graphic BackdropMask { get { return backdropMask; } }

        /// <summary>遮罩当前是否会吃掉射线（正常开局应为 false）。</summary>
        public bool IsBackdropBlocking { get { return backdropMask != null && backdropMask.raycastTarget; } }

        // ───────────────────────────── 生命周期 ─────────────────────────────

        private void Awake()
        {
            BuildItemLookup();

            if (NeedsAutoBuild())
            {
                if (autoBuildIfMissing)
                {
                    BuildPanel();
                }
                else
                {
                    Debug.LogError("[RunOutcomePanelUI] 场景里没有绑定任何结算节点（根节点 / 标题 / 物品清单 / 返回按钮全为空），"
                                   + "静默自建画布的兜底已关闭（autoBuildIfMissing=false）。"
                                   + "请运行「Rouge/Phase 2.2/② 搭建开放地图场景」重建终局结算层：" + name, this);
                }
            }

            ApplyStaticText();
            WireButton();
            SetShown(false);
        }

        private void OnEnable()
        {
            BindArbitrator();
        }

        private void OnDisable()
        {
            UnbindArbitrator();
        }

        private void Update()
        {
            if (_boundArbitrator == null)
            {
                BindArbitrator();
            }

            // 兜底：面板晚于结算创建（例如场景后加载）时，直接把最近一次报告补上。
            if (_shownReport == null && _boundArbitrator != null && _boundArbitrator.IsSettled)
            {
                RunEndReport report = _boundArbitrator.LastReport;
                if (report != null)
                {
                    ShowReport(report);
                }
            }
        }

        // ───────────────────────────── 仲裁绑定 ─────────────────────────────

        private void BindArbitrator()
        {
            RunOutcomeArbitrator arbitrator = RunOutcomeArbitrator.Active;
            if (arbitrator == null || ReferenceEquals(arbitrator, _boundArbitrator))
            {
                return;
            }

            UnbindArbitrator();
            _boundArbitrator = arbitrator;
            _boundArbitrator.RunEnded += HandleRunEnded;

            if (arbitrator.IsSettled && arbitrator.LastReport != null)
            {
                ShowReport(arbitrator.LastReport);
            }
        }

        private void UnbindArbitrator()
        {
            if (_boundArbitrator == null)
            {
                return;
            }

            _boundArbitrator.RunEnded -= HandleRunEnded;
            _boundArbitrator = null;
        }

        private void HandleRunEnded(RunEndReport report)
        {
            if (report == null)
            {
                Debug.LogWarning("[RunOutcomePanelUI] 收到空结算报告，忽略：" + name);
                return;
            }

            ShowReport(report);
        }

        // ───────────────────────────── 展示 ─────────────────────────────

        /// <summary>展示一份终局报告（重复调用只更新内容）。</summary>
        public void ShowReport(RunEndReport report)
        {
            if (report == null)
            {
                return;
            }

            if (_shownReport != null && ReferenceEquals(_shownReport, report))
            {
                SetShown(true);
                return;
            }

            _shownReport = report;

            ApplyTitle(report);
            ApplyItems(report);
            ApplyStats(report);
            ApplySaveStatus(report);

            // 先收掉战斗模态（背包 / 搜刮），再铺全屏结算层：
            // 否则结算层会压在一个仍然打开的面板上，返回栈与 Esc 语义都会乱。
            CloseBattleModals();

            PreparePlayerContext();
            SetShown(true);

            if (logOutcome)
            {
                Debug.Log("[RunOutcomePanelUI] 弹出结算：" + DescribeReason(report.Reason)
                          + "，带出 " + CountOf(report.ExtractedItems) + " 件 / 丢失 "
                          + CountOf(report.LostItems) + " 件，存档=" + report.SaveSucceeded + "。");
            }
        }

        /// <summary>隐藏面板（只在调试 / 测试里用；正常流程本局已结束）。</summary>
        public void Hide()
        {
            SetShown(false);
        }

        /// <summary>
        /// 收起战斗模态面板。优先走 BattleLootUICoordinator（它持有本场景的 UIRouter，
        /// 关闭会正常触发 BattleUIModalTracker / 玩家输入恢复）；场景里没有协调器时
        /// 退化为按分组直接关面板，避免结算层和背包/搜刮叠在一起。
        /// </summary>
        private void CloseBattleModals()
        {
            BattleLootUICoordinator coordinator = FindObjectOfType<BattleLootUICoordinator>();
            if (coordinator != null)
            {
                coordinator.CloseAll();
                return;
            }

            UIPanel[] panels = FindObjectsOfType<UIPanel>(true);
            for (int i = 0; i < panels.Length; i++)
            {
                UIPanel panel = panels[i];
                if (panel == null || !panel.IsOpen) continue;
                if (panel.PanelGroup != UIPanelGroup.BattleModal) continue;
                panel.Close();
            }
        }

        private void ApplyTitle(RunEndReport report)
        {
            if (titleText == null)
            {
                return;
            }

            titleText.text = DescribeReason(report.Reason);

            switch (report.Reason)
            {
                case RunEndReason.ExtractedNormal:
                case RunEndReason.ExtractedQuick:
                    titleText.color = successColor;
                    break;
                case RunEndReason.TrueDeath:
                    titleText.color = deathColor;
                    break;
                case RunEndReason.Insane:
                    titleText.color = insaneColor;
                    break;
                case RunEndReason.Usurped:
                    titleText.color = usurpedColor;
                    break;
                default:
                    titleText.color = Color.white;
                    break;
            }

            if (summaryText != null)
            {
                summaryText.text = string.IsNullOrEmpty(report.SummaryText) ? string.Empty : report.SummaryText;
            }
        }

        private void ApplyItems(RunEndReport report)
        {
            if (extractedTitleText != null)
            {
                extractedTitleText.text = extractedTitle + "（" + CountOf(report.ExtractedItems) + " 件）";
            }

            if (lostTitleText != null)
            {
                lostTitleText.text = lostTitle + "（" + CountOf(report.LostItems) + " 件）";
            }

            if (extractedListText != null)
            {
                extractedListText.text = BuildItemList(report.ExtractedItems, emptyExtractedText);
            }

            if (lostListText != null)
            {
                lostListText.text = BuildItemList(report.LostItems, emptyLostText);
            }
        }

        private void ApplyStats(RunEndReport report)
        {
            if (statsText == null)
            {
                return;
            }

            var builder = new StringBuilder(160);
            builder.Append("最终腐化：").Append(report.FinalCorruption).Append(" / 100");
            builder.Append("      最终理智：").Append(report.FinalSanity).Append(" / 100");
            builder.Append('\n');
            builder.Append("本局结算经验：+").Append(Mathf.Max(0, report.GainedExpApplied));

            if (!string.IsNullOrEmpty(report.MercenaryId))
            {
                builder.Append("      佣兵：").Append(report.MercenaryId);
            }

            if (report.SlotIndex >= 0)
            {
                builder.Append("      存档位：").Append(report.SlotIndex + 1);
            }

            statsText.text = builder.ToString();
            statsText.color = new Color(0.86f, 0.9f, 0.93f, 1f);
        }

        private void ApplySaveStatus(RunEndReport report)
        {
            if (saveStatusText == null)
            {
                return;
            }

            bool ok = report.SaveSucceeded;
            saveStatusText.text = ok ? "存档：已写入" : "存档：写入失败（请检查存档目录）";
            saveStatusText.color = ok ? saveOkColor : saveFailColor;
        }

        private string BuildItemList(IReadOnlyList<SaveItemStack> items, string emptyText)
        {
            if (items == null || items.Count == 0)
            {
                return emptyText;
            }

            var builder = new StringBuilder(items.Count * 24);
            for (int i = 0; i < items.Count; i++)
            {
                SaveItemStack stack = items[i];
                if (stack == null || stack.IsEmpty())
                {
                    continue;
                }

                if (builder.Length > 0)
                {
                    builder.Append('\n');
                }

                builder.Append("· ").Append(ResolveItemName(stack.itemId));
                builder.Append(' ').Append(ItemDisplayUtility.BuildCountText(stack.count));
                builder.Append("  [").Append(DescribePlacement(stack.placement)).Append(']');
            }

            return builder.Length == 0 ? emptyText : builder.ToString();
        }

        private string ResolveItemName(string itemId)
        {
            if (string.IsNullOrEmpty(itemId))
            {
                return "未知物品";
            }

            ItemDefinitionSO definition;
            if (_itemLookup.TryGetValue(itemId, out definition) && definition != null)
            {
                return ItemDisplayUtility.GetDisplayName(definition);
            }

            return itemId;
        }

        private static string DescribePlacement(ItemPlacement placement)
        {
            switch (placement)
            {
                case ItemPlacement.SafePocket:
                    return "安全格";
                case ItemPlacement.CarrySlot:
                    return "随身槽";
                default:
                    return "背包";
            }
        }

        private void PreparePlayerContext()
        {
            if (suspendPlayerOnShow)
            {
                if (_suspendedPlayer == null)
                {
                    _suspendedPlayer = FindObjectOfType<JoannaPlayer>();
                }

                if (_suspendedPlayer != null && _suspendedPlayer.enabled)
                {
                    _suspendedPlayer.enabled = false;
                }
            }

            if (showCursorOnShow)
            {
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
            }

            if (freezeTimeOnShow)
            {
                Time.timeScale = 0f;
            }

            if (extractionOverlay == null)
            {
                // 构建器执行顺序可能是「先结算层、后战斗 UI 画布」，这里惰性补一次绑定。
                extractionOverlay = FindObjectOfType<ExtractionOverlayUI>();
            }

            if (extractionOverlay != null)
            {
                extractionOverlay.SetVisible(false);
            }
        }

        // ───────────────────────────── 显隐 ─────────────────────────────

        private void SetShown(bool shown)
        {
            // 遮罩的射线检测目标只在展开时打开：
            // 收起后即使终局结算面板画布常驻 active，也不能吃掉底下的点击（原诊断报告的 A-1 点击黑洞）。
            if (backdropMask != null)
            {
                backdropMask.raycastTarget = shown;
            }

            if (root != null && !ReferenceEquals(root, gameObject))
            {
                root.SetActive(shown);
                return;
            }

            if (_canvasGroup == null)
            {
                _canvasGroup = GetComponent<CanvasGroup>();
                if (_canvasGroup == null)
                {
                    _canvasGroup = gameObject.AddComponent<CanvasGroup>();
                }
            }

            _canvasGroup.alpha = shown ? 1f : 0f;
            _canvasGroup.interactable = shown;
            _canvasGroup.blocksRaycasts = shown;
        }

        // ───────────────────────────── 返回主菜单 ─────────────────────────────

        private void WireButton()
        {
            // 只在运行时挂监听，避免场景构建器在编辑期把 onClick 序列化进场景、运行时重复触发。
            if (!Application.isPlaying)
            {
                return;
            }

            if (_buttonWired || mainMenuButton == null)
            {
                return;
            }

            _buttonWired = true;
            mainMenuButton.onClick.AddListener(ReturnToMainMenu);
        }

        /// <summary>唯一出口：返回主菜单（绝不原地重开）。</summary>
        public void ReturnToMainMenu()
        {
            // 先无条件恢复时间缩放：即使场景校验失败 / 抛异常，也不能把游戏永久冻在 timeScale=0。
            Time.timeScale = 1f;

            string sceneName = string.IsNullOrEmpty(mainMenuSceneName) ? "MainMenu" : mainMenuSceneName;

            if (logOutcome)
            {
                Debug.Log("[RunOutcomePanelUI] 返回主菜单：" + sceneName);
            }

            try
            {
                if (!Application.CanStreamedLevelBeLoaded(sceneName))
                {
                    Debug.LogError("[RunOutcomePanelUI] 场景未加入 Build Settings，无法加载：" + sceneName);
                    return;
                }

                SceneManager.LoadScene(sceneName, LoadSceneMode.Single);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        // ───────────────────────────── 中文名称 ─────────────────────────────

        /// <summary>终局原因 → 中文标题。</summary>
        public static string DescribeReason(RunEndReason reason)
        {
            switch (reason)
            {
                case RunEndReason.ExtractedNormal:
                    return "常规撤离成功";
                case RunEndReason.ExtractedQuick:
                    return "快速撤离成功";
                case RunEndReason.TrueDeath:
                    return "阵亡（真死亡）";
                case RunEndReason.Insane:
                    return "理智崩溃（疯狂）";
                case RunEndReason.Usurped:
                    return "腐化篡夺";
                default:
                    return "本局结束";
            }
        }

        private static int CountOf(IReadOnlyList<SaveItemStack> items)
        {
            if (items == null)
            {
                return 0;
            }

            int total = 0;
            for (int i = 0; i < items.Count; i++)
            {
                SaveItemStack stack = items[i];
                if (stack != null && !stack.IsEmpty())
                {
                    total++;
                }
            }

            return total;
        }

        // ───────────────────────────── 物品名解析表 ─────────────────────────────

        private void BuildItemLookup()
        {
            _itemLookup.Clear();

            if (itemDefinitions == null)
            {
                return;
            }

            for (int i = 0; i < itemDefinitions.Length; i++)
            {
                ItemDefinitionSO definition = itemDefinitions[i];
                if (definition == null || string.IsNullOrEmpty(definition.Id))
                {
                    continue;
                }

                _itemLookup[definition.Id] = definition;
            }
        }

        // ───────────────────────────── 自建兜底面板 ─────────────────────────────

        private bool NeedsAutoBuild()
        {
            return root == null && titleText == null && extractedListText == null && mainMenuButton == null;
        }

        private void BuildPanel()
        {
            if (_built)
            {
                return;
            }

            _built = true;

            Canvas parentCanvas = GetComponentInParent<Canvas>();
            bool nestedUnderParent = parentCanvas != null && parentCanvas.gameObject != gameObject;

            Canvas ownCanvas = GetComponent<Canvas>();
            if (ownCanvas == null && !nestedUnderParent)
            {
                Canvas createdCanvas = gameObject.AddComponent<Canvas>();
                createdCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
                createdCanvas.sortingOrder = outcomeSortingOrder;

                CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.matchWidthOrHeight = 0.5f;

                if (gameObject.GetComponent<GraphicRaycaster>() == null)
                {
                    gameObject.AddComponent<GraphicRaycaster>();
                }
            }
            else if (ownCanvas != null && ownCanvas.sortingOrder < outcomeSortingOrder)
            {
                // 只抬升自己的画布，绝不触碰父级共享画布。
                ownCanvas.sortingOrder = outcomeSortingOrder;
            }

            root = CreateRect("OutcomeRoot", transform, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero);
            RectTransform rootRect = root.GetComponent<RectTransform>();
            rootRect.anchoredPosition = Vector2.zero;
            rootRect.sizeDelta = Vector2.zero;

            if (nestedUnderParent)
            {
                // 组件挂在父画布（如战斗 UI 画布）下时，给结算根节点加一层独立嵌套画布：
                // overrideSorting 让本面板自己的「排序顺序」生效，且不修改父级共享画布的排序。
                Canvas rootCanvas = root.AddComponent<Canvas>();
                rootCanvas.overrideSorting = true;
                rootCanvas.sortingOrder = outcomeSortingOrder;

                if (root.GetComponent<GraphicRaycaster>() == null)
                {
                    root.AddComponent<GraphicRaycaster>();
                }
            }

            Image backdrop = root.AddComponent<Image>();
            backdrop.color = new Color(0.015f, 0.018f, 0.025f, 0.94f);
            backdrop.raycastTarget = true;
            backdropMask = backdrop;

            GameObject panel = CreateRect("Panel", root.transform,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero);
            RectTransform panelRect = panel.GetComponent<RectTransform>();
            panelRect.sizeDelta = new Vector2(1180f, 780f);

            Image panelImage = panel.AddComponent<Image>();
            panelImage.color = new Color(0.06f, 0.07f, 0.09f, 0.98f);
            panelImage.raycastTarget = true;

            // 标题
            titleText = CreateText("Title", panel.transform, 54, TextAlignmentOptions.Center,
                new Vector2(0.5f, 1f), new Vector2(0f, -54f), new Vector2(1100f, 72f));
            titleText.fontStyle = FontStyles.Bold;

            // 摘要
            summaryText = CreateText("Summary", panel.transform, 22, TextAlignmentOptions.TopLeft,
                new Vector2(0.5f, 1f), new Vector2(0f, -132f), new Vector2(1080f, 70f));
            summaryText.color = new Color(0.82f, 0.86f, 0.9f, 1f);
            summaryText.enableWordWrapping = true;

            // 带出物品
            extractedTitleText = CreateText("ExtractedTitle", panel.transform, 26, TextAlignmentOptions.Left,
                new Vector2(0f, 1f), new Vector2(120f, -214f), new Vector2(420f, 34f));
            extractedTitleText.fontStyle = FontStyles.Bold;
            extractedTitleText.color = successColor;

            extractedListText = CreateText("ExtractedList", panel.transform, 20, TextAlignmentOptions.TopLeft,
                new Vector2(0f, 1f), new Vector2(120f, -252f), new Vector2(460f, 380f));
            extractedListText.enableWordWrapping = true;

            // 丢失物品
            lostTitleText = CreateText("LostTitle", panel.transform, 26, TextAlignmentOptions.Left,
                new Vector2(1f, 1f), new Vector2(-120f, -214f), new Vector2(420f, 34f));
            lostTitleText.fontStyle = FontStyles.Bold;
            lostTitleText.color = deathColor;

            lostListText = CreateText("LostList", panel.transform, 20, TextAlignmentOptions.TopLeft,
                new Vector2(1f, 1f), new Vector2(-120f, -252f), new Vector2(460f, 380f));
            lostListText.enableWordWrapping = true;

            // 数值
            statsText = CreateText("Stats", panel.transform, 20, TextAlignmentOptions.BottomLeft,
                new Vector2(0f, 0f), new Vector2(120f, 96f), new Vector2(700f, 60f));

            saveStatusText = CreateText("SaveStatus", panel.transform, 20, TextAlignmentOptions.BottomLeft,
                new Vector2(0f, 0f), new Vector2(120f, 56f), new Vector2(700f, 30f));

            // 唯一按钮
            GameObject buttonObject = CreateRect("ReturnButton", panel.transform,
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-120f, 40f));
            RectTransform buttonRect = buttonObject.GetComponent<RectTransform>();
            buttonRect.sizeDelta = new Vector2(300f, 66f);

            Image buttonImage = buttonObject.AddComponent<Image>();
            buttonImage.color = new Color(0.24f, 0.3f, 0.38f, 1f);

            mainMenuButton = buttonObject.AddComponent<Button>();
            mainMenuButton.targetGraphic = buttonImage;

            mainMenuButtonText = CreateText("Label", buttonObject.transform, 24, TextAlignmentOptions.Center,
                new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(280f, 40f));
            mainMenuButtonText.fontStyle = FontStyles.Bold;
            mainMenuButtonText.text = returnButtonLabel;

            WireButton();

            if (logOutcome)
            {
                Debug.Log("[RunOutcomePanelUI] 已自动生成结算面板。");
            }
        }

        private void ApplyStaticText()
        {
            if (mainMenuButtonText != null)
            {
                mainMenuButtonText.text = returnButtonLabel;
            }

            if (extractedTitleText != null && string.IsNullOrEmpty(extractedTitleText.text))
            {
                extractedTitleText.text = extractedTitle;
            }

            if (lostTitleText != null && string.IsNullOrEmpty(lostTitleText.text))
            {
                lostTitleText.text = lostTitle;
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
            TextAlignmentOptions alignment, Vector2 anchor, Vector2 anchoredPosition, Vector2 size)
        {
            GameObject gameObject = CreateRect(name, parent, anchor, anchor,
                new Vector2(anchor.x, anchor.y), anchoredPosition);

            RectTransform rect = gameObject.GetComponent<RectTransform>();
            rect.sizeDelta = size;

            TextMeshProUGUI text = gameObject.AddComponent<TextMeshProUGUI>();
            text.font = TMP_Settings.defaultFontAsset;
            text.fontSize = fontSize;
            text.alignment = alignment;
            text.color = Color.white;
            text.raycastTarget = false;
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Overflow;
            return text;
        }

        // ───────────────────────────── 对外配置 ─────────────────────────────

        /// <summary>Task E 场景构建器一次性绑定关键引用（未传参数保持原值）。</summary>
        public void Configure(GameObject rootObject, TextMeshProUGUI title, TextMeshProUGUI summary,
            TextMeshProUGUI extractedTitleLabel, TextMeshProUGUI extractedList,
            TextMeshProUGUI lostTitleLabel, TextMeshProUGUI lostList,
            TextMeshProUGUI stats, TextMeshProUGUI saveStatus,
            Button returnButton, TextMeshProUGUI returnButtonLabel, string mainMenuScene,
            Graphic backdropMaskGraphic = null)
        {
            if (rootObject != null)
            {
                root = rootObject;
            }

            if (backdropMaskGraphic != null)
            {
                backdropMask = backdropMaskGraphic;
            }

            if (title != null)
            {
                titleText = title;
            }

            if (summary != null)
            {
                summaryText = summary;
            }

            if (extractedTitleLabel != null)
            {
                extractedTitleText = extractedTitleLabel;
            }

            if (extractedList != null)
            {
                extractedListText = extractedList;
            }

            if (lostTitleLabel != null)
            {
                lostTitleText = lostTitleLabel;
            }

            if (lostList != null)
            {
                lostListText = lostList;
            }

            if (stats != null)
            {
                statsText = stats;
            }

            if (saveStatus != null)
            {
                saveStatusText = saveStatus;
            }

            if (returnButton != null)
            {
                mainMenuButton = returnButton;
            }

            if (returnButtonLabel != null)
            {
                mainMenuButtonText = returnButtonLabel;
            }

            if (!string.IsNullOrEmpty(mainMenuScene))
            {
                mainMenuSceneName = mainMenuScene;
            }

            ApplyStaticText();
            WireButton();
            SetShown(false);
        }

        /// <summary>场景构建器用：注入物品定义表，把 itemId 解析成中文名。</summary>
        public void ConfigureItemDefinitions(ItemDefinitionSO[] definitions)
        {
            itemDefinitions = definitions ?? Array.Empty<ItemDefinitionSO>();
            BuildItemLookup();
        }
    }
}
