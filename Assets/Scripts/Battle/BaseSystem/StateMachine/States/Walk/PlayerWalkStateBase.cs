/// <summary>
/// ▸ 状态基类：PlayerWalkStateBase（"走"这一类行为的抽象层）
///   是什么：把所有"走路相关"状态的共同行为集中在这里——按住按键时就向输入方向移动。
///   管什么：提供 Walking()（公共移动指令）；不实现任何具体转移（子状态决定"什么时候算走完"）。
///   子状态（三层从属结构）：
///     ├─ PlayerToWalkState      起步过渡（播 toWalk 动画，播完 → 走）
///     ├─ PlayerWalkState        走路循环
///     └─ PlayerBreakWalkState   刹车过渡（播 breakWalk 动画，播完 → 站定）
///   抽象层的意义：以后"攻击族/受击族/翻滚族"照此模式各建一个基状态，
///   把自己的"过渡子状态"挂进去（如 AttackBase → ToAttack/Attack/BreakAttack）。
///   三层定位：连携根态 → Walk 基态（本类）→ ToWalk/Walk/BreakWalk 点态。
///   转移关系：Idle → ToWalk → Walk → BreakWalk → Idle（to/Break 环节被打断时立即响应）。
/// </summary>
public abstract class PlayerWalkStateBase : PlayerState
{
    protected PlayerWalkStateBase(PlayerBehaviour player) : base(player) { }

    #region ▸ 根态归属（三层抽象的第一层）
    /// <summary>根态归属：连携根态——必须由玩家持续输入维持，输入中断即走"刹车过渡"退出流程</summary>
    public override PlayerStateRoot Root => PlayerStateRoot.Chain;
    #endregion

    #region ▸ 功能点：Walking（公共移动行为）
    /// ▸ 功能点：Walking（每个"走"状态都有的移动动作）
    ///   是什么：按当前输入方向下达移动指令；方向归一化、速度、朝向均由各自模块负责。
    ///   进入条件：子状态的 Update 中调用（起步/走路/刹车期间都保持移动）。
    ///   退出条件：被 Movement.Stop() 覆盖（如刹车状态进入时）。
    ///   与其他模块的互动：owner.Movement.MoveTo(CurrentMoveDir)（移动指令）；
    ///                    输入数据源 owner.Movement.CurrentMoveDir（由移动模块每帧维护）。
    ///   在本模块中的作用：打底行为——三个"走"子状态都靠它保持移动，各自只负责开场/收尾差异。
    protected void Walking()
    {
        owner.Movement.MoveTo(owner.Movement.CurrentMoveDir);
    }
    #endregion
}
