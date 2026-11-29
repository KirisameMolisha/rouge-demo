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

        // ── 听觉侦查（声响波纹 → EnemyBrain.NotifySoundAlert）──────────
        /// <summary>听到声响后最长侦查时间（秒），超时放弃并回到待机。</summary>
        public float investigateDuration = 5f;
        /// <summary>判定“已到达声源”的距离（米）。</summary>
        public float investigateArriveRadius = 0.45f;
        /// <summary>到达声源后原地张望的时长（秒）。</summary>
        public float investigateLookDuration = 1.2f;
        /// <summary>侦查移动时的速度倍率（相对 moveSpeed）。</summary>
        public float investigateSpeedMultiplier = 1.15f;
    }
}
