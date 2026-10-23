using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 设置面板逻辑（挂在 SettingsPanel 物体上）。
///
/// 面板分两页：
///   · 基础设置：音量（上）+ 分辨率下拉框（下）
///   · 键位设置：动作 / 按键两列表格，点按键可重新绑定
/// 底部左右分别是「保存设置」「重置设置」，两页共用。
///
/// 生命周期提示：面板平时是未激活状态，脚本完全不运行。第一次 Show() 调用
/// SetActive(true) 的瞬间才依次执行 Awake（仅一次）→ OnEnable（每次显示都执行）。
/// </summary>
public class SettingsPanelUI : MonoBehaviour
{
    [Header("通用")]
    [Tooltip("右上角关闭按钮")]
    [SerializeField] private Button closeButton;

    [Tooltip("底部保存按钮")]
    [SerializeField] private Button saveButton;

    [Tooltip("底部重置按钮")]
    [SerializeField] private Button resetButton;

    [Tooltip("操作提示文本（保存/重置后短暂显示）")]
    [SerializeField] private Text toastText;

    [Header("页签")]
    [Tooltip("页签按钮，下标 = 页下标")]
    [SerializeField] private SettingsTab[] tabs;

    [Tooltip("第 0 页：基础设置")]
    [SerializeField] private GameObject pageBasic;

    [Tooltip("第 1 页：键位设置")]
    [SerializeField] private GameObject pageKeys;

    [Header("基础设置页")]
    [Tooltip("音量滑条")]
    [SerializeField] private Slider volumeSlider;

    [Tooltip("音量数值文本（0~100）")]
    [SerializeField] private Text volumeValueText;

    [Tooltip("分辨率下拉框")]
    [SerializeField] private PixelDropdown resolutionDropdown;

    [Header("键位设置页")]
    [SerializeField] private KeyBindingRow[] keyRows;

    [Header("默认值")]
    [Tooltip("默认音量（重置设置时回到这个值）")]
    [SerializeField] private int defaultVolume = 100;

    [Tooltip("打开面板时默认显示第几页")]
    [SerializeField] private int defaultPage;

    [Tooltip("提示文本停留秒数")]
    [SerializeField] private float toastDuration = 1.4f;

    /// <summary>面板淡入淡出组件。</summary>
    private UIPanelFade fade;

    /// <summary>当前页下标。</summary>
    private int currentPage;

    /// <summary>提示文本的计时协程。</summary>
    private Coroutine toastRoutine;

    private void Awake()
    {
        fade = GetComponent<UIPanelFade>();
        if (fade == null) fade = gameObject.AddComponent<UIPanelFade>();

        ResolveRefs();

        if (closeButton != null) closeButton.onClick.AddListener(Close);
        if (saveButton != null) saveButton.onClick.AddListener(OnSaveClicked);
        if (resetButton != null) resetButton.onClick.AddListener(OnResetClicked);

        if (volumeSlider != null)
        {
            // wholeNumbers：滑条只取整数档，对应 0~100 的音量值
            volumeSlider.wholeNumbers = true;
            volumeSlider.minValue = 0f;
            volumeSlider.maxValue = 100f;
            volumeSlider.onValueChanged.AddListener(OnVolumeChanged);
        }

        if (resolutionDropdown != null)
        {
            resolutionDropdown.onValueChanged += OnResolutionChanged;
        }

        if (tabs != null)
        {
            for (int i = 0; i < tabs.Length; i++)
            {
                if (tabs[i] != null) tabs[i].Bind(OnTabClicked);
            }
        }

        // 回显：音量取当前全局音量，分辨率取当前屏幕分辨率
        ApplyVolume(Mathf.RoundToInt(AudioListener.volume * 100f), true);
        if (resolutionDropdown != null) resolutionDropdown.SetValueWithoutNotify(FindCurrentResolutionIndex());

        ShowPage(defaultPage);

        if (toastText != null) toastText.gameObject.SetActive(false);
    }

