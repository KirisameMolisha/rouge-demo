using System;
using System.Collections.Generic;
using UnityEngine;

namespace Rouge.Core.Data
{
    /// <summary>
    /// 工作台（永久强化）单项配置。
    ///
    /// 数值只写在这里，据点服务（HubDataService）按 id 解释语义：
    ///   · max_hp        —— 每级 +valuePerLevel 生命上限；
    ///   · sell_bonus    —— 每级 +valuePerLevel 变现比例（0.05 = +5%）；
    ///   · bag_expansion —— 占位（isPlaceholderDisabled = true，本阶段只展示不可购买）；
    ///   · quick_slot_expansion —— 占位（同上）。
    /// </summary>
    [Serializable]
    public sealed class WorkshopUpgradeDefinition
    {
        [Tooltip("稳定 ID，供存档与据点服务引用（max_hp / sell_bonus / bag_expansion / quick_slot_expansion）。")]
        public string id = string.Empty;

        [Tooltip("UI 显示名。")]
        public string displayName = string.Empty;

        [TextArea(1, 3)]
        [Tooltip("详情/悬停说明。")]
        public string description = string.Empty;

        [Min(1)]
        [Tooltip("等级上限。")]
        public int maxLevel = 5;

        [Min(0)]
        [Tooltip("升到 1 级的物资费用。")]
        public int baseCost = 50;

        [Min(0)]
        [Tooltip("每提升 1 级费用的固定增量：费用 = baseCost + 当前等级 × costIncreasePerLevel。")]
        public int costIncreasePerLevel = 25;

        [Tooltip("每级效果数值；max_hp 解释为生命上限 +N，sell_bonus 解释为变现比例 +N%。")]
        public float valuePerLevel = 10f;

        [Tooltip("占位项：本阶段只展示、置灰并给出拒绝原因，不可购买。")]
        public bool isPlaceholderDisabled;

        [Tooltip("占位/不可购买时展示的原因。")]
        public string disabledReason = "该强化暂未开放";

        /// <summary>升到下一级的费用（currentLevel = 当前等级，0 表示尚未解锁）。</summary>
        public int GetCost(int currentLevel)
        {
            int level = Mathf.Max(0, currentLevel);
            return Mathf.Max(0, baseCost + level * Mathf.Max(0, costIncreasePerLevel));
        }

        /// <summary>是否已达等级上限。</summary>
        public bool IsMaxLevel(int currentLevel)
        {
            return Mathf.Max(0, currentLevel) >= Mathf.Max(1, maxLevel);
        }

        /// <summary>把资产上的手填值收敛到合法范围（空 id 由 Host 服务按列表下标兜底，不在这里造 id）。</summary>
        public void Sanitize()
        {
            id = id != null ? id.Trim() : string.Empty;
            displayName = displayName != null ? displayName.Trim() : string.Empty;
            description = description != null ? description : string.Empty;
            disabledReason = disabledReason != null ? disabledReason.Trim() : string.Empty;
            maxLevel = Mathf.Max(1, maxLevel);
            baseCost = Mathf.Max(0, baseCost);
            costIncreasePerLevel = Mathf.Max(0, costIncreasePerLevel);
            valuePerLevel = Mathf.Max(0f, valuePerLevel);
        }

        public WorkshopUpgradeDefinition Clone()
        {
            return (WorkshopUpgradeDefinition)MemberwiseClone();
        }
    }

    /// <summary>
    /// 据点经济与工作台配置（v3 新增）。
    ///
    /// 所有据点收支、疗养费用/局数、欠债扣缴比例、工作台数值都集中在这个只读配置资产里，
    /// HubDataService 只读不写；换资产即可整体调价，代码中不写死经济数值。
    /// 推荐默认资产：Assets/ScriptableObjects/Configs/HubEconomy_Default.asset。
    /// </summary>
    [CreateAssetMenu(fileName = "HubEconomyConfig", menuName = "Rouge/数据/据点经济配置", order = 40)]
    public sealed class HubEconomyConfigSO : ScriptableObject
    {
        // 工作台强化 ID（与存档/UI 共用，改 id 必须迁移存档）。
        public const string UpgradeMaxHp = "max_hp";
        public const string UpgradeSellBonus = "sell_bonus";
        public const string UpgradeBagExpansion = "bag_expansion";
        public const string UpgradeQuickSlotExpansion = "quick_slot_expansion";

