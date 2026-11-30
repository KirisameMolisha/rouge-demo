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

        /// <summary>
        /// 受击剪辑实际时长（秒）。EnemyBrain 用它保证 Hurt 状态不会早于动画结束，
        /// 找不到剪辑时返回 0，由调用方回退到 EnemyStats.hurtDuration。
        /// </summary>
        public float HurtClipLength
        {
            get { return GetStateClipLength("hurt", ref _hurtClipLength); }
        }

        /// <summary>攻击剪辑实际时长（秒）；找不到时返回 0。</summary>
        public float AttackClipLength
        {
            get { return GetStateClipLength("attack", ref _attackClipLength); }
        }

        private float _hurtClipLength;
        private float _attackClipLength;

        /// <summary>
        /// 按状态名在 Animator Controller 的剪辑里反查时长：先精确匹配剪辑名，
        /// 再退化为「剪辑名包含状态名」（如 Skeleton_Hurt / Skeleton_Attack）。
        /// </summary>
        private float GetStateClipLength(string stateName, ref float cache)
        {
            if (cache > 0f)
            {
                return cache;
            }

            if (animator == null)
            {
                animator = GetComponent<Animator>();
            }

            if (animator == null || animator.runtimeAnimatorController == null || string.IsNullOrEmpty(stateName))
            {
                return 0f;
            }

            AnimationClip[] clips = animator.runtimeAnimatorController.animationClips;
            if (clips == null || clips.Length == 0)
            {
                return 0f;
            }

            AnimationClip exact = null;
            AnimationClip partial = null;
            for (int i = 0; i < clips.Length; i++)
            {
                AnimationClip clip = clips[i];
                if (clip == null)
                {
                    continue;
                }

                if (string.Equals(clip.name, stateName, System.StringComparison.OrdinalIgnoreCase))
                {
                    exact = clip;
                    break;
                }

                if (partial == null && clip.name.IndexOf(stateName, System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    partial = clip;
                }
            }

            AnimationClip resolved = exact != null ? exact : partial;
            if (resolved == null)
            {
                return 0f;
            }

            cache = Mathf.Max(0f, resolved.length);
            return cache;
        }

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
                // 受击打断攻击：清掉攻击 trigger 并立即推进一次状态机。
                // 若只在攻击收尾的过渡窗口里排队 hurt trigger，会被过渡吞掉，
                // 表现为“大脑已进入 Hurt、动画却仍停在 Attack”。
                animator.ResetTrigger("attack");
                animator.SetTrigger("hurt");
                animator.Update(0f);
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
