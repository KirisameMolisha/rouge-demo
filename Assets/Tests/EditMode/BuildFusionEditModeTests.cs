using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Rouge.Battle.Inventory;
using Rouge.Battle.Player;
using Rouge.Battle.UI;
using Rouge.Core.Data;
using UnityEditor;
using UnityEngine;

namespace Rouge.Tests
{
    /// <summary>
    /// ▸ Wave A（task-55）EditMode 验收：占格 Build 的「同名同级融合升阶」「等级保留」「满级不融合」
    ///   「背包满仍可融合」「占格替换与重量重算」，以及 6 条 Build 资产的目录契约。
    ///   全部用真实资产（BuildCatalog.asset）驱动，避免测试里再写一套数值。
    /// </summary>
    [TestFixture]
    public sealed class BuildFusionEditModeTests
    {
        private const string CatalogPath = "Assets/ScriptableObjects/Builds/BuildCatalog.asset";

        private readonly List<Object> _created = new List<Object>();
        private readonly List<GameObject> _objects = new List<GameObject>();

        private BuildCatalogSO _catalog;
        private ItemDefinitionSO _holyL1;
        private ItemDefinitionSO _holyL2;
        private ItemDefinitionSO _holyL3;
        private ItemDefinitionSO _ironL1;
        private ItemDefinitionSO _ironL2;
        private ItemDefinitionSO _ironL3;

        [SetUp]
        public void SetUp()
        {
            _catalog = AssetDatabase.LoadAssetAtPath<BuildCatalogSO>(CatalogPath);
            Assert.IsNotNull(_catalog, "缺少 Build 目录资产：" + CatalogPath);
            Assert.AreEqual(6, _catalog.Builds.Count, DescribeCatalog());

            _holyL1 = _catalog.FindById("build_holy_charm");
            _holyL2 = _catalog.FindById("build_holy_charm_l2");
            _holyL3 = _catalog.FindById("build_holy_charm_l3");
            _ironL1 = _catalog.FindById("build_iron_guard");
            _ironL2 = _catalog.FindById("build_iron_guard_l2");
            _ironL3 = _catalog.FindById("build_iron_guard_l3");

            Assert.IsNotNull(_holyL1, "目录缺少 build_holy_charm：" + DescribeCatalog());
            Assert.IsNotNull(_holyL2, "目录缺少 build_holy_charm_l2");
            Assert.IsNotNull(_holyL3, "目录缺少 build_holy_charm_l3");
            Assert.IsNotNull(_ironL1, "目录缺少 build_iron_guard");
            Assert.IsNotNull(_ironL2, "目录缺少 build_iron_guard_l2");
            Assert.IsNotNull(_ironL3, "目录缺少 build_iron_guard_l3");

            BuildCatalogSO.SetActive(null);
        }

        [TearDown]
        public void TearDown()
        {
            BuildCatalogSO.SetActive(null);

            for (int i = 0; i < _objects.Count; i++)
            {
                if (_objects[i] != null)
                {
                    Object.DestroyImmediate(_objects[i]);
                }
            }

            for (int i = 0; i < _created.Count; i++)
            {
                if (_created[i] != null)
                {
                    Object.DestroyImmediate(_created[i]);
                }
            }

            _objects.Clear();
            _created.Clear();
        }

        // ───────────────────────────── 行为 ─────────────────────────────