    /// <summary>每帧执行：Esc 关闭面板。</summary>
    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.Escape)) Close();
    }

    /// <summary>切到指定页（0 = 基础设置，1 = 键位设置）。</summary>
    public void ShowPage(int page)
    {
        currentPage = page < 0 ? 0 : page;

        if (pageBasic != null) pageBasic.SetActive(currentPage == 0);
        if (pageKeys != null) pageKeys.SetActive(currentPage == 1);

        if (tabs == null) return;
        for (int i = 0; i < tabs.Length; i++)
        {
            if (tabs[i] != null) tabs[i].SetSelected(tabs[i].PageIndex == currentPage);
        }
    }

    private void OnTabClicked(SettingsTab tab)
    {
        if (tab == null) return;
        ShowPage(tab.PageIndex);
    }

    /// <summary>音量滑条回调：刷新数值文本，并驱动全局音量。</summary>
    private void OnVolumeChanged(float value)
    {
        int shown = Mathf.RoundToInt(value);

        if (volumeValueText != null) volumeValueText.text = shown.ToString();

        // AudioListener.volume：全局音量，0 静音、1 最大。
        // 正式的 AudioMixer 音量系统留到"音量调整"阶段再接。
        AudioListener.volume = Mathf.Clamp01(shown / 100f);
    }

    /// <summary>把音量应用到滑条与文本上。silent = true 时不触发 onValueChanged。</summary>
    private void ApplyVolume(int value, bool silent)
    {
        value = Mathf.Clamp(value, 0, 100);

        if (volumeValueText != null) volumeValueText.text = value.ToString();

        if (volumeSlider != null)
        {
            // SetValueWithoutNotify：改显示值但不触发回调，避免回显时又跑一遍"应用"
            if (silent) volumeSlider.SetValueWithoutNotify(value);
            else volumeSlider.value = value;
        }

        AudioListener.volume = value / 100f;
    }

    /// <summary>分辨率下拉框回调。本轮只记日志，真正 Screen.SetResolution 留到后续阶段。</summary>
    private void OnResolutionChanged(int index)
    {
        Debug.Log("[SettingsPanel] 选中分辨率第 " + index + " 项（本轮仅做选中高亮，未真正切换）");
    }

    /// <summary>找"当前屏幕分辨率"对应的选项下标；对不上（比如 Game 视图被缩放）就用第一项。</summary>
    private int FindCurrentResolutionIndex()
    {
        if (resolutionDropdown == null) return 0;

        string want = Screen.width + "×" + Screen.height;
        for (int i = 0; i < resolutionDropdown.ItemCount; i++)
        {
            if (resolutionDropdown.TextAt(i) == want) return i;
        }
        return 0;
    }

    private void OnSaveClicked()
    {
        // 本轮只做界面反馈；真正的 PlayerPrefs / 配置文件持久化留到"设置保存"阶段
        Debug.Log("[SettingsPanel] 保存设置：音量 " + Mathf.RoundToInt(AudioListener.volume * 100f));
        ShowToast("设置已保存");
    }

    private void OnResetClicked()
    {
        ApplyVolume(defaultVolume, false);

        if (resolutionDropdown != null) resolutionDropdown.SetValueWithoutNotify(FindCurrentResolutionIndex());

        if (keyRows != null)
        {
            for (int i = 0; i < keyRows.Length; i++)
            {
                if (keyRows[i] != null) keyRows[i].ResetToDefault();
            }
        }

        Debug.Log("[SettingsPanel] 已重置为默认设置");
        ShowToast("已恢复默认设置");
    }

    /// <summary>短暂显示一行提示文本。</summary>
    private void ShowToast(string message)
    {
        if (toastText == null) return;

        toastText.text = message;
        toastText.gameObject.SetActive(true);

        if (toastRoutine != null) StopCoroutine(toastRoutine);
        toastRoutine = StartCoroutine(ToastRoutine());
    }

    private IEnumerator ToastRoutine()
    {
        Color baseColor = toastText.color;

        // 先完整显示一段时间，再用最后 0.4 秒淡出
        yield return new WaitForSecondsRealtime(Mathf.Max(0f, toastDuration - 0.4f));

        float elapsed = 0f;
        while (elapsed < 0.4f)
        {
            elapsed += Time.unscaledDeltaTime;
            Color c = baseColor;
            c.a = baseColor.a * (1f - elapsed / 0.4f);
            toastText.color = c;
            yield return null;
        }

        toastText.color = baseColor;
        toastText.gameObject.SetActive(false);
        toastRoutine = null;
    }

    /// <summary>
    /// 取淡入淡出组件。注意：面板平时是未激活的，Awake 根本没跑过，
    /// 所以不能只靠 Awake 里缓存的 fade 字段，这里每次都兜底查一次。
    /// </summary>
    private UIPanelFade ResolveFade()
    {
        if (fade == null) fade = GetComponent<UIPanelFade>();
        if (fade == null) fade = gameObject.AddComponent<UIPanelFade>();
        return fade;
    }

    /// <summary>淡入并显示面板。</summary>
    public void Open()
    {
        ResolveFade().Show();
    }

    /// <summary>淡出并隐藏面板。</summary>
    public void Close()
    {
        ResolveFade().Hide();
    }

    // ---------- 引用兜底 ----------

    private void ResolveRefs()
    {
        if (closeButton == null) closeButton = FindButton("Btn_Close");
        if (volumeSlider == null) volumeSlider = FindSlider("Slider_Volume");
        if (volumeValueText == null) volumeValueText = FindText("Text_VolumeValue");

        if (saveButton == null) saveButton = FindButton("Btn_Save");
        if (resetButton == null) resetButton = FindButton("Btn_Reset");
        if (toastText == null) toastText = FindText("Text_Toast");

        if (resolutionDropdown == null) resolutionDropdown = GetComponentInChildren<PixelDropdown>(true);

        if (pageBasic == null)
        {
            Transform t = transform.Find("SettingWindow/Plate/PageArea/Page_Basic");
            if (t != null) pageBasic = t.gameObject;
        }
        if (pageKeys == null)
        {
            Transform t = transform.Find("SettingWindow/Plate/PageArea/Page_Keys");
            if (t != null) pageKeys = t.gameObject;
        }

        if (tabs == null || tabs.Length == 0)
        {
            List<SettingsTab> found = new List<SettingsTab>(GetComponentsInChildren<SettingsTab>(true));
            found.Sort(delegate (SettingsTab a, SettingsTab b) { return a.PageIndex.CompareTo(b.PageIndex); });
            tabs = found.ToArray();
        }

        if (keyRows == null || keyRows.Length == 0)
        {
            keyRows = GetComponentsInChildren<KeyBindingRow>(true);
        }
    }

    private Button FindButton(string name)
    {
        foreach (Button b in GetComponentsInChildren<Button>(true))
        {
            if (b.gameObject.name == name) return b;
        }
        return null;
    }

    private Slider FindSlider(string name)
    {
        foreach (Slider s in GetComponentsInChildren<Slider>(true))
        {
            if (s.gameObject.name == name) return s;
        }
        return null;
    }

    private Text FindText(string name)
    {
        foreach (Text t in GetComponentsInChildren<Text>(true))
        {
            if (t.gameObject.name == name) return t;
        }
        return null;
    }
}
