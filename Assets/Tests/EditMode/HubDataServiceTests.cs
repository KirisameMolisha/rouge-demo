using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Rouge.Battle.Run;
using Rouge.Core.Data;
using Rouge.Hub.Services;
using Rouge.Save;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Rouge.Tests
{
    /// <summary>
    /// 据点数据服务（M4-Wave1-A）的 EditMode 测试：
    /// 冷启动播种、存档 v2→v3 迁移、仓库变现与欠债扣缴、购买/退回、工作台、
    /// 招募/解雇/除名/疗养、欠债应急新兵、Q/E 配装与下潜上下文。
    /// 全部使用临时存档目录与内存中的 ScriptableObject，不依赖场景与预制体。
    /// </summary>
    [TestFixture]
    public sealed class HubDataServiceTests
    {
        private const string PotionId = "consumable_heal_potion";
        private const string SanityTonicId = "consumable_sanity_tonic";
        private const string RelicId = "item_corrupted_relic";
        private const string UnknownItemId = "item_unknown_definition";
        private const string ExtraSkillId = "skill_q_test_thrust";
        private const string ExtraESkillId = "skill_e_test_guard";

        private readonly List<Object> _createdObjects = new List<Object>();

        private string _saveRoot;
        private SaveService _saveService;
        private HubEconomyConfigSO _economy;
        private InventoryConfigSO _inventoryConfig;
        private Dictionary<string, ItemDefinitionSO> _items;
        private HubDataService _hub;

        [SetUp]
        public void SetUp()
        {
            RunSessionContext.ResetToDefault();
            _createdObjects.Clear();

            _saveRoot = Path.Combine(
                Path.GetTempPath(),
                "RougeHubTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_saveRoot);
            _saveService = new SaveService(_saveRoot);

            _economy = CreateEconomy();
            _inventoryConfig = CreateInventoryConfig();
            _items = new Dictionary<string, ItemDefinitionSO>(StringComparer.Ordinal);
            RegisterItem(PotionId, "治疗药水", ItemCategory.Consumable, 1, 3, 50, 0.3f, ConsumableEffectType.HealHp);
            RegisterItem(SanityTonicId, "理智补剂", ItemCategory.Consumable, 1, 3, 45, 0.6f, ConsumableEffectType.RestoreSanity);
            RegisterItem(RelicId, "腐化圣物", ItemCategory.Loot, 2, 1, 300, 5f, ConsumableEffectType.None);

            _hub = new HubDataService(
                _saveService,
                _economy,
                ResolveItem,
                _inventoryConfig,
                new[] { SaveConstants.DefaultQSkillId, SaveConstants.DefaultESkillId, ExtraSkillId, ExtraESkillId },
                20240101);
        }

        [TearDown]
        public void TearDown()
        {
            RunSessionContext.ResetToDefault();

            for (int i = 0; i < _createdObjects.Count; i++)
            {
                if (_createdObjects[i] != null) Object.DestroyImmediate(_createdObjects[i]);
            }

            _createdObjects.Clear();

            if (string.IsNullOrEmpty(_saveRoot) || !Directory.Exists(_saveRoot)) return;
            try
            {
                Directory.Delete(_saveRoot, true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        // =====================================================================================
        // 冷启动播种与迁移
        // =====================================================================================

        [Test]
        public void LoadSlot_NewSlot_SeedsStarterSuppliesAndJoanna()
        {
            int changedCount = 0;
            _hub.Changed += _ => changedCount++;

            HubOperationResult loaded = _hub.LoadSlot(0);
            Assert.IsTrue(loaded.Success, loaded.Message);
            Assert.AreEqual(0, _hub.SlotIndex);
            Assert.IsTrue(_hub.IsLoaded);

            HubOperationResult seeded = _hub.EnsureSeeded();
            Assert.IsTrue(seeded.Success, seeded.Message);

            Assert.AreEqual(200, _hub.Supplies, "新档应播种 200 物资。");
            Assert.AreEqual(SaveConstants.DefaultStarterMercenaryId, _hub.ActiveMercenaryId);
            Assert.AreEqual(1, _hub.Mercenaries.Count);

            SaveMercenary joanna = _hub.GetMercenary(SaveConstants.DefaultStarterMercenaryId);
            Assert.IsNotNull(joanna);
            Assert.AreEqual(SaveConstants.DefaultStarterMercenaryName, joanna.name);
            Assert.AreEqual(1, joanna.level);
            Assert.AreEqual(0, joanna.experience);
            Assert.AreEqual(0, joanna.corruption);
            Assert.AreEqual(100, joanna.sanity);
            Assert.AreEqual(MercenaryStatus.Available, joanna.status);
            // task-122：新档 Q/E 为空槽，不再预装光切 / 圣光斩。
            Assert.AreEqual(string.Empty, joanna.equippedQSkillId);
            Assert.AreEqual(string.Empty, joanna.equippedESkillId);
            Assert.IsTrue(_hub.Hub.isSeeded);
            Assert.GreaterOrEqual(changedCount, 2, "LoadSlot 与播种落盘都应触发 Changed。");
        }

        [Test]
        public void EnsureSeeded_IsIdempotent_AndDoesNotResetExistingEconomy()
        {
            _hub.LoadSlot(0);
            _hub.EnsureSeeded();

            _hub.Hub.supplies = 777;
            _hub.Hub.isSeeded = true;
            Assert.IsTrue(_hub.Save().Success);

            HubOperationResult seeded = _hub.EnsureSeeded();
            Assert.IsTrue(seeded.Success);
            Assert.AreEqual(777, _hub.Supplies, "已初始化的据点不得被重新播种覆盖。");
            Assert.AreEqual(1, _hub.Mercenaries.Count);
        }

        [Test]
        public void EnsureSeeded_OnMigratedV2Slot_KeepsSuppliesAndPicksExistingMercenary()
        {
            SaveOperationResult written = WriteV2SlotPayload(new
            {
                displayName = "v2 老档",
                playtimeSeconds = 12,
                areaName = "旧区",
                hub = new
                {
                    supplies = 30,
                    mercenaries = new[]
                    {
                        new { id = "merc-v2", name = "旧兵", level = 4, status = 0, experience = 10 },
                    },
                    warehouseItems = new object[0],
                },
            });
            Assert.IsTrue(written.Success, "写入 v2 测试存档失败：" + written.Message);

            HubOperationResult loaded = _hub.LoadSlot(0);
            Assert.IsTrue(loaded.Success, loaded.Message);
            Assert.AreEqual("v2 老档", _hub.SlotData.displayName);
            Assert.AreEqual(30, _hub.Supplies);

            HubOperationResult seeded = _hub.EnsureSeeded();
            Assert.IsTrue(seeded.Success, seeded.Message);
            Assert.AreEqual(30, _hub.Supplies, "v2 老档已有经济数据，不应再播种 200。");
            Assert.AreEqual(1, _hub.Mercenaries.Count, "不应额外插入乔安娜。");
            Assert.AreEqual("merc-v2", _hub.ActiveMercenaryId, "应选中老档里唯一的可出战佣兵。");
            Assert.IsTrue(_hub.Hub.isSeeded);
            Assert.AreEqual(4, _hub.GetMercenary("merc-v2").level);
        }

        [Test]
        public void SaveService_LoadsV2Envelope_ThroughMigration()
        {
            SaveOperationResult written = WriteV2SlotPayload(new
            {
                displayName = "迁移检查",
                hub = new
                {
                    supplies = 11,
                    mercenaries = new[]
                    {
                        new { id = "merc-legacy", name = "遗产兵", level = 2 },
                    },
                },
            });
            Assert.IsTrue(written.Success, written.Message);

            SaveSlotData data;
            SaveError error;
            string message;
            bool loaded = _saveService.TryLoadSlot(0, out data, out error, out message);

            Assert.IsTrue(loaded, "v2 存档应能通过 v2→v3 迁移加载，实际错误：" + error + " / " + message);
            Assert.AreEqual("迁移检查", data.displayName);
            Assert.AreEqual(11, data.hub.supplies);
            Assert.AreEqual(SaveConstants.DefaultQSkillId, data.hub.mercenaries[0].equippedQSkillId);
            Assert.AreEqual(SaveConstants.DefaultESkillId, data.hub.mercenaries[0].equippedESkillId);
            Assert.IsFalse(data.hub.isSeeded);
            Assert.IsNotNull(data.hub.preRunLoadoutItems);
        }

        [Test]
        public void SaveService_MigratesV3MercenaryDebtToHubSnapshot()
        {
            SaveOperationResult written = WriteV3SlotPayload(new
            {
                displayName = "v3 欠债档",
                hub = new
                {
                    supplies = 50,
                    debtAmount = 0,
                    mercenaries = new[]
                    {
                        new { id = "merc-debt-a", name = "欠债甲", isInDebt = true, debtAmount = 120 },
                        new { id = "merc-debt-b", name = "欠债乙", isInDebt = true, debtAmount = 30 },
                        new { id = "merc-clean", name = "清白丙", isInDebt = false, debtAmount = 0 },
                    },
                },
            });
            Assert.IsTrue(written.Success, written.Message);

            SaveSlotData data;
            SaveError error;
            string message;
            bool loaded = _saveService.TryLoadSlot(0, out data, out error, out message);

            Assert.IsTrue(loaded, "v3 存档应能通过 v3→v4 迁移加载，实际错误：" + error + " / " + message);
            // Wave 1-A 起存档版本升到 v5（技能树进度），这里只守护「不得低于 v3→v4 迁移基线」，避免每次升版都改断言。
            Assert.GreaterOrEqual(SaveConstants.CurrentSlotSchemaVersion, 4, "存档版本不得低于 v3→v4 迁移基线。");
            Assert.AreEqual(150, data.hub.debtAmount, "多名佣兵的旧欠债应汇总为玩家级欠债。");
            Assert.IsFalse(data.hub.mercenaries[0].isInDebt, "迁移后旧字段应清零。");
            Assert.AreEqual(0, data.hub.mercenaries[0].debtAmount);
            Assert.IsFalse(data.hub.mercenaries[1].isInDebt);
            Assert.AreEqual(0, data.hub.mercenaries[1].debtAmount);
        }

        [Test]
        public void SaveService_MigrationV3ToV4_DoesNotDoubleCountExistingDebt()
        {
            SaveOperationResult written = WriteV3SlotPayload(new
            {
                displayName = "v3 欠债档·已部分还债",
                hub = new
                {
                    supplies = 50,
                    debtAmount = 400,
                    mercenaries = new[]
                    {
                        new { id = "merc-debt-a", name = "欠债甲", isInDebt = true, debtAmount = 150 },
                    },
                },
            });
            Assert.IsTrue(written.Success, written.Message);

            SaveSlotData data;
            SaveError error;
            string message;
            bool loaded = _saveService.TryLoadSlot(0, out data, out error, out message);

            Assert.IsTrue(loaded, "v3 存档应能通过 v3→v4 迁移加载，实际错误：" + error + " / " + message);
            Assert.AreEqual(400, data.hub.debtAmount, "旧档已有玩家级欠债时应取较大值，避免重复累加。");
            Assert.IsFalse(data.hub.mercenaries[0].isInDebt);
            Assert.AreEqual(0, data.hub.mercenaries[0].debtAmount);
        }

        // =====================================================================================
        // 仓库 / 商店
        // =====================================================================================

        [Test]
        public void SellItem_PaysFullShare_AndSellAllRepaysHalfOfDebt()
        {
            _hub.LoadSlot(0);
            _hub.EnsureSeeded();

            _hub.Hub.warehouseItems.Add(SaveItemStack.Create(RelicId, 2, -1, ItemPlacement.Backpack));
            Assert.IsTrue(_hub.Save().Success);

            Assert.AreEqual(180, _hub.GetSellUnitPrice(RelicId), "300 × 0.6 = 180。");
            Assert.AreEqual(360, _hub.GetWarehouseLiquidationValue());

            HubSellResult single = _hub.SellItem(0, 1);
            Assert.IsTrue(single.Success, single.Message);
            Assert.AreEqual(180, single.TotalRevenue);
            Assert.AreEqual(0, single.DebtRepaid, "单卖不触发欠债扣缴。");
            Assert.AreEqual(1, _hub.Hub.warehouseItems.Count);
            Assert.AreEqual(380, _hub.Supplies);

            SaveMercenary debtor = SaveMercenary.Create("merc-debt", "欠债兵");
            _hub.Hub.mercenaries.Add(debtor);
            _hub.Hub.debtAmount = 100;
            Assert.IsTrue(_hub.Save().Success);

            HubSellResult all = _hub.SellAll();
            Assert.IsTrue(all.Success, all.Message);
            Assert.AreEqual(180, all.TotalRevenue);
            Assert.AreEqual(90, all.DebtRepaid, "一键变现应扣缴 50% 收益还债。");
            Assert.AreEqual(90, all.SuppliesGained);
            Assert.AreEqual(470, _hub.Supplies);
            Assert.AreEqual(10, _hub.Hub.debtAmount, "欠债应记在玩家级 SaveHubSnapshot.debtAmount 上。");
            Assert.AreEqual(0, _hub.Hub.warehouseItems.Count);
        }

        [Test]
        public void SellAll_KeepsItemsWithoutDefinition()
        {
            _hub.LoadSlot(0);
            _hub.EnsureSeeded();

            _hub.Hub.warehouseItems.Add(SaveItemStack.Create(RelicId, 1, -1, ItemPlacement.Backpack));
            _hub.Hub.warehouseItems.Add(SaveItemStack.Create(UnknownItemId, 1, -1, ItemPlacement.Backpack));
            Assert.IsTrue(_hub.Save().Success);

            HubSellResult all = _hub.SellAll();

            Assert.IsTrue(all.Success, all.Message);
            Assert.AreEqual(180, all.TotalRevenue);
            Assert.AreEqual(1, _hub.Hub.warehouseItems.Count, "无法定价的物品应保留，避免静默吞资产。");
            Assert.AreEqual(UnknownItemId, _hub.Hub.warehouseItems[0].itemId);
        }

        [Test]
        public void PurchaseItem_UsesCarrySlot_ThenNeedsConfirmation_ThenBackpack_ThenRefund()
        {
            _hub.LoadSlot(0);
            _hub.EnsureSeeded();

            HubPurchaseResult first = _hub.PurchaseItem(PotionId, 1);
            Assert.IsTrue(first.Success, first.Message);
            Assert.AreEqual(HubPurchaseDestination.CarrySlot, first.Destination);
            Assert.AreEqual(1, first.AddedToCarry);
            Assert.AreEqual(50, first.TotalPrice);
            Assert.AreEqual(150, _hub.Supplies);

            HubPurchaseResult second = _hub.PurchaseItem(PotionId, 2);
            Assert.IsTrue(second.Success, second.Message);
            Assert.AreEqual(HubPurchaseDestination.CarrySlot, second.Destination);
            Assert.AreEqual(2, second.AddedToCarry);
            Assert.AreEqual(50, _hub.Supplies);

            HubPurchaseResult blocked = _hub.PurchaseItem(PotionId, 1);
            Assert.IsFalse(blocked.Success);
            Assert.IsTrue(blocked.NeedsConfirmation);
            Assert.AreEqual(HubError.NeedsConfirmation, blocked.Error);
            Assert.AreEqual(50, blocked.TotalPrice);
            Assert.AreEqual(50, _hub.Supplies, "需要确认时不扣费。");

            HubPurchaseResult overflow = _hub.PurchaseItem(PotionId, 1, true);
            Assert.IsTrue(overflow.Success, overflow.Message);
            Assert.AreEqual(HubPurchaseDestination.Backpack, overflow.Destination);
            Assert.AreEqual(0, overflow.AddedToCarry);
            Assert.AreEqual(1, overflow.AddedToBackpack);
            Assert.AreEqual(0, _hub.Supplies);
            Assert.AreEqual(2, _hub.PreRunLoadoutItems.Count);

            int backpackIndex = FindLoadoutIndex(ItemPlacement.Backpack);
            Assert.GreaterOrEqual(backpackIndex, 0);

            HubOperationResult refunded = _hub.ReturnPreRunItem(backpackIndex);
            Assert.IsTrue(refunded.Success, refunded.Message);
            Assert.AreEqual(50, _hub.Supplies, "右键退回按买价全额返还。");
            Assert.AreEqual(1, _hub.PreRunLoadoutItems.Count);
        }

        [Test]
        public void PurchaseItem_RejectsWhenSuppliesAreInsufficient()
        {
            _hub.LoadSlot(0);
            _hub.EnsureSeeded();
            _hub.Hub.supplies = 0;
            _hub.Save();

            HubPurchaseResult result = _hub.PurchaseItem(PotionId, 1);

            Assert.IsFalse(result.Success);
            Assert.AreEqual(HubError.InsufficientSupplies, result.Error);
            Assert.AreEqual(0, _hub.PreRunLoadoutItems.Count, "失败购买不得产生预装物品。");
        }

        // =====================================================================================
        // 工作台
        // =====================================================================================

        [Test]
        public void Workshop_BuysRealUpgrades_RejectsPlaceholders_AndStopsAtMaxLevel()
        {
            _hub.LoadSlot(0);
            _hub.EnsureSeeded();

            IReadOnlyList<HubWorkshopUpgradeView> views = _hub.GetWorkshopUpgrades();
            Assert.AreEqual(4, views.Count);
            Assert.IsFalse(FindView(views, HubEconomyConfigSO.UpgradeMaxHp).isDisabled);
            Assert.IsTrue(FindView(views, HubEconomyConfigSO.UpgradeBagExpansion).isDisabled);
            Assert.IsTrue(FindView(views, HubEconomyConfigSO.UpgradeQuickSlotExpansion).isDisabled);
            Assert.AreEqual(50, FindView(views, HubEconomyConfigSO.UpgradeMaxHp).nextCost);

            HubOperationResult hp = _hub.PurchaseWorkshopUpgrade(HubEconomyConfigSO.UpgradeMaxHp);
            Assert.IsTrue(hp.Success, hp.Message);
            Assert.AreEqual(150, _hub.Supplies);
            Assert.AreEqual(10, _hub.WorkshopMaxHpBonus);

            HubOperationResult placeholder = _hub.PurchaseWorkshopUpgrade(HubEconomyConfigSO.UpgradeBagExpansion);
            Assert.IsFalse(placeholder.Success);
            Assert.AreEqual(HubError.PlaceholderDisabled, placeholder.Error);
            Assert.AreEqual(150, _hub.Supplies, "占位项不得扣费。");

            HubOperationResult sellBonus = _hub.PurchaseWorkshopUpgrade(HubEconomyConfigSO.UpgradeSellBonus);
            Assert.IsTrue(sellBonus.Success, sellBonus.Message);
            Assert.AreEqual(110, _hub.Supplies);
            Assert.AreEqual(0.05f, _hub.WorkshopSellBonusRatio, 0.0001f);
            Assert.AreEqual(195, _hub.GetSellUnitPrice(RelicId), "300 × (0.6 + 0.05) = 195。");

            _hub.Hub.supplies = 2000;
            _hub.Save();
            for (int i = 0; i < 4; i++)
            {
                HubOperationResult levelUp = _hub.PurchaseWorkshopUpgrade(HubEconomyConfigSO.UpgradeMaxHp);
                Assert.IsTrue(levelUp.Success, levelUp.Message);
            }

            Assert.AreEqual(5, _hub.Hub.GetWorkshopLevel(HubEconomyConfigSO.UpgradeMaxHp));
            Assert.AreEqual(1550, _hub.Supplies);
            Assert.AreEqual(50, _hub.WorkshopMaxHpBonus);

            HubOperationResult maxed = _hub.PurchaseWorkshopUpgrade(HubEconomyConfigSO.UpgradeMaxHp);
            Assert.IsFalse(maxed.Success);
            Assert.AreEqual(HubError.MaxLevelReached, maxed.Error);
        }

        // =====================================================================================
        // 佣兵：招募 / 解雇 / 除名 / 疗养 / 欠债兜底
        // =====================================================================================

        [Test]
        public void Recruit_Dismiss_And_Purge_FollowStatusRules()
        {
            _hub.LoadSlot(0);
            _hub.EnsureSeeded();

            HubRecruitResult recruited = _hub.RecruitMercenary();
            Assert.IsTrue(recruited.Success, recruited.Message);
            Assert.IsFalse(recruited.IsDebtEmergency);
            Assert.AreEqual(199, _hub.Supplies);
            Assert.AreEqual(2, _hub.Mercenaries.Count);
            Assert.IsFalse(string.IsNullOrEmpty(recruited.MercenaryId));
            Assert.IsFalse(string.IsNullOrEmpty(_hub.GetMercenary(recruited.MercenaryId).name));

            HubOperationResult dismissed = _hub.DismissMercenary(recruited.MercenaryId);
            Assert.IsTrue(dismissed.Success, dismissed.Message);
            Assert.AreEqual(1, _hub.Mercenaries.Count);
            Assert.AreEqual(199, _hub.Supplies, "解雇不退款。");

            HubRecruitResult second = _hub.RecruitMercenary();
            Assert.IsTrue(second.Success, second.Message);

            SaveMercenary insane = _hub.GetMercenary(second.MercenaryId);
            insane.status = MercenaryStatus.Insane;
            insane.sanity = 0;
            Assert.IsTrue(_hub.Save().Success);

            HubOperationResult activate = _hub.SetActiveMercenary(second.MercenaryId);
            Assert.IsFalse(activate.Success);
            Assert.AreEqual(HubError.InvalidMercenaryStatus, activate.Error);

            HubOperationResult dismissInsane = _hub.DismissMercenary(second.MercenaryId);
            Assert.IsFalse(dismissInsane.Success);
            Assert.AreEqual(HubError.InvalidMercenaryStatus, dismissInsane.Error);

            HubOperationResult purge = _hub.PurgeMercenary(second.MercenaryId);
            Assert.IsTrue(purge.Success, purge.Message);
            Assert.AreEqual(1, _hub.Mercenaries.Count);

            HubOperationResult purgeAvailable = _hub.PurgeMercenary(SaveConstants.DefaultStarterMercenaryId);
            Assert.IsFalse(purgeAvailable.Success);
            Assert.AreEqual(HubError.InvalidMercenaryStatus, purgeAvailable.Error);
        }

        [Test]
        public void LegacyDeadMercenary_CanBeCleanedUpIdempotently()
        {
            _hub.LoadSlot(0);
            _hub.EnsureSeeded();

            SaveMercenary joanna = _hub.GetMercenary(SaveConstants.DefaultStarterMercenaryId);
            joanna.status = MercenaryStatus.Dead;
            Assert.IsTrue(_hub.Save().Success);

            HubOperationResult dismissed = _hub.DismissMercenary(SaveConstants.DefaultStarterMercenaryId);
            Assert.IsTrue(dismissed.Success, "M7：旧档真死佣兵允许直接清理名册。" + dismissed.Message);
            Assert.AreEqual(0, _hub.Mercenaries.Count);

            HubOperationResult again = _hub.PurgeMercenary(SaveConstants.DefaultStarterMercenaryId);
            Assert.IsTrue(again.Success, "M7：名册已无该佣兵时应幂等成功。");
            Assert.AreEqual(0, _hub.Mercenaries.Count);

            HubRecruitResult recruited = _hub.RecruitMercenary();
            Assert.IsTrue(recruited.Success, recruited.Message);
            SaveMercenary dead = _hub.GetMercenary(recruited.MercenaryId);
            dead.status = MercenaryStatus.Dead;
            Assert.IsTrue(_hub.Save().Success);

            HubOperationResult purged = _hub.PurgeMercenary(recruited.MercenaryId);
            Assert.IsTrue(purged.Success, "M7：真死应可走除名路径。" + purged.Message);
            Assert.IsNull(_hub.GetMercenary(recruited.MercenaryId));
        }

        [Test]
        public void SendToSanatorium_Charges_RecoversStats_AndBlocksSecondTime()
        {
            _hub.LoadSlot(0);
            _hub.EnsureSeeded();

            SaveMercenary joanna = _hub.GetMercenary(SaveConstants.DefaultStarterMercenaryId);
            joanna.corruption = 40;
            joanna.sanity = 50;
            joanna.permanentCorruptionFloor = 10;
            Assert.IsTrue(_hub.Save().Success);

            HubOperationResult sent = _hub.SendToSanatorium(SaveConstants.DefaultStarterMercenaryId);
            Assert.IsTrue(sent.Success, sent.Message);
            Assert.AreEqual(199, _hub.Supplies);

            joanna = _hub.GetMercenary(SaveConstants.DefaultStarterMercenaryId);
            Assert.AreEqual(MercenaryStatus.Recovering, joanna.status);
            Assert.AreEqual(2, joanna.recoveryRunsRemaining);
            Assert.AreEqual(51, joanna.sanity);
            // 40 - 30 = 10，正好落在该用例设置 permanentCorruptionFloor = 10 上：同时验证 −30 与基底钳制。
            Assert.AreEqual(10, joanna.corruption);

            HubOperationResult again = _hub.SendToSanatorium(SaveConstants.DefaultStarterMercenaryId);
            Assert.IsFalse(again.Success);
            Assert.AreEqual(HubError.InvalidMercenaryStatus, again.Error);
            Assert.AreEqual(199, _hub.Supplies);

            SaveSlotData saved = LoadSlot(0);
            SaveMercenary persisted = saved.hub.FindMercenary(SaveConstants.DefaultStarterMercenaryId);
            Assert.AreEqual(MercenaryStatus.Recovering, persisted.status);
            Assert.AreEqual(2, persisted.recoveryRunsRemaining);
        }

        [Test]
        public void SendToSanatorium_RespectsPermanentCorruptionFloor()
        {
            _hub.LoadSlot(0);
            _hub.EnsureSeeded();

            SaveMercenary joanna = _hub.GetMercenary(SaveConstants.DefaultStarterMercenaryId);
            joanna.corruption = 10;
            joanna.permanentCorruptionFloor = 10;
            _hub.Save();

            Assert.IsTrue(_hub.SendToSanatorium(SaveConstants.DefaultStarterMercenaryId).Success);

            Assert.AreEqual(10, _hub.GetMercenary(SaveConstants.DefaultStarterMercenaryId).corruption);
        }

        [Test]
        public void EnsureDebtEmergencyRecruit_WhenBroke_CreatesDebtor()
        {
            _hub.LoadSlot(0);
            _hub.EnsureSeeded();

            SaveMercenary joanna = _hub.GetMercenary(SaveConstants.DefaultStarterMercenaryId);
            joanna.status = MercenaryStatus.Recovering;
            joanna.recoveryRunsRemaining = 2;
            _hub.Hub.supplies = 0;
            _hub.Hub.activeMercenaryId = string.Empty;
            _hub.Hub.warehouseItems.Clear();
            Assert.IsTrue(_hub.Save().Success);

            HubRecruitResult emergency = _hub.EnsureDebtEmergencyRecruit();

            Assert.IsTrue(emergency.Success, emergency.Message);
            Assert.IsTrue(emergency.IsDebtEmergency);
            Assert.AreEqual(0, emergency.Cost);
            Assert.AreEqual(2, _hub.Mercenaries.Count);
            Assert.AreEqual(emergency.MercenaryId, _hub.ActiveMercenaryId);

            SaveMercenary debtor = _hub.GetMercenary(emergency.MercenaryId);
            Assert.IsFalse(debtor.isInDebt, "玩家级欠债模型下，佣兵自身不再带欠债标记。");
            Assert.AreEqual(0, debtor.debtAmount);
            Assert.AreEqual(_economy.RecruitCost, _hub.Hub.debtAmount);
            Assert.IsTrue(_hub.HasDebt);
        }

        [Test]
        public void EnsureDebtEmergencyRecruit_WhenLiquidAssetsEnough_AsksForManualRecruit()
        {
            _hub.LoadSlot(0);
            _hub.EnsureSeeded();

            SaveMercenary joanna = _hub.GetMercenary(SaveConstants.DefaultStarterMercenaryId);
            joanna.status = MercenaryStatus.Recovering;
            joanna.recoveryRunsRemaining = 2;
            _hub.Hub.supplies = 0;
            _hub.Hub.activeMercenaryId = string.Empty;
            _hub.Hub.warehouseItems.Clear();
            _hub.Hub.warehouseItems.Add(SaveItemStack.Create(RelicId, 1, -1, ItemPlacement.Backpack));
            Assert.IsTrue(_hub.Save().Success);

            HubRecruitResult result = _hub.EnsureDebtEmergencyRecruit();

            Assert.IsFalse(result.Success);
            Assert.AreEqual(HubError.NeedsRecruit, result.Error);
            Assert.AreEqual(1, _hub.Mercenaries.Count, "资产足够时不得免费发欠债新兵。");
        }

        // =====================================================================================
        // 配装与下潜
        // =====================================================================================

        [Test]
        public void AssignSkills_ValidatesAgainstAvailablePool_AndPersists()
        {
            _hub.LoadSlot(0);
            _hub.EnsureSeeded();

            HubOperationResult ok = _hub.AssignSkills(
                SaveConstants.DefaultStarterMercenaryId,
                ExtraSkillId,
                ExtraESkillId);
            Assert.IsTrue(ok.Success, ok.Message);

            HubOperationResult unknown = _hub.AssignSkills(
                SaveConstants.DefaultStarterMercenaryId,
                "skill_q_not_in_pool",
                ExtraESkillId);
            Assert.IsFalse(unknown.Success);
            Assert.AreEqual(HubError.InvalidArgument, unknown.Error);

            HubOperationResult empty = _hub.AssignSkills(
                SaveConstants.DefaultStarterMercenaryId,
                string.Empty,
                ExtraESkillId);
            Assert.IsFalse(empty.Success);
            Assert.AreEqual(HubError.InvalidArgument, empty.Error);

            SaveSlotData saved = LoadSlot(0);
            SaveMercenary savedMercenary = saved.hub.FindMercenary(SaveConstants.DefaultStarterMercenaryId);
            Assert.AreEqual(ExtraSkillId, savedMercenary.equippedQSkillId);
            Assert.AreEqual(ExtraESkillId, savedMercenary.equippedESkillId);
        }

        /// <summary>
        /// task-122：新档 Q/E 必须是空槽；未在技能树点亮 u9 光切 / u23 圣光斩前装配必须被拒，
        /// 解锁节点落盘后才允许装配（保证「先解锁再装配」链条成立）。
        /// </summary>
        [Test]
        public void NewSlot_QESlotsStayEmpty_UntilSkillTreeUnlocked()
        {
            _hub.LoadSlot(0);
            _hub.EnsureSeeded();

            SaveMercenary joanna = _hub.GetMercenary(SaveConstants.DefaultStarterMercenaryId);
            Assert.IsNotNull(joanna);
            Assert.AreEqual(string.Empty, joanna.equippedQSkillId);
            Assert.AreEqual(string.Empty, joanna.equippedESkillId);

            HubOperationResult locked = _hub.AssignSkills(
                SaveConstants.DefaultStarterMercenaryId,
                SaveConstants.DefaultQSkillId,
                SaveConstants.DefaultESkillId);
            Assert.IsFalse(locked.Success, "未解锁时装配应失败。");
            StringAssert.Contains("技能树", locked.Message);
            Assert.AreEqual(string.Empty, joanna.equippedQSkillId);
            Assert.AreEqual(string.Empty, joanna.equippedESkillId);

            // 模拟战斗内升级解锁（正式流程由 PlayerSkillTreeService 在结算时写回节点）。
            if (joanna.unlockedSkillNodeIds == null)
            {
                joanna.unlockedSkillNodeIds = new List<string>();
            }

            joanna.unlockedSkillNodeIds.Add("u9");
            joanna.unlockedSkillNodeIds.Add("u23");
            Assert.IsTrue(_hub.Save().Success);

            HubOperationResult unlocked = _hub.AssignSkills(
                SaveConstants.DefaultStarterMercenaryId,
                SaveConstants.DefaultQSkillId,
                SaveConstants.DefaultESkillId);
            Assert.IsTrue(unlocked.Success, unlocked.Message);
            Assert.AreEqual(SaveConstants.DefaultQSkillId, joanna.equippedQSkillId);
            Assert.AreEqual(SaveConstants.DefaultESkillId, joanna.equippedESkillId);
        }

        [Test]
        public void PrepareDeployment_WritesRunSessionContext()
        {
            _hub.LoadSlot(0);
            _hub.EnsureSeeded();
            Assert.IsTrue(_hub.PurchaseItem(PotionId, 1).Success);
            Assert.IsTrue(_hub.PurchaseWorkshopUpgrade(HubEconomyConfigSO.UpgradeMaxHp).Success);

            HubDeployResult deploy = _hub.PrepareDeployment(0);

            Assert.IsTrue(deploy.Success, deploy.Message);
            Assert.AreEqual(0, deploy.SlotIndex);
            Assert.AreEqual(SaveConstants.DefaultStarterMercenaryId, deploy.MercenaryId);
            // task-122：新档空槽出击，下潜载荷不得回填默认技能。
            Assert.AreEqual(string.Empty, deploy.QSkillId);
            Assert.AreEqual(string.Empty, deploy.ESkillId);
            Assert.AreEqual(10, deploy.WorkshopMaxHpBonus);
            Assert.AreEqual(1, deploy.LoadoutItemCount);

            Assert.AreEqual(0, RunSessionContext.ActiveSlotIndex);
            Assert.AreEqual(SaveConstants.DefaultStarterMercenaryId, RunSessionContext.ActiveMercenaryId);
            Assert.AreEqual(string.Empty, RunSessionContext.EquippedQSkillId);
            Assert.AreEqual(string.Empty, RunSessionContext.EquippedESkillId);
            Assert.AreEqual(10, RunSessionContext.WorkshopMaxHpBonus);
            Assert.IsTrue(RunSessionContext.HasPreRunLoadout);
            Assert.AreEqual(1, RunSessionContext.PreRunLoadoutCount);
            Assert.AreEqual(ItemPlacement.CarrySlot, RunSessionContext.PreRunLoadoutItems[0].placement);
        }

        [Test]
        public void PrepareDeployment_SpillsPreRunLoadoutOnlyOnce()
        {
            _hub.LoadSlot(0);
            _hub.EnsureSeeded();
            _hub.Hub.preRunLoadoutItems.Add(SaveItemStack.Create(PotionId, 1, -1, ItemPlacement.CarrySlot));
            _hub.Save();

            Assert.IsTrue(_hub.PrepareDeployment(0).Success);

            SaveSlotData saved = LoadSlot(0);
            Assert.AreEqual(1, saved.hub.preRunLoadoutItems.Count);
            Assert.AreEqual(1, saved.hub.preRunLoadoutItems[0].count);
        }

        // =====================================================================================
        // 辅助
        // =====================================================================================

        private SaveOperationResult WriteV2SlotPayload(object payload)
        {
            MethodInfo writePayload = typeof(SaveService).GetMethod(
                "WritePayload",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(writePayload, "未找到 SaveService.WritePayload（离线静态检查用）。");

            Type kindType = typeof(SaveService).Assembly.GetType("Rouge.Save.SaveKind", true);
            object slotKind = Enum.Parse(kindType, "Slot");

            object result = writePayload.Invoke(
                _saveService,
                new object[] { _saveService.GetSlotFilePath(0), slotKind, 2, payload });
            return (SaveOperationResult)result;
        }

        private SaveOperationResult WriteV3SlotPayload(object payload)
        {
            MethodInfo writePayload = typeof(SaveService).GetMethod(
                "WritePayload",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(writePayload, "未找到 SaveService.WritePayload（离线静态检查用）。");

            Type kindType = typeof(SaveService).Assembly.GetType("Rouge.Save.SaveKind", true);
            object slotKind = Enum.Parse(kindType, "Slot");

            object result = writePayload.Invoke(
                _saveService,
                new object[] { _saveService.GetSlotFilePath(0), slotKind, 3, payload });
            return (SaveOperationResult)result;
        }

        private SaveSlotData LoadSlot(int slotIndex)
        {
            SaveSlotData data;
            SaveError error;
            string message;
            bool loaded = _saveService.TryLoadSlot(slotIndex, out data, out error, out message);
            Assert.IsTrue(loaded, "读取存档槽失败：" + error + " / " + message);
            return data;
        }

        private int FindLoadoutIndex(ItemPlacement placement)
        {
            IReadOnlyList<SaveItemStack> loadout = _hub.PreRunLoadoutItems;
            for (int i = 0; i < loadout.Count; i++)
            {
                if (loadout[i] != null && loadout[i].placement == placement) return i;
            }

            return -1;
        }

        private static HubWorkshopUpgradeView FindView(
            IReadOnlyList<HubWorkshopUpgradeView> views,
            string upgradeId)
        {
            for (int i = 0; i < views.Count; i++)
            {
                if (views[i] != null && views[i].id == upgradeId) return views[i];
            }

            Assert.Fail("工作台面板缺少条目：" + upgradeId);
            return null;
        }

        private ItemDefinitionSO ResolveItem(string itemId)
        {
            ItemDefinitionSO item;
            return itemId != null && _items.TryGetValue(itemId, out item) ? item : null;
        }

        private void RegisterItem(
            string id,
            string displayName,
            ItemCategory category,
            int slotSize,
            int maxStack,
            int baseValue,
            float weight,
            ConsumableEffectType effectType)
        {
            ItemDefinitionSO item = ScriptableObject.CreateInstance<ItemDefinitionSO>();
            item.id = id;
            item.displayName = displayName;
            item.category = category;
            item.slotSize = slotSize;
            item.maxStack = maxStack;
            item.baseValue = baseValue;
            item.weight = weight;
            item.effectType = effectType;
            item.effectValue = 30;
            _createdObjects.Add(item);
            _items[id] = item;
        }

        private HubEconomyConfigSO CreateEconomy()
        {
            HubEconomyConfigSO economy = ScriptableObject.CreateInstance<HubEconomyConfigSO>();
            economy.initialSupplies = 200;
            economy.sellPriceRatio = 0.6f;
            economy.buyPriceRatio = 1f;
            economy.recruitCost = 1;
            economy.sanatoriumCost = 1;
            economy.sanatoriumDurationRuns = 2;
            economy.sanatoriumSanityGain = 1;
            economy.sanatoriumCorruptionReduce = 30;
            economy.debtRepayRatio = 0.5f;
            economy.workshopUpgrades = HubEconomyConfigSO.CreateDefaultUpgrades();
            _createdObjects.Add(economy);
            return economy;
        }

        private InventoryConfigSO CreateInventoryConfig()
        {
            InventoryConfigSO config = ScriptableObject.CreateInstance<InventoryConfigSO>();
            config.mainCapacity = 6;
            config.safeSlotCount = 2;
            config.quickSlotCount = 1;
            config.maxWeight = 100;
            _createdObjects.Add(config);
            return config;
        }
    }
}
