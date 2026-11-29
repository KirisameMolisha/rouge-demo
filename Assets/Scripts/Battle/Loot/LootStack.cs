using System;
using System.Collections.Generic;
using Rouge.Core.Data;
using UnityEngine;

namespace Rouge.Battle.Loot
{
    /// <summary>
    /// 一堆战利品（物品定义 + 数量）。
    /// 刻意只把 <see cref="ItemDefinitionSO"/> 当"类型引用"使用，不读它的任何成员（见 T1 依赖说明），
    /// 需要显示名字时退回 <c>ScriptableObject.name</c>，等 T1 落地后再决定是否补 icon / displayName 增强。
    /// </summary>
    [Serializable]
    public struct LootStack
    {
        [SerializeField] private ItemDefinitionSO item;
        [SerializeField, Min(0)] private int count;

        /// <summary>构造一堆战利品。</summary>
        public LootStack(ItemDefinitionSO item, int count)
        {
            this.item = item;
            this.count = Mathf.Max(0, count);
        }

        /// <summary>物品定义。</summary>
        public ItemDefinitionSO Item
        {
            get { return item; }
        }

        /// <summary>数量。</summary>
        public int Count
        {
            get { return count; }
        }

        /// <summary>空堆（没物品或数量为 0）。</summary>
        public bool IsEmpty
        {
            get { return item == null || count <= 0; }
        }

        /// <summary>提示 / UI 用名字（T1 的 displayName 为空时退回资产名）。</summary>
        public string DisplayName
        {
            get
            {
                if (item == null)
                {
                    return "未知物品";
                }

                return string.IsNullOrEmpty(item.displayName) ? item.name : item.displayName;
            }
        }

        /// <summary>稳定物品 ID（供存档 / 掉落日志使用）。</summary>
        public string ItemId
        {
            get { return item != null ? item.id : string.Empty; }
        }

        /// <summary>复制并替换数量。</summary>
        public LootStack WithCount(int newCount)
        {
            return new LootStack(item, newCount);
        }

        /// <summary>是否是同一种物品。</summary>
        public bool Matches(ItemDefinitionSO definition)
        {
            return definition != null && item == definition;
        }
    }

    /// <summary>
    /// 掉落池条目：权重随机 + 数量区间。
    /// </summary>
    [Serializable]
    public struct LootDropEntry
    {
        [SerializeField] private ItemDefinitionSO item;
        [SerializeField, Min(0)] private int weight;
        [SerializeField, Min(1)] private int minCount;
        [SerializeField, Min(1)] private int maxCount;

        /// <summary>构造一条掉落配置（脚本 / 测试用）。</summary>
        public LootDropEntry(ItemDefinitionSO item, int weight, int minCount, int maxCount)
        {
            this.item = item;
            this.weight = Mathf.Max(0, weight);
            this.minCount = Mathf.Max(1, minCount);
            this.maxCount = Mathf.Max(this.minCount, maxCount);
        }

        /// <summary>物品定义。</summary>
        public ItemDefinitionSO Item
        {
            get { return item; }
        }

        /// <summary>随机权重（0 表示永不掉落）。</summary>
        public int Weight
        {
            get { return Mathf.Max(0, weight); }
        }

        /// <summary>最少数量。</summary>
        public int MinCount
        {
            get { return Mathf.Max(1, minCount); }
        }

        /// <summary>最多数量。</summary>
        public int MaxCount
        {
            get { return Mathf.Max(MinCount, maxCount); }
        }

        /// <summary>条目是否有效。</summary>
        public bool IsValid
        {
            get { return item != null && Weight > 0; }
        }

        /// <summary>按区间取一次数量。</summary>
        public int RollCount()
        {
            return UnityEngine.Random.Range(MinCount, MaxCount + 1);
        }
    }

    /// <summary>
    /// 掉落池滚动逻辑（配置 SO 与敌人尸体共用的静态工具）。
    /// </summary>
    public static class LootDropTableUtility
    {
        /// <summary>有效权重总和。</summary>
        public static int TotalWeight(LootDropEntry[] table)
        {
            if (table == null)
            {
                return 0;
            }

            int total = 0;
            for (int i = 0; i < table.Length; i++)
            {
                total += table[i].Weight;
            }

            return total;
        }

        /// <summary>按权重滚 <paramref name="rolls"/> 次，把结果合并进 <paramref name="into"/>。</summary>
        public static void Roll(LootDropEntry[] table, int rolls, List<LootStack> into, int maxStackPerItem)
        {
            if (table == null || into == null || rolls <= 0)
            {
                return;
            }

            int totalWeight = TotalWeight(table);
            if (totalWeight <= 0)
            {
                return;
            }

            for (int i = 0; i < rolls; i++)
            {
                LootDropEntry entry = PickWeighted(table, totalWeight);
                if (!entry.IsValid)
                {
                    continue;
                }

                AddOrMerge(into, entry.Item, entry.RollCount(), maxStackPerItem);
            }
        }

        /// <summary>加入一堆战利品，同样物品优先并堆（<paramref name="maxStackPerItem"/> 为 0 表示不限）。</summary>
        public static void AddOrMerge(List<LootStack> into, ItemDefinitionSO item, int count, int maxStackPerItem)
        {
            if (into == null || item == null || count <= 0)
            {
                return;
            }

            int remaining = count;
            int stackLimit = Mathf.Max(0, maxStackPerItem);

            for (int i = 0; i < into.Count && remaining > 0; i++)
            {
                LootStack stack = into[i];
                if (!stack.Matches(item))
                {
                    continue;
                }

                if (stackLimit > 0 && stack.Count >= stackLimit)
                {
                    continue;
                }

                int add = stackLimit > 0 ? Mathf.Min(remaining, stackLimit - stack.Count) : remaining;
                into[i] = stack.WithCount(stack.Count + add);
                remaining -= add;
            }

            while (remaining > 0)
            {
                int chunk = stackLimit > 0 ? Mathf.Min(remaining, stackLimit) : remaining;
                into.Add(new LootStack(item, chunk));
                remaining -= chunk;
            }
        }

        private static LootDropEntry PickWeighted(LootDropEntry[] table, int totalWeight)
        {
            int roll = UnityEngine.Random.Range(0, totalWeight);
            int accumulated = 0;
            for (int i = 0; i < table.Length; i++)
            {
                accumulated += table[i].Weight;
                if (roll < accumulated)
                {
                    return table[i];
                }
            }

            return default(LootDropEntry);
        }
    }
}
