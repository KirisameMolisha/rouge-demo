using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEditor;

/// <summary>
/// 开始界面 UI 构建工具（编辑器专用）。
///
/// 用途：按需求表的尺寸规范重建 MenuPanel / SettingsPanel，
/// 并给两个弹出面板补上 CanvasGroup + UIPanelFade。
/// 菜单：Tools → 重建开始界面 UI
///
/// 所有尺寸都按 1920×1080 参考分辨率写死，CanvasScaler 已设为
/// ScaleWithScreenSize + match 0.5，其他分辨率下会等比缩放。
/// </summary>
public static class MainMenuSceneBuilder
{
    private const string SpriteDir = "Assets/DarkPixelRPGUI/Artwok/UI/";

    // ---------- 配色 ----------
    private static readonly Color ButtonTextLight = new Color(1.00f, 0.97f, 0.90f, 1f);
    private static readonly Color OptionTextDark = new Color(0.16f, 0.15f, 0.18f, 1f);
    private static readonly Color SectionLabel = new Color(0.20f, 0.17f, 0.14f, 1f);
    private static readonly Color ValueColor = new Color(0.62f, 0.30f, 0.10f, 1f);
    private static readonly Color TitleColor = new Color(1.00f, 0.94f, 0.82f, 1f);
    private static readonly Color CardTitleColor = new Color(0.18f, 0.15f, 0.13f, 1f);

    // 遮罩：原来 0.72 压得太死，背景几乎看不见，整体观感发闷；0.50 能透出背景又够聚焦
    private static readonly Color MaskColor = new Color(0f, 0f, 0f, 0.50f);

    // ---------- 面板底板配色：原贴图内容区是近黑 (12,11,12)，换成浅暖石色去掉压抑感 ----------
    private static readonly Color PanelPlateColor = new Color(0.62f, 0.57f, 0.50f, 1f);   // 浅暖石色
    private static readonly Color CardPlateColor = new Color(0.72f, 0.67f, 0.60f, 1f);    // 卡片再亮一档
    private static readonly Color RowStripeColor = new Color(0f, 0f, 0f, 0.04f);          // 表格隔行底纹（浅）
    private static readonly Color RowStripeAltColor = new Color(0f, 0f, 0f, 0.10f);       // 表格隔行底纹（深）

    // ---------- 尺寸规范（来自需求表） ----------
    private const float MenuButtonWidth = 320f;
    private const float MenuButtonHeight = 80f;
    private const float MenuButtonSpacing = 24f;

    [MenuItem("Tools/重建开始界面 UI")]
    public static void Build()
    {
        Transform canvas = GameObject.Find("Canvas") != null
            ? GameObject.Find("Canvas").transform
            : null;

        if (canvas == null)
        {
            Debug.LogError("[Builder] 找不到 Canvas，请先打开 MainMenu 场景");
            return;
        }

        BuildMenuPanel(canvas);
        SettingsPanelRefs settingsRefs = BuildSettingsPanel(canvas);
        BuildSaveSlotPanel(canvas);

        // 渲染顺序：背景 → 主菜单 → 存档槽 → 设置。
        // 之前 SaveSlotPanel 排在 MenuPanel 前面，主菜单按钮会压在存档面板之上。
        string[] order = { "Img_Background", "MenuPanel", "SaveSlotPanel", "SettingsPanel" };
        for (int i = 0; i < order.Length; i++)
        {
            Transform t = canvas.Find(order[i]);
            if (t != null) t.SetSiblingIndex(i);
        }

        // 把面板引用写回 MainMenuUI，避免依赖运行时按名字兜底
        MainMenuUI mainMenu = canvas.GetComponent<MainMenuUI>();
        if (mainMenu != null)
        {
            SerializedObject so = new SerializedObject(mainMenu);
            SerializedProperty p1 = so.FindProperty("saveSlotPanel");
            SerializedProperty p2 = so.FindProperty("settingsPanel");
            if (p1 != null) p1.objectReferenceValue = canvas.Find("SaveSlotPanel").gameObject;
            if (p2 != null) p2.objectReferenceValue = canvas.Find("SettingsPanel").gameObject;
            so.ApplyModifiedProperties();
        }

        EditorUtility.SetDirty(canvas.gameObject);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(
            UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene());

        Debug.Log("[Builder] 开始界面 UI 重建完成：MenuPanel / SettingsPanel / SaveSlotPanel");
    }

    // =====================================================================
    // 主菜单按钮组
    // =====================================================================

    private static void BuildMenuPanel(Transform canvas)
    {
        Transform old = canvas.Find("MenuPanel");
        if (old != null) Object.DestroyImmediate(old.gameObject);

        // 容器：贴右侧、靠下方。背景美术右侧是紫色漩涡（暗色），橙色按钮压上去对比度最好；
        // 垂直方向压在偏下的位置（右下角构图），不再正对中线，视觉重心更稳
        RectTransform panel = NewRect("MenuPanel", canvas);
        panel.anchorMin = new Vector2(1f, 0f);
        panel.anchorMax = new Vector2(1f, 0f);
        panel.pivot = new Vector2(1f, 0f);
        panel.sizeDelta = new Vector2(MenuButtonWidth, MenuButtonHeight * 3f + MenuButtonSpacing * 2f);
        panel.anchoredPosition = new Vector2(-300f, 175f);

        VerticalLayoutGroup vlg = panel.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(0, 0, 0, 0);
        vlg.spacing = MenuButtonSpacing;
        vlg.childAlignment = TextAnchor.MiddleCenter;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        Sprite normal = LoadSprite("1_orange_button");
        Sprite pressed = LoadSprite("1_orange_button_pick");

        string[] names = { "Btn_Start", "Btn_Settings", "Btn_Exit" };
        string[] labels = { "开始游戏", "游戏设置", "结束游戏" };

        for (int i = 0; i < names.Length; i++)
        {
            RectTransform rt = NewRect(names[i], panel);

            LayoutElement le = rt.gameObject.AddComponent<LayoutElement>();
            le.minHeight = MenuButtonHeight;
            le.preferredHeight = MenuButtonHeight;
            le.flexibleHeight = 0f;
            le.flexibleWidth = 1f;

            Image img = AddImage(rt, normal, Image.Type.Simple);
            img.color = Color.white;

            Button btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.None;   // 反馈交给 UIButtonFeedback

            UIButtonFeedback fb = rt.gameObject.AddComponent<UIButtonFeedback>();
            ConfigureFeedback(fb, 1.05f, 0.94f, 1.18f, 0.86f, pressed);

            RectTransform textRT = NewRect("Text", rt);
            Stretch(textRT);
            AddText(textRT, labels[i], 32, ButtonTextLight, TextAnchor.MiddleCenter);
        }
    }

