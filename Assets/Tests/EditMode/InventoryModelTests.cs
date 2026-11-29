using System.Collections.Generic;
using NUnit.Framework;
using Rouge.Battle.Inventory;
using Rouge.Core.Data;
using UnityEngine;

namespace Rouge.Tests
{
    /// <summary>
    /// InventoryModel 的 EditMode 单元测试，覆盖 GDD 3.2 / 5.2 的硬规则：
    /// 堆叠优先、包满不替换、多格物品占格与安全格整件约束、随身补给槽。
    ///
    /// 负重口径为「主背包 + 随身补给槽的总重量」：总重量超过 MaxWeight × 70% 时移速降为 0.85，
    /// 总重量 ≤ 70% 时恢复 1.0；总重量达到 MaxWeight（100%）后禁止继续拾取，
    /// 放入后将超限时按剩余负重截断数量（不自动替换已有物品），与占格比例无关。
    /// </summary>
    [TestFixture]
    public sealed class InventoryModelTests
    {
        private const int DefaultCapacity = 6;
        private const int DefaultSafeSlots = 2;
        private const float DefaultMaxWeight = 10f;
        private const float DefaultItemWeight = 1f;

        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();
        private InventoryConfigSO _config;

        [SetUp]
        public void SetUp()
        {
            _config = CreateConfig();
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = 0; i < _created.Count; i++)
            {
                if (_created[i] != null)
                {
                    Object.DestroyImmediate(_created[i]);
                }
            }

            _created.Clear();
        }

        // ───────────────────────────── 放入与堆叠 ─────────────────────────────

        [Test]
        public void TryAddItem_FillsExistingStackBeforeOpeningNewSlot()
        {
            InventoryModel model = new InventoryModel(_config);
            ItemDefinitionSO potion = CreateItem("potion", ItemCategory.Consumable, 1, 3,
                                                 ConsumableEffectType.HealHp, 20);

            Assert.IsTrue(model.TryAddItem(potion, 2, out int remaining));
            Assert.AreEqual(0, remaining);
            Assert.AreEqual(1, model.UsedSlots);
            Assert.AreEqual(2, model.GetSlot(0).Count);

            // 第二次放入必须先把格 0 补到 3，再把多出的 1 个开到格 1。
            Assert.IsTrue(model.TryAddItem(potion, 2, out remaining));
            Assert.AreEqual(0, remaining);
            Assert.AreEqual(2, model.UsedSlots);
            Assert.AreEqual(3, model.GetSlot(0).Count);
            Assert.AreEqual(1, model.GetSlot(1).Count);
            Assert.AreSame(potion, model.GetSlot(1).Item);
        }

        [Test]
        public void TryAddItem_PartiallyFillsWhenOnlyOneSlotRemains()
        {
            InventoryModel model = new InventoryModel(_config);
            ItemDefinitionSO potion = CreateItem("potion", ItemCategory.Consumable, 1, 3);

            // 先用 5 个互不相同的单格物品占满 5 格。
            for (int i = 0; i < 5; i++)
            {
                Assert.IsTrue(model.TryAddItem(CreateItem("loot-" + i, ItemCategory.Loot, 1, 1), 1, out _));
            }

            // 只剩 1 格，最多再放 3 个，剩余 2 个。
            Assert.IsFalse(model.TryAddItem(potion, 5, out int remaining));
            Assert.AreEqual(2, remaining);
            Assert.AreEqual(6, model.UsedSlots);
            Assert.AreEqual(3, model.GetSlot(5).Count);
        }

        [Test]
        public void TryAddItem_WhenBagFull_ReturnsRemainingWithoutReplacingExistingItems()
        {
            InventoryModel model = new InventoryModel(_config);
            List<ItemDefinitionSO> originals = new List<ItemDefinitionSO>();

            for (int i = 0; i < DefaultCapacity; i++)
            {
                ItemDefinitionSO item = CreateItem("loot-" + i, ItemCategory.Loot, 1, 1);
                originals.Add(item);
                Assert.IsTrue(model.TryAddItem(item, 1, out _));
            }

            Assert.AreEqual(DefaultCapacity, model.UsedSlots);
            Assert.AreEqual(0, model.FreeSlots);

            ItemDefinitionSO overflow = CreateItem("overflow", ItemCategory.Loot, 1, 1);
            Assert.IsFalse(model.TryAddItem(overflow, 2, out int remaining));
            Assert.AreEqual(2, remaining);
            Assert.AreEqual(DefaultCapacity, model.UsedSlots);

            // 包满时不替换：原有 6 件必须原样保留。
            for (int i = 0; i < DefaultCapacity; i++)
            {
                Assert.AreSame(originals[i], model.GetSlot(i).Item);
            }
        }