        [Test]
        public void Fusion_SameFamilySameLevel_UpgradesInPlaceAndKeepsOneSlot()
        {
            PlayerInventory player = CreatePlayerInventory();

            int fusedCount = 0;
            ItemDefinitionSO fusedFrom = null;
            ItemDefinitionSO fusedTo = null;
            player.BuildFused += (from, to) =>
            {
                fusedCount++;
                fusedFrom = from;
                fusedTo = to;
            };

            int collectedCount = 0;
            player.ItemCollected += _ => collectedCount++;

            Assert.AreEqual(1, player.TryCollect(_holyL1, 1), "第一次拾取应普通入包");
            Assert.AreEqual(1, player.UsedSlots);
            Assert.AreEqual(1, collectedCount, "普通拾取应触发一次 ItemCollected");
            Assert.AreEqual(1.5f, player.CurrentTotalWeight, 0.0001f, "L1 单件重量应为 1.5");

            Assert.AreEqual(1, player.TryCollect(_holyL1, 1), "第二次拾取应融合成功");

            Assert.AreEqual(1, fusedCount, "每次融合只触发一次 BuildFused");
            Assert.AreSame(_holyL1, fusedFrom, "BuildFused 的第一个参数应为背包内被融合的那件");
            Assert.AreSame(_holyL2, fusedTo, "BuildFused 的第二个参数应为升阶后的那件");
            Assert.AreEqual(1, collectedCount, "融合不应再触发 ItemCollected");

            Assert.AreEqual(1, player.UsedSlots, "融合后仍应只占 1 格");
            Assert.AreEqual(player.Capacity - 1, player.FreeSlots, "融合后应只空出 Capacity-1 格");

            InventorySlotEntry slot = player.Inventory.GetSlot(0);
            Assert.IsNotNull(slot);
            Assert.AreSame(_holyL2, slot.Item, "格内物品应升级为 L2");
            Assert.AreEqual(1, slot.Count);
            Assert.AreEqual(1, slot.OccupiedSlotCount, "融合后仍只占 1 格");
            Assert.AreEqual(_holyL2.Weight, player.CurrentTotalWeight, 0.0001f, "融合后重量应按新 SO 重算");
        }

        [Test]
        public void Fusion_MaxLevelBuild_DoesNotFuseAndOccupiesTwoSlots()
        {
            PlayerInventory player = CreatePlayerInventory();

            int fusedCount = 0;
            player.BuildFused += (_, __) => fusedCount++;

            Assert.AreEqual(1, player.TryCollect(_holyL3, 1));
            Assert.AreEqual(1, player.TryCollect(_holyL3, 1));

            Assert.AreEqual(0, fusedCount, "满级 Build 不应再融合");
            Assert.AreEqual(2, player.UsedSlots, "满级的两件应各自占格");
            Assert.AreSame(_holyL3, player.Inventory.GetSlot(0).Item);
            Assert.AreSame(_holyL3, player.Inventory.GetSlot(1).Item);
        }

        [Test]
        public void Fusion_WhenBagIsFull_StillSucceedsIfTargetExists()
        {
            PlayerInventory player = CreatePlayerInventory();

            Assert.AreEqual(1, player.TryCollect(_holyL1, 1));
            for (int i = 0; i < player.Capacity - 1; i++)
            {
                Assert.AreEqual(1, player.TryCollect(CreateLootItem("junk_fill_" + i, 0.5f), 1));
            }

            Assert.AreEqual(player.Capacity, player.UsedSlots);
            Assert.AreEqual(0, player.FreeSlots, "前置条件：背包已满");

            int fusedCount = 0;
            player.BuildFused += (_, __) => fusedCount++;

            Assert.AreEqual(1, player.TryCollect(_holyL1, 1), "背包满但存在可融合目标时应融合成功");
            Assert.AreEqual(1, fusedCount);
            Assert.AreEqual(player.Capacity, player.UsedSlots, "融合不占新格，UsedSlots 保持不变");
            Assert.AreEqual(0, player.FreeSlots);

            Assert.AreEqual(0, CountItems(player, _holyL1), "融合后背包内不应再有 L1");
            Assert.AreEqual(1, CountItems(player, _holyL2), "融合后背包内应恰有 1 件 L2");
        }

        [Test]
        public void Collect_WhenBagIsFullWithoutFusionTarget_ReturnsZero()
        {
            PlayerInventory player = CreatePlayerInventory();

            for (int i = 0; i < player.Capacity; i++)
            {
                Assert.AreEqual(1, player.TryCollect(CreateLootItem("junk_full_" + i, 0.5f), 1));
            }

            Assert.AreEqual(0, player.FreeSlots, "前置条件：背包已满");

            int collectedCount = 0;
            player.ItemCollected += _ => collectedCount++;

            Assert.AreEqual(0, player.TryCollect(_ironL2, 1), "满包且无可融合目标应拒收");
            Assert.AreEqual(0, collectedCount, "拒收不应触发 ItemCollected");
            Assert.AreEqual(player.Capacity, player.UsedSlots);
            Assert.AreEqual(0, CountItems(player, _ironL2));
        }

