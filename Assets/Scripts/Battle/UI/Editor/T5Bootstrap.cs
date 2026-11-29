using System.IO;
using UnityEditor;
using UnityEngine;

namespace Rouge.EditorTools
{
    /// <summary>T5 编辑器引导：域重载后自动执行资产/场景构建。</summary>
    [InitializeOnLoad]
    public static class T5Bootstrap
    {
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

            if (File.Exists(PauseFile))
            {
                T5Util.Log("bootstrap paused (pause file exists)");
                return;
            }

            try
            {
                T5Util.Log("=== T5 bootstrap begin ===");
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
}
