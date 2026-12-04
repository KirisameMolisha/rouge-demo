using Rouge.Core.Data;

namespace Rouge.Battle.Player
{
    /// <summary>
    /// 一次消耗品结算的结果。
    /// <para>
    /// 数量扣除先于效果结算，因此「用掉了但没生效」（生命已满 / 腐化已在永久基底 / 双轴系统未接入）是合法状态：
    /// <see cref="Effected"/> 为 false，<see cref="AppliedDelta"/> 为 0。HUD 依赖本结果决定提示真实数值还是中性提示，
    /// 避免「数量已扣、界面却谎报生效」。
    /// </para>
    /// </summary>
    public readonly struct ConsumableUseResult
    {
        /// <summary>空结果（物品为空或结算被跳过时使用）。</summary>
        public static readonly ConsumableUseResult None =
            new ConsumableUseResult(null, ConsumableEffectType.None, 0, 0, false);

        public ConsumableUseResult(ItemDefinitionSO item,
                                   ConsumableEffectType effectType,
                                   int requestedDelta,
                                   int appliedDelta,
                                   bool effected)
        {
            Item = item;
            EffectType = effectType;
            RequestedDelta = requestedDelta;
            AppliedDelta = appliedDelta;
            Effected = effected;
        }

        /// <summary>被使用的物品定义（可能为空）。</summary>
        public ItemDefinitionSO Item { get; }

        /// <summary>物品配置的效果类型。</summary>
        public ConsumableEffectType EffectType { get; }

        /// <summary>物品配置的期望数值（治疗量 / 期望降低的腐化）。</summary>
        public int RequestedDelta { get; }

        /// <summary>实际生效量：治疗实际回复的生命，或腐化实际降低的点数（恒 ≥ 0）。</summary>
        public int AppliedDelta { get; }

        /// <summary>是否真正改变了游戏状态；false 表示数量已扣除但效果未生效。</summary>
        public bool Effected { get; }
    }
}