        // ───────────────────────────── 多格物品与安全格 ─────────────────────────────

        [Test]
        public void MultiSlotItem_OccupiesContiguousSlots_AndCountsOnceInUsedSlots()
        {
            InventoryModel model = new InventoryModel(_config);
            ItemDefinitionSO relicA = CreateItem("relic-a", ItemCategory.Loot, 2, 1);

            Assert.IsTrue(model.TryAddItem(relicA, 1, out _));
            Assert.AreEqual(2, model.UsedSlots);
            Assert.AreEqual(4, model.FreeSlots); // 容量 6 − 已占 2 格
            Assert.AreEqual(0, model.GetAnchorIndexAt(0));
            Assert.AreEqual(0, model.GetAnchorIndexAt(1));
            Assert.IsNull(model.GetSlot(1)); // 非锚点格不重复保存条目
            Assert.AreSame(relicA, model.GetEntryAt(1).Item);
            Assert.AreEqual(2, model.GetSlot(0).OccupiedSlotCount);
            Assert.IsTrue(model.IsSlotOccupied(1));

            // 第二件 2 格物品不能锚在格 1（会跨出 2 格安全区），只能从格 2 起。
            ItemDefinitionSO relicB = CreateItem("relic-b", ItemCategory.Loot, 2, 1);
            Assert.IsTrue(model.TryAddItem(relicB, 1, out _));
            Assert.AreEqual(2, model.GetAnchorIndexAt(2));
            Assert.AreEqual(2, model.GetAnchorIndexAt(3));

            ItemDefinitionSO relicC = CreateItem("relic-c", ItemCategory.Loot, 2, 1);
            Assert.IsTrue(model.TryAddItem(relicC, 1, out _));
            Assert.AreEqual(4, model.GetAnchorIndexAt(4));
            Assert.AreEqual(4, model.GetAnchorIndexAt(5));
            Assert.AreEqual(6, model.UsedSlots);
        }

        [Test]
        public void SafeSlotRegion_RejectsStraddlingItems_ButAcceptsExactFit()
        {
            InventoryModel model = new InventoryModel(_config);
            ItemDefinitionSO small = CreateItem("small", ItemCategory.Loot, 1, 1);

            Assert.IsTrue(model.TryAddItem(small, 1, out _));
            Assert.IsTrue(model.IsSlotSafe(0));
            Assert.IsTrue(model.IsSlotSafe(1));
            Assert.IsFalse(model.IsSlotSafe(2));

            // 格 1 是安全格，但 2 格物品放进去会跨到格 2，必须跳到格 2 起。
            ItemDefinitionSO big = CreateItem("big", ItemCategory.Loot, 2, 1);
            Assert.IsTrue(model.TryAddItem(big, 1, out _));
            Assert.AreEqual(0, model.GetAnchorIndexAt(0));
            Assert.AreEqual(-1, model.GetAnchorIndexAt(1));
            Assert.AreEqual(2, model.GetAnchorIndexAt(2));
            Assert.AreEqual(2, model.GetAnchorIndexAt(3));
            Assert.AreEqual(3, model.UsedSlots);

            // 把格 0 的小件丢掉后，2 格大件可以整体挪进安全格（0 + 2 = 2，恰好不越界）。
            Assert.IsTrue(model.TryDropFromSlot(0, out _, out _));
            Assert.IsTrue(model.TryMoveOrSwap(2, 0));
            Assert.AreEqual(0, model.GetAnchorIndexAt(0));
            Assert.AreEqual(0, model.GetAnchorIndexAt(1));
            Assert.AreEqual(2, model.UsedSlots);

            // 3 格物品永远进不了 2 格安全区，也不能从非安全格挪进去。
            model.ClearAll();
            ItemDefinitionSO huge = CreateItem("huge", ItemCategory.Loot, 3, 1);
            Assert.IsTrue(model.TryAddItem(huge, 1, out _));
            Assert.AreEqual(2, model.GetAnchorIndexAt(2));
            Assert.AreEqual(3, model.UsedSlots);
            Assert.IsFalse(model.TryMoveOrSwap(2, 0));
            Assert.AreEqual(2, model.GetAnchorIndexAt(2));
        }

