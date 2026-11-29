namespace Rouge.Core.Data
{
    /// <summary>
    /// 物品大类。决定占格、堆叠与用途的基础规则：
    /// · Loot：战利品物资，撤离变现的主要来源，按资产配置可堆叠；
    /// · Consumable：功能消耗品（血瓶 / 撬锁器 / 烟雾弹等），可堆叠，可放入随身补给槽；
    /// · BuildProp：道具类 Build，占主背包格位，不堆叠（maxStack 固定为 1）。
    /// </summary>
    public enum ItemCategory
    {
        /// <summary>战利品物资（撤离后入仓 / 变现）。</summary>
        Loot = 0,

        /// <summary>功能消耗品（可使用、可堆叠、可进随身补给槽）。</summary>
        Consumable = 1,

        /// <summary>道具类 Build（占格、不堆叠、拾取即生效）。</summary>
        BuildProp = 2,
    }

    /// <summary>
    /// 消耗品效果类型。背包模型只负责“使用并扣除数量”，
    /// 真正修改血量 / 理智 / 腐化的逻辑由调用方通过回调按本枚举执行。
    /// </summary>
    public enum ConsumableEffectType
    {
        /// <summary>无效果（占位 / 任务物品）。</summary>
        None = 0,

        /// <summary>回复生命值（数值取 ItemDefinitionSO.effectValue）。</summary>
        HealHp = 1,

        /// <summary>降低腐化值。</summary>
        ReduceCorruption = 2,

        /// <summary>回复理智值。</summary>
        RestoreSanity = 3,

        /// <summary>撬锁（对锁定容器 / 门使用）。</summary>
        Lockpick = 4,

        /// <summary>烟雾弹（制造脱战烟幕）。</summary>
        SmokeBomb = 5,
    }
}
