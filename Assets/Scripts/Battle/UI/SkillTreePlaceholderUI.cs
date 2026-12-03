using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Rouge.Battle.Build;
using Rouge.Battle.Player;
using Rouge.Battle.Run;
using Rouge.Core.Data;
using Rouge.Save;

namespace Rouge.Battle.UI
{
    /// <summary>
    /// ▸ 模块：SkillTreePlaceholderUI（局内技能树页，M5 重制接入 20 节点真树）
    /// ▸ 数据源：<see cref="SkillTreeCatalog"/>（20 节点 / 26 条前置派生连线）与 <see cref="PlayerSkillTreeService"/>（解锁/加点/装配）
    /// ▸ 交互：上方遮罩视口 + 下方更大的可拖动 Content 画布（ScrollRect 二维平移 + 重置居中），
    ///   下方详情区显示节点信息并支持学习加点、装配到 Q / E 槽。
    /// ▸ 兼容：保留 M4 旧占位页的公开成员（<see cref="NodeCatalog"/>、<see cref="NodeDefinition"/>、
    ///   <see cref="ProfessionSlots"/> 等）仅供 Phase24/T5 探针编译；节点语义已切换为 20 节点真树。
    /// ▸ 字体安全：所有运行时文案避免 cat SDF 缺字字符，统一用【】《》与常规中文标点。
    /// </summary>
    public sealed class SkillTreePlaceholderUI : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        // ───────────────────────────── 对外常量（M4 兼容） ─────────────────────────────

        /// <summary>页脚提示文案（M4 探针断言包含“占位”，保留语义：占位符节点后续开放）。</summary>
        public const string PlaceholderNotice = ConfigUITexts.SkillTree.PlaceholderNotice;

        /// <summary>M4 旧占位提示（保留常量避免外部编译失败，当前页面不再显示该文案）。</summary>
        public const string AddPointNotice = ConfigUITexts.SkillTree.AddPointNotice;

        /// <summary>技能点前缀（M4 探针断言包含“剩余技能点”）。
        /// 仅保留给 T5SceneBuilder 初始化占位文本；运行期统一走 <see cref="ConfigUITexts.SkillTree.PointsFormat"/>。</summary>
        public const string PointsPrefix = "剩余技能点：";

        /// <summary>M4 旧职业页签数量（兼容常量，新页面已取消职业分页签）。</summary>
        public const int ProfessionSlots = 3;

        /// <summary>M4 旧每职业节点数（兼容常量）。</summary>
        public const int NodeSlotsPerProfession = 6;

        /// <summary>M4 旧节点槽位总数（兼容常量）。</summary>
        public const int TotalNodeSlots = ProfessionSlots * NodeSlotsPerProfession;

        /// <summary>节点类型：属性加成 / 技能解锁 / 纯占位符。</summary>
        public enum NodeKind
        {
            /// <summary>属性加成节点（青蓝色系）。</summary>
            StatBoost = 0,

            /// <summary>技能解锁节点（金橙色系）。</summary>
            SkillUnlock = 1,

            /// <summary>纯占位符节点（灰暗色系）。</summary>
            Placeholder = 2
        }

        /// <summary>
        /// 单个技能树节点的静态定义。
        /// 说明：这是 prefab 与 T5SceneBuilder 共用的唯一数据源（Single Source of Truth），
        ///       只描述名字/类型/前置/占位效果，不承载任何可结算数值。
        /// </summary>
        public struct NodeDefinition
        {
            public readonly string Profession;
            public readonly NodeKind Kind;
            public readonly string Title;
            public readonly string Effect;
            public readonly int PrerequisiteA;
            public readonly int PrerequisiteB;
            public readonly Vector2 GraphPosition;

            public NodeDefinition(
                string profession,
                NodeKind kind,
                string title,
                string effect,
                int prerequisiteA,
                int prerequisiteB,
                Vector2 graphPosition)
            {
                Profession = profession;
                Kind = kind;
                Title = title;
                Effect = effect;
                PrerequisiteA = prerequisiteA;
                PrerequisiteB = prerequisiteB;
                GraphPosition = graphPosition;
            }
        }

        private const int Professions = ProfessionSlots;
        private const int NodesPerProfession = NodeSlotsPerProfession;
        private const int NodeTotal = TotalNodeSlots;

        private static readonly Color TextColor = new Color(0.93f, 0.91f, 0.84f, 1f);
        private static readonly Color MutedColor = new Color(0.68f, 0.68f, 0.73f, 1f);

        /// <summary>属性加成节点主色（青蓝）。</summary>
        public static readonly Color StatAccentColor = new Color(0.42f, 0.78f, 0.95f, 1f);

        /// <summary>属性加成节点文字色（浅青）。</summary>
        public static readonly Color StatLabelColor = new Color(0.62f, 0.88f, 1f, 1f);

        /// <summary>技能解锁节点主色（金橙）。</summary>
        public static readonly Color SkillAccentColor = new Color(1f, 0.72f, 0.30f, 1f);

        /// <summary>技能解锁节点文字色（浅金）。</summary>
        public static readonly Color SkillLabelColor = new Color(1f, 0.85f, 0.52f, 1f);

        /// <summary>纯占位符节点主色（灰暗）。</summary>
        public static readonly Color PlaceholderAccentColor = new Color(0.45f, 0.46f, 0.52f, 1f);

        /// <summary>纯占位符节点文字色（灰白）。</summary>
        public static readonly Color PlaceholderLabelColor = new Color(0.62f, 0.63f, 0.68f, 1f);

        /// <summary>职业名（页签文案与详情区“所属职业”）。</summary>
        public static readonly string[] ProfessionTitles = { "铁卫", "游侠", "秘术" };

        /// <summary>
        /// 18 个节点的完整定义。索引 = 职业序号 * 6 + 职业内序号；
        /// 每个职业的拓扑固定为：根(0) → 左支(1) / 右支(2)；左支 → 左进阶(3)；右支 → 右进阶(4)；
        /// 左进阶 + 右进阶 → 终极(5)，形成三层分叉 + 双前置汇合。
        /// </summary>
        public static readonly NodeDefinition[] NodeCatalog =
        {
            // ---------------- 铁卫（守御 / 格挡反击） ----------------
            new NodeDefinition("铁卫", NodeKind.SkillUnlock, "盾墙起势",
                "解锁盾墙架势：举盾时正面受到的伤害降低 12%，移动速度降低 15%。", -1, -1, new Vector2(0f, 164f)),
            new NodeDefinition("铁卫", NodeKind.StatBoost, "铁壁体魄",
                "生命上限 +15。", 0, -1, new Vector2(-180f, 68f)),
            new NodeDefinition("铁卫", NodeKind.StatBoost, "格挡精通",
                "格挡判定窗口 +0.1 秒，格挡成功后的硬直 -10%。", 0, -1, new Vector2(180f, 68f)),
            new NodeDefinition("铁卫", NodeKind.SkillUnlock, "盾牌猛击",
                "格挡成功后按攻击可发动盾牌猛击，造成 80% 攻击力伤害并击退目标。", 1, -1, new Vector2(-314f, -44f)),
            new NodeDefinition("铁卫", NodeKind.StatBoost, "重击强化",
                "重击伤害 +10%，击退距离 +0.3 米。", 2, -1, new Vector2(314f, -44f)),
            new NodeDefinition("铁卫", NodeKind.Placeholder, "盾反精通",
                "高阶盾反分支：具体效果与数值待后续阶段设计。", 3, 4, new Vector2(0f, -144f)),

            // ---------------- 游侠（机动 / 弱点射击） ----------------
            new NodeDefinition("游侠", NodeKind.SkillUnlock, "疾行",
                "解锁疾行：向指针方向快速位移一段距离，冷却 6 秒。", -1, -1, new Vector2(0f, 164f)),
            new NodeDefinition("游侠", NodeKind.StatBoost, "轻身步法",
                "移动速度 +8%，位移技能冷却 -0.3 秒。", 6, -1, new Vector2(-180f, 68f)),
            new NodeDefinition("游侠", NodeKind.StatBoost, "弱点洞察",
                "命中弱点部位时伤害 +15%。", 6, -1, new Vector2(180f, 68f)),
            new NodeDefinition("游侠", NodeKind.SkillUnlock, "贯穿箭",
                "解锁贯穿箭：蓄力射出可穿透 2 个目标的箭矢，造成 120% 攻击力伤害。", 7, -1, new Vector2(-314f, -44f)),
            new NodeDefinition("游侠", NodeKind.StatBoost, "疾风连射",
                "攻击速度 +10%，连续命中间隔缩短 5%。", 8, -1, new Vector2(314f, -44f)),
            new NodeDefinition("游侠", NodeKind.Placeholder, "鹰落箭雨",
                "高阶箭雨分支：具体效果与数值待后续阶段设计。", 9, 10, new Vector2(0f, -144f)),

            // ---------------- 秘术（理智 / 腐化控制） ----------------
            new NodeDefinition("秘术", NodeKind.StatBoost, "秘法护心",
                "理智上限 +12。", -1, -1, new Vector2(0f, 164f)),
            new NodeDefinition("秘术", NodeKind.StatBoost, "腐化抗性",
                "腐化累积速度 -15%。", 12, -1, new Vector2(-180f, 68f)),
            new NodeDefinition("秘术", NodeKind.SkillUnlock, "虚空之触",
                "解锁虚空之触：在指针位置生成短暂拉扯区域，牵引区域内敌人。", 12, -1, new Vector2(180f, 68f)),
            new NodeDefinition("秘术", NodeKind.SkillUnlock, "理智回响",
                "理智受损时回复 8 点理智，每 30 秒最多触发一次。", 13, -1, new Vector2(-314f, -44f)),
            new NodeDefinition("秘术", NodeKind.StatBoost, "心念稳固",
                "受控时间 -20%。", 14, -1, new Vector2(314f, -44f)),
            new NodeDefinition("秘术", NodeKind.Placeholder, "心智支配",
                "高阶支配分支：具体效果与数值待后续阶段设计。", 15, 16, new Vector2(0f, -144f))
        };

