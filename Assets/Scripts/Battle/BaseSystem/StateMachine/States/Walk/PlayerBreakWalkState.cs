/// <summary>
/// ▸ 状态：PlayerBreakWalkState（刹车过渡状态）
///   是什么：松开移动键到站定的"停车动作"期间——速度立即归零（即时响应），
///           动画播刹车动作，播完回待机；中途又按下移动键则立即回到起步。
///   负责：停速度、上报静止动画（触发 breakWalk）、监听"刹车播完"与"又按下了"两个出口。
///   不负责：速度/朝向/动画细节（各模块职责）。
///   转移关系：Walk --(松手)--> BreakWalk --(刹车动画播完)--> Idle；
///                               BreakWalk --(又按住)--> ToWalk（立即，不等动画播完）。
///   所属抽象层：PlayerWalkStateBase（走族基状态的过渡子状态）。
/// </summary>
public class PlayerBreakWalkState : PlayerWalkStateBase
{
    public PlayerBreakWalkState(PlayerBehaviour player) : base(player) { }

    #region ▸ 功能点：Enter（进入刹车）
    /// ▸ 功能点：Enter（进入刹车）
    ///   是什么：速度立即归零（不滑行）+ 上报静止动画——动画状态机收到参数开始播刹车动作（breakWalk）。
    ///   进入条件：Walk 状态检测到松手时（按键松开的瞬间响应）。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：owner.Movement.Stop()（立即停）、owner.Animation.SetMoving(false)（动画上报）。
    ///   在本模块中的作用：停车画面从这里开始——"急停"由动画表现，逻辑层已先停物理。
    public override void Enter()
    {
        owner.Movement.Stop();
        owner.Animation.SetMoving(false, owner.Movement.MoveSpeed);
        owner.Animation.SetRunning(false);
        owner.Facing.SetMirrorEnabled(true);
    }
    #endregion

    #region ▸ 功能点：Update（每帧行为 + 出口监测）——"刹车动画播完"的出口由动画事件驱动（见 OnMoveTransitionFinished）
    /// ▸ 功能点：Update（每帧行为）
    ///   是什么：①站着等刹车动画播完（播完由动画事件通知切 IdleState，见 OnMoveTransitionFinished）；
    ///           ②刹车中途又按住移动 → 立即切 ToWalkState（不等刹车播完，无卡顿）。
    ///   进入条件：本状态是当前状态时每帧执行。
    ///   退出条件：切换到 Idle / ToWalk 后不再执行。
    ///   与其他模块的互动：Movement.HasMoveInput（再按判定）、SwitchState（切换）。
    ///   在本模块中的作用：刹车环节的出口守卫——"正常刹停→待机"（事件）与"刹车中途起步→回起步"（输入）。
    public override void Update()
    {
        if (TryStartAttack())
        {
            return; // 攻击优先：刹车途中也能直接起手攻击
        }
        if (owner.Movement.HasMoveInput)
        {
            owner.SwitchState<PlayerToWalkState>();
        }
    }
    #endregion

    #region ▸ 功能点：OnMoveTransitionFinished（动画事件——刹车动画播完）
    /// ▸ 功能点：OnMoveTransitionFinished（刹车动画播放到最后一帧时触发）
    ///   是什么：动画事件回调——刹车动画完整播完的瞬间，立即切回待机（零延迟衔接）。
    ///   进入条件：breakwalk.anim 最后一帧的动画事件被 Animator 触发，且当前状态仍是本状态。
    ///   退出条件：一次性回调；若中途又按了移动（状态已切 ToWalk），本回调不会被本状态响应。
    ///   与其他模块的互动：owner.SwitchState<PlayerIdleState>()（切换）；事件源 PlayerAnimation。
    ///   在本模块中的作用：完成刹车——"刹车→待机"节拍由动画本身控制。
    public override void OnMoveTransitionFinished()
    {
        owner.SwitchState<PlayerIdleState>();
    }
    #endregion

    #region ▸ 功能点：Exit（退出刹车）
    /// ▸ 功能点：Exit（退出刹车）
    ///   是什么：刹车收尾——无清理动作（已停速度；切回 ToWalk 时由起步状态接管）。
    ///   进入条件：切到 Idle / ToWalk 前。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：无（占位，保证生命周期完整）。
    ///   在本模块中的作用：对称性收尾。
    public override void Exit()
    {
    }
    #endregion
}