    // =====================================================================
    // 设置面板
    // =====================================================================

    private struct SettingsPanelRefs
    {
        public Button close;
        public Button save;
        public Button reset;
        public Text toast;
        public SettingsTab[] tabs;
        public GameObject pageBasic;
        public GameObject pageKeys;
        public Slider slider;
        public Text valueText;
        public PixelDropdown dropdown;
        public KeyBindingRow[] keyRows;
    }

    // =====================================================================
    // 设置面板
    // =====================================================================

    private static SettingsPanelRefs BuildSettingsPanel(Transform canvas)
    {
        SettingsPanelRefs refs = new SettingsPanelRefs();

        Transform old = canvas.Find("SettingsPanel");
        if (old != null) Object.DestroyImmediate(old.gameObject);

        // 根：全屏半透明遮罩
        RectTransform root = NewRect("SettingsPanel", canvas);
        Stretch(root);
        Image mask = AddImage(root, null, Image.Type.Simple);
        mask.color = MaskColor;

        root.gameObject.AddComponent<CanvasGroup>();
        root.gameObject.AddComponent<UIPanelFade>();
        SettingsPanelUI logic = root.gameObject.AddComponent<SettingsPanelUI>();

        // 面板本体 900×620：
        //   标题带 63 + 页签条 54 + 内容区 338 + 页脚 70，上下留白接近。
        RectTransform window = NewRect("SettingWindow", root);
        Center(window, 900f, 620f, 0f, 0f);

        Image frame = AddImage(window, LoadSprite("Frame_bg_big_and_title"), Image.Type.Sliced);
        // 这张九宫格贴图的 PPU = 100，和 Canvas 参考 PPU 一致：
        // multiplier = 1 时边框刚好 1:1 落屏，像素点不会被缩放拉花（调大会缩小）。
        frame.pixelsPerUnitMultiplier = 1f;
        frame.raycastTarget = false;

        // 内底板：原贴图内容区是近黑色 (12,11,12)，压暗感很强；
        // 换成暖灰褐色底板来"提亮"，像素风外框保持不变。
        BuildPlate(window, new Vector4(39f, 41f, 39f, 63f), PanelPlateColor);

        // 标题文字：垂直居中压在棕色标题带上（带子中心在面板顶边下方 16.5px）
        RectTransform titleRT = NewRect("Text_Title", window);
        titleRT.anchorMin = new Vector2(0f, 1f);
        titleRT.anchorMax = new Vector2(1f, 1f);
        titleRT.pivot = new Vector2(0.5f, 1f);
        titleRT.sizeDelta = new Vector2(-240f, 26f);
        titleRT.anchoredPosition = new Vector2(0f, -3.5f);
        AddText(titleRT, "游戏设置", 20, TitleColor, TextAnchor.MiddleCenter);

        // 关闭按钮：右上角，压在标题带右端（整颗按钮都在面板内，不外溢）
        RectTransform closeRT = NewRect("Btn_Close", window);
        closeRT.anchorMin = new Vector2(1f, 1f);
        closeRT.anchorMax = new Vector2(1f, 1f);
        closeRT.pivot = new Vector2(1f, 1f);
        closeRT.sizeDelta = new Vector2(34f, 34f);
        closeRT.anchoredPosition = new Vector2(-40f, -3f);

        Image closeImg = AddImage(closeRT, LoadSprite("1_exit"), Image.Type.Simple);
        Button closeBtn = closeRT.gameObject.AddComponent<Button>();
        closeBtn.targetGraphic = closeImg;
        closeBtn.transition = Selectable.Transition.SpriteSwap;
        SpriteState ss = closeBtn.spriteState;
        ss.pressedSprite = LoadSprite("1_exit_pick");
        closeBtn.spriteState = ss;
        refs.close = closeBtn;

        // 页签条
        refs.tabs = BuildTabBar(window);

        // 内容区（两页共用的区域，页面自己负责内部排版）
        RectTransform pageArea = NewRect("PageArea", window);
        pageArea.anchorMin = Vector2.zero;
        pageArea.anchorMax = Vector2.one;
        pageArea.offsetMin = new Vector2(64f, 140f);
        pageArea.offsetMax = new Vector2(-64f, -142f);

        refs.pageBasic = BuildBasicPage(pageArea, out refs.slider, out refs.valueText, out refs.dropdown);
        refs.pageKeys = BuildKeysPage(pageArea, out refs.keyRows);

        // 页脚：左下保存、右下重置
        BuildFooter(window, out refs.save, out refs.reset, out refs.toast);

        // 把控件引用写回脚本（省得手工在检视面板拖）
        SerializedObject so = new SerializedObject(logic);
        SetRef(so, "closeButton", refs.close);
        SetRef(so, "saveButton", refs.save);
        SetRef(so, "resetButton", refs.reset);
        SetRef(so, "toastText", refs.toast);
        SetRef(so, "pageBasic", refs.pageBasic);
        SetRef(so, "pageKeys", refs.pageKeys);
        SetRef(so, "volumeSlider", refs.slider);
        SetRef(so, "volumeValueText", refs.valueText);
        SetRef(so, "resolutionDropdown", refs.dropdown);

        SerializedProperty ptabs = so.FindProperty("tabs");
        if (ptabs != null && refs.tabs != null)
        {
            ptabs.arraySize = refs.tabs.Length;
            for (int i = 0; i < refs.tabs.Length; i++)
                ptabs.GetArrayElementAtIndex(i).objectReferenceValue = refs.tabs[i];
        }

        SerializedProperty pkeys = so.FindProperty("keyRows");
        if (pkeys != null && refs.keyRows != null)
        {
            pkeys.arraySize = refs.keyRows.Length;
            for (int i = 0; i < refs.keyRows.Length; i++)
                pkeys.GetArrayElementAtIndex(i).objectReferenceValue = refs.keyRows[i];
        }

        so.ApplyModifiedPropertiesWithoutUndo();

        // 面板默认隐藏（UIPanelFade 靠 SetActive 控制显隐）
        root.gameObject.SetActive(false);
        return refs;
    }

