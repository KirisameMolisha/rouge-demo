using System;

namespace Rouge.Battle.EnemySystem
{
    /// <summary>
    /// 敌人纯数据块：由 EnemyBrain 读取，不直接驱动任何组件。
    /// </summary>
    [Serializable]
    public sealed class EnemyStats
    {
        public int maxHp = 60;
        public int damage = 8;
        public float moveSpeed = 2.2f;
        public float detectRange = 6f;
        public float attackRange = 1.15f;
        public float attackCooldown = 1.1f;
        public float attackWindup = 0.25f;
        public float attackRecovery = 0.35f;
        public float hurtDuration = 0.25f;
        public float patrolRadius = 3f;
        public float idleDuration = 1.4f;
        public float patrolDuration = 2f;
    }
}
