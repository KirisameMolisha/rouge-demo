using System;
using System.Collections;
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
    ///   红线：面板上**只有「返回据点 / 返回主菜单」一个按钮**，严禁出现「重新挑战 / 原地重开」。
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

        [Header("物品清单滚动")]
        [Tooltip("「带出物品」清单的滚动容器（可选）。留空时运行时会自动把清单文本包进 Viewport + ScrollRect + ContentSizeFitter；\n" +
                 "场景构建器也可以直接绑一个带 Viewport / Content 的 ScrollRect，本组件会复用 Content 上的 TextMeshProUGUI。")]
        [SerializeField] private ScrollRect extractedScrollRect;

        [Tooltip("「丢失物品」清单的滚动容器（可选），规则同上。")]
        [SerializeField] private ScrollRect lostScrollRect;

        [Tooltip("清单文本没有绑定 ScrollRect 时，运行时自动补一层滚动容器（只在运行时加组件，不改场景 / 预制体资产）。")]
        [SerializeField] private bool autoCreateListScroll = true;

        [Tooltip("鼠标滚轮滚动灵敏度（像素 / 滚轮单位）。")]
        [SerializeField] private float listScrollSensitivity = 32f;

        [Header("数值结算")]
        [Tooltip("腐化 / 理智 / 经验 / 佣兵 / 存档位汇总文本。")]
        [SerializeField] private TextMeshProUGUI statsText;

        [Tooltip("存档写入状态文本。")]
        [SerializeField] private TextMeshProUGUI saveStatusText;

        [Header("返回（据点 / 主菜单）")]
        [Tooltip("唯一的按钮：返回据点（场景缺失时回退主菜单）。")]
        [SerializeField] private Button mainMenuButton;

        [Tooltip("按钮文字。")]
        [SerializeField] private TextMeshProUGUI mainMenuButtonText;

        [Tooltip("据点场景名（M4 起为战斗的默认出口；Project Settings > Build Settings 里必须包含，否则自动回退主菜单）。")]
        [SerializeField] private string hubSceneName = RunSessionContext.HubSceneName;

        [Tooltip("主菜单场景名（Project Settings > Build Settings 里必须包含）。")]
        [SerializeField] private string mainMenuSceneName = "MainMenu";

        // ───────────────────────────── 序列化：文案与样式 ─────────────────────────────

        [Header("文案")]
        [SerializeField] private string emptyExtractedText = ConfigUITexts.Outcome.EmptyItem;
        [SerializeField] private string emptyLostText = ConfigUITexts.Outcome.EmptyItem;
        [SerializeField] private string extractedTitle = ConfigUITexts.Outcome.ExtractedTitle;
        [SerializeField] private string lostTitle = ConfigUITexts.Outcome.LostTitle;
        [SerializeField] private string returnButtonLabel = ConfigUITexts.Outcome.ReturnMenu;
        [Tooltip("据点可加载时使用的按钮文字（M4-Wave1-B1）。")]
        [SerializeField] private string hubReturnButtonLabel = ConfigUITexts.Outcome.ReturnHub;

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

        [Tooltip("主动放弃标题色（RunEndReason.Abandoned = 5，与 M3-T4 的枚举扩展对齐）。")]
        [SerializeField] private Color abandonedColor = new Color(0.86f, 0.72f, 0.45f, 1f);

        // ───────────────────────────── 序列化：行为 ─────────────────────────────

        [Header("行为")]
        [Tooltip("弹出时禁用 JoannaPlayer（停止战斗输入）。")]
        [SerializeField] private bool suspendPlayerOnShow = true;

        [Tooltip("弹出时显示鼠标指针（本工程无其它代码改 Cursor，这里统一收口）。")]
        [SerializeField] private bool showCursorOnShow = true;

        [Tooltip("弹出时冻结战斗时间（走 BattleTimeScaleLock 引用计数锁，可延迟 freezeDelayFrames 帧）。\n" +
                 "终局面板是只读终局界面，默认冻结；旧场景把该字段序列化成 false（引入时间锁之前的默认值），" +
                 "Awake 会把它升级为 true，否则新逻辑在既有关卡里永远不生效。")]
        [SerializeField] private bool freezeTimeOnShow = true;

        [Tooltip("冻结前等待的帧数：默认留 1 帧让终局特效 / 受击反馈收尾；0 = 弹出当帧立即冻结。")]
        [SerializeField] private int freezeDelayFrames = 1;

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

        /// <summary>RunEndReason.Abandoned 的数值（M3-T4 落地该枚举前的兼容口，落地后仍等价）。</summary>
        private const int AbandonedReasonValue = 5;

        private readonly List<ScrollRect> _listScrolls = new List<ScrollRect>(2);
        private bool _listsScrollEnsured;
        private bool _loadedItemScanDone;
        private Coroutine _scrollResetRoutine;
        private bool _registeredAsModal;
        private bool _timeFrozen;
        private int _freezeAtFrame = -1;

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

        /// <summary>「带出物品」清单的滚动容器（场景绑定或运行时自动补齐，可能为 null）。</summary>
        public ScrollRect ExtractedListScroll { get { return extractedScrollRect; } }

        /// <summary>「丢失物品」清单的滚动容器（场景绑定或运行时自动补齐，可能为 null）。</summary>
        public ScrollRect LostListScroll { get { return lostScrollRect; } }

        /// <summary>本面板当前是否持有 BattleTimeScaleLock（供终局暂停探针断言）。</summary>
        public bool IsTimeFrozen { get { return _timeFrozen; } }

        /// <summary>据点场景名（可在运行时替换；空串表示禁用据点出口）。</summary>
        public string HubSceneName
        {
            get { return hubSceneName; }
            set { hubSceneName = value; }
        }

        /// <summary>据点场景是否可加载（已加入 Build Settings）。</summary>
        public bool CanReturnToHub
        {
            get
            {
                return !string.IsNullOrEmpty(hubSceneName)
                       && Application.CanStreamedLevelBeLoaded(hubSceneName);
            }
        }

        /// <summary>本次点击返回时会实际加载的场景名：据点优先，缺失时回退主菜单。</summary>
        public string ResolveReturnSceneName()
        {
            if (CanReturnToHub)
            {
                return hubSceneName;
            }

            return string.IsNullOrEmpty(mainMenuSceneName) ? "MainMenu" : mainMenuSceneName;
        }

        // ───────────────────────────── 生命周期 ─────────────────────────────

        private void Awake()
        {
            UpgradeLegacySerializedDefaults();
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

            EnsureListScrolling();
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
            UnregisterAsBattleModal();
            ReleaseTimeFreeze();
        }

        /// <summary>
        /// 旧场景兼容：battle.unity / battle_test.unity 里 freezeTimeOnShow 序列化为 false，
        /// 那是「终局不冻结」时代的默认值，不代表当前设计意图。M3-T6 把终局改为弹出即冻结后，
        /// 只能在运行时把历史 false 升级为 true（任务写域禁止直接改场景资产）。
        /// </summary>
        private void UpgradeLegacySerializedDefaults()
        {
            if (freezeTimeOnShow)
            {
                return;
            }

            freezeTimeOnShow = true;
            if (logOutcome)
            {
                Debug.LogWarning("[RunOutcomePanelUI] 旧场景的 freezeTimeOnShow=false 已按 M3-T6 新默认升级为 true：" + name);
            }
        }

        private void Update()
        {
            TickScheduledTimeFreeze();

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
            titleText.color = ResolveTitleColor(report.Reason);

            if (summaryText != null)
            {
                summaryText.text = string.IsNullOrEmpty(report.SummaryText) ? string.Empty : report.SummaryText;
            }
        }

        private Color ResolveTitleColor(RunEndReason reason)
        {
            // M3-T4 会给 RunEndReason 补 Abandoned = 5；这里按数值判断，
            // 避免与尚未提交的枚举成员互相卡编译（枚举落地后该分支自动等价，无需再改）。
            if ((int)reason == AbandonedReasonValue)
            {
                return abandonedColor;
            }

            switch (reason)
            {
                case RunEndReason.ExtractedNormal:
                case RunEndReason.ExtractedQuick:
                    return successColor;
                case RunEndReason.TrueDeath:
                    return deathColor;
                case RunEndReason.Insane:
                    return insaneColor;
                case RunEndReason.Usurped:
                    return usurpedColor;
                default:
                    return Color.white;
            }
        }

        private void ApplyItems(RunEndReport report)
        {
            if (extractedTitleText != null)
            {
                extractedTitleText.text = extractedTitle
                    + UIText.Format(ConfigUITexts.Outcome.TitleCountSuffix, CountOf(report.ExtractedItems));
            }

            if (lostTitleText != null)
            {
                lostTitleText.text = lostTitle
                    + UIText.Format(ConfigUITexts.Outcome.TitleCountSuffix, CountOf(report.LostItems));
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
            builder.Append(UIText.Format(
                ConfigUITexts.Outcome.StatsCorruptionSanityFormat,
                report.FinalCorruption,
                report.FinalSanity));
            builder.Append('\n');
            builder.Append(UIText.Format(
                ConfigUITexts.Outcome.StatExp,
                Mathf.Max(0, report.GainedExpApplied)));

            if (!string.IsNullOrEmpty(report.MercenaryId))
            {
                builder.Append(UIText.Format(ConfigUITexts.Outcome.StatMercenary, report.MercenaryId));
            }

            if (report.SlotIndex >= 0)
            {
                builder.Append(UIText.Format(ConfigUITexts.Outcome.StatSlot, report.SlotIndex + 1));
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
            saveStatusText.text = ok
                ? ConfigUITexts.Outcome.SaveOk
                : ConfigUITexts.Outcome.SaveFailed;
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

                builder.Append(UIText.Format(
                    ConfigUITexts.Outcome.ItemLineFormat,
                    ResolveItemName(stack.itemId),
                    ItemDisplayUtility.BuildCountText(stack.count),
                    DescribePlacement(stack.placement)));
            }

            return builder.Length == 0 ? emptyText : builder.ToString();
        }

        private string ResolveItemName(string itemId)
        {
            if (string.IsNullOrEmpty(itemId))
            {
                return ConfigUITexts.Item.Unknown;
            }

            ItemDefinitionSO definition;
            if (_itemLookup.TryGetValue(itemId, out definition) && definition != null)
            {
                return ItemDisplayUtility.GetDisplayName(definition);
            }

            // 兜底：场景没绑定义表、或定义表条目不全时，从「已加载 / Resources 已持有」的 ItemDefinitionSO
            // 里补一张索引（场景若序列化引用了这些资产，它们一定在内存里）。只补一次，避免逐件扫描。
            ScanLoadedItemDefinitions();
            if (_itemLookup.TryGetValue(itemId, out definition) && definition != null)
            {
                return ItemDisplayUtility.GetDisplayName(definition);
            }

            // 最后再放一次大小写不敏感匹配，兼容旧存档写进来的历史大小写。
            foreach (KeyValuePair<string, ItemDefinitionSO> pair in _itemLookup)
            {
                if (pair.Value != null && string.Equals(pair.Key, itemId, StringComparison.OrdinalIgnoreCase))
                {
                    return ItemDisplayUtility.GetDisplayName(pair.Value);
                }
            }

            if (logOutcome)
            {
                Debug.LogWarning("[RunOutcomePanelUI] 物品名未命中（itemId=" + itemId + "），回退直接显示 id：" + name);
            }

            // 保底：宁可显示原始 id 也不显示「未知物品」，方便定位缺失的定义。
            return itemId;
        }

        /// <summary>扫描运行时已加载的 ItemDefinitionSO（含 Resources 与场景序列化引用），补齐 id / 资产名别名。</summary>
        private void ScanLoadedItemDefinitions()
        {
            if (_loadedItemScanDone)
            {
                return;
            }

            _loadedItemScanDone = true;

            ItemDefinitionSO[] loaded = Resources.FindObjectsOfTypeAll<ItemDefinitionSO>();
            for (int i = 0; i < loaded.Length; i++)
            {
                ItemDefinitionSO definition = loaded[i];
                if (definition == null || string.IsNullOrEmpty(definition.Id))
                {
                    continue;
                }

                AddItemAlias(definition.Id, definition);
                AddItemAlias(definition.name, definition);
            }
        }

        private void AddItemAlias(string key, ItemDefinitionSO definition)
        {
            if (string.IsNullOrEmpty(key) || definition == null || _itemLookup.ContainsKey(key))
            {
                return;
            }

            _itemLookup[key] = definition;
        }

        private static string DescribePlacement(ItemPlacement placement)
        {
            switch (placement)
            {
                case ItemPlacement.SafePocket:
                    return ConfigUITexts.Outcome.PlacementSafe;
                case ItemPlacement.CarrySlot:
                    return ConfigUITexts.Outcome.PlacementCarry;
                default:
                    return ConfigUITexts.Outcome.PlacementBag;
            }
        }

        private void PreparePlayerContext()
        {
            if (suspendPlayerOnShow)
            {
                if (_suspendedPlayer == null)
                {
                    _suspendedPlayer = FindObjectOfType<JoannaPlayer>(true);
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

            // 时间冻结不在这里做：SetShown(true) 统一登记模态并排期 BattleTimeScaleLock，
            // 保证「收起面板 / 切场景」时一定走 Release（见 ReleaseTimeFreeze / ReturnToMainMenu）。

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
            }
            else
            {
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

            if (shown)
            {
                RegisterAsBattleModal();
                ScheduleTimeFreeze();
                ResetListScrollToTop();
            }
            else
            {
                UnregisterAsBattleModal();
                ReleaseTimeFreeze();
            }
        }

        // ───────────────────────────── 战斗模态登记 ─────────────────────────────

        private void RegisterAsBattleModal()
        {
            if (_registeredAsModal)
            {
                return;
            }

            _registeredAsModal = true;
            // 登记到全局模态计数：BattleUIModalTracker.AnyModalOpen 会挡住搜刮热键 / 玩家恢复。
            // 玩家输入本身已由 PreparePlayerContext 的 JoannaPlayer.enabled=false 停掉
            // （本工程所有游戏输入都只在 JoannaPlayer.Update 里读取）。
            BattleUIModalTracker.Set(this, true);
        }

        private void UnregisterAsBattleModal()
        {
            if (!_registeredAsModal)
            {
                return;
            }

            _registeredAsModal = false;
            BattleUIModalTracker.Set(this, false);
        }

        // ───────────────────────────── 时间锁（BattleTimeScaleLock） ─────────────────────────────

        private void TickScheduledTimeFreeze()
        {
            if (_freezeAtFrame < 0 || Time.frameCount < _freezeAtFrame)
            {
                return;
            }

            ApplyTimeFreeze();
        }

        private void ScheduleTimeFreeze()
        {
            if (!freezeTimeOnShow || _timeFrozen || _freezeAtFrame >= 0)
            {
                return;
            }

            int delayFrames = Mathf.Max(0, freezeDelayFrames);
            if (delayFrames == 0)
            {
                ApplyTimeFreeze();
                return;
            }

            _freezeAtFrame = Time.frameCount + delayFrames;
        }

        private void ApplyTimeFreeze()
        {
            _freezeAtFrame = -1;

            if (_timeFrozen || !freezeTimeOnShow)
            {
                return;
            }

            if (!IsShown)
            {
                // 排期期间面板已被收起：不要再锁；下一次 SetShown(true) 会重新排期。
                return;
            }

            _timeFrozen = true;
            BattleTimeScaleLock.Acquire(this);

            if (logOutcome)
            {
                Debug.Log("[RunOutcomePanelUI] 终局时间已冻结（BattleTimeScaleLock）：" + name);
            }
        }

        private void ReleaseTimeFreeze()
        {
            _freezeAtFrame = -1;

            if (!_timeFrozen)
            {
                return;
            }

            _timeFrozen = false;
            BattleTimeScaleLock.Release(this);

            if (logOutcome)
            {
                Debug.Log("[RunOutcomePanelUI] 终局时间已恢复（BattleTimeScaleLock）：" + name);
            }
        }

        // ───────────────────────────── 清单滚动 ─────────────────────────────

        /// <summary>
        /// 保证两块物品清单都处在「Viewport + ScrollRect + ContentSizeFitter」结构里：
        /// 场景已绑 ScrollRect 就复用；只有文本节点时在运行时补一层容器（不改场景 / 预制体资产）。
        /// </summary>
        private void EnsureListScrolling()
        {
            if (_listsScrollEnsured)
            {
                return;
            }

            _listsScrollEnsured = true;

            extractedScrollRect = EnsureScrollForText(extractedListText, extractedScrollRect, "ExtractedListScroll");
            lostScrollRect = EnsureScrollForText(lostListText, lostScrollRect, "LostListScroll");

            _listScrolls.Clear();
            if (extractedScrollRect != null)
            {
                _listScrolls.Add(extractedScrollRect);
            }

            if (lostScrollRect != null)
            {
                _listScrolls.Add(lostScrollRect);
            }
        }

        private ScrollRect EnsureScrollForText(TextMeshProUGUI listText, ScrollRect configured, string scrollName)
        {
            if (listText == null)
            {
                return configured;
            }

            ScrollRect scroll = configured;
            if (scroll == null)
            {
                scroll = listText.GetComponentInParent<ScrollRect>(true);
                if (scroll != null && scroll.content != null
                    && !ReferenceEquals(scroll.content, listText.rectTransform)
                    && !listText.transform.IsChildOf(scroll.content))
                {
                    // 父级滚动容器装的是别的 Content，不能硬绑。
                    scroll = null;
                }
            }

            if (scroll != null)
            {
                ApplyScrollSettings(scroll, listText);
                return scroll;
            }

            if (!autoCreateListScroll || !Application.isPlaying)
            {
                return null;
            }

            return WrapTextInScroll(listText, scrollName);
        }

        private void ApplyScrollSettings(ScrollRect scroll, TextMeshProUGUI listText)
        {
            if (scroll == null)
            {
                return;
            }

            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.inertia = true;
            scroll.scrollSensitivity = Mathf.Max(1f, listScrollSensitivity);

            if (listText == null)
            {
                return;
            }

            listText.enableWordWrapping = true;
            listText.overflowMode = TextOverflowModes.Overflow;

            ContentSizeFitter fitter = listText.GetComponent<ContentSizeFitter>();
            if (fitter == null)
            {
                fitter = listText.gameObject.AddComponent<ContentSizeFitter>();
            }

            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        }

        /// <summary>把一段清单文本包进新建的 ScrollRect（运行时专用：只在内存里加节点，不写回资产）。</summary>
        private ScrollRect WrapTextInScroll(TextMeshProUGUI listText, string scrollName)
        {
            RectTransform textRect = listText.rectTransform;
            Transform previousParent = textRect.parent;
            int siblingIndex = textRect.GetSiblingIndex();

            Vector2 anchorMin = textRect.anchorMin;
            Vector2 anchorMax = textRect.anchorMax;
            Vector2 pivot = textRect.pivot;
            Vector2 anchoredPosition = textRect.anchoredPosition;
            Vector2 sizeDelta = textRect.sizeDelta;

            // 用原文本的矩形参数建滚动容器，保证视觉位置 / 尺寸完全不变。
            GameObject scrollObject = CreateRect(scrollName, previousParent, anchorMin, anchorMax, pivot, anchoredPosition);
            RectTransform scrollRectTransform = scrollObject.GetComponent<RectTransform>();
            scrollRectTransform.sizeDelta = sizeDelta;
            scrollRectTransform.SetSiblingIndex(Mathf.Max(0, siblingIndex));

            ScrollRect scroll = scrollObject.AddComponent<ScrollRect>();
            RectTransform viewport = CreateScrollViewport(scroll);

            textRect.SetParent(viewport, false);
            textRect.anchorMin = new Vector2(0f, 1f);
            textRect.anchorMax = new Vector2(1f, 1f);
            textRect.pivot = new Vector2(0.5f, 1f);
            textRect.anchoredPosition = Vector2.zero;
            textRect.sizeDelta = new Vector2(0f, Mathf.Max(1f, sizeDelta.y));
            textRect.localScale = Vector3.one;
            textRect.localRotation = Quaternion.identity;

            scroll.viewport = viewport;
            scroll.content = textRect;

            ApplyScrollSettings(scroll, listText);
            return scroll;
        }

        /// <summary>自建分支：在同一处布局里直接建「滚动容器 + 视口 + 文本 Content」。</summary>
        private ScrollRect CreateScrollableList(string name, Transform parent, Vector2 anchor, Vector2 anchoredPosition,
            Vector2 size, out TextMeshProUGUI text)
        {
            GameObject scrollObject = CreateRect(name + "Scroll", parent, anchor, anchor, anchor, anchoredPosition);
            RectTransform scrollRectTransform = scrollObject.GetComponent<RectTransform>();
            scrollRectTransform.sizeDelta = size;

            ScrollRect scroll = scrollObject.AddComponent<ScrollRect>();
            RectTransform viewport = CreateScrollViewport(scroll);
            text = CreateListContent(name, viewport, size.y);

            scroll.viewport = viewport;
            scroll.content = text.rectTransform;
            ApplyScrollSettings(scroll, text);
            return scroll;
        }

        private static RectTransform CreateScrollViewport(ScrollRect scroll)
        {
            GameObject viewportObject = CreateRect("Viewport", scroll.transform, Vector2.zero, Vector2.one,
                new Vector2(0.5f, 0.5f), Vector2.zero);
            RectTransform viewport = viewportObject.GetComponent<RectTransform>();
            viewport.sizeDelta = Vector2.zero;
            viewport.anchoredPosition = Vector2.zero;

            // RectMask2D 需要一个 Graphic 作为裁剪宿主；透明图既不可见，又能接住滚轮 / 拖拽事件
            // （事件会向上冒泡到 ScrollRect）。
            Image blocker = viewportObject.AddComponent<Image>();
            blocker.color = new Color(0f, 0f, 0f, 0f);
            blocker.raycastTarget = true;

            viewportObject.AddComponent<RectMask2D>();
            return viewport;
        }

        private static TextMeshProUGUI CreateListContent(string name, RectTransform viewport, float initialHeight)
        {
            GameObject contentObject = new GameObject(name, typeof(RectTransform));
            RectTransform content = contentObject.GetComponent<RectTransform>();
            content.SetParent(viewport, false);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = new Vector2(0f, Mathf.Max(1f, initialHeight));
            content.localScale = Vector3.one;

            TextMeshProUGUI text = contentObject.AddComponent<TextMeshProUGUI>();
            text.font = TMP_Settings.defaultFontAsset;
            text.fontSize = 20f;
            text.alignment = TextAlignmentOptions.TopLeft;
            text.color = Color.white;
            text.raycastTarget = false;
            text.enableWordWrapping = true;
            text.overflowMode = TextOverflowModes.Overflow;

            ContentSizeFitter fitter = contentObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            return text;
        }

        private void ResetListScrollToTop()
        {
            for (int i = 0; i < _listScrolls.Count; i++)
            {
                ResetOneScroll(_listScrolls[i]);
            }

            if (!isActiveAndEnabled)
            {
                return;
            }

            if (_scrollResetRoutine != null)
            {
                StopCoroutine(_scrollResetRoutine);
            }

            _scrollResetRoutine = StartCoroutine(ResetListScrollNextFrame());
        }

        private IEnumerator ResetListScrollNextFrame()
        {
            // 等一帧：TMP 的 preferredHeight 与 ContentSizeFitter 需要在激活后跑一次布局，
            // 否则首帧会把「旧高度」当成滚动范围 / 停在中段。
            yield return null;

            for (int i = 0; i < _listScrolls.Count; i++)
            {
                ResetOneScroll(_listScrolls[i]);
            }

            _scrollResetRoutine = null;
        }

        private static void ResetOneScroll(ScrollRect scroll)
        {
            if (scroll == null)
            {
                return;
            }

            if (scroll.content != null)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(scroll.content);
            }

            scroll.StopMovement();
            scroll.verticalNormalizedPosition = 1f;
        }

        // ───────────────────────────── 返回（据点 / 主菜单） ─────────────────────────────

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

        /// <summary>
        /// 唯一出口：返回据点（M4 起默认），据点场景未加入 Build Settings 时回退主菜单（绝不原地重开）。
        /// 先无条件复位时间缩放与冻结持有者，再在帧末切场景，保证 Phase24 的复位断言不受影响。
        /// </summary>
        public void ReturnToMainMenu()
        {
            // 先无条件恢复时间缩放（并释放所有 BattleTimeScaleLock 持有者）：
            // 即使场景校验失败 / 抛异常，也不能把游戏永久冻在 timeScale=0。
            _timeFrozen = false;
            _freezeAtFrame = -1;
            BattleTimeScaleLock.ResetAll();
            Time.timeScale = 1f;

            bool returningToHub = CanReturnToHub;
            string sceneName = ResolveReturnSceneName();

            if (logOutcome)
            {
                Debug.Log("[RunOutcomePanelUI] 返回" + (returningToHub ? "据点" : "主菜单（据点场景不可用）") + "：" + sceneName);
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
            // M3-T4 的 Abandoned = 5（主动放弃）：按数值兼容，枚举未落地时也能正确展示。
            if ((int)reason == AbandonedReasonValue)
            {
                return ConfigUITexts.Outcome.ReasonAbandoned;
            }

            switch (reason)
            {
                case RunEndReason.ExtractedNormal:
                    return ConfigUITexts.Outcome.ReasonExtractedNormal;
                case RunEndReason.ExtractedQuick:
                    return ConfigUITexts.Outcome.ReasonExtractedQuick;
                case RunEndReason.TrueDeath:
                    return ConfigUITexts.Outcome.ReasonDeath;
                case RunEndReason.Insane:
                    return ConfigUITexts.Outcome.ReasonInsane;
                case RunEndReason.Usurped:
                    return ConfigUITexts.Outcome.ReasonUsurped;
                default:
                    return ConfigUITexts.Outcome.ReasonDefault;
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
            _loadedItemScanDone = false;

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

                // 显式配置优先；同时把资产名（如 Item_GoldCoin）登记为别名，
                // 兼容旧存档把资产名当 itemId 写进来的情况。
                _itemLookup[definition.Id] = definition;
                AddItemAlias(definition.name, definition);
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

            // 清单本体是滚动容器里的 Content（高度由 ContentSizeFitter 自适应；条目过多时滚动查看）。
            extractedScrollRect = CreateScrollableList("ExtractedList", panel.transform,
                new Vector2(0f, 1f), new Vector2(120f, -252f), new Vector2(460f, 380f), out extractedListText);

            // 丢失物品
            lostTitleText = CreateText("LostTitle", panel.transform, 26, TextAlignmentOptions.Left,
                new Vector2(1f, 1f), new Vector2(-120f, -214f), new Vector2(420f, 34f));
            lostTitleText.fontStyle = FontStyles.Bold;
            lostTitleText.color = deathColor;

            lostScrollRect = CreateScrollableList("LostList", panel.transform,
                new Vector2(1f, 1f), new Vector2(-120f, -252f), new Vector2(460f, 380f), out lostListText);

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
            mainMenuButtonText.text = ResolveReturnButtonLabel();

            WireButton();

            if (logOutcome)
            {
                Debug.Log("[RunOutcomePanelUI] 已自动生成结算面板。");
            }
        }

        /// <summary>据点可加载时用「返回据点」，否则保持旧文案「返回主菜单」。</summary>
        private string ResolveReturnButtonLabel()
        {
            if (CanReturnToHub && !string.IsNullOrEmpty(hubReturnButtonLabel))
            {
                return hubReturnButtonLabel;
            }

            return returnButtonLabel;
        }

        private void ApplyStaticText()
        {
            if (mainMenuButtonText != null)
            {
                mainMenuButtonText.text = ResolveReturnButtonLabel();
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

            // 运行期重建 / 重绑时，清单滚动结构可能随新的文本节点变化，重新解析一次。
            _listsScrollEnsured = false;
            EnsureListScrolling();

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
