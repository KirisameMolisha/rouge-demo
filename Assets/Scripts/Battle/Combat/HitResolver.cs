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
        [SerializeField] private Color previewGizmoColor = new Color(0.25f, 0.9f, 1f, 0.9f);
        [SerializeField] private Color activeHitGizmoColor = new Color(1f, 0.2f, 0.1f, 1f);

        private Collider2D[] _overlapBuffer;
        private ContactFilter2D _filter;
        private readonly HashSet<int> _hitThisSwing = new HashSet<int>();
        private bool _swingActive;
        private float _hitHighlightUntil;

        private bool _hasLastCast;
        private HitShape _lastShape;
        private Vector2 _lastAimDirection = Vector2.right;
        private Vector2 _lastCenter;
        private float _lastAngle;

        public event Action<IDamageable, DamageInfo> Hit;

        public int LastHitCount { get; private set; }
        public bool IsSwingActive { get { return _swingActive; } }
        public LayerMask TargetLayers { get { return targetLayers; } }

        /// <summary>是否绘制攻击判定调试示意线（序列化默认开启）。</summary>
        public bool DrawGizmosEnabled { get { return drawGizmos; } }

        /// <summary>是否已有可绘制的判定预览（SetPreview / Resolve 之后为 true）。</summary>
        public bool HasPreview { get { return _hasLastCast; } }

        /// <summary>最近一次预览 / 判定的形状。</summary>
        public HitShape PreviewShape { get { return _lastShape; } }

        /// <summary>最近一次预览 / 判定的中心点（世界坐标）。</summary>
        public Vector2 PreviewCenter { get { return _lastCenter; } }

        /// <summary>最近一次预览 / 判定的朝向（已归一化）。</summary>
        public Vector2 PreviewDirection { get { return _lastAimDirection; } }

        /// <summary>最近一次预览 / 判定的角度（0–360°）。</summary>
        public float PreviewAngle { get { return _lastAngle; } }

        /// <summary>
        /// 调试示意线当前是否处于可见窗口：有预览，且处于挥砍期间或命中高亮窗口内。
        /// 编辑态由 OnDrawGizmosSelected 负责绘制，这里同样视为可见。
        /// </summary>
        public bool IsGizmoVisible
        {
            get
            {
                if (!drawGizmos || !_hasLastCast)
                {
                    return false;
                }

                if (!Application.isPlaying)
                {
                    return true;
                }

                return _swingActive || Time.time < _hitHighlightUntil;
            }
        }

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

        /// <summary>更新攻击判定示意线预览（在挥砍开始时调用，使整个攻击期间可见）。</summary>
        public void SetPreview(HitShape shape, Vector2 aimDirection)
        {
            Vector2 direction = aimDirection.sqrMagnitude > 0.000001f ? aimDirection.normalized : Vector2.right;
            float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
            _hasLastCast = true;
            _lastShape = shape;
            _lastAimDirection = direction;
            _lastCenter = shape.GetCenter(transform.position, direction);
            _lastAngle = angle;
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
                    // 贴身豁免：本体已位于目标碰撞体内时方向向量退化（贴到重合时 aimDirection 可能
                    // 落到任意方向甚至反向），角度判定不再有意义；否则会出现「越贴近越打不中」。
                    if (!collider.OverlapPoint(transform.position))
                    {
                        // 角度过滤以「本体位置」为原点：ForwardOffset 只用于命中圆心的前移补偿。
                        // 若用前移后的圆心算角度，目标贴身时 toTarget 会反向（dot≈-1），
                        // 导致越贴近越打不中；扇形方向语义仍以本体到目标的方向为准。
                        Vector2 toTarget = (Vector2)collider.bounds.center - (Vector2)transform.position;
                        if (toTarget.sqrMagnitude > 0.000001f && Vector2.Dot(toTarget.normalized, aimDirection) < cosHalf)
                        {
                            continue;
                        }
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
            _hitHighlightUntil = Time.time + 0.18f;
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
            // 必须包含 Trigger：宝箱/可破坏物改用 Trigger 碰撞体后仍要能被普通攻击命中打碎。
            _filter.useTriggers = true;
            _filter.useLayerMask = true;
            _filter.layerMask = targetLayers;
        }

        private void OnDrawGizmos()
        {
            if (!drawGizmos || !_hasLastCast || !Application.isPlaying)
            {
                return;
            }

            bool highlight = Time.time < _hitHighlightUntil;
            if (!_swingActive && !highlight)
            {
                return;
            }

            DrawShapeGizmo(highlight ? activeHitGizmoColor : previewGizmoColor);
        }

        private void OnDrawGizmosSelected()
        {
            if (!drawGizmos || !_hasLastCast)
            {
                return;
            }

            if (Application.isPlaying && (_swingActive || Time.time < _hitHighlightUntil))
            {
                return;
            }

            DrawShapeGizmo(previewGizmoColor);
        }

        private void DrawShapeGizmo(Color color)
        {
            Gizmos.color = color;
            if (_lastShape.Shape == HitShape.ShapeType.Sector)
            {
                float half = _lastShape.Angle * 0.5f;
                int steps = Mathf.Clamp(Mathf.RoundToInt(_lastShape.Angle / 6f), 4, 60);
                Vector2 dir = _lastAimDirection.sqrMagnitude > 0.000001f ? _lastAimDirection.normalized : Vector2.right;
                Vector2 prev = _lastCenter + Rotate(dir, -half) * _lastShape.Radius;
                Gizmos.DrawLine(_lastCenter, prev);
                for (int i = 1; i <= steps; i++)
                {
                    float angle = -half + _lastShape.Angle * (i / (float)steps);
                    Vector2 next = _lastCenter + Rotate(dir, angle) * _lastShape.Radius;
                    Gizmos.DrawLine(prev, next);
                    prev = next;
                }
                Gizmos.DrawLine(_lastCenter, prev);
                Gizmos.DrawWireSphere(_lastCenter, 0.06f);
            }
            else
            {
                Matrix4x4 previous = Gizmos.matrix;
                Gizmos.matrix = Matrix4x4.TRS(_lastCenter, Quaternion.Euler(0f, 0f, _lastAngle), Vector3.one);
                Gizmos.DrawWireCube(Vector3.zero, new Vector3(_lastShape.BoxSize.x, _lastShape.BoxSize.y, 0.02f));
                Gizmos.matrix = previous;
                Gizmos.DrawWireSphere(_lastCenter, 0.06f);
            }
        }

        private static Vector2 Rotate(Vector2 v, float degrees)
        {
            float rad = degrees * Mathf.Deg2Rad;
            float cos = Mathf.Cos(rad);
            float sin = Mathf.Sin(rad);
            return new Vector2(v.x * cos - v.y * sin, v.x * sin + v.y * cos);
        }
    }
}
