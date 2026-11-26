using UnityEngine;
using Rouge.Battle.Combat;

namespace Rouge.Battle.EnemySystem
{
    /// <summary>敌人表现层：横向翻面、受击闪色与 Animator 参数；不写 AI/数值。</summary>
    [DisallowMultipleComponent]
    public sealed class EnemyView : MonoBehaviour
    {
        [SerializeField] private VisualFacing visualFacing;
        [SerializeField] private HurtFeedback hurtFeedback;
        [SerializeField] private SpriteRenderer[] renderers;
        [SerializeField] private Animator animator;

        public SpriteRenderer[] Renderers { get { return renderers; } }

        private void Awake()
        {
            if (visualFacing == null) visualFacing = GetComponent<VisualFacing>();
            if (hurtFeedback == null) hurtFeedback = GetComponent<HurtFeedback>();
            if (animator == null) animator = GetComponent<Animator>();
            if (renderers == null || renderers.Length == 0) renderers = GetComponentsInChildren<SpriteRenderer>(true);

            if (animator != null)
            {
                animator.applyRootMotion = false;
            }
        }

        public void Configure(VisualFacing facing, HurtFeedback feedback, SpriteRenderer[] spriteRenderers)
        {
            visualFacing = facing;
            hurtFeedback = feedback;
            renderers = spriteRenderers;
        }

        public void FaceDirection(Vector2 direction)
        {
            if (visualFacing != null && Mathf.Abs(direction.x) > 0.05f)
            {
                visualFacing.SetFacingFromDirection(direction);
            }
        }

        public void SetMoving(bool moving)
        {
            if (animator != null)
            {
                animator.SetBool("isMoving", moving);
            }
        }

        public void PlayAttack()
        {
            if (animator != null)
            {
                animator.SetTrigger("attack");
            }
        }

        public void PlayHurt()
        {
            if (hurtFeedback != null)
            {
                hurtFeedback.PlayHurtFlash();
            }

            if (animator != null)
            {
                animator.SetTrigger("hurt");
            }
        }

        public void PlayDeath()
        {
            if (animator != null)
            {
                animator.SetTrigger("death");
            }
        }

        public void ResetView()
        {
            if (hurtFeedback != null)
            {
                hurtFeedback.ResetNow();
            }

            if (animator != null)
            {
                animator.Rebind();
                animator.SetBool("isMoving", false);
                animator.ResetTrigger("attack");
                animator.ResetTrigger("hurt");
                animator.ResetTrigger("death");
                animator.Play("idle", 0, 0f);
            }
        }
    }
}
