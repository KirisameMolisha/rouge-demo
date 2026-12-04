#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Rouge.Battle.UI;
using Rouge.Core.Data;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace Rouge.EditorTools
{
    /// <summary>
    /// ▸ 模块：T5Menu（战斗 UI 手动重建入口）
    ///   是什么：「Rouge/测试工具/重建战斗 UI 画布」菜单。task-62 把域重载自动重建改成 opt-in 之后，
    ///           T5AssetBuilder / T5SceneBuilder 失去可执行入口；本菜单提供显式、可确认的重建通道。
    ///   怎么用：菜单 → 二次确认 → 依次执行 T5AssetBuilder.BuildAll、T5SceneBuilder.BuildAll、
    ///           Phase23SceneBuilder.BuildAll（把 2.3 的赐福面板/突变面板/侵蚀提示等画布节点补回），
    ///           随后保存 battle.unity 与资产库。
    ///   约束：只重建 battle.unity；绝不写 Assets/ScriptableObjects/Items/ 下的运行时道具资产；
    ///         B:/Unity/T5_pause 存在时中止。
    /// </summary>
    public static class T5Menu
    {
        public const string MenuPath = "Rouge/测试工具/重建战斗 UI 画布";

        private const string PauseFile = "B:/Unity/T5_pause";
        private const string ScenePath = "Assets/Scenes/battle.unity";

        private static readonly string[] ItemAssetPaths =
        {
            "Assets/ScriptableObjects/Items/Item_GoldCoin.asset",
            "Assets/ScriptableObjects/Items/Item_HealPotion.asset",
            "Assets/ScriptableObjects/Items/Item_HeavyRelic.asset",
            "Assets/ScriptableObjects/Items/Item_HolyCharm.asset",
        };

        [MenuItem(MenuPath, false, 2300)]
        public static void RebuildBattleUiCanvas()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog("无法重建", "请先退出播放模式，再重建战斗 UI 画布。", "知道了");
                return;
            }

            if (File.Exists(PauseFile))
            {
                EditorUtility.DisplayDialog(
                    "重建已暂停",
                    "检测到 B:/Unity/T5_pause，重建被暂停。\n\n请先删除该文件后再重试。",
                    "知道了");
                T5Util.Log("[T5-MENU] aborted: pause file exists -> " + PauseFile);
                return;
            }

            bool confirmed = EditorUtility.DisplayDialog(
                "重建战斗 UI 画布",
                "将重建 " + ScenePath + " 的 UI 画布节点，并覆盖该场景文件。\n" +
                "请先提交或备份当前场景。\n\n" +
                "不会写入 Assets/ScriptableObjects/Items/ 下的道具资产。",
                "开始重建",
                "取消");
            if (!confirmed)
            {
                T5Util.Log("[T5-MENU] cancelled by user");
                return;
            }

            ExecuteRebuild();
        }

        /// <summary>
        /// 菜单确认后的重建核心；不弹模态框，便于自动化验证直接调用（与菜单确认后的执行路径一致）。
        /// 返回一行汇总日志文本（同时写入 Console）。
        /// </summary>
        public static string ExecuteRebuild()
        {
            string missing = FindMissingItemAsset();
            if (!string.IsNullOrEmpty(missing))
            {
                string abort = "[T5-MENU] rebuild aborted: 缺少运行时道具资产（重建链路禁止写 Items/，请先人工补齐）：" + missing;
                Debug.LogError(abort);
                return abort;
            }

            string itemsBefore = HashItemAssets();

            Stopwatch stopwatch = Stopwatch.StartNew();
            T5AssetBuilder.BuildAll();
            T5SceneBuilder.BuildAll();
            Phase23SceneBuilder.BuildAll();
            Phase24SceneBuilder.BuildAll(false);
            stopwatch.Stop();

            Scene scene = SceneManager.GetActiveScene();
            bool saved = EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();

            string itemsAfter = HashItemAssets();
            bool itemsUntouched = string.Equals(itemsBefore, itemsAfter, StringComparison.Ordinal);

            BlessingPanelUI panel = UnityEngine.Object.FindObjectOfType<BlessingPanelUI>(true);
            BattleBlessingCoordinator coordinator = UnityEngine.Object.FindObjectOfType<BattleBlessingCoordinator>(true);
            bool blessingPanelPresent = panel != null;
            bool blessingPanelScaled = panel != null && panel.transform.localScale.x > 0.99f;
            bool coordinatorPanelLinked = coordinator != null && coordinator.Panel != null;
            bool characterPanelPresent = UnityEngine.Object.FindObjectOfType<CharacterPanelUI>(true) != null;
            bool pausePanelPresent = UnityEngine.Object.FindObjectOfType<PausePanelUI>(true) != null;

            string summary =
                "[T5-MENU] scene=" + scene.path +
                " roots=" + scene.GetRootGameObjects().Length +
                " canvases=[" + CollectCanvasNames(scene) + "]" +
                " blessingPanel=" + blessingPanelPresent +
                " blessingScale=" + blessingPanelScaled +
                " coordinatorPanel=" + coordinatorPanelLinked +
                " characterPanel=" + characterPanelPresent +
                " pausePanel=" + pausePanelPresent +
                " itemsUntouched=" + itemsUntouched +
                " saved=" + saved +
                " elapsed=" + stopwatch.ElapsedMilliseconds + "ms";
            T5Util.Log(summary);

            if (!itemsUntouched)
            {
                Debug.LogError("[T5-MENU] Items/ 资产在重建过程中被改写，请检查 T5AssetBuilder 是否仍使用 LoadExistingItem。");
            }

            if (!blessingPanelPresent || !blessingPanelScaled || !coordinatorPanelLinked)
            {
                Debug.LogError("[T5-MENU] 重建后赐福面板/协调器接线校验失败，请检查 Phase23SceneBuilder.BuildAll。");
            }

            return summary;
        }

        private static string FindMissingItemAsset()
        {
            List<string> missing = new List<string>();
            for (int i = 0; i < ItemAssetPaths.Length; i++)
            {
                if (AssetDatabase.LoadAssetAtPath<ItemDefinitionSO>(ItemAssetPaths[i]) == null)
                {
                    missing.Add(ItemAssetPaths[i]);
                }
            }

            return missing.Count > 0 ? string.Join(", ", missing.ToArray()) : string.Empty;
        }

        private static string HashItemAssets()
        {
            StringBuilder builder = new StringBuilder(ItemAssetPaths.Length * 72);
            using (SHA256 sha = SHA256.Create())
            {
                for (int i = 0; i < ItemAssetPaths.Length; i++)
                {
                    string path = ItemAssetPaths[i];
                    try
                    {
                        byte[] bytes = File.ReadAllBytes(path);
                        byte[] hash = sha.ComputeHash(bytes);
                        builder.Append(Path.GetFileName(path)).Append('=').Append(ToHex(hash)).Append(';');
                    }
                    catch (Exception exception)
                    {
                        builder.Append(Path.GetFileName(path)).Append("=ERROR:").Append(exception.Message).Append(';');
                    }
                }
            }

            return builder.ToString();
        }

        private static string ToHex(byte[] bytes)
        {
            StringBuilder builder = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++)
            {
                builder.Append(bytes[i].ToString("X2"));
            }

            return builder.ToString();
        }

        private static string CollectCanvasNames(Scene scene)
        {
            Canvas[] canvases = UnityEngine.Object.FindObjectsOfType<Canvas>(true);
            List<string> names = new List<string>();
            for (int i = 0; i < canvases.Length; i++)
            {
                Canvas canvas = canvases[i];
                if (canvas == null || canvas.gameObject.scene != scene)
                {
                    continue;
                }

                names.Add(canvas.name + "(order=" + canvas.sortingOrder + ")");
            }

            return string.Join(" | ", names.ToArray());
        }
    }
}
#endif
