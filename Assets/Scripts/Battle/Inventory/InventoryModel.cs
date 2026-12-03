using System;
using System.Collections.Generic;
using Rouge.Core.Data;
using Rouge.Save;
using UnityEngine;

namespace Rouge.Battle.Inventory
{
    /// <summary>
    /// 主背包 + 单格随身补给槽的纯 C# 数据模型（不依赖 MonoBehaviour，可在 EditMode 直接单测）。
    ///
    /// ▸ 固定格位 + 锚点模型（解决多格物品与安全格的核心歧义）：
    ///   · mainSlots 长度固定为 Capacity（默认 11）。每个物品只在一个「锚点格」上保存条目；
    ///   · slotSize = 2/3 的物品从锚点向后连续占用，非锚点格 mainSlots 为 null，
    ///     ownerOfSlot[i] 记录该格归属的锚点下标；
    ///   · UsedSlots = Σ 锚点条目.OccupiedSlotCount，与占用表天然一致，不会重复计数；
    ///   · 前 SafeSlotCount 格是贴身安全格。物品放入安全格时必须「整件」位于安全格内
    ///     （例如 2 格安全格放 slotSize = 2 的大件只能锚定在格 0），避免快速撤离时出现
    ///     “半件物品算不算带出”的歧义；
    ///   · 随身补给槽独立于主背包占格：不计入 UsedSlots / FillRatio，但计入总重量负重，
    ///     只接受单格消耗品；
    ///   · 负重按「总重量」判定：主背包 + 随身补给槽内所有物品的单件重量 × 数量之和，
    ///     超过 MaxWeight × overweightRatio 时降速（默认 70%），达到 MaxWeight（100%）后禁止继续拾取。
    ///
    /// ▸ 事件：所有成功写操作统一走 NotifyChanged()；OnInventoryChanged 每次必发，
    ///   OnOverweightChanged 仅在 IsOverweight 翻转时发。
    /// </summary>
    public sealed class InventoryModel : IInventoryService
    {
        private readonly InventoryConfigSO _config;
        private readonly int _capacity;
        private readonly int _safeSlotCount;

        /// <summary>锚点格 → 条目；非锚点格与空格均为 null。</summary>
        private readonly InventorySlotEntry[] _mainSlots;

        /// <summary>格位 → 占据它的锚点下标；-1 表示空格。</summary>
        private readonly int[] _ownerOfSlot;

        private InventorySlotEntry _quickSlot;
        private bool _lastOverweight;

        /// <summary>重量比较的浮点容差（避免 10.0 被算成 9.999999 而无法判定 100% 上限）。</summary>
        private const float WeightEpsilon = 0.0001f;

        public InventoryModel(InventoryConfigSO config)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            _config = config;
            _capacity = config.MainCapacity;
            _safeSlotCount = Mathf.Clamp(config.SafeSlotCount, 0, _capacity);
            _mainSlots = new InventorySlotEntry[_capacity];
            _ownerOfSlot = new int[_capacity];
            for (int i = 0; i < _capacity; i++)
            {
                _ownerOfSlot[i] = -1;
            }

            _lastOverweight = false;
        }

        // ───────────────────────────── 只读状态 ─────────────────────────────

        /// <summary>使用的背包配置（只读引用）。</summary>
        public InventoryConfigSO Config { get { return _config; } }

        public int Capacity { get { return _capacity; } }

        public int SafeSlotCount { get { return _safeSlotCount; } }

        /// <summary>当前模型只实现 1 格随身补给槽（配置中的 quickSlotCount 预留给后续扩展）。</summary>
        public int QuickSlotCount { get { return 1; } }

        public int UsedSlots
        {
            get
            {
                int used = 0;
                for (int i = 0; i < _capacity; i++)
                {
                    InventorySlotEntry entry = _mainSlots[i];
                    if (entry != null)
                    {
                        used += entry.OccupiedSlotCount;
                    }
                }

                return used;
            }
        }

        public int FreeSlots { get { return _capacity - UsedSlots; } }

        public float FillRatio
        {
            get { return _capacity > 0 ? (float)UsedSlots / _capacity : 0f; }
        }

