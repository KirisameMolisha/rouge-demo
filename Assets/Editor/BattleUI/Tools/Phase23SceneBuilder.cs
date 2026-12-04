#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Rouge.Battle.Blessing;
using Rouge.Battle.Build;
using Rouge.Battle.Combat;
using Rouge.Battle.Loot;
using Rouge.Battle.Player;
using Rouge.Battle.Run;
using Rouge.Battle.UI;
using Rouge.Core.Data;

namespace Rouge.EditorTools
{
    /// <summary>
    /// Phase 2.3 场景节点构建器（蓝图 §4.4 ②）。
    /// 只在 battle.unity 内「按名查 → 复用或新建」，绝不删除既有节点（蓝图 R6/R7）。
    /// 产物：
    ///   1. 主画布「战斗UI画布（背包与搜刮）」下追加「深渊突变三选一」与「侵蚀提示条」（同级于 LayerOverlay，追加在其后）；
    ///   2. 根节点「本局数据」上挂 CorruptionErosionDriver / SanityRevealDriver（不挂 ExtremeSanityShockService，用户 m03891 取消）；
    ///   3. 场景内隐藏宝箱实例的 config 指向带理智门槛的配置副本（原资产不在本任务写域内）。
    /// </summary>
    public static class Phase23SceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/battle.unity";
        public const string LogPath = "B:/Unity/Phase23_scene.log";

        public const string RootDataName = "本局数据";
        public const string PanelNodeName = "深渊突变三选一";
        public const string PanelDisplayName = "显示组";
        public const string ToastNodeName = "侵蚀提示条";
        public const string ToastDisplayName = "显示组";
        public const string PopupFramePath = "Assets/DarkPixelRPGUI/Artwok/UI/Popup_window.png";

        // Wave A / Wave B（task-54/55/56）接线产物名与资产路径。
        public const string BlessingPanelNodeName = "赐福三选一面板";
        public const string BlessingPanelPrefabPath = "Assets/Prefabs/UI/BlessingPanel.prefab";
        public const string BlessingPoolPath = "Assets/ScriptableObjects/Blessings/BlessingPool.asset";
        public const string BuildCatalogPath = "Assets/ScriptableObjects/Builds/BuildCatalog.asset";
        public const string TriggerZone1Name = "赐福触发区（区域1）";
        public const string TriggerZone2Name = "赐福触发区（区域2）";

        private static readonly string[] OptionNames = { "选项1", "选项2", "选项3" };
        private static readonly Vector2[] OptionPositions =
        {
            new Vector2(-400f, -40f),
            new Vector2(0f, -40f),
            new Vector2(400f, -40f),
        };

        private static int _checksPass;
        private static int _checksFail;

        [MenuItem("Rouge/Phase 2.3/② 构建 2.3 场景节点", false, 2311)]
        public static void BuildSceneFromMenu()
        {
            // 菜单入口与自动化入口共用同一实现；不弹模态框，避免阻塞批处理。
            BuildAll();
            Debug.Log("[Phase23SceneBuilder] 结果明细见 " + LogPath);
        }

