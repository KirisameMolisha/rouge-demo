using System.Collections.Generic;
using Rouge.Battle.EnemySystem;
using UnityEngine;

namespace Rouge.Battle.Loot
{
    /// <summary>
    /// ▸ 模块：SoundRipple（声响波纹 / 开箱警戒圈）
    ///   是什么：容器读条、开盖、被破坏、尸体搜刮时向外扩散的一圈"声音"，既是给玩家的可视警戒提示，
    ///           也是敌人听觉的触发源（半径内未进战的敌人会被吸引到声源处侦查）。
    ///   怎么画：不依赖任何美术资源——运行时用 <see cref="LineRenderer"/> 程序化画圆环（可改用 Sprite 缩放）；
    ///           有预制体就走 <see cref="LootObjectPool"/> 复用，没有预制体就运行时自建、播完自毁。
    ///   怎么触发敌人：<see cref="AlertEnemies"/> 用 <c>Physics2D.OverlapCircleNonAlloc</c> 找半径内的
    ///                 <see cref="EnemyBrain"/>，逐个调用 <c>NotifySoundAlert(origin, radius)</c>（同帧去重）。
    ///   注意：波纹只是"通知"，敌人是否真的来侦查由 EnemyBrain 决定（已进战则保持追击）。
    /// </summary>
    [AddComponentMenu("Rouge/搜刮/声响波纹")]
    [DisallowMultipleComponent]
    public sealed class SoundRipple : MonoBehaviour
    {
        private const int OverlapBufferSize = 64;

        private static readonly Collider2D[] OverlapBuffer = new Collider2D[OverlapBufferSize];
        private static readonly HashSet<int> AlertedBrains = new HashSet<int>();
        private static Material _sharedRingMaterial;

        [Header("表现：圆环")]
        [SerializeField]
        [Tooltip("圆环渲染器；留空则运行时自动创建子物体 + LineRenderer。")]
        private LineRenderer ringRenderer;

        [SerializeField, Min(8)]
        [Tooltip("圆周分段数，越高越圆滑。")]
        private int segments = 48;

        [SerializeField, Min(0.05f)]
        [Tooltip("一圈扩散的总时长（秒）。")]
        private float duration = 0.55f;

        [SerializeField, Min(0f)]
        [Tooltip("起始半径（米）。")]
        private float startRadius = 0.15f;

        [SerializeField, Min(0f)]
        [Tooltip("线宽（米）。")]
        private float lineWidth = 0.055f;

        [SerializeField]
        [Tooltip("圆环颜色（alpha 会随时间衰减）。")]
        private Color ringColor = new Color(1f, 0.84f, 0.35f, 0.9f);

        [SerializeField]
        [Tooltip("半径随时间变化的曲线（0=起始，1=最大）。")]
        private AnimationCurve radiusOverLife = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

        [SerializeField]
        [Tooltip("透明度随时间变化的曲线（1=不透明，0=消失）。")]
        private AnimationCurve alphaOverLife = AnimationCurve.EaseInOut(0f, 1f, 1f, 0f);

        [SerializeField]
        [Tooltip("排序层名；留空用 Default。层不存在时自动跳过，不会报错。")]
        private string sortingLayerName = "Default";

        [SerializeField]
        [Tooltip("排序序号，默认压在角色下方、地面之上。")]
        private int sortingOrder = -5;

        [SerializeField]
        [Tooltip("可选的 Sprite 圆环（与 LineRenderer 二选一；有它时优先缩放 Sprite）。")]
        private SpriteRenderer ringSprite;

        [Header("警戒（触发敌人听觉）")]
        [SerializeField]
        [Tooltip("是否在触发瞬间通知半径内的敌人。")]
        private bool alertEnemiesOnEmit = true;

        [SerializeField]
        [Tooltip("敌人所在层；留空则运行时取 \"Enemy\" 层，再没有就搜全部层。")]
        private LayerMask enemyMask;

        [SerializeField, Min(1)]
        [Tooltip("一次波纹最多通知多少个敌人（防止大半径时开销过大）。")]
        private int maxAlertTargets = 48;

        private float _age;
        private float _targetRadius;
        private bool _playing;
        private bool _fromPool;

        /// <summary>是否正在播放。</summary>
        public bool IsPlaying
        {
            get { return _playing; }
        }

        /// <summary>解析后的敌人层遮罩（给需要"只报警不放波纹"的调用方复用）。</summary>
        public LayerMask ResolvedEnemyMask
        {
            get { return ResolveEnemyMask(enemyMask); }
        }