        // ───────────────────────────── 真树视觉配色 ─────────────────────────────

        /// <summary>已解锁节点底色（亮金）。</summary>
        public static readonly Color UnlockedFillColor = new Color(0.95f, 0.78f, 0.34f, 0.96f);

        /// <summary>已解锁节点文字色。</summary>
        public static readonly Color UnlockedTextColor = new Color(1f, 0.96f, 0.82f, 1f);

        /// <summary>可解锁节点底色（亮青）。</summary>
        public static readonly Color UnlockableFillColor = new Color(0.26f, 0.80f, 0.74f, 0.96f);

        /// <summary>可解锁节点文字色。</summary>
        public static readonly Color UnlockableTextColor = new Color(0.93f, 1f, 0.99f, 1f);

        /// <summary>未满足前置节点底色（暗灰）。</summary>
        public static readonly Color LockedFillColor = new Color(0.31f, 0.32f, 0.38f, 0.94f);

        /// <summary>未满足前置节点文字色。</summary>
        public static readonly Color LockedTextColor = new Color(0.66f, 0.67f, 0.72f, 1f);

        /// <summary>占位符节点底色（更暗）。</summary>
        public static readonly Color PlaceholderFillColor = new Color(0.19f, 0.19f, 0.23f, 0.88f);

        /// <summary>占位符节点文字色。</summary>
        public static readonly Color PlaceholderNodeTextColor = new Color(0.48f, 0.49f, 0.55f, 1f);

        /// <summary>根节点底色（更亮的金）。</summary>
        public static readonly Color RootFillColor = new Color(1f, 0.86f, 0.46f, 1f);

        /// <summary>选中节点金框颜色。</summary>
        public static readonly Color SelectionColor = new Color(1f, 0.90f, 0.55f, 1f);

        /// <summary>已解锁连线颜色。</summary>
        public static readonly Color EdgeUnlockedColor = new Color(1f, 0.82f, 0.40f, 0.88f);

        /// <summary>可解锁连线颜色（前置已满足、目标可学）。</summary>
        public static readonly Color EdgeUnlockableColor = new Color(0.34f, 0.88f, 0.82f, 0.80f);

        /// <summary>锁定连线颜色。</summary>
        public static readonly Color EdgeLockedColor = new Color(0.42f, 0.43f, 0.50f, 0.30f);

        /// <summary>占位符相关连线颜色。</summary>
        public static readonly Color EdgePlaceholderColor = new Color(0.34f, 0.34f, 0.40f, 0.20f);

        /// <summary>已解锁节点边框（亮金）。</summary>
        public static readonly Color UnlockedBorderColor = new Color(1f, 0.84f, 0.42f, 1f);

        /// <summary>可解锁节点边框（亮青，提示“现在能点”）。</summary>
        public static readonly Color UnlockableBorderColor = new Color(0.36f, 0.95f, 0.88f, 1f);

        /// <summary>未满足前置节点边框（暗灰）。</summary>
        public static readonly Color LockedBorderColor = new Color(0.28f, 0.29f, 0.35f, 0.90f);

        /// <summary>占位符节点边框（低透明度灰，配合「敬请期待」标识）。</summary>
        public static readonly Color PlaceholderBorderColor = new Color(0.36f, 0.36f, 0.43f, 0.55f);

        /// <summary>剑术分支主色（铜金）。</summary>
        public static readonly Color SwordBranchColor = new Color(0.847f, 0.698f, 0.416f, 1f);

        /// <summary>圣光分支主色（天青）。</summary>
        public static readonly Color HolyBranchColor = new Color(0.561f, 0.776f, 1f, 1f);

        /// <summary>盾卫分支主色（铁灰蓝）。</summary>
        public static readonly Color ShieldBranchColor = new Color(0.431f, 0.498f, 0.580f, 1f);

        /// <summary>核心/交点/终端主色（亮金）。</summary>
        public static readonly Color TerminalBranchColor = new Color(1f, 0.851f, 0.541f, 1f);

        // ───────────────────────────── 序列化字段 ─────────────────────────────

        [Header("顶部标题与技能点（M4 兼容字段）")]
        [SerializeField] private TextMeshProUGUI titleText;
        [SerializeField] private TextMeshProUGUI pointsText;

        [Header("M4 兼容字段（新页面不再使用职业页签，保留避免预制体/探针断裂）")]
        [SerializeField] private Button[] professionTabs;
        [SerializeField] private Image[] professionTabHighlights;
        [SerializeField] private TextMeshProUGUI[] professionTabLabels;

        [Header("20 节点真树（顺序与 SkillTreeCatalog.Nodes 一致）")]
        [SerializeField] private Button[] nodeButtons;
        [SerializeField] private TextMeshProUGUI[] nodeLabels;
        [SerializeField] private Image[] nodeHighlights;
        [SerializeField] private Image[] nodeBackgrounds;
        [SerializeField] private Image[] nodeBorders;
        [SerializeField] private TextMeshProUGUI[] nodeStateLabels;

        [Header("26 条前置派生连线（顺序与 SkillTreeCatalog.Edges 一致）")]
        [SerializeField] private RectTransform[] nodeLinkGroups;
        [SerializeField] private Image[] edgeImages;

        [Header("可拖动画布")]
        private bool _dragging;
        private Vector2 _dragLastPosition;
        [SerializeField] private RectTransform canvasContent;
        [SerializeField] private Button resetViewButton;
        [SerializeField] private TextMeshProUGUI resetViewLabel;

        [Header("顶部进度")]
        [SerializeField] private TextMeshProUGUI expText;
        [SerializeField] private TextMeshProUGUI summaryText;

        [Header("节点详情（M4 字段复用：标题/元信息/描述）")]
        [SerializeField] private TextMeshProUGUI descriptionTitleText;
        [SerializeField] private TextMeshProUGUI descriptionMetaText;
        [SerializeField] private TextMeshProUGUI descriptionText;
        [SerializeField] private TextMeshProUGUI noticeText;

        [Header("学习加点")]
        [SerializeField] private Button addPointButton;
        [SerializeField] private TextMeshProUGUI addPointLabel;
        [SerializeField] private TextMeshProUGUI pointsHintText;

        [Header("技能装配与状态")]
        [SerializeField] private Button equipQButton;
        [SerializeField] private TextMeshProUGUI equipQLabel;
        [SerializeField] private Button equipEButton;
        [SerializeField] private TextMeshProUGUI equipELabel;
        [SerializeField] private TextMeshProUGUI detailStatusText;

        [Header("技能树页签下的左栏折叠（680→280 窄条）")]
        [SerializeField] private RectTransform leftColumn;
        [SerializeField] private RectTransform leftColumnFill;
        [SerializeField] private GameObject leftColumnCompactRoot;
        [SerializeField] private TextMeshProUGUI compactHpText;
        [SerializeField] private TextMeshProUGUI compactSanityText;
        [SerializeField] private TextMeshProUGUI compactCorruptionText;
        [SerializeField] private Image compactSanityFill;
        [SerializeField] private Image compactCorruptionFill;
        [SerializeField] private TextMeshProUGUI sourceHpText;
        [SerializeField] private TextMeshProUGUI sourceSanityText;
        [SerializeField] private TextMeshProUGUI sourceCorruptionText;
        [SerializeField] private Image sourceSanityFill;
        [SerializeField] private Image sourceCorruptionFill;

        // ───────────────────────────── 运行时状态 ─────────────────────────────

        private enum NodeState
        {
            Unavailable = 0,
            Locked = 1,
            Unlockable = 2,
            Unlocked = 3,
            Placeholder = 4,
            Root = 5
        }

        private const int ExpectedNodeCount = 20;
        private const int ExpectedEdgeCount = 26;
        private const float ServiceRetryInterval = 0.5f;

        /// <summary>服务重试上限：避免演示场景里长期每个半秒读一次存档。</summary>
        private const int MaxServiceEnsureAttempts = 20;

        private readonly NodeState[] _states = new NodeState[ExpectedNodeCount];
        private readonly string[] _stateReasons = new string[ExpectedNodeCount];

        private PlayerSkillTreeService _service;
        private int _selectedIndex;
        private bool _wired;
        private bool _viewInitialized;
        private float _retryTimer;
        private int _ensureAttempts;
        private ISaveService _fallbackSaveService;
        private string _lastStatus = string.Empty;
        private List<RectTransform> _branchBanners;

        // 左栏折叠：技能树页签激活时 680→280，切回背包/角色详情恢复。
        private readonly List<GameObject> _leftColumnHiddenChildren = new List<GameObject>();
        private bool _leftColumnCaptured;
        private bool _leftColumnFolded;
        private Vector2 _leftColumnSize;
        private Vector2 _leftColumnPosition;
        private Vector2 _leftColumnFillSize;
        private Vector2 _leftColumnFillPosition;

        // ───────────────────────────── 实例属性 ─────────────────────────────

        /// <summary>当前页显示的节点数量（真树为 20）。</summary>
        public int NodeCount
        {
            get { return Mathf.Min(ExpectedNodeCount, SkillTreeCatalog.NodeCount); }
        }

        /// <summary>M4 兼容：旧结构总节点数（真树为 20）。</summary>
        public int TotalNodeCount
        {
            get { return Mathf.Min(ExpectedNodeCount, SkillTreeCatalog.NodeCount); }
        }

        /// <summary>M4 兼容：新页面已取消职业分页签，固定返回 false。</summary>
        public bool UsesProfessionLayout
        {
            get { return false; }
        }

