using TMPro;
using UnityEngine;

namespace Rouge.Battle.Blessing
{
    /// <summary>
    /// ▸ 模块：BlessingTriggerZoneVisualizer（赐福触发区可视化）
    ///   是什么：运行时为 <see cref="BlessingTriggerZone"/> 画一块半透明绿色底板 + 四边描边 +
    ///           上方悬浮的 TextMeshPro 文字标注，让玩家在「游戏」视图里一眼看到触发区边界与用途。
    ///   怎么用：挂在任意 <see cref="BlessingTriggerZone"/> 所在物体上即可；运行进入 PlayMode 时自动生成，
    ///           退出/禁用时自动销毁，不往场景资产里烘焙任何子物体。
    ///   注意：只做表现，不参与触发判定；底板/描边走 Ground 排序层，文字走 Entities 层，避免遮挡角色。
    /// </summary>
    [AddComponentMenu("Rouge/赐福/赐福触发区可视化")]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BoxCollider2D))]
    public sealed class BlessingTriggerZoneVisualizer : MonoBehaviour
    {
        private const string VisualRootName = "赐福区可视化（运行时生成）";

        [Header("底板 / 描边")]
        [SerializeField]
        [Tooltip("半透明填充色。")]
        private Color fillColor = new Color(0.25f, 1f, 0.45f, 0.18f);

        [SerializeField]
        [Tooltip("边框颜色。")]
        private Color borderColor = new Color(0.35f, 1f, 0.55f, 0.9f);

        [SerializeField, Min(0.01f)]
        [Tooltip("边框粗细（世界单位）。")]
        private float borderThickness = 0.07f;

        [SerializeField]
        [Tooltip("底板 / 边框所在排序层（建议 Ground，压在角色下方）。")]
        private string shapeSortingLayerName = "Ground";

        [SerializeField]
        [Tooltip("底板排序序号。")]
        private int fillSortingOrder = 1;

        [SerializeField]
        [Tooltip("边框排序序号。")]
        private int borderSortingOrder = 3;

        [Header("文字标注")]
        [SerializeField]
        [Tooltip("悬浮文字所在排序层（建议 Entities，压在角色上方便于阅读）。")]
        private string labelSortingLayerName = "Entities";

        [SerializeField]
        [Tooltip("悬浮文字排序序号。")]
        private int labelSortingOrder = 60;

        [SerializeField]
        [Tooltip("中文字体（cat SDF）；留空时使用 TMP 默认字体。")]
        private TMP_FontAsset labelFont;

        [SerializeField, Min(0.05f)]
        [Tooltip("文字字号（世界单位）。")]
        private float labelFontSize = 0.38f;

        [SerializeField]
        [Tooltip("文字颜色。")]
        private Color labelColor = new Color(0.78f, 1f, 0.82f, 1f);

        [SerializeField]
        [Tooltip("文字相对触发区顶边的额外高度。")]
        private float labelHeightOffset = 0.55f;

        [SerializeField]
        [Tooltip("自定义标注文本；留空时按物体名 + 区域编号自动生成。")]
        private string labelOverride = string.Empty;

        private GameObject _visualRoot;

        private static Sprite _sharedWhiteSprite;

        /// <summary>当前是否已生成可视化节点。</summary>
        public bool IsBuilt
        {
            get { return _visualRoot != null; }
        }

        /// <summary>生成后的可视化根节点（未生成时为 null）。</summary>
        public GameObject VisualRoot
        {
            get { return _visualRoot; }
        }

        /// <summary>配置字体与自定义标注（编辑期由场景生成器调用，运行期也可调）。</summary>
        public void Configure(TMP_FontAsset font, string label)
        {
            labelFont = font;
            labelOverride = label != null ? label : string.Empty;
            if (Application.isPlaying && isActiveAndEnabled)
            {
                Rebuild();
            }
        }

        /// <summary>立即重建可视化（先销毁旧的）。</summary>
        public void Rebuild()
        {
            DestroyVisuals();
            BuildVisuals();
        }

        /// <summary>销毁当前生成的可视化节点。</summary>
        public void ClearVisuals()
        {
            DestroyVisuals();
        }

        private void Awake()
        {
            Rebuild();
        }

        private void OnEnable()
        {
            // Awake 之后组件被重新启用（例如对象池取出）时补建。
            if (Application.isPlaying && _visualRoot == null)
            {
                BuildVisuals();
            }
        }

        private void OnDisable()
        {
            DestroyVisuals();
        }

        private void OnDestroy()
        {
            DestroyVisuals();
        }

        private void BuildVisuals()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            BoxCollider2D box = GetComponent<BoxCollider2D>();
            if (box == null)
            {
                return;
            }

            Sprite sprite = GetWhiteSprite();
            if (sprite == null)
            {
                return;
            }

            _visualRoot = new GameObject(VisualRootName);
            Transform root = _visualRoot.transform;
            root.SetParent(transform, false);
            root.localPosition = Vector3.zero;
            root.localRotation = Quaternion.identity;
            root.localScale = Vector3.one;

            Vector3 scale = transform.lossyScale;
            float scaleX = Mathf.Max(0.0001f, Mathf.Abs(scale.x));
            float scaleY = Mathf.Max(0.0001f, Mathf.Abs(scale.y));

            Vector2 localSize = new Vector2(
                Mathf.Max(0.05f, box.size.x * scaleX / scaleX),
                Mathf.Max(0.05f, box.size.y * scaleY / scaleY));
            Vector2 center = box.offset;

            // 半透明底板。
            GameObject fill = CreateShape("底板", sprite, fillColor, fillSortingOrder);
            fill.transform.SetParent(root, false);
            fill.transform.localPosition = new Vector3(center.x, center.y, 0f);
            fill.transform.localScale = new Vector3(localSize.x, localSize.y, 1f);

            // 四条描边。
            float halfWidth = localSize.x * 0.5f;
            float halfHeight = localSize.y * 0.5f;
            float thickness = Mathf.Max(0.01f, borderThickness);

            CreateBorder("边框_上", root, sprite,
                new Vector3(center.x, center.y + halfHeight, 0f),
                new Vector3(localSize.x + thickness, thickness, 1f));
            CreateBorder("边框_下", root, sprite,
                new Vector3(center.x, center.y - halfHeight, 0f),
                new Vector3(localSize.x + thickness, thickness, 1f));
            CreateBorder("边框_左", root, sprite,
                new Vector3(center.x - halfWidth, center.y, 0f),
                new Vector3(thickness, localSize.y + thickness, 1f));
            CreateBorder("边框_右", root, sprite,
                new Vector3(center.x + halfWidth, center.y, 0f),
                new Vector3(thickness, localSize.y + thickness, 1f));

            // 悬浮文字。
            CreateLabel(root, center, halfHeight, localSize);
        }

        private void CreateBorder(string name, Transform parent, Sprite sprite, Vector3 localPosition, Vector3 localScale)
        {
            GameObject piece = CreateShape(name, sprite, borderColor, borderSortingOrder);
            piece.transform.SetParent(parent, false);
            piece.transform.localPosition = localPosition;
            piece.transform.localScale = localScale;
        }

        private GameObject CreateShape(string name, Sprite sprite, Color color, int sortingOrder)
        {
            GameObject go = new GameObject(name);
            SpriteRenderer renderer = go.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            renderer.color = color;
            renderer.drawMode = SpriteDrawMode.Simple;
            renderer.sortingLayerName = shapeSortingLayerName;
            renderer.sortingOrder = sortingOrder;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return go;
        }

        private void CreateLabel(Transform root, Vector2 center, float halfHeight, Vector2 localSize)
        {
            GameObject go = new GameObject("标注文字");
            go.transform.SetParent(root, false);
            go.transform.localPosition = new Vector3(
                center.x,
                center.y + halfHeight + Mathf.Max(0.05f, labelHeightOffset),
                0f);

            TextMeshPro text = go.AddComponent<TextMeshPro>();
            TMP_FontAsset font = labelFont != null ? labelFont : TMP_Settings.defaultFontAsset;
            if (font != null)
            {
                text.font = font;
                text.fontSharedMaterial = font.material;
            }

            text.text = ResolveLabelText();
            text.fontSize = Mathf.Max(0.05f, labelFontSize);
            text.color = labelColor;
            text.alignment = TextAlignmentOptions.Center;
            text.enableWordWrapping = true;
            text.overflowMode = TextOverflowModes.Overflow;
            text.rectTransform.sizeDelta = new Vector2(Mathf.Max(6f, localSize.x + 4f), 2f);
            text.sortingLayerID = SortingLayer.NameToID(labelSortingLayerName);
            text.sortingOrder = labelSortingOrder;
        }

        private string ResolveLabelText()
        {
            if (!string.IsNullOrEmpty(labelOverride))
            {
                return labelOverride;
            }

            BlessingTriggerZone zone = GetComponent<BlessingTriggerZone>();
            int segment = zone != null ? zone.SegmentIndex : 0;
            return string.Format("{0}\n<size=70%>进入触发赐福三选一 · 区域 {1}</size>", gameObject.name, segment);
        }

        private void DestroyVisuals()
        {
            if (_visualRoot == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Destroy(_visualRoot);
            }
            else
            {
                DestroyImmediate(_visualRoot);
            }

            _visualRoot = null;
        }

        private static Sprite GetWhiteSprite()
        {
            if (_sharedWhiteSprite != null)
            {
                return _sharedWhiteSprite;
            }

            Texture2D texture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            texture.name = "BlessingZoneVisualizer_White";
            texture.hideFlags = HideFlags.HideAndDontSave;
            texture.SetPixel(0, 0, Color.white);
            texture.Apply(false, true);

            _sharedWhiteSprite = Sprite.Create(
                texture,
                new Rect(0f, 0f, 1f, 1f),
                new Vector2(0.5f, 0.5f),
                1f);
            _sharedWhiteSprite.name = "BlessingZoneVisualizer_White";
            _sharedWhiteSprite.hideFlags = HideFlags.HideAndDontSave;
            return _sharedWhiteSprite;
        }
    }
}
