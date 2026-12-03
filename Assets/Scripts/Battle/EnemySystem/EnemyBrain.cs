using System;
using System.Collections.Generic;
using UnityEngine;
using UnityHFSM;
using Rouge.Battle.Combat;
using Rouge.Battle.Navigation;
using Rouge.Battle.Run;
using Rouge.Core.Data;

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

        /// <summary>
        /// 脱战返回出生点：追击丢失目标 / 拉出 leashDistance / 玩家死亡时进入。
        /// 全程保留已损失血量（严禁 ResetHealth），回到出生点后切回 Idle。
        /// </summary>
        ReturnHome,

        Dead
    }

    /// <summary>
    /// 敌人 AI：只做感知/状态决策与攻击判定，移动交给 EnemyMotor，表现交给 EnemyView，
    /// 生命/死亡交给 Health/EnemyDeath。状态由 UnityHFSM 驱动。
    ///
    /// Phase 2.2 Task B 扩展：
    /// 1) Chase / Investigate / ReturnHome 通过 <see cref="IPathfinder2D"/> 沿航点绕障移动，
    ///    找不到寻路器或寻路失败时安全退化为 motor.MoveTowards 直线移动；
    /// 2) 新增 ReturnHome 脱战返回（保留血量，绝不回血）；
    /// 3) 击杀联动腐化：OnDied 时按 stats.killCorruptionDelta 通知 IRunAxesService.AddCorruption；
    /// 4) 暴露 ForceChaseTarget / AlertToPosition 供撤离刷怪、声响等外部系统驱动。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EnemyBrain : MonoBehaviour
    {
        /// <summary>任意敌人死亡后触发（静态，参数为刚死亡的大脑实例）。订阅方需在场景卸载前自行退订。</summary>
        public static event Action<EnemyBrain> AnyEnemyDied;

        /// <summary>实例级死亡事件，参数为（大脑实例, 该敌人的击杀腐化值）。用于成就 / 任务 / 统计扩展。</summary>
        public event Action<EnemyBrain, int> DiedWithArchetype;

        [Header("数据")]
        [SerializeField] private EnemyStats stats = new EnemyStats();

        [Tooltip("配置表导出的敌人定义。非空时 Awake 阶段会把定义值同步到 stats；留空则沿用预制体上的 stats。")]
        [SerializeField] private EnemyDefinitionSO enemyDefinition;

        [Header("引用（留空自动获取）")]
        [SerializeField] private EnemyMotor motor;
        [SerializeField] private EnemyView view;
        [SerializeField] private Health health;
        [SerializeField] private HitResolver hitResolver;

        [Header("寻路（可选）")]
        [Tooltip("实现 IPathfinder2D 的组件（例如场景中的 GridPathfinder）。留空时自动查找 GridPathfinder，再退化到 GridNavMap.Active。")]
        [SerializeField] private MonoBehaviour pathfinderSource;

        [Tooltip("追击 / 侦查目标相对上次寻路目标偏移超过该距离（米）时立即重新寻路，而不等刷新间隔。")]
        [SerializeField] private float pathRepathDistance = 3f;

        private const float PlayerSearchInterval = 0.5f;
        private const float PathfinderSearchInterval = 1f;

        // 共享兜底寻路核心：场景里没有 GridPathfinder 组件但存在 GridNavMap.Active 时使用。
        // 单线程顺序调用，复用其 A* 缓冲区，避免每个敌人都分配一份网格数组。
        private static GridPathfinderCore s_sharedCore;
        private static GridNavMap s_sharedCoreMap;

        private StateMachine<EnemyState> _fsm;
        private Transform _player;
        private Health _playerHealth;
        private EnemySpawner _spawner;
        private Vector2 _home;
        private Vector2 _patrolTarget;
        private float _stateUntil;
        private float _nextPlayerSearch;
        private float _nextAttackTime;
        private float _attackStart;
        private float _attackEnd;
        private bool _attackHit;

        // 听觉侦查：记录最近一次声响来源，供 Investigate 状态使用。
        private Vector2 _soundPoint;
        private float _investigateLookUntil;
        private bool _hasSoundAlert;

        // 寻路状态：_path 为世界坐标航点（不含起点），_pathIndex 指向当前正在追的航点。
        private readonly List<Vector2> _path = new List<Vector2>(48);
        private IPathfinder2D _pathfinder;
        private int _pathIndex;
        private float _nextPathfinderSearch;
        private float _nextPathRefreshTime;
        private Vector2 _pathGoal;
        private bool _hasPath;

        // 脱战状态。
        private float _lostSightTime;
        private float _returnDeadline;
        private bool _ignoreLeash;
        private bool _aggroOnDamage;

        public EnemyState CurrentState { get { return _fsm != null ? _fsm.ActiveStateName : EnemyState.Idle; } }
        public EnemyStats Stats { get { return stats; } }
        public EnemySpawner Spawner { get { return _spawner; } }

        /// <summary>当前是否记有未处理的声响线索（调试/测试用）。</summary>
        public bool HasSoundAlert { get { return _hasSoundAlert; } }

        /// <summary>出生点（刷新 / 回池时的落点），脱战返回的目标（调试/测试用）。</summary>
        public Vector2 HomePosition { get { return _home; } }

        /// <summary>当前位置到出生点的距离（米，调试/测试用）。</summary>
        public float DistanceToHome { get { return Vector2.Distance(transform.position, _home); } }

        /// <summary>当前是否持有可用路径（调试/测试用）。</summary>
        public bool HasActivePath { get { return _hasPath && _pathIndex < _path.Count; } }

        /// <summary>当前路径剩余航点数（调试/测试用）。</summary>
        public int PendingWaypointCount { get { return Mathf.Max(0, _path.Count - _pathIndex); } }

        /// <summary>是否无视 leash（ForceChaseTarget 强制追击时为 true，调试/测试用）。</summary>
        public bool LeashIgnored { get { return _ignoreLeash; } }

        /// <summary>当前使用的寻路器（可能为 null；调试/测试用）。</summary>
        public IPathfinder2D Pathfinder { get { return _pathfinder; } }

        private void Awake()
        {
            if (enemyDefinition != null)
            {
                stats = enemyDefinition.CreateStats();
            }

            if (stats == null)
            {
                stats = new EnemyStats();
            }

            if (motor == null) motor = GetComponent<EnemyMotor>();
            if (view == null) view = GetComponent<EnemyView>();
            if (health == null) health = GetComponent<Health>();
            if (hitResolver == null) hitResolver = GetComponent<HitResolver>();

            if (health != null)
            {
                health.SetMaxHp(Mathf.Max(1, stats.maxHp), true);
            }

            if (hitResolver != null)
            {
                hitResolver.SetTargetLayers(LayerMask.GetMask("Player"));
            }

            _home = transform.position;
            ResolvePathfinder();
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

            ClearPath();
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
            _playerHealth = null;
            _lostSightTime = 0f;
            _returnDeadline = 0f;
            _ignoreLeash = false;
            _aggroOnDamage = false;
            _nextPathfinderSearch = 0f;
            ClearPath();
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

        /// <summary>显式注入寻路器（场景集成 / 单元测试用）；传 null 表示恢复自动查找。</summary>
        public void SetPathfinder(IPathfinder2D pathfinder)
        {
            _pathfinder = pathfinder;
        }

        /// <summary>
        /// 听觉警戒接口：由 <c>SoundRipple</c> 在扩散时调用。
        /// 规则：已死亡 / 超出半径 → 忽略；已进入战斗（Chase/Attack/Hurt）→ 保持当前目标；
        /// 其余（Idle/Patrol/Investigate/ReturnHome）→ 记录声源并切到 Investigate，向声源移动侦查，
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

            ApplySoundAlert(origin);
        }

        /// <summary>
        /// 强制进入侦查：无视声响半径地把 <paramref name="position"/> 当作声源（撤离 / 剧情 / 测试用）。
        /// 返回途中调用会中断回程去侦查（不重置血量）。
        /// </summary>
        public void AlertToPosition(Vector2 position)
        {
            if (health != null && health.IsDead)
            {
                return;
            }

            ApplySoundAlert(position);
        }

        /// <summary>
        /// 强制追击指定目标（撤离点刷出的追击怪开局直接追玩家）。
        /// 默认无视 leashDistance，直到目标丢失或回到出生点。
        /// </summary>
        public void ForceChaseTarget(Transform target)
        {
            ForceChaseTarget(target, true);
        }

        /// <summary>强制追击指定目标；<paramref name="ignoreLeash"/> = false 时仍受脱战距离限制。</summary>
        public void ForceChaseTarget(Transform target, bool ignoreLeash)
        {
            if (target == null)
            {
                return;
            }

            if (health != null && health.IsDead)
            {
                return;
            }

            _player = target;
            _playerHealth = target.GetComponent<Health>();
            _ignoreLeash = ignoreLeash;
            _lostSightTime = 0f;
            _aggroOnDamage = false;
            _hasSoundAlert = false;
            ClearPath();

            if (_fsm != null)
            {
                _fsm.RequestStateChange(EnemyState.Chase, true);
            }
        }

        /// <summary>运行时开关“无视 leash”（例如撤离追击阶段允许追出出生点范围）。</summary>
        public void SetLeashIgnored(bool ignored)
        {
            _ignoreLeash = ignored;
        }

        private void ApplySoundAlert(Vector2 origin)
        {
            _soundPoint = origin;
            _hasSoundAlert = true;
            _stateUntil = Time.time + Mathf.Max(0.5f, stats.investigateDuration);
            _investigateLookUntil = 0f;
            ClearPath();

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
            _fsm.AddState(EnemyState.ReturnHome, new State<EnemyState>(
                onEnter: state => EnterReturnHome(),
                onLogic: state => TickReturnHome(),
                onExit: state => ExitReturnHome()));
            _fsm.AddState(EnemyState.Dead, new State<EnemyState>(
                onEnter: state => EnterDead()));

            _fsm.SetStartState(EnemyState.Idle);
            _fsm.Init();
        }

        private void EnterIdle()
        {
            if (motor != null) motor.Stop();
            if (view != null) view.SetMoving(false);
            ClearPath();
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
            ClearPath();
            if (view != null) view.SetMoving(true);
        }

        private void EnterChase()
        {
            _lostSightTime = 0f;
            _aggroOnDamage = false;
            ClearPath();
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

            // 巡逻目标固定，只需一条路径：periodicRefresh = false，避免无意义的周期性 A*。
            MoveWithPathing(_patrolTarget, stats.moveSpeed, false, false);
        }

        private void EnterInvestigate()
        {
            if (_stateUntil <= Time.time)
            {
                // 例：追击途中丢失目标 / 受击结束后回落到侦查，此时旧的侦查时限已过期，重新计时。
                _stateUntil = Time.time + Mathf.Max(0.5f, stats.investigateDuration);
            }

            _investigateLookUntil = 0f;
            ClearPath();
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

                MoveWithPathing(
                    _soundPoint,
                    stats.moveSpeed * Mathf.Max(0.1f, stats.investigateSpeedMultiplier));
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
            Vector2 position = transform.position;

            if (_player == null || IsPlayerDead())
            {
                _fsm.RequestStateChange(EnemyState.ReturnHome, true);
                return;
            }

            Vector2 toPlayer = (Vector2)_player.position - position;
            float distance = toPlayer.magnitude;

            // 脱战：拉出出生点超过 leashDistance（强制追击无视）。
            if (!_ignoreLeash && Vector2.Distance(position, _home) > Mathf.Max(0.1f, stats.leashDistance))
            {
                _fsm.RequestStateChange(EnemyState.ReturnHome, true);
                return;
            }

            if (distance > stats.detectRange)
            {
                _lostSightTime += Time.deltaTime;
                if (_lostSightTime >= Mathf.Max(0.1f, stats.chaseLoseSightDelay))
                {
                    _fsm.RequestStateChange(_hasSoundAlert ? EnemyState.Investigate : EnemyState.ReturnHome, true);
                    return;
                }
            }
            else
            {
                _lostSightTime = 0f;
            }

            if (distance <= stats.attackRange && Time.time >= _nextAttackTime)
            {
                _fsm.RequestStateChange(EnemyState.Attack, true);
                return;
            }

            MoveWithPathing(_player.position, stats.moveSpeed);
        }

        private void EnterReturnHome()
        {
            ClearPath();
            _lostSightTime = 0f;
            _aggroOnDamage = false;
            _returnDeadline = Time.time + Mathf.Max(1f, stats.returnHomeTimeout);
            if (view != null) view.SetMoving(true);
        }

        /// <summary>
        /// 返回出生点：沿寻路航点回 <see cref="_home"/>，到达后切回 Idle。
        /// ⚠️ 红线：本状态全程（包括到达后切 Idle）**绝不调用 health.ResetHealth()**，已损失血量必须保留。
        /// 只有对象池重新刷出（EnemySpawner.Spawn）时才允许重置血量。
        /// </summary>
        private void TickReturnHome()
        {
            UpdatePlayerReference();
            Vector2 position = transform.position;

            if (Vector2.Distance(position, _home) <= Mathf.Max(0.1f, stats.waypointArriveRadius))
            {
                _ignoreLeash = false;
                ClearPath();
                if (motor != null) motor.Stop();
                if (view != null) view.SetMoving(false);
                _fsm.RequestStateChange(EnemyState.Idle, true);
                return;
            }

            // 返回途中玩家重新进入视野，且尚未跑出允许追击范围 → 重新开战（血量保留，不重置）。
            if (_player != null && !IsPlayerDead()
                && Vector2.Distance(position, _player.position) <= stats.detectRange
                && Vector2.Distance(position, _home) <= Mathf.Max(1f, stats.leashDistance))
            {
                _fsm.RequestStateChange(EnemyState.Chase, true);
                return;
            }

            if (Time.time >= _returnDeadline)
            {
                // 出生点不可达（动态门封死 / 地图改动）：就地停下回待机，避免永久推墙。
                // 不修改 _home，下一次脱战仍会重新尝试回家。
                if (motor != null) motor.Stop();
                if (view != null) view.SetMoving(false);
                ClearPath();
                _fsm.RequestStateChange(EnemyState.Idle, true);
                return;
            }

            MoveWithPathing(_home, stats.moveSpeed * Mathf.Max(0.1f, stats.returnHomeSpeedMultiplier));
        }

        private void ExitReturnHome()
        {
            ClearPath();
        }

        private void EnterAttack()
        {
            if (motor != null) motor.Stop();
            if (view != null)
            {
                view.SetMoving(false);
                view.PlayAttack();
            }

            ClearPath();
            _attackStart = Time.time;

            // 攻击动作总时长取「配置的起手 + 收招」与「攻击剪辑实际时长」的较大值：
            // 否则 AI 会先于动画离场，出现“一边播攻击动画一边走路”的滑步。
            float configuredAttack = stats.attackWindup + stats.attackRecovery;
            float clipLength = view != null ? view.AttackClipLength : 0f;
            _attackEnd = Time.time + Mathf.Max(0.05f, Mathf.Max(configuredAttack, clipLength));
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

            // 整个攻击动作期间禁止位移：本状态不发起追击移动，这里再压一次刚体速度，
            // 防止上一状态（追击）的残余速度把敌人带出攻击判定与动画位置。
            if (motor != null)
            {
                motor.Stop();
            }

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

            if (Time.time >= _attackEnd)
            {
                _fsm.RequestStateChange(ResolvePostCombatState(), true);
            }        }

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
            ClearPath();

            // 受击停留时长必须覆盖动画剪辑本身：只按 stats.hurtDuration（0.25s）离场会让
            // 大脑在 hurt 剪辑（0.667s）播完前就切回 Chase/Attack，随后立刻 PlayAttack 把受击打断，
            // 表现上就是“受击动画不触发 / 一闪而过”。
            float configuredHurt = stats.hurtDuration;
            float clipLength = view != null ? view.HurtClipLength : 0f;
            _stateUntil = Time.time + Mathf.Max(0.05f, Mathf.Max(configuredHurt, clipLength));
        }

        private void TickHurt()
        {
            if (Time.time < _stateUntil)
            {
                return;
            }

            _fsm.RequestStateChange(ResolvePostCombatState(), true);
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
            ClearPath();
        }

        /// <summary>受击 / 攻击结束后决定下一个状态：能继续追就追，否则该脱战回家就回家。</summary>
        private EnemyState ResolvePostCombatState()
        {
            if (_aggroOnDamage && _player != null && !IsPlayerDead())
            {
                return EnemyState.Chase;
            }

            if (_player == null || IsPlayerDead())
            {
                return EnemyState.ReturnHome;
            }

            float positionHomeDistance = Vector2.Distance(transform.position, _home);
            if (!_ignoreLeash && positionHomeDistance > Mathf.Max(0.1f, stats.leashDistance))
            {
                return EnemyState.ReturnHome;
            }

            if (Vector2.Distance(transform.position, _player.position) <= stats.detectRange)
            {
                return EnemyState.Chase;
            }

            if (_hasSoundAlert)
            {
                return EnemyState.Investigate;
            }

            if (positionHomeDistance > Mathf.Max(0.1f, stats.waypointArriveRadius))
            {
                return EnemyState.ReturnHome;
            }

            return EnemyState.Idle;
        }

        private void OnDamaged(DamageInfo damage, int appliedDamage)
        {
            if (health != null && health.IsDead)
            {
                return;
            }

            // 受击仇恨：被远程 / 屏幕外攻击也记住攻击者，避免“挨打后原地待机”。
            // 优先锁定带 Player 标签的对象（远程弹体 / 武器子物体也能正确归因到玩家本体）。
            if (damage.Source != null)
            {
                GameObject playerObject = GameObject.FindGameObjectWithTag("Player");
                if (playerObject != null)
                {
                    _player = playerObject.transform;
                }
                else
                {
                    Transform attacker = damage.Source.transform;
                    Transform attackerRoot = attacker.root;
                    if (attackerRoot != null && attackerRoot.CompareTag("Player"))
                    {
                        attacker = attackerRoot;
                    }

                    if (_player == null)
                    {
                        _player = attacker;
                    }
                }

                _playerHealth = _player != null ? _player.GetComponent<Health>() : null;
                _aggroOnDamage = true;
                _lostSightTime = 0f;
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
            ClearPath();

            int corruptionDelta = KillCorruptionDelta;
            if (corruptionDelta > 0)
            {
                IRunAxesService axes = ResolveRunAxesService();
                if (axes != null)
                {
                    axes.AddCorruption(corruptionDelta);
                }
            }

            Action<EnemyBrain, int> diedHandler = DiedWithArchetype;
            if (diedHandler != null)
            {
                diedHandler(this, corruptionDelta);
            }

            Action<EnemyBrain> anyHandler = AnyEnemyDied;
            if (anyHandler != null)
            {
                anyHandler(this);
            }
        }

        /// <summary>该敌人被击杀时应增加的腐化值（0 表示不联动）。</summary>
        public int KillCorruptionDelta
        {
            get { return stats != null ? Mathf.Max(0, stats.killCorruptionDelta) : 0; }
        }

        /// <summary>
        /// 解析场景中的双轴服务：优先 RunAxesController.Active，退化到任意 IRunAxesService 实现。
        /// 找不到时静默忽略（例如纯战斗测试场景没有双轴控制器）。
        /// </summary>
        private static IRunAxesService ResolveRunAxesService()
        {
            if (s_cachedAxesService is UnityEngine.Object cachedObject && cachedObject == null)
            {
                // 场景卸载 / 对象销毁后清空静态缓存，避免访问已销毁对象。
                s_cachedAxesService = null;
            }

            if (s_cachedAxesService != null)
            {
                return s_cachedAxesService;
            }

            if (RunAxesController.Active != null)
            {
                s_cachedAxesService = RunAxesController.Active;
                return s_cachedAxesService;
            }

            if (Time.time < s_nextAxesSearchTime)
            {
                return null;
            }

            s_nextAxesSearchTime = Time.time + 1f;

            MonoBehaviour[] behaviours = FindObjectsOfType<MonoBehaviour>(true);
            for (int i = 0; i < behaviours.Length; i++)
            {
                if (behaviours[i] is IRunAxesService service)
                {
                    s_cachedAxesService = service;
                    return service;
                }
            }

            return null;
        }

        private bool TryStartChaseIfPlayerNear()
        {
            UpdatePlayerReference();
            if (_player == null || IsPlayerDead())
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
                if (_playerHealth == null)
                {
                    _playerHealth = _player.GetComponent<Health>();
                }

                return;
            }

            if (Time.time < _nextPlayerSearch)
            {
                return;
            }

            _nextPlayerSearch = Time.time + PlayerSearchInterval;
            FindPlayer();
        }

        private void FindPlayer()
        {
            GameObject playerObject = GameObject.FindGameObjectWithTag("Player");
            _player = playerObject != null ? playerObject.transform : null;
            _playerHealth = _player != null ? _player.GetComponent<Health>() : null;
        }

        private bool IsPlayerDead()
        {
            return _playerHealth != null && _playerHealth.IsDead;
        }

        private Vector2 PickPatrolPoint()
        {
            Vector2 offset = UnityEngine.Random.insideUnitCircle * Mathf.Max(0.5f, stats.patrolRadius);
            return _home + offset;
        }

        // ── 寻路 ─────────────────────────────────────────────────────

        /// <summary>获取寻路器：序列化引用 → 场景 GridPathfinder → GridNavMap.Active（共享核心）。</summary>
        private IPathfinder2D ResolvePathfinder()
        {
            if (pathfinderSource != null && pathfinderSource is IPathfinder2D configured)
            {
                _pathfinder = configured;
                return _pathfinder;
            }

            if (_pathfinder is UnityEngine.Object pathfinderObject && pathfinderObject == null)
            {
                _pathfinder = null;
            }

            if (_pathfinder != null)
            {
                return _pathfinder;
            }

            if (Time.time < _nextPathfinderSearch)
            {
                return null;
            }

            _nextPathfinderSearch = Time.time + PathfinderSearchInterval;

            GridPathfinder found = FindObjectOfType<GridPathfinder>(true);
            if (found != null)
            {
                _pathfinder = found;
                return _pathfinder;
            }

            GridNavMap map = GridNavMap.Active;
            if (map != null && map.IsReady)
            {
                if (s_sharedCore == null || s_sharedCoreMap != map)
                {
                    s_sharedCore = new GridPathfinderCore(map);
                    s_sharedCoreMap = map;
                }

                _pathfinder = s_sharedCore;
            }

            return _pathfinder;
        }

        private void ClearPath()
        {
            // 注意：不重置 _pathGoal / _nextPathRefreshTime。
            // 保留它们让随后的 TryRefreshPath 仍受刷新间隔节流，避免“寻路失败 → 每帧重试 A*”。
            _hasPath = false;
            _pathIndex = 0;
            _path.Clear();
        }

        /// <summary>
        /// 按策略刷新路径：
        /// · force = true 立即重算；
        /// · 目标相对上次寻路目标偏移超过 pathRepathDistance 立即重算；
        /// · periodic = true 时再按 stats.pathRefreshInterval 周期重算（Chase / Investigate / ReturnHome）。
        /// </summary>
        private bool TryRefreshPath(Vector2 goal, bool force, bool periodic)
        {
            IPathfinder2D finder = ResolvePathfinder();
            if (finder == null)
            {
                ClearPath();
                return false;
            }

            float repathThreshold = Mathf.Max(0.05f, pathRepathDistance);
            bool goalMoved = (goal - _pathGoal).sqrMagnitude >= repathThreshold * repathThreshold;
            float interval = Mathf.Max(0.05f, stats.pathRefreshInterval);

            if (!force && !goalMoved)
            {
                bool pathUsable = _hasPath && _pathIndex < _path.Count;
                if (pathUsable && (!periodic || Time.time < _nextPathRefreshTime))
                {
                    return true;
                }

                if (Time.time < _nextPathRefreshTime)
                {
                    // 刷新间隔内且没有可用路径：交给调用方走直线退化，不重复跑 A*。
                    return false;
                }
            }

            _pathGoal = goal;
            _nextPathRefreshTime = Time.time + interval;

            if (!finder.TryFindPath(transform.position, goal, _path) || _path.Count == 0)
            {
                ClearPath();
                return false;
            }

            _pathIndex = 0;
            _hasPath = true;
            return true;
        }

        /// <summary>沿 A* 航点移动；没有寻路器 / 寻路失败 / 地图未就绪时安全退化为直线移动。</summary>
        private void MoveWithPathing(Vector2 goal, float speed, bool forceRefresh = false, bool periodicRefresh = true)
        {
            Vector2 position = transform.position;

            if (TryRefreshPath(goal, forceRefresh, periodicRefresh))
            {
                float arriveRadius = Mathf.Max(0.05f, stats.waypointArriveRadius);
                while (_pathIndex < _path.Count
                       && Vector2.Distance(position, _path[_pathIndex]) <= arriveRadius)
                {
                    _pathIndex++;
                }

                if (_pathIndex < _path.Count)
                {
                    Vector2 waypoint = _path[_pathIndex];
                    IPathfinder2D finder = _pathfinder;
                    if (finder != null && !finder.IsWalkable(waypoint))
                    {
                        // 动态门 / 新障碍让当前航点失效：清掉路径并立即按直线退化，下一帧重算。
                        ClearPath();
                    }
                    else
                    {
                        if (motor != null) motor.MoveTowards(waypoint, speed);
                        if (view != null) view.FaceDirection(waypoint - position);
                        return;
                    }
                }
                else
                {
                    // 航点走完但还没进判定半径：朝真实目标收尾。
                    if (motor != null) motor.MoveTowards(goal, speed);
                    if (view != null) view.FaceDirection(goal - position);
                    return;
                }
            }

            // 安全退化：直线移动（保持旧版本行为，任何地图都能动）。
            if (motor != null) motor.MoveTowards(goal, speed);
            if (view != null) view.FaceDirection(goal - position);
        }

        // 双轴服务静态缓存（跨敌人共享，避免每次击杀都 FindObjectsOfType）。
        private static IRunAxesService s_cachedAxesService;
        private static float s_nextAxesSearchTime;
    }
}
