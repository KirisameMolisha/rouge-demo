using System;
using System.Collections.Generic;
using System.IO;
using Rouge.Battle.Encounter;
using Rouge.Battle.EnemySystem;
using Rouge.Battle.Extraction;
using Rouge.Battle.Navigation;
using Rouge.Battle.Run;
using Rouge.Battle.UI;
using Rouge.Core.Data;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using UnityEngine.UI;

namespace Rouge.EditorTools
{
    /// <summary>
    /// Phase 2.2 Task E：在 battle.unity 上增量搭建全连通开放地图（A 外围区 / B 污染带 / 封闭检验点）、
    /// 全局管理器与两张独立顶层 Canvas。保留 Phase 2.1 全部既有对象与 UI。
    /// </summary>
    public static class Phase22SceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/battle.unity";
        public const string LogPath = "B:/Unity/Phase22_scene.log";

        public const string MapRootName = "开放地图（Phase 2.2）";
        public const string ManagerRootName = "全局管理器（Phase 2.2）";
        /// <summary>旧版独立覆盖画布的根名：已合并进主画布的 LayerOverlay，这里只用于清理历史残留。</summary>
        public const string OverlayCanvasName = "撤离状态覆盖画布";
        public const string OutcomeCanvasName = "终局结算面板画布";

        private const int LayerDefault = 0;
        private const int LayerPlayer = 8;
        private const int LayerEnemy = 9;
        private const int LayerInteractable = 10;
        private const int LayerLoot = 11;
        private const int LayerExtraction = 12;
        private const int LayerGround = 14;

        private static readonly Vector2 PlayerSpawn = new Vector2(-20f, 10f);

        // 地图区块碰撞开关（#4 已恢复正式阻挡）。
        // 置 false（当前值）时：「障碍墙体」TilemapCollider2D 与「墙体碰撞（补强）」中
        // A 外围区 / B 污染带 的 6 面内部静态墙都是**实体碰撞**，玩家被地形挡住。
        // 置 true 只是历史排查用的临时开关：会把上述内部墙改成 Trigger，物理上可穿越，
        // 但 GridNavMap 仍按 obstacleMask 采样到它们（不改变寻路拓扑、不会烘焙报错）。
        // 无论开关，外边界 4 面、检验点 8 面与两扇门都保持实体，避免穿出地图并保留「进门锁门」语义。
        // 改完需重跑「Rouge/Phase 2.2/② 搭建开放地图场景」才会写进 battle.unity。
        private const bool TemporarilyClearMapBlockCollisions = false;

        [MenuItem("Rouge/Phase 2.2/② 搭建开放地图场景")]
        public static void BuildAll()
        {
            try
            {
                File.WriteAllText(LogPath, "");
            }
            catch
            {
                // ignore
            }

            Scene scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            Log("BuildAll 开始 scene=" + scene.path);
            RemovePreviousRoots(scene);

            GameObject mapRoot = new GameObject(MapRootName);
            BuildTilemaps(mapRoot.transform);
            BuildExtractionPoints(mapRoot.transform);
            BuildPollutionZone(mapRoot.transform);
            BuildSpawners(mapRoot.transform);
            BuildChests(mapRoot.transform);
            BuildCheckpointRoom(mapRoot.transform);
            BuildManager();
            BuildOutcomeCanvas();
            EnsureBattleOverlayMigrated();
            ValidateUICanvasArchitecture();
            UpdateCameraBounds();
            MovePlayerToSpawn();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);

            ValidateNavigation();

