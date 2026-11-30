using UnityEngine;
using Rouge.Battle.Combat;

namespace Rouge.Battle.Player
{
    /// <summary>
    /// Joanna 的移动/闪避/受击锁。只负责 Rigidbody2D 速度与闪避无敌窗口，
    /// 不处理输入、朝向、攻击或动画。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlayerMotor : MonoBehaviour
    {
        [Header("引用")]
        [SerializeField] private Rigidbody2D body;
        [SerializeField] private Health health;
        [SerializeField] private Collider2D[] damageColliders;

        [Header("移动")]
        [SerializeField] private float moveSpeed = 5f;
        [Tooltip("按住 Run（左 Shift）时的移动倍率；建议 1.5~1.7。")]
        [SerializeField] private float runSpeedMultiplier = 1.6f;

        [Header("闪避")]
        [SerializeField] private float dodgeSpeed = 12f;
        [SerializeField] private float dodgeDuration = 0.18f;
        [SerializeField] private float dodgeCooldown = 0.45f;

        private Vector2 _moveInput;
        private Vector2 _dodgeDirection;
        private float _dodgeEndTime;
        private float _dodgeReadyTime;
        private float _hurtUntil;
        private bool _isDodging;
        private bool _controlEnabled = true;
        private bool _isRunning;

        /// <summary>
        /// 模态 UI（赐福三选一 / 背包 / 终局）期间的移动锁：不改 moveSpeed 序列化值，
        /// 只把目标速度按 0 处理；JoannaPlayer 仍启用时也能保持 Idle 朝向。
        /// </summary>
        private bool _movementLocked;

        /// <summary>技能冲刺（Q/E 前冲）状态：由 PlayerSkillController 在施法窗口内开启，物理帧强制速度。</summary>
        private Vector2 _skillDashDirection;
        private float _skillDashSpeed;
        private bool _isSkillDashing;

        /// <summary>
        /// 背包负重带来的移动速度倍率（1 = 不减速，0.85 = 降速 15%）。
        /// 由 PlayerInventory 通过 <see cref="SetWeightSpeedMultiplier"/> 注入，不参与预制体序列化。
        /// </summary>
        private float _weightSpeedMultiplier = 1f;

        /// <summary>
        /// Build（占格道具）提供的移动速度倍率（1 = 无变化）。
        /// 由 PlayerStatAggregator 通过 <see cref="SetBuildSpeedMultiplier"/> 注入；与负重倍率**相乘**、互不挤占，
        /// 保证 Build 的加速不会覆盖 70% 负重线的 0.85 降速。
        /// </summary>
        [SerializeField] private float _buildSpeedMultiplier = 1f;

        private const float MinBuildSpeedMultiplier = 0.5f;
        private const float MaxBuildSpeedMultiplier = 2f;

        public bool IsDodging { get { return _isDodging; } }
        public bool IsSkillDashing { get { return _isSkillDashing; } }
        public bool IsHurtLocked { get { return Time.time < _hurtUntil; } }
        public bool IsMovementLocked { get { return _movementLocked; } }
        public bool CanDodge { get { return !_movementLocked && _controlEnabled && !_isDodging && Time.time >= _dodgeReadyTime; } }
        public bool IsMoving { get { return !_movementLocked && _moveInput.sqrMagnitude > 0.0001f; } }
        public bool IsRunning { get { return !_movementLocked && _isRunning && _controlEnabled && !IsHurtLocked; } }
        public Vector2 MoveInput { get { return _moveInput; } }
        public float MoveSpeed { get { return moveSpeed; } }
        public float WeightSpeedMultiplier { get { return _weightSpeedMultiplier; } }
        public float BuildSpeedMultiplier
        {
            get { return Mathf.Clamp(_buildSpeedMultiplier, MinBuildSpeedMultiplier, MaxBuildSpeedMultiplier); }
        }

        public float CurrentMoveSpeed
        {
            get
            {
                if (_movementLocked)
                {
                    return 0f;
                }

                return moveSpeed
                    * (IsRunning ? Mathf.Max(1f, runSpeedMultiplier) : 1f)
                    * _weightSpeedMultiplier
                    * Mathf.Clamp(_buildSpeedMultiplier, MinBuildSpeedMultiplier, MaxBuildSpeedMultiplier);
            }
        }

        private void Awake()
        {
            if (body == null)
            {
                body = GetComponent<Rigidbody2D>();
            }

            if (health == null)
            {
                health = GetComponent<Health>();
            }

            if (damageColliders == null || damageColliders.Length == 0)
            {
                damageColliders = GetComponentsInChildren<Collider2D>(true);
            }
        }

        /// <summary>Prefab 生成时注入引用与调参；运行时也可调用。</summary>
        public void Configure(
            Rigidbody2D rigidbody2D,
            Health healthComponent,
            Collider2D[] colliders,
            float speed,
            float dodgeMoveSpeed,
            float dodgeTime,
            float dodgeCd,
            float runMultiplier = 1.6f)
        {
            body = rigidbody2D;
            health = healthComponent;
            damageColliders = colliders;
            moveSpeed = Mathf.Max(0.01f, speed);
            dodgeSpeed = Mathf.Max(0.01f, dodgeMoveSpeed);
            dodgeDuration = Mathf.Max(0.01f, dodgeTime);
            dodgeCooldown = Mathf.Max(0f, dodgeCd);
            runSpeedMultiplier = Mathf.Max(1f, runMultiplier);
        }

        public void SetMoveInput(Vector2 input)
        {
            // 锁定时持续吞掉输入，避免 UI 模态期间残留方向让角色在暂停恢复后突然窜动。
            _moveInput = _movementLocked ? Vector2.zero : Vector2.ClampMagnitude(input, 1f);
        }

        /// <summary>Run 输入只影响移动速度倍率；不改变 Animator，动画由 JoannaPlayer 的 HFSM 决定。</summary>
        public void SetRunning(bool running)
        {
            _isRunning = running;
        }

        /// <summary>
        /// 注入负重带来的移动速度倍率（0.85 = 降速 15%），由 PlayerInventory 在背包变化时调用。
        /// 夹到 0.1~2 并对 NaN / 无穷兜底，避免配置或存档写坏时出现原地不动或异常加速。
        /// 只影响普通移动（含奔跑），不影响闪避位移。
        /// </summary>
        public void SetWeightSpeedMultiplier(float multiplier)
        {
            if (float.IsNaN(multiplier) || float.IsInfinity(multiplier))
            {
                multiplier = 1f;
            }

            _weightSpeedMultiplier = Mathf.Clamp(multiplier, 0.1f, 2f);
        }

        /// <summary>
        /// 注入 Build（占格道具）提供的移动速度倍率（1 = 无变化），由 PlayerStatAggregator 反射调用。
        /// 与负重倍率相乘、互不覆盖；夹到 0.5~2 并对 NaN / 无穷兜底，避免坏数据导致原地不动或异常加速。
        /// 只影响普通移动（含奔跑），不影响闪避位移与技能冲刺。
        /// </summary>
        public void SetBuildSpeedMultiplier(float multiplier)
        {
            if (float.IsNaN(multiplier) || float.IsInfinity(multiplier))
            {
                multiplier = 1f;
            }

            _buildSpeedMultiplier = Mathf.Clamp(multiplier, MinBuildSpeedMultiplier, MaxBuildSpeedMultiplier);
        }

        public void SetControlEnabled(bool enabled)
        {
            _controlEnabled = enabled;
            if (!enabled)
            {
                _isRunning = false;
                CancelDodge();
                Stop();
            }
        }

        /// <summary>
        /// 模态 UI（赐福三选一 / 背包 / 终局）打开时锁定移动：目标速度按 0 处理，
        /// 不改 <see cref="moveSpeed"/> 的序列化值，也不禁用 JoannaPlayer（保留朝向与 Idle 动画）。
        /// 解锁后立即恢复原有速度与输入处理；重复调用幂等。
        /// </summary>
        public void SetMovementLocked(bool locked)
        {
            if (_movementLocked == locked)
            {
                return;
            }

            _movementLocked = locked;
            if (!locked)
            {
                return;
            }

            _isRunning = false;
            _moveInput = Vector2.zero;
            CancelDodge();
            StopSkillDash();
            Stop();
        }

        public bool TryStartDodge(Vector2 direction)
        {
            if (!CanDodge)
            {
                return false;
            }

            if (direction.sqrMagnitude <= 0.0001f)
            {
                direction = _moveInput.sqrMagnitude > 0.0001f ? _moveInput : Vector2.right;
            }

            _dodgeDirection = direction.normalized;
            _isDodging = true;
            _dodgeEndTime = Time.time + dodgeDuration;
            _dodgeReadyTime = Time.time + dodgeDuration + dodgeCooldown;
            SetDamageColliders(false);
            return true;
        }

        public void ApplyHurtLock(float duration)
        {
            CancelDodge();
            _hurtUntil = Mathf.Max(_hurtUntil, Time.time + Mathf.Max(0f, duration));
            _moveInput = Vector2.zero;
            Stop();
        }

        public void Stop()
        {
            if (body != null)
            {
                body.velocity = Vector2.zero;
            }
        }

        /// <summary>
        /// 开始技能冲刺：方向已归一化，本帧起每个 FixedUpdate 把刚体速度压成
        /// 「方向 × 速度」，位移由物理引擎结算，因此撞墙会被碰撞体阻挡而不会穿墙。
        /// 调用方（PlayerSkillController）负责在施法窗口结束时调用 <see cref="StopSkillDash"/>。
        /// </summary>
        public void StartSkillDash(Vector2 direction, float speed)
        {
            if (_movementLocked || speed <= 0f || direction.sqrMagnitude <= 0.0001f)
            {
                StopSkillDash();
                return;
            }

            _skillDashDirection = direction.normalized;
            _skillDashSpeed = speed;
            _isSkillDashing = true;

            if (body != null)
            {
                body.velocity = _skillDashDirection * _skillDashSpeed;
            }
        }

        /// <summary>结束技能冲刺；停止瞬间把速度清零，避免残余惯性把角色带出技能判定范围。</summary>
        public void StopSkillDash()
        {
            if (!_isSkillDashing)
            {
                return;
            }

            _isSkillDashing = false;
            _skillDashDirection = Vector2.zero;
            _skillDashSpeed = 0f;

            if (body != null)
            {
                body.velocity = Vector2.zero;
            }
        }

        public void ResetForSpawn()
        {
            CancelDodge();
            _moveInput = Vector2.zero;
            _hurtUntil = 0f;
            _dodgeReadyTime = 0f;
            _controlEnabled = true;
            _isRunning = false;
            _movementLocked = false;
            _isSkillDashing = false;
            _skillDashDirection = Vector2.zero;
            _skillDashSpeed = 0f;
            SetDamageColliders(true);
            Stop();
        }

        private void FixedUpdate()
        {
            if (body == null)
            {
                return;
            }

            // 模态 UI 锁定期间任何位移来源（含闪避/技能冲刺）都必须归零。
            if (_movementLocked)
            {
                body.velocity = Vector2.zero;
                return;
            }

            if (_isDodging && Time.time >= _dodgeEndTime)
            {
                EndDodge();
            }

            if (_isDodging)
            {
                body.velocity = _dodgeDirection * dodgeSpeed;
                return;
            }

            // 技能冲刺优先于「禁止操控 / 受击锁」：Q/E 施法期间控制被关闭，
            // 但冲刺必须继续推进，否则 E 技能就没有前冲位移。
            if (_isSkillDashing)
            {
                body.velocity = _skillDashDirection * _skillDashSpeed;
                return;
            }

            if (!_controlEnabled || IsHurtLocked)
            {
                body.velocity = Vector2.zero;
                return;
            }

            body.velocity = _moveInput * CurrentMoveSpeed;
        }

        private void EndDodge()
        {
            _isDodging = false;
            SetDamageColliders(true);
        }

        private void CancelDodge()
        {
            if (!_isDodging)
            {
                return;
            }

            _isDodging = false;
            SetDamageColliders(true);
        }

        private void SetDamageColliders(bool enabledState)
        {
            if (damageColliders == null)
            {
                return;
            }

            // 死亡后 Health 会主动关闭碰撞体；闪避结束不能把它们重新打开。
            if (enabledState && health != null && health.IsDead)
            {
                return;
            }

            for (int i = 0; i < damageColliders.Length; i++)
            {
                Collider2D collider = damageColliders[i];
                if (collider != null)
                {
                    collider.enabled = enabledState;
                }
            }
        }

        private void OnDisable()
        {
            if (_isDodging)
            {
                _isDodging = false;
                SetDamageColliders(true);
            }

            _isSkillDashing = false;
            _skillDashSpeed = 0f;
        }
    }
}
