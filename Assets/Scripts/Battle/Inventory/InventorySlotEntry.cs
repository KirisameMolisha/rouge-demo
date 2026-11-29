using Rouge.Core.Data;

namespace Rouge.Battle.Inventory
{
    /// <summary>
    /// 主背包中的一条物品记录（只挂在「锚点格」上）。
    ///
    /// 多格物品只保存一条记录：例如 slotSize = 2 的物品锚定在格 2 时，
    /// 只存在 mainSlots[2] 这一条记录，格 3 由 InventoryModel 的占用表标记为“被锚点 2 占据”。
    /// 因此本类的 <see cref="OccupiedSlotCount"/> 就是该物品真实占用的格数，
    /// 背包的 UsedSlots 只需累加所有锚点条目的该值，不会重复计数。
    /// </summary>
    public sealed class InventorySlotEntry
    {
        /// <summary>物品定义（空条目为 null）。</summary>
        public ItemDefinitionSO Item { get; internal set; }

        /// <summary>当前堆叠数量。</summary>
        public int Count { get; internal set; }

        /// <summary>是否为空条目（无物品或数量为 0）。</summary>
        public bool IsEmpty { get { return Item == null || Count <= 0; } }

        /// <summary>该物品占用的格数（空条目为 0）。</summary>
        public int SlotSize { get { return IsEmpty ? 0 : Item.SlotSize; } }

        /// <summary>该条目占用的主背包格数（= SlotSize；空条目为 0）。</summary>
        public int OccupiedSlotCount { get { return SlotSize; } }

        internal InventorySlotEntry(ItemDefinitionSO item, int count)
        {
            Item = item;
            Count = count;
        }

        public override string ToString()
        {
            return IsEmpty ? "(空)" : (Item.displayName + " x" + Count);
        }
    }
}
