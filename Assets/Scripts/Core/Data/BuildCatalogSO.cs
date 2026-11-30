using System.Collections.Generic;
using UnityEngine;

namespace Rouge.Core.Data
{
    /// <summary>
    /// ▸ 模块：BuildCatalogSO（占格 Build 家族目录）
    ///   是什么：把全部 Build 定义按「家族 + 等级」登记在一处，供背包融合时查「同名同级的下一级」。
    ///   为什么单独拆：融合规则（同名同级 → 升一级）是数据之间的**关系**而不是单个物品的属性；
    ///                等级载体采用「一级一 SO」（蓝图 Q1 方案 A），因此需要一张表把 2 家族 × 3 级串起来。
    ///   兜底：目录为空 / 未配置家族 id / 已满级 / 表内缺级时一律返回「不融合」，
    ///         调用方回落到普通放置或拒收，不会抛异常、也不会改背包。
    /// </summary>
    [CreateAssetMenu(fileName = "BuildCatalog", menuName = "Rouge/数据/Build 目录", order = 41)]
    public sealed class BuildCatalogSO : ScriptableObject
    {
        [Tooltip("本局可用的全部 Build 定义（2 家族 × 3 级 = 6 条）；同一家族的各级必须都在表内，融合才能查到下一级。")]
        [SerializeField] private ItemDefinitionSO[] builds = new ItemDefinitionSO[0];

        private static readonly ItemDefinitionSO[] EmptyBuilds = new ItemDefinitionSO[0];

        /// <summary>
        /// 探针 / 运行时注入的活动目录：场景内的 PlayerInventory 未显式指定 catalog 时作为兜底来源。
        /// EditMode 测试之间必须调用 <see cref="SetActive"/>（null）清空，避免静态状态串场。
        /// </summary>
        public static BuildCatalogSO Active { get; private set; }

        /// <summary>注入活动目录；传 null 表示清空。</summary>
        public static void SetActive(BuildCatalogSO catalog)
        {
            Active = catalog;
        }

        /// <summary>目录内全部 Build（只读；未配置时返回空数组而不是 null，遍历方无需判空）。</summary>
        public IReadOnlyList<ItemDefinitionSO> Builds
        {
            get { return builds != null && builds.Length > 0 ? builds : EmptyBuilds; }
        }

        /// <summary>按稳定 id 查找；itemId 为空或未命中返回 null，重复 id 取第一条。</summary>
        public ItemDefinitionSO FindById(string itemId)
        {
            if (string.IsNullOrEmpty(itemId) || builds == null)
            {
                return null;
            }

            for (int i = 0; i < builds.Length; i++)
            {
                ItemDefinitionSO candidate = builds[i];
                if (candidate != null && candidate.Id == itemId)
                {
                    return candidate;
                }
            }

            return null;
        }

        /// <summary>
        /// 查同家族、等级 +1 的 SO。
        /// current 为空 / 非 Build / 未配家族 / 已满级 / 表内缺级时返回 null。
        /// </summary>
        public ItemDefinitionSO FindNextLevel(ItemDefinitionSO current)
        {
            if (current == null || !current.IsBuild || !current.HasBuildFamily || !current.CanFuseUp || builds == null)
            {
                return null;
            }

            int nextLevel = current.BuildLevel + 1;
            for (int i = 0; i < builds.Length; i++)
            {
                ItemDefinitionSO candidate = builds[i];
                if (candidate == null || !candidate.IsBuild || !candidate.HasBuildFamily)
                {
                    continue;
                }

                if (candidate.BuildFamily == current.BuildFamily && candidate.BuildLevel == nextLevel)
                {
                    return candidate;
                }
            }

            return null;
        }

        /// <summary>
        /// 融合判定（纯查表，不改背包）：拾取物与背包内物品同家族、同等级、两者都还能再升阶，
        /// 且表内存在下一级时输出该 SO。
        /// 任一前置条件不满足（含已满级、家族不同、等级不同、表内缺级）都返回 false，
        /// 调用方按 GDD 3.4 走普通放置 / 拒收。
        /// </summary>
        public bool TryResolveFusion(ItemDefinitionSO picked, ItemDefinitionSO inBag, out ItemDefinitionSO fused)
        {
            fused = null;

            if (picked == null || inBag == null)
            {
                return false;
            }

            if (!picked.IsBuild || !inBag.IsBuild)
            {
                return false;
            }

            // 满级不再融合（GDD:304）：各自占格、独立生效。
            if (!picked.CanFuseUp || !inBag.CanFuseUp)
            {
                return false;
            }

            // 只有配置了家族 id 的资产才参与查表（兼容旧 T5 资产：只有 category、没有 family）。
            if (!picked.HasBuildFamily || !inBag.HasBuildFamily)
            {
                return false;
            }

            // 「同名同级」：家族相同 + 等级相同。
            if (picked.BuildFamily != inBag.BuildFamily || picked.BuildLevel != inBag.BuildLevel)
            {
                return false;
            }

            ItemDefinitionSO next = FindNextLevel(inBag);
            if (next == null || next.BuildLevel != inBag.BuildLevel + 1)
            {
                return false;
            }

            fused = next;
            return true;
        }
    }
}
