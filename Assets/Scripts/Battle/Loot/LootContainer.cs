using System;
using System.Collections.Generic;
using Rouge.Battle.Combat;
using Rouge.Core.Data;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Rouge.Battle.Loot
{
    /// <summary>
    /// 容器持久化状态（只记录"开过没 / 碎没碎"，对应 GDD"取空或本局结束不再再生"）。
    /// 导出 / 恢复由 T0 的存档系统按 <see cref="containerId"/> 匹配。
    /// </summary>
    [Serializable]
    public struct LootContainerState
    {
        /// <summary>容器稳定 ID。</summary>
        public string containerId;

        /// <summary>是否已被打开（开过即保留可拾取状态）。</summary>
        public bool opened;

        /// <summary>是否已被攻击破坏。</summary>
        public bool destroyed;

        /// <summary>构造状态。</summary>
        public LootContainerState(string containerId, bool opened, bool destroyed)
        {
            this.containerId = containerId;
            this.opened = opened;
            this.destroyed = destroyed;
        }

        /// <summary>是否是一条有效记录。</summary>
        public bool IsValid
        {
            get { return !string.IsNullOrEmpty(containerId); }
        }
    }

    /// <summary>
    /// ▸ 模块：LootContainer（搜刮容器）
    ///   是什么：普通 / 隐藏（预留上锁 / 守卫锁）容器的统一实现，同时实现
    ///           <see cref="IInteractable"/>（读条搜刮）与 <see cref="IDamageable"/>（可被攻击破坏）。
    ///   读条：时长取 <see cref="LootContainerConfigSO.ChannelDuration"/>；
    ///         完成 → 切"开盖"表现 + 广播 <see cref="SoundRipple"/> + 把战利品推给交互者背包（可关）。
    ///   打断：受击 / 位移超容差 / 主动取消都会中断读条，不消耗任何资源（战利品在开盖完成时才结算）。
    ///   破坏：仅普通容器与已显形隐藏容器可被破坏；破坏后按损毁率逐件过滤，幸存物品生成地面
    ///         <see cref="WorldLootItem"/> 散落。
    ///   隐藏：<see cref="SetRevealedBySanity"/> / <see cref="ApplySanityValue"/> 由 T3/T5 的理智来源驱动；
    ///         未显形不可见 / 不可交互 / 不可被盲打；读条中理智回升会重新隐去并打断读条。
    ///   持久化：<see cref="ExportState"/> / <see cref="TryApplyState"/> 只导出 ID 与 opened/destroyed。
    /// </summary>
    [AddComponentMenu("Rouge/搜刮/搜刮容器")]
    [DisallowMultipleComponent]
    public sealed class LootContainer : MonoBehaviour, IInteractable, IInteractionProgressSource, IDamageable
    {
        [Header("配置")]
        [SerializeField]
        [Tooltip("容器配置资产（读条 / 声响 / 掉落池 / 理智阈值）。为空时用容器分级默认值。")]
        private LootContainerConfigSO config;

        [SerializeField]
        [Tooltip("勾选后忽略配置资产里的分级，改用下面单独指定的分级（一个配置复用给多种容器时用）。")]
        private bool overrideContainerType;

        [SerializeField]
        [Tooltip("单独指定的容器分级。")]
        private ContainerType containerTypeOverride = ContainerType.Normal;

        [SerializeField]
        [Tooltip("稳定唯一 ID（留空则按\"场景名 + 坐标\"自动生成，建议 T5 手动指定）。")]
        private string containerId = string.Empty;

        [SerializeField]
        [Tooltip("开盖后是否自动把战利品塞给交互者背包（关闭则交给 T4 的双栏 UI）。")]
        private bool autoCollectOnOpen = true;

        [Header("掉落与散落")]
        [SerializeField]
        [Tooltip("破坏后散落的地面掉落物预制体（必须挂 WorldLootItem）。")]
        private GameObject worldLootPrefab;

        [SerializeField]
        [Tooltip("散落起点；留空用容器自身位置。")]
        private Transform lootDropOrigin;

        [SerializeField, Min(0f)]
        [Tooltip("散落半径（米）。")]
        private float scatterRadius = 0.45f;

        [Header("表现：开盖 / 破坏")]
        [SerializeField]
        private SpriteRenderer bodyRenderer;

        [SerializeField]
        [Tooltip("未开盖 Sprite（留空则不改）。")]
        private Sprite closedSprite;

        [SerializeField]
        [Tooltip("已开盖 Sprite。")]
        private Sprite openedSprite;

        [SerializeField]
        [Tooltip("已被破坏 Sprite。")]
        private Sprite destroyedSprite;

        [SerializeField]
        [Tooltip("未开盖的整套视觉根（可选，与 bodyRenderer 二选一）。")]
        private GameObject closedVisual;

        [SerializeField]
        [Tooltip("已开盖的整套视觉根（可选）。")]
        private GameObject openedVisual;

        [SerializeField]
        [Tooltip("已破坏的整套视觉根（可选）。")]
        private GameObject destroyedVisual;

        [SerializeField]
        private Animator animator;

        [SerializeField]
        [Tooltip("Animator 布尔参数名：已开盖。不存在时自动跳过，不报错。")]
        private string openedAnimatorBool = "Opened";

        [SerializeField]
        [Tooltip("Animator 布尔参数名：已破坏。")]
        private string destroyedAnimatorBool = "Destroyed";

        [SerializeField]
        [Tooltip("Animator 触发器名：开盖瞬间。")]
        private string openAnimatorTrigger = "Open";

        [SerializeField]
        [Tooltip("Animator 触发器名：破坏瞬间。")]
        private string breakAnimatorTrigger = "Break";

        [SerializeField]
        [Tooltip("读条期间显示的提示物（可选，例如一圈高亮 / 进度条占位）。")]
        private GameObject channelIndicator;

        [SerializeField]
        [Tooltip("Animator 布尔参数名：正在读条。")]
        private string channelAnimatorBool = "isLooting";

        [Header("表现：声响波纹")]
        [SerializeField]
        [Tooltip("波纹预制体（挂 SoundRipple）；留空则运行时程序化生成一圈圆环。")]
        private SoundRipple ripplePrefab;

        [Header("碰撞")]
        [SerializeField]
        [Tooltip("交互 / 被攻击用的碰撞体；隐藏或破坏后会被禁用（实体阻挡碰撞请另挂）。")]
        private Collider2D interactionCollider;

        [Header("测试定制（仅 battle_test 使用，正式场景保持默认关）")]
        [SerializeField]
        [Tooltip("启用后不再按 config 随机掉落，而是直接把 fixedLoot 中的非空堆作为内容物。")]
        private bool useFixedLoot;

        [SerializeField]
        [Tooltip("固定内容物；useFixedLoot 为 true 时生效，空堆会被忽略。")]
        private LootStack[] fixedLoot = new LootStack[0];

        [SerializeField]
        [Tooltip("启用后读条时长改用 channelDurationOverride，不再读 config.ChannelDuration。")]
        private bool overrideChannelDuration;

        [SerializeField, Min(0f)]
        [Tooltip("读条时长覆盖值（秒）。")]
        private float channelDurationOverride = 0.3f;

        private readonly List<LootStack> _contents = new List<LootStack>();

        /// <summary>场景内已启用的容器（理智显隐驱动等按需遍历；不参与交互寻址）。</summary>
        private static readonly List<LootContainer> RegisteredContainers = new List<LootContainer>(32);

        /// <summary>全场景容器只读视图（只含已启用对象）。</summary>
        public static IReadOnlyList<LootContainer> All
        {
            get { return RegisteredContainers; }
        }

        /// <summary>关闭域重载选项时的静态清场，避免上一局残留引用。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsOnDomainReload()
        {
            RegisteredContainers.Clear();
        }

        private InteractionChannel _channel;
        private int _breakHp;
        private int _breakHpMax;
        private bool _lootGenerated;
        private bool _isOpened;
        private bool _isDestroyed;
        private bool _isRevealed = true;
        private float _rippleTimer;
        private int _lockpicksAvailable;
        private bool _guardAlive;

        /// <summary>稳定 ID（Awake 自动补齐）。</summary>
        public string ContainerId
        {
            get
            {
                EnsureContainerId();
                return containerId;
            }
        }

        /// <summary>容器分级。</summary>
        public ContainerType Type
        {
            get
            {
                if (overrideContainerType)
                {
                    return containerTypeOverride;
                }

                return config != null ? config.Type : ContainerType.Normal;
            }
        }

        /// <summary>配置资产（可能为 null）。</summary>
        public LootContainerConfigSO Config
        {
            get { return config; }
        }

        /// <summary>是否已开盖。</summary>
        public bool IsOpened
        {
            get { return _isOpened; }
        }

        /// <summary>是否已被破坏。</summary>
        public bool IsDestroyed
        {
            get { return _isDestroyed; }
        }

        /// <summary>隐藏容器当前是否已显形（非隐藏容器恒为 true）。</summary>
        public bool IsRevealed
        {
            get { return _isRevealed; }
        }

        /// <summary>是否为空容器（未生成战利品时按"非空"处理，避免误判）。</summary>
        public bool IsEmpty
        {
            get { return _lootGenerated && _contents.Count == 0; }
        }

        /// <summary>累计承受伤害（调试 / UI 用）。</summary>
        public int BreakHp
        {
            get { return _breakHp; }
        }

        /// <summary>破坏所需累计伤害。</summary>
        public int BreakHpMax
        {
            get { return _breakHpMax; }
        }

        /// <summary>剩余战利品（只读，T4 双栏 UI 直接遍历）。</summary>
        public IReadOnlyList<LootStack> Contents
        {
            get { return _contents; }
        }

        /// <summary>剩余堆数。</summary>
        public int StackCount
        {
            get { return _contents.Count; }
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

                if (_isOpened)
                {
                    return config != null ? config.OpenedPrompt : ConfigUITexts.Loot.PromptView;
                }

                if (Type == ContainerType.Locked && _lockpicksAvailable > 0)
                {
                    return ConfigUITexts.Loot.PromptLockpick;
                }

                return config != null
                    ? config.InteractPrompt
                    : UIText.Format(ConfigUITexts.Loot.PromptPrefix, ContainerTypeDefaults.GetInteractVerb(Type));
            }
        }

        /// <summary>交互判定坐标。</summary>
        public Vector2 InteractPosition
        {
            get { return transform.position; }
        }

        /// <summary>当前是否可交互。</summary>
        public bool CanInteract
        {
            get
            {
                if (_isDestroyed)
                {
                    return false;
                }

                if (Type == ContainerType.Hidden && !_isRevealed && !_isOpened)
                {
                    return false;
                }

                if (Type == ContainerType.Locked && !_isOpened && _lockpicksAvailable <= 0)
                {
                    return false;
                }

                if (Type == ContainerType.GuardedLocked && !_isOpened && _guardAlive)
                {
                    return false;
                }

                if (_isOpened && _lootGenerated && _contents.Count == 0)
                {
                    return false;
                }

                return true;
            }
        }

        /// <summary>读条时长（秒）；已开盖的容器为 0（瞬时打开查看）。</summary>
        public float InteractDuration
        {
            get
            {
                if (_isOpened)
                {
                    return 0f;
                }

                if (overrideChannelDuration)
                {
                    return Mathf.Max(0f, channelDurationOverride);
                }

                return config != null ? config.ChannelDuration : ContainerTypeDefaults.GetChannelDuration(Type);
            }
        }

        /// <summary>是否使用固定内容物（测试场景专用）。</summary>
        public bool UseFixedLoot
        {
            get { return useFixedLoot; }
        }

        /// <summary>固定内容物（测试场景专用，返回序列化数组本体，勿在外部修改）。</summary>
        public LootStack[] FixedLoot
        {
            get { return fixedLoot; }
        }

        /// <summary>是否覆盖读条时长（测试场景专用）。</summary>
        public bool OverrideChannelDuration
        {
            get { return overrideChannelDuration; }
        }

        /// <summary>读条时长覆盖值（秒，测试场景专用）。</summary>
        public float ChannelDurationOverride
        {
            get { return channelDurationOverride; }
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

        /// <summary>是否可被攻击破坏（给 T3 的攻击判定 / T5 调参用）。</summary>
        public bool IsBreakable
        {
            get { return CanBeBrokenByDamage; }
        }

        /// <summary>开盖完成（参数为容器；T4 双栏 UI 监听它）。</summary>
        public event Action<LootContainer> Opened;

        /// <summary>被攻击破坏。</summary>
        public event Action<LootContainer> Broken;

        /// <summary>取空 / 碎空。</summary>
        public event Action<LootContainer> Depleted;

        /// <summary>开始读条。</summary>
        public event Action<LootContainer> InteractionStarted;

        /// <summary>读条被打断。</summary>
        public event Action<LootContainer> InteractionCanceled;

        /// <summary>读条进度变化。</summary>
        public event Action<LootContainer, float> InteractProgressChanged;

        /// <summary>战利品列表变化。</summary>
        public event Action<LootContainer> LootChanged;

        /// <summary>隐藏容器显隐变化。</summary>
        public event Action<LootContainer, bool> RevealChanged;

        /// <summary>容器受击。</summary>
        public event Action<LootContainer, int> Damaged;

        /// <summary>消耗了一个撬锁器（上锁容器预留）。</summary>
        public event Action<LootContainer> LockpickConsumed;

        private void Awake()
        {
            EnsureChannel();
            _breakHpMax = config != null ? config.BreakHp : 30;
            _breakHp = _breakHpMax;
            EnsureContainerId();
            _isRevealed = Type != ContainerType.Hidden
                          || config == null
                          || !config.RequireSanityForInteraction;
            ApplyVisualState();
        }

        private void OnEnable()
        {
            LootInteractables.Register(this);
            if (!RegisteredContainers.Contains(this))
            {
                RegisteredContainers.Add(this);
            }

            ApplyVisualState();
        }

        private void OnDisable()
        {
            LootInteractables.Unregister(this);
            RegisteredContainers.Remove(this);

            if (_channel != null)
            {
                _channel.Cancel("禁用");
            }

            SetChannelFeedback(false);
        }

        private void OnValidate()
        {
            scatterRadius = Mathf.Max(0f, scatterRadius);
            if (config != null)
            {
                _breakHpMax = config.BreakHp;
            }
        }

        /// <summary>开始搜刮读条。</summary>
        public bool BeginInteract(GameObject interactor)
        {
            if (!CanInteract || interactor == null)
            {
                return false;
            }

            EnsureChannel();
            EnsureLootGenerated();

            _channel.Duration = InteractDuration;
            if (!_channel.Begin(interactor))
            {
                return false;
            }

            _rippleTimer = 0f;
            SetChannelFeedback(true);
            InteractionStarted?.Invoke(this);

            if (ShouldEmitChannelRipple())
            {
                EmitRipple();
                _rippleTimer = RippleInterval;
            }

            return true;
        }

        /// <summary>推进读条。</summary>
        public bool TickInteract(float deltaTime)
        {
            if (_channel == null)
            {
                return false;
            }

            // Complete 会清空通道里的 Interactor，这里先抓住是谁在开箱。
            GameObject interactor = _channel.Interactor;
            InteractTickResult result = _channel.Tick(deltaTime);

            switch (result)
            {
                case InteractTickResult.Running:
                    if (ShouldEmitChannelRipple())
                    {
                        _rippleTimer -= Mathf.Max(0f, deltaTime);
                        if (_rippleTimer <= 0f)
                        {
                            EmitRipple();
                            _rippleTimer = RippleInterval;
                        }
                    }

                    return false;

                case InteractTickResult.Completed:
                    CompleteOpening(interactor);
                    return true;

                case InteractTickResult.Canceled:
                    return false;

                default:
                    return false;
            }
        }

        /// <summary>取消读条（不消耗资源）。</summary>
        public void CancelInteract()
        {
            if (_channel != null)
            {
                _channel.Cancel("主动取消");
            }

            SetChannelFeedback(false);
        }

        /// <summary>隐藏容器显隐（理智来源驱动）。已开启的容器不会重新隐去。</summary>
        public void SetRevealedBySanity(bool revealed)
        {
            if (Type != ContainerType.Hidden || _isOpened)
            {
                if (!_isRevealed)
                {
                    _isRevealed = true;
                    ApplyVisualState();
                }

                return;
            }

            if (_isRevealed == revealed)
            {
                return;
            }

            _isRevealed = revealed;
            if (!revealed)
            {
                // GDD：读条途中理智回升 → 重新隐去并中断读条。
                if (_channel != null)
                {
                    _channel.Cancel("理智回升");
                }

                SetChannelFeedback(false);
            }

            ApplyVisualState();
            RevealChanged?.Invoke(this, revealed);
        }

        /// <summary>按当前理智值刷新显隐（隐藏容器专用，其它类型忽略）。</summary>
        public void ApplySanityValue(float sanityValue)
        {
            if (Type != ContainerType.Hidden)
            {
                return;
            }

            bool reveal = config != null ? config.ShouldRevealAtSanity(sanityValue) : true;
            SetRevealedBySanity(reveal);
        }

        /// <summary>设置可用撬锁器数量（上锁容器预留；T3 背包变化时同步）。</summary>
        public void SetLockpickAvailable(int count)
        {
            _lockpicksAvailable = Mathf.Max(0, count);
        }

        /// <summary>设置守卫是否存活（守卫锁定容器预留）。</summary>
        public void SetGuardAlive(bool alive)
        {
            _guardAlive = alive;
        }

        /// <summary>从剩余战利品中取指定堆的指定数量给接收方；返回实际取走的件数。</summary>
        public int TryTake(int index, int count, ILootCollector collector)
        {
            if (collector == null || index < 0 || index >= _contents.Count)
            {
                return 0;
            }

            LootStack stack = _contents[index];
            if (stack.IsEmpty)
            {
                _contents.RemoveAt(index);
                LootChanged?.Invoke(this);
                return 0;
            }

            int request = Mathf.Clamp(count <= 0 ? stack.Count : count, 0, stack.Count);
            int accepted = Mathf.Clamp(collector.TryCollect(stack.Item, request), 0, request);
            if (accepted <= 0)
            {
                return 0;
            }

            if (accepted >= stack.Count)
            {
                _contents.RemoveAt(index);
            }
            else
            {
                _contents[index] = stack.WithCount(stack.Count - accepted);
            }

            LootChanged?.Invoke(this);
            if (_contents.Count == 0)
            {
                Depleted?.Invoke(this);
            }

            return accepted;
        }

        /// <summary>把开过盖但没收完的战利品全部散落到地面（撤离前清场 / 特殊交互用）。</summary>
        public void ScatterRemainingLoot()
        {
            EnsureLootGenerated();
            if (_contents.Count == 0)
            {
                return;
            }

            List<LootStack> snapshot = new List<LootStack>(_contents);
            _contents.Clear();
            LootChanged?.Invoke(this);
            ScatterLoot(snapshot);
            Depleted?.Invoke(this);
        }

        /// <summary>容器受击（<see cref="IDamageable"/>）。</summary>
        public void TakeDamage(int amount, Vector2 knockbackDir)
        {
            TakeDamage(new DamageInfo(amount, null, transform.position, knockbackDir));
        }

        /// <summary>容器受击（<see cref="IDamageable"/>）：受击即打断读条；仅可破坏类型才掉血。</summary>
        public void TakeDamage(in DamageInfo damage)
        {
            if (_channel != null && _channel.IsRunning)
            {
                _channel.Cancel("受击");
            }

            SetChannelFeedback(false);

            if (!CanBeBrokenByDamage)
            {
                return;
            }

            int amount = Mathf.Max(0, damage.Amount);
            if (amount <= 0)
            {
                return;
            }

            _breakHp -= amount;
            Damaged?.Invoke(this, amount);

            if (_breakHp <= 0)
            {
                BreakOpen();
            }
        }

        /// <summary>当前是否可被攻击破坏（普通容器 / 已显形隐藏容器，且未开盖未破坏）。</summary>
        public bool CanBeBrokenByDamage
        {
            get
            {
                if (_isDestroyed || _isOpened)
                {
                    return false;
                }

                if (Type != ContainerType.Normal && Type != ContainerType.Hidden)
                {
                    return false;
                }

                if (Type == ContainerType.Hidden && !_isRevealed)
                {
                    return false;
                }

                return config == null || config.Breakable;
            }
        }

        /// <summary>直接破坏容器（也可给调试 / 剧情调用）：按损毁率过滤后散落幸存物品。</summary>
        public void BreakOpen()
        {
            if (_isDestroyed)
            {
                return;
            }

            _isDestroyed = true;
            _isOpened = false;

            if (_channel != null)
            {
                _channel.Cancel("损毁");
            }

            SetChannelFeedback(false);
            EnsureLootGenerated();

            List<LootStack> survivors = FilterSurvivors(_contents);
            _contents.Clear();

            ApplyVisualState();
            PlayAnimatorTrigger(breakAnimatorTrigger);
            EmitRipple(BurstRippleMultiplier);
            ScatterLoot(survivors);
            LootChanged?.Invoke(this);
            Broken?.Invoke(this);

            if (survivors.Count == 0)
            {
                Depleted?.Invoke(this);
            }
        }

        /// <summary>导出持久化状态。</summary>
        public LootContainerState ExportState()
        {
            return new LootContainerState(ContainerId, _isOpened, _isDestroyed);
        }

        /// <summary>恢复持久化状态；ID 不匹配返回 false（由存档系统决定是否跳过）。</summary>
        public bool TryApplyState(in LootContainerState state)
        {
            if (!string.IsNullOrEmpty(state.containerId) && state.containerId != ContainerId)
            {
                return false;
            }

            _isOpened = state.opened;
            _isDestroyed = state.destroyed;

            if (_isOpened)
            {
                _isRevealed = true;
                EnsureLootGenerated();
            }

            _breakHp = _isDestroyed ? 0 : _breakHpMax;
            ApplyVisualState();
            return true;
        }

        /// <summary>重置为全新容器（换局 / 编辑器调试用）。</summary>
        public void ResetState()
        {
            if (_channel != null)
            {
                _channel.Cancel("重置");
            }

            SetChannelFeedback(false);
            _isOpened = false;
            _isDestroyed = false;
            _lootGenerated = false;
            _contents.Clear();
            _breakHp = _breakHpMax;
            _isRevealed = Type != ContainerType.Hidden
                          || config == null
                          || !config.RequireSanityForInteraction;
            ApplyVisualState();
        }

        /// <summary>
        /// 配置固定内容物（仅测试场景调用；不改变正式场景 / 配置资产的默认值）。
        /// 传入 <paramref name="items"/> 会被复制一份，调用方后续修改不影响容器。
        /// </summary>
        public void ConfigureFixedLoot(bool enable, LootStack[] items)
        {
            useFixedLoot = enable;
            fixedLoot = items != null ? (LootStack[])items.Clone() : new LootStack[0];
            _lootGenerated = false;
            bool hadContents = _contents.Count > 0;
            _contents.Clear();
            if (hadContents)
            {
                LootChanged?.Invoke(this);
            }
        }

        /// <summary>
        /// 配置读条时长覆盖（仅测试场景调用；不改变 config.ChannelDuration）。
        /// </summary>
        public void ConfigureChannelDurationOverride(bool enable, float duration)
        {
            overrideChannelDuration = enable;
            channelDurationOverride = Mathf.Max(0f, duration);
        }

        private void EnsureChannel()
        {
            if (_channel != null)
            {
                return;
            }

            _channel = new InteractionChannel(this, 0.12f);
            _channel.ProgressChanged += OnChannelProgress;
            _channel.Canceled += OnChannelCanceled;
        }

        private void EnsureContainerId()
        {
            if (!string.IsNullOrEmpty(containerId))
            {
                return;
            }

            Scene scene = SceneManager.GetActiveScene();
            Vector3 position = transform.position;
            containerId = string.Format(
                "{0}:container:{1}:{2}",
                string.IsNullOrEmpty(scene.name) ? "scene" : scene.name,
                Mathf.RoundToInt(position.x * 10f),
                Mathf.RoundToInt(position.y * 10f));
        }

        private void EnsureLootGenerated()
        {
            if (_lootGenerated)
            {
                return;
            }

            _lootGenerated = true;
            if (useFixedLoot)
            {
                if (fixedLoot != null)
                {
                    for (int i = 0; i < fixedLoot.Length; i++)
                    {
                        if (!fixedLoot[i].IsEmpty)
                        {
                            _contents.Add(fixedLoot[i]);
                        }
                    }
                }
            }
            else if (config != null)
            {
                config.RollLoot(_contents);
            }

            LootChanged?.Invoke(this);
        }

        private void CompleteOpening(GameObject interactor)
        {
            SetChannelFeedback(false);
            EnsureLootGenerated();

            bool firstOpen = !_isOpened;
            _isOpened = true;
            _isRevealed = true;

            if (Type == ContainerType.Locked && _lockpicksAvailable > 0)
            {
                _lockpicksAvailable--;
                LockpickConsumed?.Invoke(this);
            }

            ApplyVisualState();
            if (firstOpen)
            {
                PlayAnimatorTrigger(openAnimatorTrigger);
            }

            EmitRipple(BurstRippleMultiplier);

            // 先广播 Opened，让 T4 的双栏 UI 能在"自动收进背包"之前拿到容器内容快照；
            // 若使用双栏 UI，请在容器上取消 autoCollectOnOpen，改由 UI 调 TryTake。
            Opened?.Invoke(this);

            if (autoCollectOnOpen)
            {
                TryPushLootToInteractor(interactor);
            }

            if (_contents.Count == 0)
            {
                Depleted?.Invoke(this);
            }
        }

        private void TryPushLootToInteractor(GameObject interactor)
        {
            ILootCollector collector = LootInteractorUtility.FindCollector(interactor);
            if (collector == null)
            {
                return;
            }

            int before = TotalItemCount;
            LootInteractorUtility.PushStacks(_contents, collector);
            if (TotalItemCount != before)
            {
                LootChanged?.Invoke(this);
            }
        }

        private List<LootStack> FilterSurvivors(List<LootStack> source)
        {
            List<LootStack> survivors = new List<LootStack>();
            if (source == null)
            {
                return survivors;
            }

            float lossChance = config != null ? config.BreakLootLossChance : 0.4f;
            int maxStack = config != null ? config.MaxStackPerItem : 0;

            for (int i = 0; i < source.Count; i++)
            {
                LootStack stack = source[i];
                if (stack.IsEmpty)
                {
                    continue;
                }

                int kept = 0;
                for (int unit = 0; unit < stack.Count; unit++)
                {
                    if (UnityEngine.Random.value >= lossChance)
                    {
                        kept++;
                    }
                }

                if (kept > 0)
                {
                    LootDropTableUtility.AddOrMerge(survivors, stack.Item, kept, maxStack);
                }
            }

            return survivors;
        }

        private void ScatterLoot(List<LootStack> stacks)
        {
            if (stacks == null || stacks.Count == 0)
            {
                return;
            }

            if (worldLootPrefab == null)
            {
                Debug.LogWarning("[LootContainer] " + name + " 未配置 worldLootPrefab，破坏后掉落的 " +
                                 stacks.Count + " 堆物品无法生成到地面。");
                return;
            }

            Vector3 origin = lootDropOrigin != null ? lootDropOrigin.position : transform.position;
            Transform parent = transform.parent;

            for (int i = 0; i < stacks.Count; i++)
            {
                LootStack stack = stacks[i];
                if (stack.IsEmpty)
                {
                    continue;
                }

                Vector2 offset = UnityEngine.Random.insideUnitCircle * Mathf.Max(0f, scatterRadius);
                Vector3 position = origin + new Vector3(offset.x, offset.y, 0f);
                WorldLootItem.Spawn(worldLootPrefab, stack.Item, stack.Count, position, parent);
            }
        }

        private void OnChannelProgress(float progress)
        {
            InteractProgressChanged?.Invoke(this, progress);
        }

        private void OnChannelCanceled(string reason)
        {
            SetChannelFeedback(false);
            InteractionCanceled?.Invoke(this);
        }

        private bool ShouldEmitChannelRipple()
        {
            return config == null || config.RippleWhileChanneling;
        }

        private float RippleInterval
        {
            get { return config != null ? config.RippleInterval : 0.55f; }
        }

        private float BurstRippleMultiplier
        {
            get { return config != null ? config.BurstRippleRadiusMultiplier : 1.15f; }
        }

        private void EmitRipple(float radiusMultiplier = 1f)
        {
            float baseRadius = config != null
                ? config.RippleRadius
                : ContainerTypeDefaults.GetRippleRadius(Type);
            float radius = baseRadius * Mathf.Max(0f, radiusMultiplier);
            if (radius <= 0.01f)
            {
                return;
            }

            SoundRipple.Emit(ripplePrefab, transform.position, radius, transform.parent);
        }

        private void ApplyVisualState()
        {
            bool concealed = Type == ContainerType.Hidden && !_isRevealed && !_isOpened;

            if (bodyRenderer != null)
            {
                bodyRenderer.enabled = !concealed;
                Sprite sprite = _isDestroyed ? destroyedSprite : (_isOpened ? openedSprite : closedSprite);
                if (sprite != null)
                {
                    bodyRenderer.sprite = sprite;
                }
            }

            if (closedVisual != null)
            {
                closedVisual.SetActive(!concealed && !_isOpened && !_isDestroyed);
            }

            if (openedVisual != null)
            {
                openedVisual.SetActive(!concealed && _isOpened && !_isDestroyed);
            }

            if (destroyedVisual != null)
            {
                destroyedVisual.SetActive(!concealed && _isDestroyed);
            }

            SetAnimatorBool(openedAnimatorBool, _isOpened);
            SetAnimatorBool(destroyedAnimatorBool, _isDestroyed);

            if (interactionCollider != null)
            {
                interactionCollider.enabled = !concealed && !_isDestroyed;
            }
        }

        private void SetChannelFeedback(bool active)
        {
            if (channelIndicator != null && channelIndicator.activeSelf != active)
            {
                channelIndicator.SetActive(active);
            }

            SetAnimatorBool(channelAnimatorBool, active);
        }

        private void SetAnimatorBool(string parameterName, bool value)
        {
            if (animator == null || string.IsNullOrEmpty(parameterName))
            {
                return;
            }

            if (HasAnimatorParameter(parameterName, AnimatorControllerParameterType.Bool))
            {
                animator.SetBool(parameterName, value);
            }
        }

        private void PlayAnimatorTrigger(string parameterName)
        {
            if (animator == null || string.IsNullOrEmpty(parameterName))
            {
                return;
            }

            if (HasAnimatorParameter(parameterName, AnimatorControllerParameterType.Trigger))
            {
                animator.SetTrigger(parameterName);
            }
        }

        private bool HasAnimatorParameter(string parameterName, AnimatorControllerParameterType type)
        {
            AnimatorControllerParameter[] parameters = animator.parameters;
            for (int i = 0; i < parameters.Length; i++)
            {
                if (parameters[i].type == type && parameters[i].name == parameterName)
                {
                    return true;
                }
            }

            return false;
        }

        private void OnDrawGizmosSelected()
        {
            if (config == null)
            {
                return;
            }

            Gizmos.color = new Color(1f, 0.85f, 0.3f, 0.5f);
            Gizmos.DrawWireSphere(transform.position, config.RippleRadius);
        }
    }
}