        /// <summary>M4 兼容：新页面没有职业分页签，固定返回 0。</summary>
        public int ProfessionCount
        {
            get { return 0; }
        }

        /// <summary>M4 兼容：当前没有职业页签，固定返回“全部分支”。</summary>
        public string ActiveProfessionName
        {
            get { return ConfigUITexts.SkillTree.BranchAll; }
        }

        /// <summary>M4 兼容：当前职业页签索引，固定返回 0。</summary>
        public int ActiveProfessionIndex
        {
            get { return 0; }
        }

        /// <summary>当前选中节点索引（SkillTreeCatalog.Nodes 顺序）。</summary>
        public int SelectedNodeIndex
        {
            get { return _selectedIndex; }
        }

        /// <summary>M4 兼容：全局节点索引，与 SelectedNodeIndex 相同。</summary>
        public int SelectedGlobalNodeIndex
        {
            get { return _selectedIndex; }
        }

        /// <summary>当前选中节点 id（如 u10），无选中时返回空串。</summary>
        public string CurrentNodeId
        {
            get
            {
                SkillTreeNodeDefinition node = CurrentNode;
                return node != null ? node.Id : string.Empty;
            }
        }

        /// <summary>当前选中节点名称。</summary>
        public string CurrentNodeName
        {
            get
            {
                SkillTreeNodeDefinition node = CurrentNode;
                return node != null ? SafeText(node.DisplayName) : string.Empty;
            }
        }

        /// <summary>当前选中节点描述（包含效果文本）。</summary>
        public string CurrentNodeDescription
        {
            get
            {
                if (descriptionText != null && !string.IsNullOrEmpty(descriptionText.text))
                {
                    return descriptionText.text;
                }

                SkillTreeNodeDefinition node = CurrentNode;
                return node != null ? SafeText(node.Description) : string.Empty;
            }
        }

        /// <summary>M4 兼容：当前节点的分支归属名称。</summary>
        public string CurrentNodeProfessionName
        {
            get
            {
                SkillTreeNodeDefinition node = CurrentNode;
                return node != null ? ResolveBranchName(node) : string.Empty;
            }
        }

        /// <summary>M4 兼容：当前节点类型标签（占位符保留 [占位符] 文案）。</summary>
        public string CurrentNodeTypeLabel
        {
            get
            {
                SkillTreeNodeDefinition node = CurrentNode;
                return node != null ? TypeLabelOf(node) : string.Empty;
            }
        }

        /// <summary>当前节点的前置条件文本（含满足状态）。</summary>
        public string CurrentNodePrerequisiteLabel
        {
            get
            {
                SkillTreeNodeDefinition node = CurrentNode;
                return node != null ? BuildPrerequisiteLabel(node) : string.Empty;
            }
        }

        /// <summary>当前节点效果文本。</summary>
        public string CurrentNodeEffect
        {
            get
            {
                SkillTreeNodeDefinition node = CurrentNode;
                return node != null ? SafeText(node.Description) : string.Empty;
            }
        }

        /// <summary>学习加点按钮（M4 探针字段）。</summary>
        public Button AddPointButton
        {
            get { return addPointButton; }
        }

        /// <summary>技能点文本（包含“剩余技能点”前缀）。</summary>
        public string PointsLabel
        {
            get { return pointsText != null ? pointsText.text : string.Empty; }
        }

        /// <summary>页脚/提示文本（默认包含“占位”字样）。</summary>
        public string NoticeLabel
        {
            get { return noticeText != null ? noticeText.text : string.Empty; }
        }

        /// <summary>当前可用技能点（未初始化时为 0）。</summary>
        public int AvailablePoints
        {
            get { return _service != null && _service.IsInitialized ? _service.AvailablePoints : 0; }
        }

        /// <summary>当前已解锁节点数（未初始化时为 0）。</summary>
        public int UnlockedNodeCount
        {
            get { return _service != null && _service.IsInitialized ? _service.UnlockedCount : 0; }
        }

        /// <summary>累计击杀经验（未初始化时为 0）。</summary>
        public int SkillKillExp
        {
            get { return _service != null && _service.IsInitialized ? _service.SkillKillExp : 0; }
        }

        /// <summary>技能树服务是否可用且已初始化。</summary>
        public bool HasSkillTreeService
        {
            get { return _service != null && _service.IsInitialized; }
        }

        /// <summary>选中节点变化事件（索引按 SkillTreeCatalog.Nodes 顺序）。</summary>
        public event Action<int> NodeSelected;

        private SkillTreeNodeDefinition CurrentNode
        {
            get { return GetCatalogNode(_selectedIndex); }
        }

        // ───────────────────────────── 生命周期 ─────────────────────────────

        private void Awake()
        {
            WireAll();
            RefreshStaticTexts();
            EnsureViewportMask();
            CaptureLeftColumnState();
        }

        /// <summary>确保视口具备 RectMask2D 裁剪，并校正画布锚点（top-left 坐标系）。</summary>
        private void EnsureViewportMask()
        {
            RectTransform viewport = GetViewport();
            if (viewport != null && viewport.GetComponent<RectMask2D>() == null)
            {
                viewport.gameObject.AddComponent<RectMask2D>();
            }

            if (canvasContent != null)
            {
                canvasContent.anchorMin = new Vector2(0f, 1f);
                canvasContent.anchorMax = new Vector2(0f, 1f);
                canvasContent.pivot = new Vector2(0f, 1f);
                canvasContent.localScale = new Vector3(CanvasZoom, CanvasZoom, 1f);
            }
        }

        private void OnEnable()
        {
            WireAll();
            TryEnsureService();
            RefreshAll();
            SetLeftColumnFolded(true);

            // 首次打开时把画布聚焦到结构中心（P1-A 视口：内容点 830,710），避免看到画布左上角空白。
            if (!_viewInitialized)
            {
                _viewInitialized = true;
                ResetCanvasView();
            }
        }

        private void OnDisable()
        {
            SetLeftColumnFolded(false);
            UnsubscribeService();
        }

        private void OnDestroy()
        {
            UnsubscribeService();
            UnwireAll();
        }

        private void Update()
        {
            if (_service != null && _service.IsInitialized)
            {
                _ensureAttempts = 0;
                return;
            }

            if (_ensureAttempts >= MaxServiceEnsureAttempts)
            {
                return;
            }

            _retryTimer += Time.unscaledDeltaTime;
            if (_retryTimer < ServiceRetryInterval)
            {
                return;
            }

            _retryTimer = 0f;
            _ensureAttempts++;
            PlayerSkillTreeService previous = _service;
            TryEnsureService();
            if (_service != previous || (_service != null && _service.IsInitialized))
            {
                RefreshAll();
            }
        }

        // ───────────────────────────── 左栏折叠 ─────────────────────────────

        private void CaptureLeftColumnState()
        {
            if (_leftColumnCaptured || leftColumn == null)
            {
                return;
            }

            _leftColumnCaptured = true;
            _leftColumnSize = leftColumn.sizeDelta;
            _leftColumnPosition = leftColumn.anchoredPosition;
            if (leftColumnFill != null)
            {
                _leftColumnFillSize = leftColumnFill.sizeDelta;
                _leftColumnFillPosition = leftColumnFill.anchoredPosition;
            }
        }

        /// <summary>
        /// 技能树页签把左栏从 680×870 折成 280×870 窄条（贴页面左缘 x=-521），
        /// 只保留头像 / 名字 / 生命 / 理智；切回其它页签恢复原尺寸与全部子物体。
        /// </summary>
        private void SetLeftColumnFolded(bool folded)
        {
            if (leftColumn == null || _leftColumnFolded == folded)
            {
                return;
            }

            CaptureLeftColumnState();
            _leftColumnFolded = folded;

            if (folded)
            {
                _leftColumnHiddenChildren.Clear();
                for (int i = 0; i < leftColumn.childCount; i++)
                {
                    Transform child = leftColumn.GetChild(i);
                    if (child == null || child.gameObject == leftColumnCompactRoot)
                    {
                        continue;
                    }

                    if (child.gameObject.activeSelf)
                    {
                        _leftColumnHiddenChildren.Add(child.gameObject);
                    }

                    child.gameObject.SetActive(false);
                }

                if (leftColumnCompactRoot != null)
                {
                    leftColumnCompactRoot.SetActive(true);
                }

                leftColumn.sizeDelta = new Vector2(280f, _leftColumnSize.y);
                leftColumn.anchoredPosition = new Vector2(-521f, _leftColumnPosition.y);
                if (leftColumnFill != null)
                {
                    leftColumnFill.sizeDelta = new Vector2(280f, _leftColumnFillSize.y);
                    leftColumnFill.anchoredPosition = new Vector2(-521f, _leftColumnFillPosition.y);
                }
            }
            else
            {
                if (leftColumnCompactRoot != null)
                {
                    leftColumnCompactRoot.SetActive(false);
                }

                for (int i = 0; i < _leftColumnHiddenChildren.Count; i++)
                {
                    if (_leftColumnHiddenChildren[i] != null)
                    {
                        _leftColumnHiddenChildren[i].SetActive(true);
                    }
                }

                _leftColumnHiddenChildren.Clear();
                leftColumn.sizeDelta = _leftColumnSize;
                leftColumn.anchoredPosition = _leftColumnPosition;
                if (leftColumnFill != null)
                {
                    leftColumnFill.sizeDelta = _leftColumnFillSize;
                    leftColumnFill.anchoredPosition = _leftColumnFillPosition;
                }
            }
        }