        [Test]
        public void TryMoveOrSwap_MovesWholeMultiSlotItem_AndSwapsDifferentSizes()
        {
            InventoryModel model = new InventoryModel(_config);
            ItemDefinitionSO one = CreateItem("one", ItemCategory.Loot, 1, 1);
            ItemDefinitionSO two = CreateItem("two", ItemCategory.Loot, 2, 1);

            Assert.IsTrue(model.TryAddItem(one, 1, out _));
            Assert.IsTrue(model.TryAddItem(two, 1, out _));
            Assert.AreEqual(-1, model.GetAnchorIndexAt(1)); // 2 格物品不能锚在安全格 1
            Assert.AreEqual(2, model.GetAnchorIndexAt(2));

            // 1 格物品与 2 格物品交换：小件去格 2，大件整体回格 0（0~1）。
            Assert.IsTrue(model.TryMoveOrSwap(0, 2));
            Assert.AreSame(two, model.GetSlot(0).Item);
            Assert.AreEqual(2, model.GetSlot(0).OccupiedSlotCount);
            Assert.AreSame(one, model.GetSlot(2).Item);
            Assert.AreEqual(3, model.UsedSlots);
            Assert.AreEqual(0, model.GetAnchorIndexAt(1)); // 大件移到格 0 后，格 1 归属锚点 0
            Assert.AreEqual(-1, model.GetAnchorIndexAt(3)); // 大件离开格 2~3 后，格 3 必须清空占用

            // 从多格物品自己的扩展格发起移动视为无效，不能把物品拆开。
            Assert.IsFalse(model.TryMoveOrSwap(0, 1));
            Assert.AreEqual(3, model.UsedSlots);
            Assert.AreSame(two, model.GetSlot(0).Item);
        }

        // ───────────────────────────── 超重与随身槽 ─────────────────────────────

        [Test]
        public void Overweight_AboveSeventyPercentTotalWeight_FiresEventAndSlowsToEightyFivePercent()
        {
            // 容量放大到 10，便于精确落在 70% 负重边界（每件重量 1、上限 10）。
            InventoryModel model = new InventoryModel(CreateConfig(capacity: 10, maxWeight: 10f));
            List<bool> events = new List<bool>();
            model.OnOverweightChanged += events.Add;

            for (int i = 0; i < 7; i++)
            {
                Assert.IsTrue(model.TryAddItem(CreateItem("loot-" + i, ItemCategory.Loot, 1, 1), 1, out _));
            }

            // 7 / 10 = 70%：恰好等于阈值不算超重（浮点容差），移速保持 1.0。
            Assert.AreEqual(7f, model.CurrentTotalWeight, 0.0001f);
            Assert.AreEqual(0.7f, model.WeightRatio, 0.0001f);
            Assert.IsFalse(model.IsOverweight);
            Assert.AreEqual(1f, model.CurrentSpeedMultiplier, 0.0001f);
            Assert.AreEqual(0, events.Count);

            // 第 8 件 → 8 / 10 = 80% > 70%，触发降速并广播一次超重事件。
            Assert.IsTrue(model.TryAddItem(CreateItem("loot-7", ItemCategory.Loot, 1, 1), 1, out _));
            Assert.AreEqual(8f, model.CurrentTotalWeight, 0.0001f);
            Assert.IsTrue(model.IsOverweight);
            Assert.AreEqual(0.85f, model.CurrentSpeedMultiplier, 0.0001f);
            CollectionAssert.AreEqual(new[] { true }, events);

            // 第 9、10 件仍超重但状态未翻转，不重复发事件；10 / 10 达到负重硬上限。
            Assert.IsTrue(model.TryAddItem(CreateItem("loot-8", ItemCategory.Loot, 1, 1), 1, out _));
            Assert.IsTrue(model.TryAddItem(CreateItem("loot-9", ItemCategory.Loot, 1, 1), 1, out _));
            Assert.AreEqual(10f, model.CurrentTotalWeight, 0.0001f);
            Assert.IsTrue(model.IsWeightCapped);
            Assert.AreEqual(1, events.Count);

            // 丢到 8 / 10 仍是超重，不重复发事件。
            Assert.IsTrue(model.TryDropFromSlot(9, out _, out _));
            Assert.IsTrue(model.TryDropFromSlot(8, out _, out _));
            Assert.AreEqual(8f, model.CurrentTotalWeight, 0.0001f);
            Assert.AreEqual(1, events.Count);

            // 再丢 1 件回到 70%：解除超重、移速恢复 1.0 并广播 false。
            Assert.IsTrue(model.TryDropFromSlot(7, out _, out _));
            Assert.AreEqual(7f, model.CurrentTotalWeight, 0.0001f);
            Assert.IsFalse(model.IsOverweight);
            Assert.AreEqual(1f, model.CurrentSpeedMultiplier, 0.0001f);
            CollectionAssert.AreEqual(new[] { true, false }, events);
        }

