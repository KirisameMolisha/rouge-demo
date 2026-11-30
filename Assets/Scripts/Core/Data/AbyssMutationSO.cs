using UnityEngine;

namespace Rouge.Core.Data
{
    /// <summary>深渊突变的三种效果类型（85% 腐化时三选一，不可拒绝）。</summary>
    public enum AbyssMutationKind
    {
        /// <summary>回响：技能命中后 2 秒内另一槽冷却缩短。</summary>
        CooldownEcho = 0,

        /// <summary>裂界：同一目标短时间内连续命中叠伤害层，每层加腐化。</summary>
        DamageStack = 1,

        /// <summary>饥渴：技能伤害提升，但每次施放额外扣理智。</summary>
        SanityHunger = 2
    }

    /// <summary>
    /// ▸ 模块：AbyssMutationSO（深渊突变）
    ///   是什么：腐化 85% 时「三选一」突变的配置资产（回响 / 裂界 / 饥渴）。
    ///   怎么用：<see cref="AbyssMutationPoolSO.TryBuildOffer"/> 组出 3 条 → <see cref="UI.AbyssMutationPanelUI.Present"/>
    ///           展示 → 玩家点选后 <see cref="CorruptionErosionDriver"/> 记录生效并在每帧读取
    ///           <see cref="Magnitude"/> 等参数结算加成。
    ///   约束：不提供"拒绝"出口（用户 B2 拍板），三选一必须选一条。
    /// </summary>
    [CreateAssetMenu(menuName = "Rouge/腐化/深渊突变", fileName = "AbyssMutation", order = 212)]
    public sealed class AbyssMutationSO : ScriptableObject
    {
        [Header("标识")]
        [Tooltip("稳定 ID（存档 / 断言 / HUD 绑定用）；留空时回退为资产名。")]
        public string id = string.Empty;

        [Tooltip("中文名（如「回响」「裂界」「饥渴」）。")]
        public string displayName = string.Empty;

        [Tooltip("一句话说明（面板与图鉴用）。")]
        [TextArea(2, 4)]
        public string description = string.Empty;

        [Header("效果")]
        [Tooltip("效果类型：决定驱动读取哪些字段。")]
        public AbyssMutationKind kind = AbyssMutationKind.CooldownEcho;

        [Tooltip("主数值幅度：回响=冷却缩短比例（0.2=20%）；裂界=每层伤害加成（0.15=15%）；饥渴=技能伤害加成（0.25=25%）。")]
        public float magnitude = 0.2f;

        [Tooltip("回响：命中后另一槽冷却缩短的持续时间（秒）。")]
        public float durationSeconds = 2f;

        [Tooltip("裂界：伤害层最多叠加层数。")]
        public int maxStacks = 3;

        [Tooltip("裂界：同一目标的叠层窗口（秒）。")]
        public float windowSeconds = 3f;

        [Tooltip("裂界：每次叠层额外增加的腐化（每层 +N / 次命中）。")]
        public int corruptionPerStack = 1;

        [Tooltip("饥渴：每次施放扣除的理智值。")]
        public int sanityCostPerCast = 1;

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

        /// <summary>主数值幅度（负数按 0 处理，避免反向加成）。</summary>
        public float Magnitude
        {
            get { return Mathf.Max(0f, magnitude); }
        }

        /// <summary>叠层上限（至少 1）。</summary>
        public int MaxStacks
        {
            get { return Mathf.Max(1, maxStacks); }
        }

        /// <summary>叠层窗口（至少 0.1 秒）。</summary>
        public float WindowSeconds
        {
            get { return Mathf.Max(0.1f, windowSeconds); }
        }

        /// <summary>回响持续时间（至少 0 秒）。</summary>
        public float DurationSeconds
        {
            get { return Mathf.Max(0f, durationSeconds); }
        }

        /// <summary>效果类型中文名。</summary>
        public string KindDisplayName
        {
            get
            {
                switch (kind)
                {
                    case AbyssMutationKind.CooldownEcho:
                        return "回响";
                    case AbyssMutationKind.DamageStack:
                        return "裂界";
                    case AbyssMutationKind.SanityHunger:
                        return "饥渴";
                    default:
                        return kind.ToString();
                }
            }
        }

        /// <summary>UI 用效果摘要（如「技能命中后 2 秒内另一槽冷却 −20%」）。</summary>
        public string BuildEffectText()
        {
            switch (kind)
            {
                case AbyssMutationKind.CooldownEcho:
                    return "技能命中后 " + DurationSeconds.ToString("0.#") + " 秒内，另一槽冷却 −"
                        + (Magnitude * 100f).ToString("0.#") + "%";
                case AbyssMutationKind.DamageStack:
                    return "同一目标 " + WindowSeconds.ToString("0.#") + " 秒内连续命中，伤害 +"
                        + (Magnitude * 100f).ToString("0.#") + "%/层（最多 " + MaxStacks
                        + " 层），每层 +" + Mathf.Max(0, corruptionPerStack) + " 腐化";
                case AbyssMutationKind.SanityHunger:
                    return "技能伤害 +" + (Magnitude * 100f).ToString("0.#") + "%，每次施放 −"
                        + Mathf.Max(0, sanityCostPerCast) + " 理智";
                default:
                    return string.Empty;
            }
        }

        /// <summary>修正非法序列化值，不改变策划填写的有效数值。</summary>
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

            magnitude = Mathf.Max(0f, magnitude);
            durationSeconds = Mathf.Max(0f, durationSeconds);
            maxStacks = Mathf.Max(1, maxStacks);
            windowSeconds = Mathf.Max(0.1f, windowSeconds);
            corruptionPerStack = Mathf.Max(0, corruptionPerStack);
            sanityCostPerCast = Mathf.Max(0, sanityCostPerCast);
        }

        private void OnValidate()
        {
            Sanitize();
        }
    }
}
