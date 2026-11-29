using System.Collections.Generic;
using Rouge.Core.Data;
using UnityEngine;

namespace Rouge.Battle.Loot
{
    /// <summary>
    /// ▸ 模块：LootContainerConfigSO（搜刮容器配置资产）
    ///   是什么：把"容器分级 + 读条 + 声响 + 可破坏 + 掉落池 + 隐藏容器理智阈值 + 提示文案"集中到一个资产里，
    ///           一个容器 Prefab 挂一个 <see cref="LootContainer"/>，换配置就等于换一种容器。
    ///   谁创建：T5 在编辑器里"资产 → 创建 → Rouge/搜刮/容器配置"生成，Demo 至少两份：普通 / 隐藏。
    ///   默认值来源：用户拍板的数值（普通 1.5s/5m、隐藏 2.0s/6m、上锁 2.5s/8m、守卫锁 2.5s/9m、损毁率 0.4）。
    ///   注意：本类只引用 <see cref="ItemDefinitionSO"/> 的类型，不读其成员（T1 并行创建中）。
    /// </summary>
    [CreateAssetMenu(fileName = "LootContainerConfig", menuName = "Rouge/搜刮/容器配置", order = 10)]
    public sealed class LootContainerConfigSO : ScriptableObject
    {
        [Header("容器分级")]
        [SerializeField]
        [Tooltip("普通 / 隐藏 / 上锁 / 守卫锁定。Demo 重点打磨普通与隐藏；上锁与守卫锁为代码预留。")]
        private ContainerType containerType = ContainerType.Normal;

        [Header("读条")]
        [SerializeField]
        [Tooltip("勾选后使用该容器分级的默认读条时长（普通 1.5s / 隐藏 2.0s / 上锁 2.5s / 守卫锁 2.5s）。")]
        private bool useTypeDefaultDuration = true;

        [SerializeField, Min(0f)]
        [Tooltip("自定义读条时长（秒）。仅当关闭\"使用类型默认读条\"时生效。")]
        private float channelDuration = ContainerTypeDefaults.NormalChannelDuration;

        [Header("声响波纹（开箱警戒圈）")]
        [SerializeField]
        [Tooltip("勾选后使用该容器分级的默认声响半径（普通 5m / 隐藏 6m / 上锁 8m / 守卫锁 9m）。")]
        private bool useTypeDefaultRipple = true;

        [SerializeField, Min(0f)]
        [Tooltip("自定义声响半径（米）。仅当关闭\"使用类型默认半径\"时生效。")]
        private float rippleRadius = ContainerTypeDefaults.NormalRippleRadius;

        [SerializeField]
        [Tooltip("读条期间是否持续扩散波纹（GDD：读条期间持续发出声响，可视警戒圈吸引敌人）。")]
        private bool rippleWhileChanneling = true;

        [SerializeField, Min(0.05f)]
        [Tooltip("读条期间波纹的重复间隔（秒）。越小越连续，敌人会被反复刷新警戒目标。")]
        private float rippleInterval = 0.55f;

        [SerializeField, Min(0f)]
        [Tooltip("开盖 / 被破坏时额外一圈波纹的半径倍率（1 = 与常规半径相同）。")]
        private float burstRippleRadiusMultiplier = 1.15f;

        [Header("破坏与损毁（仅普通 / 已显形隐藏容器）")]
        [SerializeField]
        [Tooltip("是否可被敌我攻击破坏。上锁与守卫锁容器会被强制视为不可破坏。")]
        private bool breakable = true;

        [SerializeField, Min(1)]
        [Tooltip("可破坏血量：累计伤害达到该值即碎裂。")]
        private int breakHp = 30;

        [SerializeField, Range(0f, 1f)]
        [Tooltip("破坏后每件物品的损毁概率（默认 0.4 = 四成物品直接损毁、不可拾取）。")]
        private float breakLootLossChance = 0.4f;

        [Header("随机掉落池")]
        [SerializeField, Min(0)]
        [Tooltip("最少滚动次数。")]
        private int minRolls = 2;

        [SerializeField, Min(0)]
        [Tooltip("最多滚动次数（含）。")]
        private int maxRolls = 4;

        [SerializeField]
        [Tooltip("同一物品多次滚中时合并到一叠的上限；0 表示不限。")]
        private int maxStackPerItem = 5;

        [SerializeField]
        [Tooltip("权重掉落池：weight 越大越容易滚中，min/maxCount 为一次掉落数量区间。")]
        private LootDropEntry[] dropTable = new LootDropEntry[0];

        [Header("隐藏容器 / 理智显隐")]
        [SerializeField, Range(0f, 100f)]
        [Tooltip("理智值低于该阈值时隐藏容器显形（默认 60/100）。")]
        private float sanityRevealThreshold = 60f;

        [SerializeField]
        [Tooltip("是否要求理智达标才可交互。关闭后隐藏容器常驻显形（调试用）。")]
        private bool requireSanityForInteraction = true;

        [Header("交互提示")]
        [SerializeField]
        [Tooltip("提示动词，留空则按容器分级取默认（搜刮 / 搜索 / 撬锁 / 开启）。")]
        private string interactVerb = string.Empty;

        [SerializeField]
        [Tooltip("交互按键标签（项目统一 F）。")]
        private string interactKeyLabel = "F";

        [SerializeField, Min(0.1f)]
        [Tooltip("交互判定距离（米），T3 玩家侧取最近可交互物时使用。")]
        private float interactRange = 1.8f;

        /// <summary>容器分级。</summary>
        public ContainerType Type
        {
            get { return containerType; }
        }

