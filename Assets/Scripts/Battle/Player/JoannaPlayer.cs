using UnityEngine;
using UnityEngine.InputSystem;
using UnityHFSM;
using Rouge.Core.Input;
using Rouge.Battle.Combat;

namespace Rouge.Battle.Player
{
    /// <summary>
    /// Joanna 的组合根：持有输入、动作状态机与各子系统引用。
    /// 移动表现只有 Idle/Move/Run 三个循环状态，左右由 VisualFacing 翻精灵复用。
    /// Q/E 目前是占位（Placeholder）：只播放现成技能剪辑，无技能逻辑/伤害/特效。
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

        [Header("受击")]
        [SerializeField] private float hurtDuration = 0.28f;

        [Header("技能占位（Placeholder）")]
        [Tooltip("占位（Placeholder）：Q/E 目前只播放 Joanna-HolySlash-Full / Joanna-LightCut-Full，无技能逻辑、伤害、特效或消耗。")]
        [SerializeField] private float skillCooldown = 1.2f;
        [Tooltip("占位（Placeholder）：技能剪辑的临时播放时长，不代表正式技能时长。")]
        [SerializeField] private float skillDuration = 0.28f;

        private InputService _input;
        private StateMachine<JoannaState> _fsm;
        private float _skillQReadyTime;
        private float _skillEReadyTime;
        private float _skillEndTime;
        private bool _placeholderQWarningLogged;
        private bool _placeholderEWarningLogged;

        public InputService Input { get { return _input; } }
        public PlayerMotor Motor { get { return motor; } }
        public PlayerCombat Combat { get { return combat; } }
        public AimController Aim { get { return aim; } }
        public Health Health { get { return health; } }
        public Animator Animator { get { return animator; } }
        public JoannaState CurrentState { get { return _fsm != null ? _fsm.ActiveStateName : JoannaState.Idle; } }

        private void Awake()
        {
            if (motor == null) motor = GetComponent<PlayerMotor>();
            if (combat == null) combat = GetComponent<PlayerCombat>();
            if (aim == null) aim = GetComponent<AimController>();
            if (visualFacing == null) visualFacing = GetComponent<VisualFacing>();
            if (health == null) health = GetComponent<Health>();
            if (hurtFeedback == null) hurtFeedback = GetComponent<HurtFeedback>();
            if (animator == null) animator = GetComponent<Animator>();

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

            if (_fsm.ActiveStateName != JoannaState.Hurt && _fsm.ActiveStateName != JoannaState.Dead)
            {
                UpdateVisualFacing(move);
            }

            _fsm.OnLogic();
        }

        private void UpdateVisualFacing(Vector2 move)
        {
            if (visualFacing == null)
            {
                return;
            }

            // 移动优先：A/D 的水平输入决定表现朝向，鼠标移动不会翻转人物。
            if (Mathf.Abs(move.x) > 0.05f)
            {
                visualFacing.SetFacing(move.x >= 0f ? 1 : -1);
                return;
            }

            // 只有点击瞬间才允许指针决定翻面；此时 AimController 已在本帧 Update 前段更新。
            bool clicked = Mouse.current != null &&
                (Mouse.current.leftButton.wasPressedThisFrame || Mouse.current.rightButton.wasPressedThisFrame);
            if (!clicked || aim == null || !aim.HasAim)
            {
                return;
            }

            Vector2 direction = aim.AimDirection;
            if (Mathf.Abs(direction.x) > 0.05f)
            {
                visualFacing.SetFacing(direction.x >= 0f ? 1 : -1);
            }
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

            if (_input.SkillQPressed && TrySkill(true))
            {
                return;
            }

            if (_input.SkillEPressed && TrySkill(false))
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

        private bool TrySkill(bool isQ)
        {
            float readyTime = isQ ? _skillQReadyTime : _skillEReadyTime;
            if (Time.time < readyTime)
            {
                return false;
            }

            if (isQ)
            {
                _skillQReadyTime = Time.time + skillCooldown;
            }
            else
            {
                _skillEReadyTime = Time.time + skillCooldown;
            }

            if (isQ)
            {
                if (!_placeholderQWarningLogged)
                {
                    _placeholderQWarningLogged = true;
                    Debug.LogWarning("[Placeholder] Q 技能为占位实现：仅播放 Joanna-HolySlash-Full 动画，无技能逻辑、伤害或特效。");
                }
            }
            else if (!_placeholderEWarningLogged)
            {
                _placeholderEWarningLogged = true;
                Debug.LogWarning("[Placeholder] E 技能为占位实现：仅播放 Joanna-LightCut-Full 动画，无技能逻辑、伤害或特效。");
            }

            _fsm.RequestStateChange(isQ ? JoannaState.SkillQ : JoannaState.SkillE, true);
            return true;
        }

        /// <summary>
        /// 占位（Placeholder）：仅播放现成技能剪辑，不产生伤害/特效/资源消耗；
        /// 正式技能系统接入时替换本方法及 Animator 的 SkillQ/SkillE 状态。
        /// </summary>
        private void EnterSkill(JoannaState skillState)
        {
            _skillEndTime = Time.time + skillDuration;
            motor.SetControlEnabled(false);
            motor.Stop();
            PlayAnimator(skillState == JoannaState.SkillQ ? "SkillQ" : "SkillE");
        }

        private void TickSkill()
        {
            if (Time.time >= _skillEndTime)
            {
                _fsm.RequestStateChange(GetLocomotionState(), true);
            }
        }

        private void EnterHurt()
        {
            motor.ApplyHurtLock(hurtDuration);
            motor.SetControlEnabled(false);
            combat.EndAttack();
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

            _fsm.RequestStateChange(JoannaState.Hurt, true);
        }

        private void OnDied(DeathCause cause)
        {
            _fsm.RequestStateChange(JoannaState.Dead, true);
        }
    }
}
