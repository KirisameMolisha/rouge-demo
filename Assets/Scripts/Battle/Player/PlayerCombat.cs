using System;
using UnityEngine;
using Rouge.Battle.Combat;

namespace Rouge.Battle.Player
{
    [Serializable]
    public struct AttackStepData
    {
        public HitShape Shape;
        public int Damage;
        public float Duration;
        public float HitTime;
        public float ComboWindowStart;
        public float ComboWindowEnd;
        public float KnockbackForce;
        public float SweepDegrees;
    }

    /// <summary>
    /// Joanna 的三连击数据驱动器：输入只负责“开始/排队”，
    /// 判定统一交给 360° HitResolver，表现交给 RotatingSlashEffect。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlayerCombat : MonoBehaviour
    {
        [Header("引用")]
        [SerializeField] private HitResolver hitResolver;
        [SerializeField] private RotatingSlashEffect slashEffect;
        [SerializeField] private PlayerThrustEffect thrustEffect;
        [SerializeField] private AimController aimController;

        [Header("三连击")]
        [SerializeField] private AttackStepData[] combo = CreateDefaultCombo();

        /// <summary>Build（占格道具）提供的攻击伤害倍率（1 = 无变化），由 PlayerStatAggregator 反射注入。</summary>
        private float _damageMultiplier = 1f;

        private const float MinDamageMultiplier = 0.1f;
        private const float MaxDamageMultiplier = 5f;

        /// <summary>连段推进事件：参数为新的 0 基段索引（0/1/2），供 Animator 联动。</summary>
        public event Action<int> ComboStepChanged;

        private int _comboIndex;
        private float _stepStartTime;
        private bool _hitConsumed;
        private bool _attackQueued;
        private bool _attacking;

        public bool IsAttacking { get { return _attacking; } }
        public int ComboIndex { get { return _comboIndex; } }
        public int ComboLength { get { return combo == null ? 0 : combo.Length; } }
        public float DamageMultiplier
        {
            get { return Mathf.Clamp(_damageMultiplier, MinDamageMultiplier, MaxDamageMultiplier); }
        }
        public bool CanQueue
        {
            get
            {
                if (!_attacking || combo == null || _comboIndex >= combo.Length - 1)
                {
                    return false;
                }

                float elapsed = Time.time - _stepStartTime;
                AttackStepData step = combo[_comboIndex];
                return elapsed >= step.ComboWindowStart && elapsed <= Mathf.Max(step.ComboWindowStart, step.ComboWindowEnd);
            }
        }

        private void Awake()
        {
            if (hitResolver == null)
            {
                hitResolver = GetComponent<HitResolver>();
            }

            if (slashEffect == null)
            {
                slashEffect = GetComponentInChildren<RotatingSlashEffect>(true);
            }

            if (thrustEffect == null)
            {
                thrustEffect = GetComponentInChildren<PlayerThrustEffect>(true);
            }

            if (aimController == null)
            {
                aimController = GetComponent<AimController>();
            }

            if (hitResolver != null)
            {
                hitResolver.SetTargetLayers(LayerMask.GetMask("Enemy"));
            }
        }

        public void Configure(
            HitResolver resolver,
            RotatingSlashEffect effect,
            AimController aim,
            AttackStepData[] steps)
        {
            hitResolver = resolver;
            slashEffect = effect;
            aimController = aim;

            if (steps != null && steps.Length > 0)
            {
                combo = steps;
            }

            if (hitResolver != null)
            {
                hitResolver.SetTargetLayers(LayerMask.GetMask("Enemy"));
            }
        }

        /// <summary>
        /// 注入 Build（占格道具）提供的攻击伤害倍率（1 = 无变化），由 PlayerStatAggregator 反射调用。
        /// 夹到 0.1~5 并对 NaN / 无穷兜底；结算时 final = max(1, round(段伤害 × 倍率))。
        /// </summary>
        public void SetDamageMultiplier(float multiplier)
        {
            if (float.IsNaN(multiplier) || float.IsInfinity(multiplier))
            {
                multiplier = 1f;
            }

            _damageMultiplier = Mathf.Clamp(multiplier, MinDamageMultiplier, MaxDamageMultiplier);
        }

        public bool TryBeginAttack()
        {
            if (_attacking || combo == null || combo.Length == 0)
            {
                return false;
            }

            _comboIndex = 0;
            _attackQueued = false;
            _attacking = true;
            StartStep();
            return true;
        }

        /// <summary>在当前连段窗口内记录预输入；真正切换在 TickAttack 的当前段结束时。</summary>
        public void QueueAttack()
        {
            if (_attacking && CanQueue)
            {
                _attackQueued = true;
            }
        }

        /// <summary>推进当前段；返回 false 表示整段连击结束。</summary>
        public bool TickAttack()
        {
            if (!_attacking || combo == null || _comboIndex >= combo.Length)
            {
                return false;
            }

            AttackStepData step = combo[_comboIndex];
            float elapsed = Time.time - _stepStartTime;

            if (!_hitConsumed && elapsed >= step.HitTime)
            {
                ResolveHit(step);
                _hitConsumed = true;
            }

            if (elapsed < step.Duration)
            {
                return true;
            }

            if (_attackQueued && _comboIndex < combo.Length - 1)
            {
                _comboIndex++;
                _attackQueued = false;
                StartStep();
                return true;
            }

            EndAttack();
            return false;
        }

        public void EndAttack()
        {
            if (!_attacking)
            {
                return;
            }

            _attacking = false;
            _attackQueued = false;
            _comboIndex = 0;
            _hitConsumed = false;

            if (hitResolver != null)
            {
                hitResolver.EndSwing();
            }
        }

        public void ResetCombat()
        {
            EndAttack();
        }

        private void StartStep()
        {
            _stepStartTime = Time.time;
            _hitConsumed = false;

            if (hitResolver != null)
            {
                hitResolver.BeginSwing();
                Vector2 previewDir = aimController != null ? aimController.AimDirection : Vector2.right;
                if (previewDir.sqrMagnitude <= 0.0001f)
                {
                    previewDir = Vector2.right;
                }
                hitResolver.SetPreview(combo[_comboIndex].Shape, previewDir);
            }

            if (ComboStepChanged != null)
            {
                ComboStepChanged(_comboIndex);
            }
        }

        private void ResolveHit(AttackStepData step)
        {
            if (hitResolver == null)
            {
                return;
            }

            Vector2 direction = aimController != null ? aimController.AimDirection : Vector2.right;
            if (direction.sqrMagnitude <= 0.0001f)
            {
                direction = Vector2.right;
            }

            // Build 伤害倍率在结算瞬间应用：final = max(1, round(段伤害 × 倍率))，保证至少造成 1 点。
            int finalDamage = Mathf.Max(1, Mathf.RoundToInt(step.Damage * DamageMultiplier));

            DamageInfo damage = new DamageInfo(
                finalDamage,
                gameObject,
                transform.position,
                direction,
                step.KnockbackForce,
                DamageType.Physical);

            hitResolver.Resolve(step.Shape, damage, direction);

            // 表现分派：1/2 段是弧形刀光（外弧贴扇形半径），第 3 段是 Box 直刺，改用直刺光刃，
            // 不再套弧形刀光，避免“直刺判定配横扫特效”的方向错位。
            if (step.Shape.Shape == HitShape.ShapeType.Box)
            {
                EnsureThrustEffect();
                if (thrustEffect != null)
                {
                    Vector2 boxSize = step.Shape.BoxSize;
                    float reach = Mathf.Max(0.2f, step.Shape.ForwardOffset + boxSize.x * 0.5f);
                    thrustEffect.Play(direction, reach, boxSize.y);
                }
            }
            else if (slashEffect != null)
            {
                slashEffect.Play(direction, step.Shape.Radius, step.SweepDegrees);
            }
        }

        /// <summary>
        /// 直刺光刃（PlayerThrustEffect）在预制体上可以不挂：运行时按 SlashFX 的排序层级
        /// 现建一个子物体，保证第三段直刺始终有对应表现，且不需要改预制体结构。
        /// </summary>
        private void EnsureThrustEffect()
        {
            if (thrustEffect != null)
            {
                return;
            }

            SpriteRenderer reference = slashEffect != null ? slashEffect.GetComponent<SpriteRenderer>() : null;
            Transform parent = slashEffect != null ? slashEffect.transform.parent : transform;

            GameObject effectObject = new GameObject("ThrustFX");
            effectObject.transform.SetParent(parent, false);

            SpriteRenderer bladeRenderer = effectObject.AddComponent<SpriteRenderer>();
            if (reference != null)
            {
                bladeRenderer.sortingLayerID = reference.sortingLayerID;
                bladeRenderer.sortingOrder = reference.sortingOrder + 1;
                bladeRenderer.sharedMaterial = reference.sharedMaterial;
                bladeRenderer.color = reference.color;
            }

            thrustEffect = effectObject.AddComponent<PlayerThrustEffect>();
            thrustEffect.Configure(bladeRenderer, transform);
        }

        private void OnDisable()
        {
            EndAttack();
        }

        private static AttackStepData[] CreateDefaultCombo()
        {
            // 时长直接取剪辑 m_StopTime（12fps）：
            // ComboAtk-1 = 10 帧 = 0.8333s，ComboAtk-2 = 6 帧 = 0.5s，ComboAtk-3 = 14 帧 = 1.1667s。
            // HitTime 取“刀光首次接触帧”的采样时间：
            // ComboAtk-1 第 6 帧（0.4167s）、ComboAtk-2 第 3 帧（0.1667s）、ComboAtk-3 第 5 帧（0.3333s）。
            // 连段窗口只覆盖后半段（命中后到剪辑结束前），保证动画完整播放后再接下一段。
            AttackStepData[] steps = new AttackStepData[3];

            steps[0] = new AttackStepData
            {
                Shape = HitShape.Sector(1.1f, 120f, 0.2f),
                Damage = 12,
                Duration = 0.8333333f,
                HitTime = 0.4166667f,
                ComboWindowStart = 0.45f,
                ComboWindowEnd = 0.78f,
                KnockbackForce = 3f,
                SweepDegrees = 50f
            };

            steps[1] = new AttackStepData
            {
                Shape = HitShape.Sector(1.25f, 140f, 0.2f),
                Damage = 15,
                Duration = 0.5f,
                HitTime = 0.1666667f,
                ComboWindowStart = 0.2f,
                ComboWindowEnd = 0.45f,
                KnockbackForce = 3.5f,
                SweepDegrees = 60f
            };

            steps[2] = new AttackStepData
            {
                Shape = HitShape.Box(new Vector2(1.6f, 0.9f), 0.45f),
                Damage = 22,
                Duration = 1.1666667f,
                HitTime = 0.3333333f,
                ComboWindowStart = 0.5f,
                ComboWindowEnd = 1.1f,
                KnockbackForce = 5f,
                SweepDegrees = 80f
            };

            return steps;
        }
    }
}
