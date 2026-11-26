using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 像素风下拉框（分辨率选项用）。
///
/// 结构（由 MainMenuSceneBuilder 生成）：
///   ResDropdown
///   ├── Btn_Header   ← 折叠态，显示当前值 + 向下箭头
///   └── List         ← 展开态，向上弹出（控件在面板底部，往上弹不会被底栏挡住）
///
/// 点击表头展开/收起；点选项选中并收起；点面板其他位置或按 Esc 也会收起。
/// </summary>
public class PixelDropdown : MonoBehaviour
{
    [Header("结构引用")]
    [SerializeField] private Button headerButton;
    [SerializeField] private Image headerImage;
    [SerializeField] private Text headerLabel;
    [SerializeField] private RectTransform listRoot;
    [SerializeField] private Image arrowImage;
    [SerializeField] private Sprite closedArrow;
    [SerializeField] private Sprite openArrow;

    [Header("选项（顺序即显示顺序）")]
    [SerializeField] private List<Button> itemButtons = new List<Button>();
    [SerializeField] private List<Image> itemImages = new List<Image>();
    [SerializeField] private List<Text> itemLabels = new List<Text>();
    [SerializeField] private List<string> itemTexts = new List<string>();

    [Header("选项配色")]
    [SerializeField] private Sprite itemNormalSprite;
    [SerializeField] private Sprite itemSelectedSprite;
    [SerializeField] private Color itemNormalTextColor = new Color(0.16f, 0.15f, 0.18f, 1f);
    [SerializeField] private Color itemSelectedTextColor = new Color(1f, 0.97f, 0.90f, 1f);

    [Tooltip("当前选中项下标")]
    [SerializeField] private int selectedIndex;

    /// <summary>选中项变化回调（参数是新下标）。</summary>
    public Action<int> onValueChanged;

    private bool isOpen;
    private RectTransform rect;
    private Canvas canvas;

    /// <summary>
    /// 由构建脚本一次性注入全部引用与配色。
    /// </summary>
    public void Setup(Button newHeaderButton, Image newHeaderImage, Text newHeaderLabel,
        GameObject newListRoot, Image newArrowImage,
        List<Button> newItemButtons, List<Image> newItemImages,
        List<Text> newItemLabels, List<string> newItemTexts,
        Sprite normalSprite, Sprite selectedSprite,
        Color normalTextColor, Color selectedTextColor, int initialIndex)
    {
        headerButton = newHeaderButton;
        headerImage = newHeaderImage;
        headerLabel = newHeaderLabel;
        listRoot = newListRoot != null ? newListRoot.GetComponent<RectTransform>() : null;
        arrowImage = newArrowImage;

        itemButtons = newItemButtons ?? new List<Button>();
        itemImages = newItemImages ?? new List<Image>();
        itemLabels = newItemLabels ?? new List<Text>();
        itemTexts = newItemTexts ?? new List<string>();

        itemNormalSprite = normalSprite;
        itemSelectedSprite = selectedSprite;
        itemNormalTextColor = normalTextColor;
        itemSelectedTextColor = selectedTextColor;

        selectedIndex = Mathf.Clamp(initialIndex, 0, Mathf.Max(0, itemTexts.Count - 1));

        // 构建期列表默认收起
        if (listRoot != null) listRoot.gameObject.SetActive(false);
    }

    /// <summary>当前选中项下标。</summary>
    public int Value { get { return selectedIndex; } }

    /// <summary>下拉列表是否展开。</summary>
    public bool IsOpen { get { return isOpen; } }

    /// <summary>
    /// 最近一次“收起”的帧号。面板的 Esc 处理靠它判断“这一帧的 Esc 已经被下拉框消费”，
    /// 避免同一次按键先关下拉、又立刻把整个设置面板关掉。
    /// </summary>
    public int LastClosedFrame { get; private set; }

    /// <summary>选项数量。</summary>
    public int ItemCount { get { return itemTexts != null ? itemTexts.Count : 0; } }

