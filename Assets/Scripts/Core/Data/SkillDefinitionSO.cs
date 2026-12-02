using UnityEngine;

namespace Rouge.Core.Data
{
    /// <summary>
    /// 技能命中判定的几何形状类型。
    /// Core/Data 不直接引用 Battle/Combat，避免「数据层反向依赖战斗层」；
    /// 由 <c>PlayerSkillController</c> 在释放时转换为 <c>Rouge.Battle.Combat.HitShape</c>。
    /// </summary>
    public enum SkillHitShapeType
    {
        /// <summary>扇形：以角色为中心、沿指针方向展开的圆扇形（360° 指针判定）。</summary>
        Sector = 0,

        /// <summary>矩形：沿指针方向前移的盒子判定。</summary>
        Box = 1
    }

    /// <summary>
    /// Q / E 主动技能的可配置定义（Phase 2.3「技能实体化」）。
    /// 只描述「技能是什么」：动画对齐、伤害倍率、命中形状与腐化标签；
    /// 冷却剩余、施法进度等运行时状态由 <c>PlayerSkillController</c> 按槽位独立管理，
    /// 腐化词条以运行时修饰符叠加（不回写 SO），保证同一资产可被多次出战复用。
    /// </summary>
    [CreateAssetMenu(fileName = "SkillDefinition", menuName = "Rouge/数据/技能定义", order = 30)]
    public sealed class SkillDefinitionSO : ScriptableObject
    {
        [Header("身份")]
        [Tooltip("稳定 ID（存档、词条与 HUD 绑定用）；留空时回退为资产名。")]
        public string id = string.Empty;

        [Tooltip("HUD 与提示中显示的名称；留空时回退为 ID。")]
        public string displayName = string.Empty;

        [Tooltip("技能图标，供 HUD / 构筑界面使用。")]
        public Sprite icon;

        [Header("冷却与动画对齐")]
        [Tooltip("两次可释放之间的冷却秒数（从开始施放时计时）。")]
        [Min(0f)]
        public float cooldown = 6f;

        [Tooltip("技能动画片段总时长（秒），须与 Animator 上对应技能的 Clip 时长一致；施法状态按该时长结束。")]
        [Min(0.01f)]
        public float clipDuration = 1f;

        [Tooltip("命中帧在动画中的归一化时间（0 = 起手，1 = 收尾）。实际命中时间 = clipDuration × hitTimeRatio。")]
        [Range(0f, 1f)]
        public float hitTimeRatio = 0.5f;

        [Header("伤害")]
        [Tooltip("相对角色基础伤害的倍率；最终伤害 = 基础伤害 × 倍率（再叠加腐化词条加成）。")]
        [Min(0f)]
        public float damageMultiplier = 1f;

        [Tooltip("命中时施加的击退力。")]
        [Min(0f)]
        public float knockbackForce = 4f;

        [Header("命中判定")]
        [Tooltip("判定形状：扇形（Sector）或矩形（Box）。")]
        public SkillHitShapeType hitShape = SkillHitShapeType.Sector;

        [Tooltip("扇形半径 / 矩形长度（世界单位）。")]
        [Min(0.05f)]
        public float hitRange = 1.8f;

        [Tooltip("扇形张角（度），仅 hitShape = Sector 时生效。")]
        [Range(1f, 360f)]
        public float hitAngle = 120f;

        [Tooltip("矩形宽 × 高（世界单位），仅 hitShape = Box 时生效。")]
        public Vector2 hitBoxSize = new Vector2(2f, 1.2f);

        [Tooltip("判定中心沿指针方向的前移距离，避免判定卡在角色中心。")]
        [Min(0f)]
        public float hitOffset = 0.4f;

        [Header("表现")]
        [Tooltip("斩击特效扫过角度（度）。与命中判定分离，仅影响表现。")]
        [Min(0f)]
        public float sweepDegrees = 80f;

        [Header("冲刺位移（技能前冲）")]
        [Tooltip("是否在施法过程中产生物理冲刺位移（Rigidbody2D 速度驱动，会被墙体阻挡）；关闭时技能原地释放。")]
        public bool hasDash = false;

        [Tooltip("冲刺距离（世界单位）；仅用于面板推导与速度留 0 时的兜底，实际位移 = 冲刺速度 × (结束时间 - 开始时间)。")]
        [Min(0f)]
        public float dashDistance = 2f;

