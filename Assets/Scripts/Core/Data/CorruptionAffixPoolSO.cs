using System.Collections.Generic;
using UnityEngine;

namespace Rouge.Core.Data
{
    /// <summary>
    /// ▸ 模块：CorruptionAffixPoolSO（堕化词条池）
    ///   是什么：8 条 <see cref="CorruptionAffixSO"/> 的集合与挑选策略。
    ///   怎么用：<see cref="CorruptionErosionDriver"/> 在 30% / 60% 侵蚀触发时调
    ///           <see cref="TryPick"/>，按"技能 Tag 适配 + 本局未使用"过滤后等概率抽取。
    ///   约束：同一局同一词条 ID 不重复；候选为空时返回 false（驱动只记录告警，不静默降级）。
    /// </summary>
    [CreateAssetMenu(menuName = "Rouge/腐化/堕化词条池", fileName = "CorruptionAffixPool", order = 211)]
    public sealed class CorruptionAffixPoolSO : ScriptableObject
    {
        [Tooltip("全部堕化词条（顺序无关，抽取等概率）。")]
        public CorruptionAffixSO[] affixes = new CorruptionAffixSO[0];

        /// <summary>有效词条数量（跳过空引用）。</summary>
        public int Count
        {
            get
            {
                if (affixes == null)
                {
                    return 0;
                }

                int count = 0;
                for (int i = 0; i < affixes.Length; i++)
                {
                    if (affixes[i] != null)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        /// <summary>按 ID 查词条（断言 / 图鉴用）。</summary>
        public CorruptionAffixSO GetById(string affixId)
        {
            if (string.IsNullOrEmpty(affixId) || affixes == null)
            {
                return null;
            }

            for (int i = 0; i < affixes.Length; i++)
            {
                CorruptionAffixSO affix = affixes[i];
                if (affix != null && affix.Id == affixId)
                {
                    return affix;
                }
            }

            return null;
        }

        /// <summary>
        /// 挑选一条适配指定技能、且本局未使用过的词条。
        /// </summary>
        /// <param name="skill">被侵蚀槽位的技能定义（可空，空时只出通用词条）。</param>
        /// <param name="usedAffixIds">本局已使用的词条 ID（可空）。</param>
        /// <param name="rng">随机源（驱动注入种子，便于断言复现）。</param>
        /// <param name="affix">抽中的词条。</param>
        public bool TryPick(
            SkillDefinitionSO skill,
            ICollection<string> usedAffixIds,
            System.Random rng,
            out CorruptionAffixSO affix)
        {
            affix = null;
            if (affixes == null)
            {
                return false;
            }

            // 候选：非空 + Tag 适配 + 本局未使用。
            List<CorruptionAffixSO> candidates = new List<CorruptionAffixSO>(affixes.Length);
            for (int i = 0; i < affixes.Length; i++)
            {
                CorruptionAffixSO candidate = affixes[i];
                if (candidate == null || !candidate.MatchesSkill(skill))
                {
                    continue;
                }

                if (usedAffixIds != null && usedAffixIds.Contains(candidate.Id))
                {
                    continue;
                }

                candidates.Add(candidate);
            }

            if (candidates.Count == 0)
            {
                return false;
            }

            int index = rng != null ? rng.Next(candidates.Count) : 0;
            affix = candidates[index];
            return affix != null;
        }

        /// <summary>校验池内容（重复 ID / 空引用），返回问题描述；无问题时返回 null。</summary>
        public string ValidatePool()
        {
            if (affixes == null || affixes.Length == 0)
            {
                return "词条池为空";
            }

            HashSet<string> seen = new HashSet<string>();
            for (int i = 0; i < affixes.Length; i++)
            {
                CorruptionAffixSO affix = affixes[i];
                if (affix == null)
                {
                    return "第 " + i + " 项为空引用";
                }

                if (!seen.Add(affix.Id))
                {
                    return "重复词条 ID：" + affix.Id;
                }
            }

            return null;
        }
    }
}
