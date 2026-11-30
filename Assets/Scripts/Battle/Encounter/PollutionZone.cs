using System;
using System.Collections.Generic;
using Rouge.Battle.Player;
using Rouge.Battle.Run;
using UnityEngine;

namespace Rouge.Battle.Encounter
{
    /// <summary>
    /// ▸ 模块：PollutionZone（污染带）
    ///   是什么：2D 触发区域 + 区域标记。默认不再按秒叠加腐化 / 理智（两个 per-tick 均为 0 时
    ///           整个计时与结算逻辑直接跳过），只保留进入 / 离开事件、可视化与 30/60/85 阈值侵蚀。
    ///           旧版「每 1.5s 腐化 +2、理智 -3」仅为历史默认值，用户从未要求该规则。
    ///
    ///   与 <see cref="RunAxesController"/> 的关系：只调用 AddCorruption / AddSanity，
    ///   终局判定（腐化满 = 篡夺、理智 0 = 疯狂）全部交给 RunOutcomeArbitrator，本组件不写结算逻辑。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PollutionZone : MonoBehaviour
    {
        // ───────────────────────────── 静态入口 ─────────────────────────────

        private static readonly List<PollutionZone> RegisteredZones = new List<PollutionZone>(4);

        /// <summary>场上已启用的污染带（只读；UI / 调试面板用）。</summary>
        public static IReadOnlyList<PollutionZone> ActiveZones { get { return RegisteredZones; } }

        /// <summary>玩家进入 / 离开某条污染带（污染带, 是否进入）。</summary>
        public static event Action<PollutionZone, bool> PlayerInsideChanged;

        // ───────────────────────────── 序列化配置 ─────────────────────────────

        [Header("触发区")]
        [Tooltip("污染带触发区（留空则用本物体上的 Collider2D）。必须是 Trigger。")]
        [SerializeField] private Collider2D zoneTrigger;

        [Header("累积规则")]
        [Tooltip("结算间隔（秒）。")]
        [SerializeField] private float tickInterval = 1.5f;

        [Tooltip("每个间隔叠加的腐化值（0 = 这条污染带不涨腐化；默认 0 = 关闭按秒累积）。")]
        [SerializeField] private int corruptionPerTick = 0;

        [Tooltip("每个间隔的理智变化（0 = 不扣理智；默认 0 = 关闭按秒累积）。")]
        [SerializeField] private int sanityPerTick = 0;

        [Tooltip("进入瞬间立刻结算一次（勾选 = 踩上去就有伤害感）。")]
        [SerializeField] private bool applyOnEnter = true;

        [Tooltip("玩家离开后重新进入时是否重置间隔计时（勾选 = 每次都从满间隔重新数）。")]
        [SerializeField] private bool resetTimerOnExit = true;

        [Header("提示")]
        [Tooltip("进入时在 Console 打印一条提示（可关闭）。")]
        [SerializeField] private bool logEnter = true;

        // ───────────────────────────── 运行期状态 ─────────────────────────────

        private const float PresenceCheckInterval = 0.2f;
        private const float PlayerSearchInterval = 1f;
        private const float ZoneTolerance = 0.2f;

        private JoannaPlayer _player;
        private bool _playerInside;
        private float _tickTimer;
        private float _insideElapsed;
        private float _nextPresenceCheckTime;
        private float _nextPlayerSearchTime;
        private int _tickCount;

        // ───────────────────────────── 公开只读状态 ─────────────────────────────

        /// <summary>玩家当前是否在污染带内（调试 / UI 查询用）。</summary>
        public bool IsPlayerInside { get { return _playerInside; } }

        /// <summary>已结算的间隔数。</summary>
        public int TickCount { get { return _tickCount; } }

        /// <summary>本次停留已持续时长（秒）。</summary>
        public float InsideElapsed { get { return _insideElapsed; } }

        /// <summary>距离下一次结算还剩多少秒。</summary>
        public float NextTickRemaining { get { return Mathf.Max(0f, tickInterval - _tickTimer); } }

        /// <summary>单个间隔的腐化增量。</summary>
        public int CorruptionPerTick { get { return corruptionPerTick; } }

        /// <summary>单个间隔的理智增量。</summary>
        public int SanityPerTick { get { return sanityPerTick; } }

        /// <summary>
        /// 是否配置了「按间隔增减双轴」。两个值都为 0 时 Update / 进区结算完全跳过，
        /// 避免空转计时、误弹提示或无意中写出「污染区每秒扣血」的旧规则。
        /// </summary>
        public bool HasPassiveAxisChange { get { return corruptionPerTick != 0 || sanityPerTick != 0; } }

        // ───────────────────────────── 生命周期 ─────────────────────────────

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsOnDomainReload()
        {
            RegisteredZones.Clear();
            PlayerInsideChanged = null;
        }

        private void Awake()
        {
            if (zoneTrigger == null)
            {
                zoneTrigger = GetComponent<Collider2D>();
            }

            if (zoneTrigger != null)
            {
                zoneTrigger.isTrigger = true;
            }
            else
            {
                Debug.LogWarning("[PollutionZone] 没有配置触发区（zoneTrigger / 自物体 Collider2D），"
                                 + "将只按物体位置做距离兜底判定：" + name);
            }
        }

        private void OnEnable()
        {
            if (!RegisteredZones.Contains(this))
            {
                RegisteredZones.Add(this);
            }
        }

        private void OnDisable()
        {
            RegisteredZones.Remove(this);

            if (_playerInside)
            {
                _playerInside = false;
                RaiseInsideChanged(this, false);
            }
        }

        private void OnValidate()
        {
            tickInterval = Mathf.Max(0.05f, tickInterval);
        }

        private void Update()
        {
            RefreshPlayerReference();
            RefreshPresence();

            if (!_playerInside)
            {
                return;
            }

            // 未配置 per-tick 增减时直接跳过：不累加计时、不弹提示、不调 AddCorruption/AddSanity。
            if (!HasPassiveAxisChange)
            {
                _tickTimer = 0f;
                return;
            }

            // 终局已结算（真死亡 / 疯狂 / 篡夺 / 撤离）后不再叠加双轴数值。
            if (IsRunSettled())
            {
                return;
            }

            RunAxesController axes = ResolveAxes();
            if (axes == null)
            {
                return;
            }

            _insideElapsed += Time.deltaTime;
            _tickTimer += Time.deltaTime;

            while (_tickTimer >= tickInterval)
            {
                _tickTimer -= tickInterval;
                ApplyTick(axes);
            }
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            if (other == null)
            {
                return;
            }

            JoannaPlayer player = other.GetComponentInParent<JoannaPlayer>();
            if (player == null)
            {
                return;
            }

            SetInside(player, true);
        }

        private void OnTriggerExit2D(Collider2D other)
        {
            if (other == null)
            {
                return;
            }

            JoannaPlayer player = other.GetComponentInParent<JoannaPlayer>();
            if (player == null)
            {
                return;
            }

            if (_player != null && !ReferenceEquals(player, _player))
            {
                return;
            }

            SetInside(player, false);
        }

        // ───────────────────────────── 累积逻辑 ─────────────────────────────

        private static bool IsRunSettled()
        {
            RunOutcomeArbitrator arbitrator = RunOutcomeArbitrator.Active;
            return arbitrator != null && arbitrator.IsSettled;
        }

        private void ApplyTick(RunAxesController axes)
        {
            if (!HasPassiveAxisChange)
            {
                return;
            }

            _tickCount++;

            if (corruptionPerTick != 0)
            {
                axes.AddCorruption(corruptionPerTick);
            }

            if (sanityPerTick != 0)
            {
                axes.AddSanity(sanityPerTick);
            }
        }

        private void SetInside(JoannaPlayer player, bool inside)
        {
            if (inside)
            {
                if (_playerInside)
                {
                    return;
                }

                _player = player;
                _playerInside = true;
                _insideElapsed = 0f;
                _tickCount = 0;
                _tickTimer = resetTimerOnExit ? 0f : _tickTimer;

                if (logEnter)
                {
                    if (HasPassiveAxisChange)
                    {
                        Debug.Log("[PollutionZone] 玩家进入污染带：" + name
                                  + "（每 " + tickInterval.ToString("0.0") + "s 腐化 "
                                  + corruptionPerTick + "，理智 " + sanityPerTick + "）。");
                    }
                    else
                    {
                        Debug.Log("[PollutionZone] 玩家进入污染带：" + name + "（不按秒增减双轴）。");
                    }
                }

                if (applyOnEnter && HasPassiveAxisChange && !IsRunSettled())
                {
                    RunAxesController axes = ResolveAxes();
                    if (axes != null)
                    {
                        ApplyTick(axes);
                        _tickTimer = 0f;
                    }
                }

                RaiseInsideChanged(this, true);
                return;
            }

            if (!_playerInside)
            {
                return;
            }

            _playerInside = false;
            _insideElapsed = 0f;

            if (resetTimerOnExit)
            {
                _tickTimer = 0f;
            }

            RaiseInsideChanged(this, false);
        }

        // ───────────────────────────── 玩家 / 触发判定 ─────────────────────────────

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
        }

