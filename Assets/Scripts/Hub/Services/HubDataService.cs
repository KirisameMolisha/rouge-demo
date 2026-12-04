using System;
using System.Collections.Generic;
using System.Globalization;
using Rouge.Battle.Run;
using Rouge.Core.Data;
using Rouge.Save;
using UnityEngine;

namespace Rouge.Hub.Services
{
    /// <summary>据点服务返回的错误分类（UI 可直接映射成提示文案）。</summary>
    public enum HubError
    {
        None = 0,
        NotLoaded = 1,
        InvalidSlot = 2,
        InvalidArgument = 3,
        ItemNotFound = 4,
        MercenaryNotFound = 5,
        InsufficientSupplies = 6,
        InvalidMercenaryStatus = 7,
        CapacityFull = 8,
        NeedsConfirmation = 9,
        PlaceholderDisabled = 10,
        MaxLevelReached = 11,
        NeedsRecruit = 12,
        NoDeployableMercenary = 13,
        SaveFailed = 14,
        Unknown = 99,
    }

    /// <summary>据点操作结果（失败时带可展示文案，不抛异常给 UI）。</summary>
    public struct HubOperationResult
    {
        public bool Success;
        public HubError Error;
        public string Message;

        public static HubOperationResult Ok(string message = null)
        {
            return new HubOperationResult
            {
                Success = true,
                Error = HubError.None,
                Message = message ?? string.Empty,
            };
        }

        public static HubOperationResult Fail(HubError error, string message)
        {
            return new HubOperationResult
            {
                Success = false,
                Error = error,
                Message = message ?? string.Empty,
            };
        }
    }

    /// <summary>购买成功时物品实际落点。</summary>
    public enum HubPurchaseDestination
    {
        None = 0,
        CarrySlot = 1,
        Backpack = 2,
    }

    /// <summary>购买结果。NeedsConfirmation = 随身槽放不下，需要玩家确认放到主背包（不扣费）。</summary>
    public struct HubPurchaseResult
    {
        public bool Success;
        public bool NeedsConfirmation;
        public HubPurchaseDestination Destination;
        public HubError Error;
        public string Message;
        public int UnitPrice;
        public int TotalPrice;
        public int AddedToCarry;
        public int AddedToBackpack;

        public static HubPurchaseResult Fail(HubError error, string message, int unitPrice = 0)
        {
            return new HubPurchaseResult
            {
                Success = false,
                NeedsConfirmation = error == HubError.NeedsConfirmation,
                Destination = HubPurchaseDestination.None,
                Error = error,
                Message = message ?? string.Empty,
                UnitPrice = unitPrice,
                TotalPrice = 0,
            };
        }
    }

    /// <summary>卖出结果（含欠债自动扣缴明细）。</summary>
    public struct HubSellResult
    {
        public bool Success;
        public HubError Error;
        public string Message;
        public int TotalRevenue;
        public int DebtRepaid;
        public int SuppliesGained;

        public static HubSellResult Fail(HubError error, string message)
        {
            return new HubSellResult
            {
                Success = false,
                Error = error,
                Message = message ?? string.Empty,
            };
        }
    }

    /// <summary>招募结果；IsDebtEmergency = 触发应急贷款招募（据点垫付招募费，玩家欠债 +RecruitCost）。</summary>
    public struct HubRecruitResult
    {
        public bool Success;
        public HubError Error;
        public string Message;
        public string MercenaryId;
        public int Cost;
        public bool IsDebtEmergency;

        public static HubRecruitResult Fail(HubError error, string message)
        {
            return new HubRecruitResult
            {
                Success = false,
                Error = error,
                Message = message ?? string.Empty,
            };
        }
    }

    /// <summary>下潜准备结果：写入 RunSessionContext 的所有出战参数都在这里回显给 UI/调试。</summary>
    public struct HubDeployResult
    {
        public bool Success;
        public HubError Error;
        public string Message;
        public int SlotIndex;
        public string MercenaryId;
        public string QSkillId;
        public string ESkillId;
        public int WorkshopMaxHpBonus;
        public float WorkshopSellBonusRatio;
        public int LoadoutItemCount;

        public static HubDeployResult Fail(HubError error, string message)
        {
            return new HubDeployResult
            {
                Success = false,
                Error = error,
                Message = message ?? string.Empty,
            };
        }
    }

    /// <summary>工作台面板条目（只读视图；购买逻辑仍走 HubDataService.PurchaseWorkshopUpgrade）。</summary>
    public sealed class HubWorkshopUpgradeView
    {
        public string id = string.Empty;
        public string displayName = string.Empty;
        public string description = string.Empty;
        public int level;
        public int maxLevel;
        public int nextCost;
        public bool isMaxLevel;
        public bool isDisabled;
        public string disabledReason = string.Empty;
        public float valuePerLevel;
    }

    /// <summary>
    /// 据点数据服务（M4-Wave1-A）。
    ///
    /// 职责：把「据点整备面板」需要的所有跨局操作收敛到一份纯 C# 服务里：
    ///   · 存档槽加载 + 冷启动播种（200 物资 + Lv1 乔安娜）；
    ///   · 仓库小卖（单卖 / 一键全部变现 + 欠债自动扣缴）；
    ///   · 商店买消耗品（随身槽优先，主背包兜底，返回需确认枚举）；
    ///   · 战前预装补给（CarrySlot / Backpack）与全额退回；
    ///   · 工作台永久强化（max_hp / sell_bonus 可买，bag/quick 扩容置灰占位）；
    ///   · 佣兵招募（随机中文名）、切换出战、解雇、除名、送疗养、应急贷款招募兜底；
    ///   · Q/E 配装校验与保存；
    ///   · 下潜准备：把出战佣兵/技能/工作台加成/预装补给写入 RunSessionContext。
    ///
    /// 设计约束：
    ///   · 构造只注入接口（ISaveService / HubEconomyConfigSO / 物品解析函数），可在 EditMode 纯 C# 单测；
    ///   · 所有写操作成功后立即落盘并触发 Changed 事件，UI 不需要自己再调 Save；
    ///   · 所有失败都返回结构化结果 + 中文提示，不向 UI 抛异常；
    ///   · 经济数值全部来自 HubEconomyConfigSO，代码不写死价格。
    /// </summary>
    public sealed class HubDataService
    {
        /// <summary>招募随机名字池（中文占位名；后续职业系统可替换为职业名池）。</summary>
        private static readonly string[] RecruitNamePool =
        {
            "卡尔", "莉娜", "罗兰", "米娅", "德克", "赛琳",
            "格雷", "艾娃", "诺曼", "塔莉", "休斯", "贝拉",
        };

        private static readonly string[] DefaultSkillIds =
        {
            SaveConstants.DefaultQSkillId,
            SaveConstants.DefaultESkillId,
        };

        private readonly ISaveService _saveService;
        private readonly HubEconomyConfigSO _economy;
        private readonly InventoryConfigSO _inventoryConfig;
        private readonly Func<string, ItemDefinitionSO> _itemResolver;
        private readonly List<string> _availableSkillIds;
        private readonly System.Random _random;

        private SaveSlotData _slotData;
        private int _slotIndex = -1;

        /// <summary>据点数据发生变化（UI 刷新入口）。</summary>
        public event Action<HubDataService> Changed;

        public HubDataService(
            ISaveService saveService,
            HubEconomyConfigSO economy,
            Func<string, ItemDefinitionSO> itemResolver = null,
            InventoryConfigSO inventoryConfig = null,
            IReadOnlyList<string> availableSkillIds = null,
            int randomSeed = 0)
        {
            if (saveService == null) throw new ArgumentNullException(nameof(saveService));
            if (economy == null) throw new ArgumentNullException(nameof(economy));

            _saveService = saveService;
            _economy = economy;
            _itemResolver = itemResolver;
            _inventoryConfig = inventoryConfig != null ? inventoryConfig : ScriptableObject.CreateInstance<InventoryConfigSO>();
            _availableSkillIds = new List<string>();
            if (availableSkillIds != null && availableSkillIds.Count > 0)
            {
                for (int i = 0; i < availableSkillIds.Count; i++)
                {
                    if (!string.IsNullOrEmpty(availableSkillIds[i])) _availableSkillIds.Add(availableSkillIds[i]);
                }
            }

            if (_availableSkillIds.Count == 0)
            {
                for (int i = 0; i < DefaultSkillIds.Length; i++) _availableSkillIds.Add(DefaultSkillIds[i]);
            }

            // 技能树目录里的技能必须始终可见：Resources 只装了新增技能 SO 时，
            // 默认技能（圣光斩 / 光切）也不会从据点技能池里消失。
            AppendSkillTreeSkills(_availableSkillIds);

            _random = randomSeed != 0 ? new System.Random(randomSeed) : new System.Random();
        }

