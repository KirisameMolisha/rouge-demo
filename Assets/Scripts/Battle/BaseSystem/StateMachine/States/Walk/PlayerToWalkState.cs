/// <summary>
/// ▸ 状态：PlayerToWalkState（起步过渡状态）
///   是什么：从站定到走路的"起步动作"期间——角色已经开始移动（操作流畅的关键），
///           动画播起步动作，播完立即进入正式走路。
///   负责：上报移动动画（触发 toWalk）、保持移动、监听"起步动画播完"与"又松手了"两个出口。
///   不负责：速度/朝向/动画细节（各模块职责）。
///   转移关系：Idle --(按移动)--> ToWalk --(起步动画播完)--> Walk；
///                              ToWalk --(中途松手)--> Idle（立即，不等动画播完）。
///   所属抽象层：PlayerWalkStateBase（走族基状态的过渡子状态）。
/// </summary>
public class PlayerToWalkState : PlayerWalkStateBase
{
    public PlayerToWalkState(PlayerBehaviour player) : base(player) { }

    #region ▸ 功能点：Enter（进入起步）
    /// ▸ 功能点：Enter（进入起步）
    ///   是什么：立刻上报"在移动"——动画状态机收到参数后立即播起步动作（toWalk）。
    ///   进入条件：Idle 状态检测到移动按键时（按键瞬间响应，无延迟）。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：owner.Animation.SetMoving(true, ...)（动画上报）。
    ///   在本模块中的作用：起步画面从这里开始——表演"抬脚"，物理移动已同时开始。
    public override void Enter()
    {
        owner.Animation.SetMoving(true, owner.Movement.MoveSpeed);
        owner.Animation.SetRunning(false);
        owner.Facing.SetMirrorEnabled(true);
    }
    #endregion

    #region ▸ 功能点：Update（每帧行为 + 出口监测）
    /// ▸ 功能点：Update（每帧行为）——"起步动画播完"的出口由动画事件驱动（见 OnMoveTransitionFinished）
    ///   是什么：①保持前进（起步动作期间人已经在走，玩家无等待感）；
    ///           ②起步动画播完 → 由动画事件通知切 WalkState（不轮询、不估算时长）；
    ///           ③中途松手 → 立即切 IdleState（不等动画播完）。
    ///   进入条件：本状态是当前状态时每帧执行。
    ///   退出条件：切换到 Walk / Idle 后不再执行。
    ///   与其他模块的互动：Walking()（移动指令）、Movement.HasMoveInput（松手判定）、SwitchState（切换）。
    ///   在本模块中的作用：起步环节的出口守卫——"正常走完→走路"（事件）与"中途取消→站定"（输入）两条路都即时。
    public override void Update()
    {
        if (TryStartAttack())
        {
            return; // 攻击优先：起点途中也能直接起手攻击
        }
        if (!owner.Movement.HasMoveInput)
        {
            owner.SwitchState<PlayerIdleState>();
            return;
        }
        Walking();
    }
    #endregion

    #region ▸ 功能点：OnMoveTransitionFinished（动画事件——起步动画播完）
    /// ▸ 功能点：OnMoveTransitionFinished（起步动画播放到最后一帧时触发）
    ///   是什么：动画事件回调——起步动画完整播完的瞬间，立即切进正式走路（零延迟衔接）。
    ///   进入条件：towalk.anim 最后一帧的动画事件被 Animator 触发，且当前状态仍是本状态。
    ///   退出条件：一次性回调；若中途已松手（状态已切 Idle），本回调不会被本状态响应（事件转发给当前状态）。
    ///   与其他模块的互动：owner.SwitchState<PlayerWalkState>()（切换）；事件源 PlayerAnimation。
    ///   在本模块中的作用：衔接动作——"起步→走路"的节拍由动画本身控制，改动画帧数也不会错。
    public override void OnMoveTransitionFinished()
    {
        owner.SwitchState<PlayerWalkState>();
    }
    #endregion

    #region ▸ 功能点：Exit（退出起步）
    /// ▸ 功能点：Exit（退出起步）
    ///   是什么：起步收尾——无清理动作（不停速度：若切到 Idle，Idle 会停；若切到 Walk，走继续）。
    ///   进入条件：切到 Walk / Idle 前。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：无（占位，保证生命周期完整）。
    ///   在本模块中的作用：对称性收尾（子类都实现 Exit 便于以后加"起手脚印特效"之类）。
    public override void Exit()
    {
    }
    #endregion
}
