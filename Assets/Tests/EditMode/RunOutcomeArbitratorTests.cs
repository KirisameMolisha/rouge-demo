using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Rouge.Battle.Combat;
using Rouge.Battle.Inventory;
using Rouge.Battle.Run;
using Rouge.Core.Data;
using Rouge.Save;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Rouge.Tests
{
    /// <summary>
    /// 单局终局仲裁、双轴与存档回传的 EditMode 测试。
    /// 使用临时存档目录与真实 <see cref="InventoryModel"/>，不依赖场景资源。
    /// </summary>
    [TestFixture]
    public sealed class RunOutcomeArbitratorTests
    {
        private const string MercenaryId = "merc-test";

        private readonly List<Object> _createdObjects = new List<Object>();

        private string _saveRoot;
        private SaveService _saveService;
        private InventoryConfigSO _config;
        private InventoryModel _inventory;
        private GameObject _playerObject;
        private Health _health;
        private GameObject _arbitratorObject;
        private RunAxesController _axes;
        private RunOutcomeArbitrator _arbitrator;
        private int _runEndedCount;
        private RunEndReport _lastRaisedReport;

        [SetUp]
        public void SetUp()
        {
            RunSessionContext.ResetToDefault();
            _createdObjects.Clear();
            _runEndedCount = 0;
            _lastRaisedReport = null;

            _saveRoot = Path.Combine(
                Path.GetTempPath(),
                "RougeRunTests_" + Guid.NewGuid().ToString("N"));
            _saveService = new SaveService(_saveRoot);

            _config = CreateConfig();
            _inventory = new InventoryModel(_config);

            _playerObject = new GameObject("RunOutcomeTestPlayer");
            _health = _playerObject.AddComponent<Health>();
            _health.ResetHealth();

            _arbitratorObject = new GameObject("RunOutcomeTestArbitrator");
            _axes = _arbitratorObject.AddComponent<RunAxesController>();
            _axes.ResetToDefaults();
            _arbitrator = _arbitratorObject.AddComponent<RunOutcomeArbitrator>();
            _arbitrator.Configure(_saveService, _inventory, _health, _axes);
            _arbitrator.RunEnded += OnRunEnded;
        }

        [TearDown]
        public void TearDown()
        {
            RunSessionContext.ResetToDefault();

            if (_arbitrator != null)
            {
                _arbitrator.RunEnded -= OnRunEnded;
            }

            if (_arbitratorObject != null)
            {
                Object.DestroyImmediate(_arbitratorObject);
            }

            if (_playerObject != null)
            {
                Object.DestroyImmediate(_playerObject);
            }

            for (int i = 0; i < _createdObjects.Count; i++)
            {
                if (_createdObjects[i] != null)
                {
                    Object.DestroyImmediate(_createdObjects[i]);
                }
            }

            _createdObjects.Clear();

            try
            {
                if (Directory.Exists(_saveRoot))
                {
                    Directory.Delete(_saveRoot, true);
                }
            }
            catch (IOException)
            {
                // 临时目录偶尔被编辑器占用时忽略清理失败。
            }
            catch (UnauthorizedAccessException)
            {
                // 同上。
            }
        }

        [Test]
        public void ExtractedNormal_MovesEverythingToWarehouseAndAppliesExperience()
        {
            SeedSlot();
            AddMain("loot-a");
            AddMain("loot-b");
            AddMain("loot-c");
            AddQuickItem("potion", 3);
            _axes.AddExperience(25);

            RunEndReport report = Settle(false);

            Assert.AreEqual(RunEndReason.ExtractedNormal, report.Reason);
            Assert.AreEqual(4, report.ExtractedItems.Count);
            Assert.AreEqual(0, report.LostItems.Count);
            Assert.AreEqual(25, report.GainedExpApplied);
            Assert.IsTrue(report.SaveSucceeded);
            Assert.AreEqual(1, _runEndedCount);
            Assert.AreSame(report, _lastRaisedReport);

            SaveSlotData saved = LoadSlot(0);
            Assert.AreEqual(4, saved.hub.warehouseItems.Count);
            for (int i = 0; i < saved.hub.warehouseItems.Count; i++)
            {
                Assert.AreEqual(-1, saved.hub.warehouseItems[i].slotIndex, "仓库物品应使用 -1 槽位避免被合并。");
            }

            SaveMercenary mercenary = saved.hub.FindMercenary(MercenaryId);
            Assert.IsNotNull(mercenary);
            Assert.AreEqual(MercenaryStatus.Available, mercenary.status);
            Assert.AreEqual(125, mercenary.experience);
            Assert.AreEqual(2, mercenary.level);
            Assert.AreEqual(0, mercenary.corruption);
            Assert.AreEqual(100, mercenary.sanity);

            Assert.AreEqual(0, saved.run.inventory.Count);
            Assert.AreEqual(0, saved.run.openedContainerIds.Count);
            Assert.AreEqual(0, saved.run.brokenContainerIds.Count);
            Assert.AreEqual(0, _inventory.UsedSlots);
            Assert.IsNull(_inventory.QuickSlot);
        }

        [Test]
        public void ExtractedQuick_KeepsOnlySafeSlotsAndLosesTheRest()
        {
            SeedSlot();
            AddMain("safe-a");
            AddMain("safe-b");
            AddMain("unsafe-c");
            AddQuickItem("potion", 3);
            _axes.AddExperience(30);

            RunEndReport report = Settle(true);

            Assert.AreEqual(RunEndReason.ExtractedQuick, report.Reason);
            CollectionAssert.AreEqual(
                new[] { "safe-a", "safe-b" },
                ExtractIds(report.ExtractedItems));
            CollectionAssert.AreEqual(
                new[] { "unsafe-c", "potion" },
                ExtractIds(report.LostItems));
            Assert.AreEqual(30, report.GainedExpApplied);
            Assert.IsTrue(report.SaveSucceeded);

            SaveSlotData saved = LoadSlot(0);
            Assert.AreEqual(2, saved.hub.warehouseItems.Count);
            // 仓库没有安全格/随身槽语义，入仓时 placement 必须规范成普通主背包。
            Assert.AreEqual(ItemPlacement.Backpack, saved.hub.warehouseItems[0].placement);
            Assert.AreEqual(ItemPlacement.Backpack, saved.hub.warehouseItems[1].placement);

            SaveMercenary mercenary = saved.hub.FindMercenary(MercenaryId);
            Assert.IsNotNull(mercenary);
            Assert.AreEqual(MercenaryStatus.Available, mercenary.status);
            Assert.AreEqual(130, mercenary.experience);
            Assert.AreEqual(0, _inventory.UsedSlots);
            Assert.IsNull(_inventory.QuickSlot);
        }

        [Test]
        public void TrueDeath_RemovesMercenaryPermanentlyAndSwitchesActive()
        {
            SeedSlot();
            SaveSlotData seed = LoadSlot(0);
            SaveMercenary backup = SaveMercenary.Create("merc-backup", "替补");
            backup.status = MercenaryStatus.Available;
            seed.hub.mercenaries.Add(backup);
            seed.hub.activeMercenaryId = MercenaryId;
            Assert.IsTrue(_saveService.SaveSlot(0, seed).Success);

            AddMain("loot-a");
            AddQuickItem("potion", 1);
            _axes.AddExperience(50);

            _health.Kill(DeathCause.HpZero);

            Assert.IsTrue(_arbitrator.IsSettled);
            RunEndReport report = _arbitrator.LastReport;
            Assert.IsNotNull(report);
            Assert.AreEqual(RunEndReason.TrueDeath, report.Reason);
            Assert.AreEqual(2, report.LostItems.Count);
            Assert.AreEqual(0, report.ExtractedItems.Count);
            Assert.AreEqual(0, report.GainedExpApplied);
            Assert.IsTrue(report.SaveSucceeded);
            Assert.AreEqual(1, _runEndedCount);

            SaveSlotData saved = LoadSlot(0);
            Assert.AreEqual(0, saved.hub.warehouseItems.Count);
            Assert.AreEqual(0, saved.run.inventory.Count);

            Assert.IsNull(saved.hub.FindMercenary(MercenaryId), "M7：真死亡应永久移除名册条目。");
            Assert.AreEqual(1, saved.hub.mercenaries.Count);
            Assert.AreEqual("merc-backup", saved.hub.activeMercenaryId, "出战位应自动改派给其他可出战佣兵。");
            Assert.IsNotNull(saved.hub.FindMercenary("merc-backup"));
            Assert.AreEqual(0, _inventory.UsedSlots);
        }

        [Test]
        public void Insane_IsDeferredThenVoidsGainedExperienceAndKeepsPreRunProgress()
        {
            SeedSlot(experience: 100, level: 2, corruption: 35, permanentCorruptionFloor: 20);
            AddMain("loot-a");
            _axes.AddExperience(50);

            _axes.AddSanity(-100);

            Assert.IsFalse(_arbitrator.IsSettled, "软死亡必须留到帧尾/显式仲裁，不能立即落盘。");
            Assert.AreEqual(RunEndReason.Insane, _arbitrator.PendingOutcome);
            Assert.IsTrue(_arbitrator.EvaluateAndSettleIfNeeded());

            RunEndReport report = _arbitrator.LastReport;
            Assert.AreEqual(RunEndReason.Insane, report.Reason);
            Assert.AreEqual(0, report.GainedExpApplied);
            Assert.AreEqual(35, report.FinalCorruption);
            Assert.AreEqual(0, report.FinalSanity);
            Assert.AreEqual(1, report.LostItems.Count);
            Assert.IsTrue(report.SaveSucceeded);

            SaveSlotData saved = LoadSlot(0);
            Assert.AreEqual(0, saved.hub.warehouseItems.Count);
            SaveMercenary mercenary = saved.hub.FindMercenary(MercenaryId);
            Assert.IsNotNull(mercenary);
            Assert.AreEqual(MercenaryStatus.Insane, mercenary.status);
            Assert.AreEqual(100, mercenary.experience);
            Assert.AreEqual(2, mercenary.level);
            Assert.AreEqual(35, mercenary.corruption);
            Assert.AreEqual(0, mercenary.sanity);
            Assert.AreEqual(20, mercenary.permanentCorruptionFloor);
        }

        [Test]
        public void Usurped_RaisesPermanentFloorAndKeepsPreRunProgress()
        {
            SeedSlot(experience: 100, level: 2, corruption: 40, permanentCorruptionFloor: 40);
            AddMain("loot-a");
            _axes.AddExperience(50);

            _axes.AddCorruption(60);

            Assert.IsFalse(_arbitrator.IsSettled, "重度软死亡同样应延迟到帧尾/显式仲裁。");
            Assert.AreEqual(RunEndReason.Usurped, _arbitrator.PendingOutcome);
            Assert.IsTrue(_arbitrator.EvaluateAndSettleIfNeeded());

            RunEndReport report = _arbitrator.LastReport;
            Assert.AreEqual(RunEndReason.Usurped, report.Reason);
            Assert.AreEqual(0, report.GainedExpApplied);
            Assert.AreEqual(100, report.FinalCorruption);
            Assert.AreEqual(1, report.LostItems.Count);
            Assert.IsTrue(report.SaveSucceeded);

            SaveSlotData saved = LoadSlot(0);
            Assert.AreEqual(0, saved.hub.warehouseItems.Count);
            SaveMercenary mercenary = saved.hub.FindMercenary(MercenaryId);
            Assert.IsNotNull(mercenary);
            Assert.AreEqual(MercenaryStatus.Usurped, mercenary.status);
            Assert.AreEqual(100, mercenary.experience);
            Assert.AreEqual(2, mercenary.level);
            Assert.AreEqual(100, mercenary.corruption);
            Assert.AreEqual(100, mercenary.sanity);
            Assert.AreEqual(50, mercenary.permanentCorruptionFloor);
        }

        [Test]
        public void SameFrame_InsaneThenTrueDeath_TrueDeathWins()
        {
            SeedSlot();
            AddMain("loot-a");
            _axes.AddExperience(50);

            _axes.AddSanity(-100);
            Assert.IsFalse(_arbitrator.IsSettled);
            Assert.AreEqual(RunEndReason.Insane, _arbitrator.PendingOutcome);

            _health.Kill(DeathCause.HpZero);

            Assert.IsTrue(_arbitrator.IsSettled);
            Assert.AreEqual(RunEndReason.TrueDeath, _arbitrator.LastReport.Reason);
            Assert.AreEqual(0, _arbitrator.LastReport.GainedExpApplied);
            Assert.AreEqual(1, _runEndedCount);

            SaveSlotData saved = LoadSlot(0);
            Assert.AreEqual(0, saved.hub.warehouseItems.Count);
            Assert.IsNull(saved.hub.FindMercenary(MercenaryId), "M7：同帧真死亡也应永久移除。");
            Assert.AreEqual(0, saved.hub.mercenaries.Count);
            Assert.AreEqual(string.Empty, saved.hub.activeMercenaryId, "没有可出战佣兵时应清空出战位。");
        }

        [Test]
        public void SameFrame_ExtractionThenTrueDeath_TrueDeathWins()
        {
            SeedSlot();
            AddMain("loot-a");

            Assert.IsTrue(
                _arbitrator.TryFinishByExtraction(true),
                "撤离请求应被接受并等待帧尾收口。");
            Assert.IsFalse(
                _arbitrator.IsSettled,
                "撤离必须等待帧尾，给同帧后到的真死亡留出覆盖窗口。");
            Assert.AreEqual(RunEndReason.ExtractedQuick, _arbitrator.PendingOutcome);

            _health.Kill(DeathCause.HpZero);

            Assert.IsTrue(_arbitrator.IsSettled);
            _arbitrator.EvaluateAndSettleIfNeeded();
            Assert.AreEqual(RunEndReason.TrueDeath, _arbitrator.LastReport.Reason);
            Assert.AreEqual(0, _arbitrator.LastReport.ExtractedItems.Count);
            Assert.AreEqual(1, _runEndedCount);
        }

        [Test]
        public void SameFrame_InsaneThenUsurped_UsurpedWins()
        {
            SeedSlot(corruption: 40, permanentCorruptionFloor: 40);

            _axes.AddSanity(-100);
            Assert.AreEqual(RunEndReason.Insane, _arbitrator.PendingOutcome);

            _axes.AddCorruption(60);
            Assert.AreEqual(RunEndReason.Usurped, _arbitrator.PendingOutcome);
            Assert.IsTrue(_arbitrator.EvaluateAndSettleIfNeeded());

            Assert.AreEqual(RunEndReason.Usurped, _arbitrator.LastReport.Reason);
            SaveSlotData saved = LoadSlot(0);
            SaveMercenary mercenary = saved.hub.FindMercenary(MercenaryId);
            Assert.IsNotNull(mercenary);
            Assert.AreEqual(MercenaryStatus.Usurped, mercenary.status);
            Assert.AreEqual(50, mercenary.permanentCorruptionFloor);
        }

        [Test]
        public void CorruptionFullDeathCause_MapsToUsurped()
        {
            SeedSlot(corruption: 60, permanentCorruptionFloor: 0);

            _health.Kill(DeathCause.CorruptionFull);

            Assert.IsTrue(_arbitrator.IsSettled);
            Assert.AreEqual(RunEndReason.Usurped, _arbitrator.LastReport.Reason);

            SaveSlotData saved = LoadSlot(0);
            SaveMercenary mercenary = saved.hub.FindMercenary(MercenaryId);
            Assert.IsNotNull(mercenary);
            Assert.AreEqual(MercenaryStatus.Usurped, mercenary.status);
            Assert.AreEqual(100, mercenary.corruption);
            Assert.AreEqual(15, mercenary.permanentCorruptionFloor);
        }

        [Test]
        public void SettledOutcome_DoesNotSettleAgainOrDuplicateWarehouseItems()
        {
            SeedSlot();
            AddMain("loot-a");
            RunEndReport firstReport = Settle(false);
            Assert.IsTrue(firstReport.SaveSucceeded);
            Assert.AreEqual(1, _runEndedCount);

            Assert.IsFalse(_arbitrator.TryFinishByExtraction(true), "已结算后不得再次请求撤离。");
            Assert.IsFalse(_arbitrator.EvaluateAndSettleIfNeeded(), "已结算后不得再次仲裁。");

            _axes.AddSanity(-100);
            _axes.AddCorruption(100);
            _health.Kill(DeathCause.HpZero);

            Assert.AreEqual(1, _runEndedCount, "结算事件只能派发一次。");
            Assert.AreSame(firstReport, _arbitrator.LastReport);
            Assert.AreEqual(RunEndReason.ExtractedNormal, _arbitrator.LastReport.Reason);

            SaveSlotData saved = LoadSlot(0);
            Assert.AreEqual(1, saved.hub.warehouseItems.Count, "仓库不得因重入而重复追加物品。");
        }

        [Test]
        public void MissingSlot_IsCreatedSafelyOnSettlement()
        {
            RunSessionContext.SetActiveSession(2, "new-merc");
            SaveMercenary mercenary = SaveMercenary.Create("new-merc", "新兵");
            mercenary.status = MercenaryStatus.Available;
            _axes.InitializeFromMercenary(mercenary);

            Assert.IsFalse(_saveService.SlotExists(2), "测试前提：槽位 2 应不存在。");

            AddMain("loot-a");
            RunEndReport report = Settle(false);

            Assert.IsTrue(report.SaveSucceeded);
            Assert.IsTrue(_saveService.SlotExists(2), "结算应安全创建缺失的槽位文件。");

            SaveSlotData saved = LoadSlot(2);
            Assert.AreEqual(1, saved.hub.warehouseItems.Count);
            SaveMercenary savedMercenary = saved.hub.FindMercenary("new-merc");
            Assert.IsNotNull(savedMercenary);
            Assert.AreEqual(MercenaryStatus.Available, savedMercenary.status);
        }

        [Test]
        public void RunAxes_ClampsToFloorAndFiresTerminalEventsOnce()
        {
            SaveMercenary mercenary = SaveMercenary.Create("axes-merc", "双轴测试");
            mercenary.corruption = 40;
            mercenary.permanentCorruptionFloor = 40;
            mercenary.sanity = 50;
            _axes.InitializeFromMercenary(mercenary);

            int fullEvents = 0;
            int zeroEvents = 0;
            _axes.CorruptionReachedFull += () => fullEvents++;
            _axes.SanityReachedZero += () => zeroEvents++;

            _axes.AddCorruption(-100);
            Assert.AreEqual(40, _axes.Corruption, "腐化不得低于永久腐化下限。");

            _axes.AddCorruption(60);
            Assert.AreEqual(100, _axes.Corruption);
            Assert.AreEqual(1, fullEvents);

            _axes.AddCorruption(10);
            Assert.AreEqual(100, _axes.Corruption);
            Assert.AreEqual(1, fullEvents, "腐化满值事件只能触发一次。");

            _axes.AddSanity(-100);
            Assert.AreEqual(0, _axes.Sanity);
            Assert.AreEqual(1, zeroEvents);

            _axes.AddSanity(-10);
            Assert.AreEqual(0, _axes.Sanity);
            Assert.AreEqual(1, zeroEvents, "理智归零事件只能触发一次。");

            _axes.AddExperience(25);
            Assert.AreEqual(25, _axes.GainedExp);

            _axes.InitializeFromMercenary(mercenary);
            Assert.AreEqual(0, _axes.GainedExp, "重新初始化应清空本局经验。");
        }

        [Test]
        public void RunSessionContext_FallsBackToFirstDeployableMercenary()
        {
            SaveSlotData data = SaveSlotData.CreateNew("回退测试");
            data.hub.mercenaries.Clear();

            SaveMercenary recovering = SaveMercenary.Create("merc-a", "疗养中");
            recovering.status = MercenaryStatus.Recovering;
            data.hub.mercenaries.Add(recovering);

            SaveMercenary available = SaveMercenary.Create("merc-b", "可出战");
            available.status = MercenaryStatus.Available;
            data.hub.mercenaries.Add(available);

            Assert.IsTrue(_saveService.SaveSlot(1, data).Success);

            RunSessionContext.SetActiveSession(1, null);
            Assert.AreEqual(
                "merc-b",
                RunSessionContext.ResolveActiveMercenaryId(_saveService));

            RunSessionContext.ResetToDefault();
            Assert.AreEqual(0, RunSessionContext.ActiveSlotIndex);
            Assert.AreEqual(
                RunSessionContext.DefaultMercenaryId,
                RunSessionContext.ResolveActiveMercenaryId(_saveService));
        }

        [Test]
        public void ExportItems_MarksPlacementBySlotRegion()
        {
            SeedSlot();
            AddMain("safe-a");
            AddMain("safe-b");
            AddMain("unsafe-c");
            AddQuickItem("potion", 3);

            List<InventoryItemRecord> records = _inventory.ExportItems();

            AssertPlacement(records, "safe-a", ItemPlacement.SafePocket);
            AssertPlacement(records, "safe-b", ItemPlacement.SafePocket);
            AssertPlacement(records, "unsafe-c", ItemPlacement.Backpack);
            AssertPlacement(records, "potion", ItemPlacement.CarrySlot);
        }

        [Test]
        public void Settlement_TicksOtherRecoveringMercenariesAndRestoresThem()
        {
            SeedSlot();

            SaveSlotData data = LoadSlot(0);
            SaveMercenary soon = SaveMercenary.Create("merc-recovering-1", "快康复");
            soon.status = MercenaryStatus.Recovering;
            soon.recoveryRunsRemaining = 1;
            data.hub.mercenaries.Add(soon);

            SaveMercenary later = SaveMercenary.Create("merc-recovering-2", "慢康复");
            later.status = MercenaryStatus.Recovering;
            later.recoveryRunsRemaining = 2;
            data.hub.mercenaries.Add(later);
            Assert.IsTrue(_saveService.SaveSlot(0, data).Success);

            AddMain("loot-a");
            Settle(false);

            SaveSlotData saved = LoadSlot(0);
            SaveMercenary soonAfter = saved.hub.FindMercenary("merc-recovering-1");
            Assert.IsNotNull(soonAfter);
            Assert.AreEqual(MercenaryStatus.Available, soonAfter.status);
            Assert.AreEqual(0, soonAfter.recoveryRunsRemaining);

            SaveMercenary laterAfter = saved.hub.FindMercenary("merc-recovering-2");
            Assert.IsNotNull(laterAfter);
            Assert.AreEqual(MercenaryStatus.Recovering, laterAfter.status);
            Assert.AreEqual(1, laterAfter.recoveryRunsRemaining);
        }

        [Test]
        public void Settlement_ClearsPreRunLoadout()
        {
            SeedSlot();

            SaveSlotData data = LoadSlot(0);
            data.hub.preRunLoadoutItems.Add(SaveItemStack.Create("potion", 1, -1, ItemPlacement.CarrySlot));
            Assert.IsTrue(_saveService.SaveSlot(0, data).Success);

            AddMain("loot-a");
            Settle(false);

            SaveSlotData saved = LoadSlot(0);
            Assert.AreEqual(0, saved.hub.preRunLoadoutItems.Count, "结算后预装补给应清空，避免重复携带。");
        }

        [Test]
        public void RunSessionContext_PrefersHubActiveMercenary()
        {
            SaveSlotData data = SaveSlotData.CreateNew("据点记录");
            data.hub.mercenaries.Clear();

            SaveMercenary first = SaveMercenary.Create("merc-first", "首位");
            data.hub.mercenaries.Add(first);

            SaveMercenary active = SaveMercenary.Create("merc-second", "记录出战");
            data.hub.mercenaries.Add(active);
            data.hub.activeMercenaryId = "merc-second";

            Assert.IsTrue(_saveService.SaveSlot(1, data).Success);

            RunSessionContext.SetActiveSession(1, null);
            Assert.AreEqual(
                "merc-second",
                RunSessionContext.ResolveActiveMercenaryId(_saveService),
                "据点记录的出战佣兵应优先于佣兵列表首位。");

            RunSessionContext.ResetToDefault();
        }

        private static void AssertPlacement(
            IReadOnlyList<InventoryItemRecord> records,
            string itemId,
            ItemPlacement expected)
        {
            bool found = false;
            for (int i = 0; i < records.Count; i++)
            {
                if (records[i] != null && records[i].itemId == itemId)
                {
                    found = true;
                    Assert.AreEqual(expected, records[i].placement, "物品 " + itemId + " 的放置语义不符。");
                }
            }

            Assert.IsTrue(found, "导出记录中缺少物品：" + itemId);
        }

        private InventoryConfigSO CreateConfig()
        {
            InventoryConfigSO config = ScriptableObject.CreateInstance<InventoryConfigSO>();
            config.mainCapacity = 6;
            config.safeSlotCount = 2;
            config.quickSlotCount = 1;
            config.maxWeight = 100f;
            config.overweightRatio = 0.7f;
            config.overweightSpeedMultiplier = 0.85f;
            _createdObjects.Add(config);
            return config;
        }

        private ItemDefinitionSO CreateItem(
            string id,
            ItemCategory category,
            int slotSize,
            int maxStack,
            ConsumableEffectType effectType = ConsumableEffectType.None,
            int effectValue = 0,
            float weight = 1f)
        {
            ItemDefinitionSO item = ScriptableObject.CreateInstance<ItemDefinitionSO>();
            item.id = id;
            item.displayName = id;
            item.category = category;
            item.slotSize = slotSize;
            item.maxStack = maxStack;
            item.weight = weight;
            item.effectType = effectType;
            item.effectValue = effectValue;
            _createdObjects.Add(item);
            return item;
        }

        private void AddMain(string id, int count = 1)
        {
            ItemDefinitionSO item = CreateItem(id, ItemCategory.Loot, 1, Mathf.Max(1, count));
            int remaining;
            Assert.IsTrue(_inventory.TryAddItem(item, count, out remaining), "无法放入主背包：" + id);
            Assert.AreEqual(0, remaining);
        }

        private void AddQuickItem(string id, int mainIndex)
        {
            ItemDefinitionSO item = CreateItem(
                id,
                ItemCategory.Consumable,
                1,
                3,
                ConsumableEffectType.HealHp,
                10);
            int remaining;
            Assert.IsTrue(_inventory.TryAddItem(item, 1, out remaining), "无法放入背包：" + id);
            Assert.AreEqual(0, remaining);

            int anchor = _inventory.GetAnchorIndexAt(mainIndex);
            Assert.IsTrue(anchor >= 0, "未找到物品锚点：" + mainIndex);
            Assert.IsTrue(_inventory.TryMoveToQuickSlot(anchor), "无法移入随身补给槽：" + id);
        }

        private SaveMercenary SeedSlot(
            int slotIndex = 0,
            int level = 2,
            int experience = 100,
            int corruption = 0,
            int sanity = 100,
            int permanentCorruptionFloor = 0)
        {
            SaveSlotData data = SaveSlotData.CreateNew("测试存档");
            data.hub.mercenaries.Clear();

            SaveMercenary mercenary = SaveMercenary.Create(MercenaryId, "测试佣兵");
            mercenary.level = level;
            mercenary.experience = experience;
            mercenary.corruption = corruption;
            mercenary.sanity = sanity;
            mercenary.permanentCorruptionFloor = permanentCorruptionFloor;
            mercenary.status = MercenaryStatus.Available;
            data.hub.mercenaries.Add(mercenary);

            SaveOperationResult result = _saveService.SaveSlot(slotIndex, data);
            Assert.IsTrue(result.Success, result.Message);

            SaveSlotData loaded = LoadSlot(slotIndex);
            SaveMercenary loadedMercenary = loaded.hub.FindMercenary(MercenaryId);
            Assert.IsNotNull(loadedMercenary);

            RunSessionContext.SetActiveSession(slotIndex, MercenaryId);
            _axes.InitializeFromMercenary(loadedMercenary);
            return loadedMercenary;
        }

        private SaveSlotData LoadSlot(int slotIndex)
        {
            SaveSlotData data;
            SaveError error;
            string message;
            Assert.IsTrue(
                _saveService.TryLoadSlot(slotIndex, out data, out error, out message),
                "读取存档失败：" + error + " " + message);
            Assert.IsNotNull(data);
            return data;
        }

        private RunEndReport Settle(bool quickExtraction)
        {
            Assert.IsTrue(
                _arbitrator.TryFinishByExtraction(quickExtraction),
                "撤离结算请求应被接受。");
            Assert.IsTrue(
                _arbitrator.EvaluateAndSettleIfNeeded(),
                "帧尾应完成撤离结算。");
            Assert.IsTrue(_arbitrator.IsSettled);
            Assert.IsNotNull(_arbitrator.LastReport);
            return _arbitrator.LastReport;
        }

        private static string[] ExtractIds(IReadOnlyList<SaveItemStack> items)
        {
            string[] ids = new string[items.Count];
            for (int i = 0; i < items.Count; i++)
            {
                ids[i] = items[i].itemId;
            }

            return ids;
        }

        private void OnRunEnded(RunEndReport report)
        {
            _runEndedCount++;
            _lastRaisedReport = report;
        }
    }
}
