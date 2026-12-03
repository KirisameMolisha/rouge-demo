#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Rouge.Battle.Build;
using Rouge.Battle.EnemySystem;
using Rouge.Battle.Inventory;
using Rouge.Battle.Loot;
using Rouge.Battle.Player;
using Rouge.Battle.UI;
using Rouge.Core.Data;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Rouge.EditorTools
{
    /// <summary>
    /// task-66 验收探针启动器：菜单写一次性请求文件并进入 PlayMode，场景加载后拉起探针。
    /// 只用于本地验收，不参与构建（整个文件包在 UNITY_EDITOR 内）。
    /// </summary>
    public static class Task66PlayModeBootstrap
    {
        public const string RequestPath = "B:/Unity/task66_playtest_request.txt";
        public const string ScenePath = "Assets/Scenes/battle_test.unity";

        [MenuItem("Rouge/测试工具/Task-66 运行 PlayMode 验证（battle_test）", false, 2402)]
        public static void RequestRunFromMenu()
        {
            Scene active = SceneManager.GetActiveScene();
            if (!string.Equals(active.path, ScenePath, StringComparison.Ordinal))
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                {
                    Debug.LogWarning("[Task66Bootstrap] 已取消：当前场景有未保存修改。");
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
                Debug.LogError("[Task66Bootstrap] 无法写请求文件：" + exception.Message);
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

            GameObject go = new GameObject("[Task66PlayModeProbe]");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<Task66PlayModeProbe>();
        }
    }

    /// <summary>
    /// task-66 验收：从宝箱（搜刮面板）收取 Build 道具必须触发「同家族同级」自动融合升阶，
    /// 覆盖「点击单件」「全部收取」「整叠多件」三条真实 UI 链路，以及背包内拖拽不融合、满级不融合等反向约束。
    /// </summary>
    public sealed class Task66PlayModeProbe : MonoBehaviour
    {
        public const string ResultPath = "B:/Unity/task66_playtest.txt";

        private readonly StringBuilder _out = new StringBuilder();
        private int _pass;
        private int _fail;

        private JoannaPlayer _player;
        private PlayerInventory _bag;
        private InventoryModel _inv;
        private BattleLootUICoordinator _coord;
        private LootPanelUI _lootPanel;
        private InventoryGridView _grid;
        private PlayerStatAggregator _agg;

        private ItemDefinitionSO _charmL1;
        private ItemDefinitionSO _charmL2;
        private ItemDefinitionSO _charmL3;
        private ItemDefinitionSO _ironL1;
        private ItemDefinitionSO _gold;
        private ItemDefinitionSO _potion;
        private ItemDefinitionSO _relic;
        private BuildCatalogSO _catalog;

        private LootContainer _chest;

        private void Check(string id, bool ok, string detail)
        {
            if (ok) _pass++; else _fail++;
            _out.AppendLine((ok ? "PASS" : "FAIL") + " | " + id + " | " + detail);
            Debug.Log("[Task66Probe] " + (ok ? "PASS" : "FAIL") + " " + id + " :: " + detail);
        }

        private void Note(string id, string detail)
        {
            _out.AppendLine("INFO | " + id + " | " + detail);
            Debug.Log("[Task66Probe] INFO " + id + " :: " + detail);
        }

        private IEnumerator Start()
        {
            _out.AppendLine("# task-66 PlayMode probe " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            yield return null;
            yield return null;
            yield return RunGuarded();
            _out.AppendLine("# SUMMARY pass=" + _pass + " fail=" + _fail);
            try
            {
                File.WriteAllText(ResultPath, _out.ToString());
            }
            catch (Exception exception)
            {
                Debug.LogError("[Task66Probe] 写结果文件失败：" + exception.Message);
            }

            Debug.Log("[Task66Probe] DONE pass=" + _pass + " fail=" + _fail);
            yield return new WaitForSecondsRealtime(0.4f);
            EditorApplication.isPlaying = false;
        }

        private IEnumerator RunGuarded()
        {
            IEnumerator it = Run();
            while (true)
            {
                object cur;
                try
                {
                    if (!it.MoveNext()) break;
                    cur = it.Current;
                }
                catch (Exception ex)
                {
                    _fail++;
                    _out.AppendLine("FAIL | probe.exception | " + ex);
                    Debug.LogError("[Task66Probe] EXCEPTION " + ex);
                    break;
                }

                yield return cur;
            }
        }

        private IEnumerator Run()
        {
            // ── 0. 引用与清场 ────────────────────────────────────────────────
            _player = FindScene<JoannaPlayer>();
            _coord = FindScene<BattleLootUICoordinator>();
            if (_player == null || _coord == null)
            {
                Check("refs", false, "player=" + (_player != null) + " coord=" + (_coord != null));
                yield break;
            }

            _bag = _player.Inventory;
            _inv = _bag != null ? _bag.Inventory : null;
            _lootPanel = _coord.LootPanel;
            _grid = _coord.InventoryPanel != null ? _coord.InventoryPanel.Grid : null;
            _agg = FindScene<PlayerStatAggregator>();
            Check("refs", _bag != null && _inv != null && _lootPanel != null,
                "bag=" + (_bag != null) + " inv=" + (_inv != null) + " lootPanel=" + (_lootPanel != null) + " grid=" + (_grid != null) + " agg=" + (_agg != null));

            foreach (EnemySpawner s in UnityEngine.Object.FindObjectsOfType<EnemySpawner>(true))
            {
                if (s != null)
                {
                    s.SetRespawnEnabled(false);
                    s.enabled = false;
                }
            }

            foreach (EnemyBrain brain in UnityEngine.Object.FindObjectsOfType<EnemyBrain>(true))
            {
                if (brain != null) Destroy(brain.gameObject);
            }

            yield return null;
            yield return null;

            // ── 1. 资产 ──────────────────────────────────────────────────────
            _charmL1 = LoadAsset<ItemDefinitionSO>("Assets/ScriptableObjects/Items/Item_HolyCharm.asset");
            _charmL2 = LoadAsset<ItemDefinitionSO>("Assets/ScriptableObjects/Builds/Item_HolyCharm_L2.asset");
            _charmL3 = LoadAsset<ItemDefinitionSO>("Assets/ScriptableObjects/Builds/Item_HolyCharm_L3.asset");
            _ironL1 = LoadAsset<ItemDefinitionSO>("Assets/ScriptableObjects/Builds/Item_IronGuard.asset");
            _gold = LoadAsset<ItemDefinitionSO>("Assets/ScriptableObjects/Items/Item_GoldCoin.asset");
            _potion = LoadAsset<ItemDefinitionSO>("Assets/ScriptableObjects/Items/Item_HealPotion.asset");
            _relic = LoadAsset<ItemDefinitionSO>("Assets/ScriptableObjects/Items/Item_HeavyRelic.asset");
            _catalog = LoadAsset<BuildCatalogSO>("Assets/ScriptableObjects/Builds/BuildCatalog.asset");
            Check("assets", _charmL1 != null && _charmL2 != null && _charmL3 != null && _ironL1 != null
                && _gold != null && _potion != null && _relic != null && _catalog != null,
                "charm=" + (_charmL1 != null) + " l2=" + (_charmL2 != null) + " l3=" + (_charmL3 != null)
                + " iron=" + (_ironL1 != null) + " catalog=" + (_catalog != null)
                + " catalogBuilds=" + (_catalog != null ? _catalog.Builds.Count : -1));

            Transform chestsRoot = FindGO("宝箱容器组") != null ? FindGO("宝箱容器组").transform : null;
            Transform chestT = chestsRoot != null ? chestsRoot.Find("普通宝箱_左") : null;
            _chest = chestT != null ? chestT.GetComponent<LootContainer>() : null;
            Check("chest.found", _chest != null, "chest=" + (_chest != null));

            // ── 2. 关键诊断：融合链路的每一环是否接通 ─────────────────────────
            PlayerInventory resolved = PlayerInventory.FindFor(_inv);
            Note("diag.findFor", "PlayerInventory.FindFor(inventory) == bag ? " + (resolved == _bag)
                + " resolved=" + (resolved != null ? resolved.name : "null"));
            Note("diag.bagCatalog", "bag.BuildCatalog=" + (_bag.BuildCatalog != null ? _bag.BuildCatalog.name : "NULL"));
            Note("diag.lootPanelInventory", "lootPanel.InventoryService==inventory ? " + (_lootPanel.InventoryService == _inv)
                + " service=" + (_lootPanel.InventoryService != null ? _lootPanel.InventoryService.GetType().Name : "null"));
            Note("diag.gridInventory", "grid.InventoryService==inventory ? " + (_grid != null && _grid.InventoryService == _inv));
            Note("diag.catalogActive", "BuildCatalogSO.Active=" + (BuildCatalogSO.Active != null ? BuildCatalogSO.Active.name : "NULL"));
            Check("diag.chainWired", resolved == _bag && _bag.BuildCatalog != null && _lootPanel.InventoryService == _inv,
                "findFor=" + (resolved == _bag) + " catalog=" + (_bag.BuildCatalog != null) + " panelBound=" + (_lootPanel.InventoryService == _inv));

            // ── 3. 点击单件收取 → 融合（核心用例）───────────────────────────
            int fusedCount = 0;
            ItemDefinitionSO lastFrom = null;
            ItemDefinitionSO lastTo = null;
            Action<ItemDefinitionSO, ItemDefinitionSO> onFused = (from, to) =>
            {
                fusedCount++;
                lastFrom = from;
                lastTo = to;
            };
            _bag.BuildFused += onFused;

            _inv.ClearAll();
            yield return null;
            _bag.TryCollect(_charmL1, 1);
            yield return null;
            bool bagPrepared = _inv.UsedSlots == 1 && _inv.GetSlot(0) != null && _inv.GetSlot(0).Item == _charmL1;
            int hpBonusBefore = _agg != null ? _agg.AppliedMaxHpBonus : int.MinValue;

            yield return PrepareChest(new[] { new LootStack(_charmL1, 1) });
            Check("click.panelOpen", _lootPanel.IsOpen && _chest.IsOpened && _chest.StackCount == 1,
                "panel=" + _lootPanel.IsOpen + " opened=" + _chest.IsOpened + " stacks=" + _chest.StackCount
                + " source=" + (_lootPanel.Source != null ? _lootPanel.Source.Title : "null"));
            Check("click.bagPrepared", bagPrepared, "used=" + _inv.UsedSlots + " slot0=" + ItemName(_inv, 0));

            fusedCount = 0;
            LootEntryUI row = FirstRow();
            bool rowClicked = row != null;
            if (row != null)
            {
                row.OnPointerClick(new PointerEventData(EventSystem.current));
            }

            yield return null;
            yield return null;

            ItemDefinitionSO slot0AfterClick = _inv.GetSlot(0) != null ? _inv.GetSlot(0).Item : null;
            Check("click.rowClickFused", rowClicked && fusedCount == 1 && lastFrom == _charmL1 && lastTo == _charmL2,
                "row=" + rowClicked + " fused=" + fusedCount + " from=" + ItemName(lastFrom) + " to=" + ItemName(lastTo));
            Check("click.bagUpgraded", _inv.UsedSlots == 1 && slot0AfterClick == _charmL2,
                "used=" + _inv.UsedSlots + " slot0=" + ItemName(_inv, 0));
            Check("click.chestEmptied", _chest.StackCount == 0 && _chest.TotalItemCount == 0,
                "stacks=" + _chest.StackCount + " total=" + _chest.TotalItemCount);

            var lootMsg = F<UnityEngine.UI.Text>(_lootPanel, "messageText");
            var lootMsgTmp = F<TMPro.TextMeshProUGUI>(_lootPanel, "messageText");
            string msgText = lootMsgTmp != null ? lootMsgTmp.text : (lootMsg != null ? lootMsg.text : "null");
            Check("click.message", msgText != null
                && msgText.Contains(ConfigUITexts.Loot.TakenStack.Split('{')[0]), "msg=" + msgText);

            // 背包 UI 是否刷新到二阶
            InventorySlotUI slotView = MainSlotViews().FirstOrDefault(s => s.SlotIndex == 0);
            Check("click.gridRefreshed", slotView != null && slotView.Item == _charmL2,
                "slotView=" + (slotView != null ? ItemName(slotView.Item) : "null") + " count=" + (slotView != null ? slotView.Count : -1));

            // 属性聚合是否跟着刷新（L1 = 固定 10；L2 = 固定 20 + 5% 基础生命 100 = 25）
            int hpBonusAfter = _agg != null ? _agg.AppliedMaxHpBonus : int.MinValue;
            Check("click.statAggregated", _agg != null && hpBonusBefore == 10 && hpBonusAfter == 25,
                "before=" + hpBonusBefore + " after=" + hpBonusAfter);

            _coord.CloseAll();
            yield return null;

            // ── 4. 全部收取（TakeAll）→ 融合 ───────────────────────────────
            _inv.ClearAll();
            yield return null;
            _bag.TryCollect(_charmL1, 1);
            yield return null;
            fusedCount = 0;
            yield return PrepareChest(new[] { new LootStack(_charmL1, 1), new LootStack(_gold, 3) });
            Button takeAll = F<Button>(_lootPanel, "takeAllButton");
            if (takeAll != null && takeAll.onClick != null)
            {
                takeAll.onClick.Invoke();
            }
            else
            {
                _lootPanel.TakeAll();
            }

            yield return null;
            yield return null;
            Check("takeAll.fused", fusedCount == 1 && lastTo == _charmL2,
                "fused=" + fusedCount + " to=" + ItemName(lastTo));
            Check("takeAll.bagState", _inv.UsedSlots == 2 && ItemAt(_inv, 0) == _charmL2 && CountOf(_inv, _gold) == 3,
                "used=" + _inv.UsedSlots + " slot0=" + ItemName(_inv, 0) + " gold=" + CountOf(_inv, _gold));
            Check("takeAll.chestEmptied", _chest.StackCount == 0, "stacks=" + _chest.StackCount);
            _coord.CloseAll();
            yield return null;

            // ── 5. 整叠多件收取（空包 2 件 charm → 自动升二阶，只占 1 格）──────
            _inv.ClearAll();
            yield return null;
            fusedCount = 0;
            yield return PrepareChest(new[] { new LootStack(_charmL1, 2) });
            LootEntryUI multiRow = FirstRow();
            if (multiRow != null)
            {
                multiRow.OnPointerClick(new PointerEventData(EventSystem.current));
            }

            yield return null;
            yield return null;
            Check("multi.fused", fusedCount == 1 && _inv.UsedSlots == 1 && ItemAt(_inv, 0) == _charmL2,
                "fused=" + fusedCount + " used=" + _inv.UsedSlots + " slot0=" + ItemName(_inv, 0)
                + " chestLeft=" + _chest.TotalItemCount);
            _coord.CloseAll();
            yield return null;

            // ── 5b. 整叠 3 件（空包）→ L2 + L1，占 2 格 ──────────────────
            _inv.ClearAll();
            yield return null;
            fusedCount = 0;
            yield return PrepareChest(new[] { new LootStack(_charmL1, 3) });
            LootEntryUI row3 = FirstRow();
            if (row3 != null)
            {
                row3.OnPointerClick(new PointerEventData(EventSystem.current));
            }

            yield return null;
            yield return null;
            Check("multi3.fused", fusedCount == 1 && _inv.UsedSlots == 2
                && CountOf(_inv, _charmL2) == 1 && CountOf(_inv, _charmL1) == 1,
                "fused=" + fusedCount + " used=" + _inv.UsedSlots + " l1=" + CountOf(_inv, _charmL1)
                + " l2=" + CountOf(_inv, _charmL2));
            _coord.CloseAll();
            yield return null;

            // ── 5c. 背包已有 1 件 L1 + 宝箱整叠 3 件 → 收敛成 L3，只占 1 格 ──
            _inv.ClearAll();
            yield return null;
            _bag.TryCollect(_charmL1, 1);
            yield return null;
            fusedCount = 0;
            yield return PrepareChest(new[] { new LootStack(_charmL1, 3) });
            LootEntryUI rowStack = FirstRow();
            if (rowStack != null)
            {
                rowStack.OnPointerClick(new PointerEventData(EventSystem.current));
            }

            yield return null;
            yield return null;
            Check("multiCascade.fused", fusedCount == 3 && _inv.UsedSlots == 1 && ItemAt(_inv, 0) == _charmL3,
                "fused=" + fusedCount + " used=" + _inv.UsedSlots + " slot0=" + ItemName(_inv, 0));
            _coord.CloseAll();
            yield return null;

            // ── 5d. 「全部收取」一次收下一整叠 2 件 → 也要升阶 ─────────────
            _inv.ClearAll();
            yield return null;
            fusedCount = 0;
            yield return PrepareChest(new[] { new LootStack(_charmL1, 2) });
            Button takeAllStack = F<Button>(_lootPanel, "takeAllButton");
            if (takeAllStack != null && takeAllStack.onClick != null)
            {
                takeAllStack.onClick.Invoke();
            }
            else
            {
                _lootPanel.TakeAll();
            }

            yield return null;
            yield return null;
            Check("takeAllStack.fused", fusedCount == 1 && _inv.UsedSlots == 1 && ItemAt(_inv, 0) == _charmL2,
                "fused=" + fusedCount + " used=" + _inv.UsedSlots + " slot0=" + ItemName(_inv, 0)
                + " chestLeft=" + _chest.TotalItemCount);
            _coord.CloseAll();
            yield return null;

            // ── 6. 反向：无同族同级 → 普通入包，不融合 ───────────────────────
            _inv.ClearAll();
            yield return null;
            fusedCount = 0;
            yield return PrepareChest(new[] { new LootStack(_charmL1, 1) });
            LootEntryUI plainRow = FirstRow();
            if (plainRow != null)
            {
                plainRow.OnPointerClick(new PointerEventData(EventSystem.current));
            }

            yield return null;
            yield return null;
            Check("plain.noFusion", fusedCount == 0 && _inv.UsedSlots == 1 && ItemAt(_inv, 0) == _charmL1,
                "fused=" + fusedCount + " used=" + _inv.UsedSlots + " slot0=" + ItemName(_inv, 0));
            _coord.CloseAll();
            yield return null;

            // ── 7. 满格（11/11）时仍能融合 ─────────────────────────────────
            _inv.ClearAll();
            _bag.SetBuildCatalog(null);
            // 11 格全部占满且总重远低于 10：1 件 L1 圣符 + 10 枚单格金币（ImportItems 不合并、不触发融合）。
            var fullRecords = new List<InventoryItemRecord> { new InventoryItemRecord(_charmL1.Id, 1, 0) };
            for (int i = 1; i < _inv.Capacity; i++)
            {
                fullRecords.Add(new InventoryItemRecord(_gold.Id, 1, i));
            }

            string fillError;
            bool filled = _inv.ImportItems(fullRecords, id => id == _charmL1.Id ? _charmL1 : _gold, out fillError);
            _bag.SetBuildCatalog(_catalog);
            yield return null;
            bool full11 = filled && _inv.UsedSlots == 11 && _inv.FreeSlots == 0 && !_inv.IsWeightCapped;
            fusedCount = 0;
            yield return PrepareChest(new[] { new LootStack(_charmL1, 1) });
            LootEntryUI fullRow = FirstRow();
            if (fullRow != null)
            {
                fullRow.OnPointerClick(new PointerEventData(EventSystem.current));
            }

            yield return null;
            yield return null;
            int l2Count = CountOf(_inv, _charmL2);
            Check("full.fusedAtFullBag", full11 && fusedCount == 1 && _inv.UsedSlots == 11 && l2Count == 1,
                "full11=" + full11 + " filled=" + filled + " err=" + fillError + " fused=" + fusedCount
                + " used=" + _inv.UsedSlots + " l2=" + l2Count + " chestLeft=" + _chest.TotalItemCount);
            _coord.CloseAll();
            yield return null;

            // ── 8. 反向：背包内两格拖拽不触发融合 ──────────────────────────
            _inv.ClearAll();
            _bag.SetBuildCatalog(null);
            _bag.TryCollect(_charmL1, 1);
            _bag.TryCollect(_charmL1, 1);
            _bag.SetBuildCatalog(_catalog);
            yield return null;
            _coord.OpenInventory();
            yield return null;
            fusedCount = 0;
            List<InventorySlotUI> mains = MainSlotViews().OrderBy(s => s.SlotIndex).ToList();
            InventorySlotUI a = mains.FirstOrDefault(s => s.SlotIndex == 0);
            InventorySlotUI b = mains.FirstOrDefault(s => s.SlotIndex == 1);
            bool dragged = false;
            if (a != null && b != null && EventSystem.current != null)
            {
                PointerEventData ped = new PointerEventData(EventSystem.current);
                a.OnBeginDrag(ped);
                b.OnDrop(ped);
                a.OnEndDrag(ped);
                dragged = true;
            }

            yield return null;
            Check("drag.noFusion", dragged && fusedCount == 0 && _inv.UsedSlots == 2
                && CountOf(_inv, _charmL1) == 2 && CountOf(_inv, _charmL2) == 0,
                "dragged=" + dragged + " fused=" + fusedCount + " used=" + _inv.UsedSlots
                + " l1=" + CountOf(_inv, _charmL1) + " l2=" + CountOf(_inv, _charmL2));
            _coord.CloseAll();
            yield return null;

            // ── 9. 反向：满级（L3）不融合 ──────────────────────────────────
            _inv.ClearAll();
            yield return null;
            fusedCount = 0;
            int l3a = _bag.TryCollect(_charmL3, 1);
            int l3b = _bag.TryCollect(_charmL3, 1);
            yield return null;
            Check("maxLevel.noFusion", l3a == 1 && l3b == 1 && fusedCount == 0 && _inv.UsedSlots == 2,
                "a=" + l3a + " b=" + l3b + " fused=" + fusedCount + " used=" + _inv.UsedSlots);

            // ── 10. 反向：不同家族同级不融合 ───────────────────────────────
            _inv.ClearAll();
            yield return null;
            fusedCount = 0;
            _bag.TryCollect(_charmL1, 1);
            int iron = _bag.TryCollect(_ironL1, 1);
            yield return null;
            Check("crossFamily.noFusion", iron == 1 && fusedCount == 0 && _inv.UsedSlots == 2,
                "iron=" + iron + " fused=" + fusedCount + " used=" + _inv.UsedSlots);

            // ── 11. 世界层对照：地面拾取（WorldLootItem）同规则融合 ─────────
            _inv.ClearAll();
            yield return null;
            fusedCount = 0;
            _bag.TryCollect(_charmL1, 1);
            int groundAccepted = -1;
            GameObject interactorGo = _player.gameObject;
            ILootCollector direct = LootInteractorUtility.FindCollector(interactorGo);
            if (direct != null)
            {
                groundAccepted = direct.TryCollect(_charmL1, 1);
            }

            yield return null;
            Check("ground.fused", groundAccepted == 1 && fusedCount == 1 && _inv.UsedSlots == 1 && ItemAt(_inv, 0) == _charmL2,
                "accepted=" + groundAccepted + " fused=" + fusedCount + " used=" + _inv.UsedSlots + " slot0=" + ItemName(_inv, 0));

            _bag.BuildFused -= onFused;
            _inv.ClearAll();
            yield return null;
        }

        // ───────────────────────────── 辅助 ─────────────────────────────

        /// <summary>重置宝箱为固定内容物并通过真实交互链路开盖（会触发搜刮面板打开）。</summary>
        private IEnumerator PrepareChest(LootStack[] loot)
        {
            _coord.CloseAll();
            _chest.ResetState();
            _chest.ConfigureFixedLoot(true, loot);
            _chest.ConfigureChannelDurationOverride(true, 0.05f);
            yield return null;

            Vector3 stand = _chest.transform.position + new Vector3(-1.2f, 0f, 0f);
            SetPlayerAt(stand);
            yield return null;

            _player.Interactor.RefreshNearest();
            bool begun = _player.Interactor.BeginInteraction(_chest);
            _player.Interactor.TickInteraction(0.5f);
            yield return new WaitForSecondsRealtime(0.2f);
            if (!begun || !_chest.IsOpened)
            {
                Note("chest.beginFailed", "begun=" + begun + " opened=" + _chest.IsOpened
                    + " contents=" + _chest.StackCount);
            }
        }

        private LootEntryUI FirstRow()
        {
            LootEntryUI[] rows = _lootPanel.GetComponentsInChildren<LootEntryUI>(false);
            return rows.Where(r => r != null && r.gameObject.activeInHierarchy && !r.IsEmpty)
                .OrderBy(r => r.Index).FirstOrDefault();
        }

        private List<InventorySlotUI> MainSlotViews()
        {
            Transform root = _coord.InventoryPanel != null ? _coord.InventoryPanel.transform : null;
            if (root == null) return new List<InventorySlotUI>();
            return root.GetComponentsInChildren<InventorySlotUI>(true)
                .Where(s => s != null && s.Kind == InventorySlotKind.Main && !s.IsExtensionCell)
                .ToList();
        }

        private static string ItemName(ItemDefinitionSO item)
        {
            return item == null ? "null" : item.Id;
        }

        private static string ItemName(InventoryModel model, int index)
        {
            InventorySlotEntry entry = model.GetSlot(index);
            return entry != null && !entry.IsEmpty ? entry.Item.Id + "×" + entry.Count : "empty";
        }

        private static ItemDefinitionSO ItemAt(InventoryModel model, int index)
        {
            InventorySlotEntry entry = model.GetSlot(index);
            return entry != null && !entry.IsEmpty ? entry.Item : null;
        }

        private static int CountOf(InventoryModel model, ItemDefinitionSO item)
        {
            int total = 0;
            for (int i = 0; i < model.Capacity; i++)
            {
                InventorySlotEntry entry = model.GetSlot(i);
                if (entry != null && !entry.IsEmpty && entry.Item == item)
                {
                    total += entry.Count;
                }
            }

            if (model.QuickSlot != null && !model.QuickSlot.IsEmpty && model.QuickSlot.Item == item)
            {
                total += model.QuickSlot.Count;
            }

            return total;
        }

        private static void SetPlayerAt(Vector3 pos)
        {
            JoannaPlayer p = FindScene<JoannaPlayer>();
            if (p == null) return;
            Rigidbody2D rb = p.GetComponent<Rigidbody2D>();
            if (rb != null) rb.velocity = Vector2.zero;
            p.transform.position = pos;
        }

        private static T FindScene<T>() where T : Component
        {
            foreach (T c in UnityEngine.Object.FindObjectsOfType<T>(true))
            {
                if (c != null && c.gameObject.scene.IsValid()) return c;
            }

            return null;
        }

        private static GameObject FindGO(string name)
        {
            foreach (Transform t in UnityEngine.Object.FindObjectsOfType<Transform>(true))
            {
                if (t != null && t.name == name && t.gameObject.scene.IsValid()) return t.gameObject;
            }

            return null;
        }

        private static T LoadAsset<T>(string path) where T : UnityEngine.Object
        {
            return AssetDatabase.LoadAssetAtPath<T>(path);
        }

        private static T F<T>(object target, string field)
        {
            if (target == null) return default(T);
            FieldInfo f = target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (f == null) return default(T);
            object v;
            try { v = f.GetValue(target); }
            catch { return default(T); }
            if (v == null) return default(T);
            if (v is T direct) return direct;
            try
            {
                if (typeof(T).IsEnum) return (T)Enum.ToObject(typeof(T), v);
                return (T)Convert.ChangeType(v, typeof(T));
            }
            catch { return default(T); }
        }
    }
}
#endif