        private void LateUpdate()
        {
            if (!_leftColumnFolded)
            {
                return;
            }

            if (compactHpText != null && sourceHpText != null)
            {
                compactHpText.text = sourceHpText.text;
            }

            if (compactSanityText != null && sourceSanityText != null)
            {
                compactSanityText.text = sourceSanityText.text;
            }

            if (compactCorruptionText != null && sourceCorruptionText != null)
            {
                compactCorruptionText.text = sourceCorruptionText.text;
            }

            if (compactSanityFill != null && sourceSanityFill != null)
            {
                compactSanityFill.fillAmount = sourceSanityFill.fillAmount;
            }

            if (compactCorruptionFill != null && sourceCorruptionFill != null)
            {
                compactCorruptionFill.fillAmount = sourceCorruptionFill.fillAmount;
            }
        }

        // ───────────────────────────── 公开交互 ─────────────────────────────

        /// <summary>M4 兼容：职业页签已取消，调用无效果。</summary>
        public void SelectProfession(int index)
        {
        }

        /// <summary>M4 兼容：旧页签查询，新页面返回 null。</summary>
        public Button GetProfessionTab(int index)
        {
            return null;
        }

        /// <summary>选中节点（索引按 SkillTreeCatalog.Nodes 顺序，越界自动夹紧）。</summary>
        public void SelectNode(int index)
        {
            if (SkillTreeCatalog.NodeCount <= 0)
            {
                return;
            }

            _selectedIndex = Mathf.Clamp(index, 0, SkillTreeCatalog.NodeCount - 1);
            _lastStatus = string.Empty;
            TryEnsureService();
            RefreshAll();
            Action<int> handler = NodeSelected;
            if (handler != null)
            {
                handler(_selectedIndex);
            }
        }

        /// <summary>按节点 id 选中（找不到时保持当前选中）。</summary>
        public void SelectNodeById(string nodeId)
        {
            SkillTreeNodeDefinition node = SkillTreeCatalog.GetNode(nodeId);
            if (node == null)
            {
                return;
            }

            SelectNode(IndexOfNode(node.Id));
        }

        /// <summary>M4 兼容：请求为当前节点加点。</summary>
        public void RequestAddPoint()
        {
            OnUnlockClicked();
        }

        /// <summary>强制刷新（打开页签、外部数据变化时调用）。</summary>
        public void RefreshAll()
        {
            TryEnsureService();
            RefreshStaticTexts();
            RefreshNodeStates();
            RefreshNodeVisuals();
            RefreshNodeVisibility();
            RefreshEdgeVisuals();
            RefreshDetails();
            RefreshActionButtons();
        }

        /// <summary>把画布重置到结构中心（P1-A 视口：内容点 830,710），首屏同时看到核心与两系首层。</summary>
        public void ResetCanvasView()
        {
            RectTransform viewport = GetViewport();
            if (viewport == null || canvasContent == null)
            {
                return;
            }

            Vector2 viewportSize = viewport.rect.size;
            if (viewportSize.x <= 0f || viewportSize.y <= 0f)
            {
                viewportSize = viewport.sizeDelta;
            }

            Vector2 contentSize = GetContentSize();
            Vector2 focus = InitialFocusContentPoint;

            // 内容整体按 CanvasZoom 缩放：宽度 1660*0.68=1128.8 < 1132，整幅 7 列横向完整可见；
            // 纵向只露出内容点 200 以下的 765 单位：u42 完全隐藏、u1/u40/u41 完整、u9/u23 完整、u36 上沿入镜。
            float x = viewportSize.x * 0.5f - focus.x * CanvasZoom;
            float y = -focus.y * CanvasZoom;
            if (contentSize.x <= viewportSize.x)
            {
                x = (viewportSize.x - contentSize.x) * 0.5f;
            }
            else
            {
                x = Mathf.Clamp(x, viewportSize.x - contentSize.x, 0f);
            }

            if (contentSize.y <= viewportSize.y)
            {
                y = (viewportSize.y - contentSize.y) * 0.5f;
            }
            else
            {
                y = Mathf.Clamp(y, 0f, contentSize.y - viewportSize.y);
            }

            canvasContent.anchoredPosition = new Vector2(x, y);
            RefreshNodeVisibility();
            RefreshEdgeVisuals();
        }

        // ───────────────────────────── 画布拖动（自实现平移） ─────────────────────────────

        /// <summary>鼠标左键按下：仅在遮罩视口内开始拖动，避免拖详情区时误平移。</summary>
        public void OnBeginDrag(PointerEventData eventData)
        {
            RectTransform viewport = GetViewport();
            if (viewport == null || canvasContent == null || eventData == null)
            {
                return;
            }

            Camera camera = GetCanvasCamera();
            if (!RectTransformUtility.RectangleContainsScreenPoint(viewport, eventData.position, camera))
            {
                return;
            }

            _dragging = true;
            _dragLastPosition = eventData.position;
        }

        /// <summary>拖动中：按屏幕位移平移内容画布并夹紧到边界内。</summary>
        public void OnDrag(PointerEventData eventData)
        {
            if (!_dragging || canvasContent == null || eventData == null)
            {
                return;
            }

            Canvas rootCanvas = GetRootCanvas();
            float scale = rootCanvas != null ? rootCanvas.scaleFactor : 1f;
            if (scale <= 0.0001f)
            {
                scale = 1f;
            }

            Vector2 delta = (eventData.position - _dragLastPosition) / scale;
            _dragLastPosition = eventData.position;
            canvasContent.anchoredPosition = canvasContent.anchoredPosition + delta;
            ClampCanvasPosition();
            RefreshNodeVisibility();
            RefreshEdgeVisuals();
        }

        /// <summary>拖动结束。</summary>
        public void OnEndDrag(PointerEventData eventData)
        {
            _dragging = false;
        }

        private void ClampCanvasPosition()
        {
            RectTransform viewport = GetViewport();
            if (viewport == null || canvasContent == null)
            {
                return;
            }

            Vector2 viewportSize = viewport.rect.size;
            Vector2 contentSize = GetContentSize();
            Vector2 position = canvasContent.anchoredPosition;
            if (contentSize.x <= viewportSize.x)
            {
                position.x = (viewportSize.x - contentSize.x) * 0.5f;
            }
            else
            {
                position.x = Mathf.Clamp(position.x, viewportSize.x - contentSize.x, 0f);
            }

            if (contentSize.y <= viewportSize.y)
            {
                position.y = (viewportSize.y - contentSize.y) * 0.5f;
            }
            else
            {
                position.y = Mathf.Clamp(position.y, 0f, contentSize.y - viewportSize.y);
            }

            canvasContent.anchoredPosition = position;
        }

        private Vector2 GetContentSize()
        {
            Vector2 size = canvasContent != null ? canvasContent.rect.size : Vector2.zero;
            if (size.x <= 0f || size.y <= 0f)
            {
                size = canvasContent != null ? canvasContent.sizeDelta : DefaultCanvasContentSize;
            }

            // 画布整体缩放后，视口/夹紧逻辑必须用屏幕上的有效尺寸，否则会允许拖出空白。
            return size * CanvasZoom;
        }

        private RectTransform GetViewport()
        {
            if (canvasContent == null)
            {
                return null;
            }

            return canvasContent.parent as RectTransform;
        }

        private Canvas GetRootCanvas()
        {
            Canvas canvas = GetComponentInParent<Canvas>();
            return canvas != null ? canvas.rootCanvas : null;
        }

        private Camera GetCanvasCamera()
        {
            Canvas canvas = GetRootCanvas();
            if (canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay)
            {
                return null;
            }

            return canvas.worldCamera;
        }

        // ───────────────────────────── 构建期辅助（T5SceneBuilder 使用） ─────────────────────────────

        /// <summary>内容画布尺寸：按参考坐标等比缩放，保证 20 节点清晰且不重叠。</summary>
        public static Vector2 DefaultCanvasContentSize
        {
            get { return new Vector2(1660f, 1056f); }
        }

        /// <summary>画布内边距：参考图最外圈节点（u25/u36）贴边，留白避免被视口裁掉。</summary>
        public const float CanvasContentPadding = 120f;

        /// <summary>整幅画布的显示缩放：1660*0.68=1128.8 &lt; 1132，七列横向完整入镜。</summary>
        public const float CanvasZoom = 0.60f;

        /// <summary>缩放后的有效画布尺寸（视口夹紧/拖动使用）。</summary>
        public static Vector2 ScaledCanvasContentSize
        {
            get
            {
                Vector2 size = DefaultCanvasContentSize;
                return new Vector2(size.x * CanvasZoom, size.y * CanvasZoom);
            }
        }

        /// <summary>画布内节点中心位置（左上角原点，y 向下为负数）。</summary>
        public static Vector2 GetContentPosition(SkillTreeNodeDefinition node)
        {
            if (node == null)
            {
                return Vector2.zero;
            }

            Vector2 size = DefaultCanvasContentSize;
            float usableWidth = Mathf.Max(1f, size.x - CanvasContentPadding * 2f);
            float usableHeight = Mathf.Max(1f, size.y - CanvasContentPadding * 2f);
            return new Vector2(
                CanvasContentPadding + node.NormalizedPosition.x * usableWidth,
                -(CanvasContentPadding + node.NormalizedPosition.y * usableHeight));
        }

        /// <summary>节点外框尺寸：根节点 132×132，其余 176×80（M5 重制）。</summary>
        public static Vector2 GetNodeSize(SkillTreeNodeDefinition node)
        {
            return node != null && node.Type == SkillTreeNodeType.Root
                ? new Vector2(132f, 132f)
                : new Vector2(176f, 96f);
        }

        /// <summary>P1-A 初始聚焦的内容点（画布左上角原点，y 向下为负）：u1/u40/u41 完整、u36 上沿入镜。</summary>
        public static readonly Vector2 InitialFocusContentPoint = new Vector2(830f, -215f);

