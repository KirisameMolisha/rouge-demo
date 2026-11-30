using UnityEngine;

namespace Rouge.Battle.Combat
{
    /// <summary>
    /// 程序旋转刀光：把一张朝右的 Sprite 按 AimAngle 旋转，并在生命周期内扫过 sweepDegrees。
    /// 不依赖多方向动画帧；可由对象池复用，默认播放完自动 SetActive(false)。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RotatingSlashEffect : MonoBehaviour
    {
        [Header("引用")]
        [SerializeField] private SpriteRenderer slashRenderer;
        [SerializeField] private Transform pivot;

        [Header("表现")]
        [SerializeField] private float lifetime = 0.18f;
        [SerializeField] private float defaultSweepDegrees = 40f;
        [SerializeField] private float forwardOffset = 0.35f;
        [SerializeField] private bool scaleWithRadius = true;
        [SerializeField] private float radiusScale = 1f;

        [Header("形状标定（内弧贴玩家 / 外弧贴判定半径）")]
        [Tooltip("精灵中「从轴心到刀光外沿」的长度（世界单位）。Joanna 的 SlashFX 约 0.79（38px / 48PPU）。")]
        [SerializeField] private float spriteReachUnits = 0.79f;

        [Tooltip("刀光贴图自身的倾斜角补偿（度）：贴图长轴与 +X 的夹角，用正值把它扳回瞄准方向。SlashFX 约 25°。")]
        [SerializeField] private float spriteAngleOffset = 25f;

        [Tooltip("刀光厚度缩放（1 = 保持贴图原始厚度）。")]
        [SerializeField] private float thicknessScale = 1f;

        [Tooltip("开启时把刀光内沿固定在轴心处、外沿缩放到 radius；关闭则退回旧行为（radius 直接当缩放倍率）。")]
        [SerializeField] private bool anchorInnerEdgeToPivot = true;

        [Header("曲线")]
        [SerializeField] private AnimationCurve alphaCurve = new AnimationCurve(
            new Keyframe(0f, 1f), new Keyframe(1f, 0f));
        [SerializeField] private AnimationCurve scaleCurve = new AnimationCurve(
            new Keyframe(0f, 0.85f), new Keyframe(0.5f, 1.1f), new Keyframe(1f, 0.9f));

        [Header("结束行为")]
        [SerializeField] private bool autoDisableOnComplete = true;
        [SerializeField] private bool destroyOnComplete = false;

        private Color _baseColor = Color.white;
        private Vector3 _baseScale = Vector3.one;
        private float _age;
        private float _aimAngle;
        private float _radius = 1f;
        private float _sweep;
        private bool _playing;
        private bool _warned;

        private void Awake()
        {
            if (slashRenderer == null)
            {
                slashRenderer = GetComponent<SpriteRenderer>();
            }

            if (pivot == null)
            {
                pivot = transform.parent;
            }

            if (slashRenderer != null)
            {
                _baseColor = slashRenderer.color;
            }

            _baseScale = transform.localScale;
        }

        /// <summary>按方向播放；radius 用于缩放，sweepDegrees 为整个生命周期扫过的角度。</summary>
        public void Play(Vector2 aimDirection, float radius, float sweepDegrees = float.NaN)
        {
            if (aimDirection.sqrMagnitude <= 0.000001f)
            {
                return;
            }

            float angle = Mathf.Atan2(aimDirection.y, aimDirection.x) * Mathf.Rad2Deg;
            if (angle < 0f)
            {
                angle += 360f;
            }

            PlayAngle(angle, radius, sweepDegrees);
        }

        /// <summary>按 0–360° 角度播放；可直接传 AimController.AimAngle。</summary>
        public void PlayAngle(float aimAngle, float radius, float sweepDegrees = float.NaN)
        {
            if (slashRenderer == null)
            {
                slashRenderer = GetComponent<SpriteRenderer>();
            }

            if (slashRenderer == null)
            {
                if (!_warned)
                {
                    _warned = true;
                    Debug.LogWarning("RotatingSlashEffect 缺少 SpriteRenderer，已跳过播放。", this);
                }
                return;
            }

            gameObject.SetActive(true);
            enabled = true;

            _aimAngle = aimAngle;
            _radius = Mathf.Max(0.01f, radius);
            _sweep = float.IsNaN(sweepDegrees) ? defaultSweepDegrees : sweepDegrees;
            _age = 0f;
            _playing = true;

            if (pivot == null)
            {
                pivot = transform.parent;
            }

            slashRenderer.enabled = true;
            Apply(0f);
        }

        private void Update()
        {
            if (!_playing)
            {
                return;
            }

            _age += Time.deltaTime;
            float t = lifetime > 0f ? Mathf.Clamp01(_age / lifetime) : 1f;
            Apply(t);

            if (t >= 1f)
            {
                Finish();
            }
        }

        private void Apply(float t)
        {
            Vector2 direction = new Vector2(Mathf.Cos(_aimAngle * Mathf.Deg2Rad), Mathf.Sin(_aimAngle * Mathf.Deg2Rad));
            if (pivot != null)
            {
                transform.position = pivot.position + (Vector3)(direction * forwardOffset);
            }

            float angle = _aimAngle - _sweep * 0.5f + _sweep * t;
            transform.rotation = Quaternion.Euler(0f, 0f, angle + spriteAngleOffset);

            float scale = 1f;
            if (scaleWithRadius)
            {
                if (anchorInnerEdgeToPivot)
                {
                    // 内沿贴在轴心（玩家身上）、外沿推到 radius：刀光扫出的外弧正好贴合扇形判定边界。
                    float reach = Mathf.Max(0.05f, _radius - Mathf.Max(0f, forwardOffset));
                    scale = (reach / Mathf.Max(0.05f, spriteReachUnits)) * radiusScale;
                }
                else
                {
                    scale = _radius * radiusScale;
                }
            }

            // 长度恒等于「判定半径 − 起始偏移」，保证外弧始终贴合命中边界；
            // 原有 scaleCurve 改为作用在厚度上，只保留轻微的呼吸感，不再让判定范围随曲线抖动。
            float thicknessPulse = Mathf.Max(0.05f, scaleCurve.Evaluate(t));
            transform.localScale = new Vector3(
                _baseScale.x * scale,
                _baseScale.y * scale * Mathf.Max(0.05f, thicknessScale) * thicknessPulse,
                _baseScale.z);

            Color color = _baseColor;
            color.a = _baseColor.a * alphaCurve.Evaluate(t);
            slashRenderer.color = color;
        }

        private void Finish()
        {
            _playing = false;

            if (destroyOnComplete)
            {
                Destroy(gameObject);
                return;
            }

            if (autoDisableOnComplete)
            {
                gameObject.SetActive(false);
            }
            else
            {
                enabled = false;
            }
        }

        private void OnDisable()
        {
            _playing = false;
        }
    }
}
