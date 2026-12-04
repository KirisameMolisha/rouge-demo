#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Rouge.EditorTools
{
    /// <summary>
    /// T5 编辑器引导：域重载后按需执行资产 / 场景构建。
    /// **默认关闭（opt-in）**：只有工作区存在明确允许标记 B:/Unity/T5_allow_autorebuild 时才执行。
    /// 原因：2026-11-30 19:48 的一次重编译域重载曾静默触发全量重建，把
    ///   Rouge/Assets/ScriptableObjects/Items/Item_HolyCharm.asset 的 buildFamily/buildModifiers 覆盖为空，
    ///   并把 battle.unity 里已接好的赐福三选一面板抹掉；测试工具的自动化不应改写运行时资产与场景。
    /// 需要重建时：创建 T5_allow_autorebuild 后重载域（或从菜单手动构建），用完删除该标记。
    /// 旧的 B:/Unity/T5_pause 暂停标记仍然兼容，但已不再是主要开关。
    /// </summary>
    [InitializeOnLoad]
    public static class T5Bootstrap
    {
        private const string AllowFile = "B:/Unity/T5_allow_autorebuild";
        private const string PauseFile = "B:/Unity/T5_pause";

        static T5Bootstrap()
        {
            EditorApplication.delayCall += Run;
        }

        private static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += Run;
                return;
            }

            // 默认不跑：自动重建会覆盖运行时资产与场景（见类注释），必须显式 opt-in。
            if (!File.Exists(AllowFile))
            {
                T5Util.Log("bootstrap skipped (opt-in off): 未找到 " + AllowFile + "，如需重建请创建该标记");
                return;
            }

            if (File.Exists(PauseFile))
            {
                T5Util.Log("bootstrap paused (pause file exists)");
                return;
            }

            try
            {
                T5Util.Log("=== T5 bootstrap begin (opt-in) ===");
                T5AssetBuilder.BuildAll();
                T5SceneBuilder.BuildAll();
                T5Util.Log("=== T5 bootstrap done ===");
            }
            catch (System.Exception e)
            {
                T5Util.Status("error: " + e);
                T5Util.Log("EXCEPTION " + e);
            }
        }
    }

    // regression-check: 2026-11-30 23:0x 域重载回归触发点（仅注释，可长期保留）
}
#endif