        /// <summary>
        /// 当前总重量：主背包 + 随身补给槽内所有物品的单件重量 × 数量。
        /// 实时累加（物品总量很小，无需缓存），保证任何增减物品后无需额外同步。
        /// </summary>
        public float CurrentTotalWeight
        {
            get
            {
                float total = 0f;
                for (int i = 0; i < _capacity; i++)
                {
                    InventorySlotEntry entry = _mainSlots[i];
                    if (entry != null && !entry.IsEmpty)
                    {
                        total += entry.Item.Weight * entry.Count;
                    }
                }

                if (HasQuickSlotItem)
                {
                    total += _quickSlot.Item.Weight * _quickSlot.Count;
                }

                return total;
            }
        }

        /// <summary>角色负重上限（配置值）。</summary>
        public float MaxWeight { get { return _config.MaxWeight; } }

        /// <summary>总重量占负重上限的比例（可超过 1，用于 UI 预警与上限提示）。</summary>
        public float WeightRatio
        {
            get
            {
                float max = MaxWeight;
                return max > 0f ? CurrentTotalWeight / max : 0f;
            }
        }

        public bool IsOverweight
        {
            // 加 WeightEpsilon 容差：总重量由多件浮点重量累加而来（如 4.5 + 1.5 + 5×0.2），
            // 恰好 70% 时会算出 7.0000001，若不补偿会被误判为「超过 70%」而错误降速。
            get { return CurrentTotalWeight > MaxWeight * _config.OverweightRatio + WeightEpsilon; }
        }

        public bool IsWeightCapped
        {
            get { return CurrentTotalWeight >= MaxWeight - WeightEpsilon; }
        }

        public float CurrentSpeedMultiplier
        {
            get { return IsOverweight ? _config.OverweightSpeedMultiplier : 1f; }
        }

        public InventorySlotEntry QuickSlot
        {
            get { return HasQuickSlotItem ? _quickSlot : null; }
        }

        public event Action OnInventoryChanged;
        public event Action<bool> OnOverweightChanged;

        // ───────────────────────────── 只读查询 ─────────────────────────────

        public InventorySlotEntry GetSlot(int index)
        {
            return IsValidSlotIndex(index) ? _mainSlots[index] : null;
        }

        public InventorySlotEntry GetEntryAt(int index)
        {
            int anchor = GetAnchorIndexAt(index);
            return anchor >= 0 ? _mainSlots[anchor] : null;
        }

        public int GetAnchorIndexAt(int index)
        {
            return IsValidSlotIndex(index) ? _ownerOfSlot[index] : -1;
        }

        public bool IsSlotSafe(int index)
        {
            return index >= 0 && index < _safeSlotCount;
        }

        public bool IsSlotOccupied(int index)
        {
            return GetAnchorIndexAt(index) >= 0;
        }

        /// <summary>
        /// 负重上限检查：当前总重量放入 count 件 item 后是否仍不超过 MaxWeight。
        /// 已达 100% 上限、item 为空或 count ≤ 0 时返回 false。
        /// </summary>
        public bool CanFitWeight(ItemDefinitionSO item, int count)
        {
            if (item == null || count <= 0)
            {
                return false;
            }

            return count <= GetMaxAddableCountByWeight(item);
        }

        /// <summary>
        /// 在负重上限内还能放入的 item 数量（受剩余负重与单件重量限制）。
        /// 返回 0 表示已达 100% 上限或该物品单件即超重，禁止继续拾取。
        /// </summary>
        public int GetMaxAddableCountByWeight(ItemDefinitionSO item)
        {
            if (item == null)
            {
                return 0;
            }

            float unitWeight = item.Weight;
            if (unitWeight <= 0f)
            {
                // 零重量物品不吃负重，只受格位限制。
                return int.MaxValue;
            }

            float room = MaxWeight - CurrentTotalWeight;
            if (room <= WeightEpsilon)
            {
                return 0;
            }

            // 加 1e-4 容差，避免 0.8 这种重量因浮点误差被少算一件。
            int max = Mathf.FloorToInt(room / unitWeight + WeightEpsilon);
            return Mathf.Max(0, max);
        }

        // ───────────────────────────── 放入 / 移动 ─────────────────────────────