        /// <summary>当前存档槽下标；未加载时为 -1。</summary>
        public int SlotIndex { get { return _slotIndex; } }

        /// <summary>当前存档槽数据；未加载时为 null。</summary>
        public SaveSlotData SlotData { get { return _slotData; } }

        /// <summary>当前据点快照；未加载时为 null。</summary>
        public SaveHubSnapshot Hub { get { return _slotData != null ? _slotData.hub : null; } }

        /// <summary>是否已成功加载存档槽。</summary>
        public bool IsLoaded { get { return _slotData != null; } }

        /// <summary>当前物资。</summary>
        public int Supplies { get { return Hub != null ? Hub.supplies : 0; } }

        /// <summary>玩家欠债（玩家级，单位物资）；未加载或无欠债为 0。</summary>
        public int DebtAmount { get { return Hub != null ? Mathf.Max(0, Hub.debtAmount) : 0; } }

        /// <summary>据点是否处于欠债状态。</summary>
        public bool HasDebt { get { return DebtAmount > 0; } }

        /// <summary>当前出战佣兵 id（可能为空，表示尚未指定）。</summary>
        public string ActiveMercenaryId { get { return Hub != null ? Hub.activeMercenaryId : string.Empty; } }

        /// <summary>仓库物品（仅供读取/展示）。</summary>
        public IReadOnlyList<SaveItemStack> WarehouseItems
        {
            get { return Hub != null ? (IReadOnlyList<SaveItemStack>)Hub.warehouseItems : Array.Empty<SaveItemStack>(); }
        }

        /// <summary>佣兵名册（仅供读取/展示）。</summary>
        public IReadOnlyList<SaveMercenary> Mercenaries
        {
            get { return Hub != null ? (IReadOnlyList<SaveMercenary>)Hub.mercenaries : Array.Empty<SaveMercenary>(); }
        }

        /// <summary>战前预装补给（仅供读取/展示）。</summary>
        public IReadOnlyList<SaveItemStack> PreRunLoadoutItems
        {
            get { return Hub != null ? (IReadOnlyList<SaveItemStack>)Hub.preRunLoadoutItems : Array.Empty<SaveItemStack>(); }
        }

        /// <summary>经济配置（只读）。</summary>
        public HubEconomyConfigSO Economy { get { return _economy; } }

        /// <summary>全局可用技能 id 池（Q/E 配装校验用）。</summary>
        public IReadOnlyList<string> AvailableSkillIds { get { return _availableSkillIds; } }

        /// <summary>返回指定佣兵已解锁的技能树节点 id（只读副本，保持存档顺序）。</summary>
        public IReadOnlyList<string> GetUnlockedSkillNodeIds(string mercenaryId)
        {
            SaveMercenary mercenary = FindMercenary(mercenaryId);
            if (mercenary == null) return Array.Empty<string>();

            // 起始节点 u0 无消耗、恒为已解锁：存档里可能还没来得及写（迁移注释说明由服务加载时按前置关系重建），
            // 据点展示必须与战斗内 PlayerSkillTreeService.Initialize 的口径一致，否则会出现「据点 0 / 17、战斗 1 / 17」。
            List<string> nodes = new List<string>((mercenary.unlockedSkillNodeIds != null ? mercenary.unlockedSkillNodeIds.Count : 0) + 1);
            nodes.Add(SkillTreeCatalog.RootNodeId);
            if (mercenary.unlockedSkillNodeIds != null)
            {
                for (int i = 0; i < mercenary.unlockedSkillNodeIds.Count; i++)
                {
                    string nodeId = mercenary.unlockedSkillNodeIds[i];
                    if (string.IsNullOrEmpty(nodeId) || nodes.Contains(nodeId)) continue;
                    nodes.Add(nodeId);
                }
            }

            return nodes;
        }

        /// <summary>
        /// 只读查询：该佣兵是否已在技能树里点亮指定技能（用于据点技能池的置灰判断）。
        /// 非技能树门禁技能（目录里找不到对应节点）按旧行为视为可用。
        /// </summary>
        public bool IsSkillUnlockedForMercenary(string mercenaryId, string skillId)
        {
            return IsSkillUnlockedFor(FindMercenary(mercenaryId), skillId);
        }

        /// <summary>该技能是否受技能树门禁（true 表示必须点亮对应节点才能装配）。</summary>
        public static bool IsSkillTreeGated(string skillId)
        {
            return SkillTreeCatalog.GetNodeBySkillId(skillId) != null;
        }

        /// <summary>技能对应的技能树节点 id；非技能树技能返回空串。</summary>
        public static string GetSkillTreeNodeId(string skillId)
        {
            SkillTreeNodeDefinition node = SkillTreeCatalog.GetNodeBySkillId(skillId);
            return node != null ? node.Id : string.Empty;
        }

        /// <summary>工作台 max_hp 提供的生命上限加成。</summary>
        public int WorkshopMaxHpBonus
        {
            get
            {
                WorkshopUpgradeDefinition definition = _economy.FindUpgrade(HubEconomyConfigSO.UpgradeMaxHp);
                if (definition == null || Hub == null) return 0;
                return Mathf.RoundToInt(Hub.GetWorkshopLevel(HubEconomyConfigSO.UpgradeMaxHp) * definition.valuePerLevel);
            }
        }

        /// <summary>工作台 sell_bonus 提供的变现比例加成（0.05 = +5%）。</summary>
        public float WorkshopSellBonusRatio
        {
            get
            {
                WorkshopUpgradeDefinition definition = _economy.FindUpgrade(HubEconomyConfigSO.UpgradeSellBonus);
                if (definition == null || Hub == null) return 0f;
                return Hub.GetWorkshopLevel(HubEconomyConfigSO.UpgradeSellBonus) * definition.valuePerLevel;
            }
        }

        /// <summary>
        /// 加载指定存档槽；槽位为空时自动新建。
        /// 注意：本方法只负责加载/建槽，不做冷启动播种；播种由 EnsureSeeded() 完成。
        /// </summary>
        public HubOperationResult LoadSlot(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= _saveService.SlotCount)
            {
                return HubOperationResult.Fail(HubError.InvalidSlot, "存档槽下标越界：" + slotIndex);
            }

            SaveSlotData data;
            SaveError error;
            string message;
            bool loaded = _saveService.TryLoadSlot(slotIndex, out data, out error, out message);
            if (!loaded && error == SaveError.NotFound)
            {
                SaveOperationResult created = _saveService.CreateSlot(slotIndex);
                if (!created.Success)
                {
                    return HubOperationResult.Fail(HubError.SaveFailed, "新建存档槽失败：" + created.Message);
                }

                loaded = _saveService.TryLoadSlot(slotIndex, out data, out error, out message);
                if (!loaded)
                {
                    return HubOperationResult.Fail(HubError.SaveFailed, "新建存档槽后仍无法读取：" + message);
                }
            }
            else if (!loaded)
            {
                return HubOperationResult.Fail(HubError.SaveFailed, UIText.Format(ConfigUITexts.Hub.DataLoadFailed, message));
            }

            _slotData = data;
            _slotIndex = slotIndex;
            EnsureCollections();
            RaiseChanged();
            return HubOperationResult.Ok(UIText.Format(ConfigUITexts.Hub.DataLoaded, slotIndex));
        }

        /// <summary>重新从磁盘读取当前槽（外部改动后刷新用）。</summary>
        public HubOperationResult Reload()
        {
            return _slotIndex >= 0 ? LoadSlot(_slotIndex) : HubOperationResult.Fail(HubError.NotLoaded, ConfigUITexts.Hub.DataNotLoaded);
        }

