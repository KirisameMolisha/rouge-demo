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
                    return ConfigUITexts.Item.CategoryConsumable;
                case ItemCategory.BuildProp:
                    return ConfigUITexts.Item.CategoryBuild;
                default:
                    return ConfigUITexts.Item.CategoryLoot;
            }
        }

        /// <summary>物品显示名：displayName 为空时退回资产名，再为空退回“未知物品”。</summary>
        public static string GetDisplayName(ItemDefinitionSO item)
        {
            if (item == null)
            {
                return ConfigUITexts.Item.Unknown;
            }

            if (!string.IsNullOrEmpty(item.displayName))
            {
                return item.displayName;
            }

            return string.IsNullOrEmpty(item.name) ? ConfigUITexts.Item.Unknown : item.name;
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
                    return UIText.Format(ConfigUITexts.Item.EffectHeal, value);
                case ConsumableEffectType.ReduceCorruption:
                    return UIText.Format(ConfigUITexts.Item.EffectCorruption, value);
                case ConsumableEffectType.RestoreSanity:
                    return UIText.Format(ConfigUITexts.Item.EffectSanity, value);
                case ConsumableEffectType.Lockpick:
                    return ConfigUITexts.Item.EffectLockpick;
                case ConsumableEffectType.SmokeBomb:
                    return ConfigUITexts.Item.EffectSmoke;
                default:
                    if (item.Category == ItemCategory.BuildProp)
                    {
                        return ConfigUITexts.Item.EffectBuild;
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

            return UIText.Format(
                ConfigUITexts.Item.SummaryFormat,
                GetCategoryName(item.Category),
                item.SlotSize,
                item.baseValue);
        }

        /// <summary>堆叠数量文案：1 件不显示数字，避免格子被“×1”占满。</summary>
        public static string BuildCountText(int count)
        {
            return count > 1 ? UIText.Format(ConfigUITexts.Common.Count, count) : string.Empty;
        }
    }
}
