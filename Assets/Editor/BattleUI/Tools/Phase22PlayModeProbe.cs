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
using UnityEngine.Tilemaps;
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
        private InventoryPanelUI _uiPanel;
        private InteractionProgressUI _interactUI;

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

        /// <summary>
        /// Phase 2.3 画布收敛回归：battle 只保留 2 个根画布 + 1 个 EventSystem；
        /// 终局结算画布常驻 active（否则 RunOutcomePanelUI.OnEnable 订阅不到 RunEnded），
        /// 但 结算层容器 必须收起，且 结算遮罩 不得拦截射线（否则全屏点击黑洞）。
        /// </summary>
        private void CheckUICanvasArchitecture(string tag)
        {
            int rootCanvases = 0;
            int eventSystems = 0;
            GameObject outcomeCanvas = null;
            GameObject[] roots = SceneManager.GetActiveScene().GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i].GetComponent<Canvas>() != null)
                {
                    rootCanvases++;
                }

                if (roots[i].GetComponent<UnityEngine.EventSystems.EventSystem>() != null)
                {
                    eventSystems++;
                }

                if (roots[i].name == "终局结算面板画布")
                {
                    outcomeCanvas = roots[i];
                }
            }

            Check(tag + ".canvas.rootCount", rootCanvases == 2, "rootCanvases=" + rootCanvases);
            Check(tag + ".eventsystem.count", eventSystems == 1, "eventSystems=" + eventSystems);
            Check(tag + ".legacyOverlayGone", GameObject.Find("撤离状态覆盖画布") == null,
                "legacy=" + (GameObject.Find("撤离状态覆盖画布") != null));

            Transform layer = outcomeCanvas != null ? outcomeCanvas.transform.Find("结算层容器") : null;
            RunOutcomePanelUI outcome = UnityEngine.Object.FindObjectOfType<RunOutcomePanelUI>(true);
            Check(tag + ".outcome.canvasActive", outcomeCanvas != null && outcomeCanvas.activeSelf,
                "found=" + (outcomeCanvas != null) + " active=" + (outcomeCanvas != null && outcomeCanvas.activeSelf));
            Check(tag + ".outcome.layerCollapsed", layer != null && !layer.gameObject.activeSelf,
                "layer=" + (layer != null) + " active=" + (layer != null && layer.gameObject.activeSelf));
            Check(tag + ".outcome.maskPassThrough",
                outcome != null && outcome.BackdropMask != null && !outcome.IsBackdropBlocking,
                "panel=" + (outcome != null) + " mask=" + (outcome != null && outcome.BackdropMask != null)
                + " blocking=" + (outcome != null && outcome.IsBackdropBlocking));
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
            CheckUICanvasArchitecture("ui");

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

            // ── task-46 / task-47 回归项：#1–#5、#7–#10（#6 无对应修复项） ──
            yield return ReloadBattle();
            yield return SetupRuntime("regress");
            yield return TestMapCollisionsRestored();
            yield return TestSkillSpritePivotAlignment();
            yield return TestInventoryHotkeysAndEsc();
            yield return TestInteractionProgressBar();
            yield return TestSafePocketPlacement();
            yield return TestSkillCastAndDash();
            yield return TestSkeletonHurtAndAttackLock();
            yield return TestComboVfx();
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
            HardenProbeInput();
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

            // 技能树激活后，未解锁的 Q/E 会被 BattlePreRunLoadout 主动清空槽位（正式设计）。
            // 本探针验证的是技能施法/冲刺表现，不是解锁流程，因此把预制体默认技能重新注入槽位。
            if (_player != null && _player.Skills != null)
            {
                _player.Skills.SetSlotDefinition(PlayerSkillController.SlotQ, _player.Skills.SkillQ);
                _player.Skills.SetSlotDefinition(PlayerSkillController.SlotE, _player.Skills.SkillE);
                Debug.Log("[Phase22Probe] 技能槽恢复：Q="
                    + (_player.Skills.SkillQ != null ? _player.Skills.SkillQ.Id : "null")
                    + " E=" + (_player.Skills.SkillE != null ? _player.Skills.SkillE.Id : "null"));
            }

            yield return null;
        }

        private static bool s_inputHardened;

        /// <summary>
        /// 编辑器失焦时 Input System 会忽略键盘；探针统一在运行期做一次硬化，
        /// 避免 Q/E、B、Esc 等按键用例因环境抖动成片失败。
        /// </summary>
        private static void HardenProbeInput()
        {
            if (s_inputHardened)
            {
                return;
            }

            s_inputHardened = true;
            InputSettings settings = InputSystem.settings;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode =
                InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;

            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                keyboard = InputSystem.AddDevice<Keyboard>();
            }

            if (keyboard != null)
            {
                InputSystem.EnableDevice(keyboard);
            }

            Debug.Log("[Phase22Probe] 输入硬化：keyboard=" + (keyboard != null)
                + " enabled=" + (keyboard != null && keyboard.enabled)
                + " background=" + settings.backgroundBehavior
                + " editorPlayMode=" + settings.editorInputBehaviorInPlayMode);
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
            // Phase 2.3 #5 / Wave 1 #4：Tab 保持解绑，背包由 B 双向开关（B 打开，再按 B 关闭）。
            yield return TapKey(Key.B);
            yield return new WaitForSeconds(0.4f);
            bool open = _coord.InventoryPanel != null && _coord.InventoryPanel.IsOpen;
            Check("31.hotkey.inventory", open, "B 打开背包=" + open);
            // 已打开时再按 B 应关闭（Esc 与右上角 × 仍可关闭）。
            yield return TapKey(Key.B);
            yield return new WaitForSeconds(0.25f);
            bool closedByBagKey = _coord.InventoryPanel != null && !_coord.InventoryPanel.IsOpen;
            Check("31.hotkey.bCloses", closedByBagKey,
                "再按 B 后 inventoryOpen=" + (_coord.InventoryPanel != null && _coord.InventoryPanel.IsOpen));
            // 再按一次 B 应重新打开，供后续「通道不受模态影响」与互斥检查使用。
            yield return TapKey(Key.B);
            yield return new WaitForSeconds(0.25f);
            bool reopened = _coord.InventoryPanel != null && _coord.InventoryPanel.IsOpen;
            Check("31.hotkey.bReopens", reopened, "再按 B 重新打开 inventoryOpen=" + reopened);
            float afterOpen = _normal.ChannelElapsed;
            yield return new WaitForSeconds(0.5f);
            float later = _normal.ChannelElapsed;
            Check("31.channel.notPaused", _normal.IsChanneling && later > afterOpen + 0.2f,
                "before=" + beforeOpen.ToString("0.00") + " open=" + afterOpen.ToString("0.00")
                + " later=" + later.ToString("0.00") + " channeling=" + _normal.IsChanneling);
            // Phase 2.3：背包与搜刮必须互斥（同属 BattleModal 组，开一个自动关另一个）。
            LootPanelUI loot = _coord.LootPanel;
            if (loot != null)
            {
                loot.Open();
                yield return null;
                Check("31.panels.mutualExclusive",
                    _coord.InventoryPanel != null && !_coord.InventoryPanel.IsOpen && loot.IsOpen,
                    "inventoryOpen=" + (_coord.InventoryPanel != null && _coord.InventoryPanel.IsOpen)
                    + " lootOpen=" + loot.IsOpen);
                loot.Close();
                yield return null;
            }

            // 故意保持背包打开，验证终局结算展开时会自动关掉战斗模态面板。
            if (_coord.InventoryPanel != null && !_coord.InventoryPanel.IsOpen)
            {
                yield return TapKey(Key.B);
            }

            yield return new WaitForSeconds(0.3f);
            Check("31.panels.keptOpen", _coord.InventoryPanel != null && _coord.InventoryPanel.IsOpen,
                "inventoryOpen=" + (_coord.InventoryPanel != null && _coord.InventoryPanel.IsOpen));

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

            // 受击默认不打断（Wave 1 #1：interruptOnDamage 默认关闭，撤离圈内被围攻也能读完）。
            MovePlayer(new Vector2(-18f, -11f));
            yield return new WaitForSeconds(1.1f);
            if (!_normal.IsChanneling)
            {
                _normal.StartChannel(_player, false);
            }

            yield return new WaitForSeconds(0.8f);
            _health.SetCurrentHp(_health.MaxHp);
            SetField(_health, "_invincibleUntil", -1f);
            _health.TakeDamage(5, Vector2.zero);
            yield return new WaitForSeconds(0.4f);
            Check("31.noInterrupt.damaged",
                _normal.IsChanneling && _normal.LastInterruptReason != ExtractionInterruptReason.Damaged,
                "channeling=" + _normal.IsChanneling + " reason=" + _normal.LastInterruptReason
                + " interruptOnDamage=" + _normal.InterruptOnDamage);
            Check("31.interruptOnDamage.defaultOff", !_normal.InterruptOnDamage,
                "interruptOnDamage=" + _normal.InterruptOnDamage);
            Check("31.pursuers.persistAfterHit", CountActiveEnemies() >= afterLeave,
                "before=" + afterLeave + " after=" + CountActiveEnemies());

            // 临时打开 interruptOnDamage：受击仍应中断（验证开关有效），随后恢复默认关闭。
            _normal.InterruptOnDamage = true;
            yield return null;
            if (!_normal.IsChanneling)
            {
                _normal.StartChannel(_player, false);
            }

            yield return new WaitForSeconds(0.8f);
            _health.SetCurrentHp(_health.MaxHp);
            SetField(_health, "_invincibleUntil", -1f);
            _health.TakeDamage(5, Vector2.zero);
            yield return new WaitForSeconds(0.4f);
            Check("31.interruptOnDamage.enabled",
                !_normal.IsChanneling && _normal.LastInterruptReason == ExtractionInterruptReason.Damaged,
                "channeling=" + _normal.IsChanneling + " reason=" + _normal.LastInterruptReason);
            _normal.InterruptOnDamage = false;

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

            // Phase 2.4：终局结算会冻结时间（Time.timeScale=0），必须用真实时间等待，否则探针会永久挂起。
            yield return new WaitForSecondsRealtime(0.2f);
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

            // Phase 2.3：展开时整层（root=结算层容器）打开、遮罩转为拦截点击、战斗模态面板被自动关闭。
            Transform layer = panel != null ? panel.transform.Find("结算层容器") : null;
            Check("31.outcome.rootIsLayer", layer != null && layer.gameObject.activeSelf,
                "layer=" + (layer != null) + " active=" + (layer != null && layer.gameObject.activeSelf));
            Check("31.outcome.closedModals",
                _coord.InventoryPanel != null && !_coord.InventoryPanel.IsOpen && (loot == null || !loot.IsOpen),
                "inventoryOpen=" + (_coord.InventoryPanel != null && _coord.InventoryPanel.IsOpen)
                + " lootOpen=" + (loot != null && loot.IsOpen));
            Check("31.outcome.maskBlocks", panel != null && panel.BackdropMask != null && panel.IsBackdropBlocking,
                "mask=" + (panel != null && panel.BackdropMask != null)
                + " blocking=" + (panel != null && panel.IsBackdropBlocking));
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

            // Phase 2.4：终局结算会冻结时间（Time.timeScale=0），必须用真实时间等待，否则探针会永久挂起。
            yield return new WaitForSecondsRealtime(0.2f);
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
            // M4-Wave2：Hub 已加入 Build Settings，RunOutcomePanelUI.CanReturnToHub 为 true，
            // 唯一出口按钮文案按设计切成「返回据点」（据点不可加载时才回退「返回主菜单」）。
            // 这里断言「仍只有一个按钮 + 文案与 CanReturnToHub 一致」，而不是写死旧文案。
            bool canReturnToHub = panel != null && panel.CanReturnToHub;
            string expectedLabel = canReturnToHub
                ? ConfigUITexts.Outcome.ReturnHub
                : ConfigUITexts.Outcome.ReturnMenu;
            Check("33.singleReturnButton", buttons.Length == 1 && label == expectedLabel,
                "buttons=" + buttons.Length + " label=" + label + " expected=" + expectedLabel
                + " canReturnToHub=" + canReturnToHub);
            yield return null;
        }

        private string FindButtonLabel(Transform panel)
        {
            TextMeshProUGUI[] texts = panel.GetComponentsInChildren<TextMeshProUGUI>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                if (texts[i] != null
                    && (texts[i].text == ConfigUITexts.Outcome.ReturnMenu
                        || texts[i].text == ConfigUITexts.Outcome.ReturnHub))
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

        // ───────────────────── task-46 / task-47 回归项辅助 ─────────────────────

        private static IEnumerator WaitFrames(int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                yield return null;
            }
        }

        private static bool SetField(object target, string field, object value)
        {
            if (target == null)
            {
                return false;
            }

            Type type = target.GetType();
            while (type != null)
            {
                FieldInfo info = type.GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (info != null)
                {
                    try
                    {
                        info.SetValue(target, value);
                        return true;
                    }
                    catch
                    {
                        return false;
                    }
                }

                type = type.BaseType;
            }

            return false;
        }

        private static Transform FindDeep(Transform root, string name)
        {
            if (root == null)
            {
                return null;
            }

            if (root.name == name)
            {
                return root;
            }

            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindDeep(root.GetChild(i), name);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        private Vector2 MouseScreenFor(Vector2 direction)
        {
            Camera cam = Camera.main;
            if (cam == null || _player == null || direction.sqrMagnitude < 0.0001f)
            {
                return Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;
            }

            Vector3 origin = _player.Aim != null && _player.Aim.AimOrigin != null
                ? _player.Aim.AimOrigin.position
                : _player.transform.position;
            Vector3 world = origin + new Vector3(direction.x, direction.y, 0f) * 4f;
            Vector3 screen = cam.WorldToScreenPoint(world);
            return new Vector2(screen.x, screen.y);
        }

        private void QueueMouseAim(Vector2 direction)
        {
            Mouse mouse = Mouse.current;
            if (mouse == null || direction.sqrMagnitude < 0.0001f)
            {
                return;
            }

            InputSystem.QueueStateEvent(mouse, new MouseState { position = MouseScreenFor(direction) });
        }

        private IEnumerator AimAt(Vector2 direction, int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                QueueMouseAim(direction);
                yield return null;
            }
        }

        private IEnumerator TapMouseLeftAimed(Vector2 direction)
        {
            Mouse mouse = Mouse.current;
            if (mouse == null)
            {
                yield break;
            }

            Vector2 position = MouseScreenFor(direction);
            InputSystem.QueueStateEvent(mouse, new MouseState { position = position, buttons = 1 });
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = position, buttons = 0 });
            yield return null;
            yield return null;
        }

        private static bool AnimatorPlaysClip(Animator animator, string fragment)
        {
            if (animator == null)
            {
                return false;
            }

            AnimatorClipInfo[] clips = animator.GetCurrentAnimatorClipInfo(0);
            for (int i = 0; i < clips.Length; i++)
            {
                if (clips[i].clip != null && clips[i].clip.name.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryGetFootOffset(Sprite sprite, out float footOffset)
        {
            footOffset = 0f;
            if (sprite == null)
            {
                return false;
            }

            string assetPath = AssetDatabase.GetAssetPath(sprite);
            if (string.IsNullOrEmpty(assetPath))
            {
                return false;
            }

            string fullPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", assetPath));
            if (!File.Exists(fullPath))
            {
                return false;
            }

            byte[] bytes = File.ReadAllBytes(fullPath);
            Texture2D texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(texture, bytes))
            {
                UnityEngine.Object.Destroy(texture);
                return false;
            }

            Color32[] pixels = texture.GetPixels32();
            int width = texture.width;
            int height = texture.height;
            int pivotColumn = Mathf.Clamp(Mathf.RoundToInt(sprite.pivot.x), 0, width - 1);
            int lowest = FindLowestOpaqueRow(pixels, width, height, pivotColumn);
            UnityEngine.Object.Destroy(texture);
            if (lowest < 0)
            {
                return false;
            }

            footOffset = (sprite.pivot.y - lowest) / Mathf.Max(1f, sprite.pixelsPerUnit);
            return true;
        }

        private static int FindLowestOpaqueRow(Color32[] pixels, int width, int height, int column)
        {
            int lowest = -1;
            for (int dx = -2; dx <= 2; dx++)
            {
                int col = Mathf.Clamp(column + dx, 0, width - 1);
                for (int y = 0; y < height; y++)
                {
                    if (pixels[y * width + col].a > 8)
                    {
                        if (lowest < 0 || y < lowest)
                        {
                            lowest = y;
                        }

                        break;
                    }
                }
            }

            if (lowest >= 0)
            {
                return lowest;
            }

            // 兜底：整张图最下一行不透明像素（FX 或窄身帧的支点列可能全透明）。
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (pixels[y * width + x].a > 8)
                    {
                        return y;
                    }
                }
            }

            return -1;
        }

        private static Sprite[] LoadClipSprites(AnimationClip clip)
        {
            if (clip == null)
            {
                return new Sprite[0];
            }

            EditorCurveBinding binding = EditorCurveBinding.PPtrCurve(string.Empty, typeof(SpriteRenderer), "m_Sprite");
            ObjectReferenceKeyframe[] frames = AnimationUtility.GetObjectReferenceCurve(clip, binding);
            List<Sprite> sprites = new List<Sprite>();
            if (frames != null)
            {
                for (int i = 0; i < frames.Length; i++)
                {
                    Sprite sprite = frames[i].value as Sprite;
                    if (sprite != null)
                    {
                        sprites.Add(sprite);
                    }
                }
            }

            return sprites.ToArray();
        }

        private static Vector2 PivotNormalized(Sprite sprite)
        {
            Rect rect = sprite.rect;
            return new Vector2(
                rect.width > 0f ? sprite.pivot.x / rect.width : 0.5f,
                rect.height > 0f ? sprite.pivot.y / rect.height : 0.5f);
        }

        private static float MaxPivotDeviation(Sprite[] sprites)
        {
            if (sprites == null || sprites.Length == 0)
            {
                return 999f;
            }

            Vector2 first = PivotNormalized(sprites[0]);
            float max = 0f;
            for (int i = 1; i < sprites.Length; i++)
            {
                Vector2 current = PivotNormalized(sprites[i]);
                max = Mathf.Max(max, Mathf.Abs(current.x - first.x));
                max = Mathf.Max(max, Mathf.Abs(current.y - first.y));
            }

            return max;
        }

        // ───────────────────────────── #10 地图区块碰撞（正式碰撞已恢复） ─────────────────────────────

        private IEnumerator TestMapCollisionsRestored()
        {
            yield return WaitFrames(2);
            GameObject mapRoot = GameObject.Find("开放地图（Phase 2.2）");
            Transform map = mapRoot != null ? mapRoot.transform : null;
            Transform wallTilemap = FindDeep(map, "障碍墙体");
            Transform wallRoot = FindDeep(map, "墙体碰撞（补强）");

            Check("10.map.root", map != null, "root=" + (map != null));
            Check("10.wall.tilemap", wallTilemap != null, "tilemap=" + (wallTilemap != null));
            TilemapCollider2D tilemapCollider = wallTilemap != null ? wallTilemap.GetComponent<TilemapCollider2D>() : null;
            Check("10.tilemap.solid",
                tilemapCollider != null && tilemapCollider.enabled && !tilemapCollider.isTrigger,
                "collider=" + (tilemapCollider != null)
                + " enabled=" + (tilemapCollider != null && tilemapCollider.enabled)
                + " trigger=" + (tilemapCollider != null && tilemapCollider.isTrigger));

            int boxes = 0;
            int triggers = 0;
            StringBuilder triggerNames = new StringBuilder();
            StringBuilder solidNames = new StringBuilder();
            bool aSolid = false;
            bool bSolid = false;
            bool boundarySolid = false;
            bool checkpointSolid = false;
            if (wallRoot != null)
            {
                BoxCollider2D[] all = wallRoot.GetComponentsInChildren<BoxCollider2D>(true);
                for (int i = 0; i < all.Length; i++)
                {
                    BoxCollider2D box = all[i];
                    if (box == null)
                    {
                        continue;
                    }

                    boxes++;
                    string boxName = box.gameObject.name;
                    if (box.isTrigger)
                    {
                        triggers++;
                        triggerNames.Append(boxName).Append('|');
                    }
                    else
                    {
                        solidNames.Append(boxName).Append('|');
                    }

                    bool aBlock = boxName.StartsWith("墙体_A_", StringComparison.Ordinal);
                    bool bBlock = boxName.StartsWith("墙体_B_", StringComparison.Ordinal);
                    bool boundary = boxName.IndexOf("边界", StringComparison.Ordinal) >= 0;
                    bool checkpoint = boxName.IndexOf("检验点", StringComparison.Ordinal) >= 0;
                    if (aBlock || bBlock)
                    {
                        if (!box.isTrigger)
                        {
                            aSolid = aSolid || aBlock;
                            bSolid = bSolid || bBlock;
                        }
                    }
                    else if (boundary)
                    {
                        boundarySolid = boundarySolid || !box.isTrigger;
                    }
                    else if (checkpoint)
                    {
                        checkpointSolid = checkpointSolid || !box.isTrigger;
                    }
                }
            }

            Check("10.boxes.count", boxes == 18, "boxes=" + boxes);
            Check("10.boxes.triggers", triggers == 0, "triggers=" + triggers + " names=" + triggerNames);
            Check("10.boxes.solids", boxes - triggers == 18, "solids=" + (boxes - triggers) + " names=" + solidNames);
            Check("10.blocks.aSolid", aSolid, "A 区内部墙体应恢复实体碰撞");
            Check("10.blocks.bSolid", bSolid, "B 区内部墙体应恢复实体碰撞");
            Check("10.blocks.boundarySolid", boundarySolid, "外边界应保持实体碰撞");
            Check("10.blocks.checkpointSolid", checkpointSolid, "检验点墙体应保持实体碰撞");

            Check("10.grid.wallSampled", _grid != null && !_grid.IsWalkable(new Vector2(-18f, 4.5f)),
                "A 区横墙格仍应被导航采样为障碍");
            Check("10.grid.boundary", _grid != null && !_grid.IsWalkable(new Vector2(23f, 0f)),
                "外边界仍应被导航采样为障碍");
            Check("10.grid.doorWalkable",
                _grid != null && _grid.IsWalkable(new Vector2(9.5f, 6f)) && _grid.IsWalkable(new Vector2(18.5f, 6f)),
                "初始检验点门未激活时应可通行");
        }

        // ───────────────────────────── #1 Q/E 精灵支点对齐 ─────────────────────────────

        private IEnumerator TestSkillSpritePivotAlignment()
        {
            yield return null;
            AnimationClip qClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(
                "Assets/Animations/Casts/keep/Joanna-HolySlash-Full.anim");
            AnimationClip eClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(
                "Assets/Animations/Casts/keep/Joanna-LightCut-Full.anim");
            AnimationClip idleClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(
                "Assets/Animations/BaseAction/Joanna-Idle.anim");

            Sprite[] qSprites = LoadClipSprites(qClip);
            Sprite[] eSprites = LoadClipSprites(eClip);
            Sprite[] idleSprites = LoadClipSprites(idleClip);
            Check("1.clips.loaded",
                qClip != null && eClip != null && idleClip != null
                && qSprites.Length > 0 && eSprites.Length > 0 && idleSprites.Length > 0,
                "q=" + qSprites.Length + " e=" + eSprites.Length + " idle=" + idleSprites.Length);

            if (qSprites.Length == 0 || eSprites.Length == 0 || idleSprites.Length == 0)
            {
                Check("1.pivot.constant", false, "剪辑缺少 m_Sprite 曲线");
                Check("1.pivot.expected", false, "剪辑缺少 m_Sprite 曲线");
                Check("1.foot.aligned", false, "剪辑缺少 m_Sprite 曲线");
                yield break;
            }

            float qDev = MaxPivotDeviation(qSprites);
            float eDev = MaxPivotDeviation(eSprites);
            float idleDev = MaxPivotDeviation(idleSprites);
            Check("1.pivot.constant", qDev <= 0.002f && eDev <= 0.002f && idleDev <= 0.002f,
                "dev q=" + qDev.ToString("0.0000") + " e=" + eDev.ToString("0.0000") + " idle=" + idleDev.ToString("0.0000"));

            Vector2 qPivot = PivotNormalized(qSprites[0]);
            Vector2 ePivot = PivotNormalized(eSprites[0]);
            Vector2 idlePivot = PivotNormalized(idleSprites[0]);
            bool qOk = Mathf.Abs(qPivot.x - 0.392857f) <= 0.002f && Mathf.Abs(qPivot.y - 0.265625f) <= 0.002f;
            bool eOk = Mathf.Abs(ePivot.x - 0.539062f) <= 0.002f && Mathf.Abs(ePivot.y - 0.53125f) <= 0.002f;
            bool idleOk = Mathf.Abs(idlePivot.x - 0.5f) <= 0.002f && Mathf.Abs(idlePivot.y - 0.5f) <= 0.002f;
            Check("1.pivot.expected", qOk && eOk && idleOk,
                "q=" + qPivot + " e=" + ePivot + " idle=" + idlePivot);

            float qFoot;
            float eFoot;
            float idleFoot;
            bool qFootOk = TryGetFootOffset(qSprites[0], out qFoot);
            bool eFootOk = TryGetFootOffset(eSprites[0], out eFoot);
            bool idleFootOk = TryGetFootOffset(idleSprites[0], out idleFoot);
            float qDelta = qFootOk && idleFootOk ? Mathf.Abs(qFoot - idleFoot) : 999f;
            float eDelta = eFootOk && idleFootOk ? Mathf.Abs(eFoot - idleFoot) : 999f;
            Check("1.foot.aligned",
                qFootOk && eFootOk && idleFootOk && qDelta <= 0.06f && eDelta <= 0.06f,
                "qFoot=" + qFoot.ToString("0.000") + " eFoot=" + eFoot.ToString("0.000")
                + " idleFoot=" + idleFoot.ToString("0.000") + " qDelta=" + qDelta.ToString("0.000")
                + " eDelta=" + eDelta.ToString("0.000"));
        }

        // ───────────────────────────── #5 B/Esc/Tab 背包热键 ─────────────────────────────

        private IEnumerator TestInventoryHotkeysAndEsc()
        {
            _coord.CloseAll();
            yield return WaitFrames(3);
            _uiPanel = _coord.InventoryPanel != null
                ? _coord.InventoryPanel
                : UnityEngine.Object.FindObjectOfType<InventoryPanelUI>(true);
            Check("5.panel.found", _uiPanel != null, "panel=" + (_uiPanel != null));
            if (_uiPanel == null)
            {
                yield break;
            }

            yield return TapKey(Key.B);
            yield return WaitFrames(2);
            Check("5.b.opens", _uiPanel.IsOpen, "open=" + _uiPanel.IsOpen);

            // Wave 1 #4 / task-51：B 改为双向开关（打开后再按 B 关闭），不再「只开不关」。
            yield return TapKey(Key.B);
            yield return WaitFrames(2);
            Check("5.b.closes", !_uiPanel.IsOpen, "open=" + _uiPanel.IsOpen);

            // Tab 保持解绑：关闭状态下按 Tab 不应打开背包。
            yield return TapKey(Key.Tab);
            yield return WaitFrames(2);
            Check("5.tab.noop", !_uiPanel.IsOpen, "open=" + _uiPanel.IsOpen);

            yield return TapKey(Key.B);
            yield return WaitFrames(2);
            Check("5.b.reopens", _uiPanel.IsOpen, "open=" + _uiPanel.IsOpen);

            yield return TapKey(Key.Escape);
            yield return WaitFrames(2);
            Check("5.esc.closes", !_uiPanel.IsOpen, "open=" + _uiPanel.IsOpen);

            yield return TapKey(Key.Escape);
            yield return WaitFrames(1);
            Check("5.esc.idleNoop", !_uiPanel.IsOpen, "open=" + _uiPanel.IsOpen);
        }

        // ------------------------------------------------------------------
        // task-48 回归项探针：#7 交互进度条 / #8 安全格 / #2 E 冲刺 / #4 技能霸体
        // #3 Skeleton 受击与攻击定身 / #9 连段刀光（#6 无对应修复项）
        // ------------------------------------------------------------------

        /// <summary>#7：交互进度条整体缩小，且 fillAmount 随交互进度真实变化。</summary>
        private IEnumerator TestInteractionProgressBar()
        {
            _coord.CloseAll();
            yield return WaitFrames(3);

            _interactUI = _coord.InteractionProgress != null
                ? _coord.InteractionProgress
                : UnityEngine.Object.FindObjectOfType<InteractionProgressUI>(true);
            Check("7.ui.found", _interactUI != null, "ui=" + (_interactUI != null));

            Rouge.Battle.Loot.LootContainer chest = null;
            Rouge.Battle.Loot.LootContainer[] chests =
                UnityEngine.Object.FindObjectsOfType<Rouge.Battle.Loot.LootContainer>();
            for (int i = 0; i < chests.Length; i++)
            {
                if (chests[i] != null && chests[i].gameObject.activeInHierarchy)
                {
                    chest = chests[i];
                    break;
                }
            }
            Check("7.chest.found", chest != null, "active chests=" + chests.Length);
            if (_interactUI == null || chest == null || _player == null || _player.Interactor == null)
            {
                yield break;
            }

            Image fill = F<Image>(_interactUI, "progressFill");
            GameObject progressRoot = F<GameObject>(_interactUI, "progressRoot");
            TextMeshProUGUI prompt = F<TextMeshProUGUI>(_interactUI, "promptText");
            Check("7.fill.field", fill != null, "fill=" + (fill != null));
            Check("7.fill.sprite", fill != null && fill.sprite != null,
                "sprite=" + (fill != null && fill.sprite != null));

            Vector3 chestPosition = chest.transform.position;
            MovePlayer(new Vector2(chestPosition.x + 1.1f, chestPosition.y));
            yield return WaitFrames(3);
            _player.Interactor.RefreshNearest();
            yield return WaitFrames(1);

            bool begun = _player.Interactor.TryBeginNearestInteraction();
            if (!begun)
            {
                begun = _player.Interactor.BeginInteraction(chest);
            }
            yield return WaitFrames(3);
            if (!_interactUI.IsVisible)
            {
                _interactUI.Track(chest.gameObject);
                _interactUI.Bind(chest);
                yield return WaitFrames(2);
            }

            Check("7.interaction.started",
                begun && _player.Interactor.IsInteracting,
                "begun=" + begun + " interacting=" + _player.Interactor.IsInteracting);
            Check("7.progress.visible", _interactUI.IsVisible, "visible=" + _interactUI.IsVisible);

            float fill0 = fill != null ? fill.fillAmount : -1f;
            _player.Interactor.TickInteraction(0.45f);
            yield return WaitFrames(3);
            float fill1 = fill != null ? fill.fillAmount : -1f;

            RectTransform bar = fill != null ? fill.rectTransform.parent as RectTransform : null;
            float barWidth = bar != null ? bar.rect.width : -1f;
            float barHeight = bar != null ? bar.rect.height : -1f;

            Check("7.fill.dynamic",
                fill != null
                && fill.type == Image.Type.Filled
                && fill.fillMethod == Image.FillMethod.Horizontal
                && fill1 > fill0 + 0.1f
                && fill1 > 0.1f && fill1 < 1f,
                "type=" + (fill != null ? fill.type.ToString() : "-")
                + " method=" + (fill != null ? fill.fillMethod.ToString() : "-")
                + " fill0=" + fill0.ToString("0.00") + " fill1=" + fill1.ToString("0.00"));
            Check("7.bar.shrunk",
                barWidth > 0f && barWidth <= 260f && barHeight >= 8f && barHeight <= 16f,
                "bar=" + barWidth.ToString("0") + "x" + barHeight.ToString("0"));
            Check("7.prompt.font",
                prompt != null && prompt.fontSize <= 17f,
                "fontSize=" + (prompt != null ? prompt.fontSize.ToString("0") : "-"));
            Check("7.progressRoot.active", progressRoot == null || progressRoot.activeInHierarchy,
                "root=" + (progressRoot != null ? progressRoot.activeInHierarchy.ToString() : "missing"));

            _player.Interactor.CancelInteraction();
            yield return WaitFrames(2);
        }

        /// <summary>#8：安全格挂在 InventoryGrid 下，位于中栏药品格正下方，右栏仍是 3 列普通格。</summary>
        private IEnumerator TestSafePocketPlacement()
        {
            _coord.OpenInventory();
            yield return WaitFrames(3);

            _uiPanel = _coord.InventoryPanel != null
                ? _coord.InventoryPanel
                : UnityEngine.Object.FindObjectOfType<InventoryPanelUI>(true);
            Check("8.panel.found", _uiPanel != null, "panel=" + (_uiPanel != null));
            if (_uiPanel == null || _uiPanel.Grid == null)
            {
                Check("8.safe.exists", false, "grid missing");
                yield break;
            }

            InventoryGridView grid = _uiPanel.Grid;
            RectTransform safe = F<RectTransform>(grid, "safeSlotContainer");
            Check("8.safe.exists", safe != null, "safe=" + (safe != null));
            if (safe == null)
            {
                yield break;
            }

            Transform safeRoot = safe;
            while (safeRoot.parent != null && safeRoot.parent != grid.transform)
            {
                safeRoot = safeRoot.parent;
            }
            Check("8.safe.parent",
                safeRoot.parent == grid.transform && safeRoot.name == "SafePocketColumn",
                "root=" + safeRoot.name + " parent=" + (safeRoot.parent != null ? safeRoot.parent.name : "null"));

            InventorySlotUI[] safeSlots = safe.GetComponentsInChildren<InventorySlotUI>(true);
            int safeCount = 0;
            for (int i = 0; i < safeSlots.Length; i++)
            {
                if (safeSlots[i] != null)
                {
                    safeCount++;
                }
            }
            Check("8.safe.count", safeCount == 2, "safeSlots=" + safeCount);

            InventorySlotUI quick = F<InventorySlotUI>(grid, "quickSlotView");
            Check("8.safe.quickFound", quick != null, "quick=" + (quick != null));
            if (quick != null)
            {
                Check("8.safe.belowMedicine",
                    safe.position.y < quick.transform.position.y - 20f,
                    "safeY=" + safe.position.y.ToString("0.0")
                    + " quickY=" + quick.transform.position.y.ToString("0.0"));
                Check("8.safe.sameColumn",
                    Mathf.Abs(safe.position.x - quick.transform.position.x) <= 90f,
                    "dx=" + Mathf.Abs(safe.position.x - quick.transform.position.x).ToString("0.0"));
            }
            else
            {
                Check("8.safe.belowMedicine", false, "quick missing");
                Check("8.safe.sameColumn", false, "quick missing");
            }

            Transform slotContainer = FindDeep(_uiPanel.transform, "SlotContainer");
            GridLayoutGroup layout = slotContainer != null ? slotContainer.GetComponent<GridLayoutGroup>() : null;
            Check("8.backpack.grid3col",
                layout != null
                && layout.constraint == GridLayoutGroup.Constraint.FixedColumnCount
                && layout.constraintCount == 3,
                "layout=" + (layout != null ? layout.constraint + "x" + layout.constraintCount : "missing"));

            int totalSlots = 0;
            InventorySlotUI[] allSlots = grid.GetComponentsInChildren<InventorySlotUI>(true);
            for (int i = 0; i < allSlots.Length; i++)
            {
                if (allSlots[i] != null)
                {
                    totalSlots++;
                }
            }
            int capacity = _bag != null && _bag.Inventory != null ? _bag.Inventory.Capacity : -1;
            Check("8.slot.total", capacity > 0 && totalSlots == capacity,
                "slots=" + totalSlots + " capacity=" + capacity);
            Check("8.backpack.normalSlots",
                capacity > 0 && totalSlots - safeCount == capacity - 2,
                "normal=" + (totalSlots - safeCount));

            _coord.CloseAll();
            yield return WaitFrames(2);
        }

        private void RestorePlayerControlForProbe()
        {
            // 5.esc.idleNoop 的第二次 Esc 会按设计打开暂停菜单并冻结玩家；
            // 之后的 #2/#4 用例依赖键盘驱动 JoannaPlayer 的移动层，先在这里把暂停收干净。
            PausePanelUI pause = UnityEngine.Object.FindObjectOfType<PausePanelUI>(true);
            if (pause != null && pause.IsOpen)
            {
                pause.Close();
            }

            Time.timeScale = 1f;
            if (_player != null)
            {
                _player.enabled = true;
                if (_player.Motor != null)
                {
                    _player.Motor.SetMovementLocked(false);
                }
            }
        }

        /// <summary>Wave 2 #2：E 技能 Charging 静止、仅在 Cast 第 1–4 帧冲刺窗口内位移、窗口结束即停，且撞上正式区块墙会被挡住；#4：Q/E 施法中受击扣血但不切 Hurt、不打断。</summary>
        private IEnumerator TestSkillCastAndDash()
        {
            _coord.CloseAll();
            RestorePlayerControlForProbe();
            FreezeAllEnemyBrains();
            yield return WaitFrames(2);

            PlayerSkillController skills = _player != null ? _player.Skills : null;
            Check("2.controller", skills != null && _player.Aim != null,
                "skills=" + (skills != null) + " aim=" + (_player != null && _player.Aim != null));
            if (skills == null || _player.Aim == null)
            {
                yield break;
            }

            // ---- E 冲刺撞上外边界实体墙：位移推进后被挡住 ----
            skills.ResetCooldowns();
            MovePlayer(new Vector2(21.5f, 10f));
            yield return AimAt(Vector2.right, 5);
            Vector3 boundaryStart = _player.transform.position;
            Check("2.dash.startWalkable",
                _grid != null && _grid.IsWalkable(new Vector2(boundaryStart.x, boundaryStart.y)),
                "pos=" + boundaryStart.x.ToString("0.0") + "," + boundaryStart.y.ToString("0.0"));

            // Wave 2 #2：核对 E 技能冲刺窗口参数（task-49 调参：Charging 0~0.655172 静止，Cast 第 1–4 帧冲刺）。
            SkillDefinitionSO eDefinition = skills.SkillE;
            float windowStart = eDefinition != null ? eDefinition.DashStartNormalized : 0.655172f;
            float windowEnd = eDefinition != null ? eDefinition.DashEndNormalized : 0.793103f;
            Check("2.dash.assetWindow",
                eDefinition != null
                && eDefinition.HasDash
                && eDefinition.DashSpeed > 0.05f
                && windowEnd > windowStart,
                "def=" + (eDefinition != null ? eDefinition.name : "null")
                + " window=[" + windowStart.ToString("0.000000") + "," + windowEnd.ToString("0.000000") + ")"
                + " speed=" + (eDefinition != null ? eDefinition.DashSpeed.ToString("0.0") : "?")
                + " distance=" + (eDefinition != null ? eDefinition.DashDistance.ToString("0.00") : "?")
                + " clip=" + (eDefinition != null ? eDefinition.ClipDuration.ToString("0.000") : "?"));

            yield return TapKey(Key.E);
            bool dashStarted = false;
            float wait = 0f;
            while (!dashStarted && wait < 1.2f)
            {
                QueueMouseAim(Vector2.right);
                wait += Time.deltaTime;
                dashStarted = skills.IsCasting;
                yield return null;
            }

            // 逐帧采样：Charging 段静止、冲刺窗口内推进、第 5 帧（>= windowEnd）起停止。
            float preMove = 0f;
            float windowMove = 0f;
            float postMove = 0f;
            float firstMoveNormalized = -1f;
            float lastMoveNormalized = -1f;
            Vector3 samplePrev = _player.transform.position;
            wait = 0f;
            while (skills.IsCasting && wait < 2.8f)
            {
                QueueMouseAim(Vector2.right);
                yield return null;
                wait += Time.deltaTime;
                Vector3 sampleNow = _player.transform.position;
                float moved = Vector2.Distance(sampleNow, samplePrev);
                float normalized = skills.CastNormalized;
                if (moved > 0.02f)
                {
                    if (normalized < windowStart - 0.02f)
                    {
                        preMove += moved;
                    }
                    else if (normalized < windowEnd + 0.02f)
                    {
                        windowMove += moved;
                        if (firstMoveNormalized < 0f)
                        {
                            firstMoveNormalized = normalized;
                        }

                        lastMoveNormalized = normalized;
                    }
                    else
                    {
                        postMove += moved;
                    }
                }

                samplePrev = sampleNow;
            }

            Vector3 boundaryEnd = _player.transform.position;
            Check("2.dash.started", dashStarted, "casting=" + dashStarted);
            Check("2.charging.static", preMove <= 0.25f, "preMove=" + preMove.ToString("0.00"));
            Check("2.dash.windowMove", windowMove >= 1.0f,
                "windowMove=" + windowMove.ToString("0.00")
                + " first=" + firstMoveNormalized.ToString("0.000")
                + " last=" + lastMoveNormalized.ToString("0.000"));
            Check("2.dash.windowBounds",
                firstMoveNormalized >= windowStart - 0.03f && lastMoveNormalized <= windowEnd + 0.03f,
                "first=" + firstMoveNormalized.ToString("0.000") + " last=" + lastMoveNormalized.ToString("0.000")
                + " window=[" + windowStart.ToString("0.000") + "," + windowEnd.ToString("0.000") + ")");
            Check("2.dash.stopAfterWindow", postMove <= 0.3f, "postMove=" + postMove.ToString("0.00"));
            Check("2.dash.advanced", boundaryEnd.x - boundaryStart.x >= 0.8f,
                "dx=" + (boundaryEnd.x - boundaryStart.x).ToString("0.00"));
            Check("2.dash.collisionStop",
                boundaryEnd.x <= 22.95f && boundaryEnd.x <= boundaryStart.x + 2.2f,
                "endX=" + boundaryEnd.x.ToString("0.00"));

            // ---- E 冲刺窗口（开阔地满位移）：2.8m 仅发生在窗口内，窗口结束立即停止 ----
            skills.ResetCooldowns();
            MovePlayer(new Vector2(-18f, 10f));
            yield return AimAt(Vector2.right, 5);
            Vector3 openStart = _player.transform.position;
            yield return TapKey(Key.E);
            bool openStarted = false;
            wait = 0f;
            while (!openStarted && wait < 1.2f)
            {
                QueueMouseAim(Vector2.right);
                wait += Time.deltaTime;
                openStarted = skills.IsCasting;
                yield return null;
            }
            float openPreMove = 0f;
            float openWindowMove = 0f;
            float openPostMove = 0f;
            float openFirst = -1f;
            float openLast = -1f;
            Vector3 openPrev = _player.transform.position;
            wait = 0f;
            while (skills.IsCasting && wait < 2.8f)
            {
                QueueMouseAim(Vector2.right);
                yield return null;
                wait += Time.deltaTime;
                Vector3 openNow = _player.transform.position;
                float openMoved = Vector2.Distance(openNow, openPrev);
                float openNormalized = skills.CastNormalized;
                if (openMoved > 0.02f)
                {
                    if (openNormalized < windowStart - 0.02f)
                    {
                        openPreMove += openMoved;
                    }
                    else if (openNormalized < windowEnd + 0.02f)
                    {
                        openWindowMove += openMoved;
                        if (openFirst < 0f)
                        {
                            openFirst = openNormalized;
                        }

                        openLast = openNormalized;
                    }
                    else
                    {
                        openPostMove += openMoved;
                    }
                }

                openPrev = openNow;
            }
            float openDx = _player.transform.position.x - openStart.x;
            Check("2.dash.openGround", openStarted && openDx >= 2.4f, "dx=" + openDx.ToString("0.00"));
            Check("2.charging.staticOpenGround", openPreMove <= 0.25f, "preMove=" + openPreMove.ToString("0.00"));
            Check("2.dash.windowOnly", openWindowMove >= 2.3f && openPostMove <= 0.3f,
                "windowMove=" + openWindowMove.ToString("0.00") + " postMove=" + openPostMove.ToString("0.00")
                + " first=" + openFirst.ToString("0.000") + " last=" + openLast.ToString("0.000"));
            Check("2.dash.windowEndFrame", openLast >= windowEnd - 0.06f,
                "lastMoveNorm=" + openLast.ToString("0.000") + " windowEnd=" + windowEnd.ToString("0.000"));

            // ---- E 冲刺撞上 A 区内部横墙（正式碰撞已恢复）：应被实体墙挡住，不能穿墙 ----
            skills.ResetCooldowns();
            MovePlayer(new Vector2(-18f, 6.4f));
            yield return AimAt(Vector2.down, 5);
            Vector3 interiorStart = _player.transform.position;
            yield return TapKey(Key.E);
            bool interiorStarted = false;
            wait = 0f;
            while (!interiorStarted && wait < 1.2f)
            {
                QueueMouseAim(Vector2.down);
                wait += Time.deltaTime;
                interiorStarted = skills.IsCasting;
                yield return null;
            }
            wait = 0f;
            while (skills.IsCasting && wait < 2.8f)
            {
                QueueMouseAim(Vector2.down);
                wait += Time.deltaTime;
                yield return null;
            }
            float dropped = interiorStart.y - _player.transform.position.y;
            Check("2.dash.blockedByInteriorWall",
                interiorStarted && dropped >= 0.6f && dropped <= 1.9f && _player.transform.position.y >= 4.9f,
                "dy=" + dropped.ToString("0.00") + " endY=" + _player.transform.position.y.ToString("0.00"));

            // ---- #4 Q：施法中被近战命中，扣血但保持 SkillQ 且不打断 ----
            skills.ResetCooldowns();
            yield return WaitForLocomotion(2f);
            MovePlayer(new Vector2(-18f, 10f));
            yield return AimAt(Vector2.right, 5);
            yield return WaitForLocomotion(1f);
            SetField(_health, "_invincibleUntil", -1f);
            int hp0 = _health.CurrentHp;
            yield return TapKey(Key.Q);
            bool qStarted = false;
            wait = 0f;
            while (!qStarted && wait < 1.2f)
            {
                QueueMouseAim(Vector2.right);
                wait += Time.deltaTime;
                qStarted = skills.IsCasting;
                yield return null;
            }
            Check("4.q.started", qStarted, "casting=" + skills.IsCasting);
            if (qStarted)
            {
                bool finished = false;
                bool interrupted = true;
                System.Action<int, bool> onFinished = (slot, wasInterrupted) =>
                {
                    if (slot == PlayerSkillController.SlotQ)
                    {
                        finished = true;
                        interrupted = wasInterrupted;
                    }
                };
                skills.CastFinished += onFinished;

                bool anim = false;
                bool damaged = false;
                float castElapsed = 0f;
                while (skills.IsCasting && castElapsed < 2.6f)
                {
                    QueueMouseAim(Vector2.right);
                    anim = anim || AnimatorPlaysClip(_player.Animator, "HolySlash");
                    if (!damaged && castElapsed >= 0.2f)
                    {
                        SetField(_health, "_invincibleUntil", -1f);
                        _health.TakeDamage(5, Vector2.zero);
                        damaged = true;
                        yield return null;
                        yield return null;
                        Check("4.q.damaged", hp0 - _health.CurrentHp == 5,
                            "hp=" + _health.CurrentHp + " expected=" + (hp0 - 5));
                        Check("4.q.skillState", _player.CurrentState == JoannaState.SkillQ,
                            "state=" + _player.CurrentState);
                        Check("4.q.stillCasting", skills.IsCasting, "casting=" + skills.IsCasting);
                        Check("4.q.noHurt", _player.CurrentState != JoannaState.Hurt,
                            "state=" + _player.CurrentState);
                    }
                    castElapsed += Time.deltaTime;
                    yield return null;
                }
                skills.CastFinished -= onFinished;
                Check("4.q.anim", anim, "anim=" + anim);
                Check("4.q.completed", finished && !interrupted,
                    "finished=" + finished + " interrupted=" + interrupted);
            }
            else
            {
                Check("4.q.damaged", false, "cast not started");
                Check("4.q.skillState", false, "cast not started");
                Check("4.q.stillCasting", false, "cast not started");
                Check("4.q.noHurt", false, "cast not started");
                Check("4.q.anim", false, "cast not started");
                Check("4.q.completed", false, "cast not started");
            }

            // ---- #4 E：施法受击扣血、保持 SkillE，随后主动取消 ----
            skills.ResetCooldowns();
            yield return WaitForLocomotion(2f);
            SetField(_health, "_invincibleUntil", -1f);
            int eHp0 = _health.CurrentHp;
            yield return AimAt(Vector2.right, 5);
            yield return TapKey(Key.E);
            bool eStarted = false;
            wait = 0f;
            while (!eStarted && wait < 1.2f)
            {
                QueueMouseAim(Vector2.right);
                wait += Time.deltaTime;
                eStarted = skills.IsCasting;
                yield return null;
            }
            Check("4.e.started", eStarted, "casting=" + skills.IsCasting);
            if (eStarted)
            {
                yield return WaitFrames(3);
                SetField(_health, "_invincibleUntil", -1f);
                _health.TakeDamage(5, Vector2.zero);
                yield return WaitFrames(2);
                Check("4.e.damaged", eHp0 - _health.CurrentHp == 5,
                    "hp=" + _health.CurrentHp + " expected=" + (eHp0 - 5));
                Check("4.e.skillState", _player.CurrentState == JoannaState.SkillE,
                    "state=" + _player.CurrentState);
                Check("4.e.stillCasting", skills.IsCasting, "casting=" + skills.IsCasting);
                skills.CancelCast();
                yield return WaitFrames(3);
            }
            else
            {
                Check("4.e.damaged", false, "cast not started");
                Check("4.e.skillState", false, "cast not started");
                Check("4.e.stillCasting", false, "cast not started");
            }
        }

        /// <summary>#3：Skeleton 受击动画完整播放，攻击期间不移动。</summary>
        private IEnumerator TestSkeletonHurtAndAttackLock()
        {
            FreezeAllEnemyBrains();
            _coord.CloseAll();
            yield return WaitFrames(2);

            EnemySpawner spawner = FindSpawner("敌人生成器");
            Check("3.spawner", spawner != null, "spawner=" + (spawner != null));
            if (spawner == null)
            {
                Check("3.spawn", false, "spawner missing");
                yield break;
            }

            spawner.SetRespawnEnabled(false);
            MovePlayer(new Vector2(-18f, 10f));
            yield return WaitFrames(2);

            GameObject skeleton = spawner.SpawnAtPosition(new Vector3(-17.05f, 10f, 0f));
            yield return WaitFrames(2);

            EnemyBrain brain = skeleton != null ? skeleton.GetComponent<EnemyBrain>() : null;
            EnemyView view = skeleton != null ? skeleton.GetComponent<EnemyView>() : null;
            Health enemyHealth = skeleton != null ? skeleton.GetComponent<Health>() : null;
            Animator animator = skeleton != null ? skeleton.GetComponentInChildren<Animator>() : null;
            Check("3.spawn", brain != null && view != null && enemyHealth != null && animator != null,
                "brain=" + (brain != null) + " view=" + (view != null)
                + " health=" + (enemyHealth != null) + " animator=" + (animator != null));
            if (brain == null || view == null || enemyHealth == null || animator == null)
            {
                if (skeleton != null)
                {
                    UnityEngine.Object.Destroy(skeleton);
                }
                yield break;
            }

            Check("3.clipLengths",
                view.AttackClipLength >= 1.5f && view.HurtClipLength >= 0.7f,
                "attack=" + view.AttackClipLength.ToString("0.00")
                + " hurt=" + view.HurtClipLength.ToString("0.00"));

            brain.ForceChaseTarget(_player.transform);
            float attackWait = 0f;
            while (brain.CurrentState != EnemyState.Attack && attackWait < 4f)
            {
                attackWait += Time.deltaTime;
                yield return null;
            }
            bool enteredAttack = brain.CurrentState == EnemyState.Attack;
            Check("3.attack.entered", enteredAttack,
                "state=" + brain.CurrentState + " wait=" + attackWait.ToString("0.00"));
            if (enteredAttack)
            {
                Vector3 attackStart = skeleton.transform.position;
                Rigidbody2D skeletonBody = skeleton.GetComponent<Rigidbody2D>();
                float maxDrift = 0f;
                float maxSpeed = 0f;
                float attackElapsed = 0f;
                bool attackAnim = false;
                while (brain.CurrentState == EnemyState.Attack && attackElapsed < 4f)
                {
                    maxDrift = Mathf.Max(maxDrift, Vector3.Distance(skeleton.transform.position, attackStart));
                    if (skeletonBody != null)
                    {
                        maxSpeed = Mathf.Max(maxSpeed, skeletonBody.velocity.magnitude);
                    }
                    attackAnim = attackAnim || AnimatorPlaysClip(animator, "attack");
                    attackElapsed += Time.deltaTime;
                    yield return null;
                }
                Check("3.attack.duration", attackElapsed >= 1.35f,
                    "attackElapsed=" + attackElapsed.ToString("0.00"));
                Check("3.attack.immobile", maxDrift <= 0.35f && maxSpeed <= 0.6f,
                    "drift=" + maxDrift.ToString("0.00") + " speed=" + maxSpeed.ToString("0.00"));
                Check("3.attack.anim", attackAnim, "anim=" + attackAnim);
            }
            else
            {
                Check("3.attack.duration", false, "attack not entered");
                Check("3.attack.immobile", false, "attack not entered");
                Check("3.attack.anim", false, "attack not entered");
            }

            yield return WaitFrames(2);
            enemyHealth.TakeDamage(1, Vector2.zero);
            yield return WaitFrames(2);
            bool enteredHurt = brain.CurrentState == EnemyState.Hurt;
            Check("3.hurt.entered", enteredHurt, "state=" + brain.CurrentState);
            if (enteredHurt)
            {
                bool hurtAnim = false;
                bool hurtState = false;
                string firstState = "-";
                string clipList = "";
                float hurtElapsed = 0f;
                while (brain.CurrentState == EnemyState.Hurt && hurtElapsed < 2f)
                {
                    hurtAnim = hurtAnim || AnimatorPlaysClip(animator, "hurt");
                    AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
                    hurtState = hurtState || info.IsName("hurt");
                    if (firstState == "-")
                    {
                        firstState = "hash=" + info.fullPathHash + " len=" + info.length.ToString("0.000");
                        AnimatorClipInfo[] infos = animator.GetCurrentAnimatorClipInfo(0);
                        for (int i = 0; i < infos.Length; i++)
                        {
                            clipList += (infos[i].clip != null ? infos[i].clip.name : "null") + ",";
                        }
                    }
                    hurtElapsed += Time.deltaTime;
                    yield return null;
                }
                Check("3.hurt.duration", hurtElapsed >= 0.6f,
                    "hurtElapsed=" + hurtElapsed.ToString("0.00"));
                bool directTrigger = false;
                bool directPlay = false;
                string ctrlName = animator.runtimeAnimatorController != null ? animator.runtimeAnimatorController.name : "null";
                if (!hurtAnim && !hurtState)
                {
                    animator.SetTrigger("hurt");
                    yield return WaitFrames(2);
                    directTrigger = animator.GetCurrentAnimatorStateInfo(0).IsName("hurt")
                        || AnimatorPlaysClip(animator, "hurt");
                    if (!directTrigger)
                    {
                        animator.Play("hurt", 0, 0f);
                        yield return WaitFrames(2);
                        directPlay = animator.GetCurrentAnimatorStateInfo(0).IsName("hurt")
                            || AnimatorPlaysClip(animator, "hurt");
                    }
                }
                Check("3.hurt.anim", hurtAnim || hurtState,
                    "anim=" + hurtAnim + " state=" + hurtState
                    + " first=" + firstState + " clips=" + clipList
                    + " ctrl=" + ctrlName + " enabled=" + animator.isActiveAndEnabled
                    + " directTrigger=" + directTrigger + " directPlay=" + directPlay);
            }
            else
            {
                Check("3.hurt.duration", false, "hurt not entered");
                Check("3.hurt.anim", false, "hurt not entered");
            }

            UnityEngine.Object.Destroy(skeleton);
            yield return WaitFrames(2);
        }

        /// <summary>#9：普攻前两段弧形刀光内弧贴玩家、按判定半径缩放，第 3 击为直刺特效。</summary>
        private IEnumerator TestComboVfx()
        {
            _coord.CloseAll();
            FreezeAllEnemyBrains();
            if (_player != null && _player.Interactor != null)
            {
                _player.Interactor.CancelInteraction();
            }
            yield return WaitForLocomotion(2.5f);
            MovePlayer(new Vector2(-18f, 10f));
            yield return AimAt(Vector2.right, 6);
            yield return WaitForLocomotion(1.5f);

            PlayerCombat combat = _player != null ? _player.Combat : null;
            RotatingSlashEffect slash = combat != null ? F<RotatingSlashEffect>(combat, "slashEffect") : null;
            Check("9.combat", combat != null && combat.ComboLength == 3,
                "combat=" + (combat != null) + " length=" + (combat != null ? combat.ComboLength : -1));
            if (combat == null)
            {
                yield break;
            }

            bool[] slashSeen = new bool[2];
            float[] slashScaleX = new float[2];
            float[] slashDistance = new float[2];
            float[] slashSpan = new float[2];
            float[] slashPrevAngle = new float[2];
            bool[] slashHasPrev = new bool[2];
            bool thrustSeen = false;
            float thrustScaleX = 0f;
            float thrustAngle = 0f;
            int maxCombo = 0;
            bool attackAnim = false;

            float startTime = Time.time;
            int taps = 0;
            while (Time.time - startTime < 4.4f)
            {
                float elapsed = Time.time - startTime;
                if (taps == 0 && elapsed >= 0.05f)
                {
                    yield return TapMouseLeftAimed(Vector2.right);
                    taps = 1;
                    continue;
                }
                if (taps == 1 && elapsed >= 0.70f)
                {
                    yield return TapMouseLeftAimed(Vector2.right);
                    taps = 2;
                    continue;
                }
                if (taps == 2 && elapsed >= 1.15f)
                {
                    yield return TapMouseLeftAimed(Vector2.right);
                    taps = 3;
                    continue;
                }

                if (combat.IsAttacking)
                {
                    maxCombo = Mathf.Max(maxCombo, combat.ComboIndex);
                    attackAnim = attackAnim || AnimatorPlaysClip(_player.Animator, "ComboAtk");

                    if (slash != null && F<bool>(slash, "_playing"))
                    {
                        int index = Mathf.Clamp(combat.ComboIndex, 0, 1);
                        slashSeen[index] = true;
                        Vector3 slashPosition = slash.transform.position;
                        float distance = Vector2.Distance(
                            new Vector2(slashPosition.x, slashPosition.y),
                            new Vector2(_player.transform.position.x, _player.transform.position.y));
                        slashDistance[index] = Mathf.Max(slashDistance[index], distance);
                        slashScaleX[index] = slash.transform.localScale.x;
                        float angle = slash.transform.eulerAngles.z;
                        if (!slashHasPrev[index])
                        {
                            slashHasPrev[index] = true;
                            slashPrevAngle[index] = angle;
                        }
                        else
                        {
                            slashSpan[index] += Mathf.Abs(Mathf.DeltaAngle(slashPrevAngle[index], angle));
                            slashPrevAngle[index] = angle;
                        }
                    }

                    PlayerThrustEffect thrust = _player.GetComponentInChildren<PlayerThrustEffect>(true);
                    if (thrust != null && thrust.IsPlaying)
                    {
                        thrustSeen = true;
                        thrustScaleX = thrust.transform.localScale.x;
                        thrustAngle = thrust.transform.eulerAngles.z;
                    }
                }

                yield return null;
            }

            Check("9.combo.advanced", maxCombo >= 2, "maxCombo=" + maxCombo);
            Check("9.step1.slash", slashSeen[0], "seen=" + slashSeen[0]);
            Check("9.step2.slash", slashSeen[1], "seen=" + slashSeen[1]);
            Check("9.step3.thrust", thrustSeen, "seen=" + thrustSeen);
            Check("9.slash.reachScale",
                Mathf.Abs(slashScaleX[0] - 0.949f) <= 0.2f && Mathf.Abs(slashScaleX[1] - 1.139f) <= 0.25f,
                "scale0=" + slashScaleX[0].ToString("0.000") + " scale1=" + slashScaleX[1].ToString("0.000"));
            Check("9.slash.sweep",
                slashSpan[0] >= 15f && slashSpan[1] >= 15f,
                "sweep0=" + slashSpan[0].ToString("0.0")
                + " sweep1=" + slashSpan[1].ToString("0.0"));
            Check("9.slash.anchor",
                slashDistance[0] <= 0.75f && slashDistance[1] <= 0.8f,
                "dist0=" + slashDistance[0].ToString("0.00") + " dist1=" + slashDistance[1].ToString("0.00"));
            Check("9.thrust.shape",
                Mathf.Abs(thrustScaleX - 0.3125f) <= 0.1f && Mathf.Abs(Mathf.DeltaAngle(thrustAngle, 0f)) <= 8f,
                "scaleX=" + thrustScaleX.ToString("0.000") + " angle=" + thrustAngle.ToString("0.0"));
            Check("9.attack.anim", attackAnim, "anim=" + attackAnim);
        }

        private IEnumerator WaitForLocomotion(float timeout)
        {
            float elapsed = 0f;
            while (elapsed < timeout && _player != null
                   && _player.CurrentState != JoannaState.Idle
                   && _player.CurrentState != JoannaState.Move
                   && _player.CurrentState != JoannaState.Run)
            {
                elapsed += Time.deltaTime;
                yield return null;
            }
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

            // 先泵一次清掉上一轮残留状态；按下/抬起后各留一帧给 InputSystem 正常派发，
            // 再补一次 Update，保证失焦时事件也一定被消费（不能在队列后立刻 Update，
            // 否则 MonoBehaviour.Update 会错过同帧的 WasPressedThisFrame）。
            InputSystem.Update();
            InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState(key));
            yield return null;
            InputSystem.Update();
            yield return null;
            InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
            yield return null;
            InputSystem.Update();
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
