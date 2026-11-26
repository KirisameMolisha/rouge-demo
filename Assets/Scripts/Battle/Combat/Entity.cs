using Rouge.Battle.Combat;
using UnityEngine;

/// <summary>
/// ▸ 模块：Entity（战斗实体基类 —— 玩家与敌人"共有的那一半"）
///   是什么：一个战斗实体身上必然有的三件事——有属性（血量）、能被打、血空了会死。
///           玩家（PlayerBehaviour）与敌人（EnemyEntity）都继承本类，共用这套数值与结算流程。
///   管什么：共有属性块（EntityStats）、当前血量 / 死亡标记、受击与死亡的**通用结算流程**
///           （A1 起：受击后的**无敌闸门**、死亡的**单一入口 Kill + 死因**也收在这里），
///           以及两个留给子类挂表现的**空钩子**（OnDamaged / OnDied）。
///   不管什么：输入与操作（玩家在 PlayerBehaviour + 状态机里）、AI（敌人将来在 EnemySystem 里扩展）、
///             命中判定（属攻击方，模块②）。
///   依赖组件：无（纯逻辑基类；具体子类各自声明依赖，如敌人要 SpriteRenderer / Collider2D）。
///   目录归属：Battle 场景 → Combat 战斗系统 → 实体层地基（M2.5 建立）。
///   扩展方式：新实体 = 继承本类 + 覆写 OnDamaged / OnDied 挂自己的表现；**本文件不需要改**。
///             子类若要写 Awake/其他生命周期方法，必须写成 override 并调用 base.XXX()
///             （Unity 只会调用最派生的那一个，不会自动帮你调基类版本）。
/// </summary>
public abstract class Entity : MonoBehaviour, IDamageable
{
    #region ▸ 策划调参区（数值全部可在这里调）
    [Header("★★策划调参★★：实体属性")]
    [Tooltip("实体共有属性块（生命值等）。玩家与敌人用同一套字段，改的是本物体上的这一份")]
    [SerializeField] protected EntityStats stats = new EntityStats();

    [Header("★★策划调参★★：无敌时长")]
    [Tooltip("受击后的无敌时长（秒）：这段时间内免疫后续伤害——不扣血、不打断动作。0 = 关闭。" +
             "灰盒敌人保持 0（被连招打 3 段是预期）；玩家初版 1 秒")]
    [SerializeField] private float invincibleDuration = 0f;
    #endregion

    #region ▸ 核心数据（对外的只读数据）
    /// <summary>当前生命值（0 = 血已空）</summary>
    public int CurrentHp { get; private set; }

    /// <summary>最大生命值（取自属性块）</summary>
    public int MaxHp { get { return stats.MaxHp; } }

    /// <summary>是否已死亡（死亡后再受击不重复结算，避免死亡表现被打断或重复播放）</summary>
    public bool IsDead { get; private set; }

    /// <summary>无敌时长（只读；逻辑侧需要知道"这次无敌多久"时读它，如受击闪烁的时长）</summary>
    public float InvincibleDuration { get { return invincibleDuration; } }

    /// <summary>当前是否处于受击无敌中（A1 的"免疫闸门"：无敌期内伤害不结算）</summary>
    public bool IsInvincible { get { return Time.time < invincibleUntil; } }

    /// <summary>本次死亡的原因（A1：血量归零 / 污染满可区分；未死时无意义）</summary>
    public DeathCause LastDeathCause { get; private set; }
    #endregion

    #region ▸ 内部状态（受击规则的运行期数据）
    private float invincibleUntil = -1f; // 无敌截止时刻（Time.time 口径）；-1 = 从未触发过
    #endregion

    #region ▸ 模块初始化
    /// ▸ 功能点：Awake（初始化血量）
    ///   是什么：进入 Play 时把当前血量填满（CurrentHp = MaxHp），并清掉死亡标记。
    ///   进入条件：物体启用时由 Unity 自动调用一次。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：无（只初始化自己的数据）。
    ///   在本模块中的作用：血量这个"运行期状态"的起点——属性块只给上限，实际血条从这里开始扣。
    ///   ⚠️ 子类覆写时必须先调用 base.Awake()，否则血量不会被初始化（会一直是 0、被打一下就死）。
    protected virtual void Awake()
    {
        CurrentHp = stats.MaxHp;
        IsDead = false;
        invincibleUntil = -1f; // 清掉无敌计时：每次进入 Play 都从"没有无敌"开始
    }
    #endregion