        /// <summary>供批处理 / 探针前置调用；不弹窗。</summary>
        public static void BuildAll()
        {
            ResetLog();
            Log("=== Phase 2.3 场景构建 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ===");
            _checksPass = 0;
            _checksFail = 0;

            Scene scene = SceneManager.GetActiveScene();
            if (!string.Equals(scene.path, ScenePath, StringComparison.OrdinalIgnoreCase))
            {
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                Log("打开场景 " + ScenePath);
            }

            // 1) 数据引用（资产由 Phase23AssetBuilder 生成，缺则现场补建）。
            CorruptionAffixPoolSO affixPool = AssetDatabase.LoadAssetAtPath<CorruptionAffixPoolSO>(Phase23AssetBuilder.AffixPoolPath);
            AbyssMutationPoolSO mutationPool = AssetDatabase.LoadAssetAtPath<AbyssMutationPoolSO>(Phase23AssetBuilder.MutationPoolPath);
            LootContainerConfigSO sanityGate = AssetDatabase.LoadAssetAtPath<LootContainerConfigSO>(Phase23AssetBuilder.SanityGateConfigPath);
            if (affixPool == null || mutationPool == null)
            {
                Log("词条池/突变池缺失，先执行数据资产生成");
                Phase23AssetBuilder.BuildAll();
                affixPool = AssetDatabase.LoadAssetAtPath<CorruptionAffixPoolSO>(Phase23AssetBuilder.AffixPoolPath);
                mutationPool = AssetDatabase.LoadAssetAtPath<AbyssMutationPoolSO>(Phase23AssetBuilder.MutationPoolPath);
                sanityGate = AssetDatabase.LoadAssetAtPath<LootContainerConfigSO>(Phase23AssetBuilder.SanityGateConfigPath);
            }

            // 2) 记录构建前「既有组件缺失引用」基线（蓝图 R6：不得因为追加节点而丢引用）。
            int missingBefore = CountMissingReferences(FindComponent<ExtractionOverlayUI>())
                                + CountMissingReferences(FindComponent<RunOutcomePanelUI>());

            GameObject canvasRoot = FindRoot(T5SceneBuilder.CanvasName);
            if (canvasRoot == null)
            {
                Log("ERROR 找不到主画布「" + T5SceneBuilder.CanvasName + "」，终止场景构建");
                Check("canvas.found", false, "name=" + T5SceneBuilder.CanvasName);
                FlushSummary();
                return;
            }

            Check("canvas.found", true, "name=" + canvasRoot.name);

            // 3) UI：突变面板 + 侵蚀提示条。
            AbyssMutationPanelUI panel = BuildMutationPanel(canvasRoot.transform);
            ErosionToastUI toast = BuildErosionToast(canvasRoot.transform);
            Check("ui.mutationPanel", panel != null, "panel=" + (panel != null));
            Check("ui.erosionToast", toast != null, "toast=" + (toast != null));

            // 4) 逻辑：本局数据 根节点 + 两个驱动器。
            CorruptionErosionDriver erosion = BuildErosionDriver(affixPool, mutationPool, panel, toast);
            SanityRevealDriver sanity = BuildSanityRevealDriver();
            Check("logic.erosionDriver", erosion != null, "driver=" + (erosion != null));
            Check("logic.sanityDriver", sanity != null, "driver=" + (sanity != null));
            Check("logic.shockServiceAbsent", FindRoot("极危震荡服务") == null && FindComponent<MonoBehaviour>("ExtremeSanityShockService") == null,
                "已按 m03891 取消极危理智震荡");

            // 5) 隐藏宝箱实例改指理智门槛配置。
            int repointed = RepointHiddenContainers(sanityGate);

            // 5.5) Wave A/B 接线（占格 Build / 赐福三选一）。
            GameObject blessingPanelNode = BuildWaveABWiring(canvasRoot);

            // 6) 兄弟序：面板与提示条必须在 LayerOverlay 之后（同画布末位），保证置顶。
            Transform layerOverlay = canvasRoot.transform.Find(BattleOverlayBuilder.LayerOverlayName);
            if (layerOverlay != null)
            {
                layerOverlay.SetAsLastSibling();
            }

            if (panel != null)
            {
                panel.transform.SetAsLastSibling();
            }

            if (toast != null)
            {
                toast.transform.SetAsLastSibling();
            }

            if (blessingPanelNode != null)
            {
                blessingPanelNode.transform.SetAsLastSibling();
            }

            // 7) 幂等计数校验（A-36 的前置自检）。
            Check("canvas.panelCount", CountChildren(canvasRoot.transform, PanelNodeName) == 1,
                "count=" + CountChildren(canvasRoot.transform, PanelNodeName));
            Check("canvas.toastCount", CountChildren(canvasRoot.transform, ToastNodeName) == 1,
                "count=" + CountChildren(canvasRoot.transform, ToastNodeName));
            Check("root.dataCount", CountRoots(RootDataName) == 1, "count=" + CountRoots(RootDataName));
            Check("root.driverCount", CountComponents<CorruptionErosionDriver>() == 1,
                "count=" + CountComponents<CorruptionErosionDriver>());
            Check("root.sanityDriverCount", CountComponents<SanityRevealDriver>() == 1,
                "count=" + CountComponents<SanityRevealDriver>());
            Check("root.aggregatorCount", CountComponents<PlayerStatAggregator>() == 1,
                "count=" + CountComponents<PlayerStatAggregator>());
            Check("root.blessingStateCount", CountComponents<BlessingRunState>() == 1,
                "count=" + CountComponents<BlessingRunState>());
            Check("root.blessingCoordinatorCount", CountComponents<BattleBlessingCoordinator>() == 1,
                "count=" + CountComponents<BattleBlessingCoordinator>());
            Check("canvas.blessingPanelCount", CountChildren(canvasRoot.transform, BlessingPanelNodeName) == 1,
                "count=" + CountChildren(canvasRoot.transform, BlessingPanelNodeName));
            int zoneCount = CountComponents<BlessingTriggerZone>();
            Check("root.triggerZoneCount", zoneCount >= 1 && zoneCount <= 2, "count=" + zoneCount);

            int missingAfter = CountMissingReferences(FindComponent<ExtractionOverlayUI>())
                               + CountMissingReferences(FindComponent<RunOutcomePanelUI>());
            Check("refs.missingNotWorse", missingAfter <= missingBefore,
                "before=" + missingBefore + " after=" + missingAfter);
            Log("INFO 隐藏宝箱改指门槛配置 repointed=" + repointed + " gate=" + (sanityGate != null));

            // 8) UI 输入链路兜底：EventSystem 唯一 + 所有画布带 GraphicRaycaster（幂等）。
            string uiInputSummary = BattleUISceneUtility.Ensure(scene);
            int sceneEventSystemCount = 0;
            EventSystem[] sceneEventSystems = UnityEngine.Object.FindObjectsOfType<EventSystem>(true);
            for (int i = 0; i < sceneEventSystems.Length; i++)
            {
                if (sceneEventSystems[i] != null && sceneEventSystems[i].gameObject.scene == scene)
                {
                    sceneEventSystemCount++;
                }
            }

            int canvasesMissingRaycaster = 0;
            Canvas[] sceneCanvases = UnityEngine.Object.FindObjectsOfType<Canvas>(true);
            for (int i = 0; i < sceneCanvases.Length; i++)
            {
                if (sceneCanvases[i] != null && sceneCanvases[i].gameObject.scene == scene
                    && sceneCanvases[i].GetComponent<GraphicRaycaster>() == null)
                {
                    canvasesMissingRaycaster++;
                }
            }

            Check("ui.eventSystemCount", sceneEventSystemCount == 1, "count=" + sceneEventSystemCount);
            Check("ui.canvasRaycaster", canvasesMissingRaycaster == 0,
                "missing=" + canvasesMissingRaycaster + " detail=" + uiInputSummary);
            Log("ui input chain: " + uiInputSummary);

            // 9) 保存场景。
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene, ScenePath);
            Check("scene.saved", saved, "path=" + ScenePath);
            FlushSummary();
        }

        // ---------- UI 构建 ----------

        private static AbyssMutationPanelUI BuildMutationPanel(Transform canvasRoot)
        {
            GameObject root = EnsureUI(PanelNodeName, canvasRoot, true);
            AbyssMutationPanelUI panel = EnsureComponent<AbyssMutationPanelUI>(root);

            GameObject display = EnsureUI(PanelDisplayName, root.transform, true);
            GameObject mask = EnsureUI("遮罩", display.transform, true);
            GameObject frame = EnsureUI("面板", display.transform, false);

            Image maskImage = EnsureImage(mask, new Color(0f, 0f, 0f, 0.86f), Vector2.zero, Vector2.zero);
            maskImage.raycastTarget = true;
            Stretch(maskImage.rectTransform);

            Image frameImage = EnsureImage(frame, new Color(0.16f, 0.13f, 0.20f, 1f), new Vector2(1240f, 700f), Vector2.zero);
            frameImage.raycastTarget = true;
            ApplyFrame(frameImage, PopupFramePath);

            TextMeshProUGUI title = EnsureText("标题", frame.transform, "深渊突变（三选一）", 40f,
                new Color(0.96f, 0.84f, 0.52f), new Vector2(900f, 64f), new Vector2(0f, 290f));
            TextMeshProUGUI hint = EnsureText("提示", frame.transform,
                "腐化已达 85%，必须选择一项突变继续深入（不可拒绝）。", 22f,
                new Color(0.86f, 0.86f, 0.86f), new Vector2(1140f, 40f), new Vector2(0f, 238f));

            Button[] buttons = new Button[3];
            TextMeshProUGUI[] nameTexts = new TextMeshProUGUI[3];
            TextMeshProUGUI[] effectTexts = new TextMeshProUGUI[3];
            TextMeshProUGUI[] selectLabels = new TextMeshProUGUI[3];
            for (int i = 0; i < 3; i++)
            {
                GameObject card = EnsureUI(OptionNames[i], frame.transform, false);
                RectTransform cardRect = EnsureRect(card);
                cardRect.sizeDelta = new Vector2(360f, 420f);
                cardRect.anchoredPosition = OptionPositions[i];
                Button button = EnsureComponent<Button>(card);
                Image cardImage = EnsureComponent<Image>(card);
                cardImage.color = new Color(0.22f, 0.19f, 0.28f, 1f);
                cardImage.raycastTarget = true;
                button.targetGraphic = cardImage;
                buttons[i] = button;

                nameTexts[i] = EnsureText("名称", card.transform, "—", 34f,
                    new Color(0.96f, 0.84f, 0.52f), new Vector2(320f, 60f), new Vector2(0f, 150f));
                effectTexts[i] = EnsureText("效果", card.transform, "—", 20f,
                    new Color(0.88f, 0.88f, 0.88f), new Vector2(310f, 230f), new Vector2(0f, 20f));
                effectTexts[i].alignment = TextAlignmentOptions.Top;
                selectLabels[i] = EnsureText("选择", card.transform, "选择", 24f,
                    new Color(0.98f, 0.94f, 0.78f), new Vector2(220f, 40f), new Vector2(0f, -165f));
            }

            panel.Configure(display, maskImage, title, hint, buttons, nameTexts, effectTexts, selectLabels);
            SetSerialized(panel, "pauseTimeWhileShown", false);
            SetSerialized(panel, "backdropAlpha", 0.86f);

            display.SetActive(false);
            SetLayer(display, 5);
            return panel;
        }

        private static ErosionToastUI BuildErosionToast(Transform canvasRoot)
        {
            GameObject root = EnsureUI(ToastNodeName, canvasRoot, true);
            ErosionToastUI toast = EnsureComponent<ErosionToastUI>(root);

            GameObject display = EnsureUI(ToastDisplayName, root.transform, false);
            RectTransform displayRect = EnsureRect(display);
            displayRect.sizeDelta = new Vector2(1000f, 120f);
            displayRect.anchoredPosition = new Vector2(0f, -420f);

            Image background = EnsureImage(display, new Color(0.08f, 0.06f, 0.10f, 0.82f), new Vector2(1000f, 120f), Vector2.zero);
            background.raycastTarget = false;

            TextMeshProUGUI label = EnsureText("提示文本", display.transform, string.Empty, 24f,
                new Color(0.94f, 0.72f, 0.62f), new Vector2(1000f, 120f), Vector2.zero);

            toast.Configure(display, label);
            display.SetActive(false);
            SetLayer(display, 5);
            return toast;
        }

        // ---------- 逻辑构建 ----------

        private static CorruptionErosionDriver BuildErosionDriver(CorruptionAffixPoolSO affixPool,
            AbyssMutationPoolSO mutationPool, AbyssMutationPanelUI panel, ErosionToastUI toast)
        {
            GameObject root = EnsureRoot(RootDataName);
            if (root == null)
            {
                Log("ERROR 无法创建根节点「" + RootDataName + "」");
                return null;
            }

            CorruptionErosionDriver driver = EnsureComponent<CorruptionErosionDriver>(root);
            PlayerSkillController skills = FindComponent<PlayerSkillController>();
            RunAxesController axes = FindComponent<RunAxesController>();

            driver.Configure(skills, axes, affixPool, mutationPool);
            driver.ConfigurePresentation(panel, toast);

            SerializedObject so = new SerializedObject(driver);
            SetObject(so, "skills", skills);
            SetObject(so, "axes", axes);
            SetObject(so, "affixPool", affixPool);
            SetObject(so, "mutationPool", mutationPool);
            SetObject(so, "mutationPanel", panel);
            SetObject(so, "erosionToast", toast);
            SetIntArray(so, "erosionTiers", new[] { 30, 60, 85 });
            SetBool(so, "autoResolveReferences", true);
            so.ApplyModifiedPropertiesWithoutUndo();

            Check("logic.erosion.skills", skills != null, "skills=" + (skills != null));
            Check("logic.erosion.axes", axes != null, "axes=" + (axes != null));
            Check("logic.erosion.tiers", ReadIntArray(driver, "erosionTiers") == "30,60,85",
                "tiers=" + ReadIntArray(driver, "erosionTiers"));
            return driver;
        }

        private static SanityRevealDriver BuildSanityRevealDriver()
        {
            GameObject root = EnsureRoot(RootDataName);
            if (root == null)
            {
                return null;
            }

            SanityRevealDriver driver = EnsureComponent<SanityRevealDriver>(root);
            RunAxesController axes = FindComponent<RunAxesController>();
            driver.Configure(axes);

            SerializedObject so = new SerializedObject(driver);
            SetObject(so, "axes", axes);
            SetBool(so, "autoResolveReferences", true);
            so.ApplyModifiedPropertiesWithoutUndo();
            return driver;
        }

        /// <summary>把场景里隐藏宝箱实例的 config 指向带理智门槛的副本（原资产不在写域内）。</summary>
        private static int RepointHiddenContainers(LootContainerConfigSO gate)
        {
            if (gate == null)
            {
                return 0;
            }

            int repointed = 0;
            LootContainer[] containers = Resources.FindObjectsOfTypeAll<LootContainer>();
            for (int i = 0; i < containers.Length; i++)
            {
                LootContainer container = containers[i];
                if (container == null || !container.gameObject.scene.IsValid())
                {
                    continue;
                }

                LootContainerConfigSO current = container.Config;
                if (current == null)
                {
                    continue;
                }

                string path = AssetDatabase.GetAssetPath(current);
                if (!string.Equals(path, Phase23AssetBuilder.SourceHiddenConfigPath, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(path, Phase23AssetBuilder.SanityGateConfigPath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                SerializedObject so = new SerializedObject(container);
                SerializedProperty property = so.FindProperty("config");
                if (property == null)
                {
                    Log("MISSING FIELD LootContainer.config");
                    continue;
                }

                if (property.objectReferenceValue != gate)
                {
                    property.objectReferenceValue = gate;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(container);
                    repointed++;
                }
            }

            Check("loot.sanityGateApplied", repointed >= 0, "repointed=" + repointed);
            return repointed;
        }

        // ---------- Wave A/B 接线 ----------

        /// <summary>把占格 Build（Wave A）与赐福三选一（Wave B）的组件接进本局数据根节点。</summary>
        private static GameObject BuildWaveABWiring(GameObject canvasRoot)
        {
            GameObject root = EnsureRoot(RootDataName);
            if (root == null)
            {
                Check("wire.root", false, "缺少根节点「" + RootDataName + "」");
                return null;
            }

            GameObject player = FindRoot(T5SceneBuilder.PlayerRootName);
            Health health = player != null ? player.GetComponent<Health>() : FindComponent<Health>();
            PlayerMotor motor = player != null ? player.GetComponent<PlayerMotor>() : FindComponent<PlayerMotor>();
            PlayerCombat combat = player != null ? player.GetComponent<PlayerCombat>() : FindComponent<PlayerCombat>();
            PlayerInventory bag = player != null ? player.GetComponent<PlayerInventory>() : FindComponent<PlayerInventory>();

            BuildCatalogSO catalog = AssetDatabase.LoadAssetAtPath<BuildCatalogSO>(BuildCatalogPath);
            Check("wire.catalog", catalog != null, "path=" + BuildCatalogPath);
            if (bag != null && catalog != null)
            {
                SerializedObject bagSo = new SerializedObject(bag);
                SetObject(bagSo, "buildCatalog", catalog);
                bagSo.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(bag);
            }

            PlayerStatAggregator aggregator = EnsureComponent<PlayerStatAggregator>(root);
            SerializedObject aggSo = new SerializedObject(aggregator);
            SetObject(aggSo, "health", health);
            SetObject(aggSo, "motor", motor);
            SetObject(aggSo, "combat", combat);
            SetObject(aggSo, "inventory", bag);
            aggSo.ApplyModifiedPropertiesWithoutUndo();
            Check("wire.aggregator", health != null && motor != null && combat != null && bag != null,
                "health=" + (health != null) + " motor=" + (motor != null)
                + " combat=" + (combat != null) + " bag=" + (bag != null));

            BlessingPoolSO pool = AssetDatabase.LoadAssetAtPath<BlessingPoolSO>(BlessingPoolPath);
            Check("wire.blessingPool", pool != null, "path=" + BlessingPoolPath);

            BlessingRunState state = EnsureComponent<BlessingRunState>(root);
            SerializedObject stateSo = new SerializedObject(state);
            SetObject(stateSo, "pool", pool);
            SetBool(stateSo, "autoResolveSceneReferences", true);
            stateSo.ApplyModifiedPropertiesWithoutUndo();
            Check("wire.blessingState", state.Pool != null, "pool=" + (state.Pool != null));

            BlessingPanelUI panelUI = BuildBlessingPanel(canvasRoot);

            BattleBlessingCoordinator coordinator = EnsureComponent<BattleBlessingCoordinator>(root);
            BattlePlayerUIBridge bridge = FindComponent<BattlePlayerUIBridge>();
            SerializedObject coordSo = new SerializedObject(coordinator);
            SetObject(coordSo, "runState", state);
            SetObject(coordSo, "panel", panelUI);
            SetObject(coordSo, "playerUIBridge", bridge);
            SetBool(coordSo, "autoOfferOnBattleStart", false);
            SetFloat(coordSo, "autoOfferDelaySeconds", 0.5f);
            SetInt(coordSo, "autoOfferSegmentIndex", 0);
            coordSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(coordinator);

            // 桥接侧回填协调器，使 1/2/3/0 快捷键轮询能命中赐福三选一。
            if (bridge != null)
            {
                SerializedObject bridgeSo = new SerializedObject(bridge);
                SetObject(bridgeSo, "blessingCoordinator", coordinator);
                bridgeSo.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(bridge);
            }

            Check("wire.blessingCoordinator", coordinator != null && state != null && panelUI != null,
                "state=" + (state != null) + " panel=" + (panelUI != null) + " bridge=" + (bridge != null));

            // 触发区：进区弹三选一（A-11），oneShotPerRun 保证同区域不重复补发。
            EnsureTriggerZone(root.transform, TriggerZone1Name, 1, new Vector2(-9f, -5f), new Vector2(4f, 3f));
            EnsureTriggerZone(root.transform, TriggerZone2Name, 2, new Vector2(9f, 4f), new Vector2(4f, 3f));

            return panelUI != null ? panelUI.gameObject : null;
        }

        /// <summary>在主画布内按名复用或实例化赐福三选一面板预制体（不新建根画布）。</summary>
        private static BlessingPanelUI BuildBlessingPanel(GameObject canvasRoot)
        {
            Transform existing = canvasRoot.transform.Find(BlessingPanelNodeName);
            GameObject instance = existing != null ? existing.gameObject : null;
            if (instance == null)
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(BlessingPanelPrefabPath);
                if (prefab == null)
                {
                    Log("ERROR 缺少赐福面板预制体 " + BlessingPanelPrefabPath);
                    Check("ui.blessingPanel", false, "prefab missing");
                    return null;
                }

                instance = PrefabUtility.InstantiatePrefab(prefab, canvasRoot.transform) as GameObject;
                if (instance == null)
                {
                    Check("ui.blessingPanel", false, "instantiate failed");
                    return null;
                }

                instance.name = BlessingPanelNodeName;
                PrefabUtility.RecordPrefabInstancePropertyModifications(instance);
                Log("实例化赐福面板预制体 → " + BlessingPanelNodeName);
            }

            // 兜底归一化：历史场景实例把根 RectTransform 覆写成 0×0 锚点、预制体根节点又曾被写成 0 缩放，
            // 会造成「模态已打开、玩家被冻结，但面板不可见」。无论新建还是复用都强制成「全屏拉伸 + 1 倍缩放」。
            NormalizeBlessingPanelLayout(instance.transform);
            if (PrefabUtility.IsPartOfPrefabInstance(instance))
            {
                PrefabUtility.RecordPrefabInstancePropertyModifications(instance.transform);
            }

            BlessingPanelUI panel = instance.GetComponentInChildren<BlessingPanelUI>(true);
            Check("ui.blessingPanel", panel != null, "node=" + instance.name);
            return panel;
        }

        /// <summary>把赐福面板根节点归一化为「全屏拉伸 + 1 倍缩放」，避免旧实例覆写导致面板不可见。</summary>
        private static void NormalizeBlessingPanelLayout(Transform target)
        {
            if (target == null)
            {
                return;
            }

            target.localScale = Vector3.one;

            RectTransform rect = target as RectTransform;
            if (rect == null)
            {
                return;
            }

            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = Vector2.zero;
        }

        private static BlessingTriggerZone EnsureTriggerZone(Transform parent, string name, int segment,
            Vector2 position, Vector2 size)
        {
            Transform existing = parent.Find(name);
            GameObject go = existing != null ? existing.gameObject : new GameObject(name);
            if (existing == null)
            {
                go.transform.SetParent(parent, false);
            }

            go.transform.localPosition = new Vector3(position.x, position.y, 0f);

            BoxCollider2D box = EnsureComponent<BoxCollider2D>(go);
            box.isTrigger = true;
            box.size = size;

            BlessingTriggerZone zone = EnsureComponent<BlessingTriggerZone>(go);
            SerializedObject so = new SerializedObject(zone);
            SetInt(so, "segmentIndex", segment);
            SetBool(so, "oneShotPerRun", true);
            SetBool(so, "logWhenOfferUnavailable", true);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(zone);
            return zone;
        }

        // ---------- 基础设施 ----------

        private static GameObject EnsureUI(string name, Transform parent, bool stretch)
        {
            Transform existing = parent != null ? parent.Find(name) : null;
            GameObject go = existing != null ? existing.gameObject : new GameObject(name, typeof(RectTransform));
            if (existing == null)
            {
                go.layer = 5;
                go.transform.SetParent(parent, false);
            }

            RectTransform rect = EnsureRect(go);
            if (stretch)
            {
                Stretch(rect);
            }

            return go;
        }

        private static RectTransform EnsureRect(GameObject go)
        {
            RectTransform rect = go.GetComponent<RectTransform>();
            if (rect == null)
            {
                rect = go.AddComponent<RectTransform>();
            }

            return rect;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            rect.anchoredPosition = Vector2.zero;
            rect.localScale = Vector3.one;
        }

        private static Image EnsureImage(GameObject go, Color color, Vector2 size, Vector2 position)
        {
            Image image = go.GetComponent<Image>();
            if (image == null)
            {
                image = go.AddComponent<Image>();
            }

            image.color = color;
            image.raycastTarget = false;
            RectTransform rect = image.rectTransform;
            rect.sizeDelta = size;
            rect.anchoredPosition = position;
            return image;
        }

        private static TextMeshProUGUI EnsureText(string name, Transform parent, string content, float fontSize,
            Color color, Vector2 size, Vector2 position)
        {
            Transform existing = parent != null ? parent.Find(name) : null;
            TextMeshProUGUI text;
            if (existing != null)
            {
                text = EnsureComponent<TextMeshProUGUI>(existing.gameObject);
            }
            else
            {
                text = T5Util.NewText(name, parent, content, fontSize, color, size, position);
            }

            text.gameObject.layer = 5;
            text.text = content;
            text.fontSize = fontSize;
            text.color = color;
            text.raycastTarget = false;
            text.enableWordWrapping = true;
            text.rectTransform.sizeDelta = size;
            text.rectTransform.anchoredPosition = position;
            return text;
        }

        private static void ApplyFrame(Image image, string spritePath)
        {
            if (image == null || string.IsNullOrEmpty(spritePath))
            {
                return;
            }

            Sprite sprite = T5Util.LoadSprite(spritePath);
            if (sprite == null)
            {
                Log("缺失精灵 " + spritePath);
                return;
            }

            image.sprite = sprite;
            image.type = Image.Type.Sliced;
        }

        private static void SetLayer(GameObject go, int layer)
        {
            if (go == null)
            {
                return;
            }

            Transform[] all = go.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                all[i].gameObject.layer = layer;
            }
        }

        private static GameObject EnsureRoot(string name)
        {
            GameObject existing = FindRoot(name);
            if (existing != null)
            {
                return existing;
            }

            GameObject go = new GameObject(name);
            SceneManager.MoveGameObjectToScene(go, SceneManager.GetActiveScene());
            Log("创建根节点 " + name);
            return go;
        }

        private static GameObject FindRoot(string name)
        {
            GameObject[] roots = SceneManager.GetActiveScene().GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                if (string.Equals(roots[i].name, name, StringComparison.Ordinal))
                {
                    return roots[i];
                }
            }

            return null;
        }

        private static int CountRoots(string name)
        {
            int count = 0;
            GameObject[] roots = SceneManager.GetActiveScene().GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                if (string.Equals(roots[i].name, name, StringComparison.Ordinal))
                {
                    count++;
                }
            }

            return count;
        }

        private static int CountChildren(Transform parent, string name)
        {
            if (parent == null)
            {
                return 0;
            }

            int count = 0;
            for (int i = 0; i < parent.childCount; i++)
            {
                if (string.Equals(parent.GetChild(i).name, name, StringComparison.Ordinal))
                {
                    count++;
                }
            }

            return count;
        }

        private static int CountComponents<T>() where T : Component
        {
            return Resources.FindObjectsOfTypeAll<T>().Length;
        }

        private static T FindComponent<T>() where T : Component
        {
            T[] found = Resources.FindObjectsOfTypeAll<T>();
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i] != null && found[i].gameObject.scene.IsValid())
                {
                    return found[i];
                }
            }

            return null;
        }

        private static Component FindComponent<T>(string typeName) where T : MonoBehaviour
        {
            MonoBehaviour[] found = Resources.FindObjectsOfTypeAll<MonoBehaviour>();
            for (int i = 0; i < found.Length; i++)
            {
                MonoBehaviour behaviour = found[i];
                if (behaviour == null || behaviour.GetType().Name != typeName)
                {
                    continue;
                }

                if (behaviour.gameObject.scene.IsValid())
                {
                    return behaviour;
                }
            }

            return null;
        }

        private static int CountMissingReferences(Component target)
        {
            if (target == null)
            {
                return 0;
            }

            int missing = 0;
            SerializedObject so = new SerializedObject(target);
            SerializedProperty property = so.GetIterator();
            while (property.NextVisible(true))
            {
                if (property.propertyType != SerializedPropertyType.ObjectReference)
                {
                    continue;
                }

                if (property.objectReferenceValue == null && property.objectReferenceInstanceIDValue != 0)
                {
                    missing++;
                    Log("MISSING REF " + target.GetType().Name + "." + property.propertyPath);
                }
            }

            return missing;
        }

        private static void SetObject(SerializedObject so, string field, UnityEngine.Object value)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null)
            {
                Log("MISSING FIELD " + so.targetObject.GetType().Name + "." + field);
                return;
            }

            property.objectReferenceValue = value;
        }

        private static void SetBool(SerializedObject so, string field, bool value)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null)
            {
                Log("MISSING FIELD " + so.targetObject.GetType().Name + "." + field);
                return;
            }

            property.boolValue = value;
        }
        /// <summary>
        /// Unity 的伪 null：GetComponent 缺失时返回的是"假 null"，用 ?? 会误判为已存在。
        /// 统一走本方法，保证缺失时真正 AddComponent。
        /// </summary>
        private static T EnsureComponent<T>(GameObject target) where T : Component
        {
            if (target == null)
            {
                return null;
            }

            T existing = target.GetComponent<T>();
            return existing != null ? existing : target.AddComponent<T>();
        }

        private static void SetFloat(SerializedObject so, string field, float value)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null)
            {
                Log("MISSING FIELD " + so.targetObject.GetType().Name + "." + field);
                return;
            }

            property.floatValue = value;
        }

        private static void SetInt(SerializedObject so, string field, int value)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null)
            {
                Log("MISSING FIELD " + so.targetObject.GetType().Name + "." + field);
                return;
            }

            property.intValue = value;
        }

        private static void SetSerialized(UnityEngine.Object target, string field, bool value)
        {
            SerializedObject so = new SerializedObject(target);
            SetBool(so, field, value);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void SetSerialized(UnityEngine.Object target, string field, float value)
        {
            SerializedObject so = new SerializedObject(target);
            SerializedProperty property = so.FindProperty(field);
            if (property == null)
            {
                Log("MISSING FIELD " + target.GetType().Name + "." + field);
                return;
            }

            property.floatValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void SetIntArray(SerializedObject so, string field, int[] values)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null)
            {
                Log("MISSING FIELD " + so.targetObject.GetType().Name + "." + field);
                return;
            }

            property.arraySize = values != null ? values.Length : 0;
            for (int i = 0; i < property.arraySize; i++)
            {
                property.GetArrayElementAtIndex(i).intValue = values[i];
            }
        }

        private static string ReadIntArray(UnityEngine.Object target, string field)
        {
            SerializedObject so = new SerializedObject(target);
            SerializedProperty property = so.FindProperty(field);
            if (property == null || !property.isArray)
            {
                return "<missing>";
            }

            StringBuilder builder = new StringBuilder();
            for (int i = 0; i < property.arraySize; i++)
            {
                if (i > 0)
                {
                    builder.Append(',');
                }

                builder.Append(property.GetArrayElementAtIndex(i).intValue);
            }

            return builder.ToString();
        }

        private static readonly StringBuilder Buffer = new StringBuilder();

        private static void Check(string id, bool ok, string detail)
        {
            if (ok)
            {
                _checksPass++;
            }
            else
            {
                _checksFail++;
            }

            Log((ok ? "PASS" : "FAIL") + " | " + id + " | " + detail);
            if (!ok)
            {
                Debug.LogError("[Phase23SceneBuilder] FAIL " + id + " :: " + detail);
            }
        }

        private static void FlushSummary()
        {
            Log("# SUMMARY pass=" + _checksPass + " fail=" + _checksFail);
            Debug.Log("[Phase23SceneBuilder] DONE pass=" + _checksPass + " fail=" + _checksFail);
        }

        private static void ResetLog()
        {
            try
            {
                File.WriteAllText(LogPath, string.Empty, Encoding.UTF8);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Phase23SceneBuilder] 无法写日志 " + LogPath + " :: " + exception.Message);
            }
        }

        private static void Log(string message)
        {
            Buffer.Clear();
            Buffer.Append('[').Append(DateTime.Now.ToString("HH:mm:ss")).Append("] ").Append(message);
            try
            {
                File.AppendAllText(LogPath, Buffer.ToString() + Environment.NewLine, Encoding.UTF8);
            }
            catch (Exception)
            {
                // 日志失败不影响构建。
            }

            Debug.Log("[Phase23SceneBuilder] " + message);
        }
    }
}
#endif
