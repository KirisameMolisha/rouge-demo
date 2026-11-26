using System;
using UnityEngine;

namespace Rouge.Battle.Combat
{
    public enum VisualFacingMode
    {
        SpriteFlip = 0,
        VisualRootScale = 1
    }

    /// <summary>
    /// 表现朝向：只做 SpriteRenderer.flipX 或视觉根节点 localScale.x 翻转。
    /// 不再依赖双朝向动画/Animator，360° 瞄准角度由 AimController 单独维护。
    /// 逻辑朝向 FacingSign 只有 ±1，供移动、拾取、UI 等需要“面朝左/右”的系统读取。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VisualFacing : MonoBehaviour
    {
        [Header("表现引用")]
        [SerializeField] private Transform visualRoot;
        [SerializeField] private SpriteRenderer[] spriteRenderers;

        [Header("翻转方式")]
        [SerializeField] private VisualFacingMode mode = VisualFacingMode.SpriteFlip;

        [Header("朝向规则")]
        [Tooltip("水平分量小于该值时不改变朝向，避免正上/正下瞄准时来回翻。")]
        [SerializeField] private float horizontalDeadZone = 0.05f;
        [SerializeField] private bool startFacingRight = true;

        public int FacingSign { get; private set; }
        public bool IsFacingRight { get { return FacingSign > 0; } }

        public event Action<int> FacingChanged;

        private void Awake()
        {
            if (visualRoot == null)
            {
                visualRoot = transform;
            }

            if (spriteRenderers == null || spriteRenderers.Length == 0)
            {
                spriteRenderers = visualRoot.GetComponentsInChildren<SpriteRenderer>(true);
            }

            FacingSign = startFacingRight ? 1 : -1;
            ApplyFacing();
        }

        /// <summary>设置逻辑朝向：sign &gt;= 0 朝右，否则朝左。</summary>
        public void SetFacing(int sign)
        {
            int next = sign >= 0 ? 1 : -1;
            if (next == FacingSign)
            {
                return;
            }

            FacingSign = next;
            ApplyFacing();
            FacingChanged?.Invoke(FacingSign);
        }

        /// <summary>根据方向设置朝向；水平分量在死区内时保持原朝向。</summary>
        public void SetFacingFromDirection(Vector2 direction)
        {
            if (Mathf.Abs(direction.x) < horizontalDeadZone)
            {
                return;
            }

            SetFacing(direction.x >= 0f ? 1 : -1);
        }

        private void ApplyFacing()
        {
            if (mode == VisualFacingMode.VisualRootScale)
            {
                if (visualRoot == null)
                {
                    return;
                }

                Vector3 scale = visualRoot.localScale;
                scale.x = Mathf.Abs(scale.x) * FacingSign;
                visualRoot.localScale = scale;
                return;
            }

            if (spriteRenderers == null)
            {
                return;
            }

            bool flip = FacingSign < 0;
            for (int i = 0; i < spriteRenderers.Length; i++)
            {
                if (spriteRenderers[i] != null)
                {
                    spriteRenderers[i].flipX = flip;
                }
            }
        }

        private void OnValidate()
        {
            horizontalDeadZone = Mathf.Max(0f, horizontalDeadZone);
        }
    }
}
