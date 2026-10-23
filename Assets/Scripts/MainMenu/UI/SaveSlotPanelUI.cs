using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 存档槽面板逻辑（挂在 SaveSlotPanel 物体上）。
///
/// 当前阶段（UI 先行）只做三件事：
/// 1. 关闭按钮被点击时淡出面板；
/// 2. 按 Esc 键淡出面板（与设置面板行为一致）；
/// 3. 开合动画交给 UIPanelFade，动画期间面板不响应点击。
///
/// 存档数据层接入后再补全：面板每次显示时读取三个槽位的存档状态，
/// 逐行切换"空态（+ 按钮）/ 有档态（StateOccupied）"两组子物体的显隐，
/// 并刷新每行的进度、时长文本。
/// </summary>
public class SaveSlotPanelUI : MonoBehaviour
{
    [Header("控件引用（从层级窗口把物体拖进下面的框）")]

    [Tooltip("面板的关闭按钮：拖带 Button 组件的物体（右上角的 CloseButton）")]
    [SerializeField] private Button closeButton;

    /// <summary>面板淡入淡出组件。</summary>
    private UIPanelFade fade;

    /// <summary>
    /// 第一次激活时执行一次：缓存淡入淡出组件、绑定关闭按钮。
    /// 面板平时是未激活状态，所以 Awake 不会在场景启动时执行，
    /// 而是第一次 SetActive(true) 时才执行。
    /// </summary>
    private void Awake()
    {
        fade = GetComponent<UIPanelFade>();
        if (fade == null) fade = gameObject.AddComponent<UIPanelFade>();

        if (closeButton == null)
        {
            foreach (Button b in GetComponentsInChildren<Button>(true))
            {
                if (b.gameObject.name == "CloseButton") { closeButton = b; break; }
            }
        }

        if (closeButton == null)
        {
            Debug.LogWarning("[SaveSlotPanelUI] 关闭按钮引用未拖入：面板将只能用 Esc 关闭");
            return;
        }

        // onClick：点击时触发。AddListener 是运行时监听，检视面板 OnClick 框里看不到
        closeButton.onClick.AddListener(Close);
    }

    /// <summary>每帧执行：监听 Esc 键关闭面板。</summary>
    private void Update()
    {
        // GetKeyDown：按键被按下的这一帧返回一次 true（按住不放只触发一次）
        if (Input.GetKeyDown(KeyCode.Escape)) Close();
    }

    /// <summary>
    /// 取淡入淡出组件。面板平时是未激活的，Awake 没跑过，
    /// 所以每次都要兜底查一次，不能只靠 Awake 缓存的字段。
    /// </summary>
    private UIPanelFade ResolveFade()
    {
        if (fade == null) fade = GetComponent<UIPanelFade>();
        if (fade == null) fade = gameObject.AddComponent<UIPanelFade>();
        return fade;
    }

    /// <summary>淡入并显示面板（供 MainMenuUI 等其他脚本调用）。</summary>
    public void Open()
    {
        ResolveFade().Show();
    }

    /// <summary>淡出并隐藏面板（供关闭按钮和其他脚本调用）。</summary>
    public void Close()
    {
        ResolveFade().Hide();
    }

    // TODO（存档逻辑阶段）：
    // 1. 在 OnEnable() 里遍历三个 SlotRow，读存档状态后切换
    //    StateEmpty（+ 按钮）与 StateOccupied 的显隐；
    // 2. 刷新每行"存档进度"和"游戏时长"文本（当前阶段为占位值）；
    // 3. 接"+"新建存档、"继续游戏"读档进场景、"删除存档"+确认弹窗的完整逻辑。
}