        /// <summary>连线端点/中点位置（左上角原点坐标系，y 向下为负数）。</summary>
        public static void GetEdgeGeometry(SkillTreeNodeDefinition from, SkillTreeNodeDefinition to,
            out Vector2 midpoint, out float length, out float angleDegrees)
        {
            Vector2 a = GetContentPosition(from);
            Vector2 b = GetContentPosition(to);
            midpoint = (a + b) * 0.5f;
            Vector2 delta = b - a;
            length = delta.magnitude;
            angleDegrees = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
        }

        /// <summary>按 id 取目录节点，未知返回 null。</summary>
        public static SkillTreeNodeDefinition GetCatalogNode(string nodeId)
        {
            return SkillTreeCatalog.GetNode(nodeId);
        }

        /// <summary>按索引取目录节点（越界返回 null）。</summary>
        public static SkillTreeNodeDefinition GetCatalogNode(int index)
        {
            IReadOnlyList<SkillTreeNodeDefinition> nodes = SkillTreeCatalog.Nodes;
            if (index < 0 || index >= nodes.Count)
            {
                return null;
            }

            return nodes[index];
        }

        /// <summary>目录索引（未知返回 0）。</summary>
        public static int IndexOfNode(string nodeId)
        {
            IReadOnlyList<SkillTreeNodeDefinition> nodes = SkillTreeCatalog.Nodes;
            for (int i = 0; i < nodes.Count; i++)
            {
                if (nodes[i] != null && nodes[i].Id == nodeId)
                {
                    return i;
                }
            }

            return 0;
        }

        // ───────────────────────────── 数据刷新 ─────────────────────────────

        private void TryEnsureService()
        {
            PlayerSkillTreeService service = PlayerSkillTreeService.Active;
            if (service == null)
            {
                PlayerSkillController controller = UnityEngine.Object.FindObjectOfType<PlayerSkillController>();
                if (controller != null)
                {
                    service = PlayerSkillTreeService.EnsureFor(controller);
                }
            }

            if (service != null && !service.IsInitialized)
            {
                TryInitializeFromSave(service);
            }

            if (service != _service)
            {
                UnsubscribeService();
                _service = service;
                SubscribeService();
            }
        }

        private void TryInitializeFromSave(PlayerSkillTreeService service)
        {
            try
            {
                ISaveService save = _fallbackSaveService;
                if (save == null)
                {
                    save = new SaveService();
                    _fallbackSaveService = save;
                }

                int slotIndex = Mathf.Max(0, RunSessionContext.ActiveSlotIndex);
                string mercenaryId = string.IsNullOrEmpty(RunSessionContext.ActiveMercenaryId)
                    ? RunSessionContext.DefaultMercenaryId
                    : RunSessionContext.ActiveMercenaryId;
                service.InitializeFromSave(save, slotIndex, mercenaryId);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[SkillTreePlaceholderUI] 技能树从存档初始化失败：" + exception.Message);
            }
        }

        private void SubscribeService()
        {
            if (_service == null)
            {
                return;
            }

            _service.Changed += HandleServiceChanged;
        }

        private void UnsubscribeService()
        {
            if (_service == null)
            {
                return;
            }

            _service.Changed -= HandleServiceChanged;
        }

        private void HandleServiceChanged()
        {
            RefreshAll();
        }

        private void RefreshStaticTexts()
        {
            if (titleText != null)
            {
                titleText.text = ConfigUITexts.SkillTree.Title;
            }

            if (pointsText != null)
            {
                string points = _service != null && _service.IsInitialized
                    ? _service.AvailablePoints.ToString()
                    : "--";
                pointsText.text = UIText.Format(ConfigUITexts.SkillTree.PointsFormat, points);
            }

            if (expText != null)
            {
                if (_service != null && _service.IsInitialized)
                {
                    int perPoint = Mathf.Max(1, SkillTreeCatalog.ExpPerSkillPoint);
                    int progress = perPoint - Mathf.Clamp(_service.ExpToNextPoint, 0, perPoint);
                    if (progress >= perPoint)
                    {
                        progress = 0;
                    }

                    expText.text = UIText.Format(
                        ConfigUITexts.SkillTree.ProgressFormat, progress, perPoint, _service.SkillKillExp);
                }
                else
                {
                    expText.text = UIText.Format(
                        ConfigUITexts.SkillTree.ProgressNone, Mathf.Max(1, SkillTreeCatalog.ExpPerSkillPoint));
                }
            }

            if (summaryText != null)
            {
                summaryText.text = BuildSummaryText();
            }

            if (noticeText != null)
            {
                noticeText.text = ConfigUITexts.SkillTree.NoticeDrag;
            }

            if (resetViewLabel != null)
            {
                resetViewLabel.text = ConfigUITexts.SkillTree.ResetView;
            }

            if (pointsHintText != null)
            {
                pointsHintText.text = BuildResourceLine();
            }
        }

        /// <summary>详情区资源行：实时可用技能点与击杀进度（如 15/30），保证底部区域也能读到。</summary>
        private string BuildResourceLine()
        {
            if (_service == null || !_service.IsInitialized)
            {
                return UIText.Format(
                    ConfigUITexts.SkillTree.ResourceLineNone, Mathf.Max(1, SkillTreeCatalog.ExpPerSkillPoint));
            }

            int perPoint = Mathf.Max(1, SkillTreeCatalog.ExpPerSkillPoint);
            int progress = perPoint - Mathf.Clamp(_service.ExpToNextPoint, 0, perPoint);
            if (progress >= perPoint)
            {
                progress = 0;
            }

            return UIText.Format(
                ConfigUITexts.SkillTree.ResourceLine, _service.AvailablePoints, progress, perPoint);
        }

        private string BuildSummaryText()
        {
            IReadOnlyList<SkillTreeNodeDefinition> nodes = SkillTreeCatalog.Nodes;
            int total = nodes.Count;
            int unlocked = 0;
            int leftTotal = 0;
            int leftUnlocked = 0;
            int rightTotal = 0;
            int rightUnlocked = 0;
            int shieldTotal = 0;
            int shieldUnlocked = 0;
            for (int i = 0; i < nodes.Count; i++)
            {
                SkillTreeNodeDefinition node = nodes[i];
                if (node == null)
                {
                    continue;
                }

                bool isUnlocked = _service != null && _service.IsInitialized && _service.IsUnlocked(node.Id);
                if (node.Id == SkillTreeCatalog.RootNodeId)
                {
                    isUnlocked = true;
                }

                if (isUnlocked)
                {
                    unlocked++;
                }

                string branch = ResolveBranchName(node);
                if (branch == ConfigUITexts.SkillTree.BranchSword)
                {
                    leftTotal++;
                    if (isUnlocked)
                    {
                        leftUnlocked++;
                    }
                }
                else if (branch == ConfigUITexts.SkillTree.BranchHoly)
                {
                    rightTotal++;
                    if (isUnlocked)
                    {
                        rightUnlocked++;
                    }
                }
                else if (branch == ConfigUITexts.SkillTree.BranchShield)
                {
                    shieldTotal++;
                    if (isUnlocked)
                    {
                        shieldUnlocked++;
                    }
                }
            }

            return UIText.Format(ConfigUITexts.SkillTree.SummaryLine, unlocked, total, leftUnlocked, leftTotal)
                + "  " + UIText.Format(ConfigUITexts.SkillTree.SummaryBranchLine,
                    rightUnlocked, rightTotal, shieldUnlocked, shieldTotal);
        }

        private void RefreshNodeStates()
        {
            for (int i = 0; i < _states.Length; i++)
            {
                SkillTreeNodeDefinition node = GetCatalogNode(i);
                if (node == null)
                {
                    _states[i] = NodeState.Unavailable;
                    _stateReasons[i] = ConfigUITexts.SkillTree.StateUnknownNode;
                    continue;
                }

                if (node.Type == SkillTreeNodeType.Placeholder)
                {
                    _states[i] = NodeState.Placeholder;
                    _stateReasons[i] = ConfigUITexts.SkillTree.StateComingSoon;
                    continue;
                }

                bool initialized = _service != null && _service.IsInitialized;
                bool unlocked = initialized && (_service.IsUnlocked(node.Id) || node.Type == SkillTreeNodeType.Root);
                if (!initialized)
                {
                    _states[i] = node.Type == SkillTreeNodeType.Root ? NodeState.Root : NodeState.Unavailable;
                    _stateReasons[i] = ConfigUITexts.SkillTree.StateUninitialized;
                    continue;
                }

                if (unlocked)
                {
                    _states[i] = node.Type == SkillTreeNodeType.Root ? NodeState.Root : NodeState.Unlocked;
                    _stateReasons[i] = ConfigUITexts.SkillTree.StateUnlocked;
                    continue;
                }

                string reason;
                if (_service.CanUnlock(node.Id, out reason))
                {
                    _states[i] = NodeState.Unlockable;
                    _stateReasons[i] = ConfigUITexts.SkillTree.StateUnlockable;
                }
                else
                {
                    _states[i] = NodeState.Locked;
                    _stateReasons[i] = string.IsNullOrEmpty(reason) ? ConfigUITexts.SkillTree.StatePrereqMissing : reason;
                }
            }
        }

