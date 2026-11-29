using Rouge.Core.Data;

namespace Rouge.Battle.UI
{
    /// <summary>
    /// ▸ 模块：ItemDisplayUtility（物品文本格式化，背包 / 双栏搜刮 UI 共用）
    ///   是什么：把 <see cref="ItemDefinitionSO"/> 的分类、占格、价值、消耗效果转成中文文案，
    ///           避免 Tooltip、格子、搜刮行各写一份 switch。
    ///   约束：只读物品定义，不缓存、不改数据；所有方法对 null 安全。
    /// </summary>
    public static class ItemDisplayUtility
    {
        /// <summary>分类中文名（与 GDD 的“战利品 / 消耗品 / 构筑道具”一致）。</summary>
        public static string GetCategoryName(ItemCategory category)
        {
            switch (category)
            {
                case ItemCategory.Consumable:
                    return "消耗品";
                case ItemCategory.BuildProp:
                    return "构筑道具";
                default:
                    return "战利品";
            }
        }

        /// <summary>物品显示名：displayName 为空时退回资产名，再为空退回“未知物品”。</summary>
        public static string GetDisplayName(ItemDefinitionSO item)
        {
            if (item == null)
            {
                return "未知物品";
            }

            if (!string.IsNullOrEmpty(item.displayName))
            {
                return item.displayName;
            }

            return string.IsNullOrEmpty(item.name) ? "未知物品" : item.name;
        }

        /// <summary>使用效果文案；没有效果返回空串（调用方据此隐藏效果行）。</summary>
        public static string BuildEffectText(ItemDefinitionSO item)
        {
            if (item == null)
            {
                return string.Empty;
            }

            int value = item.effectValue;
            switch (item.effectType)
            {
                case ConsumableEffectType.HealHp:
                    return "使用：回复 " + value + " 点生命";
                case ConsumableEffectType.ReduceCorruption:
                    return "使用：降低 " + value + " 点腐化";
                case ConsumableEffectType.RestoreSanity:
                    return "使用：回复 " + value + " 点理智";
                case ConsumableEffectType.Lockpick:
                    return "使用：消耗 1 个撬锁器打开上锁容器";
                case ConsumableEffectType.SmokeBomb:
                    return "使用：投掷烟雾弹，遮挡敌人视野";
                default:
                    if (item.Category == ItemCategory.BuildProp)
                    {
                        return "构筑道具：具体效果由构筑系统提供";
                    }

                    return string.Empty;
            }
        }

        /// <summary>单行摘要：分类 · 占格 · 价值，供搜刮列表行使用。</summary>
        public static string BuildSummaryLine(ItemDefinitionSO item)
        {
            if (item == null)
            {
                return string.Empty;
            }

            return GetCategoryName(item.Category) + " · 占 " + item.SlotSize + " 格 · 价值 " + item.baseValue;
        }

        /// <summary>堆叠数量文案：1 件不显示数字，避免格子被“×1”占满。</summary>
        public static string BuildCountText(int count)
        {
            return count > 1 ? "×" + count : string.Empty;
        }
    }
}
