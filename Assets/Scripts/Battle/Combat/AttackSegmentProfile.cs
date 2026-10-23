using UnityEngine;

/// <summary>
/// ▸ 模块：AttackSegmentProfile（单段攻击的「判定档」—— 一行配置）
///   是什么：一段攻击的判定配方：用哪种形状、形状多大、动画第几帧到第几帧之间算命中、每下打多少血。
///   管什么：只装数据，不含任何逻辑（查询与结算由 AttackHitbox 做）。
///   不管什么：什么时候查（攻击状态决定）、怎么扣血（Entity 基类决定）。
///   目录归属：Battle 场景 → Combat 战斗系统 → 攻击判定模块（M2② 建立）。
///   为什么单独成一个文件：策划调参契约要求"可调数值必须看得见"，而"判定范围按段各自配置"
///   意味着它天然是一张**每段一行**的表——放在 AttackHitbox 的 Inspector 上按段号顺序填。
/// </summary>
[System.Serializable]
public class AttackSegmentProfile
{
    /// <summary>判定形状：只支持两种（"如无必要勿增实体"，真的需要圆形/胶囊再加）</summary>
    public enum HitShape
    {
        /// <summary>扇形：身前一个"张开角度 + 半径"的范围，用于横扫类动作</summary>
        Sector,

        /// <summary>矩形：身前一个方框（沿朝向延伸），用于直刺类动作</summary>
        Box
    }

    [Tooltip("本段用哪种判定形状。横扫类动作用扇形，直刺类动作用矩形")]
    public HitShape shape = HitShape.Sector;

    [Tooltip("伤害值：命中一次扣多少血。满血 100，30 = 四刀死（等要调『击杀时间』时改这里）")]
    public int damage = 30;

    [Tooltip("判定窗口·起始帧（1 起，含）。起手动作不算，只从『刀真正伸出去』那一帧开始")]
    public int hitWindowStartFrame = 1;

    [Tooltip("判定窗口·结束帧（1 起，含）。窗口内的每一帧都会检查一次，但同一个目标只结算一次")]
    public int hitWindowEndFrame = 1;

    [Header("扇形参数（shape = Sector 时生效）")]
    [Tooltip("扇形半径（世界单位）：以形状中心向前能够到多远。1 个单位 ≈ 一个敌人身体宽")]
    public float radius = 1.0f;

    [Tooltip("扇形总张角（度）：以朝向为中心左右各开一半。120 = 左右各 60 度。" +
             "调小 = 只打正前方（更讲究站位）；调大 = 身边也能蹭到")]
    public float angle = 120f;

    [Header("矩形参数（shape = Box 时生效）")]
    [Tooltip("矩形宽度（世界单位）：沿角色朝向延伸的长度")]
    public float boxWidth = 1.4f;

    [Tooltip("矩形高度（世界单位）：沿上下方向的厚度。0.9 约等于角色身高，够上下对齐的敌人命中")]
    public float boxHeight = 0.9f;

    [Header("公共参数")]
    [Tooltip("形状中心相对角色中心向前推的距离。够得多远 ≈ forwardOffset + 半个形状尺寸")]
    public float forwardOffset = 0.25f;
}
