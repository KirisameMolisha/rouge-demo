using System;
using UnityEngine;

namespace Rouge.Battle.Combat
{
    /// <summary>
    /// 伤害类型。Physical 走防御减免；Corruption 预留给腐化/理智系统；
    /// Direct 表示无视防御的固定伤害（陷阱、真伤、脚本事件）。
    /// </summary>
    public enum DamageType
    {
        Physical = 0,
        Corruption = 1,
        Direct = 2
    }

    /// <summary>
    /// 一次伤害的完整描述。攻击方只构造本结构，受击方只认 IDamageable，
    /// 这样 360° 判定、敌人 AI、陷阱和脚本伤害可以共用同一条链路。
    /// </summary>
    [Serializable]
    public readonly struct DamageInfo
    {
        /// <summary>伤害数值（正整数；≤0 视为无效）。</summary>
        public readonly int Amount;

        /// <summary>伤害来源（可为空；用于击杀归属、仇恨、统计）。</summary>
        public readonly GameObject Source;

        /// <summary>命中点（世界坐标；用于飘字、火花、音效定位）。</summary>
        public readonly Vector2 HitPoint;

        /// <summary>击退方向（已归一化；零向量表示不击退）。</summary>
        public readonly Vector2 KnockbackDirection;

        /// <summary>击退力度（单位由具体位移实现决定；0 表示不位移）。</summary>
        public readonly float KnockbackForce;

        /// <summary>伤害类型。</summary>
        public readonly DamageType Type;

        /// <summary>是否无视防御（Direct 类型通常也为 true）。</summary>
        public readonly bool IgnoreDefense;

        public DamageInfo(
            int amount,
            GameObject source = null,
            Vector2 hitPoint = default(Vector2),
            Vector2 knockbackDirection = default(Vector2),
            float knockbackForce = 0f,
            DamageType type = DamageType.Physical,
            bool ignoreDefense = false)
        {
            Amount = amount;
            Source = source;
            HitPoint = hitPoint;
            KnockbackDirection = knockbackDirection.sqrMagnitude > 0.000001f
                ? knockbackDirection.normalized
                : Vector2.zero;
            KnockbackForce = Mathf.Max(0f, knockbackForce);
            Type = type;
            IgnoreDefense = ignoreDefense || type == DamageType.Direct;
        }

        /// <summary>返回替换命中点后的副本（不修改原结构）。</summary>
        public DamageInfo WithHitPoint(Vector2 hitPoint)
        {
            return new DamageInfo(Amount, Source, hitPoint, KnockbackDirection, KnockbackForce, Type, IgnoreDefense);
        }

        /// <summary>返回替换击退参数后的副本。</summary>
        public DamageInfo WithKnockback(Vector2 direction, float force)
        {
            return new DamageInfo(Amount, Source, HitPoint, direction, force, Type, IgnoreDefense);
        }

        public override string ToString()
        {
            return string.Format("Damage({0}, {1}, kb={2}@{3:0.##})", Amount, Type, KnockbackDirection, KnockbackForce);
        }
    }
}
