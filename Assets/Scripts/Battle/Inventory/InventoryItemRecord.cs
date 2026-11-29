using System;

namespace Rouge.Battle.Inventory
{
    /// <summary>
    /// 背包条目的通用传输对象（DTO），供存档 v2 / 网络 / 调试导出使用。
    ///
    /// 刻意不依赖 UnityEngine 与 Save 命名空间：存档侧可以直接把它序列化进
    /// SaveRunSnapshot，也可以按同名字段自行映射，本任务不需要修改 SaveModels.cs。
    /// · 主背包条目：isQuickSlot = false，slotIndex = 锚点格下标（多格物品只导出锚点）；
    /// · 随身补给槽：isQuickSlot = true，slotIndex 固定为 -1。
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

        public InventoryItemRecord()
        {
        }

        public InventoryItemRecord(string itemId, int count, int slotIndex, bool isQuickSlot = false)
        {
            this.itemId = itemId;
            this.count = count;
            this.slotIndex = slotIndex;
            this.isQuickSlot = isQuickSlot;
        }

        public InventoryItemRecord Clone()
        {
            return new InventoryItemRecord(itemId, count, slotIndex, isQuickSlot);
        }

        public override string ToString()
        {
            return (isQuickSlot ? "随身槽:" : "格" + slotIndex + ":") + itemId + " x" + count;
        }
    }
}
