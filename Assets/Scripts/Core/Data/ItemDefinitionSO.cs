using UnityEngine;

namespace Rouge.Core.Data
{
    /// <summary>
    /// 物品定义资产（只读配置，不含运行期数量）。
    ///
    /// 背包与存档只持有本资产的引用 / id，数量与格位归 InventorySlotEntry 与 InventoryModel。
    /// 数值约束在运行期通过 SlotSize / MaxStack / Weight 属性兜底，避免资产被手改成非法值后把背包算坏。
    /// 物品同时具备「占格数」与「单件重量」：格位限制空间排列，重量限制负重机动。
    /// </summary>
    [CreateAssetMenu(fileName = "ItemDefinition", menuName = "Rouge/数据/物品定义")]
    public sealed class ItemDefinitionSO : ScriptableObject
    {
        [Header("身份")]
        [Tooltip("稳定唯一 ID，供存档 / 数据表 / 掉落表引用；不要用显示名代替。")]
        public string id = string.Empty;

        [Tooltip("UI 显示名。")]
        public string displayName = "新物品";

        [Tooltip("背包格、拾取提示与详情面板使用的图标。")]
        public Sprite icon;

        [Header("分类、占格与重量")]
        [Tooltip("Loot = 战利品，Consumable = 消耗品，BuildProp = 道具类 Build。")]
        public ItemCategory category = ItemCategory.Loot;

        [Tooltip("在主背包中占用的连续格数（1~3）。多格物品从锚点格向后连续占用；" +
                 "放入贴身安全格时必须整件落在安全格内，不允许跨入非安全格。")]
        [Range(1, 3)]
        public int slotSize = 1;

        [Tooltip("单格最大堆叠数量。消耗品默认 3；道具类 Build 在运行期固定按 1 处理。")]
        [Min(1)]
        public int maxStack = 3;

        [Tooltip("单件重量（0 表示不占负重）。背包总重量 = 主背包 + 随身补给槽内所有物品的单件重量 × 数量。")]
        [Min(0f)]
        public float weight = 1f;

        [Header("经济与描述")]
        [Tooltip("基础价值（供撤离结算 / 商店估价使用，本任务不参与计算）。")]
        [Min(0)]
        public int baseValue;

        [TextArea(2, 6)]
        [Tooltip("详情面板描述文本。")]
        public string description = string.Empty;

        [Header("消耗品效果")]
        [Tooltip("使用该消耗品时要执行的效果；非消耗品保持 None。")]
        public ConsumableEffectType effectType = ConsumableEffectType.None;

        [Tooltip("效果数值：effectType = HealHp 时为回复血量，其它类型按枚举语义解释。")]
        public int effectValue;

        /// <summary>稳定 ID（原样返回，空值由存档导入 / 导出方负责报错）。</summary>
        public string Id { get { return id; } }

        /// <summary>物品分类（只读）。</summary>
        public ItemCategory Category { get { return category; } }

        /// <summary>实际占格数（运行期强制收敛到 1~3）。</summary>
        public int SlotSize { get { return Mathf.Clamp(slotSize, 1, 3); } }

        /// <summary>实际堆叠上限（道具类 Build 固定为 1）。</summary>
        public int MaxStack
        {
            get { return category == ItemCategory.BuildProp ? 1 : Mathf.Max(1, maxStack); }
        }

        /// <summary>单件重量（运行期强制不小于 0）。</summary>
        public float Weight { get { return Mathf.Max(0f, weight); } }

        /// <summary>回复量（仅 HealHp 有效，其余为 0），方便消耗品执行方直接读取。</summary>
        public int HealAmount
        {
            get { return effectType == ConsumableEffectType.HealHp ? Mathf.Max(0, effectValue) : 0; }
        }

        /// <summary>是否为可进入随身补给槽的消耗品（单格消耗品）。</summary>
        public bool IsQuickSlotConsumable
        {
            get { return category == ItemCategory.Consumable && SlotSize == 1; }
        }

        private void OnValidate()
        {
            slotSize = Mathf.Clamp(slotSize, 1, 3);
            maxStack = category == ItemCategory.BuildProp ? 1 : Mathf.Max(1, maxStack);
            weight = Mathf.Max(0f, weight);
            baseValue = Mathf.Max(0, baseValue);
            effectValue = Mathf.Max(0, effectValue);

            if (id == null) id = string.Empty;
            if (displayName == null) displayName = string.Empty;
            if (description == null) description = string.Empty;
        }
    }
}
