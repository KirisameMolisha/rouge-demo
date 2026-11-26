using Rouge.UI;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 主菜单按钮逻辑（挂在场景里的 Canvas 物体上）。
///
/// Phase 1.2 接入：
///   · 创建并持有当前场景的 UIRouter；
///   · 注册画布下的所有 UIPanel（含未激活面板），打开面板统一走路由，
///     由路由维护栈顺序与 Esc 返回；
///   · 保留原有按名字找按钮/按引用开面板的兜底，场景无需改序列化引用。
/// </summary>
public class MainMenuUI : MonoBehaviour
{
    [Header("面板引用（从层级窗口把物体拖进下面的框）")]

    [Tooltip("点击\"开始游戏\"按钮时显示的存档槽面板（SaveSlotPanel）。未激活的物体也能拖")]
    [SerializeField] private GameObject saveSlotPanel;

    [Tooltip("点击\"游戏设置\"按钮时要显示的面板（SettingsPanel）。可以是未激活状态")]
    [SerializeField] private GameObject settingsPanel;

    private UIRouter router;

    /// <summary>当前主菜单场景的路由（供其它脚本查询栈顶/主动返回）。</summary>
    public UIRouter Router { get { return router; } }

    private void Awake()
    {
        router = new UIRouter();
        router.RegisterAll(GetComponentsInChildren<UIPanel>(true));

        RegisterPanelReference(saveSlotPanel);
        RegisterPanelReference(settingsPanel);

        Bind("Btn_Start", OnStartGame);      // 开始游戏 → 打开存档槽面板
        Bind("Btn_Settings", OnSettings);    // 游戏设置 → 打开设置面板
        Bind("Btn_Exit", OnExitGame);        // 结束游戏
    }

    private void OnDestroy()
    {
        if (router != null)
        {
            router.Clear();
            router = null;
        }
    }

    /// <summary>
    /// 按名字在所有子物体里找到按钮，把 action 方法挂到它的点击事件上。
    /// </summary>
    private void Bind(string buttonName, UnityEngine.Events.UnityAction action)
    {
        Button[] buttons = GetComponentsInChildren<Button>(true);
        foreach (Button btn in buttons)
        {
            if (btn.gameObject.name == buttonName)
            {
                btn.onClick.AddListener(action);
                return;
            }
        }
        Debug.LogWarning("[MainMenuUI] 未找到按钮: " + buttonName);
    }

    /// <summary>开始游戏：打开存档槽面板（新建存档/继续游戏都在面板内完成）。</summary>
    public void OnStartGame()
    {
        OpenPanel(saveSlotPanel, "SaveSlotPanel");
    }

    /// <summary>游戏设置：显示设置面板。</summary>
    public void OnSettings()
    {
        OpenPanel(settingsPanel, "SettingsPanel");
    }

    /// <summary>
    /// 通用开面板：优先用检视面板拖入的引用；没拖时退回按名字查找。
    /// 面板挂了 UIPanel 时走路由；否则退化为旧的 UIPanelFade.Show。
    /// </summary>
    private void OpenPanel(GameObject panel, string fallbackName)
    {
        GameObject target = panel;

        if (target == null)
        {
            Transform found = transform.Find(fallbackName);
            if (found != null) target = found.gameObject;
        }

        if (target == null)
        {
            Debug.LogWarning("[MainMenuUI] 面板未指定：请在检视面板拖入 " + fallbackName);
            return;
        }

        UIPanel routed = target.GetComponent<UIPanel>();
        if (routed != null)
        {
            if (routed.Router == null && router != null) router.Register(routed);
            if (router != null)
            {
                router.Open(routed);
                return;
            }
        }

        UIPanelFade fade = target.GetComponent<UIPanelFade>();
        if (fade != null) fade.Show();
        else target.SetActive(true);
    }

    private void RegisterPanelReference(GameObject panel)
    {
        if (panel == null || router == null) return;

        UIPanel routed = panel.GetComponent<UIPanel>();
        if (routed != null) router.Register(routed);
    }

    /// <summary>结束游戏：退出应用。编辑器里测试时改为停止播放模式。</summary>
    public void OnExitGame()
    {
#if UNITY_EDITOR
        // 在编辑器里运行时，退出 = 停止播放模式
        UnityEditor.EditorApplication.isPlaying = false;
#else
        // 打包成正式游戏后，这行才会被编译，真正退出程序
        Application.Quit();
#endif
    }
}
