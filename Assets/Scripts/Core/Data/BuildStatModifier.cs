using System;
using UnityEngine;

namespace Rouge.Core.Data
{
    /// <summary>
    /// Build（占格道具）与赐福共用的属性种类。
    ///
    /// 纪律：枚举值会被 .asset 以 int 序列化（数组元素同理），只允许**追加**新值，
    /// 不允许插入 / 重排 / 改数值，否则既有 SO 的 kind 会整体错位。
    /// </summary>
    public enum BuildStatKind
    {
        /// <summary>生命上限：final = base * (1 + Σpercent) + Σflat，结果四舍五入取整。</summary>
        MaxHp = 0,

        /// <summary>移动速度倍率：final = 1 * (1 + Σpercent) + Σflat，夹 [0.5, 2]（蓝图 3.5）。</summary>
        MoveSpeed = 1,

        /// <summary>攻击伤害倍率：final = 1 * (1 + Σpercent) + Σflat，夹 [0.1, 5]（蓝图 3.5）。</summary>
        AttackDamage = 2,

        /// <summary>防御（减伤点数）：final = base * (1 + Σpercent) + Σflat，结果四舍五入取整。</summary>
        Defense = 3,

        /// <summary>技能冷却倍率：final = 1 * (1 + Σpercent) + Σflat（&lt; 1 表示缩短冷却）。</summary>
        SkillCooldown = 4,

        /// <summary>理智上限：flat 为点数、percent 为倍率；2.3 无理智系统写入方，只做观测。</summary>
        MaxSanity = 5,
    }

    /// <summary>
    /// 单条属性加成（纯数据值类型，可被 ItemDefinitionSO.buildModifiers 等数组序列化）。
    ///
    /// 聚合口径（蓝图 3.5，全工程唯一口径）：
    ///     final = base * (1 + Σpercent) + Σflat
    /// 即「百分比先求和，乘以基数；平坦值最后相加」。同一 kind 的多条会叠加。
    /// 效果数值一律写在 .asset 上，代码里不出现具体效果数值（蓝图 R12）。
    /// </summary>
    [Serializable]
    public struct BuildStatModifier
    {
        [Tooltip("属性种类；决定该条加成落到哪个基数与哪条下发链路。")]
        public BuildStatKind kind;

        [Tooltip("平坦值：在百分比乘算之后线性相加。MaxHp/Defense/MaxSanity 直接是点数，MoveSpeed/AttackDamage/SkillCooldown 是倍率增量。")]
        public float flat;

        [Tooltip("百分比：0.1 = +10%。同 kind 的多条先求和，再乘基数。")]
        public float percent;

        public BuildStatModifier(BuildStatKind kind, float flat, float percent)
        {
            this.kind = kind;
            this.flat = flat;
            this.percent = percent;
        }

        /// <summary>是否为无效果条目（flat 与 percent 均为 0）——聚合时跳过，避免污染求和。</summary>
        public bool IsZero
        {
            get { return flat == 0f && percent == 0f; }
        }

        public override string ToString()
        {
            return kind + "(flat=" + flat + ", percent=" + percent + ")";
        }
    }
}