    /// <summary>顶部页签条：基础设置 / 键位设置。</summary>
    private static SettingsTab[] BuildTabBar(RectTransform window)
    {
        RectTransform bar = NewRect("TabBar", window);
        bar.anchorMin = new Vector2(0.5f, 1f);
        bar.anchorMax = new Vector2(0.5f, 1f);
        bar.pivot = new Vector2(0.5f, 1f);
        bar.sizeDelta = new Vector2(772f, 54f);
        bar.anchoredPosition = new Vector2(0f, -74f);

        HorizontalLayoutGroup hlg = bar.gameObject.AddComponent<HorizontalLayoutGroup>();
        hlg.padding = new RectOffset(0, 0, 0, 0);
        hlg.spacing = 12f;
        hlg.childAlignment = TextAnchor.MiddleLeft;
        hlg.childControlWidth = false;
        hlg.childControlHeight = false;
        hlg.childForceExpandWidth = false;
        hlg.childForceExpandHeight = false;

        Sprite normal = LoadSprite("1_gray_button");
        Sprite selected = LoadSprite("1_orange_button");

        string[] labels = { "基础设置", "键位设置" };
        SettingsTab[] tabs = new SettingsTab[labels.Length];

        for (int i = 0; i < labels.Length; i++)
        {
            RectTransform rt = NewRect(i == 0 ? "Tab_Basic" : "Tab_Keys", bar);
            rt.sizeDelta = new Vector2(190f, 54f);

            LayoutElement le = rt.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = 190f;
            le.preferredHeight = 54f;
            le.minWidth = 190f;
            le.minHeight = 54f;
            le.flexibleWidth = 0f;
            le.flexibleHeight = 0f;

            Image img = AddImage(rt, normal, Image.Type.Simple);
            Button btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.None;

            UIButtonFeedback fb = rt.gameObject.AddComponent<UIButtonFeedback>();
            ConfigureFeedback(fb, 1.04f, 0.96f, 1.12f, 0.90f, null);

            RectTransform textRT = NewRect("Text", rt);
            Stretch(textRT);
            Text label = AddText(textRT, labels[i], 24, OptionTextDark, TextAnchor.MiddleCenter);

            SettingsTab tab = rt.gameObject.AddComponent<SettingsTab>();
            tab.Configure(i, normal, selected, OptionTextDark, ButtonTextLight);
            tabs[i] = tab;
        }

        return tabs;
    }

    /// <summary>第 0 页：基础设置（上=音量，下=分辨率下拉框）。</summary>
    private static GameObject BuildBasicPage(RectTransform pageArea, out Slider slider,
        out Text valueText, out PixelDropdown dropdown)
    {
        RectTransform page = NewRect("Page_Basic", pageArea);
        Stretch(page);

        VerticalLayoutGroup vlg = page.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(0, 0, 0, 0);
        vlg.spacing = 20f;
        vlg.childAlignment = TextAnchor.MiddleCenter;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        slider = BuildVolumeSection(page, out valueText);
        dropdown = BuildResolutionSection(page);

        return page.gameObject;
    }

    /// <summary>音量：标题 + 滑条 + 右侧数值。</summary>
    private static Slider BuildVolumeSection(RectTransform parent, out Text valueText)
    {
        RectTransform section = NewRect("Section_Volume", parent);
        LayoutElement sle = section.gameObject.AddComponent<LayoutElement>();
        sle.preferredHeight = 92f;
        sle.minHeight = 92f;
        sle.flexibleHeight = 0f;

        VerticalLayoutGroup sv = section.gameObject.AddComponent<VerticalLayoutGroup>();
        sv.padding = new RectOffset(0, 0, 0, 0);
        sv.spacing = 12f;
        sv.childAlignment = TextAnchor.UpperLeft;
        sv.childControlWidth = true;
        sv.childControlHeight = true;
        sv.childForceExpandWidth = true;
        sv.childForceExpandHeight = false;

        RectTransform labelRT = NewRect("Text_VolumeLabel", section);
        LayoutElement lle = labelRT.gameObject.AddComponent<LayoutElement>();
        lle.preferredHeight = 30f;
        lle.minHeight = 30f;
        lle.flexibleHeight = 0f;
        AddText(labelRT, "音量", 24, SectionLabel, TextAnchor.MiddleLeft);

        // 滑轨行
        RectTransform row = NewRect("VolumeRow", section);
        LayoutElement rle = row.gameObject.AddComponent<LayoutElement>();
        rle.preferredHeight = 40f;
        rle.minHeight = 40f;
        rle.flexibleHeight = 0f;

        HorizontalLayoutGroup hlg = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        hlg.padding = new RectOffset(0, 0, 0, 0);
        hlg.spacing = 16f;
        hlg.childAlignment = TextAnchor.MiddleLeft;
        hlg.childControlWidth = true;
        hlg.childControlHeight = true;
        hlg.childForceExpandWidth = false;
        hlg.childForceExpandHeight = false;

        // --- 滑条本体 ---
        RectTransform sliderRT = NewRect("Slider_Volume", row);
        LayoutElement slle = sliderRT.gameObject.AddComponent<LayoutElement>();
        slle.flexibleWidth = 1f;
        slle.preferredHeight = 40f;
        slle.minHeight = 40f;
        slle.flexibleHeight = 0f;

        // 透明的整行点击区域，让"点击滑轨任意位置跳转"更容易命中
        Image hit = AddImage(sliderRT, null, Image.Type.Simple);
        hit.color = new Color(0f, 0f, 0f, 0f);
        hit.raycastTarget = true;

        Slider slider = sliderRT.gameObject.AddComponent<Slider>();
        slider.transition = Selectable.Transition.None;
        slider.targetGraphic = null;
        slider.direction = Slider.Direction.LeftToRight;

        // 背景轨道（Tiled：分段小格横向重复，拉长也不糊）
        RectTransform bgRT = NewRect("Background", sliderRT);
        bgRT.anchorMin = new Vector2(0f, 0.5f);
        bgRT.anchorMax = new Vector2(1f, 0.5f);
        bgRT.pivot = new Vector2(0.5f, 0.5f);
        bgRT.sizeDelta = new Vector2(0f, 18f);
        bgRT.anchoredPosition = Vector2.zero;
        Image bgImg = AddImage(bgRT, LoadSprite("Options_lattice_5"), Image.Type.Tiled);
        bgImg.color = new Color(0.35f, 0.30f, 0.26f, 1f);   // 浅底板上压深轨道，未填充段才看得出来
        bgImg.raycastTarget = false;

        // 填充层
        RectTransform fillArea = NewRect("Fill Area", sliderRT);
        fillArea.anchorMin = new Vector2(0f, 0.5f);
        fillArea.anchorMax = new Vector2(1f, 0.5f);
        fillArea.pivot = new Vector2(0.5f, 0.5f);
        fillArea.sizeDelta = new Vector2(0f, 18f);
        fillArea.anchoredPosition = Vector2.zero;

        RectTransform fillRT = NewRect("Fill", fillArea);
        Stretch(fillRT);
        Image fillImg = AddImage(fillRT, LoadSprite("Options_lattice__fill"), Image.Type.Filled);
        fillImg.color = Color.white;
        fillImg.fillMethod = Image.FillMethod.Horizontal;
        fillImg.fillOrigin = (int)Image.OriginHorizontal.Left;
        fillImg.fillAmount = 1f;
        fillImg.raycastTarget = false;

        slider.fillRect = fillRT;

        // 把手：一根竖直小方块，压在填充末端，让"当前音量在哪"一眼可见
        RectTransform handleArea = NewRect("Handle Slide Area", sliderRT);
        handleArea.anchorMin = new Vector2(0f, 0.5f);
        handleArea.anchorMax = new Vector2(1f, 0.5f);
        handleArea.pivot = new Vector2(0.5f, 0.5f);
        handleArea.sizeDelta = new Vector2(0f, 18f);
        handleArea.anchoredPosition = Vector2.zero;

        RectTransform handleRT = NewRect("Handle", handleArea);
        handleRT.anchorMin = new Vector2(0f, 0.5f);
        handleRT.anchorMax = new Vector2(0f, 0.5f);
        handleRT.pivot = new Vector2(0.5f, 0.5f);
        handleRT.sizeDelta = new Vector2(12f, 26f);
        handleRT.anchoredPosition = Vector2.zero;
        Image handleImg = AddImage(handleRT, null, Image.Type.Simple);
        handleImg.color = new Color(0.98f, 0.92f, 0.78f, 1f);
        handleImg.raycastTarget = false;
        slider.handleRect = handleRT;

        // 右侧数值
        RectTransform valueRT = NewRect("Text_VolumeValue", row);
        LayoutElement vle = valueRT.gameObject.AddComponent<LayoutElement>();
        vle.preferredWidth = 80f;
        vle.minWidth = 80f;
        vle.preferredHeight = 40f;
        vle.minHeight = 40f;
        vle.flexibleWidth = 0f;
        valueText = AddText(valueRT, "100", 28, ValueColor, TextAnchor.MiddleRight);

        return slider;
    }