        [Test]
        public void Collect_DroppedThenRepickedBuild_KeepsItsLevel()
        {
            PlayerInventory player = CreatePlayerInventory();

            Assert.AreEqual(1, player.TryCollect(_holyL1, 1));
            Assert.AreEqual(1, player.TryCollect(_holyL1, 1));
            Assert.AreEqual(1, player.UsedSlots);

            ItemDefinitionSO dropped;
            int droppedCount;
            Assert.IsTrue(player.Inventory.TryDropFromSlot(0, out dropped, out droppedCount));
            Assert.AreSame(_holyL2, dropped, "掉落物应保留融合后的 SO（等级随 SO 走）");
            Assert.AreEqual(1, droppedCount);
            Assert.AreEqual(0, player.UsedSlots);
            Assert.AreEqual(0f, player.CurrentTotalWeight, 0.0001f);

            Assert.AreEqual(1, player.TryCollect(dropped, droppedCount), "重新拾取应成功");
            InventorySlotEntry slot = player.Inventory.GetSlot(0);
            Assert.IsNotNull(slot);
            Assert.AreSame(_holyL2, slot.Item);
            Assert.AreEqual(2, slot.Item.BuildLevel, "重新拾取后等级仍为 2");
        }

        [Test]
        public void TryReplaceSlotItem_SameWidth_RecomputesWeightAndKeepsCount()
        {
            InventoryModel model = CreateInventoryModel();
            ItemDefinitionSO light = CreateLootItem("test_light", 1f);
            ItemDefinitionSO heavy = CreateLootItem("test_heavy", 2.5f);

            int remaining;
            Assert.IsTrue(model.TryAddItem(light, 3, out remaining));
            Assert.AreEqual(0, remaining);
            Assert.AreEqual(3f, model.CurrentTotalWeight, 0.0001f);

            int changedCount = 0;
            model.OnInventoryChanged += () => changedCount++;

            string error;
            Assert.IsTrue(model.TryReplaceSlotItem(0, heavy, out error), error);
            Assert.AreEqual(string.Empty, error);
            Assert.IsTrue(changedCount > 0, "替换成功后应触发 OnInventoryChanged");
            Assert.AreEqual(7.5f, model.CurrentTotalWeight, 0.0001f, "重量应按新物品重算");

            InventorySlotEntry slot = model.GetSlot(0);
            Assert.AreSame(heavy, slot.Item);
            Assert.AreEqual(3, slot.Count, "替换应保留原数量");

            // 宽度不一致：拒绝且完全不改状态。
            ItemDefinitionSO wide = CreateLootItem("test_wide", 1f);
            wide.slotSize = 2;
            Assert.IsFalse(model.TryReplaceSlotItem(0, wide, out error));
            Assert.IsFalse(string.IsNullOrEmpty(error), "失败时应给出中文错误信息");
            Assert.AreSame(heavy, model.GetSlot(0).Item);
            Assert.AreEqual(7.5f, model.CurrentTotalWeight, 0.0001f);
        }

        [Test]
        public void PlayerMotorAndCombat_ExposeAggregatorReflectionSetters()
        {
            Assert.IsNotNull(
                typeof(PlayerMotor).GetMethod(
                    "SetBuildSpeedMultiplier",
                    BindingFlags.Instance | BindingFlags.Public,
                    null,
                    new[] { typeof(float) },
                    null),
                "PlayerStatAggregator 反射约定缺失：PlayerMotor.SetBuildSpeedMultiplier(float)");

            Assert.IsNotNull(
                typeof(PlayerCombat).GetMethod(
                    "SetDamageMultiplier",
                    BindingFlags.Instance | BindingFlags.Public,
                    null,
                    new[] { typeof(float) },
                    null),
                "PlayerStatAggregator 反射约定缺失：PlayerCombat.SetDamageMultiplier(float)");
        }

