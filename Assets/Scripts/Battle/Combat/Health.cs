using System;
using UnityEngine;

namespace Rouge.Battle.Combat
{
    /// <summary>
    /// 新伤害链路的受击组件：只负责生命值、无敌窗、死亡与事件，
    /// 不负责移动、动画或 AI。可作为玩家/敌人/可破坏物的通用生命组件。
    /// 旧 Entity 继续保留，Phase 1.3 再逐步切换。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Health : MonoBehaviour, IDamageable
    {
        [Header("生命")]
        [SerializeField] private int maxHp = 100;
        [SerializeField] private int defense = 0;

        [Header("受击规则")]
        [SerializeField] private float invincibleDuration = 0f;
        [SerializeField] private float damageTakenMultiplier = 1f;

        [Header("死亡处理")]
        [SerializeField] private bool disableCollidersOnDeath = true;
        [SerializeField] private bool destroyOnDeath = false;

        private Collider2D[] _colliders;
        private float _invincibleUntil = -1f;

        public int CurrentHp { get; private set; }
        public int MaxHp { get { return Mathf.Max(1, maxHp); } }
        public int Defense { get { return Mathf.Max(0, defense); } }
        public bool IsDead { get; private set; }
        public bool IsInvincible { get { return Time.time < _invincibleUntil; } }
        public float InvincibleDuration { get { return Mathf.Max(0f, invincibleDuration); } }
        public DeathCause LastDeathCause { get; private set; }

        /// <summary>实际扣血后触发，参数为原始伤害与实际扣血量。</summary>
        public event Action<DamageInfo, int> Damaged;

        /// <summary>血量变化（当前值，最大值）。</summary>
        public event Action<int, int> HealthChanged;

        /// <summary>死亡时触发一次。</summary>
        public event Action<DeathCause> Died;

        /// <summary>受击时请求击退；由未来的移动/击退控制器订阅，B10 接入。</summary>
        public event Action<DamageInfo> KnockbackRequested;

        private void Awake()
        {
            maxHp = Mathf.Max(1, maxHp);
            _colliders = GetComponentsInChildren<Collider2D>(true);
            ResetHealth();
        }

        private void OnValidate()
        {
            maxHp = Mathf.Max(1, maxHp);
            defense = Mathf.Max(0, defense);
            invincibleDuration = Mathf.Max(0f, invincibleDuration);
            damageTakenMultiplier = Mathf.Max(0f, damageTakenMultiplier);
        }

        public void TakeDamage(in DamageInfo damage)
        {
            if (IsDead || damage.Amount <= 0 || IsInvincible)
            {
                return;
            }

            int amount = DamageResolver.ResolveAmount(damage, Defense, damageTakenMultiplier);
            if (amount <= 0)
            {
                return;
            }

            CurrentHp = Mathf.Max(0, CurrentHp - amount);
            if (invincibleDuration > 0f)
            {
                _invincibleUntil = Time.time + invincibleDuration;
            }

            Damaged?.Invoke(damage, amount);
            HealthChanged?.Invoke(CurrentHp, MaxHp);
            KnockbackRequested?.Invoke(damage);

            if (CurrentHp <= 0)
            {
                Kill(DeathCause.HpZero);
            }
        }

        /// <summary>兼容旧 IDamageable 调用；走同一套新公式。</summary>
        public void TakeDamage(int amount, Vector2 knockbackDir)
        {
            TakeDamage(new DamageInfo(amount, null, transform.position, knockbackDir));
        }

        public void Heal(int amount)
        {
            if (IsDead || amount <= 0)
            {
                return;
            }

            CurrentHp = Mathf.Min(MaxHp, CurrentHp + amount);
            HealthChanged?.Invoke(CurrentHp, MaxHp);
        }

        public void SetMaxHp(int value, bool refill = false)
        {
            maxHp = Mathf.Max(1, value);
            CurrentHp = refill ? maxHp : Mathf.Min(CurrentHp, maxHp);
            HealthChanged?.Invoke(CurrentHp, MaxHp);
        }

        public void SetCurrentHp(int value)
        {
            if (IsDead)
            {
                return;
            }

            CurrentHp = Mathf.Clamp(value, 0, MaxHp);
            HealthChanged?.Invoke(CurrentHp, MaxHp);
            if (CurrentHp <= 0)
            {
                Kill(DeathCause.HpZero);
            }
        }

        /// <summary>对象池复用、重开战斗时调用；会恢复碰撞体与死亡标记。</summary>
        public void ResetHealth()
        {
            CurrentHp = MaxHp;
            IsDead = false;
            _invincibleUntil = -1f;
            LastDeathCause = DeathCause.HpZero;

            if (_colliders != null)
            {
                for (int i = 0; i < _colliders.Length; i++)
                {
                    if (_colliders[i] != null)
                    {
                        _colliders[i].enabled = true;
                    }
                }
            }
        }

        public void Kill(DeathCause cause)
        {
            if (IsDead)
            {
                return;
            }

            IsDead = true;
            LastDeathCause = cause;
            CurrentHp = 0;

            if (disableCollidersOnDeath && _colliders != null)
            {
                for (int i = 0; i < _colliders.Length; i++)
                {
                    if (_colliders[i] != null)
                    {
                        _colliders[i].enabled = false;
                    }
                }
            }

            Died?.Invoke(cause);

            if (destroyOnDeath)
            {
                Destroy(gameObject);
            }
        }
    }
}