        [Test]
        public void Overweight_FollowsTotalWeight_NotSlotFillRatio()
        {
            // 只占 2 / 10 格（FillRatio = 20%），但总重 8 / 10 = 80%，必须按总重量降速。
            InventoryModel model = new InventoryModel(CreateConfig(capacity: 10, maxWeight: 10f));
            ItemDefinitionSO anvilA = CreateItem("anvil-a", ItemCategory.Loot, 1, 1, weight: 4f);
            ItemDefinitionSO anvilB = CreateItem("anvil-b", ItemCategory.Loot, 1, 1, weight: 4f);

            Assert.IsTrue(model.TryAddItem(anvilA, 1, out _));
            Assert.IsFalse(model.IsOverweight); // 40% 未超重

            Assert.IsTrue(model.TryAddItem(anvilB, 1, out _));
            Assert.AreEqual(2, model.UsedSlots);
            Assert.AreEqual(0.2f, model.FillRatio, 0.0001f);
            Assert.AreEqual(0.8f, model.WeightRatio, 0.0001f);
            Assert.IsTrue(model.IsOverweight);
            Assert.AreEqual(0.85f, model.CurrentSpeedMultiplier, 0.0001f);

            // 反向：占格全满但零重量物品不计负重，不应超重。
            InventoryModel light = new InventoryModel(CreateConfig(capacity: 3, maxWeight: 10f));
            ItemDefinitionSO feather = CreateItem("feather", ItemCategory.Loot, 1, 1, weight: 0f);
            Assert.IsTrue(light.TryAddItem(feather, 3, out _));
            Assert.AreEqual(3, light.UsedSlots);
            Assert.AreEqual(1f, light.FillRatio, 0.0001f);
            Assert.AreEqual(0f, light.CurrentTotalWeight, 0.0001f);
            Assert.IsFalse(light.IsOverweight);
            Assert.AreEqual(1f, light.CurrentSpeedMultiplier, 0.0001f);
        }