        /// <summary>实际读条时长（秒）。</summary>
        public float ChannelDuration
        {
            get
            {
                return useTypeDefaultDuration
                    ? ContainerTypeDefaults.GetChannelDuration(containerType)
                    : Mathf.Max(0f, channelDuration);
            }
        }

        /// <summary>实际声响半径（米）。</summary>
        public float RippleRadius
        {
            get
            {
                return useTypeDefaultRipple
                    ? ContainerTypeDefaults.GetRippleRadius(containerType)
                    : Mathf.Max(0f, rippleRadius);
            }
        }

        /// <summary>读条期间是否持续扩散波纹。</summary>
        public bool RippleWhileChanneling
        {
            get { return rippleWhileChanneling; }
        }

        /// <summary>读条期间波纹重复间隔（秒）。</summary>
        public float RippleInterval
        {
            get { return Mathf.Max(0.05f, rippleInterval); }
        }

        /// <summary>开盖 / 碎裂时那圈波纹的半径倍率。</summary>
        public float BurstRippleRadiusMultiplier
        {
            get { return Mathf.Max(0f, burstRippleRadiusMultiplier); }
        }

        /// <summary>是否可被攻击破坏（上锁 / 守卫锁强制 false）。</summary>
        public bool Breakable
        {
            get { return breakable && ContainerTypeDefaults.IsBreakableByType(containerType); }
        }

        /// <summary>破坏所需累计伤害。</summary>
        public int BreakHp
        {
            get { return Mathf.Max(1, breakHp); }
        }

        /// <summary>破坏后每件物品的损毁概率。</summary>
        public float BreakLootLossChance
        {
            get { return Mathf.Clamp01(breakLootLossChance); }
        }

        /// <summary>同一物品合并上限（0 = 不限）。</summary>
        public int MaxStackPerItem
        {
            get { return Mathf.Max(0, maxStackPerItem); }
        }

        /// <summary>隐藏容器显形阈值。</summary>
        public float SanityRevealThreshold
        {
            get { return Mathf.Clamp(sanityRevealThreshold, 0f, 100f); }
        }

        /// <summary>是否要求理智达标才可交互。</summary>
        public bool RequireSanityForInteraction
        {
            get { return requireSanityForInteraction; }
        }

        /// <summary>交互提示动词。</summary>
        public string InteractVerb
        {
            get
            {
                return string.IsNullOrEmpty(interactVerb)
                    ? ContainerTypeDefaults.GetInteractVerb(containerType)
                    : interactVerb;
            }
        }

        /// <summary>交互按键标签。</summary>
        public string InteractKeyLabel
        {
            get { return string.IsNullOrEmpty(interactKeyLabel) ? "F" : interactKeyLabel; }
        }

        /// <summary>"按 F 搜刮"完整提示。</summary>
        public string InteractPrompt
        {
            get { return "按 " + InteractKeyLabel + " " + InteractVerb; }
        }

        /// <summary>已经开过的容器再交互时的提示。</summary>
        public string OpenedPrompt
        {
            get { return "按 " + InteractKeyLabel + " 查看"; }
        }

        /// <summary>交互判定距离（米）。</summary>
        public float InteractRange
        {
            get { return Mathf.Max(0.1f, interactRange); }
        }

        /// <summary>理智值是否足以让该容器显形（非隐藏容器恒为 true）。</summary>
        public bool ShouldRevealAtSanity(float sanityValue)
        {
            if (containerType != ContainerType.Hidden || !requireSanityForInteraction)
            {
                return true;
            }

            return sanityValue < SanityRevealThreshold;
        }

        /// <summary>按滚动次数与权重池生成战利品；返回新增的堆数。</summary>
        public int RollLoot(List<LootStack> into)
        {
            if (into == null)
            {
                return 0;
            }

            int before = into.Count;
            int hi = Mathf.Max(minRolls, maxRolls);
            int lo = Mathf.Max(0, Mathf.Min(minRolls, maxRolls));
            int rolls = UnityEngine.Random.Range(lo, hi + 1);
            LootDropTableUtility.Roll(dropTable, rolls, into, MaxStackPerItem);
            return into.Count - before;
        }

        /// <summary>把读条 / 半径字段重置为该分级的默认值（编辑器里换类型时用）。</summary>
        public void ApplyTypeDefaults()
        {
            useTypeDefaultDuration = true;
            useTypeDefaultRipple = true;
            channelDuration = ContainerTypeDefaults.GetChannelDuration(containerType);
            rippleRadius = ContainerTypeDefaults.GetRippleRadius(containerType);
            breakable = ContainerTypeDefaults.IsBreakableByType(containerType);
        }

        private void Reset()
        {
            ApplyTypeDefaults();
        }

        private void OnValidate()
        {
            channelDuration = Mathf.Max(0f, channelDuration);
            rippleRadius = Mathf.Max(0f, rippleRadius);
            rippleInterval = Mathf.Max(0.05f, rippleInterval);
            burstRippleRadiusMultiplier = Mathf.Max(0f, burstRippleRadiusMultiplier);
            breakHp = Mathf.Max(1, breakHp);
            minRolls = Mathf.Max(0, minRolls);
            maxRolls = Mathf.Max(minRolls, maxRolls);
            maxStackPerItem = Mathf.Max(0, maxStackPerItem);
            sanityRevealThreshold = Mathf.Clamp(sanityRevealThreshold, 0f, 100f);
            interactRange = Mathf.Max(0.1f, interactRange);

            if (dropTable == null)
            {
                dropTable = new LootDropEntry[0];
            }

            if (containerType == ContainerType.Locked || containerType == ContainerType.GuardedLocked)
            {
                breakable = false;
            }
        }
    }
}
