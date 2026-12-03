using UnityEngine;
using Rouge.Battle.EnemySystem;

namespace Rouge.Core.Data
{
    /// <summary>
    /// 敌人定义（M6 配置表 C2 方案）。
    /// 把原先硬编码在敌人预制体上的 <see cref="EnemyStats"/> 收敛为可导表的资产：
    /// 一张 Excel「敌人」表 → 一个 EnemyDefinitionSO 资产 → 预制体上的 EnemyBrain 引用。
    /// 运行时 EnemyBrain 在 Awake 时若检测到定义资产，会把定义值整体同步到 stats，
    /// 因此预制体上的 stats 仅作为无定义资产时的兜底默认值。
    /// </summary>
    [CreateAssetMenu(fileName = "Enemy_New", menuName = "Rouge/配置/敌人定义", order = 40)]
    public sealed class EnemyDefinitionSO : ScriptableObject
    {
        [Header("标识")]
        [SerializeField] private string enemyId = string.Empty;

        [Header("基础战斗")]
        [SerializeField] private int maxHp = 60;
        [SerializeField] private int damage = 8;
        [SerializeField] private float moveSpeed = 2.2f;
        [SerializeField] private float detectRange = 6f;
        [SerializeField] private float attackRange = 1.15f;
        [SerializeField] private float attackCooldown = 1.1f;
        [SerializeField] private float attackWindup = 0.25f;
        [SerializeField] private float attackRecovery = 0.35f;
        [SerializeField] private float hurtDuration = 0.25f;

        [Header("巡逻")]
        [SerializeField] private float patrolRadius = 3f;
        [SerializeField] private float idleDuration = 1.4f;
        [SerializeField] private float patrolDuration = 2f;

        [Header("调查")]
        [SerializeField] private float investigateDuration = 5f;
        [SerializeField] private float investigateArriveRadius = 0.45f;
        [SerializeField] private float investigateLookDuration = 1.2f;
        [SerializeField] private float investigateSpeedMultiplier = 1.15f;

        [Header("追击 / 脱战")]
        [SerializeField] private float leashDistance = 14f;
        [SerializeField] private float pathRefreshInterval = 0.25f;
        [SerializeField] private float waypointArriveRadius = 0.25f;
        [SerializeField] private float chaseLoseSightDelay = 2.5f;
        [SerializeField] private float returnHomeSpeedMultiplier = 1f;
        [SerializeField] private float returnHomeTimeout = 20f;

        [Header("结算")]
        [Tooltip("击杀该敌人增加的腐化值。")]
        [SerializeField] private int killCorruptionDelta;

        public string EnemyId { get { return enemyId; } }
        public int MaxHp { get { return maxHp; } }
        public int Damage { get { return damage; } }
        public float MoveSpeed { get { return moveSpeed; } }
        public float DetectRange { get { return detectRange; } }
        public float AttackRange { get { return attackRange; } }
        public float AttackCooldown { get { return attackCooldown; } }
        public float AttackWindup { get { return attackWindup; } }
        public float AttackRecovery { get { return attackRecovery; } }
        public float HurtDuration { get { return hurtDuration; } }
        public float PatrolRadius { get { return patrolRadius; } }
        public float IdleDuration { get { return idleDuration; } }
        public float PatrolDuration { get { return patrolDuration; } }
        public float InvestigateDuration { get { return investigateDuration; } }
        public float InvestigateArriveRadius { get { return investigateArriveRadius; } }
        public float InvestigateLookDuration { get { return investigateLookDuration; } }
        public float InvestigateSpeedMultiplier { get { return investigateSpeedMultiplier; } }
        public float LeashDistance { get { return leashDistance; } }
        public float PathRefreshInterval { get { return pathRefreshInterval; } }
        public float WaypointArriveRadius { get { return waypointArriveRadius; } }
        public float ChaseLoseSightDelay { get { return chaseLoseSightDelay; } }
        public float ReturnHomeSpeedMultiplier { get { return returnHomeSpeedMultiplier; } }
        public float ReturnHomeTimeout { get { return returnHomeTimeout; } }
        public int KillCorruptionDelta { get { return killCorruptionDelta; } }

        /// <summary>把定义值整体写入目标 <see cref="EnemyStats"/>（就地覆盖，不替换引用）。</summary>
        public void ApplyTo(EnemyStats target)
        {
            if (target == null)
            {
                return;
            }

            target.maxHp = maxHp;
            target.damage = damage;
            target.moveSpeed = moveSpeed;
            target.detectRange = detectRange;
            target.attackRange = attackRange;
            target.attackCooldown = attackCooldown;
            target.attackWindup = attackWindup;
            target.attackRecovery = attackRecovery;
            target.hurtDuration = hurtDuration;
            target.patrolRadius = patrolRadius;
            target.idleDuration = idleDuration;
            target.patrolDuration = patrolDuration;
            target.investigateDuration = investigateDuration;
            target.investigateArriveRadius = investigateArriveRadius;
            target.investigateLookDuration = investigateLookDuration;
            target.investigateSpeedMultiplier = investigateSpeedMultiplier;
            target.leashDistance = leashDistance;
            target.pathRefreshInterval = pathRefreshInterval;
            target.waypointArriveRadius = waypointArriveRadius;
            target.chaseLoseSightDelay = chaseLoseSightDelay;
            target.returnHomeSpeedMultiplier = returnHomeSpeedMultiplier;
            target.returnHomeTimeout = returnHomeTimeout;
            target.killCorruptionDelta = killCorruptionDelta;
        }

        /// <summary>按定义值创建一份全新的 <see cref="EnemyStats"/>。</summary>
        public EnemyStats CreateStats()
        {
            EnemyStats created = new EnemyStats();
            ApplyTo(created);
            return created;
        }

        private void OnValidate()
        {
            if (enemyId == null)
            {
                enemyId = string.Empty;
            }
        }
    }
}
