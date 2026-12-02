using System;
using System.Collections.Generic;
using UnityEngine;

namespace Rouge.Core.Data
{
    /// <summary>技能树节点类型。</summary>
    public enum SkillTreeNodeType
    {
        /// <summary>职业根节点：默认解锁、不消耗技能点、不可取消。</summary>
        Root = 0,

        /// <summary>纯属性加成节点：消耗 1 点，注册到 <see cref="Rouge.Battle.Build.PlayerStatAggregator"/>。</summary>
        StatBoost = 1,

        /// <summary>技能解锁节点：消耗 1 点，解锁后可通过服务装配到 Q / E 槽。</summary>
        SkillUnlock = 2,

        /// <summary>占位节点：展示用，不可加点（盾系终端 / 冷却专精 / 圣光余韵 / 终极奥义）。</summary>
        Placeholder = 3,
    }

    /// <summary>
    /// 单个技能树节点的静态定义（不可变）。坐标同时保留 Axure 参考坐标与归一化坐标，
    /// 供可拖动画布直接铺设节点与连线。
    /// </summary>
    public sealed class SkillTreeNodeDefinition
    {
        internal SkillTreeNodeDefinition(
            string id,
            string displayName,
            SkillTreeNodeType type,
            int pointCost,
            string skillId,
            string skillAssetPath,
            string description,
            Vector2 referencePosition,
            string[] prerequisites,
            BuildStatModifier[] modifiers)
        {
            Id = id;
            DisplayName = displayName;
            Type = type;
            PointCost = pointCost;
            SkillId = skillId ?? string.Empty;
            SkillAssetPath = skillAssetPath ?? string.Empty;
            Description = description ?? string.Empty;
            ReferencePosition = referencePosition;
            Prerequisites = prerequisites ?? Array.Empty<string>();
            Modifiers = modifiers ?? Array.Empty<BuildStatModifier>();

            float width = SkillTreeCatalog.ReferenceWidth;
            float height = SkillTreeCatalog.ReferenceHeight;

            // 下界夹 0；上界不夹：u24 / u36 的参考 y（3174.9）高于旧包围盒下边界 3051，
            // 若沿用 Clamp01 会被压到 content 底部上方 40px，与设计稿 1660×1056 的 976 行不一致。
            NormalizedPosition = new Vector2(
                width > 0f ? Mathf.Max(0f, (referencePosition.x - SkillTreeCatalog.ReferenceMinX) / width) : 0f,
                height > 0f ? Mathf.Max(0f, (referencePosition.y - SkillTreeCatalog.ReferenceMinY) / height) : 0f);
        }

        /// <summary>节点 id（与存档 unlockedSkillNodeIds 一致，如 "u3"）。</summary>
        public string Id { get; }

        /// <summary>节点显示名。</summary>
        public string DisplayName { get; }

        /// <summary>节点类型。</summary>
        public SkillTreeNodeType Type { get; }

        /// <summary>解锁消耗的技能点（根节点 / 占位节点为 0）。</summary>
        public int PointCost { get; }

        /// <summary>技能解锁节点对应的技能 id（非技能节点为空串）。</summary>
        public string SkillId { get; }

        /// <summary>技能解锁节点对应的 SO 资产路径（供编辑器 / 文档核对，运行时请用 BattleDefinitionLookup）。</summary>
        public string SkillAssetPath { get; }

        /// <summary>节点说明（UI Tooltip）。</summary>
        public string Description { get; }

        /// <summary>Axure 参考坐标（左上角为原点，y 向下，单位像素）。</summary>
        public Vector2 ReferencePosition { get; }

        /// <summary>
        /// 归一化坐标：相对内容包围盒（x 374~2965，y 524~3051）的比值，左上角为原点、y 向下。
        /// 设计稿 2026-12-03 把最下两行（u24 / u36）放到参考 y=3174.9，因此 y 可略大于 1；
        /// 画布按 1660×1056 铺设时正好落在 976 行。
        /// </summary>
        public Vector2 NormalizedPosition { get; }

        /// <summary>前置节点 id（必须全部解锁；根节点为空）。</summary>
        public IReadOnlyList<string> Prerequisites { get; }

        /// <summary>解锁时注册到属性聚合器的加成（非属性节点为空）。</summary>
        public IReadOnlyList<BuildStatModifier> Modifiers { get; }

