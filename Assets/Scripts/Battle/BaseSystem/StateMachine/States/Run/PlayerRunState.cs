/// <summary>
/// ▸ 状态：PlayerRunState（跑步循环状态）
///   是什么：持续奔跑阶段——按跑步速度向输入方向移动；左右跑动画与换向过渡由动画层按朝向自动选路。
///   负责：保持奔跑、上报跑步参数、监听"松手"出口。
///   不负责：左右素材选择（动画层 facingDir 参数）、朝向（PlayerFacing）。
///   转移关系：ToRun --(起跑动画播完)--> Run --(松手)--> BreakRun。
///   所属抽象层：PlayerRunStateBase（跑族正身——持续奔跑那个）。
/// </summary>
public class PlayerRunState : PlayerRunStateBase
{
    public PlayerRunState(PlayerBehaviour player) : base(player) { }

    private float noInputTimer; // 无输入累计时长（刹车缓冲计时）

    #region ▸ 功能点：Enter（进入跑步循环）
    /// ▸ 功能点：Enter（进入跑步循环）
    ///   是什么：上报"跑步"并**关闭镜像**——跑族的左右循环/转身是两套真实素材（不能再翻转，
    ///           否则左跑素材会被镜像成右边）；朝向数据 FacingSign 由宿主每帧同步给动画层。
    ///   进入条件：起跑动画播完（从 ToRun 切换）时。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：owner.Animation.SetRunning(true)、SetMoving(true, 跑速)（维持参数）；
    ///                    owner.Facing.SetMirrorEnabled(false)（关镜像，素材自带方向）。
    ///   在本模块中的作用：跑循环开场——镜像策略在此切换（这是跑步区别于走路的镜像冲突点）。
    public override void Enter()
    {
        owner.Animation.SetRunning(true);
        owner.Animation.SetMoving(true, owner.Movement.RunSpeed);
        owner.Facing.SetMirrorEnabled(false);
    }
    #endregion

    #region ▸ 功能点：Update（每帧奔跑 + 退出监测）
    /// ▸ 功能点：Update（每帧奔跑 + 退出监测）
    ///   是什么：①按输入方向持续奔跑；②松手瞬间切刹车状态（刹车状态负责停速+播停车动画）。
    ///   进入条件：本状态是当前状态时每帧执行。
    ///   退出条件：切换到 PlayerBreakRunState 后不再执行。
    ///   与其他模块的互动：RunningMove()（奔跑指令）、Movement.HasMoveInput（松手判定）、SwitchState（切换）。
    ///   在本模块中的作用：奔跑核心行为 + 唯一出口（松手进刹车）。
    public override void Update()
    {
        if (TryStartAttack())
        {
            return; // 攻击优先：跑步中点击 → 直接起手攻击
        }
        if (!owner.Movement.HasMoveInput)
        {
            // 刹车缓冲：松键后等一小段时间（默认0.08s）才真停——换向时"松D按A"的空隙帧不会误触发刹车
            noInputTimer += UnityEngine.Time.deltaTime;
            if (noInputTimer >= owner.Movement.StopBuffer)
            {
                owner.SwitchState<PlayerBreakRunState>();
            }
            return;
        }
        noInputTimer = 0f;
        RunningMove();
    }
    #endregion

    #region ▸ 功能点：Exit（退出跑步）
    /// ▸ 功能点：Exit（退出跑步）
    ///   是什么：跑收尾——不停速（交给刹车的 Enter）；不重开镜像（交给下一个状态的 Enter 决定）。
    ///   进入条件：切换到 BreakRun 前。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：无（刹车状态 Enter 会 Stop + 恢复镜像并上报静止）。
    ///   在本模块中的作用：单一职责收尾——避免多状态重复操作。
    public override void Exit()
    {
    }
    #endregion
}
