using System;
using Rouge.Save;

namespace Rouge.Battle.Inventory
{
    /// <summary>
    /// 背包条目的通用传输对象（DTO），供存档 / 网络 / 调试导出使用。
    ///
    /// 字段说明：
    /// · 主背包条目：isQuickSlot = false，slotIndex = 锚点格下标（多格物品只导出锚点）；
    ///   placement 由 InventoryModel.ExportItems() 按锚点位置导出：
    ///   锚点位于贴身安全格 → SafePocket，否则 → Backpack；
    /// · 随身补给槽：isQuickSlot = true，slotIndex 固定为 -1，placement = CarrySlot。
    ///
    /// 兼容性：只传 isQuickSlot 的旧构造会按 isQuickSlot 推导 placement
    /// （true → CarrySlot，false → Backpack）；ImportItems 仍以 slotIndex / isQuickSlot 为准，
    /// 不依赖 placement 做合法性校验，因此旧存档与旧调用无需同步改动。
    /// </summary>
    [Serializable]
    public sealed class InventoryItemRecord
    {
        /// <summary>ItemDefinitionSO.id。</summary>
        public string itemId = string.Empty;

        /// <summary>堆叠数量（必须 1 ~ 物品 MaxStack）。</summary>
        public int count;

        /// <summary>主背包锚点格下标；随身补给槽为 -1。</summary>
        public int slotIndex = -1;

        /// <summary>是否属于随身补给槽。</summary>
        public bool isQuickSlot;

        /// <summary>
        /// 本局背包中的归属位置（存档 v3 起由 ExportItems 导出真实值）。
        /// 默认 Backpack；旧构造只设置 isQuickSlot 时也会同步推导。
        /// </summary>
        public ItemPlacement placement = ItemPlacement.Backpack;

        public InventoryItemRecord()
        {
        }

        /// <summary>兼容旧调用的构造：placement 由 isQuickSlot 推导。</summary>
        public InventoryItemRecord(string itemId, int count, int slotIndex, bool isQuickSlot = false)
        {
            this.itemId = itemId;
            this.count = count;
            this.slotIndex = slotIndex;
            this.isQuickSlot = isQuickSlot;
            this.placement = isQuickSlot ? ItemPlacement.CarrySlot : ItemPlacement.Backpack;
        }

        /// <summary>显式指定 placement 的构造（安全格 / 主包 / 随身槽都由调用方决定）。</summary>
        public InventoryItemRecord(string itemId, int count, int slotIndex, ItemPlacement placement, bool isQuickSlot = false)
        {
            this.itemId = itemId;
            this.count = count;
            this.slotIndex = slotIndex;
            this.placement = placement;
            this.isQuickSlot = isQuickSlot;
        }

        public InventoryItemRecord Clone()
        {
            return new InventoryItemRecord(itemId, count, slotIndex, placement, isQuickSlot);
        }

        public override string ToString()
        {
            return (isQuickSlot ? "随身槽:" : "格" + slotIndex + "(" + placement + "):") + itemId + " x" + count;
        }
    }
}
