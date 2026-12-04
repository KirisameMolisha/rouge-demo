#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Rouge.Core.Data;
using Rouge.Hub;
using Rouge.Hub.UI;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Rouge.Hub.EditorTools
{
    /// <summary>
    /// ▸ 工具：一键生成 / 刷新据点场景 <c>Assets/Scenes/Hub.unity</c>（M4-Wave2）。
    ///
    /// 设计取舍（为什么这么做，而不是纯手工摆场景）：
    /// 1) 场景必须可重复生成：任何一次 Wave 级改动后，执行菜单即可得到结构一致、序列化引用填满的场景，
    ///    避免「场景里少挂一个组件」这类手工失误；
    /// 2) UI 内部结构不预建：<see cref="HubTabRailUI"/> 的页签按钮监听器、<see cref="HubConfirmDialogUI"/>
    ///    的遮罩关闭回调、<see cref="HubPageBase"/> 的页面骨架，全部是在运行期 <c>BuildLayout/BuildScaffold</c> 里
    ///    挂上去的；如果在编辑器里预建并让序列化字段非空，这些代码会直接 return，回调就永远补不上，
    ///    页面还会重复生成骨架。所以这里只预建「顶层骨架 + 顶栏」（顶栏的监听器在运行期 Initialize 里重绑，
    ///    预建安全），其余内部结构留给运行期自适应构建；
    /// 3) 序列化引用靠反射调用组件自身的构建方法（HubRootPanelUI.EnsureBuiltLayout 是 private）再回读，
    ///    这样字段名与 Wave1 代码永远同源，不会因为手写字段名漂移而静默丢引用。
    /// </summary>
    public static class HubSceneBuilder
    {
        public const string HubScenePath = "Assets/Scenes/Hub.unity";
        public const string BuildLogPath = "B:/Unity/Hub_build.log";
        public const string PausePath = "B:/Unity/T5_pause";
        public const string MenuPath = "Rouge/Phase 2.5/生成或刷新据点场景";

        private const string FontPath = "Assets/Resources/Fonts/cat SDF.asset";
        private const string BattleScenePath = "Assets/Scenes/battle.unity";
        private const string MainMenuScenePath = "Assets/Scenes/MainMenu.unity";
        private const string ItemsFolder = "Assets/ScriptableObjects/Items";
        private const string SkillsFolder = "Assets/ScriptableObjects/Skills";
        private const string EconomyConfigPath = "Assets/ScriptableObjects/Configs/HubEconomy_Default.asset";
        private const string InventoryConfigPath = "Assets/ScriptableObjects/Configs/InventoryConfig_Default.asset";

        private static readonly StringBuilder LogBuffer = new StringBuilder();
        private static int _missingFieldCount;

        // ───────────────────────────── 菜单入口 ─────────────────────────────

        [MenuItem(MenuPath, false, 2510)]
        public static void BuildFromMenu()
        {
            try
            {
                bool ok = Build();
                if (!ok)
                {
                    Debug.LogError("[HubSceneBuilder] 据点场景生成失败，详见 " + BuildLogPath);
                }
            }
            catch (Exception exception)
            {
                Log("✗ 构建抛异常：" + exception);
                Flush();
                Debug.LogError("[HubSceneBuilder] 据点场景生成失败：" + exception.Message);
                throw;
            }
        }

        // ───────────────────────────── 主流程 ─────────────────────────────

        /// <summary>幂等构建 Hub.unity：已存在则清空重建，不存在则新建。</summary>
        public static bool Build()
        {
            LogBuffer.Length = 0;
            _missingFieldCount = 0;
            Log("# 据点场景构建 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            Log("# 菜单：" + MenuPath);

            EnsurePauseFile();

            // 1) 打开既有场景（清空重建）或新建空场景。
            Scene scene;
            if (File.Exists(HubScenePath))
            {
                scene = EditorSceneManager.OpenScene(HubScenePath, OpenSceneMode.Single);
                Log("- 复用既有场景 " + HubScenePath + "，先清空上一次生成的根节点");
                ClearGeneratedRoots(scene);
            }
            else
            {
                scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                Log("- 新建空场景");
            }

            // 2) 相机基线取自战斗场景（背景色 / 正交尺寸与战斗一致）。
            CameraBaseline baseline = CaptureBattleCamera();

            // 3) 造骨架。
            Camera camera = BuildCamera(scene, baseline);
            EventSystem eventSystem = BuildEventSystem(scene);
            Canvas canvas = BuildCanvas(scene);
            HubSceneController controller = BuildHubRoot(canvas);

            // 4) 序列化绑定。
            GameObject root = controller.gameObject;
            HubRootPanelUI panel = root.GetComponent<HubRootPanelUI>();
            BindController(controller, canvas, panel);
            BindPanelFont(panel);
            BuildPanelLayout(panel);
            BindHeader(panel);
            RenameToChinese(panel.transform);

            // 5) 保存 + BuildSettings。
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene, HubScenePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Log((saved ? "- 场景已保存：" : "✗ 场景保存失败：") + HubScenePath);

            SyncBuildSettings();

            // 6) 回读校验 + 层级清单。
            AuditBindings(controller, panel, camera, eventSystem, canvas);
            Log("");
            Log("## 层级结构");
            DumpHierarchy(scene, 0, 5);
            Log("");
            ReleasePauseFile();
            LogFileSize();
            Log("");
            Log(_missingFieldCount == 0
                ? "## RESULT PASS 全部序列化字段已绑定（缺失 0）"
                : "## RESULT WARN 存在缺失字段 " + _missingFieldCount + " 个（见上方 MISSING FIELD 行）");
            Flush();

            Debug.Log("[HubSceneBuilder] 据点场景已生成：" + HubScenePath
                      + "（缺失字段 " + _missingFieldCount + " 个）");
            return saved && _missingFieldCount == 0;
        }

        // ───────────────────────────── 防护文件 ─────────────────────────────

        private static void EnsurePauseFile()
        {
            try
            {
                if (!File.Exists(PausePath))
                {
                    File.WriteAllText(PausePath,
                        "HubSceneBuilder 正在改写场景，禁止后台自动重建。\n" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                    Log("- 已创建 " + PausePath + "（禁止后台自动重建）");
                }
                else
                {
                    Log("- " + PausePath + " 已存在，沿用");
                }
            }
            catch (Exception exception)
            {
                Log("! 写 " + PausePath + " 失败：" + exception.Message);
            }
        }

        /// <summary>
        /// 构建收尾时移除防护文件：它只用于「本次改写期间」阻止后台自动重建，
        /// 残留会让下一次菜单重建被 T5Menu 的前置检查直接拒绝（Wave 2 实测踩到）。
        /// </summary>
        private static void ReleasePauseFile()
        {
            try
            {
                if (!File.Exists(PausePath))
                {
                    return;
                }

                File.Delete(PausePath);
                Log("- 已移除 " + PausePath + "（恢复后台自动重建）");
            }
            catch (Exception exception)
            {
                Log("! 移除 " + PausePath + " 失败：" + exception.Message);
            }
        }

        // ───────────────────────────── 相机基线 ─────────────────────────────

        private struct CameraBaseline
        {
            public Color background;
            public float orthographicSize;
            public float nearClip;
            public float farClip;
            public bool fromBattle;
        }

        private static CameraBaseline CaptureBattleCamera()
        {
            CameraBaseline baseline;
            baseline.background = new Color(0.05f, 0.06f, 0.09f, 1f);
            baseline.orthographicSize = 5.4f;
            baseline.nearClip = -100f;
            baseline.farClip = 100f;
            baseline.fromBattle = false;

            if (!File.Exists(BattleScenePath))
            {
                Log("! 找不到 " + BattleScenePath + "，相机使用内置默认值");
                return baseline;
            }

            Scene battleScene = default(Scene);
            try
            {
                battleScene = EditorSceneManager.OpenScene(BattleScenePath, OpenSceneMode.Additive);
                Camera source = null;
                foreach (GameObject rootObject in battleScene.GetRootGameObjects())
                {
                    source = rootObject.GetComponentInChildren<Camera>(true);
                    if (source != null)
                    {
                        break;
                    }
                }

                if (source == null)
                {
                    Log("! 战斗场景内没有相机（可能运行期生成），相机使用内置默认值");
                    return baseline;
                }

                baseline.background = source.backgroundColor;
                baseline.orthographicSize = source.orthographicSize > 0.01f ? source.orthographicSize : 5.4f;
                baseline.nearClip = source.nearClipPlane;
                baseline.farClip = source.farClipPlane;
                baseline.fromBattle = true;
                Log("- 相机基线取自战斗场景：" + source.name
                    + " background=" + ColorUtility.ToHtmlStringRGBA(baseline.background)
                    + " orthoSize=" + baseline.orthographicSize.ToString("0.###")
                    + " clip=" + baseline.nearClip.ToString("0.#") + "~" + baseline.farClip.ToString("0.#"));
                return baseline;
            }
            catch (Exception exception)
            {
                Log("! 读取战斗场景相机失败：" + exception.Message + "，改用内置默认值");
                return baseline;
            }
            finally
            {
                if (battleScene.IsValid())
                {
                    EditorSceneManager.CloseScene(battleScene, true);
                }
            }
        }

        // ───────────────────────────── 场景骨架 ─────────────────────────────

        private static void ClearGeneratedRoots(Scene scene)
        {
            if (!scene.IsValid())
            {
                return;
            }

            List<GameObject> victims = new List<GameObject>();
            foreach (GameObject rootObject in scene.GetRootGameObjects())
            {
                if (rootObject == null)
                {
                    continue;
                }

                // 本生成器只会产出这四类根节点；连同残留的 Canvas / EventSystem / 相机一并清掉。
                if (rootObject.name == "主相机"
                    || rootObject.name == "事件系统"
                    || rootObject.name == "据点画布"
                    || rootObject.GetComponent<Canvas>() != null
                    || rootObject.GetComponent<EventSystem>() != null
                    || rootObject.GetComponent<Camera>() != null)
                {
                    victims.Add(rootObject);
                }
            }

            for (int i = 0; i < victims.Count; i++)
            {
                Log("- 清除旧根节点：" + victims[i].name);
                UnityEngine.Object.DestroyImmediate(victims[i]);
            }
        }

        private static Camera BuildCamera(Scene scene, CameraBaseline baseline)
        {
            GameObject cameraObject = new GameObject("主相机", typeof(Camera));
            cameraObject.tag = "MainCamera";

            Camera camera = cameraObject.GetComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = baseline.orthographicSize;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = baseline.background;
            camera.nearClipPlane = baseline.nearClip;
            camera.farClipPlane = baseline.farClip;
            camera.depth = -1f;

            Transform transform = cameraObject.transform;
            transform.SetPositionAndRotation(new Vector3(0f, 0f, -10f), Quaternion.identity);

            SceneManager.MoveGameObjectToScene(cameraObject, scene);
            Log("- 主相机：正交 size=" + baseline.orthographicSize.ToString("0.###")
                + " 背景=" + ColorUtility.ToHtmlStringRGBA(baseline.background)
                + (baseline.fromBattle ? "（与战斗场景一致）" : "（默认值）"));
            return camera;
        }

        private static EventSystem BuildEventSystem(Scene scene)
        {
            GameObject eventObject = new GameObject("事件系统", typeof(EventSystem));
            SceneManager.MoveGameObjectToScene(eventObject, scene);

            EventSystem eventSystem = eventObject.GetComponent<EventSystem>();
#if ENABLE_INPUT_SYSTEM
            eventObject.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
            Log("- 事件系统：InputSystemUIInputModule（项目启用了新版输入系统）");
#else
            eventObject.AddComponent<StandaloneInputModule>();
            Log("- 事件系统：StandaloneInputModule（旧版输入系统）");
#endif
            return eventSystem;
        }

        private static Canvas BuildCanvas(Scene scene)
        {
            GameObject canvasObject = new GameObject(
                "据点画布",
                typeof(RectTransform),
                typeof(Canvas),
                typeof(CanvasScaler),
                typeof(GraphicRaycaster));
            SceneManager.MoveGameObjectToScene(canvasObject, scene);

            Canvas canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 0;
            canvas.pixelPerfect = false;

            CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            Log("- 据点画布：ScreenSpaceOverlay 1920x1080 matchWidthOrHeight=0.5");
            return canvas;
        }

        private static HubSceneController BuildHubRoot(Canvas canvas)
        {
            GameObject rootObject = new GameObject(
                "据点根节点",
                typeof(RectTransform),
                typeof(CanvasGroup),
                typeof(HubRootPanelUI),
                typeof(HubSceneController));

            RectTransform rect = (RectTransform)rootObject.transform;
            rect.SetParent(canvas.transform, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            rect.localScale = Vector3.one;
            rect.anchoredPosition3D = Vector3.zero;

            CanvasGroup group = rootObject.GetComponent<CanvasGroup>();
            group.alpha = 1f;
            group.interactable = true;
            group.blocksRaycasts = true;

            HubSceneController controller = rootObject.GetComponent<HubSceneController>();
            Log("- 据点根节点：HubSceneController + HubRootPanelUI（同一切点，面板铺满画布）");
            return controller;
        }

        // ───────────────────────────── 序列化绑定 ─────────────────────────────

        private static void BindController(HubSceneController controller, Canvas canvas, HubRootPanelUI panel)
        {
            HubEconomyConfigSO economy = AssetDatabase.LoadAssetAtPath<HubEconomyConfigSO>(EconomyConfigPath);
            InventoryConfigSO inventory = AssetDatabase.LoadAssetAtPath<InventoryConfigSO>(InventoryConfigPath);
            TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
            ItemDefinitionSO[] items = LoadAll<ItemDefinitionSO>(ItemsFolder);
            SkillDefinitionSO[] skills = EnsureSkillTreeSkills(LoadAll<SkillDefinitionSO>(SkillsFolder));

            if (economy == null)
            {
                Log("✗ 缺少经济配置：" + EconomyConfigPath);
            }

            if (inventory == null)
            {
                Log("✗ 缺少背包配置：" + InventoryConfigPath);
            }

            if (font == null)
            {
                Log("✗ 缺少中文字体：" + FontPath);
            }

            SerializedObject so = new SerializedObject(controller);
            SetObject(so, "economyConfig", economy);
            SetObject(so, "inventoryConfig", inventory);
            SetObject(so, "fontAsset", font);
            SetObject(so, "canvasTarget", canvas);
            SetObject(so, "panel", panel);
            SetBool(so, "autoCreateUI", true);
            SetString(so, "battleSceneName", "battle");
            SetString(so, "mainMenuSceneName", "MainMenu");
            SetInt(so, "slotIndexOverride", -1);
            SetObjectArray(so, "itemDefinitions", items);
            SetObjectArray(so, "skillDefinitions", skills);
            Apply(so);

            Log("- 绑定 HubSceneController：economy=" + (economy != null ? economy.name : "null")
                + " inventory=" + (inventory != null ? inventory.name : "null")
                + " items=" + items.Length + " skills=" + skills.Length
                + " font=" + (font != null ? font.name : "null")
                + " canvas=" + canvas.name
                + " panel=" + (panel != null ? panel.name : "null"));
            Log("  battleSceneName=battle mainMenuSceneName=MainMenu autoCreateUI=true slotIndexOverride=-1");
        }

        /// <summary>
        /// M5 Wave 2：技能树目录里的 4 个技能解锁节点（破阵重斩 / 圣疗术 / 光切 / 圣光斩）必须全部注入
        /// <see cref="HubSceneController.skillDefinitions"/>，否则据点技能池与门禁会误判为「技能不存在」。
        /// LoadAll 已递归扫描 Skills/（含 Resources 子目录）；这里再按目录里的技能 id 兜底补位并显式记录。
        /// </summary>
        private static SkillDefinitionSO[] EnsureSkillTreeSkills(SkillDefinitionSO[] loaded)
        {
            List<SkillDefinitionSO> result = new List<SkillDefinitionSO>();
            if (loaded != null)
            {
                result.AddRange(loaded);
            }

            var nodes = SkillTreeCatalog.Nodes;
            for (int i = 0; i < nodes.Count; i++)
            {
                var node = nodes[i];
                if (!node.UnlocksSkill || string.IsNullOrEmpty(node.SkillId))
                {
                    continue;
                }

                bool present = false;
                for (int j = 0; j < result.Count; j++)
                {
                    if (result[j] != null && string.Equals(result[j].Id, node.SkillId, StringComparison.Ordinal))
                    {
                        present = true;
                        break;
                    }
                }

                if (present)
                {
                    continue;
                }

                string[] guids = AssetDatabase.FindAssets("t:SkillDefinitionSO", new[] { SkillsFolder });
                for (int g = 0; g < guids.Length && !present; g++)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guids[g]);
                    SkillDefinitionSO candidate = AssetDatabase.LoadAssetAtPath<SkillDefinitionSO>(path);
                    if (candidate != null && string.Equals(candidate.Id, node.SkillId, StringComparison.Ordinal))
                    {
                        result.Add(candidate);
                        present = true;
                    }
                }

                Log(present
                    ? "  ! 技能树技能未在扫描结果中命中，已按 id 兜底补位：" + node.SkillId + " ← " + node.SkillAssetPath
                    : "  ✗ 技能树所需技能资产缺失：" + node.SkillId + "（" + node.SkillAssetPath + "）");
            }

            List<string> ids = new List<string>();
            for (int i = 0; i < result.Count; i++)
            {
                if (result[i] != null && !string.IsNullOrEmpty(result[i].Id))
                {
                    ids.Add(result[i].Id);
                }
            }

            Log("- 技能树技能注入 " + result.Count + " 个：[" + string.Join("、", ids) + "]");
            return result.ToArray();
        }

        private static void BindPanelFont(HubRootPanelUI panel)
        {
            TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
            SerializedObject so = new SerializedObject(panel);
            SetObject(so, "fontAsset", font);
            SetBool(so, "autoBuildIfMissing", true);
            Apply(so);
            Log("- 绑定 HubRootPanelUI.fontAsset=" + (font != null ? font.name : "null") + " autoBuildIfMissing=true");
        }

        /// <summary>
        /// 反射调用 <c>HubRootPanelUI.EnsureBuiltLayout()</c>：让 Wave1 自己的构建代码把遮罩 / 窗体 / 顶栏 /
        /// 页签栏 / 提示层 / 确认层 / 四个页面摆好并回填序列化字段。字段名因此与代码同源。
        /// </summary>
        private static void BuildPanelLayout(HubRootPanelUI panel)
        {
            MethodInfo method = typeof(HubRootPanelUI).GetMethod(
                "EnsureBuiltLayout",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (method == null)
            {
                _missingFieldCount++;
                Log("✗ 反射找不到 HubRootPanelUI.EnsureBuiltLayout()，面板骨架无法预建");
                return;
            }

            try
            {
                method.Invoke(panel, null);
                Log("- 已调用 HubRootPanelUI.EnsureBuiltLayout() 预建面板骨架");
            }
            catch (Exception exception)
            {
                _missingFieldCount++;
                Log("✗ 调用 EnsureBuiltLayout 失败：" + (exception.InnerException ?? exception));
            }
        }

        /// <summary>顶栏内部结构预建（顶栏监听器在运行期 Initialize 里重绑，预建不会丢回调）。</summary>
        private static void BindHeader(HubRootPanelUI panel)
        {
            HubHeaderUI header = panel.Header;
            if (header == null)
            {
                header = panel.GetComponentInChildren<HubHeaderUI>(true);
            }

            if (header == null)
            {
                _missingFieldCount++;
                Log("✗ 面板下没有 HubHeaderUI，顶栏无法预建（运行期仍会自动构建）");
                return;
            }

            TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
            SerializedObject so = new SerializedObject(header);
            SetObject(so, "fontAsset", font);
            SetBool(so, "autoBuildIfMissing", true);
            Apply(so);

            MethodInfo method = typeof(HubHeaderUI).GetMethod(
                "EnsureBuiltLayout",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (method != null)
            {
                try
                {
                    method.Invoke(header, null);
                    Log("- 已调用 HubHeaderUI.EnsureBuiltLayout() 预建顶栏");
                }
                catch (Exception exception)
                {
                    _missingFieldCount++;
                    Log("✗ 调用顶栏 EnsureBuiltLayout 失败：" + (exception.InnerException ?? exception));
                }
            }
            else
            {
                _missingFieldCount++;
                Log("✗ 反射找不到 HubHeaderUI.EnsureBuiltLayout()");
            }

            // 预建的顶栏文字是在 ApplyFontRecursive 之后生成的，这里再刷一次字体，保证编辑器里也显示中文。
            HubUIFactory.ApplyFontRecursive(header.transform, font);
            RefreshHeaderPreview(header, font);
        }

        /// <summary>预处理一遍顶栏文案，让场景里看到的是中文而不是空白占位（运行期 Refresh 会覆盖）。</summary>
        private static void RefreshHeaderPreview(HubHeaderUI header, TMP_FontAsset font)
        {
            SerializedObject so = new SerializedObject(header);
            SetText(so, "titleText", "据点 · 营地", font);
            SetText(so, "slotText", "存档槽 1", font);
            SetText(so, "suppliesText", "物资  200", font);
            SetText(so, "debtText", "欠债  无", font);
            SetText(so, "sidebarTitleText", "当前出战", font);
            SetText(so, "mercNameText", "乔安娜", font);
            SetText(so, "mercLevelText", "Lv 1", font);
            SetText(so, "mercStatusText", "状态：可用", font);
            SetText(so, "vitalsText", "腐化：0%\n理智：100%", font);
            SetText(so, "skillsText", "Q 键：神圣斩\nE 键：轻斩", font);
            SetText(so, "sidebarHintText", "提示：下潜前备好补给", font);
            SetText(so, "bannerText", string.Empty, font);
            Apply(so);
        }

        private static void SetText(SerializedObject so, string field, string content, TMP_FontAsset font)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null)
            {
                _missingFieldCount++;
                Log("MISSING FIELD " + so.targetObject.GetType().Name + "." + field);
                return;
            }

            TextMeshProUGUI text = property.objectReferenceValue as TextMeshProUGUI;
            if (text == null)
            {
                return;
            }

            text.text = content;
            if (font != null)
            {
                text.font = font;
            }

            EditorUtility.SetDirty(text);
        }

        // ───────────────────────────── 命名中文化 ─────────────────────────────

        private static readonly Dictionary<string, string> NameMap = new Dictionary<string, string>
        {
            { "Backdrop", "遮罩" },
            { "Frame", "窗体" },
            { "Header", "顶栏" },
            { "PageArea", "页面区域" },
            { "TabRail", "页签栏" },
            { "ToastLayer", "提示层" },
            { "ConfirmLayer", "确认层" },
            { "WarehousePage", "仓库与商店页" },
            { "WorkshopPage", "工作台页" },
            { "MercenaryPage", "佣兵管理页" },
            { "SanatoriumPage", "疗养院页" },
            { "TopBar", "顶栏横条" },
            { "Sidebar", "侧栏" },
            { "Background", "底板" },
            { "Title", "据点标题" },
            { "Slot", "存档槽" },
            { "Supplies", "物资" },
            { "Debt", "欠债" },
            { "ReturnButton", "返回主菜单按钮" },
            { "DeployButton", "下潜出击按钮" },
            { "Label", "按钮文字" },
            { "SidebarTitle", "侧栏标题" },
            { "MercName", "佣兵姓名" },
            { "MercLevel", "佣兵等级" },
            { "MercStatus", "佣兵状态" },
            { "Vitals", "生存值" },
            { "Skills", "技能列表" },
            { "Divider", "分隔线" },
            { "SidebarHint", "侧栏提示" },
            { "Banner", "事件横幅" },
        };

        /// <summary>把 Wave1 构建代码写死的英文节点名逐层改成中文；同层重名追加序号。</summary>
        private static void RenameToChinese(Transform root)
        {
            int renamed = 0;
            RenameRecursive(root, ref renamed);
            Log("- 节点名中文化：重命名 " + renamed + " 个节点");
        }

        private static void RenameRecursive(Transform parent, ref int renamed)
        {
            HashSet<string> used = new HashSet<string>();
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform child = parent.GetChild(i);
                string original = child.name;

                string target;
                if (NameMap.TryGetValue(original, out target))
                {
                    renamed++;
                }
                else
                {
                    target = original;
                }

                // 同层去重（例如两个 Divider）。
                string unique = target;
                int suffix = 2;
                while (used.Contains(unique) || (!string.Equals(unique, target) && !string.IsNullOrEmpty(unique)))
                {
                    if (!used.Contains(unique))
                    {
                        break;
                    }

                    unique = target + " " + suffix;
                    suffix++;
                }

                used.Add(unique);
                if (!string.Equals(child.name, unique))
                {
                    child.name = unique;
                }
            }

            for (int i = 0; i < parent.childCount; i++)
            {
                RenameRecursive(parent.GetChild(i), ref renamed);
            }
        }

        // ───────────────────────────── BuildSettings ─────────────────────────────

        private static void SyncBuildSettings()
        {
            List<EditorBuildSettingsScene> ordered = new List<EditorBuildSettingsScene>();
            AddScene(ordered, MainMenuScenePath);
            AddScene(ordered, HubScenePath);
            AddScene(ordered, BattleScenePath);

            // 其余既有条目保持原样追加在末尾，避免踩掉别人的场景。
            EditorBuildSettingsScene[] existing = EditorBuildSettings.scenes;
            for (int i = 0; i < existing.Length; i++)
            {
                EditorBuildSettingsScene scene = existing[i];
                if (scene == null || string.IsNullOrEmpty(scene.path))
                {
                    continue;
                }

                bool duplicated = ordered.Any(x => string.Equals(x.path, scene.path, StringComparison.OrdinalIgnoreCase));
                if (!duplicated)
                {
                    ordered.Add(scene);
                }
            }

            EditorBuildSettings.scenes = ordered.ToArray();
            Log("");
            Log("## BuildSettings");
            for (int i = 0; i < ordered.Count; i++)
            {
                Log("  [" + i + "] " + ordered[i].path + (ordered[i].enabled ? " (启用)" : " (禁用)"));
            }
        }

        private static void AddScene(List<EditorBuildSettingsScene> list, string path)
        {
            if (!File.Exists(path))
            {
                Log("! BuildSettings 跳过不存在的场景：" + path);
                return;
            }

            list.Add(new EditorBuildSettingsScene(path, true));
        }

        // ───────────────────────────── 回读校验 ─────────────────────────────

        private static void AuditBindings(
            HubSceneController controller,
            HubRootPanelUI panel,
            Camera camera,
            EventSystem eventSystem,
            Canvas canvas)
        {
            Log("");
            Log("## 回读校验");
            SerializedObject so = new SerializedObject(controller);
            AuditObject(so, "economyConfig");
            AuditObject(so, "inventoryConfig");
            AuditObject(so, "itemDefinitions");
            AuditObject(so, "skillDefinitions");
            AuditObject(so, "fontAsset");
            AuditObject(so, "canvasTarget");
            AuditObject(so, "panel");

            SerializedObject panelSo = new SerializedObject(panel);
            AuditObject(panelSo, "backdrop");
            AuditObject(panelSo, "frame");
            AuditObject(panelSo, "pageRoot");
            AuditObject(panelSo, "header");
            AuditObject(panelSo, "tabRail");
            AuditObject(panelSo, "toast");
            AuditObject(panelSo, "confirmDialog");
            AuditObject(panelSo, "warehousePage");
            AuditObject(panelSo, "workshopPage");
            AuditObject(panelSo, "mercenaryPage");
            AuditObject(panelSo, "sanatoriumPage");
            AuditObject(panelSo, "fontAsset");

            Log("  camera=" + (camera != null) + " orthographic=" + (camera != null && camera.orthographic)
                + " eventSystem=" + (eventSystem != null) + " canvas=" + (canvas != null)
                + " referenceResolution=" + (canvas != null
                    ? canvas.GetComponent<CanvasScaler>().referenceResolution.ToString()
                    : "—"));
        }

        private static void AuditObject(SerializedObject so, string field)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null)
            {
                _missingFieldCount++;
                Log("  MISSING FIELD " + so.targetObject.GetType().Name + "." + field);
                return;
            }

            if (property.propertyType == SerializedPropertyType.ObjectReference)
            {
                UnityEngine.Object value = property.objectReferenceValue;
                if (value == null)
                {
                    _missingFieldCount++;
                    Log("  ✗ " + field + " = null");
                }
                else
                {
                    Log("  ✓ " + field + " = " + value.name);
                }

                return;
            }

            if (property.isArray)
            {
                int nonNull = 0;
                for (int i = 0; i < property.arraySize; i++)
                {
                    if (property.GetArrayElementAtIndex(i).objectReferenceValue != null)
                    {
                        nonNull++;
                    }
                }

                if (property.arraySize == 0 || nonNull != property.arraySize)
                {
                    _missingFieldCount++;
                    Log("  ✗ " + field + " 非空 " + nonNull + "/" + property.arraySize);
                }
                else
                {
                    Log("  ✓ " + field + " 共 " + nonNull + " 项");
                }
            }
        }

        private static void LogFileSize()
        {
            try
            {
                FileInfo info = new FileInfo(HubScenePath);
                Log("## 产物");
                Log("  " + HubScenePath + " size=" + info.Length + " bytes (" + (info.Length / 1024) + " KB)");
            }
            catch (Exception exception)
            {
                Log("! 读取场景文件大小失败：" + exception.Message);
            }
        }

        private static void DumpHierarchy(Scene scene, int depth, int maxDepth)
        {
            foreach (GameObject rootObject in scene.GetRootGameObjects())
            {
                DumpNode(rootObject.transform, depth, maxDepth);
            }
        }

        private static void DumpNode(Transform node, int depth, int maxDepth)
        {
            string indent = new string(' ', depth * 2);
            string components = CompactComponents(node.gameObject);
            Log(indent + "- " + node.name + (string.IsNullOrEmpty(components) ? string.Empty : "  [" + components + "]"));

            if (depth >= maxDepth)
            {
                if (node.childCount > 0)
                {
                    Log(indent + "  …");
                }

                return;
            }

            for (int i = 0; i < node.childCount; i++)
            {
                DumpNode(node.GetChild(i), depth + 1, maxDepth);
            }
        }

        private static string CompactComponents(GameObject target)
        {
            List<string> parts = new List<string>();
            Component[] components = target.GetComponents<Component>();
            for (int i = 0; i < components.Length; i++)
            {
                Component component = components[i];
                if (component == null)
                {
                    continue;
                }

                Type type = component.GetType();
                if (type == typeof(Transform) || type == typeof(RectTransform) || type == typeof(CanvasRenderer))
                {
                    continue;
                }

                parts.Add(type.Name);
            }

            return string.Join(", ", parts.ToArray());
        }

        // ───────────────────────────── 序列化小工具 ─────────────────────────────

        private static T[] LoadAll<T>(string folder) where T : UnityEngine.Object
        {
            string[] guids = AssetDatabase.FindAssets("t:" + typeof(T).Name, new[] { folder });
            List<string> paths = new List<string>();
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!string.IsNullOrEmpty(path))
                {
                    paths.Add(path);
                }
            }

            paths.Sort(StringComparer.OrdinalIgnoreCase);
            T[] assets = new T[paths.Count];
            for (int i = 0; i < paths.Count; i++)
            {
                assets[i] = AssetDatabase.LoadAssetAtPath<T>(paths[i]);
            }

            return assets;
        }

        private static void SetObject(SerializedObject so, string field, UnityEngine.Object value)
        {
            SerializedProperty property = RequireProperty(so, field);
            if (property == null)
            {
                return;
            }

            property.objectReferenceValue = value;
        }

        private static void SetObjectArray(SerializedObject so, string field, UnityEngine.Object[] values)
        {
            SerializedProperty property = RequireProperty(so, field);
            if (property == null)
            {
                return;
            }

            property.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++)
            {
                property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
            }
        }

        private static void SetString(SerializedObject so, string field, string value)
        {
            SerializedProperty property = RequireProperty(so, field);
            if (property != null)
            {
                property.stringValue = value;
            }
        }

        private static void SetBool(SerializedObject so, string field, bool value)
        {
            SerializedProperty property = RequireProperty(so, field);
            if (property != null)
            {
                property.boolValue = value;
            }
        }

        private static void SetInt(SerializedObject so, string field, int value)
        {
            SerializedProperty property = RequireProperty(so, field);
            if (property != null)
            {
                property.intValue = value;
            }
        }

        private static SerializedProperty RequireProperty(SerializedObject so, string field)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null)
            {
                _missingFieldCount++;
                Log("MISSING FIELD " + so.targetObject.GetType().Name + "." + field);
            }

            return property;
        }

        private static void Apply(SerializedObject so)
        {
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ───────────────────────────── 日志 ─────────────────────────────

        private static void Log(string line)
        {
            LogBuffer.AppendLine(line);
        }

        private static void Flush()
        {
            try
            {
                File.WriteAllText(BuildLogPath, LogBuffer.ToString());
            }
            catch (Exception exception)
            {
                Debug.LogError("[HubSceneBuilder] 写构建日志失败：" + exception.Message);
            }
        }
    }
}
#endif
