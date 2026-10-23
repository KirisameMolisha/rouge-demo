/// <summary>
/// ▸ 状态基类：PlayerRunStateBase（"跑"这一类行为的抽象层）
///   是什么：把所有"跑步相关"状态的共同行为集中在这里——按跑步速度向输入方向移动。
///   管什么：提供 RunningMove()（公共奔跑指令）；不实现具体转移（子状态决定"什么时候算跑完"）。
///   子状态（从属结构，与走族同构）：
///     ├─ PlayerToRunState      起跑过渡（播放 ToRun，播完 → 跑循环）
///     ├─ PlayerRunState        跑循环（左右两个动画由动画层按朝向选路，逻辑层无需区分）
///     └─ PlayerBreakRunState   刹车过渡（播放 BreakRun，播完 → 站定）
///   与走族平行：MoveState 下 WalkState / RunState 两个子状态机同级。
///   三层定位：连携根态 → Run 基态（本类）→ ToRun/Run/BreakRun 点态。
/// </summary>
public abstract class PlayerRunStateBase : PlayerState
{
    protected PlayerRunStateBase(PlayerBehaviour player) : base(player) { }

    #region ▸ 根态归属（三层抽象的第一层）
    /// <summary>根态归属：连携根态——必须由玩家持续输入维持，输入中断即走"刹车过渡"退出流程</summary>
    public override PlayerStateRoot Root => PlayerStateRoot.Chain;
    #endregion

    #region ▸ 功能点：RunningMove（公共奔跑行为）
    /// ▸ 功能点：RunningMove（每个"跑"状态都有的移动动作）
    ///   是什么：把"朝输入方向奔跑"下达给移动模块（速度用跑步档：runSpeed）。
    ///   进入条件：子状态的 Update 中调用（起跑/跑步/刹车期间都保持奔）。
    ///   退出条件：被 Movement.Stop() 覆盖（刹车状态进入时）。
    ///   与其他模块的互动：owner.Movement.RunTo（跑步速度指令）；方向数据 owner.Movement.CurrentMoveDir。
    ///   在本模块中的作用：跑族打底行为——速度差（跑步快）在此与走族隔离。
    protected void RunningMove()
    {
        owner.Movement.RunTo(owner.Movement.CurrentMoveDir);
    }
    #endregion
}