        /// <summary>是否根节点。</summary>
        public bool IsRoot
        {
            get { return Type == SkillTreeNodeType.Root; }
        }

        /// <summary>是否占位节点（不可加点）。</summary>
        public bool IsPlaceholder
        {
            get { return Type == SkillTreeNodeType.Placeholder; }
        }

        /// <summary>是否可消耗技能点解锁（根节点与占位节点返回 false）。</summary>
        public bool RequiresPoint
        {
            get { return !IsRoot && !IsPlaceholder && PointCost > 0; }
        }

        /// <summary>是否是技能解锁节点。</summary>
        public bool UnlocksSkill
        {
            get { return Type == SkillTreeNodeType.SkillUnlock && !string.IsNullOrEmpty(SkillId); }
        }

        /// <summary>是否属性节点。</summary>
        public bool GrantsStats
        {
            get { return Type == SkillTreeNodeType.StatBoost && Modifiers.Count > 0; }
        }

        public override string ToString()
        {
            return Id + " " + DisplayName + " (" + Type + ")";
        }
    }

    /// <summary>技能树连线（有向：From 是前置侧，To 是后续侧）。</summary>
    public sealed class SkillTreeEdgeDefinition
    {
        internal SkillTreeEdgeDefinition(string from, string to)
        {
            From = from;
            To = to;
        }

        public string From { get; }

        public string To { get; }
    }

    /// <summary>
    /// 「圣盾使 · 乔安娜」技能树静态目录（M5 重制）。
    ///
    /// 数据口径（2026-12-03 设计稿 §5.1）：
    ///   · 20 个节点：1 根 + 10 属性 + 4 技能 + 5 占位；
    ///   · 26 条连线，全部由 <see cref="SkillTreeNodeDefinition.Prerequisites"/> 派生，
    ///     不再保留「参考图可视边」与「门禁边」双轨制；
    ///   · 盾系 u1 由占位改为真实属性节点（最大生命 +8%），u40 / u41 可真实加点，
    ///     终端 u42 仍为占位。
    /// </summary>
    public static class SkillTreeCatalog
    {
        /// <summary>职业 id（与 SaveMercenary.classId 对应）。</summary>
        public const string ClassId = "joanna";

        /// <summary>职业显示名。</summary>
        public const string ClassDisplayName = "圣盾使 · 乔安娜";

        /// <summary>根节点 id。</summary>
        public const string RootNodeId = "u0";

        /// <summary>每次击杀获得的技能树经验。</summary>
        public const int KillExpPerKill = 15;

        /// <summary>每多少点技能树经验换 1 个技能点。</summary>
        public const int ExpPerSkillPoint = 30;

        /// <summary>参考坐标内容包围盒左边界。</summary>
        public const float ReferenceMinX = 374f;

        /// <summary>参考坐标内容包围盒上边界。</summary>
        public const float ReferenceMinY = 524f;

        /// <summary>参考坐标内容包围盒右边界。</summary>
        public const float ReferenceMaxX = 2965f;

        /// <summary>参考坐标内容包围盒下边界（设计稿逻辑下边界；u24 / u36 位于 3174.9）。</summary>
        public const float ReferenceMaxY = 3051f;

        /// <summary>参考坐标内容宽度（像素）。</summary>
        public static float ReferenceWidth
        {
            get { return ReferenceMaxX - ReferenceMinX; }
        }

        /// <summary>参考坐标内容高度（像素）。</summary>
        public static float ReferenceHeight
        {
            get { return ReferenceMaxY - ReferenceMinY; }
        }

        private static readonly SkillTreeNodeDefinition[] s_nodes;
        private static readonly SkillTreeEdgeDefinition[] s_edges;
        private static readonly SkillTreeEdgeDefinition[] s_gateEdges;
        private static readonly Dictionary<string, SkillTreeNodeDefinition> s_byId;
        private static readonly Dictionary<string, SkillTreeNodeDefinition> s_bySkillId;

