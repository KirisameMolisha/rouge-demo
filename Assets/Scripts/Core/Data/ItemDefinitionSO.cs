using System.Collections.Generic;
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

        [Header("Build（占格道具）")]
        [Tooltip("Build 家族 id（如 build_holy_charm）。同一家族的 L1 / L2 / L3 共享该值，融合按「家族 + 等级」查表；非 Build 留空。")]
        [SerializeField] private string buildFamily = string.Empty;

        [Tooltip("当前等级（1 起）。融合升一级 = 换成同家族高一级的 ItemDefinitionSO。")]
        [SerializeField, Min(1)] private int buildLevel = 1;

        [Tooltip("家族等级上限；蓝图 3.5 建议 3 级（L1 / L2 / L3），满级后不再参与融合。")]
        [SerializeField, Min(1)] private int buildMaxLevel = 3;

        [Tooltip("拾取后生效的属性加成（可多条；同 kind 会先求和再套聚合口径 final = base * (1 + Σpercent) + Σflat）。" +
                 "同家族各级独立配置，效果数值只写在这里，代码里不写死。")]
        [SerializeField] private BuildStatModifier[] buildModifiers = new BuildStatModifier[0];

        private static readonly BuildStatModifier[] EmptyBuildModifiers = new BuildStatModifier[0];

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

        /// <summary>是否道具类 Build（占 1 格、不堆叠，进主背包后实时提供属性加成）。</summary>
        public bool IsBuild { get { return category == ItemCategory.BuildProp; } }

        /// <summary>Build 家族 id（未配置返回空串）。同家族各级共享，融合按「家族 + 等级」查表。</summary>
        public string BuildFamily { get { return buildFamily != null ? buildFamily : string.Empty; } }

        /// <summary>当前等级（1 起；运行期收敛到 1~BuildMaxLevel）。</summary>
        public int BuildLevel { get { return Mathf.Clamp(buildLevel, 1, BuildMaxLevel); } }

        /// <summary>家族等级上限（不小于 1）。</summary>
        public int BuildMaxLevel { get { return Mathf.Max(1, buildMaxLevel); } }

        /// <summary>Build 的属性加成（只读；未配置时返回空数组而不是 null，聚合方无需判空）。</summary>
        public IReadOnlyList<BuildStatModifier> BuildModifiers
        {
            get
            {
                return buildModifiers != null && buildModifiers.Length > 0
                    ? buildModifiers
                    : EmptyBuildModifiers;
            }
        }

        /// <summary>是否还能向上融合（是 Build 且未达家族等级上限）。</summary>
        public bool CanFuseUp { get { return IsBuild && BuildLevel < BuildMaxLevel; } }

        /// <summary>是否已配置家族 id（融合查表的前置条件：旧资产可能只有 category、没有 family）。</summary>
        public bool HasBuildFamily { get { return !string.IsNullOrEmpty(BuildFamily); } }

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

            // Build 段：等级收敛到 1~上限；上限不小于 1。
            if (buildFamily == null) buildFamily = string.Empty;
            buildMaxLevel = Mathf.Max(1, buildMaxLevel);
            buildLevel = Mathf.Clamp(buildLevel, 1, buildMaxLevel);

            if (category == ItemCategory.BuildProp)
            {
                // 蓝图 3.5：Build 一律占 1 格、不可堆叠，融合后仍占 1 格。
                slotSize = 1;
                maxStack = 1;
            }
        }
    }
}
