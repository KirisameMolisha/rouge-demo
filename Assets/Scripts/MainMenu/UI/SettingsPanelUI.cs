using System.Collections;
using System.Collections.Generic;
using Rouge.Core.Data;
using Rouge.Save;
using Rouge.UI;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 设置面板逻辑（挂在 SettingsPanel 物体上）。
///
/// 面板分两页：
///   · 基础设置：音量（上）+ 分辨率下拉框（下）
///   · 键位设置：动作 / 按键两列表格，Demo 期固定键位、只读展示
/// 底部左右分别是「保存设置」「重置设置」，两页共用。
///
/// Phase 1.2 接入：
///   · 音量/分辨率修改即时预览，但只有点「保存设置」才会写入 settings.json；
///   · 关闭面板会丢弃未保存的预览并回滚到已持久化设置；
///   · 键位在 Demo 期固定只读，不做重绑/落盘。
/// </summary>
public class SettingsPanelUI : UIPanel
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

    [Header("互斥分组")]
    [Tooltip("覆盖面板默认分组；None = 使用默认（MainMenuModal）。\n" +
             "战斗内设置由 Phase24SceneBuilder 在运行时设为 BattleSystemModal，\n" +
             "与暂停菜单同组互斥，避免主菜单设置与战斗设置互相影响。")]
    [SerializeField] private UIPanelGroup panelGroupOverride = UIPanelGroup.None;

    /// <summary>草稿/持久化逻辑。</summary>
    private SettingsPresenter presenter;

    /// <summary>当前页下标。</summary>
    private int currentPage;

    /// <summary>提示文本的计时协程。</summary>
    private Coroutine toastRoutine;

    /// <summary>场景里的下拉框没有正确配置时，用这几档兜底。</summary>
    private static readonly Vector2Int[] FallbackResolutions =
    {
        new Vector2Int(1920, 1080),
        new Vector2Int(1600, 900),
        new Vector2Int(1280, 720),
    };

    /// <summary>一条固定键位：动作名 + 按键 + 按键文案（文案为空时按 Key 自动生成）。</summary>
    private sealed class FixedKeyBinding
    {
        public readonly string ActionName;
        public readonly KeyCode Key;
        public readonly string KeyText;

        public FixedKeyBinding(string actionName, KeyCode key, string keyText)
        {
            ActionName = actionName;
            Key = key;
            KeyText = keyText;
        }
    }

    /// <summary>
    /// Demo 期固定键位表，唯一真源：Assets/Input/RougeInput.inputactions（Player map）。
    /// 顺序按玩家查看习惯排列：移动/视角 → 战斗 → 通用。
    /// </summary>
    private static readonly FixedKeyBinding[] FixedKeyBindings =
    {
        new FixedKeyBinding("移动", KeyCode.W, "WASD"),
        new FixedKeyBinding("瞄准", KeyCode.None, "鼠标位置"),
        new FixedKeyBinding("普通攻击", KeyCode.Mouse0, null),
        new FixedKeyBinding("闪避", KeyCode.Space, "空格 / 右键"),
        new FixedKeyBinding("奔跑", KeyCode.LeftShift, null),
        new FixedKeyBinding("技能一", KeyCode.Q, null),
        new FixedKeyBinding("技能二", KeyCode.E, null),
        new FixedKeyBinding("交互", KeyCode.F, null),
        new FixedKeyBinding("快捷使用", KeyCode.R, null),
        new FixedKeyBinding("背包", KeyCode.B, null),
        new FixedKeyBinding("角色", KeyCode.C, null),
        new FixedKeyBinding("暂停", KeyCode.Escape, null),
    };

    protected override UIPanelId DefaultPanelId
    {
        get { return UIPanelId.Settings; }
    }

    /// <summary>
    /// 与存档槽面板同组互斥：打开设置会自动关掉存档槽，反之亦然。
    /// 战斗内由 <see cref="ConfigurePanelGroup"/> 覆盖为 BattleSystemModal。
    /// </summary>
    protected override UIPanelGroup DefaultPanelGroup
    {
        get
        {
            return panelGroupOverride != UIPanelGroup.None
                ? panelGroupOverride
                : UIPanelGroup.MainMenuModal;
        }
    }

    /// <summary>当前生效的互斥分组（供探针/调试断言）。</summary>
    public UIPanelGroup ActivePanelGroup
    {
        get { return PanelGroup; }
    }

    /// <summary>
    /// 运行时/构建器覆盖互斥分组。
    /// 战斗内设置面板由 Phase24SceneBuilder 在挂载后调用 <c>ConfigurePanelGroup(UIPanelGroup.BattleSystemModal)</c>，
    /// 与暂停菜单同组，从而在打开设置时先关闭暂停、关闭设置后再由暂停面板回退重开。
    /// </summary>
    public void ConfigurePanelGroup(UIPanelGroup group)
    {
        panelGroupOverride = group;
    }

    protected override void OnInitialize()
    {
        ResolveRefs();
        RebuildKeyRows();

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

        // 创建 Presenter 并回显“已持久化/默认”的设置（不读当前屏幕状态，避免显示未保存值）
        presenter = new SettingsPresenter(AppServices.Settings);
        presenter.Bind(this);

        ShowPage(defaultPage);

        if (toastText != null) toastText.gameObject.SetActive(false);
    }

    protected override void OnWillShow()
    {
        // 每次打开都回到已保存的设置，避免上次未保存的预览残留
        if (presenter != null) presenter.RefreshDraft();
    }

    protected override void OnDidShow()
    {
        // 面板激活后 PixelDropdown 的 Awake/Start 才跑，这里再同步一次下拉显示
        if (presenter != null) SyncFromSettings(presenter.Draft);
    }

    protected override void OnWillHide()
    {
        // 未点保存就关闭：回滚音量/分辨率，避免“看起来改了其实没存”
        if (presenter != null) presenter.Revert();

        if (toastRoutine != null)
        {
            StopCoroutine(toastRoutine);
            toastRoutine = null;
        }

        if (toastText != null) toastText.gameObject.SetActive(false);
    }

    protected override bool HandleBack()
    {
        if (resolutionDropdown != null)
        {
            // 下拉框展开时，第一次 Esc 只收起下拉框
            if (resolutionDropdown.IsOpen)
            {
                resolutionDropdown.SetOpen(false);
                return true;
            }

            // 下拉框自己的 Update 可能已经把 Esc 消费掉，避免同帧把面板也关掉
            if (resolutionDropdown.LastClosedFrame == Time.frameCount) return true;
        }

        return false;
    }

    /// <summary>用一份设置回显控件（不触发 onValueChanged）。</summary>
    public void SyncFromSettings(SettingsData data)
    {
        if (data == null) return;

        ApplyVolume(data.masterVolume, true);

        if (resolutionDropdown != null && resolutionDropdown.ItemCount > 0)
        {
            resolutionDropdown.SetValueWithoutNotify(FindResolutionIndex(data));
        }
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

    /// <summary>音量滑条回调：刷新数值文本，并把草稿音量即时应用到 AudioListener。</summary>
    private void OnVolumeChanged(float value)
    {
        int shown = Mathf.RoundToInt(value);

        if (volumeValueText != null) volumeValueText.text = shown.ToString();

        if (presenter != null) presenter.SetMasterVolume(shown);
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

    /// <summary>分辨率下拉框回调：解析选项文本并立即预览切换。</summary>
    private void OnResolutionChanged(int index)
    {
        if (resolutionDropdown == null || presenter == null) return;

        int width;
        int height;
        if (!TryParseResolution(resolutionDropdown.TextAt(index), index, out width, out height)) return;

        presenter.SetResolution(width, height);
    }

    private bool TryParseResolution(string text, int index, out int width, out int height)
    {
        width = 0;
        height = 0;

        if (!string.IsNullOrEmpty(text))
        {
            string[] parts = text.Split('×', 'x', 'X');
            if (parts.Length == 2
                && int.TryParse(parts[0].Trim(), out width)
                && int.TryParse(parts[1].Trim(), out height)
                && width > 0 && height > 0)
            {
                return true;
            }
        }

        if (index >= 0 && index < FallbackResolutions.Length)
        {
            width = FallbackResolutions[index].x;
            height = FallbackResolutions[index].y;
            return true;
        }

        return false;
    }

    /// <summary>找设置里的分辨率对应的下拉选项下标；对不上就用第一项。</summary>
    private int FindResolutionIndex(SettingsData data)
    {
        if (resolutionDropdown == null) return 0;

        for (int i = 0; i < resolutionDropdown.ItemCount; i++)
        {
            int width;
            int height;
            if (!TryParseResolution(resolutionDropdown.TextAt(i), i, out width, out height)) continue;
            if (width == data.resolutionWidth && height == data.resolutionHeight) return i;
        }

        return 0;
    }

    private void OnSaveClicked()
    {
        if (presenter == null) return;

        SaveOperationResult result = presenter.Save();
        ShowToast(result.Success ? ConfigUITexts.Mainmenu.SettingsSaved : UIText.Format(ConfigUITexts.Mainmenu.SettingsSaveFailed, result.Message));
    }

    private void OnResetClicked()
    {
        if (presenter != null)
        {
            presenter.ResetToDefaults();

            // defaultVolume 是场景里配置的“项目默认音量”（0 视为未配置，沿用 SettingsData 默认值）
            if (defaultVolume > 0) presenter.SetMasterVolume(defaultVolume);
        }

        if (keyRows != null)
        {
            for (int i = 0; i < keyRows.Length; i++)
            {
                if (keyRows[i] != null) keyRows[i].ResetToDefault();
            }
        }

        ShowToast(ConfigUITexts.Mainmenu.SettingsResetDone);
    }

    /// <summary>短暂显示一行提示文本。</summary>
    private void ShowToast(string message)
    {
        if (toastText == null)
        {
            Debug.Log("[SettingsPanel] " + message);
            return;
        }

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

    // ---------- 引用兜底 ----------

    /// <summary>
    /// Demo 期固定键位：按 <see cref="FixedKeyBindings"/> 重建键位页，覆盖场景里预摆的旧行。
    /// 以首行 KeyBindingRow 为模板复制，排成两列 × 6 行（12 条），全部只读。
    /// </summary>
    private void RebuildKeyRows()
    {
        if (keyRows == null || keyRows.Length == 0) return;

        KeyBindingRow template = keyRows[0];
        if (template == null) return;

        Transform listRoot = template.transform.parent;
        if (listRoot == null) return;

        // 原来的单列 VerticalLayoutGroup 放不下 12 行，改为手动两列排布
        VerticalLayoutGroup layout = listRoot.GetComponent<VerticalLayoutGroup>();
        if (layout != null) layout.enabled = false;

        ContentSizeFitter fitter = listRoot.GetComponent<ContentSizeFitter>();
        if (fitter != null) fitter.enabled = false;

        List<KeyBindingRow> rows = new List<KeyBindingRow>(FixedKeyBindings.Length);
        for (int i = 0; i < FixedKeyBindings.Length; i++)
        {
            KeyBindingRow row = i < keyRows.Length ? keyRows[i] : null;
            if (row == null) row = Instantiate(template, listRoot);
            if (row == null) continue;

            row.gameObject.SetActive(true);
            rows.Add(row);
        }

        // 表里没有的多余行隐藏掉（当前场景恰好 8 行，不需要）
        for (int i = 0; i < keyRows.Length; i++)
        {
            if (keyRows[i] != null && !rows.Contains(keyRows[i])) keyRows[i].gameObject.SetActive(false);
        }

        const int rowsPerColumn = 6;
        const float rowWidth = 380f;
        const float rowHeight = 36f;
        const float rowStep = 42f;
        const float columnStep = 392f;

        for (int i = 0; i < rows.Count; i++)
        {
            FixedKeyBinding definition = FixedKeyBindings[i];
            KeyBindingRow row = rows[i];

            row.Configure(definition.ActionName, definition.Key, null, null, definition.KeyText);

            RectTransform rowRect = row.transform as RectTransform;
            if (rowRect == null) continue;

            int column = i / rowsPerColumn;
            int line = i % rowsPerColumn;

            rowRect.anchorMin = new Vector2(0f, 1f);
            rowRect.anchorMax = new Vector2(0f, 1f);
            rowRect.pivot = new Vector2(0f, 1f);
            rowRect.sizeDelta = new Vector2(rowWidth, rowHeight);
            rowRect.anchoredPosition = new Vector2(column * columnStep, -line * rowStep);

            // 两列后每列变窄：动作名 240→180，按键按钮 180→170
            RectTransform actionRect = row.transform.Find("Text_Action") as RectTransform;
            if (actionRect != null) actionRect.sizeDelta = new Vector2(180f, actionRect.sizeDelta.y);

            RectTransform keyRect = row.transform.Find("Btn_Key") as RectTransform;
            if (keyRect != null) keyRect.sizeDelta = new Vector2(170f, keyRect.sizeDelta.y);
        }

        keyRows = rows.ToArray();
    }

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
