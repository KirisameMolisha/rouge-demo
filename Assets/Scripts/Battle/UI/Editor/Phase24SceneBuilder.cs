using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Rouge.Battle.Blessing;
using Rouge.Battle.Build;
using Rouge.Battle.Combat;
using Rouge.Battle.Inventory;
using Rouge.Battle.Player;
using Rouge.Battle.Run;
using Rouge.Battle.UI;
using Rouge.Core.Data;
using Rouge.UI;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Rouge.EditorTools
{
    /// <summary>
    /// ▸ 模块：Phase24SceneBuilder（M3 / Phase 2.4 战斗 UI 场景集成）
    ///   是什么：把 Wave1 产出的 CharacterPanelUI / PausePanelUI / ConfirmDialogUI / SettingsPanelUI /
    ///           BattlePauseCoordinator 一次性、幂等地装配进 battle.unity 的主战斗画布，
    ///           再把 battle.unity 复制成 battle_test.unity，保证两个场景实机可验。
    ///   为什么不用 T5SceneBuilder：T5SceneBuilder 负责画布预制体本身；Phase 2.3 的节点由 Phase23SceneBuilder
    ///           追加；Phase 2.4 的面板是场景级叠加层，单独一个构建器便于按阶段重跑而不动前两阶段资产。
    ///   约束：不修改 Skills/Skill_E_LightCut.asset 等既有数据资产；不创建任何根画布（battle 必须保持 2 个根画布）。
    /// </summary>
    public static class Phase24SceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/battle.unity";
        public const string LogPath = "B:/Unity/Phase24_scene.log";

        public const string CanvasRootName = T5SceneBuilder.CanvasName;
        public const string TooltipRootName = "战斗文本浮窗";
        public const string ZoneHintRootName = "区域提示条";
        public const string CharacterPanelName = "角色详情面板（六属性与赐福）";
        public const string PausePanelName = "暂停菜单（Esc 暂停）";
        public const string ConfirmDialogName = "放弃撤离二次确认";
        public const string SettingsPanelName = "战斗内设置面板";
        public const string SkillTreePageName = "技能树页（占位）";
        public const string AffixPoolPath = "Assets/ScriptableObjects/Corruption/CorruptionAffixPool.asset";

        private static readonly Color PlateColor = new Color(0.07f, 0.075f, 0.10f, 0.98f);
        private static readonly Color TextColor = new Color(0.93f, 0.91f, 0.84f, 1f);
        private static readonly Color MutedColor = new Color(0.68f, 0.68f, 0.73f, 1f);
        private static readonly Color ButtonColor = new Color(0.18f, 0.19f, 0.24f, 1f);
        private static readonly Color AbandonColor = new Color(0.42f, 0.19f, 0.19f, 1f);

        private static readonly StringBuilder Report = new StringBuilder();

        [MenuItem("Rouge/Phase 2.4/集成战斗UI与弹窗", false, 2410)]
        public static void BuildAll()
        {
            BuildAll(true);
        }

        /// <summary>仅重建 battle.unity 内的 Phase 2.4 节点，不同步测试场景。</summary>
        [MenuItem("Rouge/Phase 2.4/仅重建战斗场景面板", false, 2411)]
        public static void BuildBattleOnly()
        {
            BuildAll(false);
        }

        public static void BuildAll(bool syncTestScene)
        {
            Report.Length = 0;

            Scene scene = OpenBattleScene();
            if (!scene.IsValid())
            {
                Fail("无法打开 " + ScenePath);
                return;
            }

            GameObject canvasRoot = FindRoot(scene, CanvasRootName);
            if (canvasRoot == null)
            {
                Fail("battle.unity 里找不到画布根节点「" + CanvasRootName + "」，请先运行 T5 构建器");
                return;
            }

            Transform canvas = canvasRoot.transform;
            BattleLootUICoordinator coordinator = canvasRoot.GetComponent<BattleLootUICoordinator>();
            BattlePlayerUIBridge bridge = canvasRoot.GetComponent<BattlePlayerUIBridge>();
            if (coordinator == null || bridge == null)
            {
                Fail("画布根节点缺少 BattleLootUICoordinator / BattlePlayerUIBridge（请重跑 T5 构建器）");
                return;
            }

            PlayerHudUI hud = canvasRoot.GetComponentInChildren<PlayerHudUI>(true);
            InventoryPanelUI inventoryPanel = canvasRoot.GetComponentInChildren<InventoryPanelUI>(true);
            JoannaPlayer player = UnityEngine.Object.FindObjectOfType<JoannaPlayer>(true);

            // 悬停说明（TextTooltipUI）已在背包布局重构中整体下线：这里顺手清掉旧场景残留的浮窗节点。
            RemoveLegacyBattleTooltip(canvas);

            BuildZoneHint(canvas, hud);
            EnsurePortraitButton(hud);

            CharacterPanelUI characterPanel = BuildCharacterPanel(canvas, bridge, coordinator, player, inventoryPanel);
            ConfirmDialogUI confirmDialog = BuildConfirmDialog(canvas);
            SettingsPanelUI settingsPanel = BuildSettingsPanel(canvas);
            PausePanelUI pausePanel = BuildPausePanel(canvas, confirmDialog, settingsPanel);
            BattlePauseCoordinator pauseCoordinator =
                BuildPauseCoordinator(canvas, pausePanel, confirmDialog, settingsPanel, coordinator);

            // 桥接：把角色面板字段写进序列化数据（C 键 / 头像入口由运行时桥接统一处理）。
            SerializedObject bridgeSo = new SerializedObject(bridge);
            T5Util.SetObject(bridgeSo, "characterPanel", characterPanel);
            T5Util.SetObject(bridgeSo, "playerHud", hud);
            T5Util.SetObject(bridgeSo, "coordinator", coordinator);
            T5Util.SetBool(bridgeSo, "bindOnStart", true);
            T5Util.SetBool(bridgeSo, "pollBlessingHotkeys", true);
            T5Util.Apply(bridgeSo);

            // 路由注册全部交给运行时：BattleLootUICoordinator.Awake 用 GetComponentsInChildren<UIPanel>(true)
            // 收编本画布下的所有面板；CharacterPanelUI 由 BattlePlayerUIBridge.BindCharacterPanel 显式 RegisterPanel。
            // 构建期若调用 RegisterPanel 会触发 EnsureInitialized（执行 SettingsPresenter 等编辑器副作用），故不在此调用。

            EditorUtility.SetDirty(characterPanel);
            EditorUtility.SetDirty(confirmDialog);
            EditorUtility.SetDirty(settingsPanel);
            EditorUtility.SetDirty(pausePanel);
            EditorUtility.SetDirty(pauseCoordinator);
            EditorUtility.SetDirty(bridge);
            EditorUtility.SetDirty(coordinator);

            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();

            Log("battle 保存=" + saved + " 角色面板=" + (characterPanel != null) +
                " 暂停=" + (pausePanel != null) + " 确认=" + (confirmDialog != null) +
                " 设置=" + (settingsPanel != null) + " 协调器=" + (pauseCoordinator != null));

            if (syncTestScene)
            {
                SyncTestScene(scene);
            }
            else
            {
                OpenBattleScene();
            }

            Log("完成；报告行数=" + Report.Length);
            T5Util.Status("phase24:done");
        }

        // ───────────────────────────── 场景与根节点 ─────────────────────────────

        private static Scene OpenBattleScene()
        {
            Scene active = EditorSceneManager.GetActiveScene();
            if (active.IsValid() && active.path == ScenePath)
            {
                return active;
            }

            if (!File.Exists(ScenePath))
            {
                return default(Scene);
            }

            return EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        private static GameObject FindRoot(Scene scene, string name)
        {
            if (!scene.IsValid()) return null;
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i] != null && roots[i].name == name) return roots[i];
            }

            return null;
        }

        private static void SyncTestScene(Scene battleScene)
        {
            // battle_test 由 battle 复制而来；复制后再追加测试宝箱 / 赐福区 / 工具条。
            BattleTestSceneBuilder.BuildTestScene();
            Log("battle_test 同步完成：" + BattleTestSceneBuilder.LastSummary);

            // 回到 battle.unity，保证编辑器默认停在正式战斗场景。
            if (File.Exists(ScenePath))
            {
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                Log("已返回 " + ScenePath);
            }
        }

        // ───────────────────────────── 通用节点工具 ─────────────────────────────

        private static GameObject CreateFullscreenPanel(Transform canvas, string name)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasGroup));
            go.transform.SetParent(canvas, false);
            RectTransform rect = (RectTransform)go.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            rect.localScale = Vector3.one;

            CanvasGroup group = go.GetComponent<CanvasGroup>();
            group.alpha = 0f;
            group.interactable = false;
            group.blocksRaycasts = false;
            go.SetActive(false);
            return go;
        }

        private static GameObject GetOrCreatePanel(Transform canvas, string name, out bool created)
        {
            Transform existing = canvas.Find(name);
            if (existing != null)
            {
                created = false;
                return existing.gameObject;
            }

            created = true;
            return CreateFullscreenPanel(canvas, name);
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private static void ApplyFont(TMP_Text text)
        {
            if (text == null) return;
            TMP_FontAsset font = T5Util.Font;
            if (font != null) text.font = font;
        }

        private static void SetObjectArray(SerializedObject so, string field, params UnityEngine.Object[] values)
        {
            SerializedProperty array = so.FindProperty(field);
            if (array == null)
            {
                Log("WARN 缺少数组字段 " + field);
                return;
            }

            array.arraySize = values == null ? 0 : values.Length;
            for (int i = 0; i < array.arraySize; i++)
            {
                array.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
            }
        }

        private static void ApplyField(UnityEngine.Object target, string field, bool value)
        {
            if (target == null) return;
            SerializedObject so = new SerializedObject(target);
            T5Util.SetBool(so, field, value);
            T5Util.Apply(so);
        }

        // ───────────────────────────── 文本浮窗 / 区域提示 ─────────────────────────────

        private static void RemoveLegacyBattleTooltip(Transform canvas)
        {
            Transform existing = canvas.Find(TooltipRootName);
            if (existing == null)
            {
                return;
            }

            UnityEngine.Object.DestroyImmediate(existing.gameObject);
            Log("移除历史悬停浮窗节点「" + TooltipRootName + "」");
        }

        private static void BuildZoneHint(Transform canvas, PlayerHudUI hud)
        {
            if (hud == null) return;

            SerializedObject hudSo = new SerializedObject(hud);
            SerializedProperty rootField = hudSo.FindProperty("zoneHintRoot");
            if (rootField != null && rootField.objectReferenceValue != null)
            {
                return;
            }

            Transform existing = canvas.Find(ZoneHintRootName);
            if (existing == null)
            {
                GameObject go = new GameObject(ZoneHintRootName, typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
                go.transform.SetParent(canvas, false);
                RectTransform rect = (RectTransform)go.transform;
                rect.anchorMin = new Vector2(0.5f, 0f);
                rect.anchorMax = new Vector2(0.5f, 0f);
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.anchoredPosition = new Vector2(0f, 156f);
                rect.sizeDelta = new Vector2(520f, 40f);

                Image bg = go.GetComponent<Image>();
                bg.color = new Color(0.05f, 0.06f, 0.09f, 0.86f);
                bg.raycastTarget = false;

                CanvasGroup group = go.GetComponent<CanvasGroup>();
                group.alpha = 0f;
                group.interactable = false;
                group.blocksRaycasts = false;

                TextMeshProUGUI label = T5Util.NewText(
                    "Label", go.transform, string.Empty, 16f, Color.white,
                    new Vector2(500f, 32f), Vector2.zero);
                Stretch(label.rectTransform);

                T5Util.SetObject(hudSo, "zoneHintRoot", rect);
                T5Util.SetObject(hudSo, "zoneHintText", label);
                T5Util.SetObject(hudSo, "zoneHintBackground", bg);
                T5Util.SetObject(hudSo, "zoneHintCanvasGroup", group);
                T5Util.Apply(hudSo);
                Log("新建区域提示条");
            }
        }

        /// <summary>
        /// 确保 HUD 上有「头像按钮」并写回 PlayerHudUI.portraitButton。
        /// 为什么需要：T5SceneBuilder 重建画布预置里已经包含该按钮，但若历史场景由旧版 T5 构建，
        /// 头像不会被运行期兜底创建（刻度/冷却遮罩/负重预警都有 Ensure* 兜底，头像没有），
        /// 因此 Phase24 构建器必须能对旧场景兜底补建，保证「点击头像打开角色详情」可验证。
        /// </summary>
        private static void EnsurePortraitButton(PlayerHudUI hud)
        {
            if (hud == null) return;

            SerializedObject hudSo = new SerializedObject(hud);
            SerializedProperty portraitField = hudSo.FindProperty("portraitButton");
            if (portraitField != null && portraitField.objectReferenceValue != null)
            {
                return;
            }

            Button button = null;
            Transform existing = hud.transform.Find("PortraitButton");
            if (existing != null)
            {
                button = existing.GetComponent<Button>();
            }

            if (button == null)
            {
                Image frame = T5Util.NewImage(
                    "PortraitButton", hud.transform, Color.white, new Vector2(28f, 28f), new Vector2(196f, -38f), true);
                T5NineSlice.ApplySliced(frame, "Icon_Frame.png");
                button = frame.gameObject.AddComponent<Button>();
                button.targetGraphic = frame;

                Image icon = T5Util.NewImage(
                    "PortraitIcon", frame.transform, Color.white, new Vector2(22f, 22f), Vector2.zero);
                T5NineSlice.ApplySimple(icon, "Avatar_ref.png", true);
                icon.transform.SetAsFirstSibling();
                Log("新建 HUD 头像按钮（点击打开角色详情）");
            }

            button.onClick.RemoveAllListeners();
            T5Util.SetObject(hudSo, "portraitButton", button);
            T5Util.Apply(hudSo);
        }

        // ───────────────────────────── 角色详情面板 ─────────────────────────────

        /// <summary>
        /// 把角色详情接到背包面板第三页签（M3 合并）：
        /// 该视图由 T5SceneBuilder 建在背包面板里（CharacterPanelUI 已是页视图，不再自行 Open、不再登记模态），
        /// 这里只补齐数据源 / 浮窗 / 兜底字体，并对极旧场景做「找已存在视图」的兜底修复 ——
        /// 绝不新建第二套弹窗节点，否则会出现两份属性数值与两套模态登记。
        /// </summary>
        private static CharacterPanelUI BuildCharacterPanel(
            Transform canvas,
            BattlePlayerUIBridge bridge,
            BattleLootUICoordinator coordinator,
            JoannaPlayer player,
            InventoryPanelUI inventoryPanel)
        {
            // M3 合并后画布上只允许存在背包面板里的那一份角色详情视图：
            // 历史场景可能还留着独立的「角色详情面板（六属性与赐福）」，先清掉再接线。
            if (canvas != null)
            {
                CharacterPanelUI[] legacyViews = canvas.GetComponentsInChildren<CharacterPanelUI>(true);
                for (int i = 0; i < legacyViews.Length; i++)
                {
                    CharacterPanelUI legacyView = legacyViews[i];
                    if (legacyView == null) continue;
                    if (inventoryPanel != null && legacyView.transform.IsChildOf(inventoryPanel.transform)) continue;
                    Log("删除历史独立角色面板节点：" + legacyView.name);
                    UnityEngine.Object.DestroyImmediate(legacyView.gameObject);
                }
            }

            CharacterPanelUI panel = inventoryPanel != null ? inventoryPanel.CharacterPage : null;
            if (panel == null)
            {
                panel = canvas != null ? canvas.GetComponentInChildren<CharacterPanelUI>(true) : null;
            }
            if (panel == null)
            {
                Log("WARN 背包面板缺少角色详情页（请先重跑 T5 构建器）；跳过接线");
                return null;
            }

            SerializedObject so = new SerializedObject(panel);
            T5Util.SetBool(so, "autoRefreshWhileOpen", true);

            if (player != null)
            {
                T5Util.SetObject(so, "healthSource", player.GetComponent<Health>());
                T5Util.SetObject(so, "combatSource", player.GetComponent<PlayerCombat>());
                T5Util.SetObject(so, "motorSource", player.Motor);
                T5Util.SetObject(so, "skillsSource", player.GetComponent<PlayerSkillController>());
                T5Util.SetObject(so, "inventorySource", player.Inventory);
            }

            T5Util.SetObject(so, "axesSource", UnityEngine.Object.FindObjectOfType<RunAxesController>(true));
            T5Util.SetObject(so, "aggregatorSource", UnityEngine.Object.FindObjectOfType<PlayerStatAggregator>(true));
            T5Util.SetObject(so, "erosionSource", UnityEngine.Object.FindObjectOfType<CorruptionErosionDriver>(true));
            T5Util.SetObject(so, "blessingSource", UnityEngine.Object.FindObjectOfType<BlessingRunState>(true));
            T5Util.SetObject(so, "affixPool", AssetDatabase.LoadAssetAtPath<CorruptionAffixPoolSO>(AffixPoolPath));
            T5Util.Apply(so);

            // 页视图必须常驻激活：SetActive(false) 会连带关掉它的事件订阅与协程，
            // 显隐统一交给 CharacterPanelUI.SetPageVisible 的 CanvasGroup。
            if (!panel.gameObject.activeSelf)
            {
                panel.gameObject.SetActive(true);
            }

            return panel;
        }

        private static SkillTreePlaceholderUI BuildSkillTreePage(Transform parent, out GameObject root)
        {
            GameObject page = new GameObject(SkillTreePageName, typeof(RectTransform));
            page.transform.SetParent(parent, false);
            RectTransform rect = (RectTransform)page.transform;
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(1220f, 760f);
            rect.anchoredPosition = Vector2.zero;
            root = page;

            TextMeshProUGUI title = T5Util.NewText(
                "Title", page.transform, "技能树（占位）", 24f, TextColor,
                new Vector2(400f, 32f), new Vector2(-360f, 330f), TextAlignmentOptions.Left);
            TextMeshProUGUI points = T5Util.NewText(
                "PointsText", page.transform, SkillTreePlaceholderUI.PointsPrefix + "0（占位）", 17f, MutedColor,
                new Vector2(500f, 26f), new Vector2(-300f, 292f), TextAlignmentOptions.Left);
            TextMeshProUGUI pointsHint = T5Util.NewText(
                "PointsHintText", page.transform, "本阶段不结算技能点，加点按钮仅占位。", 13f, MutedColor,
                new Vector2(600f, 24f), new Vector2(-240f, 264f), TextAlignmentOptions.Left);

            Button[] nodes = new Button[3];
            TMP_Text[] labels = new TMP_Text[3];
            string[] nodeNames = { "铁卫 · 重击", "游侠 · 疾风", "秘术 · 蚀刻" };
            for (int i = 0; i < 3; i++)
            {
                float x = (i - 1) * 340f;
                RectTransform node = BattleSystemPanelBuilder.CreateRect(
                    "Node" + i, page.transform, new Vector2(0.5f, 0.5f), new Vector2(x, 120f), new Vector2(260f, 72f));
                Image bg = node.gameObject.AddComponent<Image>();
                bg.color = ButtonColor;
                Button button = node.gameObject.AddComponent<Button>();
                button.targetGraphic = bg;
                TextMeshProUGUI label = T5Util.NewText(
                    "Label", node, nodeNames[i], 20f, TextColor, new Vector2(240f, 32f), Vector2.zero);
                ApplyFont(label);
                nodes[i] = button;
                labels[i] = label;
            }

            TextMeshProUGUI descTitle = T5Util.NewText(
                "DescriptionTitleText", page.transform, "技能节点", 19f, new Color(0.9f, 0.86f, 0.66f),
                new Vector2(600f, 28f), new Vector2(0f, 30f), TextAlignmentOptions.Left);
            TextMeshProUGUI desc = T5Util.NewText(
                "DescriptionText", page.transform, string.Empty, 15f, TextColor,
                new Vector2(760f, 120f), new Vector2(0f, -50f), TextAlignmentOptions.TopLeft);
            desc.enableWordWrapping = true;
            TextMeshProUGUI notice = T5Util.NewText(
                "NoticeText", page.transform, SkillTreePlaceholderUI.PlaceholderNotice, 14f, new Color(1f, 0.78f, 0.5f),
                new Vector2(760f, 48f), new Vector2(0f, -150f), TextAlignmentOptions.Left);

            RectTransform addRect = BattleSystemPanelBuilder.CreateRect(
                "AddPointButton", page.transform, new Vector2(0.5f, 0.5f), new Vector2(0f, -240f), new Vector2(180f, 52f));
            Image addBg = addRect.gameObject.AddComponent<Image>();
            addBg.color = ButtonColor;
            Button addButton = addRect.gameObject.AddComponent<Button>();
            addButton.targetGraphic = addBg;
            TextMeshProUGUI addLabel = T5Util.NewText(
                "Label", addRect, "加点", 20f, TextColor, new Vector2(160f, 30f), Vector2.zero);
            ApplyFont(addLabel);

            SkillTreePlaceholderUI tree = page.AddComponent<SkillTreePlaceholderUI>();
            SerializedObject so = new SerializedObject(tree);
            T5Util.SetObject(so, "titleText", title);
            T5Util.SetObject(so, "pointsText", points);
            T5Util.SetObject(so, "pointsHintText", pointsHint);
            T5Util.SetObject(so, "descriptionTitleText", descTitle);
            T5Util.SetObject(so, "descriptionText", desc);
            T5Util.SetObject(so, "noticeText", notice);
            T5Util.SetObject(so, "addPointButton", addButton);
            T5Util.SetObject(so, "addPointLabel", addLabel);
            SetObjectArray(so, "nodeButtons", nodes);
            SetObjectArray(so, "nodeLabels", labels);
            T5Util.Apply(so);

            page.SetActive(false);
            return tree;
        }

        // ───────────────────────────── 确认弹窗 ─────────────────────────────

        private static ConfirmDialogUI BuildConfirmDialog(Transform canvas)
        {
            bool created;
            GameObject go = GetOrCreatePanel(canvas, ConfirmDialogName, out created);
            if (go.GetComponent<CanvasGroup>() == null) go.AddComponent<CanvasGroup>();

            ConfirmDialogUI dialog = go.GetComponent<ConfirmDialogUI>();
            if (dialog == null) dialog = go.AddComponent<ConfirmDialogUI>();

            if (!created && go.transform.childCount > 0)
            {
                // 旧场景里已经有一套小尺寸弹窗：就地放大，避免中文正文被底板裁掉。
                NormalizeConfirmDialogLayout(go.transform);
                dialog.BringToFront();
                return dialog;
            }

            RectTransform root = (RectTransform)go.transform;
            Image backdrop = BattleSystemPanelBuilder.CreateBackdrop(root, 0.55f);
            RectTransform plate = BattleSystemPanelBuilder.CreatePlate(root, DialogPlateSize, PlateColor);
            TextMeshProUGUI title = BattleSystemPanelBuilder.CreateText(
                "Title", plate, 40f, TextAlignmentOptions.Center, new Vector2(0f, 176f), new Vector2(810f, 58f), TextColor);
            ApplyFont(title);
            TextMeshProUGUI body = BattleSystemPanelBuilder.CreateText(
                "Body", plate, 24f, TextAlignmentOptions.TopLeft, new Vector2(0f, 16f), new Vector2(830f, 250f), TextColor);
            body.enableWordWrapping = true;
            ApplyFont(body);

            TextMeshProUGUI confirmLabel;
            Button confirm = BattleSystemPanelBuilder.CreateButton(
                "Btn_Confirm", plate, new Vector2(150f, -176f), new Vector2(260f, 64f), "确定放弃", AbandonColor, out confirmLabel);
            ApplyFont(confirmLabel);
            TextMeshProUGUI cancelLabel;
            Button cancel = BattleSystemPanelBuilder.CreateButton(
                "Btn_Cancel", plate, new Vector2(-150f, -176f), new Vector2(260f, 64f), "再想想", ButtonColor, out cancelLabel);
            ApplyFont(cancelLabel);

            dialog.ConfigureBindings(go, backdrop, title, body, confirm, cancel, confirmLabel, cancelLabel);

            // 二次确认必须盖在暂停菜单 / 设置面板之上（同级最后一个子节点 = 最后绘制）。
            dialog.BringToFront();

            if (created)
            {
                Log("新建放弃撤离二次确认弹窗");
            }

            return dialog;
        }

        private static readonly Vector2 DialogPlateSize = new Vector2(920f, 480f);

        /// <summary>把历史小尺寸确认弹窗就地修正到当前尺寸（中文正文不再被底板裁掉）。</summary>
        private static void NormalizeConfirmDialogLayout(Transform root)
        {
            RectTransform plate = root.Find("Plate") as RectTransform;
            if (plate == null)
            {
                return;
            }

            plate.sizeDelta = DialogPlateSize;

            RectTransform title = plate.Find("Title") as RectTransform;
            if (title != null)
            {
                title.anchoredPosition = new Vector2(0f, 176f);
                title.sizeDelta = new Vector2(810f, 58f);
                TextMeshProUGUI titleText = title.GetComponent<TextMeshProUGUI>();
                if (titleText != null) titleText.fontSize = 40f;
            }

            RectTransform body = plate.Find("Body") as RectTransform;
            if (body != null)
            {
                body.anchoredPosition = new Vector2(0f, 16f);
                body.sizeDelta = new Vector2(830f, 250f);
                TextMeshProUGUI bodyText = body.GetComponent<TextMeshProUGUI>();
                if (bodyText != null) bodyText.fontSize = 24f;
            }

            RectTransform confirm = plate.Find("Btn_Confirm") as RectTransform;
            if (confirm != null)
            {
                confirm.anchoredPosition = new Vector2(150f, -176f);
                confirm.sizeDelta = new Vector2(260f, 64f);
            }

            RectTransform cancel = plate.Find("Btn_Cancel") as RectTransform;
            if (cancel != null)
            {
                cancel.anchoredPosition = new Vector2(-150f, -176f);
                cancel.sizeDelta = new Vector2(260f, 64f);
            }

            Log("就地放大历史确认弹窗（Plate 920×480）");
        }

        // ───────────────────────────── 战斗内设置面板 ─────────────────────────────

        private static SettingsPanelUI BuildSettingsPanel(Transform canvas)
        {
            bool created;
            GameObject go = GetOrCreatePanel(canvas, SettingsPanelName, out created);
            if (go.GetComponent<CanvasGroup>() == null) go.AddComponent<CanvasGroup>();

            SettingsPanelUI panel = go.GetComponent<SettingsPanelUI>();
            if (panel == null) panel = go.AddComponent<SettingsPanelUI>();

            if (created)
            {
                BuildSettingsLayout(go.transform);
            }

            panel.ConfigurePanelGroup(UIPanelGroup.BattleSystemModal);

            SerializedObject so = new SerializedObject(panel);
            T5Util.SetEnum(so, "panelGroup", (int)UIPanelGroup.BattleSystemModal);
            T5Util.SetInt(so, "defaultVolume", 100);
            T5Util.SetInt(so, "defaultPage", 0);
            T5Util.Apply(so);

            if (created)
            {
                Log("新建战斗内设置面板（SettingWindow/Plate/PageArea/Page_Basic 命名与主菜单一致）");
            }

            return panel;
        }

        private static void BuildSettingsLayout(Transform root)
        {
            Image backdrop = BattleSystemPanelBuilder.CreateBackdrop(root, 0.62f);
            backdrop.transform.SetAsFirstSibling();

            RectTransform window = BattleSystemPanelBuilder.CreateRect(
                "SettingWindow", root, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(880f, 600f));
            RectTransform plate = BattleSystemPanelBuilder.CreateRect(
                "Plate", window, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(860f, 580f));
            Image plateImage = plate.gameObject.AddComponent<Image>();
            plateImage.color = PlateColor;

            TextMeshProUGUI title = BattleSystemPanelBuilder.CreateText(
                "Title", plate, 34f, TextAlignmentOptions.Left, new Vector2(-320f, 240f), new Vector2(300f, 44f), TextColor);
            title.text = "设置";
            ApplyFont(title);

            RectTransform pageArea = BattleSystemPanelBuilder.CreateRect(
                "PageArea", plate, new Vector2(0.5f, 0.5f), new Vector2(0f, -20f), new Vector2(800f, 440f));

            // ——— 第 0 页：基础设置 ———
            RectTransform basic = BattleSystemPanelBuilder.CreateRect(
                "Page_Basic", pageArea, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(780f, 420f));

            TextMeshProUGUI volumeLabel = BattleSystemPanelBuilder.CreateText(
                "Text_VolumeLabel", basic, 20f, TextAlignmentOptions.Left, new Vector2(-280f, 120f),
                new Vector2(160f, 32f), TextColor);
            volumeLabel.text = "主音量";
            ApplyFont(volumeLabel);

            RectTransform sliderRect = BattleSystemPanelBuilder.CreateRect(
                "Slider_Volume", basic, new Vector2(0.5f, 0.5f), new Vector2(30f, 120f), new Vector2(420f, 26f));
            Image sliderBg = BattleSystemPanelBuilder.CreateBackdrop(sliderRect, 0.35f);
            sliderBg.transform.SetAsFirstSibling();
            Slider slider = sliderRect.gameObject.AddComponent<Slider>();
            slider.targetGraphic = sliderBg;
            slider.minValue = 0f;
            slider.maxValue = 100f;
            slider.wholeNumbers = true;

            GameObject valueGo = new GameObject("Text_VolumeValue", typeof(RectTransform));
            valueGo.transform.SetParent(basic, false);
            RectTransform valueRect = (RectTransform)valueGo.transform;
            valueRect.anchorMin = new Vector2(0.5f, 0.5f);
            valueRect.anchorMax = new Vector2(0.5f, 0.5f);
            valueRect.pivot = new Vector2(0.5f, 0.5f);
            valueRect.anchoredPosition = new Vector2(300f, 120f);
            valueRect.sizeDelta = new Vector2(90f, 32f);
            Text valueText = valueGo.AddComponent<Text>();
            valueText.text = "100";
            valueText.fontSize = 20;
            valueText.alignment = TextAnchor.MiddleRight;
            valueText.color = TextColor;
            valueText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            TextMeshProUGUI toastHint = BattleSystemPanelBuilder.CreateText(
                "Hint", basic, 16f, TextAlignmentOptions.Left, new Vector2(-250f, 220f), new Vector2(300f, 28f), MutedColor);
            toastHint.text = "战斗内设置：音量即时预览，保存后写入存档。";
            ApplyFont(toastHint);

            TextMeshProUGUI saveLabel;
            Button saveButton = BattleSystemPanelBuilder.CreateButton(
                "Btn_Save", basic, new Vector2(-120f, -150f), new Vector2(200f, 56f), "保存", ButtonColor, out saveLabel);
            ApplyFont(saveLabel);
            TextMeshProUGUI resetLabel;
            Button resetButton = BattleSystemPanelBuilder.CreateButton(
                "Btn_Reset", basic, new Vector2(120f, -150f), new Vector2(200f, 56f), "重置", ButtonColor, out resetLabel);
            ApplyFont(resetLabel);

            GameObject toastGo = new GameObject("Text_Toast", typeof(RectTransform));
            toastGo.transform.SetParent(basic, false);
            RectTransform toastRect = (RectTransform)toastGo.transform;
            toastRect.anchorMin = new Vector2(0.5f, 0.5f);
            toastRect.anchorMax = new Vector2(0.5f, 0.5f);
            toastRect.pivot = new Vector2(0.5f, 0.5f);
            toastRect.anchoredPosition = new Vector2(0f, -210f);
            toastRect.sizeDelta = new Vector2(600f, 28f);
            Text toastText = toastGo.AddComponent<Text>();
            toastText.text = string.Empty;
            toastText.fontSize = 18;
            toastText.alignment = TextAnchor.MiddleCenter;
            toastText.color = new Color(1f, 0.9f, 0.55f, 1f);
            toastText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            // ——— 第 1 页：键位设置（占位）———
            RectTransform keys = BattleSystemPanelBuilder.CreateRect(
                "Page_Keys", pageArea, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(780f, 420f));
            TextMeshProUGUI keysHint = BattleSystemPanelBuilder.CreateText(
                "Text_KeyHint", keys, 20f, TextAlignmentOptions.Center, Vector2.zero, new Vector2(700f, 80f), MutedColor);
            keysHint.text = "键位设置由主菜单设置面板提供，战斗内暂不开放编辑。";
            ApplyFont(keysHint);
            keys.gameObject.SetActive(false);

            // ——— 关闭按钮（放在窗口右上角，不进 PageArea）———
            TextMeshProUGUI closeLabel;
            Button closeButton = BattleSystemPanelBuilder.CreateButton(
                "Btn_Close", plate, new Vector2(380f, 250f), new Vector2(120f, 44f), "关闭 (Esc)", ButtonColor, out closeLabel);
            ApplyFont(closeLabel);

            // 引用通过构建期显式赋值（ResolveRefs 只在字段为空时兜底，显式赋值更稳）。
            SettingsPanelUI panel = root.GetComponent<SettingsPanelUI>();
            if (panel != null)
            {
                SerializedObject panelSo = new SerializedObject(panel);
                T5Util.SetObject(panelSo, "closeButton", closeButton);
                T5Util.SetObject(panelSo, "saveButton", saveButton);
                T5Util.SetObject(panelSo, "resetButton", resetButton);
                T5Util.SetObject(panelSo, "toastText", toastText);
                T5Util.SetObject(panelSo, "volumeSlider", slider);
                T5Util.SetObject(panelSo, "volumeValueText", valueText);
                T5Util.SetObject(panelSo, "pageBasic", basic.gameObject);
                T5Util.SetObject(panelSo, "pageKeys", keys.gameObject);
                T5Util.Apply(panelSo);
            }
        }

        // ───────────────────────────── 暂停菜单 / 协调器 ─────────────────────────────

        private static PausePanelUI BuildPausePanel(Transform canvas, ConfirmDialogUI dialog, SettingsPanelUI settings)
        {
            bool created;
            GameObject go = GetOrCreatePanel(canvas, PausePanelName, out created);
            if (go.GetComponent<CanvasGroup>() == null) go.AddComponent<CanvasGroup>();

            PausePanelUI panel = go.GetComponent<PausePanelUI>();
            if (panel == null) panel = go.AddComponent<PausePanelUI>();

            if (created)
            {
                RectTransform root = (RectTransform)go.transform;
                Image backdrop = BattleSystemPanelBuilder.CreateBackdrop(root, 0.72f);
                RectTransform plate = BattleSystemPanelBuilder.CreatePlate(root, new Vector2(760f, 480f), PlateColor);
                TextMeshProUGUI title = BattleSystemPanelBuilder.CreateText(
                    "Title", plate, 46f, TextAlignmentOptions.Center, new Vector2(0f, 172f), new Vector2(600f, 60f), TextColor);
                TextMeshProUGUI status = BattleSystemPanelBuilder.CreateText(
                    "Status", plate, 22f, TextAlignmentOptions.Center, new Vector2(0f, 116f), new Vector2(680f, 40f), MutedColor);
                TextMeshProUGUI hint = BattleSystemPanelBuilder.CreateText(
                    "Hint", plate, 20f, TextAlignmentOptions.Center, new Vector2(0f, -200f), new Vector2(600f, 32f), MutedColor);
                TextMeshProUGUI resumeLabel;
                Button resume = BattleSystemPanelBuilder.CreateButton(
                    "Btn_Resume", plate, new Vector2(0f, 32f), new Vector2(380f, 66f), "继续游戏", ButtonColor, out resumeLabel);
                TextMeshProUGUI settingsLabel;
                Button settingsButton = BattleSystemPanelBuilder.CreateButton(
                    "Btn_Settings", plate, new Vector2(0f, -50f), new Vector2(380f, 66f), "游戏设置", ButtonColor, out settingsLabel);
                TextMeshProUGUI abandonLabel;
                Button abandon = BattleSystemPanelBuilder.CreateButton(
                    "Btn_Abandon", plate, new Vector2(0f, -132f), new Vector2(380f, 66f), "放弃撤离", AbandonColor, out abandonLabel);

                ApplyFont(title);
                ApplyFont(status);
                ApplyFont(hint);
                ApplyFont(resumeLabel);
                ApplyFont(settingsLabel);
                ApplyFont(abandonLabel);

                panel.ConfigureBindings(go, backdrop, title, status, hint, resume, settingsButton, abandon,
                    resumeLabel, settingsLabel, abandonLabel, dialog, settings);
            }
            else
            {
                panel.BindConfirmDialog(dialog);
                panel.BindSettingsPanel(settings);
            }

            SyncPausePanelCopy(panel);
            Log(created ? "新建暂停菜单（继续游戏 / 游戏设置 / 放弃撤离，无重开与读档）" : "复用已有暂停菜单");
            return panel;
        }

        /// <summary>
        /// 把 PausePanelUI 当前的文案默认值写回场景实例。
        /// 为什么需要：暂停面板是场景级叠加层，字符串字段一旦序列化就沿用旧值；M4 已把
        /// statusLine / abandonConfirmBody 改成「快速离场 / 测试与试玩阶段」口径，复用旧节点时
        /// 必须覆盖，否则 battle.unity / battle_test.unity 仍会显示「放弃撤离会立即结束本局」的旧说明。
        /// 这里在内存里实例化一份未序列化的组件读取 C# 字段初始值，避免构建器手抄文案后与运行时代码漂移。
        /// </summary>
        private static void SyncPausePanelCopy(PausePanelUI panel)
        {
            if (panel == null) return;

            GameObject defaultsGo = new GameObject("__PausePanelCopyDefaults__");
            defaultsGo.SetActive(false);
            PausePanelUI defaults = defaultsGo.AddComponent<PausePanelUI>();
            SerializedObject defaultsSo = new SerializedObject(defaults);
            SerializedProperty statusProperty = defaultsSo.FindProperty("statusLine");
            SerializedProperty hintProperty = defaultsSo.FindProperty("hintLine");
            SerializedProperty bodyProperty = defaultsSo.FindProperty("abandonConfirmBody");
            string statusLine = statusProperty != null ? statusProperty.stringValue : string.Empty;
            string hintLine = hintProperty != null ? hintProperty.stringValue : string.Empty;
            string body = bodyProperty != null ? bodyProperty.stringValue : string.Empty;
            UnityEngine.Object.DestroyImmediate(defaultsGo);

            SerializedObject so = new SerializedObject(panel);
            if (!string.IsNullOrEmpty(statusLine)) T5Util.SetString(so, "statusLine", statusLine);
            if (!string.IsNullOrEmpty(body)) T5Util.SetString(so, "abandonConfirmBody", body);
            T5Util.Apply(so);

            // 顺带刷新场景里 TMP 的序列化预览文本：运行时会由 Assemble/Open 覆盖，
            // 但编辑期与静态审计看到的仍应是新口径，避免场景文件里残留「本局进度尚未结算」。
            SerializedProperty statusTextProperty = so.FindProperty("statusText");
            TextMeshProUGUI statusText = statusTextProperty != null ? statusTextProperty.objectReferenceValue as TextMeshProUGUI : null;
            if (statusText != null && !string.IsNullOrEmpty(statusLine))
            {
                statusText.text = statusLine;
                EditorUtility.SetDirty(statusText);
            }

            SerializedProperty hintTextProperty = so.FindProperty("hintText");
            TextMeshProUGUI hintText = hintTextProperty != null ? hintTextProperty.objectReferenceValue as TextMeshProUGUI : null;
            if (hintText != null && !string.IsNullOrEmpty(hintLine))
            {
                hintText.text = hintLine;
                EditorUtility.SetDirty(hintText);
            }
        }

        private static BattlePauseCoordinator BuildPauseCoordinator(
            Transform canvas,
            PausePanelUI pause,
            ConfirmDialogUI dialog,
            SettingsPanelUI settings,
            BattleLootUICoordinator loot)
        {
            BattlePauseCoordinator coordinator = canvas.GetComponent<BattlePauseCoordinator>();
            if (coordinator == null)
            {
                coordinator = canvas.gameObject.AddComponent<BattlePauseCoordinator>();
            }

            SerializedObject so = new SerializedObject(coordinator);
            T5Util.SetObject(so, "pausePanel", pause);
            T5Util.SetObject(so, "confirmDialog", dialog);
            T5Util.SetObject(so, "settingsPanel", settings);
            T5Util.SetObject(so, "lootCoordinator", loot);
            T5Util.SetBool(so, "enableEscapeHotkey", true);
            T5Util.SetBool(so, "autoResolveReferences", true);
            T5Util.Apply(so);

            return coordinator;
        }

        // ───────────────────────────── 日志 ─────────────────────────────

        private static void Log(string message)
        {
            string line = "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message;
            Report.AppendLine(line);
            try { File.AppendAllText(LogPath, line + "\n"); } catch { }
            Debug.Log("[Phase24] " + message);
        }

        private static void Fail(string message)
        {
            Log("ERROR " + message);
            T5Util.Status("phase24:error " + message);
            Debug.LogError("[Phase24] " + message);
        }
    }
}