        /// <summary>
        /// 生成一圈波纹（有预制体走池，没有就运行时自建）。
        /// </summary>
        /// <param name="prefab">波纹预制体，可为 null。</param>
        /// <param name="origin">声源世界坐标。</param>
        /// <param name="radius">声响半径（米）。</param>
        /// <param name="parent">挂载父级，可为 null。</param>
        public static SoundRipple Emit(GameObject prefab, Vector2 origin, float radius, Transform parent = null)
        {
            if (radius <= 0.01f)
            {
                return null;
            }

            SoundRipple instance = null;
            bool fromPool = false;

            if (prefab != null)
            {
                GameObject pooled = LootObjectPool.Get(prefab, origin, Quaternion.identity, parent);
                if (pooled != null)
                {
                    instance = pooled.GetComponent<SoundRipple>();
                    fromPool = instance != null;
                }
            }

            if (instance == null)
            {
                GameObject go;
                if (prefab != null)
                {
                    go = Object.Instantiate(prefab, origin, Quaternion.identity, parent);
                }
                else
                {
                    go = new GameObject("SoundRipple");
                    go.transform.SetParent(parent, false);
                    go.transform.position = origin;
                }

                instance = go.GetComponent<SoundRipple>();
                if (instance == null)
                {
                    instance = go.AddComponent<SoundRipple>();
                }
            }

            instance._fromPool = fromPool;
            instance.Play(origin, radius);
            return instance;
        }

        /// <summary>
        /// 重载：Inspector 里直接拖 <see cref="SoundRipple"/> 组件时使用（LootContainer / CorpseLootable 的字段类型）。
        /// </summary>
        public static SoundRipple Emit(SoundRipple prefab, Vector2 origin, float radius, Transform parent = null)
        {
            if (prefab == null)
            {
                return Emit((GameObject)null, origin, radius, parent);
            }

            return Emit(prefab.gameObject, origin, radius, parent);
        }

        /// <summary>只报警、不放波纹（给"关闭波纹表现但仍要吸引敌人"的场合）。</summary>
        public static int EmitAlertOnly(Vector2 origin, float radius, LayerMask mask, int maxTargets = 48)
        {
            return AlertEnemies(origin, radius, ResolveEnemyMask(mask), maxTargets);
        }

        /// <summary>播一圈波纹并（可选）立刻通知敌人。</summary>
        public void Play(Vector2 origin, float radius, bool alertNow = true)
        {
            transform.position = new Vector3(origin.x, origin.y, transform.position.z);
            _targetRadius = Mathf.Max(0.01f, radius);
            _age = 0f;
            _playing = true;

            if (!gameObject.activeSelf)
            {
                gameObject.SetActive(true);
            }

            EnsureVisuals();
            ApplyRadius(Mathf.Max(startRadius, 0.01f));
            ApplyAlpha(1f);

            if (alertNow && alertEnemiesOnEmit)
            {
                AlertEnemies(origin, _targetRadius, ResolveEnemyMask(enemyMask), maxAlertTargets);
            }
        }

        /// <summary>
        /// 通知半径内所有未进战敌人的听觉。<see cref="EnemyBrain.NotifySoundAlert"/> 内部会自行判断
        /// "已追击/已攻击则保持现状"，所以这里不需要额外过滤。
        /// </summary>
        /// <returns>被通知到的敌人数。</returns>
        public static int AlertEnemies(Vector2 origin, float radius, LayerMask mask, int maxTargets = 48)
        {
            if (radius <= 0.01f)
            {
                return 0;
            }

            int count = Physics2D.OverlapCircleNonAlloc(origin, radius, OverlapBuffer, mask);
            if (count <= 0)
            {
                return 0;
            }

            AlertedBrains.Clear();
            int alerted = 0;
            int limit = Mathf.Clamp(maxTargets <= 0 ? OverlapBufferSize : maxTargets, 1, OverlapBufferSize);

            for (int i = 0; i < count; i++)
            {
                Collider2D hit = OverlapBuffer[i];
                if (hit == null)
                {
                    continue;
                }

                EnemyBrain brain = hit.GetComponentInParent<EnemyBrain>();
                if (brain == null)
                {
                    continue;
                }

                if (!AlertedBrains.Add(brain.GetInstanceID()))
                {
                    continue;
                }

                brain.NotifySoundAlert(origin, radius);
                alerted++;
                if (alerted >= limit)
                {
                    break;
                }
            }

            AlertedBrains.Clear();
            return alerted;
        }

