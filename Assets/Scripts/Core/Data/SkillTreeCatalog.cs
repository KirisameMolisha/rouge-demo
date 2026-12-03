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
        public const string ClassId = ConfigConstants.SkillTree.ClassId;

        /// <summary>职业显示名。</summary>
        public const string ClassDisplayName = ConfigConstants.SkillTree.ClassDisplayName;

        /// <summary>根节点 id。</summary>
        public const string RootNodeId = ConfigConstants.SkillTree.RootNodeId;

        /// <summary>每次击杀获得的技能树经验。</summary>
        public const int KillExpPerKill = ConfigConstants.SkillTree.KillExpPerKill;

        /// <summary>每多少点技能树经验换 1 个技能点。</summary>
        public const int ExpPerSkillPoint = ConfigConstants.SkillTree.ExpPerSkillPoint;

        /// <summary>参考坐标内容包围盒左边界。</summary>
        public const float ReferenceMinX = ConfigConstants.SkillTree.ReferenceMinX;

        /// <summary>参考坐标内容包围盒上边界。</summary>
        public const float ReferenceMinY = ConfigConstants.SkillTree.ReferenceMinY;

        /// <summary>参考坐标内容包围盒右边界。</summary>
        public const float ReferenceMaxX = ConfigConstants.SkillTree.ReferenceMaxX;

        /// <summary>参考坐标内容包围盒下边界（设计稿逻辑下边界；u24 / u36 位于 3174.9）。</summary>
        public const float ReferenceMaxY = ConfigConstants.SkillTree.ReferenceMaxY;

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
            s_nodes = BuildNodes();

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
            get { return CollectNodeIds(SkillTreeNodeType.SkillUnlock); }
        }

        /// <summary>纯属性节点 id（u1 / u40 / u41 + 剑系 4 + 光系 3 = 10）。</summary>
        public static IReadOnlyList<string> StatNodeIds
        {
            get { return CollectNodeIds(SkillTreeNodeType.StatBoost); }
        }

        /// <summary>占位节点 id（5 个：u42 / u22 / u25 / u24 / u36）。</summary>
        public static IReadOnlyList<string> PlaceholderNodeIds
        {
            get { return CollectNodeIds(SkillTreeNodeType.Placeholder); }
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

        private static IReadOnlyList<string> CollectNodeIds(SkillTreeNodeType type)
        {
            List<string> ids = new List<string>();
            for (int i = 0; i < s_nodes.Length; i++)
            {
                if (s_nodes[i].Type == type)
                {
                    ids.Add(s_nodes[i].Id);
                }
            }

            return ids;
        }

        /// <summary>
        /// 把配置表生成的数据（<see cref="SkillTreeCatalogGenerated"/>）转换为对外不可变定义，
        /// 保证 JSON / Excel 是唯一事实来源，目录本身不再保留节点硬编码。
        /// </summary>
        private static SkillTreeNodeDefinition[] BuildNodes()
        {
            SkillTreeCatalogGenerated.Node[] source = SkillTreeCatalogGenerated.Nodes;
            SkillTreeNodeDefinition[] nodes = new SkillTreeNodeDefinition[source.Length];
            for (int i = 0; i < source.Length; i++)
            {
                SkillTreeCatalogGenerated.Node node = source[i];
                nodes[i] = new SkillTreeNodeDefinition(
                    node.Id,
                    node.DisplayName,
                    node.Type,
                    node.PointCost,
                    node.SkillId,
                    node.SkillAssetPath,
                    node.Description,
                    new Vector2(node.ReferenceX, node.ReferenceY),
                    node.Prerequisites,
                    node.Modifiers);
            }

            return nodes;
        }
    }
}