    /// <summary>分辨率：标题 + 下拉框（点开才展开选项面板）。</summary>
    private static PixelDropdown BuildResolutionSection(RectTransform parent)
    {
        RectTransform section = NewRect("Section_Resolution", parent);
        LayoutElement sle = section.gameObject.AddComponent<LayoutElement>();
        sle.preferredHeight = 208f;
        sle.minHeight = 208f;
        sle.flexibleHeight = 0f;

        RectTransform labelRT = NewRect("Text_ResLabel", section);
        labelRT.anchorMin = new Vector2(0f, 1f);
        labelRT.anchorMax = new Vector2(1f, 1f);
        labelRT.pivot = new Vector2(0.5f, 1f);
        labelRT.sizeDelta = new Vector2(0f, 30f);
        labelRT.anchoredPosition = Vector2.zero;
        AddText(labelRT, "分辨率", 24, SectionLabel, TextAnchor.MiddleLeft);

        return BuildDropdown(section, "Dropdown_Resolution",
            new string[] { "1920×1080", "1600×900", "1280×720" },
            new Vector2(0f, -42f), 400f, 46f);
    }

    /// <summary>像素风下拉框：头部按钮 + 展开的选项列表（默认收起）。</summary>
    private static PixelDropdown BuildDropdown(RectTransform parent, string name, string[] options,
        Vector2 position, float width, float headerHeight)
    {
        Sprite normal = LoadSprite("1_gray_button");
        Sprite selected = LoadSprite("1_orange_button");

        RectTransform root = NewRect(name, parent);
        root.anchorMin = new Vector2(0f, 1f);
        root.anchorMax = new Vector2(0f, 1f);
        root.pivot = new Vector2(0f, 1f);
        root.sizeDelta = new Vector2(width, headerHeight);
        root.anchoredPosition = position;

        // --- 头部 ---
        RectTransform header = NewRect("Header", root);
        header.anchorMin = new Vector2(0f, 1f);
        header.anchorMax = new Vector2(1f, 1f);
        header.pivot = new Vector2(0.5f, 1f);
        header.sizeDelta = new Vector2(0f, headerHeight);
        header.anchoredPosition = Vector2.zero;

        Image headerImg = AddImage(header, normal, Image.Type.Simple);
        Button headerBtn = header.gameObject.AddComponent<Button>();
        headerBtn.targetGraphic = headerImg;
        headerBtn.transition = Selectable.Transition.None;

        UIButtonFeedback hfb = header.gameObject.AddComponent<UIButtonFeedback>();
        ConfigureFeedback(hfb, 1.02f, 0.98f, 1.12f, 0.92f, null);

        RectTransform headerTextRT = NewRect("Text_Header", header);
        headerTextRT.anchorMin = Vector2.zero;
        headerTextRT.anchorMax = Vector2.one;
        headerTextRT.pivot = new Vector2(0.5f, 0.5f);
        headerTextRT.offsetMin = new Vector2(16f, 0f);
        headerTextRT.offsetMax = new Vector2(-44f, 0f);
        Text headerLabel = AddText(headerTextRT, options.Length > 0 ? options[0] : "",
            24, OptionTextDark, TextAnchor.MiddleLeft);

        // 右侧箭头（Options_mini_arrow 是 7×4 的单色小三角，放大 3 倍保持像素锐利）
        RectTransform arrowRT = NewRect("Arrow", header);
        arrowRT.anchorMin = new Vector2(1f, 0.5f);
        arrowRT.anchorMax = new Vector2(1f, 0.5f);
        arrowRT.pivot = new Vector2(1f, 0.5f);
        arrowRT.sizeDelta = new Vector2(21f, 12f);
        arrowRT.anchoredPosition = new Vector2(-16f, 0f);
        Image arrowImg = AddImage(arrowRT, LoadSprite("Options_mini_arrow"), Image.Type.Simple);
        arrowImg.color = Color.white;
        arrowImg.raycastTarget = false;

        // --- 展开的选项列表 ---
        RectTransform listRoot = NewRect("List", root);
        listRoot.anchorMin = new Vector2(0f, 1f);
        listRoot.anchorMax = new Vector2(1f, 1f);
        listRoot.pivot = new Vector2(0.5f, 1f);
        listRoot.sizeDelta = new Vector2(0f, 0f);
        listRoot.anchoredPosition = new Vector2(0f, -headerHeight - 6f);

        // 列表往下弹会盖住页脚按钮，套一个 overrideSorting 的子 Canvas 强制置顶
        Canvas listCanvas = listRoot.gameObject.AddComponent<Canvas>();
        listCanvas.overrideSorting = true;
        listCanvas.sortingOrder = 50;
        listRoot.gameObject.AddComponent<GraphicRaycaster>();

        VerticalLayoutGroup lv = listRoot.gameObject.AddComponent<VerticalLayoutGroup>();
        lv.padding = new RectOffset(0, 0, 0, 0);
        lv.spacing = 4f;
        lv.childAlignment = TextAnchor.UpperCenter;
        lv.childControlWidth = true;
        lv.childControlHeight = false;
        lv.childForceExpandWidth = true;
        lv.childForceExpandHeight = false;

        ContentSizeFitter lcsf = listRoot.gameObject.AddComponent<ContentSizeFitter>();
        lcsf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        List<Button> itemButtons = new List<Button>();
        List<Image> itemImages = new List<Image>();
        List<Text> itemLabels = new List<Text>();
        List<string> itemTexts = new List<string>();

        for (int i = 0; i < options.Length; i++)
        {
            RectTransform itemRT = NewRect("Item_" + i, listRoot);
            itemRT.sizeDelta = new Vector2(width, 36f);

            LayoutElement ile = itemRT.gameObject.AddComponent<LayoutElement>();
            ile.preferredHeight = 36f;
            ile.minHeight = 36f;
            ile.flexibleHeight = 0f;

            Image img = AddImage(itemRT, normal, Image.Type.Simple);
            Button btn = itemRT.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.None;

            UIButtonFeedback fb = itemRT.gameObject.AddComponent<UIButtonFeedback>();
            ConfigureFeedback(fb, 1.02f, 0.98f, 1.14f, 0.90f, null);

            RectTransform textRT = NewRect("Text", itemRT);
            Stretch(textRT);
            Text label = AddText(textRT, options[i], 24, OptionTextDark, TextAnchor.MiddleCenter);

            itemButtons.Add(btn);
            itemImages.Add(img);
            itemLabels.Add(label);
            itemTexts.Add(options[i]);
        }

        PixelDropdown dropdown = root.gameObject.AddComponent<PixelDropdown>();
        dropdown.Setup(headerBtn, headerImg, headerLabel, listRoot.gameObject, arrowImg,
            itemButtons, itemImages, itemLabels, itemTexts, normal, selected,
            OptionTextDark, ButtonTextLight, 0);

        return dropdown;
    }