        [Test]
        public void QuickSlot_CountsTowardTotalWeight_AndUseConsumesWeight()
        {
            InventoryModel model = new InventoryModel(_config);
            ItemDefinitionSO potion = CreateItem("potion", ItemCategory.Consumable, 1, 3,
                                                  ConsumableEffectType.HealHp, 25, 2f);
            List<bool> events = new List<bool>();
            model.OnOverweightChanged += events.Add;

            Assert.IsTrue(model.TryAddItem(potion, 2, out _));
            Assert.AreEqual(4f, model.CurrentTotalWeight, 0.0001f); // 2 件 × 单件 2

            Assert.IsTrue(model.TryMoveToQuickSlot(0));
            Assert.IsNull(model.GetSlot(0));
            Assert.AreEqual(0, model.UsedSlots);
            Assert.AreEqual(0f, model.FillRatio, 0.0001f);
            Assert.IsNotNull(model.QuickSlot);
            Assert.AreEqual(2, model.QuickSlot.Count);
            Assert.AreEqual(1, model.QuickSlotCount);

            // 随身槽不占主背包格位，但必须计入当前总重量。
            Assert.AreEqual(4f, model.CurrentTotalWeight, 0.0001f);
            Assert.AreEqual(0.4f, model.WeightRatio, 0.0001f);

            // 再放两件各 2 重量的战利品：总重 8 / 10 = 80% 超重，证明随身槽参与负重判定。
            ItemDefinitionSO lootA = CreateItem("loot-a", ItemCategory.Loot, 1, 1, weight: 2f);
            ItemDefinitionSO lootB = CreateItem("loot-b", ItemCategory.Loot, 1, 1, weight: 2f);

            Assert.IsTrue(model.TryAddItem(lootA, 1, out _));
            Assert.AreEqual(6f, model.CurrentTotalWeight, 0.0001f); // 6 / 10 = 60% 未超重
            Assert.IsFalse(model.IsOverweight);
            Assert.AreEqual(1f, model.CurrentSpeedMultiplier, 0.0001f);
            Assert.AreEqual(0, events.Count);

            Assert.IsTrue(model.TryAddItem(lootB, 1, out _));
            Assert.AreEqual(8f, model.CurrentTotalWeight, 0.0001f); // 8 / 10 = 80% 超重
            Assert.IsTrue(model.IsOverweight);
            Assert.AreEqual(0.85f, model.CurrentSpeedMultiplier, 0.0001f);
            CollectionAssert.AreEqual(new[] { true }, events);

            // 使用 1 个随身槽消耗品：数量 2 → 1，总重同步 −2 回到 60%，移速恢复 1.0。
            ItemDefinitionSO used = null;
            Assert.IsTrue(model.TryUseQuickSlot(item => used = item));
            Assert.AreSame(potion, used);
            Assert.AreEqual(1, model.QuickSlot.Count);
            Assert.AreEqual(6f, model.CurrentTotalWeight, 0.0001f);
            Assert.AreEqual(0.6f, model.WeightRatio, 0.0001f);
            Assert.IsFalse(model.IsOverweight);
            Assert.AreEqual(1f, model.CurrentSpeedMultiplier, 0.0001f);
            CollectionAssert.AreEqual(new[] { true, false }, events);

            // 再用 1 个 → 随身槽清空，总重只剩战利品的 4。
            Assert.IsTrue(model.TryUseQuickSlot(null));
            Assert.IsNull(model.QuickSlot);
            Assert.AreEqual(4f, model.CurrentTotalWeight, 0.0001f);
            Assert.IsFalse(model.TryUseQuickSlot(null));
            Assert.AreEqual(4f, model.CurrentTotalWeight, 0.0001f);
        }

        [Test]
        public void QuickSlot_DropAndMoveBack_KeepTotalWeightInSync()
        {
            InventoryModel model = new InventoryModel(_config);
            ItemDefinitionSO potion = CreateItem("potion", ItemCategory.Consumable, 1, 3,
                                                  ConsumableEffectType.HealHp, 10, 2.5f);

            Assert.IsTrue(model.TryAddItem(potion, 2, out _));
            Assert.AreEqual(5f, model.CurrentTotalWeight, 0.0001f);

            // 换槽只是位置变化，不改变总重量。
            Assert.IsTrue(model.TryMoveToQuickSlot(0));
            Assert.AreEqual(5f, model.CurrentTotalWeight, 0.0001f);

            // 放回主背包同样不改变总重量，只是重新占用 1 格。
            Assert.IsTrue(model.TryMoveFromQuickSlot(2));
            Assert.AreEqual(1, model.UsedSlots);
            Assert.AreEqual(5f, model.CurrentTotalWeight, 0.0001f);

            Assert.IsTrue(model.TryMoveToQuickSlot(2));
            Assert.IsTrue(model.TryDropFromQuickSlot(out ItemDefinitionSO dropped, out int droppedCount));
            Assert.AreSame(potion, dropped);
            Assert.AreEqual(2, droppedCount);
            Assert.IsNull(model.QuickSlot);
            Assert.AreEqual(0f, model.CurrentTotalWeight, 0.0001f);
            Assert.AreEqual(0f, model.WeightRatio, 0.0001f);
            Assert.IsFalse(model.IsOverweight);
        }