        private void RefreshNodeVisuals()
        {
            for (int i = 0; i < _states.Length; i++)
            {
                SkillTreeNodeDefinition node = GetCatalogNode(i);
                Image background = GetAt(nodeBackgrounds, i);
                Image border = GetAt(nodeBorders, i);
                TextMeshProUGUI label = GetAt(nodeLabels, i);
                TextMeshProUGUI stateLabel = GetAt(nodeStateLabels, i);
                Image highlight = GetAt(nodeHighlights, i);

                NodeState state = _states[i];
                Color fill;
                Color borderColor;
                Color textColor;
                string stateText;
                switch (state)
                {
                    case NodeState.Unlocked:
                        fill = UnlockedFillColor;
                        borderColor = UnlockedBorderColor;
                        textColor = UnlockedTextColor;
                        stateText = ConfigUITexts.SkillTree.StateUnlocked;
                        break;
                    case NodeState.Unlockable:
                        fill = UnlockableFillColor;
                        borderColor = UnlockableBorderColor;
                        textColor = UnlockableTextColor;
                        stateText = ConfigUITexts.SkillTree.StateUnlockable;
                        break;
                    case NodeState.Locked:
                        fill = LockedFillColor;
                        borderColor = LockedBorderColor;
                        textColor = LockedTextColor;
                        stateText = ConfigUITexts.SkillTree.StatePrereqUnsatisfied;
                        break;
                    case NodeState.Placeholder:
                        fill = PlaceholderFillColor;
                        borderColor = PlaceholderBorderColor;
                        textColor = PlaceholderNodeTextColor;
                        stateText = ConfigUITexts.SkillTree.StateComingSoon;
                        break;
                    case NodeState.Root:
                        fill = RootFillColor;
                        borderColor = UnlockedBorderColor;
                        textColor = UnlockedTextColor;
                        stateText = ConfigUITexts.SkillTree.Core;
                        break;
                    default:
                        fill = LockedFillColor;
                        borderColor = LockedBorderColor;
                        textColor = LockedTextColor;
                        stateText = ConfigUITexts.SkillTree.StateNotInitialized;
                        break;
                }

                if (background != null)
                {
                    background.color = fill;
                }

                if (border != null)
                {
                    SetNodeBorderColor(border, borderColor);
                }

                if (label != null)
                {
                    label.color = textColor;
                    label.text = node != null ? SafeText(node.DisplayName) : ConfigUITexts.SkillTree.StateUnknownNode;
                }

                if (stateLabel != null)
                {
                    stateLabel.color = textColor;
                    stateLabel.text = stateText;
                }

                if (highlight != null)
                {
                    highlight.enabled = i == _selectedIndex;
                    highlight.color = SelectionColor;
                }

                Button button = GetAt(nodeButtons, i);
                if (button != null)
                {
                    button.interactable = state != NodeState.Unavailable;
                }
            }
        }

        /// <summary>占位卡边框是「DashedBorder」容器下的多段虚线，需整组统一着色。</summary>
        private static void SetNodeBorderColor(Image border, Color color)
        {
            if (border == null)
            {
                return;
            }

            border.color = color;
            Transform parent = border.transform.parent;
            if (parent == null || parent.name != "DashedBorder")
            {
                return;
            }

            Image[] dashes = parent.GetComponentsInChildren<Image>(true);
            for (int i = 0; i < dashes.Length; i++)
            {
                if (dashes[i] != null)
                {
                    dashes[i].color = color;
                }
            }
        }

        /// <summary>视口外的节点整卡隐藏，避免贴边露出半截卡或压到详情面板；拖回视口后再显示。</summary>
        private void RefreshNodeVisibility()
        {
            RectTransform viewport = GetViewport();
            if (viewport == null || nodeButtons == null)
            {
                return;
            }

            Rect viewportRect = GetWorldRect(viewport);
            for (int i = 0; i < _states.Length; i++)
            {
                Button button = GetAt(nodeButtons, i);
                RectTransform rect = button != null ? button.transform as RectTransform : null;
                if (rect == null)
                {
                    continue;
                }

                bool visible = OverlapRatio(viewportRect, GetWorldRect(rect)) >= 0.98f;
                if (rect.gameObject.activeSelf != visible)
                {
                    rect.gameObject.SetActive(visible);
                }
            }

            // 分支标题条与卡片同一规则：未完整入镜就整条隐藏，避免视口边缘只剩「术」「圣」孤字。
            if (_branchBanners == null)
            {
                _branchBanners = new List<RectTransform>();
                if (canvasContent != null)
                {
                    for (int i = 0; i < canvasContent.childCount; i++)
                    {
                        Transform child = canvasContent.GetChild(i);
                        if (child != null && child.name.StartsWith("BranchBanner_"))
                        {
                            _branchBanners.Add(child as RectTransform);
                        }
                    }
                }
            }

            for (int i = 0; i < _branchBanners.Count; i++)
            {
                RectTransform banner = _branchBanners[i];
                if (banner == null)
                {
                    continue;
                }

                bool visible = OverlapRatio(viewportRect, GetWorldRect(banner)) >= 0.99f;
                if (banner.gameObject.activeSelf != visible)
                {
                    banner.gameObject.SetActive(visible);
                }
            }
        }

        private static Rect GetWorldRect(RectTransform rect)
        {
            Vector3[] corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            return Rect.MinMaxRect(corners[0].x, corners[0].y, corners[2].x, corners[2].y);
        }

        /// <summary>卡片落在视口内的面积比例：未完整入镜即整卡隐藏，拖回后再显示（避免半截卡/浮字）。</summary>
        private static float OverlapRatio(Rect viewport, Rect card)
        {
            float xMin = Mathf.Max(viewport.xMin, card.xMin);
            float xMax = Mathf.Min(viewport.xMax, card.xMax);
            float yMin = Mathf.Max(viewport.yMin, card.yMin);
            float yMax = Mathf.Min(viewport.yMax, card.yMax);
            if (xMax <= xMin || yMax <= yMin)
            {
                return 0f;
            }

            float area = Mathf.Max(1f, card.width * card.height);
            return (xMax - xMin) * (yMax - yMin) / area;
        }

        private bool IsNodeOnScreen(string nodeId)
        {
            int index = IndexOfNode(nodeId);
            Button button = index >= 0 ? GetAt(nodeButtons, index) : null;
            return button == null || button.gameObject.activeSelf;
        }

        private void RefreshEdgeVisuals()
        {
            IReadOnlyList<SkillTreeEdgeDefinition> edges = SkillTreeCatalog.Edges;
            int edgeCount = Mathf.Min(ExpectedEdgeCount, edges.Count);
            for (int i = 0; i < edgeCount; i++)
            {
                Image line = GetAt(edgeImages, i);
                RectTransform group = GetAt(nodeLinkGroups, i);
                if (line == null && group == null)
                {
                    continue;
                }

                SkillTreeEdgeDefinition edge = edges[i];
                int fromIndex = edge != null ? IndexOfNode(edge.From) : -1;
                int toIndex = edge != null ? IndexOfNode(edge.To) : -1;
                if (fromIndex < 0 || toIndex < 0)
                {
                    SetEdgeGroupColor(group, line, EdgeLockedColor, false);
                    continue;
                }

                SkillTreeNodeDefinition fromNode = GetCatalogNode(fromIndex);
                NodeState fromState = _states[fromIndex];
                NodeState toState = _states[toIndex];

                Color color;
                // 任一端节点在视口外（u36/u42/u24 等）时整组连线隐藏，避免视口边缘留下孤立短线/折段。
                bool visible = IsNodeOnScreen(edge.From) && IsNodeOnScreen(edge.To);
                if (toState == NodeState.Placeholder || fromState == NodeState.Placeholder)
                {
                    color = EdgePlaceholderColor;
                }
                else if (toState == NodeState.Unlocked || toState == NodeState.Root)
                {
                    Color branch = BranchColorOf(fromNode);
                    branch.a = 0.95f;
                    color = branch;
                }
                else if (toState == NodeState.Unlockable)
                {
                    color = EdgeUnlockableColor;
                }
                else
                {
                    color = EdgeLockedColor;
                }

                SetEdgeGroupColor(group, line, color, visible);
            }

            for (int i = edgeCount; i < ExpectedEdgeCount; i++)
            {
                Image line = GetAt(edgeImages, i);
                RectTransform group = GetAt(nodeLinkGroups, i);
                SetEdgeGroupColor(group, line, EdgeLockedColor, false);
            }
        }

        private static void SetEdgeGroupColor(RectTransform group, Image fallback, Color color, bool visible)
        {
            if (group != null)
            {
                group.gameObject.SetActive(visible);
                Image[] images = group.GetComponentsInChildren<Image>(true);
                for (int i = 0; i < images.Length; i++)
                {
                    if (images[i] != null)
                    {
                        images[i].color = color;
                    }
                }
            }

            if (fallback != null)
            {
                fallback.color = color;
                fallback.enabled = visible;
            }
        }

        private void RefreshDetails()
        {
            SkillTreeNodeDefinition node = CurrentNode;
            if (node == null)
            {
                if (descriptionTitleText != null) descriptionTitleText.text = ConfigUITexts.SkillTree.DetailTitle;
                if (descriptionMetaText != null) descriptionMetaText.text = string.Empty;
                if (descriptionText != null) descriptionText.text = string.Empty;
                if (detailStatusText != null) detailStatusText.text = string.Empty;
                return;
            }

            NodeState state = _states[Mathf.Clamp(_selectedIndex, 0, _states.Length - 1)];
            if (descriptionTitleText != null)
            {
                descriptionTitleText.text = SafeText(node.DisplayName);
                descriptionTitleText.color = state == NodeState.Placeholder
                    ? PlaceholderNodeTextColor
                    : (state == NodeState.Unlockable ? UnlockableFillColor : UnlockedFillColor);
            }

            if (descriptionMetaText != null)
            {
                string costText = node.PointCost > 0
                    ? UIText.Format(ConfigUITexts.SkillTree.DetailCostFormat, node.PointCost)
                    : ConfigUITexts.SkillTree.DetailFree;
                descriptionMetaText.text = UIText.Format(
                    ConfigUITexts.SkillTree.DetailMeta,
                    ResolveBranchName(node),
                    TypeLabelOf(node),
                    costText,
                    StateTextOf(state));
            }

            if (descriptionText != null)
            {
                string effect = SafeText(node.Description);
                if (node.Type == SkillTreeNodeType.SkillUnlock)
                {
                    effect = effect + UIText.Format(ConfigUITexts.SkillTree.DetailSkillUnlock, SafeText(node.DisplayName));
                }

                if (node.Type == SkillTreeNodeType.Placeholder)
                {
                    effect = effect + ConfigUITexts.SkillTree.DetailPlaceholderNote;
                }

                if (ResolveBranchName(node) == ConfigUITexts.SkillTree.BranchConverge && node.Prerequisites != null
                    && node.Prerequisites.Count > 1)
                {
                    effect = effect + ConfigUITexts.SkillTree.DetailConvergeNote;
                }

                descriptionText.text = effect;
            }

            if (detailStatusText != null)
            {
                detailStatusText.text = string.IsNullOrEmpty(_lastStatus)
                    ? BuildNodeHint(node, state)
                    : _lastStatus;
                detailStatusText.color = MutedColor;
            }
        }

