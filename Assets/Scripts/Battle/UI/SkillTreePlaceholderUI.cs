using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rouge.Battle.UI
{
    /// <summary>
    /// ▸ 模块：SkillTreePlaceholderUI（局内技能树占位页）
    ///   是什么：背包页右轨点 u5 后替换主背包网格显示的内容区，含 3 个职业页签
    ///           （铁卫 / 游侠 / 秘术）× 每职业 6 个节点骨架（共 18 个节点）、
    ///           多层分叉连线、底部节点详情检视区、剩余技能点与「加点」按钮占位。
    ///   约束：本阶段只做骨架与交互占位，**不含任何技能数值、不含加点逻辑**；
    ///         节点按钮只切换详情文本，加点按钮只播报“待后续阶段接入”。
    ///   兼容：保留 NodeCount / SelectedNodeIndex / CurrentNodeName / CurrentNodeDescription /
    ///         AddPointButton / PointsLabel / NoticeLabel / SelectNode(int) / RequestAddPoint()
    ///         的公开签名；旧版 3 节点平铺页（Phase24SceneBuilder 生成）自动走 legacy 模式。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SkillTreePlaceholderUI : MonoBehaviour
    {
        /// <summary>占位声明文案（所有交互都复用它，避免看起来像已接入数值）。</summary>
        public const string PlaceholderNotice = "技能树数值待后续阶段接入，当前为占位页。";

        /// <summary>加点按钮被点击时的提示。</summary>
        public const string AddPointNotice = "占位：加点与技能数值将在后续阶段接入，当前不可加点。";

        /// <summary>剩余技能点文案前缀。</summary>
        public const string PointsPrefix = "剩余技能点：";

        /// <summary>职业数量（战斗场景技能树页签数）。</summary>
        public const int ProfessionSlots = 3;

        /// <summary>每个职业的节点数量。</summary>
        public const int NodeSlotsPerProfession = 6;

        /// <summary>技能树节点总数（18）。</summary>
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

        [Header("标题与技能点")]
        [Tooltip("页面标题文本，默认“技能树（占位）”。")]
        [SerializeField] private TextMeshProUGUI titleText;

        [Tooltip("剩余技能点文本；本阶段固定 0 点占位。")]
        [SerializeField] private TextMeshProUGUI pointsText;

        [Header("职业页签")]
        [Tooltip("3 个职业页签按钮（铁卫 / 游侠 / 秘术）。")]
        [SerializeField] private Button[] professionTabs;

        [Tooltip("页签选中高亮图（与 professionTabs 一一对应）。")]
        [SerializeField] private Image[] professionTabHighlights;

        [Tooltip("页签文字（与 professionTabs 一一对应）。")]
        [SerializeField] private TextMeshProUGUI[] professionTabLabels;

        [Header("节点骨架（18 = 3 职业 × 6）")]
        [Tooltip("技能树节点按钮，索引 = 职业序号 * 6 + 职业内序号。")]
        [SerializeField] private Button[] nodeButtons;

        [Tooltip("节点按钮内的文字（两行：类型标签 + 节点名）。")]
        [SerializeField] private TextMeshProUGUI[] nodeLabels;

        [Tooltip("节点选中高亮框（金边，与 nodeButtons 一一对应）。")]
        [SerializeField] private Image[] nodeHighlights;

        [Header("前置依赖连线（18 组，索引 = 子节点序号，根节点为 null）")]
        [Tooltip("每组的子物体为折线段与箭头，运行时按选中节点的祖先链加深颜色。")]
        [SerializeField] private RectTransform[] nodeLinkGroups;

        [Header("描述检视区")]
        [Tooltip("节点名文本（带 [类型] 前缀）。")]
        [SerializeField] private TextMeshProUGUI descriptionTitleText;

        [Tooltip("节点元信息：所属职业 / 节点类型 / 前置节点。")]
        [SerializeField] private TextMeshProUGUI descriptionMetaText;

        [Tooltip("节点效果描述文本（含“待后续阶段接入”声明）。")]
        [SerializeField] private TextMeshProUGUI descriptionText;

        [Tooltip("占位声明文本。")]
        [SerializeField] private TextMeshProUGUI noticeText;

        [Header("加点占位")]
        [Tooltip("加点按钮；本阶段只播报提示，不改任何数值。")]
        [SerializeField] private Button addPointButton;

        [Tooltip("加点按钮文字。")]
        [SerializeField] private TextMeshProUGUI addPointLabel;

        [Tooltip("技能点数量占位文本（结合 PointsPrefix 显示）。")]
        [SerializeField] private TextMeshProUGUI pointsHintText;

        private readonly int[] professionSelections = new int[Professions];
        private int selectedNodeIndex;
        private int activeProfessionIndex;
        private bool wired;

        /// <summary>
        /// 是否使用多职业 18 节点布局（战斗场景预制体）。
        /// false 时回退到旧版 3 节点平铺骨架（Phase24SceneBuilder 生成页）。
        /// </summary>
        public bool UsesProfessionLayout
        {
            get
            {
                return nodeButtons != null && nodeButtons.Length >= NodeTotal
                    && professionTabs != null && professionTabs.Length >= Professions;
            }
        }

        /// <summary>节点数量（探针断言用）：多职业布局下为当前职业可见节点数（6）。</summary>
        public int NodeCount
        {
            get
            {
                if (UsesProfessionLayout)
                {
                    return NodesPerProfession;
                }

                return nodeButtons != null ? nodeButtons.Length : 0;
            }
        }

        /// <summary>节点总数（多职业布局 = 18；legacy = 现有按钮数）。</summary>
        public int TotalNodeCount
        {
            get { return UsesProfessionLayout ? NodeTotal : (nodeButtons != null ? nodeButtons.Length : 0); }
        }

        /// <summary>职业数量（多职业布局 = 3；legacy = 0）。</summary>
        public int ProfessionCount
        {
            get { return UsesProfessionLayout ? Professions : 0; }
        }

        /// <summary>当前选中的职业页签序号。</summary>
        public int ActiveProfessionIndex
        {
            get { return activeProfessionIndex; }
        }

        /// <summary>当前选中的职业名。</summary>
        public string ActiveProfessionName
        {
            get
            {
                return UsesProfessionLayout
                    ? ProfessionTitles[Mathf.Clamp(activeProfessionIndex, 0, Professions - 1)]
                    : "通用";
            }
        }

        /// <summary>当前选中的节点序号（多职业布局下为职业内序号 0..5）。</summary>
        public int SelectedNodeIndex
        {
            get { return selectedNodeIndex; }
        }

        /// <summary>当前选中节点在 18 节点总表中的全局序号。</summary>
        public int SelectedGlobalNodeIndex
        {
            get
            {
                if (!UsesProfessionLayout)
                {
                    return selectedNodeIndex;
                }

                return Mathf.Clamp(activeProfessionIndex, 0, Professions - 1) * NodesPerProfession
                    + Mathf.Clamp(selectedNodeIndex, 0, NodesPerProfession - 1);
            }
        }

        /// <summary>当前检视区节点名（带 [类型] 前缀）。</summary>
        public string CurrentNodeName
        {
            get { return descriptionTitleText != null ? descriptionTitleText.text : string.Empty; }
        }

        /// <summary>当前检视区效果描述。</summary>
        public string CurrentNodeDescription
        {
            get { return descriptionText != null ? descriptionText.text : string.Empty; }
        }

        /// <summary>当前选中节点的所属职业名（legacy = 通用）。</summary>
        public string CurrentNodeProfessionName
        {
            get
            {
                return UsesProfessionLayout
                    ? NodeCatalog[SelectedGlobalNodeIndex].Profession
                    : "通用";
            }
        }

        /// <summary>当前选中节点的类型标签：[属性] / [技能] / [占位符]（legacy = 未分类）。</summary>
        public string CurrentNodeTypeLabel
        {
            get
            {
                return UsesProfessionLayout
                    ? BadgeOf(NodeCatalog[SelectedGlobalNodeIndex].Kind)
                    : "未分类";
            }
        }

        /// <summary>当前选中节点的前置节点文案（如“盾墙起势”或“盾牌猛击、重击强化”）。</summary>
        public string CurrentNodePrerequisiteLabel
        {
            get
            {
                return UsesProfessionLayout
                    ? BuildPrerequisiteLabel(SelectedGlobalNodeIndex)
                    : "无";
            }
        }

        /// <summary>当前选中节点的具体效果描述（不含占位声明）。</summary>
        public string CurrentNodeEffect
        {
            get
            {
                return UsesProfessionLayout
                    ? NodeCatalog[SelectedGlobalNodeIndex].Effect
                    : string.Empty;
            }
        }

        /// <summary>加点按钮（探针点击用）。</summary>
        public Button AddPointButton { get { return addPointButton; } }

        /// <summary>剩余技能点文案（探针断言用）。</summary>
        public string PointsLabel { get { return pointsText != null ? pointsText.text : string.Empty; } }

        /// <summary>提示区当前文案（探针断言用）。</summary>
        public string NoticeLabel { get { return noticeText != null ? noticeText.text : string.Empty; } }

        /// <summary>节点类型主色。</summary>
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

        /// <summary>节点类型文字色。</summary>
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

        /// <summary>节点类型短标签。</summary>
        public static string BadgeOf(NodeKind kind)
        {
            switch (kind)
            {
                case NodeKind.StatBoost:
                    return "[属性]";
                case NodeKind.SkillUnlock:
                    return "[技能]";
                default:
                    return "[占位符]";
            }
        }

        /// <summary>节点类型中文全称。</summary>
        public static string TypeNameOf(NodeKind kind)
        {
            switch (kind)
            {
                case NodeKind.StatBoost:
                    return "属性加成";
                case NodeKind.SkillUnlock:
                    return "技能解锁";
                default:
                    return "纯占位符";
            }
        }

        /// <summary>获取职业页签按钮（Wave 2 探针可用来断言页签可点击）。</summary>
        public Button GetProfessionTab(int index)
        {
            if (professionTabs == null || index < 0 || index >= professionTabs.Length)
            {
                return null;
            }

            return professionTabs[index];
        }

        /// <summary>进行中的 18 节点数据（供 T5SceneBuilder 与探针读取）。</summary>
        public static NodeDefinition GetNodeDefinition(int globalIndex)
        {
            return NodeCatalog[Mathf.Clamp(globalIndex, 0, NodeTotal - 1)];
        }

        private void Awake()
        {
            EnsureWired();
            RefreshStaticLabels();
            ApplyLayout();
        }

        private void OnEnable()
        {
            EnsureWired();
            ApplyLayout();
        }

        private void OnDestroy()
        {
            Unwire();
        }

        /// <summary>切换职业页签（只切显示，不改任何数值）。</summary>
        public void SelectProfession(int index)
        {
            if (!UsesProfessionLayout)
            {
                return;
            }

            activeProfessionIndex = Mathf.Clamp(index, 0, Professions - 1);
            ApplyLayout();
        }

        /// <summary>选中某个节点（多职业布局下为当前职业内序号）：只切换详情区文本，不改任何数值。</summary>
        public void SelectNode(int index)
        {
            int count = NodeCount;
            if (count <= 0)
            {
                return;
            }

            selectedNodeIndex = Mathf.Clamp(index, 0, count - 1);

            if (!UsesProfessionLayout)
            {
                ApplyLegacyDetails(selectedNodeIndex);
                return;
            }

            int profession = Mathf.Clamp(activeProfessionIndex, 0, Professions - 1);
            professionSelections[profession] = selectedNodeIndex;
            int global = profession * NodesPerProfession + selectedNodeIndex;
            ApplyNodeDetails(global);
            ApplySelectionVisuals(global);
            ApplyLinkStates(global);
        }

        /// <summary>模拟点击加点按钮：只播报占位提示。</summary>
        public void RequestAddPoint()
        {
            if (noticeText != null)
            {
                noticeText.text = AddPointNotice;
            }
        }

        private void ApplyLayout()
        {
            ApplyProfessionVisibility();
            UpdateTabVisuals();
            int profession = Mathf.Clamp(activeProfessionIndex, 0, Professions - 1);
            SelectNode(professionSelections[profession]);
        }

        private void ApplyProfessionVisibility()
        {
            if (!UsesProfessionLayout)
            {
                return;
            }

            int profession = Mathf.Clamp(activeProfessionIndex, 0, Professions - 1);
            for (int i = 0; i < nodeButtons.Length && i < NodeTotal; i++)
            {
                if (nodeButtons[i] == null)
                {
                    continue;
                }

                bool visible = i / NodesPerProfession == profession;
                if (nodeButtons[i].gameObject.activeSelf != visible)
                {
                    nodeButtons[i].gameObject.SetActive(visible);
                }
            }

            if (nodeLinkGroups != null)
            {
                for (int i = 0; i < nodeLinkGroups.Length && i < NodeTotal; i++)
                {
                    RectTransform group = nodeLinkGroups[i];
                    if (group == null)
                    {
                        continue;
                    }

                    bool visible = i / NodesPerProfession == profession;
                    if (group.gameObject.activeSelf != visible)
                    {
                        group.gameObject.SetActive(visible);
                    }
                }
            }
        }

        private void UpdateTabVisuals()
        {
            if (!UsesProfessionLayout)
            {
                return;
            }

            for (int i = 0; i < professionTabs.Length && i < Professions; i++)
            {
                if (professionTabHighlights != null && i < professionTabHighlights.Length
                    && professionTabHighlights[i] != null)
                {
                    professionTabHighlights[i].enabled = i == activeProfessionIndex;
                }

                if (professionTabLabels != null && i < professionTabLabels.Length
                    && professionTabLabels[i] != null)
                {
                    professionTabLabels[i].color = i == activeProfessionIndex ? TextColor : MutedColor;
                }
            }
        }

        private void ApplyNodeDetails(int global)
        {
            NodeDefinition definition = NodeCatalog[Mathf.Clamp(global, 0, NodeTotal - 1)];
            Color accent = AccentOf(definition.Kind);

            if (descriptionTitleText != null)
            {
                descriptionTitleText.text = BadgeOf(definition.Kind) + " " + definition.Title;
                descriptionTitleText.color = accent;
            }

            if (descriptionMetaText != null)
            {
                descriptionMetaText.text = "所属职业：" + definition.Profession
                    + " ｜ 节点类型：" + BadgeOf(definition.Kind) + " " + TypeNameOf(definition.Kind)
                    + " ｜ 前置节点：" + BuildPrerequisiteLabel(global);
                descriptionMetaText.color = MutedColor;
            }

            if (descriptionText != null)
            {
                // 占位声明统一由下方 noticeText 显示，详情正文不再重复拼一遍，避免实机同屏出现两条相同提示。
                descriptionText.text = "具体效果：" + definition.Effect;
                descriptionText.color = TextColor;
            }

            if (noticeText != null)
            {
                noticeText.text = PlaceholderNotice;
            }
        }

        private void ApplyLegacyDetails(int index)
        {
            string title = nodeLabels != null && index >= 0 && index < nodeLabels.Length && nodeLabels[index] != null
                ? nodeLabels[index].text
                : (LegacyNodeNames.Length > index ? LegacyNodeNames[index] : "技能节点 " + (index + 1));
            string effect = LegacyNodeDescriptions.Length > index
                ? LegacyNodeDescriptions[index]
                : "该节点的具体效果尚未定义。";

            if (descriptionTitleText != null)
            {
                descriptionTitleText.text = title;
                descriptionTitleText.color = TextColor;
            }

            if (descriptionMetaText != null)
            {
                descriptionMetaText.text = "所属职业：通用 ｜ 节点类型：未分类 ｜ 前置节点：无";
                descriptionMetaText.color = MutedColor;
            }

            if (descriptionText != null)
            {
                descriptionText.text = "具体效果：" + effect;
                descriptionText.color = TextColor;
            }

            if (noticeText != null)
            {
                noticeText.text = PlaceholderNotice;
            }
        }

        private void ApplySelectionVisuals(int global)
        {
            if (nodeHighlights == null)
            {
                return;
            }

            for (int i = 0; i < nodeHighlights.Length && i < NodeTotal; i++)
            {
                if (nodeHighlights[i] != null)
                {
                    nodeHighlights[i].enabled = i == global;
                }
            }
        }

        private void ApplyLinkStates(int global)
        {
            if (nodeLinkGroups == null)
            {
                return;
            }

            for (int i = 0; i < nodeLinkGroups.Length && i < NodeTotal; i++)
            {
                RectTransform group = nodeLinkGroups[i];
                if (group == null)
                {
                    continue;
                }

                bool onChain = IsAncestorOrSelf(i, global);
                Color color = AccentOf(NodeCatalog[i].Kind);
                color.a = onChain ? 0.95f : 0.28f;

                Image[] segments = group.GetComponentsInChildren<Image>(true);
                for (int s = 0; s < segments.Length; s++)
                {
                    if (segments[s] != null)
                    {
                        segments[s].color = color;
                    }
                }
            }
        }

        private string BuildPrerequisiteLabel(int global)
        {
            NodeDefinition definition = NodeCatalog[Mathf.Clamp(global, 0, NodeTotal - 1)];
            if (definition.PrerequisiteA < 0)
            {
                return "无（职业根节点）";
            }

            string label = NodeCatalog[definition.PrerequisiteA].Title;
            if (definition.PrerequisiteB >= 0)
            {
                label += "、" + NodeCatalog[definition.PrerequisiteB].Title;
            }

            return label;
        }

        /// <summary>判断 candidate 是否为 node 的祖先节点或自身（仅依赖 18 节点表，防环）。</summary>
        private static bool IsAncestorOrSelf(int candidate, int node)
        {
            if (candidate == node)
            {
                return true;
            }

            return HasPrerequisite(node, candidate, 0);
        }

        /// <summary>沿 A/B 两条前置链递归查找祖先，显式深度上限避免脏数据成环。</summary>
        private static bool HasPrerequisite(int node, int candidate, int depth)
        {
            if (node < 0 || node >= NodeTotal || depth > NodeTotal)
            {
                return false;
            }

            NodeDefinition definition = NodeCatalog[node];
            if (definition.PrerequisiteA == candidate || definition.PrerequisiteB == candidate)
            {
                return true;
            }

            if (definition.PrerequisiteA >= 0 && HasPrerequisite(definition.PrerequisiteA, candidate, depth + 1))
            {
                return true;
            }

            return definition.PrerequisiteB >= 0 && HasPrerequisite(definition.PrerequisiteB, candidate, depth + 1);
        }

        private void EnsureWired()
        {
            if (wired)
            {
                return;
            }

            if (nodeButtons != null)
            {
                for (int i = 0; i < nodeButtons.Length; i++)
                {
                    int index = i;
                    if (nodeButtons[i] != null)
                    {
                        nodeButtons[i].onClick.AddListener(delegate { HandleNodeClicked(index); });
                    }
                }
            }

            if (professionTabs != null)
            {
                for (int i = 0; i < professionTabs.Length; i++)
                {
                    int index = i;
                    if (professionTabs[i] != null)
                    {
                        professionTabs[i].onClick.AddListener(delegate { SelectProfession(index); });
                    }
                }
            }

            if (addPointButton != null)
            {
                addPointButton.onClick.AddListener(RequestAddPoint);
            }

            wired = true;
        }

        private void HandleNodeClicked(int globalIndex)
        {
            if (!UsesProfessionLayout)
            {
                SelectNode(globalIndex);
                return;
            }

            int profession = Mathf.Clamp(activeProfessionIndex, 0, Professions - 1);
            if (globalIndex / NodesPerProfession != profession)
            {
                // 理论上隐藏节点不可点击，这里做一层防御，避免旧预制体把事件串到别的职业。
                SelectProfession(globalIndex / NodesPerProfession);
            }

            SelectNode(globalIndex % NodesPerProfession);
        }

        private void Unwire()
        {
            if (!wired)
            {
                return;
            }

            if (nodeButtons != null)
            {
                for (int i = 0; i < nodeButtons.Length; i++)
                {
                    if (nodeButtons[i] != null)
                    {
                        nodeButtons[i].onClick.RemoveAllListeners();
                    }
                }
            }

            if (professionTabs != null)
            {
                for (int i = 0; i < professionTabs.Length; i++)
                {
                    if (professionTabs[i] != null)
                    {
                        professionTabs[i].onClick.RemoveAllListeners();
                    }
                }
            }

            if (addPointButton != null)
            {
                addPointButton.onClick.RemoveAllListeners();
            }

            wired = false;
        }

        private void RefreshStaticLabels()
        {
            if (titleText != null && string.IsNullOrEmpty(titleText.text))
            {
                titleText.text = "技能树（占位）";
            }

            if (pointsText != null)
            {
                pointsText.text = PointsPrefix + "0（占位）";
            }

            if (pointsHintText != null)
            {
                pointsHintText.text = "本阶段不结算技能点，加点按钮仅占位。";
            }

            if (addPointLabel != null && string.IsNullOrEmpty(addPointLabel.text))
            {
                addPointLabel.text = "加点";
            }

            if (professionTabLabels != null)
            {
                for (int i = 0; i < professionTabLabels.Length && i < Professions; i++)
                {
                    if (professionTabLabels[i] != null)
                    {
                        professionTabLabels[i].text = ProfessionTitles[i];
                    }
                }
            }

            if (nodeLabels == null)
            {
                return;
            }

            if (!UsesProfessionLayout)
            {
                // 旧版 3 节点页保留 T5/Phase24 场景构建器写入的原始节点名，避免降级覆盖。
                return;
            }

            for (int i = 0; i < nodeLabels.Length; i++)
            {
                if (nodeLabels[i] == null)
                {
                    continue;
                }

                if (i < NodeTotal)
                {
                    NodeDefinition definition = NodeCatalog[i];
                    nodeLabels[i].text = BadgeOf(definition.Kind) + "\n" + definition.Title;
                    nodeLabels[i].color = LabelColorOf(definition.Kind);
                }
                else
                {
                    nodeLabels[i].text = LegacyNodeNames.Length > i
                        ? LegacyNodeNames[i]
                        : "技能节点 " + (i + 1);
                }
            }
        }

        // 旧版 3 节点平铺骨架（Phase24SceneBuilder 生成页）的兜底文案。
        private static readonly string[] LegacyNodeNames =
        {
            "技能节点 1",
            "技能节点 2",
            "技能节点 3"
        };

        private static readonly string[] LegacyNodeDescriptions =
        {
            "该节点的具体效果尚未定义。",
            "该节点的具体效果尚未定义。",
            "该节点的具体效果尚未定义。"
        };
    }
}