        [Test]
        public void QuickSlot_OnlyAcceptsSingleSlotConsumables_AndSwaps()
        {
            InventoryModel model = new InventoryModel(_config);
            ItemDefinitionSO loot = CreateItem("loot", ItemCategory.Loot, 1, 1);
            ItemDefinitionSO bigPotion = CreateItem("big-potion", ItemCategory.Consumable, 2, 3);

            Assert.IsTrue(model.TryAddItem(loot, 1, out _));
            Assert.IsFalse(model.TryMoveToQuickSlot(0)); // 非消耗品

            Assert.IsTrue(model.TryAddItem(bigPotion, 1, out _));
            Assert.AreEqual(2, model.GetAnchorIndexAt(2));
            Assert.IsFalse(model.TryMoveToQuickSlot(2)); // 占 2 格的消耗品

            // 单格消耗品之间可以互换。
            model.ClearAll();
            ItemDefinitionSO heal = CreateItem("heal", ItemCategory.Consumable, 1, 3,
                                               ConsumableEffectType.HealHp, 20);
            ItemDefinitionSO smoke = CreateItem("smoke", ItemCategory.Consumable, 1, 3,
                                                ConsumableEffectType.SmokeBomb, 0);
            Assert.IsTrue(model.TryAddItem(heal, 1, out _));
            Assert.IsTrue(model.TryAddItem(smoke, 1, out _));
            Assert.IsTrue(model.TryMoveToQuickSlot(0));
            Assert.AreSame(heal, model.QuickSlot.Item);

            Assert.IsTrue(model.TryMoveToQuickSlot(1));
            Assert.AreSame(smoke, model.QuickSlot.Item);
            Assert.AreSame(heal, model.GetSlot(1).Item);

            // 随身槽放回主背包：与单格消耗品互换。
            Assert.IsTrue(model.TryMoveFromQuickSlot(1));
            Assert.AreSame(smoke, model.GetSlot(1).Item);
            Assert.AreSame(heal, model.QuickSlot.Item);
        }

        // ───────────────────────────── 负重上限（100%） ─────────────────────────────

        [Test]
        public void TryAddItem_AtMaxWeight_RejectsPickupAndKeepsExistingItems()
        {
            InventoryModel model = new InventoryModel(_config);
            List<ItemDefinitionSO> originals = new List<ItemDefinitionSO>();

            for (int i = 0; i < 5; i++)
            {
                ItemDefinitionSO heavy = CreateItem("heavy-" + i, ItemCategory.Loot, 1, 1, weight: 2f);
                originals.Add(heavy);
                Assert.IsTrue(model.TryAddItem(heavy, 1, out _));
            }

            // 5 件 × 2 = 10，正好 100% 负重上限。
            Assert.AreEqual(10f, model.CurrentTotalWeight, 0.0001f);
            Assert.AreEqual(1f, model.WeightRatio, 0.0001f);
            Assert.AreEqual(DefaultMaxWeight, model.MaxWeight, 0.0001f);
            Assert.IsTrue(model.IsWeightCapped);
            Assert.AreEqual(5, model.UsedSlots);
            Assert.AreEqual(1, model.FreeSlots); // 仍剩 1 格，但重量已封顶

            ItemDefinitionSO extra = CreateItem("extra", ItemCategory.Loot, 1, 1, weight: 1f);
            Assert.AreEqual(0, model.GetMaxAddableCountByWeight(extra));
            Assert.IsFalse(model.CanFitWeight(extra, 1));

            // 达到 100% 后即使有空位也必须拒收，且剩余数量原样回传。
            Assert.IsFalse(model.TryAddItem(extra, 3, out int remaining));
            Assert.AreEqual(3, remaining);
            Assert.AreEqual(5, model.UsedSlots);
            Assert.AreEqual(10f, model.CurrentTotalWeight, 0.0001f);
            Assert.IsNull(model.GetSlot(5));

            // 不自动替换：原有 5 件必须原样留在原位。
            for (int i = 0; i < originals.Count; i++)
            {
                Assert.AreSame(originals[i], model.GetSlot(i).Item);
                Assert.AreEqual(1, model.GetSlot(i).Count);
            }
        }

