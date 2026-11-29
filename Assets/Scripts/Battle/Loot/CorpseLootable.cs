using System;
using System.Collections.Generic;
using Rouge.Battle.Combat;
using UnityEngine;

namespace Rouge.Battle.Loot
{
    /// <summary>
    /// ▸ 模块：CorpseLootable（敌人尸体搜刮）
    ///   是什么：挂在敌人实体上的尸体搜刮组件，复用容器的读条 / 声响规则（GDD：尸体搜刮需读条、有声响、可打断）。
    ///   谁调用：<see cref="Rouge.Battle.EnemySystem.EnemyDeath"/> 死亡淡出后调用 <see cref="PrepareCorpse"/>，
    ///           有战利品才保留尸体；取空或超时后由 EnemyDeath 把整只敌人归还对象池。
    ///   池兼容：<see cref="DeactivateCorpse"/> 会清空战利品与状态；EnemyDeath 的 ResetForSpawn / OnDisable 会调用它。
    ///   掉落池：本组件自带 <see cref="LootDropEntry"/> 表（精英 / 普通靠配表区分），不依赖配置资产的掉落池。
    /// </summary>
    [AddComponentMenu("Rouge/搜刮/敌人尸体搜刮")]
    [DisallowMultipleComponent]
    public sealed class CorpseLootable : MonoBehaviour, IInteractable, IInteractionProgressSource
    {
        [Header("配置（复用容器读条 / 声响规则）")]
        [SerializeField]
        [Tooltip("可复用容器配置资产的读条时长与声响半径；为空则用下面的本地数值。")]
        private LootContainerConfigSO config;

        [SerializeField]
        [Tooltip("勾选后读条时长 / 声响半径取配置资产的值。")]
        private bool useConfigValues = true;

        [SerializeField, Min(0f)]
        [Tooltip("尸体搜刮读条时长（秒），配置资产为空时生效。")]
        private float channelDuration = 1.2f;

        [SerializeField, Min(0f)]
        [Tooltip("尸体搜刮声响半径（米）。")]
        private float rippleRadius = 4f;

        [SerializeField, Min(0.05f)]
        [Tooltip("读条期间波纹重复间隔（秒）。")]
        private float rippleInterval = 0.55f;

        [Header("掉落池（每具尸体随机滚）")]
        [SerializeField, Min(0)]
        private int minRolls = 1;

        [SerializeField, Min(0)]
        private int maxRolls = 2;

        [SerializeField, Min(0)]
        [Tooltip("同一物品合并上限；0 = 不限。")]
        private int maxStackPerItem = 3;

        [SerializeField]
        [Tooltip("权重掉落池（为空则这具尸体没有战利品，EnemyDeath 会按普通死亡流程直接回池）。")]
        private LootDropEntry[] lootTable = new LootDropEntry[0];

        [Header("拾取方式")]
        [SerializeField]
        [Tooltip("搜刮完成后是否自动塞进交互者背包。")]
        private bool autoCollectOnLoot = true;

        [SerializeField]
        [Tooltip("不塞背包，改为把战利品弹到地面（由 WorldLootItem 承载）。")]
        private bool dropToWorldOnLoot;

        [SerializeField]
        [Tooltip("弹到地面时使用的掉落物预制体（必须挂 WorldLootItem）。")]
        private GameObject worldLootPrefab;

        [SerializeField, Min(0f)]
        private float scatterRadius = 0.35f;

        [Header("表现")]
        [SerializeField]
        [Tooltip("波纹预制体；留空则运行时程序化生成圆环。")]
        private SoundRipple ripplePrefab;

        [SerializeField]
        private Animator animator;

        [SerializeField]
        [Tooltip("Animator 布尔参数：已被搜刮过 / 已取空。")]
        private string lootedAnimatorBool = "Looted";

        [SerializeField]
        [Tooltip("Animator 布尔参数：正在搜刮读条。")]
        private string searchAnimatorBool = "isLooting";

        [SerializeField]
        [Tooltip("有战利品时显示的小提示物（可选）。")]
        private GameObject lootMarker;

        [SerializeField]
        [Tooltip("已取空时显示的提示物（可选）。")]
        private GameObject emptyMarker;

        [SerializeField]
        [Tooltip("尸体搜刮用的碰撞体（建议单独挂一个 Trigger）；未配置时 T3 可改用 LootInteractables 注册表查找。")]
        private Collider2D interactionCollider;

        private readonly List<LootStack> _contents = new List<LootStack>();
        private InteractionChannel _channel;
        private bool _active;
        private bool _lootGenerated;
        private bool _looted;
        private bool _depleted;
        private float _rippleTimer;
        private DeathCause _lastDeathCause;

        /// <summary>尸体当前是否处于"可搜刮"状态。</summary>
        public bool IsActive
        {
            get { return _active; }
        }

        /// <summary>是否已取空。</summary>
        public bool IsDepleted
        {
            get { return _depleted; }
        }

        /// <summary>是否还有战利品。</summary>
        public bool HasLoot
        {
            get { return _active && _contents.Count > 0; }
        }

