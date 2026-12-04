#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Text;
using Rouge.Battle.Blessing;
using Rouge.Battle.Encounter;
using Rouge.Battle.EnemySystem;
using Rouge.Battle.Player;
using Rouge.Battle.Run;
using Rouge.Battle.UI;
using Rouge.Core.Data;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Rouge.EditorTools
{
    /// <summary>
    /// task-65 验收探针启动器：菜单写一次性请求文件并进入 PlayMode，场景加载后拉起探针。
    /// 只用于本地验收，不参与构建（整个文件包在 UNITY_EDITOR 内）。
    /// </summary>
    public static class Task65PlayModeBootstrap
    {
        public const string RequestPath = "B:/Unity/task65_playtest_request.txt";
        public const string ScenePath = "Assets/Scenes/battle_test.unity";

        [MenuItem("Rouge/测试工具/Task-65 运行 PlayMode 验收（battle_test）", false, 2401)]
        public static void RequestRunFromMenu()
        {
            Scene active = SceneManager.GetActiveScene();
            if (!string.Equals(active.path, ScenePath, StringComparison.Ordinal))
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                {
                    Debug.LogWarning("[Task65Bootstrap] 已取消：当前场景有未保存修改。");
                    return;
                }

                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            try
            {
                File.WriteAllText(RequestPath, "menu " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            }
            catch (Exception exception)
            {
                Debug.LogError("[Task65Bootstrap] 无法写请求文件：" + exception.Message);
                return;
            }

            EditorApplication.isPlaying = true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Launch()
        {
            if (!File.Exists(RequestPath))
            {
                return;
            }

            try
            {
                File.Delete(RequestPath);
            }
            catch (Exception)
            {
                // 一次性消费失败不致命：探针结束会覆盖结果文件。
            }

            GameObject go = new GameObject("[Task65PlayModeProbe]");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<Task65PlayModeProbe>();
        }
    }

    /// <summary>
    /// task-65 验收：EventSystem / GraphicRaycaster 链路、鼠标点击赐福卡与全部拒绝、
    /// 赐福面板移动锁、污染区不再按秒增减双轴。
    /// </summary>
    public sealed class Task65PlayModeProbe : MonoBehaviour
    {
        public const string ResultPath = "B:/Unity/task65_playtest.txt";
        private const string SceneName = "battle_test";

        private readonly StringBuilder _out = new StringBuilder();
        private int _pass;
        private int _fail;
        private int _skip;

        private RunAxesController _axes;
        private JoannaPlayer _player;
        private PlayerMotor _motor;
        private BattlePlayerUIBridge _bridge;
        private BlessingRunState _blessing;
        private BattleBlessingCoordinator _coordinator;
        private BlessingPanelUI _panel;
        private BlessingTriggerZone _zone;
        private PollutionZone _pollution;
        private Keyboard _probeKeyboard;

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
            Debug.Log("[Task65Probe] " + (ok ? "PASS" : "FAIL") + " " + id + " :: " + detail);
        }

        private void Skip(string id, string reason)
        {
            _skip++;
            _out.AppendLine("SKIP | " + id + " | " + reason);
            Debug.Log("[Task65Probe] SKIP " + id + " :: " + reason);
        }

        private void Note(string id, string detail)
        {
            _out.AppendLine("INFO | " + id + " | " + detail);
            Debug.Log("[Task65Probe] INFO " + id + " :: " + detail);
        }

        private IEnumerator Start()
        {
            _out.AppendLine("# task-65 PlayMode probe " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            yield return null;
            yield return null;
            yield return Guarded(Run());
            _out.AppendLine("# SUMMARY pass=" + _pass + " fail=" + _fail + " skip=" + _skip);
            try
            {
                File.WriteAllText(ResultPath, _out.ToString(), Encoding.UTF8);
            }
            catch (Exception exception)
            {
                Debug.LogError("[Task65Probe] 无法写结果文件：" + exception.Message);
            }

            Debug.Log("[Task65Probe] DONE pass=" + _pass + " fail=" + _fail + " skip=" + _skip);
            yield return new WaitForSecondsRealtime(0.4f);
            Time.timeScale = 1f;
            EditorApplication.isPlaying = false;
        }

        private IEnumerator Guarded(IEnumerator routine)
        {
            while (true)
            {
                object current;
                try
                {
                    if (!routine.MoveNext())
                    {
                        yield break;
                    }

                    current = routine.Current;
                }
                catch (Exception exception)
                {
                    _fail++;
                    _out.AppendLine("FAIL | probe.exception | " + exception.GetType().Name + ": " + exception.Message
                                    + "\n" + exception.StackTrace);
                    Debug.LogError("[Task65Probe] EXCEPTION " + exception);
                    yield break;
                }

                yield return current;
            }
        }

        private IEnumerator Run()
        {
            Time.timeScale = 1f;
            Scene scene = SceneManager.GetActiveScene();
            Check("probe.scene", string.Equals(scene.name, SceneName, StringComparison.OrdinalIgnoreCase),
                "scene=" + scene.name);

            ResolveReferences();
            Check("probe.refs",
                _axes != null && _player != null && _motor != null && _bridge != null
                && _blessing != null && _coordinator != null && _panel != null && _zone != null,
                "axes=" + (_axes != null) + " player=" + (_player != null) + " motor=" + (_motor != null)
                + " bridge=" + (_bridge != null) + " state=" + (_blessing != null)
                + " coordinator=" + (_coordinator != null) + " panel=" + (_panel != null)
                + " zone=" + (_zone != null) + " pollution=" + (_pollution != null));

            CheckUiInputChain(scene);

            if (_axes == null || _player == null || _motor == null || _bridge == null
                || _blessing == null || _coordinator == null || _panel == null)
            {
                Note("probe.hint", "缺少 Phase 2.3 场景节点，跳过交互断言。");
                yield break;
            }

            _probeKeyboard = InputSystem.AddDevice<Keyboard>("Task65ProbeKeyboard");
            if (_probeKeyboard == null)
            {
                _probeKeyboard = Keyboard.current;
            }

            yield return RunPollutionCheck();
            yield return RunCardClickCheck();
            yield return RunRejectClickCheck();
            yield return RunDashCheck();
        }

        private void ResolveReferences()
        {
            _axes = RunAxesController.Active ?? FindObjectOfType<RunAxesController>();
            _player = FindObjectOfType<JoannaPlayer>();
            _motor = _player != null ? _player.Motor : FindObjectOfType<PlayerMotor>();
            _bridge = FindObjectOfType<BattlePlayerUIBridge>(true);
            _blessing = BlessingRunState.Active ?? FindObjectOfType<BlessingRunState>(true);
            _coordinator = BattleBlessingCoordinator.Active ?? FindObjectOfType<BattleBlessingCoordinator>(true);
            _panel = _coordinator != null && _coordinator.Panel != null
                ? _coordinator.Panel
                : FindObjectOfType<BlessingPanelUI>(true);
            _zone = FindObjectOfType<BlessingTriggerZone>(true);
            _pollution = FindObjectOfType<PollutionZone>(true);
        }

        private void CheckUiInputChain(Scene scene)
        {
            EventSystem[] systems = FindObjectsOfType<EventSystem>(true);
            int inScene = 0;
            EventSystem single = null;
            for (int i = 0; i < systems.Length; i++)
            {
                if (systems[i] != null && systems[i].gameObject.scene == scene)
                {
                    inScene++;
                    single = systems[i];
                }
            }

            bool moduleOk = single != null && single.GetComponent<InputSystemUIInputModule>() != null
                            && single.gameObject.activeInHierarchy && single.enabled;
            Check("ui.event_system_single", inScene == 1 && moduleOk,
                "count=" + inScene + " module=" + (single != null && single.GetComponent<InputSystemUIInputModule>() != null)
                + " active=" + (single != null && single.gameObject.activeInHierarchy)
                + " current=" + (EventSystem.current != null ? EventSystem.current.name : "<null>"));

            bool currentOk = EventSystem.current != null && EventSystem.current.gameObject.scene == scene;
            Check("ui.event_system_current", currentOk,
                "current=" + (EventSystem.current != null ? EventSystem.current.name : "<null>"));

            Canvas[] canvases = FindObjectsOfType<Canvas>(true);
            int missing = 0;
            int checkedCanvases = 0;
            for (int i = 0; i < canvases.Length; i++)
            {
                Canvas canvas = canvases[i];
                if (canvas == null || canvas.gameObject.scene != scene)
                {
                    continue;
                }

                checkedCanvases++;
                if (canvas.GetComponent<GraphicRaycaster>() == null)
                {
                    missing++;
                }
            }

            Check("ui.canvas_graphic_raycaster", checkedCanvases > 0 && missing == 0,
                "canvases=" + checkedCanvases + " missing=" + missing);
            Note("ui.event_system_info", "inputModule=" + (single != null ? single.GetComponent<BaseInputModule>() != null : false)
                 + " moduleType=" + (single != null && single.GetComponent<BaseInputModule>() != null
                     ? single.GetComponent<BaseInputModule>().GetType().Name : "<null>"));
        }

        /// <summary>污染区站 10 秒：腐化/理智与 tick 计数都必须完全不变。</summary>
        private IEnumerator RunPollutionCheck()
        {
            if (_pollution == null)
            {
                Skip("pollution.no_per_second_change", "场景内没有 PollutionZone");
                yield break;
            }

            Check("pollution.serialized_zero",
                _pollution.CorruptionPerTick == 0 && _pollution.SanityPerTick == 0,
                "corruptionPerTick=" + _pollution.CorruptionPerTick + " sanityPerTick=" + _pollution.SanityPerTick);

            // 关掉会主动改双轴或弹面板的旁路，保证 10 秒观察只反映污染区自身。
            // 注意：不要禁用 BattleBlessingCoordinator——它只在 Awake/Start 订阅事件，
            // 禁用后再启用不会重新订阅，会导致后续 RequestOffer 弹不出面板。
            _coordinator.Close();
            DisableIfPresent<CorruptionErosionDriver>();
            DisableIfPresent<SanityRevealDriver>();

            GameObject spawner = GameObject.Find("敌人生成器");
            if (spawner != null && spawner.activeSelf)
            {
                spawner.SetActive(false);
            }

            EnemyBrain[] enemies = FindObjectsOfType<EnemyBrain>(true);
            for (int i = 0; i < enemies.Length; i++)
            {
                if (enemies[i] != null)
                {
                    enemies[i].enabled = false;
                }
            }

            _axes.ResetToDefaults();
            TeleportPlayer(_pollution.transform.position);
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            yield return null;

            bool inside = _pollution.IsPlayerInside;
            int corruptionBefore = _axes.Corruption;
            int sanityBefore = _axes.Sanity;
            int ticksBefore = _pollution.TickCount;
            float elapsedBefore = _pollution.InsideElapsed;

            yield return new WaitForSecondsRealtime(10f);

            int corruptionAfter = _axes.Corruption;
            int sanityAfter = _axes.Sanity;
            int ticksAfter = _pollution.TickCount;
            float elapsedAfter = _pollution.InsideElapsed;
            bool ok = inside && corruptionAfter == corruptionBefore && sanityAfter == sanityBefore
                      && ticksAfter == ticksBefore;
            Check("pollution.no_per_second_change", ok,
                "inside=" + inside + " corruption " + corruptionBefore + "→" + corruptionAfter
                + " sanity " + sanityBefore + "→" + sanityAfter
                + " ticks " + ticksBefore + "→" + ticksAfter
                + " elapsed " + elapsedBefore.ToString("F2") + "→" + elapsedAfter.ToString("F2"));
        }

        /// <summary>进赐福区 → 射线命中卡片 → 鼠标点击 → 面板关闭、赐福生效、移动恢复。</summary>
        private IEnumerator RunCardClickCheck()
        {
            BeginBlessingRun(20231201);
            string via = "zone";
            bool triggered = false;
            if (_zone != null)
            {
                _zone.ResetZone();
                _zone.gameObject.SetActive(true);
                Collider2D zoneCollider = _zone.GetComponent<Collider2D>();
                if (zoneCollider != null)
                {
                    zoneCollider.enabled = true;
                }

                TeleportPlayer(_zone.transform.position + new Vector3(0f, 18f, 0f));
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
                TeleportPlayer(_zone.transform.position);
                for (int i = 0; i < 40 && !_blessing.HasPendingOffer; i++)
                {
                    yield return new WaitForFixedUpdate();
                }

                triggered = _blessing.HasPendingOffer;
            }

            if (!triggered)
            {
                via = "requestOffer";
                _blessing.RequestOffer(_zone != null ? _zone.SegmentIndex : 1, out _);
            }

            yield return null;
            yield return null;
            bool shown = _panel.IsShown && _panel.OptionCount == 3;
            Check("bless.offer_presented", shown,
                "via=" + via + " triggered=" + triggered + " hasOffer=" + _blessing.HasPendingOffer
                + " shown=" + _panel.IsShown + " options=" + _panel.OptionCount);
            if (!shown)
            {
                yield break;
            }

            bool locked = _bridge.IsPlayerSuspended && _motor.IsMovementLocked && _player.enabled;
            Check("bless.movement_lock", locked,
                "suspended=" + _bridge.IsPlayerSuspended + " motorLocked=" + _motor.IsMovementLocked
                + " playerEnabled=" + _player.enabled + "（赐福模态只锁速度，角色保持启用）");

            // 面板打开时按住 D 一秒，位移必须为 0。
            Vector3 before = _player.transform.position;
            PressD();
            yield return new WaitForSecondsRealtime(1f);
            ReleaseKeys();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            float lockedDelta = Vector2.Distance(before, _player.transform.position);
            Check("bless.locked_move_zero", lockedDelta <= 0.01f,
                "delta=" + lockedDelta.ToString("F4") + " motorLocked=" + _motor.IsMovementLocked
                + " bodyVel=" + (_player.GetComponent<Rigidbody2D>() != null
                    ? _player.GetComponent<Rigidbody2D>().velocity.ToString("F3") : "n/a"));

            Button card = GetCardButton(0);
            if (card == null)
            {
                Skip("click.card0", "没有第 1 张卡的 Button");
                yield break;
            }

            PointerEventData pointer = BuildPointerAt(card);
            var hits = new System.Collections.Generic.List<RaycastResult>();
            EventSystem.current.RaycastAll(pointer, hits);
            int cardHitIndex = FindHitIndex(hits, card.gameObject);
            bool hitOk = hits.Count > 0 && cardHitIndex == 0;
            Check("click.raycast_hits_card", hitOk,
                "hits=" + hits.Count + " first=" + (hits.Count > 0 ? hits[0].gameObject.name : "<none>")
                + " cardIndex=" + cardHitIndex + " screen=" + pointer.position);

            int acceptedBefore = _blessing.Accepted.Count;
            ExecuteEvents.Execute(card.gameObject, pointer, ExecuteEvents.pointerClickHandler);
            yield return null;
            yield return null;

            bool closed = !_panel.IsShown && !_blessing.HasPendingOffer;
            bool applied = _blessing.Accepted.Count == acceptedBefore + 1;
            bool unlocked = !_bridge.IsPlayerSuspended && !_motor.IsMovementLocked && _player.enabled;
            Check("click.card0_result", closed && applied && unlocked,
                "closed=" + closed + " accepted " + acceptedBefore + "→" + _blessing.Accepted.Count
                + " suspended=" + _bridge.IsPlayerSuspended + " motorLocked=" + _motor.IsMovementLocked
                + " playerEnabled=" + _player.enabled);

            yield return RunMovementRestoredCheck("click.movement_restored");
        }

        /// <summary>进另一区 → 射线命中「全部拒绝」→ 点击关闭、移动恢复。</summary>
        private IEnumerator RunRejectClickCheck()
        {
            BeginBlessingRun(20231202);
            bool offered = _blessing.RequestOffer(_zone != null ? _zone.SegmentIndex : 2, out string reason);
            yield return null;
            yield return null;
            bool shown = offered && _panel.IsShown && _panel.OptionCount == 3;
            Check("bless.reject_presented", shown,
                "offered=" + offered + " reason=" + reason + " shown=" + _panel.IsShown
                + " options=" + _panel.OptionCount);
            if (!shown)
            {
                yield break;
            }

            Button reject = GetRejectButton();
            if (reject == null)
            {
                Skip("click.reject", "没有「全部拒绝」按钮");
                yield break;
            }

            PointerEventData pointer = BuildPointerAt(reject);
            var hits = new System.Collections.Generic.List<RaycastResult>();
            EventSystem.current.RaycastAll(pointer, hits);
            int hitIndex = FindHitIndex(hits, reject.gameObject);
            Check("click.reject_raycast", hits.Count > 0 && hitIndex == 0,
                "hits=" + hits.Count + " first=" + (hits.Count > 0 ? hits[0].gameObject.name : "<none>")
                + " buttonIndex=" + hitIndex);

            int rejectedBefore = _blessing.RejectedIds.Count;
            ExecuteEvents.Execute(reject.gameObject, pointer, ExecuteEvents.pointerClickHandler);
            yield return null;
            yield return null;

            bool closed = !_panel.IsShown && !_blessing.HasPendingOffer;
            bool rejected = _blessing.RejectedIds.Count >= rejectedBefore + 3;
            bool unlocked = !_bridge.IsPlayerSuspended && !_motor.IsMovementLocked && _player.enabled;
            Check("click.reject_result", closed && rejected && unlocked,
                "closed=" + closed + " rejected " + rejectedBefore + "→" + _blessing.RejectedIds.Count
                + " suspended=" + _bridge.IsPlayerSuspended + " motorLocked=" + _motor.IsMovementLocked
                + " playerEnabled=" + _player.enabled);

            yield return RunMovementRestoredCheck("click.reject_movement_restored");
        }

        /// <summary>
        /// 冲刺语义验收：位移必须 = dashSpeed × 冲刺窗口。
        /// 用 8.5 与临时 4.0 两组实测证明「改检视器速度立即生效」，测完恢复 8.5。
        /// </summary>
        private IEnumerator RunDashCheck()
        {
            PlayerSkillController skills = _player.Skills;
            SkillDefinitionSO definition = skills != null ? skills.SkillE : null;
            if (skills == null || definition == null || _player.Aim == null)
            {
                Skip("dash.speed_based", "缺少 E 技能或瞄准组件");
                yield break;
            }

            Check("dash.asset_speed",
                Mathf.Abs(definition.DashSpeed - 8.5f) <= 0.01f
                && Mathf.Abs(definition.DashDistance - 2.8f) <= 0.01f,
                "dashSpeed=" + definition.DashSpeed.ToString("0.0")
                + " dashDistance=" + definition.DashDistance.ToString("0.0")
                + " window=[" + definition.DashStartNormalized.ToString("0.000000")
                + "," + definition.DashEndNormalized.ToString("0.000000") + ")");

            // 冲刺语义只验「速度 × 窗口」，方向固定为角色朝向，避免 PlayMode 里鼠标瞄准
            // 平滑/镜头跟随造成的方向抖动干扰位移测量；测完原样恢复。
            float originalSpeed = definition.dashSpeed;
            bool originalUsesAim = definition.dashUsesAimDirection;
            definition.dashUsesAimDirection = false;

            yield return MeasureEDash(skills, "dash.speed85_distance", 2.45f, 3.25f);

            definition.dashSpeed = 4f;
            yield return MeasureEDash(skills, "dash.speed4_distance", 1.05f, 1.65f);

            definition.dashSpeed = originalSpeed;
            definition.dashUsesAimDirection = originalUsesAim;

            Check("dash.asset_restored",
                Mathf.Abs(definition.DashSpeed - 8.5f) <= 0.01f && definition.DashUsesAimDirection,
                "dashSpeed=" + definition.DashSpeed.ToString("0.0")
                + " usesAim=" + definition.DashUsesAimDirection);
        }

        private IEnumerator MeasureEDash(PlayerSkillController skills, string id, float minDx, float maxDx)
        {
            SkillDefinitionSO definition = skills.SkillE;
            float windowStart = definition.DashStartNormalized;
            float windowEnd = definition.DashEndNormalized;

            skills.ResetCooldowns();
            TeleportPlayer(new Vector3(-18f, 10f, 0f));

            // 先按一下 D，确保视觉朝向朝右（dashUsesAimDirection=false 时方向取朝向）。
            PressD();
            yield return new WaitForSecondsRealtime(0.15f);
            ReleaseKeys();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();

            yield return AimRight(5);
            Vector3 start = _player.transform.position;

            InputSystem.QueueStateEvent(_probeKeyboard, new KeyboardState(Key.E));
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(_probeKeyboard, new KeyboardState());

            bool started = false;
            float wait = 0f;
            while (!started && wait < 1.2f)
            {
                AimRightOnce();
                wait += Time.deltaTime;
                started = skills.IsCasting;
                yield return null;
            }

            float preMove = 0f;
            float windowMove = 0f;
            float postMove = 0f;
            Vector3 previous = _player.transform.position;
            wait = 0f;
            while (skills.IsCasting && wait < 2.8f)
            {
                AimRightOnce();
                yield return null;
                wait += Time.deltaTime;
                Vector3 now = _player.transform.position;
                float moved = Vector2.Distance(now, previous);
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
                    }
                    else
                    {
                        postMove += moved;
                    }
                }

                previous = now;
            }

            float dx = _player.transform.position.x - start.x;
            float dy = _player.transform.position.y - start.y;
            bool ok = started
                      && dx >= minDx && dx <= maxDx
                      && Mathf.Abs(dy) <= 0.3f
                      && preMove <= 0.25f
                      && postMove <= 0.3f
                      && windowMove >= Mathf.Max(0.8f, dx - 0.4f);
            Check(id, ok,
                "dx=" + dx.ToString("0.000") + " dy=" + dy.ToString("0.000")
                + " expectedSpeed=" + definition.DashSpeed.ToString("0.0")
                + " preMove=" + preMove.ToString("0.00")
                + " windowMove=" + windowMove.ToString("0.00")
                + " postMove=" + postMove.ToString("0.00")
                + " casting=" + started);
        }

        private IEnumerator AimRight(int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                AimRightOnce();
                yield return null;
            }
        }

        private void AimRightOnce()
        {
            Mouse mouse = Mouse.current;
            Camera cam = Camera.main;
            if (mouse == null || cam == null || _player == null)
            {
                return;
            }

            Vector3 origin = _player.Aim != null && _player.Aim.AimOrigin != null
                ? _player.Aim.AimOrigin.position
                : _player.transform.position;
            Vector3 screen = cam.WorldToScreenPoint(origin + Vector3.right * 4f);
            InputSystem.QueueStateEvent(mouse, new MouseState { position = new Vector2(screen.x, screen.y) });
        }

        private IEnumerator RunMovementRestoredCheck(string id)
        {
            Vector3 before = _player.transform.position;
            PressD();
            yield return new WaitForSecondsRealtime(0.6f);
            float moved = Vector2.Distance(before, _player.transform.position);
            bool movingFlag = _motor.IsMoving;
            ReleaseKeys();
            yield return new WaitForFixedUpdate();
            bool ok = moved > 0.05f || movingFlag;
            Check(id, ok,
                "delta=" + moved.ToString("F3") + " motorMoving=" + movingFlag
                + " dPressed=" + (_probeKeyboard != null && _probeKeyboard.dKey.isPressed)
                + " playerEnabled=" + _player.enabled);
        }

        private void PressD()
        {
            if (_probeKeyboard != null)
            {
                InputSystem.QueueStateEvent(_probeKeyboard, new KeyboardState(Key.D));
            }
        }

        private void ReleaseKeys()
        {
            if (_probeKeyboard != null)
            {
                InputSystem.QueueStateEvent(_probeKeyboard, new KeyboardState());
            }
        }

        private void BeginBlessingRun(int seed)
        {
            if (_coordinator != null)
            {
                _coordinator.Close();
            }

            if (_blessing != null)
            {
                _blessing.ResetRunState();
                _blessing.SetRandomSeed(seed);
            }
        }

        private void TeleportPlayer(Vector3 position)
        {
            _player.transform.position = position;
            Rigidbody2D body = _player.GetComponent<Rigidbody2D>();
            if (body != null)
            {
                body.position = position;
                body.velocity = Vector2.zero;
            }

            Physics2D.SyncTransforms();
        }

        private void DisableIfPresent<T>() where T : Behaviour
        {
            T component = FindObjectOfType<T>();
            if (component != null)
            {
                component.enabled = false;
            }
        }

        private static PointerEventData BuildPointerAt(Button button)
        {
            RectTransform rect = button.transform as RectTransform;
            Vector3 world = rect != null
                ? rect.TransformPoint(rect.rect.center)
                : button.transform.position;
            Vector2 screen = RectTransformUtility.WorldToScreenPoint(null, world);
            return new PointerEventData(EventSystem.current)
            {
                position = screen,
                pressPosition = screen,
                button = PointerEventData.InputButton.Left,
                clickCount = 1,
                pointerId = -1,
                pointerCurrentRaycast = new RaycastResult()
            };
        }

        private static int FindHitIndex(System.Collections.Generic.List<RaycastResult> hits, GameObject target)
        {
            for (int i = 0; i < hits.Count; i++)
            {
                GameObject go = hits[i].gameObject;
                if (go == target || (go != null && go.transform.IsChildOf(target.transform)))
                {
                    return i;
                }
            }

            return -1;
        }

        private Button GetCardButton(int index)
        {
            FieldInfo field = typeof(BlessingPanelUI).GetField("cards", BindingFlags.Instance | BindingFlags.NonPublic);
            Array cards = field != null ? field.GetValue(_panel) as Array : null;
            if (cards == null || index < 0 || index >= cards.Length)
            {
                return null;
            }

            object card = cards.GetValue(index);
            if (card == null)
            {
                return null;
            }

            FieldInfo buttonField = card.GetType().GetField("button", BindingFlags.Instance | BindingFlags.Public);
            Button button = buttonField != null ? buttonField.GetValue(card) as Button : null;
            return button != null ? button : null;
        }

        private Button GetRejectButton()
        {
            FieldInfo field = typeof(BlessingPanelUI).GetField("rejectButton", BindingFlags.Instance | BindingFlags.NonPublic);
            return field != null ? field.GetValue(_panel) as Button : null;
        }
    }
}
#endif
