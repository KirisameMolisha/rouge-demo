using System;
using System.Collections.Generic;
using Rouge.Battle.Combat;
using Rouge.Battle.EnemySystem;
using Rouge.Battle.Navigation;
using Rouge.Battle.Player;
using Rouge.Battle.Run;
using UnityEngine;

namespace Rouge.Battle.Encounter
{
    /// <summary>
    /// ▸ 模块：CheckpointRoom（封闭检验点）
    ///   是什么：踩进房间触发区后立即封闭出入口 → 刷新寻路阻挡 → 关掉自动补刷并刷出守敌 →
    ///           全部守敌死亡后解锁出入口并恢复寻路。
    ///
    ///   红线：
    ///     1) 玩家进入只封锁一次，清空后不再重复封锁（不刷怪的软锁由 guardCount 兜底）。
    ///     2) 订阅 <see cref="RunOutcomeArbitrator.RunEnded"/>：玩家在封闭房内真死亡 / 疯狂 / 篡夺时，
    ///        立即停止守敌生成并清理全部监听，**不会原地重开房间**，只等终局仲裁走结算。
    ///     3) 不改场景 / 预制体：门的封锁只动 <see cref="Collider2D.enabled"/> 与可选门节点 SetActive。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CheckpointRoom : MonoBehaviour
    {
        // ───────────────────────────── 静态入口 ─────────────────────────────

        private static readonly List<CheckpointRoom> RegisteredRooms = new List<CheckpointRoom>(4);

        /// <summary>场上已启用的检验点（只读）。</summary>
        public static IReadOnlyList<CheckpointRoom> ActiveRooms { get { return RegisteredRooms; } }

        /// <summary>最近一个封闭的检验点（null = 当前没有封闭房间）。</summary>
        public static CheckpointRoom ActiveRoom { get; private set; }

        /// <summary>某个房间被封闭（锁定出入口）。</summary>
        public static event Action<CheckpointRoom> RoomSealed;

        /// <summary>某个房间守敌清空并解锁。</summary>
        public static event Action<CheckpointRoom> RoomCleared;

        // ───────────────────────────── 序列化配置 ─────────────────────────────

        [Header("触发区")]
        [Tooltip("玩家进入即封锁的房间触发区（留空则用本物体上的 Collider2D）。必须是 Trigger。")]
        [SerializeField] private Collider2D roomTrigger;

        [Header("出入口门（进入房间时封锁，清场后解锁）")]
        [Tooltip("入口门碰撞体：封锁时 enabled = true（挡路），清场后 enabled = false。")]
        [SerializeField] private Collider2D[] entryDoorColliders = Array.Empty<Collider2D>();

        [Tooltip("出口门碰撞体：同上。")]
        [SerializeField] private Collider2D[] exitDoorColliders = Array.Empty<Collider2D>();

        [Tooltip("入口门节点（可选）：封锁时 SetActive(true)，用于同时显示门的美术表现。")]
        [SerializeField] private GameObject[] entryDoorVisuals = Array.Empty<GameObject>();

        [Tooltip("出口门节点（可选）：同上。")]
        [SerializeField] private GameObject[] exitDoorVisuals = Array.Empty<GameObject>();

        [Tooltip("场景开始时先把门碰撞体关掉（房间可自由进出），进入触发区才封锁。\n" +
                 "如果你的门初始就是打开的，保持勾选即可。")]
        [SerializeField] private bool autoOpenDoorsOnAwake = true;

        [Header("寻路刷新")]
        [Tooltip("封锁 / 解锁后刷新 GridNavMap 阻挡时，以门为中心额外扩展的半径（米）。")]
        [SerializeField] private float navRefreshPadding = 1.5f;

        [Tooltip("封锁时额外刷新一次房间整体范围（避免门附近的格子沿用旧数据）。")]
        [SerializeField] private bool refreshWholeRoomBounds = true;

        [Header("守敌")]
        [Tooltip("检验点专用刷怪器。留空则自动在场景里查找，并关闭它的自动补刷。")]
        [SerializeField] private EnemySpawner checkpointSpawner;

        [Tooltip("刷多少只守敌（<= 0 时改用场景预设守敌）。")]
        [Min(0)]
        [SerializeField] private int guardCount = 3;

        [Tooltip("守敌预制体；留空使用刷怪器自身配置的敌人预制体。")]
        [SerializeField] private GameObject guardPrefab;

        [Tooltip("场景预设守敌（可选）：刷怪器为空或 guardCount = 0 时，直接启用这些预先放在房间里的敌人。")]
        [SerializeField] private Health[] prePlacedGuards = Array.Empty<Health>();

        [Header("调试")]
        [Tooltip("勾选后打印封锁 / 解锁细节。")]
        [SerializeField] private bool logCheckpoint;

        // ───────────────────────────── 运行期状态 ─────────────────────────────

        private readonly List<Health> _guards = new List<Health>(8);
        private bool _sealed;
        private bool _cleared;
        private bool _settled;
        private bool _respawnDisabledHere;
        private bool _warnedMissingSpawner;
        private RunOutcomeArbitrator _boundArbitrator;
        private Bounds _roomBounds;

        // ───────────────────────────── 公开只读状态 ─────────────────────────────

        /// <summary>当前是否处于封锁状态。</summary>
        public bool IsSealed { get { return _sealed; } }

        /// <summary>是否已经清场解锁。</summary>
        public bool IsCleared { get { return _cleared; } }

        /// <summary>还剩几只守敌存活。</summary>
        public int GuardsAliveCount
        {
            get
            {
                int alive = 0;
                for (int i = 0; i < _guards.Count; i++)
                {
                    Health guard = _guards[i];
                    if (guard != null && !guard.IsDead)
                    {
                        alive++;
                    }
                }

                return alive;
            }
        }

        /// <summary>房间触发区世界包围盒（调试 / 关卡工具用）。</summary>
        public Bounds RoomBounds { get { return _roomBounds; } }

        // ───────────────────────────── 生命周期 ─────────────────────────────

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsOnDomainReload()
        {
            RegisteredRooms.Clear();
            ActiveRoom = null;
            RoomSealed = null;
            RoomCleared = null;
        }

        private void Awake()
        {
            if (roomTrigger == null)
            {
                roomTrigger = GetComponent<Collider2D>();
            }

            if (roomTrigger != null)
            {
                roomTrigger.isTrigger = true;
                _roomBounds = roomTrigger.bounds;
            }
            else
            {
                _roomBounds = new Bounds(transform.position, Vector3.one * 8f);
                Debug.LogWarning("[CheckpointRoom] 没有配置房间触发区（roomTrigger / 自物体 Collider2D）："
                                 + name + "，将只按房间包围盒做兜底判定。");
            }

            if (autoOpenDoorsOnAwake)
            {
                SetDoorsLocked(false);
            }
        }

        private void OnEnable()
        {
            if (!RegisteredRooms.Contains(this))
            {
                RegisteredRooms.Add(this);
            }

            BindArbitrator();
        }

        private void OnDisable()
        {
            RegisteredRooms.Remove(this);
            UnbindArbitrator();
            UnsubscribeGuards();
        }

        private void Update()
        {
            // 仲裁器可能晚于本组件创建，未绑定时持续补绑（红线 5 需要保证订阅到 RunEnded）。
            if (_boundArbitrator == null)
            {
                BindArbitrator();
            }
        }

        private void OnTriggerEnter2D(Collider2D other)        {
            if (other == null)
            {
                return;
            }

            JoannaPlayer player = other.GetComponentInParent<JoannaPlayer>();
            if (player == null)
            {
                return;
            }

            TrySeal(player);
        }

        private void OnTriggerStay2D(Collider2D other)
        {
            // 兜底：如果进入瞬间被跳过（例如玩家是在房间内被传送进来的），下一物理帧补封锁。
            if (_sealed || _cleared || other == null)
            {
                return;
            }

            JoannaPlayer player = other.GetComponentInParent<JoannaPlayer>();
            if (player != null)
            {
                TrySeal(player);
            }
        }

        // ───────────────────────────── 封锁 / 解锁 ─────────────────────────────

        /// <summary>玩家踏入房间：封锁出入口并刷守敌（同一次出战只执行一次）。</summary>
        public void TrySeal(JoannaPlayer player)
        {
            if (_sealed || _cleared || _settled)
            {
                return;
            }

            if (IsRunSettled())
            {
                return;
            }

            BindArbitrator();

            _sealed = true;
            _cleared = false;
            ActiveRoom = this;

            SetDoorsLocked(true);
            RefreshNavigation(_roomBounds);

            EnemySpawner spawner = ResolveSpawner();
            if (spawner != null)
            {
                spawner.SetRespawnEnabled(false);
                _respawnDisabledHere = true;
            }

            SpawnGuards(spawner, player);

            if (_guards.Count == 0)
            {
                // 没有任何守敌：绝不能把玩家永久锁在房间里，直接解锁并告警。
                Debug.LogWarning("[CheckpointRoom] 没有生成 / 激活任何守敌，房间直接解锁以避免软锁：" + name);
                Unseal(cleared: true);
                return;
            }

            if (GuardsAliveCount == 0)
            {
                // 订阅前就已全部死亡（例如重复封锁 / 预设守敌已被击杀）：同样立即解锁，避免等不到 Died 事件。
                Debug.LogWarning("[CheckpointRoom] 守敌在封锁瞬间已全部死亡，房间直接解锁：" + name);
                Unseal(cleared: true);
                return;
            }

            RaiseSealed(this);

            if (logCheckpoint)
            {
                Debug.Log("[CheckpointRoom] 房间已封锁：" + name + "，守敌 " + _guards.Count + " 只。");
            }
        }

        private void SpawnGuards(EnemySpawner spawner, JoannaPlayer player)
        {
            UnsubscribeGuards();
            _guards.Clear();

            Transform chaseTarget = player != null ? player.transform : null;

            if (spawner != null && guardCount > 0)
            {
                IReadOnlyList<GameObject> spawned = guardPrefab != null
                    ? spawner.SpawnPrefabWave(guardPrefab, guardCount, chaseTarget)
                    : spawner.SpawnWave(guardCount, chaseTarget);

                for (int i = 0; i < spawned.Count; i++)
                {
                    RegisterGuard(spawned[i]);
                }
            }

            // 场景预设守敌：刷怪器缺失或 guardCount = 0 时启用，并且始终纳入监听（已放在房间里的也算）。
            for (int i = 0; i < prePlacedGuards.Length; i++)
            {
                Health guard = prePlacedGuards[i];
                if (guard == null)
                {
                    continue;
                }

                if (!guard.gameObject.activeSelf)
                {
                    guard.gameObject.SetActive(true);
                }

                if (!_guards.Contains(guard))
                {
                    _guards.Add(guard);
                    guard.Died += HandleGuardDied;
                }
            }
        }

        private void RegisterGuard(GameObject instance)
        {
            if (instance == null)
            {
                return;
            }

            Health health = instance.GetComponent<Health>();
            if (health == null)
            {
                health = instance.GetComponentInChildren<Health>();
            }

            if (health == null)
            {
                Debug.LogWarning("[CheckpointRoom] 刷出的守敌上没有 Health，无法判定击杀：" + instance.name);
                return;
            }

            if (_guards.Contains(health))
            {
                return;
            }

            _guards.Add(health);
            health.Died += HandleGuardDied;
        }

        private void HandleGuardDied(DeathCause cause)
        {
            if (!_sealed || _cleared || _settled)
            {
                return;
            }

            if (GuardsAliveCount > 0)
            {
                return;
            }

            if (logCheckpoint)
            {
                Debug.Log("[CheckpointRoom] 守敌已清空：" + name);
            }

            Unseal(cleared: true);
        }

        private void Unseal(bool cleared)
        {
            _sealed = false;
            _cleared = cleared;

            SetDoorsLocked(false);
            RefreshNavigation(_roomBounds);

            // 封锁时若关闭过本房间专用刷怪器的自动补刷，清场解锁时恢复，避免整局静默停刷。
            if (cleared && _respawnDisabledHere)
            {
                _respawnDisabledHere = false;
                if (checkpointSpawner != null)
                {
                    checkpointSpawner.SetRespawnEnabled(true);
                }
            }

            UnsubscribeGuards();

            if (ReferenceEquals(ActiveRoom, this))
            {
                ActiveRoom = null;
            }

            if (cleared)
            {
                RaiseCleared(this);
            }
        }

        // ───────────────────────────── 门与寻路 ─────────────────────────────

        private void SetDoorsLocked(bool locked)
        {
            SetCollidersEnabled(entryDoorColliders, locked);
            SetCollidersEnabled(exitDoorColliders, locked);
            SetObjectsActive(entryDoorVisuals, locked);
            SetObjectsActive(exitDoorVisuals, locked);
        }

        private static void SetCollidersEnabled(Collider2D[] colliders, bool enabled)
        {
            if (colliders == null)
            {
                return;
            }

            for (int i = 0; i < colliders.Length; i++)
            {
                Collider2D collider = colliders[i];
                if (collider == null)
                {
                    continue;
                }

                collider.enabled = enabled;
            }
        }

        private static void SetObjectsActive(GameObject[] objects, bool active)
        {
            if (objects == null)
            {
                return;
            }

            for (int i = 0; i < objects.Length; i++)
            {
                GameObject target = objects[i];
                if (target == null)
                {
                    continue;
                }

                target.SetActive(active);
            }
        }

        /// <summary>刷新 GridNavMap 阻挡：门附近逐扇刷新，必要时再刷一次房间整体。</summary>
        private void RefreshNavigation(Bounds roomBounds)
        {
            Physics2D.SyncTransforms();

            GridNavMap grid = GridNavMap.Active;
            if (grid == null)
            {
                if (logCheckpoint)
                {
                    Debug.Log("[CheckpointRoom] 场景里没有 GridNavMap，跳过寻路刷新：" + name);
                }

                return;
            }

            RefreshNavigationAt(grid, entryDoorColliders);
            RefreshNavigationAt(grid, exitDoorColliders);

            if (refreshWholeRoomBounds)
            {
                grid.RefreshBounds(Expand(roomBounds, navRefreshPadding));
            }
        }

        private void RefreshNavigationAt(GridNavMap grid, Collider2D[] colliders)
        {
            if (colliders == null)
            {
                return;
            }

            for (int i = 0; i < colliders.Length; i++)
            {
                Collider2D collider = colliders[i];
                if (collider == null)
                {
                    continue;
                }

                Bounds doorBounds = collider.enabled
                    ? collider.bounds
                    : new Bounds(collider.transform.position, new Vector3(1.5f, 1.5f, 0f));

                grid.RefreshBounds(Expand(doorBounds, navRefreshPadding));
            }
        }

        private static Bounds Expand(Bounds bounds, float padding)
        {
            float safePadding = Mathf.Max(0f, padding);
            Vector3 size = bounds.size + new Vector3(safePadding * 2f, safePadding * 2f, 0f);
            return new Bounds(bounds.center, size);
        }

        // ───────────────────────────── 终局仲裁 ─────────────────────────────

        private void BindArbitrator()
        {
            RunOutcomeArbitrator arbitrator = RunOutcomeArbitrator.Active;
            if (arbitrator == null || ReferenceEquals(_boundArbitrator, arbitrator))
            {
                return;
            }

            UnbindArbitrator();
            _boundArbitrator = arbitrator;
            _boundArbitrator.RunEnded += HandleRunEnded;
        }

        private void UnbindArbitrator()
        {
            if (_boundArbitrator == null)
            {
                return;
            }

            _boundArbitrator.RunEnded -= HandleRunEnded;
            _boundArbitrator = null;
        }

        private void HandleRunEnded(RunEndReport report)
        {
            // 红线：房间内的真死亡 / 疯狂 / 篡夺由终局仲裁统一结算，这里只 stop，绝不能原地重开 / 重新封锁。
            _settled = true;
            _sealed = false;

            if (ReferenceEquals(ActiveRoom, this))
            {
                ActiveRoom = null;
            }

            UnsubscribeGuards();

            EnemySpawner spawner = checkpointSpawner;
            if (spawner != null && _respawnDisabledHere)
            {
                // 本局已结束：保持关闭补刷，且不恢复（无需再考虑解锁）。
                spawner.SetRespawnEnabled(false);
            }

            if (logCheckpoint)
            {
                Debug.Log("[CheckpointRoom] 本局已结算（" + (report != null ? report.Reason.ToString() : "<null>")
                          + "），检验点停止守敌监听并交由终局结算：" + name);
            }
        }

        private void UnsubscribeGuards()
        {
            for (int i = 0; i < _guards.Count; i++)
            {
                Health guard = _guards[i];
                if (guard != null)
                {
                    guard.Died -= HandleGuardDied;
                }
            }

            _guards.Clear();
        }

        // ───────────────────────────── 工具 ─────────────────────────────

        /// <summary>
        /// 只使用检视器显式绑定的「守敌刷怪器」；绝不全局兜底。
        /// 全局 FindObjectOfType 可能抓到别的房间 / 全局刷怪器，导致守敌刷到房外造成软锁、或误关整局补刷。
        /// </summary>
        private EnemySpawner ResolveSpawner()
        {
            if (checkpointSpawner != null)
            {
                return checkpointSpawner;
            }

            if (!_warnedMissingSpawner)
            {
                _warnedMissingSpawner = true;
                Debug.LogWarning("[CheckpointRoom] 未在检视器绑定「守敌刷怪器」（checkpointSpawner）："
                                 + "本次不生成守敌、也不改动任何刷怪器设置，请显式绑定本房间专用的 EnemySpawner。"
                                 + "（" + name + "）");
            }

            return null;
        }

        private static bool IsRunSettled()
        {
            RunOutcomeArbitrator arbitrator = RunOutcomeArbitrator.Active;
            return arbitrator != null && arbitrator.IsSettled;
        }

        private static void RaiseSealed(CheckpointRoom room)
        {
            try
            {
                RoomSealed?.Invoke(room);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        private static void RaiseCleared(CheckpointRoom room)
        {
            try
            {
                RoomCleared?.Invoke(room);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        /// <summary>场景构建器 / 测试用：直接绑定刷怪器与守敌数量。</summary>
        public void Configure(EnemySpawner spawner, int guards)
        {
            checkpointSpawner = spawner;
            guardCount = Mathf.Max(0, guards);
        }

        /// <summary>场景构建器 / 测试用：直接绑定出入口门。</summary>
        public void ConfigureDoors(Collider2D[] entry, Collider2D[] exit)
        {
            entryDoorColliders = entry ?? Array.Empty<Collider2D>();
            exitDoorColliders = exit ?? Array.Empty<Collider2D>();
        }

        /// <summary>场景构建器 / 测试用：绑定房间触发区。</summary>
        public void ConfigureRoomTrigger(Collider2D trigger)
        {
            roomTrigger = trigger;
            if (roomTrigger == null)
            {
                return;
            }

            roomTrigger.isTrigger = true;
            _roomBounds = roomTrigger.bounds;
        }
    }
}
