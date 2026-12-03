using System;
using System.Collections.Generic;
using Rouge.Battle.Combat;
using Rouge.Battle.EnemySystem;
using Rouge.Battle.Inventory;
using Rouge.Battle.Loot;
using Rouge.Battle.Player;
using Rouge.Battle.Run;
using Rouge.Core.Data;
using UnityEngine;

namespace Rouge.Battle.Extraction
{
    /// <summary>撤离读条被中断的原因（供 UI 显示中文提示 / 自动化断言使用）。</summary>
    public enum ExtractionInterruptReason
    {
        /// <summary>没有中断过。</summary>
        None = 0,

        /// <summary>玩家离开了撤离触发圈。</summary>
        LeftZone = 1,

        /// <summary>玩家在读条期间受到实际伤害（仅当开启 interruptOnDamage 时才会作为中断原因出现）。</summary>
        Damaged = 2,

        /// <summary>玩家在读条期间死亡。</summary>
        PlayerDead = 3,

        /// <summary>玩家主动取消（快速撤离的交互被移动 / 攻击等打断）。</summary>
        Cancelled = 4,

        /// <summary>本局终局已经结算，不再继续读条。</summary>
        RunSettled = 5
    }

    /// <summary>
    /// ▸ 模块：ExtractionPoint（撤离点）
    ///   是什么：GDD 3.1 的撤离读条。常规撤离默认 8s（负重超过阈值可配置延长到 12s），
    ///           快速撤离固定短读条 2s 且必须玩家主动交互确认（防误触）。
    ///
    ///   红线 1（自驱计时）：读条进度只在 <see cref="Update"/> 里用 <c>Time.deltaTime</c> 推进，
    ///     **绝不依赖 <see cref="JoannaPlayer.enabled"/>**——玩家按 Tab / B 打开背包时
    ///     <c>BattlePlayerUIBridge.SetPlayerSuspended</c> 会直接 <c>player.enabled = false</c>，
    ///     读条依旧要持续推进，所以这里既不听玩家 Update，也不吃 <see cref="TickInteract"/> 的时长。
    ///
    ///   红线 2（中断但不回收刷怪）：出圈（OnTriggerExit2D）/ 阵亡 / 终局已结算
    ///     都会立即中断读条并广播 <see cref="ChannelInterrupted"/>；受击是否中断由
    ///     <see cref="interruptOnDamage"/> 控制（默认关闭：撤离圈内被围攻也能读完）；
    ///     读条期间刷出的追击怪 **永不回收、不销毁、不重置血量**，中断后继续追击玩家。
    ///
    ///   红线：不提供任何「原地重开 / 重新挑战」入口——读条完成只走
    ///     <see cref="RunOutcomeArbitrator.TryFinishByExtraction"/> 交给终局仲裁。
    ///
    ///   触发圈：优先生效 OnTriggerEnter2D / OnTriggerExit2D；同时每 0.2 秒做一次兜底判定
    ///     （<c>CircleCollider2D</c> 按圆心 + 世界半径，其它形状用 <c>OverlapPoint</c>，
    ///     无碰撞体时退回 <c>triggerRadius</c>），避免 2D 触发器缺少
    ///     Rigidbody2D 时回调静默失效导致撤离永远起不来 / 永远不断。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ExtractionPoint : MonoBehaviour, IInteractable, IInteractionProgressSource
    {
        // ───────────────────────────── 静态注册表与事件 ─────────────────────────────

        private static readonly List<ExtractionPoint> RegisteredPoints = new List<ExtractionPoint>(4);
        private static readonly List<ExtractionPoint> TempPoints = new List<ExtractionPoint>(4);

        /// <summary>场上所有已启用的撤离点（只读；UI / 调试面板可直接遍历）。</summary>
        public static IReadOnlyList<ExtractionPoint> ActivePoints
        {
            get { return RegisteredPoints; }
        }

        /// <summary>当前正在读条的撤离点（null = 没有读条）。</summary>
        public static ExtractionPoint CurrentChannelingPoint { get; private set; }

        /// <summary>当前读条点变化（开始读条时给新的点，结束 / 中断时给 null）。</summary>
        public static event Action<ExtractionPoint> ActiveChannelingChanged;

        /// <summary>读条被中断（撤离点, 中断原因）。</summary>
        public static event Action<ExtractionPoint, ExtractionInterruptReason> ChannelInterrupted;

        /// <summary>读条完成（已提交给终局仲裁）。</summary>
        public static event Action<ExtractionPoint> ChannelCompleted;

        // ───────────────────────────── 序列化配置 ─────────────────────────────

        [Header("撤离模式")]
        [Tooltip("勾选 = 快速撤离点：短读条（默认 2s）、只保安全格，且必须玩家交互确认。\n" +
                 "不勾 = 常规撤离点：默认 8s，超负重可配置延长。")]
        [SerializeField] private bool isQuickExtraction;

        [Tooltip("常规撤离的基础读条时长（秒）。")]
        [SerializeField] private float baseChannelDuration = 8f;

        [Tooltip("快速撤离的独立短读条时长（秒）。快速撤离不受负重延长影响。")]
        [SerializeField] private float quickChannelDuration = 2f;

        [Tooltip("必须由玩家交互（按 F）才起读条。快速撤离会在 OnValidate / Awake 里强制为 true 防误触。")]
        [SerializeField] private bool requireInteractionToStart;

        [Header("负重延长（仅常规撤离）")]
        [Tooltip("按负重比例延长读条时长（可选开关，默认关闭：GDD 规定常规撤离固定 8s，超负重只降速）。")]
        [SerializeField] private bool extendWhenOverweight;

        [Tooltip("负重比例阈值（0.7 = 70%），达到或超过即切换到 overweightChannelDuration。")]
        [Range(0.1f, 1f)]
        [SerializeField] private float overweightThreshold = 0.7f;

        [Tooltip("超过负重阈值后的读条时长（秒），默认 12。")]
        [SerializeField] private float overweightChannelDuration = 12f;

        [Header("中断与重试")]
        [Tooltip("被中断后允许自动重新起读条的冷却时间（秒）；快速撤离（需交互）不受此项自动重启影响。")]
        [SerializeField] private float restartCooldown = 2f;

        [Tooltip("中断后只要玩家还在圈内、冷却结束就自动重新读条（常规撤离）。\n" +
                 "取消勾选时只会在玩家重新进入触发圈时起读条。")]
        [SerializeField] private bool autoRestartAfterInterrupt = true;

        [Tooltip("读条期间玩家受到实际伤害（扣血 > 0）时是否打断撤离。\n" +
                 "默认关闭：撤离圈内被杂兵围攻也能读完（避免几乎无法完成撤离）；\n" +
                 "勾选后恢复旧行为（受击立即中断）。\n" +
                 "出圈 / 阵亡 / 终局已结算 / 主动取消无论如何都会中断。")]
        [SerializeField] private bool interruptOnDamage;

        [Header("触发圈")]
        [Tooltip("触发圈半径（米）。仅在自动创建的 CircleCollider2D 上生效；\n" +
                 "如果本物体已有 CircleCollider2D 且开启 syncRadiusFromCollider，则以碰撞体半径为准。")]
        [SerializeField] private float triggerRadius = 1.6f;

        [Tooltip("本物体没有 Collider2D 时自动补一个圆形触发器，保证场景漏配也能工作。")]
        [SerializeField] private bool autoCreateTriggerCollider = true;

        [Tooltip("自动把 triggerRadius 同步成已有 CircleCollider2D 的世界半径。")]
        [SerializeField] private bool syncRadiusFromCollider = true;

        [Header("读条期间的追击压力")]
        [Tooltip("读条期间按间隔刷出追击玩家的杂兵。")]
        [SerializeField] private bool spawnPursuersDuringChannel = true;

        [Tooltip("快速撤离是否也刷追击怪（默认刷 1 波少量）。")]
        [SerializeField] private bool spawnPursuersOnQuickExtraction = true;

        [Tooltip("刷怪器；留空会在需要时自动在场景里查找。")]
        [SerializeField] private EnemySpawner enemySpawner;

        [Tooltip("追击怪预制体；留空使用刷怪器自身配置的敌人预制体。")]
        [SerializeField] private GameObject pursuerPrefab;

        [Tooltip("每波追击怪数量。")]
        [Min(1)]
        [SerializeField] private int pursuerWaveSize = 2;

        [Tooltip("两波追击怪的间隔（秒）。")]
        [SerializeField] private float pursuerSpawnInterval = 3f;

        [Tooltip("第一次刷追击怪的时间点（秒，从读条开始计时）。")]
        [SerializeField] private float firstPursuerDelay = 1.5f;

        [Tooltip("最多刷几波；0 = 不限波数（读条多长就刷多久）。")]
        [Min(0)]
        [SerializeField] private int maxPursuerWaves = 3;

        [Tooltip("刷怪位置；留空则交给 EnemySpawner 自带的出生点。\n" +
                 "填了位置且配置了 pursuerPrefab 时，用 SpawnPrefabAt 逐个刷在指定位置。")]
        [SerializeField] private Transform[] pursuerSpawnPoints;

        [Header("交互文案")]
        [Tooltip("常规撤离点的交互提示。")]
        [SerializeField] private string normalInteractPrompt = ConfigUITexts.Extraction.PromptNormal;

        [Tooltip("快速撤离点的交互提示（强调只保安全格，防误触）。")]
        [SerializeField] private string quickInteractPrompt = ConfigUITexts.Extraction.PromptQuick;

        [Header("调试")]
        [Tooltip("勾选后在 Console 打印读条开始 / 中断 / 完成原因。")]
        [SerializeField] private bool logChannel;

        // ───────────────────────────── 运行期状态 ─────────────────────────────

        private const float PresenceCheckInterval = 0.2f;
        private const float PlayerSearchInterval = 1f;
        private const float ZoneTolerance = 0.25f;

        private Collider2D _zoneCollider;
        private JoannaPlayer _player;
        private Health _playerHealth;
        private Health _subscribedHealth;
        private bool _playerInZone;
        private bool _channeling;
        private bool _completed;
        private bool _interactionStarted;
        private bool _interactionCompletedReported;
        private float _elapsed;
        private float _duration;
        private float _blockedUntil;
        private float _nextPresenceCheckTime;
        private float _nextPlayerSearchTime;
        private int _outsideChecks;
        private int _wavesSpawned;
        private float _nextWaveAt;
        private ExtractionInterruptReason _lastInterrupt;

        // ───────────────────────────── 公开只读状态 ─────────────────────────────

        /// <summary>是否为快速撤离点。</summary>
        public bool IsQuickExtraction { get { return isQuickExtraction; } }

        /// <summary>是否正在读条。</summary>
        public bool IsChanneling { get { return _channeling; } }

        /// <summary>本次出战该点是否已经成功撤离。</summary>
        public bool IsCompleted { get { return _completed; } }

        /// <summary>玩家当前是否在触发圈内。</summary>
        public bool IsPlayerInZone { get { return _playerInZone; } }

        /// <summary>读条进度 0~1。</summary>
        public float ChannelProgress
        {
            get
            {
                if (_duration <= 0f)
                {
                    return _completed ? 1f : 0f;
                }

                return Mathf.Clamp01(_elapsed / _duration);
            }
        }

        /// <summary>当前（或最近一次）读条总时长（秒）。</summary>
        public float ChannelDuration { get { return _duration; } }

        /// <summary>当前读条已进行时长（秒）。</summary>
        public float ChannelElapsed { get { return _elapsed; } }

        /// <summary>当前读条剩余时长（秒）；未在读条时为 0。</summary>
        public float ChannelRemaining
        {
            get { return _channeling ? Mathf.Max(0f, _duration - _elapsed) : 0f; }
        }

        /// <summary>读条期间刷出的追击怪波数（只为调试 / 断言，永不回收）。</summary>
        public int SpawnedPursuerWaves { get { return _wavesSpawned; } }

        /// <summary>最近一次中断原因。</summary>
        public ExtractionInterruptReason LastInterruptReason { get { return _lastInterrupt; } }

        /// <summary>读条类型中文标题（UI 用）。</summary>
        public string ChannelTypeLabel
        {
            get { return isQuickExtraction ? ConfigUITexts.Extraction.TitleQuick : ConfigUITexts.Extraction.TitleNormal; }
        }

        /// <summary>读条类型补充说明（UI 用，不含括号）。</summary>
        public string ChannelHint
        {
            get
            {
                if (isQuickExtraction)
                {
                    return ConfigUITexts.Extraction.HintQuick;
                }

                // 与 interruptOnDamage 保持一致，避免 UI 提示与实际中断规则不符。
                return interruptOnDamage
                    ? ConfigUITexts.Extraction.HintNormalInterruptible
                    : ConfigUITexts.Extraction.HintNormal;
            }
        }

        /// <summary>当前读条玩家（可能为 null）。</summary>
        public JoannaPlayer ChannelingPlayer { get { return _player; } }

        /// <summary>
        /// 读条期间受击是否中断（对应检视器开关 interruptOnDamage）。
        /// 默认 false：撤离圈内被围攻也能读完；运行时 / 自检脚本可临时置 true 验证旧行为。
        /// </summary>
        public bool InterruptOnDamage
        {
            get { return interruptOnDamage; }
            set { interruptOnDamage = value; }
        }

        // ───────────────────────────── 生命周期 ─────────────────────────────

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsOnDomainReload()
        {
            RegisteredPoints.Clear();
            TempPoints.Clear();
            CurrentChannelingPoint = null;
            ActiveChannelingChanged = null;
            ChannelInterrupted = null;
            ChannelCompleted = null;
        }

        private void Awake()
        {
            // 运行时兜底：快速撤离点（含动态创建 / 运行时配置得到的点）必须玩家交互确认，防止路过即被送走。
            if (isQuickExtraction)
            {
                requireInteractionToStart = true;
            }

            ResolveZoneCollider();
        }

        private void OnEnable()
        {
            if (!RegisteredPoints.Contains(this))
            {
                RegisteredPoints.Add(this);
            }

            LootInteractables.Register(this);
        }

        private void OnDisable()
        {
            LootInteractables.Unregister(this);
            RegisteredPoints.Remove(this);

            if (_channeling)
            {
                InterruptChannel(ExtractionInterruptReason.Cancelled);
            }
        }

        private void OnValidate()
        {
            baseChannelDuration = Mathf.Max(0.1f, baseChannelDuration);
            quickChannelDuration = Mathf.Max(0.1f, quickChannelDuration);
            overweightChannelDuration = Mathf.Max(baseChannelDuration, overweightChannelDuration);
            overweightThreshold = Mathf.Clamp(overweightThreshold, 0.1f, 1f);
            restartCooldown = Mathf.Max(0f, restartCooldown);
            triggerRadius = Mathf.Max(0.1f, triggerRadius);
            pursuerWaveSize = Mathf.Max(1, pursuerWaveSize);
            pursuerSpawnInterval = Mathf.Max(0.1f, pursuerSpawnInterval);
            firstPursuerDelay = Mathf.Max(0f, firstPursuerDelay);
            maxPursuerWaves = Mathf.Max(0, maxPursuerWaves);

            // 快速撤离必须交互确认，防止场景里漏勾导致「路过就被送走」。
            if (isQuickExtraction)
            {
                requireInteractionToStart = true;
            }
        }

        private void Update()
        {
            RefreshPlayerReference();
            RefreshZonePresence();

            if (_channeling)
            {
                TickChannel(Time.deltaTime);
                return;
            }

            TryAutoStartChannel();
        }

        // ───────────────────────────── 读条主循环 ─────────────────────────────

        /// <summary>
        /// 手动开始读条（也供 <see cref="IInteractable.BeginInteract"/> 与自动化测试调用）。
        /// </summary>
        /// <param name="player">读条玩家；null 时使用已缓存的玩家。</param>
        /// <param name="viaInteraction">是否由玩家 F 交互发起（决定是否受 CancelInteract 约束）。</param>
        public bool StartChannel(JoannaPlayer player, bool viaInteraction)
        {
            if (_channeling || _completed)
            {
                return false;
            }

            if (player == null)
            {
                player = _player;
            }

            if (player == null)
            {
                return false;
            }

            if (player.Health != null && player.Health.IsDead)
            {
                return false;
            }

            if (IsRunSettled())
            {
                return false;
            }

            _player = player;
            _playerHealth = player.Health;
            _playerInZone = true;
            _outsideChecks = 0;
            _duration = ResolveChannelDuration(player);
            _elapsed = 0f;
            _wavesSpawned = 0;
            _nextWaveAt = Mathf.Max(0f, firstPursuerDelay);
            _channeling = true;
            _completed = false;
            _interactionStarted = viaInteraction;
            _interactionCompletedReported = false;
            _lastInterrupt = ExtractionInterruptReason.None;

            SubscribePlayerHealth();
            SetCurrentChannelingPoint(this);

            if (logChannel)
            {
                Debug.Log("[ExtractionPoint] 开始读条：" + name + "（" + ChannelTypeLabel + "，"
                          + _duration.ToString("0.0") + "s，交互发起=" + viaInteraction + "）。");
            }

            return true;
        }

        /// <summary>中断读条（不回收任何已刷出的追击怪）。</summary>
        public void InterruptChannel(ExtractionInterruptReason reason)
        {
            if (!_channeling)
            {
                return;
            }

            _channeling = false;
            _elapsed = 0f;
            _interactionStarted = false;
            _lastInterrupt = reason;
            _blockedUntil = Time.unscaledTime + Mathf.Max(0f, restartCooldown);

            UnsubscribePlayerHealth();
            SetCurrentChannelingPoint(null);
            RaiseInterrupted(this, reason);

            if (logChannel)
            {
                Debug.Log("[ExtractionPoint] 读条中断：" + name + "，原因=" + DescribeInterruptReason(reason)
                          + "（已刷 " + _wavesSpawned + " 波追击怪，全部保留并继续追击）。");
            }
        }

        private void TickChannel(float deltaTime)
        {
            if (IsRunSettled())
            {
                InterruptChannel(ExtractionInterruptReason.RunSettled);
                return;
            }

            if (_player == null)
            {
                InterruptChannel(ExtractionInterruptReason.Cancelled);
                return;
            }

            if (_playerHealth == null)
            {
                _playerHealth = _player.Health;
            }

            if (_playerHealth != null && _playerHealth.IsDead)
            {
                InterruptChannel(ExtractionInterruptReason.PlayerDead);
                return;
            }

            if (!_playerInZone)
            {
                InterruptChannel(ExtractionInterruptReason.LeftZone);
                return;
            }

            // 红线 1：只在这里用 Time.deltaTime 自驱推进，不依赖 JoannaPlayer / PlayerInteractor 的 Update。
            _elapsed += Mathf.Max(0f, deltaTime);

            TrySpawnPursuers();

            if (_elapsed >= _duration)
            {
                CompleteChannel();
            }
        }

        private void CompleteChannel()
        {
            _channeling = false;
            _elapsed = _duration;
            _completed = true;
            _interactionStarted = false;

            UnsubscribePlayerHealth();
            SetCurrentChannelingPoint(null);
            RaiseCompleted(this);

            RunOutcomeArbitrator arbitrator = RunOutcomeArbitrator.Active;
            if (arbitrator == null)
            {
                Debug.LogWarning("[ExtractionPoint] 读条完成但场景里没有 RunOutcomeArbitrator，无法结算本局：" + name);
                return;
            }

            if (arbitrator.TryFinishByExtraction(isQuickExtraction))
            {
                if (logChannel)
                {
                    Debug.Log("[ExtractionPoint] 撤离成功并已提交终局仲裁：" + name
                              + "（" + (isQuickExtraction ? "快速撤离" : "常规撤离") + "）。");
                }

                return;
            }

            // 仲裁拒绝（例如同一帧判定为真死亡 / 已结算）：复位，交给仲裁走结算，不做任何原地重开。
            _completed = false;
            _lastInterrupt = ExtractionInterruptReason.RunSettled;
            _blockedUntil = Time.unscaledTime + Mathf.Max(0.5f, restartCooldown);
            Debug.LogWarning("[ExtractionPoint] 终局仲裁拒绝本次撤离结算（本局可能已按更高优先级结局结算）：" + name);
        }

        private void TryAutoStartChannel()
        {
            if (requireInteractionToStart || _completed)
            {
                return;
            }

            if (!_playerInZone || _player == null)
            {
                return;
            }

            if (Time.unscaledTime < _blockedUntil)
            {
                return;
            }

            // 已被中断过一次时，除非开启自动重启，否则要求离开再进入（由 OnTriggerEnter2D 重新起读条）。
            if (!autoRestartAfterInterrupt && _lastInterrupt != ExtractionInterruptReason.None)
            {
                return;
            }

            if (_lastInterrupt == ExtractionInterruptReason.PlayerDead)
            {
                return;
            }

            if (IsRunSettled())
            {
                return;
            }

            StartChannel(_player, false);
        }

        // ───────────────────────────── 追击怪（永不回收） ─────────────────────────────

        private void TrySpawnPursuers()
        {
            if (!spawnPursuersDuringChannel)
            {
                return;
            }

            if (isQuickExtraction && !spawnPursuersOnQuickExtraction)
            {
                return;
            }

            if (maxPursuerWaves > 0 && _wavesSpawned >= maxPursuerWaves)
            {
                return;
            }

            if (_elapsed < _nextWaveAt)
            {
                return;
            }

            EnemySpawner spawner = ResolveSpawner();
            if (spawner == null)
            {
                return;
            }

            _wavesSpawned++;
            _nextWaveAt = _elapsed + Mathf.Max(0.5f, pursuerSpawnInterval);

            Transform chaseTarget = _player != null ? _player.transform : null;
            int count = Mathf.Max(1, pursuerWaveSize);

            // 注意（红线 2）：这里刷出的实例交给场景存活，绝不回收 / 销毁 / 重置。
            if (pursuerPrefab != null && pursuerSpawnPoints != null && pursuerSpawnPoints.Length > 0)
            {
                for (int i = 0; i < count; i++)
                {
                    Transform spawnPoint = pursuerSpawnPoints[i % pursuerSpawnPoints.Length];
                    if (spawnPoint == null)
                    {
                        continue;
                    }

                    GameObject instance = spawner.SpawnPrefabAt(pursuerPrefab, spawnPoint.position);
                    ForceChase(instance, chaseTarget);
                }
            }
            else if (pursuerPrefab != null)
            {
                spawner.SpawnPrefabWave(pursuerPrefab, count, chaseTarget);
            }
            else
            {
                spawner.SpawnWave(count, chaseTarget);
            }

            if (logChannel)
            {
                Debug.Log("[ExtractionPoint] 第 " + _wavesSpawned + " 波追击怪已刷出（目标="
                          + (chaseTarget != null ? chaseTarget.name : "<null>") + "）。");
            }
        }

        private static void ForceChase(GameObject instance, Transform target)
        {
            if (instance == null || target == null)
            {
                return;
            }

            EnemyBrain brain = instance.GetComponent<EnemyBrain>();
            if (brain == null)
            {
                brain = instance.GetComponentInChildren<EnemyBrain>();
            }

            if (brain != null)
            {
                brain.ForceChaseTarget(target);
            }
        }

        private EnemySpawner ResolveSpawner()
        {
            if (enemySpawner == null)
            {
                enemySpawner = FindObjectOfType<EnemySpawner>();
            }

            return enemySpawner;
        }

        // ───────────────────────────── 玩家 / 触发圈判定 ─────────────────────────────

        private void RefreshPlayerReference()
        {
            if (_player != null)
            {
                return;
            }

            if (Time.unscaledTime < _nextPlayerSearchTime)
            {
                return;
            }

            _nextPlayerSearchTime = Time.unscaledTime + PlayerSearchInterval;
            _player = FindObjectOfType<JoannaPlayer>();
            if (_player != null)
            {
                _playerHealth = _player.Health;
            }
        }

        /// <summary>周期兜底判定玩家是否在圈内（圆形按真实半径，其它形状按 OverlapPoint，最后退回半径）。</summary>
        private void RefreshZonePresence()
        {
            if (Time.unscaledTime < _nextPresenceCheckTime)
            {
                return;
            }

            _nextPresenceCheckTime = Time.unscaledTime + PresenceCheckInterval;

            if (_player == null)
            {
                _playerInZone = false;
                return;
            }

            Vector2 playerPosition = _player.transform.position;

            if (IsPointInsideZone(playerPosition))
            {
                _outsideChecks = 0;
                _playerInZone = true;
                return;
            }

            // 连续两次兜底判定都在圈外才认定离圈：避免单帧边界抖动误中断读条。
            // （真正出圈仍由 OnTriggerExit2D 第一帧立刻中断，这里只兜触发器没回调的漏配场景。）
            _outsideChecks++;
            if (_outsideChecks >= 2)
            {
                _playerInZone = false;
            }
        }

        /// <summary>
        /// 精确判定世界坐标是否在触发圈内：圆形碰撞体用「圆心 + 世界半径」，
        /// 避免用 AABB（bounds.Contains）把圆外斜角误判为圈内；其它形状优先 OverlapPoint。
        /// </summary>
        private bool IsPointInsideZone(Vector2 worldPosition)
        {
            if (_zoneCollider != null)
            {
                if (_zoneCollider is CircleCollider2D circle)
                {
                    float scale = Mathf.Max(
                        Mathf.Abs(circle.transform.lossyScale.x),
                        Mathf.Abs(circle.transform.lossyScale.y));
                    float worldRadius = Mathf.Max(0.01f, circle.radius * Mathf.Max(0.0001f, scale));
                    return Vector2.Distance(worldPosition, circle.bounds.center) <= worldRadius + ZoneTolerance;
                }

                return _zoneCollider.OverlapPoint(worldPosition);
            }

            float radius = Mathf.Max(0.1f, triggerRadius) + ZoneTolerance;
            return ((Vector2)transform.position - worldPosition).sqrMagnitude <= radius * radius;
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            JoannaPlayer player = ResolvePlayerFrom(other);
            if (player == null)
            {
                return;
            }

            if (_player == null)
            {
                _player = player;
                _playerHealth = player.Health;
            }
            else if (!ReferenceEquals(player, _player))
            {
                // 付程里只服务单主角，其它角色进入不改变状态。
                return;
            }

            bool wasInside = _playerInZone;
            _playerInZone = true;
            _outsideChecks = 0;

            if (!wasInside && logChannel)
            {
                Debug.Log("[ExtractionPoint] 玩家进入撤离圈：" + name);
            }

            // 常规撤离：踏入即起读条（不需要交互确认），进入后即可打开背包整理物品。
            if (!requireInteractionToStart && !_channeling && !_completed
                && Time.unscaledTime >= _blockedUntil && !IsRunSettled())
            {
                StartChannel(player, false);
            }
        }

        private void OnTriggerExit2D(Collider2D other)
        {
            JoannaPlayer player = ResolvePlayerFrom(other);
            if (player == null)
            {
                return;
            }

            if (_player != null && !ReferenceEquals(player, _player))
            {
                return;
            }

            _playerInZone = false;

            if (_channeling)
            {
                InterruptChannel(ExtractionInterruptReason.LeftZone);
            }
        }

        private static JoannaPlayer ResolvePlayerFrom(Collider2D other)
        {
            if (other == null)
            {
                return null;
            }

            return other.GetComponentInParent<JoannaPlayer>();
        }

        private void ResolveZoneCollider()
        {
            _zoneCollider = GetComponent<Collider2D>();

            if (_zoneCollider == null)
            {
                if (!autoCreateTriggerCollider)
                {
                    Debug.LogWarning("[ExtractionPoint] 没有 Collider2D 且关闭了自动创建触发器，"
                                     + "撤离圈将只按 triggerRadius 做距离判定：" + name);
                    return;
                }

                CircleCollider2D created = gameObject.AddComponent<CircleCollider2D>();
                created.radius = Mathf.Max(0.1f, triggerRadius);
                _zoneCollider = created;

                if (logChannel)
                {
                    Debug.Log("[ExtractionPoint] 自动补建圆形触发器（半径 " + created.radius + "）：" + name);
                }
            }

            _zoneCollider.isTrigger = true;

            if (!syncRadiusFromCollider)
            {
                return;
            }

            CircleCollider2D circle = _zoneCollider as CircleCollider2D;
            if (circle == null)
            {
                return;
            }

            float scale = Mathf.Max(Mathf.Abs(transform.lossyScale.x), Mathf.Abs(transform.lossyScale.y));
            float worldRadius = circle.radius * Mathf.Max(0.01f, scale);
            if (worldRadius > 0.01f)
            {
                triggerRadius = worldRadius;
            }
        }

        // ───────────────────────────── 玩家生命事件 ─────────────────────────────

        private void SubscribePlayerHealth()
        {
            if (_playerHealth == null || ReferenceEquals(_subscribedHealth, _playerHealth))
            {
                return;
            }

            UnsubscribePlayerHealth();
            _subscribedHealth = _playerHealth;
            _subscribedHealth.Damaged += HandlePlayerDamaged;
            _subscribedHealth.Died += HandlePlayerDied;
        }

        private void UnsubscribePlayerHealth()
        {
            if (_subscribedHealth == null)
            {
                return;
            }

            _subscribedHealth.Damaged -= HandlePlayerDamaged;
            _subscribedHealth.Died -= HandlePlayerDied;
            _subscribedHealth = null;
        }

        private void HandlePlayerDamaged(DamageInfo damage, int actualDamage)
        {
            if (!_channeling)
            {
                return;
            }

            // 默认配置：撤离圈内受击不打断读条（用户反馈 #3：被围攻时几乎无法完成撤离）。
            // 仍保留 Health.Damaged 订阅，便于勾选 interruptOnDamage 后恢复"受击即中断"。
            if (!interruptOnDamage)
            {
                return;
            }

            // 无敌帧 / 格挡等实际扣血为 0 的命中不算中断。
            if (actualDamage <= 0)
            {
                return;
            }

            InterruptChannel(ExtractionInterruptReason.Damaged);
        }

        private void HandlePlayerDied(DeathCause cause)
        {
            if (!_channeling)
            {
                return;
            }

            InterruptChannel(ExtractionInterruptReason.PlayerDead);
        }

        // ───────────────────────────── IInteractable ─────────────────────────────

        /// <summary>附近可交互物提示（F 键交互用）。</summary>
        public string InteractPrompt
        {
            get
            {
                string configured = isQuickExtraction ? quickInteractPrompt : normalInteractPrompt;
                if (!string.IsNullOrEmpty(configured))
                {
                    return configured;
                }

                return isQuickExtraction
                    ? ConfigUITexts.Extraction.PromptQuick
                    : ConfigUITexts.Extraction.PromptNormal;
            }
        }

        /// <summary>交互位置（玩家交互探测用）。</summary>
        public Vector2 InteractPosition { get { return transform.position; } }

        /// <summary>是否允许玩家发起交互（读条中 / 已完成 / 终局已结算 / 玩家不在圈内都不允许）。</summary>
        public bool CanInteract
        {
            get
            {
                if (_channeling || _completed)
                {
                    return false;
                }

                if (IsRunSettled())
                {
                    return false;
                }

                if (_playerHealth != null && _playerHealth.IsDead)
                {
                    return false;
                }

                return _playerInZone || IsPlayerWithinFallbackRange();
            }
        }

        /// <summary>交互读条时长（提示 UI 用；真正进度以本组件自驱读条为准）。</summary>
        public float InteractDuration
        {
            get { return _duration > 0f ? _duration : ResolveChannelDuration(_player); }
        }

        /// <summary>玩家按下 F：开始读条。</summary>
        public bool BeginInteract(GameObject interactor)
        {
            JoannaPlayer player = ResolvePlayerFrom(interactor);
            if (player == null)
            {
                player = _player;
            }

            if (player == null)
            {
                return false;
            }

            return StartChannel(player, true);
        }

        /// <summary>
        /// 交互帧推进：**不推进读条进度**（红线 1），只回报「本帧刚好读条完成」，
        /// 让 PlayerInteractor 能正常走完成回调。
        /// </summary>
        public bool TickInteract(float deltaTime)
        {
            if (_completed && !_interactionCompletedReported)
            {
                _interactionCompletedReported = true;
                return true;
            }

            return false;
        }

        /// <summary>交互被取消：只有交互发起的读条才跟着中断，自动读条不受移动影响。</summary>
        public void CancelInteract()
        {
            _interactionCompletedReported = false;

            if (_channeling && _interactionStarted)
            {
                InterruptChannel(ExtractionInterruptReason.Cancelled);
                return;
            }

            _interactionStarted = false;
        }

        // ───────────────────────────── IInteractionProgressSource ─────────────────────────────

        /// <summary>读条进度 0~1（供 PlayerInteractor 的提示 UI 读取）。</summary>
        public float InteractProgress { get { return ChannelProgress; } }

        /// <summary>是否正在读条。</summary>
        public bool IsInteracting { get { return _channeling; } }

        /// <summary>读条玩家。</summary>
        public GameObject Interactor { get { return _player != null ? _player.gameObject : null; } }

        // ───────────────────────────── 工具 ─────────────────────────────

        private static JoannaPlayer ResolvePlayerFrom(GameObject source)
        {
            if (source == null)
            {
                return null;
            }

            return source.GetComponentInParent<JoannaPlayer>();
        }

        private float ResolveChannelDuration(JoannaPlayer player)
        {
            float baseDuration = Mathf.Max(0.1f, baseChannelDuration);

            // 快速撤离使用独立短时长（默认 2s），且不受负重延长影响。
            if (isQuickExtraction)
            {
                return Mathf.Max(0.1f, quickChannelDuration);
            }

            if (!extendWhenOverweight)
            {
                return baseDuration;
            }

            if (ResolveWeightRatio(player) < overweightThreshold)
            {
                return baseDuration;
            }

            return Mathf.Max(baseDuration, overweightChannelDuration);
        }

        private static float ResolveWeightRatio(JoannaPlayer player)
        {
            if (player == null)
            {
                return 0f;
            }

            PlayerInventory inventory = player.Inventory;
            if (inventory != null)
            {
                return inventory.WeightRatio;
            }

            InventoryModel bag = player.Bag;
            return bag != null ? bag.WeightRatio : 0f;
        }

        private bool IsPlayerWithinFallbackRange()
        {
            if (_player == null)
            {
                return false;
            }

            return IsPointInsideZone(_player.transform.position);
        }

        private static bool IsRunSettled()
        {
            RunOutcomeArbitrator arbitrator = RunOutcomeArbitrator.Active;
            return arbitrator != null && arbitrator.IsSettled;
        }

        private static void SetCurrentChannelingPoint(ExtractionPoint point)
        {
            if (ReferenceEquals(CurrentChannelingPoint, point))
            {
                return;
            }

            CurrentChannelingPoint = point;

            try
            {
                ActiveChannelingChanged?.Invoke(point);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        private static void RaiseInterrupted(ExtractionPoint point, ExtractionInterruptReason reason)
        {
            try
            {
                ChannelInterrupted?.Invoke(point, reason);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        private static void RaiseCompleted(ExtractionPoint point)
        {
            try
            {
                ChannelCompleted?.Invoke(point);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        /// <summary>把中断原因转成中文短句（UI 红字 / 日志用）。</summary>
        public static string DescribeInterruptReason(ExtractionInterruptReason reason)
        {
            switch (reason)
            {
                case ExtractionInterruptReason.LeftZone:
                    return ConfigUITexts.Extraction.ReasonLeftZone;
                case ExtractionInterruptReason.Damaged:
                    return ConfigUITexts.Extraction.ReasonDamaged;
                case ExtractionInterruptReason.PlayerDead:
                    return ConfigUITexts.Extraction.ReasonPlayerDead;
                case ExtractionInterruptReason.Cancelled:
                    return "主动取消";
                case ExtractionInterruptReason.RunSettled:
                    return ConfigUITexts.Extraction.ReasonRunSettled;
                default:
                    return "无";
            }
        }

        /// <summary>距离指定位置最近的已启用撤离点（找不到返回 null）。</summary>
        public static ExtractionPoint FindNearest(Vector2 worldPosition)
        {
            TempPoints.Clear();

            ExtractionPoint best = null;
            float bestSqr = float.MaxValue;

            for (int i = 0; i < RegisteredPoints.Count; i++)
            {
                ExtractionPoint candidate = RegisteredPoints[i];
                if (candidate == null)
                {
                    continue;
                }

                TempPoints.Add(candidate);

                float sqr = ((Vector2)candidate.transform.position - worldPosition).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = candidate;
                }
            }

            TempPoints.Clear();
            return best;
        }
    }
}