        // ─────────────────── task-66：整叠 / 宝箱收取也要融合 ───────────────────

        [Test]
        public void Collect_WholeStackOfTwoBuilds_FusesIntoOneHigherLevel()
        {
            PlayerInventory player = CreatePlayerInventory();

            int fusedCount = 0;
            ItemDefinitionSO fusedFrom = null;
            ItemDefinitionSO fusedTo = null;
            player.BuildFused += (from, to) =>
            {
                fusedCount++;
                fusedFrom = from;
                fusedTo = to;
            };

            // 宝箱 / 尸体 / 自动收取都是「一次 TryCollect(item, 整叠件数)」。
            Assert.AreEqual(2, player.TryCollect(_holyL1, 2), "整叠 2 件应全部被接收");

            Assert.AreEqual(1, fusedCount, "整叠 2 件同级 Build 应融合一次");
            Assert.AreSame(_holyL1, fusedFrom);
            Assert.AreSame(_holyL2, fusedTo);

            Assert.AreEqual(1, player.UsedSlots, "融合后只应占 1 格");
            Assert.AreSame(_holyL2, player.Inventory.GetSlot(0).Item);
            Assert.AreEqual(0, CountItems(player, _holyL1), "背包内不应残留 L1");
            Assert.AreEqual(1, CountItems(player, _holyL2));
            Assert.AreEqual(_holyL2.Weight, player.CurrentTotalWeight, 0.0001f);
        }

        [Test]
        public void Collect_WholeStackOfThree_LeavesOneBasePlusOneUpgraded()
        {
            PlayerInventory player = CreatePlayerInventory();

            Assert.AreEqual(3, player.TryCollect(_holyL1, 3));

            Assert.AreEqual(2, player.UsedSlots, "3 件同级应为 L2 + L1 两格");
            Assert.AreEqual(1, CountItems(player, _holyL2));
            Assert.AreEqual(1, CountItems(player, _holyL1));
        }

        [Test]
        public void Collect_WholeStackOfFour_CascadesToMaxLevel()
        {
            PlayerInventory player = CreatePlayerInventory();

            int fusedCount = 0;
            player.BuildFused += (_, __) => fusedCount++;

            Assert.AreEqual(4, player.TryCollect(_holyL1, 4));

            Assert.AreEqual(3, fusedCount, "4×L1 应触发 3 次融合（2 次 L1→L2 + 1 次 L2→L3）");
            Assert.AreEqual(1, player.UsedSlots, "4 件同级应收敛成 1 格");
            Assert.AreSame(_holyL3, player.Inventory.GetSlot(0).Item, "应升到满级 L3");
        }

        [Test]
        public void Collect_StackPlusExistingBase_ReachesMaxLevel()
        {
            PlayerInventory player = CreatePlayerInventory();

            Assert.AreEqual(1, player.TryCollect(_holyL1, 1));
            Assert.AreEqual(1, player.UsedSlots);

            // 背包已有 1 件 L1，再从宝箱收一整叠 3 件 → 合计 4 件 L1 → L3。
            Assert.AreEqual(3, player.TryCollect(_holyL1, 3));

            Assert.AreEqual(1, player.UsedSlots);
            Assert.AreSame(_holyL3, player.Inventory.GetSlot(0).Item);
            Assert.AreEqual(0, CountItems(player, _holyL1));
        }

        [Test]
        public void Collect_StackWhenBagFullWithoutTarget_AcceptsNothing()
        {
            PlayerInventory player = CreatePlayerInventory();
            for (int i = 0; i < player.Capacity; i++)
            {
                Assert.AreEqual(1, player.TryCollect(CreateLootItem("junk_stack_full_" + i, 0.5f), 1));
            }

            Assert.AreEqual(0, player.FreeSlots, "前置条件：背包已满");

            int fusedCount = 0;
            player.BuildFused += (_, __) => fusedCount++;

            Assert.AreEqual(0, player.TryCollect(_holyL1, 2), "满包且无可融合目标应整批拒收");
            Assert.AreEqual(0, fusedCount);
            Assert.AreEqual(player.Capacity, player.UsedSlots);
            Assert.AreEqual(0, CountItems(player, _holyL1), "拒收不应留下任何散件");
            Assert.AreEqual(0, CountItems(player, _holyL2));
        }

