#if UNITY_EDITOR
using System;
using System.IO;
using Rouge.Battle.Loot;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Rouge.EditorTools
{
    /// <summary>T5 集成构建工具：仅在编辑器内使用。</summary>
    public static class T5Util
    {
        public const string BuildLogPath = "B:/Unity/T5_build.log";
        public const string StatusPath = "B:/Unity/T5_status.txt";
        public const string FontPath = "Assets/Resources/Fonts/cat SDF.asset";

        public static TMP_FontAsset Font
        {
            get { return AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath); }
        }

        public static void Log(string message)
        {
            string line = "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message;
            try { File.AppendAllText(BuildLogPath, line + "\n"); } catch { }
            Debug.Log("[T5] " + message);
        }

        public static void Status(string message)
        {
            try { File.WriteAllText(StatusPath, message); } catch { }
            Log("STATUS: " + message);
        }

        public static void EnsureFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder)) return;
            folder = folder.Replace('\\', '/');
            if (AssetDatabase.IsValidFolder(folder)) return;

            string parent = Path.GetDirectoryName(folder);
            if (!string.IsNullOrEmpty(parent)) parent = parent.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        public static Sprite LoadSprite(string path)
        {
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sprite == null) Log("WARN missing sprite: " + path);
            return sprite;
        }

        public static T Load<T>(string path) where T : UnityEngine.Object
        {
            T asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset == null) Log("WARN missing asset: " + path);
            return asset;
        }

        public static ScriptableObject CreateOrReplace(Type type, string path)
        {
            if (AssetDatabase.LoadAssetAtPath<ScriptableObject>(path) != null)
            {
                AssetDatabase.DeleteAsset(path);
            }

            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) EnsureFolder(dir.Replace('\\', '/'));

            ScriptableObject instance = ScriptableObject.CreateInstance(type);
            AssetDatabase.CreateAsset(instance, path);
            return instance;
        }

        public static SerializedObject So(UnityEngine.Object target)
        {
            return new SerializedObject(target);
        }

        public static void SetObject(SerializedObject so, string field, UnityEngine.Object value)
        {
            SerializedProperty p = so.FindProperty(field);
            if (p == null) { Log("MISSING FIELD " + so.targetObject.GetType().Name + "." + field); return; }
            p.objectReferenceValue = value;
        }

        public static void SetInt(SerializedObject so, string field, int value)
        {
            SerializedProperty p = so.FindProperty(field);
            if (p == null) { Log("MISSING FIELD " + so.targetObject.GetType().Name + "." + field); return; }
            p.intValue = value;
        }

        public static void SetEnum(SerializedObject so, string field, int value)
        {
            SerializedProperty p = so.FindProperty(field);
            if (p == null) { Log("MISSING FIELD " + so.targetObject.GetType().Name + "." + field); return; }
            p.enumValueIndex = value;
        }

        public static void SetFloat(SerializedObject so, string field, float value)
        {
            SerializedProperty p = so.FindProperty(field);
            if (p == null) { Log("MISSING FIELD " + so.targetObject.GetType().Name + "." + field); return; }
            p.floatValue = value;
        }

        public static void SetBool(SerializedObject so, string field, bool value)
        {
            SerializedProperty p = so.FindProperty(field);
            if (p == null) { Log("MISSING FIELD " + so.targetObject.GetType().Name + "." + field); return; }
            p.boolValue = value;
        }

        public static void SetString(SerializedObject so, string field, string value)
        {
            SerializedProperty p = so.FindProperty(field);
            if (p == null) { Log("MISSING FIELD " + so.targetObject.GetType().Name + "." + field); return; }
            p.stringValue = value;
        }

        public static void SetColor(SerializedObject so, string field, Color value)
        {
            SerializedProperty p = so.FindProperty(field);
            if (p == null) { Log("MISSING FIELD " + so.targetObject.GetType().Name + "." + field); return; }
            p.colorValue = value;
        }

        public static void SetVector2(SerializedObject so, string field, Vector2 value)
        {
            SerializedProperty p = so.FindProperty(field);
            if (p == null) { Log("MISSING FIELD " + so.targetObject.GetType().Name + "." + field); return; }
            p.vector2Value = value;
        }

        public static void SetVector3(SerializedObject so, string field, Vector3 value)
        {
            SerializedProperty p = so.FindProperty(field);
            if (p == null) { Log("MISSING FIELD " + so.targetObject.GetType().Name + "." + field); return; }
            p.vector3Value = value;
        }

        public static void SetDropTable(SerializedObject so, string field, LootDropEntry[] table)
        {
            SerializedProperty array = so.FindProperty(field);
            if (array == null) { Log("MISSING FIELD " + so.targetObject.GetType().Name + "." + field); return; }
            array.arraySize = table == null ? 0 : table.Length;
            for (int i = 0; i < array.arraySize; i++)
            {
                SerializedProperty entry = array.GetArrayElementAtIndex(i);
                entry.FindPropertyRelative("item").objectReferenceValue = table[i].Item;
                entry.FindPropertyRelative("weight").intValue = table[i].Weight;
                entry.FindPropertyRelative("minCount").intValue = table[i].MinCount;
                entry.FindPropertyRelative("maxCount").intValue = table[i].MaxCount;
            }
        }

        public static RectTransform NewRect(string name, Transform parent, Vector2 size, Vector2 position)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            RectTransform rt = (RectTransform)go.transform;
            rt.sizeDelta = size;
            rt.anchoredPosition = position;
            return rt;
        }

        public static Image NewImage(string name, Transform parent, Color color, Vector2 size, Vector2 position, bool raycast = false)
        {
            RectTransform rt = NewRect(name, parent, size, position);
            Image image = rt.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycast;
            return image;
        }

        public static TextMeshProUGUI NewText(string name, Transform parent, string text, float fontSize, Color color, Vector2 size, Vector2 position, TextAlignmentOptions alignment = TextAlignmentOptions.Center)
        {
            RectTransform rt = NewRect(name, parent, size, position);
            TextMeshProUGUI tmp = rt.gameObject.AddComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.color = color;
            tmp.alignment = alignment;
            tmp.raycastTarget = false;
            TMP_FontAsset font = Font;
            if (font != null) tmp.font = font;
            return tmp;
        }

        public static Button NewButton(string name, Transform parent, string label, Color color, Vector2 size, Vector2 position, float fontSize = 22f)
        {
            Image bg = NewImage(name, parent, color, size, position, true);
            Button button = bg.gameObject.AddComponent<Button>();
            button.targetGraphic = bg;
            ColorBlock colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.12f, 1.12f, 1.12f, 1f);
            colors.pressedColor = new Color(0.85f, 0.85f, 0.85f, 1f);
            button.colors = colors;

            NewText("Label", bg.transform, label, fontSize, Color.white, size, Vector2.zero);
            return button;
        }

        public static GameObject SavePrefab(GameObject go, string path, bool destroyInstance = true)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) EnsureFolder(dir.Replace('\\', '/'));

            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(go, path);
            if (prefab == null) Log("ERROR failed to save prefab: " + path);
            else
            {
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Log("saved prefab: " + path);
            }

            if (destroyInstance) UnityEngine.Object.DestroyImmediate(go);
            return prefab;
        }

        public static void Apply(SerializedObject so)
        {
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        public static void SaveAssets()
        {
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }
    }
}
#endif
