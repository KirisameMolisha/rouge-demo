/// <summary>
/// ▸ 基态：PlayerAttackStateBase（"普通攻击"这一族的抽象层）
///   是什么：普通攻击的公共底座——声明根态归属，并把攻击族各点态共用的动作收在一处。
///   管什么：根态归属（连携根态的特殊形式）+ 攻击族公共动作 LockMovement()。
///   不管什么：各阶段自己的规则（在 Attack / BreakAttack 两个点态里写）。
///   点态（单点态结构）：
///     └─ PlayerAttackState   攻击段（把当前这一段动作打完；段的后段开启"预输入窗口"，
///                             段末的瞬间一次性决定"接下一段 or 回待机"）
///   三层定位：连携根态 → Attack 基态（本类）→ Attack 攻击段点态。
///
///   为什么普通攻击算"连携根态"（用户 2026-09-13 定）：
///     连携根态的定义是"需要玩家输入驱动、切换不自由"。普通攻击满足这一点，但玩法上是特殊形式——
///     ① 输入形式是"点击"而不是"按住"：点一下自动把一段打完（这一段内不需要持续输入）；
///     ② 段与段之间靠"预输入"连接：段的后段点击会被记住，段一播完立刻接下一段（动画直接对接）；
///        点太早（窗口之前）不会被记住 → 只能反复出第一段。
///     所以它复用连携根态，但点态结构与 Walk/Run 的（起步/循环/刹车）不同。
/// </summary>
public abstract class PlayerAttackStateBase : PlayerState
{
    protected PlayerAttackStateBase(PlayerBehaviour player) : base(player) { }

    #region ▸ 根态归属（三层抽象的第一层）
    /// <summary>根态归属：连携根态（特殊形式——点击触发 + 自动打完一段 + 窗口内接续）</summary>
    public override PlayerStateRoot Root => PlayerStateRoot.Chain;
    #endregion

    #region ▸ 攻击族公共动作
    /// ▸ 功能点：LockMovement（攻击期间"站定"）
    ///   是什么：把移动速度归零，并让动画层知道"不在移动、不在跑步"——避免攻击动作与走跑动画互相打架；
    ///           同时确保左右镜像开启（攻击素材是单套画法，靠 flipX 表现左右朝向）。
    ///   进入条件：攻击族各点态 Enter 时调用（起手攻击的第一件事）。
    ///   退出条件：离开攻击族后由下一个状态的 Enter 决定动画参数。
    ///   与其他模块的互动：owner.Movement.Stop()、owner.Animation.SetMoving/SetRunning、
    ///                     owner.Facing.SetMirrorEnabled(true)。
    ///   在本模块中的作用：把"攻击锁移动"这条规则收在一处，两个点态都调用它，不重复写。
    protected void LockMovement()
    {
        owner.Movement.Stop();
        owner.Animation.SetMoving(false, owner.Movement.MoveSpeed);
        owner.Animation.SetRunning(false);
        owner.Facing.SetMirrorEnabled(true);
        LockFacing();
    }

    /// ▸ 功能点：LockFacing（锁住朝向输入）
    ///   是什么：关闭 PlayerFacing 的输入响应——攻击期间点击另一侧、按 A/D 都不会转向。
    ///   进入条件：攻击族点态进入时（Attack 段在 LockMovement 里、接续窗口在 Enter 里）。
    ///   退出条件：离开攻击族时（各点态 Exit 调 UnlockFacing）。
    ///   与其他模块的互动：owner.Facing.SetFacingInputEnabled(false)。
    ///   在本模块中的作用：修掉"一段攻击能改多个方向"的问题——出刀方向在起手瞬间定死。
    protected void LockFacing()
    {
        owner.Facing.SetFacingInputEnabled(false);
    }

    /// ▸ 功能点：UnlockFacing（解锁朝向输入）
    ///   是什么：恢复 PlayerFacing 对键鼠的响应。
    ///   进入条件：攻击族各点态 Exit（含"段→窗口"和"窗口→下一段"的族内切换——同帧先解后锁，无空档）。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：owner.Facing.SetFacingInputEnabled(true)。
    ///   在本模块中的作用：保证"离开攻击就立刻恢复转向能力"，不会锁死。
    protected void UnlockFacing()
    {
        owner.Facing.SetFacingInputEnabled(true);
    }
    #endregion
}