    #region ▸ 功能点：TakeDamage（受击结算 —— IDamageable 的落地）
    /// ▸ 功能点：TakeDamage（结算一次伤害）
    ///   是什么：一次伤害在受击方的完整处理（A1 定死顺序）——
    ///           已死检查 → 无效值检查 → **免疫闸门（无敌中直接不结算）** → 扣血 → 开启无敌窗
    ///           → 通知子类播受击表现 → 血量归零则走死亡单一入口。
    ///   进入条件：攻击判定命中时由攻击方调用（本期由验收辅助按键 / 调试代码调用）。
    ///   退出条件：一次性调用。
    ///   与其他模块的互动：实现 IDamageable，所以任何"只看接口"的攻击代码都能打它；
    ///                     表现层完全不碰——基类只改数据，外观由子类在钩子里做。
    ///   在本模块中的作用：**伤害的唯一落地点**——扣血规则集中在这里，子类不许自己改 CurrentHp。
    ///   参数：
    ///     amount       —— 伤害数值（≤0 视为无效，直接忽略）
    ///     knockbackDir —— 击退方向（本期只做接口占位、不产生位移；位移属模块②）
    public void TakeDamage(int amount, Vector2 knockbackDir)
    {
        if (IsDead)
        {
            return; // 已经死了：不再扣血、不再播死亡表现（防止"尸体"被反复打）
        }
        if (amount <= 0)
        {
            return; // 非正数伤害无效：避免 0 伤害也触发受击闪白
        }
        if (IsInvincible)
        {
            return; // 免疫闸门（A1）：无敌期内不结算——不扣血、不闪白、不打断动作
        }

        // ③ 承伤修正（A1 预留的空插槽 → B0 接入"防御"）：
        //    从伤害里减掉受击方自己的防御，**最低保 1 点**（否则高防御会变成"完全免疫"）。
        //    这个数"长在受击方身上"，所以只能在这里算（攻击方算不了别人的防御）——两段式链路的规则。
        //    将来加"易伤 / 护盾 / 抗性"等修正器，都插在这一行位置（顺序：免疫闸门之后、扣血之前）。
        amount = Mathf.Max(1, amount - stats.Defense);

        CurrentHp = Mathf.Max(0, CurrentHp - amount); // 夹在 0：血量不会变成负数
        if (invincibleDuration > 0f)
        {
            invincibleUntil = Time.time + invincibleDuration; // 挨打后开启无敌窗（时长 = 0 表示该实体不做无敌）
        }
        OnDamaged(amount);                             // 子类表现钩子（基类什么都不做）

        if (CurrentHp <= 0)
        {
            Kill(DeathCause.HpZero);                   // 死亡走单一入口（A1）：血量归零路径
        }
    }

    /// <summary>
    /// 新伤害结构适配器：旧 Entity 仍走原公式，保留 Phase 1.3 前的兼容。
    /// 新逻辑请优先使用 Health + DamageResolver；这里不处理 IgnoreDefense/伤害类型。
    /// </summary>
    public void TakeDamage(in DamageInfo damage)
    {
        TakeDamage(damage.Amount, damage.KnockbackDirection);
    }
    #endregion

    #region ▸ 功能点：Kill（死亡单一入口 —— A1）
    /// ▸ 功能点：Kill（判定一次死亡）
    ///   是什么：把"这个实体死了"收在一处——记录死因 → 标记死亡 → 通知子类播死亡表现。
    ///   进入条件：①伤害结算后血量 ≤ 0（TakeDamage 内调用，原因 = 血量归零）；
    ///             ②外部系统判定另一个死亡条件成立时（如"污染满"，原因 = 污染满——接口已留，数值未定）。
    ///   退出条件：一次性（死亡不可逆；重复调用会被拦掉——不覆盖死因、不重播死亡表现）。
    ///   与其他模块的互动：子类在 OnDied 里挂自己的死亡表现；将来的"一局失败"流程（U4）读 LastDeathCause 区分原因。
    ///   在本模块中的作用：**接第二种死亡原因时只加一行调用**——"死亡原因可区分"的结构保证。
    public void Kill(DeathCause cause)
    {
        if (IsDead)
        {
            return; // 死亡不可逆：已死则忽略
        }
        LastDeathCause = cause;
        IsDead = true;
        OnDied(); // 子类死亡表现钩子（基类什么都不做）
    }
    #endregion