        /// <summary>
        /// 冷启动播种：新档发 200 物资 + Lv1「乔安娜」并标记 isSeeded。
        /// 旧档（已有物资/佣兵/仓库/工作台）只补 isSeeded 与出战佣兵，不改写既有经济数据。
        /// </summary>
        public HubOperationResult EnsureSeeded()
        {
            HubOperationResult failure;
            if (!EnsureLoaded(out failure)) return failure;

            SaveHubSnapshot hub = _slotData.hub;
            if (hub.isSeeded) return HubOperationResult.Ok(ConfigUITexts.Hub.DataHubInitialized);

            bool hasExistingHubData = hub.supplies > 0
                || hub.warehouseItems.Count > 0
                || hub.mercenaries.Count > 0
                || hub.workshopUpgrades.Count > 0
                || hub.preRunLoadoutItems.Count > 0;

            if (!hasExistingHubData)
            {
                hub.supplies = _economy.InitialSupplies;
                EnsureStarterMercenary(hub);
                hub.activeMercenaryId = SaveConstants.DefaultStarterMercenaryId;
            }
            else
            {
                if (hub.mercenaries.Count == 0) EnsureStarterMercenary(hub);
                if (string.IsNullOrEmpty(hub.activeMercenaryId) || hub.FindMercenary(hub.activeMercenaryId) == null)
                {
                    SaveMercenary available = FindFirstAvailable(hub);
                    hub.activeMercenaryId = available != null ? available.id : string.Empty;
                }
            }

            hub.isSeeded = true;
            return SaveInternal(UIText.Format(ConfigUITexts.Hub.DataHubInitializedSupplies, hub.supplies));
        }

        /// <summary>立即保存当前槽（所有写操作内部已自动调用，此方法供外部显式落盘）。</summary>
        public HubOperationResult Save()
        {
            HubOperationResult failure;
            if (!EnsureLoaded(out failure)) return failure;

            return SaveInternal(ConfigUITexts.Hub.DataSaved);
        }

        // =====================================================================================
        // 仓库 / 商店
        // =====================================================================================

        /// <summary>仓库单件卖价（已含工作台 sell_bonus；未知物品返回 0）。</summary>
        public int GetSellUnitPrice(string itemId)
        {
            ItemDefinitionSO item = ResolveItem(itemId);
            if (item == null) return 0;

            float ratio = _economy.SellPriceRatio + WorkshopSellBonusRatio;
            return Mathf.Max(0, Mathf.RoundToInt(item.baseValue * ratio));
        }

        /// <summary>商店单件买价（未知物品返回 0）。</summary>
        public int GetBuyUnitPrice(string itemId)
        {
            ItemDefinitionSO item = ResolveItem(itemId);
            if (item == null) return 0;

            return Mathf.Max(0, Mathf.RoundToInt(item.baseValue * _economy.BuyPriceRatio));
        }

        /// <summary>仓库某格当前可卖出的总额。</summary>
        public int GetWarehouseSellPrice(int warehouseIndex)
        {
            SaveHubSnapshot hub = Hub;
            if (hub == null || warehouseIndex < 0 || warehouseIndex >= hub.warehouseItems.Count) return 0;

            SaveItemStack stack = hub.warehouseItems[warehouseIndex];
            if (stack == null || stack.IsEmpty()) return 0;

            return GetSellUnitPrice(stack.itemId) * stack.count;
        }

        /// <summary>仓库全部可变现总额（未知物品按 0 计）。</summary>
        public int GetWarehouseLiquidationValue()
        {
            SaveHubSnapshot hub = Hub;
            if (hub == null) return 0;

            int total = 0;
            for (int i = 0; i < hub.warehouseItems.Count; i++)
            {
                SaveItemStack stack = hub.warehouseItems[i];
                if (stack == null || stack.IsEmpty()) continue;

                total += GetSellUnitPrice(stack.itemId) * stack.count;
            }

            return total;
        }

        /// <summary>
        /// 卖出仓库中的一格（count &lt;= 0 表示全卖）。
        /// 单卖收益 100% 进物资；欠债扣缴只在一键全部变现时执行（见 GDD 4.1 / 4.2）。
        /// </summary>
        public HubSellResult SellItem(int warehouseIndex, int count = 0)
        {
            HubOperationResult failure;
            if (!EnsureLoaded(out failure)) return HubSellResult.Fail(failure.Error, failure.Message);

            SaveHubSnapshot hub = _slotData.hub;
            if (warehouseIndex < 0 || warehouseIndex >= hub.warehouseItems.Count)
            {
                return HubSellResult.Fail(HubError.InvalidArgument, "仓库格下标越界：" + warehouseIndex);
            }

            SaveItemStack stack = hub.warehouseItems[warehouseIndex];
            if (stack == null || stack.IsEmpty())
            {
                return HubSellResult.Fail(HubError.InvalidArgument, ConfigUITexts.Hub.DataSellEmpty);
            }

            ItemDefinitionSO item = ResolveItem(stack.itemId);
            if (item == null)
            {
                return HubSellResult.Fail(HubError.ItemNotFound, "未找到物品定义：" + stack.itemId);
            }

            int sellCount = count <= 0 || count > stack.count ? stack.count : count;
            int unitPrice = GetSellUnitPrice(stack.itemId);
            int revenue = unitPrice * sellCount;

            stack.count -= sellCount;
            if (stack.count <= 0) hub.warehouseItems.RemoveAt(warehouseIndex);

            hub.supplies += revenue;
            HubOperationResult saved = SaveInternal(UIText.Format(ConfigUITexts.Hub.DataSellResult, item.displayName, sellCount, revenue));
            if (!saved.Success) return HubSellResult.Fail(saved.Error, saved.Message);

            return new HubSellResult
            {
                Success = true,
                Error = HubError.None,
                Message = saved.Message,
                TotalRevenue = revenue,
                DebtRepaid = 0,
                SuppliesGained = revenue,
            };
        }

        /// <summary>
        /// 一键全部变现：清空仓库、按卖价结算，若据点存在欠债（玩家级）则自动扣缴收益的 50% 还债。
        /// 未知物品定义无法定价，会被跳过并保留在仓库里，避免静默吞掉玩家资产。
        /// </summary>
        public HubSellResult SellAll()
        {
            HubOperationResult failure;
            if (!EnsureLoaded(out failure)) return HubSellResult.Fail(failure.Error, failure.Message);

            SaveHubSnapshot hub = _slotData.hub;
            int totalRevenue = 0;
            int skipped = 0;

            for (int i = hub.warehouseItems.Count - 1; i >= 0; i--)
            {
                SaveItemStack stack = hub.warehouseItems[i];
                if (stack == null || stack.IsEmpty())
                {
                    hub.warehouseItems.RemoveAt(i);
                    continue;
                }

                if (ResolveItem(stack.itemId) == null)
                {
                    skipped++;
                    continue;
                }

                totalRevenue += GetSellUnitPrice(stack.itemId) * stack.count;
                hub.warehouseItems.RemoveAt(i);
            }

            if (totalRevenue <= 0 && skipped > 0)
            {
                return HubSellResult.Fail(HubError.ItemNotFound, ConfigUITexts.Hub.DataSellUnpriced);
            }

            int suppliesGained;
            int debtRepaid = ApplyDebtRepayment(hub, totalRevenue, out suppliesGained);
            hub.supplies += suppliesGained;

            string message = UIText.Format(ConfigUITexts.Hub.DataLiquidate, totalRevenue);
            if (debtRepaid > 0) message += UIText.Format(ConfigUITexts.Hub.DataLiquidateDebt, debtRepaid);
            if (skipped > 0) message += UIText.Format(ConfigUITexts.Hub.DataLiquidateSkip, skipped);

            HubOperationResult saved = SaveInternal(message);
            if (!saved.Success) return HubSellResult.Fail(saved.Error, saved.Message);

            return new HubSellResult
            {
                Success = true,
                Error = HubError.None,
                Message = message,
                TotalRevenue = totalRevenue,
                DebtRepaid = debtRepaid,
                SuppliesGained = suppliesGained,
            };
        }