        [Header("冷启动与基础经济")]
        [Min(0)]
        [Tooltip("新档冷启动播种的初始物资。")]
        public int initialSupplies = 200;

        [Range(0f, 5f)]
        [Tooltip("仓库物品单件变现比例（0.6 = 按基础价值 60% 变现；工作台 sell_bonus 在此之上累加）。")]
        public float sellPriceRatio = 0.6f;

        [Range(0f, 5f)]
        [Tooltip("商店购买物品的价格倍率（1 = 按基础价值原价；后续活动/Debuff 可调）。")]
        public float buyPriceRatio = 1f;

        [Min(0)]
        [Tooltip("招募一名随机佣兵的费用（占位数值，由第 5 章数值表最终确定）。")]
        public int recruitCost = 1;

        [Header("疗养院")]
        [Min(0)]
        [Tooltip("送一名佣兵进疗养院的费用（占位数值）。")]
        public int sanatoriumCost = 1;

        [Min(1)]
        [Tooltip("疗养锁定的下潜局数：每完成 1 局结算 recoveryRunsRemaining -1，归零当次结算后恢复可用。")]
        public int sanatoriumDurationRuns = 2;

        [Min(0)]
        [Tooltip("疗养结束时恢复的理智值。")]
        public int sanatoriumSanityGain = 1;

        [Min(0)]
        [Tooltip("疗养结束时降低的当前腐化数值（不能突破永久腐化基底）。")]
        public int sanatoriumCorruptionReduce = 1;

        [Header("欠债应急新兵")]
        [Range(0f, 1f)]
        [Tooltip("欠债佣兵出战结算后，收益自动扣缴还债的比例（0.5 = 50%；上限为剩余欠债金额）。")]
        public float debtRepayRatio = 0.5f;

        [Header("工作台永久强化")]
        [Tooltip("工作台强化项列表；max_hp 与 sell_bonus 本阶段可购买，bag_expansion / quick_slot_expansion 置为占位。")]
        public List<WorkshopUpgradeDefinition> workshopUpgrades = new List<WorkshopUpgradeDefinition>();

        /// <summary>实际初始物资（不小于 0）。</summary>
        public int InitialSupplies { get { return Mathf.Max(0, initialSupplies); } }

        /// <summary>实际变现实付比例（0~5）。</summary>
        public float SellPriceRatio { get { return Mathf.Clamp(sellPriceRatio, 0f, 5f); } }

        /// <summary>实际购买价格倍率（0~5）。</summary>
        public float BuyPriceRatio { get { return Mathf.Clamp(buyPriceRatio, 0f, 5f); } }

        /// <summary>实际招募费用（不小于 0）。</summary>
        public int RecruitCost { get { return Mathf.Max(0, recruitCost); } }

        /// <summary>实际疗养费用（不小于 0）。</summary>
        public int SanatoriumCost { get { return Mathf.Max(0, sanatoriumCost); } }

        /// <summary>实际疗养锁定的下潜局数（至少 1）。</summary>
        public int SanatoriumDurationRuns { get { return Mathf.Max(1, sanatoriumDurationRuns); } }

        /// <summary>实际疗养理智恢复量（不小于 0）。</summary>
        public int SanatoriumSanityGain { get { return Mathf.Max(0, sanatoriumSanityGain); } }

        /// <summary>实际疗养腐化削减量（不小于 0）。</summary>
        public int SanatoriumCorruptionReduce { get { return Mathf.Max(0, sanatoriumCorruptionReduce); } }

        /// <summary>实际欠债扣缴比例（0~1）。</summary>
        public float DebtRepayRatio { get { return Mathf.Clamp01(debtRepayRatio); } }

        /// <summary>工作台强化列表（空资产回退到四项默认配置，保证 UI/服务不空转）。</summary>
        public IReadOnlyList<WorkshopUpgradeDefinition> WorkshopUpgrades
        {
            get
            {
                EnsureDefaultUpgrades();
                return workshopUpgrades;
            }
        }

        /// <summary>按 id 查找工作台强化项；不存在返回 null。</summary>
        public WorkshopUpgradeDefinition FindUpgrade(string upgradeId)
        {
            if (string.IsNullOrEmpty(upgradeId)) return null;

            EnsureDefaultUpgrades();
            for (int i = 0; i < workshopUpgrades.Count; i++)
            {
                WorkshopUpgradeDefinition upgrade = workshopUpgrades[i];
                if (upgrade != null && upgrade.id == upgradeId) return upgrade;
            }

            return null;
        }

