/// <summary>
/// ▸ 状态：PlayerIdleState（待机状态）
///   是什么：角色未收到移动按键时的状态——站定，播放待机动画，盯住"要不要开始走"。
///   负责：停止移动、上报静止动画、监听移动输入。
///   不负责：移动速度、朝向、动画细节（那些在各子模块里）。
///   转移关系：Idle --(有移动按键)--> ToWalk（先播起步过渡，播完进 Walk）；
///             BreakWalk --(刹车动画播完)--> Idle（本状态是走族的"落点"）。
///   三层定位：自由根态 → Idle 基态（PlayerIdleStateBase）→ Idle 点态（本类）。
///             （待机不属于"走族"——它是"没在走"，与走族/跑族基态平级。）
/// </summary>
public class PlayerIdleState : PlayerIdleStateBase
{
    public PlayerIdleState(PlayerBehaviour player) : base(player) { }

    #region ▸ 功能点：Enter（进入待机）
    /// ▸ 功能点：Enter（进入待机）
    ///   是什么：把角色"彻底站定"——速度清零 + 动画上报静止（若刚从走族切来，动画层会播停车过渡）。
    ///   进入条件：状态机切换到本状态（出生 / 刹车动画播完 / 起步中途松手）。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：owner.Movement.Stop()（停速度）、owner.Animation.SetMoving(false)（动画上报）。
    ///   在本模块中的作用：保证进待机的第一帧就"干净"——不残留走族的任何动作。
    public override void Enter()
    {
        owner.Movement.Stop();
        owner.Animation.SetMoving(false, owner.Movement.MoveSpeed);
        owner.Animation.SetRunning(false); // 待机 = 非跑步档（动画层走/跑分歧参数复位）
        owner.Facing.SetMirrorEnabled(true); // 恢复镜像（跑步关闭过）
    }
    #endregion

    #region ▸ 功能点：Update（待机监测）
    /// ▸ 功能点：Update（每帧监测退出条件）
    ///   是什么：每帧检查有没有移动按键——按了就走（切起步状态），没按就继续站。
    ///   进入条件：本状态是当前状态时每帧执行。
    ///   退出条件：切换到 PlayerToWalkState 后不再执行。
    ///   与其他模块的互动：读 owner.Movement.HasMoveInput；用 owner.SwitchState<PlayerToWalkState>() 请求切换。
    ///   在本模块中的作用：待机出口守卫——唯一出口是"起步"（未来可在此追加受击/攻击的同级出口）。
    public override void Update()
    {
        if (TryStartAttack())
        {
            return; // 攻击优先于移动：本帧已切进攻击段，不再处理移动
        }
        if (owner.Movement.HasMoveInput)
        {
            // 移动键 + 跑步键（Shift）→ 起跑；仅移动键 → 起步
            if (owner.Movement.IsRunHeld)
            {
                owner.SwitchState<PlayerToRunState>();
            }
            else
            {
                owner.SwitchState<PlayerToWalkState>();
            }
        }
    }
    #endregion

    #region ▸ 功能点：Exit（退出待机）
    /// ▸ 功能点：Exit（退出待机）
    ///   是什么：待机收尾——无需清理（站定时没有遗留动作；起步状态 Enter 会接管移动）。
    ///   进入条件：切换到 ToWalk 前。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：无（留空占位，后续"出待机特效"在此补一行）。
    ///   在本模块中的作用：对称性——每个状态都有 Exit，保证生命周期完整。
    public override void Exit()
    {
    }
    #endregion
}
