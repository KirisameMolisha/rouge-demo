using UnityEngine;

namespace Rouge.Battle.Combat
{
    /// <summary>
    /// 伤害公式的唯一入口。集中在这里，方便后续加入易伤、护盾、抗性、暴击等修正，
    /// 也保证所有实体对“防御最低保 1 点”的理解一致。
    /// </summary>
    public static class DamageResolver
    {
        /// <summary>
        /// 承伤公式：先把伤害乘上受击方承伤倍率，再减防御，最低保 1 点。
        /// 与旧 Entity.TakeDamage 的规则一致（默认倍率 1 时结果完全相同）。
        /// </summary>
        public static int ResolveAmount(in DamageInfo damage, int defense, float damageTakenMultiplier = 1f)
        {
            if (damage.Amount <= 0)
            {
                return 0;
            }

            float multiplier = Mathf.Max(0f, damageTakenMultiplier);
            int scaled = Mathf.Max(1, Mathf.RoundToInt(damage.Amount * multiplier));

            if (damage.IgnoreDefense || damage.Type == DamageType.Direct)
            {
                return scaled;
            }

            return Mathf.Max(1, scaled - Mathf.Max(0, defense));
        }

        /// <summary>
        /// 把 DamageInfo 的击退方向/力度换算成实际冲量。
        /// B10 的“击退位移”尚未接入移动控制器；这里先提供纯函数，避免把位移逻辑写死在受击方。
        /// </summary>
        public static Vector2 ResolveKnockback(in DamageInfo damage, float knockbackResistance = 0f)
        {
            if (damage.KnockbackDirection.sqrMagnitude <= 0.000001f)
            {
                return Vector2.zero;
            }

            float resistance = Mathf.Clamp01(knockbackResistance);
            float force = Mathf.Max(0f, damage.KnockbackForce) * (1f - resistance);
            return damage.KnockbackDirection * force;
        }
    }
}