        public bool TryAddItem(ItemDefinitionSO item, int count, out int remaining)
        {
            if (item == null)
            {
                remaining = Mathf.Max(0, count);
                return false;
            }

            if (count <= 0)
            {
                remaining = 0;
                return false;
            }

            // 负重硬上限：总重量达 100%，或放入后将超过上限时按剩余负重截断数量，
            // 不替换任何已有物品（格位有空也禁止越重拾取）。
            int allowed = Mathf.Min(count, GetMaxAddableCountByWeight(item));
            if (allowed <= 0)
            {
                remaining = count;
                return false;
            }

            int left = allowed;

            // 第一优先级：补满已有同类未满堆叠格（从前往后）。
            for (int i = 0; i < _capacity && left > 0; i++)
            {
                InventorySlotEntry entry = _mainSlots[i];
                if (entry == null || entry.IsEmpty || entry.Item != item)
                {
                    continue;
                }

                int space = item.MaxStack - entry.Count;
                if (space <= 0)
                {
                    continue;
                }

                int add = Mathf.Min(space, left);
                entry.Count += add;
                left -= add;
            }

            // 第二优先级：从前往后开辟新格；多格物品要求连续 footprint 全部可用。
            for (int i = 0; i < _capacity && left > 0; i++)
            {
                if (!CanPlaceAt(i, item.SlotSize))
                {
                    continue;
                }

                int stackCount = Mathf.Min(item.MaxStack, left);
                PlaceEntryAt(i, new InventorySlotEntry(item, stackCount));
                left -= stackCount;
            }

            remaining = left + (count - allowed);
            if (remaining < count)
            {
                NotifyChanged();
            }

            return remaining == 0;
        }

        public bool TryMoveOrSwap(int fromIndex, int toIndex)
        {
            if (!IsValidSlotIndex(fromIndex) || !IsValidSlotIndex(toIndex))
            {
                return false;
            }

            // 允许从多格物品的任意一格发起拖拽，统一解析到锚点。
            int sourceAnchor = _ownerOfSlot[fromIndex];
            if (sourceAnchor < 0)
            {
                return false;
            }

            InventorySlotEntry source = _mainSlots[sourceAnchor];
            if (source == null || source.IsEmpty)
            {
                return false;
            }

            int sourceSize = source.OccupiedSlotCount;
            // 落在自己身上（含自身占用的扩展格）视为无效拖拽。
            if (toIndex >= sourceAnchor && toIndex < sourceAnchor + sourceSize)
            {
                return false;
            }

            int targetAnchor = _ownerOfSlot[toIndex];

            // 目标为空：整体移动。
            if (targetAnchor < 0)
            {
                if (!CanPlaceAt(toIndex, sourceSize, sourceAnchor))
                {
                    return false;
                }

                RemoveEntryAt(sourceAnchor);
                PlaceEntryAt(toIndex, source);
                NotifyChanged();
                return true;
            }

            if (targetAnchor == sourceAnchor)
            {
                return false;
            }

            InventorySlotEntry target = _mainSlots[targetAnchor];
            if (target == null || target.IsEmpty)
            {
                return false;
            }

            // 目标被占：交换。落点选目标物品的锚点，需同时满足两边的新 footprint。
            int targetSize = target.OccupiedSlotCount;
            if (!CanPlaceAt(targetAnchor, sourceSize, sourceAnchor, targetAnchor))
            {
                return false;
            }

            if (!CanPlaceAt(sourceAnchor, targetSize, sourceAnchor, targetAnchor))
            {
                return false;
            }

            // 交换后两件物品的新 footprint 之间也不能重叠。
            if (RangesOverlap(targetAnchor, sourceSize, sourceAnchor, targetSize))
            {
                return false;
            }

            RemoveEntryAt(sourceAnchor);
            RemoveEntryAt(targetAnchor);
            PlaceEntryAt(targetAnchor, source);
            PlaceEntryAt(sourceAnchor, target);
            NotifyChanged();
            return true;
        }

        public bool TryMoveToQuickSlot(int fromMainIndex)
        {
            if (!IsValidSlotIndex(fromMainIndex))
            {
                return false;
            }

            int sourceAnchor = _ownerOfSlot[fromMainIndex];
            if (sourceAnchor < 0)
            {
                return false;
            }

            InventorySlotEntry source = _mainSlots[sourceAnchor];
            if (source == null || source.IsEmpty || !CanStoreInQuickSlot(source.Item))
            {
                return false;
            }

            // 槽为空：直接移动。
            if (!HasQuickSlotItem)
            {
                RemoveEntryAt(sourceAnchor);
                _quickSlot = source;
                NotifyChanged();
                return true;
            }

            // 槽已占用：仅当槽内也是单格消耗品时互换（两者都只占 1 格）。
            InventorySlotEntry quick = _quickSlot;
            if (quick == null || quick.IsEmpty || !CanStoreInQuickSlot(quick.Item))
            {
                return false;
            }

            RemoveEntryAt(sourceAnchor);
            PlaceEntryAt(sourceAnchor, quick);
            _quickSlot = source;
            NotifyChanged();
            return true;
        }