        static SkillTreeCatalog()
        {
            // ── 节点（id 顺序与设计稿 §5.1 / §7 阅读顺序一致）──
            // referencePosition 取设计稿 §4.4 反算表，保证 /1660×1056 后落在 176×80 卡位中心。
            s_nodes = new[]
            {
                Node("u0", "圣盾使 · 乔安娜", SkillTreeNodeType.Root, 0, null, null,
                    "职业根节点：圣盾使的起点，默认解锁。", 1669.5f, 1750.3f,
                    new string[0]),

                // ── 盾卫分支（u1 本轮由占位改为真实属性节点，u42 仍为占位终端）──
                Node("u1", "盾卫总纲", SkillTreeNodeType.StatBoost, 1, null, null,
                    "盾卫总纲：最大生命 +8%。盾卫分支起点，后续版本继续扩展格挡与反击。", 1669.5f, 1329.2f,
                    new[] { "u0" },
                    Mod(BuildStatKind.MaxHp, 0f, 0.08f)),

                Node("u40", "格挡精熟", SkillTreeNodeType.StatBoost, 1, null, null,
                    "格挡精熟：防御 +2。", 1290.0f, 982.3f,
                    new[] { "u1" },
                    Mod(BuildStatKind.Defense, 2f, 0f)),

                Node("u41", "持盾推进", SkillTreeNodeType.StatBoost, 1, null, null,
                    "持盾推进：最大生命 +12%，移动速度 −4%。", 2049.0f, 982.3f,
                    new[] { "u1" },
                    Mod(BuildStatKind.MaxHp, 0f, 0.12f),
                    Mod(BuildStatKind.MoveSpeed, 0f, -0.04f)),

                Node("u42", "坚盾壁垒", SkillTreeNodeType.Placeholder, 0, null, null,
                    "坚盾壁垒占位：后续版本开放盾牌格挡与反击终端。", 1669.5f, 635.5f,
                    new[] { "u40", "u41" }),

                // ── 剑术分支 ──
                Node("u3", "剑术精通", SkillTreeNodeType.StatBoost, 1, null, null,
                    "剑术精通：攻击伤害 +10%。", 910.4f, 2134.3f,
                    new[] { "u0" },
                    Mod(BuildStatKind.AttackDamage, 0f, 0.10f)),

                Node("u7", "锋锐锻造", SkillTreeNodeType.StatBoost, 1, null, null,
                    "锋锐锻造：攻击伤害 +8%。", 530.9f, 2134.3f,
                    new[] { "u3" },
                    Mod(BuildStatKind.AttackDamage, 0f, 0.08f)),

                Node("u10", "破阵重斩", SkillTreeNodeType.SkillUnlock, 1,
                    "skill_sword_heavyatk", "Assets/ScriptableObjects/Skills/Resources/Skill_Sword_HeavyAtk.asset",
                    "破阵重斩：解锁主动技能「破阵重斩」（Q/E 槽可装配）。", 1290.0f, 2481.2f,
                    new[] { "u3" }),

                Node("u8", "疾风步法", SkillTreeNodeType.StatBoost, 1, null, null,
                    "疾风步法：移动速度 +8%。", 530.9f, 2481.2f,
                    new[] { "u3" },
                    Mod(BuildStatKind.MoveSpeed, 0f, 0.08f)),

                Node("u11", "剑势连携", SkillTreeNodeType.StatBoost, 1, null, null,
                    "剑势连携：攻击伤害 +12%（需要破阵重斩与疾风步法）。", 910.4f, 2828.0f,
                    new[] { "u10", "u8" },
                    Mod(BuildStatKind.AttackDamage, 0f, 0.12f)),

                // ── 圣光分支 ──
                Node("u4", "圣光启迪", SkillTreeNodeType.StatBoost, 1, null, null,
                    "圣光启迪：最大生命 +15%。", 2428.6f, 2134.3f,
                    new[] { "u0" },
                    Mod(BuildStatKind.MaxHp, 0f, 0.15f)),

                Node("u22", "冷却专精", SkillTreeNodeType.Placeholder, 0, null, null,
                    "冷却专精占位：后续版本开放技能冷却缩减分支。", 2808.1f, 2134.3f,
                    new[] { "u4" }),

                Node("u19", "坚毅体魄", SkillTreeNodeType.StatBoost, 1, null, null,
                    "坚毅体魄：最大生命 +20%。", 2049.0f, 2481.2f,
                    new[] { "u4" },
                    Mod(BuildStatKind.MaxHp, 0f, 0.20f)),

                Node("u21", "圣疗术", SkillTreeNodeType.SkillUnlock, 1,
                    "skill_holy_saintheal", "Assets/ScriptableObjects/Skills/Resources/Skill_Holy_SaintHeal.asset",
                    "圣疗术：解锁主动技能「圣疗术」（回复 30% 最大生命，不造成伤害）。", 2808.1f, 2481.2f,
                    new[] { "u4" }),

                Node("u20", "圣盾庇佑", SkillTreeNodeType.StatBoost, 1, null, null,
                    "圣盾庇佑：最大生命 +25%（需要坚毅体魄与圣疗术）。", 2428.6f, 2828.0f,
                    new[] { "u19", "u21" },
                    Mod(BuildStatKind.MaxHp, 0f, 0.25f)),

                Node("u25", "圣光余韵 · 上", SkillTreeNodeType.Placeholder, 0, null, null,
                    "圣光余韵（上）占位：后续版本开放圣光持续回复分支。", 2808.1f, 2828.0f,
                    new[] { "u21" }),

                Node("u24", "圣光余韵 · 下", SkillTreeNodeType.Placeholder, 0, null, null,
                    "圣光余韵（下）占位：后续版本开放圣光余韵强化分支。", 2808.1f, 3174.9f,
                    new[] { "u25" }),

                // ── 双分支交点（平行双线布局）──
                Node("u9", "光切", SkillTreeNodeType.SkillUnlock, 1,
                    "skill_e_lightcut", "Assets/ScriptableObjects/Skills/Skill_E_LightCut.asset",
                    "光切：解锁主动技能「光切」（剑系与圣光系交点，需破阵重斩 + 圣光启迪）。", 1290.0f, 2828.0f,
                    new[] { "u10", "u4" }),

                Node("u23", "圣光斩", SkillTreeNodeType.SkillUnlock, 1,
                    "skill_q_holyslash", "Assets/ScriptableObjects/Skills/Skill_Q_HolySlash.asset",
                    "圣光斩：解锁主动技能「圣光斩」（剑系与圣光系交点，需破阵重斩 + 坚毅体魄）。", 2049.0f, 2828.0f,
                    new[] { "u10", "u19" }),

                Node("u36", "圣盾终极奥义", SkillTreeNodeType.Placeholder, 0, null, null,
                    "终极奥义占位：后续版本开放圣盾使终极技能（需剑势连携 + 圣光斩 + 圣盾庇佑）。", 1669.5f, 3174.9f,
                    new[] { "u11", "u23", "u20" }),
            };

            s_byId = new Dictionary<string, SkillTreeNodeDefinition>(s_nodes.Length, StringComparer.Ordinal);
            s_bySkillId = new Dictionary<string, SkillTreeNodeDefinition>(StringComparer.Ordinal);
            for (int i = 0; i < s_nodes.Length; i++)
            {
                SkillTreeNodeDefinition node = s_nodes[i];
                s_byId[node.Id] = node;
                if (node.UnlocksSkill)
                {
                    s_bySkillId[node.SkillId] = node;
                }
            }

            // 连线只由 Prerequisites 派生（唯一数据源），共 26 条。
            List<SkillTreeEdgeDefinition> edges = new List<SkillTreeEdgeDefinition>(26);
            for (int i = 0; i < s_nodes.Length; i++)
            {
                SkillTreeNodeDefinition node = s_nodes[i];
                for (int j = 0; j < node.Prerequisites.Count; j++)
                {
                    edges.Add(new SkillTreeEdgeDefinition(node.Prerequisites[j], node.Id));
                }
            }

            s_edges = edges.ToArray();
            s_gateEdges = s_edges;
        }