        [Test]
        public void TryAddItem_WouldExceedMaxWeight_TruncatesToRemainingWeightWithoutReplacing()
        {
            InventoryModel model = new InventoryModel(_config);
            ItemDefinitionSO anchor = CreateItem("anchor", ItemCategory.Loot, 1, 1, weight: 3f);
            ItemDefinitionSO bulk = CreateItem("bulk", ItemCategory.Consumable, 1, 2, weight: 2f);

            Assert.IsTrue(model.TryAddItem(anchor, 1, out _));
            Assert.AreEqual(3f, model.CurrentTotalWeight, 0.0001f);

            // 剩余负重 7，单件 2 → 最多 3 件；请求 5 件时按剩余负重截断，返回 false 并回传 2。
            Assert.AreEqual(3, model.GetMaxAddableCountByWeight(bulk));
            Assert.IsTrue(model.CanFitWeight(bulk, 3));
            Assert.IsFalse(model.CanFitWeight(bulk, 4));
            Assert.IsFalse(model.TryAddItem(bulk, 5, out int remaining));
            Assert.AreEqual(2, remaining);
            Assert.AreEqual(9f, model.CurrentTotalWeight, 0.0001f);
            Assert.AreEqual(0.9f, model.WeightRatio, 0.0001f);
            Assert.IsTrue(model.IsOverweight); // 90% > 70%：截断后同样触发降速
            Assert.AreEqual(0.85f, model.CurrentSpeedMultiplier, 0.0001f);

            // 已放入的部分不回滚，原有物品不被挤掉：格 0 仍是 anchor，bulk 从格 1 起堆叠。
            Assert.AreSame(anchor, model.GetSlot(0).Item);
            Assert.AreSame(bulk, model.GetSlot(1).Item);
            Assert.AreEqual(2, model.GetSlot(1).Count);
            Assert.AreSame(bulk, model.GetSlot(2).Item);
            Assert.AreEqual(1, model.GetSlot(2).Count);
            Assert.AreEqual(3, model.UsedSlots);

            // 剩余负重 1，单件 4 的物品连 1 件都放不下 → 整次拒绝，不能截断成 0 件却报成功。
            ItemDefinitionSO huge = CreateItem("huge", ItemCategory.Loot, 1, 1, weight: 4f);
            Assert.AreEqual(0, model.GetMaxAddableCountByWeight(huge));
            Assert.IsFalse(model.TryAddItem(huge, 2, out remaining));
            Assert.AreEqual(2, remaining);
            Assert.AreEqual(3, model.UsedSlots);
            Assert.AreEqual(9f, model.CurrentTotalWeight, 0.0001f);
            Assert.IsNull(model.GetSlot(3));
            Assert.IsFalse(model.IsWeightCapped);
        }

        [Test]
        public void DropFromExtensionSlot_FreesWholeMultiSlotItem()
        {
            InventoryModel model = new InventoryModel(_config);
            ItemDefinitionSO relic = CreateItem("relic", ItemCategory.Loot, 2, 1);
            Assert.IsTrue(model.TryAddItem(relic, 1, out _));

            // 从非锚点格（格 1）发起丢弃，也必须整件丢出并释放格 0、1。
            Assert.IsTrue(model.TryDropFromSlot(1, out ItemDefinitionSO dropped, out int droppedCount));
            Assert.AreSame(relic, dropped);
            Assert.AreEqual(1, droppedCount);
            Assert.AreEqual(0, model.UsedSlots);
            Assert.IsFalse(model.IsSlotOccupied(0));
            Assert.IsFalse(model.IsSlotOccupied(1));
            Assert.IsNull(model.GetSlot(0));

            Assert.IsFalse(model.TryDropFromSlot(0, out dropped, out droppedCount));
            Assert.IsNull(dropped);
            Assert.AreEqual(0, droppedCount);

            Assert.IsFalse(model.TryDropFromQuickSlot(out dropped, out droppedCount));
        }

        // ───────────────────────────── 存档 DTO ─────────────────────────────