        /// <summary>
        /// 购买消耗品：扣费后优先塞进随身补给槽（CarrySlot），放不下时：
        ///   · allowBackpackOverflow = false → 返回 NeedsConfirmation（不扣费，UI 弹确认）；
        ///   · allowBackpackOverflow = true  → 随身槽装满后剩余放主背包（Backpack）。
        /// 随身槽与主背包都放不下时返回 CapacityFull。
        /// </summary>
        public HubPurchaseResult PurchaseItem(string itemId, int count = 1, bool allowBackpackOverflow = false)
        {
            HubOperationResult failure;
            if (!EnsureLoaded(out failure))
            {
                return HubPurchaseResult.Fail(failure.Error, failure.Message);
            }

            ItemDefinitionSO item = ResolveItem(itemId);
            if (item == null)
            {
                return HubPurchaseResult.Fail(HubError.ItemNotFound, "未找到物品定义：" + itemId);
            }

            if (count <= 0)
            {
                return HubPurchaseResult.Fail(HubError.InvalidArgument, ConfigUITexts.Hub.DataBuyQtyInvalid);
            }

            int buyCount = Mathf.Min(count, item.MaxStack);
            int unitPrice = GetBuyUnitPrice(itemId);
            int totalPrice = unitPrice * buyCount;
            if (_slotData.hub.supplies < totalPrice)
            {
                return HubPurchaseResult.Fail(
                    HubError.InsufficientSupplies,
                    UIText.Format(ConfigUITexts.Hub.DataInsufficient, totalPrice, _slotData.hub.supplies),
                    unitPrice);
            }

            int carryCapacity = item.IsQuickSlotConsumable ? CountCarryCapacity(item) : 0;
            int carryCount = Mathf.Min(buyCount, carryCapacity);
            int backpackCount = buyCount - carryCount;
            int backpackCapacity = backpackCount > 0 ? CountBackpackCapacity(item) : 0;

            if (backpackCount > backpackCapacity)
            {
                return HubPurchaseResult.Fail(
                    HubError.CapacityFull,
                    UIText.Format(ConfigUITexts.Hub.DataCapacityFull, buyCount, item.displayName),
                    unitPrice);
            }

            if (backpackCount > 0 && !allowBackpackOverflow)
            {
                HubPurchaseResult confirm = HubPurchaseResult.Fail(
                    HubError.NeedsConfirmation,
                    UIText.Format(ConfigUITexts.Hub.DataCarryOverflow, carryCount, backpackCount),
                    unitPrice);
                confirm.TotalPrice = totalPrice;
                return confirm;
            }

            _slotData.hub.supplies -= totalPrice;
            if (carryCount > 0) AddToCarry(item, carryCount);
            if (backpackCount > 0) AddToBackpack(item, backpackCount);

            HubPurchaseDestination destination = backpackCount > 0
                ? HubPurchaseDestination.Backpack
                : HubPurchaseDestination.CarrySlot;

            string message = UIText.Format(ConfigUITexts.Hub.DataBuyResult, item.displayName, buyCount, totalPrice);
            HubOperationResult saved = SaveInternal(message);
            if (!saved.Success) return HubPurchaseResult.Fail(saved.Error, saved.Message, unitPrice);

            return new HubPurchaseResult
            {
                Success = true,
                NeedsConfirmation = false,
                Destination = destination,
                Error = HubError.None,
                Message = message,
                UnitPrice = unitPrice,
                TotalPrice = totalPrice,
                AddedToCarry = carryCount,
                AddedToBackpack = backpackCount,
            };
        }

        /// <summary>
        /// 右键退回战前预装物品：全额按当前买价退还物资并移除预装。
        /// count &lt;= 0 表示退回整堆；未知物品定义无法计算退款，直接拒绝（避免删物品）。
        /// </summary>
        public HubOperationResult ReturnPreRunItem(int loadoutIndex, int count = 0)
        {
            HubOperationResult failure;
            if (!EnsureLoaded(out failure)) return failure;

            List<SaveItemStack> loadout = _slotData.hub.preRunLoadoutItems;
            if (loadoutIndex < 0 || loadoutIndex >= loadout.Count)
            {
                return HubOperationResult.Fail(HubError.InvalidArgument, "预装下标越界：" + loadoutIndex);
            }

            SaveItemStack stack = loadout[loadoutIndex];
            if (stack == null || stack.IsEmpty())
            {
                loadout.RemoveAt(loadoutIndex);
                return HubOperationResult.Fail(HubError.InvalidArgument, "该预装格没有物品");
            }

            ItemDefinitionSO item = ResolveItem(stack.itemId);
            if (item == null)
            {
                return HubOperationResult.Fail(HubError.ItemNotFound, "未找到物品定义，无法计算退款：" + stack.itemId);
            }

            int refundCount = count <= 0 || count > stack.count ? stack.count : count;
            int unitPrice = GetBuyUnitPrice(stack.itemId);
            int refund = unitPrice * refundCount;

            stack.count -= refundCount;
            if (stack.count <= 0) loadout.RemoveAt(loadoutIndex);
            _slotData.hub.supplies += refund;

            return SaveInternal(UIText.Format(ConfigUITexts.Hub.DataReturnResult, item.displayName, refundCount, refund));
        }

        /// <summary>清空全部战前预装（不退款；用于放弃下潜/重置配装）。</summary>
        public HubOperationResult ClearPreRunLoadout()
        {
            HubOperationResult failure;
            if (!EnsureLoaded(out failure)) return failure;

            _slotData.hub.preRunLoadoutItems.Clear();
            return SaveInternal(ConfigUITexts.Hub.DataLoadoutCleared);
        }

        // =====================================================================================
        // 工作台
        // =====================================================================================

        /// <summary>工作台面板数据（含等级、下一级费用、占位置灰原因）。</summary>
        public IReadOnlyList<HubWorkshopUpgradeView> GetWorkshopUpgrades()
        {
            List<HubWorkshopUpgradeView> views = new List<HubWorkshopUpgradeView>();
            if (Hub == null) return views;

            IReadOnlyList<WorkshopUpgradeDefinition> definitions = _economy.WorkshopUpgrades;
            for (int i = 0; i < definitions.Count; i++)
            {
                WorkshopUpgradeDefinition definition = definitions[i];
                if (definition == null || string.IsNullOrEmpty(definition.id)) continue;

                int level = Hub.GetWorkshopLevel(definition.id);
                bool isMaxLevel = definition.IsMaxLevel(level);
                views.Add(new HubWorkshopUpgradeView
                {
                    id = definition.id,
                    displayName = definition.displayName,
                    description = definition.description,
                    level = level,
                    maxLevel = Mathf.Max(1, definition.maxLevel),
                    nextCost = isMaxLevel ? 0 : definition.GetCost(level),
                    isMaxLevel = isMaxLevel,
                    isDisabled = definition.isPlaceholderDisabled,
                    disabledReason = definition.disabledReason,
                    valuePerLevel = definition.valuePerLevel,
                });
            }

            return views;
        }

        /// <summary>购买工作台强化：占位项置灰拒绝、满级拒绝、物资不足拒绝；成功后写等级并落盘。</summary>
        public HubOperationResult PurchaseWorkshopUpgrade(string upgradeId)
        {
            HubOperationResult failure;
            if (!EnsureLoaded(out failure)) return failure;

            WorkshopUpgradeDefinition definition = _economy.FindUpgrade(upgradeId);
            if (definition == null)
            {
                return HubOperationResult.Fail(HubError.InvalidArgument, "未知的工作台强化：" + upgradeId);
            }

            if (definition.isPlaceholderDisabled)
            {
                string reason = string.IsNullOrEmpty(definition.disabledReason)
                    ? ConfigUITexts.Hub.WorkshopDisabledReason
                    : definition.disabledReason;
                return HubOperationResult.Fail(HubError.PlaceholderDisabled, reason);
            }

            int level = _slotData.hub.GetWorkshopLevel(definition.id);
            if (definition.IsMaxLevel(level))
            {
                return HubOperationResult.Fail(HubError.MaxLevelReached, ConfigUITexts.Hub.DataUpgradeMax);
            }

            int cost = definition.GetCost(level);
            if (_slotData.hub.supplies < cost)
            {
                return HubOperationResult.Fail(
                    HubError.InsufficientSupplies,
                    UIText.Format(ConfigUITexts.Hub.DataInsufficient, cost, _slotData.hub.supplies));
            }

            _slotData.hub.supplies -= cost;
            _slotData.hub.SetWorkshopLevel(definition.id, level + 1);
            return SaveInternal(UIText.Format(ConfigUITexts.Hub.DataUpgradeResult, definition.displayName, level + 1, cost));
        }

