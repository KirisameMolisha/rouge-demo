using System.Collections.Generic;
using Rouge.Core.Data;
using Rouge.Save;

namespace Rouge.Hub.UI
{
    /// <summary>
    /// ▸ 模块：据点 UI 的内容目录（物品 / 技能定义查找）。
    ///   为什么存在：<see cref="Rouge.Hub.Services.HubDataService"/> 只认 id，仓库与商店行却要中文名与说明；
    ///   把「id → ScriptableObject」的翻译集中在这里，页面组件就不必各自持有资产数组。
    ///   查找键同时支持 SO 的 <c>id</c> 与资产名（例如 <c>consumable_heal_potion</c> 与 <c>Item_HealPotion</c>），
    ///   这样既能满足运行时存档 id，也能让构建器用资产名做默认商店配置。
    /// </summary>
    public sealed class HubContentCatalog
    {
        private readonly Dictionary<string, ItemDefinitionSO> items = new Dictionary<string, ItemDefinitionSO>();
        private readonly Dictionary<string, SkillDefinitionSO> skills = new Dictionary<string, SkillDefinitionSO>();
        private readonly List<ItemDefinitionSO> itemList = new List<ItemDefinitionSO>();
        private readonly List<SkillDefinitionSO> skillList = new List<SkillDefinitionSO>();
        private readonly List<string> skillIds = new List<string>();

        public HubContentCatalog(
            IEnumerable<ItemDefinitionSO> itemDefinitions,
            IEnumerable<SkillDefinitionSO> skillDefinitions)
        {
            if (itemDefinitions != null)
            {
                foreach (ItemDefinitionSO item in itemDefinitions)
                {
                    if (item == null || itemList.Contains(item))
                    {
                        continue;
                    }

                    itemList.Add(item);
                    RegisterItem(item);
                }
            }

            if (skillDefinitions != null)
            {
                foreach (SkillDefinitionSO skill in skillDefinitions)
                {
                    if (skill == null || skillList.Contains(skill))
                    {
                        continue;
                    }

                    skillList.Add(skill);
                    RegisterSkill(skill);
                }
            }
        }

        /// <summary>物品定义（只读）。</summary>
        public IReadOnlyList<ItemDefinitionSO> Items { get { return itemList; } }

        /// <summary>技能定义（只读）。</summary>
        public IReadOnlyList<SkillDefinitionSO> Skills { get { return skillList; } }

        /// <summary>可装配技能 id 池（顺序稳定，供 HubDataService 校验 Q/E）。</summary>
        public IReadOnlyList<string> SkillIds { get { return skillIds; } }

        /// <summary>按 id 或资产名查找物品；找不到返回 null。</summary>
        public ItemDefinitionSO GetItem(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return null;
            }

            ItemDefinitionSO item;
            if (items.TryGetValue(key, out item))
            {
                return item;
            }

            return null;
        }

        /// <summary>按 id 或资产名查找技能；找不到返回 null。</summary>
        public SkillDefinitionSO GetSkill(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return null;
            }

            SkillDefinitionSO skill;
            if (skills.TryGetValue(key, out skill))
            {
                return skill;
            }

            return null;
        }

        /// <summary>物品中文名；缺失时回退为 id 本身（避免界面出现空白）。</summary>
        public string GetItemName(string itemId)
        {
            ItemDefinitionSO item = GetItem(itemId);
            if (item == null)
            {
                return string.IsNullOrEmpty(itemId) ? ConfigUITexts.Hub.CatalogUnknownItem : itemId;
            }

            return string.IsNullOrEmpty(item.displayName) ? item.Id : item.displayName;
        }

        /// <summary>技能中文名；缺失时回退为 id 本身。</summary>
        public string GetSkillName(string skillId)
        {
            SkillDefinitionSO skill = GetSkill(skillId);
            if (skill == null)
            {
                return string.IsNullOrEmpty(skillId) ? ConfigUITexts.Common.Unassigned : skillId;
            }

            return string.IsNullOrEmpty(skill.DisplayName) ? skill.Id : skill.DisplayName;
        }

        /// <summary>物品说明（优先使用策划填写的 description，其次按效果类型生成）。</summary>
        public string DescribeItem(ItemDefinitionSO item)
        {
            if (item == null)
            {
                return string.Empty;
            }

            if (!string.IsNullOrEmpty(item.description))
            {
                return item.description;
            }

            switch (item.effectType)
            {
                case ConsumableEffectType.HealHp:
                    return UIText.Format(ConfigUITexts.Hub.CatalogHeal, item.effectValue);
                case ConsumableEffectType.RestoreSanity:
                    return UIText.Format(ConfigUITexts.Hub.CatalogSanity, item.effectValue);
                case ConsumableEffectType.ReduceCorruption:
                    return UIText.Format(ConfigUITexts.Hub.CatalogCorruption, item.effectValue);
                case ConsumableEffectType.Lockpick:
                    return ConfigUITexts.Hub.CatalogLockpick;
                default:
                    return item.Category == ItemCategory.Loot
                        ? ConfigUITexts.Hub.CatalogLoot
                        : ConfigUITexts.Hub.CatalogNoEffect;
            }
        }

        /// <summary>技能概要（冷却与伤害倍率），供装配页展示。</summary>
        public string DescribeSkill(SkillDefinitionSO skill)
        {
            if (skill == null)
            {
                return string.Empty;
            }

            return UIText.Format(
                ConfigUITexts.Hub.CatalogSkillLine,
                skill.Cooldown.ToString("0.#"),
                skill.DamageMultiplier.ToString("0.##"));
        }

        /// <summary>物品栏位的中文说明。</summary>
        public static string DescribePlacement(ItemPlacement placement)
        {
            switch (placement)
            {
                case ItemPlacement.CarrySlot:
                    return ConfigUITexts.Hub.CatalogPlacementCarry;
                case ItemPlacement.SafePocket:
                    return ConfigUITexts.Hub.CatalogPlacementSafe;
                default:
                    return ConfigUITexts.Hub.CatalogPlacementBag;
            }
        }

        private void RegisterItem(ItemDefinitionSO item)
        {
            if (!string.IsNullOrEmpty(item.id) && !items.ContainsKey(item.id))
            {
                items.Add(item.id, item);
            }

            if (!string.IsNullOrEmpty(item.name) && !items.ContainsKey(item.name))
            {
                items.Add(item.name, item);
            }
        }

        private void RegisterSkill(SkillDefinitionSO skill)
        {
            if (!string.IsNullOrEmpty(skill.id) && !skills.ContainsKey(skill.id))
            {
                skills.Add(skill.id, skill);
            }

            if (!string.IsNullOrEmpty(skill.name) && !skills.ContainsKey(skill.name))
            {
                skills.Add(skill.name, skill);
            }

            if (!string.IsNullOrEmpty(skill.Id) && !skillIds.Contains(skill.Id))
            {
                skillIds.Add(skill.Id);
            }
        }
    }

    /// <summary>据点默认商店物品（资产名，构建器未显式绑定时按此解析）。</summary>
    public static class HubShopDefaults
    {
        public const string HealPotion = "Item_HealPotion";
        public const string SanityTonic = "Item_SanityTonic";
        public const string PurifyVial = "Item_PurifyVial";

        public static readonly string[] ItemAssetNames =
        {
            HealPotion,
            SanityTonic,
            PurifyVial,
        };
    }
}