        [Test]
        public void Collect_StackWithSingleFreeSlot_PrefersFusingPairOverLooseItem()
        {
            PlayerInventory player = CreatePlayerInventory();
            for (int i = 0; i < player.Capacity - 1; i++)
            {
                Assert.AreEqual(1, player.TryCollect(CreateLootItem("junk_stack_one_free_" + i, 0.5f), 1));
            }

            Assert.AreEqual(1, player.FreeSlots, "前置条件：只剩 1 格");

            // 只剩 1 格时：优先把 2 件配成 1 件 L2 塞进去，而不是先塞 1 件散装 L1。
            Assert.AreEqual(2, player.TryCollect(_holyL1, 3), "应只接收能装下的 2 件");

            Assert.AreEqual(0, player.FreeSlots);
            Assert.AreEqual(1, CountItems(player, _holyL2), "应优先产出 1 件 L2");
            Assert.AreEqual(0, CountItems(player, _holyL1), "不应留下散装 L1");
        }

        [Test]
        public void Collect_StackAtMaxLevel_DoesNotFuse()
        {
            PlayerInventory player = CreatePlayerInventory();

            int fusedCount = 0;
            player.BuildFused += (_, __) => fusedCount++;

            Assert.AreEqual(2, player.TryCollect(_holyL3, 2));
            Assert.AreEqual(0, fusedCount, "满级 Build 整叠收取也不应融合");
            Assert.AreEqual(2, player.UsedSlots);
        }

        [Test]
        public void Collect_StackOfOtherFamily_DoesNotCrossFuse()
        {
            PlayerInventory player = CreatePlayerInventory();

            Assert.AreEqual(1, player.TryCollect(_ironL1, 1));

            int fusedCount = 0;
            ItemDefinitionSO fusedTo = null;
            player.BuildFused += (_, to) =>
            {
                fusedCount++;
                fusedTo = to;
            };

            // 背包里是铁卫 L1，收 2 件圣洁护符 L1：只应内部升阶，不得与铁卫串族。
            Assert.AreEqual(2, player.TryCollect(_holyL1, 2));

            Assert.AreEqual(1, fusedCount, "只应发生 1 次（护符内部）融合");
            Assert.AreSame(_holyL2, fusedTo);
            Assert.AreEqual(1, CountItems(player, _ironL1), "铁卫 L1 不应被吃掉");
            Assert.AreEqual(1, CountItems(player, _holyL2));
            Assert.AreEqual(2, player.UsedSlots);
        }

        [Test]
        public void Collect_NonBuildStack_StillUsesPlainPlacement()
        {
            PlayerInventory player = CreatePlayerInventory();
            ItemDefinitionSO loot = CreateLootItem("test_stack_loot", 1f);

            int fusedCount = 0;
            player.BuildFused += (_, __) => fusedCount++;

            Assert.AreEqual(3, player.TryCollect(loot, 3));
            Assert.AreEqual(0, fusedCount, "非 Build 不应触发融合");
            Assert.AreEqual(1, player.UsedSlots, "可堆叠的普通物品应叠进 1 格");
            Assert.AreEqual(3, player.Inventory.GetSlot(0).Count);
        }

