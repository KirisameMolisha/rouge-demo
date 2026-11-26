using System;
using System.Collections.Generic;
using UnityEngine;

namespace Rouge.Battle.Combat
{
    /// <summary>
    /// 360° 攻击判定器：与动画帧解耦，由攻击状态显式调用 BeginSwing / Resolve / EndSwing。
    /// 支持扇形（Sector）与带 aimAngle 的旋转矩形（Box），使用预分配 Collider2D 缓冲，避免每次攻击 GC。
    /// 旧的 AttackHitbox 保留给现有 PlayerAttackState 编译，Phase 1.3 再替换。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HitResolver : MonoBehaviour
    {
        [Header("目标")]
        [Tooltip("只检测这些 Layer；默认 Everything，接入时建议设为 Enemy 或 Player。")]
        [SerializeField] private LayerMask targetLayers = ~0;

        [Tooltip("单次重叠最多缓存的 Collider2D 数量；命中很多时只处理前 N 个。")]
        [SerializeField] private int maxHits = 32;

        [Header("调试")]
        [SerializeField] private bool drawGizmos = true;
        [SerializeField] private Color gizmoColor = new Color(1f, 0.35f, 0.2f, 0.35f);

        private Collider2D[] _overlapBuffer;
        private ContactFilter2D _filter;
        private readonly HashSet<int> _hitThisSwing = new HashSet<int>();
        private bool _swingActive;

        private bool _hasLastCast;
        private HitShape _lastShape;
        private Vector2 _lastAimDirection = Vector2.right;
        private Vector2 _lastCenter;
        private float _lastAngle;

        public event Action<IDamageable, DamageInfo> Hit;

        public int LastHitCount { get; private set; }
        public bool IsSwingActive { get { return _swingActive; } }
        public LayerMask TargetLayers { get { return targetLayers; } }

        private void Awake()
        {
            EnsureBuffers();
            ConfigureFilter();
        }

        private void OnValidate()
        {
            maxHits = Mathf.Max(1, maxHits);
            ConfigureFilter();
        }

        public void SetTargetLayers(LayerMask mask)
        {
            targetLayers = mask;
            ConfigureFilter();
        }

        /// <summary>开始一次挥砍：清空本次去重集合。一次攻击只调用一次。</summary>
        public void BeginSwing()
        {
            EnsureBuffers();
            _hitThisSwing.Clear();
            _swingActive = true;
        }

        /// <summary>结束一次挥砍。忘记调用会导致下一次攻击沿用旧去重集合。</summary>
        public void EndSwing()
        {
            _swingActive = false;
        }

        /// <summary>用世界方向结算一次判定。direction 为零时退回 +X。</summary>
        public int Resolve(HitShape shape, in DamageInfo damage, Vector2 aimDirection)
        {
            Vector2 direction = aimDirection.sqrMagnitude > 0.000001f ? aimDirection.normalized : Vector2.right;
            float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
            return ResolveInternal(shape, damage, direction, angle);
        }

        /// <summary>用 0–360° 角度结算；适合 AimController.AimAngle 直接传入。</summary>
        public int Resolve(HitShape shape, in DamageInfo damage, float aimAngle)
        {
            float radians = aimAngle * Mathf.Deg2Rad;
            Vector2 direction = new Vector2(Mathf.Cos(radians), Mathf.Sin(radians));
            return ResolveInternal(shape, damage, direction, aimAngle);
        }

        private int ResolveInternal(HitShape shape, in DamageInfo damage, Vector2 aimDirection, float aimAngle)
        {
            EnsureBuffers();
            ConfigureFilter();

            if (!_swingActive)
            {
                BeginSwing();
            }

            LastHitCount = 0;
            Vector2 center = shape.GetCenter(transform.position, aimDirection);
            int count;

            if (shape.Shape == HitShape.ShapeType.Sector)
            {
                count = Physics2D.OverlapCircle(center, shape.Radius, _filter, _overlapBuffer);
            }
            else
            {
                count = Physics2D.OverlapBox(center, shape.BoxSize, aimAngle, _filter, _overlapBuffer);
            }

            float halfAngle = shape.Angle * 0.5f;
            float cosHalf = Mathf.Cos(halfAngle * Mathf.Deg2Rad);
            bool filterByAngle = shape.Shape == HitShape.ShapeType.Sector && halfAngle < 180f;
            IDamageable owner = GetComponentInParent<IDamageable>();

            for (int i = 0; i < count; i++)
            {
                Collider2D collider = _overlapBuffer[i];
                if (collider == null)
                {
                    continue;
                }

                // 不打自己：自身/子碰撞体，或与挂载者同一个 IDamageable。
                if (collider.transform == transform || collider.transform.IsChildOf(transform))
                {
                    continue;
                }

                IDamageable target = collider.GetComponentInParent<IDamageable>();
                if (target == null || (owner != null && ReferenceEquals(owner, target)))
                {
                    continue;
                }

                if (filterByAngle)
                {
                    Vector2 toTarget = (Vector2)collider.bounds.center - center;
                    if (toTarget.sqrMagnitude > 0.000001f && Vector2.Dot(toTarget.normalized, aimDirection) < cosHalf)
                    {
                        continue;
                    }
                }

                Component targetComponent = target as Component;
                int targetId = targetComponent != null ? targetComponent.GetInstanceID() : target.GetHashCode();
                if (!_hitThisSwing.Add(targetId))
                {
                    continue;
                }

                DamageInfo applied = damage.WithHitPoint(collider.ClosestPoint(center));
                target.TakeDamage(in applied);
                LastHitCount++;
                Hit?.Invoke(target, applied);
            }

            _hasLastCast = true;
            _lastShape = shape;
            _lastAimDirection = aimDirection;
            _lastCenter = center;
            _lastAngle = aimAngle;
            return LastHitCount;
        }

        private void EnsureBuffers()
        {
            int size = Mathf.Max(1, maxHits);
            if (_overlapBuffer == null || _overlapBuffer.Length != size)
            {
                _overlapBuffer = new Collider2D[size];
            }
        }

        private void ConfigureFilter()
        {
            _filter = new ContactFilter2D();
            _filter.useTriggers = false;
            _filter.useLayerMask = true;
            _filter.layerMask = targetLayers;
        }

        private void OnDrawGizmosSelected()
        {
            if (!drawGizmos || !_hasLastCast)
            {
                return;
            }

            Gizmos.color = gizmoColor;
            if (_lastShape.Shape == HitShape.ShapeType.Sector)
            {
                Gizmos.DrawWireSphere(_lastCenter, _lastShape.Radius);
                float half = _lastShape.Angle * 0.5f;
                Quaternion left = Quaternion.Euler(0f, 0f, _lastAngle - half);
                Quaternion right = Quaternion.Euler(0f, 0f, _lastAngle + half);
                Gizmos.DrawLine(_lastCenter, _lastCenter + (Vector2)(left * Vector3.right) * _lastShape.Radius);
                Gizmos.DrawLine(_lastCenter, _lastCenter + (Vector2)(right * Vector3.right) * _lastShape.Radius);
            }
            else
            {
                Matrix4x4 previous = Gizmos.matrix;
                Gizmos.matrix = Matrix4x4.TRS(_lastCenter, Quaternion.Euler(0f, 0f, _lastAngle), Vector3.one);
                Gizmos.DrawWireCube(Vector3.zero, new Vector3(_lastShape.BoxSize.x, _lastShape.BoxSize.y, 0f));
                Gizmos.matrix = previous;
            }
        }
    }
}
