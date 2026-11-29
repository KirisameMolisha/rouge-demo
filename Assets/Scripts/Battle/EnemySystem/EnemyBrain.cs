using UnityEngine;
using UnityHFSM;
using Rouge.Battle.Combat;

namespace Rouge.Battle.EnemySystem
{
    public enum EnemyState
    {
        Idle,
        Patrol,
        Investigate,
        Chase,
        Attack,
        Hurt,
        Dead
    }

    /// <summary>
    /// 敌人 AI：只做感知/状态决策与攻击判定，移动交给 EnemyMotor，表现交给 EnemyView，
    /// 生命/死亡交给 Health/EnemyDeath。状态由 UnityHFSM 驱动。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EnemyBrain : MonoBehaviour
    {
        [Header("数据")]
        [SerializeField] private EnemyStats stats = new EnemyStats();

        [Header("引用（留空自动获取）")]
        [SerializeField] private EnemyMotor motor;
        [SerializeField] private EnemyView view;
        [SerializeField] private Health health;
        [SerializeField] private HitResolver hitResolver;

        private StateMachine<EnemyState> _fsm;
        private Transform _player;
        private EnemySpawner _spawner;
        private Vector2 _home;
        private Vector2 _patrolTarget;
        private float _stateUntil;
        private float _nextPlayerSearch;
        private float _nextAttackTime;
        private float _attackStart;
        private bool _attackHit;

        // 听觉侦查：纪录最近一次声响来源，供 Investigate 状态使用。
        private Vector2 _soundPoint;
        private float _investigateLookUntil;
        private bool _hasSoundAlert;

        public EnemyState CurrentState { get { return _fsm != null ? _fsm.ActiveStateName : EnemyState.Idle; } }
        public EnemyStats Stats { get { return stats; } }
        public EnemySpawner Spawner { get { return _spawner; } }

        /// <summary>当前是否记有未处理的声响线索（调试/测试用）。</summary>
        public bool HasSoundAlert { get { return _hasSoundAlert; } }

        private void Awake()
        {
            if (motor == null) motor = GetComponent<EnemyMotor>();
            if (view == null) view = GetComponent<EnemyView>();
            if (health == null) health = GetComponent<Health>();
            if (hitResolver == null) hitResolver = GetComponent<HitResolver>();

            if (hitResolver != null)
            {
                hitResolver.SetTargetLayers(LayerMask.GetMask("Player"));
            }

            _home = transform.position;
            BuildStateMachine();
        }

        private void OnEnable()
        {
            if (health != null)
            {
                health.Damaged += OnDamaged;
                health.Died += OnDied;
            }

            if (_fsm != null)
            {
                _fsm.RequestStateChange(EnemyState.Idle, true);
            }
        }

        private void OnDisable()
        {
            if (health != null)
            {
                health.Damaged -= OnDamaged;
                health.Died -= OnDied;
            }

            if (hitResolver != null)
            {
                hitResolver.EndSwing();
            }
        }

        private void Start()
        {
            _home = transform.position;
            FindPlayer();
        }

        private void Update()
        {
            if (health != null && health.IsDead)
            {
                if (_fsm != null && _fsm.ActiveStateName != EnemyState.Dead)
                {
                    _fsm.RequestStateChange(EnemyState.Dead, true);
                }

                return;
            }

            UpdatePlayerReference();
            _fsm.OnLogic();
        }

        public void Initialize(EnemySpawner spawner)
        {
            _spawner = spawner;
        }

        public void ResetForSpawn()
        {
            _home = transform.position;
            _stateUntil = 0f;
            _nextAttackTime = 0f;
            _attackHit = false;
            _hasSoundAlert = false;
            _investigateLookUntil = 0f;
            _soundPoint = _home;
            _player = null;
            FindPlayer();

            if (view != null)
            {
                view.ResetView();
            }

            if (motor != null)
            {
                motor.ResetForSpawn();
            }

            if (_fsm != null)
            {
                _fsm.RequestStateChange(EnemyState.Idle, true);
            }
        }

        public void ConfigureStats(EnemyStats newStats)
        {
            if (newStats != null)
            {
                stats = newStats;
            }
        }

        /// <summary>
        /// 听觉警戒接口：由 <c>SoundRipple</c> 在扩散时调用。
        /// 规则：已死亡 / 超出半径 → 忽略；已进入战斗（Chase/Attack/Hurt）→ 保持当前目标；
        /// 其余（Idle/Patrol/Investigate）→ 记录声源并切到 Investigate，向声源移动侦查，
        /// 到达后原地张望 <c>investigateLookDuration</c> 秒，再回到 Patrol。
        /// </summary>
        /// <param name="origin">声源世界坐标。</param>
        /// <param name="radius">声响半径（米），仅用于距离校验。</param>
        public void NotifySoundAlert(Vector2 origin, float radius)
        {
            if (health != null && health.IsDead)
            {
                return;
            }

            if (radius <= 0.01f)
            {
                return;
            }

            if (Vector2.Distance(transform.position, origin) > radius + 0.05f)
            {
                return;
            }

            if (IsEngagedInCombat())
            {
                return;
            }

            _soundPoint = origin;
            _hasSoundAlert = true;
            _stateUntil = Time.time + Mathf.Max(0.5f, stats.investigateDuration);
            _investigateLookUntil = 0f;

            if (_fsm != null)
            {
                _fsm.RequestStateChange(EnemyState.Investigate, true);
            }
        }

        private void BuildStateMachine()
        {
            _fsm = new StateMachine<EnemyState>();
            _fsm.AddState(EnemyState.Idle, new State<EnemyState>(
                onEnter: state => EnterIdle(),
                onLogic: state => TickIdle()));
            _fsm.AddState(EnemyState.Patrol, new State<EnemyState>(
                onEnter: state => EnterPatrol(),
                onLogic: state => TickPatrol()));
            _fsm.AddState(EnemyState.Investigate, new State<EnemyState>(
                onEnter: state => EnterInvestigate(),
                onLogic: state => TickInvestigate(),
                onExit: state => ExitInvestigate()));
            _fsm.AddState(EnemyState.Chase, new State<EnemyState>(
                onEnter: state => EnterChase(),
                onLogic: state => TickChase()));
            _fsm.AddState(EnemyState.Attack, new State<EnemyState>(
                onEnter: state => EnterAttack(),
                onLogic: state => TickAttack(),
                onExit: state => ExitAttack()));
            _fsm.AddState(EnemyState.Hurt, new State<EnemyState>(
                onEnter: state => EnterHurt(),
                onLogic: state => TickHurt()));
            _fsm.AddState(EnemyState.Dead, new State<EnemyState>(
                onEnter: state => EnterDead()));

            _fsm.SetStartState(EnemyState.Idle);
            _fsm.Init();
        }

        private void EnterIdle()
        {
            if (motor != null) motor.Stop();
            if (view != null) view.SetMoving(false);
            _stateUntil = Time.time + Mathf.Max(0.1f, stats.idleDuration);
        }

        private void TickIdle()
        {
            if (TryStartChaseIfPlayerNear())
            {
                return;
            }

            if (Time.time >= _stateUntil)
            {
                _fsm.RequestStateChange(EnemyState.Patrol, true);
            }
        }

        private void EnterPatrol()
        {
            _patrolTarget = PickPatrolPoint();
            _stateUntil = Time.time + Mathf.Max(0.2f, stats.patrolDuration);
            if (view != null) view.SetMoving(true);
        }

        private void EnterChase()
        {
            if (view != null) view.SetMoving(true);
        }

        private void TickPatrol()
        {
            if (TryStartChaseIfPlayerNear())
            {
                return;
            }

            Vector2 position = transform.position;
            if (Time.time >= _stateUntil || Vector2.Distance(position, _patrolTarget) <= 0.15f)
            {
                _fsm.RequestStateChange(EnemyState.Idle, true);
                return;
            }

            if (motor != null)
            {
                motor.MoveTowards(_patrolTarget, stats.moveSpeed);
            }

            if (view != null)
            {
                view.FaceDirection(_patrolTarget - position);
            }
        }

        private void EnterInvestigate()
        {
            if (_stateUntil <= Time.time)
            {
                // 例：追击途中丢失目标 / 受击结束后回落到侦查，此时旧的侦查时限已过期，重新计时。
                _stateUntil = Time.time + Mathf.Max(0.5f, stats.investigateDuration);
            }

            _investigateLookUntil = 0f;
            if (view != null) view.SetMoving(true);
        }

        private void TickInvestigate()
        {
            if (TryStartChaseIfPlayerNear())
            {
                return;
            }

            Vector2 position = transform.position;
            Vector2 toSound = _soundPoint - position;
            float distance = toSound.magnitude;
            float arriveRadius = Mathf.Max(0.05f, stats.investigateArriveRadius);

            if (distance > arriveRadius)
            {
                if (Time.time >= _stateUntil)
                {
                    _hasSoundAlert = false;
                    _fsm.RequestStateChange(EnemyState.Idle, true);
                    return;
                }

                if (motor != null)
                {
                    motor.MoveTowards(_soundPoint, stats.moveSpeed * Mathf.Max(0.1f, stats.investigateSpeedMultiplier));
                }

                if (view != null)
                {
                    view.SetMoving(true);
                    view.FaceDirection(toSound);
                }

                return;
            }

            // 已到声源：停下张望，给玩家“躲开视线”的窗口。
            if (motor != null) motor.Stop();
            if (view != null) view.SetMoving(false);

            if (_investigateLookUntil <= 0f)
            {
                _investigateLookUntil = Time.time + Mathf.Max(0.1f, stats.investigateLookDuration);
            }

            if (Time.time >= _investigateLookUntil)
            {
                _hasSoundAlert = false;
                _fsm.RequestStateChange(EnemyState.Patrol, true);
            }
        }

        private void ExitInvestigate()
        {
            _investigateLookUntil = 0f;
        }

        private bool IsEngagedInCombat()
        {
            EnemyState state = CurrentState;
            return state == EnemyState.Chase
                || state == EnemyState.Attack
                || state == EnemyState.Hurt
                || state == EnemyState.Dead;
        }

        private void TickChase()
        {
            UpdatePlayerReference();
            if (_player == null)
            {
                _fsm.RequestStateChange(EnemyState.Idle, true);
                return;
            }

            Vector2 position = transform.position;
            Vector2 toPlayer = (Vector2)_player.position - position;
            float distance = toPlayer.magnitude;

            if (distance > stats.detectRange * 1.6f)
            {
                _fsm.RequestStateChange(_hasSoundAlert ? EnemyState.Investigate : EnemyState.Idle, true);
                return;
            }

            if (distance <= stats.attackRange && Time.time >= _nextAttackTime)
            {
                _fsm.RequestStateChange(EnemyState.Attack, true);
                return;
            }

            if (motor != null)
            {
                motor.MoveTowards(_player.position, stats.moveSpeed);
            }

            if (view != null)
            {
                view.FaceDirection(toPlayer);
            }
        }

        private void EnterAttack()
        {
            if (motor != null) motor.Stop();
            if (view != null)
            {
                view.SetMoving(false);
                view.PlayAttack();
            }

            _attackStart = Time.time;
            _attackHit = false;
            _nextAttackTime = Time.time + Mathf.Max(0.2f, stats.attackCooldown);

            if (hitResolver != null)
            {
                hitResolver.BeginSwing();
            }

            if (view != null && _player != null)
            {
                view.FaceDirection((Vector2)_player.position - (Vector2)transform.position);
            }
        }

        private void TickAttack()
        {
            Vector2 direction = _player != null
                ? (Vector2)_player.position - (Vector2)transform.position
                : Vector2.right;
            if (direction.sqrMagnitude <= 0.0001f)
            {
                direction = Vector2.right;
            }

            direction.Normalize();
            float elapsed = Time.time - _attackStart;

            if (!_attackHit && elapsed >= stats.attackWindup)
            {
                if (hitResolver != null)
                {
                    HitShape shape = HitShape.Sector(stats.attackRange, 110f, 0.15f);
                    DamageInfo damage = new DamageInfo(
                        stats.damage,
                        gameObject,
                        transform.position,
                        direction,
                        2f,
                        DamageType.Physical);
                    hitResolver.Resolve(shape, damage, direction);
                }

                _attackHit = true;
            }

            if (elapsed >= stats.attackWindup + stats.attackRecovery)
            {
                _fsm.RequestStateChange(
                    _player != null && Vector2.Distance(transform.position, _player.position) <= stats.detectRange
                        ? EnemyState.Chase
                        : EnemyState.Idle,
                    true);
            }
        }

        private void ExitAttack()
        {
            if (hitResolver != null)
            {
                hitResolver.EndSwing();
            }
        }

        private void EnterHurt()
        {
            if (motor != null) motor.Stop();
            if (view != null) view.SetMoving(false);
            _stateUntil = Time.time + Mathf.Max(0.05f, stats.hurtDuration);
        }

        private void TickHurt()
        {
            if (Time.time < _stateUntil)
            {
                return;
            }

            EnemyState next = EnemyState.Idle;
            if (_player != null && Vector2.Distance(transform.position, _player.position) <= stats.detectRange)
            {
                next = EnemyState.Chase;
            }
            else if (_hasSoundAlert)
            {
                next = EnemyState.Investigate;
            }

            _fsm.RequestStateChange(next, true);
        }

        private void EnterDead()
        {
            if (motor != null) motor.Stop();
            if (view != null)
            {
                view.SetMoving(false);
                view.PlayDeath();
            }
            if (hitResolver != null) hitResolver.EndSwing();
        }

        private void OnDamaged(DamageInfo damage, int appliedDamage)
        {
            if (health != null && health.IsDead)
            {
                return;
            }

            if (view != null)
            {
                view.PlayHurt();
            }

            _fsm.RequestStateChange(EnemyState.Hurt, true);
        }

        private void OnDied(DeathCause cause)
        {
            _fsm.RequestStateChange(EnemyState.Dead, true);
        }

        private bool TryStartChaseIfPlayerNear()
        {
            UpdatePlayerReference();
            if (_player == null)
            {
                return false;
            }

            if (Vector2.Distance(transform.position, _player.position) <= stats.detectRange)
            {
                _fsm.RequestStateChange(EnemyState.Chase, true);
                return true;
            }

            return false;
        }

        private void UpdatePlayerReference()
        {
            if (_player != null && _player.gameObject.activeInHierarchy)
            {
                return;
            }

            if (Time.time < _nextPlayerSearch)
            {
                return;
            }

            _nextPlayerSearch = Time.time + 0.5f;
            FindPlayer();
        }

        private void FindPlayer()
        {
            GameObject playerObject = GameObject.FindGameObjectWithTag("Player");
            _player = playerObject != null ? playerObject.transform : null;
        }

        private Vector2 PickPatrolPoint()
        {
            Vector2 offset = Random.insideUnitCircle * Mathf.Max(0.5f, stats.patrolRadius);
            return _home + offset;
        }
    }
}
