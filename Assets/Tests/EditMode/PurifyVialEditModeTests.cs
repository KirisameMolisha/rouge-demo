using System.Collections.Generic;
using NUnit.Framework;
using Rouge.Battle.Inventory;
using Rouge.Battle.Player;
using Rouge.Battle.Run;
using Rouge.Core.Data;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Rouge.Tests
{
    /// <summary>
    /// 净化药剂（<see cref="ConsumableEffectType.ReduceCorruption"/>）的 EditMode 回归用例。
    ///
    /// 覆盖点：
    /// 1. 资产配置确实是「降低 15 点腐化」，防止后续改表时悄悄回退成占位效果。
    /// 2. 腐化 40 时使用：40 → 25，且事件带回的真实降幅是 15（HUD 依据它决定是否提示「腐化 -15」）。
    /// 3. 腐化已在永久腐化基底（下限）时使用：数量照常扣除，但腐化不再下降、事件真实降幅为 0，
    ///    从而让 HUD 走「腐化已无可降低」的中性提示而不是谎报 -15。
    /// 4. 接近基底时只降到基底：真实降幅小于配置值，HUD 必须提示真实降幅而不是配置值。
    /// </summary>
    [TestFixture]
    public sealed class PurifyVialEditModeTests
    {
        private const string VialPath = "Assets/ScriptableObjects/Items/Item_PurifyVial.asset";
        private const int VialEffectValue = 15;

        private readonly List<Object> _objects = new List<Object>();
        private ItemDefinitionSO _vial;

        [SetUp]
        public void SetUp()
        {
            _vial = AssetDatabase.LoadAssetAtPath<ItemDefinitionSO>(VialPath);
            Assert.IsNotNull(_vial, "找不到净化药剂资产：" + VialPath);
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = _objects.Count - 1; i >= 0; i--)
            {
                if (_objects[i] != null)
                {
                    Object.DestroyImmediate(_objects[i]);
                }
            }

            _objects.Clear();
        }

        // ───────────────────────────── 资产契约 ─────────────────────────────

        [Test]
        public void PurifyVialAsset_UsesReduceCorruption15()
        {
            Assert.AreEqual("consumable_purify_vial", _vial.Id, "净化药剂 id 被改动");
            Assert.AreEqual(ItemCategory.Consumable, _vial.Category, "净化药剂必须是可消耗品");
            Assert.AreEqual(ConsumableEffectType.ReduceCorruption, _vial.effectType,
                            "净化药剂效果类型必须是 ReduceCorruption");
            Assert.AreEqual(VialEffectValue, _vial.effectValue, "净化药剂配置的降腐化数值应为 15");
        }

        // ───────────────────────────── 正常生效 ─────────────────────────────

        [Test]
        public void UseVial_At40Corruption_LowersTo25_AndReports15()
        {
            RunAxesController axes = CreateAxes();
            axes.AddCorruption(40);
            Assert.AreEqual(40, axes.Corruption, "前置条件：腐化应为 40");

            PlayerInventory player = CreatePlayer(axes);
            FillQuickSlot(player, 2);

            int eventCount = 0;
            ItemDefinitionSO notifiedItem = null;
            ConsumableUseResult captured = ConsumableUseResult.None;
            player.ConsumableUsed += (item, result) =>
            {
                eventCount++;
                notifiedItem = item;
                captured = result;
            };

            Assert.IsTrue(player.TryUseQuickSlot(), "随身槽有净化药剂时应能使用");

            Assert.AreEqual(25, axes.Corruption, "腐化 40 使用净化药剂应降到 25");
            Assert.AreEqual(25, player.RunAxesService.Corruption, "RunAxesService 必须反映同一实体上的腐化值");
            Assert.AreEqual(1, eventCount, "使用 1 个药剂应恰好触发一次 ConsumableUsed");
            Assert.AreSame(_vial, notifiedItem, "事件应回传被使用的净化药剂");
            Assert.AreEqual(ConsumableEffectType.ReduceCorruption, captured.EffectType);
            Assert.AreEqual(VialEffectValue, captured.RequestedDelta, "配置值应为 15");
            Assert.AreEqual(VialEffectValue, captured.AppliedDelta, "实际生效值应为 15");
            Assert.IsTrue(captured.Effected, "腐化确实下降时 Effected 必须为 true");
            Assert.IsNotNull(player.Inventory.QuickSlot, "使用 1 个后随身槽仍应剩 1 个");
            Assert.AreEqual(1, player.Inventory.QuickSlot.Count, "随身槽堆叠数量应减 1");
        }

        // ───────────────────────────── 已在永久腐化基底 ─────────────────────────────

        [Test]
        public void UseVial_AtPermanentFloor_StaysAtFloor_AndReportsNoEffect()
        {
            RunAxesController axes = CreateAxes();
            // 注意：SetPermanentCorruptionFloor 会把低于新基底的当前腐化抬到基底，因此这里直接落在 10。
            axes.SetPermanentCorruptionFloor(10);
            Assert.AreEqual(10, axes.Corruption, "前置条件：腐化应正好落在永久基底");
            Assert.AreEqual(10, axes.PermanentCorruptionFloor);

            PlayerInventory player = CreatePlayer(axes);
            FillQuickSlot(player, 1);

            ConsumableUseResult captured = ConsumableUseResult.None;
            player.ConsumableUsed += (item, result) => captured = result;

            Assert.IsTrue(player.TryUseQuickSlot(), "即使效果无效，消耗品也应能被使用（数量照常扣除）");

            Assert.AreEqual(10, axes.Corruption, "腐化已在永久基底，净化药剂不得把它降到基底以下（不许为负）");
            Assert.AreEqual(10, axes.PermanentCorruptionFloor, "药剂不得篡改永久基底");
            Assert.AreEqual(VialEffectValue, captured.RequestedDelta, "配置值仍应回报为 15");
            Assert.AreEqual(0, captured.AppliedDelta, "到基底时实际生效值必须为 0");
            Assert.IsFalse(captured.Effected, "到基底时 Effected 必须为 false，HUD 才能显示中性提示");
            Assert.IsNull(player.Inventory.QuickSlot, "唯一一个药剂用完后随身槽应清空");
        }

        // ───────────────────────────── 接近基底，只降到基底 ─────────────────────────────

        [Test]
        public void UseVial_NearFloor_ClampsToFloor_AndReportsActualDelta()
        {
            RunAxesController axes = CreateAxes();
            axes.SetPermanentCorruptionFloor(10);
            axes.AddCorruption(20 - axes.Corruption); // SetPermanentCorruptionFloor 已把腐化抬到 10
            Assert.AreEqual(20, axes.Corruption, "前置条件：腐化应为 20");

            PlayerInventory player = CreatePlayer(axes);
            FillQuickSlot(player, 1);

            ConsumableUseResult captured = ConsumableUseResult.None;
            player.ConsumableUsed += (item, result) => captured = result;

            Assert.IsTrue(player.TryUseQuickSlot());

            Assert.AreEqual(10, axes.Corruption, "20 - 15 应被永久基底钳到 10，而不是 5");
            Assert.AreEqual(VialEffectValue, captured.RequestedDelta);
            Assert.AreEqual(10, captured.AppliedDelta, "真实降幅应为 10（HUD 要显示真实值而不是配置的 15）");
            Assert.IsTrue(captured.Effected);
        }

        // ───────────────────────────── 夹具 ─────────────────────────────

        private RunAxesController CreateAxes()
        {
            GameObject go = new GameObject("PurifyVialTestAxes");
            _objects.Add(go);

            RunAxesController axes = go.AddComponent<RunAxesController>();
            axes.ResetToDefaults();
            axes.AddCorruption(RunAxesController.AxisMin - axes.Corruption);
            Assert.AreEqual(RunAxesController.AxisMin, axes.Corruption, "测试起点腐化应归零");
            Assert.AreEqual(RunAxesController.AxisMin, axes.PermanentCorruptionFloor, "ResetToDefaults 后基底应为 AxisMin");
            return axes;
        }

        private PlayerInventory CreatePlayer(IRunAxesService axes)
        {
            GameObject go = new GameObject("PurifyVialTestPlayer");
            _objects.Add(go);

            PlayerInventory player = go.AddComponent<PlayerInventory>();
            player.SetRunAxesService(axes);
            Assert.AreSame(axes, player.RunAxesService, "注入的 IRunAxesService 应被优先使用");
            return player;
        }

        private void FillQuickSlot(PlayerInventory player, int count)
        {
            InventoryModel inventory = player.Inventory;
            Assert.IsNull(inventory.QuickSlot, "前置条件：随身槽应为空");
            Assert.AreEqual(count, player.TryCollect(_vial, count), "净化药剂应能全部放入主背包");

            int index = FindSlot(inventory, _vial);
            Assert.GreaterOrEqual(index, 0, "主背包中应能找到净化药剂");
            Assert.IsTrue(inventory.TryMoveToQuickSlot(index), "净化药剂应能移入随身槽");

            Assert.IsNotNull(inventory.QuickSlot);
            Assert.AreEqual(count, inventory.QuickSlot.Count);
        }

        private static int FindSlot(InventoryModel inventory, ItemDefinitionSO item)
        {
            for (int i = 0; i < inventory.Capacity; i++)
            {
                InventorySlotEntry slot = inventory.GetSlot(i);
                if (slot != null && !slot.IsEmpty && ReferenceEquals(slot.Item, item))
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
