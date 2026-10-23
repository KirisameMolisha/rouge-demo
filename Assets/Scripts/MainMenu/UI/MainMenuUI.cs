using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 主菜单按钮逻辑（挂在场景里的 Canvas 物体上）。
///
/// 工作方式：Awake 时给三个菜单按钮绑定点击事件。
/// 按钮本身只负责"被点击"，具体做什么事由这个脚本的方法决定。
/// "继续游戏"按钮已按需求删除：新建存档和继续游戏统一在存档槽面板里完成，
/// 所以"开始游戏"按钮的职责变成"打开存档槽面板"。
/// </summary>
public class MainMenuUI : MonoBehaviour
{
    [Header("面板引用（从层级窗口把物体拖进下面的框）")]

    [Tooltip("点击\"开始游戏\"按钮时显示的存档槽面板（SaveSlotPanel）。未激活的物体也能拖")]
    [SerializeField] private GameObject saveSlotPanel;

    [Tooltip("点击\"游戏设置\"按钮时要显示的面板（SettingsPanel）。可以是未激活状态")]
    [SerializeField] private GameObject settingsPanel;

    /// <summary>
    /// Awake：物体创建后最早执行的生命周期函数，只执行一次。
    /// 适合做一次性的初始化工作（绑定事件、读配置）。
    /// </summary>
    private void Awake()
    {
        Bind("Btn_Start", OnStartGame);      // 开始游戏 → 打开存档槽面板
        Bind("Btn_Settings", OnSettings);    // 游戏设置 → 打开设置面板
        Bind("Btn_Exit", OnExitGame);        // 结束游戏
    }

    /// <summary>
    /// 按名字在所有子物体里找到按钮，把 action 方法挂到它的点击事件上。
    /// 参数 buttonName：物体名；参数 action：点击时要执行的方法。
    /// </summary>
    private void Bind(string buttonName, UnityEngine.Events.UnityAction action)
    {
        // GetComponentsInChildren<Button>(true)：收集所有子物体上的 Button 组件。
        // true 表示连未激活的子物体也搜索（默认 false 只搜激活的）。
        Button[] buttons = GetComponentsInChildren<Button>(true);
        foreach (Button btn in buttons)
        {
            if (btn.gameObject.name == buttonName)
            {
                // AddListener：把方法追加到按钮的 onClick 事件列表。
                // 点击按钮时，列表里的所有方法会被依次调用。
                btn.onClick.AddListener(action);
                return;
            }
        }
        // 找不到时打警告而不是报错，方便排查是哪个名字写错了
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
    /// 注意用 transform.Find 而不是 GameObject.Find：
    /// GameObject.Find 找不到未激活的物体，transform.Find 可以。
    ///
    /// 面板上挂了 UIPanelFade 时走淡入动画，否则退化成直接显示，
    /// 这样即使某个面板没配淡入组件也不会报错。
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

        UIPanelFade fade = target.GetComponent<UIPanelFade>();
        if (fade != null) fade.Show();
        else target.SetActive(true);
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