    #region ▸ 表现钩子（留给子类覆写；基类不做任何表现）
    /// ▸ 功能点：OnDamaged（受击表现钩子）
    ///   是什么：受到有效伤害后被调用一次——子类在这里闪白、飘数字、播音效……基类什么也不做。
    ///   进入条件：TakeDamage 成功扣血之后。
    ///   退出条件：一次性回调。
    ///   与其他模块的互动：由基类 TakeDamage 调用；实现方通常是具体实体（如 EnemyEntity）。
    ///   在本模块中的作用：把"数据结算"与"外观表现"分开——基类管数据，子类管看得见的东西。
    ///   参数：amount —— 本次实际扣掉的伤害数值（供表现层参考，如飘字大小）。
    protected virtual void OnDamaged(int amount)
    {
    }

    /// ▸ 功能点：OnDied（死亡表现钩子）
    ///   是什么：血量归零后被调用一次——子类在这里消失、爆碎块、掉落……基类什么也不做。
    ///   进入条件：TakeDamage 扣血后 CurrentHp ≤ 0 时（只触发一次，之后 IsDead 为 true）。
    ///   退出条件：一次性回调。
    ///   与其他模块的互动：由基类 TakeDamage 调用；销毁物体、关闭碰撞等由子类决定。
    ///   在本模块中的作用：死亡是"每个实体都有的事件"，但"怎么死得好看"由子类自己定。
    protected virtual void OnDied()
    {
    }
    #endregion

    #region ▸ 血量调整接口（调试 / 将来的治疗与成长）
    /// ▸ 功能点：SetMaxHp（改最大生命值）
    ///   是什么：把本实体的血上限改成 value（至少 1）；**当前血量会被夹进新上限**（不自动回满）。
    ///   进入条件：需要有代码在运行期改上限时——B0 的测试演示键（键 6）、将来的装备 / 成长加成。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：改的是共用的属性块（stats）；不动死亡状态、不触发任何表现。
    ///   在本模块中的作用：把"只能在 Inspector 里写死的血上限"变成**可被指令改的量**。
    ///   参数：value —— 新的上限（小于 1 会被拉到 1）。
    public void SetMaxHp(int value)
    {
        stats.SetMaxHp(value);
        if (CurrentHp > MaxHp)
        {
            CurrentHp = MaxHp; // 上限被调小：旧血量不能超过新上限
        }
    }

    /// ▸ 功能点：SetCurrentHp（改当前生命值）
    ///   是什么：把当前血量设成 value（自动夹在 0 ~ 上限之间）；**设成 0 会走死亡单一入口**
    ///           （`Kill(HpZero)`），不绕过 A1 的死亡规则。
    ///   ⚠️ **死亡不可逆**：已经死亡的实体**拒绝**本调用（不会复活）——要重来请重进 Play。
    ///   进入条件：测试加血（B0 演示键 6）、将来的治疗 / 持续伤害类效果。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：只改数据；扣血/死亡的规则仍由 TakeDamage / Kill 管，本接口不重复实现。
    ///   在本模块中的作用：给"血条"一个**可被外部指令直接写入**的入口——玩家与敌人共用同一个口。
    ///   参数：value —— 目标当前血量（超出上限会被夹到上限；≤ 0 视为死亡）。
    public void SetCurrentHp(int value)
    {
        if (IsDead)
        {
            return; // 死亡不可逆（A1 规则）：本接口不提供"复活"
        }
        CurrentHp = Mathf.Clamp(value, 0, MaxHp);
        if (CurrentHp <= 0)
        {
            Kill(DeathCause.HpZero); // 归零仍然走死亡单一入口（规则不被绕过）
        }
    }
    #endregion
}
