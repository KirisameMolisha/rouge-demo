using Rouge.Core.Data;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rouge.Battle.UI
{
    /// <summary>
    /// ▸ 模块：ItemTooltipUI（物品详情浮窗）
    ///   是什么：悬停任意物品（背包格 / 搜刮列表行）时显示的浮窗，展示物品名、分类、占格、价值、使用效果与描述。
    ///   显示策略：跟随指针（<see cref="Show(ItemDefinitionSO,int,Vector2)"/> + 后续 PointerMove 调用），
    ///             或由调用方固定在某个锚点（<see cref="ShowAtScreenPosition"/>）；
    ///             自动贴边翻转，避免超出父矩形。
    ///   约束：文本组件全部为 TextMeshProUGUI；不读取 Input（屏幕坐标由 EventSystems 事件传入）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ItemTooltipUI : MonoBehaviour
    {
        [Header("根节点")]
        [Tooltip("浮窗根节点；留空使用本物体。")]
        [SerializeField] private RectTransform panelRect;

        [Tooltip("浮窗放在哪个矩形内贴边；留空自动取父 Canvas 的 RectTransform。")]
        [SerializeField] private RectTransform relativeTo;

        [Tooltip("指针偏移（相对指针的像素偏移）。")]
        [SerializeField] private Vector2 pointerOffset = new Vector2(18f, -18f);

        [Tooltip("贴边留白（像素）。")]
        [SerializeField] private float screenPadding = 8f;

        [Header("文本")]
        [SerializeField] private TextMeshProUGUI nameText;
        [SerializeField] private TextMeshProUGUI categoryText;
        [SerializeField] private TextMeshProUGUI countText;
        [SerializeField] private TextMeshProUGUI statText;
        [SerializeField] private TextMeshProUGUI effectText;
        [SerializeField] private TextMeshProUGUI descriptionText;

        [Header("颜色")]
        [SerializeField] private Color nameColor = new Color(1f, 0.86f, 0.55f, 1f);
        [SerializeField] private Color effectColor = new Color(0.6f, 0.92f, 0.7f, 1f);
        [SerializeField] private Color descriptionColor = new Color(0.78f, 0.78f, 0.82f, 1f);

        private Canvas cachedCanvas;
        private bool visible;
        private bool following;
        private Vector2 lastScreenPosition;

        /// <summary>当前是否可见。</summary>
        public bool IsVisible { get { return visible; } }

        private void Awake()
        {
            if (panelRect == null)
            {
                panelRect = transform as RectTransform;
            }

            if (panelRect != null)
            {
                panelRect.anchorMin = Vector2.zero;
                panelRect.anchorMax = Vector2.zero;
                panelRect.pivot = Vector2.zero;
            }

            if (nameText != null)
            {
                nameText.color = nameColor;
            }

            if (effectText != null)
            {
                effectText.color = effectColor;
            }

            if (descriptionText != null)
            {
                descriptionText.color = descriptionColor;
            }

            // 注意：不能在 Awake 里直接 Hide()——首次 Show 会通过 SetActive(true) 触发本方法，
            // 那时 visible 已为 true，必须保持可见；只有物体一开始就被激活（无内容）时才自动隐藏。
            if (!visible)
            {
                gameObject.SetActive(false);
            }
        }

        /// <summary>显示物品详情（不跟随指针，位置沿用上一次）。</summary>
        public void Show(ItemDefinitionSO item, int count)
        {
            Refresh(item, count);
            SetVisible(true);
            following = false;
        }

        /// <summary>显示物品详情并跟随指针（屏幕坐标）。</summary>
        public void Show(ItemDefinitionSO item, int count, Vector2 screenPosition)
        {
            Refresh(item, count);
            SetVisible(true);
            following = true;
            MoveTo(screenPosition);
        }

        /// <summary>显示物品详情并固定到屏幕坐标。</summary>
        public void ShowAtScreenPosition(ItemDefinitionSO item, int count, Vector2 screenPosition)
        {
            Refresh(item, count);
            SetVisible(true);
            following = false;
            MoveTo(screenPosition);
        }

        /// <summary>指针移动时调用（仅跟随模式下生效）。</summary>
        public void MoveTo(Vector2 screenPosition)
        {
            lastScreenPosition = screenPosition;
            if (!visible || !following)
            {
                return;
            }

            ApplyPosition(screenPosition);
        }

        /// <summary>隐藏浮窗。</summary>
        public void Hide()
        {
            following = false;
            SetVisible(false);
        }

        private void SetVisible(bool value)
        {
            visible = value;
            if (gameObject.activeSelf != value)
            {
                gameObject.SetActive(value);
            }
        }

        private void Refresh(ItemDefinitionSO item, int count)
        {
            if (item == null)
            {
                Hide();
                return;
            }

            if (nameText != null)
            {
                nameText.text = ItemDisplayUtility.GetDisplayName(item);
            }

            if (categoryText != null)
            {
                categoryText.text = ItemDisplayUtility.GetCategoryName(item.Category);
            }

            if (countText != null)
            {
                countText.text = count > 1 ? UIText.Format(ConfigUITexts.Tooltip.OwnedCount, count) : string.Empty;
                countText.gameObject.SetActive(count > 1);
            }

            if (statText != null)
            {
                statText.text = BuildStatText(item, count);
            }

            if (effectText != null)
            {
                string effect = ItemDisplayUtility.BuildEffectText(item);
                effectText.text = effect;
                effectText.gameObject.SetActive(!string.IsNullOrEmpty(effect));
            }

            if (descriptionText != null)
            {
                bool hasDescription = !string.IsNullOrEmpty(item.description);
                descriptionText.text = hasDescription ? item.description : string.Empty;
                descriptionText.gameObject.SetActive(hasDescription);
            }
        }

        /// <summary>
        /// 属性行：占格 · 单件重量 · 小计重量 · 价值。
        /// 小计重量只在 count &gt; 1 时显示，便于玩家在拾取前判断整堆物品的真实负重。
        /// </summary>
        private static string BuildStatText(ItemDefinitionSO item, int count)
        {
            float unitWeight = item.Weight;
            string text = UIText.Format(
                ConfigUITexts.Tooltip.StatFormat,
                item.SlotSize,
                FormatWeight(unitWeight));

            if (count > 1)
            {
                text += UIText.Format(
                    ConfigUITexts.Tooltip.StackWeightSuffix,
                    FormatWeight(unitWeight * count),
                    count);
            }

            text += UIText.Format(ConfigUITexts.Tooltip.ValueSuffix, item.baseValue);
            return text;
        }

        /// <summary>重量统一保留最多 2 位小数并去掉多余的 0（0.2 / 1 / 4.5）。</summary>
        private static string FormatWeight(float weight)
        {
            return weight.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        }

        private void ApplyPosition(Vector2 screenPosition)
        {
            if (panelRect == null)
            {
                return;
            }

            RectTransform parent = ResolveParent();
            if (parent == null)
            {
                return;
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(panelRect);

            Camera cam = ResolveCamera();
            Vector2 localPoint;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screenPosition, cam, out localPoint))
            {
                return;
            }

            Rect parentRect = parent.rect;
            Vector2 size = panelRect.rect.size;
            Vector2 origin = new Vector2(localPoint.x - parentRect.xMin, localPoint.y - parentRect.yMin);

            float maxX = parentRect.width - size.x - screenPadding;
            float maxY = parentRect.height - size.y - screenPadding;

            Vector2 target = origin + pointerOffset;

            if (target.x > maxX)
            {
                target.x = origin.x - pointerOffset.x - size.x;
            }

            if (target.y < screenPadding + size.y)
            {
                target.y = origin.y - pointerOffset.y + size.y;
            }

            target.x = Mathf.Clamp(target.x, screenPadding, Mathf.Max(screenPadding, maxX));
            target.y = Mathf.Clamp(target.y, screenPadding, Mathf.Max(screenPadding, maxY));

            panelRect.anchoredPosition = target;
        }

        private RectTransform ResolveParent()
        {
            if (relativeTo != null)
            {
                return relativeTo;
            }

            if (panelRect == null || panelRect.parent == null)
            {
                return null;
            }

            relativeTo = panelRect.parent as RectTransform;
            if (relativeTo == null)
            {
                Canvas rootCanvas = GetComponentInParent<Canvas>();
                relativeTo = rootCanvas != null ? rootCanvas.transform as RectTransform : null;
            }

            return relativeTo;
        }

        private Camera ResolveCamera()
        {
            if (cachedCanvas == null)
            {
                cachedCanvas = GetComponentInParent<Canvas>();
            }

            if (cachedCanvas == null)
            {
                return null;
            }

            Canvas root = cachedCanvas.rootCanvas;
            if (root != null && root.renderMode == RenderMode.ScreenSpaceOverlay)
            {
                return null;
            }

            return root != null ? root.worldCamera : null;
        }
    }
}
