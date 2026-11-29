using System;

namespace Rouge.Battle.EnemySystem
{
    /// <summary>
    /// 敌人纯数据块：由 EnemyBrain 读取，不直接驱动任何组件。
    /// 三类敌人（Skeleton 普通 / Necro 污染 / Bringer 高血硬敌）通过预制体上的序列化值区分，
    /// 本类只提供字段与安全默认值，不含任何“敌人个体”判断。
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

        // ── 脱战与返回出生点（Phase 2.2 Task B）──────────────────────
        /// <summary>
        /// 允许离开出生点（_home）追击的最远距离（米）。
        /// 进入 Chase 后一旦与出生点距离超过该值即脱战，切 ReturnHome 返回出生点（不重置血量）。
        /// </summary>
        public float leashDistance = 14f;

        /// <summary>寻路刷新间隔（秒）：Chase / Investigate / ReturnHome 按该周期重算 A* 路径。</summary>
        public float pathRefreshInterval = 0.25f;

        /// <summary>航点到达判定半径（米）：与当前航点距离小于等于该值即视为到达并推进下一航点。</summary>
        public float waypointArriveRadius = 0.25f;

        /// <summary>追击目标离开视野（超过 detectRange）后坚持追到最后位置的时长（秒），超时脱战返回出生点。</summary>
        public float chaseLoseSightDelay = 2.5f;

        /// <summary>返回出生点时的移动速度倍率（相对 moveSpeed）。</summary>
        public float returnHomeSpeedMultiplier = 1f;

        /// <summary>
        /// 返回出生点的超时（秒）：出生点被动态门封死或不可达时，超时后就地停下回待机，避免永久推墙。
        /// 不改变 _home 本身；下一次脱战仍会重新尝试回家。
        /// </summary>
        public float returnHomeTimeout = 20f;

        // ── 击杀联动 ───────────────────────────────────────────────
        /// <summary>
        /// 击杀该敌人时为玩家增加的腐化值（0~100 轴）。
        /// 约定：普通 Skeleton = 0、污染怪 Necro = 4、高血硬敌 Bringer = 8；
        /// 由预制体在 Inspector 中配置，代码不按预制体名字硬编码。
        /// </summary>
        public int killCorruptionDelta = 0;
    }
}
