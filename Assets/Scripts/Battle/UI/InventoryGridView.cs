using System;
using System.Collections.Generic;
using Rouge.Battle.Inventory;
using Rouge.Core.Data;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Rouge.Battle.UI
{
    /// <summary>
    /// ▸ 模块：InventoryGridView（背包网格视图 + 交互调度，背包面板 / 双栏搜刮右栏共用）
    ///   是什么：把 <see cref="IInventoryService"/> 的主背包格与随身补给槽渲染成 <see cref="InventorySlotUI"/> 网格，
    ///           并统一处理拖拽调位 / 交换、点击调位、右键丢弃、悬停 Tooltip、负重与超重提示。
    ///   为什么独立：Phase 2.1 的背包面板与双栏搜刮右栏是两套界面但同一套操作，
    ///             把“渲染 + 操作决策”收在一处，面板只负责开合与容器拾取。
    ///   依赖方向：Grid 只依赖 IInventoryService 与 InventorySlotUI，不依赖 JoannaPlayer / 场景脚本；
    ///             丢弃采用事件 <see cref="ItemDropped"/> 抛出，由面板或协调器生成地面 WorldLootItem。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class InventoryGridView : MonoBehaviour
    {
        [Header("主背包格位")]
        [Tooltip("格位父节点（通常带 Grid Layout Group）；留空则用本物体。")]
        [SerializeField] private RectTransform slotContainer;

        [Tooltip("运行时实例化用的格位预制体（含 InventorySlotUI）。")]
        [SerializeField] private InventorySlotUI slotPrefab;

        [Tooltip("场景里已摆好的格位；为空则按 Capacity 运行时实例化。")]
        [SerializeField] private List<InventorySlotUI> existingSlots = new List<InventorySlotUI>();

        [Header("安全格（中栏）")]
        [Tooltip("贴身安全格专用容器（中栏随身补给槽下方的金框区域）。留空则安全格仍排在主网格最前，保持旧布局。")]
        [SerializeField] private RectTransform safeSlotContainer;

        [Header("随身补给槽")]
        [Tooltip("随身补给槽格位（[R]）。留空则用 quickSlotPrefab 实例化。")]
        [SerializeField] private InventorySlotUI quickSlotView;

        [Tooltip("随身槽预制体；留空时回退到 slotPrefab。")]
        [SerializeField] private InventorySlotUI quickSlotPrefab;

        [Tooltip("随身槽父节点；留空则与主背包同父节点。")]
        [SerializeField] private RectTransform quickSlotContainer;

        [Header("负重 /提示")]
        [Tooltip("负重文本，例如“负重：5/6（超 70%：移动速度 -15%）”。")]
        [SerializeField] private TextMeshProUGUI weightText;

        [Tooltip("超重警告文本（超重时显示并变红）。")]
        [SerializeField] private TextMeshProUGUI overweightWarningText;

        [Tooltip("操作提示文本（无法移动 / 已丢弃等）。")]
        [SerializeField] private TextMeshProUGUI hintText;

        [Tooltip("负重百分比阈值（0~1），仅用于提示文案；实际判定以 IInventoryService.IsOverweight / WeightRatio 为准，需与 InventoryConfigSO.overweightRatio 保持一致。")]
        [SerializeField] private float overweightRatio = 0.7f;

        [SerializeField] private Color normalWeightColor = Color.white;
        [SerializeField] private Color overweightColor = new Color(1f, 0.32f, 0.32f, 1f);

        [Tooltip("操作提示停留时长（秒）。")]
        [SerializeField] private float hintDuration = 3f;

        [Header("拖拽代理")]
        [Tooltip("拖拽时跟手的图标根节点（可选）。")]
        [SerializeField] private GameObject dragGhostRoot;

        [Tooltip("拖拽跟手图标（可选，显示被拖物品的 icon）。")]
        [SerializeField] private Image dragGhostIcon;

        [Tooltip("拖拽跟手数量文本（可选）。")]
        [SerializeField] private TextMeshProUGUI dragGhostCountText;

        [Header("Tooltip / 操作")]
        [Tooltip("物品详情浮窗（可选）。")]
        [SerializeField] private ItemTooltipUI tooltip;

        [Tooltip("勾选后右键直接丢弃；取消勾选则只保留选中功能。")]
        [SerializeField] private bool rightClickDrops = true;

        private readonly List<InventorySlotUI> slotViews = new List<InventorySlotUI>();
        private readonly HashSet<InventorySlotUI> hookedSlots = new HashSet<InventorySlotUI>();
        private IInventoryService inventory;
        private InventorySlotUI selectedSlot;
        private InventorySlotUI dragSource;
        private int resolvedFrame = -1;
        private float hintTimer;
        private bool warnedMissingPrefab;

        /// <summary>当前绑定的背包服务；未绑定为 null。</summary>
        public IInventoryService InventoryService { get { return inventory; } }

        /// <summary>是否已绑定背包服务。</summary>
        public bool IsBound { get { return inventory != null; } }

        /// <summary>当前随身补给槽格位（可为 null）。</summary>
        public InventorySlotUI QuickSlotView { get { return quickSlotView; } }

        /// <summary>当前选中的源格（点击调位用）。</summary>
        public InventorySlotUI SelectedSlot { get { return selectedSlot; } }

        /// <summary>物品被丢弃（item, count, 是否来自随身槽）。由面板/协调器生成地面掉落物。</summary>
        public event Action<ItemDefinitionSO, int, bool> ItemDropped;

        /// <summary>网格刷新完成（面板据此更新其他区域）。</summary>
        public event Action Refreshed;

        /// <summary>绑定背包服务并渲染。</summary>
        public void Bind(IInventoryService service, ItemTooltipUI tooltipOverride = null)
        {
            if (tooltipOverride != null)
            {
                tooltip = tooltipOverride;
            }

            if (inventory != null)
            {
                inventory.OnInventoryChanged -= HandleInventoryChanged;
                inventory.OnOverweightChanged -= HandleOverweightChanged;
            }

            inventory = service;

            if (inventory != null)
            {
                inventory.OnInventoryChanged += HandleInventoryChanged;
                inventory.OnOverweightChanged += HandleOverweightChanged;
            }

            if (dragGhostIcon != null)
            {
                dragGhostIcon.raycastTarget = false;
            }

            HideDragGhost();
            Refresh();
        }

        /// <summary>重新渲染全部格位。</summary>
        public void Refresh()
        {
            if (inventory == null)
            {
                return;
            }

            BuildSlots(inventory.Capacity);
            for (int i = 0; i < slotViews.Count; i++)
            {
                InventorySlotUI view = slotViews[i];
                if (view == null)
                {
                    continue;
                }

                if (i >= inventory.Capacity)
                {
                    view.gameObject.SetActive(false);
                    continue;
                }

                view.gameObject.SetActive(true);

                int anchor = inventory.GetAnchorIndexAt(i);
                if (anchor < 0)
                {
                    view.BindEmptyMain(i, inventory.IsSlotSafe(i));
                }
                else
                {
                    InventorySlotEntry entry = inventory.GetSlot(anchor);
                    view.BindMain(i, entry, anchor, inventory.IsSlotSafe(i), anchor != i);
                }

                if (selectedSlot == view && !view.HasItem)
                {
                    selectedSlot = null;
                }

                view.SetSelected(selectedSlot == view);
            }

            EnsureQuickSlot();
            RefreshWeight();

            Refreshed?.Invoke();
        }

        /// <summary>设置 Tooltip 引用（LootPanel 用它把左右两栏共用一个浮窗）。</summary>
        public void SetTooltip(ItemTooltipUI tooltipReference)
        {
            tooltip = tooltipReference;
        }

        /// <summary>在提示区显示一条消息（会自动消失）。</summary>
        public void ShowHint(string message)
        {
            if (hintText == null)
            {
                return;
            }

            hintText.text = message;
            hintText.gameObject.SetActive(!string.IsNullOrEmpty(message));
            hintTimer = string.IsNullOrEmpty(message) ? 0f : Mathf.Max(0.5f, hintDuration);
        }

        /// <summary>丢弃指定格位（供外部按钮调用）。</summary>
        public bool DropSlot(InventorySlotUI slot)
        {
            if (slot == null || inventory == null || !slot.HasItem)
            {
                return false;
            }

            ItemDefinitionSO item;
            int count;
            bool dropped = slot.Kind == InventorySlotKind.Quick
                ? inventory.TryDropFromQuickSlot(out item, out count)
                : inventory.TryDropFromSlot(slot.SlotIndex, out item, out count);

            if (!dropped)
            {
                return false;
            }

            selectedSlot = null;
            ItemDropped?.Invoke(item, count, slot.Kind == InventorySlotKind.Quick);
            ShowHint(UIText.Format(ConfigUITexts.Inventory.DroppedHint, ItemDisplayUtility.GetDisplayName(item), count));
            Refresh();
            return true;
        }

        private void BuildSlots(int capacity)
        {
            if (capacity <= 0)
            {
                return;
            }

            if (slotPrefab == null && existingSlots.Count == 0)
            {
                if (!warnedMissingPrefab)
                {
                    warnedMissingPrefab = true;
                    Debug.LogWarning("[InventoryGridView] 未配置 slotPrefab 且 existingSlots 为空，无法生成背包格位。", this);
                }

                return;
            }

            Transform parent = slotContainer != null ? slotContainer : transform;

            // 安全格（前 SafeSlotCount 格）单独放到中栏专用容器；未配置容器时保持旧布局（全部在主网格）。
            int safeCount = safeSlotContainer != null && inventory != null
                ? Mathf.Clamp(inventory.SafeSlotCount, 0, capacity)
                : 0;

            while (slotViews.Count < capacity)
            {
                int index = slotViews.Count;
                bool inSafeArea = index < safeCount;
                Transform targetParent = inSafeArea && safeSlotContainer != null ? (Transform)safeSlotContainer : parent;

                InventorySlotUI view = index < existingSlots.Count ? existingSlots[index] : null;

                if (view == null && slotPrefab != null)
                {
                    view = Instantiate(slotPrefab, targetParent);
                    view.name = (inSafeArea ? "SafeSlot_" : "Slot_") + (index + 1);
                }
                else if (view != null && targetParent != null && view.transform.parent != targetParent)
                {
                    // 预制体里已摆好的格位：按「安全格在中栏」的规则归位，保证序列化引用与布局一致。
                    view.transform.SetParent(targetParent, false);
                }

                if (view == null)
                {
                    break;
                }

                slotViews.Add(view);
                HookSlot(view);
            }
        }

        private void EnsureQuickSlot()
        {
            if (inventory == null)
            {
                return;
            }

            if (quickSlotView == null)
            {
                InventorySlotUI prefab = quickSlotPrefab != null ? quickSlotPrefab : slotPrefab;
                if (prefab == null)
                {
                    return;
                }

                RectTransform parent = quickSlotContainer != null
                    ? quickSlotContainer
                    : (slotContainer != null ? slotContainer : transform as RectTransform);
                quickSlotView = Instantiate(prefab, parent);
                quickSlotView.name = "QuickSlot";
            }

            HookSlot(quickSlotView);
            quickSlotView.gameObject.SetActive(inventory.QuickSlotCount > 0);
            quickSlotView.BindQuick(inventory.QuickSlot);
        }

        private void HookSlot(InventorySlotUI view)
        {
            if (view == null || !hookedSlots.Add(view))
            {
                return;
            }

            view.PointerEntered += HandlePointerEntered;
            view.PointerMoved += HandlePointerMoved;
            view.PointerExited += HandlePointerExited;
            view.Clicked += HandleClicked;
            view.DragBegan += HandleDragBegan;
            view.DragMoved += HandleDragMoved;
            view.DragEnded += HandleDragEnded;
            view.DroppedOn += HandleDroppedOn;
        }

        private void OnDestroy()
        {
            if (inventory != null)
            {
                inventory.OnInventoryChanged -= HandleInventoryChanged;
                inventory.OnOverweightChanged -= HandleOverweightChanged;
            }
        }

        private void Update()
        {
            if (hintTimer <= 0f)
            {
                return;
            }

            hintTimer -= Time.unscaledDeltaTime;
            if (hintTimer <= 0f && hintText != null)
            {
                hintText.text = string.Empty;
                hintText.gameObject.SetActive(false);
            }
        }

        private void HandleInventoryChanged()
        {
            Refresh();
        }

        private void HandleOverweightChanged(bool overweight)
        {
            RefreshWeight();
        }

        private void RefreshWeight()
        {
            if (inventory == null)
            {
                return;
            }

            int used = inventory.UsedSlots;
            int capacity = inventory.Capacity;

            // 负重口径已改为「主背包 + 随身补给槽的总重量」，占格只用于展示空间占用。
            float totalWeight = inventory.CurrentTotalWeight;
            float maxWeight = inventory.MaxWeight;
            float weightRatio = inventory.WeightRatio;
            bool overweight = inventory.IsOverweight;
            bool capped = inventory.IsWeightCapped;

            int thresholdPercent = Mathf.RoundToInt(overweightRatio * 100f);
            int penaltyPercent = Mathf.RoundToInt((1f - inventory.CurrentSpeedMultiplier) * 100f);
            int weightPercent = Mathf.RoundToInt(weightRatio * 100f);

            if (weightText != null)
            {
                string text = UIText.Format(
                                  ConfigUITexts.Inventory.WeightFormat,
                                  used,
                                  capacity,
                                  FormatWeight(totalWeight),
                                  FormatWeight(maxWeight))
                              + UIText.Format(ConfigUITexts.Inventory.WeightPercentSuffix, weightPercent);

                if (capped)
                {
                    text += ConfigUITexts.Inventory.WeightCappedSuffix;
                }
                else if (overweight)
                {
                    text += UIText.Format(
                        ConfigUITexts.Inventory.WeightOverSuffix,
                        thresholdPercent,
                        penaltyPercent);
                }

                weightText.text = text;
                weightText.color = (overweight || capped) ? overweightColor : normalWeightColor;
            }

            if (overweightWarningText != null)
            {
                overweightWarningText.gameObject.SetActive(overweight || capped);
                if (capped)
                {
                    // 100% 硬上限：格位有空也不允许继续拾取，只能先丢弃旧物。
                    overweightWarningText.text = ConfigUITexts.Inventory.CappedWarning;
                    overweightWarningText.color = overweightColor;
                }
                else if (overweight)
                {
                    overweightWarningText.text = UIText.Format(
                        ConfigUITexts.Inventory.OverweightWarning,
                        penaltyPercent);
                    overweightWarningText.color = overweightColor;
                }
            }
        }

        /// <summary>重量文案统一保留最多 2 位小数（0.2 / 4.5 / 10）。</summary>
        private static string FormatWeight(float weight)
        {
            return weight.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        }

        // ── 指针 / 拖拽操作 ───────────────────────────────────────────────

        private void HandlePointerEntered(InventorySlotUI slot, Vector2 screenPosition)
        {
            if (tooltip == null || slot == null || !slot.HasItem)
            {
                return;
            }

            tooltip.Show(slot.Item, slot.Count, screenPosition);
        }

        private void HandlePointerMoved(InventorySlotUI slot, Vector2 screenPosition)
        {
            if (tooltip != null)
            {
                tooltip.MoveTo(screenPosition);
            }
        }

        private void HandlePointerExited(InventorySlotUI slot)
        {
            if (tooltip != null)
            {
                tooltip.Hide();
            }
        }

        private void HandleClicked(InventorySlotUI slot, PointerEventData.InputButton button)
        {
            if (slot == null || inventory == null)
            {
                return;
            }

            if (button == PointerEventData.InputButton.Right)
            {
                if (rightClickDrops)
                {
                    DropSlot(slot);
                }
                else if (selectedSlot != null)
                {
                    ClearSelection();
                }

                return;
            }

            if (button != PointerEventData.InputButton.Left)
            {
                return;
            }

            if (!slot.HasItem)
            {
                if (selectedSlot != null && selectedSlot != slot)
                {
                    TryMove(selectedSlot, slot);
                }
                else
                {
                    ClearSelection();
                }

                return;
            }

            if (selectedSlot == null)
            {
                selectedSlot = slot;
                slot.SetSelected(true);
                ShowHint(UIText.Format(ConfigUITexts.Inventory.SelectedHint, ItemDisplayUtility.GetDisplayName(slot.Item)));
                return;
            }

            if (selectedSlot == slot)
            {
                ClearSelection();
                return;
            }

            TryMove(selectedSlot, slot);
        }

        private void HandleDragBegan(InventorySlotUI slot, PointerEventData eventData)
        {
            dragSource = slot;
            resolvedFrame = -1;
            ClearSelection();

            if (tooltip != null)
            {
                tooltip.Hide();
            }

            if (dragGhostRoot != null)
            {
                dragGhostRoot.SetActive(true);
            }

            if (dragGhostIcon != null)
            {
                dragGhostIcon.sprite = slot.Item != null ? slot.Item.icon : null;
                dragGhostIcon.enabled = dragGhostIcon.sprite != null;
            }

            if (dragGhostCountText != null)
            {
                dragGhostCountText.text = ItemDisplayUtility.BuildCountText(slot.Count);
            }
        }

        private void HandleDragMoved(InventorySlotUI slot, PointerEventData eventData)
        {
            if (dragGhostRoot == null || eventData == null)
            {
                return;
            }

            RectTransform ghostRect = dragGhostRoot.transform as RectTransform;
            if (ghostRect == null || ghostRect.parent == null)
            {
                return;
            }

            RectTransform parentRect = ghostRect.parent as RectTransform;
            if (parentRect == null)
            {
                return;
            }

            Camera cam = ResolveCanvasCamera();
            Vector3 world;
            if (RectTransformUtility.ScreenPointToWorldPointInRectangle(parentRect, eventData.position, cam, out world))
            {
                ghostRect.position = world;
            }
        }

        private void HandleDragEnded(InventorySlotUI slot, PointerEventData eventData)
        {
            HideDragGhost();

            if (resolvedFrame != Time.frameCount && eventData != null)
            {
                InventorySlotUI target = FindSlotUnderPointer(eventData);
                if (target != null && target != slot)
                {
                    TryMove(slot, target);
                }
            }

            dragSource = null;
            resolvedFrame = -1;
        }

        private void HandleDroppedOn(InventorySlotUI target, PointerEventData eventData)
        {
            if (dragSource == null || target == null || dragSource == target)
            {
                return;
            }

            resolvedFrame = Time.frameCount;
            TryMove(dragSource, target);
        }

        private InventorySlotUI FindSlotUnderPointer(PointerEventData eventData)
        {
            GameObject hovered = eventData.pointerCurrentRaycast.gameObject;
            if (hovered == null)
            {
                return null;
            }

            return hovered.GetComponentInParent<InventorySlotUI>();
        }

        private void TryMove(InventorySlotUI from, InventorySlotUI to)
        {
            if (inventory == null || from == null || to == null)
            {
                return;
            }

            bool success = false;
            ItemDefinitionSO movingItem = from.Item;

            if (from.Kind == InventorySlotKind.Main && to.Kind == InventorySlotKind.Main)
            {
                if (from.SlotIndex != to.SlotIndex)
                {
                    success = inventory.TryMoveOrSwap(from.SlotIndex, to.SlotIndex);
                }
            }
            else if (from.Kind == InventorySlotKind.Main && to.Kind == InventorySlotKind.Quick)
            {
                success = inventory.TryMoveToQuickSlot(from.SlotIndex);
            }
            else if (from.Kind == InventorySlotKind.Quick && to.Kind == InventorySlotKind.Main)
            {
                success = inventory.TryMoveFromQuickSlot(to.SlotIndex);
            }

            ClearSelection();

            if (success)
            {
                ShowHint(UIText.Format(ConfigUITexts.Inventory.MovedHint, ItemDisplayUtility.GetDisplayName(movingItem)));
            }
            else
            {
                ShowHint(ConfigUITexts.Inventory.MoveBlocked);
            }

            Refresh();
        }

        private void ClearSelection()
        {
            if (selectedSlot != null)
            {
                selectedSlot.SetSelected(false);
                selectedSlot = null;
            }
        }

        private void HideDragGhost()
        {
            if (dragGhostRoot != null)
            {
                dragGhostRoot.SetActive(false);
            }
        }

        private Camera ResolveCanvasCamera()
        {
            Canvas canvas = GetComponentInParent<Canvas>();
            if (canvas == null)
            {
                return null;
            }

            Canvas root = canvas.rootCanvas;
            if (root == null || root.renderMode == RenderMode.ScreenSpaceOverlay)
            {
                return null;
            }

            return root.worldCamera;
        }
    }
}
