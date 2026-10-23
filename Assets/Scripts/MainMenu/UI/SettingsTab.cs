using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 设置面板顶部的页签按钮（「基础设置」/「键位设置」）。
///
/// 只负责"长什么样"：选中时换成橙色按钮贴图 + 浅色文字，
/// 未选中时用灰色按钮贴图 + 深色文字。谁被选中由 SettingsPanelUI 统一调度。
/// </summary>
public class SettingsTab : MonoBehaviour
{
    [Header("页签数据")]
    [Tooltip("对应第几页，从 0 开始")]
    [SerializeField] private int pageIndex;

    [Header("外观引用（留空会自动在本物体/子物体上找）")]
    [SerializeField] private Image background;
    [SerializeField] private Text label;

    [Header("选中 / 未选中 贴图")]
    [SerializeField] private Sprite normalSprite;
    [SerializeField] private Sprite selectedSprite;

    [Header("选中 / 未选中 文字颜色")]
    [SerializeField] private Color normalTextColor = new Color(0.16f, 0.15f, 0.18f, 1f);
    [SerializeField] private Color selectedTextColor = new Color(1f, 0.97f, 0.90f, 1f);

    private Button button;

    /// <summary>页签对应的页下标（从 0 开始）。</summary>
    public int PageIndex { get { return pageIndex; } }

    private void Awake()
    {
        EnsureRefs();
    }

    /// <summary>
    /// 兜底解析外观引用。父物体 Awake 先于子物体执行，
    /// 所以 SettingsPanelUI 在 Awake 里回显选中态时本组件可能还没跑过 Awake。
    /// </summary>
    private void EnsureRefs()
    {
        if (background == null) background = GetComponent<Image>();
        if (label == null) label = GetComponentInChildren<Text>(true);
        if (button == null) button = GetComponent<Button>();
    }

    /// <summary>由构建脚本调用，一次性写好页下标与外观贴图。</summary>
    public void Configure(int newPageIndex, Sprite normal, Sprite selected,
        Color normalText, Color selectedText)
    {
        pageIndex = newPageIndex;
        normalSprite = normal;
        selectedSprite = selected;
        normalTextColor = normalText;
        selectedTextColor = selectedText;
    }

    /// <summary>绑定点击回调。会先清掉旧监听，避免重复注册。</summary>
    public void Bind(UnityEngine.Events.UnityAction<SettingsTab> onClick)
    {
        EnsureRefs();
        if (button == null) return;

        button.onClick.RemoveAllListeners();
        button.onClick.AddListener(delegate { onClick(this); });
    }

    /// <summary>切换选中态外观。</summary>
    public void SetSelected(bool selected)
    {
        EnsureRefs();

        if (background != null)
        {
            Sprite want = selected ? selectedSprite : normalSprite;
            if (want != null) background.sprite = want;
        }

        if (label != null)
        {
            label.color = selected ? selectedTextColor : normalTextColor;
        }
    }
}
