#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Editor;

namespace Rouge.EditorTools
{
    /// <summary>
    /// Generates the typed C# wrapper for Assets/Input/RougeInput.inputactions into
    /// Assets/Scripts/Core/Input/Generated so the wrapper compiles inside Rouge.Runtime.
    /// This file lives in an Editor folder and is not included in player builds.
    /// </summary>
    [InitializeOnLoad]
    public static class RougeInputWrapperGenerator
    {
        private const string AssetPath = "Assets/Input/RougeInput.inputactions";
        private const string OutputPath = "Assets/Scripts/Core/Input/Generated/RougeInputActions.cs";
        private const string ClassName = "RougeInputActions";
        private const string NamespaceName = "Rouge.Core.Input";

        static RougeInputWrapperGenerator()
        {
            EditorApplication.delayCall += GenerateIfNeeded;
        }

        [MenuItem("Rouge/Input/Regenerate Input Wrapper")]
        public static void GenerateIfNeeded()
        {
            if (!File.Exists(AssetPath))
            {
                return;
            }

            if (File.Exists(OutputPath) &&
                File.GetLastWriteTimeUtc(OutputPath) >= File.GetLastWriteTimeUtc(AssetPath))
            {
                return;
            }

            Generate();
        }

        [MenuItem("Rouge/Input/Force Regenerate Input Wrapper")]
        public static void Generate()
        {
            var asset = AssetDatabase.LoadAssetAtPath<InputActionAsset>(AssetPath);
            if (asset == null)
            {
                Debug.LogError("[RougeInput] Could not load " + AssetPath);
                return;
            }

            var directory = Path.GetDirectoryName(OutputPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var options = new InputActionCodeGenerator.Options
            {
                className = ClassName,
                namespaceName = NamespaceName,
                sourceAssetPath = AssetPath,
            };

            if (!InputActionCodeGenerator.GenerateWrapperCode(OutputPath, asset, options))
            {
                Debug.LogError("[RougeInput] Wrapper generation failed.");
                return;
            }

            AssetDatabase.ImportAsset(OutputPath, ImportAssetOptions.ForceUpdate);
            Debug.Log("[RougeInput] Generated " + OutputPath);
        }
    }
}
#endif