    /// <summary>第 1 页：键位设置（动作 / 按键 两列表格）。</summary>
    private static GameObject BuildKeysPage(RectTransform pageArea, out KeyBindingRow[] rows)
    {
        RectTransform page = NewRect("Page_Keys", pageArea);
        Stretch(page);

        RectTransform list = NewRect("KeyList", page);
        list.anchorMin = new Vector2(0f, 1f);
        list.anchorMax = new Vector2(1f, 1f);
        list.pivot = new Vector2(0.5f, 1f);
        list.sizeDelta = new Vector2(0f, 0f);
        list.anchoredPosition = Vector2.zero;

        VerticalLayoutGroup vlg = list.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(0, 0, 0, 0);
        vlg.spacing = 6f;
        vlg.childAlignment = TextAnchor.UpperCenter;
        vlg.childControlWidth = true;
        vlg.childControlHeight = false;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        ContentSizeFitter csf = list.gameObject.AddComponent<ContentSizeFitter>();
        csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        Sprite normal = LoadSprite("1_gray_button");
        Sprite listening = LoadSprite("1_orange_button");

        string[] actions = { "移动向上", "移动向下", "移动向左", "移动向右", "普通攻击", "交互拾取", "打开背包", "打开菜单" };
        KeyCode[] keys = { KeyCode.W, KeyCode.S, KeyCode.A, KeyCode.D, KeyCode.J, KeyCode.E, KeyCode.B, KeyCode.Escape };

        rows = new KeyBindingRow[actions.Length];

        for (int i = 0; i < actions.Length; i++)
        {
            RectTransform rowRT = NewRect("Row_" + i, list);
            rowRT.sizeDelta = new Vector2(0f, 36f);

            LayoutElement rle = rowRT.gameObject.AddComponent<LayoutElement>();
            rle.preferredHeight = 36f;
            rle.minHeight = 36f;
            rle.flexibleHeight = 0f;

            // 隔行淡色底纹，让长表格更容易横向对齐
            RectTransform bgRT = NewRect("RowBg", rowRT);
            Stretch(bgRT);
            Image bg = AddImage(bgRT, null, Image.Type.Simple);
            bg.color = i % 2 == 0 ? RowStripeColor : RowStripeAltColor;
            bg.raycastTarget = false;

            RectTransform nameRT = NewRect("Text_Action", rowRT);
            nameRT.anchorMin = new Vector2(0f, 0f);
            nameRT.anchorMax = new Vector2(0f, 1f);
            nameRT.pivot = new Vector2(0f, 0.5f);
            nameRT.sizeDelta = new Vector2(240f, 0f);
            nameRT.anchoredPosition = new Vector2(14f, 0f);
            Text actionLabel = AddText(nameRT, actions[i], 22, SectionLabel, TextAnchor.MiddleLeft);

            RectTransform keyRT = NewRect("Btn_Key", rowRT);
            keyRT.anchorMin = new Vector2(1f, 0.5f);
            keyRT.anchorMax = new Vector2(1f, 0.5f);
            keyRT.pivot = new Vector2(1f, 0.5f);
            keyRT.sizeDelta = new Vector2(180f, 34f);
            keyRT.anchoredPosition = new Vector2(-8f, 0f);

            Image keyImg = AddImage(keyRT, normal, Image.Type.Simple);
            Button keyBtn = keyRT.gameObject.AddComponent<Button>();
            keyBtn.targetGraphic = keyImg;
            keyBtn.transition = Selectable.Transition.None;

            UIButtonFeedback kfb = keyRT.gameObject.AddComponent<UIButtonFeedback>();
            ConfigureFeedback(kfb, 1.03f, 0.97f, 1.12f, 0.90f, null);

            RectTransform keyTextRT = NewRect("Text_Key", keyRT);
            Stretch(keyTextRT);
            Text keyLabel = AddText(keyTextRT, KeyBindingRow.KeyName(keys[i]), 22,
                OptionTextDark, TextAnchor.MiddleCenter);

            KeyBindingRow row = rowRT.gameObject.AddComponent<KeyBindingRow>();
            row.Configure(actions[i], keys[i], normal, listening);

            SerializedObject rso = new SerializedObject(row);
            SetRef(rso, "actionLabel", actionLabel);
            SetRef(rso, "keyLabel", keyLabel);
            SetRef(rso, "keyButton", keyBtn);
            SetRef(rso, "keyImage", keyImg);
            rso.ApplyModifiedPropertiesWithoutUndo();

            rows[i] = row;
        }

        page.gameObject.SetActive(false);
        return page.gameObject;
    }

