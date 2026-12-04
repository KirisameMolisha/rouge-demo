#if UNITY_EDITOR
using System;
using System.IO;
using Rouge.Battle.Combat;
using Rouge.Battle.EnemySystem;
using Rouge.Battle.Loot;
using Rouge.Battle.Map;
using Rouge.Core.Data;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace Rouge.EditorTools
{
    /// <summary>
    /// Phase 2.2 Task E：敌人预制体（Necro / Bringer）与开放地图占位瓦片的一键构建。
    /// 仅在编辑器内使用；不触碰 Phase 2.1 的 T5 构建链。
    /// </summary>
    public static class Phase22AssetBuilder
    {
        public const string LogPath = "B:/Unity/Phase22_build.log";

        public const string SkeletonPrefabPath = "Assets/Prefabs/Enemy/SkeletonEnemy.prefab";
        public const string NecroPrefabPath = "Assets/Prefabs/Enemy/NecroEnemy.prefab";
        public const string BringerPrefabPath = "Assets/Prefabs/Enemy/BringerEnemy.prefab";

        public const string SkeletonControllerPath = "Assets/Animators/Enemies/Skeleton.controller";
        public const string NecroControllerPath = "Assets/Animators/Enemies/Necro.controller";
        public const string BringerControllerPath = "Assets/Animators/Enemies/Bringer.controller";

        public const string NecroSheetPath = "Assets/Sprites/Enemies/Necro/Necromancer_creativekind-Sheet.png";
        public const string BringerSheetPath = "Assets/Sprites/Enemies/Briner of Death/Bringer-of-Death-SpritSheet.png";

        public const string TileRoot = "Assets/ScriptableObjects/Phase22/Tiles";
        public const string GroundSafeTilePath = TileRoot + "/Tile_GroundSafe.asset";
        public const string GroundPollutedTilePath = TileRoot + "/Tile_GroundPolluted.asset";
        public const string WallTilePath = TileRoot + "/Tile_WallStone.asset";

        public const string EnvironmentSheetPath = "Assets/Pixel Heroes Pack/Sprites/EnvironmentTiles.png";

        private const int EnemyLayer = 9;
        private const int PlayerLayerMask = 1 << 8; // Player(256)

        [MenuItem("Rouge/Phase 2.2/① 构建敌人与瓦片资产")]
        public static void BuildAll()
        {
            try
            {
                File.WriteAllText(LogPath, "");
            }
            catch
            {
                // 日志失败不影响构建。
            }

            Log("BuildAll 开始");
            T5Util.EnsureFolder(TileRoot);
            T5Util.EnsureFolder("Assets/Prefabs/Enemy");

            BuildTiles();
            UpdateSkeletonPrefab();
            BuildEnemyPrefab(NecroPrefabPath, "NecroEnemy", SkeletonControllerPath, NecroControllerPath,
                NecroSheetPath, "Necro_00",
                90, 2, 12, 1.85f, 7f, 1.35f, 1.35f, 0.35f, 0.5f,
                4, 16f, new Vector2(3.2f, 4.2f), new Vector2(0f, 2.1f), 3.2f, new Vector2(0f, 1.6f));
            BuildEnemyPrefab(BringerPrefabPath, "BringerEnemy", SkeletonControllerPath, BringerControllerPath,
                BringerSheetPath, "Bringer_00",
                180, 6, 20, 1.55f, 8.5f, 1.9f, 1.8f, 0.5f, 0.7f,
                8, 18f, new Vector2(5.6f, 3.2f), new Vector2(0f, 1.6f), 3.6f, new Vector2(0f, 1.5f));

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            T5Util.Log("Phase 2.2 敌人与瓦片资产构建完成");
            Log("BuildAll 完成");
        }

        private static void BuildTiles()
        {
            // task-110：优先使用 Marshland 32×32 真实瓦片；保留旧 EnvironmentTiles 作为兜底，
            // 以便 Marshland 构建器尚未执行时「①」仍可独立运行。
            MarshlandTileSetSO marshland = MarshlandMapAssetBuilder.LoadTileSet();
            if (marshland != null && marshland.IsValid)
            {
                CreateOrReplaceTile(GroundSafeTilePath, FirstSprite(marshland.safeGround), Color.white, Tile.ColliderType.None);
                CreateOrReplaceTile(GroundPollutedTilePath, FirstSprite(marshland.pollutedGround), Color.white, Tile.ColliderType.None);
                CreateOrReplaceTile(WallTilePath, FirstSprite(marshland.wallStone), Color.white, Tile.ColliderType.Sprite);
                Log("瓦片来源：Marshland（32 PPU 像素瓦片）");
                return;
            }

            Log("WARN MarshlandTileSet 不可用，回退旧 EnvironmentTiles 占位瓦片");
            Sprite safe = LoadSprite(EnvironmentSheetPath, "EnvironmentTiles_1");
            Sprite polluted = LoadSprite(EnvironmentSheetPath, "EnvironmentTiles_2");
            Sprite wall = LoadSprite(EnvironmentSheetPath, "EnvironmentTiles_0");

            CreateOrReplaceTile(GroundSafeTilePath, safe, new Color(0.70f, 0.92f, 0.66f, 1f), Tile.ColliderType.None);
            CreateOrReplaceTile(GroundPollutedTilePath, polluted, new Color(0.72f, 0.50f, 0.86f, 1f), Tile.ColliderType.None);
            CreateOrReplaceTile(WallTilePath, wall, new Color(0.34f, 0.31f, 0.38f, 1f), Tile.ColliderType.Sprite);
        }

        private static Sprite FirstSprite(TileBase[] tiles)
        {
            if (tiles == null)
            {
                return null;
            }

            for (int i = 0; i < tiles.Length; i++)
            {
                Tile tile = tiles[i] as Tile;
                if (tile != null && tile.sprite != null)
                {
                    return tile.sprite;
                }
            }

            return null;
        }

        private static void CreateOrReplaceTile(string path, Sprite sprite, Color color, Tile.ColliderType collider)
        {
            Tile tile = ScriptableObject.CreateInstance<Tile>();
            tile.sprite = sprite;
            tile.color = color;
            tile.colliderType = collider;
            tile.flags = TileFlags.None;

            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(tile, path);
            Log("瓦片已生成：" + path + " sprite=" + (sprite != null ? sprite.name : "<null>"));
        }

        private static void UpdateSkeletonPrefab()
        {
            GameObject root = PrefabUtility.LoadPrefabContents(SkeletonPrefabPath);
            if (root == null)
            {
                Log("ERROR 无法加载 SkeletonEnemy.prefab");
                return;
            }

            try
            {
                ApplyCommon(root, "SkeletonEnemy", SkeletonControllerPath, null, 60, 0, 8, 2.2f, 6f,
                    1.15f, 1.1f, 0.25f, 0.35f, 0, 14f, null, null, null, null);
                SetFloat(root, "EnemyDeath", "deathDelay", 1.35f);
                SetInt(root, "EnemyDeath", "deathDelayMode", 0);
                SetFloat(root, "Health", "maxHp", 60);
                SetInt(root, "Health", "defense", 0);
                SetLayerRecursively(root, EnemyLayer);
                PrefabUtility.SaveAsPrefabAsset(root, SkeletonPrefabPath);
                Log("已更新 SkeletonEnemy.prefab（deathDelay=1.35 / 腐化 +0）");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void BuildEnemyPrefab(
            string targetPath, string prefabName, string templateController, string controllerPath,
            string sheetPath, string spriteName,
            int maxHp, int defense, int damage, float moveSpeed, float detectRange, float attackRange,
            float attackCooldown, float attackWindup, float attackRecovery, int corruptionDelta,
            float leashDistance, Vector2 colliderSize, Vector2 colliderOffset, float corpseRadius,
            Vector2 corpseTriggerPosition)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(targetPath) != null)
            {
                AssetDatabase.DeleteAsset(targetPath);
            }

            if (!AssetDatabase.CopyAsset(SkeletonPrefabPath, targetPath))
            {
                Log("ERROR 复制预制体失败：" + targetPath);
                return;
            }

            GameObject root = PrefabUtility.LoadPrefabContents(targetPath);
            try
            {
                ApplyCommon(root, prefabName, controllerPath, LoadSprite(sheetPath, spriteName),
                    maxHp, defense, damage, moveSpeed, detectRange, attackRange, attackCooldown,
                    attackWindup, attackRecovery, corruptionDelta, leashDistance,
                    colliderSize, colliderOffset, corpseRadius, corpseTriggerPosition);

                Transform child = root.transform.Find("CorpseInteractTrigger");
                if (child != null)
                {
                    child.localPosition = new Vector3(corpseTriggerPosition.x, corpseTriggerPosition.y, 0f);
                    CircleCollider2D circle = child.GetComponent<CircleCollider2D>();
                    if (circle != null)
                    {
                        circle.radius = corpseRadius;
                    }
                }

                PrefabUtility.SaveAsPrefabAsset(root, targetPath);
                Log("已生成预制体：" + targetPath + " hp=" + maxHp + " dmg=" + damage
                    + " 腐化+" + corruptionDelta + " 缩放=" + root.transform.localScale.x);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void ApplyCommon(
            GameObject root, string name, string controllerPath, Sprite sprite,
            int maxHp, int defense, int damage, float moveSpeed, float detectRange, float attackRange,
            float attackCooldown, float attackWindup, float attackRecovery, int corruptionDelta,
            float leashDistance, Vector2? colliderSize, Vector2? colliderOffset, float? corpseRadius,
            Vector2? corpseTriggerPosition)
        {
            root.name = name;
            root.layer = EnemyLayer;
            root.tag = "Enemy";

            if (name == "SkeletonEnemy")
            {
                // Skeleton 保持原 0.6；Necro / Bringer 使用 0.25 的画布留白缩放。
                root.transform.localScale = new Vector3(0.6f, 0.6f, 1f);
            }
            else
            {
                root.transform.localScale = new Vector3(0.25f, 0.25f, 1f);
            }

            Animator animator = FindComponent<Animator>(root);
            if (animator != null)
            {
                animator.runtimeAnimatorController =
                    AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(controllerPath);
            }

            if (sprite != null)
            {
                SpriteRenderer renderer = FindComponent<SpriteRenderer>(root);
                if (renderer != null)
                {
                    renderer.sprite = sprite;
                }
            }

            Component health = FindComponentByName(root, "Health");
            if (health != null)
            {
                SerializedObject so = new SerializedObject(health);
                T5Util.SetInt(so, "maxHp", maxHp);
                T5Util.SetInt(so, "defense", defense);
                T5Util.Apply(so);
            }

            Component brain = FindComponentByName(root, "EnemyBrain");
            if (brain != null)
            {
                SerializedObject so = new SerializedObject(brain);
                T5Util.SetInt(so, "stats.maxHp", maxHp);
                T5Util.SetInt(so, "stats.damage", damage);
                T5Util.SetFloat(so, "stats.moveSpeed", moveSpeed);
                T5Util.SetFloat(so, "stats.detectRange", detectRange);
                T5Util.SetFloat(so, "stats.attackRange", attackRange);
                T5Util.SetFloat(so, "stats.attackCooldown", attackCooldown);
                T5Util.SetFloat(so, "stats.attackWindup", attackWindup);
                T5Util.SetFloat(so, "stats.attackRecovery", attackRecovery);
                T5Util.SetFloat(so, "stats.leashDistance", leashDistance);
                T5Util.SetInt(so, "stats.killCorruptionDelta", corruptionDelta);
                T5Util.Apply(so);
            }

            Component resolver = FindComponentByName(root, "HitResolver");
            if (resolver != null)
            {
                SerializedObject so = new SerializedObject(resolver);
                T5Util.SetInt(so, "targetLayers", PlayerLayerMask);
                T5Util.Apply(so);
            }

            if (colliderSize.HasValue)
            {
                BoxCollider2D box = FindComponent<BoxCollider2D>(root);
                if (box != null)
                {
                    box.size = colliderSize.Value;
                    box.offset = colliderOffset ?? box.offset;
                }
            }

            Component death = FindComponentByName(root, "EnemyDeath");
            if (death != null)
            {
                SerializedObject so = new SerializedObject(death);
                // 死亡延迟对齐各自动画长度：Skeleton 1.333、Necro 0.75、Bringer 0.833。
                float delay = name == "SkeletonEnemy" ? 1.35f : (name == "NecroEnemy" ? 0.75f : 0.833f);
                T5Util.SetFloat(so, "deathDelay", delay);
                T5Util.SetInt(so, "deathDelayMode", 0);
                T5Util.Apply(so);
            }

            // Necro / Bringer 由 Skeleton 预制体复制而来；若不同步写回各自的敌人定义，
            // EnemyBrain.Awake 会按 Skeleton 定义（腐化 +0）覆盖 stats，导致击杀不加腐化。
            AssignEnemyDefinition(root, name);
        }

        private static void AssignEnemyDefinition(GameObject root, string prefabName)
        {
            string archetype = prefabName != null && prefabName.EndsWith("Enemy", StringComparison.Ordinal)
                ? prefabName.Substring(0, prefabName.Length - "Enemy".Length)
                : prefabName;
            string path = "Assets/ScriptableObjects/Configs/Enemies/Enemy_" + archetype + ".asset";
            EnemyDefinitionSO definition = AssetDatabase.LoadAssetAtPath<EnemyDefinitionSO>(path);
            Component brain = FindComponentByName(root, "EnemyBrain");
            if (definition == null || brain == null)
            {
                Log("WARN 敌人定义缺失，保留预制体 stats 兜底：" + path);
                return;
            }

            SerializedObject so = new SerializedObject(brain);
            T5Util.SetObject(so, "enemyDefinition", definition);
            T5Util.Apply(so);
        }

        private static void SetFloat(GameObject root, string componentName, string field, float value)
        {
            Component component = FindComponentByName(root, componentName);
            if (component == null)
            {
                Log("MISSING COMPONENT " + componentName + " on " + root.name);
                return;
            }

            SerializedObject so = new SerializedObject(component);
            T5Util.SetFloat(so, field, value);
            T5Util.Apply(so);
        }

        private static void SetInt(GameObject root, string componentName, string field, int value)
        {
            Component component = FindComponentByName(root, componentName);
            if (component == null)
            {
                Log("MISSING COMPONENT " + componentName + " on " + root.name);
                return;
            }

            SerializedObject so = new SerializedObject(component);
            T5Util.SetInt(so, field, value);
            T5Util.Apply(so);
        }

        private static void SetLayerRecursively(GameObject go, int layer)
        {
            go.layer = layer;
            for (int i = 0; i < go.transform.childCount; i++)
            {
                SetLayerRecursively(go.transform.GetChild(i).gameObject, layer);
            }
        }

        private static Sprite LoadSprite(string texturePath, string spriteName)
        {
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(texturePath);
            for (int i = 0; i < assets.Length; i++)
            {
                Sprite sprite = assets[i] as Sprite;
                if (sprite != null && (string.IsNullOrEmpty(spriteName) || sprite.name == spriteName))
                {
                    return sprite;
                }
            }

            Log("ERROR 未找到精灵：" + texturePath + " / " + spriteName);
            return null;
        }

        private static T FindComponent<T>(GameObject root) where T : Component
        {
            return root.GetComponent<T>() ?? root.GetComponentInChildren<T>(true);
        }

        private static Component FindComponentByName(GameObject root, string typeName)
        {
            Component[] components = root.GetComponents<Component>();
            for (int i = 0; i < components.Length; i++)
            {
                if (components[i] != null && components[i].GetType().Name == typeName)
                {
                    return components[i];
                }
            }

            components = root.GetComponentsInChildren<Component>(true);
            for (int i = 0; i < components.Length; i++)
            {
                if (components[i] != null && components[i].GetType().Name == typeName)
                {
                    return components[i];
                }
            }

            return null;
        }

        private static void Log(string message)
        {
            string line = "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message;
            try
            {
                File.AppendAllText(LogPath, line + "\n");
            }
            catch
            {
                // ignore
            }

            Debug.Log("[Phase22] " + message);
        }
    }
}
#endif