        public bool TryMoveFromQuickSlot(int toMainIndex)
        {
            if (!HasQuickSlotItem || !IsValidSlotIndex(toMainIndex))
            {
                return false;
            }

            InventorySlotEntry quick = _quickSlot;
            if (quick == null || quick.IsEmpty || !CanStoreInQuickSlot(quick.Item))
            {
                return false;
            }

            int targetAnchor = _ownerOfSlot[toMainIndex];

            // 目标为空：直接放入。
            if (targetAnchor < 0)
            {
                if (!CanPlaceAt(toMainIndex, quick.OccupiedSlotCount))
                {
                    return false;
                }

                _quickSlot = null;
                PlaceEntryAt(toMainIndex, quick);
                NotifyChanged();
                return true;
            }

            // 目标被占：仅当目标也是单格消耗品时互换。
            InventorySlotEntry target = _mainSlots[targetAnchor];
            if (target == null || target.IsEmpty || !CanStoreInQuickSlot(target.Item))
            {
                return false;
            }

            RemoveEntryAt(targetAnchor);
            PlaceEntryAt(targetAnchor, quick);
            _quickSlot = target;
            NotifyChanged();
            return true;
        }

        /// <summary>
        /// 用 next 原子替换 slotIndex 所在格位当前物品（Build 融合升阶专用）。
        /// 要求：index 指向已占用格；next 非空且占格宽度与当前物品一致（Build 一律 1 格）；
        /// 数量沿用原条目（Build 恒为 1）。成功后才重算重量并通知变化，失败时背包状态完全不变。
        /// </summary>
        /// <param name="slotIndex">目标格下标（多格物品传 footprint 内任一格都可以）。</param>
        /// <param name="next">替换后的物品定义。</param>
        /// <param name="error">失败原因（成功时为空串），便于日志与探针断言。</param>
        public bool TryReplaceSlotItem(int slotIndex, ItemDefinitionSO next, out string error)
        {
            if (!IsValidSlotIndex(slotIndex))
            {
                error = "槽位下标越界：" + slotIndex;
                return false;
            }

            int anchor = _ownerOfSlot[slotIndex];
            if (anchor < 0)
            {
                error = "槽位为空，无法替换：" + slotIndex;
                return false;
            }

            InventorySlotEntry entry = _mainSlots[anchor];
            if (entry == null || entry.IsEmpty)
            {
                error = "槽位为空，无法替换：" + slotIndex;
                return false;
            }

            if (next == null)
            {
                error = "替换目标物品为空。";
                return false;
            }

            int size = entry.OccupiedSlotCount;
            if (next.SlotSize != size)
            {
                error = "占格宽度不一致：当前 " + size + " 格，目标 " + next.SlotSize + " 格。";
                return false;
            }

            // 同宽替换是原地换物：锚点与 footprint 都不变，这里只做一次自检（忽略自身占用）。
            if (!CanPlaceAt(anchor, size, anchor))
            {
                error = "锚点 " + anchor + " 无法容纳 " + size + " 格替换物。";
                return false;
            }

            int count = Mathf.Clamp(entry.Count, 1, next.MaxStack);
            RemoveEntryAt(anchor);
            PlaceEntryAt(anchor, new InventorySlotEntry(next, count));
            NotifyChanged();
            error = string.Empty;
            return true;
        }

        // ───────────────────────────── 丢弃 / 使用 ─────────────────────────────

        public bool TryDropFromSlot(int index, out ItemDefinitionSO droppedItem, out int droppedCount)
        {
            droppedItem = null;
            droppedCount = 0;

            if (!IsValidSlotIndex(index))
            {
                return false;
            }

            int anchor = _ownerOfSlot[index];
            if (anchor < 0)
            {
                return false;
            }

            InventorySlotEntry entry = _mainSlots[anchor];
            if (entry == null || entry.IsEmpty)
            {
                return false;
            }

            droppedItem = entry.Item;
            droppedCount = entry.Count;
            RemoveEntryAt(anchor);
            NotifyChanged();
            return true;
        }

