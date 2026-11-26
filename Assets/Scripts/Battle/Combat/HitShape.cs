using System;
using UnityEngine;

namespace Rouge.Battle.Combat
{
    /// <summary>
    /// 攻击判定的几何形状。Sector 用于 360° 扇形挥砍；Box 用于带 aimAngle 的矩形突刺/刀光。
    /// 与动画帧解耦：调用方决定何时 Resolve，本结构只描述“打多大范围”。
    /// </summary>
    [Serializable]
    public struct HitShape
    {
        public enum ShapeType
        {
            Sector = 0,
            Box = 1
        }

        [SerializeField] private ShapeType shape;
        [SerializeField] private float radius;
        [SerializeField] private float angle;
        [SerializeField] private Vector2 boxSize;
        [SerializeField] private float forwardOffset;

        public ShapeType Shape { get { return shape; } }
        public float Radius { get { return Mathf.Max(0f, radius); } }
        public float Angle { get { return Mathf.Clamp(angle, 0f, 360f); } }
        public Vector2 BoxSize { get { return new Vector2(Mathf.Max(0f, boxSize.x), Mathf.Max(0f, boxSize.y)); } }
        public float ForwardOffset { get { return forwardOffset; } }

        public static HitShape Sector(float radius, float angle, float forwardOffset = 0f)
        {
            HitShape result = new HitShape();
            result.shape = ShapeType.Sector;
            result.radius = Mathf.Max(0.01f, radius);
            result.angle = Mathf.Clamp(angle, 1f, 360f);
            result.forwardOffset = forwardOffset;
            return result;
        }

        public static HitShape Box(Vector2 size, float forwardOffset = 0f)
        {
            HitShape result = new HitShape();
            result.shape = ShapeType.Box;
            result.boxSize = new Vector2(Mathf.Max(0.01f, size.x), Mathf.Max(0.01f, size.y));
            result.forwardOffset = forwardOffset;
            return result;
        }

        /// <summary>形状中心：角色位置 + 朝向 * forwardOffset。</summary>
        public Vector2 GetCenter(Vector2 origin, Vector2 aimDirection)
        {
            Vector2 direction = aimDirection.sqrMagnitude > 0.000001f ? aimDirection.normalized : Vector2.right;
            return origin + direction * forwardOffset;
        }
    }
}
