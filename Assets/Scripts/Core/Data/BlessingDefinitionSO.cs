using UnityEngine;

namespace Rouge.Core.Data
{
    /// <summary>
    /// 赐福品质。抽选时按理智档位的品质权重决定，只影响出率，不影响效果数值。
    /// 枚举值会被 .asset 以 int 序列化，只允许追加，不允许插入 / 重排。
    /// </summary>
    public enum BlessingRarity
    {
        /// <summary>普通（低品质）。</summary>
        Common = 0,

        /// <summary>稀有（中品质）。</summary>
        Rare = 1,

        /// <summary>史诗（高品质）。</summary>
        Epic = 2,
    }

    /// <summary>
    /// ▸ 模块：BlessingDefinitionSO（赐福定义）
    ///   是什么：一条可被三选一抽到的赐福，包含身份、品质、展示文案与 BuildStatModifier 效果列表；
    ///           邪神赐福额外带腐化代价。
    ///   怎么用：由 <see cref="BlessingPoolSO"/> 组局，<see cref="BlessingRunState"/> 在接受时
    ///           把效果注册到 PlayerStatAggregator，并把腐化代价写入 IRunAxesService。
    ///   约束：效果数值只写在本资产上（蓝图 R12），代码不得写死任何效果数值；
    ///         id 是排除重复提供与存档的唯一键，留空时回退为资产名。
    /// </summary>
    [CreateAssetMenu(fileName = "Blessing", menuName = "Rouge/数据/赐福定义", order = 220)]
    public sealed class BlessingDefinitionSO : ScriptableObject
    {
        [Header("身份")]
        [Tooltip("稳定 ID（排除重复提供、测试与存档用）；留空时回退为资产名。")]
        public string id = string.Empty;

        [Tooltip("弹窗与图鉴显示的名称；留空时回退为 ID。")]
        public string displayName = string.Empty;

        [Tooltip("图标（当前最简弹窗以文字为主，可为空）。")]
        public Sprite icon;

        [TextArea(2, 5)]
        [Tooltip("效果描述（纯展示文本；效果数值以 modifiers 为准）。")]
        public string description = string.Empty;

        [Header("抽选")]
        [Tooltip("品质；决定该条目在各理智档位下的出现权重。")]
        public BlessingRarity rarity = BlessingRarity.Common;

        [Tooltip("是否邪神赐福；勾选后接受时按 corruptionGain 增加腐化。")]
        public bool isEvilPantheon;

        [Tooltip("接受时增加的腐化值（仅邪神赐福生效）。")]
        [Min(0)]
        public int corruptionGain;

        [Header("效果")]
        [Tooltip("属性加成列表；接受时整体注册到 PlayerStatAggregator（同一赐福只注册一次）。")]
        public BuildStatModifier[] modifiers = new BuildStatModifier[0];

        /// <summary>排除重复提供用的稳定 ID；id 为空时回退为资产名。</summary>
        public string Id
        {
            get { return string.IsNullOrEmpty(id) ? name : id; }
        }

        /// <summary>展示名称；displayName 为空时回退为 <see cref="Id"/>。</summary>
        public string DisplayName
        {
            get { return string.IsNullOrEmpty(displayName) ? Id : displayName; }
        }

        /// <summary>效果描述。</summary>
        public string Description
        {
            get { return description; }
        }

        /// <summary>品质。</summary>
        public BlessingRarity Rarity
        {
            get { return rarity; }
        }

        /// <summary>是否邪神赐福。</summary>
        public bool IsEvilPantheon
        {
            get { return isEvilPantheon; }
        }

        /// <summary>接受时增加的腐化值（非邪神赐福为 0）。</summary>
        public int CorruptionGain
        {
            get { return Mathf.Max(0, corruptionGain); }
        }

        /// <summary>图标。</summary>
        public Sprite Icon
        {
            get { return icon; }
        }

        /// <summary>效果列表（只读视图）。</summary>
        public BuildStatModifier[] Modifiers
        {
            get { return modifiers ?? EmptyModifiers; }
        }

        private static readonly BuildStatModifier[] EmptyModifiers = new BuildStatModifier[0];

        /// <summary>是否为有效条目（非空且至少有 ID）。</summary>
        public bool IsValid
        {
            get { return !string.IsNullOrEmpty(Id); }
        }

        private void OnValidate()
        {
            if (corruptionGain < 0)
            {
                corruptionGain = 0;
            }
        }
    }
}