    /// <summary>页脚：左下「保存设置」、右下「重置设置」，中间上方是操作提示。</summary>
    private static void BuildFooter(RectTransform window, out Button save, out Button reset, out Text toast)
    {
        RectTransform footer = NewRect("Footer", window);
        footer.anchorMin = new Vector2(0.5f, 0f);
        footer.anchorMax = new Vector2(0.5f, 0f);
        footer.pivot = new Vector2(0.5f, 0f);
        footer.sizeDelta = new Vector2(772f, 70f);
        footer.anchoredPosition = new Vector2(0f, 56f);

        save = BuildFooterButton(footer, "Btn_Save", "保存设置", 0f, 0f);
        reset = BuildFooterButton(footer, "Btn_Reset", "重置设置", 1f, 0f);

        // 提示文本：浮在页脚上方、水平居中
        RectTransform toastRT = NewRect("Text_Toast", window);
        toastRT.anchorMin = new Vector2(0.5f, 0f);
        toastRT.anchorMax = new Vector2(0.5f, 0f);
        toastRT.pivot = new Vector2(0.5f, 0f);
        toastRT.sizeDelta = new Vector2(600f, 34f);
        toastRT.anchoredPosition = new Vector2(0f, 132f);
        toast = AddText(toastRT, "设置已保存", 24, ValueColor, TextAnchor.MiddleCenter);
        toast.gameObject.SetActive(false);
    }

    /// <summary>页脚按钮：anchorX = 0 贴左、1 贴右。</summary>
    private static Button BuildFooterButton(RectTransform footer, string name, string label,
        float anchorX, float y)
    {
        RectTransform rt = NewRect(name, footer);
        rt.anchorMin = new Vector2(anchorX, 0.5f);
        rt.anchorMax = new Vector2(anchorX, 0.5f);
        rt.pivot = new Vector2(anchorX, 0.5f);
        rt.sizeDelta = new Vector2(240f, 62f);
        rt.anchoredPosition = new Vector2(0f, y);

        Image img = AddImage(rt, LoadSprite("1_orange_button"), Image.Type.Simple);
        Button btn = rt.gameObject.AddComponent<Button>();
        btn.targetGraphic = img;
        btn.transition = Selectable.Transition.None;

        UIButtonFeedback fb = rt.gameObject.AddComponent<UIButtonFeedback>();
        ConfigureFeedback(fb, 1.05f, 0.95f, 1.16f, 0.88f, LoadSprite("1_orange_button_pick"));

        RectTransform textRT = NewRect("Text", rt);
        Stretch(textRT);
        AddText(textRT, label, 26, ButtonTextLight, TextAnchor.MiddleCenter);

        return btn;
    }

    /// <summary>在面板内画一块底板，用来替换贴图自带的深色内容区。</summary>
    private static void BuildPlate(RectTransform parent, Vector4 border, Color color)
    {
        RectTransform rt = NewRect("Plate", parent);
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        // border = (左, 下, 右, 上)，避开外框像素
        rt.offsetMin = new Vector2(border.x, border.y);
        rt.offsetMax = new Vector2(-border.z, -border.w);

        Image img = AddImage(rt, null, Image.Type.Simple);
        img.color = color;
        img.raycastTarget = false;
    }

    /// <summary>写引用到 SerializedObject 的私有字段。</summary>
    private static void SetRef(SerializedObject so, string propertyName, Object value)
    {
        SerializedProperty p = so.FindProperty(propertyName);
        if (p != null) p.objectReferenceValue = value;
    }


    // =====================================================================