        /// <summary>详情区状态行：优先展示前置条件与满足状态，再附当前可操作性结论。</summary>
        private string BuildNodeHint(SkillTreeNodeDefinition node, NodeState state)
        {
            string prerequisites = BuildPrerequisiteCompact(node);

            if (state == NodeState.Placeholder)
            {
                return prerequisites + ConfigUITexts.SkillTree.HintComingSoon;
            }

            if (state == NodeState.Unlocked || state == NodeState.Root)
            {
                if (node.Type == SkillTreeNodeType.SkillUnlock)
                {
                    return prerequisites + ConfigUITexts.SkillTree.HintUnlockedEquippable;
                }

                return prerequisites + ConfigUITexts.SkillTree.HintUnlocked;
            }

            if (_service == null || !_service.IsInitialized)
            {
                return prerequisites + ConfigUITexts.SkillTree.HintUninitialized;
            }

            if (_service.CanUnlock(node.Id))
            {
                return prerequisites + UIText.Format(ConfigUITexts.SkillTree.HintLearnable, node.PointCost);
            }

            return prerequisites + (_service.AvailablePoints < node.PointCost
                ? ConfigUITexts.SkillTree.HintPointsShort
                : ConfigUITexts.SkillTree.HintPrereqShort);
        }

        /// <summary>紧凑前置条件文本，用于 800 宽的详情状态行。</summary>
        private string BuildPrerequisiteCompact(SkillTreeNodeDefinition node)
        {
            IReadOnlyList<string> prerequisites = node != null ? node.Prerequisites : null;
            if (prerequisites == null || prerequisites.Count == 0)
            {
                return ConfigUITexts.SkillTree.PrereqNoneShort;
            }

            System.Text.StringBuilder builder = new System.Text.StringBuilder(ConfigUITexts.SkillTree.PrereqPrefixShort);
            for (int i = 0; i < prerequisites.Count; i++)
            {
                string prerequisiteId = prerequisites[i];
                SkillTreeNodeDefinition prerequisite = SkillTreeCatalog.GetNode(prerequisiteId);
                string name = prerequisite != null ? SafeText(prerequisite.DisplayName) : prerequisiteId;
                if (!string.IsNullOrEmpty(name) && name.StartsWith(prerequisiteId + " ", System.StringComparison.Ordinal))
                {
                    name = name.Substring(prerequisiteId.Length + 1);
                }
                bool satisfied = prerequisite != null && prerequisite.Type == SkillTreeNodeType.Root;
                if (!satisfied && _service != null && _service.IsInitialized)
                {
                    satisfied = _service.IsUnlocked(prerequisiteId);
                }

                if (i > 0)
                {
                    builder.Append(" · ");
                }

                builder.Append(UIText.Format(
                    satisfied
                        ? ConfigUITexts.SkillTree.PrereqItemUnlockedShort
                        : ConfigUITexts.SkillTree.PrereqItemLockedShort,
                    name));
            }

            return builder.ToString();
        }

        private void RefreshActionButtons()
        {
            SkillTreeNodeDefinition node = CurrentNode;
            bool initialized = _service != null && _service.IsInitialized;
            bool isSkill = node != null && node.Type == SkillTreeNodeType.SkillUnlock;
            bool unlocked = initialized && node != null
                && (_service.IsUnlocked(node.Id) || node.Type == SkillTreeNodeType.Root);
            bool canUnlock = initialized && node != null && _service.CanUnlock(node.Id);

            if (addPointButton != null)
            {
                addPointButton.interactable = initialized && node != null && canUnlock
                    && node.Type != SkillTreeNodeType.Placeholder && node.Type != SkillTreeNodeType.Root;
            }

            if (addPointLabel != null)
            {
                if (node == null)
                {
                    addPointLabel.text = ConfigUITexts.SkillTree.AddPointNoneSelected;
                }
                else if (node.Type == SkillTreeNodeType.Placeholder)
                {
                    addPointLabel.text = ConfigUITexts.SkillTree.StateComingSoon;
                }
                else if (node.Type == SkillTreeNodeType.Root)
                {
                    addPointLabel.text = ConfigUITexts.SkillTree.TypeRoot;
                }
                else if (unlocked)
                {
                    addPointLabel.text = ConfigUITexts.SkillTree.StateUnlocked;
                }
                else if (!initialized)
                {
                    addPointLabel.text = ConfigUITexts.SkillTree.StateUninitialized;
                }
                else if (canUnlock)
                {
                    addPointLabel.text = UIText.Format(ConfigUITexts.SkillTree.AddPointLearn, node.PointCost);
                }
                else
                {
                    addPointLabel.text = ConfigUITexts.SkillTree.AddPointUnavailable;
                }
            }

            if (equipQButton != null)
            {
                equipQButton.gameObject.SetActive(node != null && isSkill);
                equipQButton.interactable = isSkill && unlocked;
            }

            if (equipEButton != null)
            {
                equipEButton.gameObject.SetActive(node != null && isSkill);
                equipEButton.interactable = isSkill && unlocked;
            }

            if (equipQLabel != null)
            {
                equipQLabel.text = isSkill && !unlocked
                    ? ConfigUITexts.SkillTree.EquipLocked
                    : ConfigUITexts.SkillTree.EquipQ;
            }

            if (equipELabel != null)
            {
                equipELabel.text = isSkill && !unlocked
                    ? ConfigUITexts.SkillTree.EquipLocked
                    : ConfigUITexts.SkillTree.EquipE;
            }
        }

        // ───────────────────────────── 按钮回调 ─────────────────────────────

        private void OnUnlockClicked()
        {
            SkillTreeNodeDefinition node = CurrentNode;
            if (node == null || _service == null || !_service.IsInitialized)
            {
                _lastStatus = ConfigUITexts.SkillTree.StatusUninitializedAdd;
                RefreshDetails();
                return;
            }

            string reason;
            if (_service.TryUnlock(node.Id, out reason))
            {
                _lastStatus = UIText.Format(ConfigUITexts.SkillTree.StatusUnlockedNode, SafeText(node.DisplayName));
            }
            else
            {
                _lastStatus = string.IsNullOrEmpty(reason) ? ConfigUITexts.SkillTree.StatusAddFailed : reason;
            }

            RefreshAll();
        }

        private void OnEquipClicked(int slotIndex)
        {
            SkillTreeNodeDefinition node = CurrentNode;
            if (node == null || _service == null || !_service.IsInitialized)
            {
                _lastStatus = ConfigUITexts.SkillTree.StatusUninitializedEquip;
                RefreshDetails();
                return;
            }

            string reason;
            bool equipped = _service.TryEquipUnlockedSkill(node.Id, slotIndex, out reason);
            _lastStatus = string.IsNullOrEmpty(reason)
                ? (equipped ? ConfigUITexts.SkillTree.StatusEquipped : ConfigUITexts.SkillTree.StatusEquipFailed)
                : reason;

            if (equipped)
            {
                RefreshHudSkills();
            }

            RefreshAll();
        }

        private void RefreshHudSkills()
        {
            PlayerSkillController controller = GetPlayerSkillController();
            if (controller == null)
            {
                return;
            }

            // SetSlotDefinition 会触发 PlayerSkillController.SlotDefinitionChanged，
            // PlayerHudUI.BindSkills 已订阅该事件并刷新技能图标与冷却。
            PlayerHudUI hud = UnityEngine.Object.FindObjectOfType<PlayerHudUI>();
            if (hud != null && !hud.AreSkillsBound)
            {
                hud.BindSkills(controller);
            }
        }

        private PlayerSkillController GetPlayerSkillController()
        {
            if (_service != null && _service.gameObject != null)
            {
                PlayerSkillController own = _service.GetComponent<PlayerSkillController>();
                if (own != null)
                {
                    return own;
                }
            }

            return UnityEngine.Object.FindObjectOfType<PlayerSkillController>();
        }

        private void OnResetViewClicked()
        {
            ResetCanvasView();
            _lastStatus = ConfigUITexts.SkillTree.StatusCanvasReset;
            RefreshDetails();
        }

        private void OnNodeClicked(int index)
        {
            SelectNode(index);
        }

        // ───────────────────────────── 绑定与解绑 ─────────────────────────────

        private void WireAll()
        {
            if (_wired)
            {
                return;
            }

            _wired = true;
            WireButtonArray(nodeButtons, OnNodeClicked);

            if (resetViewButton != null)
            {
                resetViewButton.onClick.AddListener(OnResetViewClicked);
            }

            if (addPointButton != null)
            {
                addPointButton.onClick.AddListener(OnUnlockClicked);
            }

            if (equipQButton != null)
            {
                equipQButton.onClick.AddListener(OnEquipQClicked);
            }

            if (equipEButton != null)
            {
                equipEButton.onClick.AddListener(OnEquipEClicked);
            }
        }