        /// <summary>是否已经搜刮过至少一次。</summary>
        public bool IsLooted
        {
            get { return _looted; }
        }

        /// <summary>死因（预留给"腐化死亡掉特殊物品"等规则）。</summary>
        public DeathCause LastDeathCause
        {
            get { return _lastDeathCause; }
        }

        /// <summary>剩余战利品。</summary>
        public IReadOnlyList<LootStack> Contents
        {
            get { return _contents; }
        }

        /// <summary>剩余物品总件数。</summary>
        public int TotalItemCount
        {
            get
            {
                int total = 0;
                for (int i = 0; i < _contents.Count; i++)
                {
                    total += _contents[i].Count;
                }

                return total;
            }
        }

        /// <summary>交互提示。</summary>
        public string InteractPrompt
        {
            get
            {
                if (!CanInteract)
                {
                    return string.Empty;
                }

                return _looted ? "按 F 搜索尸体" : "按 F 搜刮尸体";
            }
        }

        /// <summary>交互判定坐标。</summary>
        public Vector2 InteractPosition
        {
            get { return transform.position; }
        }

        /// <summary>是否可交互（已激活、未取空、还有东西）。</summary>
        public bool CanInteract
        {
            get { return _active && !_depleted && _contents.Count > 0; }
        }

        /// <summary>读条时长（秒）。</summary>
        public float InteractDuration
        {
            get
            {
                if (useConfigValues && config != null)
                {
                    return config.ChannelDuration;
                }

                return Mathf.Max(0f, channelDuration);
            }
        }

        /// <summary>读条进度 0~1。</summary>
        public float InteractProgress
        {
            get { return _channel != null ? _channel.Progress : 0f; }
        }

        /// <summary>是否正在读条。</summary>
        public bool IsInteracting
        {
            get { return _channel != null && _channel.IsRunning; }
        }

        /// <summary>当前交互者。</summary>
        public GameObject Interactor
        {
            get { return _channel != null ? _channel.Interactor : null; }
        }

        /// <summary>完成一次搜刮（参数为尸体；仍有剩余时可能再次触发）。</summary>
        public event Action<CorpseLootable> Looted;

        /// <summary>彻底取空（EnemyDeath 监听它来决定何时回池）。</summary>
        public event Action<CorpseLootable> Depleted;

        /// <summary>战利品变化。</summary>
        public event Action<CorpseLootable> LootChanged;

        /// <summary>开始读条。</summary>
        public event Action<CorpseLootable> InteractionStarted;

        /// <summary>读条被打断。</summary>
        public event Action<CorpseLootable> InteractionCanceled;

        private void Awake()
        {
            EnsureChannel();
            ApplyVisualState();
        }

        private void OnEnable()
        {
            LootInteractables.Register(this);
            ApplyVisualState();
        }

        private void OnDisable()
        {
            LootInteractables.Unregister(this);

            if (_channel != null)
            {
                _channel.Cancel("禁用");
            }

            SetSearchFeedback(false);
        }

        /// <summary>
        /// 死亡后由 <see cref="Rouge.Battle.EnemySystem.EnemyDeath"/> 调用：重置并滚动战利品。
        /// </summary>
        /// <returns>是否有战利品（false 时 EnemyDeath 走普通淡出回池流程）。</returns>
        public bool PrepareCorpse(DeathCause cause)
        {
            DeactivateCorpse();

            _active = true;
            _lastDeathCause = cause;
            EnsureLootGenerated();
            ApplyVisualState();
            return _contents.Count > 0;
        }

        /// <summary>回收 / 回池前复位（EnemyDeath 的 ResetForSpawn 与 OnDisable 会调用）。</summary>
        public void DeactivateCorpse()
        {
            if (_channel != null)
            {
                _channel.Cancel("回收");
            }

            _contents.Clear();
            _active = false;
            _lootGenerated = false;
            _looted = false;
            _depleted = false;
            _rippleTimer = 0f;
            SetSearchFeedback(false);
            ApplyVisualState();
        }

        /// <summary>强制取空（例如尸体超时回收）。</summary>
        public void ForceDeplete()
        {
            if (!_active)
            {
                return;
            }

            _contents.Clear();
            Deplete();
        }

        /// <summary>开始搜刮读条。</summary>
        public bool BeginInteract(GameObject interactor)
        {
            if (!CanInteract || interactor == null)
            {
                return false;
            }

            EnsureChannel();
            _channel.Duration = InteractDuration;
            if (!_channel.Begin(interactor))
            {
                return false;
            }

            _rippleTimer = 0f;
            SetSearchFeedback(true);
            InteractionStarted?.Invoke(this);
            EmitRipple();
            _rippleTimer = RippleInterval;
            return true;
        }