        /// <summary>升到下一级的费用；未知强化返回 -1。</summary>
        public int GetUpgradeCost(string upgradeId, int currentLevel)
        {
            WorkshopUpgradeDefinition upgrade = FindUpgrade(upgradeId);
            return upgrade != null ? upgrade.GetCost(currentLevel) : -1;
        }

        /// <summary>某项强化是否被标记为占位（只展示不可买）。</summary>
        public bool IsPlaceholderUpgrade(string upgradeId)
        {
            WorkshopUpgradeDefinition upgrade = FindUpgrade(upgradeId);
            return upgrade != null && upgrade.isPlaceholderDisabled;
        }

        /// <summary>补偿空列表：只在列表为空时补默认四项，不覆盖策划已配置的条目。</summary>
        public void EnsureDefaultUpgrades()
        {
            if (workshopUpgrades != null && workshopUpgrades.Count > 0)
            {
                for (int i = 0; i < workshopUpgrades.Count; i++)
                {
                    if (workshopUpgrades[i] != null) workshopUpgrades[i].Sanitize();
                }

                return;
            }

            workshopUpgrades = CreateDefaultUpgrades();
        }

        /// <summary>四项默认工作台强化（max_hp / sell_bonus 可买；bag_expansion / quick_slot_expansion 占位）。</summary>
        public static List<WorkshopUpgradeDefinition> CreateDefaultUpgrades()
        {
            return new List<WorkshopUpgradeDefinition>
            {
                new WorkshopUpgradeDefinition
                {
                    id = UpgradeMaxHp,
                    displayName = "生命上限强化",
                    description = "永久提升出战佣兵的生命上限（每级 +10）。",
                    maxLevel = 5,
                    baseCost = 50,
                    costIncreasePerLevel = 25,
                    valuePerLevel = 10f,
                },
                new WorkshopUpgradeDefinition
                {
                    id = UpgradeSellBonus,
                    displayName = "仓库变现强化",
                    description = "仓库物品变现比例永久提升（每级 +5%）。",
                    maxLevel = 5,
                    baseCost = 40,
                    costIncreasePerLevel = 20,
                    valuePerLevel = 0.05f,
                },
                new WorkshopUpgradeDefinition
                {
                    id = UpgradeBagExpansion,
                    displayName = "背包扩容（待开放）",
                    description = "扩展主背包格位；本阶段仅展示。",
                    maxLevel = 3,
                    baseCost = 80,
                    costIncreasePerLevel = 40,
                    valuePerLevel = 1f,
                    isPlaceholderDisabled = true,
                    disabledReason = "背包扩容将在后续版本开放",
                },
                new WorkshopUpgradeDefinition
                {
                    id = UpgradeQuickSlotExpansion,
                    displayName = "随身槽扩容（待开放）",
                    description = "扩展随身补给槽数量；本阶段仅展示。",
                    maxLevel = 2,
                    baseCost = 60,
                    costIncreasePerLevel = 30,
                    valuePerLevel = 1f,
                    isPlaceholderDisabled = true,
                    disabledReason = "随身槽扩容将在后续版本开放",
                },
            };
        }

        private void Reset()
        {
            EnsureDefaultUpgrades();
        }

        private void OnValidate()
        {
            initialSupplies = Mathf.Max(0, initialSupplies);
            sellPriceRatio = Mathf.Clamp(sellPriceRatio, 0f, 5f);
            buyPriceRatio = Mathf.Clamp(buyPriceRatio, 0f, 5f);
            recruitCost = Mathf.Max(0, recruitCost);
            sanatoriumCost = Mathf.Max(0, sanatoriumCost);
            sanatoriumDurationRuns = Mathf.Max(1, sanatoriumDurationRuns);
            sanatoriumSanityGain = Mathf.Max(0, sanatoriumSanityGain);
            sanatoriumCorruptionReduce = Mathf.Max(0, sanatoriumCorruptionReduce);
            debtRepayRatio = Mathf.Clamp01(debtRepayRatio);

            EnsureDefaultUpgrades();
        }
    }
}
