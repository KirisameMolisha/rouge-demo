using System;
using System.Collections.Generic;
using UnityEngine;

namespace Rouge.Core.Data
{
    /// <summary>
    /// 一个品质在某个理智档位下的抽选权重（纯数据，随 .asset 序列化）。
    /// </summary>
    [Serializable]
    public struct BlessingRarityWeight
    {
        [Tooltip("品质。")]
        public BlessingRarity rarity;

        [Tooltip("相对权重；0 表示该档位不抽此品质。")]
        [Min(0f)]
        public float weight;

        public BlessingRarityWeight(BlessingRarity rarity, float weight)
        {
            this.rarity = rarity;
            this.weight = Mathf.Max(0f, weight);
        }
    }

    /// <summary>
    /// 一个理智档位：理智大于等于 <see cref="minSanity"/> 时采用该档位的品质权重。
    /// 档位按 minSanity 从高到低匹配；低于所有档位时落到最低档（兜底）。
    /// </summary>
    [Serializable]
    public struct BlessingSanityBand
    {
        [Tooltip("档位说明（仅检视器可读，例如“高理智 / 中理智 / 低理智”）。")]
        public string displayName;

        [Tooltip("本档位的最低理智（含）；例如 70 表示理智 >= 70 时使用本档。")]
        [Range(0f, 100f)]
        public float minSanity;

        [Tooltip("本档位的品质权重；缺省品质按 0 处理。")]
        public BlessingRarityWeight[] rarityWeights;

        /// <summary>读取指定品质的权重；未配置时为 0。</summary>
        public float GetWeight(BlessingRarity rarity)
        {
            if (rarityWeights == null)
            {
                return 0f;
            }

            for (int i = 0; i < rarityWeights.Length; i++)
            {
                if (rarityWeights[i].rarity == rarity)
                {
                    return Mathf.Max(0f, rarityWeights[i].weight);
                }
            }

            return 0f;
        }
    }

    /// <summary>
    /// ▸ 模块：BlessingPoolSO（赐福池）
    ///   是什么：本局可抽到的全部赐福条目，以及按理智分档的品质权重与每局次数上限。
    ///   怎么用：<see cref="BlessingRunState.RequestOffer"/> 调 <see cref="TryBuildOffer"/>
    ///           组出恰好 3 张互不重复的候选；已被接受的 ID 由调用方通过 excludedIds 排除。
    ///   约束：效果数值全部在条目资产上，本池只配置出率与次数；
    ///         全拒不会把条目写进 excludedIds（按用户 m03844 拍板：只拒绝当次，不拉黑）。
    /// </summary>
    [CreateAssetMenu(fileName = "BlessingPool", menuName = "Rouge/数据/赐福池", order = 221)]
    public sealed class BlessingPoolSO : ScriptableObject
    {
        [Header("池内容")]
        [Tooltip("全部赐福条目；空引用与重复 ID 会被自动跳过。")]
        public BlessingDefinitionSO[] entries = new BlessingDefinitionSO[0];

        [Tooltip("每次三选一展示的条目数（当前玩法固定 3）。")]
        [Min(1)]
        public int offerCount = 3;

        [Tooltip("每局最多可弹出多少次三选一（GDD：每局 1~3 次）。达到上限后不再组局。")]
        [Min(1)]
        public int maxOffersPerRun = 3;

        [Header("理智档位（按 minSanity 从高到低匹配）")]
        [Tooltip("理智越高，低品质出率越高；理智越低，高品质出率越高。至少配置一个档位。")]
        public BlessingSanityBand[] sanityBands = new BlessingSanityBand[0];

        /// <summary>有效条目数（跳过空引用与重复 ID）。</summary>
        public int Count
        {
            get { return CollectValid(null); }
        }

        /// <summary>按 ID 查条目（测试 / 图鉴用）。</summary>
        public BlessingDefinitionSO GetById(string blessingId)
        {
            if (string.IsNullOrEmpty(blessingId) || entries == null)
            {
                return null;
            }

            for (int i = 0; i < entries.Length; i++)
            {
                BlessingDefinitionSO entry = entries[i];
                if (entry != null && entry.Id == blessingId)
                {
                    return entry;
                }
            }

            return null;
        }

        /// <summary>
        /// 解析理智档位：返回 minSanity 不超过 sanity 的最高档；sanity 低于全部档位时返回最低档。
        /// 未配置档位时返回 default（所有权重为 0，组局会退化为均匀抽取）。
        /// </summary>
        public BlessingSanityBand ResolveSanityBand(float sanity)
        {
            if (sanityBands == null || sanityBands.Length == 0)
            {
                return default(BlessingSanityBand);
            }

            BlessingSanityBand lowest = sanityBands[0];
            bool found = false;
            BlessingSanityBand best = default(BlessingSanityBand);

            for (int i = 0; i < sanityBands.Length; i++)
            {
                BlessingSanityBand band = sanityBands[i];
                if (band.minSanity < lowest.minSanity)
                {
                    lowest = band;
                }

                if (sanity >= band.minSanity && (!found || band.minSanity > best.minSanity))
                {
                    best = band;
                    found = true;
                }
            }

            return found ? best : lowest;
        }