        private void UnwireAll()
        {
            if (!_wired)
            {
                return;
            }

            _wired = false;
            UnwireButtonArray(nodeButtons);

            if (resetViewButton != null)
            {
                resetViewButton.onClick.RemoveListener(OnResetViewClicked);
            }

            if (addPointButton != null)
            {
                addPointButton.onClick.RemoveListener(OnUnlockClicked);
            }

            if (equipQButton != null)
            {
                equipQButton.onClick.RemoveListener(OnEquipQClicked);
            }

            if (equipEButton != null)
            {
                equipEButton.onClick.RemoveListener(OnEquipEClicked);
            }
        }

        private void OnEquipQClicked()
        {
            OnEquipClicked(PlayerSkillController.SlotQ);
        }

        private void OnEquipEClicked()
        {
            OnEquipClicked(PlayerSkillController.SlotE);
        }

        private static void WireButtonArray(Button[] buttons, Action<int> handler)
        {
            if (buttons == null)
            {
                return;
            }

            for (int i = 0; i < buttons.Length; i++)
            {
                Button button = buttons[i];
                if (button == null)
                {
                    continue;
                }

                int index = i;
                button.onClick.RemoveAllListeners();
                button.onClick.AddListener(delegate { handler(index); });
            }
        }

        private static void UnwireButtonArray(Button[] buttons)
        {
            if (buttons == null)
            {
                return;
            }

            for (int i = 0; i < buttons.Length; i++)
            {
                if (buttons[i] != null)
                {
                    buttons[i].onClick.RemoveAllListeners();
                }
            }
        }

        // ───────────────────────────── 文本与分支辅助 ─────────────────────────────

        /// <summary>替换 cat SDF 可能缺字的符号，保证 TextMeshPro 正常显示。</summary>
        public static string SafeText(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            return text
                .Replace('「', '【')
                .Replace('」', '】')
                .Replace('★', '*')
                .Replace('●', '*')
                .Replace('→', '-');
        }

        /// <summary>分支归属：核心 / 剑术分支 / 圣光分支 / 盾卫分支 / 双分支汇聚。</summary>
        public static string ResolveBranchName(SkillTreeNodeDefinition node)
        {
            if (node == null)
            {
                return ConfigUITexts.Common.Unknown;
            }

            if (node.Type == SkillTreeNodeType.Root || node.Id == SkillTreeCatalog.RootNodeId)
            {
                return ConfigUITexts.SkillTree.Core;
            }

            if (node.Id == "u3")
            {
                return ConfigUITexts.SkillTree.BranchSword;
            }

            if (node.Id == "u4")
            {
                return ConfigUITexts.SkillTree.BranchHoly;
            }

            if (node.Id == "u1")
            {
                return ConfigUITexts.SkillTree.BranchShield;
            }

            bool sword = false;
            bool holy = false;
            bool shield = false;
            CollectBranches(node, 0, ref sword, ref holy, ref shield);
            if (sword && holy)
            {
                return ConfigUITexts.SkillTree.BranchConverge;
            }

            if (shield)
            {
                return ConfigUITexts.SkillTree.BranchShield;
            }

            if (sword)
            {
                return ConfigUITexts.SkillTree.BranchSword;
            }

            if (holy)
            {
                return ConfigUITexts.SkillTree.BranchHoly;
            }

            return ConfigUITexts.SkillTree.Core;
        }

        private static void CollectBranches(
            SkillTreeNodeDefinition node, int depth, ref bool sword, ref bool holy, ref bool shield)
        {
            if (node == null || depth > 8)
            {
                return;
            }

            IReadOnlyList<string> prerequisites = node.Prerequisites;
            for (int i = 0; i < prerequisites.Count; i++)
            {
                string prerequisite = prerequisites[i];
                if (prerequisite == "u3")
                {
                    sword = true;
                    continue;
                }

                if (prerequisite == "u4")
                {
                    holy = true;
                    continue;
                }

                if (prerequisite == "u1")
                {
                    shield = true;
                    continue;
                }

                if (prerequisite == SkillTreeCatalog.RootNodeId)
                {
                    continue;
                }

                CollectBranches(SkillTreeCatalog.GetNode(prerequisite), depth + 1, ref sword, ref holy, ref shield);
            }
        }

        /// <summary>节点分支主色（连线与图标使用）。</summary>
        public static Color BranchColorOf(SkillTreeNodeDefinition node)
        {
            if (node == null)
            {
                return TerminalBranchColor;
            }

            switch (node.Id)
            {
                case "u3":
                case "u7":
                case "u10":
                case "u8":
                case "u11":
                    return SwordBranchColor;
                case "u4":
                case "u22":
                case "u19":
                case "u21":
                case "u20":
                case "u25":
                case "u24":
                    return HolyBranchColor;
                case "u1":
                case "u40":
                case "u41":
                case "u42":
                    return ShieldBranchColor;
                default:
                    return TerminalBranchColor;
            }
        }

        /// <summary>节点类型标签：占位符保持 [占位符] 文案供探针与 UI 识别。</summary>
        public static string TypeLabelOf(SkillTreeNodeDefinition node)
        {
            if (node == null)
            {
                return ConfigUITexts.Common.Unknown;
            }

            switch (node.Type)
            {
                case SkillTreeNodeType.Root:
                    return ConfigUITexts.SkillTree.TypeRoot;
                case SkillTreeNodeType.StatBoost:
                    return ConfigUITexts.SkillTree.TypeStatBoost;
                case SkillTreeNodeType.SkillUnlock:
                    return ConfigUITexts.SkillTree.TypeSkillUnlock;
                case SkillTreeNodeType.Placeholder:
                    return ConfigUITexts.SkillTree.StatePlaceholderBracket;
                default:
                    return ConfigUITexts.Common.Unknown;
            }
        }

        /// <summary>节点强调色（M4 兼容：属性青蓝 / 技能金橙 / 占位灰暗）。</summary>
        public static Color AccentOf(NodeKind kind)
        {
            switch (kind)
            {
                case NodeKind.StatBoost:
                    return StatAccentColor;
                case NodeKind.SkillUnlock:
                    return SkillAccentColor;
                default:
                    return PlaceholderAccentColor;
            }
        }

        /// <summary>节点标签色（M4 兼容）。</summary>
        public static Color LabelColorOf(NodeKind kind)
        {
            switch (kind)
            {
                case NodeKind.StatBoost:
                    return StatLabelColor;
                case NodeKind.SkillUnlock:
                    return SkillLabelColor;
                default:
                    return PlaceholderLabelColor;
            }
        }

        /// <summary>节点徽标文案（M4 兼容）。</summary>
        public static string BadgeOf(NodeKind kind)
        {
            switch (kind)
            {
                case NodeKind.StatBoost:
                    return ConfigUITexts.SkillTree.BadgeStat;
                case NodeKind.SkillUnlock:
                    return ConfigUITexts.SkillTree.BadgeSkill;
                default:
                    return ConfigUITexts.SkillTree.StatePlaceholderBracket;
            }
        }

        /// <summary>节点类型名称（M4 兼容）。</summary>
        public static string TypeNameOf(NodeKind kind)
        {
            switch (kind)
            {
                case NodeKind.StatBoost:
                    return ConfigUITexts.SkillTree.TypeStatBoost;
                case NodeKind.SkillUnlock:
                    return ConfigUITexts.SkillTree.TypeSkillUnlock;
                default:
                    return ConfigUITexts.SkillTree.StatePlaceholder;
            }
        }

        /// <summary>按旧槽位索引取节点定义（M4 兼容，越界返回最后一条）。</summary>
        public static NodeDefinition GetNodeDefinition(int index)
        {
            if (NodeCatalog == null || NodeCatalog.Length == 0)
            {
                return default(NodeDefinition);
            }

            return NodeCatalog[Mathf.Clamp(index, 0, NodeCatalog.Length - 1)];
        }

        private static string StateTextOf(NodeState state)
        {
            switch (state)
            {
                case NodeState.Unlocked:
                    return ConfigUITexts.SkillTree.StateUnlocked;
                case NodeState.Unlockable:
                    return ConfigUITexts.SkillTree.StateUnlockable;
                case NodeState.Locked:
                    return ConfigUITexts.SkillTree.StatePrereqMissing;
                case NodeState.Placeholder:
                    return ConfigUITexts.SkillTree.StatePlaceholderBracket;
                case NodeState.Root:
                    return ConfigUITexts.SkillTree.Core;
                default:
                    return ConfigUITexts.SkillTree.StateNotInitialized;
            }
        }

        private string BuildPrerequisiteLabel(SkillTreeNodeDefinition node)
        {
            IReadOnlyList<string> prerequisites = node.Prerequisites;
            if (prerequisites.Count == 0)
            {
                return ConfigUITexts.SkillTree.PrereqNoneLong;
            }

            System.Text.StringBuilder builder = new System.Text.StringBuilder(ConfigUITexts.SkillTree.PrereqPrefixLong);
            for (int i = 0; i < prerequisites.Count; i++)
            {
                SkillTreeNodeDefinition prerequisite = SkillTreeCatalog.GetNode(prerequisites[i]);
                string name = prerequisite != null ? SafeText(prerequisite.DisplayName) : prerequisites[i];
                bool satisfied = _service != null && _service.IsInitialized
                    && _service.IsUnlocked(prerequisites[i]);
                if (prerequisite != null && prerequisite.Type == SkillTreeNodeType.Root)
                {
                    satisfied = true;
                }

                builder.Append(UIText.Format(
                    satisfied
                        ? ConfigUITexts.SkillTree.PrereqItemUnlockedLong
                        : ConfigUITexts.SkillTree.PrereqItemLockedLong,
                    name));
            }

            return builder.ToString();
        }

        private static T GetAt<T>(T[] array, int index) where T : class
        {
            if (array == null || index < 0 || index >= array.Length)
            {
                return null;
            }

            return array[index];
        }
    }
}