        public bool TryDropFromQuickSlot(out ItemDefinitionSO droppedItem, out int droppedCount)
        {
            droppedItem = null;
            droppedCount = 0;

            if (!HasQuickSlotItem)
            {
                return false;
            }

            droppedItem = _quickSlot.Item;
            droppedCount = _quickSlot.Count;
            _quickSlot = null;
            NotifyChanged();
            return true;
        }

        public bool TryUseQuickSlot(Action<ItemDefinitionSO> onUseEffect)
        {
            if (!HasQuickSlotItem)
            {
                return false;
            }

            InventorySlotEntry entry = _quickSlot;
            ItemDefinitionSO item = entry.Item;
            if (item == null || item.Category != ItemCategory.Consumable)
            {
                return false;
            }

            entry.Count -= 1;
            if (entry.Count <= 0)
            {
                _quickSlot = null;
            }

            NotifyChanged();
            if (onUseEffect != null)
            {
                onUseEffect(item);
            }

            return true;
        }

        public void ClearAll()
        {
            if (UsedSlots == 0 && !HasQuickSlotItem)
            {
                return;
            }

            for (int i = 0; i < _capacity; i++)
            {
                _mainSlots[i] = null;
                _ownerOfSlot[i] = -1;
            }

            _quickSlot = null;
            NotifyChanged();
        }

        // ───────────────────────────── 存档 DTO ─────────────────────────────

        public List<InventoryItemRecord> ExportItems()
        {
            List<InventoryItemRecord> records = new List<InventoryItemRecord>(_capacity + 1);

            for (int i = 0; i < _capacity; i++)
            {
                InventorySlotEntry entry = _mainSlots[i];
                if (entry == null || entry.IsEmpty)
                {
                    continue;
                }

                // 存档 v3：导出真实放置语义——锚点位于贴身安全格 → SafePocket，
                // 普通主背包格 → Backpack（CanPlaceAt 已保证整件物品不会跨出安全格）。
                ItemPlacement placement = IsSlotSafe(i) ? ItemPlacement.SafePocket : ItemPlacement.Backpack;
                records.Add(new InventoryItemRecord(entry.Item.Id, entry.Count, i, placement, false));
            }

            if (HasQuickSlotItem)
            {
                records.Add(new InventoryItemRecord(_quickSlot.Item.Id, _quickSlot.Count, -1, ItemPlacement.CarrySlot, true));
            }

            return records;
        }

        public bool ImportItems(IReadOnlyList<InventoryItemRecord> records,
                                Func<string, ItemDefinitionSO> resolveItem,
                                out string error)
        {
            error = string.Empty;

            if (records == null)
            {
                error = "物品记录列表不能为 null。";
                return false;
            }

            if (resolveItem == null)
            {
                error = "缺少 itemId → ItemDefinitionSO 的解析函数。";
                return false;
            }

            // 先写到临时模型，全部校验成功后再整体提交，避免半成品状态。
            InventoryModel temp = new InventoryModel(_config);
            for (int i = 0; i < records.Count; i++)
            {
                InventoryItemRecord record = records[i];
                int line = i + 1;

                if (record == null)
                {
                    error = "第 " + line + " 条物品记录为 null。";
                    return false;
                }

                if (string.IsNullOrWhiteSpace(record.itemId))
                {
                    error = "第 " + line + " 条物品记录缺少 itemId。";
                    return false;
                }

                ItemDefinitionSO item = resolveItem(record.itemId);
                if (item == null)
                {
                    error = "第 " + line + " 条物品记录的 itemId「" + record.itemId + "」未找到对应物品定义。";
                    return false;
                }

                if (record.count <= 0)
                {
                    error = "第 " + line + " 条物品记录数量必须大于 0（itemId=" + record.itemId + "）。";
                    return false;
                }

                if (record.count > item.MaxStack)
                {
                    error = "第 " + line + " 条物品记录数量 " + record.count + " 超过物品「"
                            + record.itemId + "」的堆叠上限 " + item.MaxStack + "。";
                    return false;
                }

                if (record.isQuickSlot)
                {
                    if (!CanStoreInQuickSlot(item))
                    {
                        error = "第 " + line + " 条物品记录「" + record.itemId
                                + "」不是单格消耗品，不能放入随身补给槽。";
                        return false;
                    }

                    if (temp.HasQuickSlotItem)
                    {
                        error = "第 " + line + " 条物品记录重复占用随身补给槽（当前只支持 1 格）。";
                        return false;
                    }

                    temp._quickSlot = new InventorySlotEntry(item, record.count);
                }
                else
                {
                    if (!temp.IsValidSlotIndex(record.slotIndex))
                    {
                        error = "第 " + line + " 条物品记录的 slotIndex " + record.slotIndex
                                + " 越界（合法范围 0~" + (temp._capacity - 1) + "）。";
                        return false;
                    }

                    if (!temp.CanPlaceAt(record.slotIndex, item.SlotSize))
                    {
                        error = "第 " + line + " 条物品记录「" + record.itemId + "」无法放在格 "
                                + record.slotIndex + "：格子重叠或超出贴身安全格范围。";
                        return false;
                    }

                    temp.PlaceEntryAt(record.slotIndex, new InventorySlotEntry(item, record.count));
                }
            }

            Array.Copy(temp._mainSlots, _mainSlots, _capacity);
            Array.Copy(temp._ownerOfSlot, _ownerOfSlot, _capacity);
            _quickSlot = temp._quickSlot;
            NotifyChanged();
            return true;
        }

