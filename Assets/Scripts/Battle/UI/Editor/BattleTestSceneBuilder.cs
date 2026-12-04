#if UNITY_EDITOR
using System.Collections.Generic;
using Rouge.Battle.Blessing;
using Rouge.Battle.EnemySystem;
using Rouge.Battle.Loot;
using Rouge.Battle.Player;
using Rouge.Battle.Run;
using Rouge.Battle.UI;
using Rouge.Core.Data;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Rouge.EditorTools
{
    /// <summary>
    /// ▸ 模块：BattleTestSceneBuilder（battle_test 独立测试场景生成器）
    ///   是什么：菜单「Rouge/测试工具/生成或刷新测试场景」——从正式 battle.unity 复制出 battle_test.unity，
    ///           并补齐测试专用内容：关掉所有刷怪器的自动刷怪、加测试赐福触发区、加两个固定内容物宝箱、加调试工具条。
    ///   怎么用：编辑器菜单执行；可重复执行（幂等，会先清理上一次生成的测试对象再重建）。
    ///   管什么：只写 battle_test.unity + 测试对象的序列化字段；不修改正式场景文件、不改正式配置资产。
    ///   不管什么：正式战斗流程改动、正式宝箱配置改动。
    ///   注意：正式场景 battle.unity 若在编辑器内有未保存改动，会连同这些改动一起保存为测试场景副本，
    ///         但不会写回 battle.unity 本身。
    /// </summary>
    public static class BattleTestSceneBuilder
    {
        public const string BattleScenePath = "Assets/Scenes/battle.unity";
        public const string TestScenePath = "Assets/Scenes/battle_test.unity";

        private const string ChestPrefabPath = "Assets/Prefabs/Loot/NormalChest.prefab";
        private const string SkeletonPrefabPath = "Assets/Prefabs/Enemy/SkeletonEnemy.prefab";
        private const string FontPath = "Assets/Resources/Fonts/cat SDF.asset";

        private const string ItemHolyCharmPath = "Assets/ScriptableObjects/Items/Item_HolyCharm.asset";
        private const string ItemIronGuardPath = "Assets/ScriptableObjects/Builds/Item_IronGuard.asset";
        private const string ItemHealPotionPath = "Assets/ScriptableObjects/Items/Item_HealPotion.asset";
        private const string ItemHeavyRelicPath = "Assets/ScriptableObjects/Items/Item_HeavyRelic.asset";
        private const string ItemGoldCoinPath = "Assets/ScriptableObjects/Items/Item_GoldCoin.asset";

        private const string PlayerObjectName = "玩家_乔安娜";
        private const string RunDataName = "本局数据";
        private const string ContainersGroupName = "宝箱容器组";

        private const string TestChestBuildName = "测试宝箱_Build融合专用";
        private const string TestChestSupplyName = "测试宝箱_补给与负重";
        private const string TestChestBuildLabelName = "测试宝箱_Build融合专用_标签";
        private const string TestChestSupplyLabelName = "测试宝箱_补给与负重_标签";
        private const string TestZoneName = "赐福触发区（测试出生点旁）";
        private const string ToolbarCanvasName = "测试工具条画布";

        private static readonly Vector3 TestZonePosition = new Vector3(-16.5f, 10f, 0f);
        private static readonly Vector2 TestZoneSize = new Vector2(3.5f, 3f);

        private static readonly Vector3 ChestBuildPosition = new Vector3(-22f, 7.5f, 0f);
        private static readonly Vector3 ChestSupplyPosition = new Vector3(-18f, 7.5f, 0f);

        private const float ChannelDurationOverride = 0.3f;

        /// <summary>最近一次生成结果摘要（供命令行 / 自动化读取）。</summary>
        public static string LastSummary { get; private set; }

        [MenuItem("Rouge/测试工具/生成或刷新测试场景", false, 2400)]
        public static void BuildTestScene()
        {
            LastSummary = string.Empty;

            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                const string playingMessage = "生成测试场景前请先退出运行模式。";
                LastSummary = "失败：" + playingMessage;
                Debug.LogError("[BattleTest] " + playingMessage);
                return;
            }

            string error;
            if (!TryBuild(out error))
            {
                LastSummary = "失败：" + error;
                Debug.LogError("[BattleTest] " + error);
                return;
            }

            Debug.Log("[BattleTest] " + LastSummary);
        }

        private static bool TryBuild(out string error)
        {
            error = null;

            Scene testScene = EditorSceneManager.GetActiveScene();
            if (testScene.path != TestScenePath)
            {
                if (testScene.path != BattleScenePath)
                {
                    if (AssetExists(TestScenePath))
                    {
                        testScene = EditorSceneManager.OpenScene(TestScenePath, OpenSceneMode.Single);
                    }
                    else if (AssetExists(BattleScenePath))
                    {
                        testScene = EditorSceneManager.OpenScene(BattleScenePath, OpenSceneMode.Single);
                    }
                    else
                    {
                        error = "工程内找不到 " + BattleScenePath + " 或 " + TestScenePath;
                        return false;
                    }
                }

                if (testScene.path == BattleScenePath)
                {
                    // 用当前内存中的正式场景生成副本：不写回 battle.unity，只写 battle_test.unity。
                    if (AssetExists(TestScenePath))
                    {
                        AssetDatabase.DeleteAsset(TestScenePath);
                    }

                    bool copied = EditorSceneManager.SaveScene(testScene, TestScenePath, true);
                    if (!copied)
                    {
                        error = "从 battle.unity 生成 battle_test.unity 失败（SaveScene saveAsCopy 返回 false）";
                        return false;
                    }

                    AssetDatabase.ImportAsset(TestScenePath, ImportAssetOptions.ForceUpdate);

                    // 直接切到刚生成的测试场景：OpenScene 会卸载正式场景并丢弃其内存脏标记，
                    // 不会写回 battle.unity（正式场景文件保持原有字节）。
                    testScene = EditorSceneManager.OpenScene(TestScenePath, OpenSceneMode.Single);
                }
            }

            if (testScene.path != TestScenePath)
            {
                error = "当前场景不是 battle_test.unity（实际：" + testScene.path + "）";
                return false;
            }

            int removed = RemoveGeneratedObjects(testScene);

            Transform runData = FindInScene(testScene, RunDataName);
            if (runData == null)
            {
                error = "battle_test 中找不到「" + RunDataName + "」";
                return false;
            }

            Transform containers = FindInScene(testScene, ContainersGroupName);
            if (containers == null)
            {
                error = "battle_test 中找不到「" + ContainersGroupName + "」";
                return false;
            }

            GameObject playerObject = FindInScene(testScene, PlayerObjectName) != null
                ? FindInScene(testScene, PlayerObjectName).gameObject
                : null;

            TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
            if (font == null)
            {
                error = "找不到中文字体：" + FontPath;
                return false;
            }

            int spawnerCount = ConfigureSpawners(testScene);

            GameObject testZone = CreateTestZone(runData, font);
            if (testZone == null)
            {
                error = "创建测试赐福触发区失败";
                return false;
            }

            int zoneCount = DecorateBlessingZones(testScene, font);

            GameObject chestBuild = CreateTestChest(containers, font, TestChestBuildName, TestChestBuildLabelName,
                "test_chest_build", ChestBuildPosition,
                "Build 融合测试箱\n<size=70%>固定内容物 · 0.3 秒读条</size>",
                new[]
                {
                    new ChestItemSpec(LoadItem(ItemHolyCharmPath), 2),
                    new ChestItemSpec(LoadItem(ItemIronGuardPath), 2),
                });

            GameObject chestSupply = CreateTestChest(containers, font, TestChestSupplyName, TestChestSupplyLabelName,
                "test_chest_supply", ChestSupplyPosition,
                "补给与负重测试箱\n<size=70%>固定内容物 · 0.3 秒读条</size>",
                new[]
                {
                    new ChestItemSpec(LoadItem(ItemHealPotionPath), 2),
                    new ChestItemSpec(LoadItem(ItemHeavyRelicPath), 2),
                    new ChestItemSpec(LoadItem(ItemGoldCoinPath), 20),
                });

            if (chestBuild == null || chestSupply == null)
            {
                error = "创建测试宝箱失败（宝箱预制体或物品资产缺失）";
                return false;
            }

            GameObject toolbar = CreateToolbar(testScene, playerObject, font);
            if (toolbar == null)
            {
                error = "创建测试工具条画布失败";
                return false;
            }

            // 幂等兜底：测试场景同样要保证 EventSystem 唯一 + 所有画布带 GraphicRaycaster，
            // 否则赐福 / 背包 / 搜刮的鼠标点击在测试场景里会失效。
            Debug.Log("[BattleTest] ui input chain: " + BattleUISceneUtility.Ensure(testScene));

            EditorSceneManager.MarkSceneDirty(testScene);
            bool saved = EditorSceneManager.SaveScene(testScene);
            AssetDatabase.SaveAssets();

            if (!saved)
            {
                error = "保存 battle_test.unity 失败";
                return false;
            }

            LastSummary = string.Format(
                "battle_test.unity 已生成：清理旧测试对象 {0} 个；刷怪器 {1} 个已关闭自动刷怪；" +
                "赐福触发区共 {2} 个（新增「{3}」{4}，尺寸 {5}）；测试宝箱 2 个（{6} @ {7}、{8} @ {9}）；" +
                "工具条画布「{10}」sortingOrder=260。",
                removed,
                spawnerCount,
                zoneCount,
                TestZoneName,
                TestZonePosition,
                TestZoneSize,
                TestChestBuildName,
                ChestBuildPosition,
                TestChestSupplyName,
                ChestSupplyPosition,
                ToolbarCanvasName);

            return true;
        }

        #region 测试内容构建

        private static int ConfigureSpawners(Scene scene)
        {
            EnemySpawner[] spawners = UnityEngine.Object.FindObjectsOfType<EnemySpawner>(true);
            int configured = 0;
            for (int i = 0; i < spawners.Length; i++)
            {
                EnemySpawner spawner = spawners[i];
                if (spawner == null || spawner.gameObject.scene != scene)
                {
                    continue;
                }

                SerializedObject serialized = new SerializedObject(spawner);
                SerializedProperty spawnOnStart = serialized.FindProperty("spawnOnStart");
                SerializedProperty respawn = serialized.FindProperty("respawnEnabled");
                if (spawnOnStart != null)
                {
                    spawnOnStart.boolValue = false;
                }

                if (respawn != null)
                {
                    respawn.boolValue = false;
                }

                serialized.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(spawner);
                configured++;
            }

            return configured;
        }

        private static GameObject CreateTestZone(Transform runData, TMP_FontAsset font)
        {
            GameObject zoneObject = new GameObject(TestZoneName);
            zoneObject.transform.SetParent(runData, false);
            zoneObject.transform.position = TestZonePosition;

            BoxCollider2D box = zoneObject.AddComponent<BoxCollider2D>();
            box.size = TestZoneSize;
            box.offset = Vector2.zero;
            box.isTrigger = true;

            BlessingTriggerZone zone = zoneObject.AddComponent<BlessingTriggerZone>();
            zone.Configure(3, true);

            BlessingTriggerZoneVisualizer visualizer = zoneObject.AddComponent<BlessingTriggerZoneVisualizer>();
            visualizer.Configure(font, null);

            EditorUtility.SetDirty(zoneObject);
            EditorUtility.SetDirty(zone);
            EditorUtility.SetDirty(visualizer);
            return zoneObject;
        }

        private static int DecorateBlessingZones(Scene scene, TMP_FontAsset font)
        {
            BlessingTriggerZone[] zones = UnityEngine.Object.FindObjectsOfType<BlessingTriggerZone>(true);
            int decorated = 0;
            for (int i = 0; i < zones.Length; i++)
            {
                BlessingTriggerZone zone = zones[i];
                if (zone == null || zone.gameObject.scene != scene)
                {
                    continue;
                }

                BlessingTriggerZoneVisualizer visualizer = zone.GetComponent<BlessingTriggerZoneVisualizer>();
                if (visualizer == null)
                {
                    visualizer = zone.gameObject.AddComponent<BlessingTriggerZoneVisualizer>();
                }

                // label 传 null → 可视化器按「物体名 + 区域编号」自动生成标注。
                visualizer.Configure(font, null);
                EditorUtility.SetDirty(zone);
                EditorUtility.SetDirty(visualizer);
                decorated++;
            }

            return decorated;
        }

        private static GameObject CreateTestChest(Transform parent, TMP_FontAsset font, string name, string labelName,
            string containerId, Vector3 position, string labelText, ChestItemSpec[] items)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ChestPrefabPath);
            if (prefab == null)
            {
                Debug.LogError("[BattleTest] 找不到宝箱预制体：" + ChestPrefabPath);
                return null;
            }

            for (int i = 0; i < items.Length; i++)
            {
                if (items[i].Item == null)
                {
                    Debug.LogError("[BattleTest] 宝箱固定内容物为空：" + name + " 第 " + (i + 1) + " 项");
                    return null;
                }
            }

            GameObject chest = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            if (chest == null)
            {
                return null;
            }

            chest.name = name;
            chest.transform.position = position;

            LootContainer loot = chest.GetComponent<LootContainer>();
            if (loot == null)
            {
                Debug.LogError("[BattleTest] 宝箱预制体缺少 LootContainer：" + ChestPrefabPath);
                return null;
            }

            SerializedObject serialized = new SerializedObject(loot);
            SetBool(serialized, "autoCollectOnOpen", false);
            SetBool(serialized, "overrideChannelDuration", true);
            SetFloat(serialized, "channelDurationOverride", ChannelDurationOverride);
            SetBool(serialized, "useFixedLoot", true);
            SetString(serialized, "containerId", containerId);

            SerializedProperty fixedLoot = serialized.FindProperty("fixedLoot");
            if (fixedLoot == null)
            {
                Debug.LogError("[BattleTest] LootContainer 缺少 fixedLoot 字段（脚本未编译？）");
                return null;
            }

            fixedLoot.arraySize = items.Length;
            for (int i = 0; i < items.Length; i++)
            {
                SerializedProperty element = fixedLoot.GetArrayElementAtIndex(i);
                SerializedProperty itemProperty = element.FindPropertyRelative("item");
                SerializedProperty countProperty = element.FindPropertyRelative("count");
                if (itemProperty != null)
                {
                    itemProperty.objectReferenceValue = items[i].Item;
                }

                if (countProperty != null)
                {
                    countProperty.intValue = items[i].Count;
                }
            }

            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(loot);

            CreateWorldLabel(parent, labelName, labelText, position + new Vector3(0f, 1.15f, 0f), font, 0.3f);
            return chest;
        }

        private static void CreateWorldLabel(Transform parent, string name, string text, Vector3 position,
            TMP_FontAsset font, float fontSize)
        {
            GameObject labelObject = new GameObject(name);
            labelObject.transform.SetParent(parent, false);
            labelObject.transform.position = position;

            TextMeshPro label = labelObject.AddComponent<TextMeshPro>();
            label.font = font;
            label.fontSharedMaterial = font.material;
            label.text = text;
            label.fontSize = fontSize;
            label.color = new Color(1f, 0.95f, 0.72f, 1f);
            label.alignment = TextAlignmentOptions.Center;
            label.enableWordWrapping = false;
            label.overflowMode = TextOverflowModes.Overflow;
            label.sortingLayerID = SortingLayer.NameToID("Entities");
            label.sortingOrder = 100;
        }

        private static GameObject CreateToolbar(Scene scene, GameObject playerObject, TMP_FontAsset font)
        {
            GameObject canvasObject = new GameObject(ToolbarCanvasName,
                typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));

            Canvas canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 260;

            CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            BattleTestToolbarUI toolbar = canvasObject.AddComponent<BattleTestToolbarUI>();

            RunAxesController axes = UnityEngine.Object.FindObjectOfType<RunAxesController>(true);
            JoannaPlayer player = playerObject != null
                ? playerObject.GetComponent<JoannaPlayer>()
                : UnityEngine.Object.FindObjectOfType<JoannaPlayer>(true);
            GameObject skeletonPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SkeletonPrefabPath);
            EnemySpawner spawner = FindPreferredSpawner(scene);

            if (axes == null)
            {
                Debug.LogWarning("[BattleTest] 场景中找不到 RunAxesController，工具条双轴按钮将在运行时报未绑定。");
            }

            if (player == null)
            {
                Debug.LogWarning("[BattleTest] 场景中找不到 JoannaPlayer，工具条召唤按钮将在运行时报未绑定。");
            }

            SerializedObject serialized = new SerializedObject(toolbar);
            SetObject(serialized, "axes", axes);
            SetObject(serialized, "player", player);
            SetObject(serialized, "skeletonPrefab", skeletonPrefab);
            SetObject(serialized, "spawner", spawner);
            SetObject(serialized, "font", font);
            serialized.ApplyModifiedPropertiesWithoutUndo();

            EditorUtility.SetDirty(toolbar);
            return canvasObject;
        }

        private static EnemySpawner FindPreferredSpawner(Scene scene)
        {
            EnemySpawner[] spawners = UnityEngine.Object.FindObjectsOfType<EnemySpawner>(true);
            EnemySpawner first = null;
            for (int i = 0; i < spawners.Length; i++)
            {
                EnemySpawner spawner = spawners[i];
                if (spawner == null || spawner.gameObject.scene != scene)
                {
                    continue;
                }

                if (spawner.name.Contains("外围巡逻"))
                {
                    return spawner;
                }

                if (first == null && spawner.isActiveAndEnabled)
                {
                    first = spawner;
                }
            }

            return first;
        }

        #endregion

        #region 清理与查找

        private static int RemoveGeneratedObjects(Scene scene)
        {
            HashSet<string> names = new HashSet<string>
            {
                TestChestBuildName,
                TestChestSupplyName,
                TestChestBuildLabelName,
                TestChestSupplyLabelName,
                TestZoneName,
                ToolbarCanvasName,
            };

            List<GameObject> toRemove = new List<GameObject>();
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                Transform[] all = roots[i].GetComponentsInChildren<Transform>(true);
                for (int j = 0; j < all.Length; j++)
                {
                    if (names.Contains(all[j].name))
                    {
                        toRemove.Add(all[j].gameObject);
                    }
                }
            }

            for (int i = 0; i < toRemove.Count; i++)
            {
                if (toRemove[i] != null)
                {
                    Object.DestroyImmediate(toRemove[i]);
                }
            }

            return toRemove.Count;
        }

        private static Transform FindInScene(Scene scene, string name)
        {
            GameObject[] roots = scene.GetRootGameObjects();

            // 先按根节点匹配：battle_test 内部存在同名嵌套物体（如 终局结算面板画布/结算面板/本局数据），
            // 必须先命中真正的根节点，避免把测试赐福区挂到结算面板的数据节点下。
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i].name == name)
                {
                    return roots[i].transform;
                }
            }

            for (int i = 0; i < roots.Length; i++)
            {
                Transform[] all = roots[i].GetComponentsInChildren<Transform>(true);
                for (int j = 0; j < all.Length; j++)
                {
                    if (all[j].name == name)
                    {
                        return all[j];
                    }
                }
            }

            return null;
        }

        private static bool AssetExists(string path)
        {
            return AssetDatabase.LoadAssetAtPath<Object>(path) != null;
        }

        private static ItemDefinitionSO LoadItem(string path)
        {
            ItemDefinitionSO item = AssetDatabase.LoadAssetAtPath<ItemDefinitionSO>(path);
            if (item == null)
            {
                Debug.LogError("[BattleTest] 找不到物品资产：" + path);
            }

            return item;
        }

        private static void SetBool(SerializedObject serialized, string propertyPath, bool value)
        {
            SerializedProperty property = serialized.FindProperty(propertyPath);
            if (property != null)
            {
                property.boolValue = value;
            }
            else
            {
                Debug.LogWarning("[BattleTest] 找不到序列化字段：" + propertyPath);
            }
        }

        private static void SetFloat(SerializedObject serialized, string propertyPath, float value)
        {
            SerializedProperty property = serialized.FindProperty(propertyPath);
            if (property != null)
            {
                property.floatValue = value;
            }
            else
            {
                Debug.LogWarning("[BattleTest] 找不到序列化字段：" + propertyPath);
            }
        }

        private static void SetString(SerializedObject serialized, string propertyPath, string value)
        {
            SerializedProperty property = serialized.FindProperty(propertyPath);
            if (property != null)
            {
                property.stringValue = value;
            }
            else
            {
                Debug.LogWarning("[BattleTest] 找不到序列化字段：" + propertyPath);
            }
        }

        private static void SetObject(SerializedObject serialized, string propertyPath, Object value)
        {
            SerializedProperty property = serialized.FindProperty(propertyPath);
            if (property != null)
            {
                property.objectReferenceValue = value;
            }
            else
            {
                Debug.LogWarning("[BattleTest] 找不到序列化字段：" + propertyPath);
            }
        }

        #endregion

        private struct ChestItemSpec
        {
            public readonly ItemDefinitionSO Item;
            public readonly int Count;

            public ChestItemSpec(ItemDefinitionSO item, int count)
            {
                Item = item;
                Count = count;
            }
        }
    }
}
#endif