        // =====================================================================================
        // 佣兵
        // =====================================================================================

        /// <summary>按 id 查找佣兵；不存在返回 null。</summary>
        public SaveMercenary GetMercenary(string mercenaryId)
        {
            return Hub != null ? Hub.FindMercenary(mercenaryId) : null;
        }

        /// <summary>第一名可出战（Available）佣兵；没有返回 null。</summary>
        public SaveMercenary GetFirstAvailableMercenary()
        {
            return Hub != null ? FindFirstAvailable(Hub) : null;
        }

        /// <summary>招募一名随机中文名佣兵；物资不足返回 InsufficientSupplies。</summary>
        public HubRecruitResult RecruitMercenary()
        {
            HubOperationResult failure;
            if (!EnsureLoaded(out failure)) return HubRecruitResult.Fail(failure.Error, failure.Message);

            int cost = _economy.RecruitCost;
            if (_slotData.hub.supplies < cost)
            {
                return HubRecruitResult.Fail(
                    HubError.InsufficientSupplies,
                    UIText.Format(ConfigUITexts.Hub.DataRecruitInsufficient, cost, _slotData.hub.supplies));
            }

            _slotData.hub.supplies -= cost;
            SaveMercenary mercenary = CreateRecruitMercenary();
            _slotData.hub.mercenaries.Add(mercenary);
            if (string.IsNullOrEmpty(_slotData.hub.activeMercenaryId))
            {
                _slotData.hub.activeMercenaryId = mercenary.id;
            }

            HubOperationResult saved = SaveInternal(UIText.Format(ConfigUITexts.Hub.DataRecruitResult, mercenary.name, cost));
            if (!saved.Success) return HubRecruitResult.Fail(saved.Error, saved.Message);

            return new HubRecruitResult
            {
                Success = true,
                Error = HubError.None,
                Message = saved.Message,
                MercenaryId = mercenary.id,
                Cost = cost,
                IsDebtEmergency = false,
            };
        }

        /// <summary>
        /// 应急贷款招募兜底：当没有任何 Available 佣兵时，
        ///   · supplies + 仓库可变现总额 &gt;= recruitCost → 返回 NeedsRecruit（让玩家自己招募）；
        ///   · 否则由据点垫付招募费生成 1 名新兵，并把 recruitCost 记到玩家欠债（SaveHubSnapshot.debtAmount），
        ///     防止物理死档。欠债是玩家级数据，后续一键变现按比例自动扣缴。
        /// 已有可出战佣兵时直接返回该佣兵（Cost = 0）。
        /// </summary>
        public HubRecruitResult EnsureDebtEmergencyRecruit()
        {
            HubOperationResult failure;
            if (!EnsureLoaded(out failure)) return HubRecruitResult.Fail(failure.Error, failure.Message);

            SaveMercenary available = FindFirstAvailable(_slotData.hub);
            if (available != null)
            {
                return new HubRecruitResult
                {
                    Success = true,
                    Error = HubError.None,
                    Message = UIText.Format(ConfigUITexts.Hub.DataHasDeployable, available.name),
                    MercenaryId = available.id,
                    Cost = 0,
                    IsDebtEmergency = false,
                };
            }

            int recruitCost = _economy.RecruitCost;
            long liquidAssets = (long)_slotData.hub.supplies + GetWarehouseLiquidationValue();
            if (liquidAssets >= recruitCost)
            {
                return HubRecruitResult.Fail(
                    HubError.NeedsRecruit,
                    UIText.Format(ConfigUITexts.Hub.DataRecruitManually, recruitCost));
            }

            SaveMercenary emergency = CreateRecruitMercenary();
            _slotData.hub.mercenaries.Add(emergency);
            _slotData.hub.activeMercenaryId = emergency.id;
            _slotData.hub.debtAmount = Mathf.Max(0, _slotData.hub.debtAmount) + recruitCost;

            HubOperationResult saved = SaveInternal(UIText.Format(
                ConfigUITexts.Hub.DataEmergencyResult,
                emergency.name,
                _slotData.hub.debtAmount,
                Mathf.RoundToInt(_economy.DebtRepayRatio * 100f)));
            if (!saved.Success) return HubRecruitResult.Fail(saved.Error, saved.Message);

            return new HubRecruitResult
            {
                Success = true,
                Error = HubError.None,
                Message = saved.Message,
                MercenaryId = emergency.id,
                Cost = 0,
                IsDebtEmergency = true,
            };
        }

        /// <summary>切换出战佣兵；只有 Available 可被选中。</summary>
        public HubOperationResult SetActiveMercenary(string mercenaryId)
        {
            HubOperationResult failure;
            if (!EnsureLoaded(out failure)) return failure;

            SaveMercenary mercenary = _slotData.hub.FindMercenary(mercenaryId);
            if (mercenary == null)
            {
                return HubOperationResult.Fail(HubError.MercenaryNotFound, UIText.Format(ConfigUITexts.Hub.DataMercMissing, mercenaryId));
            }

            if (!mercenary.CanDeploy())
            {
                return HubOperationResult.Fail(
                    HubError.InvalidMercenaryStatus,
                    UIText.Format(ConfigUITexts.Hub.DataMercBlocked, mercenary.name, mercenary.GetStatusDisplayName()));
            }

            _slotData.hub.activeMercenaryId = mercenary.id;
            return SaveInternal(UIText.Format(ConfigUITexts.Hub.DataActiveChanged, mercenary.name));
        }

        /// <summary>解雇：可用、疗养中或旧档残留的真死佣兵可被移除（无退费）；疯狂/篡夺需用除名。</summary>
        public HubOperationResult DismissMercenary(string mercenaryId)
        {
            HubOperationResult failure;
            if (!EnsureLoaded(out failure)) return failure;

            SaveMercenary mercenary = _slotData.hub.FindMercenary(mercenaryId);
            if (mercenary == null)
            {
                return HubOperationResult.Fail(HubError.MercenaryNotFound, UIText.Format(ConfigUITexts.Hub.DataMercMissing, mercenaryId));
            }

            // M7：旧档可能残留 Dead 佣兵（旧版本真实死亡只置状态不删条目），
            // 这里允许玩家像除名一样清理，避免名册永久的“已真死，无法出战”条目。
            if (mercenary.status != MercenaryStatus.Available
                && mercenary.status != MercenaryStatus.Recovering
                && mercenary.status != MercenaryStatus.Dead)
            {
                return HubOperationResult.Fail(
                    HubError.InvalidMercenaryStatus,
                    UIText.Format(ConfigUITexts.Hub.DataPurgeHint, mercenary.GetStatusDisplayName()));
            }

            _slotData.hub.mercenaries.Remove(mercenary);
            ClearActiveIfRemoved(mercenary.id);

            string message = UIText.Format(ConfigUITexts.Hub.DataDismissed, mercenary.name)
                + (mercenary.status == MercenaryStatus.Recovering ? ConfigUITexts.Hub.DataDismissedRecovering : string.Empty);
            return SaveInternal(message);
        }

        /// <summary>
        /// 除名：疯狂/篡夺滞留，以及旧档残留的真死佣兵可被永久移除（视为永久丧失，无退费）。
        /// 名册里已不存在该 id 时按幂等成功处理，避免重复点击或旧存档清理时报错。
        /// </summary>
        public HubOperationResult PurgeMercenary(string mercenaryId)
        {
            HubOperationResult failure;
            if (!EnsureLoaded(out failure)) return failure;

            SaveMercenary mercenary = _slotData.hub.FindMercenary(mercenaryId);
            if (mercenary == null)
            {
                return SaveInternal(UIText.Format(ConfigUITexts.Hub.DataPurged, mercenaryId));
            }

            if (mercenary.status != MercenaryStatus.Insane
                && mercenary.status != MercenaryStatus.Usurped
                && mercenary.status != MercenaryStatus.Dead)
            {
                return HubOperationResult.Fail(
                    HubError.InvalidMercenaryStatus,
                    ConfigUITexts.Hub.DataPurgeOnly);
            }

            _slotData.hub.mercenaries.Remove(mercenary);
            ClearActiveIfRemoved(mercenary.id);

            return SaveInternal(UIText.Format(ConfigUITexts.Hub.DataPurged, mercenary.name));
        }

