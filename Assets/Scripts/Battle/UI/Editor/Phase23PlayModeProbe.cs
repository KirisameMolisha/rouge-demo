#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Rouge.Battle.Blessing;
using Rouge.Battle.Build;
using Rouge.Battle.Combat;
using Rouge.Battle.Encounter;
using Rouge.Battle.Inventory;
using Rouge.Battle.Loot;
using Rouge.Battle.Player;
using Rouge.Battle.Run;
using Rouge.Battle.UI;
using Rouge.Core.Data;

namespace Rouge.EditorTools
{
    /// <summary>
    /// Phase 2.3 PlayMode 探针启动器（蓝图 §4.4 ③）。
    /// 菜单「Rouge/Phase 2.3/③ 运行 2.3 PlayMode 探针」写一次性请求文件并进入播放模式，
    /// 场景加载后由 RuntimeInitializeOnLoadMethod 拉起探针并自删请求文件（R4）。
    /// </summary>
    public static class Phase23PlayModeBootstrap
    {
        public const string RequestPath = "B:/Unity/Phase23_playtest_request.txt";

        [MenuItem("Rouge/Phase 2.3/③ 运行 2.3 PlayMode 探针", false, 2312)]
        public static void RequestRunFromMenu()
        {
            try
            {
                File.WriteAllText(RequestPath, "menu " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            }
            catch (Exception exception)
            {
                Debug.LogError("[Phase23Bootstrap] 无法写请求文件：" + exception.Message);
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

            GameObject go = new GameObject("[Phase23PlayModeProbe]");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<Phase23PlayModeProbe>();
        }
    }

    /// <summary>
    /// Phase 2.3 探针主体：覆盖蓝图 §6 中 A-20 ~ A-36（A-32/A-33 因用户 m03891 取消极危理智震荡而 SKIP），
    /// A-01 ~ A-19 属 Wave A/B 契约，待其合龙后由对应成员补齐（此处只打 SKIP 占位）。
    /// </summary>
    public sealed class Phase23PlayModeProbe : MonoBehaviour
    {
        public const string ResultPath = "B:/Unity/Phase23_playtest.txt";
        private const string SceneName = "battle";

        private readonly StringBuilder _out = new StringBuilder();
        private int _pass;
        private int _fail;
        private int _skip;

        private RunAxesController _axes;
        private CorruptionErosionDriver _driver;
        private SanityRevealDriver _sanity;
        private PlayerSkillController _skills;
        private JoannaPlayer _player;
        private Health _health;

        // Wave A（占格 Build）
        private PlayerInventory _bag;
        private InventoryModel _inventory;
        private PlayerMotor _motor;
        private PlayerCombat _combat;
        private PlayerStatAggregator _aggregator;
        private BuildCatalogSO _catalog;
        private int _buildFusedCount;
        private int _modifiersChangedCount;

        // Wave B（赐福三选一）
        private BlessingRunState _blessing;
        private BattleBlessingCoordinator _blessingCoordinator;
        private BlessingPanelUI _blessingPanel;
        private BlessingTriggerZone _blessingZone;
        private BattlePlayerUIBridge _bridge;
        private BlessingPoolSO _blessingPool;
        private int _blessingResolvedCount;
        private int _costRequestedTotal;
        private int _costRequestCount;

        private int _tierActivatedCount;
        private int _tier30Count;
        private int _tier60Count;
        private int _tier85Count;
        private int _sanityZeroCount;

        // ---------- 结果记录 ----------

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
            Debug.Log("[Phase23Probe] " + (ok ? "PASS" : "FAIL") + " " + id + " :: " + detail);
        }

        private void Skip(string id, string reason)
        {
            _skip++;
            _out.AppendLine("SKIP | " + id + " | " + reason);
            Debug.Log("[Phase23Probe] SKIP " + id + " :: " + reason);
        }

        private void Note(string id, string detail)
        {
            _out.AppendLine("INFO | " + id + " | " + detail);
            Debug.Log("[Phase23Probe] INFO " + id + " :: " + detail);
        }

        // ---------- 生命周期 ----------

        private IEnumerator Start()
        {
            _out.AppendLine("# Phase 2.3 PlayMode probe " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            yield return null;
            yield return null;
            yield return RunGuarded();
            _out.AppendLine("# SUMMARY pass=" + _pass + " fail=" + _fail + " skip=" + _skip);
            try
            {
                File.WriteAllText(ResultPath, _out.ToString(), Encoding.UTF8);
            }
            catch (Exception exception)
            {
                Debug.LogError("[Phase23Probe] 无法写结果文件：" + exception.Message);
            }

            Debug.Log("[Phase23Probe] DONE pass=" + _pass + " fail=" + _fail + " skip=" + _skip);
            yield return new WaitForSecondsRealtime(0.4f);
            Time.timeScale = 1f;
            EditorApplication.isPlaying = false;
        }

        private IEnumerator RunGuarded()
        {
            IEnumerator routine = Run();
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
                    _out.AppendLine("FAIL | probe.exception | " + exception.GetType().Name + ": " + exception.Message);
                    Debug.LogError("[Phase23Probe] EXCEPTION " + exception);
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
            Check("probe.axes", _axes != null, "axes=" + (_axes != null));
            Check("probe.driver", _driver != null, "driver=" + (_driver != null));
            Check("probe.sanityDriver", _sanity != null, "driver=" + (_sanity != null));
            Check("probe.skills", _skills != null, "skills=" + (_skills != null));
            Check("probe.build", _bag != null && _inventory != null && _catalog != null,
                "bag=" + (_bag != null) + " inventory=" + (_inventory != null) + " catalog=" + (_catalog != null));
            Check("probe.blessing", _blessing != null && _blessingCoordinator != null && _blessingPanel != null
                                    && _blessingZone != null && _blessingPool != null,
                "state=" + (_blessing != null) + " coordinator=" + (_blessingCoordinator != null)
                + " panel=" + (_blessingPanel != null) + " zone=" + (_blessingZone != null)
                + " pool=" + (_blessingPool != null));
            if (_axes == null || _driver == null || _sanity == null || _skills == null)
            {
                Note("probe.hint", "缺少 Phase 2.3 场景节点：请先执行「Rouge/Phase 2.3/② 构建 2.3 场景节点」");
                yield break;
            }

            PrepareDeterministicScene();
            yield return null;
            yield return new WaitForFixedUpdate();

            yield return RunBuildChecks();
            yield return RunBlessingChecks();
            yield return RunCorruptionTiers();
            yield return RunAffixData();
            yield return RunSkillCost();
            yield return RunSanityReveal();
            yield return RunIntegrity();
            yield return RunInsanityOutcome();
        }

        private void ResolveReferences()
        {
            _axes = FindObjectOfType<RunAxesController>();
            _driver = CorruptionErosionDriver.Active ?? FindObjectOfType<CorruptionErosionDriver>();
            _sanity = SanityRevealDriver.Active ?? FindObjectOfType<SanityRevealDriver>();
            _player = FindObjectOfType<JoannaPlayer>();
            _skills = _player != null ? _player.Skills : FindObjectOfType<PlayerSkillController>();
            _health = _player != null ? _player.Health : FindObjectOfType<Health>();

            _bag = _player != null ? _player.GetComponent<PlayerInventory>() : FindObjectOfType<PlayerInventory>();
            _inventory = _bag != null ? _bag.Inventory : null;
            _motor = _player != null ? _player.GetComponent<PlayerMotor>() : FindObjectOfType<PlayerMotor>();
            _combat = _player != null ? _player.GetComponent<PlayerCombat>() : FindObjectOfType<PlayerCombat>();
            _aggregator = PlayerStatAggregator.Active ?? FindObjectOfType<PlayerStatAggregator>(true);
            _catalog = AssetDatabase.LoadAssetAtPath<BuildCatalogSO>(Phase23SceneBuilder.BuildCatalogPath);

            _blessing = BlessingRunState.Active ?? FindObjectOfType<BlessingRunState>(true);
            _blessingCoordinator = BattleBlessingCoordinator.Active ?? FindObjectOfType<BattleBlessingCoordinator>(true);
            _blessingPanel = _blessingCoordinator != null && _blessingCoordinator.Panel != null
                ? _blessingCoordinator.Panel
                : FindObjectOfType<BlessingPanelUI>(true);
            _blessingZone = FindObjectOfType<BlessingTriggerZone>(true);
            _bridge = FindObjectOfType<BattlePlayerUIBridge>(true);
            _blessingPool = AssetDatabase.LoadAssetAtPath<BlessingPoolSO>(Phase23SceneBuilder.BlessingPoolPath);
        }

        /// <summary>关闭刷怪与血量干扰，保证腐化/理智数值只受探针驱动。</summary>
        private void PrepareDeterministicScene()
        {
            GameObject spawner = GameObject.Find("敌人生成器");
            if (spawner != null && spawner.activeSelf)
            {
                spawner.SetActive(false);
                Note("probe.spawnerDisabled", "已停用「敌人生成器」以保证数值确定性");
            }

            if (_health != null)
            {
                _health.SetMaxHp(9999, true);
                _health.ResetHealth();
            }

            _driver.ResetRunState();
            _driver.SetRandomSeed(20231130);
            _axes.ResetToDefaults();
            _driver.TierActivated += OnTierActivated;
            _axes.SanityReachedZero += OnSanityReachedZero;
            _sanity.RefreshNow(_axes.Sanity);
            _skills.CorruptionCostRequested += OnCostRequested;

            // Wave A/B：目录与事件接线（Awake 期内 Active 可能尚未赋值，这里统一兜底）。
            if (_catalog != null)
            {
                BuildCatalogSO.SetActive(_catalog);
                if (_bag != null)
                {
                    _bag.SetBuildCatalog(_catalog);
                }
            }

            if (_bag != null)
            {
                _bag.BuildFused += OnBuildFused;
            }

            if (_aggregator != null)
            {
                _aggregator.ModifiersChanged += OnModifiersChanged;
            }

            if (_blessing != null)
            {
                if (_blessing.Pool == null && _blessingPool != null)
                {
                    _blessing.Configure(_blessingPool, _axes);
                }

                _blessing.OfferResolved += OnBlessingResolved;
            }
        }

        private void OnBuildFused(ItemDefinitionSO from, ItemDefinitionSO to)
        {
            _buildFusedCount++;
        }

        private void OnModifiersChanged()
        {
            _modifiersChangedCount++;
        }

        private void OnCostRequested(int slot, int cost)
        {
            _costRequestCount++;
            _costRequestedTotal += cost;
        }
        private void OnBlessingResolved(BlessingDefinitionSO blessing)
        {
            _blessingResolvedCount++;
        }

        private void OnTierActivated(int tier)
        {
            _tierActivatedCount++;
            if (tier == 30)
            {
                _tier30Count++;
            }
            else if (tier == 60)
            {
                _tier60Count++;
            }
            else if (tier == 85)
            {
                _tier85Count++;
            }
        }

        private void OnSanityReachedZero()
        {
            _sanityZeroCount++;
        }

        // ---------- A-01 ~ A-10 占格 Build（Wave A） ----------

        private const string ItemIronGuardPath = "Assets/ScriptableObjects/Builds/Item_IronGuard.asset";
        private const string ItemIronGuardL2Path = "Assets/ScriptableObjects/Builds/Item_IronGuard_L2.asset";
        private const string ItemIronGuardL3Path = "Assets/ScriptableObjects/Builds/Item_IronGuard_L3.asset";
        private const string ItemHolyCharmPath = "Assets/ScriptableObjects/Items/Item_HolyCharm.asset";
        private const string ItemHolyCharmL3Path = "Assets/ScriptableObjects/Builds/Item_HolyCharm_L3.asset";
        private const string ItemHeavyRelicPath = "Assets/ScriptableObjects/Items/Item_HeavyRelic.asset";
        private const string ItemHealPotionPath = "Assets/ScriptableObjects/Items/Item_HealPotion.asset";
        private const string ItemGoldCoinPath = "Assets/ScriptableObjects/Items/Item_GoldCoin.asset";

        private static readonly string[] BuildCheckIds =
        {
            "build.pickup_applies",
            "build.drop_removes",
            "build.fuse_same_level",
            "build.fuse_fires_event",
            "build.fuse_at_max_level_no_fuse",
            "build.fuse_when_bag_full",
            "build.reject_when_bag_full_no_target",
            "build.drop_then_repick_keeps_level",
            "build.motor_speed_stack",
            "build.combat_damage_stack"
        };

        private static readonly string[] BlessingCheckIds =
        {
            "bless.offer_on_entry",
            "bless.reject_all_no_blacklist",
            "bless.accepted_not_reoffered",
            "bless.accept_applies_stats",
            "bless.evil_adds_corruption",
            "bless.sanity_band_weights",
            "bless.max_offers_per_run",
            "bless.panel_blocks_click",
            "bless.hotkey_when_player_disabled"
        };

        /// <summary>A-01 ~ A-10：占格 Build 全链路（拾取/丢弃/融合/满包/负重乘区/伤害乘区）。</summary>
        private IEnumerator RunBuildChecks()
        {
            if (_bag == null || _inventory == null || _catalog == null)
            {
                for (int i = 0; i < BuildCheckIds.Length; i++)
                {
                    Skip(BuildCheckIds[i], "Wave A 运行时引用缺失（请先执行「Rouge/Phase 2.3/② 构建 2.3 场景节点」）");
                }

                yield break;
            }

            ItemDefinitionSO ironL1 = LoadItem(ItemIronGuardPath);
            ItemDefinitionSO ironL2 = LoadItem(ItemIronGuardL2Path);
            ItemDefinitionSO ironL3 = LoadItem(ItemIronGuardL3Path);
            ItemDefinitionSO holyL1 = LoadItem(ItemHolyCharmPath);
            ItemDefinitionSO holyL3 = LoadItem(ItemHolyCharmL3Path);
            ItemDefinitionSO relic = LoadItem(ItemHeavyRelicPath);
            ItemDefinitionSO potion = LoadItem(ItemHealPotionPath);
            ItemDefinitionSO coin = LoadItem(ItemGoldCoinPath);
            if (ironL1 == null || ironL2 == null || ironL3 == null || holyL1 == null || holyL3 == null
                || relic == null || potion == null || coin == null)
            {
                for (int i = 0; i < BuildCheckIds.Length; i++)
                {
                    Skip(BuildCheckIds[i], "Build 相关物品资产缺失");
                }

                yield break;
            }

            // A-01 拾取生效
            ResetBag();
            yield return null;
            int slots0 = _inventory.UsedSlots;
            float weight0 = _inventory.CurrentTotalWeight;
            int accepted1 = _bag.TryCollect(ironL1, 1);
            yield return null;
            bool a01 = accepted1 == 1
                       && FindSlot(ironL1.Id) >= 0
                       && _inventory.UsedSlots == slots0 + 1
                       && Mathf.Abs(_inventory.CurrentTotalWeight - (weight0 + ironL1.Weight)) < 0.001f;
            Check("build.pickup_applies", a01,
                "accepted=" + accepted1 + " usedSlots=" + _inventory.UsedSlots
                + " weight=" + _inventory.CurrentTotalWeight.ToString("F2") + " expect=" + (weight0 + ironL1.Weight).ToString("F2"));

            // A-02 丢弃移除
            int slot1 = FindSlot(ironL1.Id);
            ItemDefinitionSO droppedItem = null;
            int droppedCount = 0;
            bool dropped1 = slot1 >= 0 && _inventory.TryDropFromSlot(slot1, out droppedItem, out droppedCount);
            yield return null;
            bool a02 = dropped1 && droppedItem == ironL1 && droppedCount == 1
                       && FindSlot(ironL1.Id) < 0
                       && Mathf.Abs(_inventory.CurrentTotalWeight - weight0) < 0.001f;
            Check("build.drop_removes", a02,
                "dropped=" + dropped1 + " count=" + droppedCount + " weight=" + _inventory.CurrentTotalWeight.ToString("F2"));

            // A-03 / A-04 同名同级二合一升阶并触发事件，仍占 1 格
            ResetBag();
            yield return null;
            _bag.TryCollect(ironL1, 1);
            yield return null;
            int slotsBefore3 = _inventory.UsedSlots;
            int accepted3 = _bag.TryCollect(ironL1, 1);
            yield return null;
            int l2Slot = FindSlot(ironL2.Id);
            bool a03 = accepted3 == 1 && l2Slot >= 0 && FindSlot(ironL1.Id) < 0
                       && slotsBefore3 == 1 && _inventory.UsedSlots == 1
                       && _inventory.GetSlot(l2Slot).Count == 1
                       && _inventory.GetSlot(l2Slot).Item != null
                       && _inventory.GetSlot(l2Slot).Item.SlotSize == 1;
            Check("build.fuse_same_level", a03,
                "accepted=" + accepted3 + " l2Slot=" + l2Slot + " usedSlots=" + _inventory.UsedSlots
                + " slotSize=" + (l2Slot >= 0 && _inventory.GetSlot(l2Slot).Item != null ? _inventory.GetSlot(l2Slot).Item.SlotSize : 0));
            Check("build.fuse_fires_event", _buildFusedCount == 1, "events=" + _buildFusedCount);

            // A-05 满级不融合
            ResetBag();
            yield return null;
            _bag.TryCollect(ironL3, 1);
            yield return null;
            int slotsBefore5 = _inventory.UsedSlots;
            ItemDefinitionSO fused5;
            bool fusedMax = _bag.TryFuseBuild(ironL3, out fused5);
            yield return null;
            bool a05 = !fusedMax && fused5 == null && _buildFusedCount == 0
                       && _inventory.UsedSlots == slotsBefore5 && FindSlot(ironL3.Id) >= 0;
            Check("build.fuse_at_max_level_no_fuse", a05,
                "fused=" + fusedMax + " out=" + (fused5 != null) + " events=" + _buildFusedCount);

            // A-06 / A-07 满包：可融合仍成功；无同级目标则拒收
            ResetBag();
            yield return null;
            FillBag(relic, ironL1, holyL1, coin);
            yield return null;
            bool bagFull = _inventory.FreeSlots == 0 && !_inventory.IsWeightCapped;
            int slotsBefore6 = _inventory.UsedSlots;
            int accepted6 = bagFull ? _bag.TryCollect(ironL1, 1) : -1;
            yield return null;
            bool a06 = bagFull && accepted6 == 1 && FindSlot(ironL2.Id) >= 0 && FindSlot(ironL1.Id) < 0
                       && _inventory.UsedSlots == slotsBefore6 && _inventory.FreeSlots == 0;
            Check("build.fuse_when_bag_full", a06,
                "bagFull=" + bagFull + " accepted=" + accepted6 + " l2=" + (FindSlot(ironL2.Id) >= 0)
                + " usedSlots=" + _inventory.UsedSlots + " weight=" + _inventory.CurrentTotalWeight.ToString("F2"));

            int slotsBefore7 = _inventory.UsedSlots;
            int accepted7 = _inventory.FreeSlots == 0 ? _bag.TryCollect(holyL3, 1) : -1;
            yield return null;
            bool a07 = _inventory.FreeSlots == 0 && accepted7 == 0
                       && _inventory.UsedSlots == slotsBefore7 && FindSlot(holyL3.Id) < 0;
            Check("build.reject_when_bag_full_no_target", a07,
                "freeSlots=" + _inventory.FreeSlots + " accepted=" + accepted7 + " usedSlots=" + _inventory.UsedSlots);

            // A-08 丢弃重拾保留等级
            int dropSlot8 = FindSlot(ironL2.Id);
            ItemDefinitionSO dropped8 = null;
            int droppedCount8 = 0;
            bool dropped8Ok = dropSlot8 >= 0 && _inventory.TryDropFromSlot(dropSlot8, out dropped8, out droppedCount8);
            yield return null;
            int accepted8 = dropped8Ok ? _bag.TryCollect(dropped8, droppedCount8) : 0;
            yield return null;
            int again8 = FindSlot(ironL2.Id);
            bool a08 = dropped8Ok && accepted8 > 0 && again8 >= 0
                       && _inventory.GetSlot(again8).Item == ironL2
                       && _inventory.GetSlot(again8).Item.BuildLevel == ironL2.BuildLevel;
            Check("build.drop_then_repick_keeps_level", a08,
                "dropped=" + dropped8Ok + " accepted=" + accepted8 + " level="
                + (again8 >= 0 && _inventory.GetSlot(again8).Item != null ? _inventory.GetSlot(again8).Item.BuildLevel : 0));

            // A-09 / A-10 负重乘区 + 伤害乘区（注册/注销纯增量）
            ResetBag();
            yield return null;
            yield return RunMotorSpeedCheck();
            yield return RunCombatDamageCheck();
        }

        /// <summary>A-09：负重移速乘区与 Build 移速乘区共存。</summary>
        private IEnumerator RunMotorSpeedCheck()
        {
            if (_aggregator == null || _motor == null)
            {
                Skip("build.motor_speed_stack", "PlayerStatAggregator / PlayerMotor 缺失");
                yield break;
            }

            float weightBefore = _motor.WeightSpeedMultiplier;
            float buildBefore = _motor.BuildSpeedMultiplier;
            float speedBefore = _motor.CurrentMoveSpeed;
            int sourcesBefore = _aggregator.SourceCount;
            object owner = new object();
            BuildStatModifier[] mods = { new BuildStatModifier(BuildStatKind.MoveSpeed, 0f, 0.2f) };
            _aggregator.RegisterSource(owner, mods);
            yield return null;
            float buildAfter = _motor.BuildSpeedMultiplier;
            float speedAfter = _motor.CurrentMoveSpeed;
            bool ok = Mathf.Abs(buildAfter - buildBefore * 1.2f) < 0.02f
                      && Mathf.Abs(_motor.WeightSpeedMultiplier - weightBefore) < 0.001f
                      && Mathf.Abs(speedAfter - speedBefore * 1.2f) < 0.06f
                      && _aggregator.SourceCount == sourcesBefore + 1;
            Check("build.motor_speed_stack", ok,
                "build " + buildBefore.ToString("F3") + "→" + buildAfter.ToString("F3")
                + " weight=" + _motor.WeightSpeedMultiplier.ToString("F3")
                + " speed " + speedBefore.ToString("F2") + "→" + speedAfter.ToString("F2"));
            _aggregator.UnregisterSource(owner);
            yield return null;
        }

        /// <summary>A-10：攻击伤害乘区生效且与聚合器统计一致。</summary>
        private IEnumerator RunCombatDamageCheck()
        {
            if (_aggregator == null || _combat == null)
            {
                Skip("build.combat_damage_stack", "PlayerStatAggregator / PlayerCombat 缺失");
                yield break;
            }

            float before = _combat.DamageMultiplier;
            int sourcesBefore = _aggregator.SourceCount;
            object owner = new object();
            BuildStatModifier[] mods = { new BuildStatModifier(BuildStatKind.AttackDamage, 0f, 0.25f) };
            _aggregator.RegisterSource(owner, mods);
            yield return null;
            float after = _combat.DamageMultiplier;
            bool ok = after > before + 0.01f
                      && Mathf.Abs(after - before * 1.25f) < 0.06f
                      && Mathf.Abs(_aggregator.AppliedAttackDamageMultiplier - after) < 0.001f
                      && _aggregator.SourceCount == sourcesBefore + 1;
            Check("build.combat_damage_stack", ok,
                "damage " + before.ToString("F3") + "→" + after.ToString("F3")
                + " applied=" + _aggregator.AppliedAttackDamageMultiplier.ToString("F3"));
            _aggregator.UnregisterSource(owner);
            yield return null;
        }

        // ---------- A-11 ~ A-19 赐福三选一（Wave B） ----------

        private IEnumerator RunBlessingChecks()
        {
            if (_blessing == null || _blessingCoordinator == null || _blessingPanel == null || _blessingPool == null)
            {
                for (int i = 0; i < BlessingCheckIds.Length; i++)
                {
                    Skip(BlessingCheckIds[i], "Wave B 运行时引用缺失（请先执行「Rouge/Phase 2.3/② 构建 2.3 场景节点」）");
                }

                yield break;
            }

            yield return RunBlessingZoneOfferCheck();
            yield return RunBlessingRejectAllCheck();
            yield return RunBlessingAcceptedCheck();
            yield return RunBlessingApplyCheck();
            yield return RunBlessingEvilCheck();
            CheckBlessingBands();
            yield return RunBlessingOfferLimitCheck();
            yield return RunBlessingModalCheck();
            yield return RunBlessingHotkeyCheck();
        }

        /// <summary>A-11：进区弹三选一（真走触发区；触发未命中时退化为 RequestOffer 并在 detail 标注）。</summary>
        private IEnumerator RunBlessingZoneOfferCheck()
        {
            BeginBlessingRun(20231130);
            string via = "zone";
            bool triggered = false;
            if (_blessingZone != null && _player != null)
            {
                _blessingZone.ResetZone();
                _blessingZone.gameObject.SetActive(true);
                Collider2D zoneCollider = _blessingZone.GetComponent<Collider2D>();
                if (zoneCollider != null)
                {
                    zoneCollider.enabled = true;
                }

                TeleportPlayer(_blessingZone.transform.position);
                for (int i = 0; i < 40 && !_blessing.HasPendingOffer; i++)
                {
                    yield return new WaitForFixedUpdate();
                }

                triggered = _blessing.HasPendingOffer;
            }

            if (!triggered)
            {
                via = "requestOffer";
                _blessing.RequestOffer(_blessingZone != null ? _blessingZone.SegmentIndex : 1, out _);
            }

            yield return null;
            bool shown = _blessingPanel.IsShown;
            int options = _blessingPanel.OptionCount;
            bool ok = triggered && _blessing.HasPendingOffer && shown && options == 3;
            Check("bless.offer_on_entry", ok,
                "via=" + via + " triggered=" + triggered + " hasOffer=" + _blessing.HasPendingOffer
                + " shown=" + shown + " options=" + options);
        }

        /// <summary>A-12：全部拒绝 → 关闭、本区域不补发、且不拉黑（换区域仍能出三卡）。</summary>
        private IEnumerator RunBlessingRejectAllCheck()
        {
            BeginBlessingRun(20231130);
            _blessing.RequestOffer(1, out _);
            yield return null;
            int rejectedBefore = _blessing.RejectedIds.Count;
            bool rejected = _blessingCoordinator.RejectAll();
            yield return null;
            bool closed = !_blessing.HasPendingOffer && !_blessingPanel.IsShown;
            int rejectedAfter = _blessing.RejectedIds.Count;
            int offersAfterReject = _blessing.OfferCount;

            // 同区域不补发：开出区外再回到触发区，不应再弹
            bool zoneQuiet = true;
            if (_blessingZone != null && _player != null)
            {
                TeleportPlayer(_blessingZone.transform.position + new Vector3(0f, 12f, 0f));
                for (int i = 0; i < 6; i++)
                {
                    yield return new WaitForFixedUpdate();
                }

                TeleportPlayer(_blessingZone.transform.position);
                for (int i = 0; i < 8; i++)
                {
                    yield return new WaitForFixedUpdate();
                }

                zoneQuiet = !_blessing.HasPendingOffer && _blessing.OfferCount == offersAfterReject;
            }

            // 不拉黑：换下一个区间仍能组出 3 卡
            bool otherSegment = _blessing.RequestOffer(2, out _);
            int otherOptions = otherSegment && _blessing.PendingOffer.Options != null ? _blessing.PendingOffer.Options.Length : 0;
            bool ok = rejected && closed
                      && rejectedAfter >= rejectedBefore + 3
                      && zoneQuiet && otherSegment && otherOptions == 3
                      && _blessing.Accepted.Count == 0;
            Check("bless.reject_all_no_blacklist", ok,
                "rejected=" + rejected + " closed=" + closed + " rejectedIds " + rejectedBefore + "→" + rejectedAfter
                + " zoneQuiet=" + zoneQuiet + " otherSegment=" + otherSegment + " options=" + otherOptions);
            _blessingCoordinator.RejectAll();
            yield return null;
        }

        /// <summary>A-13：选择生效且已选不再出现（真实池随机采样校验）。</summary>
        private IEnumerator RunBlessingAcceptedCheck()
        {
            BeginBlessingRun(20231130);
            bool offered = _blessing.RequestOffer(1, out _);
            yield return null;
            int resolvedBefore = _blessingResolvedCount;
            BlessingDefinitionSO chosen = offered && _blessing.PendingOffer.Options != null && _blessing.PendingOffer.Options.Length > 0
                ? _blessing.PendingOffer.Options[0]
                : null;
            bool accepted = offered && _blessingCoordinator.SelectOption(0);
            yield return null;
            bool applied = accepted && chosen != null && _blessing.Accepted.Count == 1
                           && _blessing.Accepted[0] == chosen && _blessingResolvedCount == resolvedBefore + 1;

            bool noRepeatInRun = true;
            bool offeredAgain = _blessing.RequestOffer(2, out _);
            if (offeredAgain && _blessing.PendingOffer.Options != null)
            {
                for (int i = 0; i < _blessing.PendingOffer.Options.Length; i++)
                {
                    BlessingDefinitionSO option = _blessing.PendingOffer.Options[i];
                    if (option != null && chosen != null && option.Id == chosen.Id)
                    {
                        noRepeatInRun = false;
                    }
                }
            }

            int samples = 0;
            bool noRepeatInPool = true;
            if (chosen != null)
            {
                for (int seed = 1; seed <= 20; seed++)
                {
                    List<BlessingDefinitionSO> results = new List<BlessingDefinitionSO>();
                    List<string> excluded = new List<string> { chosen.Id };
                    System.Random rng = new System.Random(seed * 7919);
                    string reason;
                    if (_blessingPool.TryBuildOffer(_blessing.CurrentSanity, excluded, rng, results, out reason))
                    {
                        samples++;
                        for (int i = 0; i < results.Count; i++)
                        {
                            if (results[i] != null && results[i].Id == chosen.Id)
                            {
                                noRepeatInPool = false;
                            }
                        }
                    }
                }
            }

            bool ok = applied && offeredAgain && noRepeatInRun && noRepeatInPool && samples >= 18;
            Check("bless.accepted_not_reoffered", ok,
                "accepted=" + accepted + " applied=" + applied + " chosen=" + (chosen != null ? chosen.Id : "<null>")
                + " nextOffer=" + offeredAgain + " inRunClean=" + noRepeatInRun
                + " samples=" + samples + " poolClean=" + noRepeatInPool);
            _blessingCoordinator.RejectAll();
            yield return null;
        }

        /// <summary>A-14：接受赐福后通过 PlayerStatAggregator 注册被动并生效。</summary>
        private IEnumerator RunBlessingApplyCheck()
        {
            if (_aggregator == null)
            {
                Skip("bless.accept_applies_stats", "PlayerStatAggregator 缺失");
                yield return null;
            if (_player != null)
            {
                // RunBlessingChecks 结束后恢复角色（模态/暂停测试可能留下禁用态）。
                _player.enabled = true;
            }

            yield break;
            }

            BeginBlessingRun(20231130);
            bool offered = _blessing.RequestOffer(1, out _);
            yield return null;
            int sourcesBefore = _aggregator.SourceCount;
            BlessingDefinitionSO picked = offered && _blessing.PendingOffer.Options != null && _blessing.PendingOffer.Options.Length > 0
                ? _blessing.PendingOffer.Options[0]
                : null;
            bool accepted = offered && _blessingCoordinator.SelectOption(0);
            yield return null;
            bool ok = accepted && picked != null && _aggregator.SourceCount == sourcesBefore + 1
                      && _modifiersChangedCount > 0;
            Check("bless.accept_applies_stats", ok,
                "accepted=" + accepted + " picked=" + (picked != null ? picked.Id : "<null>")
                + " sources " + sourcesBefore + "→" + _aggregator.SourceCount
                + " modifiersChanged=" + _modifiersChangedCount
                + " hpBonus=" + _aggregator.AppliedMaxHpBonus.ToString("F1"));
        }

        /// <summary>A-15：邪神赐福接受后按 corruptionGain 加腐化。</summary>
        private IEnumerator RunBlessingEvilCheck()
        {
            bool found = false;
            bool accepted = false;
            int gain = 0;
            int corruptionBefore = _axes != null ? _axes.Corruption : 0;
            for (int seed = 1; seed <= 40 && !accepted; seed++)
            {
                BeginBlessingRun(seed * 104729);
                if (!_blessing.RequestOffer(1, out _))
                {
                    continue;
                }

                yield return null;
                BlessingDefinitionSO[] options = _blessing.PendingOffer.Options;
                int evilIndex = -1;
                for (int i = 0; options != null && i < options.Length; i++)
                {
                    if (options[i] != null && options[i].IsEvilPantheon && options[i].CorruptionGain > 0)
                    {
                        evilIndex = i;
                        gain = options[i].CorruptionGain;
                        break;
                    }
                }

                if (evilIndex < 0)
                {
                    _blessingCoordinator.RejectAll();
                    yield return null;
                    continue;
                }

                found = true;
                corruptionBefore = _axes != null ? _axes.Corruption : 0;
                accepted = _blessingCoordinator.SelectOption(evilIndex);
                yield return null;
            }

            bool ok = found && accepted && corruptionBefore + gain <= 100 && _axes != null
                      && Mathf.Abs(_axes.Corruption - (corruptionBefore + gain)) <= 1;
            Check("bless.evil_adds_corruption", ok,
                "found=" + found + " accepted=" + accepted + " gain=" + gain
                + " corruption " + corruptionBefore + "→" + (_axes != null ? _axes.Corruption : -1));
        }

        /// <summary>A-16：理智三档权重真影响稀有度（高理智偏 Common、低理智偏 Epic）。</summary>
        private void CheckBlessingBands()
        {
            BlessingSanityBand high = _blessingPool.ResolveSanityBand(100f);
            BlessingSanityBand mid = _blessingPool.ResolveSanityBand(50f);
            BlessingSanityBand low = _blessingPool.ResolveSanityBand(10f);
            if (high.rarityWeights == null || mid.rarityWeights == null || low.rarityWeights == null)
            {
                Skip("bless.sanity_band_weights", "BlessingPool 缺少三档权重配置");
                return;
            }

            float highCommon = BandWeight(high, BlessingRarity.Common);
            float midCommon = BandWeight(mid, BlessingRarity.Common);
            float lowCommon = BandWeight(low, BlessingRarity.Common);
            float highEpic = BandWeight(high, BlessingRarity.Epic);
            float lowEpic = BandWeight(low, BlessingRarity.Epic);
            bool boundaries = _blessingPool.ResolveSanityBand(70f).displayName == high.displayName
                              && _blessingPool.ResolveSanityBand(69f).displayName == mid.displayName
                              && _blessingPool.ResolveSanityBand(35f).displayName == mid.displayName
                              && _blessingPool.ResolveSanityBand(34f).displayName == low.displayName;
            bool ok = boundaries
                      && Mathf.Abs(highCommon - 60f) < 0.01f && Mathf.Abs(midCommon - 45f) < 0.01f
                      && Mathf.Abs(lowCommon - 30f) < 0.01f
                      && Mathf.Abs(highEpic - 10f) < 0.01f && Mathf.Abs(lowEpic - 35f) < 0.01f
                      && highCommon > lowCommon && lowEpic > highEpic;
            Check("bless.sanity_band_weights", ok,
                "common " + highCommon + "/" + midCommon + "/" + lowCommon
                + " epic " + highEpic + "/" + BandWeight(mid, BlessingRarity.Epic) + "/" + lowEpic
                + " bands=" + high.displayName + "/" + mid.displayName + "/" + low.displayName
                + " boundaries=" + boundaries);
        }

        /// <summary>A-17：单局最多 3 次赐福。</summary>
        private IEnumerator RunBlessingOfferLimitCheck()
        {
            BeginBlessingRun(20231130);
            int ok3 = 0;
            for (int i = 0; i < 3; i++)
            {
                if (_blessing.RequestOffer(1, out _))
                {
                    ok3++;
                    _blessingCoordinator.RejectAll();
                    yield return null;
                }
            }

            string reason4;
            bool fourth = _blessing.RequestOffer(1, out reason4);
            yield return null;
            bool ok = ok3 == 3 && !fourth && _blessing.OfferCount == 3 && _blessing.MaxOffersPerRun == 3;
            Check("bless.max_offers_per_run", ok,
                "ok3=" + ok3 + " fourth=" + fourth + " offers=" + _blessing.OfferCount
                + " max=" + _blessing.MaxOffersPerRun + " reason=" + reason4);
        }

        /// <summary>A-18：面板显示即进入模态（拦截点击/挂起玩家），关闭后恢复。</summary>
        private IEnumerator RunBlessingModalCheck()
        {
            BeginBlessingRun(20231130);
            bool offered = _blessing.RequestOffer(1, out _);
            yield return null;
            bool modal = offered && _blessingCoordinator.IsModalOpen && _blessingPanel.IsShown;
            bool suspended = _bridge == null || _bridge.IsPlayerSuspended;
            bool threeCards = _blessingPanel.OptionCount == 3;
            _blessingCoordinator.RejectAll();
            yield return null;
            bool closed = !_blessingCoordinator.IsModalOpen && !_blessingPanel.IsShown;
            bool ok = offered && modal && suspended && threeCards && closed;
            Check("bless.panel_blocks_click", ok,
                "offered=" + offered + " modal=" + modal + " suspended=" + suspended
                + " options=" + _blessingPanel.OptionCount + " closed=" + closed);
        }

        /// <summary>
        /// A-19：玩家副本被禁用时，桥接的赐福轮询仍可用。
        /// 真实按键无法在 PlayMode 探针内注入，因此校验桥接轮询方法存在且 pollBlessingHotkeys=true，
        /// 并在 JoannaPlayer.enabled=false 下调用该方法与协调器选择路径，确认不抛异常且能选中。
        /// </summary>
        private IEnumerator RunBlessingHotkeyCheck()
        {
            System.Reflection.MethodInfo handle = typeof(BattlePlayerUIBridge).GetMethod(
                "HandleBlessingHotkey",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            System.Reflection.FieldInfo pollField = typeof(BattlePlayerUIBridge).GetField(
                "pollBlessingHotkeys",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            bool wiring = handle != null && pollField != null;
            bool pollEnabled = false;
            if (wiring && _bridge != null)
            {
                object value = pollField.GetValue(_bridge);
                pollEnabled = value is bool && (bool)value;
            }

            BeginBlessingRun(20231130);
            bool offered = _blessing.RequestOffer(1, out _);
            yield return null;
            bool wasEnabled = _player != null && _player.enabled;
            if (_player != null)
            {
                _player.enabled = false;
            }

            bool invoked = false;
            if (wiring && _bridge != null)
            {
                try
                {
                    handle.Invoke(_bridge, null);
                    invoked = true;
                }
                catch (Exception ex)
                {
                    Note("bless.hotkey.invoke", ex.GetType().Name + ": " + ex.Message);
                }
            }

            bool selected = offered && _blessingCoordinator.SelectOption(0);
            yield return null;
            if (_player != null)
            {
                _player.enabled = wasEnabled;
            }

            bool ok = wiring && pollEnabled && offered && invoked && selected && _blessing.Accepted.Count == 1;
            Check("bless.hotkey_when_player_disabled", ok,
                "wiring=" + wiring + " poll=" + pollEnabled + " invokedWhileDisabled=" + invoked
                + " selected=" + selected + "（真实按键无法注入，改验桥接轮询方法与禁用玩家后的选择路径）");
        }

        // ---------- A-20 ~ A-24 腐化三档 ----------

        private IEnumerator RunCorruptionTiers()
        {
            _driver.ResetRunState();
            _axes.ResetToDefaults();
            yield return null;

            SetCorruption(29);
            Check("corrupt.no_tier_at_29", _driver.FiredTiers.Count == 0 && _driver.ErodedSlotCount == 0,
                "fired=" + _driver.FiredTiers.Count + " eroded=" + _driver.ErodedSlotCount);

            SetCorruption(31);
            yield return null;
            bool oneSlot = _driver.ErodedSlotCount == 1;
            bool oneEroded = _driver.HasSlotErosion(0) ^ _driver.HasSlotErosion(1);
            bool qOrE = _driver.GetSlotErosion(0).IsActive || _driver.GetSlotErosion(1).IsActive;
            Check("corrupt.tier30_erodes_one_slot",
                _driver.HasFiredTier(30) && oneSlot && oneEroded && qOrE && _tier30Count == 1,
                "fired30=" + _driver.HasFiredTier(30) + " eroded=" + _driver.ErodedSlotCount
                + " slotQ=" + _driver.HasSlotErosion(0) + " slotE=" + _driver.HasSlotErosion(1)
                + " events=" + _tier30Count);

            SetCorruption(59);
            Check("corrupt.no_tier_at_59", !_driver.HasFiredTier(60) && _driver.ErodedSlotCount == 1,
                "fired60=" + _driver.HasFiredTier(60) + " eroded=" + _driver.ErodedSlotCount);

            SetCorruption(61);
            yield return null;
            Check("corrupt.tier60_erodes_second",
                _driver.HasFiredTier(60) && _driver.ErodedSlotCount == 2
                && _driver.HasSlotErosion(0) && _driver.HasSlotErosion(1),
                "eroded=" + _driver.ErodedSlotCount + " slotQ=" + _driver.HasSlotErosion(0)
                + " slotE=" + _driver.HasSlotErosion(1) + " events=" + _tier60Count);

            // A-22：同一 scene load 内 59↔61 反复 5 次，TierActivated(60) 不再重复。
            bool stable = true;
            for (int i = 0; i < 5; i++)
            {
                SetCorruption(59);
                SetCorruption(61);
                yield return null;
                if (_tier60Count != 1 || !_driver.HasFiredTier(60))
                {
                    stable = false;
                    break;
                }
            }

            Check("corrupt.no_repeat_59_61", stable, "tier60Events=" + _tier60Count + " fired=" + _driver.FiredTiers.Count);

            // A-23 / A-24：84 → 86 弹三选一，选 0 生效，且不新增侵蚀槽。
            SetCorruption(84);
            int corruption = _axes.Corruption;
            Check("corrupt.no_mutation_at_84", !_driver.IsMutationPending && !_driver.HasFiredTier(85),
                "corruption=" + corruption + " pending=" + _driver.IsMutationPending);

            SetCorruption(86);
            yield return null;
            AbyssMutationPanelUI panel = FindObjectOfType<AbyssMutationPanelUI>(true);
            bool pending = _driver.IsMutationPending;
            int optionCount = panel != null && panel.CurrentOptions != null ? panel.CurrentOptions.Count : 0;
            bool shown = panel != null && panel.IsShown;
            int appliedBefore = _driver.AppliedMutations.Count;
            bool selected = _driver.SelectMutationOption(0);
            yield return null;
            int appliedAfter = _driver.AppliedMutations.Count;

            Check("corrupt.tier85_mutation_offer",
                _driver.HasFiredTier(85) && pending && shown && optionCount == 3
                && selected && appliedAfter == appliedBefore + 1 && !_driver.IsMutationPending,
                "pending=" + pending + " shown=" + shown + " options=" + optionCount
                + " selected=" + selected + " applied=" + appliedAfter);

            Check("corrupt.tier85_no_new_slot", _driver.ErodedSlotCount == 2,
                "eroded=" + _driver.ErodedSlotCount);

            _driver.ResetRunState();
            _axes.ResetToDefaults();
            yield return null;
            _tierActivatedCount = 0;
            _tier30Count = 0;
            _tier60Count = 0;
            _tier85Count = 0;
        }

        // ---------- A-25 / A-27 词条数据 ----------

        private IEnumerator RunAffixData()
        {
            CorruptionAffixPoolSO pool = AssetDatabase.LoadAssetAtPath<CorruptionAffixPoolSO>(Phase23AssetBuilder.AffixPoolPath);
            SkillDefinitionSO holy = AssetDatabase.LoadAssetAtPath<SkillDefinitionSO>("Assets/ScriptableObjects/Skills/Skill_Q_HolySlash.asset");
            SkillDefinitionSO light = AssetDatabase.LoadAssetAtPath<SkillDefinitionSO>("Assets/ScriptableObjects/Skills/Skill_E_LightCut.asset");
            Check("corrupt.affix_assets", pool != null && pool.Count == 8 && holy != null && light != null,
                "pool=" + (pool != null ? pool.Count : -1) + " holy=" + (holy != null) + " light=" + (light != null));

            if (pool == null || holy == null || light == null)
            {
                Skip("corrupt.affix_tag_match", "词条池/技能资产缺失");
                Skip("corrupt.affix_data_driven", "词条池资产缺失");
                yield break;
            }

            bool tagOk = true;
            bool lightLeak = false;
            StringBuilder tagDetail = new StringBuilder();
            for (int i = 0; i < pool.Count; i++)
            {
                CorruptionAffixSO affix = pool.affixes[i];
                if (affix == null)
                {
                    tagOk = false;
                    continue;
                }

                bool expectHoly = string.IsNullOrEmpty(affix.requiredSkillTag) || holy.HasSkillTag(affix.requiredSkillTag);
                bool expectLight = string.IsNullOrEmpty(affix.requiredSkillTag) || light.HasSkillTag(affix.requiredSkillTag);
                if (affix.MatchesSkill(holy) != expectHoly || affix.MatchesSkill(light) != expectLight)
                {
                    tagOk = false;
                    tagDetail.Append(affix.id).Append(';');
                }

                if (affix.MatchesSkill(holy) && string.Equals(affix.requiredSkillTag, "light", StringComparison.Ordinal))
                {
                    lightLeak = true;
                }
            }

            Check("corrupt.affix_tag_match", tagOk && !lightLeak,
                "mismatch=" + (tagDetail.Length == 0 ? "none" : tagDetail.ToString()) + " lightLeak=" + lightLeak);

            // A-27：8 条数值与蓝图 §3.1 表一致。
            object[][] expected =
            {
                new object[] { "affix_heavy", "", 0.35f, 1.00f, 0f, 0f, 3 },
                new object[] { "affix_carving", "", 0f, 1.00f, 0.60f, 0f, 2 },
                new object[] { "affix_broad", "", 0f, 1.15f, 0f, 40f, 2 },
                new object[] { "affix_bloodpact", "", 0.50f, 1.00f, 0f, 0f, 6 },
                new object[] { "affix_afterimage", "slash", 0f, 0.75f, -0.30f, 0f, 3 },
                new object[] { "affix_sweep", "slash", -0.15f, 1.00f, 0f, 70f, 2 },
                new object[] { "affix_desecrate", "holy", 0.60f, 1.00f, 0f, -20f, 6 },
                new object[] { "affix_devourlight", "light", 0f, 0.60f, 0f, 0f, 4 },
            };

            int mismatches = 0;
            StringBuilder mismatchDetail = new StringBuilder();
            for (int i = 0; i < expected.Length; i++)
            {
                string id = (string)expected[i][0];
                CorruptionAffixSO affix = pool.GetById(id);
                bool ok = affix != null
                          && string.Equals(affix.requiredSkillTag, (string)expected[i][1], StringComparison.Ordinal)
                          && Mathf.Approximately(affix.damageMultiplierBonus, (float)expected[i][2])
                          && Mathf.Approximately(affix.cooldownMultiplier, (float)expected[i][3])
                          && Mathf.Approximately(affix.hitRangeBonus, (float)expected[i][4])
                          && Mathf.Approximately(affix.hitAngleBonus, (float)expected[i][5])
                          && affix.corruptionCost == (int)expected[i][6];
                if (!ok)
                {
                    mismatches++;
                    mismatchDetail.Append(id).Append(';');
                }
            }

            Check("corrupt.affix_data_driven", mismatches == 0,
                "mismatches=" + mismatches + (mismatches > 0 ? " ids=" + mismatchDetail : string.Empty));
            yield break;
        }

        // ---------- A-26 施放代价 ----------

        private IEnumerator RunSkillCost()
        {
            _driver.ResetRunState();
            _axes.ResetToDefaults();
            if (_player != null && !_player.enabled)
            {
                // 前面的模态/暂停测试可能把角色禁用，这里恢复，保证施法能被 Update 推进。
                _player.enabled = true;
            }

            List<PollutionZone> pausedZones = PausePollutionZones();
            yield return null;

            SkillErosionModifier modifier = new SkillErosionModifier
            {
                affixId = "probe_cost",
                cooldownMultiplier = 1f,
                corruptionCost = 5,
                description = "探针：施放 +5 腐化",
            };
            _skills.ApplySlotErosion(0, modifier);
            int appliedCost = _skills.GetSlotErosion(0).corruptionCost;
            _costRequestCount = 0;
            _costRequestedTotal = 0;
            int before = _axes.Corruption;
            bool began = _skills.TryBeginCast(0);
            if (!began)
            {
                Skip("corrupt.cost_applied", "槽位 Q 尚未就绪（cooldown/正在施法），无法驱动施放");
                _skills.ClearSlotErosion(0);
                ResumePollutionZones(pausedZones);
                yield break;
            }

            // 探针直接驱动 TickCast（命中帧有 _hitResolved 保护，不会重复结算），确保施法一定走完。
            float elapsed = 0f;
            while (_skills.IsCasting && elapsed < 3f)
            {
                _skills.TickCast(Time.deltaTime);
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }

            int delta = _axes.Corruption - before;
            Check("corrupt.cost_applied", delta == appliedCost && appliedCost == 5 && _costRequestedTotal == 5,
                "before=" + before + " after=" + _axes.Corruption + " delta=" + delta
                + " appliedCost=" + appliedCost + " requested=" + _costRequestedTotal + "x" + _costRequestCount
                + " casting=" + _skills.IsCasting + " timeScale=" + Time.timeScale.ToString("0.00")
                + " castSeconds=" + elapsed.ToString("0.00"));
            _skills.ClearSlotErosion(0);
            _driver.ResetRunState();
            _axes.ResetToDefaults();
            ResumePollutionZones(pausedZones);
            yield return null;
        }

        // ---------- A-28 ~ A-31 理智显隐 ----------

        private IEnumerator RunSanityReveal()
        {
            LootContainer hidden = FindHiddenContainer();
            if (hidden == null)
            {
                Skip("sanity.reveal_below_60", "场景内没有隐藏容器实例（需先执行 Phase 2.3 场景构建）");
                Skip("sanity.hide_above_60", "同上");
                Skip("sanity.no_memory", "同上");
                Skip("sanity.interact_cancel_on_recover", "同上");
                yield break;
            }

            LootContainerConfigSO config = hidden.Config;
            bool gated = config != null && config.RequireSanityForInteraction;
            Note("sanity.hiddenContainer", "id=" + hidden.ContainerId + " type=" + hidden.Type
                + " config=" + (config != null ? config.name : "null") + " gated=" + gated
                + " threshold=" + (config != null ? config.SanityRevealThreshold : -1f));
            if (!gated)
            {
                Skip("sanity.reveal_below_60", "隐藏容器配置未接入理智门槛（requireSanityForInteraction=false）");
                Skip("sanity.hide_above_60", "同上");
                Skip("sanity.no_memory", "同上");
                Skip("sanity.interact_cancel_on_recover", "同上");
                yield break;
            }

            _sanity.RefreshNow(59);
            yield return null;
            Check("sanity.reveal_below_60", hidden.IsRevealed && hidden.CanInteract,
                "sanity=59 revealed=" + hidden.IsRevealed + " canInteract=" + hidden.CanInteract);

            _sanity.RefreshNow(61);
            yield return null;
            Check("sanity.hide_above_60", !hidden.IsRevealed && !hidden.CanInteract,
                "sanity=61 revealed=" + hidden.IsRevealed + " canInteract=" + hidden.CanInteract);

            bool memoryOk = true;
            for (int i = 0; i < 3; i++)
            {
                _sanity.RefreshNow(59);
                bool visible = hidden.IsRevealed && hidden.CanInteract;
                _sanity.RefreshNow(61);
                bool invisible = !hidden.IsRevealed && !hidden.CanInteract;
                if (!visible || !invisible)
                {
                    memoryOk = false;
                    break;
                }

                yield return null;
            }

            Check("sanity.no_memory", memoryOk, "59↔61 往返 3 次显隐一致");

            // A-31：读条中理智回升 → 读条被打断。
            _sanity.RefreshNow(59);
            yield return null;
            bool began = hidden.BeginInteract(_player != null ? _player.gameObject : gameObject);
            bool interactingAfterBegin = hidden.IsInteracting;
            _sanity.RefreshNow(61);
            yield return null;
            bool interrupted = !hidden.IsInteracting;
            hidden.CancelInteract();
            Check("sanity.interact_cancel_on_recover", began && interactingAfterBegin && interrupted,
                "began=" + began + " interacting=" + interactingAfterBegin + " interrupted=" + interrupted);

            _sanity.RefreshNow(_axes.Sanity);
            yield break;
        }

        private LootContainer FindHiddenContainer()
        {
            IReadOnlyList<LootContainer> all = LootContainer.All;
            for (int i = 0; i < all.Count; i++)
            {
                LootContainer container = all[i];
                if (container == null || !container.gameObject.scene.IsValid())
                {
                    continue;
                }

                if (container.Type == ContainerType.Hidden && !container.IsOpened && !container.IsDestroyed)
                {
                    return container;
                }
            }

            return null;
        }

        // ---------- A-32 / A-33（取消）、A-35 / A-36 ----------

        private IEnumerator RunIntegrity()
        {
            Skip("sanity.shock_zone", "用户 m03891 取消极危理智震荡（ExtremeSanityShockService），仅 GDD 保留文字");
            Skip("sanity.shock_hurt_throttled", "同上");

            // A-35：画布形态未被破坏。
            int rootCanvases = 0;
            int eventSystems = 0;
            GameObject[] roots = SceneManager.GetActiveScene().GetRootGameObjects();
            GameObject outcomeCanvas = null;
            GameObject mainCanvas = null;
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i].GetComponent<Canvas>() != null)
                {
                    rootCanvases++;
                    if (roots[i].name == T5SceneBuilder.CanvasName)
                    {
                        mainCanvas = roots[i];
                    }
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

            Transform outcomeLayer = outcomeCanvas != null ? outcomeCanvas.transform.Find("结算层容器") : null;
            RunOutcomePanelUI outcomePanel = FindObjectOfType<RunOutcomePanelUI>(true);
            bool outcomeMaskOk = outcomePanel != null && outcomePanel.BackdropMask != null && !outcomePanel.IsBackdropBlocking;
            Check("ui.canvas_count_unchanged",
                rootCanvases == 2 && eventSystems == 1 && mainCanvas != null
                && outcomeCanvas != null && outcomeLayer != null && !outcomeLayer.gameObject.activeSelf
                && outcomeMaskOk,
                "rootCanvases=" + rootCanvases + " eventsystems=" + eventSystems + " mainCanvas=" + (mainCanvas != null)
                + " outcomeActive=" + (outcomeCanvas != null && outcomeCanvas.activeSelf)
                + " layerCollapsed=" + (outcomeLayer != null && !outcomeLayer.gameObject.activeSelf)
                + " maskPassThrough=" + outcomeMaskOk);

            // A-35 补充：2.3 的 UI 必须挂在主画布内，且位于 LayerOverlay 之后。
            Transform layerOverlay = mainCanvas != null ? mainCanvas.transform.Find(BattleOverlayBuilder.LayerOverlayName) : null;
            Transform panelNode = mainCanvas != null ? mainCanvas.transform.Find(Phase23SceneBuilder.PanelNodeName) : null;
            Transform toastNode = mainCanvas != null ? mainCanvas.transform.Find(Phase23SceneBuilder.ToastNodeName) : null;
            int overlayIndex = layerOverlay != null ? layerOverlay.GetSiblingIndex() : -1;
            int panelIndex = panelNode != null ? panelNode.GetSiblingIndex() : -1;
            int toastIndex = toastNode != null ? toastNode.GetSiblingIndex() : -1;
            Check("ui.phase23_underMainCanvas",
                panelNode != null && toastNode != null && overlayIndex >= 0
                && panelIndex > overlayIndex && toastIndex > overlayIndex,
                "overlay=" + overlayIndex + " panel=" + panelIndex + " toast=" + toastIndex);

            // A-36：节点唯一性（连续构建不增量的运行时侧校验）。
            int panelRoots = CountNamedRootObjects(Phase23SceneBuilder.PanelNodeName);
            int toastRoots = CountNamedRootObjects(Phase23SceneBuilder.ToastNodeName);
            int dataRoots = CountNamedRootObjects(Phase23SceneBuilder.RootDataName);
            Check("scene.idempotent_rebuild",
                panelRoots == 0 && toastRoots == 0 && dataRoots == 1
                && FindObjectsOfType<CorruptionErosionDriver>(true).Length == 1
                && FindObjectsOfType<SanityRevealDriver>(true).Length == 1
                && (panelNode != null) && (toastNode != null),
                "panelRoots=" + panelRoots + " toastRoots=" + toastRoots + " dataRoots=" + dataRoots
                + " drivers=" + FindObjectsOfType<CorruptionErosionDriver>(true).Length
                + " sanityDrivers=" + FindObjectsOfType<SanityRevealDriver>(true).Length);
            yield break;
        }

        private int CountNamedRootObjects(string name)
        {
            int count = 0;
            GameObject[] roots = SceneManager.GetActiveScene().GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                if (string.Equals(roots[i].name, name, StringComparison.Ordinal))
                {
                    count++;
                }
            }

            return count;
        }

        // ---------- A-34 疯狂 → 回归主菜单 ----------

        private IEnumerator RunInsanityOutcome()
        {
            RunOutcomePanelUI panel = FindObjectOfType<RunOutcomePanelUI>(true);
            RunOutcomeArbitrator arbitrator = RunOutcomeArbitrator.Active ?? FindObjectOfType<RunOutcomeArbitrator>();
            if (panel == null || arbitrator == null)
            {
                Skip("sanity.insane_triggers", "缺少 RunOutcomePanelUI / RunOutcomeArbitrator");
                yield break;
            }

            _axes.ResetToDefaults();
            yield return null;
            _axes.AddSanity(-100);
            float elapsed = 0f;
            while (elapsed < 2f && (_sanityZeroCount == 0 || !panel.IsShown))
            {
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }

            yield return new WaitForSecondsRealtime(0.2f);
            bool zeroOnce = _sanityZeroCount == 1;
            bool reportShown = panel.IsShown && panel.ShownReport != null;
            Check("sanity.insane_triggers", zeroOnce && reportShown,
                "sanityZeroEvents=" + _sanityZeroCount + " panelShown=" + panel.IsShown
                + " reason=" + (panel.ShownReport != null ? panel.ShownReport.Reason.ToString() : "null")
                + " waited=" + elapsed.ToString("0.00"));

            if (panel.IsShown)
            {
                panel.Hide();
            }

            Time.timeScale = 1f;
        }

        // ---------- Wave A / Wave B 辅助 ----------

        private static ItemDefinitionSO LoadItem(string path)
        {
            return AssetDatabase.LoadAssetAtPath<ItemDefinitionSO>(path);
        }

        /// <summary>把腐化精确推到目标值（探针用，避免历史残留导致跨档漂移）。</summary>
        private void SetCorruption(int target)
        {
            if (_axes == null)
            {
                return;
            }

            _axes.AddCorruption(target - _axes.Corruption);
        }
        private static List<PollutionZone> PausePollutionZones()
        {
            List<PollutionZone> paused = new List<PollutionZone>();
            IReadOnlyList<PollutionZone> zones = PollutionZone.ActiveZones;
            for (int i = 0; i < zones.Count; i++)
            {
                PollutionZone zone = zones[i];
                if (zone != null && zone.enabled)
                {
                    zone.enabled = false;
                    paused.Add(zone);
                }
            }

            return paused;
        }

        private static void ResumePollutionZones(List<PollutionZone> paused)
        {
            if (paused == null)
            {
                return;
            }

            for (int i = 0; i < paused.Count; i++)
            {
                if (paused[i] != null)
                {
                    paused[i].enabled = true;
                }
            }

            paused.Clear();
        }

        private void ResetBag()
        {
            if (_inventory != null)
            {
                _inventory.ClearAll();
            }

            _buildFusedCount = 0;
        }

        private int FindSlot(string itemId)
        {
            if (_inventory == null || string.IsNullOrEmpty(itemId))
            {
                return -1;
            }

            for (int i = 0; i < _inventory.Capacity; i++)
            {
                InventorySlotEntry entry = _inventory.GetSlot(i);
                if (entry != null && !entry.IsEmpty && entry.Item != null && entry.Item.Id == itemId)
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>按「2 格大件 + 2 件 1 格 Build + 7 枚单格金币 = 11 格 / 9.4 重量」把背包塞满（不超重、不触发融合）。</summary>
        private void FillBag(ItemDefinitionSO relic, ItemDefinitionSO buildL1, ItemDefinitionSO otherL1, ItemDefinitionSO coin)
        {
            // 用 ImportItems 精确落位：不能靠 TryCollect 逐件塞——同名同阶 Build 会被自动融合、金币会被堆叠，
            // 那样永远占不满 11 格（旧版 6 格时靠 2 格大件 + 4 件互不同类的小件才恰好塞满）。
            ItemDefinitionSO[] distinctive = { relic, buildL1, otherL1 };
            var records = new List<InventoryItemRecord>();
            int anchor = 0;
            for (int i = 0; i < distinctive.Length; i++)
            {
                ItemDefinitionSO item = distinctive[i];
                if (item == null || anchor + Mathf.Max(1, item.SlotSize) > _inventory.Capacity)
                {
                    continue;
                }

                records.Add(new InventoryItemRecord(item.Id, 1, anchor));
                anchor += Mathf.Max(1, item.SlotSize);
            }

            while (anchor < _inventory.Capacity && coin != null)
            {
                records.Add(new InventoryItemRecord(coin.Id, 1, anchor));
                anchor++;
            }

            string error;
            _inventory.ImportItems(records, id =>
            {
                if (relic != null && id == relic.Id)
                {
                    return relic;
                }

                if (buildL1 != null && id == buildL1.Id)
                {
                    return buildL1;
                }

                if (otherL1 != null && id == otherL1.Id)
                {
                    return otherL1;
                }

                return coin;
            }, out error);
        }

        private void TeleportPlayer(Vector3 position)
        {
            if (_player == null)
            {
                return;
            }

            _player.transform.position = position;
            Rigidbody2D body = _player.GetComponent<Rigidbody2D>();
            if (body != null)
            {
                body.position = position;
                body.velocity = Vector2.zero;
            }

            Physics2D.SyncTransforms();
        }

        private void BeginBlessingRun(int seed)
        {
            if (_blessingCoordinator != null)
            {
                _blessingCoordinator.Close();
            }

            if (_blessing != null)
            {
                _blessing.ResetRunState();
                _blessing.SetRandomSeed(seed);
            }

            _blessingResolvedCount = 0;
        }

        private static float BandWeight(BlessingSanityBand band, BlessingRarity rarity)
        {
            if (band.rarityWeights == null)
            {
                return 0f;
            }

            for (int i = 0; i < band.rarityWeights.Length; i++)
            {
                if (band.rarityWeights[i].rarity == rarity)
                {
                    return band.rarityWeights[i].weight;
                }
            }

            return 0f;
        }
    }
}
#endif