        [Test]
        public void ManualMoveBetweenTwoBuilds_DoesNotFuse()
        {
            PlayerInventory player = CreatePlayerInventory();

            // 临时关掉目录，构造「背包里并排两件 L1」的异常态（正常玩法不会出现）。
            player.SetBuildCatalog(null);
            Assert.AreEqual(1, player.TryCollect(_holyL1, 1));
            Assert.AreEqual(1, player.TryCollect(_holyL1, 1));
            player.SetBuildCatalog(_catalog);

            Assert.AreEqual(2, player.UsedSlots, "前置条件：并排两件 L1");

            int fusedCount = 0;
            player.BuildFused += (_, __) => fusedCount++;

            // 需求明确：背包内两格互拖不触发融合。
            Assert.IsTrue(player.Inventory.TryMoveOrSwap(0, 1));

            Assert.AreEqual(0, fusedCount, "拖拽不应触发融合");
            Assert.AreEqual(2, player.UsedSlots);
            Assert.AreEqual(0, CountItems(player, _holyL2));
            Assert.AreEqual(2, CountItems(player, _holyL1));
        }

        [Test]
        public void InventoryLootCollector_DelegatesToPlayerInventory_AndFusesWholeStack()
        {
            PlayerInventory player = CreatePlayerInventory();
            IInventoryService service = player.Inventory;
            Assert.AreSame(player, PlayerInventory.FindFor(service), "FindFor 应能由 InventoryModel 反查到 PlayerInventory");

            InventoryLootCollector collector = new InventoryLootCollector(service);

            int fusedCount = 0;
            player.BuildFused += (_, __) => fusedCount++;

            // 搜刮面板（LootPanelUI.TakeStack / TakeAll）与容器收取都经由这个收集器。
            Assert.AreEqual(2, collector.TryCollect(_holyL1, 2));

            Assert.AreEqual(1, fusedCount, "收集器委派后整叠也应融合");
            Assert.AreEqual(1, player.UsedSlots);
            Assert.AreSame(_holyL2, player.Inventory.GetSlot(0).Item);
        }

        // ───────────────────────────── 资产契约 ─────────────────────────────

        [Test]
        public void BuildAssets_TwoFamiliesThreeLevels_AllOccupyOneSlot()
        {
            Assert.AreEqual(6, _catalog.Builds.Count, "Build 池应为 2 家族 × 3 级 = 6 条");

            Dictionary<string, List<ItemDefinitionSO>> families = new Dictionary<string, List<ItemDefinitionSO>>();
            for (int i = 0; i < _catalog.Builds.Count; i++)
            {
                ItemDefinitionSO build = _catalog.Builds[i];
                Assert.IsNotNull(build, "目录第 " + i + " 条为空");
                Assert.IsTrue(build.IsBuild, build.name + " 的 category 应为 BuildProp");
                Assert.AreEqual(1, build.SlotSize, build.name + " 的 slotSize 必须为 1");
                Assert.AreEqual(1, build.MaxStack, build.name + " 的 maxStack 必须为 1");
                Assert.AreEqual(3, build.BuildMaxLevel, build.name + " 的等级上限应为 3");
                Assert.IsTrue(build.HasBuildFamily, build.name + " 缺少 buildFamily");
                Assert.IsTrue(build.BuildModifiers.Count > 0, build.name + " 缺少 buildModifiers");
                Assert.IsNotNull(build.icon, build.name + " 缺少 icon");

                List<ItemDefinitionSO> list;
                if (!families.TryGetValue(build.BuildFamily, out list))
                {
                    list = new List<ItemDefinitionSO>();
                    families.Add(build.BuildFamily, list);
                }

                list.Add(build);
            }

            Assert.AreEqual(2, families.Count, "应恰有 2 个 Build 家族");

            foreach (KeyValuePair<string, List<ItemDefinitionSO>> pair in families)
            {
                Assert.AreEqual(3, pair.Value.Count, "家族 " + pair.Key + " 应恰有 3 级");

                ItemDefinitionSO level1 = FindLevel(pair.Value, 1);
                ItemDefinitionSO level2 = FindLevel(pair.Value, 2);
                ItemDefinitionSO level3 = FindLevel(pair.Value, 3);
                Assert.IsNotNull(level1, pair.Key + " 缺少 1 级");
                Assert.IsNotNull(level2, pair.Key + " 缺少 2 级");
                Assert.IsNotNull(level3, pair.Key + " 缺少 3 级");

                Assert.AreSame(level2, _catalog.FindNextLevel(level1), pair.Key + " 1→2 查表失败");
                Assert.AreSame(level3, _catalog.FindNextLevel(level2), pair.Key + " 2→3 查表失败");
                Assert.IsNull(_catalog.FindNextLevel(level3), pair.Key + " 3 级不应再有下一级");
            }

            Assert.AreSame(_holyL1, _catalog.FindById("build_holy_charm"), "L1 的 id 必须保持 build_holy_charm");
            Assert.AreEqual(1, _holyL1.BuildLevel);

            ItemDefinitionSO fused;
            Assert.IsTrue(_catalog.TryResolveFusion(_holyL1, _holyL1, out fused));
            Assert.AreSame(_holyL2, fused);
            Assert.IsFalse(_catalog.TryResolveFusion(_holyL3, _holyL3, out fused), "满级不应解析出融合结果");
            Assert.IsFalse(_catalog.TryResolveFusion(_holyL1, _ironL1, out fused), "跨家族不应融合");
            Assert.IsFalse(_catalog.TryResolveFusion(_holyL1, _ironL3, out fused), "等级不同不应融合");
        }