    /// <summary>取第 index 项的文本；越界返回空串。</summary>
    public string TextAt(int index)
    {
        if (itemTexts == null || index < 0 || index >= itemTexts.Count) return string.Empty;
        return itemTexts[index] != null ? itemTexts[index] : string.Empty;
    }

    private void Awake()
    {
        rect = GetComponent<RectTransform>();
        canvas = GetComponentInParent<Canvas>();
    }

    private void Start()
    {
        if (headerButton != null)
        {
            headerButton.onClick.RemoveAllListeners();
            headerButton.onClick.AddListener(Toggle);
        }

        for (int i = 0; i < itemButtons.Count; i++)
        {
            if (itemButtons[i] == null) continue;
            int captured = i;
            itemButtons[i].onClick.RemoveAllListeners();
            itemButtons[i].onClick.AddListener(delegate { Select(captured); });
        }

        SetOpen(false);
        Refresh();
    }

    private void Update()
    {
        if (!isOpen) return;

        if (Input.GetKeyDown(KeyCode.Escape))
        {
            SetOpen(false);
            return;
        }

        // 点在下拉框（含展开的列表）外面就收起
        if (Input.GetMouseButtonDown(0) && !ContainsScreenPoint(Input.mousePosition))
        {
            SetOpen(false);
        }
    }

    /// <summary>展开 / 收起。</summary>
    public void Toggle()
    {
        SetOpen(!isOpen);
    }

    /// <summary>强制设置展开状态。</summary>
    public void SetOpen(bool open)
    {
        // 只在“开着 → 收起”的瞬间记录帧号，Start 里的初始化收起不算
        if (!open && isOpen) LastClosedFrame = Time.frameCount;
        isOpen = open;

        if (listRoot != null) listRoot.gameObject.SetActive(open);

        if (arrowImage != null)
        {
            Sprite want = open ? openArrow : closedArrow;
            if (want != null) arrowImage.sprite = want;
        }
    }

    /// <summary>只改显示，不触发回调（用于面板打开时回显）。</summary>
    public void SetValueWithoutNotify(int index)
    {
        selectedIndex = Mathf.Clamp(index, 0, Mathf.Max(0, itemTexts.Count - 1));
        Refresh();
    }

    /// <summary>改选中项并触发回调。</summary>
    public void SetValue(int index)
    {
        Select(index);
    }

    private void Select(int index)
    {
        if (itemTexts.Count == 0) return;

        int clamped = Mathf.Clamp(index, 0, itemTexts.Count - 1);
        bool changed = clamped != selectedIndex;

        selectedIndex = clamped;
        Refresh();
        SetOpen(false);

        if (changed && onValueChanged != null) onValueChanged(selectedIndex);
    }

    /// <summary>把选中项同步到表头与列表项的外观上。</summary>
    private void Refresh()
    {
        if (headerLabel != null && selectedIndex >= 0 && selectedIndex < itemTexts.Count)
        {
            headerLabel.text = itemTexts[selectedIndex];
        }

        for (int i = 0; i < itemTexts.Count; i++)
        {
            bool selected = i == selectedIndex;

            if (i < itemImages.Count && itemImages[i] != null)
            {
                Sprite want = selected ? itemSelectedSprite : itemNormalSprite;
                if (want != null) itemImages[i].sprite = want;
            }

            if (i < itemLabels.Count && itemLabels[i] != null)
            {
                itemLabels[i].color = selected ? itemSelectedTextColor : itemNormalTextColor;
            }
        }
    }

    /// <summary>屏幕点是否落在表头或展开列表的矩形内。</summary>
    private bool ContainsScreenPoint(Vector2 screenPoint)
    {
        Camera cam = canvas != null ? canvas.worldCamera : null;

        if (rect != null && RectTransformUtility.RectangleContainsScreenPoint(rect, screenPoint, cam))
        {
            return true;
        }

        if (isOpen && listRoot != null &&
            RectTransformUtility.RectangleContainsScreenPoint(listRoot, screenPoint, cam))
        {
            return true;
        }

        return false;
    }
}
