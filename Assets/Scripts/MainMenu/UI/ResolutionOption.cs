using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 单个分辨率选项按钮（挂在 Btn_Res_1920x1080 这类物体上）。
///
/// 只负责"长什么样"：选中时换成橙色按钮贴图 + 浅色文字，
/// 未选中时用灰色按钮贴图 + 深色文字。
/// 谁被选中由 SettingsPanelUI 统一调度，选项之间互不通信。
/// </summary>
public class ResolutionOption : MonoBehaviour
{
    [Header("选项数据")]
    [Tooltip("选项序号，从 0 开始，用来排序")]
    [SerializeField] private int index;

    [Tooltip("这个选项代表的屏幕宽度")]
    [SerializeField] private int screenWidth = 1920;

    [Tooltip("这个选项代表的屏幕高度")]
    [SerializeField] private int screenHeight = 1080;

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

    /// <summary>选项序号（从 0 开始）。</summary>
    public int Index { get { return index; } }

    /// <summary>该选项对应的屏幕宽度。</summary>
    public int ScreenWidth { get { return screenWidth; } }

    /// <summary>该选项对应的屏幕高度。</summary>
    public int ScreenHeight { get { return screenHeight; } }

    private void Awake()
    {
        EnsureRefs();
    }

    /// <summary>
    /// 兜底解析外观引用。
    ///
    /// 为什么不能只在 Awake 里做：Unity 激活一个层级时，父物体的 Awake
    /// 先于子物体执行。SettingsPanelUI（挂在面板根上）的 Awake 里就会调用
    /// SetSelected() 回显当前选中项，而此时本组件的 Awake 还没跑过，
    /// background / label 都是 null —— 直接写就成了空操作。
    /// 所以 SetSelected / Bind 里也要各兜底一次。
    /// </summary>
    private void EnsureRefs()
    {
        if (background == null) background = GetComponent<Image>();
        if (label == null) label = GetComponentInChildren<Text>(true);
        if (button == null) button = GetComponent<Button>();
    }

    /// <summary>由构建脚本调用，一次性写好选项数据与外观贴图（省得在检视面板里逐个手填）。</summary>
    public void Configure(int newIndex, int width, int height,
        Sprite normal, Sprite selected, Color normalText, Color selectedText)
    {
        index = newIndex;
        screenWidth = width;
        screenHeight = height;

        normalSprite = normal;
        selectedSprite = selected;
        normalTextColor = normalText;
        selectedTextColor = selectedText;
    }

    /// <summary>绑定点击回调。会先清掉旧监听，避免重复注册。</summary>
    public void Bind(UnityEngine.Events.UnityAction<ResolutionOption> onClick)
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