            T5Util.Log("Phase 2.2 开放地图场景搭建完成");
            Log("BuildAll 完成并已保存场景");
        }

        // ───────────────────────────── 清理 ─────────────────────────────

        private static void RemovePreviousRoots(Scene scene)
        {
            string[] names =
            {
                MapRootName, ManagerRootName, OverlayCanvasName, OutcomeCanvasName
            };

            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                for (int j = 0; j < names.Length; j++)
                {
                    if (roots[i].name == names[j])
                    {
                        UnityEngine.Object.DestroyImmediate(roots[i]);
                        Log("移除旧根节点：" + names[j]);
                        break;
                    }
                }
            }
        }

        // ───────────────────────────── 地图瓦片 ─────────────────────────────

        private static void BuildTilemaps(Transform parent)
        {
            Tile groundSafe = AssetDatabase.LoadAssetAtPath<Tile>(Phase22AssetBuilder.GroundSafeTilePath);
            Tile groundPolluted = AssetDatabase.LoadAssetAtPath<Tile>(Phase22AssetBuilder.GroundPollutedTilePath);
            Tile wallTile = AssetDatabase.LoadAssetAtPath<Tile>(Phase22AssetBuilder.WallTilePath);
            if (groundSafe == null || groundPolluted == null || wallTile == null)
            {
                Log("ERROR 瓦片资产缺失，请先执行「① 构建敌人与瓦片资产」");
                return;
            }

            GameObject gridGo = new GameObject("网格（Phase 2.2）", typeof(Grid));
            gridGo.transform.SetParent(parent, false);
            Grid grid = gridGo.GetComponent<Grid>();
            grid.cellSize = new Vector3(1f, 1f, 0f);

            Tilemap groundA = CreateTilemap("地面_外围区（安全草地）", gridGo.transform, LayerGround, 2, 0, false);
            Tilemap groundB = CreateTilemap("地面_污染带（紫红污染）", gridGo.transform, LayerGround, 2, 0, false);
            Tilemap wall = CreateTilemap("障碍墙体", gridGo.transform, LayerDefault, 3, -1, true);

            for (int x = -24; x <= 23; x++)
            {
                for (int y = -16; y <= 15; y++)
                {
                    Vector3Int cell = new Vector3Int(x, y, 0);
                    if (x < 0)
                    {
                        groundA.SetTile(cell, groundSafe);
                    }
                    else
                    {
                        groundB.SetTile(cell, groundPolluted);
                    }
                }
            }

            HashSet<Vector2Int> walls = BuildWallLayout();
            List<Vector3Int> wallCells = new List<Vector3Int>();
            foreach (Vector2Int cell in walls)
            {
                wall.SetTile(new Vector3Int(cell.x, cell.y, 0), wallTile);
                wallCells.Add(new Vector3Int(cell.x, cell.y, 0));
            }

            TilemapCollider2D collider = wall.GetComponent<TilemapCollider2D>();
            if (collider != null)
            {
                collider.enabled = true;
                // #10：暂时只保留「可被 GridNavMap 采样」的障碍语义，不再实体阻挡角色移动。
                collider.isTrigger = TemporarilyClearMapBlockCollisions;
            }

            // TilemapCollider2D 的 shape 要等运行时才生成，Awake 阶段的 GridNavMap 会采样不到；
            // 因此同步生成一组等价的 BoxCollider2D 作为静态墙体（TilemapCollider2D 仍保留）。
            BuildWallBoxColliders(wall.transform);

            groundA.CompressBounds();
            groundB.CompressBounds();
            wall.CompressBounds();
            Log("瓦片地图完成：地面A/B 各 48×32，墙体 " + wallCells.Count + " 格");
        }

        private static void BuildWallBoxColliders(Transform parent)
        {
            GameObject group = new GameObject("墙体碰撞（补强）");
            group.transform.SetParent(parent, false);

            // 外边界
            AddBox(group.transform, "墙体_下边界", -24f, -16f, 48f, 1f);
            AddBox(group.transform, "墙体_上边界", -24f, 15f, 48f, 1f);
            AddBox(group.transform, "墙体_左边界", -24f, -16f, 1f, 32f);
            AddBox(group.transform, "墙体_右边界", 23f, -16f, 1f, 32f);

            // A 外围区（#10 暂时性软阻挡：仅导航采样，不实体阻挡）
            AddBox(group.transform, "墙体_A_竖墙", -12f, -6f, 1f, 9f, TemporarilyClearMapBlockCollisions);
            AddBox(group.transform, "墙体_A_横墙", -20f, 4f, 6f, 1f, TemporarilyClearMapBlockCollisions);
            AddBox(group.transform, "墙体_A_短墙", -4f, -12f, 1f, 3f, TemporarilyClearMapBlockCollisions);

            // B 污染带（#10 暂时性软阻挡：仅导航采样，不实体阻挡）
            AddBox(group.transform, "墙体_B_竖墙", 5f, -5f, 1f, 11f, TemporarilyClearMapBlockCollisions);
            AddBox(group.transform, "墙体_B_横墙", 10f, -7f, 3f, 1f, TemporarilyClearMapBlockCollisions);
            AddBox(group.transform, "墙体_B_东墙", 18f, -10f, 1f, 6f, TemporarilyClearMapBlockCollisions);

            // 检验点（左右墙各留 2 格门洞）
            AddBox(group.transform, "墙体_检验点_左墙下段", 9f, 1f, 1f, 4f);
            AddBox(group.transform, "墙体_检验点_左墙上段", 9f, 7f, 1f, 4f);
            AddBox(group.transform, "墙体_检验点_右墙下段", 18f, 1f, 1f, 4f);
            AddBox(group.transform, "墙体_检验点_右墙上段", 18f, 7f, 1f, 4f);
            AddBox(group.transform, "墙体_检验点_下墙", 9f, 1f, 10f, 1f);
            AddBox(group.transform, "墙体_检验点_上墙", 9f, 10f, 10f, 1f);
            AddBox(group.transform, "墙体_检验点_柱_左", 12f, 3f, 1f, 1f);
            AddBox(group.transform, "墙体_检验点_柱_右", 16f, 8f, 1f, 1f);

            Log("静态墙体碰撞补强完成：18 个 BoxCollider2D（内部区块软阻挡 6 个，Trigger=" + TemporarilyClearMapBlockCollisions + "）");
        }

        private static void AddBox(Transform parent, string name, float x, float y, float width, float height, bool isTrigger = false)
        {
            GameObject go = new GameObject(name);
            go.layer = LayerDefault;
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(x + width * 0.5f, y + height * 0.5f, 0f);
            BoxCollider2D box = go.AddComponent<BoxCollider2D>();
            box.size = new Vector2(width, height);
            box.isTrigger = isTrigger;
        }

        private static Tilemap CreateTilemap(string name, Transform parent, int layer, int sortingLayer, int order, bool withCollider)        {
            GameObject go = new GameObject(name, typeof(Tilemap), typeof(TilemapRenderer));
            go.layer = layer;
            go.transform.SetParent(parent, false);
            TilemapRenderer renderer = go.GetComponent<TilemapRenderer>();
            renderer.sortingLayerID = sortingLayer;
            renderer.sortingOrder = order;
            if (withCollider)
            {
                go.AddComponent<TilemapCollider2D>();
            }

            return go.GetComponent<Tilemap>();
        }

        private static HashSet<Vector2Int> BuildWallLayout()
        {
            HashSet<Vector2Int> walls = new HashSet<Vector2Int>();

            // 外围边界（留出相机视野内的完整封闭地图）。
            AddRect(walls, -24, -16, 48, 1);  // 下
            AddRect(walls, -24, 15, 48, 1);   // 上
            AddRect(walls, -24, -16, 1, 32);  // 左
            AddRect(walls, 23, -16, 1, 32);   // 右

            // A 外围区：两段墙体形成绕障测试路径（各留有 2 格通道）。
            AddRect(walls, -12, -6, 1, 9);    // 竖墙 x=-12, y=-6..2
            AddRect(walls, -20, 4, 6, 1);     // 横墙 y=4, x=-20..-15
            AddRect(walls, -4, -12, 1, 3);    // 短竖墙 x=-4, y=-12..-10

            // B 污染带：交错墙体 + 检验点外绕障。
            AddRect(walls, 5, -5, 1, 11);     // 竖墙 x=5, y=-5..5
            AddRect(walls, 10, -7, 3, 1);     // 横墙 y=-7, x=10..12（缺口 13..15）
            AddRect(walls, 18, -10, 1, 6);    // 竖墙 x=18, y=-10..-5

            // 封闭检验点：内部 x=10..17, y=2..9；入口/出口各留 2 格门洞。
            AddRect(walls, 9, 1, 1, 10);      // 左墙 x=9, y=1..10
            AddRect(walls, 18, 1, 1, 10);     // 右墙 x=18, y=1..10
            AddRect(walls, 9, 1, 10, 1);      // 下墙 y=1, x=9..18
            AddRect(walls, 9, 10, 10, 1);     // 上墙 y=10, x=9..18
            for (int y = 5; y <= 6; y++)
            {
                walls.Remove(new Vector2Int(9, y));
                walls.Remove(new Vector2Int(18, y));
            }

            // 房内两根柱子，用于房内绕障与掩体。
            walls.Add(new Vector2Int(12, 3));
            walls.Add(new Vector2Int(16, 8));

            return walls;
        }

        private static void AddRect(HashSet<Vector2Int> set, int x, int y, int width, int height)
        {
            for (int ix = 0; ix < width; ix++)
            {
                for (int iy = 0; iy < height; iy++)
                {
                    set.Add(new Vector2Int(x + ix, y + iy));
                }
            }
        }

        // ───────────────────────────── 撤离点 ─────────────────────────────

        private static void BuildExtractionPoints(Transform parent)
        {
            GameObject group = new GameObject("撤离点（Phase 2.2）");
            group.transform.SetParent(parent, false);
            GameObject skeleton = AssetDatabase.LoadAssetAtPath<GameObject>(Phase22AssetBuilder.SkeletonPrefabPath);

            // ── 常规撤离：8 秒，踏入即读条 ──
            GameObject normal = new GameObject("常规撤离点（8s）");
            normal.layer = LayerExtraction;
            normal.transform.SetParent(group.transform, false);
            normal.transform.position = new Vector3(-18f, -11f, 0f);
            CircleCollider2D normalTrigger = normal.AddComponent<CircleCollider2D>();
            normalTrigger.isTrigger = true;
            normalTrigger.radius = 1.8f;
            AddZoneVisual(normal.transform, new Color(0.35f, 1f, 0.45f, 0.28f), 3.6f);

            GameObject normalSpawnerGo = new GameObject("常规撤离_追击刷怪器");
            normalSpawnerGo.transform.SetParent(normal.transform, false);
            EnemySpawner normalSpawner = normalSpawnerGo.AddComponent<EnemySpawner>();
            Transform[] normalPoints =
            {
                CreatePoint("追击点_西", normalSpawnerGo.transform, new Vector3(-21f, -13f, 0f)),
                CreatePoint("追击点_南", normalSpawnerGo.transform, new Vector3(-18f, -14f, 0f)),
                CreatePoint("追击点_东", normalSpawnerGo.transform, new Vector3(-15f, -13f, 0f))
            };
            ConfigureSpawner(normalSpawner, skeleton, normalPoints, 0, false, false);

            ExtractionPoint normalPoint = normal.AddComponent<ExtractionPoint>();
            ConfigureExtraction(normalPoint, false, 8f, 2f, false, normalTrigger, normalSpawner, skeleton, normalPoints);

            // ── 快速撤离：2 秒，必须 F 交互 ──
            GameObject quick = new GameObject("快速撤离点（2s）");
            quick.layer = LayerExtraction;
            quick.transform.SetParent(group.transform, false);
            quick.transform.position = new Vector3(20f, -12f, 0f);
            CircleCollider2D quickTrigger = quick.AddComponent<CircleCollider2D>();
            quickTrigger.isTrigger = true;
            quickTrigger.radius = 1.6f;
            AddZoneVisual(quick.transform, new Color(1f, 0.55f, 0.15f, 0.32f), 3.2f);

            ExtractionPoint quickPoint = quick.AddComponent<ExtractionPoint>();
            ConfigureExtraction(quickPoint, true, 8f, 2f, true, quickTrigger, null, null, null);
            Log("撤离点完成：常规(-18,-11) 8s 自动；快速(20,-12) 2s 需 F 交互");
        }

        private static void ConfigureExtraction(
            ExtractionPoint point, bool quick, float baseDuration, float quickDuration, bool requireInteraction,
            Collider2D trigger, EnemySpawner spawner, GameObject pursuerPrefab, Transform[] pursuerPoints)
        {
            SerializedObject so = new SerializedObject(point);
            SetBool(so, "isQuickExtraction", quick);
            SetFloat(so, "baseChannelDuration", baseDuration);
            SetFloat(so, "quickChannelDuration", quickDuration);
            SetBool(so, "requireInteractionToStart", requireInteraction);
            SetBool(so, "autoRestartAfterInterrupt", false);
            SetFloat(so, "restartCooldown", 1f);
            SetFloat(so, "triggerRadius", trigger is CircleCollider2D circle ? circle.radius : 1.6f);
            SetBool(so, "syncRadiusFromCollider", true);
            SetBool(so, "spawnPursuersDuringChannel", !quick);
            SetBool(so, "spawnPursuersOnQuickExtraction", false);
            SetInt(so, "pursuerWaveSize", 2);
            SetFloat(so, "pursuerSpawnInterval", 3f);
            SetFloat(so, "firstPursuerDelay", 1.5f);
            SetInt(so, "maxPursuerWaves", 2);
            SetBool(so, "logChannel", true);
            if (spawner != null)
            {
                SetObject(so, "enemySpawner", spawner);
            }

            if (pursuerPrefab != null)
            {
                SetObject(so, "pursuerPrefab", pursuerPrefab);
            }

            if (pursuerPoints != null)
            {
                SetObjectArray(so, "pursuerSpawnPoints", pursuerPoints);
            }

            T5Util.Apply(so);
        }

        private static void AddZoneVisual(Transform parent, Color color, float size)
        {
            GameObject visual = new GameObject("范围光圈（占位）");
            visual.transform.SetParent(parent, false);
            SpriteRenderer renderer = visual.AddComponent<SpriteRenderer>();
            renderer.sprite = LoadEnvironmentSprite();
            renderer.color = color;
            renderer.sortingLayerID = 2;
            renderer.sortingOrder = 5;
            visual.transform.localScale = new Vector3(size, size, 1f);
        }

        // ───────────────────────────── 污染区 ─────────────────────────────

        private static void BuildPollutionZone(Transform parent)
        {
            GameObject zone = new GameObject("污染区（B区）");
            zone.layer = LayerInteractable;
            zone.transform.SetParent(parent, false);
            zone.transform.position = new Vector3(12f, 0f, 0f);
            BoxCollider2D trigger = zone.AddComponent<BoxCollider2D>();
            trigger.isTrigger = true;
            trigger.size = new Vector2(23f, 28f);

            PollutionZone pollution = zone.AddComponent<PollutionZone>();
            SerializedObject so = new SerializedObject(pollution);
            SetObject(so, "zoneTrigger", trigger);
            SetFloat(so, "tickInterval", 1.5f);
            // 用户从未要求「污染区每秒腐化 +2 / 理智 -3」；区域只做标记与阈值侵蚀，
            // per-tick 维持 0，避免重建场景又把旧规则写回来。
            SetInt(so, "corruptionPerTick", 0);
            SetInt(so, "sanityPerTick", 0);
            SetBool(so, "logEnter", true);
            T5Util.Apply(so);
            Log("污染区完成：中心(12,0) 23×28 触发区");
        }

        // ───────────────────────────── 刷怪器 ─────────────────────────────

        private static void BuildSpawners(Transform parent)
        {
            GameObject group = new GameObject("刷怪点（Phase 2.2）");
            group.transform.SetParent(parent, false);

            GameObject skeleton = AssetDatabase.LoadAssetAtPath<GameObject>(Phase22AssetBuilder.SkeletonPrefabPath);
            GameObject necro = AssetDatabase.LoadAssetAtPath<GameObject>(Phase22AssetBuilder.NecroPrefabPath);

            GameObject patrolGo = new GameObject("外围巡逻刷怪器");
            patrolGo.transform.SetParent(group.transform, false);
            EnemySpawner patrol = patrolGo.AddComponent<EnemySpawner>();
            Transform[] patrolPoints =
            {
                CreatePoint("巡逻点_1", patrolGo.transform, new Vector3(-14f, -2f, 0f)),
                CreatePoint("巡逻点_2", patrolGo.transform, new Vector3(-8f, 8f, 0f)),
                CreatePoint("巡逻点_3", patrolGo.transform, new Vector3(-20f, -8f, 0f))
            };
            ConfigureSpawner(patrol, skeleton, patrolPoints, 2, true, true);

            GameObject pollutedGo = new GameObject("污染带刷怪器");
            pollutedGo.transform.SetParent(group.transform, false);
            EnemySpawner polluted = pollutedGo.AddComponent<EnemySpawner>();
            Transform[] pollutedPoints =
            {
                CreatePoint("污染点_1", pollutedGo.transform, new Vector3(4f, 10f, 0f)),
                CreatePoint("污染点_2", pollutedGo.transform, new Vector3(14f, -6f, 0f)),
                CreatePoint("污染点_3", pollutedGo.transform, new Vector3(6f, -10f, 0f))
            };
            ConfigureSpawner(polluted, necro, pollutedPoints, 2, true, true);
            Log("刷怪器完成：Skeleton×2 / Necro×2");
        }

        private static Transform CreatePoint(string name, Transform parent, Vector3 position)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = position;
            return go.transform;
        }

        private static void ConfigureSpawner(EnemySpawner spawner, GameObject prefab, Transform[] points, int maxAlive, bool spawnOnStart, bool respawn)
        {
            SerializedObject so = new SerializedObject(spawner);
            SetObject(so, "enemyPrefab", prefab);
            SetObjectArray(so, "spawnPoints", points);
            SetInt(so, "maxAlive", maxAlive);
            SetFloat(so, "respawnDelay", 3f);
            SetBool(so, "spawnOnStart", spawnOnStart);
            SetBool(so, "respawnEnabled", respawn);
            T5Util.Apply(so);
        }

        // ───────────────────────────── 容器 ─────────────────────────────

        private static void BuildChests(Transform parent)
        {
            GameObject group = new GameObject("容器（Phase 2.2）");
            group.transform.SetParent(parent, false);

            GameObject normalChest = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Loot/NormalChest.prefab");
            GameObject hiddenChest = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Loot/HiddenChest.prefab");

            SpawnPrefab(normalChest, "污染带_普通宝箱", group.transform, new Vector3(5f, -13f, 0f));
            SpawnPrefab(hiddenChest, "污染带_隐藏宝箱", group.transform, new Vector3(21f, 3f, 0f));
            Log("容器完成：污染带普通/隐藏宝箱各 1");
        }

        private static GameObject SpawnPrefab(GameObject prefab, string name, Transform parent, Vector3 position)
        {
            if (prefab == null)
            {
                Log("ERROR 预制体缺失：" + name);
                return null;
            }

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.name = name;
            instance.transform.SetParent(parent, false);
            instance.transform.position = position;
            return instance;
        }

        // ───────────────────────────── 检验点 ─────────────────────────────

        private static void BuildCheckpointRoom(Transform parent)
        {
            GameObject room = new GameObject("检验点（封闭检验点）");
            room.transform.SetParent(parent, false);
            room.transform.position = new Vector3(14f, 6f, 0f);
            CheckpointRoom checkpoint = room.AddComponent<CheckpointRoom>();

            // 触发回调只会发给“持有 Collider2D 的物体”，因此房间根必须自带触发体；
            // 子物体「检验点_触发区」保留为可视/语义触发区，但回调由根上的这个 Collider 承担。
            room.layer = LayerInteractable;
            BoxCollider2D roomTrigger = room.AddComponent<BoxCollider2D>();
            roomTrigger.isTrigger = true;
            roomTrigger.offset = Vector2.zero;
            roomTrigger.size = new Vector2(7.6f, 7.6f);

            GameObject triggerGo = new GameObject("检验点_触发区");
            triggerGo.layer = LayerInteractable;
            triggerGo.transform.SetParent(room.transform, false);
            triggerGo.transform.position = new Vector3(14f, 6f, 0f);
            BoxCollider2D trigger = triggerGo.AddComponent<BoxCollider2D>();
            trigger.isTrigger = true;
            trigger.size = new Vector2(7.6f, 7.6f);

            GameObject entryDoor = CreateDoor("检验点_入口门", room.transform, new Vector3(9.5f, 6f, 0f));
            GameObject exitDoor = CreateDoor("检验点_出口门", room.transform, new Vector3(18.5f, 6f, 0f));

            GameObject spawnerGo = new GameObject("检验点_房内刷怪器");
            spawnerGo.transform.SetParent(room.transform, false);
            EnemySpawner spawner = spawnerGo.AddComponent<EnemySpawner>();
            Transform[] points =
            {
                CreatePoint("房内刷怪点_1", spawnerGo.transform, new Vector3(12f, 4f, 0f)),
                CreatePoint("房内刷怪点_2", spawnerGo.transform, new Vector3(16f, 4f, 0f)),
                CreatePoint("房内刷怪点_3", spawnerGo.transform, new Vector3(14f, 8f, 0f))
            };
            GameObject bringer = AssetDatabase.LoadAssetAtPath<GameObject>(Phase22AssetBuilder.BringerPrefabPath);
            ConfigureSpawner(spawner, bringer, points, 1, false, false);

            SerializedObject so = new SerializedObject(checkpoint);
            SetObject(so, "roomTrigger", roomTrigger);
            SetObjectArray(so, "entryDoorColliders", new UnityEngine.Object[] { entryDoor.GetComponent<BoxCollider2D>() });
            SetObjectArray(so, "exitDoorColliders", new UnityEngine.Object[] { exitDoor.GetComponent<BoxCollider2D>() });
            SetObjectArray(so, "entryDoorVisuals", new UnityEngine.Object[] { entryDoor });
            SetObjectArray(so, "exitDoorVisuals", new UnityEngine.Object[] { exitDoor });
            SetObject(so, "checkpointSpawner", spawner);
            SetInt(so, "guardCount", 1);
            SetObject(so, "guardPrefab", bringer);
            SetBool(so, "autoOpenDoorsOnAwake", true);
            SetFloat(so, "navRefreshPadding", 1.5f);
            SetBool(so, "refreshWholeRoomBounds", true);
            SetBool(so, "logCheckpoint", true);
            T5Util.Apply(so);

            // 初始为打开状态：门碰撞体与门视觉都关闭，避免把房间焊死。
            entryDoor.SetActive(false);
            exitDoor.SetActive(false);
            Log("检验点完成：房内专用刷怪器 + Bringer 守敌 + 入口/出口门");
        }

        private static GameObject CreateDoor(string name, Transform parent, Vector3 position)
        {
            GameObject door = new GameObject(name);
            door.layer = LayerDefault;
            door.transform.SetParent(parent, false);
            door.transform.position = position;
            BoxCollider2D box = door.AddComponent<BoxCollider2D>();
            box.size = new Vector2(1f, 2f);
            SpriteRenderer renderer = door.AddComponent<SpriteRenderer>();
            renderer.sprite = LoadEnvironmentSprite();
            renderer.color = new Color(0.65f, 0.12f, 0.18f, 0.95f);
            renderer.sortingLayerID = 3;
            renderer.sortingOrder = 5;
            renderer.drawMode = SpriteDrawMode.Sliced;
            renderer.size = new Vector2(1f, 2f);
            return door;
        }

        // ───────────────────────────── 全局管理器 ─────────────────────────────

        private static void BuildManager()
        {
            GameObject manager = new GameObject(ManagerRootName);
            GridNavMap map = manager.AddComponent<GridNavMap>();
            SerializedObject mapSo = new SerializedObject(map);
            mapSo.FindProperty("worldBounds").boundsValue = new Bounds(Vector3.zero, new Vector3(48f, 32f, 1f));
            SetFloat(mapSo, "cellSize", 0.5f);
            SetInt(mapSo, "obstacleMask", 1 << LayerDefault);
            SetFloat(mapSo, "agentRadius", 0.22f);
            SetBool(mapSo, "autoRebuildOnAwake", true);
            T5Util.Apply(mapSo);

            GameObject pathfinderGo = new GameObject("寻路器");
            pathfinderGo.transform.SetParent(manager.transform, false);
            GridPathfinder pathfinder = pathfinderGo.AddComponent<GridPathfinder>();
            SerializedObject pathSo = new SerializedObject(pathfinder);
            SetObject(pathSo, "navMap", map);
            SetBool(pathSo, "allowDiagonal", true);
            SetInt(pathSo, "maxSnapRadius", 4);
            SetBool(pathSo, "smoothPath", true);
            T5Util.Apply(pathSo);

            manager.AddComponent<RunAxesController>();
            manager.AddComponent<RunOutcomeArbitrator>();
            Log("全局管理器完成：GridNavMap + GridPathfinder + RunAxesController + RunOutcomeArbitrator");
        }

        // ───────────────────────────── UI ─────────────────────────────

        private static void BuildOutcomeCanvas()
        {
            // 幂等：先清掉历史残留（根级或挂在别的父节点下的同名物体），避免重复构建叠出两套结算画布。
            DestroyByName(OutcomeCanvasName);

            GameObject canvasGo = new GameObject(OutcomeCanvasName, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.layer = 5;
            Canvas canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 240;
            CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            RectTransform canvasRect = canvasGo.GetComponent<RectTransform>();
            canvasRect.sizeDelta = new Vector2(1920f, 1080f);
            canvasRect.localScale = Vector3.one;

            // 画布本身必须常驻 active：RunOutcomePanelUI 靠 OnEnable 订阅 RunEnded，
            // 画布被停用就永远收不到结算事件（这是旧版「结算不弹」的直接原因）。
            canvasGo.SetActive(true);

            RunOutcomePanelUI panel = canvasGo.AddComponent<RunOutcomePanelUI>();

            // 结算层容器：遮罩与面板的公共父级，初始 inactive，由 RunOutcomePanelUI.SetShown 统一开关整层。
            GameObject layerGo = new GameObject("结算层容器", typeof(RectTransform));
            layerGo.layer = 5;
            layerGo.transform.SetParent(canvasRect, false);
            RectTransform layerRect = (RectTransform)layerGo.transform;
            layerRect.anchorMin = Vector2.zero;
            layerRect.anchorMax = Vector2.one;
            layerRect.sizeDelta = Vector2.zero;
            layerRect.anchoredPosition = Vector2.zero;
            layerRect.localScale = Vector3.one;
            layerGo.SetActive(false);

            GameObject backdropGo = new GameObject("结算遮罩", typeof(RectTransform), typeof(Image));
            backdropGo.layer = 5;
            backdropGo.transform.SetParent(layerRect, false);
            RectTransform backdropRect = (RectTransform)backdropGo.transform;
            backdropRect.anchorMin = Vector2.zero;
            backdropRect.anchorMax = Vector2.one;
            backdropRect.sizeDelta = Vector2.zero;
            backdropRect.anchoredPosition = Vector2.zero;
            Image backdropImage = backdropGo.GetComponent<Image>();
            backdropImage.color = new Color(0.01f, 0.012f, 0.02f, 0.9f);
            // 收起状态绝不拦截射线：整层的射线拦截由 SetShown 按展开状态同步这个开关。
            backdropImage.raycastTarget = false;

            GameObject panelGo = new GameObject("结算面板", typeof(RectTransform), typeof(Image));
            panelGo.layer = 5;
            panelGo.transform.SetParent(backdropRect, false);
            RectTransform panelRect = (RectTransform)panelGo.transform;
            panelRect.sizeDelta = new Vector2(1180f, 780f);
            panelRect.anchoredPosition = Vector2.zero;
            Image panelImage = panelGo.GetComponent<Image>();
            panelImage.color = Color.white;
            ApplyFrame(panelImage, "Assets/DarkPixelRPGUI/Artwok/UI/Frame_bg_big.png");

            TextMeshProUGUI title = T5Util.NewText("结算标题", panelGo.transform, "本局结算", 46f, new Color(1f, 0.86f, 0.5f), new Vector2(1060f, 70f), new Vector2(0f, 320f));
            TextMeshProUGUI summary = T5Util.NewText("结算概要", panelGo.transform, "", 24f, new Color(0.85f, 0.89f, 0.94f), new Vector2(1040f, 70f), new Vector2(0f, 255f), TextAlignmentOptions.TopLeft);
            TextMeshProUGUI extractedTitle = T5Util.NewText("带出物品标题", panelGo.transform, "带出物品", 26f, new Color(0.4f, 0.86f, 0.5f), new Vector2(460f, 34f), new Vector2(-260f, 190f), TextAlignmentOptions.Left);
            TextMeshProUGUI extractedList = T5Util.NewText("带出物品清单", panelGo.transform, "（无）", 20f, Color.white, new Vector2(500f, 330f), new Vector2(-250f, 20f), TextAlignmentOptions.TopLeft);
            TextMeshProUGUI lostTitle = T5Util.NewText("丢失物品标题", panelGo.transform, "丢失物品", 26f, new Color(0.95f, 0.38f, 0.38f), new Vector2(460f, 34f), new Vector2(260f, 190f), TextAlignmentOptions.Left);
            TextMeshProUGUI lostList = T5Util.NewText("丢失物品清单", panelGo.transform, "（无）", 20f, Color.white, new Vector2(500f, 330f), new Vector2(250f, 20f), TextAlignmentOptions.TopLeft);
            TextMeshProUGUI stats = T5Util.NewText("本局数据", panelGo.transform, "", 19f, new Color(0.8f, 0.84f, 0.9f), new Vector2(760f, 60f), new Vector2(-180f, -285f), TextAlignmentOptions.BottomLeft);
            TextMeshProUGUI saveStatus = T5Util.NewText("存档状态", panelGo.transform, "", 18f, new Color(0.7f, 0.85f, 0.72f), new Vector2(760f, 30f), new Vector2(-180f, -325f), TextAlignmentOptions.BottomLeft);

            Button button = T5Util.NewButton("返回主菜单按钮", panelGo.transform, "返回主菜单", new Color(0.24f, 0.3f, 0.38f, 1f), new Vector2(300f, 66f), new Vector2(360f, -320f));
            ApplyFrame(button.GetComponent<Image>(), "Assets/DarkPixelRPGUI/Artwok/UI/1_orange_button.png");
            TextMeshProUGUI buttonLabel = button.GetComponentInChildren<TextMeshProUGUI>();

            panel.Configure(layerGo, title, summary, extractedTitle, extractedList, lostTitle, lostList, stats, saveStatus, button, buttonLabel, "MainMenu", backdropImage);

            SerializedObject panelSo = new SerializedObject(panel);
            SetBool(panelSo, "autoBuildIfMissing", false);

            ExtractionOverlayUI overlay = UnityEngine.Object.FindObjectOfType<ExtractionOverlayUI>();
            if (overlay != null)
            {
                SetObject(panelSo, "extractionOverlay", overlay);
            }

            T5Util.Apply(panelSo);

            ItemDefinitionSO[] items = LoadAllItems();
            if (items.Length > 0)
            {
                panel.ConfigureItemDefinitions(items);
            }

            Log("终局结算面板画布完成：sortingOrder=240，结算层容器（初始 inactive）、物品定义 " + items.Length + " 个");
        }

        // ─────────────────────── UI 架构收敛（Phase 2.3） ───────────────────────

        /// <summary>
        /// 撤离覆盖 UI 已并入主画布「战斗UI画布（背包与搜刮）」的 LayerOverlay 子节点，这里只做幂等修补。
        /// 主画布来自 T5SceneBuilder 的 BattleLootCanvas.prefab：预制体已是新版则原样复用；
        /// 若是旧版（没有 LayerOverlay）就在场景实例上补一层同名子节点作为场景覆盖，重复执行不会叠加。
        /// </summary>
        private static void EnsureBattleOverlayMigrated()
        {
            GameObject battleCanvas = FindRoot(T5SceneBuilder.CanvasName);
            if (battleCanvas == null)
            {
                Log("WARN 未找到「" + T5SceneBuilder.CanvasName + "」，跳过撤离覆盖 UI 迁移；请先执行「Rouge/T5/② 搭建战斗场景 UI」");
                return;
            }

            Transform existing = battleCanvas.transform.Find(BattleOverlayBuilder.LayerOverlayName);
            if (existing != null)
            {
                existing.SetAsLastSibling();
                Log("LayerOverlay 已存在，保持为最后一个子节点（幂等跳过重建）");
                return;
            }

            BattleOverlayBuilder.Build(battleCanvas.transform);
            Log("LayerOverlay 缺失 → 已在主画布下补建（场景覆盖，含 11 个序列化引用）");
        }

        /// <summary>校验 battle.unity 的 UI 架构：2 个根画布 + 1 个事件系统。</summary>
        private static void ValidateUICanvasArchitecture()
        {
            Scene scene = EditorSceneManager.GetActiveScene();
            GameObject[] roots = scene.GetRootGameObjects();
            int rootCanvasCount = 0;
            int eventSystemCount = 0;
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i] == null)
                {
                    continue;
                }

                if (roots[i].GetComponent<Canvas>() != null)
                {
                    rootCanvasCount++;
                }

                if (roots[i].GetComponent<UnityEngine.EventSystems.EventSystem>() != null)
                {
                    eventSystemCount++;
                }
            }

            Log("UI 架构校验：根画布 " + rootCanvasCount + " 个、事件系统 " + eventSystemCount + " 个");
            if (rootCanvasCount != 2)
            {
                Debug.LogWarning("[Phase22] battle.unity 根画布数量应为 2，当前 " + rootCanvasCount);
            }

            if (eventSystemCount != 1)
            {
                Debug.LogWarning("[Phase22] battle.unity 事件系统数量应为 1，当前 " + eventSystemCount);
            }
        }

        /// <summary>按名字递归清理场景里可能残留的旧节点（幂等构建用）。</summary>
        private static void DestroyByName(string name)
        {
            Scene scene = EditorSceneManager.GetActiveScene();
            GameObject[] roots = scene.GetRootGameObjects();
            List<GameObject> matches = new List<GameObject>();
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i] == null)
                {
                    continue;
                }

                Transform[] all = roots[i].GetComponentsInChildren<Transform>(true);
                for (int t = 0; t < all.Length; t++)
                {
                    if (all[t] != null && all[t].name == name)
                    {
                        matches.Add(all[t].gameObject);
                    }
                }
            }

            for (int i = 0; i < matches.Count; i++)
            {
                Log("移除遗留节点：" + name);
                UnityEngine.Object.DestroyImmediate(matches[i]);
            }
        }

        private static ItemDefinitionSO[] LoadAllItems()
        {
            string[] guids = AssetDatabase.FindAssets("t:ItemDefinitionSO", new[] { "Assets/ScriptableObjects/Items" });
            List<ItemDefinitionSO> items = new List<ItemDefinitionSO>();
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                ItemDefinitionSO item = AssetDatabase.LoadAssetAtPath<ItemDefinitionSO>(path);
                if (item != null)
                {
                    items.Add(item);
                }
            }

            return items.ToArray();
        }

        private static void ApplyFrame(Image image, string spritePath)
        {
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(spritePath);
            if (sprite != null)
            {
                image.sprite = sprite;
                image.type = Image.Type.Sliced;
            }
            else
            {
                Log("WARN 未找到框体贴图：" + spritePath);
            }
        }

        // ───────────────────────────── 世界设施 ─────────────────────────────

        private static void UpdateCameraBounds()
        {
            GameObject bounds = FindRoot("相机活动边界");
            PolygonCollider2D polygon = bounds != null ? bounds.GetComponent<PolygonCollider2D>() : null;
            if (polygon == null)
            {
                Log("WARN 未找到「相机活动边界」PolygonCollider2D");
                return;
            }

            polygon.pathCount = 1;
            polygon.SetPath(0, new[]
            {
                new Vector2(-25.5f, -17.5f),
                new Vector2(24.5f, -17.5f),
                new Vector2(24.5f, 16.5f),
                new Vector2(-25.5f, 16.5f)
            });

            // 相机边界是整图大小的非触发器碰撞体，绝不能留在 Default 层，否则 GridNavMap
            // 会把整张地图采样成障碍。移到 Ignore Raycast(2) 层，与 obstacleMask(Default) 隔离。
            bounds.layer = 2;
            Log("相机活动边界已覆盖全图：x∈[-25.5,24.5] y∈[-17.5,16.5]");
        }

        private static void MovePlayerToSpawn()
        {
            GameObject player = FindRoot("玩家_乔安娜");
            if (player == null)
            {
                Log("WARN 未找到「玩家_乔安娜」");
                return;
            }

            player.transform.position = new Vector3(PlayerSpawn.x, PlayerSpawn.y, 0f);
            Log("玩家出生点已移至 A 外围区：" + PlayerSpawn);
        }

        private static void ValidateNavigation()
        {
            GridNavMap map = UnityEngine.Object.FindObjectOfType<GridNavMap>();
            if (map == null)
            {
                return;
            }

            Physics2D.SyncTransforms();
            map.RebuildGrid();
            int walkable = 0;
            for (int y = 0; y < map.Height; y++)
            {
                for (int x = 0; x < map.Width; x++)
                {
                    if (map.IsCellWalkable(x, y))
                    {
                        walkable++;
                    }
                }
            }

            Log("导航烘焙校验：尺寸 " + map.Width + "×" + map.Height + "，可走格 " + walkable + "，IsReady=" + map.IsReady);
        }

        private static Sprite LoadEnvironmentSprite()
        {
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(Phase22AssetBuilder.EnvironmentSheetPath);
            for (int i = 0; i < assets.Length; i++)
            {
                Sprite sprite = assets[i] as Sprite;
                if (sprite != null)
                {
                    return sprite;
                }
            }

            Log("WARN 未找到占位精灵：" + Phase22AssetBuilder.EnvironmentSheetPath);
            return null;
        }

        private static GameObject FindRoot(string name)        {
            Scene scene = EditorSceneManager.GetActiveScene();
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i].name == name)
                {
                    return roots[i];
                }
            }

            return null;
        }

        // ───────────────────────────── 序列化工具 ─────────────────────────────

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

        private static void SetObjectArray(SerializedObject so, string field, UnityEngine.Object[] values)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null)
            {
                Log("MISSING FIELD " + so.targetObject.GetType().Name + "." + field);
                return;
            }

            property.arraySize = values == null ? 0 : values.Length;
            for (int i = 0; i < property.arraySize; i++)
            {
                property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
            }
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