        /// <summary>
        /// 送疗养：仅 Available 可送；扣费后置 Recovering、写 recoveryRunsRemaining = 配置局数，
        /// 并恢复理智/降低当前腐化（不突破永久腐化基底）。
        /// 若送的是当前出战兵，自动切换到其他可用兵；没有可用兵时触发应急贷款招募兜底检查。
        /// </summary>
        public HubOperationResult SendToSanatorium(string mercenaryId)
        {
            HubOperationResult failure;
            if (!EnsureLoaded(out failure)) return failure;

            SaveMercenary mercenary = _slotData.hub.FindMercenary(mercenaryId);
            if (mercenary == null)
            {
                return HubOperationResult.Fail(HubError.MercenaryNotFound, UIText.Format(ConfigUITexts.Hub.DataMercMissing, mercenaryId));
            }

            if (mercenary.status != MercenaryStatus.Available)
            {
                return HubOperationResult.Fail(
                    HubError.InvalidMercenaryStatus,
                    UIText.Format(ConfigUITexts.Hub.DataSanatoriumOnly, mercenary.GetStatusDisplayName()));
            }

            int cost = _economy.SanatoriumCost;
            if (_slotData.hub.supplies < cost)
            {
                return HubOperationResult.Fail(
                    HubError.InsufficientSupplies,
                    UIText.Format(ConfigUITexts.Hub.DataSanatoriumInsufficient, cost, _slotData.hub.supplies));
            }

            _slotData.hub.supplies -= cost;
            mercenary.status = MercenaryStatus.Recovering;
            mercenary.recoveryRunsRemaining = _economy.SanatoriumDurationRuns;
            mercenary.sanity = Mathf.Clamp(mercenary.sanity + _economy.SanatoriumSanityGain, 0, 100);
            mercenary.corruption = Mathf.Max(
                mercenary.permanentCorruptionFloor,
                mercenary.corruption - _economy.SanatoriumCorruptionReduce);

            bool wasActive = _slotData.hub.activeMercenaryId == mercenary.id;
            if (wasActive)
            {
                _slotData.hub.activeMercenaryId = string.Empty;
                SaveMercenary replacement = FindFirstAvailable(_slotData.hub);
                if (replacement != null) _slotData.hub.activeMercenaryId = replacement.id;
            }

            HubOperationResult saved = SaveInternal(UIText.Format(
                ConfigUITexts.Hub.DataSanatoriumSent, mercenary.name, mercenary.recoveryRunsRemaining));
            if (!saved.Success) return saved;

            if (wasActive && string.IsNullOrEmpty(_slotData.hub.activeMercenaryId))
            {
                // 没有其他可用兵：有资产则等玩家手动招募，没资产则触发欠债兜底。
                EnsureDebtEmergencyRecruit();
            }

            return saved;
        }

        /// <summary>校验并保存 Q/E 配装（技能必须存在于全局技能池）。</summary>
        public HubOperationResult AssignSkills(string mercenaryId, string equippedQSkillId, string equippedESkillId)
        {
            HubOperationResult failure;
            if (!EnsureLoaded(out failure)) return failure;

            SaveMercenary mercenary = _slotData.hub.FindMercenary(mercenaryId);
            if (mercenary == null)
            {
                return HubOperationResult.Fail(HubError.MercenaryNotFound, UIText.Format(ConfigUITexts.Hub.DataMercMissing, mercenaryId));
            }

            string qSkillId = equippedQSkillId != null ? equippedQSkillId.Trim() : string.Empty;
            string eSkillId = equippedESkillId != null ? equippedESkillId.Trim() : string.Empty;
            if (qSkillId.Length == 0 || eSkillId.Length == 0)
            {
                return HubOperationResult.Fail(HubError.InvalidArgument, ConfigUITexts.Hub.DataSkillsEmpty);
            }

            if (!IsSkillAvailable(qSkillId))
            {
                return HubOperationResult.Fail(HubError.InvalidArgument, UIText.Format(ConfigUITexts.Hub.DataQNotInPool, qSkillId));
            }

            if (!IsSkillAvailable(eSkillId))
            {
                return HubOperationResult.Fail(HubError.InvalidArgument, UIText.Format(ConfigUITexts.Hub.DataENotInPool, eSkillId));
            }

            // 技能树门禁：必须点亮对应节点后才能装配。
            // 兼容旧档：技能已在该佣兵 Q/E 任意槽位装备时放行（旧档可能带着未解锁节点的技能）。
            if (!IsSkillUnlockedFor(mercenary, qSkillId) && !IsSkillEquipped(mercenary, qSkillId))
            {
                return HubOperationResult.Fail(
                    HubError.InvalidArgument,
                    UIText.Format(ConfigUITexts.Hub.DataQLocked, SkillDisplayForGate(qSkillId)));
            }

            if (!IsSkillUnlockedFor(mercenary, eSkillId) && !IsSkillEquipped(mercenary, eSkillId))
            {
                return HubOperationResult.Fail(
                    HubError.InvalidArgument,
                    UIText.Format(ConfigUITexts.Hub.DataELocked, SkillDisplayForGate(eSkillId)));
            }

            mercenary.equippedQSkillId = qSkillId;
            mercenary.equippedESkillId = eSkillId;
            return SaveInternal(UIText.Format(ConfigUITexts.Hub.DataLoadoutSaved, mercenary.name));
        }

        /// <summary>
        /// 下潜准备：确定出战佣兵、补齐默认 Q/E、读取工作台加成，并把出战参数与预装补给写入
        /// RunSessionContext（战斗场景直接读取，不依赖场景引用）。
        /// slotIndex &lt; 0 表示沿用当前已加载槽。
        /// </summary>
        public HubDeployResult PrepareDeployment(int slotIndex = -1)
        {
            HubOperationResult failure;
            if (!EnsureLoaded(out failure)) return HubDeployResult.Fail(failure.Error, failure.Message);

            int targetSlot = slotIndex >= 0 ? slotIndex : _slotIndex;
            if (targetSlot < 0 || targetSlot >= _saveService.SlotCount)
            {
                return HubDeployResult.Fail(HubError.InvalidSlot, "存档槽下标越界：" + targetSlot);
            }

            if (targetSlot != _slotIndex)
            {
                HubOperationResult loaded = LoadSlot(targetSlot);
                if (!loaded.Success) return HubDeployResult.Fail(loaded.Error, loaded.Message);
            }

            if (!_slotData.hub.isSeeded)
            {
                HubOperationResult seeded = EnsureSeeded();
                if (!seeded.Success) return HubDeployResult.Fail(seeded.Error, seeded.Message);
            }

            SaveMercenary mercenary = _slotData.hub.FindMercenary(_slotData.hub.activeMercenaryId);
            if (mercenary == null || !mercenary.CanDeploy())
            {
                SaveMercenary available = FindFirstAvailable(_slotData.hub);
                if (available != null)
                {
                    mercenary = available;
                }
                else
                {
                    HubRecruitResult emergency = EnsureDebtEmergencyRecruit();
                    if (emergency.Success && !string.IsNullOrEmpty(emergency.MercenaryId))
                    {
                        mercenary = _slotData.hub.FindMercenary(emergency.MercenaryId);
                    }
                }
            }

            if (mercenary == null || !mercenary.CanDeploy())
            {
                return HubDeployResult.Fail(
                    HubError.NoDeployableMercenary,
                    ConfigUITexts.Hub.DataNoDeployable);
            }

            _slotData.hub.activeMercenaryId = mercenary.id;
            NormalizeMercenarySkills(mercenary);

            List<SaveItemStack> loadout = CloneLoadout(_slotData.hub);
            RunSessionContext.SetActiveSession(targetSlot, mercenary.id);
            RunSessionContext.SetPreRunLoadout(
                mercenary.equippedQSkillId,
                mercenary.equippedESkillId,
                WorkshopMaxHpBonus,
                WorkshopSellBonusRatio,
                loadout);

            HubOperationResult saved = SaveInternal(UIText.Format(ConfigUITexts.Hub.DataPrepared, mercenary.name));
            if (!saved.Success) return HubDeployResult.Fail(saved.Error, saved.Message);

            return new HubDeployResult
            {
                Success = true,
                Error = HubError.None,
                Message = saved.Message,
                SlotIndex = targetSlot,
                MercenaryId = mercenary.id,
                QSkillId = mercenary.equippedQSkillId,
                ESkillId = mercenary.equippedESkillId,
                WorkshopMaxHpBonus = WorkshopMaxHpBonus,
                WorkshopSellBonusRatio = WorkshopSellBonusRatio,
                LoadoutItemCount = loadout.Count,
            };
        }

