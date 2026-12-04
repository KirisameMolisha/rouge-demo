#if UNITY_EDITOR
using System.Collections.Generic;
using Rouge.Battle.EnemySystem;
using Rouge.Battle.Loot;
using Rouge.Battle.UI;
using Rouge.CameraSystem;
using Rouge.Core.Data;
using Rouge.UI;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Rouge.EditorTools
{
    /// <summary>T5 阶段二：搭建战斗 UI 画布预制体并写入 battle.unity 场景。</summary>
    public static class T5SceneBuilder
    {
        public const string CameraRootName = "主摄像机（跟随与震屏）";
        public const string PlayerRootName = "玩家_乔安娜";
        public const string SpawnerRootName = "敌人生成器";
        public const string BoundsName = "相机活动边界";
        public const string ChestRootName = "宝箱容器组";
        public const string CanvasName = "战斗UI画布（背包与搜刮）";
        public const string EventSystemName = "UI事件系统";
        public const string NormalChestRightName = "普通宝箱_右（声源测试）";
        public const string NormalChestLeftName = "普通宝箱_左";
        public const string HiddenChestTopName = "隐藏宝箱_上";
        public const string SpawnPoint1Name = "刷怪点_1（左侧）";
        public const string SpawnPoint2Name = "刷怪点_2（右侧）";
        public const string SpawnPoint3Name = "刷怪点_3（上方）";
        public const string InteractionHolderName = "交互提示与读条";
        public const string InventoryPanelName = "背包面板";
        public const string CharacterDetailPageName = "角色详情页（三页签内容区）";
        public const string LootPanelName = "双栏搜刮面板";
        public const string TooltipName = "物品详情浮窗";
        public const string PlayerHudName = "玩家状态栏（血条与补给）";

        private static readonly Color PanelColor = new Color(0.07f, 0.075f, 0.10f, 0.97f);
        private static readonly Color InnerColor = new Color(0.12f, 0.125f, 0.16f, 1f);
        private static readonly Color TextColor = new Color(0.93f, 0.91f, 0.84f, 1f);
        private static readonly Color MutedColor = new Color(0.68f, 0.68f, 0.73f, 1f);

        public static GameObject BuildAll()
        {
            T5Util.Status("scene:start");
            GameObject canvasPrefab = BuildCanvasPrefab();
            BuildSceneObjects(canvasPrefab);
            T5Util.Status("scene:done");
            return canvasPrefab;
        }

        private static GameObject BuildCanvasPrefab()
        {
            GameObject root = new GameObject(CanvasName, typeof(RectTransform));
            Canvas canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            CanvasScaler scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            root.AddComponent<GraphicRaycaster>();

            BattleLootUICoordinator coordinator = root.AddComponent<BattleLootUICoordinator>();
            BattlePlayerUIBridge bridge = root.AddComponent<BattlePlayerUIBridge>();

            InteractionProgressUI progress = BuildInteractionProgress(root.transform);
            PlayerHudUI playerHud = BuildPlayerHud(root.transform);
            InventoryPanelUI inventoryPanel = BuildInventoryPanel(root.transform);
            LootPanelUI lootPanel = BuildLootPanel(root.transform);
            ItemTooltipUI tooltip = BuildTooltip(root.transform);

            // Phase 2.4：底部区域提示条（原「战斗文本浮窗」悬停说明已整体移除）。
            BuildZoneHint(root.transform, playerHud);

            AssignTooltipToGrids(inventoryPanel, lootPanel, tooltip);

            // Phase 2.3：撤离覆盖 UI（读条 / 中断提示 / 双轴数值）并入主画布，作为最后一个子节点，
            // 靠同画布内的层级顺序盖在背包与搜刮之上，不再单独占一个排序 220 的根画布。
            BattleOverlayBuilder.Build(root.transform);

            // 分组互斥显式写进序列化数据：背包与搜刮同属「战斗模态」，打开其一自动关另一个。
            SerializedObject inventorySo = new SerializedObject(inventoryPanel);
            T5Util.SetEnum(inventorySo, "panelGroup", (int)UIPanelGroup.BattleModal);
            T5Util.Apply(inventorySo);

            SerializedObject lootSo = new SerializedObject(lootPanel);
            T5Util.SetEnum(lootSo, "panelGroup", (int)UIPanelGroup.BattleModal);
            T5Util.Apply(lootSo);

            SerializedObject so = new SerializedObject(coordinator);
            T5Util.SetObject(so, "inventoryPanel", inventoryPanel);
            T5Util.SetObject(so, "lootPanel", lootPanel);
            T5Util.SetObject(so, "interactionProgress", progress);
            T5Util.SetObject(so, "worldLootPrefab", AssetDatabase.LoadAssetAtPath<GameObject>(T5AssetBuilder.PrefabRoot + "/Loot/WorldLootItem.prefab"));
            T5Util.SetBool(so, "autoResolvePanels", true);
            T5Util.SetBool(so, "autoFindInventoryService", true);
            T5Util.SetBool(so, "autoTrackInteractions", true);
            T5Util.SetFloat(so, "interactionRadius", 2.4f);
            T5Util.SetBool(so, "autoOpenLootPanel", true);
            T5Util.Apply(so);

            SerializedObject bridgeSo = new SerializedObject(bridge);
            T5Util.SetObject(bridgeSo, "playerHud", playerHud);
            T5Util.SetObject(bridgeSo, "coordinator", coordinator);
            T5Util.SetObject(bridgeSo, "characterPanel", inventoryPanel.CharacterPage);
            T5Util.Apply(bridgeSo);

            GameObject prefab = T5Util.SavePrefab(root, T5AssetBuilder.PrefabRoot + "/UI/BattleLootCanvas.prefab");
            return prefab;
        }

        /// <summary>
        /// 交互提示 + 搜刮进度条：整体比旧版缩小约 1/3（旧 Root 440×96 / 提示 22 号 / 进度条 320×16），
        /// 避免遮挡游戏画面。ProgressFill 的 sprite 故意留空，由 InteractionProgressUI 在运行时补白图 sprite：
        /// Image 在 activeSprite == null 时会跳过 Filled 分支直接画满矩形，那样进度条本体会一直满格。
        /// </summary>
        private static InteractionProgressUI BuildInteractionProgress(Transform parent)
        {
            RectTransform holder = T5Util.NewRect(InteractionHolderName, parent, new Vector2(1920f, 1080f), Vector2.zero);
            Stretch(holder);
            InteractionProgressUI ui = holder.gameObject.AddComponent<InteractionProgressUI>();

            RectTransform root = T5Util.NewRect("Root", holder, new Vector2(300f, 80f), Vector2.zero);
            Image bg = T5Util.NewImage("PromptBackground", root, Color.white, new Vector2(290f, 46f), new Vector2(0f, 20f));
            Stretch(bg.rectTransform);
            T5NineSlice.ApplySliced(bg, "Popup_window.png");
            TextMeshProUGUI prompt = T5Util.NewText("PromptText", root, "[F] 搜刮", 16f, TextColor, new Vector2(272f, 30f), new Vector2(0f, 20f));

            // 百分比放在进度条上方（条体变细后，压在条上会看不清）。
            TextMeshProUGUI progressText = T5Util.NewText("ProgressText", root, string.Empty, 11f, Color.white,
                new Vector2(232f, 12f), new Vector2(0f, -12f));

            RectTransform progressRoot = T5Util.NewRect("ProgressRoot", root, new Vector2(232f, 12f), new Vector2(0f, -28f));
            Image barBg = T5Util.NewImage("BarBackground", progressRoot, new Color(0f, 0f, 0f, 0.65f), new Vector2(232f, 12f), Vector2.zero);
            Stretch(barBg.rectTransform);
            Image fill = T5Util.NewImage("ProgressFill", progressRoot, new Color(0.95f, 0.78f, 0.3f, 1f), new Vector2(232f, 10f), Vector2.zero);
            Stretch(fill.rectTransform);
            fill.color = new Color(0.95f, 0.78f, 0.3f, 1f);
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.fillOrigin = 0;
            fill.fillAmount = 0f;

            SerializedObject so = new SerializedObject(ui);
            T5Util.SetObject(so, "root", root.gameObject);
            T5Util.SetObject(so, "promptText", prompt);
            T5Util.SetObject(so, "progressText", progressText);
            T5Util.SetObject(so, "progressRoot", progressRoot.gameObject);
            T5Util.SetObject(so, "progressFill", fill);
            T5Util.SetVector2(so, "screenOffset", new Vector2(0f, 40f));
            T5Util.Apply(so);

            // 交互提示默认隐藏：未靠近交互物时不应显示在屏幕左下角或中间。
            root.gameObject.SetActive(false);
            return ui;
        }

        /// <summary>
        /// 左上角常驻玩家状态栏：生命条 / 生命文本 + 理智·腐化占位条 + [R] 随身补给槽 + [Q]/[E] 技能槽占位 + toast。
        /// 尺寸与锚点（420×116 @ (24,-24)，左上锚点）由探针锁定，不要改。
        /// </summary>
        private static PlayerHudUI BuildPlayerHud(Transform parent)
        {
            GameObject go = new GameObject(PlayerHudName, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            RectTransform rt = (RectTransform)go.transform;
            rt.sizeDelta = new Vector2(420f, 116f);
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(24f, -24f);

            // 底板：Frame_square_256 九宫格拉伸，替代纯色块。
            Image hudBg = T5Util.NewImage("HudBackground", go.transform, Color.white, new Vector2(420f, 116f), Vector2.zero);
            T5NineSlice.ApplySliced(hudBg, "Frame_square_256.png");
            hudBg.color = new Color(1f, 1f, 1f, 0.94f);

            // ——— 生命 ———
            TextMeshProUGUI hpText = T5Util.NewText("HpText", go.transform, "生命：100 / 100", 20f, TextColor,
                new Vector2(230f, 24f), new Vector2(-90f, 44f), TextAlignmentOptions.Left);

            Image hpBarBg = T5Util.NewImage("HpBarBackground", go.transform, Color.white, new Vector2(230f, 16f), new Vector2(-90f, 24f));
            T5NineSlice.ApplySliced(hpBarBg, "Hp_frame_short.png");

            Image hpFill = T5Util.NewImage("HpFill", go.transform, Color.white, new Vector2(214f, 9f), new Vector2(-90f, 24f));
            T5NineSlice.ApplySimple(hpFill, "Hp_red.png");
            hpFill.type = Image.Type.Filled;
            hpFill.fillMethod = Image.FillMethod.Horizontal;
            hpFill.fillOrigin = 0;
            hpFill.fillAmount = 1f;

            // ——— 理智 / 腐化双轴（Phase 2.4：由 RunAxesController / CorruptionErosionDriver 实时驱动）———
            Image sanityBg = T5Util.NewImage("SanityBarBackground", go.transform, Color.white, new Vector2(112f, 12f), new Vector2(-144f, 4f));
            T5NineSlice.ApplySliced(sanityBg, "HP_MP_little_frame.png");
            Image sanityFill = T5Util.NewImage("SanityFill", go.transform, Color.white, new Vector2(104f, 7f), new Vector2(-144f, 4f));
            T5NineSlice.ApplySimple(sanityFill, "Hp_blue.png");
            TextMeshProUGUI sanityText = T5Util.NewText("SanityText", go.transform, "理智 100%", 10f, TextColor,
                new Vector2(116f, 14f), new Vector2(-144f, 4f));

            Image corruptionBg = T5Util.NewImage("CorruptionBarBackground", go.transform, Color.white, new Vector2(112f, 12f), new Vector2(-28f, 4f));
            T5NineSlice.ApplySliced(corruptionBg, "HP_MP_little_frame.png");
            Image corruptionFill = T5Util.NewImage("CorruptionFill", go.transform, Color.white, new Vector2(104f, 7f), new Vector2(-28f, 4f));
            T5NineSlice.ApplySimple(corruptionFill, "Hp_orange.png");
            TextMeshProUGUI corruptionText = T5Util.NewText("CorruptionText", go.transform, "腐化 0%", 10f, TextColor,
                new Vector2(116f, 14f), new Vector2(-28f, 4f));

            // ——— [R] 随身补给槽 ———
            TextMeshProUGUI quickKey = T5Util.NewText("QuickSlotKeyText", go.transform, "[R]", 18f, TextColor,
                new Vector2(32f, 20f), new Vector2(186f, 48f));
            Image quickFrame = T5Util.NewImage("QuickSlotFrame", go.transform, Color.white, new Vector2(50f, 50f), new Vector2(150f, 24f));
            T5NineSlice.ApplySliced(quickFrame, "Icon_Frame.png");
            Image quickIcon = T5Util.NewImage("QuickSlotIcon", go.transform, Color.white, new Vector2(40f, 40f), new Vector2(150f, 24f));
            quickIcon.transform.SetAsLastSibling();
            quickIcon.enabled = false;
            TextMeshProUGUI quickCount = T5Util.NewText("QuickSlotCountText", go.transform, "补给槽：空", 14f, MutedColor,
                new Vector2(84f, 20f), new Vector2(150f, -4f));

            // ——— [Q] / [E] 技能槽占位 ———
            Image qFrame = T5Util.NewImage("AbilityQFrame", go.transform, Color.white, new Vector2(32f, 32f), new Vector2(62f, -42f));
            T5NineSlice.ApplySliced(qFrame, "Icon_Frame.png");
            Image qIcon = T5Util.NewImage("AbilityQIcon", go.transform, Color.white, new Vector2(24f, 24f), new Vector2(62f, -42f));
            T5NineSlice.ApplySimple(qIcon, "11_Q_d.png");
            TextMeshProUGUI qKey = T5Util.NewText("AbilityQKeyText", go.transform, "[Q]", 12f, TextColor,
                new Vector2(30f, 14f), new Vector2(62f, -20f));

            Image eFrame = T5Util.NewImage("AbilityEFrame", go.transform, Color.white, new Vector2(32f, 32f), new Vector2(104f, -42f));
            T5NineSlice.ApplySliced(eFrame, "Icon_Frame.png");
            Image eIcon = T5Util.NewImage("AbilityEIcon", go.transform, Color.white, new Vector2(24f, 24f), new Vector2(104f, -42f));
            T5NineSlice.ApplySliced(eIcon, "1_plus.png");
            TextMeshProUGUI eKey = T5Util.NewText("AbilityEKeyText", go.transform, "[E]", 12f, TextColor,
                new Vector2(30f, 14f), new Vector2(104f, -20f));

            // ——— 动态提示 toast ———
            TextMeshProUGUI toast = T5Util.NewText("ToastText", go.transform, string.Empty, 16f, new Color(1f, 0.9f, 0.55f, 1f),
                new Vector2(230f, 22f), new Vector2(-90f, -14f), TextAlignmentOptions.Left);

            // ——— 腐化阈值刻度 30 / 60 / 85（挂在腐化条底板上，按条宽归一化定位）———
            Image corruptionTick30 = CreateCorruptionTick(corruptionBg.transform, 0.3f, "CorruptionTick30");
            Image corruptionTick60 = CreateCorruptionTick(corruptionBg.transform, 0.6f, "CorruptionTick60");
            Image corruptionTick85 = CreateCorruptionTick(corruptionBg.transform, 0.85f, "CorruptionTick85");

            // ——— Q / E 冷却扇形遮罩 + 倒计时文本（与运行时自建节点同名，便于互相识别）———
            Image qCooldownMask = CreateCooldownMask(qIcon, "AbilityQCooldownMask");
            TextMeshProUGUI qCooldownText = CreateCooldownLabel(qIcon, "AbilityQCooldownText");
            Image eCooldownMask = CreateCooldownMask(eIcon, "AbilityECooldownMask");
            TextMeshProUGUI eCooldownText = CreateCooldownLabel(eIcon, "AbilityECooldownText");

            // ——— 负重预警（>=70% 黄字 / 100% 红字，节点在 HUD 下缘外侧）———
            Image weightWarningBackground = T5Util.NewImage(
                "WeightWarningBackground", go.transform, new Color(0.05f, 0.06f, 0.09f, 0.86f),
                new Vector2(244f, 20f), new Vector2(-90f, -78f));
            TextMeshProUGUI weightWarningText = T5Util.NewText(
                "WeightWarningText", go.transform, string.Empty, 13f, new Color(1f, 0.83f, 0.32f, 1f),
                new Vector2(240f, 18f), new Vector2(-90f, -78f), TextAlignmentOptions.Left);
            weightWarningBackground.gameObject.SetActive(false);
            weightWarningText.gameObject.SetActive(false);

            // ——— 头像按钮（点击打开角色详情；C 键是键盘等价入口）———
            Image portraitFrame = T5Util.NewImage(
                "PortraitButton", go.transform, Color.white, new Vector2(28f, 28f), new Vector2(196f, -38f), true);
            T5NineSlice.ApplySliced(portraitFrame, "Icon_Frame.png");
            Button portraitButton = portraitFrame.gameObject.AddComponent<Button>();
            portraitButton.targetGraphic = portraitFrame;
            Image portraitIcon = T5Util.NewImage(
                "PortraitIcon", portraitFrame.transform, Color.white, new Vector2(22f, 22f), Vector2.zero);
            T5NineSlice.ApplySimple(portraitIcon, "Avatar_ref.png", true);
            portraitIcon.transform.SetAsFirstSibling();

            PlayerHudUI hud = go.AddComponent<PlayerHudUI>();
            SerializedObject so = new SerializedObject(hud);
            T5Util.SetObject(so, "hpFill", hpFill);
            T5Util.SetObject(so, "hpText", hpText);
            T5Util.SetObject(so, "quickSlotIcon", quickIcon);
            T5Util.SetObject(so, "quickSlotCountText", quickCount);
            T5Util.SetObject(so, "quickSlotKeyText", quickKey);
            T5Util.SetObject(so, "toastText", toast);
            T5Util.SetObject(so, "sanityFill", sanityFill);
            T5Util.SetObject(so, "sanityText", sanityText);
            T5Util.SetObject(so, "corruptionFill", corruptionFill);
            T5Util.SetObject(so, "corruptionText", corruptionText);
            T5Util.SetObject(so, "abilityQIcon", qIcon);
            T5Util.SetObject(so, "abilityQKeyText", qKey);
            T5Util.SetObject(so, "abilityEIcon", eIcon);
            T5Util.SetObject(so, "abilityEKeyText", eKey);

            // Phase 2.4 新增字段：阈值刻度 / 冷却遮罩与倒计时 / 堕化边框 / 负重预警 / 头像。
            T5Util.SetObject(so, "corruptionTick30", corruptionTick30);
            T5Util.SetObject(so, "corruptionTick60", corruptionTick60);
            T5Util.SetObject(so, "corruptionTick85", corruptionTick85);
            T5Util.SetColor(so, "corruptionTickNormalColor", new Color(1f, 1f, 1f, 0.35f));
            T5Util.SetColor(so, "corruptionTickFiredColor", new Color(1f, 0.34f, 0.42f, 1f));
            T5Util.SetObject(so, "abilityQCooldownFill", qCooldownMask);
            T5Util.SetObject(so, "abilityQCooldownText", qCooldownText);
            T5Util.SetObject(so, "abilityECooldownFill", eCooldownMask);
            T5Util.SetObject(so, "abilityECooldownText", eCooldownText);
            T5Util.SetObject(so, "abilityQFrame", qFrame);
            T5Util.SetObject(so, "abilityEFrame", eFrame);
            T5Util.SetObject(so, "weightWarningBackground", weightWarningBackground);
            T5Util.SetObject(so, "weightWarningText", weightWarningText);
            T5Util.SetObject(so, "portraitButton", portraitButton);
            T5Util.SetFloat(so, "toastDuration", 2.5f);
            T5Util.SetFloat(so, "toastFadeDuration", 0.35f);
            T5Util.Apply(so);

            T5Util.Log("built player hud: " + PlayerHudName + " sanity=" + (sanityFill != null) +
                       " corruption=" + (corruptionFill != null) + " q/e=" + (qIcon != null) + "/" + (eIcon != null));
            return hud;
        }

        /// <summary>腐化阈值刻度：挂在腐化条底板上，按条宽归一化（0.3 / 0.6 / 0.85）。</summary>
        private static Image CreateCorruptionTick(Transform barRoot, float normalizedPosition, string nodeName)
        {
            RectTransform rect = T5Util.NewRect(nodeName, barRoot, new Vector2(2f, 2f), Vector2.zero);
            rect.anchorMin = new Vector2(normalizedPosition, 0f);
            rect.anchorMax = new Vector2(normalizedPosition, 1f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;

            Image tick = rect.gameObject.AddComponent<Image>();
            tick.color = new Color(1f, 1f, 1f, 0.35f);
            tick.raycastTarget = false;
            return tick;
        }

        /// <summary>Q/E 冷却扇形遮罩：与图标同尺寸、盖在图标上方，Filled / Radial360 / 0 填充。</summary>
        private static Image CreateCooldownMask(Image icon, string nodeName)
        {
            RectTransform rect = T5Util.NewRect(nodeName, icon.transform, icon.rectTransform.sizeDelta, Vector2.zero);
            Stretch(rect);

            Image mask = rect.gameObject.AddComponent<Image>();
            mask.sprite = icon.sprite;
            mask.color = new Color(0f, 0f, 0f, 0.66f);
            mask.type = Image.Type.Filled;
            mask.fillMethod = Image.FillMethod.Radial360;
            mask.fillOrigin = (int)Image.Origin360.Top;
            mask.fillClockwise = false;
            mask.fillAmount = 0f;
            mask.raycastTarget = false;
            mask.enabled = false;
            return mask;
        }

        /// <summary>Q/E 冷却倒计时文本（13 号居中，默认隐藏）。</summary>
        private static TextMeshProUGUI CreateCooldownLabel(Image icon, string nodeName)
        {
            TextMeshProUGUI label = T5Util.NewText(
                nodeName, icon.transform, string.Empty, 13f, Color.white, icon.rectTransform.sizeDelta, Vector2.zero);
            Stretch(label.rectTransform);
            label.gameObject.SetActive(false);
            return label;
        }

        /// <summary>底部区域提示条（污染区 / 存档点），由 PlayerHudUI 控制淡入淡出。</summary>
        private static void BuildZoneHint(Transform parent, PlayerHudUI hud)
        {
            GameObject go = new GameObject("区域提示条", typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
            go.transform.SetParent(parent, false);
            RectTransform rt = (RectTransform)go.transform;
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(0f, 156f);
            rt.sizeDelta = new Vector2(520f, 40f);

            Image bg = go.GetComponent<Image>();
            bg.color = new Color(0.05f, 0.06f, 0.09f, 0.86f);
            bg.raycastTarget = false;

            CanvasGroup group = go.GetComponent<CanvasGroup>();
            group.alpha = 0f;
            group.interactable = false;
            group.blocksRaycasts = false;

            TextMeshProUGUI label = T5Util.NewText(
                "Label", go.transform, string.Empty, 16f, Color.white, new Vector2(500f, 32f), Vector2.zero);
            Stretch(label.rectTransform);

            if (hud != null)
            {
                SerializedObject hudSo = new SerializedObject(hud);
                T5Util.SetObject(hudSo, "zoneHintRoot", rt);
                T5Util.SetObject(hudSo, "zoneHintText", label);
                T5Util.SetObject(hudSo, "zoneHintBackground", bg);
                T5Util.SetObject(hudSo, "zoneHintCanvasGroup", group);
                T5Util.Apply(hudSo);
            }
        }

        // ————————————————————————————————————————————————————————————————
        // 全屏三栏布局：u1 680×870 @ (180,105)｜u2 162×870 @ (879,105)｜u3 691×870 @ (1060,105)
        // 画布 1920×1080、以屏幕中心为原点，故换算成局部坐标如下。
        // ————————————————————————————————————————————————————————————————
        private static readonly Vector2 U1Position = new Vector2(-440f, 0f);
        private static readonly Vector2 U2Position = new Vector2(0f, 0f);
        private static readonly Vector2 U3Position = new Vector2(445.5f, 0f);
        private static readonly Vector2 U4Position = new Vector2(875.5f, 392.5f);
        private static readonly Vector2 U5Position = new Vector2(875.5f, 307.5f);
        private static readonly Vector2 U6Position = new Vector2(875.5f, 222.5f);
        private static readonly Vector2 U1Size = new Vector2(680f, 870f);
        private static readonly Vector2 U2Size = new Vector2(162f, 870f);
        private static readonly Vector2 U3Size = new Vector2(691f, 870f);
        private static readonly Vector2 UTabSize = new Vector2(169f, 85f);

        // 角色详情页 / 技能树页（第三页签内容区）：左上下角对齐 u2 的左上下角，右边缘铺到 u3 右侧。
        // u2 实际左边缘 -81、u3 右边缘 791 → 宽 872、中心 x = 355；与三栏同高 870。
        private static readonly Vector2 DetailPagePosition = new Vector2(355f, 0f);
        private static readonly Vector2 DetailPageSize = new Vector2(872f, 870f);
        private const float DetailColumnWidth = 260f;
        private const float DetailColumnSpacing = 276f;

        // ── M5 技能树页（P1-A）：1172×870 @ x=205，右侧让出 169px 页签轨 ──
        private static readonly Vector2 TreePageSize = new Vector2(1172f, 870f);
        private static readonly Vector2 TreePagePosition = new Vector2(205f, 0f);
        private static readonly Vector2 TreeViewportSize = new Vector2(1132f, 520f);
        private static readonly Vector2 TreeViewportPosition = new Vector2(0f, 66f);

        private static InventoryPanelUI BuildInventoryPanel(Transform parent)
        {
            GameObject go = BuildFullscreenPanelRoot(InventoryPanelName, parent);

            // 三栏骨架（与搜刮页同构）。
            RectTransform u1 = BuildColumn(go.transform, "LeftColumn", "Frame_square_512.png", U1Size, U1Position, "角色 · 整备");
            RectTransform u2 = BuildColumn(go.transform, "QuickColumn", "Frame_square_256_vert.png", U2Size, U2Position, "随身补给");
            RectTransform u3 = BuildColumn(go.transform, "BackpackColumn", "Frame_square_768.png", U3Size, U3Position, "主背包");

            TextMeshProUGUI title = T5Util.NewText("Title", go.transform, "背包", 30f, TextColor,
                new Vector2(600f, 40f), new Vector2(0f, 500f));
            Button close = BuildCloseButton(go.transform, "XSmallIconButton", new Vector2(884f, 500f));

            // ——— 左栏 u1：头像 + 基础属性 + 理智/腐化占位条 ———
            Image portrait = T5Util.NewImage("Portrait", u1, Color.white, new Vector2(114f, 114f), new Vector2(-240f, 300f));
            T5NineSlice.ApplySimple(portrait, "Avatar_ref.png", true);
            Image portraitFrame = T5Util.NewImage("PortraitFrame", u1, Color.white, new Vector2(124f, 124f), new Vector2(-240f, 300f));
            T5NineSlice.ApplySliced(portraitFrame, "HP_Portrait_frame.png");

            T5Util.NewText("CharacterName", u1, "乔安娜", 26f, TextColor,
                new Vector2(300f, 34f), new Vector2(-50f, 322f), TextAlignmentOptions.Left);
            T5Util.NewText("CharacterSubtitle", u1, "基础属性 · 双轴状态（实时）", 14f, MutedColor,
                new Vector2(320f, 22f), new Vector2(-40f, 292f), TextAlignmentOptions.Left);

            BuildDivider(u1, "TopDivider", new Vector2(600f, 3f), new Vector2(0f, 240f));

            // ——— 6 项基础属性（真实数值）：由角色详情页的 CharacterPanelUI 每帧写进这些行。
            // 放在常驻的左栏 u1 里，切到「技能树 / 角色详情」页签时也不会被页面盖住。
            string[] statTitles = { "生命", "攻击", "移速", "技能冷却", "防御", "负重" };
            Color[] statAccents =
            {
                new Color(0.95f, 0.42f, 0.42f, 1f),
                new Color(0.95f, 0.63f, 0.28f, 1f),
                new Color(0.42f, 0.85f, 0.55f, 1f),
                new Color(0.55f, 0.72f, 0.98f, 1f),
                new Color(0.82f, 0.82f, 0.88f, 1f),
                new Color(0.90f, 0.78f, 0.42f, 1f)
            };

            CharacterPanelRow[] statRows = new CharacterPanelRow[6];
            TMP_Text[] statValues = new TMP_Text[6];
            for (int i = 0; i < statRows.Length; i++)
            {
                statRows[i] = BuildCompactStatRow(u1, "StatRow" + (i + 1), statTitles[i], statAccents[i],
                    new Vector2(0f, 205f - i * 48f), out statValues[i]);
            }

            BuildDivider(u1, "MidDivider", new Vector2(600f, 3f), new Vector2(0f, -66f));

            TextMeshProUGUI sanityStatText = T5Util.NewText("SanityStatText", u1, "理智 100%", 16f, TextColor,
                new Vector2(600f, 22f), new Vector2(0f, -88f), TextAlignmentOptions.Left);
            Image sanityStatBg = T5Util.NewImage("SanityStatBarBackground", u1, Color.white, new Vector2(600f, 16f), new Vector2(0f, -110f));
            T5NineSlice.ApplySliced(sanityStatBg, "HP_MP_little_frame.png");
            Image sanityStatFill = T5Util.NewImage("SanityStatFill", u1, Color.white, new Vector2(588f, 8f), new Vector2(0f, -110f));
            T5NineSlice.ApplySimple(sanityStatFill, "Hp_blue.png");

            TextMeshProUGUI corruptionStatText = T5Util.NewText("CorruptionStatText", u1, "腐化 0%", 16f, TextColor,
                new Vector2(600f, 22f), new Vector2(0f, -136f), TextAlignmentOptions.Left);
            Image corruptionStatBg = T5Util.NewImage("CorruptionStatBarBackground", u1, Color.white, new Vector2(600f, 16f), new Vector2(0f, -158f));
            T5NineSlice.ApplySliced(corruptionStatBg, "HP_MP_little_frame.png");
            Image corruptionStatFill = T5Util.NewImage("CorruptionStatFill", u1, Color.white, new Vector2(588f, 8f), new Vector2(0f, -158f));
            T5NineSlice.ApplySimple(corruptionStatFill, "Hp_orange.png");

            T5Util.NewText("PlaceholderNote", u1, "理智 / 腐化由本局双轴实时驱动：腐化 30 / 60 触发侵蚀，85 触发深渊突变。",
                13f, MutedColor, new Vector2(600f, 44f), new Vector2(0f, -196f), TextAlignmentOptions.TopLeft).enableWordWrapping = true;

            BuildDivider(u1, "BottomDivider", new Vector2(600f, 3f), new Vector2(0f, -232f));

            T5Util.NewText("WeightRuleNote", u1, "负重 > 70% 时移动速度下降；达到 100% 无法继续拾取。",
                14f, TextColor, new Vector2(600f, 44f), new Vector2(0f, -262f), TextAlignmentOptions.TopLeft).enableWordWrapping = true;
            T5Util.NewText("EquipmentNote", u1, "装备系统：本阶段不做（待后续阶段）。", 13f, MutedColor,
                new Vector2(600f, 26f), new Vector2(0f, -318f), TextAlignmentOptions.TopLeft);
            T5Util.NewText("EscNote", u1, "Esc 关面板；B 开关背包页；C 打开角色详情页；右侧页签三选一。", 13f, MutedColor,
                new Vector2(600f, 26f), new Vector2(0f, -352f), TextAlignmentOptions.TopLeft);

            // ——— 中栏 u2：随身补给槽 + 下方安全格（#8）———
            RectTransform safeContainer;
            RectTransform safePocketColumn;
            RectTransform quickContainer = BuildQuickSlotColumn(u2, out safeContainer, out safePocketColumn);

            // ——— 右栏 u3：主背包网格 + 底部负重 ———
            GameObject backpackPage;
            InventoryGridView grid;
            TextMeshProUGUI weight;
            TextMeshProUGUI overweight;
            TextMeshProUGUI hint;
            BuildBackpackPage(u3, out backpackPage, out grid, out weight, out overweight, out hint, out _);

            // 安全格视图挂到网格子树内（探针统计需要），视觉上仍在中栏药品槽下方。
            AttachSafePocketToGrid(grid, safePocketColumn);

            RectTransform quickContainerForGrid = quickContainer;
            SerializedObject gridSo = new SerializedObject(grid);
            T5Util.SetObject(gridSo, "quickSlotContainer", quickContainerForGrid);
            T5Util.SetObject(gridSo, "safeSlotContainer", safeContainer);
            T5Util.SetObject(gridSo, "weightText", weight);
            T5Util.SetObject(gridSo, "overweightWarningText", overweight);
            T5Util.SetObject(gridSo, "hintText", hint);
            T5Util.Apply(gridSo);

            // ——— 右轨 u4 / u5 / u6 页签：背包（默认激活）/ 技能树占位 / 角色详情 ———
            // 三页签互斥切换，纵向等距排布：轨道中心取 u4 与 u6 的中点，按钮间距正好 85。
            float railCenterY = (U4Position.y + U6Position.y) * 0.5f;
            GameObject railGo = new GameObject("TabRail", typeof(RectTransform));
            railGo.transform.SetParent(go.transform, false);
            RectTransform railRt = (RectTransform)railGo.transform;
            railRt.sizeDelta = new Vector2(UTabSize.x, UTabSize.y * 3f + 20f * 2f);
            railRt.anchoredPosition = new Vector2(U4Position.x, railCenterY);

            Image u4Highlight;
            TextMeshProUGUI u4Label;
            Button u4 = BuildTabButton(railGo.transform, "Tab_Backpack", "背包", new Vector2(0f, U4Position.y - railCenterY),
                out u4Highlight, out u4Label);
            Image u5Highlight;
            TextMeshProUGUI u5Label;
            Button u5 = BuildTabButton(railGo.transform, "Tab_SkillTree", "技能树", new Vector2(0f, U5Position.y - railCenterY),
                out u5Highlight, out u5Label);
            Image u6Highlight;
            TextMeshProUGUI u6Label;
            Button u6 = BuildTabButton(railGo.transform, "Tab_Character", "角色详情", new Vector2(0f, U6Position.y - railCenterY),
                out u6Highlight, out u6Label);

            InventoryTabRailUI rail = railGo.AddComponent<InventoryTabRailUI>();
            SerializedObject railSo = new SerializedObject(rail);
            T5Util.SetObject(railSo, "backpackTab", u4);
            T5Util.SetObject(railSo, "backpackHighlight", u4Highlight);
            T5Util.SetObject(railSo, "backpackLabel", u4Label);
            T5Util.SetObject(railSo, "skillTreeTab", u5);
            T5Util.SetObject(railSo, "skillTreeHighlight", u5Highlight);
            T5Util.SetObject(railSo, "skillTreeLabel", u5Label);
            T5Util.SetObject(railSo, "characterTab", u6);
            T5Util.SetObject(railSo, "characterHighlight", u6Highlight);
            T5Util.SetObject(railSo, "characterLabel", u6Label);
            T5Util.Apply(railSo);

            // ——— 真技能树页（M5：20 节点 / 26 条前置派生连线，P1-A 宽页 1172）———
            SkillTreePlaceholderUI skillTree = BuildSkillTreePage((RectTransform)go.transform);

            // ——— 树页签下左栏折叠为 280 宽：compact 组只留头像 / 生命 / 理智 / 腐化 ———
            RectTransform leftColumnFill = go.transform.Find("LeftColumnFill") as RectTransform;
            TextMeshProUGUI compactHpText;
            TextMeshProUGUI compactSanityText;
            TextMeshProUGUI compactCorruptionText;
            Image compactSanityFill;
            Image compactCorruptionFill;
            GameObject compactRoot = BuildCompactLeftColumn(u1, out compactHpText, out compactSanityText,
                out compactCorruptionText, out compactSanityFill, out compactCorruptionFill);
            SerializedObject treeSo = new SerializedObject(skillTree);
            T5Util.SetObject(treeSo, "leftColumn", u1);
            T5Util.SetObject(treeSo, "leftColumnFill", leftColumnFill);
            T5Util.SetObject(treeSo, "leftColumnCompactRoot", compactRoot);
            T5Util.SetObject(treeSo, "compactHpText", compactHpText);
            T5Util.SetObject(treeSo, "compactSanityText", compactSanityText);
            T5Util.SetObject(treeSo, "compactCorruptionText", compactCorruptionText);
            T5Util.SetObject(treeSo, "compactSanityFill", compactSanityFill);
            T5Util.SetObject(treeSo, "compactCorruptionFill", compactCorruptionFill);
            T5Util.SetObject(treeSo, "sourceHpText", statValues[0] as TextMeshProUGUI);
            T5Util.SetObject(treeSo, "sourceSanityText", sanityStatText);
            T5Util.SetObject(treeSo, "sourceCorruptionText", corruptionStatText);
            T5Util.SetObject(treeSo, "sourceSanityFill", sanityStatFill);
            T5Util.SetObject(treeSo, "sourceCorruptionFill", corruptionStatFill);
            T5Util.Apply(treeSo);
            compactRoot.SetActive(false);

            // ——— 角色详情页（第三页签内容区，遮住 u2 + u3，由 CanvasGroup 控制显隐）———
            CharacterPanelUI characterPage = BuildCharacterDetailPage(go.transform, statRows, statValues);

            InventoryPanelUI panel = go.AddComponent<InventoryPanelUI>();
            SerializedObject so = new SerializedObject(panel);
            T5Util.SetObject(so, "grid", grid);
            T5Util.SetObject(so, "closeButton", close);
            T5Util.SetObject(so, "titleText", title);
            T5Util.SetObject(so, "tabRail", rail);
            T5Util.SetObject(so, "portraitImage", portrait);
            T5Util.SetObject(so, "quickColumn", u2 != null ? u2.gameObject : null);
            T5Util.SetObject(so, "sanityStatFill", sanityStatFill);
            T5Util.SetObject(so, "sanityStatText", sanityStatText);
            T5Util.SetObject(so, "corruptionStatFill", corruptionStatFill);
            T5Util.SetObject(so, "corruptionStatText", corruptionStatText);
            T5Util.SetObject(so, "backpackPage", backpackPage);
            T5Util.SetObject(so, "skillTreePage", skillTree);
            T5Util.SetObject(so, "characterPage", characterPage);
            T5Util.SetObject(so, "characterPageRoot", characterPage != null ? characterPage.gameObject : null);
            T5Util.SetBool(so, "pauseBattleInputWhenOpen", true);
            T5Util.Apply(so);

            go.SetActive(false);
            return panel;
        }

        /// <summary>
        /// 角色详情页：背包面板第三页签的整块内容区（872×870，左上下角对齐 u2 的左上下角，
        /// 右边缘到 u3 右侧，正好遮住「中栏 + 右栏」）。
        /// 基础属性 6 行已上移到常驻左栏 u1，本页只保留赐福 / 腐化词条 / 深渊突变三张实时列表，
        /// 页面常驻激活，由 CharacterPanelUI.SetPageVisible 用 CanvasGroup 控制显隐。
        /// </summary>
        private static CharacterPanelUI BuildCharacterDetailPage(Transform parent, CharacterPanelRow[] statRows, TMP_Text[] statValues)
        {
            RectTransform page = T5Util.NewRect(CharacterDetailPageName, parent, new Vector2(DetailPageSize.x, DetailPageSize.y), DetailPagePosition);

            // 不透明底板：左边缘 = u2 左边缘（-81），右边缘 = u3 右边缘（791），左栏 u1 完全露在外面。
            T5Util.NewImage("Backdrop", page, PanelColor, new Vector2(DetailPageSize.x, DetailPageSize.y), Vector2.zero, true);

            TMP_Text pageHint = T5Util.NewText("PageHint", page,
                "Esc 关闭面板 · 右侧页签切换 · 基础属性已并入左栏（常驻显示）",
                13f, MutedColor, new Vector2(820f, 24f), new Vector2(0f, 404f), TextAlignmentOptions.Center);

            // ——— 三张实时列表：赐福 / 腐化词条 · 技能侵蚀 / 深渊突变 ———
            Color dividerColor = new Color(0.55f, 0.52f, 0.42f, 0.30f);
            T5Util.NewImage("Divider1", page, dividerColor, new Vector2(2f, 840f), new Vector2(-138f, 0f));
            T5Util.NewImage("Divider2", page, dividerColor, new Vector2(2f, 840f), new Vector2(138f, 0f));

            RectTransform blessingContainer;
            CharacterPanelRow blessingTemplate;
            TMP_Text blessingHeader;
            TMP_Text blessingEmpty;
            BuildCharacterListColumn(page, "BlessingColumn", "已接受赐福",
                "尚未接受赐福（战斗段落结束后的三选一）", new Vector2(-276f, 0f), DetailColumnWidth,
                out blessingContainer, out blessingTemplate, out blessingHeader, out blessingEmpty);

            RectTransform erosionContainer;
            CharacterPanelRow erosionTemplate;
            TMP_Text erosionHeader;
            TMP_Text erosionEmpty;
            BuildCharacterListColumn(page, "ErosionColumn", "腐化词条 · 技能侵蚀",
                "尚未发生技能侵蚀（腐化 30% / 60% 时触发）", new Vector2(0f, 0f), DetailColumnWidth,
                out erosionContainer, out erosionTemplate, out erosionHeader, out erosionEmpty);

            RectTransform mutationContainer;
            CharacterPanelRow mutationTemplate;
            TMP_Text mutationHeader;
            TMP_Text mutationEmpty;
            BuildCharacterListColumn(page, "MutationColumn", "深渊突变",
                "尚未触发深渊突变（腐化 85% 时三选一）", new Vector2(276f, 0f), DetailColumnWidth,
                out mutationContainer, out mutationTemplate, out mutationHeader, out mutationEmpty);

            CharacterPanelUI view = page.gameObject.AddComponent<CharacterPanelUI>();

            SerializedObject so = new SerializedObject(view);
            T5Util.SetObject(so, "attributesPage", page.gameObject);
            T5Util.SetObject(so, "pageHintText", pageHint);
            if (statValues != null)
            {
                T5Util.SetObject(so, "hpValueText", StatValueAt(statValues, 0));
                T5Util.SetObject(so, "attackValueText", StatValueAt(statValues, 1));
                T5Util.SetObject(so, "moveSpeedValueText", StatValueAt(statValues, 2));
                T5Util.SetObject(so, "cooldownValueText", StatValueAt(statValues, 3));
                T5Util.SetObject(so, "defenseValueText", StatValueAt(statValues, 4));
                T5Util.SetObject(so, "weightValueText", StatValueAt(statValues, 5));
            }

            T5Util.SetObject(so, "blessingContainer", blessingContainer);
            T5Util.SetObject(so, "blessingRowTemplate", blessingTemplate);
            T5Util.SetObject(so, "blessingHeaderText", blessingHeader);
            T5Util.SetObject(so, "blessingEmptyText", blessingEmpty);
            T5Util.SetObject(so, "erosionContainer", erosionContainer);
            T5Util.SetObject(so, "erosionRowTemplate", erosionTemplate);
            T5Util.SetObject(so, "erosionHeaderText", erosionHeader);
            T5Util.SetObject(so, "erosionEmptyText", erosionEmpty);
            T5Util.SetObject(so, "mutationContainer", mutationContainer);
            T5Util.SetObject(so, "mutationRowTemplate", mutationTemplate);
            T5Util.SetObject(so, "mutationHeaderText", mutationHeader);
            T5Util.SetObject(so, "mutationEmptyText", mutationEmpty);
            T5Util.SetObject(so, "affixPool",
                AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/ScriptableObjects/Corruption/CorruptionAffixPool.asset"));
            T5Util.SetBool(so, "autoRefreshWhileOpen", true);
            T5Util.SetFloat(so, "refreshIntervalSeconds", 0.15f);
            T5Util.SetColor(so, "rowNormalColor", new Color(1f, 1f, 1f, 0.06f));
            T5Util.SetColor(so, "rowHoverColor", new Color(1f, 1f, 1f, 0.17f));

            if (statRows != null)
            {
                SerializedProperty rowsProperty = so.FindProperty("statRows");
                if (rowsProperty != null)
                {
                    rowsProperty.arraySize = statRows.Length;
                    for (int i = 0; i < statRows.Length; i++)
                    {
                        rowsProperty.GetArrayElementAtIndex(i).objectReferenceValue = statRows[i];
                    }
                }
            }

            T5Util.Apply(so);
            return view;
        }

        private static TMP_Text StatValueAt(TMP_Text[] values, int index)
        {
            return values != null && index >= 0 && index < values.Length ? values[index] : null;
        }

        /// <summary>左栏 u1 的紧凑属性行：左侧色条 + 标题 / 明细 + 右侧数值（600×44，竖向等距 48）。</summary>
        private static CharacterPanelRow BuildCompactStatRow(Transform parent, string name, string title, Color accent,
            Vector2 position, out TMP_Text valueText)
        {
            Image background = T5Util.NewImage(name, parent, new Color(1f, 1f, 1f, 0.06f),
                new Vector2(600f, 44f), position, true);

            Image accentBar = T5Util.NewImage("Accent", background.rectTransform, accent,
                new Vector2(4f, 36f), new Vector2(-292f, 0f));
            TMP_Text titleText = T5Util.NewText("Title", background.rectTransform, title, 16f, TextColor,
                new Vector2(360f, 22f), new Vector2(-100f, 8f), TextAlignmentOptions.Left);
            TMP_Text detailText = T5Util.NewText("Detail", background.rectTransform, "—", 11f, MutedColor,
                new Vector2(360f, 18f), new Vector2(-100f, -10f), TextAlignmentOptions.Left);
            valueText = T5Util.NewText("Value", background.rectTransform, "—", 15f, TextColor,
                new Vector2(160f, 24f), new Vector2(212f, 0f), TextAlignmentOptions.Right);

            CharacterPanelRow row = background.gameObject.AddComponent<CharacterPanelRow>();
            SerializedObject so = new SerializedObject(row);
            T5Util.SetObject(so, "background", background);
            T5Util.SetObject(so, "accentBar", accentBar);
            T5Util.SetObject(so, "titleText", titleText);
            T5Util.SetObject(so, "detailText", detailText);
            T5Util.SetObject(so, "badgeText", valueText);
            T5Util.Apply(so);
            return row;
        }

        /// <summary>
        /// 角色详情页的单张列表列：表头 / VerticalLayoutGroup 容器 / 行模板 / 空态文案。
        /// 行模板常驻容器内但默认隐藏，CharacterPanelUI.EnsureRowCapacity 会以它为样板克隆。
        /// </summary>
        private static void BuildCharacterListColumn(Transform page, string name, string header, string emptyMessage,
            Vector2 position, float width, out RectTransform container, out CharacterPanelRow template,
            out TMP_Text headerText, out TMP_Text emptyText)
        {
            RectTransform column = T5Util.NewRect(name, page, new Vector2(width, 800f), position);

            headerText = T5Util.NewText(name + "HeaderText", column, header, 18f, TextColor,
                new Vector2(width, 24f), new Vector2(0f, 386f), TextAlignmentOptions.Left);

            container = T5Util.NewRect(name + "Container", column, new Vector2(width, 726f), new Vector2(0f, -5f));
            VerticalLayoutGroup layout = container.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(0, 0, 0, 0);
            layout.spacing = 6f;
            layout.childAlignment = TextAnchor.UpperLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            template = BuildCharacterRowTemplate(container, width);

            emptyText = T5Util.NewText(name + "EmptyText", column, emptyMessage, 13f, MutedColor,
                new Vector2(width - 20f, 90f), new Vector2(0f, -20f), TextAlignmentOptions.Top);
            emptyText.enableWordWrapping = true;
            emptyText.gameObject.SetActive(false);
        }

        /// <summary>三张列表共用的行模板：左侧色条 / 标题 / 明细 / 右侧徽标。</summary>
        private static CharacterPanelRow BuildCharacterRowTemplate(RectTransform container, float width)
        {
            Image background = T5Util.NewImage("RowTemplate", container, new Color(1f, 1f, 1f, 0.06f),
                new Vector2(width, 52f), Vector2.zero, true);

            Image accentBar = T5Util.NewImage("Accent", background.rectTransform, new Color(0.95f, 0.63f, 0.28f, 1f),
                new Vector2(4f, 44f), new Vector2(-(width * 0.5f - 4f), 0f));
            TMP_Text titleText = T5Util.NewText("Title", background.rectTransform, "标题", 15f, TextColor,
                new Vector2(width - 100f, 24f), new Vector2(-(width * 0.5f - 56f), 10f), TextAlignmentOptions.Left);
            TMP_Text detailText = T5Util.NewText("Detail", background.rectTransform, "说明", 12f, MutedColor,
                new Vector2(width - 100f, 20f), new Vector2(-(width * 0.5f - 56f), -11f), TextAlignmentOptions.Left);
            TMP_Text badgeText = T5Util.NewText("Badge", background.rectTransform, "—", 13f, TextColor,
                new Vector2(80f, 22f), new Vector2(width * 0.5f - 46f, 0f), TextAlignmentOptions.Right);

            CharacterPanelRow row = background.gameObject.AddComponent<CharacterPanelRow>();
            SerializedObject so = new SerializedObject(row);
            T5Util.SetObject(so, "background", background);
            T5Util.SetObject(so, "accentBar", accentBar);
            T5Util.SetObject(so, "titleText", titleText);
            T5Util.SetObject(so, "detailText", detailText);
            T5Util.SetObject(so, "badgeText", badgeText);
            T5Util.Apply(so);

            LayoutElement element = background.gameObject.AddComponent<LayoutElement>();
            element.preferredWidth = width;
            element.preferredHeight = 52f;

            background.gameObject.SetActive(false);
            return row;
        }

        private static LootPanelUI BuildLootPanel(Transform parent)
        {
            GameObject go = BuildFullscreenPanelRoot(LootPanelName, parent);

            // 三栏骨架：与背包页完全同构（u1 战利品列表 / u2 随身补给 / u3 主背包 + 负重）。
            RectTransform u1 = BuildColumn(go.transform, "LeftColumn", "Frame_square_512.png", U1Size, U1Position, "容器战利品");
            RectTransform u2 = BuildColumn(go.transform, "QuickColumn", "Frame_square_256_vert.png", U2Size, U2Position, "随身补给");
            RectTransform u3 = BuildColumn(go.transform, "BackpackColumn", "Frame_square_768.png", U3Size, U3Position, "主背包");

            TextMeshProUGUI title = T5Util.NewText("Title", go.transform, "搜刮", 30f, TextColor,
                new Vector2(600f, 40f), new Vector2(0f, 500f));
            Button close = BuildCloseButton(go.transform, "XSmallIconButton", new Vector2(884f, 500f));

            // ——— 左栏 u1：战利品堆列表 + 全部取走 + 禁拾提示 ———
            T5Util.NewText("SourceHint", u1, "逐堆点击 取 按钮，或一键 全部取走；格位 / 负重不足时请先在右栏丢弃旧物。",
                13f, MutedColor, new Vector2(600f, 40f), new Vector2(0f, 300f), TextAlignmentOptions.TopLeft).enableWordWrapping = true;

            RectTransform leftContent = T5Util.NewRect("LeftContent", u1, new Vector2(600f, 560f), new Vector2(0f, 20f));
            VerticalLayoutGroup layout = leftContent.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 8f;
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.childControlWidth = false;
            layout.childControlHeight = false;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;

            TextMeshProUGUI emptyLeft = T5Util.NewText("EmptyLeftText", u1, "容器已空。", 18f, MutedColor,
                new Vector2(520f, 40f), new Vector2(0f, 20f));

            Button takeAll = BuildSpriteButton(u1, "TakeAllButton", "全部取走", "1_orange_button.png",
                new Vector2(220f, 46f), new Vector2(0f, -320f), 18f);

            TextMeshProUGUI message = T5Util.NewText("MessageText", u1, string.Empty, 15f, new Color(1f, 0.86f, 0.4f),
                new Vector2(600f, 76f), new Vector2(0f, -392f), TextAlignmentOptions.TopLeft);
            message.enableWordWrapping = true;

            // ——— 中栏 u2：随身补给槽 + 下方安全格（与背包页同构，#8）———
            RectTransform safeContainer;
            RectTransform safePocketColumn;
            RectTransform quickContainer = BuildQuickSlotColumn(u2, out safeContainer, out safePocketColumn);

            // ——— 右栏 u3：主背包网格 + 底部负重 ———
            GameObject backpackPage;
            InventoryGridView grid;
            TextMeshProUGUI weight;
            TextMeshProUGUI overweight;
            TextMeshProUGUI hint;
            BuildBackpackPage(u3, out backpackPage, out grid, out weight, out overweight, out hint, out GameObject moveNote);

            // 搜刮页与背包页同构：安全格同样挂网格子树、视觉留在中栏。
            AttachSafePocketToGrid(grid, safePocketColumn);

            SerializedObject gridSo = new SerializedObject(grid);
            T5Util.SetObject(gridSo, "quickSlotContainer", quickContainer);
            T5Util.SetObject(gridSo, "safeSlotContainer", safeContainer);
            T5Util.SetObject(gridSo, "weightText", weight);
            T5Util.SetObject(gridSo, "overweightWarningText", overweight);
            T5Util.SetObject(gridSo, "hintText", hint);
            T5Util.Apply(gridSo);

            LootPanelUI panel = go.AddComponent<LootPanelUI>();
            SerializedObject so = new SerializedObject(panel);
            T5Util.SetObject(so, "leftContent", leftContent);
            T5Util.SetObject(so, "entryPrefab", AssetDatabase.LoadAssetAtPath<GameObject>(T5AssetBuilder.PrefabRoot + "/UI/LootEntry.prefab").GetComponent<LootEntryUI>());
            T5Util.SetObject(so, "titleText", title);
            T5Util.SetObject(so, "emptyLeftText", emptyLeft);
            T5Util.SetObject(so, "takeAllButton", takeAll);
            T5Util.SetObject(so, "inventoryGrid", grid);
            T5Util.SetObject(so, "closeButton", close);
            T5Util.SetObject(so, "messageText", message);
            T5Util.SetColor(so, "messageColor", new Color(1f, 0.86f, 0.4f));
            T5Util.SetColor(so, "warningColor", new Color(1f, 0.32f, 0.28f));
            T5Util.SetBool(so, "pauseBattleInputWhenOpen", true);
            T5Util.SetBool(so, "closeWhenDepleted", true);
            T5Util.Apply(so);

            T5Util.Log("built loot panel: " + LootPanelName + " moveNote=" + (moveNote != null));
            go.SetActive(false);
            return panel;
        }

        /// <summary>面板根：全屏半透明遮罩（拦截点击，避免穿透到战斗）+ CanvasGroup（UIPanel 必需）。</summary>
        private static GameObject BuildFullscreenPanelRoot(string name, Transform parent)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasGroup), typeof(Image));
            go.transform.SetParent(parent, false);
            Stretch((RectTransform)go.transform);

            Image bg = go.GetComponent<Image>();
            bg.color = new Color(0f, 0f, 0f, 0.62f);
            bg.raycastTarget = true;

            CanvasGroup group = go.GetComponent<CanvasGroup>();
            group.interactable = true;
            group.blocksRaycasts = true;
            return go;
        }

        /// <summary>一栏：深色底 + 九宫格框体 + 顶部标题条，返回框体 RectTransform（子节点以它为中心锚点）。</summary>
        private static RectTransform BuildColumn(Transform parent, string name, string frameSprite, Vector2 size, Vector2 position, string header)
        {
            T5Util.NewImage(name + "Fill", parent, new Color(0.06f, 0.065f, 0.09f, 0.98f), size, position);

            Image frame = T5Util.NewImage(name, parent, Color.white, size, position);
            T5NineSlice.ApplySliced(frame, frameSprite);
            RectTransform rect = frame.rectTransform;

            float headerWidth = Mathf.Min(size.x - 60f, 340f);
            Image bar = T5Util.NewImage(name + "Header", rect, Color.white, new Vector2(headerWidth, 34f),
                new Vector2(0f, size.y * 0.5f - 32f));
            T5NineSlice.ApplySliced(bar, "Title_frame_0m.png");
            float headerFont = headerWidth < 160f ? 15f : 20f;
            T5Util.NewText(name + "HeaderText", bar.rectTransform, header, headerFont, TextColor,
                new Vector2(headerWidth - 12f, 30f), Vector2.zero);

            return rect;
        }

        private static void BuildDivider(Transform parent, string name, Vector2 size, Vector2 position)
        {
            T5Util.NewImage(name, parent, new Color(0.55f, 0.52f, 0.42f, 0.55f), size, position);
        }

        /// <summary>右上角关闭按钮（图标用 1_exit_s，底板用 1_orange_button_xs 九宫格）。</summary>
        private static Button BuildCloseButton(Transform parent, string name, Vector2 position)
        {
            Image bg = T5Util.NewImage(name, parent, Color.white, new Vector2(44f, 44f), position, true);
            T5NineSlice.ApplySliced(bg, "1_orange_button_xs.png");

            Button button = bg.gameObject.AddComponent<Button>();
            button.targetGraphic = bg;

            Image icon = T5Util.NewImage("Icon", bg.rectTransform, Color.white, new Vector2(20f, 20f), Vector2.zero);
            T5NineSlice.ApplySimple(icon, "1_exit_s.png", true);
            return button;
        }

        /// <summary>右轨页签按钮：169×85，正常态 Shop_tab，选中态叠一层 Shop_tab_picked。</summary>
        private static Button BuildTabButton(Transform parent, string name, string label, Vector2 position,
            out Image highlight, out TextMeshProUGUI labelText)
        {
            Image bg = T5Util.NewImage(name, parent, Color.white, UTabSize, position, true);
            T5NineSlice.ApplySliced(bg, "Shop_tab.png");

            Button button = bg.gameObject.AddComponent<Button>();
            button.targetGraphic = bg;

            highlight = T5Util.NewImage("Highlight", bg.rectTransform, Color.white, UTabSize, Vector2.zero);
            T5NineSlice.ApplySliced(highlight, "Shop_tab_picked.png");
            highlight.enabled = false;

            labelText = T5Util.NewText("Label", bg.rectTransform, label, 22f, TextColor, new Vector2(150f, 70f), Vector2.zero);
            return button;
        }

        /// <summary>带贴图底板的按钮（按钮贴图 + 居中文字）。</summary>
        private static Button BuildSpriteButton(Transform parent, string name, string label, string spriteFile,
            Vector2 size, Vector2 position, float fontSize)
        {
            Image bg = T5Util.NewImage(name, parent, Color.white, size, position, true);
            T5NineSlice.ApplySliced(bg, spriteFile);

            Button button = bg.gameObject.AddComponent<Button>();
            button.targetGraphic = bg;
            T5Util.NewText("Label", bg.rectTransform, label, fontSize, TextColor, new Vector2(size.x - 16f, size.y - 6f), Vector2.zero);
            return button;
        }

        /// <summary>
        /// 中栏 u2：随身补给槽 + 正下方的贴身安全格。
        /// 槽位容器居中（Demo 只有 1 格），第 2 列格子预留但隐藏；安全格容器通过 out 参数交给 InventoryGridView.safeSlotContainer。
        /// 注意：quickSlotContainer 的父级必须继续叫 QuickSlotColumn（探针 ui.inv.quickSlotReserved 校验），
        /// 所以安全格另建 SafePocketColumn 兄弟节点，不改变稳定槽的父级。
        /// SafePocketColumn 先按 u2 坐标搭好，构建完背包网格后再由 <see cref="AttachSafePocketToGrid"/> 挂到网格下。
        /// </summary>
        private static RectTransform BuildQuickSlotColumn(RectTransform column, out RectTransform safeSlotContainer,
            out RectTransform safePocketColumn)
        {
            RectTransform columnArea = T5Util.NewRect("QuickSlotColumn", column, new Vector2(132f, 66f), new Vector2(0f, 336f));

            RectTransform container = T5Util.NewRect("QuickSlotContainer", columnArea, new Vector2(62f, 62f), Vector2.zero);

            // 预留的第 2 列：当前配置 quickSlotCount = 1，所以隐藏；将来配置 2 格时把容器改为 -34/34 排列即可。
            RectTransform reserved = T5Util.NewRect("QuickSlotReserved2", columnArea, new Vector2(62f, 62f), Vector2.zero);
            Image reservedFrame = reserved.gameObject.AddComponent<Image>();
            reservedFrame.color = new Color(0.32f, 0.32f, 0.40f, 0.65f);
            reservedFrame.raycastTarget = false;
            reserved.gameObject.SetActive(false);

            T5Util.NewText("QuickSlotKeyHint", column, "[R] 使用", 15f, TextColor, new Vector2(150f, 22f), new Vector2(0f, 286f));
            T5Util.NewText("QuickSlotNote", column, "仅可放占 1 格的消耗品。", 12f, MutedColor,
                new Vector2(132f, 40f), new Vector2(0f, 252f), TextAlignmentOptions.Top).enableWordWrapping = true;

            BuildDivider(column, "QuickDivider", new Vector2(120f, 2f), new Vector2(0f, 226f));

            // ——— 安全格（#8）：竖排两格，金框标识，紧跟在随身药品槽正下方 ———
            RectTransform safeArea = T5Util.NewRect("SafePocketColumn", column, new Vector2(116f, 250f), new Vector2(0f, 78f));
            safePocketColumn = safeArea;
            Image safeFrame = T5Util.NewImage("SafePocketFrame", safeArea, Color.white, new Vector2(116f, 250f), Vector2.zero);
            T5NineSlice.ApplySliced(safeFrame, "Inventory_gold_frame.png");
            T5Util.NewText("SafePocketTitle", safeArea, "安全格 ×2", 14f, new Color(1f, 0.86f, 0.42f),
                new Vector2(106f, 22f), new Vector2(0f, 106f));
            safeSlotContainer = T5Util.NewRect("SafePocketContainer", safeArea, new Vector2(84f, 168f), new Vector2(0f, -6f));
            GridLayoutGroup safeLayout = safeSlotContainer.gameObject.AddComponent<GridLayoutGroup>();
            safeLayout.cellSize = new Vector2(76f, 76f);
            safeLayout.spacing = new Vector2(0f, 10f);
            safeLayout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            safeLayout.constraintCount = 1;
            safeLayout.childAlignment = TextAnchor.MiddleCenter;
            safeLayout.startCorner = GridLayoutGroup.Corner.UpperLeft;
            safeLayout.startAxis = GridLayoutGroup.Axis.Vertical;

            T5Util.NewText("SafePocketNote", safeArea, "快速撤离只保留这两格", 11f, new Color(1f, 0.86f, 0.42f),
                new Vector2(106f, 30f), new Vector2(0f, -112f), TextAlignmentOptions.Top).enableWordWrapping = true;

            BuildDivider(column, "SafeDivider", new Vector2(120f, 2f), new Vector2(0f, -62f));
            T5Util.NewText("QuickRuleCaption", column, "随身槽规则", 13f, TextColor, new Vector2(132f, 20f), new Vector2(0f, -92f));
            T5Util.NewText("QuickSlotRule", column, "仅可放占 1 格的消耗品。\n负重满 100% 无法拾取。", 12f, MutedColor,
                new Vector2(132f, 60f), new Vector2(0f, -142f), TextAlignmentOptions.Top).enableWordWrapping = true;

            BuildDivider(column, "EscapeDivider", new Vector2(120f, 2f), new Vector2(0f, -206f));
            T5Util.NewText("EscapeCaption", column, "撤离规则", 13f, TextColor, new Vector2(132f, 20f), new Vector2(0f, -238f));
            T5Util.NewText("EscapeRule", column, "常规撤离：全部带出（含随身槽）。\n快速撤离：只保留安全格内物品。\n金框 = 安全格，可拖拽整理。",
                12f, MutedColor, new Vector2(132f, 120f), new Vector2(0f, -316f), TextAlignmentOptions.Top).enableWordWrapping = true;

            return container;
        }

        /// <summary>
        /// 把中栏安全格整体挂到背包网格下，同时保持它在中栏 u2 随身药品槽正下方的视觉位置。
        /// 为什么要挂到网格下：T5PlayModeProbe 的 ui.extensionCell / drop.worldItem 用
        /// grid.GetComponentsInChildren&lt;InventorySlotUI&gt;(true) 统计格位，安全格视图必须留在网格子树内，
        /// 否则「重物占 0/1 两格」时的扩展格会统计不到（extCount = 0）。
        /// 平移量由锁定的三栏坐标推得，三栏位置由探针 ui.inv.threeColumns 校验，因此不会漂移：
        /// 网格中心在面板坐标 = U3Position + BackpackPage(0,10) + InventoryGrid(0,199) = (445.5,209)；
        /// 安全格中心在面板坐标 = U2Position + (0,78) = (0,78)；偏移 = (-445.5,-131)。
        /// 三栏都没有 Mask/RectMask2D，子物体越界不会被裁剪，所以视觉上仍显示在中栏。
        /// </summary>
        private static void AttachSafePocketToGrid(InventoryGridView grid, RectTransform safePocketColumn)
        {
            if (grid == null || safePocketColumn == null)
                return;

            RectTransform gridRect = grid.transform as RectTransform;
            if (gridRect == null)
                return;

            const float pageOffsetY = 10f;   // BuildBackpackPage：BackpackPage 在栏内的位置
            const float gridOffsetY = 199f;  // BuildBackpackPage：InventoryGrid 在页面内的位置（3×3 网格居中）
            const float safeCenterY = 78f;   // BuildQuickSlotColumn：SafePocketColumn 在 u2 内的位置（竖向两格）

            Vector2 gridCenterInPanel = new Vector2(U3Position.x, U3Position.y + pageOffsetY + gridOffsetY);
            Vector2 safeCenterInPanel = new Vector2(U2Position.x, U2Position.y + safeCenterY);

            safePocketColumn.SetParent(gridRect, false);
            safePocketColumn.anchoredPosition = safeCenterInPanel - gridCenterInPanel;
            // 设为第一个子节点：GetComponentsInChildren 的遍历顺序就回到「索引 0、1 的安全格 → 2..10 的普通格」，
            // 与探针按 _grid 取第一个有物品格位（drop.worldItem）的旧行为保持一致。
            safePocketColumn.SetAsFirstSibling();
        }

        /// <summary>右栏 u3：主背包页（网格 + 底部总重量 / 负重预警 / 提示）。</summary>
        private static void BuildBackpackPage(RectTransform column, out GameObject pageRoot, out InventoryGridView grid,
            out TextMeshProUGUI weightText, out TextMeshProUGUI overweightWarning, out TextMeshProUGUI hintText,
            out GameObject moveNote)
        {
            RectTransform page = T5Util.NewRect("BackpackPage", column, new Vector2(640f, 790f), new Vector2(0f, 10f));
            pageRoot = page.gameObject;

            GameObject gridGo;
            grid = BuildInventoryGrid(page, "InventoryGrid", new Vector2(0f, 199f), new Vector2(332f, 332f),
                new Vector2(104f, 104f), new Vector2(10f, 10f), out gridGo);

            BuildDivider(page, "WeightDivider", new Vector2(560f, 3f), new Vector2(0f, 20f));

            weightText = T5Util.NewText("WeightText", page, "占格：0/11 · 总重量：0/10（0%）", 19f, TextColor,
                new Vector2(600f, 28f), new Vector2(0f, -20f), TextAlignmentOptions.Left);
            overweightWarning = T5Util.NewText("OverweightWarning", page, string.Empty, 15f, new Color(1f, 0.32f, 0.28f),
                new Vector2(600f, 60f), new Vector2(0f, -70f), TextAlignmentOptions.TopLeft);
            overweightWarning.enableWordWrapping = true;
            hintText = T5Util.NewText("HintText", page, string.Empty, 14f, new Color(1f, 0.86f, 0.4f),
                new Vector2(600f, 26f), new Vector2(0f, -140f));

            RectTransform note = T5Util.NewRect("MoveNote", page, new Vector2(600f, 24f), new Vector2(0f, -190f));
            T5Util.NewText("MoveNoteText", note, "拖拽换个位置 · 右键丢弃 · 中栏金框 = 安全格（撤离保留）", 14f, MutedColor,
                new Vector2(600f, 24f), Vector2.zero);
            moveNote = note.gameObject;

            BuildDivider(page, "BottomDivider", new Vector2(560f, 3f), new Vector2(0f, -240f));
            T5Util.NewText("SafeRuleNote", page, "负重 > 70% 移速下降并预警；100% 时禁止拾取，需丢弃旧物腾出格位与负重。",
                13f, MutedColor, new Vector2(600f, 60f), new Vector2(0f, -290f), TextAlignmentOptions.TopLeft).enableWordWrapping = true;
        }

        /// <summary>
        /// 主背包网格：3 列 GridLayoutGroup + 槽位预制体。
        /// 安全格已移到中栏（u2），这里只排普通格（11 格容量 → 9 个普通格，3×3 满排）。
        /// 3 列约束由探针 ui.inv.grid3col 锁定，不要改成 2×2 或其他列数。
        /// </summary>
        private static InventoryGridView BuildInventoryGrid(Transform parent, string name, Vector2 position,
            Vector2 containerSize, Vector2 cellSize, Vector2 spacing, out GameObject gridGo)
        {
            gridGo = new GameObject(name, typeof(RectTransform));
            gridGo.transform.SetParent(parent, false);
            RectTransform rt = (RectTransform)gridGo.transform;
            rt.sizeDelta = containerSize;
            rt.anchoredPosition = position;
            InventoryGridView grid = gridGo.AddComponent<InventoryGridView>();

            RectTransform slotContainer = T5Util.NewRect("SlotContainer", gridGo.transform, containerSize, Vector2.zero);
            GridLayoutGroup layout = slotContainer.gameObject.AddComponent<GridLayoutGroup>();
            layout.cellSize = cellSize;
            layout.spacing = spacing;
            layout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            layout.constraintCount = 3;
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.startCorner = GridLayoutGroup.Corner.UpperLeft;
            layout.startAxis = GridLayoutGroup.Axis.Horizontal;

            GameObject slotPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(T5AssetBuilder.PrefabRoot + "/UI/InventorySlot.prefab");
            InventorySlotUI slot = slotPrefab != null ? slotPrefab.GetComponent<InventorySlotUI>() : null;

            SerializedObject so = new SerializedObject(grid);
            T5Util.SetObject(so, "slotContainer", slotContainer);
            T5Util.SetObject(so, "slotPrefab", slot);
            T5Util.SetObject(so, "quickSlotPrefab", slot);
            T5Util.Apply(so);
            return grid;
        }

        /// <summary>
        /// 局内技能树页（M5 重制）：1172×870 @ x=205，1132×520 遮罩视口 + 1660×1056 可拖动画布，
        /// 铺设 20 节点真树与 26 条由前置派生（端口 + 拐点）的连线；下方为节点详情、学习加点与 Q/E 装配区。
        /// 数据唯一来源为 <see cref="SkillTreeCatalog"/>。
        /// </summary>
        private static SkillTreePlaceholderUI BuildSkillTreePage(RectTransform parent)
        {
            RectTransform page = T5Util.NewRect("SkillTreePage", parent, TreePageSize, TreePagePosition);
            T5Util.NewImage("Backdrop", page, PanelColor, TreePageSize, Vector2.zero, true);
            // 页面级兜底遮罩：任何子元素越出 1172×870 页面边界都会被裁掉（配合视口遮罩双保险）。
            page.gameObject.AddComponent<RectMask2D>();
            SkillTreePlaceholderUI tree = page.gameObject.AddComponent<SkillTreePlaceholderUI>();

            // ── 顶部标题与进度 ────────────────────────────────────────────────
            TextMeshProUGUI title = T5Util.NewText("Title", page, "技能树 · 永久成长", 24f, TextColor,
                new Vector2(460f, 34f), new Vector2(-350f, 404f), TextAlignmentOptions.Left);
            TextMeshProUGUI points = T5Util.NewText("PointsText", page, SkillTreePlaceholderUI.PointsPrefix + "0", 17f,
                new Color(1f, 0.86f, 0.4f), new Vector2(460f, 26f), new Vector2(-340f, 372f), TextAlignmentOptions.Left);
            TextMeshProUGUI exp = T5Util.NewText("ExpText", page, "击杀进度：--/30", 17f, MutedColor,
                new Vector2(460f, 26f), new Vector2(335f, 372f), TextAlignmentOptions.Right);
            TextMeshProUGUI summary = T5Util.NewText("SummaryText", page, "已解锁节点：0/20", 15f, MutedColor,
                new Vector2(1000f, 22f), new Vector2(-66f, 345f), TextAlignmentOptions.Left);
            Button reset = BuildSpriteButton(page, "ResetViewButton", "重置视图", "1_gray_button_s.png",
                new Vector2(130f, 34f), new Vector2(505f, 404f), 14f);
            TextMeshProUGUI resetLabel = reset.transform.Find("Label") != null
                ? reset.transform.Find("Label").GetComponent<TextMeshProUGUI>()
                : null;

            // ── 遮罩视口 + 可拖动画布（P1-A：1132×520 @ 0,66；内容 1660×1056）──
            RectTransform viewport = T5Util.NewRect("TreeViewport", page, TreeViewportSize, TreeViewportPosition);
            Image viewportBackground = viewport.gameObject.AddComponent<Image>();
            viewportBackground.color = new Color(0.035f, 0.038f, 0.055f, 0.92f);
            viewportBackground.raycastTarget = true;
            viewport.gameObject.AddComponent<RectMask2D>();

            RectTransform content = T5Util.NewRect("TreeContent", viewport, SkillTreePlaceholderUI.DefaultCanvasContentSize, Vector2.zero);
            SetTopLeft(content);
            content.anchoredPosition = Vector2.zero;

            // 分支色带（最底层，5% alpha，不挡射线）。
            BuildTreeBand(content, "BranchBand_Sword", SkillTreePlaceholderUI.SwordBranchColor,
                new Vector2(414f, 690f), new Vector2(632f, 468f));
            BuildTreeBand(content, "BranchBand_Shield", SkillTreePlaceholderUI.ShieldBranchColor,
                new Vector2(830f, 336f), new Vector2(632f, 480f));
            BuildTreeBand(content, "BranchBand_Holy", SkillTreePlaceholderUI.HolyBranchColor,
                new Vector2(1246f, 690f), new Vector2(632f, 468f));

            BuildTreeBandLabel(content, "剑术", new Vector2(310f, 565f), SkillTreePlaceholderUI.SwordBranchColor);
            BuildTreeBandLabel(content, "圣光", new Vector2(1350f, 565f), SkillTreePlaceholderUI.HolyBranchColor);
            BuildTreeBandLabel(content, "盾卫", new Vector2(470f, 316f), SkillTreePlaceholderUI.ShieldBranchColor);
            // 盾卫标题条引线：从标题条右缘引到色带左缘。
            Image shieldLeader = T5Util.NewImage("ShieldBannerLeader", content,
                new Color(0.431f, 0.498f, 0.580f, 0.45f), new Vector2(96f, 2f), Vector2.zero);
            SetTopLeftPosition(shieldLeader.rectTransform, new Vector2(566f, 316f));

            // 连线层先建（垫底），节点层后建（压在连线上）。
            RectTransform edgeRoot = T5Util.NewRect("EdgesRoot", content, SkillTreePlaceholderUI.DefaultCanvasContentSize, Vector2.zero);
            SetTopLeft(edgeRoot);
            edgeRoot.anchoredPosition = Vector2.zero;

            IReadOnlyList<SkillTreeEdgeDefinition> edgeDefinitions = SkillTreeCatalog.Edges;
            int edgeCount = edgeDefinitions.Count;
            Image[] edgeImages = new Image[edgeCount];
            RectTransform[] linkGroups = new RectTransform[edgeCount];
            for (int i = 0; i < edgeCount; i++)
            {
                RectTransform group;
                Image first;
                BuildTreeEdge(edgeRoot, i, edgeDefinitions[i], out group, out first);
                linkGroups[i] = group;
                edgeImages[i] = first;
            }

            RectTransform nodeRoot = T5Util.NewRect("NodesRoot", content, SkillTreePlaceholderUI.DefaultCanvasContentSize, Vector2.zero);
            SetTopLeft(nodeRoot);
            nodeRoot.anchoredPosition = Vector2.zero;

            IReadOnlyList<SkillTreeNodeDefinition> nodeDefinitions = SkillTreeCatalog.Nodes;
            int nodeCount = nodeDefinitions.Count;
            Button[] nodeButtons = new Button[nodeCount];
            TextMeshProUGUI[] nodeLabels = new TextMeshProUGUI[nodeCount];
            Image[] nodeHighlights = new Image[nodeCount];
            Image[] nodeBackgrounds = new Image[nodeCount];
            Image[] nodeBorders = new Image[nodeCount];
            TextMeshProUGUI[] nodeStateLabels = new TextMeshProUGUI[nodeCount];
            for (int i = 0; i < nodeCount; i++)
            {
                nodeButtons[i] = BuildSkillTreeNode(nodeRoot, nodeDefinitions[i], out nodeLabels[i],
                    out nodeHighlights[i], out nodeBackgrounds[i], out nodeBorders[i], out nodeStateLabels[i]);
            }

            BuildTreeLegend(viewport);

            // ── 详情区（1132 宽，与视口对齐；不再画分隔线，避免读成残留连线）────

            Image detail = T5Util.NewImage("DetailPanel", page, Color.white, new Vector2(1132f, 222f), new Vector2(0f, -312f));
            T5NineSlice.ApplySliced(detail, "Frame_square_512.png");
            detail.raycastTarget = false;

            Image detailHeader = T5Util.NewImage("DetailHeader", page, Color.white, new Vector2(200f, 26f), new Vector2(-450f, -214f));
            T5NineSlice.ApplySliced(detailHeader, "Title_frame_0m.png");
            T5Util.NewText("Label", detailHeader.rectTransform, "节点详情", 14f, TextColor, new Vector2(188f, 22f), Vector2.zero);

            TextMeshProUGUI descTitle = T5Util.NewText("DescriptionTitleText", page, "圣盾使 · 乔安娜", 22f,
                SkillTreePlaceholderUI.UnlockedFillColor, new Vector2(640f, 30f), new Vector2(-230f, -246f), TextAlignmentOptions.Left);
            TextMeshProUGUI descMeta = T5Util.NewText("DescriptionMetaText", page, "分支：核心", 15f, MutedColor,
                new Vector2(640f, 22f), new Vector2(-230f, -274f), TextAlignmentOptions.Left);
            TextMeshProUGUI descText = T5Util.NewText("DescriptionText", page, string.Empty, 14f, TextColor,
                new Vector2(640f, 56f), new Vector2(-230f, -318f), TextAlignmentOptions.TopLeft);
            descText.enableWordWrapping = true;
            TextMeshProUGUI notice = T5Util.NewText("NoticeText", page, SkillTreePlaceholderUI.PlaceholderNotice, 13f, MutedColor,
                new Vector2(1100f, 22f), new Vector2(0f, -408f), TextAlignmentOptions.Center);

            Button addPoint = BuildSpriteButton(page, "AddPointButton", "学习并加点", "1_orange_button.png",
                new Vector2(200f, 42f), new Vector2(455f, -234f), 17f);
            TextMeshProUGUI addPointLabel = addPoint.transform.Find("Label") != null
                ? addPoint.transform.Find("Label").GetComponent<TextMeshProUGUI>()
                : null;

            Button equipQ = BuildSpriteButton(page, "EquipQButton", "装配到 Q 槽", "1_blue_button_s.png",
                new Vector2(200f, 36f), new Vector2(455f, -286f), 15f);
            TextMeshProUGUI equipQLabel = equipQ.transform.Find("Label") != null
                ? equipQ.transform.Find("Label").GetComponent<TextMeshProUGUI>()
                : null;
            Button equipE = BuildSpriteButton(page, "EquipEButton", "装配到 E 槽", "1_blue_button_s.png",
                new Vector2(200f, 36f), new Vector2(455f, -330f), 15f);
            TextMeshProUGUI equipELabel = equipE.transform.Find("Label") != null
                ? equipE.transform.Find("Label").GetComponent<TextMeshProUGUI>()
                : null;
            TextMeshProUGUI detailStatus = T5Util.NewText("DetailStatusText", page, string.Empty, 13f, MutedColor,
                new Vector2(1100f, 22f), new Vector2(0f, -382f), TextAlignmentOptions.Center);

            TextMeshProUGUI pointsHint = T5Util.NewText("PointsHintText", page,
                "可用技能点：0  击杀进度：0/" + Mathf.Max(1, SkillTreeCatalog.ExpPerSkillPoint),
                12f, MutedColor, new Vector2(640f, 20f), new Vector2(-230f, -358f), TextAlignmentOptions.Left);

            // ── 序列化绑定 ──────────────────────────────────────────────────
            SerializedObject so = new SerializedObject(tree);
            T5Util.SetObject(so, "titleText", title);
            T5Util.SetObject(so, "pointsText", points);
            T5Util.SetObject(so, "expText", exp);
            T5Util.SetObject(so, "summaryText", summary);
            T5Util.SetObject(so, "canvasContent", content);
            T5Util.SetObject(so, "resetViewButton", reset);
            T5Util.SetObject(so, "resetViewLabel", resetLabel);
            SetObjectArray(so, "nodeButtons", nodeButtons);
            SetObjectArray(so, "nodeLabels", nodeLabels);
            SetObjectArray(so, "nodeHighlights", nodeHighlights);
            SetObjectArray(so, "nodeBackgrounds", nodeBackgrounds);
            SetObjectArray(so, "nodeBorders", nodeBorders);
            SetObjectArray(so, "nodeStateLabels", nodeStateLabels);
            SetObjectArray(so, "nodeLinkGroups", linkGroups);
            SetObjectArray(so, "edgeImages", edgeImages);
            T5Util.SetObject(so, "descriptionTitleText", descTitle);
            T5Util.SetObject(so, "descriptionMetaText", descMeta);
            T5Util.SetObject(so, "descriptionText", descText);
            T5Util.SetObject(so, "noticeText", notice);
            T5Util.SetObject(so, "addPointButton", addPoint);
            T5Util.SetObject(so, "addPointLabel", addPointLabel);
            T5Util.SetObject(so, "equipQButton", equipQ);
            T5Util.SetObject(so, "equipQLabel", equipQLabel);
            T5Util.SetObject(so, "equipEButton", equipE);
            T5Util.SetObject(so, "equipELabel", equipELabel);
            T5Util.SetObject(so, "detailStatusText", detailStatus);
            T5Util.SetObject(so, "pointsHintText", pointsHint);
            T5Util.Apply(so);

            page.gameObject.SetActive(false);
            return tree;
        }

        // ───────────────────── 技能树几何（M5 端口 + 拐点 / 色带 / 图例） ─────────────────────

        private struct TreeEdgeRoute
        {
            public Vector2 From;
            public Vector2 To;
            public Vector2[] Bends;

            public TreeEdgeRoute(Vector2 from, Vector2 to, Vector2[] bends)
            {
                From = from;
                To = to;
                Bends = bends ?? new Vector2[0];
            }
        }

        /// <summary>对齐 RectTransform 左上角：内容区坐标统一以 (0,1) 为原点。</summary>
        private static void SetTopLeft(RectTransform rect)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
        }

        /// <summary>把「内容区左上角为原点」的坐标写到元素上（元素 pivot 取中心）。</summary>
        private static void SetTopLeftPosition(RectTransform rect, Vector2 contentPosition)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = new Vector2(contentPosition.x, -contentPosition.y);
        }

        private static void BuildTreeBand(RectTransform parent, string name, Color color, Vector2 center, Vector2 size)
        {
            Image band = T5Util.NewImage(name, parent, new Color(color.r, color.g, color.b, 0.05f), size, Vector2.zero, false);
            SetTopLeftPosition(band.rectTransform, center);
            band.raycastTarget = false;
        }

        private static void BuildTreeBandLabel(RectTransform parent, string label, Vector2 center, Color color)
        {
            Image background = T5Util.NewImage("BranchBanner_" + label, parent,
                new Color(0.03f, 0.035f, 0.05f, 0.62f), new Vector2(104f, 26f), Vector2.zero, false);
            SetTopLeftPosition(background.rectTransform, center);
            background.raycastTarget = false;
            T5Util.NewText("Text", background.rectTransform, label, 20f, color, new Vector2(100f, 24f), Vector2.zero);
        }

        /// <summary>视口左下角图例：单行紧凑排布，位于最低一排卡片下方，不遮节点。</summary>
        private static void BuildTreeLegend(RectTransform viewport)
        {
            Image background = T5Util.NewImage("TreeLegend", viewport,
                new Color(0.02f, 0.025f, 0.04f, 0.78f), new Vector2(340f, 24f), Vector2.zero, false);
            RectTransform rect = background.rectTransform;
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(0f, 0f);
            rect.pivot = new Vector2(0f, 0f);
            rect.anchoredPosition = new Vector2(12f, 1f);
            background.raycastTarget = false;

            BuildLegendRow(rect, "已解锁", SkillTreePlaceholderUI.UnlockedFillColor, -160f, false, 52f);
            BuildLegendRow(rect, "可加点", SkillTreePlaceholderUI.EdgeUnlockableColor, -80f, false, 52f);
            BuildLegendRow(rect, "锁定", SkillTreePlaceholderUI.EdgeLockedColor, 4f, false, 52f);
            BuildLegendRow(rect, "占位（虚线）", SkillTreePlaceholderUI.EdgePlaceholderColor, 88f, true, 90f);
        }

        private static void BuildLegendRow(RectTransform parent, string label, Color color, float x, bool dashed, float textWidth)
        {
            if (dashed)
            {
                for (int i = 0; i < 4; i++)
                {
                    T5Util.NewImage("LegendDash", parent, color, new Vector2(4f, 2f),
                        new Vector2(x - 8f + i * 7f, 0f), false);
                }
            }
            else
            {
                T5Util.NewImage("LegendLine", parent, color, new Vector2(14f, 3f),
                    new Vector2(x - 8f, 0f), false);
            }

            TextMeshProUGUI text = T5Util.NewText("LegendText", parent, label, 12.5f, new Color(0.78f, 0.80f, 0.86f),
                new Vector2(textWidth, 20f), new Vector2(x + 20f, 0f), TextAlignmentOptions.Left);
            text.raycastTarget = false;
        }

        /// <summary>§6 端口/拐点路由表（键为 from|to），与设计稿逐条对应。</summary>
        private static readonly Dictionary<string, TreeEdgeRoute> TreeEdgeRoutes = BuildTreeEdgeRoutes();

        private static TreeEdgeRoute Route(Vector2 from, Vector2 to, params Vector2[] bends)
        {
            return new TreeEdgeRoute(from, to, bends);
        }

        private static Dictionary<string, TreeEdgeRoute> BuildTreeEdgeRoutes()
        {
            return new Dictionary<string, TreeEdgeRoute>
            {
                { "u0|u3", Route(new Vector2(764f, 516f), new Vector2(414f, 600f), new Vector2(414f, 516f)) },
                { "u0|u4", Route(new Vector2(896f, 516f), new Vector2(1246f, 600f), new Vector2(1246f, 516f)) },
                { "u3|u7", Route(new Vector2(326f, 640f), new Vector2(294f, 640f)) },
                { "u3|u10", Route(new Vector2(414f, 680f), new Vector2(622f, 712f)) },
                { "u3|u8", Route(new Vector2(414f, 680f), new Vector2(206f, 712f)) },
                { "u4|u19", Route(new Vector2(1246f, 680f), new Vector2(1038f, 712f)) },
                { "u4|u21", Route(new Vector2(1246f, 680f), new Vector2(1454f, 712f)) },
                { "u10|u11", Route(new Vector2(622f, 792f), new Vector2(414f, 824f)) },
                { "u8|u11", Route(new Vector2(206f, 792f), new Vector2(414f, 824f)) },
                { "u19|u20", Route(new Vector2(1038f, 792f), new Vector2(1246f, 824f)) },
                { "u21|u20", Route(new Vector2(1454f, 792f), new Vector2(1246f, 824f)) },
                { "u10|u9", Route(new Vector2(622f, 792f), new Vector2(622f, 824f)) },
                { "u10|u23", Route(new Vector2(710f, 752f), new Vector2(950f, 864f)) },
                { "u4|u9", Route(new Vector2(1158f, 640f), new Vector2(622f, 824f),
                    new Vector2(890f, 640f), new Vector2(890f, 804f), new Vector2(622f, 804f)) },
                { "u19|u23", Route(new Vector2(1038f, 792f), new Vector2(1038f, 824f)) },
                { "u1|u40", Route(new Vector2(830f, 420f), new Vector2(622f, 228f),
                    new Vector2(830f, 324f), new Vector2(622f, 324f)) },
                { "u1|u41", Route(new Vector2(830f, 420f), new Vector2(1038f, 228f),
                    new Vector2(830f, 324f), new Vector2(1038f, 324f)) },
                { "u0|u1", Route(new Vector2(830f, 450f), new Vector2(830f, 420f)) },
                { "u40|u42", Route(new Vector2(622f, 228f), new Vector2(830f, 196f),
                    new Vector2(622f, 212f), new Vector2(830f, 212f)) },
                { "u41|u42", Route(new Vector2(1038f, 228f), new Vector2(830f, 196f),
                    new Vector2(1038f, 212f), new Vector2(830f, 212f)) },
                { "u4|u22", Route(new Vector2(1334f, 640f), new Vector2(1366f, 640f)) },
                { "u11|u36", Route(new Vector2(414f, 904f), new Vector2(800f, 936f),
                    new Vector2(414f, 916f), new Vector2(800f, 916f)) },
                { "u23|u36", Route(new Vector2(1038f, 904f), new Vector2(830f, 936f),
                    new Vector2(1038f, 924f), new Vector2(830f, 924f)) },
                { "u20|u36", Route(new Vector2(1246f, 904f), new Vector2(860f, 936f),
                    new Vector2(1246f, 932f), new Vector2(860f, 932f)) },
                { "u21|u25", Route(new Vector2(1542f, 752f), new Vector2(1542f, 864f),
                    new Vector2(1580f, 752f), new Vector2(1580f, 864f)) },
                { "u25|u24", Route(new Vector2(1454f, 904f), new Vector2(1454f, 936f)) }
            };
        }

        /// <summary>
        /// 构建一条前置派生连线：目标为占位节点 → 3px 虚线（dash 10 / gap 6），
        /// 其余 → 4px 实线；返回整组 RectTransform 与首段 Image 供运行时统一着色。
        /// </summary>
        private static void BuildTreeEdge(RectTransform parent, int index, SkillTreeEdgeDefinition edge,
            out RectTransform group, out Image first)
        {
            group = null;
            first = null;
            if (parent == null || edge == null)
            {
                return;
            }

            SkillTreeNodeDefinition fromNode = SkillTreeCatalog.GetNode(edge.From);
            SkillTreeNodeDefinition toNode = SkillTreeCatalog.GetNode(edge.To);
            if (fromNode == null || toNode == null)
            {
                return;
            }

            GameObject go = new GameObject("EdgeGroup_" + index + "_" + edge.From + "_" + edge.To, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            RectTransform rect = (RectTransform)go.transform;
            SetTopLeft(rect);
            rect.sizeDelta = SkillTreePlaceholderUI.DefaultCanvasContentSize;
            rect.anchoredPosition = Vector2.zero;
            group = rect;

            TreeEdgeRoute route;
            if (!TreeEdgeRoutes.TryGetValue(edge.From + "|" + edge.To, out route))
            {
                route = new TreeEdgeRoute(
                    SkillTreePlaceholderUI.GetContentPosition(fromNode),
                    SkillTreePlaceholderUI.GetContentPosition(toNode),
                    new Vector2[0]);
            }

            bool dashed = toNode.Type == SkillTreeNodeType.Placeholder;
            Color color = dashed ? SkillTreePlaceholderUI.EdgePlaceholderColor : SkillTreePlaceholderUI.EdgeLockedColor;
            float thickness = dashed ? 3f : 4f;

            Vector2 previous = route.From;
            for (int i = 0; i <= route.Bends.Length; i++)
            {
                Vector2 next = i < route.Bends.Length ? route.Bends[i] : route.To;
                Image image = dashed
                    ? BuildEdgeDashes(rect, previous, next, thickness, color)
                    : BuildEdgeSegment(rect, previous, next, thickness, color);
                if (first == null)
                {
                    first = image;
                }

                previous = next;
            }
        }

        /// <summary>用中心点 + 角度绘制一条实线段（坐标原点为内容区左上角）。</summary>
        private static Image BuildEdgeSegment(RectTransform parent, Vector2 from, Vector2 to, float thickness, Color color)
        {
            Vector2 delta = to - from;
            float length = delta.magnitude;
            if (length < 0.01f)
            {
                return null;
            }

            Image image = T5Util.NewImage("Segment", parent, color, new Vector2(length, thickness), Vector2.zero, false);
            RectTransform rect = image.rectTransform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            Vector2 middle = (from + to) * 0.5f;
            rect.anchoredPosition = new Vector2(middle.x, -middle.y);
            rect.localEulerAngles = new Vector3(0f, 0f, Mathf.Atan2(-delta.y, delta.x) * Mathf.Rad2Deg);
            return image;
        }

        /// <summary>把一段折线切成 dash 10 / gap 6 的小段；返回第一段。</summary>
        private static Image BuildEdgeDashes(RectTransform parent, Vector2 from, Vector2 to, float thickness, Color color)
        {
            Vector2 delta = to - from;
            float length = delta.magnitude;
            if (length < 0.01f)
            {
                return null;
            }

            const float dash = 10f;
            const float gap = 6f;
            Vector2 direction = delta / length;
            Image first = null;
            for (float offset = 0f; offset < length; offset += dash + gap)
            {
                float segmentLength = Mathf.Min(dash, length - offset);
                if (segmentLength <= 0.5f)
                {
                    break;
                }

                Vector2 start = from + direction * offset;
                Image segment = BuildEdgeSegment(parent, start, start + direction * segmentLength, thickness, color);
                if (first == null)
                {
                    first = segment;
                }
            }

            return first;
        }

        /// <summary>占位卡虚线边框（节点自身 Image 关闭后使用），返回首段供运行时统一着色。</summary>
        private static Image BuildDashedCardBorder(RectTransform parent, Vector2 size, Color color)
        {
            GameObject container = new GameObject("DashedBorder", typeof(RectTransform));
            container.transform.SetParent(parent, false);
            RectTransform rect = (RectTransform)container.transform;
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = size;
            rect.anchoredPosition = Vector2.zero;

            Image first = null;
            float halfWidth = size.x * 0.5f;
            float halfHeight = size.y * 0.5f;
            const float dash = 8f;
            const float gap = 7f;

            for (float x = -halfWidth; x < halfWidth; x += dash + gap)
            {
                float length = Mathf.Min(dash, halfWidth - x);
                first = first ?? BuildLocalSegment(rect, new Vector2(x, halfHeight), new Vector2(x + length, halfHeight), 1f, color);
                first = first ?? BuildLocalSegment(rect, new Vector2(x, -halfHeight), new Vector2(x + length, -halfHeight), 1f, color);
            }

            for (float y = -halfHeight; y < halfHeight; y += dash + gap)
            {
                float length = Mathf.Min(dash, halfHeight - y);
                first = first ?? BuildLocalSegment(rect, new Vector2(-halfWidth, y), new Vector2(-halfWidth, y + length), 1f, color);
                first = first ?? BuildLocalSegment(rect, new Vector2(halfWidth, y), new Vector2(halfWidth, y + length), 1f, color);
            }

            return first;
        }

        /// <summary>节点内局部坐标虚线段（父节点 pivot 为中心）。</summary>
        private static Image BuildLocalSegment(RectTransform parent, Vector2 from, Vector2 to, float thickness, Color color)
        {
            Vector2 delta = to - from;
            float length = delta.magnitude;
            if (length < 0.01f)
            {
                return null;
            }

            Image image = T5Util.NewImage("Dash", parent, color, new Vector2(length, thickness), Vector2.zero, false);
            RectTransform rect = image.rectTransform;
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = (from + to) * 0.5f;
            rect.localEulerAngles = new Vector3(0f, 0f, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
            return image;
        }

        /// <summary>
        /// M5 真树节点卡：176×96（根 132×132）/ 类型图标 / 名称 / 状态角标 / 点数徽章；
        /// 占位节点用虚线边框与半透明填充，节点本体 Image 关闭但 Button 仍可点。
        /// </summary>
        private static Button BuildSkillTreeNode(RectTransform parent, SkillTreeNodeDefinition node,
            out TextMeshProUGUI label, out Image highlight, out Image background, out Image border,
            out TextMeshProUGUI stateLabel)
        {
            label = null;
            highlight = null;
            background = null;
            border = null;
            stateLabel = null;
            if (node == null)
            {
                return null;
            }

            bool isRoot = node.Type == SkillTreeNodeType.Root;
            bool isPlaceholder = node.Type == SkillTreeNodeType.Placeholder;
            bool isJunction = node.Id == "u9" || node.Id == "u23";
            Vector2 size = SkillTreePlaceholderUI.GetNodeSize(node);
            Vector2 position = SkillTreePlaceholderUI.GetContentPosition(node);
            Color branchColor = SkillTreePlaceholderUI.BranchColorOf(node);

            GameObject go = new GameObject("Node_" + node.Id, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            RectTransform rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = size;
            rect.anchoredPosition = position;

            Image fill = go.AddComponent<Image>();
            fill.color = isPlaceholder ? SkillTreePlaceholderUI.PlaceholderFillColor : SkillTreePlaceholderUI.LockedFillColor;
            fill.raycastTarget = true;
            T5NineSlice.ApplySliced(fill, isRoot ? "1_orange_button.png" : "1_gray_button_s.png");
            if (isPlaceholder)
            {
                // 占位卡：纯色 #17181C 填充（去掉九宫格贴图），边框另用虚线。
                fill.sprite = null;
                fill.type = Image.Type.Simple;
                fill.color = SkillTreePlaceholderUI.PlaceholderFillColor;
            }

            background = fill;

            Button button = go.AddComponent<Button>();
            button.targetGraphic = fill;

            Image selection = T5Util.NewImage("Highlight", rect, SkillTreePlaceholderUI.SelectionColor,
                size + new Vector2(20f, 20f), Vector2.zero, false);
            T5NineSlice.ApplySliced(selection, "Inventory_gold_frame.png");
            selection.enabled = false;
            selection.transform.SetAsFirstSibling();
            highlight = selection;

            if (isPlaceholder)
            {
                border = BuildDashedCardBorder(rect, size, SkillTreePlaceholderUI.PlaceholderBorderColor);
            }
            else
            {
                Image frame = T5Util.NewImage("Border", rect, SkillTreePlaceholderUI.LockedBorderColor,
                    size + new Vector2(8f, 8f), Vector2.zero, false);
                T5NineSlice.ApplySliced(frame, "Inventory_gold_frame.png");
                frame.raycastTarget = false;
                border = frame;
            }

            // 类型图标：盾/剑/光/占位用不同色块，不做额外贴图依赖；字号已按 1/0.68 放大以保证全览可读。
            Vector2 iconPosition = isRoot ? new Vector2(0f, 34f) : new Vector2(-66f, 8f);
            float iconSize = isRoot ? 22f : 26f;
            Image icon = T5Util.NewImage("TypeIcon", rect,
                isPlaceholder ? SkillTreePlaceholderUI.PlaceholderBorderColor : branchColor,
                new Vector2(iconSize, iconSize), iconPosition, false);
            icon.rectTransform.localEulerAngles = new Vector3(0f, 0f, 45f);

            if (isJunction)
            {
                // 双分支交点（§8.1）：四边双色描边，左剑右光，缩放到 0.68 后仍一眼可辨。
                float halfWidth = size.x * 0.5f;
                float halfHeight = size.y * 0.5f;
                T5Util.NewImage("JunctionSword", rect, SkillTreePlaceholderUI.SwordBranchColor,
                    new Vector2(halfWidth, 5f), new Vector2(-halfWidth * 0.5f, halfHeight - 2.5f), false);
                T5Util.NewImage("JunctionHoly", rect, SkillTreePlaceholderUI.HolyBranchColor,
                    new Vector2(halfWidth, 5f), new Vector2(halfWidth * 0.5f, halfHeight - 2.5f), false);
                T5Util.NewImage("JunctionSwordBottom", rect, SkillTreePlaceholderUI.SwordBranchColor,
                    new Vector2(halfWidth, 4f), new Vector2(-halfWidth * 0.5f, -halfHeight + 2f), false);
                T5Util.NewImage("JunctionHolyBottom", rect, SkillTreePlaceholderUI.HolyBranchColor,
                    new Vector2(halfWidth, 4f), new Vector2(halfWidth * 0.5f, -halfHeight + 2f), false);
                T5Util.NewImage("JunctionSwordSide", rect, SkillTreePlaceholderUI.SwordBranchColor,
                    new Vector2(5f, size.y), new Vector2(-halfWidth + 2.5f, 0f), false);
                T5Util.NewImage("JunctionHolySide", rect, SkillTreePlaceholderUI.HolyBranchColor,
                    new Vector2(5f, size.y), new Vector2(halfWidth - 2.5f, 0f), false);
            }

            if (isRoot)
            {
                stateLabel = T5Util.NewText("StateLabel", rect, "核心", 17f, SkillTreePlaceholderUI.LockedTextColor,
                    new Vector2(size.x - 20f, 20f), new Vector2(0f, -54f), TextAlignmentOptions.Center);
                string rootNameText = SkillTreePlaceholderUI.SafeText(node.DisplayName).Replace("·", "·\n");
                TextMeshProUGUI rootName = T5Util.NewText("NameLabel", rect, rootNameText,
                    22f, SkillTreePlaceholderUI.LockedTextColor, new Vector2(size.x - 12f, 56f),
                    new Vector2(0f, -10f), TextAlignmentOptions.Center);
                rootName.enableWordWrapping = false;
                label = rootName;
            }
            else
            {
                TextMeshProUGUI nameLabel = T5Util.NewText("NameLabel", rect, SkillTreePlaceholderUI.SafeText(node.DisplayName),
                    21f, SkillTreePlaceholderUI.LockedTextColor, new Vector2(122f, 30f),
                    new Vector2(16f, 8f), TextAlignmentOptions.Left);
                nameLabel.enableWordWrapping = false;
                nameLabel.overflowMode = TextOverflowModes.Overflow;
                label = nameLabel;

                stateLabel = T5Util.NewText("StateLabel", rect, "未初始化", 17f,
                    SkillTreePlaceholderUI.LockedTextColor, new Vector2(118f, 20f),
                    new Vector2(size.x * 0.5f - 64f, -size.y * 0.5f + 18f), TextAlignmentOptions.Right);

                if (!isPlaceholder && node.PointCost > 0)
                {
                    Image badge = T5Util.NewImage("PointBadge", rect, new Color(0.10f, 0.09f, 0.06f, 0.92f),
                        new Vector2(28f, 20f), new Vector2(size.x * 0.5f - 15f, size.y * 0.5f - 13f), false);
                    T5NineSlice.ApplySliced(badge, "Title_frame_0m.png");
                    T5Util.NewText("Cost", badge.rectTransform, node.PointCost.ToString(), 17f,
                        new Color(1f, 0.86f, 0.45f), new Vector2(26f, 18f), Vector2.zero);
                }
            }

            return button;
        }

        /// <summary>
        /// 技能树页签下折叠后的左栏（280 宽）：头像 / 名字 / 生命 / 理智 / 腐化 + 提示。
        /// 仅做显示镜像，真实数值仍写在原左栏控件上，由 SkillTreePlaceholderUI.LateUpdate 同步。
        /// </summary>
        private static GameObject BuildCompactLeftColumn(RectTransform parent,
            out TextMeshProUGUI hpText, out TextMeshProUGUI sanityText, out TextMeshProUGUI corruptionText,
            out Image sanityFill, out Image corruptionFill)
        {
            GameObject root = new GameObject("LeftColumnCompact", typeof(RectTransform));
            root.transform.SetParent(parent, false);
            RectTransform rect = (RectTransform)root.transform;
            rect.sizeDelta = new Vector2(280f, 870f);
            rect.anchoredPosition = Vector2.zero;

            Image portrait = T5Util.NewImage("CompactPortrait", rect, Color.white, new Vector2(140f, 140f), new Vector2(0f, 300f));
            T5NineSlice.ApplySimple(portrait, "Avatar_ref.png", true);
            Image frame = T5Util.NewImage("CompactPortraitFrame", rect, Color.white, new Vector2(150f, 150f), new Vector2(0f, 300f));
            T5NineSlice.ApplySliced(frame, "HP_Portrait_frame.png");

            T5Util.NewText("CompactName", rect, "乔安娜", 24f, TextColor, new Vector2(260f, 30f), new Vector2(0f, 205f));
            T5Util.NewText("CompactSubtitle", rect, "圣盾使 · 乔安娜", 13f, MutedColor, new Vector2(260f, 20f), new Vector2(0f, 180f));

            T5Util.NewText("CompactHpCaption", rect, "生命", 15f, TextColor, new Vector2(90f, 22f),
                new Vector2(-85f, 150f), TextAlignmentOptions.Left);
            hpText = T5Util.NewText("CompactHpText", rect, "—", 15f, TextColor, new Vector2(150f, 22f),
                new Vector2(58f, 150f), TextAlignmentOptions.Right);

            Image hpBg = T5Util.NewImage("CompactHpBar", rect, Color.white, new Vector2(230f, 12f), new Vector2(0f, 130f));
            T5NineSlice.ApplySliced(hpBg, "Hp_frame_short.png");
            Image hpFill = T5Util.NewImage("CompactHpFill", rect, Color.white, new Vector2(220f, 7f), new Vector2(0f, 130f));
            T5NineSlice.ApplySimple(hpFill, "Hp_red.png");
            hpFill.type = Image.Type.Filled;
            hpFill.fillMethod = Image.FillMethod.Horizontal;
            hpFill.fillOrigin = 0;
            hpFill.fillAmount = 1f;

            sanityText = T5Util.NewText("CompactSanityText", rect, "理智 100%", 14f, TextColor,
                new Vector2(260f, 20f), new Vector2(0f, 102f), TextAlignmentOptions.Left);
            Image sanityBg = T5Util.NewImage("CompactSanityBar", rect, Color.white, new Vector2(230f, 10f), new Vector2(0f, 84f));
            T5NineSlice.ApplySliced(sanityBg, "HP_MP_little_frame.png");
            sanityFill = T5Util.NewImage("CompactSanityFill", rect, Color.white, new Vector2(222f, 6f), new Vector2(0f, 84f));
            T5NineSlice.ApplySimple(sanityFill, "Hp_blue.png");

            corruptionText = T5Util.NewText("CompactCorruptionText", rect, "腐化 0%", 14f, TextColor,
                new Vector2(260f, 20f), new Vector2(0f, 58f), TextAlignmentOptions.Left);
            Image corruptionBg = T5Util.NewImage("CompactCorruptionBar", rect, Color.white, new Vector2(230f, 10f), new Vector2(0f, 40f));
            T5NineSlice.ApplySliced(corruptionBg, "HP_MP_little_frame.png");
            corruptionFill = T5Util.NewImage("CompactCorruptionFill", rect, Color.white, new Vector2(222f, 6f), new Vector2(0f, 40f));
            T5NineSlice.ApplySimple(corruptionFill, "Hp_orange.png");

            TextMeshProUGUI hint = T5Util.NewText("CompactHint", rect,
                "双轴状态实时同步。\n右侧技能树页可消耗技能点永久成长。", 12f, MutedColor,
                new Vector2(250f, 60f), new Vector2(0f, -40f), TextAlignmentOptions.TopLeft);
            hint.enableWordWrapping = true;
            return root;
        }

        private static void SetObjectArray(SerializedObject so, string field, UnityEngine.Object[] values)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null)
            {
                T5Util.Log("MISSING FIELD array " + field);
                return;
            }

            property.arraySize = values != null ? values.Length : 0;
            for (int i = 0; i < property.arraySize; i++)
            {
                property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
            }
        }

        /// <summary>物品浮窗：Quest_bot_frame 九宫格，6 行（名称 / 分类·数量 / 占格·重量·价值 / 效果 / 分隔 / 描述）。</summary>
        private static ItemTooltipUI BuildTooltip(Transform parent)
        {
            GameObject go = new GameObject(TooltipName, typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
            go.transform.SetParent(parent, false);
            RectTransform rt = (RectTransform)go.transform;
            rt.sizeDelta = new Vector2(400f, 300f);

            Image bg = go.GetComponent<Image>();
            T5NineSlice.ApplySliced(bg, "Quest_bot_frame.png");
            bg.color = Color.white;
            bg.raycastTarget = false;

            CanvasGroup group = go.GetComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;

            TextMeshProUGUI name = T5Util.NewText("NameText", go.transform, "物品名称", 22f, new Color(1f, 0.9f, 0.6f),
                new Vector2(340f, 30f), new Vector2(0f, 108f), TextAlignmentOptions.Left);
            TextMeshProUGUI category = T5Util.NewText("CategoryText", go.transform, "战利品", 14f, MutedColor,
                new Vector2(200f, 22f), new Vector2(-70f, 80f), TextAlignmentOptions.Left);
            TextMeshProUGUI count = T5Util.NewText("CountText", go.transform, string.Empty, 15f, Color.white,
                new Vector2(120f, 22f), new Vector2(110f, 80f), TextAlignmentOptions.Right);
            BuildDivider(go.transform, "TooltipDividerTop", new Vector2(340f, 2f), new Vector2(0f, 62f));

            TextMeshProUGUI stat = T5Util.NewText("StatText", go.transform, "占 1 格 · 单件重量 1 · 价值 100", 14f, TextColor,
                new Vector2(340f, 44f), new Vector2(0f, 38f), TextAlignmentOptions.TopLeft);
            stat.enableWordWrapping = true;
            TextMeshProUGUI effect = T5Util.NewText("EffectText", go.transform, string.Empty, 14f, new Color(0.6f, 0.9f, 0.7f),
                new Vector2(340f, 22f), new Vector2(0f, 4f), TextAlignmentOptions.Left);
            BuildDivider(go.transform, "TooltipDividerBottom", new Vector2(340f, 2f), new Vector2(0f, -12f));

            TextMeshProUGUI desc = T5Util.NewText("DescriptionText", go.transform, string.Empty, 13f, new Color(0.75f, 0.75f, 0.8f),
                new Vector2(340f, 90f), new Vector2(0f, -60f), TextAlignmentOptions.TopLeft);
            desc.enableWordWrapping = true;

            ItemTooltipUI tooltip = go.AddComponent<ItemTooltipUI>();
            SerializedObject so = new SerializedObject(tooltip);
            T5Util.SetObject(so, "panelRect", rt);
            T5Util.SetObject(so, "nameText", name);
            T5Util.SetObject(so, "categoryText", category);
            T5Util.SetObject(so, "countText", count);
            T5Util.SetObject(so, "statText", stat);
            T5Util.SetObject(so, "effectText", effect);
            T5Util.SetObject(so, "descriptionText", desc);
            T5Util.Apply(so);

            go.SetActive(false);
            return tooltip;
        }

        private static void AssignTooltipToGrids(InventoryPanelUI inventoryPanel, LootPanelUI lootPanel, ItemTooltipUI tooltip)
        {
            if (inventoryPanel != null && inventoryPanel.Grid != null)
            {
                SerializedObject so = new SerializedObject(inventoryPanel.Grid);
                T5Util.SetObject(so, "tooltip", tooltip);
                T5Util.Apply(so);
            }

            if (lootPanel != null && lootPanel.InventoryGrid != null)
            {
                SerializedObject so = new SerializedObject(lootPanel.InventoryGrid);
                T5Util.SetObject(so, "tooltip", tooltip);
                T5Util.Apply(so);
            }

            if (lootPanel != null)
            {
                SerializedObject so = new SerializedObject(lootPanel);
                T5Util.SetObject(so, "tooltip", tooltip);
                T5Util.Apply(so);
            }
        }

        private static void BuildSceneObjects(GameObject canvasPrefab)
        {
            Scene scene = EditorSceneManager.GetActiveScene();
            if (!scene.IsValid() || scene.path != "Assets/Scenes/battle.unity")
            {
                scene = EditorSceneManager.OpenScene("Assets/Scenes/battle.unity", OpenSceneMode.Single);
            }

            // 先原地重命名原有根节点，保持 JoannaPlayer / CameraRig / EnemySpawner 的序列化引用不变。
            RenameSceneRoot(scene, CameraRootName, "Main Camera", "MainCamera");
            RenameSceneRoot(scene, PlayerRootName, "Joanna", "Player");
            RenameSceneRoot(scene, SpawnerRootName, "EnemySpawner");
            RenameSpawnerPoints(scene);
            RenameEventSystem(scene);

            // 重建对象：旧英文名与新中文名都要清理，避免场景残留重复物体。
            RemoveIfExists("CameraBounds");
            RemoveIfExists(BoundsName);
            RemoveIfExists("T5_LootChests");
            RemoveIfExists(ChestRootName);
            RemoveIfExists("BattleLootCanvas");
            RemoveIfExists("T5_LootUICanvas");
            RemoveIfExists(CanvasName);

            GameObject bounds = new GameObject(BoundsName);
            bounds.transform.position = Vector3.zero;
            PolygonCollider2D polygon = bounds.AddComponent<PolygonCollider2D>();
            polygon.isTrigger = true;
            polygon.SetPath(0, new Vector2[]
            {
                new Vector2(-25f, -18f),
                new Vector2(25f, -18f),
                new Vector2(25f, 18f),
                new Vector2(-25f, 18f),
            });

            CameraRig rig = Object.FindObjectOfType<CameraRig>();
            if (rig != null)
            {
                SerializedObject rigSo = new SerializedObject(rig);
                T5Util.SetObject(rigSo, "boundingShape", polygon);
                T5Util.SetString(rigSo, "boundingShapeObjectName", BoundsName);
                T5Util.Apply(rigSo);
                T5Util.Log("bound camera rig to " + BoundsName + " polygon");
            }
            else
            {
                T5Util.Log("WARN CameraRig not found in scene");
            }

            GameObject chestRoot = new GameObject(ChestRootName);
            GameObject normalPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(T5AssetBuilder.PrefabRoot + "/Loot/NormalChest.prefab");
            GameObject hiddenPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(T5AssetBuilder.PrefabRoot + "/Loot/HiddenChest.prefab");
            SpawnPrefab(normalPrefab, NormalChestRightName, new Vector3(2.5f, 0f, 0f), chestRoot.transform);
            SpawnPrefab(normalPrefab, NormalChestLeftName, new Vector3(-3.5f, 0f, 0f), chestRoot.transform);
            SpawnPrefab(hiddenPrefab, HiddenChestTopName, new Vector3(0f, 3.0f, 0f), chestRoot.transform);

            GameObject canvasInstance = SpawnPrefab(canvasPrefab, CanvasName, Vector3.zero, null);
            if (canvasInstance != null) canvasInstance.transform.localScale = Vector3.one;

            EventSystem eventSystem = Object.FindObjectOfType<EventSystem>();
            if (eventSystem == null)
            {
                GameObject eventGo = new GameObject(EventSystemName);
                eventSystem = eventGo.AddComponent<EventSystem>();
                InputSystemUIInputModule module = eventGo.AddComponent<InputSystemUIInputModule>();
                module.AssignDefaultActions();
                T5Util.Log("created " + EventSystemName + " with InputSystemUIInputModule");
            }

            // 幂等兜底：重建后仍保证「有且只有一个 EventSystem」+ 所有画布带 GraphicRaycaster，
            // 否则赐福面板 / HUD 的鼠标点击会静默失效。
            T5Util.Log("ui input chain: " + BattleUISceneUtility.Ensure(scene));

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            T5Util.Log("saved scene: " + scene.path);
            DiagnoseChest(ChestRootName + "/" + NormalChestRightName);
            DiagnoseChest(ChestRootName + "/" + NormalChestLeftName);
            DiagnoseChest(ChestRootName + "/" + HiddenChestTopName);
        }

        private static GameObject FindSceneRoot(Scene scene, params string[] names)
        {
            if (!scene.IsValid()) return null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root == null) continue;
                for (int i = 0; i < names.Length; i++)
                {
                    if (names[i] == root.name) return root;
                }
            }
            return null;
        }

        private static void RenameSceneRoot(Scene scene, string target, params string[] legacyNames)
        {
            GameObject go = FindSceneRoot(scene, target);
            if (go == null && legacyNames != null && legacyNames.Length > 0) go = FindSceneRoot(scene, legacyNames);
            if (go == null)
            {
                T5Util.Log("WARN scene root not found: " + target);
                return;
            }

            if (go.name != target)
            {
                T5Util.Log("rename scene root " + go.name + " -> " + target);
                go.name = target;
            }
        }

        private static void RenameSpawnerPoints(Scene scene)
        {
            GameObject spawnerGo = FindSceneRoot(scene, SpawnerRootName, "EnemySpawner");
            if (spawnerGo == null)
            {
                T5Util.Log("WARN spawner root not found, skip spawn point relocation");
                return;
            }

            Transform parent = spawnerGo.transform;
            RenameChild(parent, SpawnPoint1Name, "SpawnPoint_1", new Vector3(-11.0f, 2.0f, 0f));
            RenameChild(parent, SpawnPoint2Name, "SpawnPoint_2", new Vector3(9.5f, 0.5f, 0f));
            RenameChild(parent, SpawnPoint3Name, "SpawnPoint_3", new Vector3(0f, 10.5f, 0f));

            EnemySpawner spawner = spawnerGo.GetComponent<EnemySpawner>();
            T5Util.Log("spawner points relocated; spawner=" + (spawner != null)
                + " count=" + (spawner != null && F<Transform[]>(spawner, "spawnPoints") != null ? F<Transform[]>(spawner, "spawnPoints").Length : -1));
        }

        private static void RenameChild(Transform parent, string target, string legacy, Vector3 position)
        {
            Transform child = parent.Find(target);
            if (child == null) child = parent.Find(legacy);
            if (child == null)
            {
                T5Util.Log("WARN spawn point missing: " + target);
                return;
            }

            if (child.name != target)
            {
                T5Util.Log("rename spawn point " + child.name + " -> " + target);
                child.name = target;
            }

            child.position = position;
            T5Util.Log("relocated spawn point " + target + " -> " + position);
        }

        private static void RenameEventSystem(Scene scene)
        {
            GameObject eventGo = FindSceneRoot(scene, EventSystemName, "EventSystem");
            if (eventGo == null) return;
            if (eventGo.name != EventSystemName)
            {
                T5Util.Log("rename scene root " + eventGo.name + " -> " + EventSystemName);
                eventGo.name = EventSystemName;
            }
        }

        private static void DiagnoseChest(string path)
        {
            GameObject go = GameObject.Find(path);
            LootContainer lc = go != null ? go.GetComponent<LootContainer>() : null;
            T5Util.Log("chest check " + path + " go=" + (go != null) + " lc=" + (lc != null)
                + " cfg=" + (lc != null && lc.Config != null ? lc.Config.name : "null")
                + " type=" + (lc != null ? lc.Type.ToString() : "-")
                + " auto=" + (lc != null ? F<bool>(lc, "autoCollectOnOpen").ToString() : "-")
                + " prefab=" + (go != null && PrefabUtility.GetCorrespondingObjectFromSource(go) != null));
        }

        private static T F<T>(object target, string field)
        {
            if (target == null) return default(T);
            var f = target.GetType().GetField(field, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            return f == null ? default(T) : (T)f.GetValue(target);
        }

        private static GameObject SpawnPrefab(GameObject prefab, string name, Vector3 position, Transform parent)
        {
            if (prefab == null)
            {
                T5Util.Log("WARN missing prefab for " + name);
                return null;
            }

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.name = name;
            instance.transform.position = position;
            if (parent != null) instance.transform.SetParent(parent, true);
            LootContainer lc = instance.GetComponent<LootContainer>();
            T5Util.Log("spawned chest " + name + " cfg=" + (lc != null && lc.Config != null ? lc.Config.name : "null") + " type=" + (lc != null ? lc.Type.ToString() : "-"));
            return instance;
        }

        private static void RemoveIfExists(string name)
        {
            GameObject existing = GameObject.Find(name);
            if (existing != null)
            {
                Object.DestroyImmediate(existing);
                T5Util.Log("removed old scene object: " + name);
            }
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.pivot = new Vector2(0.5f, 0.5f);
        }
    }
}
#endif
