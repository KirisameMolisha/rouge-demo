using UnityEngine;

/// <summary>
/// ▸ 模块：EntityStats（实体属性数据块 —— 玩家与敌人的共有数值）
///   是什么：把战斗实体的"数值"收成一块，供玩家与敌人共用——Inspector 里成组显示为一个折叠项，
///           将来数值变多时可以整块搬去配置表（ScriptableObject / Excel 导出），不用改调用方。
///   管什么（B0 补全后）：最大生命值 / 攻击力 / 防御力 / 移动速度。
///   不管什么：当前血量（那是运行期状态，归 Entity 管）；
///             招式伤害（跟着"攻击动作"走，属 A1 两段式的出伤段，不进本数据块）。
///   目录归属：Battle 场景 → Combat 战斗系统 → 实体层地基（M2.5 建立；B0 补全属性）。
///   扩展方式：只在"真的有代码读它"时加字段——刻意不提前写成空字段，
///             避免 Inspector 出现没人用的参数干扰调参（用户 2026-09-14 口径）。
/// </summary>
[System.Serializable]
public class EntityStats
{
    #region ▸ 策划调参区（数值全部可在这里调）
    [Header("★★策划调参★★：基础属性")]
    [Tooltip("最大生命值。进入 Play 时当前血量会按它填满；改完需重进 Play 才生效")]
    [SerializeField] private int maxHp = 100;

    [Tooltip("攻击力（基础出伤值）。本模块的消费方是敌人——B2 的接触伤害会把它作为出伤值。" +
             "玩家的招式伤害当前仍写在攻击判定档里（三段各 30），不读本字段")]
    [SerializeField] private int attack = 10;

    [Tooltip("防御力（减伤）：受击时从伤害里减去它，最低保 1 点（不会出现 0 伤害）。" +
             "0 = 完全不减伤，保证既有手感不变")]
    [SerializeField] private int defense = 0;

    [Tooltip("移动速度（世界单位/秒）。本模块只提供数值——B1 的敌人追击会读它。" +
             "玩家的移动速度仍在 PlayerMovement 上，两处各管各的，互不影响")]
    [SerializeField] private float moveSpeed = 3f;
    #endregion

    #region ▸ 核心数据（对外的只读数据）
    /// <summary>最大生命值（只读；要改数值请在上面的 Inspector 字段改）</summary>
    public int MaxHp { get { return maxHp; } }

    /// <summary>攻击力（只读）——出伤段的取值来源（B2 敌人接触伤害用）</summary>
    public int Attack { get { return attack; } }

    /// <summary>防御力（只读）——承伤段的减伤来源（Entity 的承伤修正插槽读它）</summary>
    public int Defense { get { return defense; } }

    /// <summary>移动速度（只读）——B1 的敌人移动读它</summary>
    public float MoveSpeed { get { return moveSpeed; } }
    #endregion

    #region ▸ 运行期调整接口（调试 / 将来的装备与成长）
    /// ▸ 功能点：SetMaxHp（改最大生命值）
    ///   是什么：把血上限改成 value（**至少 1**，防止手滑设成 0 导致"一碰就死"）。
    ///   ⚠️ **它只改上限、不会自动回满**——想让当前血量跟着涨，请接着调 `Entity.SetCurrentHp`。
    ///   进入条件：需要有代码在运行期改上限时（B0 的测试键 6；将来的装备 / 成长加成）。
    ///   在本模块中的作用：让"血上限"可被指令改，而不是只能在 Inspector 里写死；
    ///                     放在属性块里而不是 Entity 里，是因为它改的就是这块数据。
    public void SetMaxHp(int value)
    {
        maxHp = Mathf.Max(1, value);
    }
    #endregion
}