        // =====================================================================================
        // 内部辅助
        // =====================================================================================

        private bool EnsureLoaded(out HubOperationResult failure)
        {
            if (_slotData == null)
            {
                failure = HubOperationResult.Fail(HubError.NotLoaded, ConfigUITexts.Hub.DataNotLoaded);
                return false;
            }

            EnsureCollections();
            failure = HubOperationResult.Ok();
            return true;
        }

        private void EnsureCollections()
        {
            if (_slotData.run == null) _slotData.run = new SaveRunSnapshot();
            if (_slotData.hub == null) _slotData.hub = new SaveHubSnapshot();

            SaveHubSnapshot hub = _slotData.hub;
            if (hub.warehouseItems == null) hub.warehouseItems = new List<SaveItemStack>();
            if (hub.mercenaries == null) hub.mercenaries = new List<SaveMercenary>();
            if (hub.workshopUpgrades == null) hub.workshopUpgrades = new List<SaveWorkshopUpgrade>();
            if (hub.preRunLoadoutItems == null) hub.preRunLoadoutItems = new List<SaveItemStack>();
        }

        private HubOperationResult SaveInternal(string successMessage)
        {
            if (_saveService == null || _slotData == null || _slotIndex < 0)
            {
                return HubOperationResult.Fail(HubError.NotLoaded, ConfigUITexts.Hub.DataNotLoaded);
            }

            SaveOperationResult result = _saveService.SaveSlot(_slotIndex, _slotData);
            if (!result.Success)
            {
                return HubOperationResult.Fail(HubError.SaveFailed, UIText.Format(ConfigUITexts.Hub.DataSaveFailed, result.Message));
            }

            RaiseChanged();
            return HubOperationResult.Ok(successMessage);
        }