        /// <summary>周期兜底判定（圆形按真实半径，其它形状按 OverlapPoint，最后退回物体半径）。</summary>
        private void RefreshPresence()
        {
            if (Time.unscaledTime < _nextPresenceCheckTime)
            {
                return;
            }

            _nextPresenceCheckTime = Time.unscaledTime + PresenceCheckInterval;

            if (_player == null)
            {
                return;
            }

            bool inside = IsPointInsideZone(_player.transform.position);

            if (inside && !_playerInside)
            {
                SetInside(_player, true);
            }
            else if (!inside && _playerInside)
            {
                SetInside(_player, false);
            }
        }

        /// <summary>
        /// 精确判定世界坐标是否在污染区内：圆形碰撞体用「圆心 + 世界半径」，
        /// 避免 AABB（bounds.Contains）把圆外斜角误判为圈内导致圈外持续吃污染；
        /// 其它形状优先 OverlapPoint，最后才退回物体位置半径。
        /// </summary>
        private bool IsPointInsideZone(Vector2 worldPosition)
        {
            if (zoneTrigger != null)
            {
                if (zoneTrigger is CircleCollider2D circle)
                {
                    float scale = Mathf.Max(
                        Mathf.Abs(circle.transform.lossyScale.x),
                        Mathf.Abs(circle.transform.lossyScale.y));
                    float worldRadius = Mathf.Max(0.01f, circle.radius * Mathf.Max(0.0001f, scale));
                    return Vector2.Distance(worldPosition, circle.bounds.center) <= worldRadius + ZoneTolerance;
                }

                return zoneTrigger.OverlapPoint(worldPosition);
            }

            float radius = 1.5f + ZoneTolerance;
            return ((Vector2)transform.position - worldPosition).sqrMagnitude <= radius * radius;
        }

        private RunAxesController ResolveAxes()
        {
            return RunAxesController.Active;
        }

        private static void RaiseInsideChanged(PollutionZone zone, bool inside)
        {
            try
            {
                PlayerInsideChanged?.Invoke(zone, inside);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        /// <summary>场景构建器 / 测试用：绑定触发区与数值。</summary>
        public void Configure(Collider2D trigger, float interval, int corruption, int sanity)
        {
            zoneTrigger = trigger;
            tickInterval = Mathf.Max(0.05f, interval);
            corruptionPerTick = corruption;
            sanityPerTick = sanity;

            if (zoneTrigger != null)
            {
                zoneTrigger.isTrigger = true;
            }
        }
    }
}
