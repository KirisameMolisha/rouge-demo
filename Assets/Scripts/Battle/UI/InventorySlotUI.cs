using System;
using Rouge.Battle.Inventory;
using Rouge.Core.Data;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Rouge.Battle.UI
{
    /// <summary>格位所属区域。</summary>
    public enum InventorySlotKind
    {
        /// <summary>主背包格（受安全格规则约束）。</summary>
        Main = 0,

        /// <summary>随身补给槽（[R] 使用）。</summary>
        Quick = 1
    }

    /// <summary>
    /// ▸ 模块：InventorySlotUI（背包单格视图）
    ///   是什么：主背包格 / 随身补给槽的通用单格组件，只负责“把一条 <see cref="InventorySlotEntry"/> 画出来”
    ///           与把指针 / 拖拽 / 点击事件转发给 <see cref="InventoryGridView"/>，不直接改背包数据。
    ///   状态：
    ///     · 空 格：显示底板 + 安全格金边（如适用）；
    ///     · 锚点格：显示物品图标 / 堆叠数量；
    ///     · 扩展格：多格物品（slotSize ≥ 2）从锚点向后占用的非锚点格，显示半透明灰化图标与占位遮罩；
    ///     · 随身槽：右上角显示 [R] 角标。
    ///   交互：实现 PointerEnter/Exit/Move、BeginDrag/Drag/EndDrag/Drop、PointerClick 全套接口，
    ///         但“拖到哪、怎么交换、丢不丢弃”全部交给 <see cref="InventoryGridView"/> 决策。
    ///   注意：本组件不序列化 InventorySlotEntry（运行时数据），只序列化视觉引用与颜色。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public sealed class InventorySlotUI : MonoBehaviour,
        IPointerEnterHandler,
        IPointerExitHandler,
        IPointerMoveHandler,
        IBeginDragHandler,
        IDragHandler,
        IEndDragHandler,
        IDropHandler,
        IPointerClickHandler
    {
        [Header("底板 / 边框 / 遮罩")]
        [Tooltip("格子底板。留空则不处理。")]
        [SerializeField] private Image backgroundImage;

        [Tooltip("边框（安全格金色高亮用）。留空则不处理。")]
        [SerializeField] private Image borderImage;

        [Tooltip("选中 / 拖拽悬停高亮框（可选）。")]
        [SerializeField] private Image selectionFrame;

        [Tooltip("多格物品扩展格上的灰色半透明占位遮罩（可选）。")]
        [SerializeField] private Image extensionOverlay;

        [Tooltip("安全格角标（可选），如“贴身”小标签。")]
        [SerializeField] private GameObject safeSlotBadge;

        [Tooltip("格位序号文本（可选），一般只在调试时打开。")]
        [SerializeField] private TextMeshProUGUI slotIndexText;

        [Header("物品显示")]
        [SerializeField] private Image iconImage;

        [Tooltip("堆叠数量文本（TextMeshProUGUI）。")]
        [SerializeField] private TextMeshProUGUI countText;

        [Tooltip("空格时的占位标记（可选）。")]
        [SerializeField] private GameObject emptyMark;

        [Header("随身补给槽")]
        [Tooltip("[R] 角标根节点（可选）。")]
        [SerializeField] private GameObject quickSlotBadge;

        [Tooltip("[R] 角标文本（可选，留空使用默认 [R]）。")]
        [SerializeField] private TextMeshProUGUI quickSlotBadgeText;

        [Header("颜色")]
        [SerializeField] private Color normalBorderColor = new Color(0.28f, 0.28f, 0.33f, 1f);
        [SerializeField] private Color safeBorderColor = new Color(1f, 0.78f, 0.25f, 1f);
        [SerializeField] private Color highlightBorderColor = new Color(0.35f, 0.85f, 1f, 1f);
        [SerializeField] private Color normalBackgroundColor = new Color(0.13f, 0.13f, 0.16f, 0.92f);
        [SerializeField] private Color safeBackgroundColor = new Color(0.24f, 0.19f, 0.08f, 0.95f);
        [SerializeField] private Color extensionBackgroundColor = new Color(0.17f, 0.17f, 0.2f, 0.8f);
        [SerializeField] private Color normalIconColor = Color.white;
        [SerializeField] private Color extensionIconColor = new Color(1f, 1f, 1f, 0.4f);
        [SerializeField] private Color countNormalColor = Color.white;

        [Header("拖拽表现")]
        [Tooltip("拖拽时整体透明度（可选 CanvasGroup）。")]
        [SerializeField] private CanvasGroup dragCanvasGroup;

        [SerializeField] private float dragAlpha = 0.55f;

        private InventorySlotEntry entry;
        private int slotIndex = -1;
        private int anchorIndex = -1;
        private bool isSafeSlot;
        private bool isExtensionCell;
        private bool isSelected;
        private bool isDropHighlighted;
        private bool isDragging;

        /// <summary>格位下标；随身槽为 -1。</summary>
        public int SlotIndex { get { return slotIndex; } }

        /// <summary>该格所属物品的锚点下标；空格为 -1。</summary>
        public int AnchorIndex { get { return anchorIndex; } }

        /// <summary>主背包格 / 随身补给槽。</summary>
        public InventorySlotKind Kind { get; private set; }

        /// <summary>锚点条目（扩展格返回其锚点条目；空格为 null）。</summary>
        public InventorySlotEntry Entry { get { return entry; } }

        /// <summary>物品定义；空格为 null。</summary>
        public ItemDefinitionSO Item { get { return entry != null ? entry.Item : null; } }

        /// <summary>堆叠数量；空格为 0。</summary>
        public int Count { get { return entry != null ? entry.Count : 0; } }

        /// <summary>是否有物品（扩展格也算有）。</summary>
        public bool HasItem { get { return entry != null && !entry.IsEmpty; } }

        /// <summary>是否为多格物品扩展占用的非锚点格。</summary>
        public bool IsExtensionCell { get { return isExtensionCell; } }

        /// <summary>是否为贴身安全格。</summary>
        public bool IsSafeSlot { get { return isSafeSlot; } }

        /// <summary>是否可发起拖拽（只有锚点格 / 随身槽有物品时可拖）。</summary>
        public bool CanStartDrag { get { return HasItem && !isExtensionCell; } }

        /// <summary>指针进入（参数为屏幕坐标）。</summary>
        public event Action<InventorySlotUI, Vector2> PointerEntered;

        /// <summary>指针移动（参数为屏幕坐标），用于 Tooltip 跟随。</summary>
        public event Action<InventorySlotUI, Vector2> PointerMoved;

        /// <summary>指针离开。</summary>
        public event Action<InventorySlotUI> PointerExited;

        /// <summary>点击（左键选中 / 右键丢弃由 Grid 决策）。</summary>
        public event Action<InventorySlotUI, PointerEventData.InputButton> Clicked;

        /// <summary>开始拖拽。</summary>
        public event Action<InventorySlotUI, PointerEventData> DragBegan;

        /// <summary>拖拽中。</summary>
        public event Action<InventorySlotUI, PointerEventData> DragMoved;

        /// <summary>结束拖拽。</summary>
        public event Action<InventorySlotUI, PointerEventData> DragEnded;

        /// <summary>有物体被放到本格上。</summary>
        public event Action<InventorySlotUI, PointerEventData> DroppedOn;

        /// <summary>绑定主背包格。</summary>
        /// <param name="index">格位下标。</param>
        /// <param name="anchorEntry">锚点条目；空格传 null。</param>
        /// <param name="anchor">该物品锚点下标；空格传 -1。</param>
        /// <param name="safe">是否贴身安全格。</param>
        /// <param name="extension">是否为多格物品的扩展格。</param>
        public void BindMain(int index, InventorySlotEntry anchorEntry, int anchor, bool safe, bool extension)
        {
            Kind = InventorySlotKind.Main;
            slotIndex = index;
            anchorIndex = extension ? anchor : (anchorEntry != null && !anchorEntry.IsEmpty ? index : -1);
            entry = anchorEntry;
            isSafeSlot = safe;
            isExtensionCell = extension;
            RefreshVisuals();
        }

        /// <summary>绑定空格。</summary>
        public void BindEmptyMain(int index, bool safe)
        {
            Kind = InventorySlotKind.Main;
            slotIndex = index;
            anchorIndex = -1;
            entry = null;
            isSafeSlot = safe;
            isExtensionCell = false;
            RefreshVisuals();
        }

        /// <summary>绑定随身补给槽。</summary>
        public void BindQuick(InventorySlotEntry quickEntry)
        {
            Kind = InventorySlotKind.Quick;
            slotIndex = -1;
            anchorIndex = quickEntry != null && !quickEntry.IsEmpty ? -2 : -1;
            entry = quickEntry;
            isSafeSlot = false;
            isExtensionCell = false;
            RefreshVisuals();
        }

        /// <summary>清空格子（不改变 Kind）。</summary>
        public void Clear()
        {
            entry = null;
            anchorIndex = -1;
            isExtensionCell = false;
            isSelected = false;
            isDropHighlighted = false;
            RefreshVisuals();
        }

        /// <summary>选中态（点击调位的源格）。</summary>
        public void SetSelected(bool selected)
        {
            isSelected = selected;
            ApplyFrames();
        }

        /// <summary>拖拽悬停高亮。</summary>
        public void SetDropHighlight(bool highlighted)
        {
            isDropHighlighted = highlighted;
            ApplyFrames();
        }

        /// <summary>拖拽结束后恢复透明度（由 Grid 兜底调用）。</summary>
        public void ResetDragVisual()
        {
            isDragging = false;
            if (dragCanvasGroup != null)
            {
                dragCanvasGroup.alpha = 1f;
            }

            RefreshVisuals();
        }

        private void RefreshVisuals()
        {
            bool has = HasItem;
            bool showIcon = has && Item != null;

            if (iconImage != null)
            {
                iconImage.enabled = showIcon;
                if (showIcon)
                {
                    iconImage.sprite = Item.icon;
                    iconImage.color = isExtensionCell ? extensionIconColor : normalIconColor;
                    iconImage.preserveAspect = true;
                }
            }

            if (countText != null)
            {
                countText.text = has && !isExtensionCell ? ItemDisplayUtility.BuildCountText(Count) : string.Empty;
                countText.color = countNormalColor;
            }

            if (emptyMark != null)
            {
                emptyMark.SetActive(!has && Kind == InventorySlotKind.Main);
            }

            if (safeSlotBadge != null)
            {
                safeSlotBadge.SetActive(isSafeSlot && Kind == InventorySlotKind.Main && !isExtensionCell);
            }

            if (quickSlotBadge != null)
            {
                quickSlotBadge.SetActive(Kind == InventorySlotKind.Quick);
            }

            if (quickSlotBadgeText != null && Kind == InventorySlotKind.Quick)
            {
                quickSlotBadgeText.text = "[R]";
            }

            if (slotIndexText != null)
            {
                slotIndexText.gameObject.SetActive(Kind == InventorySlotKind.Main && slotIndex >= 0);
                if (Kind == InventorySlotKind.Main && slotIndex >= 0)
                {
                    slotIndexText.text = (slotIndex + 1).ToString();
                }
            }

            if (extensionOverlay != null)
            {
                extensionOverlay.enabled = isExtensionCell;
            }

            if (backgroundImage != null)
            {
                if (isExtensionCell)
                {
                    backgroundImage.color = extensionBackgroundColor;
                }
                else if (isSafeSlot && Kind == InventorySlotKind.Main)
                {
                    backgroundImage.color = safeBackgroundColor;
                }
                else
                {
                    backgroundImage.color = normalBackgroundColor;
                }
            }

            ApplyFrames();
        }

        private void ApplyFrames()
        {
            if (borderImage != null)
            {
                if (isDropHighlighted)
                {
                    borderImage.color = highlightBorderColor;
                }
                else if (isSafeSlot && Kind == InventorySlotKind.Main)
                {
                    borderImage.color = safeBorderColor;
                }
                else
                {
                    borderImage.color = normalBorderColor;
                }

                borderImage.enabled = true;
            }

            if (selectionFrame != null)
            {
                selectionFrame.enabled = isSelected || isDropHighlighted;
            }
        }

        // ── EventSystems 接口：只转发，不决策 ─────────────────────────────

        public void OnPointerEnter(PointerEventData eventData)
        {
            PointerEntered?.Invoke(this, eventData != null ? eventData.position : Vector2.zero);
        }

        public void OnPointerMove(PointerEventData eventData)
        {
            if (eventData == null)
            {
                return;
            }

            PointerMoved?.Invoke(this, eventData.position);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            PointerExited?.Invoke(this);
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData == null)
            {
                return;
            }

            Clicked?.Invoke(this, eventData.button);
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (!CanStartDrag)
            {
                return;
            }

            isDragging = true;
            if (dragCanvasGroup != null)
            {
                dragCanvasGroup.alpha = Mathf.Clamp01(dragAlpha);
            }

            DragBegan?.Invoke(this, eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!isDragging)
            {
                return;
            }

            DragMoved?.Invoke(this, eventData);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (!isDragging)
            {
                return;
            }

            isDragging = false;
            if (dragCanvasGroup != null)
            {
                dragCanvasGroup.alpha = 1f;
            }

            DragEnded?.Invoke(this, eventData);
        }

        public void OnDrop(PointerEventData eventData)
        {
            DroppedOn?.Invoke(this, eventData);
        }
    }
}
