#if UNITY_EDITOR
using System.Text;
using Rouge.Battle.Encounter;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Rouge.EditorTools
{
    /// <summary>
    /// ▸ 模块：BattleUISceneUtility（战斗场景 UI 输入链路幂等保障）
    ///   是什么：场景构建器保存前的兜底工具，保证——
    ///           1) 场景内有且只有一个 EventSystem，且挂新版 Input System 的
    ///              <see cref="InputSystemUIInputModule"/>（不使用已废弃的 StandaloneInputModule）；
    ///           2) 场景里每个 Canvas（含嵌套画布）都挂 <see cref="GraphicRaycaster"/>。
    ///               Screen Space - Overlay 画布缺 GraphicRaycaster 时按钮永远收不到鼠标点击。
    ///   怎么用：T5 / Phase23 / BattleTest 构建器在 SaveScene 之前调用 <see cref="Ensure(Scene)"/>。
    ///   约束：幂等；重复执行不会叠加组件，也不会删除非 EventSystem / Canvas 的节点。
    /// </summary>
    public static class BattleUISceneUtility
    {
        public const string EventSystemName = "UI事件系统";

        /// <summary>确保 EventSystem 唯一 + 画布 GraphicRaycaster 齐全，返回一行摘要供构建日志使用。</summary>
        public static string Ensure(Scene scene)
        {
            int removed = 0;
            int moduleAdded = 0;
            int raycasterAdded = 0;

            // ── 1. EventSystem：保留第一个，删除同场景多余实例 ──
            EventSystem keep = null;
            EventSystem[] systems = Object.FindObjectsOfType<EventSystem>(true);
            for (int i = 0; i < systems.Length; i++)
            {
                EventSystem system = systems[i];
                if (system == null || system.gameObject.scene != scene)
                {
                    continue;
                }

                if (keep == null)
                {
                    keep = system;
                    continue;
                }

                Debug.LogWarning("[BattleUI] 场景「" + scene.name + "」存在重复 EventSystem："
                                 + system.gameObject.name + "，已删除。", system);
                Object.DestroyImmediate(system.gameObject);
                removed++;
            }

            if (keep == null)
            {
                GameObject eventSystemObject = new GameObject(EventSystemName);
                if (eventSystemObject.scene != scene && scene.IsValid() && scene.isLoaded)
                {
                    SceneManager.MoveGameObjectToScene(eventSystemObject, scene);
                }

                keep = eventSystemObject.AddComponent<EventSystem>();
                moduleAdded++;
            }

            keep.gameObject.name = EventSystemName;
            keep.gameObject.SetActive(true);
            keep.enabled = true;

            // 已废弃的 StandaloneInputModule 与新版 Input System 冲突，按名称移除（避免 CS0618 警告）。
            Component legacyModule = keep.gameObject.GetComponent("StandaloneInputModule");
            if (legacyModule != null)
            {
                Object.DestroyImmediate(legacyModule);
            }

            InputSystemUIInputModule inputModule = keep.GetComponent<InputSystemUIInputModule>();
            if (inputModule == null)
            {
                inputModule = keep.gameObject.AddComponent<InputSystemUIInputModule>();
                moduleAdded++;
            }

            if (inputModule.actionsAsset == null)
            {
                inputModule.AssignDefaultActions();
            }

            inputModule.enabled = true;

            // ── 2. 所有画布补 GraphicRaycaster ──
            Canvas[] canvases = Object.FindObjectsOfType<Canvas>(true);
            for (int i = 0; i < canvases.Length; i++)
            {
                Canvas canvas = canvases[i];
                if (canvas == null || canvas.gameObject.scene != scene)
                {
                    continue;
                }

                if (canvas.GetComponent<GraphicRaycaster>() == null)
                {
                    canvas.gameObject.AddComponent<GraphicRaycaster>();
                    raycasterAdded++;
                }
            }

            return "EventSystem=1 (removed=" + removed + ", moduleAdded=" + moduleAdded
                   + "), GraphicRaycaster +" + raycasterAdded;
        }

        /// <summary>
        /// 一键规范化两个战斗场景：EventSystem 唯一 + 所有画布 GraphicRaycaster +
        /// 场景内 PollutionZone 的 per-tick 双轴归零。可重复执行，菜单入口便于人工验收。
        /// </summary>
        [MenuItem("Rouge/测试工具/Task-65 规范化战斗场景 UI 与污染区")]
        public static void NormalizeBattleScenes()
        {
            StringBuilder report = new StringBuilder("[Task65] 场景规范化\n");
            string[] paths = { "Assets/Scenes/battle.unity", "Assets/Scenes/battle_test.unity" };
            for (int i = 0; i < paths.Length; i++)
            {
                string path = paths[i];
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null)
                {
                    report.AppendLine(path + " | SKIP 不存在");
                    continue;
                }

                Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                string ui = Ensure(scene);

                int zones = 0;
                PollutionZone[] zoneComponents = Object.FindObjectsOfType<PollutionZone>(true);
                for (int z = 0; z < zoneComponents.Length; z++)
                {
                    PollutionZone zone = zoneComponents[z];
                    if (zone == null || zone.gameObject.scene != scene)
                    {
                        continue;
                    }

                    SerializedObject serialized = new SerializedObject(zone);
                    serialized.FindProperty("corruptionPerTick").intValue = 0;
                    serialized.FindProperty("sanityPerTick").intValue = 0;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                    zones++;
                }

                int eventSystems = 0;
                EventSystem[] systems = Object.FindObjectsOfType<EventSystem>(true);
                for (int e = 0; e < systems.Length; e++)
                {
                    if (systems[e] != null && systems[e].gameObject.scene == scene)
                    {
                        eventSystems++;
                    }
                }

                int missingRaycasters = 0;
                Canvas[] canvases = Object.FindObjectsOfType<Canvas>(true);
                for (int c = 0; c < canvases.Length; c++)
                {
                    if (canvases[c] != null && canvases[c].gameObject.scene == scene
                        && canvases[c].GetComponent<GraphicRaycaster>() == null)
                    {
                        missingRaycasters++;
                    }
                }

                EditorSceneManager.MarkSceneDirty(scene);
                bool saved = EditorSceneManager.SaveScene(scene);
                string line = path + " | saved=" + saved + " | zones=" + zones
                              + " | EventSystem=" + eventSystems + " | canvasNoRaycaster=" + missingRaycasters
                              + " | " + ui;
                report.AppendLine(line);
                Debug.Log("[Task65] " + line);
            }

            // 回到测试场景，便于随后直接进入 PlayMode 验收。
            EditorSceneManager.OpenScene("Assets/Scenes/battle_test.unity", OpenSceneMode.Single);
            Debug.Log(report.ToString());
        }
    }
}
#endif
