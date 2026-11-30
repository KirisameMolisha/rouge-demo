using System.Collections.Generic;
using UnityEngine;

namespace Rouge.Core.Data
{
    /// <summary>
    /// ▸ 模块：AbyssMutationPoolSO（深渊突变池）
    ///   是什么：三条 <see cref="AbyssMutationSO"/> 的集合与「固定 3 条」组局策略。
    ///   怎么用：<see cref="CorruptionErosionDriver"/> 在腐化跨过 85% 时调
    ///           <see cref="TryBuildOffer"/> 组出展示用三选一。
    ///   约束：优先每种效果各出一条（展示多样性），不足时用剩余条目补齐；
    ///         有效条目少于 3 条时返回 false，绝不展示残缺选项。
    /// </summary>
    [CreateAssetMenu(menuName = "Rouge/腐化/深渊突变池", fileName = "AbyssMutationPool", order = 213)]
    public sealed class AbyssMutationPoolSO : ScriptableObject
    {
        [Tooltip("全部深渊突变（回响 / 裂界 / 饥渴）。")]
        public AbyssMutationSO[] mutations = new AbyssMutationSO[0];

        /// <summary>有效突变数量（跳过空引用与重复 ID）。</summary>
        public int Count
        {
            get { return CollectValid(null); }
        }

        /// <summary>按 ID 查突变（断言 / 图鉴用）。</summary>
        public AbyssMutationSO GetById(string mutationId)
        {
            if (string.IsNullOrEmpty(mutationId) || mutations == null)
            {
                return null;
            }

            for (int i = 0; i < mutations.Length; i++)
            {
                AbyssMutationSO mutation = mutations[i];
                if (mutation != null && mutation.Id == mutationId)
                {
                    return mutation;
                }
            }

            return null;
        }

        /// <summary>
        /// 组出三选一（恰好 3 条，互不重复）。
        /// </summary>
        /// <param name="rng">随机源（驱动注入种子，便于断言复现）。</param>
        /// <param name="results">结果容器（会被清空后填充）。</param>
        /// <returns>成功组出 3 条时返回 true。</returns>
        public bool TryBuildOffer(System.Random rng, List<AbyssMutationSO> results)
        {
            if (results == null)
            {
                return false;
            }

            results.Clear();

            List<AbyssMutationSO> valid = new List<AbyssMutationSO>(3);
            if (CollectValid(valid) < 3)
            {
                return false;
            }

            // 第一轮：每种效果各取一条（保持展示多样性）。
            List<int> order = BuildShuffledIndexOrder(valid.Count, rng);
            HashSet<int> usedKinds = new HashSet<int>();
            for (int i = 0; i < order.Count && results.Count < 3; i++)
            {
                AbyssMutationSO candidate = valid[order[i]];
                int kind = (int)candidate.kind;
                if (usedKinds.Add(kind))
                {
                    results.Add(candidate);
                }
            }

            // 第二轮：条目种类不足时用剩余条目补齐。
            for (int i = 0; i < order.Count && results.Count < 3; i++)
            {
                AbyssMutationSO candidate = valid[order[i]];
                if (!results.Contains(candidate))
                {
                    results.Add(candidate);
                }
            }

            if (results.Count != 3)
            {
                results.Clear();
                return false;
            }

            return true;
        }

        /// <summary>校验池内容（数量 / 空引用 / 重复 ID），返回问题描述；无问题时返回 null。</summary>
        public string ValidatePool()
        {
            if (mutations == null || mutations.Length == 0)
            {
                return "突变池为空";
            }

            HashSet<string> seen = new HashSet<string>();
            for (int i = 0; i < mutations.Length; i++)
            {
                AbyssMutationSO mutation = mutations[i];
                if (mutation == null)
                {
                    return "第 " + i + " 项为空引用";
                }

                if (!seen.Add(mutation.Id))
                {
                    return "重复突变 ID：" + mutation.Id;
                }
            }

            return seen.Count >= 3 ? null : "有效突变不足 3 条（当前 " + seen.Count + " 条）";
        }

        private int CollectValid(List<AbyssMutationSO> results)
        {
            if (mutations == null)
            {
                return 0;
            }

            HashSet<string> seen = new HashSet<string>();
            int count = 0;
            for (int i = 0; i < mutations.Length; i++)
            {
                AbyssMutationSO mutation = mutations[i];
                if (mutation == null || !seen.Add(mutation.Id))
                {
                    continue;
                }

                count++;
                if (results != null)
                {
                    results.Add(mutation);
                }
            }

            return count;
        }

        private static List<int> BuildShuffledIndexOrder(int count, System.Random rng)
        {
            List<int> order = new List<int>(count);
            for (int i = 0; i < count; i++)
            {
                order.Add(i);
            }

            // Fisher–Yates：随机源可为 null（退化为原顺序，便于无种子单测）。
            if (rng == null)
            {
                return order;
            }

            for (int i = order.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                int temp = order[i];
                order[i] = order[j];
                order[j] = temp;
            }

            return order;
        }
    }
}
