using UnityEngine;

namespace Rouge.Battle.Combat
{
    /// <summary>
    /// 直刺光刃表现：运行时程序化生成一张“左端粗、右端收成尖”的光刃 Sprite，
    /// 沿瞄准方向前伸到直刺判定外沿，用于普攻第三段等 <see cref="HitShape.ShapeType.Box"/> 直刺判定。
    /// 与 <see cref="RotatingSlashEffect"/> 的弧形扫光区分：这里不扫掠，只做一次前刺并淡出。
    /// 不依赖任何美术资源，Sprite 为进程内共享缓存。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlayerThrustEffect : MonoBehaviour
    {
        [Header("引用")]
        [Tooltip("光刃渲染器；留空时自动从自身 / 子物体查找，找不到则运行时补挂。")]
        [SerializeField] private SpriteRenderer bladeRenderer;

        [Header("标定")]
        [Tooltip("程序化精灵的世界长度（像素宽 / PPU）；缩放按「目标长度 ÷ 该值」计算。")]
        [SerializeField] private float spriteLengthUnits = 4f;

        [Tooltip("光刃基础厚度（世界单位）；调用方按直刺盒高度再缩放。")]
        [SerializeField] private float baseThickness = 0.6f;

        [Tooltip("光刃起点相对角色中心的前移距离，避免刀光从身体中心冒出来。")]
        [SerializeField] private float startOffset = 0.12f;

        [Header("表现")]
        [SerializeField] private float lifetime = 0.16f;

        [Tooltip("光刃颜色（会乘到程序化贴图上）。")]
        [SerializeField] private Color bladeColor = new Color(1f, 0.96f, 0.8f, 1f);

        [Tooltip("整体透明度随时间衰减。")]
        [SerializeField] private AnimationCurve alphaCurve = new AnimationCurve(
            new Keyframe(0f, 1f), new Keyframe(0.55f, 0.9f), new Keyframe(1f, 0f));

        [Tooltip("长度随时间缩放：起手稍短、命中瞬间最长、收尾回收。")]
        [SerializeField] private AnimationCurve lengthCurve = new AnimationCurve(
            new Keyframe(0f, 0.7f), new Keyframe(0.35f, 1f), new Keyframe(1f, 0.92f));

        private static Sprite s_sharedSprite;
        private static Texture2D s_sharedTexture;

        private Transform _origin;
        private float _age;
        private float _angle;
        private float _length;
        private float _thickness;
        private bool _playing;

        public bool IsPlaying { get { return _playing; } }

        /// <summary>注入渲染器与旋转中心（通常是玩家根节点）。</summary>
        public void Configure(SpriteRenderer renderer, Transform origin)
        {
            if (renderer != null)
            {
                bladeRenderer = renderer;
            }

            if (origin != null)
            {
                _origin = origin;
            }
        }

        private void Awake()
        {
            EnsureRenderer();
            if (_origin == null)
            {
                _origin = transform.parent;
            }

            if (bladeRenderer != null)
            {
                bladeRenderer.enabled = false;
            }
        }

        private void OnDisable()
        {
            _playing = false;
        }

        private void Update()
        {
            if (!_playing || bladeRenderer == null)
            {
                return;
            }

            _age += Time.deltaTime;
            float t = lifetime > 0f ? Mathf.Clamp01(_age / lifetime) : 1f;
            Apply(t);

            if (t >= 1f)
            {
                _playing = false;
                bladeRenderer.enabled = false;
            }
        }

        /// <summary>
        /// 按方向播放一次直刺：<paramref name="reach"/> 为从角色中心到刀尖的世界距离，
        /// <paramref name="hitHeight"/> 为直刺判定盒的高度（用于决定刀光粗细）。
        /// </summary>
        public void Play(Vector2 direction, float reach, float hitHeight)
        {
            if (direction.sqrMagnitude <= 0.000001f)
            {
                return;
            }

            EnsureRenderer();
            if (bladeRenderer == null)
            {
                return;
            }

            _angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
            _length = Mathf.Max(0.2f, reach);
            _thickness = Mathf.Max(0.08f, baseThickness * Mathf.Clamp(hitHeight, 0.2f, 2f));
            _age = 0f;
            _playing = true;

            gameObject.SetActive(true);
            bladeRenderer.enabled = true;
            Apply(0f);
        }

        private void Apply(float t)
        {
            if (bladeRenderer == null)
            {
                return;
            }

            float length = _length * Mathf.Max(0.05f, lengthCurve.Evaluate(t));
            float scaleX = length / Mathf.Max(0.05f, spriteLengthUnits);
            transform.localScale = new Vector3(scaleX, _thickness, 1f);

            Vector2 direction = new Vector2(Mathf.Cos(_angle * Mathf.Deg2Rad), Mathf.Sin(_angle * Mathf.Deg2Rad));
            Vector3 origin = _origin != null ? _origin.position : transform.position;
            transform.position = origin + (Vector3)(direction * (startOffset + length * 0.5f));
            transform.rotation = Quaternion.Euler(0f, 0f, _angle);

            Color color = bladeColor;
            color.a = bladeColor.a * Mathf.Clamp01(alphaCurve.Evaluate(t));
            bladeRenderer.color = color;
        }

        private void EnsureRenderer()
        {
            if (bladeRenderer == null)
            {
                bladeRenderer = GetComponent<SpriteRenderer>();
            }

            if (bladeRenderer == null)
            {
                bladeRenderer = gameObject.AddComponent<SpriteRenderer>();
            }

            if (bladeRenderer.sprite == null)
            {
                bladeRenderer.sprite = GetSharedSprite();
            }
        }

        /// <summary>进程内共享的程序化光刃 Sprite（左端粗、右端收尖，轴心在左端中点）。</summary>
        private static Sprite GetSharedSprite()
        {
            if (s_sharedSprite != null)
            {
                return s_sharedSprite;
            }

            const int width = 64;
            const int height = 16;
            s_sharedTexture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            s_sharedTexture.name = "ThrustBlade_Runtime";
            s_sharedTexture.wrapMode = TextureWrapMode.Clamp;
            s_sharedTexture.filterMode = FilterMode.Bilinear;
            s_sharedTexture.hideFlags = HideFlags.HideAndDontSave;

            Color core = new Color(1f, 1f, 1f, 1f);
            Color edge = new Color(1f, 0.84f, 0.42f, 0.8f);
            Color clear = new Color(1f, 1f, 1f, 0f);
            float centerY = height * 0.5f;

            for (int x = 0; x < width; x++)
            {
                float u = (x + 0.5f) / width;
                // 左端粗、右端收尖（1 - u）^0.55，并叠一个轻微鼓包让刀身更饱满。
                float profile = Mathf.Pow(1f - u, 0.55f) * (0.6f + 0.4f * Mathf.Sin(Mathf.PI * u));
                float half = (height * 0.5f - 1f) * profile;

                for (int y = 0; y < height; y++)
                {
                    float distance = Mathf.Abs(y + 0.5f - centerY);
                    if (distance > half)
                    {
                        s_sharedTexture.SetPixel(x, y, clear);
                        continue;
                    }

                    float ratio = half > 0.001f ? distance / half : 1f;
                    Color color = Color.Lerp(core, edge, Mathf.Clamp01(ratio));
                    color.a = Mathf.Lerp(1f, 0.5f, ratio);
                    s_sharedTexture.SetPixel(x, y, color);
                }
            }

            s_sharedTexture.Apply();
            s_sharedSprite = Sprite.Create(
                s_sharedTexture,
                new Rect(0f, 0f, width, height),
                new Vector2(0f, 0.5f),
                width / 4f);
            s_sharedSprite.name = "ThrustBlade_Runtime";
            return s_sharedSprite;
        }
    }
}
