#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Rouge.Battle.Combat;
using Rouge.Battle.Encounter;
using Rouge.Battle.EnemySystem;
using Rouge.Battle.Extraction;
using Rouge.Battle.Inventory;
using Rouge.Battle.Navigation;
using Rouge.Battle.Player;
using Rouge.Battle.Run;
using Rouge.Battle.UI;
using Rouge.Core.Data;
using Rouge.Save;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Rouge.EditorTools
{
    /// <summary>
    /// Phase 2.2 全链路 PlayMode 探针入口：
    /// 存在 B:/Unity/Phase22_playtest_request.txt 时，在 battle 场景加载后自动运行，
    /// 结果写入 B:/Unity/Phase22_playtest.txt，结束后自动退出播放模式。
    /// </summary>
    public static class Phase22PlayModeBootstrap
    {
        /// <summary>菜单入口：写入请求标记并进入播放模式，场景加载后自动执行全链路探针。</summary>
        [MenuItem("Rouge/Phase 2.2/③ 运行全链路 PlayMode 探针")]
        public static void RequestRunFromMenu()
        {
            File.WriteAllText("B:/Unity/Phase22_playtest_request.txt",
                "menu " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            if (!EditorApplication.isPlaying)
            {
                EditorApplication.isPlaying = true;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Launch()
        {
            if (!File.Exists("B:/Unity/Phase22_playtest_request.txt"))
            {
                return;
            }

            // 一次性消费标记，避免下一次进入播放模式被旧标记重复触发（也避免与 T5 探针互相干扰）。
            try { File.Delete("B:/Unity/Phase22_playtest_request.txt"); }
            catch (IOException) { }

            GameObject go = new GameObject("[Phase22PlayModeProbe]");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<Phase22PlayModeProbe>();
        }
    }

    public sealed class Phase22PlayModeProbe : MonoBehaviour
    {
        private const string ResultPath = "B:/Unity/Phase22_playtest.txt";

        private readonly StringBuilder _out = new StringBuilder();
        private int _pass;
        private int _fail;

        private JoannaPlayer _player;
        private Health _health;
        private PlayerInventory _bag;
        private BattleLootUICoordinator _coord;
        private GridNavMap _grid;
        private RunAxesController _axes;
        private RunOutcomeArbitrator _arb;
        private CheckpointRoom _room;
        private ExtractionPoint _normal;
        private ExtractionPoint _quick;
        private SaveService _save;
        private string _saveRoot;

        private void Check(string id, bool ok, string detail)
        {
            if (ok)
            {
                _pass++;
            }
            else
            {
                _fail++;
            }

            _out.AppendLine((ok ? "PASS" : "FAIL") + " | " + id + " | " + detail);
            Debug.Log("[Phase22Probe] " + (ok ? "PASS" : "FAIL") + " " + id + " :: " + detail);
        }

        private void Note(string id, string detail)
        {
            _out.AppendLine("INFO | " + id + " | " + detail);
            Debug.Log("[Phase22Probe] INFO " + id + " :: " + detail);
        }

        private IEnumerator Start()
        {
            _out.AppendLine("# Phase 2.2 PlayMode probe " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            yield return null;
            yield return null;
            yield return RunGuarded();
            _out.AppendLine("# SUMMARY pass=" + _pass + " fail=" + _fail);
            File.WriteAllText(ResultPath, _out.ToString());
            Debug.Log("[Phase22Probe] DONE pass=" + _pass + " fail=" + _fail);
            yield return new WaitForSecondsRealtime(0.4f);
            EditorApplication.isPlaying = false;
        }

        private IEnumerator RunGuarded()
        {
            IEnumerator it = Run();
            while (true)
            {
                object current;
                try
                {
                    if (!it.MoveNext())
                    {
                        break;
                    }

                    current = it.Current;
                }
                catch (Exception ex)
                {
                    _fail++;
                    _out.AppendLine("FAIL | probe.exception | " + ex);
                    Debug.LogError("[Phase22Probe] 异常：" + ex);
                    yield break;
                }

                yield return current;
            }
        }

        private IEnumerator Run()
        {
            Time.timeScale = 1f;
            Check("probe.scene", SceneManager.GetActiveScene().name == "battle",
                "activeScene=" + SceneManager.GetActiveScene().name);

            _grid = UnityEngine.Object.FindObjectOfType<GridNavMap>();
            yield return TestConnectivity();

            yield return ReloadBattle();
            yield return SetupRuntime("path");
            yield return TestEnemyOpenWorld();

            yield return ReloadBattle();
            yield return SetupRuntime("checkpoint");
            yield return TestCheckpoint();

            yield return ReloadBattle();
            yield return SetupRuntime("normal");
            yield return TestNormalExtraction();

            yield return ReloadBattle();
            yield return SetupRuntime("quick");
            yield return TestQuickExtraction();

            yield return ReloadBattle();
            yield return SetupRuntime("death");
            yield return TestTrueDeathPriority();
        }

        // ───────────────────────────── 场景装载 ─────────────────────────────

        private IEnumerator ReloadBattle()
        {
            SceneManager.LoadScene("battle");
            yield return null;
            yield return null;
            yield return new WaitForFixedUpdate();
            yield return null;
        }

        private IEnumerator SetupRuntime(string tag)
        {
            Time.timeScale = 1f;
            _player = UnityEngine.Object.FindObjectOfType<JoannaPlayer>();
            _health = _player != null ? _player.Health : null;
            _bag = _player != null ? _player.GetComponent<PlayerInventory>() : null;
            _coord = UnityEngine.Object.FindObjectOfType<BattleLootUICoordinator>();
            _grid = UnityEngine.Object.FindObjectOfType<GridNavMap>();
            _axes = UnityEngine.Object.FindObjectOfType<RunAxesController>();
            _arb = UnityEngine.Object.FindObjectOfType<RunOutcomeArbitrator>();
            _room = UnityEngine.Object.FindObjectOfType<CheckpointRoom>();
            _normal = FindExtraction(false);
            _quick = FindExtraction(true);

            Check("setup.scene." + tag,
                _player != null && _health != null && _bag != null && _grid != null
                && _axes != null && _arb != null && _room != null && _normal != null && _quick != null,
                "player=" + (_player != null) + " grid=" + (_grid != null) + " arb=" + (_arb != null)
                + " room=" + (_room != null) + " normal=" + (_normal != null) + " quick=" + (_quick != null));

            _saveRoot = Path.Combine(Application.temporaryCachePath, "Phase22Probe_" + tag + "_" + DateTime.Now.Ticks);
            if (Directory.Exists(_saveRoot))
            {
                Directory.Delete(_saveRoot, true);
            }

            _save = new SaveService(_saveRoot);
            RunSessionContext.SetActiveSession(0, "merc-" + tag);

            // 预置一份存档，避免仲裁器结算时因 NotFound 打警告；同时让佣兵上下文可解析。
            SaveSlotData seed = SaveSlotData.CreateNew("Phase22 探针 " + tag);
            seed.hub.mercenaries.Clear();
            seed.hub.mercenaries.Add(SaveMercenary.Create("merc-" + tag, "Phase22 探针", null));
            _save.SaveSlot(0, seed);

            _axes.ResetToDefaults();
            _health.SetMaxHp(9999, true);
            _health.ResetHealth();
            _arb.Configure(_save, _bag.Inventory, _health, _axes);
            yield return null;
        }

        private ExtractionPoint FindExtraction(bool quick)
        {
            ExtractionPoint[] points = UnityEngine.Object.FindObjectsOfType<ExtractionPoint>();
            for (int i = 0; i < points.Length; i++)
            {
                if (points[i] != null && points[i].IsQuickExtraction == quick)
                {
                    return points[i];
                }
            }

            return null;
        }

        // ───────────────────────────── #28 全连通 ─────────────────────────────

        private IEnumerator TestConnectivity()
        {
            yield return null;
            Check("28.grid.ready", _grid != null && _grid.IsReady,
                "ready=" + (_grid != null && _grid.IsReady) + " size=" + (_grid != null ? _grid.Width + "x" + _grid.Height : "null"));

            Vector2 spawn = new Vector2(-20f, 10f);
            Check("28.reach.normal", Reachable(spawn, new Vector2(-18f, -11f)), "出生点 → 常规撤离点");
            Check("28.reach.quick", Reachable(spawn, new Vector2(20f, -12f)), "出生点 → 快速撤离点");
            Check("28.reach.room", Reachable(spawn, new Vector2(14f, 6f)), "出生点 → 封闭检验点");
            Check("28.reach.chests", Reachable(spawn, new Vector2(5f, -13f)) && Reachable(spawn, new Vector2(21f, 3f)),
                "出生点 → 污染带普通/隐藏宝箱");
            Check("28.wall.blocked", _grid != null && !_grid.IsWalkable(new Vector2(23f, 0f)), "东侧边界墙体不可走");
            Check("28.door.initialOpen", _grid != null && _grid.IsWalkable(new Vector2(9.5f, 6f)) && _grid.IsWalkable(new Vector2(18.5f, 6f)),
                "检验点入口/出口门初始开放");
            yield return null;
        }

        private bool Reachable(Vector2 from, Vector2 to)
        {
            if (_grid == null)
            {
                return false;
            }

            Vector2Int start = _grid.WorldToCell(from);
            Vector2Int goal = _grid.WorldToCell(to);
            if (!_grid.IsCellWalkable(start.x, start.y) || !_grid.IsCellWalkable(goal.x, goal.y))
            {
                return false;
            }

            if (start == goal)
            {
                return true;
            }

            HashSet<int> seen = new HashSet<int>();
            Queue<Vector2Int> queue = new Queue<Vector2Int>();
            queue.Enqueue(start);
            seen.Add(start.y * _grid.Width + start.x);

            Vector2Int[] dirs = new Vector2Int[]
            {
                Vector2Int.left, Vector2Int.right, Vector2Int.up, Vector2Int.down
            };

            while (queue.Count > 0)
            {
                Vector2Int cur = queue.Dequeue();
                for (int i = 0; i < dirs.Length; i++)
                {
                    int nx = cur.x + dirs[i].x;
                    int ny = cur.y + dirs[i].y;
                    int key = ny * _grid.Width + nx;
                    if (seen.Contains(key) || !_grid.IsCellWalkable(nx, ny))
                    {
                        continue;
                    }

                    if (nx == goal.x && ny == goal.y)
                    {
                        return true;
                    }

                    seen.Add(key);
                    queue.Enqueue(new Vector2Int(nx, ny));
                }
            }

            return false;
        }

        // ───────────────────────────── #30 开放区敌人行为 ─────────────────────────────

        private IEnumerator TestEnemyOpenWorld()
        {
            EnemySpawner global = FindSpawner("敌人生成器");
            if (global != null)
            {
                global.SetRespawnEnabled(false);
            }

            // A* 绕障：(-18,7) → (-18,1)，中间 y=4.5 的 A 区横墙。
            GridPathfinderCore pathfinder = new GridPathfinderCore(_grid, true, 4, true);
            List<Vector2> path = new List<Vector2>();
            bool hasPath = pathfinder.TryFindPath(new Vector2(-18f, 7f), new Vector2(-18f, 1f), path);
            bool allWalkable = true;
            for (int i = 0; i < path.Count; i++)
            {
                if (!_grid.IsWalkable(path[i]))
                {
                    allWalkable = false;
                }
            }

            Check("30.path.aroundWall", hasPath && path.Count >= 3 && allWalkable && !_grid.IsWalkable(new Vector2(-18f, 4.5f)),
                "path=" + hasPath + " waypoints=" + path.Count + " allWalkable=" + allWalkable
                + " expanded=" + pathfinder.LastExpandedNodes);

            if (global == null)
            {
                Check("30.enemy.spawn", false, "找不到敌人生成器");
                yield break;
            }

            // 声响警戒：干净 Skeleton，手动通知声源。
            GameObject listener = global.SpawnAtPosition(new Vector3(-8f, 12f, 0f));
            yield return null;
            EnemyBrain listenerBrain = listener != null ? listener.GetComponent<EnemyBrain>() : null;
            Check("30.enemy.spawn", listenerBrain != null, "listener=" + (listener != null));
            if (listenerBrain != null)
            {
                listenerBrain.NotifySoundAlert(new Vector2(-6f, 12f), 4f);
                yield return null;
                yield return null;
                Check("30.sound.alert", listenerBrain.CurrentState == EnemyState.Investigate || listenerBrain.HasSoundAlert,
                    "state=" + listenerBrain.CurrentState + " hasAlert=" + listenerBrain.HasSoundAlert);
            }

            // 超距脱战：把目标拉到 >leashDistance(14)，检查 ReturnHome 且血量不重置。
            GameObject leashed = global.SpawnAtPosition(new Vector3(-8f, 8f, 0f));
            yield return null;
            EnemyBrain leashBrain = leashed != null ? leashed.GetComponent<EnemyBrain>() : null;
            Health leashHealth = leashed != null ? leashed.GetComponent<Health>() : null;
            int hpBefore = leashHealth != null ? leashHealth.CurrentHp : -1;
            if (leashBrain != null && leashHealth != null)
            {
                leashHealth.TakeDamage(15, Vector2.right);
                yield return null;
                int hpDamaged = leashHealth.CurrentHp;
                leashBrain.ForceChaseTarget(_player.transform, false);
                yield return null;
                MovePlayer(new Vector2(8f, -10f));
                yield return null;
                // leash 判定看“敌人自身离出生点”的距离：把追击中的敌人拉到远离出生点处，
                // 下一逻辑帧应立刻切换 ReturnHome，而不是继续追玩家。
                leashed.transform.position = new Vector3(8f, -10f, 0f);
                yield return null;
                yield return null;
                Check("30.leash.returnHome", leashBrain.CurrentState == EnemyState.ReturnHome,
                    "state=" + leashBrain.CurrentState + " distHome=" + leashBrain.DistanceToHome.ToString("0.0"));
                Check("30.leash.noHeal", leashHealth.CurrentHp == hpDamaged && hpBefore > 0,
                    "hp=" + leashHealth.CurrentHp + " damaged=" + hpDamaged + " before=" + hpBefore);
                if (leashed != null)
                {
                    Destroy(leashed);
                }
            }
            else
            {
                Check("30.leash.returnHome", false, "Skeleton 缺少 EnemyBrain/Health");
                Check("30.leash.noHeal", false, "Skeleton 缺少 EnemyBrain/Health");
            }

            yield return null;

            // 击杀 Necro / Bringer 增加腐化。
            GameObject necroPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Enemy/NecroEnemy.prefab");
            GameObject bringerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Enemy/BringerEnemy.prefab");
            int corruption = _axes.Corruption;

            GameObject necro = global.SpawnAtPosition(new Vector3(-10f, 12f, 0f), necroPrefab);
            yield return null;
            Health necroHealth = necro != null ? necro.GetComponent<Health>() : null;
            if (necroHealth != null)
            {
                necroHealth.Kill(DeathCause.HpZero);
                yield return null;
                yield return null;
            }

            int afterNecro = _axes.Corruption;
            Check("30.corruption.necro", afterNecro - corruption == 4,
                "delta=" + (afterNecro - corruption) + " (期望 4)");

            GameObject bringer = global.SpawnAtPosition(new Vector3(-12f, 12f, 0f), bringerPrefab);
            yield return null;
            Health bringerHealth = bringer != null ? bringer.GetComponent<Health>() : null;
            if (bringerHealth != null)
            {
                bringerHealth.Kill(DeathCause.HpZero);
                yield return null;
                yield return null;
            }

            int afterBringer = _axes.Corruption;
            Check("30.corruption.bringer", afterBringer - afterNecro == 8,
                "delta=" + (afterBringer - afterNecro) + " (期望 8)");

            if (necro != null) Destroy(necro);
            if (bringer != null) Destroy(bringer);
            if (listener != null) Destroy(listener);
            yield return null;
        }

        private EnemySpawner FindSpawner(string name)
        {
            GameObject go = GameObject.Find(name);
            return go != null ? go.GetComponent<EnemySpawner>() : null;
        }

        // ───────────────────────────── #29 封闭检验点 ─────────────────────────────

        private IEnumerator TestCheckpoint()
        {
            Check("29.initial.open", !_room.IsSealed && !_room.IsCleared
                && !_room.transform.Find("检验点_入口门").gameObject.activeSelf
                && !_room.transform.Find("检验点_出口门").gameObject.activeSelf,
                "sealed=" + _room.IsSealed + " cleared=" + _room.IsCleared + " 初始门关闭");

            MovePlayer(new Vector2(14f, 6f));
            float wait = 0f;
            while (!_room.IsSealed && wait < 2.5f)
            {
                wait += Time.deltaTime;
                yield return null;
            }

            Check("29.seal.onEnter", _room.IsSealed, "踏上触发区后 sealed=" + _room.IsSealed + " wait=" + wait.ToString("0.00"));
            Check("29.door.active", _room.transform.Find("检验点_入口门").gameObject.activeSelf
                && _room.transform.Find("检验点_出口门").gameObject.activeSelf, "入口/出口门动态墙体启用");
            Check("29.nav.blocked", !_grid.IsWalkable(new Vector2(9.5f, 6f)) && !_grid.IsWalkable(new Vector2(18.5f, 6f)),
                "入口=" + _grid.IsWalkable(new Vector2(9.5f, 6f)) + " 出口=" + _grid.IsWalkable(new Vector2(18.5f, 6f)));
            Check("29.guard.spawned", _room.GuardsAliveCount >= 1, "GuardsAlive=" + _room.GuardsAliveCount);

            // 击杀房内守敌。
            EnemyBrain[] brains = UnityEngine.Object.FindObjectsOfType<EnemyBrain>();
            int killed = 0;
            for (int i = 0; i < brains.Length; i++)
            {
                EnemyBrain brain = brains[i];
                if (brain == null)
                {
                    continue;
                }

                if (Vector2.Distance(brain.transform.position, new Vector2(14f, 6f)) > 6f)
                {
                    continue;
                }

                Health guardHealth = brain.GetComponent<Health>();
                if (guardHealth != null && !guardHealth.IsDead)
                {
                    guardHealth.Kill(DeathCause.HpZero);
                    killed++;
                }
            }

            wait = 0f;
            while (!_room.IsCleared && wait < 2f)
            {
                wait += Time.deltaTime;
                yield return null;
            }

            Check("29.clear", _room.IsCleared && _room.GuardsAliveCount == 0,
                "killed=" + killed + " cleared=" + _room.IsCleared + " alive=" + _room.GuardsAliveCount);
            Check("29.door.unlock", !_room.transform.Find("检验点_入口门").gameObject.activeSelf
                && !_room.transform.Find("检验点_出口门").gameObject.activeSelf, "清场后入口/出口门关闭");
            Check("29.nav.unlock", _grid.IsWalkable(new Vector2(9.5f, 6f)) && _grid.IsWalkable(new Vector2(18.5f, 6f)),
                "入口=" + _grid.IsWalkable(new Vector2(9.5f, 6f)) + " 出口=" + _grid.IsWalkable(new Vector2(18.5f, 6f)));
            yield return null;
        }

        // ───────────────────────────── #31 常规 8s 撤离 ─────────────────────────────

        private IEnumerator TestNormalExtraction()
        {
            EnemySpawner pursuerSpawner = FindSpawner("常规撤离_追击刷怪器");
            if (pursuerSpawner != null)
            {
                pursuerSpawner.SetRespawnEnabled(false);
            }

            _bag.Inventory.ClearAll();
            int leftover;
            _bag.Inventory.TryAddItem(LoadItem("GoldCoin"), 1, out leftover);
            _bag.Inventory.TryAddItem(LoadItem("HealPotion"), 1, out leftover);
            _bag.Inventory.TryAddItem(LoadItem("HeavyRelic"), 1, out leftover);
            Check("31.inventory.seed", _bag.Inventory.UsedSlots >= 3,
                "used=" + _bag.Inventory.UsedSlots + "（HeavyRelic 为多格物品）");

            MovePlayer(new Vector2(-18f, -11f));
            yield return new WaitForSeconds(0.6f);

            if (!_normal.IsChanneling)
            {
                _normal.StartChannel(_player, false);
            }

            yield return null;
            Check("31.start", _normal.IsChanneling && _normal.ChannelDuration >= 8f,
                "channeling=" + _normal.IsChanneling + " duration=" + _normal.ChannelDuration);

            yield return new WaitForSeconds(0.3f);
            float beforeOpen = _normal.ChannelElapsed;
            yield return TapKey(Key.Tab);
            yield return new WaitForSeconds(0.4f);
            bool open = _coord.InventoryPanel != null && _coord.InventoryPanel.IsOpen;
            Check("31.hotkey.inventory", open, "Tab 打开背包=" + open);
            float afterOpen = _normal.ChannelElapsed;
            yield return new WaitForSeconds(0.5f);
            float later = _normal.ChannelElapsed;
            Check("31.channel.notPaused", _normal.IsChanneling && later > afterOpen + 0.2f,
                "before=" + beforeOpen.ToString("0.00") + " open=" + afterOpen.ToString("0.00")
                + " later=" + later.ToString("0.00") + " channeling=" + _normal.IsChanneling);
            if (open)
            {
                yield return TapKey(Key.Tab);
            }

            // 等到第一波追击怪（firstPursuerDelay=1.5s），随后立即冻结其 AI，避免读条被围殴提前中断。
            float spawnWait = 0f;
            while (_normal.IsChanneling && _normal.SpawnedPursuerWaves < 1 && spawnWait < 3f)
            {
                spawnWait += Time.deltaTime;
                yield return null;
            }

            FreezeAllEnemyBrains();
            int pursuers = CountActiveEnemies();
            Check("31.pursuers.spawned", _normal.SpawnedPursuerWaves >= 1 && pursuers >= 2,
                "waves=" + _normal.SpawnedPursuerWaves + " enemies=" + pursuers + " wait=" + spawnWait.ToString("0.00"));

            // 出圈中断。
            MovePlayer(new Vector2(-10f, -11f));
            yield return new WaitForSeconds(0.5f);
            Check("31.interrupt.leftZone", !_normal.IsChanneling && _normal.LastInterruptReason == ExtractionInterruptReason.LeftZone,
                "channeling=" + _normal.IsChanneling + " reason=" + _normal.LastInterruptReason);
            int afterLeave = CountActiveEnemies();
            Check("31.pursuers.persist", afterLeave >= pursuers,
                "before=" + pursuers + " after=" + afterLeave + " waves=" + _normal.SpawnedPursuerWaves);

            // 追击怪不消失不回血（先打它一下，再等它继续追）。
            Health sample = FindAnyPursuerHealth();
            int sampleHp = sample != null ? sample.CurrentHp : -1;
            if (sample != null)
            {
                sample.TakeDamage(20, Vector2.down);
                yield return null;
                sampleHp = sample.CurrentHp;
            }

            yield return new WaitForSeconds(0.6f);
            Check("31.pursuers.noHeal", sample != null && sample.CurrentHp == sampleHp && sample.gameObject.activeInHierarchy,
                "hp=" + (sample != null ? sample.CurrentHp : -1) + " damaged=" + sampleHp
                + " active=" + (sample != null && sample.gameObject.activeInHierarchy));

            // 受击中断。
            MovePlayer(new Vector2(-18f, -11f));
            yield return new WaitForSeconds(1.1f);
            if (!_normal.IsChanneling)
            {
                _normal.StartChannel(_player, false);
            }

            yield return new WaitForSeconds(0.8f);
            _health.SetCurrentHp(_health.MaxHp);
            _health.TakeDamage(5, Vector2.zero);
            yield return new WaitForSeconds(0.4f);
            Check("31.interrupt.damaged", !_normal.IsChanneling && _normal.LastInterruptReason == ExtractionInterruptReason.Damaged,
                "channeling=" + _normal.IsChanneling + " reason=" + _normal.LastInterruptReason);
            Check("31.pursuers.persistAfterHit", CountActiveEnemies() >= afterLeave,
                "before=" + afterLeave + " after=" + CountActiveEnemies());

            // 最终完成：追击怪 AI 已在上一步冻结，避免读条被骚扰中断。
            yield return new WaitForSeconds(1.1f);
            FreezeAllEnemyBrains();
            if (!_normal.IsChanneling)
            {
                _normal.StartChannel(_player, false);
            }

            float timeout = 0f;
            while (_normal.IsChanneling && timeout < 10f)
            {
                timeout += Time.deltaTime;
                FreezeAllEnemyBrains();
                yield return null;
            }

            yield return new WaitForSeconds(0.2f);
            Check("31.complete", _normal.IsCompleted, "completed=" + _normal.IsCompleted + " wait=" + timeout.ToString("0.0"));
            Check("31.settled.normal", _arb.IsSettled && _arb.LastReport != null
                && _arb.LastReport.Reason == RunEndReason.ExtractedNormal,
                "settled=" + _arb.IsSettled + " reason=" + (_arb.LastReport != null ? _arb.LastReport.Reason.ToString() : "null"));
            Check("31.extracted.all", _arb.LastReport != null && CountOf(_arb.LastReport.ExtractedItems) == 3,
                "extracted=" + (_arb.LastReport != null ? CountOf(_arb.LastReport.ExtractedItems) : -1));
            Check("31.inventory.cleared", _bag.Inventory.UsedSlots == 0, "used=" + _bag.Inventory.UsedSlots);
            Check("31.save.written", _arb.LastReport != null && _arb.LastReport.SaveSucceeded && _save.SlotExists(0),
                "saveSucceeded=" + (_arb.LastReport != null && _arb.LastReport.SaveSucceeded) + " slotExists=" + _save.SlotExists(0));
            Check("31.warehouse.count", LoadWarehouseCount() == 3, "warehouse=" + LoadWarehouseCount());

            RunOutcomePanelUI panel = UnityEngine.Object.FindObjectOfType<RunOutcomePanelUI>();
            Check("31.panel.shown", panel != null && panel.IsShown, "panel=" + (panel != null && panel.IsShown));
            yield return null;
        }

        private Health FindAnyPursuerHealth()
        {
            EnemySpawner spawner = FindSpawner("常规撤离_追击刷怪器");
            if (spawner == null)
            {
                return null;
            }

            IReadOnlyList<GameObject> enemies = spawner.ActiveEnemies;
            for (int i = 0; i < enemies.Count; i++)
            {
                if (enemies[i] != null && enemies[i].activeInHierarchy)
                {
                    Health health = enemies[i].GetComponent<Health>();
                    if (health != null && !health.IsDead)
                    {
                        return health;
                    }
                }
            }

            return null;
        }

        private int CountActiveEnemies()
        {
            EnemyBrain[] brains = UnityEngine.Object.FindObjectsOfType<EnemyBrain>();
            int count = 0;
            for (int i = 0; i < brains.Length; i++)
            {
                if (brains[i] != null && brains[i].gameObject.activeInHierarchy)
                {
                    count++;
                }
            }

            return count;
        }

        // ───────────────────────────── #32 快速 2s 撤离 ─────────────────────────────

        private IEnumerator TestQuickExtraction()
        {
            _bag.Inventory.ClearAll();
            int leftover;
            _bag.Inventory.TryAddItem(LoadItem("GoldCoin"), 1, out leftover);
            _bag.Inventory.TryAddItem(LoadItem("HealPotion"), 1, out leftover);
            _bag.Inventory.TryAddItem(LoadItem("HeavyRelic"), 1, out leftover);
            Check("32.inventory.seed", _bag.Inventory.UsedSlots >= 3,
                "used=" + _bag.Inventory.UsedSlots + "（HeavyRelic 为多格物品）");

            MovePlayer(new Vector2(20f, -12f));
            yield return new WaitForSeconds(1.2f);
            Check("32.noAutoStart", !_quick.IsChanneling && !_quick.IsCompleted,
                "路过不自动触发 channeling=" + _quick.IsChanneling);

            bool started = _quick.BeginInteract(_player.gameObject);
            yield return new WaitForSeconds(0.3f);
            Check("32.interact.start", started && _quick.IsChanneling && Mathf.Abs(_quick.ChannelDuration - 2f) < 0.01f,
                "started=" + started + " channeling=" + _quick.IsChanneling + " duration=" + _quick.ChannelDuration);

            float timeout = 0f;
            while (_quick.IsChanneling && timeout < 5f)
            {
                timeout += Time.deltaTime;
                yield return null;
            }

            yield return new WaitForSeconds(0.2f);
            Check("32.settled.quick", _arb.IsSettled && _arb.LastReport != null
                && _arb.LastReport.Reason == RunEndReason.ExtractedQuick,
                "reason=" + (_arb.LastReport != null ? _arb.LastReport.Reason.ToString() : "null"));
            int extracted = _arb.LastReport != null ? CountOf(_arb.LastReport.ExtractedItems) : -1;
            int lost = _arb.LastReport != null ? CountOf(_arb.LastReport.LostItems) : -1;
            Check("32.onlySafe", extracted == 2 && lost == 1, "extracted=" + extracted + " lost=" + lost + " (安全格 2)");
            Check("32.cleared", _bag.Inventory.UsedSlots == 0, "used=" + _bag.Inventory.UsedSlots);
            Check("32.warehouse.safeOnly", LoadWarehouseCount() == 2, "warehouse=" + LoadWarehouseCount());

            RunOutcomePanelUI panel = UnityEngine.Object.FindObjectOfType<RunOutcomePanelUI>();
            Check("32.panel.shown", panel != null && panel.IsShown, "panel=" + (panel != null && panel.IsShown));
            yield return null;
        }

        // ───────────────────────────── #33 终局优先级 ─────────────────────────────

        private IEnumerator TestTrueDeathPriority()
        {
            _bag.Inventory.ClearAll();
            int leftover;
            _bag.Inventory.TryAddItem(LoadItem("HolyCharm"), 1, out leftover);

            _axes.AddCorruption(100);
            _axes.AddSanity(-100);
            _health.Kill(DeathCause.HpZero);
            yield return null;
            yield return null;
            yield return null;

            Check("33.trueDeath.priority", _arb.IsSettled && _arb.LastReport != null
                && _arb.LastReport.Reason == RunEndReason.TrueDeath,
                "reason=" + (_arb.LastReport != null ? _arb.LastReport.Reason.ToString() : "null")
                + " pending=" + (_arb.PendingOutcome.HasValue ? _arb.PendingOutcome.Value.ToString() : "none"));
            Check("33.lostItems", _arb.LastReport != null && CountOf(_arb.LastReport.LostItems) == 1,
                "lost=" + (_arb.LastReport != null ? CountOf(_arb.LastReport.LostItems) : -1));

            RunOutcomePanelUI panel = UnityEngine.Object.FindObjectOfType<RunOutcomePanelUI>();
            Check("33.panel.shown", panel != null && panel.IsShown, "panel=" + (panel != null && panel.IsShown));
            Button[] buttons = panel != null ? panel.GetComponentsInChildren<Button>(true) : new Button[0];
            string label = panel != null ? FindButtonLabel(panel.transform) : "null";
            Check("33.singleReturnButton", buttons.Length == 1 && label == "返回主菜单",
                "buttons=" + buttons.Length + " label=" + label);
            yield return null;
        }

        private string FindButtonLabel(Transform panel)
        {
            TextMeshProUGUI[] texts = panel.GetComponentsInChildren<TextMeshProUGUI>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                if (texts[i] != null && texts[i].text == "返回主菜单")
                {
                    return texts[i].text;
                }
            }

            for (int i = 0; i < texts.Length; i++)
            {
                if (texts[i] != null)
                {
                    return texts[i].text;
                }
            }

            return "无文本";
        }

        // ───────────────────────────── 工具 ─────────────────────────────

        private ItemDefinitionSO LoadItem(string name)
        {
            return AssetDatabase.LoadAssetAtPath<ItemDefinitionSO>("Assets/ScriptableObjects/Items/Item_" + name + ".asset");
        }

        private int LoadWarehouseCount()
        {
            SaveSlotData data;
            SaveError error;
            string message;
            if (!_save.TryLoadSlot(0, out data, out error, out message) || data == null)
            {
                return -1;
            }

            object hub = F<object>(data, "hub");
            return hub != null ? CountOf(F<object>(hub, "warehouseItems")) : -1;
        }

        private void MovePlayer(Vector2 position)
        {
            if (_player == null)
            {
                return;
            }

            Rigidbody2D body = _player.GetComponent<Rigidbody2D>();
            if (body != null)
            {
                body.velocity = Vector2.zero;
                body.position = position;
            }

            _player.transform.position = position;
            Physics2D.SyncTransforms();
        }

        private void FreezeAllEnemyBrains()
        {
            EnemyBrain[] brains = UnityEngine.Object.FindObjectsOfType<EnemyBrain>();
            for (int i = 0; i < brains.Length; i++)
            {
                if (brains[i] != null)
                {
                    brains[i].enabled = false;
                }
            }
        }

        private IEnumerator TapKey(Key key)
        {
            if (Keyboard.current == null)
            {
                yield break;
            }

            InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState(key));
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
            yield return null;
            yield return null;
        }

        private static int CountOf(object listObject)
        {
            IEnumerable list = listObject as IEnumerable;
            if (list == null)
            {
                return -1;
            }

            int count = 0;
            foreach (object unused in list)
            {
                count++;
            }

            return count;
        }

        private static T F<T>(object target, string field)
        {
            if (target == null)
            {
                return default(T);
            }

            Type type = target.GetType();
            while (type != null)
            {
                FieldInfo info = type.GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (info != null)
                {
                    object value = info.GetValue(target);
                    if (value is T)
                    {
                        return (T)value;
                    }

                    try
                    {
                        return (T)Convert.ChangeType(value, typeof(T));
                    }
                    catch
                    {
                        return default(T);
                    }
                }

                type = type.BaseType;
            }

            return default(T);
        }
    }
}
#endif
