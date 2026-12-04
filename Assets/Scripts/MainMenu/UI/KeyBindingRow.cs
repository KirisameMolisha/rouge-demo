using UnityEngine;
using UnityEngine.UI;
using Rouge.Core.Data;

/// <summary>
/// 键位设置页的一行：左边是动作名，右边是当前按键按钮。
///
/// Demo 期键位固定（见 GDD 6.x / 需求表 #22）：本脚本默认只读展示，
/// 不提供点击重绑；<see cref="readOnly"/> 关闭时才保留旧的等待输入逻辑。
/// </summary>
public class KeyBindingRow : MonoBehaviour
{
    [Header("动作")]
    [Tooltip("显示在左侧的动作名，例如「移动向上」")]
    [SerializeField] private string actionName = "移动向上";

    [Tooltip("当前绑定的按键")]
    [SerializeField] private KeyCode key = KeyCode.W;

    [Tooltip("重置设置时回到的按键")]
    [SerializeField] private KeyCode defaultKey = KeyCode.W;

    [Tooltip("Demo 期固定键位：只读展示，不可点击重绑")]
    [SerializeField] private bool readOnly = true;

    [Tooltip("按键文案覆盖（留空则按 key 自动生成，例如 WASD、鼠标、空格 / 右键）")]
    [SerializeField] private string keyTextOverride = "";

    [Header("结构引用")]
    [SerializeField] private Text actionLabel;
    [SerializeField] private Text keyLabel;
    [SerializeField] private Button keyButton;
    [SerializeField] private Image keyImage;

    [Header("等待输入时的贴图")]
    [SerializeField] private Sprite normalSprite;
    [SerializeField] private Sprite listeningSprite;

    private bool listening;

    /// <summary>动作名。</summary>
    public string ActionName { get { return actionName; } }

    /// <summary>当前绑定的按键。</summary>
    public KeyCode Key { get { return key; } }

    /// <summary>是否正在等待玩家按键。</summary>
    public bool IsListening { get { return listening; } }

    private void Start()
    {
        EnsureRefs();

        if (keyButton != null)
        {
            keyButton.onClick.RemoveAllListeners();

            if (readOnly)
            {
                // Demo 期键位固定：禁用点击，并停掉悬停缩放/提亮，避免看起来可交互
                keyButton.interactable = false;
                UIButtonFeedback feedback = keyButton.GetComponent<UIButtonFeedback>();
                if (feedback != null) feedback.enabled = false;
            }
            else
            {
                keyButton.onClick.AddListener(BeginListen);
            }
        }

        Refresh();
    }

    private void EnsureRefs()
    {
        if (actionLabel == null)
        {
            Transform t = transform.Find("Text_Action");
            if (t != null) actionLabel = t.GetComponent<Text>();
        }
        if (keyLabel == null)
        {
            Transform t = transform.Find("Btn_Key/Text_Key");
            if (t != null) keyLabel = t.GetComponent<Text>();
        }
        if (keyButton == null)
        {
            Transform t = transform.Find("Btn_Key");
            if (t != null) keyButton = t.GetComponent<Button>();
        }
        if (keyImage == null && keyButton != null) keyImage = keyButton.GetComponent<Image>();
    }

    /// <summary>由构建脚本调用，一次性写好动作与默认键。</summary>
    public void Configure(string newActionName, KeyCode newKey, Sprite normal, Sprite listening)
    {
        Configure(newActionName, newKey, normal, listening, null);
    }

    /// <summary>
    /// 由构建脚本/设置面板调用：动作名、按键、贴图与按键文案覆盖。
    /// keyText 非空时优先显示它（用于 WASD、鼠标、空格 / 右键这类组合键）。
    /// </summary>
    public void Configure(string newActionName, KeyCode newKey, Sprite normal, Sprite listening, string keyText)
    {
        actionName = newActionName;
        key = newKey;
        defaultKey = newKey;
        normalSprite = normal;
        listeningSprite = listening;
        keyTextOverride = keyText;
        Refresh();
    }

    /// <summary>进入等待输入状态。</summary>
    public void BeginListen()
    {
        if (readOnly) return;

        listening = true;

        if (keyLabel != null) keyLabel.text = ConfigUITexts.Mainmenu.KeyWaiting;
        if (keyImage != null && listeningSprite != null) keyImage.sprite = listeningSprite;
    }

    /// <summary>回到默认按键（重置设置时用）。</summary>
    public void ResetToDefault()
    {
        key = defaultKey;
        listening = false;
        Refresh();
    }

    private void Update()
    {
        if (!listening) return;

        if (Input.GetKeyDown(KeyCode.Escape))
        {
            listening = false;
            Refresh();
            return;
        }

        foreach (KeyCode candidate in System.Enum.GetValues(typeof(KeyCode)))
        {
            if (candidate == KeyCode.Escape) continue;
            if (!Input.GetKeyDown(candidate)) continue;

            key = candidate;
            listening = false;
            Refresh();
            return;
        }
    }

    private void Refresh()
    {
        if (actionLabel != null) actionLabel.text = actionName;
        if (keyLabel != null) keyLabel.text = string.IsNullOrEmpty(keyTextOverride) ? KeyName(key) : keyTextOverride;
        if (keyImage != null && normalSprite != null) keyImage.sprite = normalSprite;
    }

    /// <summary>把 KeyCode 转成玩家看得懂的短名（W / 空格 / Esc …）。</summary>
    public static string KeyName(KeyCode code)
    {
        switch (code)
        {
            case KeyCode.Space: return ConfigUITexts.Mainmenu.KeySpace;
            case KeyCode.Escape: return "Esc";
            case KeyCode.LeftShift: return ConfigUITexts.Mainmenu.KeyLeftShift;
            case KeyCode.RightShift: return ConfigUITexts.Mainmenu.KeyRightShift;
            case KeyCode.LeftControl: return ConfigUITexts.Mainmenu.KeyLeftCtrl;
            case KeyCode.RightControl: return ConfigUITexts.Mainmenu.KeyRightCtrl;
            case KeyCode.LeftAlt: return ConfigUITexts.Mainmenu.KeyLeftAlt;
            case KeyCode.RightAlt: return ConfigUITexts.Mainmenu.KeyRightAlt;
            case KeyCode.Tab: return "Tab";
            case KeyCode.Return: return ConfigUITexts.Mainmenu.KeyEnter;
            case KeyCode.Backspace: return ConfigUITexts.Mainmenu.KeyBackspace;
            case KeyCode.UpArrow: return "↑";
            case KeyCode.DownArrow: return "↓";
            case KeyCode.LeftArrow: return "←";
            case KeyCode.RightArrow: return "→";
            case KeyCode.Mouse0: return ConfigUITexts.Mainmenu.KeyMouseLeft;
            case KeyCode.Mouse1: return ConfigUITexts.Mainmenu.KeyMouseRight;
        }

        string name = code.ToString();

        // Alpha0~Alpha9 → 0~9
        if (name.Length == 6 && name.StartsWith("Alpha")) return name.Substring(5);

        // Keypad0~Keypad9 → 小键盘 0~9
        if (name.StartsWith("Keypad")) return UIText.Format(ConfigUITexts.Mainmenu.KeyNumpad, name.Substring(6));

        return name;
    }
}
