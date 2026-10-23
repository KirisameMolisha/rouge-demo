/// <summary>
/// ▸ 状态：PlayerDeadState（死亡态 —— 本局的终点）
///   是什么：玩家血量归零（或被将来的"污染满"判定）后进入的终态——禁止移动 / 攻击 / 转向等一切操作。
///   为什么要有它：死亡必须"看得出、动不了"——否则玩家会以为只是卡住了。
///   负责：冻结一切操作输入（停移动、锁朝向）；触发死亡动画。
///   不负责：死亡判定与死因（Entity.Kill 负责）；受击反馈的清理（PlayerBehaviour.OnDied 负责）；
///           死亡后的结算 / 重开流程（属 U4；本状态没有出口）。
///   转移关系：任意状态 --(死亡)--> 本状态（终态，暂不切出）。
///   三层定位：自由根态 → Dead 族（本类为族内唯一状态）。
///   ⚠️ 根态归属说明：按任务单口径"新增状态 Root 归 Free"（分类标记，运行期不拦截）；
///      严格说死亡是"没有出口的终态"——是否调整根态语义属 B4 议题，本期不动。
/// </summary>
public class PlayerDeadState : PlayerState
{
    public PlayerDeadState(PlayerBehaviour player) : base(player) { }

    #region ▸ 根态归属（三层抽象的第一层）
    /// <summary>根态归属：自由根态（按任务单口径；分类标记，运行期不拦截）</summary>
    public override PlayerStateRoot Root { get { return PlayerStateRoot.Free; } }
    #endregion

    #region ▸ 功能点：Enter（进入死亡：冻结一切操作）
    /// ▸ 功能点：Enter（进入死亡）
    ///   是什么：把"还能动的东西"全部关掉——停速度、清动画中间状态、锁朝向输入。
    ///   进入条件：PlayerBehaviour.OnDied（死亡判定成立后切进来）。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：Movement / Animation / Facing 各自收口；死亡动画由本状态触发（SetDeath），
    ///                     受击反馈的清理由 OnDied 负责。
    ///   在本模块中的作用：**"死亡 = 不能操作"的落点**——玩家看到角色倒地（死亡动画）且怎么按都没反应。
    public override void Enter()
    {
        owner.Movement.Stop();
        owner.Animation.SetMoving(false, owner.Movement.MoveSpeed);
        owner.Animation.SetRunning(false);
        owner.Animation.SetAttackCombo(0);          // 若死在攻击中：把动画层从攻击段里拉出来
        owner.Animation.SetDeath();                 // 播放死亡动画（Joanna-death；播完定格在倒地帧）
        owner.Facing.SetMirrorEnabled(true);
        owner.Facing.SetFacingInputEnabled(false);  // 禁止一切操作输入
    }
    #endregion

    #region ▸ 功能点：Update / Exit（终态：没有出口）
    /// ▸ 功能点：Update（终态无行为）
    ///   是什么：什么都不做——死亡态不接受任何输入，也不会自行切换。
    ///   进入条件：本状态是当前状态时每帧执行。
    ///   退出条件：无（重开 / 复活属 U4 流程，届时在 U4 里为它定义出口）。
    public override void Update()
    {
    }

    /// ▸ 功能点：Exit（终态收尾）
    ///   是什么：本期没有出口，留空；将来 U4 做重开时，把"恢复操作"写在这里（对称）。
    public override void Exit()
    {
    }
    #endregion
}
