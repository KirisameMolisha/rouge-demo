using System.Collections.Generic;

/// <summary>
/// ▸ 模块：PlayerStateMachine（玩家有限状态机 / 通用骨架）
///   是什么：管理"当前是哪个状态"的通用调度器——登记状态、切换状态、每帧驱动当前状态。
///   管什么：状态字典（哪个类型对应哪个实例）、当前状态、切换协议（Exit 旧 → Enter 新）。
///   不管什么：各状态里的玩法规则（在状态类里写）、玩家的模块组件（在 PlayerBehaviour 里装配）。
///   扩展方式：不修改本文件。加新状态 = 写状态类（继承 PlayerState）+ PlayerBehaviour 登记区加一行。
/// </summary>
public class PlayerStateMachine
{
    #region ▸ 数据区
    private readonly Dictionary<System.Type, PlayerState> states =
        new Dictionary<System.Type, PlayerState>(); // 类型→实例：切换时零成本拿到状态对象

    /// <summary>当前正在跑的状态（null = 尚未启动）</summary>
    public PlayerState Current { get; private set; }

    /// <summary>
    /// 当前状态的【根态】（运转状况分类，见 PlayerStateRoot）。
    /// 未启动时按自由根态返回——调用方无脑读取即可，不必判空。
    /// </summary>
    public PlayerStateRoot CurrentRoot => Current != null ? Current.Root : PlayerStateRoot.Free;
    #endregion

    #region ▸ 功能点：Register（登记状态）
    /// ▸ 功能点：Register（状态登记）
    ///   是什么：把状态类实例按类型收进字典，允许 ChangeTo<T>() 按类型取用。
    ///   进入条件：PlayerBehaviour.Awake 装配时。
    ///   退出条件：一次性动作（状态实例随玩家存活，常驻复用，不重复 new）。
    ///   与其他模块的互动：状态类构造时需要 owner（PlayerBehaviour）引用，由登记方（PlayerBehaviour）传入。
    ///   在本模块中的作用：状态池——所有可用状态必须先登记才能被切换。
    public void Register(PlayerState state)
    {
        if (state != null)
        {
            states[state.GetType()] = state;
        }
    }
    #endregion

    #region ▸ 功能点：ChangeTo（切换状态）
    /// ▸ 功能点：ChangeTo（状态切换）
    ///   是什么：退出当前状态（Exit），把目标状态设为当前并进入（Enter）。
    ///   进入条件：状态类在 Update 里判断"条件满足、该换状态了"，通过 PlayerBehaviour.SwitchState 请求。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：Exit/Enter 是状态类的方法，内部驱动 Movement/Animation/Facing 等子模块。
    ///   在本模块中的作用：切换协议中心——保证"先进 Exit 再进 Enter"，状态过渡永远不会交叉。
    public void ChangeTo<T>() where T : PlayerState
    {
        if (Current != null && Current.GetType() == typeof(T))
        {
            return; // 已在同状态：不重复进（避免 Enter 被重复触发）
        }

        if (Current != null)
        {
            Current.Exit();
        }
        Current = states[typeof(T)];
        if (Current != null)
        {
            Current.Enter();
        }
    }
    #endregion

    #region ▸ 功能点：Update（驱动当前状态）
    /// ▸ 功能点：Update（每帧驱动）
    ///   是什么：把每帧跳转交给当前状态类（让状态自己判断"该做什么、要不要换状态"）。
    ///   进入条件：PlayerBehaviour.Update 调用（每帧一次）。
    ///   退出条件：无（常驻）。
    ///   与其他模块的互动：实际工作由当前状态的 Update 完成，本机只做转发。
    ///   在本模块中的作用：唯一的心跳入口——状态机生命周期的驱动点。
    public void Update()
    {
        if (Current != null)
        {
            Current.Update();
        }
    }
    #endregion

    #region ▸ 功能点：NotifyMoveTransitionFinished（转发动画事件）
    /// ▸ 功能点：NotifyMoveTransitionFinished（转发"过渡动画播完"事件）
    ///   是什么：把动画层的事件转发给当前状态处理（只有过渡状态会响应）。
    ///   进入条件：动画事件回调（clip 末尾帧触发）→ PlayerAnimation → PlayerBehaviour → 本方法。
    ///   退出条件：一次性转发。
    ///   与其他模块的互动：源为 PlayerAnimation 的动画事件；消费方为当前状态的 OnMoveTransitionFinished。
    ///   在本模块中的作用：事件驱动的状态切换通道——"动画播完"信号进状态机只有这一个口。
    public void NotifyMoveTransitionFinished()
    {
        if (Current != null)
        {
            Current.OnMoveTransitionFinished();
        }
    }
    #endregion
}