        [Tooltip("冲刺速度（世界单位/秒）；> 0 时按该速度推满整个冲刺窗口，改此值立即生效；<= 0 时才用距离折算兜底。")]
        [Min(0f)]
        public float dashSpeed = 12f;

        [Tooltip("冲刺开始时间在施法中的归一化位置（0 = 起手，1 = 收尾）。")]
        [Range(0f, 1f)]
        public float dashStartNormalized = 0.2f;

        [Tooltip("冲刺结束时间在施法中的归一化位置（0 = 起手，1 = 收尾），必须不小于开始位置。")]
        [Range(0f, 1f)]
        public float dashEndNormalized = 0.5f;

        [Tooltip("冲刺是否沿当前指针瞄准方向；关闭时沿角色当前朝向。")]
        public bool dashUsesAimDirection = true;

        [Header("腐化与词条")]
        [Tooltip("技能机制标签（对应 GDD 的 Tag，如 holy / slash）；腐化词条抽取时按该标签匹配。")]
        public string skillTag = string.Empty;

        [Tooltip("可选的第二机制标签；留空表示单标签技能。")]
        public string secondarySkillTag = string.Empty;

        [Tooltip("原始描述（未腐化时展示）。")]
        [TextArea(2, 5)]
        public string description = string.Empty;

        [Tooltip("被腐化原位侵蚀后的堕化描述；留空表示尚未配置腐化变体。")]
        [TextArea(2, 5)]
        public string corruptedDescription = string.Empty;

        [Header("动画与治疗")]
        [Tooltip("施法时播放的 Animator 状态名（Player.controller 中的 m_Name）；留空则按槽位回退 SkillQ / SkillE。")]
        public string animatorStateName = string.Empty;

        [Tooltip("命中帧为自身回复最大生命的比例（0 = 不治疗）；> 0 时该技能不再对敌人结算伤害，也不改理智 / 腐化双轴。")]
        [Range(0f, 1f)]
        public float healMaxHpPercent = 0f;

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

        /// <summary>冷却时长（已做非法值兜底）。</summary>
        public float Cooldown
        {
            get { return Mathf.Max(0f, cooldown); }
        }

        /// <summary>动画片段时长（已做非法值兜底）。</summary>
        public float ClipDuration
        {
            get { return Mathf.Max(0.01f, clipDuration); }
        }

        /// <summary>命中帧的归一化时间（0~1）。</summary>
        public float HitTimeRatio
        {
            get { return Mathf.Clamp01(hitTimeRatio); }
        }

        /// <summary>实际命中时间（秒）= 片段时长 × 归一化命中帧。</summary>
        public float HitTime
        {
            get { return ClipDuration * HitTimeRatio; }
        }

        /// <summary>伤害倍率（已做非法值兜底）。</summary>
        public float DamageMultiplier
        {
            get { return Mathf.Max(0f, damageMultiplier); }
        }

        /// <summary>击退力（已做非法值兜底）。</summary>
        public float KnockbackForce
        {
            get { return Mathf.Max(0f, knockbackForce); }
        }

        /// <summary>扇形半径 / 矩形长度（已做非法值兜底）。</summary>
        public float HitRange
        {
            get { return Mathf.Max(0.05f, hitRange); }
        }

        /// <summary>扇形张角（1~360 度）。</summary>
        public float HitAngle
        {
            get { return Mathf.Clamp(hitAngle, 1f, 360f); }
        }

        /// <summary>矩形宽高（已做非法值兜底）。</summary>
        public Vector2 HitBoxSize
        {
            get { return new Vector2(Mathf.Max(0.05f, hitBoxSize.x), Mathf.Max(0.05f, hitBoxSize.y)); }
        }

        /// <summary>判定中心前移距离（已做非法值兜底）。</summary>
        public float HitOffset
        {
            get { return Mathf.Max(0f, hitOffset); }
        }

        /// <summary>斩击特效扫过角度（已做非法值兜底）。</summary>
        public float SweepDegrees
        {
            get { return Mathf.Max(0f, sweepDegrees); }
        }

        /// <summary>是否启用冲刺（开关打开，且速度或距离至少一项 > 0）。</summary>
        public bool HasDash
        {
            get { return hasDash && (DashSpeed > 0.05f || DashDistance > 0.01f); }
        }

        /// <summary>冲刺距离（已做非法值兜底）。</summary>
        public float DashDistance
        {
            get { return Mathf.Max(0f, dashDistance); }
        }

        /// <summary>冲刺速度（已做非法值兜底）。</summary>
        public float DashSpeed
        {
            get { return Mathf.Max(0f, dashSpeed); }
        }