        /// <summary>层遮罩为空时退回 "Enemy" 层，再不行搜全部层。</summary>
        public static LayerMask ResolveEnemyMask(LayerMask configured)
        {
            if (configured.value != 0)
            {
                return configured;
            }

            int enemyLayer = LayerMask.GetMask("Enemy");
            return enemyLayer != 0 ? enemyLayer : Physics2D.AllLayers;
        }

        private void Awake()
        {
            EnsureVisuals();
        }

        private void OnDisable()
        {
            _playing = false;
        }

        private void Update()
        {
            if (!_playing)
            {
                return;
            }

            _age += Time.deltaTime;
            float t = duration <= 0f ? 1f : Mathf.Clamp01(_age / duration);

            float radiusCurve = radiusOverLife != null ? radiusOverLife.Evaluate(t) : t;
            float radius = Mathf.Lerp(Mathf.Max(startRadius, 0.01f), _targetRadius, Mathf.Clamp01(radiusCurve));
            ApplyRadius(radius);

            float alpha = alphaOverLife != null ? Mathf.Clamp01(alphaOverLife.Evaluate(t)) : 1f - t;
            ApplyAlpha(alpha);

            if (t >= 1f)
            {
                Finish();
            }
        }

        private void Finish()
        {
            _playing = false;
            if (_fromPool)
            {
                _fromPool = false;
                LootObjectPool.Release(gameObject);
                return;
            }

            Object.Destroy(gameObject);
        }

        private void EnsureVisuals()
        {
            if (ringRenderer == null)
            {
                ringRenderer = GetComponentInChildren<LineRenderer>(true);
            }

            if (ringRenderer == null && ringSprite == null)
            {
                GameObject ringObject = new GameObject("Ring");
                ringObject.transform.SetParent(transform, false);
                ringRenderer = ringObject.AddComponent<LineRenderer>();
            }

            if (ringRenderer != null)
            {
                ringRenderer.useWorldSpace = true;
                ringRenderer.loop = true;
                ringRenderer.textureMode = LineTextureMode.Stretch;
                ringRenderer.widthMultiplier = Mathf.Max(0.005f, lineWidth);
                ringRenderer.numCapVertices = 2;
                ringRenderer.numCornerVertices = 2;
                ringRenderer.alignment = LineAlignment.TransformZ;

                if (ringRenderer.sharedMaterial == null)
                {
                    Material material = GetSharedRingMaterial();
                    if (material != null)
                    {
                        ringRenderer.sharedMaterial = material;
                    }
                }

                ApplySorting(ringRenderer);
            }
        }

        private void ApplyRadius(float radius)
        {
            if (ringSprite != null)
            {
                ringSprite.transform.localScale = Vector3.one * (radius * 2f);
            }

            if (ringRenderer == null)
            {
                return;
            }

            int count = Mathf.Max(8, segments);
            if (ringRenderer.positionCount != count)
            {
                ringRenderer.positionCount = count;
            }

            Vector3 center = transform.position;
            float step = Mathf.PI * 2f / count;
            for (int i = 0; i < count; i++)
            {
                float angle = step * i;
                float x = center.x + Mathf.Cos(angle) * radius;
                float y = center.y + Mathf.Sin(angle) * radius;
                ringRenderer.SetPosition(i, new Vector3(x, y, center.z));
            }
        }

        private void ApplyAlpha(float alpha)
        {
            Color color = ringColor;
            color.a *= Mathf.Clamp01(alpha);

            if (ringRenderer != null)
            {
                ringRenderer.startColor = color;
                ringRenderer.endColor = color;
            }

            if (ringSprite != null)
            {
                ringSprite.color = color;
            }
        }

        private void ApplySorting(LineRenderer renderer)
        {
            if (renderer == null || string.IsNullOrEmpty(sortingLayerName))
            {
                return;
            }

            SortingLayer[] layers = SortingLayer.layers;
            for (int i = 0; i < layers.Length; i++)
            {
                if (layers[i].name == sortingLayerName)
                {
                    renderer.sortingLayerName = sortingLayerName;
                    break;
                }
            }

            renderer.sortingOrder = sortingOrder;
        }

        private static Material GetSharedRingMaterial()
        {
            if (_sharedRingMaterial != null)
            {
                return _sharedRingMaterial;
            }

            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null)
            {
                shader = Shader.Find("Unlit/Color");
            }

            if (shader == null)
            {
                return null;
            }

            _sharedRingMaterial = new Material(shader);
            _sharedRingMaterial.hideFlags = HideFlags.HideAndDontSave;
            _sharedRingMaterial.name = "[SoundRipple]RuntimeRing";
            return _sharedRingMaterial;
        }
    }
}
