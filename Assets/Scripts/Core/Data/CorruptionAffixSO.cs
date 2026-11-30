using Rouge.Battle.Player;
using UnityEngine;

namespace Rouge.Core.Data
{
    /// <summary>
    /// ▸ 模块：CorruptionAffixSO（堕化词条）
    ///   是什么：腐化侵蚀技能槽时挂到 <see cref="PlayerSkillController.SkillErosionModifier"/> 上的数据资产。
    ///   怎么用：由 <see cref="CorruptionAffixPoolSO.TryPick"/> 按技能 Tag 筛选后挑出，
    ///           <see cref="CorruptionErosionDriver"/> 调 <see cref="ToModifier"/> 转成运行时修饰符并交给
    ///           <see cref="PlayerSkillController.ApplySlotErosion"/>，伤害 / 冷却 / 判定尺寸与腐化代价全部由
    ///           技能控制器原生消费，本类不参与战斗结算。
    ///   约束：数值是唯一真源（8 条词条全部数据驱动），改数值只改资产，不改代码。
    /// </summary>
    [CreateAssetMenu(menuName = "Rouge/腐化/堕化词条", fileName = "CorruptionAffix", order = 210)]
    public sealed class CorruptionAffixSO : ScriptableObject
    {
        [Header("标识")]
        [Tooltip("稳定 ID（存档 / 断言 / HUD 绑定用）；留空时回退为资产名。")]
        public string id = string.Empty;

        [Tooltip("中文名（如「重压」「残影」）。")]
        public string displayName = string.Empty;

        [Tooltip("一句话说明（提示条与图鉴用）。")]
        [TextArea(2, 4)]
        public string description = string.Empty;

        [Header("适配")]
        [Tooltip("适配技能 Tag：留空表示通用；非空时必须命中技能的 skillTag 或 secondarySkillTag。")]
        public string requiredSkillTag = string.Empty;

        [Header("数值修正")]
        [Tooltip("伤害倍率加成（加法，+0.35 = 伤害 ×1.35）。")]
        public float damageMultiplierBonus;

        [Tooltip("冷却时长倍率（乘法，1 = 不变，0.75 = 冷却缩短 25%；<= 0 视为 1）。")]
        public float cooldownMultiplier = 1f;

        [Tooltip("命中范围加成（扇形半径 / 矩形长度，加法，单位米）。")]
        public float hitRangeBonus;

        [Tooltip("扇形张角加成（度，加法）。")]
        public float hitAngleBonus;

        [Header("代价")]
        [Tooltip("每次释放请求的腐化代价（> 0 时技能控制器广播 CorruptionCostRequested，由侵蚀驱动结算）。")]
        public int corruptionCost;

        /// <summary>稳定 ID：优先 id，未配置时回退为资产名。</summary>
        public string Id
        {
            get { return string.IsNullOrEmpty(id) ? name : id; }
        }

        /// <summary>展示名：优先 displayName，未配置时回退为 <see cref="Id"/>。</summary>
        public string DisplayName
        {
            get { return string.IsNullOrEmpty(displayName) ? Id : displayName; }
        }

        /// <summary>是否通用词条（不限定技能 Tag）。</summary>
        public bool IsUniversal
        {
            get { return string.IsNullOrEmpty(requiredSkillTag); }
        }

        /// <summary>解析冷却倍率：未填写（0 / 负数）视为 1，避免把冷却清零。</summary>
        public float ResolveCooldownMultiplier()
        {
            return cooldownMultiplier <= 0f ? 1f : cooldownMultiplier;
        }

        /// <summary>该词条是否适配指定技能（通用词条恒适配；限定词条需命中任一技能 Tag）。</summary>
        public bool MatchesSkill(SkillDefinitionSO skill)
        {
            if (IsUniversal)
            {
                return true;
            }

            return skill != null && skill.HasSkillTag(requiredSkillTag);
        }

        /// <summary>转成技能控制器可消费的运行时修饰符。</summary>
        public SkillErosionModifier ToModifier()
        {
            return ToModifier(1f, 1f);
        }

        /// <summary>转成修饰符（<paramref name="damageScale"/> / <paramref name="cooldownScale"/> 供突变全局加成叠乘）。</summary>
        public SkillErosionModifier ToModifier(float damageScale, float cooldownScale)
        {
            SkillErosionModifier modifier = SkillErosionModifier.CreateNone();
            modifier.affixId = Id;
            modifier.damageMultiplierBonus = damageMultiplierBonus * Mathf.Max(0f, damageScale);
            modifier.cooldownMultiplier = ResolveCooldownMultiplier() * Mathf.Max(0.01f, cooldownScale);
            modifier.hitRangeBonus = hitRangeBonus;
            modifier.hitAngleBonus = hitAngleBonus;
            modifier.corruptionCost = Mathf.Max(0, corruptionCost);
            modifier.description = string.IsNullOrEmpty(description) ? DisplayName : description;
            return modifier;
        }

        /// <summary>HUD / 提示用的数值摘要（如「伤害 +35%｜腐化 +3」）。</summary>
        public string BuildEffectText()
        {
            System.Text.StringBuilder builder = new System.Text.StringBuilder(64);
            if (!Mathf.Approximately(damageMultiplierBonus, 0f))
            {
                builder.Append("伤害 ").Append(FormatSignedPercent(damageMultiplierBonus)).Append("｜");
            }

            float cooldown = ResolveCooldownMultiplier();
            if (!Mathf.Approximately(cooldown, 1f))
            {
                builder.Append("冷却 ").Append(FormatSignedPercent(cooldown - 1f)).Append("｜");
            }

            if (!Mathf.Approximately(hitRangeBonus, 0f))
            {
                builder.Append("范围 ").Append(FormatSignedValue(hitRangeBonus)).Append(" 米｜");
            }

            if (!Mathf.Approximately(hitAngleBonus, 0f))
            {
                builder.Append("张角 ").Append(FormatSignedValue(hitAngleBonus)).Append("°｜");
            }

            if (corruptionCost > 0)
            {
                builder.Append("腐化 +").Append(corruptionCost).Append("｜");
            }

            if (builder.Length == 0)
            {
                return "无数值变化";
            }

            builder.Length -= 1;
            return builder.ToString();
        }

        private static string FormatSignedPercent(float value)
        {
            float percent = value * 100f;
            return percent >= 0f
                ? "+" + percent.ToString("0.#") + "%"
                : percent.ToString("0.#") + "%";
        }

        private static string FormatSignedValue(float value)
        {
            return value >= 0f ? "+" + value.ToString("0.##") : value.ToString("0.##");
        }

        /// <summary>修正非法序列化值（负数代价 / 空字符串等），不改变策划填写的有效数值。</summary>
        public void Sanitize()
        {
            if (id == null)
            {
                id = string.Empty;
            }

            if (displayName == null)
            {
                displayName = string.Empty;
            }

            if (description == null)
            {
                description = string.Empty;
            }

            if (requiredSkillTag == null)
            {
                requiredSkillTag = string.Empty;
            }

            if (cooldownMultiplier <= 0f)
            {
                cooldownMultiplier = 1f;
            }

            corruptionCost = Mathf.Max(0, corruptionCost);
        }

        private void OnValidate()
        {
            Sanitize();
        }
    }
}