        /// <summary>冲刺开始归一化位置（0~1）。</summary>
        public float DashStartNormalized
        {
            get { return Mathf.Clamp01(dashStartNormalized); }
        }

        /// <summary>冲刺结束归一化位置（0~1，且不小于开始位置）。</summary>
        public float DashEndNormalized
        {
            get { return Mathf.Max(DashStartNormalized, Mathf.Clamp01(dashEndNormalized)); }
        }

        /// <summary>冲刺是否沿指针瞄准方向。</summary>
        public bool DashUsesAimDirection
        {
            get { return dashUsesAimDirection; }
        }

        /// <summary>冲刺开始时间（秒）。</summary>
        public float DashStartTime
        {
            get { return ClipDuration * DashStartNormalized; }
        }

        /// <summary>冲刺结束时间（秒）。</summary>
        public float DashEndTime
        {
            get { return ClipDuration * DashEndNormalized; }
        }

        /// <summary>是否已配置腐化变体描述。</summary>
        public bool HasCorruptedVariant
        {
            get { return !string.IsNullOrEmpty(corruptedDescription); }
        }

        /// <summary>施法时要播放的 Animator 状态名（已 Trim；空串表示由调用方按槽位回退）。</summary>
        public string AnimatorStateName
        {
            get { return animatorStateName != null ? animatorStateName.Trim() : string.Empty; }
        }

        /// <summary>命中帧为自身回复最大生命的比例（0~1）。</summary>
        public float HealMaxHpPercent
        {
            get { return Mathf.Clamp01(healMaxHpPercent); }
        }

        /// <summary>是否为治疗技能（命中帧只回血、不结算对敌伤害）。</summary>
        public bool IsHealSkill
        {
            get { return HealMaxHpPercent > 0f; }
        }

        /// <summary>按是否腐化挑选展示描述：腐化且已配置变体时返回堕化描述，否则返回原始描述。</summary>
        public string GetDisplayDescription(bool corrupted)
        {
            return corrupted && HasCorruptedVariant ? corruptedDescription : description;
        }

        /// <summary>技能是否带有指定机制标签（忽略大小写；null / 空标签恒为 false）。</summary>
        public bool HasSkillTag(string tag)
        {
            if (string.IsNullOrEmpty(tag))
            {
                return false;
            }

            return string.Equals(skillTag, tag, System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(secondarySkillTag, tag, System.StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>把可在 Inspector 中填出非法值的字段夹回安全范围；OnValidate 与测试共用。</summary>
        public void Sanitize()
        {
            cooldown = Mathf.Max(0f, cooldown);
            clipDuration = Mathf.Max(0.01f, clipDuration);
            hitTimeRatio = Mathf.Clamp01(hitTimeRatio);
            damageMultiplier = Mathf.Max(0f, damageMultiplier);
            knockbackForce = Mathf.Max(0f, knockbackForce);
            hitRange = Mathf.Max(0.05f, hitRange);
            hitAngle = Mathf.Clamp(hitAngle, 1f, 360f);
            hitBoxSize = new Vector2(Mathf.Max(0.05f, hitBoxSize.x), Mathf.Max(0.05f, hitBoxSize.y));
            hitOffset = Mathf.Max(0f, hitOffset);
            sweepDegrees = Mathf.Max(0f, sweepDegrees);
            dashDistance = Mathf.Max(0f, dashDistance);
            dashSpeed = Mathf.Max(0f, dashSpeed);
            dashStartNormalized = Mathf.Clamp01(dashStartNormalized);
            dashEndNormalized = Mathf.Max(dashStartNormalized, Mathf.Clamp01(dashEndNormalized));
            healMaxHpPercent = Mathf.Clamp01(healMaxHpPercent);

            if (animatorStateName == null)
            {
                animatorStateName = string.Empty;
            }
            else
            {
                animatorStateName = animatorStateName.Trim();
            }

            if (id == null)
            {
                id = string.Empty;
            }

            if (displayName == null)
            {
                displayName = string.Empty;
            }

            if (skillTag == null)
            {
                skillTag = string.Empty;
            }

            if (secondarySkillTag == null)
            {
                secondarySkillTag = string.Empty;
            }

            if (description == null)
            {
                description = string.Empty;
            }

            if (corruptedDescription == null)
            {
                corruptedDescription = string.Empty;
            }
        }

        private void OnValidate()
        {
            Sanitize();
        }
    }
}