        /// <summary>全部 20 个节点（按目录声明顺序）。</summary>
        public static IReadOnlyList<SkillTreeNodeDefinition> Nodes
        {
            get { return s_nodes; }
        }

        /// <summary>26 条连线（由前置关系派生，画布与门禁共用同一份数据）。</summary>
        public static IReadOnlyList<SkillTreeEdgeDefinition> Edges
        {
            get { return s_edges; }
        }

        /// <summary>门禁边（与 <see cref="Edges"/> 为同一份数组）。</summary>
        public static IReadOnlyList<SkillTreeEdgeDefinition> GateEdges
        {
            get { return s_gateEdges; }
        }

        /// <summary>节点总数（20）。</summary>
        public static int NodeCount
        {
            get { return s_nodes.Length; }
        }

        /// <summary>连线总数（26）。</summary>
        public static int EdgeCount
        {
            get { return s_edges.Length; }
        }

        /// <summary>全部节点 id（按目录顺序，供存档导出排序）。</summary>
        public static IReadOnlyList<string> NodeIds
        {
            get
            {
                string[] ids = new string[s_nodes.Length];
                for (int i = 0; i < s_nodes.Length; i++)
                {
                    ids[i] = s_nodes[i].Id;
                }

                return ids;
            }
        }

        /// <summary>技能解锁节点 id（u10 / u21 / u9 / u23）。</summary>
        public static IReadOnlyList<string> SkillNodeIds
        {
            get { return new[] { "u10", "u21", "u9", "u23" }; }
        }