        /// <summary>
        /// 组出一次三选一。
        /// </summary>
        /// <param name="sanity">当前理智（用于选品质权重档位）。</param>
        /// <param name="excludedIds">已接受、不可再次提供的赐福 ID；全拒的条目不在其中。</param>
        /// <param name="rng">随机源；为 null 时退化为固定顺序（便于无种子单测）。</param>
        /// <param name="results">结果容器（会被清空后填充）。</param>
        /// <param name="reason">失败原因；成功时为 null。</param>
        /// <returns>成功组出 offerCount 张互不重复候选时返回 true。</returns>
        public bool TryBuildOffer(
            float sanity,
            ICollection<string> excludedIds,
            System.Random rng,
            List<BlessingDefinitionSO> results,
            out string reason)
        {
            reason = null;
            if (results == null)
            {
                reason = "结果容器为空";
                return false;
            }

            results.Clear();

            List<BlessingDefinitionSO> valid = new List<BlessingDefinitionSO>(entries != null ? entries.Length : 0);
            CollectValid(valid);
            if (excludedIds != null && valid.Count > 0)
            {
                for (int i = valid.Count - 1; i >= 0; i--)
                {
                    if (excludedIds.Contains(valid[i].Id))
                    {
                        valid.RemoveAt(i);
                    }
                }
            }

            int wanted = Mathf.Max(1, offerCount);
            if (valid.Count < wanted)
            {
                reason = "可用赐福不足 " + wanted + " 条（当前 " + valid.Count + " 条）";
                return false;
            }

            BlessingSanityBand band = ResolveSanityBand(sanity);
            for (int pick = 0; pick < wanted; pick++)
            {
                int chosen = PickWeighted(valid, band, rng);
                results.Add(valid[chosen]);
                valid.RemoveAt(chosen);
            }

            return true;
        }

        /// <summary>校验池内容（数量 / 空引用 / 重复 ID / 档位），返回问题描述；无问题时返回 null。</summary>
        public string ValidatePool()
        {
            if (entries == null || entries.Length == 0)
            {
                return "赐福池为空";
            }

            HashSet<string> seen = new HashSet<string>();
            for (int i = 0; i < entries.Length; i++)
            {
                BlessingDefinitionSO entry = entries[i];
                if (entry == null)
                {
                    return "第 " + i + " 项为空引用";
                }

                if (!entry.IsValid)
                {
                    return "第 " + i + " 项缺少 ID";
                }

                if (!seen.Add(entry.Id))
                {
                    return "重复赐福 ID：" + entry.Id;
                }
            }

            if (offerCount < 1)
            {
                return "offerCount 必须 >= 1";
            }

            if (seen.Count < offerCount)
            {
                return "有效赐福不足 " + offerCount + " 条（当前 " + seen.Count + " 条）";
            }

            if (sanityBands == null || sanityBands.Length == 0)
            {
                return "未配置理智档位";
            }

            for (int i = 0; i < sanityBands.Length; i++)
            {
                BlessingSanityBand band = sanityBands[i];
                float total = 0f;
                for (int r = 0; r < 3; r++)
                {
                    total += band.GetWeight((BlessingRarity)r);
                }

                if (total <= 0f)
                {
                    return "理智档位「" + band.displayName + "」的权重总和必须 > 0";
                }
            }

            return null;
        }

        private int CollectValid(List<BlessingDefinitionSO> results)
        {
            if (entries == null)
            {
                return 0;
            }

            HashSet<string> seen = new HashSet<string>();
            int count = 0;
            for (int i = 0; i < entries.Length; i++)
            {
                BlessingDefinitionSO entry = entries[i];
                if (entry == null || !entry.IsValid || !seen.Add(entry.Id))
                {
                    continue;
                }

                count++;
                if (results != null)
                {
                    results.Add(entry);
                }
            }

            return count;
        }

        private static int PickWeighted(List<BlessingDefinitionSO> candidates, BlessingSanityBand band, System.Random rng)
        {
            float totalWeight = 0f;
            for (int i = 0; i < candidates.Count; i++)
            {
                totalWeight += band.GetWeight(candidates[i].Rarity);
            }

            if (totalWeight <= 0f)
            {
                // 档位权重全为 0 / 未配置时的兜底：均匀抽取，保证仍能出满 3 张。
                return rng != null && candidates.Count > 1 ? rng.Next(candidates.Count) : 0;
            }

            double roll = (rng != null ? rng.NextDouble() : 0d) * totalWeight;
            double cumulative = 0d;
            for (int i = 0; i < candidates.Count; i++)
            {
                cumulative += band.GetWeight(candidates[i].Rarity);
                if (roll < cumulative)
                {
                    return i;
                }
            }

            return candidates.Count - 1;
        }
    }
}
