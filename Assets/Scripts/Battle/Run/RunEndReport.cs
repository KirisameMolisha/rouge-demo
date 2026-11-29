using System.Collections.Generic;
using System.Collections.ObjectModel;
using Rouge.Save;

namespace Rouge.Battle.Run
{
    /// <summary>单局结束原因。</summary>
    public enum RunEndReason
    {
        /// <summary>常规撤离：主背包与随身补给槽全部带出。</summary>
        ExtractedNormal = 0,

        /// <summary>快速撤离：仅主背包安全格带出。</summary>
        ExtractedQuick = 1,

        /// <summary>真死亡：血量归零。</summary>
        TrueDeath = 2,

        /// <summary>疯狂：理智归零的轻度软死亡。</summary>
        Insane = 3,

        /// <summary>篡夺：腐化满值的重度软死亡。</summary>
        Usurped = 4
    }

    /// <summary>
    /// 单局结算报告：记录结局、槽位/佣兵、带出与丢失物品、双轴终值、
    /// 实际结算的经验以及存档写入结果，供结算 UI 与日志消费。
    /// </summary>
    public sealed class RunEndReport
    {
        private static readonly IReadOnlyList<SaveItemStack> EmptyItems =
            new ReadOnlyCollection<SaveItemStack>(new List<SaveItemStack>());

        public RunEndReport(
            RunEndReason reason,
            int slotIndex,
            string mercenaryId,
            IList<SaveItemStack> extractedItems,
            IList<SaveItemStack> lostItems,
            int finalCorruption,
            int finalSanity,
            int gainedExpApplied,
            bool saveSucceeded,
            string summaryText)
        {
            Reason = reason;
            SlotIndex = slotIndex;
            MercenaryId = mercenaryId;
            ExtractedItems = CopyItems(extractedItems);
            LostItems = CopyItems(lostItems);
            FinalCorruption = finalCorruption;
            FinalSanity = finalSanity;
            GainedExpApplied = gainedExpApplied;
            SaveSucceeded = saveSucceeded;
            SummaryText = summaryText ?? string.Empty;
        }

        /// <summary>结局。</summary>
        public RunEndReason Reason { get; private set; }

        /// <summary>本次出战使用的存档槽位。</summary>
        public int SlotIndex { get; private set; }

        /// <summary>本次出战佣兵 Id。</summary>
        public string MercenaryId { get; private set; }

        /// <summary>成功带出的物品（只读快照）。</summary>
        public IReadOnlyList<SaveItemStack> ExtractedItems { get; private set; }

        /// <summary>损失的物品（只读快照）。</summary>
        public IReadOnlyList<SaveItemStack> LostItems { get; private set; }

        /// <summary>结算后的腐化值。</summary>
        public int FinalCorruption { get; private set; }

        /// <summary>结算后的理智值。</summary>
        public int FinalSanity { get; private set; }

        /// <summary>实际结算到佣兵经验上的数值；软死亡/真死亡为 0。</summary>
        public int GainedExpApplied { get; private set; }

        /// <summary>存档是否写入成功。</summary>
        public bool SaveSucceeded { get; private set; }

        /// <summary>面向玩家/日志的结算摘要。</summary>
        public string SummaryText { get; private set; }

        private static IReadOnlyList<SaveItemStack> CopyItems(IList<SaveItemStack> source)
        {
            if (source == null || source.Count == 0)
            {
                return EmptyItems;
            }

            var copy = new List<SaveItemStack>(source.Count);
            for (int i = 0; i < source.Count; i++)
            {
                SaveItemStack item = source[i];
                if (item != null && !item.IsEmpty())
                {
                    copy.Add(item.Clone());
                }
            }

            return copy.Count == 0
                ? EmptyItems
                : new ReadOnlyCollection<SaveItemStack>(copy);
        }
    }
}