        [Test]
        public void ExportImport_RoundTripsMainSlotsAndQuickSlot()
        {
            InventoryModel source = new InventoryModel(_config);
            ItemDefinitionSO stack = CreateItem("stack", ItemCategory.Consumable, 1, 3,
                                                ConsumableEffectType.HealHp, 10);
            ItemDefinitionSO relic = CreateItem("relic", ItemCategory.Loot, 2, 1);
            ItemDefinitionSO quickPotion = CreateItem("quick-potion", ItemCategory.Consumable, 1, 3,
                                                      ConsumableEffectType.Lockpick, 1);

            Assert.IsTrue(source.TryAddItem(stack, 2, out _));
            Assert.IsTrue(source.TryAddItem(relic, 1, out _));
            Assert.IsTrue(source.TryAddItem(quickPotion, 1, out _));
            Assert.IsTrue(source.TryMoveToQuickSlot(1));

            Assert.AreEqual(3, source.UsedSlots); // stack 1 格 + relic 2 格；随身槽不计

            List<InventoryItemRecord> records = source.ExportItems();
            Assert.AreEqual(3, records.Count);

            ItemDefinitionSO Resolve(string itemId)
            {
                if (itemId == stack.Id) return stack;
                if (itemId == relic.Id) return relic;
                if (itemId == quickPotion.Id) return quickPotion;
                return null;
            }

            InventoryModel target = new InventoryModel(_config);
            Assert.IsTrue(target.ImportItems(records, Resolve, out string error), error);
            Assert.AreEqual(string.Empty, error);
            Assert.AreEqual(source.UsedSlots, target.UsedSlots);
            Assert.AreEqual(2, target.GetSlot(0).Count);
            Assert.AreSame(relic, target.GetSlot(2).Item);
            Assert.AreEqual(2, target.GetSlot(2).OccupiedSlotCount);
            Assert.IsNotNull(target.QuickSlot);
            Assert.AreSame(quickPotion, target.QuickSlot.Item);

            // 导入失败必须保持原状态不变，并给出可读错误。
            InventoryModel invalid = new InventoryModel(_config);

            Assert.IsFalse(invalid.ImportItems(null, Resolve, out string nullError));
            Assert.IsFalse(string.IsNullOrEmpty(nullError));

            Assert.IsFalse(invalid.ImportItems(records, null, out string resolverError));
            Assert.IsFalse(string.IsNullOrEmpty(resolverError));

            List<InventoryItemRecord> badSlot = new List<InventoryItemRecord>
            {
                new InventoryItemRecord(relic.Id, 1, 5, false) // 2 格物品放格 5 越界
            };
            Assert.IsFalse(invalid.ImportItems(badSlot, Resolve, out string outOfRangeError));
            Assert.IsFalse(string.IsNullOrEmpty(outOfRangeError));

            List<InventoryItemRecord> straddle = new List<InventoryItemRecord>
            {
                new InventoryItemRecord(relic.Id, 1, 1, false) // 跨出安全格
            };
            Assert.IsFalse(invalid.ImportItems(straddle, Resolve, out string safeError));
            Assert.IsFalse(string.IsNullOrEmpty(safeError));

            List<InventoryItemRecord> overStack = new List<InventoryItemRecord>
            {
                new InventoryItemRecord(stack.Id, 4, 0, false) // 超过 MaxStack = 3
            };
            Assert.IsFalse(invalid.ImportItems(overStack, Resolve, out string stackError));
            Assert.IsFalse(string.IsNullOrEmpty(stackError));

            List<InventoryItemRecord> duplicateQuick = new List<InventoryItemRecord>
            {
                new InventoryItemRecord(quickPotion.Id, 1, -1, true),
                new InventoryItemRecord(quickPotion.Id, 1, -1, true)
            };
            Assert.IsFalse(invalid.ImportItems(duplicateQuick, Resolve, out string quickError));
            Assert.IsFalse(string.IsNullOrEmpty(quickError));

            List<InventoryItemRecord> unknown = new List<InventoryItemRecord>
            {
                new InventoryItemRecord("missing", 1, 0, false)
            };
            Assert.IsFalse(invalid.ImportItems(unknown, Resolve, out string unknownError));
            Assert.IsFalse(string.IsNullOrEmpty(unknownError));

            Assert.AreEqual(0, invalid.UsedSlots);

            target.ClearAll();
            Assert.AreEqual(0, target.UsedSlots);
            Assert.IsNull(target.QuickSlot);
        }

        // ───────────────────────────── 测试夹具 ─────────────────────────────

        private InventoryConfigSO CreateConfig(int capacity = DefaultCapacity,
                                               int safeSlotCount = DefaultSafeSlots,
                                               int quickSlotCount = 1,
                                               float maxWeight = DefaultMaxWeight)
        {
            InventoryConfigSO config = ScriptableObject.CreateInstance<InventoryConfigSO>();
            config.mainCapacity = capacity;
            config.safeSlotCount = safeSlotCount;
            config.quickSlotCount = quickSlotCount;
            config.maxWeight = maxWeight;
            config.overweightRatio = 0.7f;
            config.overweightSpeedMultiplier = 0.85f;
            _created.Add(config);
            return config;
        }

        private ItemDefinitionSO CreateItem(string id,
                                            ItemCategory category,
                                            int slotSize,
                                            int maxStack,
                                            ConsumableEffectType effectType = ConsumableEffectType.None,
                                            int effectValue = 0,
                                            float weight = DefaultItemWeight)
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
            _created.Add(item);
            return item;
        }
    }
}