        /// <summary>纯属性节点 id（u1 / u40 / u41 + 剑系 4 + 光系 3 = 9）。</summary>
        public static IReadOnlyList<string> StatNodeIds
        {
            get { return new[] { "u1", "u40", "u41", "u3", "u7", "u8", "u11", "u4", "u19", "u20" }; }
        }

        /// <summary>占位节点 id（5 个：u42 / u22 / u25 / u24 / u36）。</summary>
        public static IReadOnlyList<string> PlaceholderNodeIds
        {
            get { return new[] { "u42", "u22", "u25", "u24", "u36" }; }
        }

        /// <summary>解锁全部真实节点所需技能点（10 属性 + 4 技能 = 14；u1 本轮已由占位改为属性节点）。</summary>
        public static int TotalPointCost
        {
            get
            {
                int total = 0;
                for (int i = 0; i < s_nodes.Length; i++)
                {
                    if (s_nodes[i].RequiresPoint)
                    {
                        total += s_nodes[i].PointCost;
                    }
                }

                return total;
            }
        }

        /// <summary>节点 id 是否存在。</summary>
        public static bool Contains(string nodeId)
        {
            return !string.IsNullOrEmpty(nodeId) && s_byId.ContainsKey(nodeId);
        }

        /// <summary>按 id 取节点；不存在返回 null。</summary>
        public static SkillTreeNodeDefinition GetNode(string nodeId)
        {
            SkillTreeNodeDefinition node;
            if (string.IsNullOrEmpty(nodeId) || !s_byId.TryGetValue(nodeId, out node))
            {
                return null;
            }

            return node;
        }

        /// <summary>按 id 取节点。</summary>
        public static bool TryGetNode(string nodeId, out SkillTreeNodeDefinition node)
        {
            node = null;
            return !string.IsNullOrEmpty(nodeId) && s_byId.TryGetValue(nodeId, out node);
        }

        /// <summary>按技能 id 取解锁节点；不存在返回 null。</summary>
        public static SkillTreeNodeDefinition GetNodeBySkillId(string skillId)
        {
            SkillTreeNodeDefinition node;
            if (string.IsNullOrEmpty(skillId) || !s_bySkillId.TryGetValue(skillId, out node))
            {
                return null;
            }

            return node;
        }

        /// <summary>取前置节点 id 列表；未知节点返回空数组。</summary>
        public static IReadOnlyList<string> GetPrerequisites(string nodeId)
        {
            SkillTreeNodeDefinition node = GetNode(nodeId);
            return node != null ? node.Prerequisites : Array.Empty<string>();
        }

        /// <summary>取归一化坐标；未知节点返回 <see cref="Vector2.zero"/>。</summary>
        public static Vector2 GetNormalizedPosition(string nodeId)
        {
            SkillTreeNodeDefinition node = GetNode(nodeId);
            return node != null ? node.NormalizedPosition : Vector2.zero;
        }

        /// <summary>取参考坐标；未知节点返回 <see cref="Vector2.zero"/>。</summary>
        public static Vector2 GetReferencePosition(string nodeId)
        {
            SkillTreeNodeDefinition node = GetNode(nodeId);
            return node != null ? node.ReferencePosition : Vector2.zero;
        }

        // ───────────────────────────── 构造辅助 ─────────────────────────────

        private static SkillTreeNodeDefinition Node(
            string id,
            string displayName,
            SkillTreeNodeType type,
            int pointCost,
            string skillId,
            string skillAssetPath,
            string description,
            float referenceX,
            float referenceY,
            string[] prerequisites,
            params BuildStatModifier[] modifiers)
        {
            return new SkillTreeNodeDefinition(
                id,
                displayName,
                type,
                pointCost,
                skillId,
                skillAssetPath,
                description,
                new Vector2(referenceX, referenceY),
                prerequisites,
                modifiers);
        }

        private static BuildStatModifier Mod(BuildStatKind kind, float flat, float percent)
        {
            return new BuildStatModifier(kind, flat, percent);
        }
    }
}