    private static void BuildSaveSlotPanel(Transform canvas)
    {
        Transform old = canvas.Find("SaveSlotPanel");
        if (old != null) Object.DestroyImmediate(old.gameObject);

        // 卡片外框也用九宫格：源图自带 8px 边框 + 11px 转角花纹，
        // 给它补一个 12px 的九宫格边框，拉伸时边框和花纹才不会跟着变形。
        EnsureSpriteBorder("Frame_square_512", new Vector4(12f, 12f, 12f, 12f));

        RectTransform root = NewRect("SaveSlotPanel", canvas);
        Stretch(root);
        Image mask = AddImage(root, null, Image.Type.Simple);
        mask.color = MaskColor;

        root.gameObject.AddComponent<CanvasGroup>();
        root.gameObject.AddComponent<UIPanelFade>();
        root.gameObject.AddComponent<SaveSlotPanelUI>();

        // 面板本体：1180×640
        RectTransform window = NewRect("SaveSlotPanelWindow", root);
        Center(window, 1180f, 640f, 0f, 0f);
        Image frame = AddImage(window, LoadSprite("Frame_bg_big_and_title"), Image.Type.Sliced);
        frame.pixelsPerUnitMultiplier = 1f;
        frame.raycastTarget = false;

        // 内底板：把贴图自带的近黑内容区换成暖灰褐，和设置面板保持同一套配色
        BuildPlate(window, new Vector4(39f, 41f, 39f, 63f), PanelPlateColor);

        RectTransform titleRT = NewRect("Text_Title", window);
        titleRT.anchorMin = new Vector2(0f, 1f);
        titleRT.anchorMax = new Vector2(1f, 1f);
        titleRT.pivot = new Vector2(0.5f, 1f);
        titleRT.sizeDelta = new Vector2(-240f, 26f);
        titleRT.anchoredPosition = new Vector2(0f, -3.5f);
        AddText(titleRT, "选择存档", 20, TitleColor, TextAnchor.MiddleCenter);

        // 名字保持 CloseButton：SaveSlotPanelUI 会按名字兜底找关闭按钮
        RectTransform closeRT = NewRect("CloseButton", window);
        closeRT.anchorMin = new Vector2(1f, 1f);
        closeRT.anchorMax = new Vector2(1f, 1f);
        closeRT.pivot = new Vector2(1f, 1f);
        closeRT.sizeDelta = new Vector2(34f, 34f);
        closeRT.anchoredPosition = new Vector2(-40f, -3f);
        Image closeImg = AddImage(closeRT, LoadSprite("1_exit"), Image.Type.Simple);
        Button closeBtn = closeRT.gameObject.AddComponent<Button>();
        closeBtn.targetGraphic = closeImg;
        closeBtn.transition = Selectable.Transition.SpriteSwap;
        SpriteState ss = closeBtn.spriteState;
        ss.pressedSprite = LoadSprite("1_exit_pick");
        closeBtn.spriteState = ss;

        // 三个槽位横向等分
        RectTransform list = NewRect("SlotList", window);
        list.anchorMin = Vector2.zero;
        list.anchorMax = Vector2.one;
        list.offsetMin = new Vector2(64f, 56f);
        list.offsetMax = new Vector2(-64f, -100f);

        HorizontalLayoutGroup hl = list.gameObject.AddComponent<HorizontalLayoutGroup>();
        hl.padding = new RectOffset(0, 0, 0, 0);
        hl.spacing = 30f;
        hl.childAlignment = TextAnchor.MiddleCenter;
        hl.childControlWidth = true;
        hl.childControlHeight = true;
        hl.childForceExpandWidth = true;
        hl.childForceExpandHeight = true;

        for (int i = 0; i < 3; i++) BuildSlotCard(list, i);

        BuildConfirmPopup(window);

        root.gameObject.SetActive(false);
    }

    /// <summary>单个存档槽卡片：标题 + 分隔线 + 空态（＋）/ 有档态（两组互斥）。</summary>
    private static void BuildSlotCard(RectTransform list, int index)
    {
        RectTransform card = NewRect("SlotRow-" + (index + 1), list);

        LayoutElement le = card.gameObject.AddComponent<LayoutElement>();
        le.preferredWidth = 330f;
        le.minWidth = 280f;
        le.flexibleWidth = 1f;
        le.preferredHeight = 484f;
        le.minHeight = 400f;
        le.flexibleHeight = 1f;

        Image bg = AddImage(card, LoadSprite("Frame_square_512"), Image.Type.Sliced);
        bg.pixelsPerUnitMultiplier = 1f;
        bg.raycastTarget = false;

        // 卡片内底板：比面板亮一档，让三个槽位从面板里"浮"出来
        BuildPlate(card, new Vector4(12f, 12f, 12f, 12f), CardPlateColor);

        RectTransform headRT = NewRect("Text_SlotTitle", card);
        headRT.anchorMin = new Vector2(0f, 1f);
        headRT.anchorMax = new Vector2(1f, 1f);
        headRT.pivot = new Vector2(0.5f, 1f);
        headRT.sizeDelta = new Vector2(-48f, 32f);
        headRT.anchoredPosition = new Vector2(0f, -26f);
        AddText(headRT, "存档位 " + (index + 1), 22, CardTitleColor, TextAnchor.MiddleCenter);

        RectTransform lineRT = NewRect("Line", card);
        lineRT.anchorMin = new Vector2(0f, 1f);
        lineRT.anchorMax = new Vector2(1f, 1f);
        lineRT.pivot = new Vector2(0.5f, 1f);
        lineRT.sizeDelta = new Vector2(-64f, 2f);
        lineRT.anchoredPosition = new Vector2(0f, -68f);
        Image lineImg = AddImage(lineRT, null, Image.Type.Simple);
        lineImg.color = new Color(0.45f, 0.40f, 0.35f, 1f);
        lineImg.raycastTarget = false;

        // ---- 空态：一个 ＋ 按钮 ----
        RectTransform plusRT = NewRect("PlusButton", card);
        Center(plusRT, 72f, 72f, 0f, -10f);
        Image plusImg = AddImage(plusRT, LoadSprite("1_plus"), Image.Type.Simple);
        Button plusBtn = plusRT.gameObject.AddComponent<Button>();
        plusBtn.targetGraphic = plusImg;
        plusBtn.transition = Selectable.Transition.None;
        UIButtonFeedback plusFb = plusRT.gameObject.AddComponent<UIButtonFeedback>();
        ConfigureFeedback(plusFb, 1.08f, 0.94f, 1.20f, 0.86f, LoadSprite("1_plus_d"));

        AddCardText(card, "Text_Empty", "空存档位", 20, SectionLabel, -96f);
        AddCardText(card, "Text_EmptyHint", "点击 ＋ 新建存档", 16,
            new Color(0.45f, 0.41f, 0.37f, 1f), -138f);

        // ---- 有档态（默认隐藏，等存档数据接入后切换）----
        RectTransform occ = NewRect("StateOccupied", card);
        Stretch(occ);
        occ.gameObject.SetActive(false);

        AddCardText(occ, "Text_Name", "无名冒险者", 22, CardTitleColor, 110f);
        AddCardText(occ, "Text_Time", "游戏时长 00:00:00", 17,
            new Color(0.38f, 0.34f, 0.30f, 1f), 58f);
        AddCardText(occ, "Text_Progress", "存档进度 0%", 17,
            new Color(0.38f, 0.34f, 0.30f, 1f), 24f);

        BuildCardButton(occ, "Btn_Continue", "继续游戏", 220f, 58f, 0f, -60f,
            LoadSprite("1_orange_button"), LoadSprite("1_orange_button_pick"), ButtonTextLight, 24);
        // 删除是危险操作：用紫色按钮和"继续游戏"拉开区分度，灰底+深字对比太弱
        BuildCardButton(occ, "Btn_Delete", "删除存档", 170f, 50f, 0f, -142f,
            LoadSprite("1_violet_button"), LoadSprite("1_violet_button_pick"), ButtonTextLight, 22);
    }

