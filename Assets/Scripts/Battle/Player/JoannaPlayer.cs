using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityHFSM;
using Rouge.Core.Input;
using Rouge.Core.Data;
using Rouge.Battle.Combat;
using Rouge.Battle.Inventory;
using Rouge.Battle.Loot;
using Rouge.Battle.Run;

namespace Rouge.Battle.Player
{
    /// <summary>
    /// Joanna 的组合根：持有输入、动作状态机与各子系统引用。
    /// 移动表现只有 Idle/Move/Run 三个循环状态，左右由 VisualFacing 翻精灵复用。
    /// Q/E 由 <see cref="PlayerSkillController"/> 驱动：冷却、命中帧、360° 指针判定与真实伤害结算都在该控制器内完成。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class JoannaPlayer : MonoBehaviour
    {
        [Header("引用（留空则自动 GetComponent）")]
        [SerializeField] private PlayerMotor motor;
        [SerializeField] private PlayerCombat combat;
        [SerializeField] private AimController aim;
        [SerializeField] private VisualFacing visualFacing;
        [SerializeField] private Health health;
        [SerializeField] private HurtFeedback hurtFeedback;
        [SerializeField] private Animator animator;

        [Header("背包与交互（留空则自动获取 / 运行时挂载）")]
        [Tooltip("背包与拾取收集器；预制体未挂载时运行时自动 AddComponent 兜底（T5 统一挂载后以预制体配置为准）。")]
        [SerializeField] private PlayerInventory playerInventory;
        [Tooltip("交互探测与读条会话；预制体未挂载时运行时自动 AddComponent 兜底。")]
        [SerializeField] private PlayerInteractor interactor;

        [Header("受击")]
        [SerializeField] private float hurtDuration = 0.28f;

        [Header("技能（Q / E）")]
        [Tooltip("Q/E 技能控制器；预制体未挂载时运行时自动 AddComponent 兜底（技能定义资产在控制器上配置）。")]
        [SerializeField] private PlayerSkillController skillController;

        private InputService _input;
        private StateMachine<JoannaState> _fsm;

        public InputService Input { get { return _input; } }
        public PlayerMotor Motor { get { return motor; } }
        public PlayerCombat Combat { get { return combat; } }
        /// <summary>Q/E 技能控制器（冷却 / 命中帧 / 真实伤害；2.4 HUD 可订阅其冷却事件）。</summary>
        public PlayerSkillController Skills { get { return skillController; } }
        public AimController Aim { get { return aim; } }
        public VisualFacing VisualFacing { get { return visualFacing; } }
        public Health Health { get { return health; } }
        public Animator Animator { get { return animator; } }
        public JoannaState CurrentState { get { return _fsm != null ? _fsm.ActiveStateName : JoannaState.Idle; } }

        /// <summary>背包组件（T4 的背包 / 双栏 UI 用）。</summary>
        public PlayerInventory Inventory { get { return playerInventory; } }

        /// <summary>背包数据模型快捷入口（主背包 + 贴身安全格 + 随身补给槽）。</summary>
        public InventoryModel Bag { get { return playerInventory != null ? playerInventory.Inventory : null; } }

        /// <summary>交互组件（附近可交互物 / 读条进度）。</summary>
        public PlayerInteractor Interactor { get { return interactor; } }

        /// <summary>当前最近的可交互物（null = 附近没有；T4 据此显示「[F] 搜刮…」提示）。</summary>
        public IInteractable CurrentNearestInteractable
        {
            get { return interactor != null ? interactor.CurrentNearestInteractable : null; }
        }

        /// <summary>是否正在交互读条。</summary>
        public bool IsInteracting { get { return interactor != null && interactor.IsInteracting; } }

        /// <summary>交互读条进度 0~1（供 T4 的进度条直接轮询）。</summary>
        public float InteractProgress { get { return interactor != null ? interactor.InteractProgress : 0f; } }

        /// <summary>Tab / B 请求开关背包：只广播请求，不直接依赖 T4 的具体 UI 面板类，由 UI 自己决定打开 / 关闭。</summary>
        public event Action InventoryToggleRequested;

        /// <summary>附近可交互物变化（null = 离开范围），T4 据此显示 / 隐藏「[F] 搜刮…」提示。</summary>
        public event Action<IInteractable> NearestInteractableChanged;

        /// <summary>任意交互读条完成（含地面掉落瞬时拾取）。</summary>
        public event Action<IInteractable> InteractionCompleted;

        /// <summary>容器开盖完成且开盖结算后仍有剩余战利品 → T4 打开左右双栏搜刮面板。</summary>
        public event Action<LootContainer> LootContainerOpened;

        /// <summary>尸体搜刮完成且仍有剩余战利品 → T4 打开左右双栏搜刮面板。</summary>
        public event Action<CorpseLootable> CorpseLootCompleted;

        /// <summary>背包内容变化（转发 PlayerInventory.InventoryChanged）。</summary>
        public event Action InventoryChanged;

        /// <summary>负重状态翻转（转发 PlayerInventory.OverweightChanged）。</summary>
        public event Action<bool> OverweightChanged;

        private void Awake()
        {
            if (motor == null) motor = GetComponent<PlayerMotor>();
            if (combat == null) combat = GetComponent<PlayerCombat>();
            if (aim == null) aim = GetComponent<AimController>();
            if (visualFacing == null) visualFacing = GetComponent<VisualFacing>();
            if (health == null) health = GetComponent<Health>();
            if (hurtFeedback == null) hurtFeedback = GetComponent<HurtFeedback>();
            if (animator == null) animator = GetComponent<Animator>();

            ResolveInteractionSystems();
            ResolveSkillSystem();
            BattlePreRunLoadout.EnsureFor(this);

            _input = new InputService();
            BuildStateMachine();

            if (health != null)
            {
                health.Damaged += OnDamaged;
                health.Died += OnDied;
            }

            if (combat != null)
            {
                combat.ComboStepChanged += OnComboStepChanged;
            }

            WireInteractionSystems();
            ApplyWeightSpeedMultiplier();
        }

        /// <summary>
        /// 背包 / 交互组件在预制体上允许留空（由 T5 单写者统一挂载），
        /// 这里运行时兜底挂载，保证战斗场景单独可跑。
        /// </summary>
        private void ResolveInteractionSystems()
        {
            if (playerInventory == null)
            {
                playerInventory = GetComponent<PlayerInventory>();
            }

            if (playerInventory == null)
            {
                playerInventory = gameObject.AddComponent<PlayerInventory>();
            }

            if (interactor == null)
            {
                interactor = GetComponent<PlayerInteractor>();
            }

            if (interactor == null)
            {
                interactor = gameObject.AddComponent<PlayerInteractor>();
            }
        }

        /// <summary>
        /// Q/E 技能控制器在预制体上应显式挂载并绑定技能定义；其他场景若直接实例化 Joanna，
        /// 这里运行时兜底挂载（技能定义留空则不会释放，不会产生空施法行为）。
        /// </summary>
        private void ResolveSkillSystem()
        {
            if (skillController == null)
            {
                skillController = GetComponent<PlayerSkillController>();
            }

            if (skillController == null)
            {
                skillController = gameObject.AddComponent<PlayerSkillController>();
            }
        }

        private void WireInteractionSystems()
        {            if (playerInventory != null)
            {
                playerInventory.InventoryChanged += OnInventoryChanged;
                playerInventory.OverweightChanged += OnOverweightChanged;
            }

            if (interactor != null)
            {
                interactor.NearestInteractableChanged += OnNearestInteractableChanged;
                interactor.InteractionCompleted += OnInteractionCompleted;
                interactor.LootContainerOpened += OnLootContainerOpened;
                interactor.CorpseLootCompleted += OnCorpseLootCompleted;
            }
        }

        private void UnwireInteractionSystems()
        {
            if (playerInventory != null)
            {
                playerInventory.InventoryChanged -= OnInventoryChanged;
                playerInventory.OverweightChanged -= OnOverweightChanged;
            }

            if (interactor != null)
            {
                interactor.NearestInteractableChanged -= OnNearestInteractableChanged;
                interactor.InteractionCompleted -= OnInteractionCompleted;
                interactor.LootContainerOpened -= OnLootContainerOpened;
                interactor.CorpseLootCompleted -= OnCorpseLootCompleted;
            }
        }

        private void OnInventoryChanged()
        {
            ApplyWeightSpeedMultiplier();
            InventoryChanged?.Invoke();
        }

        private void OnOverweightChanged(bool isOverweight)
        {
            ApplyWeightSpeedMultiplier();
            OverweightChanged?.Invoke(isOverweight);
        }

        /// <summary>把背包的负重移速倍率实时灌给 PlayerMotor（超 70% 负重 → 0.85 倍速）。</summary>
        private void ApplyWeightSpeedMultiplier()
        {
            if (motor == null || playerInventory == null)
            {
                return;
            }

            motor.SetWeightSpeedMultiplier(playerInventory.CurrentSpeedMultiplier);
        }

        private void OnNearestInteractableChanged(IInteractable nearest)
        {
            NearestInteractableChanged?.Invoke(nearest);
        }

        private void OnInteractionCompleted(IInteractable target)
        {
            InteractionCompleted?.Invoke(target);
        }

        private void OnLootContainerOpened(LootContainer container)
        {
            LootContainerOpened?.Invoke(container);
        }

        private void OnCorpseLootCompleted(CorpseLootable corpse)
        {
            CorpseLootCompleted?.Invoke(corpse);
        }

        private void OnDestroy()
        {
            if (health != null)
            {
                health.Damaged -= OnDamaged;
                health.Died -= OnDied;
            }

            if (combat != null)
            {
                combat.ComboStepChanged -= OnComboStepChanged;
            }

            UnwireInteractionSystems();

            if (_input != null)
            {
                _input.Dispose();
                _input = null;
            }
        }

        private void Update()
        {
            if (_input == null || _fsm == null)
            {
                return;
            }

            if (health != null && health.IsDead)
            {
                _fsm.OnLogic();
                return;
            }

            aim.SetAimScreenPosition(_input.AimScreenPosition);
            Vector2 move = _input.Move;
            motor.SetMoveInput(move);
            motor.SetRunning(_input.RunHeld);

            HandleInventoryHotkeys();
            HandleQuickUse();
            RefreshInteractTarget();

            if (_fsm.ActiveStateName != JoannaState.Hurt && _fsm.ActiveStateName != JoannaState.Dead)
            {
                UpdateVisualFacing(move);
            }

            if (skillController != null)
            {
                skillController.Tick(Time.deltaTime);
            }

            _fsm.OnLogic();
        }

        /// <summary>
        /// Tab（Inventory）/ B（OpenBag）等价开关背包：只广播请求事件，
        /// 不持有也不调用任何具体 UI 面板类，避免玩家脚本与 T4 的 UI 目录反向耦合。
        /// </summary>
        private void HandleInventoryHotkeys()
        {
            if (_input.InventoryPressed || _input.OpenBagPressed)
            {
                InventoryToggleRequested?.Invoke();
            }
        }

        /// <summary>
        /// R 键快捷使用随身补给槽（1 格）：只在移动层（Idle/Move/Run）响应，
        /// 攻击 / 闪避 / 技能 / 受击 / 读条期间不响应，避免打断动作或误消耗。
        /// </summary>
        private void HandleQuickUse()
        {
            if (!_input.QuickUsePressed || playerInventory == null)
            {
                return;
            }

            JoannaState state = _fsm.ActiveStateName;
            if (state != JoannaState.Idle && state != JoannaState.Move && state != JoannaState.Run)
            {
                return;
            }

            playerInventory.TryUseQuickSlot();
        }

        /// <summary>每帧刷新「最近可交互物」；读条期间由 PlayerInteractor 内部保持锁定。</summary>
        private void RefreshInteractTarget()
        {
            if (interactor != null)
            {
                interactor.RefreshNearest();
            }
        }

        private void UpdateVisualFacing(Vector2 move)
        {
            if (visualFacing == null)
            {
                return;
            }

            // 鼠标点击优先：按下鼠标左/右键瞬间（或攻击触发帧）按指针方向调整朝向，优先级高于 A/D。
            if (ApplyClickFacing())
            {
                return;
            }

            // 攻击或技能动画期间不让持续按住的 A/D 覆盖鼠标点击朝向。
            JoannaState activeState = _fsm.ActiveStateName;
            if (activeState == JoannaState.Attack || activeState == JoannaState.SkillQ || activeState == JoannaState.SkillE)
            {
                return;
            }

            // 次优先：非点击帧且处于移动/待机等状态时，由 A/D 水平输入决定表现朝向。
            if (Mathf.Abs(move.x) > 0.05f)
            {
                visualFacing.SetFacing(move.x >= 0f ? 1 : -1);
            }
        }

        /// <summary>
        /// 鼠标点击（左/右键按下瞬间）或攻击触发帧的朝向裁决：按指针方向调整表现朝向。
        /// 返回 true 表示本帧朝向已由鼠标决定，调用方不应再让持续按住的 A/D 覆盖它。
        /// </summary>
        public bool ApplyClickFacing()
        {
            bool clicked = (Mouse.current != null &&
                (Mouse.current.leftButton.wasPressedThisFrame || Mouse.current.rightButton.wasPressedThisFrame)) ||
                (_input != null && _input.AttackPressed);
            if (!clicked)
            {
                return false;
            }

            return TryFaceTowardAim();
        }

        /// <summary>
        /// 按当前指针（AimController.AimDirection）设置表现朝向；无指针 / 无有效水平分量时返回 false。
        /// 供攻击触发帧与 PlayMode 探针共用，保证「鼠标点击优先于 A/D」只有一处实现。
        /// </summary>
        public bool TryFaceTowardAim()
        {
            if (visualFacing == null || aim == null || !aim.HasAim)
            {
                return false;
            }

            Vector2 direction = aim.AimDirection;
            if (Mathf.Abs(direction.x) <= 0.05f)
            {
                return false;
            }

            visualFacing.SetFacing(direction.x >= 0f ? 1 : -1);
            return true;
        }

        private void BuildStateMachine()
        {
            _fsm = new StateMachine<JoannaState>();
            _fsm.AddState(JoannaState.Idle, new State<JoannaState>(
                onEnter: state => EnterLocomotion(),
                onLogic: state => TickLocomotion()));
            _fsm.AddState(JoannaState.Move, new State<JoannaState>(
                onEnter: state => EnterLocomotion(),
                onLogic: state => TickLocomotion()));
            _fsm.AddState(JoannaState.Run, new State<JoannaState>(
                onEnter: state => EnterLocomotion(),
                onLogic: state => TickLocomotion()));
            _fsm.AddState(JoannaState.Dodge, new State<JoannaState>(
                onEnter: state => EnterDodge(),
                onLogic: state => TickDodge()));
            _fsm.AddState(JoannaState.Attack, new State<JoannaState>(
                onEnter: state => EnterAttack(),
                onLogic: state => TickAttack(),
                onExit: state => ExitAttack()));
            _fsm.AddState(JoannaState.SkillQ, new State<JoannaState>(
                onEnter: state => EnterSkill(JoannaState.SkillQ),
                onLogic: state => TickSkill()));
            _fsm.AddState(JoannaState.SkillE, new State<JoannaState>(
                onEnter: state => EnterSkill(JoannaState.SkillE),
                onLogic: state => TickSkill()));
            _fsm.AddState(JoannaState.Interact, new State<JoannaState>(
                onEnter: state => EnterInteract(),
                onLogic: state => TickInteractState(),
                onExit: state => ExitInteract()));
            _fsm.AddState(JoannaState.Hurt, new State<JoannaState>(
                onEnter: state => EnterHurt(),
                onLogic: state => TickHurt()));
            _fsm.AddState(JoannaState.Dead, new State<JoannaState>(
                onEnter: state => EnterDead()));

            _fsm.SetStartState(JoannaState.Idle);
            _fsm.Init();
        }

        private void EnterLocomotion()
        {
            motor.SetControlEnabled(true);
            if (aim != null)
            {
                aim.SetAimEnabled(true);
            }

            motor.SetRunning(_input.RunHeld);
            JoannaState target = GetLocomotionState();
            PlayAnimator(target == JoannaState.Run ? "Run" : target == JoannaState.Move ? "Move" : "Idle");
        }

        private JoannaState GetLocomotionState()
        {
            if (!motor.IsMoving)
            {
                return JoannaState.Idle;
            }

            return motor.IsRunning ? JoannaState.Run : JoannaState.Move;
        }

        private void TickLocomotion()
        {
            if (_input.AttackPressed && combat.TryBeginAttack())
            {
                _fsm.RequestStateChange(JoannaState.Attack, true);
                return;
            }

            if (_input.DodgePressed && TryDodge())
            {
                return;
            }

            if (_input.SkillQPressed && TryBeginSkill(PlayerSkillController.SlotQ))
            {
                return;
            }

            if (_input.SkillEPressed && TryBeginSkill(PlayerSkillController.SlotE))
            {
                return;
            }

            if (_input.InteractPressed && TryBeginInteract())
            {
                return;
            }

            JoannaState target = GetLocomotionState();
            if (_fsm.ActiveStateName != target)
            {
                _fsm.RequestStateChange(target, true);
            }
        }

        private bool TryDodge()
        {
            Vector2 direction = _input.Move;
            if (direction.sqrMagnitude <= 0.0001f && aim != null)
            {
                direction = aim.AimDirection;
            }

            if (!motor.TryStartDodge(direction))
            {
                return false;
            }

            _fsm.RequestStateChange(JoannaState.Dodge, true);
            return true;
        }

        private void EnterDodge()
        {
            PlayAnimator("Dodge");
        }

        private void TickDodge()
        {
            if (!motor.IsDodging)
            {
                _fsm.RequestStateChange(GetLocomotionState(), true);
            }
        }

        private void EnterAttack()
        {
            motor.SetControlEnabled(false);
            motor.Stop();
            PlayAnimator("Attack1");
        }

        private void OnComboStepChanged(int comboIndex)
        {
            // 第 0 段由 EnterAttack 负责；后续段在 PlayerCombat.StartStep 中切换动画。
            if (comboIndex > 0)
            {
                PlayAnimator("Attack" + (comboIndex + 1));
            }
        }

        private void TickAttack()
        {
            if (_input.AttackPressed)
            {
                combat.QueueAttack();
            }

            if (!combat.TickAttack())
            {
                _fsm.RequestStateChange(GetLocomotionState(), true);
            }
        }

        private void ExitAttack()
        {
            combat.EndAttack();
            motor.SetControlEnabled(true);
        }

        /// <summary>
        /// Q/E 释放入口：先向 PlayerSkillController 申请（校验收冷却 / 槽位配置 / 是否已在施法），
        /// 申请成功后才切换技能状态；命中帧与施法结束均由控制器 TickCast 驱动。
        /// 申请失败（冷却中 / 槽位未配置）不切状态、不播放动画、不消耗任何资源。
        /// </summary>
        private bool TryBeginSkill(int slot)
        {
            if (skillController == null || !skillController.TryBeginCast(slot))
            {
                return false;
            }

            _fsm.RequestStateChange(
                slot == PlayerSkillController.SlotQ ? JoannaState.SkillQ : JoannaState.SkillE,
                true);
            return true;
        }

        /// <summary>
        /// 进入技能状态：定身并播放对应技能剪辑；冷却与命中帧由 PlayerSkillController 管理。
        /// 优先使用 <see cref="SkillDefinitionSO.AnimatorStateName"/>（破阵重斩 / 圣疗术等专属状态），
        /// 未配置时回退到按槽位的 SkillQ / SkillE，保证旧技能资产行为不变。
        /// </summary>
        private void EnterSkill(JoannaState skillState)
        {
            motor.SetControlEnabled(false);
            motor.Stop();

            int slot = skillState == JoannaState.SkillQ ? PlayerSkillController.SlotQ : PlayerSkillController.SlotE;
            string fallbackState = skillState == JoannaState.SkillQ ? "SkillQ" : "SkillE";
            SkillDefinitionSO definition = skillController != null ? skillController.GetSlotDefinition(slot) : null;
            string stateName = definition != null ? definition.AnimatorStateName : string.Empty;

            PlayAnimator(string.IsNullOrEmpty(stateName) ? fallbackState : stateName);
        }

        private void TickSkill()
        {
            if (skillController != null && skillController.TickCast(Time.deltaTime))
            {
                return;
            }

            _fsm.RequestStateChange(GetLocomotionState(), true);
        }

        // ───────────────────────────── 交互读条 ─────────────────────────────

        /// <summary>
        /// F 键交互：附近有可交互物时起读条并切到 Interact 状态。
        /// 起读条失败（目标不可交互 / 目标内部拒绝，如掉落物改走 UI 面板）时不切状态、不消耗资源。
        /// </summary>
        private bool TryBeginInteract()
        {
            if (interactor == null)
            {
                return false;
            }

            if (!interactor.TryBeginNearestInteraction())
            {
                return false;
            }

            _fsm.RequestStateChange(JoannaState.Interact, true);
            return true;
        }

        private void EnterInteract()
        {
            // 读条期间定身：禁用控制并清零速度；容器 / 尸体侧 InteractionChannel 还有位移容差做安全网。
            motor.SetControlEnabled(false);
            motor.Stop();
            combat.EndAttack();

            // Player.controller 没有 Interact 剪辑，不能 Play 不存在的状态（会触发 Animator 告警）；
            // 站定读条先用 Idle 表现，正式交互动画到位后再替换本行。
            PlayAnimator("Idle");
        }

        private void TickInteractState()
        {
            if (interactor == null)
            {
                _fsm.RequestStateChange(GetLocomotionState(), true);
                return;
            }

            if (ShouldCancelInteract())
            {
                interactor.CancelInteraction();
                _fsm.RequestStateChange(GetLocomotionState(), true);
                return;
            }

            bool completed = interactor.TickInteraction(Time.deltaTime);
            if (completed || !interactor.IsInteracting)
            {
                // 完成，或被受击 / 位移超容差等内部原因打断：均不消耗任何资源，直接回移动层。
                _fsm.RequestStateChange(GetLocomotionState(), true);
            }
        }

        /// <summary>
        /// 读条打断条件：移动输入 / 攻击 / 闪避 / Q / E / 死亡。
        /// 受击打断由 Health.Damaged → Hurt 状态经 onExit 统一收口，这里不重复判断。
        /// </summary>
        private bool ShouldCancelInteract()
        {
            if (health != null && health.IsDead)
            {
                return true;
            }

            if (_input.Move.sqrMagnitude > 0.01f)
            {
                return true;
            }

            if (_input.AttackPressed || _input.DodgePressed || _input.SkillQPressed || _input.SkillEPressed)
            {
                return true;
            }

            return false;
        }

        private void ExitInteract()
        {
            if (interactor != null && interactor.IsInteracting)
            {
                interactor.CancelInteraction();
            }

            // 死亡路径由 EnterDead 再次关闭控制；此处只负责把移动层控制权还回去。
            if (health == null || !health.IsDead)
            {
                motor.SetControlEnabled(true);
            }
        }

        private void EnterHurt()
        {
            motor.ApplyHurtLock(hurtDuration);
            motor.SetControlEnabled(false);
            combat.EndAttack();
            if (skillController != null)
            {
                skillController.CancelCast();
            }

            PlayAnimator("Hurt");

            if (hurtFeedback != null)
            {
                hurtFeedback.PlayHurtFlash();
                if (health != null)
                {
                    hurtFeedback.PlayInvincibleBlink(health.InvincibleDuration);
                }
            }
        }

        private void TickHurt()
        {
            if (!motor.IsHurtLocked)
            {
                motor.SetControlEnabled(true);
                _fsm.RequestStateChange(GetLocomotionState(), true);
            }
        }

        private void EnterDead()
        {
            motor.SetControlEnabled(false);
            motor.Stop();
            combat.EndAttack();
            if (skillController != null)
            {
                skillController.CancelCast();
            }

            aim.SetAimEnabled(false);
            PlayAnimator("Dead");

            if (hurtFeedback != null)
            {
                hurtFeedback.ResetNow();
            }
        }

        private void PlayAnimator(string stateName)
        {
            if (animator == null || string.IsNullOrEmpty(stateName))
            {
                return;
            }

            animator.Play(stateName, 0, 0f);
        }

        private void OnDamaged(DamageInfo damage, int appliedDamage)
        {
            if (health != null && health.IsDead)
            {
                return;
            }

            // 技能霸体：Q / E 施法期间（含申请成功的同一帧）受伤照常扣血并给受击反馈，
            // 但不切入 Hurt、不播放受击动画、不打断技能动画与 E 技能冲刺。
            if (IsSkillCasting())
            {
                if (hurtFeedback != null)
                {
                    hurtFeedback.PlayHurtFlash();
                }

                return;
            }

            _fsm.RequestStateChange(JoannaState.Hurt, true);
        }

        /// <summary>是否处于 Q / E 技能释放过程（状态已切到技能，或本帧刚申请成功、状态切换尚未落地）。</summary>
        private bool IsSkillCasting()
        {
            JoannaState state = CurrentState;
            return state == JoannaState.SkillQ
                || state == JoannaState.SkillE
                || (skillController != null && skillController.IsCasting);
        }

        private void OnDied(DeathCause cause)
        {
            _fsm.RequestStateChange(JoannaState.Dead, true);
        }
    }
}