        /// <summary>推进读条。</summary>
        public bool TickInteract(float deltaTime)
        {
            if (_channel == null)
            {
                return false;
            }

            GameObject interactor = _channel.Interactor;
            InteractTickResult result = _channel.Tick(deltaTime);
            switch (result)
            {
                case InteractTickResult.Running:
                    _rippleTimer -= Mathf.Max(0f, deltaTime);
                    if (_rippleTimer <= 0f)
                    {
                        EmitRipple();
                        _rippleTimer = RippleInterval;
                    }

                    return false;

                case InteractTickResult.Completed:
                    CompleteLooting(interactor);
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>取消读条。</summary>
        public void CancelInteract()
        {
            if (_channel != null)
            {
                _channel.Cancel("主动取消");
            }

            SetSearchFeedback(false);
        }

        private void CompleteLooting(GameObject interactor)
        {
            SetSearchFeedback(false);
            _looted = true;

            float burstMultiplier = config != null ? config.BurstRippleRadiusMultiplier : 1.15f;
            EmitRipple(burstMultiplier);

            if (dropToWorldOnLoot)
            {
                List<LootStack> snapshot = new List<LootStack>(_contents);
                _contents.Clear();
                LootChanged?.Invoke(this);
                ScatterLoot(snapshot);
            }
            else if (autoCollectOnLoot)
            {
                ILootCollector collector = LootInteractorUtility.FindCollector(interactor);
                if (collector != null)
                {
                    int before = TotalItemCount;
                    LootInteractorUtility.PushStacks(_contents, collector);
                    if (TotalItemCount != before)
                    {
                        LootChanged?.Invoke(this);
                    }
                }
            }

            ApplyVisualState();
            Looted?.Invoke(this);

            if (_contents.Count == 0)
            {
                Deplete();
            }
        }

        private void EnsureChannel()
        {
            if (_channel != null)
            {
                return;
            }

            _channel = new InteractionChannel(this, 0.14f);
            _channel.Canceled += OnChannelCanceled;
        }

        private void OnChannelCanceled(string reason)
        {
            SetSearchFeedback(false);
            InteractionCanceled?.Invoke(this);
        }

        private void EnsureLootGenerated()
        {
            if (_lootGenerated)
            {
                return;
            }

            _lootGenerated = true;
            int lo = Mathf.Max(0, Mathf.Min(minRolls, maxRolls));
            int hi = Mathf.Max(minRolls, maxRolls);
            int rolls = UnityEngine.Random.Range(lo, hi + 1);
            LootDropTableUtility.Roll(lootTable, rolls, _contents, maxStackPerItem);
            LootChanged?.Invoke(this);
        }

        private void Deplete()
        {
            if (_depleted)
            {
                return;
            }

            _depleted = true;
            ApplyVisualState();
            Depleted?.Invoke(this);
        }

        private void ScatterLoot(List<LootStack> stacks)
        {
            if (stacks == null || stacks.Count == 0)
            {
                return;
            }

            if (worldLootPrefab == null)
            {
                Debug.LogWarning("[CorpseLootable] " + name + " 勾选了弹到地面但没有配置 worldLootPrefab，战利品已丢弃。");
                return;
            }

            Transform parent = transform.parent;
            for (int i = 0; i < stacks.Count; i++)
            {
                LootStack stack = stacks[i];
                if (stack.IsEmpty)
                {
                    continue;
                }

                Vector2 offset = UnityEngine.Random.insideUnitCircle * Mathf.Max(0f, scatterRadius);
                Vector3 position = transform.position + new Vector3(offset.x, offset.y, 0f);
                WorldLootItem.Spawn(worldLootPrefab, stack.Item, stack.Count, position, parent);
            }
        }

        private float RippleInterval
        {
            get { return Mathf.Max(0.05f, rippleInterval); }
        }

        private void EmitRipple(float radiusMultiplier = 1f)
        {
            float baseRadius = useConfigValues && config != null
                ? config.RippleRadius
                : Mathf.Max(0f, rippleRadius);
            float radius = baseRadius * Mathf.Max(0f, radiusMultiplier);
            if (radius <= 0.01f)
            {
                return;
            }

            SoundRipple.Emit(ripplePrefab, transform.position, radius, transform.parent);
        }

        private void SetSearchFeedback(bool active)
        {
            SetAnimatorBool(searchAnimatorBool, active);
        }

        private void ApplyVisualState()
        {
            if (lootMarker != null)
            {
                lootMarker.SetActive(_active && !_depleted && _contents.Count > 0);
            }

            if (emptyMarker != null)
            {
                emptyMarker.SetActive(_active && _depleted);
            }

            if (interactionCollider != null)
            {
                interactionCollider.enabled = _active && !_depleted && _contents.Count > 0;
            }

            SetAnimatorBool(lootedAnimatorBool, _looted || _depleted);
        }

        private void SetAnimatorBool(string parameterName, bool value)
        {
            if (animator == null || string.IsNullOrEmpty(parameterName))
            {
                return;
            }

            AnimatorControllerParameter[] parameters = animator.parameters;
            for (int i = 0; i < parameters.Length; i++)
            {
                if (parameters[i].type == AnimatorControllerParameterType.Bool && parameters[i].name == parameterName)
                {
                    animator.SetBool(parameterName, value);
                    return;
                }
            }
        }
    }
}
