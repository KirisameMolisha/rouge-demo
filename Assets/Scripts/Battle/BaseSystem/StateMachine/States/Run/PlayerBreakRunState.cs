/// <summary>
/// ▸ 状态：PlayerBreakRunState（刹车过渡状态——跑步收尾）
///   是什么：松开移动键到停稳的"停车"期间——速度立即归零，动画播刹车动作，播完回待机。
///   负责：停速度、恢复镜像（按朝向显示刹车动画）、监听"刹车播完"与"又按住了"两个出口。
///   不负责：速度/朝向/动画细节（各模块职责）。
///   转移关系：Run --(松手)--> BreakRun --(动画事件)--> Idle；
///                                BreakRun --(又按住移动+跑步键)--> ToRun（立即）。
///   所属抽象层：PlayerRunStateBase（跑族基状态的过渡子状态）。
/// </summary>
public class PlayerBreakRunState : PlayerRunStateBase
{
    public PlayerBreakRunState(PlayerBehaviour player) : base(player) { }

    #region ▸ 功能点：Enter（进入刹车）
    /// ▸ 功能点：Enter（进入刹车）
    ///   是什么：速度立即归零 + 上报静止（动画层播 BreakRun）+ **恢复镜像**（刹车动画是单素材
    ///           左向时需翻转，与跑步循环的"关镜像"策略相反）。
    ///   进入条件：Run 状态检测到松手时。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：owner.Movement.Stop()、owner.Animation.SetMoving(false)（动画上报）、
    ///                    owner.Facing.SetMirrorEnabled(true)（恢复镜像并按朝向翻转）。
    ///   在本模块中的作用：停车画面从此开始——镜像策略在此切回（跑族素材策略与镜像共存的关键点）。
    public override void Enter()
    {
        owner.Movement.Stop();
        owner.Animation.SetMoving(false, owner.Movement.RunSpeed);
        owner.Facing.SetMirrorEnabled(true);
    }
    #endregion

    #region ▸ 功能点：Update（每帧行为 + 出口监测）——刹车播完出口由动画事件驱动（见 OnMoveTransitionFinished）
    /// ▸ 功能点：Update（每帧行为）
    ///   是什么：①站着等刹车动画播完（播完由动画事件通知切 Idle）；②刹车中途又按住 → 立即回起跑。
    ///   进入条件：本状态是当前状态时每帧执行。
    ///   退出条件：切换到 Idle / ToRun 后不再执行。
    ///   与其他模块的互动：Movement.HasMoveInput（再按判定）、SwitchState（切换）。
    ///   在本模块中的作用：刹车环节的出口守卫——"正常刹停→待机"（事件）与"刹车中途再跑→回起跑"。
    public override void Update()
    {
        if (TryStartAttack())
        {
            return; // 攻击优先：刹车途中也能直接起手攻击
        }
        if (owner.Movement.HasMoveInput)
        {
            owner.SwitchState<PlayerToRunState>();
        }
    }
    #endregion

    #region ▸ 功能点：OnMoveTransitionFinished（动画事件——刹车动画播完）
    /// ▸ 功能点：OnMoveTransitionFinished（刹车动画播放到最后一帧时触发）
    ///   是什么：刹车动作完整播完的瞬间，立即切回待机（零延迟衔接）。
    ///   进入条件：BreakRun.anim 最后一帧事件触发，且当前状态仍是本状态。
    ///   退出条件：一次性回调。
    ///   与其他模块的互动：owner.SwitchState<PlayerIdleState>()。
    ///   在本模块中的作用：完成停车——"刹车→待机"节拍由动画本身控制。
    public override void OnMoveTransitionFinished()
    {
        owner.SwitchState<PlayerIdleState>();
    }
    #endregion

    #region ▸ 功能点：Exit（退出刹车）
    /// ▸ 功能点：Exit（退出刹车）
    ///   是什么：刹车收尾——无清理（已停速+已恢复镜像；切回 ToRun 时由起跑状态接管）。
    ///   进入条件：切到 Idle / ToRun 前。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：无（占位，保证生命周期完整）。
    ///   在本模块中的作用：对称性收尾。
    public override void Exit()
    {
    }
    #endregion
}
