/// <summary>
/// ▸ 状态：PlayerToRunState（起跑过渡状态）
///   是什么：从站定/走路切到跑步的"起跑"期间——角色已按跑步速度移动，动画播起跑动作。
///   负责：上报跑步参数与移动（触发 ToRun）、保持奔跑、监听"起跑动画播完"与"又松手了"两个出口。
///   不负责：速度/朝向/动画细节（各模块职责）。
///   转移关系：Idle/Walk --(移动键+跑步键)--> ToRun --(动画事件)--> Run；
///                              ToRun --(中途松手)--> Idle（立即）。
///   所属抽象层：PlayerRunStateBase（跑族基状态的过渡子状态）。
/// </summary>
public class PlayerToRunState : PlayerRunStateBase
{
    public PlayerToRunState(PlayerBehaviour player) : base(player) { }

    #region ▸ 功能点：Enter（进入起跑）
    /// ▸ 功能点：Enter（进入起跑）
    ///   是什么：立即上报"跑步"——动画层参数就位后自动进入 RunState（播起跑动作）。
    ///   进入条件：Idle/Walk 状态检测到"移动键 + 跑步键"时。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：owner.Animation.SetRunning(true)、SetMoving(true, 跑速)（动画上报）；
    ///                    owner.Facing.SetMirrorEnabled(true)（起跑用翻转素材，镜像保持开启）。
    ///   在本模块中的作用：跑族开场——表演"起跑"，物理速度已按跑步档生效。
    public override void Enter()
    {
        owner.Animation.SetRunning(true);
        owner.Animation.SetMoving(true, owner.Movement.RunSpeed);
        owner.Facing.SetMirrorEnabled(true);
    }
    #endregion

    #region ▸ 功能点：Update（每帧行为 + 出口监测）——起跑播完出口由动画事件驱动（见 OnMoveTransitionFinished）
    /// ▸ 功能点：Update（每帧行为）
    ///   是什么：①保持奔跑（起跑期间已在快速移动）；②中途松手 → 立即回 Idle（不等动画播完）。
    ///   进入条件：本状态是当前状态时每帧执行。
    ///   退出条件：切换到 Run / Idle 后不再执行。
    ///   与其他模块的互动：RunningMove()（奔跑指令）、Movement.HasMoveInput（松手判定）、SwitchState（切换）。
    ///   在本模块中的作用：起跑环节的出口守卫——"正常起跑→跑"（事件）与"中途取消→站定"（输入）。
    public override void Update()
    {
        if (TryStartAttack())
        {
            return; // 攻击优先：起跑途中也能直接起手攻击
        }
        if (!owner.Movement.HasMoveInput)
        {
            owner.SwitchState<PlayerIdleState>();
            return;
        }
        RunningMove();
    }
    #endregion

    #region ▸ 功能点：OnMoveTransitionFinished（动画事件——起跑动画播完）
    /// ▸ 功能点：OnMoveTransitionFinished（起跑动画播放到最后一帧时触发）
    ///   是什么：起跑动作完整播完的瞬间，立即切进跑步循环（零延迟衔接）。
    ///   进入条件：ToRun-Right.anim 最后一帧事件触发，且当前状态仍是本状态。
    ///   退出条件：一次性回调。
    ///   与其他模块的互动：owner.SwitchState<PlayerRunState>()。
    ///   在本模块中的作用：衔接动作——"起跑→跑"节拍由动画本身控制。
    public override void OnMoveTransitionFinished()
    {
        owner.SwitchState<PlayerRunState>();
    }
    #endregion

    #region ▸ 功能点：Exit（退出起跑）
    /// ▸ 功能点：Exit（退出起跑）
    ///   是什么：起跑收尾——无清理（切 Run 继续跑；切 Idle 由 Idle 停速）。
    ///   进入条件：切到 Run / Idle 前。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：无（占位）。
    ///   在本模块中的作用：销毁对称收尾。
    public override void Exit()
    {
    }
    #endregion
}