        // ───────────────────────────── 工具 ─────────────────────────────

        private PlayerInventory CreatePlayerInventory()
        {
            GameObject go = new GameObject("BuildFusionTestPlayer");
            _objects.Add(go);

            PlayerInventory player = go.AddComponent<PlayerInventory>();
            player.SetBuildCatalog(_catalog);
            return player;
        }

        private InventoryModel CreateInventoryModel()
        {
            InventoryConfigSO config = ScriptableObject.CreateInstance<InventoryConfigSO>();
            config.name = "BuildFusionTestConfig";
            config.mainCapacity = 6;
            config.safeSlotCount = 2;
            config.quickSlotCount = 1;
            config.maxWeight = 10f;
            _created.Add(config);

            return new InventoryModel(config);
        }

        private ItemDefinitionSO CreateLootItem(string id, float weight)
        {
            ItemDefinitionSO item = ScriptableObject.CreateInstance<ItemDefinitionSO>();
            item.name = id;
            item.id = id;
            item.displayName = id;
            item.category = ItemCategory.Loot;
            item.slotSize = 1;
            item.maxStack = 5;
            item.weight = weight;
            item.baseValue = 1;
            _created.Add(item);
            return item;
        }

        private string DescribeCatalog()
        {
            System.Text.StringBuilder text = new System.Text.StringBuilder();
            text.Append("path=").Append(AssetDatabase.GetAssetPath(_catalog));
            text.Append(" instance=").Append(_catalog != null ? _catalog.GetInstanceID().ToString() : "null");
            text.Append(" count=").Append(_catalog != null ? _catalog.Builds.Count : -1);
            if (_catalog != null)
            {
                for (int i = 0; i < _catalog.Builds.Count; i++)
                {
                    ItemDefinitionSO build = _catalog.Builds[i];
                    text.Append(" [").Append(i).Append("]=");
                    if (build == null)
                    {
                        text.Append("null");
                    }
                    else
                    {
                        text.Append(build.name).Append("|id=").Append(build.Id).Append("|cat=").Append(build.Category)
                            .Append("|L").Append(build.BuildLevel);
                    }
                }
            }

            return text.ToString();
        }

        private static ItemDefinitionSO FindLevel(List<ItemDefinitionSO> builds, int level)
        {
            for (int i = 0; i < builds.Count; i++)
            {
                if (builds[i].BuildLevel == level)
                {
                    return builds[i];
                }
            }

            return null;
        }

        private static int CountItems(PlayerInventory player, ItemDefinitionSO item)
        {
            int count = 0;
            for (int i = 0; i < player.Capacity; i++)
            {
                InventorySlotEntry slot = player.Inventory.GetSlot(i);
                if (slot != null && !slot.IsEmpty && slot.Item == item)
                {
                    count += slot.Count;
                }
            }

            return count;
        }
    }
}