        private void RaiseChanged()
        {
            Action<HubDataService> handler = Changed;
            if (handler == null) return;

            try
            {
                handler(this);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        private ItemDefinitionSO ResolveItem(string itemId)
        {
            if (string.IsNullOrEmpty(itemId) || _itemResolver == null) return null;
            return _itemResolver(itemId);
        }

        private static SaveMercenary EnsureStarterMercenary(SaveHubSnapshot hub)
        {
            SaveMercenary starter = hub.FindMercenary(SaveConstants.DefaultStarterMercenaryId);
            if (starter != null) return starter;

            starter = SaveMercenary.Create(
                SaveConstants.DefaultStarterMercenaryId,
                SaveConstants.DefaultStarterMercenaryName);
            hub.mercenaries.Add(starter);
            return starter;
        }

        private static SaveMercenary FindFirstAvailable(SaveHubSnapshot hub)
        {
            if (hub == null || hub.mercenaries == null) return null;

            for (int i = 0; i < hub.mercenaries.Count; i++)
            {
                SaveMercenary mercenary = hub.mercenaries[i];
                if (mercenary != null && mercenary.CanDeploy()) return mercenary;
            }

            return null;
        }

        private SaveMercenary CreateRecruitMercenary()
        {
            SaveMercenary mercenary = SaveMercenary.Create(NextMercenaryId(), RollRecruitName());
            mercenary.level = 1;
            mercenary.experience = 0;
            mercenary.corruption = 0;
            mercenary.sanity = 100;
            mercenary.status = MercenaryStatus.Available;
            mercenary.recoveryRunsRemaining = 0;
            mercenary.Sanitize();
            return mercenary;
        }

        private string NextMercenaryId()
        {
            int serial = (_slotData.hub.mercenaries != null ? _slotData.hub.mercenaries.Count : 0) + 1;
            while (true)
            {
                string candidate = "mercenary_" + serial.ToString(CultureInfo.InvariantCulture);
                if (_slotData.hub.FindMercenary(candidate) == null) return candidate;
                serial++;
            }
        }

        private string RollRecruitName()
        {
            return RecruitNamePool[_random.Next(RecruitNamePool.Length)];
        }

        private SaveMercenary FindMercenary(string mercenaryId)
        {
            if (_slotData == null || _slotData.hub == null || string.IsNullOrEmpty(mercenaryId)) return null;
            return _slotData.hub.FindMercenary(mercenaryId);
        }

        private static string NormalizeSkillId(string skillId)
        {
            return skillId != null ? skillId.Trim() : string.Empty;
        }

        /// <summary>技能树门禁判断：目录内技能必须出现在佣兵的已解锁节点列表中。</summary>
        private static bool IsSkillUnlockedFor(SaveMercenary mercenary, string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return false;

            SkillTreeNodeDefinition node = SkillTreeCatalog.GetNodeBySkillId(skillId);
            if (node == null) return true; // 非技能树技能：沿用旧行为直接放行

            if (mercenary == null || mercenary.unlockedSkillNodeIds == null) return false;

            for (int i = 0; i < mercenary.unlockedSkillNodeIds.Count; i++)
            {
                string unlockedId = mercenary.unlockedSkillNodeIds[i];
                if (string.IsNullOrEmpty(unlockedId)) continue;
                if (string.Equals(unlockedId, node.Id, StringComparison.Ordinal)) return true;

                // 兼容早期存档：节点列表里可能记录的是技能 id 而非节点 id。
                SkillTreeNodeDefinition legacy = SkillTreeCatalog.GetNode(unlockedId);
                if (legacy != null && !string.IsNullOrEmpty(legacy.SkillId)
                    && string.Equals(legacy.SkillId, skillId, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>兼容旧档：该技能当前已装备在此佣兵的 Q 或 E 槽位（旧档可能带着未解锁节点的技能）。</summary>
        private static bool IsSkillEquipped(SaveMercenary mercenary, string skillId)
        {
            if (mercenary == null || string.IsNullOrEmpty(skillId)) return false;

            // 空槽就是空槽：不能再把空值解析成默认技能，否则「未解锁的默认技能」会被当成已装配而绕过门禁。
            string q = NormalizeSkillId(mercenary.equippedQSkillId);
            string e = NormalizeSkillId(mercenary.equippedESkillId);
            return string.Equals(q, skillId, StringComparison.Ordinal)
                || string.Equals(e, skillId, StringComparison.Ordinal);
        }

        private static string SkillDisplayForGate(string skillId)
        {
            SkillTreeNodeDefinition node = SkillTreeCatalog.GetNodeBySkillId(skillId);
            if (node != null && !string.IsNullOrEmpty(node.DisplayName)) return "【" + node.DisplayName + "】";
            return "（" + skillId + "）";
        }

        private static void AppendSkillTreeSkills(List<string> skillIds)
        {
            if (skillIds == null) return;

            IReadOnlyList<SkillTreeNodeDefinition> nodes = SkillTreeCatalog.Nodes;
            for (int i = 0; i < nodes.Count; i++)
            {
                SkillTreeNodeDefinition node = nodes[i];
                if (node == null || !node.UnlocksSkill || string.IsNullOrEmpty(node.SkillId)) continue;

                bool exists = false;
                for (int k = 0; k < skillIds.Count; k++)
                {
                    if (string.Equals(skillIds[k], node.SkillId, StringComparison.Ordinal))
                    {
                        exists = true;
                        break;
                    }
                }

                if (!exists) skillIds.Add(node.SkillId);
            }
        }

        private bool IsSkillAvailable(string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return false;

            for (int i = 0; i < _availableSkillIds.Count; i++)
            {
                if (string.Equals(_availableSkillIds[i], skillId, StringComparison.Ordinal)) return true;
            }

            return false;
        }

        private void NormalizeMercenarySkills(SaveMercenary mercenary)
        {
            if (mercenary == null) return;

            // task-122：新档 Q/E 空槽。不可用（含空串）时清空为「未装配」，不再回退默认技能；
            // 解锁链条（u9 光切 / u23 圣光斩）必须由玩家在技能树里真正走通后才能装配。
            if (!IsSkillAvailable(mercenary.equippedQSkillId))
            {
                mercenary.equippedQSkillId = string.Empty;
            }

            if (!IsSkillAvailable(mercenary.equippedESkillId))
            {
                mercenary.equippedESkillId = string.Empty;
            }
        }

        private void ClearActiveIfRemoved(string mercenaryId)
        {
            if (_slotData.hub.activeMercenaryId == mercenaryId)
            {
                _slotData.hub.activeMercenaryId = string.Empty;
                SaveMercenary available = FindFirstAvailable(_slotData.hub);
                if (available != null) _slotData.hub.activeMercenaryId = available.id;
            }
        }

        /// <summary>
        /// 欠债扣缴：从玩家级欠债（<see cref="SaveHubSnapshot.debtAmount"/>）中扣除，
        /// 返实际还债额，并通过 <paramref name="suppliesGained"/> 返回真正进入物资的部分。
        /// 单笔收入按 DebtRepayRatio 计算计划还款额，欠债不足时只还剩余部分。
        /// </summary>
        private int ApplyDebtRepayment(SaveHubSnapshot hub, int revenue, out int suppliesGained)
        {
            suppliesGained = revenue;
            if (hub == null || revenue <= 0) return 0;

            int debt = Mathf.Max(0, hub.debtAmount);
            if (debt <= 0) return 0;

            int planned = Mathf.FloorToInt(revenue * _economy.DebtRepayRatio);
            int repay = Mathf.Min(planned, debt);
            hub.debtAmount = debt - repay;
            suppliesGained = revenue - repay;
            return repay;
        }

        private int CountCarryCapacity(ItemDefinitionSO item)
        {
            if (item == null) return 0;

            int slotsUsed = 0;
            int stackCapacity = 0;
            List<SaveItemStack> loadout = _slotData.hub.preRunLoadoutItems;
            for (int i = 0; i < loadout.Count; i++)
            {
                SaveItemStack stack = loadout[i];
                if (stack == null || stack.IsEmpty() || stack.placement != ItemPlacement.CarrySlot) continue;

                slotsUsed++;
                if (stack.itemId == item.Id && stack.count < item.MaxStack)
                {
                    stackCapacity += item.MaxStack - stack.count;
                }
            }

            int freeSlots = Mathf.Max(0, _inventoryConfig.QuickSlotCount - slotsUsed);
            return stackCapacity + freeSlots * item.MaxStack;
        }

        private int CountBackpackCapacity(ItemDefinitionSO item)
        {
            if (item == null) return 0;

            int capacity = _inventoryConfig.MainCapacity;
            bool[] occupied = new bool[capacity];
            int stackCapacity = 0;

            List<SaveItemStack> loadout = _slotData.hub.preRunLoadoutItems;
            for (int i = 0; i < loadout.Count; i++)
            {
                SaveItemStack stack = loadout[i];
                if (stack == null || stack.IsEmpty() || stack.placement != ItemPlacement.Backpack) continue;

                int size = GetItemSlotSize(stack.itemId);
                MarkOccupied(occupied, stack.slotIndex, size);

                if (stack.itemId == item.Id && stack.count < item.MaxStack)
                {
                    stackCapacity += item.MaxStack - stack.count;
                }
            }

            bool[] scratch = (bool[])occupied.Clone();
            int added = 0;
            while (true)
            {
                int anchor = FindFreeAnchor(scratch, item.SlotSize);
                if (anchor < 0) break;

                for (int i = 0; i < item.SlotSize; i++) scratch[anchor + i] = true;
                added += item.MaxStack;
            }

            return stackCapacity + added;
        }

        private void AddToCarry(ItemDefinitionSO item, int count)
        {
            int remaining = count;
            List<SaveItemStack> loadout = _slotData.hub.preRunLoadoutItems;

            for (int i = 0; i < loadout.Count && remaining > 0; i++)
            {
                SaveItemStack stack = loadout[i];
                if (stack == null || stack.placement != ItemPlacement.CarrySlot || stack.itemId != item.Id) continue;

                int add = Mathf.Min(remaining, item.MaxStack - stack.count);
                if (add <= 0) continue;

                stack.count += add;
                remaining -= add;
            }

            while (remaining > 0)
            {
                int add = Mathf.Min(remaining, item.MaxStack);
                loadout.Add(SaveItemStack.Create(item.Id, add, -1, ItemPlacement.CarrySlot));
                remaining -= add;
            }
        }

        private void AddToBackpack(ItemDefinitionSO item, int count)
        {
            int remaining = count;
            List<SaveItemStack> loadout = _slotData.hub.preRunLoadoutItems;

            for (int i = 0; i < loadout.Count && remaining > 0; i++)
            {
                SaveItemStack stack = loadout[i];
                if (stack == null || stack.placement != ItemPlacement.Backpack || stack.itemId != item.Id) continue;

                int add = Mathf.Min(remaining, item.MaxStack - stack.count);
                if (add <= 0) continue;

                stack.count += add;
                remaining -= add;
            }

            bool[] occupied = BuildBackpackOccupancy();
            while (remaining > 0)
            {
                int anchor = FindFreeAnchor(occupied, item.SlotSize);
                if (anchor < 0) break;

                int add = Mathf.Min(remaining, item.MaxStack);
                for (int i = 0; i < item.SlotSize; i++) occupied[anchor + i] = true;
                loadout.Add(SaveItemStack.Create(item.Id, add, anchor, ItemPlacement.Backpack));
                remaining -= add;
            }
        }

        private bool[] BuildBackpackOccupancy()
        {
            bool[] occupied = new bool[Mathf.Max(1, _inventoryConfig.MainCapacity)];
            List<SaveItemStack> loadout = _slotData.hub.preRunLoadoutItems;
            for (int i = 0; i < loadout.Count; i++)
            {
                SaveItemStack stack = loadout[i];
                if (stack == null || stack.IsEmpty() || stack.placement != ItemPlacement.Backpack) continue;

                MarkOccupied(occupied, stack.slotIndex, GetItemSlotSize(stack.itemId));
            }

            return occupied;
        }

        private static void MarkOccupied(bool[] occupied, int slotIndex, int size)
        {
            if (occupied == null || slotIndex < 0 || slotIndex >= occupied.Length) return;

            int end = Mathf.Min(occupied.Length, slotIndex + Mathf.Max(1, size));
            for (int i = slotIndex; i < end; i++) occupied[i] = true;
        }

        private static int FindFreeAnchor(bool[] occupied, int size)
        {
            if (occupied == null) return -1;

            int width = Mathf.Max(1, size);
            for (int anchor = 0; anchor + width <= occupied.Length; anchor++)
            {
                bool free = true;
                for (int i = 0; i < width; i++)
                {
                    if (!occupied[anchor + i]) continue;
                    free = false;
                    break;
                }

                if (free) return anchor;
            }

            return -1;
        }

        private int GetItemSlotSize(string itemId)
        {
            ItemDefinitionSO item = ResolveItem(itemId);
            return item != null ? item.SlotSize : 1;
        }

        private static List<SaveItemStack> CloneLoadout(SaveHubSnapshot hub)
        {
            List<SaveItemStack> copy = new List<SaveItemStack>();
            if (hub == null || hub.preRunLoadoutItems == null) return copy;

            for (int i = 0; i < hub.preRunLoadoutItems.Count; i++)
            {
                SaveItemStack stack = hub.preRunLoadoutItems[i];
                if (stack != null && !stack.IsEmpty()) copy.Add(stack.Clone());
            }

            return copy;
        }
    }
}
