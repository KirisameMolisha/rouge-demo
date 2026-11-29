using System;
using System.Collections.Generic;
using Rouge.Core.Data;

namespace Rouge.Battle.Inventory
{
    /// <summary>
    /// 局内背包服务契约：主背包（前 N 格为贴身安全格）+ 1 格随身补给槽。
    ///
    /// 约定：
    /// · UsedSlots 只统计主背包的占格数（Σ 锚点条目.OccupiedSlotCount），随身槽不计入占格；
    /// · 负重按「总重量」判定：CurrentTotalWeight 合并计算主背包 + 随身补给槽内所有物品的单件重量 × 数量；
    /// · 总重量超过 MaxWeight * overweightRatio 时降速（默认 70% 起），达到 MaxWeight（100%）后禁止继续拾取；
    /// · TryAddItem 返回 true 表示“全部放入”，部分放入时已放入的部分不回滚，remaining 为剩余数量；
    /// · 所有写操作成功后才触发事件；失败操作不改变状态、不触发事件；
    /// · 索引越界、空槽、格子被自身占用等非法操作一律返回 false。
    /// </summary>
    public interface IInventoryService
    {
        /// <summary>主背包逻辑格位总数。</summary>
        int Capacity { get; }

        /// <summary>贴身安全格数量（前 N 格）。</summary>
        int SafeSlotCount { get; }

        /// <summary>随身补给槽数量（当前实现固定 1）。</summary>
        int QuickSlotCount { get; }

        /// <summary>主背包已占用格数（多格物品按实际占格累计）。</summary>
        int UsedSlots { get; }

        /// <summary>主背包剩余格数（= Capacity - UsedSlots）。</summary>
        int FreeSlots { get; }

        /// <summary>主背包占格比例（0~1，仅用于展示占格，不参与负重判定）。</summary>
        float FillRatio { get; }

        /// <summary>当前总重量：主背包 + 随身补给槽内所有物品的单件重量 × 数量。</summary>
        float CurrentTotalWeight { get; }

        /// <summary>角色负重上限（配置值，最小 0.1）。</summary>
        float MaxWeight { get; }

        /// <summary>总重量占负重上限的比例（CurrentTotalWeight / MaxWeight，可超过 1）。</summary>
        float WeightRatio { get; }

        /// <summary>是否超过负重降速阈值（CurrentTotalWeight &gt; MaxWeight * overweightRatio）。</summary>
        bool IsOverweight { get; }

        /// <summary>是否已达负重硬上限（CurrentTotalWeight &gt;= MaxWeight），此时禁止继续拾取。</summary>
        bool IsWeightCapped { get; }

        /// <summary>当前移动速度倍率（未超重 1，超重为配置值，默认 0.85）。</summary>
        float CurrentSpeedMultiplier { get; }

        /// <summary>随身补给槽条目（空槽为 null）。</summary>
        InventorySlotEntry QuickSlot { get; }

        /// <summary>任意背包状态变化后触发。</summary>
        event Action OnInventoryChanged;

        /// <summary>超重状态翻转时触发，参数为新的 IsOverweight。</summary>
        event Action<bool> OnOverweightChanged;

        /// <summary>读取主背包指定格位的锚点条目；非锚点格 / 越界返回 null。</summary>
        InventorySlotEntry GetSlot(int index);

        /// <summary>读取格位上的完整条目：多格物品的非锚点格会返回其锚点条目；空格 / 越界返回 null。</summary>
        InventorySlotEntry GetEntryAt(int index);

        /// <summary>返回占用该格位的物品锚点下标；空格 / 越界返回 -1。</summary>
        int GetAnchorIndexAt(int index);

        /// <summary>该格位是否属于贴身安全格。</summary>
        bool IsSlotSafe(int index);

        /// <summary>该格位是否被任意物品占用（含多格物品的非锚点格）。</summary>
        bool IsSlotOccupied(int index);

        /// <summary>
        /// 负重上限检查：当前总重量放入 count 件 item 后是否仍不超过 MaxWeight。
        /// 已达 100% 上限时任何 count &gt; 0 都返回 false。
        /// </summary>
        bool CanFitWeight(ItemDefinitionSO item, int count);

        /// <summary>
        /// 在负重上限内还能放入的 item 数量（受剩余负重 / 单件重量限制）。
        /// 返回 0 表示已达 100% 上限或该物品本身超重，无法继续拾取。
        /// </summary>
        int GetMaxAddableCountByWeight(ItemDefinitionSO item);

        /// <summary>
        /// 放入物品：先补满同类未满堆叠格，再按从前往后开辟新格。
        /// 负重达 100% 或放入后将超过上限时按剩余负重截断数量（不自动替换已有物品）；
        /// 返回 true 表示全部放入，false 表示有剩余（remaining）。
        /// </summary>
        bool TryAddItem(ItemDefinitionSO item, int count, out int remaining);

        /// <summary>
        /// 把 fromIndex 所在物品移动到 toIndex（可为空格），或与 toIndex 所在物品交换。
        /// 多格物品必须整体移动；任何一格放不下则整体失败。
        /// </summary>
        bool TryMoveOrSwap(int fromIndex, int toIndex);

        /// <summary>把主背包中的单格消耗品移入随身补给槽；槽已占用且双方都合法时互换。</summary>
        bool TryMoveToQuickSlot(int fromMainIndex);

        /// <summary>把随身补给槽物品放回主背包 toMainIndex（空格或与单格消耗品互换）。</summary>
        bool TryMoveFromQuickSlot(int toMainIndex);

        /// <summary>从主背包丢弃 index 所在物品，返回被丢弃的物品与数量；失败时输出 null / 0。</summary>
        bool TryDropFromSlot(int index, out ItemDefinitionSO droppedItem, out int droppedCount);

        /// <summary>丢弃随身补给槽物品；失败时输出 null / 0。</summary>
        bool TryDropFromQuickSlot(out ItemDefinitionSO droppedItem, out int droppedCount);

        /// <summary>
        /// 使用随身补给槽中的消耗品：数量 -1，然后以物品定义回调使用效果。
        /// 槽为空或物品不可使用时返回 false。
        /// </summary>
        bool TryUseQuickSlot(Action<ItemDefinitionSO> onUseEffect);

        /// <summary>导出主背包锚点与随身槽条目，供存档 v2 对接。</summary>
        List<InventoryItemRecord> ExportItems();

        /// <summary>
        /// 用 DTO 覆盖式导入背包（先校验后提交，失败时保持当前状态不变）。
        /// resolveItem 负责把 itemId 映射回 ItemDefinitionSO。
        /// </summary>
        bool ImportItems(IReadOnlyList<InventoryItemRecord> records,
                         Func<string, ItemDefinitionSO> resolveItem,
                         out string error);

        /// <summary>清空主背包与随身补给槽（死亡 / 新局）。</summary>
        void ClearAll();
    }
}
