/// <summary>
/// ▸ 模块：PlayerState（状态基类）
///   是什么：所有玩家状态类的"说明书模板"——每个状态必须回答三件事：进状态干什么、期间每帧干什么、出状态干什么。
///   管什么：子状态类的公共底座（持有玩家宿主引用 owner）+ 三个生命周期方法骨架。
///   不管什么：任何具体玩法（在 Idle/Walk/Attack 等子类里写）。
///   扩展方式：新状态 = 新建类继承本类，实现 Enter/Update/Exit；如 PlayerAttackState、PlayerHurtState。
/// </summary>
public abstract class PlayerState
{
    #region ▸ 宿主引用
    /// <summary>
    /// 玩家宿主（PlayerBehaviour）：
    /// 状态类通过它访问子模块——owner.Movement（移动指令/按键状态）、
    /// owner.Animation（动画上报）、owner.Facing（朝向数据）、owner.SwitchState<T>()（请求换状态）。
    /// </summary>
    protected readonly PlayerBehaviour owner;

    protected PlayerState(PlayerBehaviour player)
    {
        owner = player;
    }
    #endregion

    #region ▸ 根态归属（三层抽象的第一层）
    /// <summary>
    /// 本状态所属的【根态】（运转状况分类，定义见 PlayerStateRoot）。
    /// 声明规则：由"基态"类统一声明（如 PlayerWalkStateBase 声明 Chain），点态继承基态后自动获得，
    ///           点态不需要重复声明——保证"同一基态下的所有点态，运转状况必然一致"。
    /// 用途：让"这个状态是怎么运转的"在代码里可查、可判；后续战斗状态（技能根态）接入时，
    ///       基态类只需多声明一行 Root，就自动进入统一的分类体系。
    /// </summary>
    public abstract PlayerStateRoot Root { get; }
    #endregion

    #region ▸ 生命周期三件套（子类必须实现）
    /// ▸ 功能点：Enter（进入状态）
    ///   是什么：状态切换进来时立即执行一次——设定"这个状态的初始动作"（如站定、开播走路）。
    ///   进入条件：PlayerStateMachine.ChangeTo 把本状态设为当前时。
    ///   退出条件：一次性动作（只在切换瞬间执行）。
    ///   与其他模块的互动：典型用法：owner.Movement.Stop() / owner.Animation.SetMoving(...)。
    ///   在本模块中的作用：状态初始化的唯一时机（不是每帧重复的事放这里）。
    public abstract void Enter();

    /// ▸ 功能点：Update（状态期间每帧执行）
    ///   是什么：状态持续期间的每帧行为——监听该状态的"退出条件"，触发时就请求换状态。
    ///   进入条件：本状态是当前状态时，每帧被 PlayerBehaviour 驱动调用。
    ///   退出条件：本状态被 ChangeTo 换掉后不再调用。
    ///   与其他模块的互动：此时会读 Movement.HasMoveInput 等判断，用 owner.SwitchState<T>() 请求换状态。
    ///   在本模块中的作用：状态的"持续逻辑"与"退出判定"所在。
    public abstract void Update();

    /// ▸ 功能点：Exit（退出状态）
    ///   是什么：状态即将被换走时立即执行一次——清场（如停速度、收尾动作）。
    ///   进入条件：PlayerStateMachine.ChangeTo 切换离开本状态时。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：典型用法：owner.Movement.Stop()（交还控制权前收干净）。
    ///   在本模块中的作用：状态收尾的唯一时机——防止上一个状态的动作泄漏到下一个状态。
    public abstract void Exit();

    /// ▸ 功能点：OnMoveTransitionFinished（动画事件回调）
    ///   是什么：动画层报告"过渡动画已播完"时被状态机转发到当前状态——过渡状态的退出改由动画事件驱动
    ///           （动画最后一帧触发，衔接零延迟；不再用每帧轮询估算）。
    ///   进入条件：过渡动画（toWalk/breakWalk）的动画事件触发；只有关心它的状态才覆写。
    ///   退出条件：一次性回调（默认空实现=不响应）。
    ///   与其他模块的互动：由 PlayerStateMachine.NotifyMoveTransitionFinished 转发；覆写处调用 owner.SwitchState。
    ///   在本模块中的作用：动画事件驱动切换的扩展口——未来所有"过渡播完"的状态（攻击/翻滚等）都走它。
    public virtual void OnMoveTransitionFinished()
    {
    }
    #endregion

    #region ▸ 功能点：TryStartAttack（起手普通攻击的公共入口）
    /// ▸ 功能点：TryStartAttack（起手普通攻击）
    ///   是什么：所有"允许被攻击打断"的状态共用的一步——检测到攻击键点击 → 连段归零 → 切进攻击段。
    ///   进入条件：可移动状态（Idle / 走族 / 跑族）每帧最先调用一次。
    ///   退出条件：返回 true 表示本帧已经把状态切走，调用方必须立刻 return，不要再执行本状态后续逻辑。
    ///   与其他模块的互动：读 owner.Attack.AttackPressed；调 owner.SwitchState<PlayerAttackState>()。
    ///   在本模块中的作用：把"攻击优先于移动"这条规则收在一处——7 个可移动状态各写一行调用即可，
    ///                     将来若要改成"某些状态不能起手攻击"，只改这一处。
    protected bool TryStartAttack()
    {
        if (!owner.Attack.AttackPressed)
        {
            return false;
        }
        owner.Facing.ApplyClickFacing(); // 先按点击位置定朝向："点击在另一侧 → 先转向、再出刀"
        owner.Attack.ResetCombo(); // 从非攻击态起手 → 永远从第一段开始
        owner.SwitchState<PlayerAttackState>();
        return true;
    }
    #endregion
}