        // ───────────────────────────── 内部工具 ─────────────────────────────

        private bool HasQuickSlotItem
        {
            get { return _quickSlot != null && !_quickSlot.IsEmpty; }
        }

        private static bool CanStoreInQuickSlot(ItemDefinitionSO item)
        {
            return item != null
                && item.Category == ItemCategory.Consumable
                && item.SlotSize == 1;
        }

        private bool IsValidSlotIndex(int index)
        {
            return index >= 0 && index < _capacity;
        }

        /// <summary>
        /// 锚点 anchor 能否放下 size 格物品：
        /// ① 不越过背包尾部；② 若锚点位于安全格，则整件必须落在安全格内；
        /// ③ footprint 内不能有其它物品（ignoreAnchorA/B 用于移动 / 交换前的预演）。
        /// </summary>
        private bool CanPlaceAt(int anchor, int size, int ignoreAnchorA = -1, int ignoreAnchorB = -1)
        {
            if (size <= 0 || anchor < 0 || anchor + size > _capacity)
            {
                return false;
            }

            if (anchor < _safeSlotCount && anchor + size > _safeSlotCount)
            {
                return false;
            }

            for (int i = anchor; i < anchor + size; i++)
            {
                int owner = _ownerOfSlot[i];
                if (owner >= 0 && owner != ignoreAnchorA && owner != ignoreAnchorB)
                {
                    return false;
                }
            }

            return true;
        }

        private void PlaceEntryAt(int anchor, InventorySlotEntry entry)
        {
            _mainSlots[anchor] = entry;
            int size = entry.OccupiedSlotCount;
            for (int i = 0; i < size; i++)
            {
                _ownerOfSlot[anchor + i] = anchor;
            }
        }

        private void RemoveEntryAt(int anchor)
        {
            InventorySlotEntry entry = _mainSlots[anchor];
            if (entry == null)
            {
                return;
            }

            int size = entry.OccupiedSlotCount;
            if (size <= 0)
            {
                _ownerOfSlot[anchor] = -1;
                _mainSlots[anchor] = null;
                return;
            }

            for (int i = 0; i < size; i++)
            {
                _ownerOfSlot[anchor + i] = -1;
            }

            _mainSlots[anchor] = null;
        }

        private static bool RangesOverlap(int anchorA, int sizeA, int anchorB, int sizeB)
        {
            return anchorA < anchorB + sizeB && anchorB < anchorA + sizeA;
        }

        private void NotifyChanged()
        {
            if (OnInventoryChanged != null)
            {
                OnInventoryChanged();
            }

            bool overweight = IsOverweight;
            if (overweight != _lastOverweight)
            {
                _lastOverweight = overweight;
                if (OnOverweightChanged != null)
                {
                    OnOverweightChanged(overweight);
                }
            }
        }
    }
}
