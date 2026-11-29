using System;
using Rouge.Battle.Loot;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Rouge.Battle.UI
{
    /// <summary>
    /// ▸ 模块：LootEntryUI（双栏搜刮左栏的单行战利品）
    ///   是什么：一行显示图标、名称、分类/占格/价值摘要、堆叠数量，并把悬停与点击事件抛给 <see cref="LootPanelUI"/>。
    ///   约束：只负责展示与转发，不持有容器引用、不直接改容器数据。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class LootEntryUI : MonoBehaviour,
        IPointerEnterHandler,
        IPointerExitHandler,
        IPointerMoveHandler,
        IPointerClickHandler
    {
        [Header("视觉")]
        [SerializeField] private Image backgroundImage;

        [Tooltip("选中 / 悬停高亮边框（可选）。")]
        [SerializeField] private Image highlightImage;

        [SerializeField] private Image iconImage;
        [SerializeField] private TextMeshProUGUI nameText;
        [SerializeField] private TextMeshProUGUI summaryText;
        [SerializeField] private TextMeshProUGUI countText;

        [Tooltip("点击拾取按钮（可选）；绑定后点击按钮等同点击整行。")]
        [SerializeField] private Button takeButton;

        [Header("颜色")]
        [SerializeField] private Color normalBackgroundColor = new Color(0.15f, 0.15f, 0.19f, 0.85f);
        [SerializeField] private Color hoverBackgroundColor = new Color(0.24f, 0.26f, 0.32f, 0.95f);
        [SerializeField] private Color normalNameColor = Color.white;
        [SerializeField] private Color disabledNameColor = new Color(0.62f, 0.62f, 0.66f, 1f);
        [SerializeField] private Color countColor = new Color(1f, 0.84f, 0.5f, 1f);

        private LootStack stack;
        private int index = -1;
        private bool canTake = true;
        private bool selected;

        /// <summary>当前行在来源列表中的下标；无效为 -1。</summary>
        public int Index { get { return index; } }

        /// <summary>当前行的战利品堆（值类型）。</summary>
        public LootStack Stack { get { return stack; } }

        /// <summary>是否为空行。</summary>
        public bool IsEmpty { get { return stack.IsEmpty; } }

        /// <summary>指针进入（屏幕坐标）。</summary>
        public event Action<LootEntryUI, Vector2> PointerEntered;

        /// <summary>指针移动（屏幕坐标）。</summary>
        public event Action<LootEntryUI, Vector2> PointerMoved;

        /// <summary>指针离开。</summary>
        public event Action<LootEntryUI> PointerExited;

        /// <summary>点击整行 / 拾取按钮。</summary>
        public event Action<LootEntryUI> Clicked;

        private void Awake()
        {
            if (takeButton != null)
            {
                takeButton.onClick.AddListener(HandleTakeButton);
            }

            if (iconImage != null)
            {
                iconImage.preserveAspect = true;
            }
        }

        private void OnDestroy()
        {
            if (takeButton != null)
            {
                takeButton.onClick.RemoveListener(HandleTakeButton);
            }
        }

        /// <summary>绑定一行战利品。</summary>
        public void Bind(int stackIndex, LootStack lootStack, bool interactable)
        {
            index = stackIndex;
            stack = lootStack;
            canTake = interactable;
            selected = false;
            Refresh();
        }

        /// <summary>清空行。</summary>
        public void Clear()
        {
            index = -1;
            stack = default(LootStack);
            canTake = false;
            selected = false;
            Refresh();
        }

        /// <summary>设置选中态。</summary>
        public void SetSelected(bool value)
        {
            selected = value;
            Refresh();
        }

        /// <summary>设置是否可拾取（背包已满时仍可点，由面板给出“背包已满”提示，所以这里只影响视觉）。</summary>
        public void SetInteractable(bool value)
        {
            canTake = value;
            Refresh();
        }

        private void Refresh()
        {
            bool empty = stack.IsEmpty;

            if (iconImage != null)
            {
                iconImage.enabled = !empty && stack.Item != null && stack.Item.icon != null;
                if (!empty && stack.Item != null)
                {
                    iconImage.sprite = stack.Item.icon;
                }
            }

            if (nameText != null)
            {
                nameText.text = empty ? string.Empty : ItemDisplayUtility.GetDisplayName(stack.Item);
                nameText.color = canTake ? normalNameColor : disabledNameColor;
            }

            if (summaryText != null)
            {
                summaryText.text = empty ? string.Empty : ItemDisplayUtility.BuildSummaryLine(stack.Item);
            }

            if (countText != null)
            {
                countText.text = empty ? string.Empty : ItemDisplayUtility.BuildCountText(stack.Count);
                countText.color = countColor;
            }

            if (backgroundImage != null)
            {
                backgroundImage.color = selected || IsHovered ? hoverBackgroundColor : normalBackgroundColor;
            }

            if (highlightImage != null)
            {
                highlightImage.enabled = selected;
            }

            if (takeButton != null)
            {
                takeButton.interactable = !empty;
            }
        }

        private bool IsHovered { get; set; }

        public void OnPointerEnter(PointerEventData eventData)
        {
            IsHovered = true;
            Refresh();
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
            IsHovered = false;
            Refresh();
            PointerExited?.Invoke(this);
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData == null || eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }

            if (IsEmpty)
            {
                return;
            }

            Clicked?.Invoke(this);
        }

        private void HandleTakeButton()
        {
            if (!IsEmpty)
            {
                Clicked?.Invoke(this);
            }
        }
    }
}
