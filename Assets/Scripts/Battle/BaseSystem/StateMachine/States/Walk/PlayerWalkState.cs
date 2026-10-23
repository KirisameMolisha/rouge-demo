/// <summary>
/// ▸ 状态：PlayerWalkState（走路循环状态）
///   是什么：持续按住移动按键的阶段——持续向输入方向匀速走，动画层处于走路循环（walk 动画）。
///   负责：保持移动、上报"在移动"、监听"松手"出口。
///   不负责：速度/朝向/动画过渡细节（各模块职责）。
///   转移关系：ToWalk --(起步动画播完)--> Walk --(松手)--> BreakWalk。
///   所属抽象层：PlayerWalkStateBase（走族基状态的正身——持续移动的那个）。
/// </summary>
public class PlayerWalkState : PlayerWalkStateBase
{
    public PlayerWalkState(PlayerBehaviour player) : base(player) { }

    #region ▸ 功能点：Enter（进入走路）
    /// ▸ 功能点：Enter（进入走路）
    ///   是什么：上报"在移动"（幂等：动画已在播走路循环，参数维持即可）。
    ///   进入条件：起步动画播完（从 ToWalk 切换）时。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：owner.Animation.SetMoving(true, ...)（动画上报，维持走路循环参数）。
    ///   在本模块中的作用：走路的开场保证——即使被直接切入本状态，动画也会正确走到位。
    public override void Enter()
    {
        owner.Animation.SetMoving(true, owner.Movement.MoveSpeed);
        owner.Animation.SetRunning(false); // 走路 = 非跑步档
        owner.Facing.SetMirrorEnabled(true);
    }
    #endregion

    #region ▸ 功能点：Update（每帧行走 + 退出监测）
    /// ▸ 功能点：Update（每帧行走 + 退出监测）
    ///   是什么：①按输入方向持续移动；②松手瞬间切刹车状态（刹车状态负责停速度+播停车动画）。
    ///   进入条件：本状态是当前状态时每帧执行。
    ///   退出条件：切换到 PlayerBreakWalkState 后不再执行。
    ///   与其他模块的互动：Walking()（移动指令）、Movement.HasMoveInput（松手判定）、SwitchState（切换）。
    ///   在本模块中的作用：走路的核心行为 + 唯一出口（松手进刹车）。
    public override void Update()
    {
        if (TryStartAttack())
        {
            return; // 攻击优先：走路中点击 → 直接起手攻击
        }
        if (!owner.Movement.HasMoveInput)
        {
            owner.SwitchState<PlayerBreakWalkState>();
            return;
        }
        // 走路中按下跑步键（Shift）→ 直接切起跑（不必等停下——走中转跑）
        if (owner.Movement.IsRunHeld)
        {
            owner.SwitchState<PlayerToRunState>();
            return;
        }
        Walking();
    }
    #endregion

    #region ▸ 功能点：Exit（退出走路）
    /// ▸ 功能点：Exit（退出走路）
    ///   是什么：走路收尾——不停速度（停速度交给刹车状态的 Enter，避免两处重复）。
    ///   进入条件：切换到 BreakWalk 前。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：无（刹车状态 Enter 会执行 Stop + 动画上报静止）。
    ///   在本模块中的作用：遵守"收尾单一职责"——一个状态只做自己该做的结束动作。
    public override void Exit()
    {
    }
    #endregion
}