    /// <summary>删除确认弹窗（默认隐藏）。</summary>
    private static void BuildConfirmPopup(RectTransform window)
    {
        RectTransform popup = NewRect("ConfirmPopup", window);
        Center(popup, 480f, 300f, 0f, 0f);

        Image bg = AddImage(popup, LoadSprite("Frame_square_512"), Image.Type.Sliced);
        bg.pixelsPerUnitMultiplier = 1f;

        BuildPlate(popup, new Vector4(12f, 12f, 12f, 12f), CardPlateColor);

        RectTransform titleRT = NewRect("Text_Title", popup);
        Center(titleRT, 400f, 32f, 0f, 84f);
        AddText(titleRT, "删除存档", 22, CardTitleColor, TextAnchor.MiddleCenter);

        RectTransform msgRT = NewRect("Text_Message", popup);
        Center(msgRT, 400f, 30f, 0f, 32f);
        AddText(msgRT, "删除后无法恢复，确定继续吗？", 18, SectionLabel, TextAnchor.MiddleCenter);

        BuildCardButton(popup, "Btn_Cancel", "取消", 160f, 52f, -95f, -80f,
            LoadSprite("1_gray_button"), LoadSprite("1_gray_button_pick"), OptionTextDark, 22);
        BuildCardButton(popup, "Btn_Confirm", "确认", 160f, 52f, 95f, -80f,
            LoadSprite("1_orange_button"), LoadSprite("1_orange_button_pick"), ButtonTextLight, 22);

        popup.gameObject.SetActive(false);
    }

    private static void BuildCardButton(RectTransform parent, string name, string label,
        float w, float h, float x, float y, Sprite normal, Sprite pressed, Color textColor, int fontSize)
    {
        RectTransform rt = NewRect(name, parent);
        Center(rt, w, h, x, y);

        Image img = AddImage(rt, normal, Image.Type.Simple);
        Button btn = rt.gameObject.AddComponent<Button>();
        btn.targetGraphic = img;
        btn.transition = Selectable.Transition.None;

        UIButtonFeedback fb = rt.gameObject.AddComponent<UIButtonFeedback>();
        ConfigureFeedback(fb, 1.05f, 0.95f, 1.16f, 0.88f, pressed);

        RectTransform textRT = NewRect("Text", rt);
        Stretch(textRT);
        AddText(textRT, label, fontSize, textColor, TextAnchor.MiddleCenter);
    }

    private static Text AddCardText(RectTransform parent, string name, string content,
        int size, Color color, float y)
    {
        RectTransform rt = NewRect(name, parent);
        Center(rt, 280f, 32f, 0f, y);
        return AddText(rt, content, size, color, TextAnchor.MiddleCenter);
    }

    /// <summary>给贴图补九宫格边框（只在和期望值不同时才重新导入）。</summary>
    private static void EnsureSpriteBorder(string spriteName, Vector4 border)
    {
        string path = SpriteDir + spriteName + ".png";
        TextureImporter ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null)
        {
            Debug.LogWarning("[Builder] 读不到贴图导入设置: " + path);
            return;
        }
        if (ti.spriteBorder == border) return;
        ti.spriteBorder = border;
        ti.SaveAndReimport();
    }

    // =====================================================================
    // 小工具
    // =====================================================================

    private static Sprite LoadSprite(string spriteName)
    {
        Sprite sp = AssetDatabase.LoadAssetAtPath<Sprite>(SpriteDir + spriteName + ".png");
        if (sp == null) Debug.LogError("[Builder] 找不到贴图: " + SpriteDir + spriteName + ".png");
        return sp;
    }

    private static Font LoadFont()
    {
        Font f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (f == null) f = Resources.GetBuiltinResource<Font>("Arial.ttf");
        return f;
    }

    private static RectTransform NewRect(string name, Transform parent)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.layer = 5;   // UI 层
        go.transform.SetParent(parent, false);
        return go.GetComponent<RectTransform>();
    }

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    private static void Center(RectTransform rt, float w, float h, float x, float y)
    {
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(w, h);
        rt.anchoredPosition = new Vector2(x, y);
    }

    private static Image AddImage(RectTransform rt, Sprite sprite, Image.Type type)
    {
        Image img = rt.gameObject.AddComponent<Image>();
        img.sprite = sprite;
        img.type = type;
        img.color = Color.white;
        img.raycastTarget = true;
        return img;
    }

    private static Text AddText(RectTransform rt, string content, int size, Color color, TextAnchor anchor)
    {
        Text t = rt.gameObject.AddComponent<Text>();
        t.text = content;
        t.font = LoadFont();
        t.fontSize = size;
        t.color = color;
        t.alignment = anchor;
        t.raycastTarget = false;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        return t;
    }

    /// <summary>通过 SerializedObject 写入 UIButtonFeedback 的私有参数。</summary>
    private static void ConfigureFeedback(UIButtonFeedback fb, float hover, float press,
        float hoverBright, float pressBright, Sprite pressedSprite)
    {
        SerializedObject so = new SerializedObject(fb);
        SetFloat(so, "hoverScale", hover);
        SetFloat(so, "pressScale", press);
        SetFloat(so, "hoverBrightness", hoverBright);
        SetFloat(so, "pressBrightness", pressBright);
        SerializedProperty ps = so.FindProperty("pressedSprite");
        if (ps != null) ps.objectReferenceValue = pressedSprite;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void SetFloat(SerializedObject so, string path, float value)
    {
        SerializedProperty p = so.FindProperty(path);
        if (p != null) p.floatValue = value;
    }
}
