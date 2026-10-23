/// <summary>
/// ▸ 基态：PlayerIdleStateBase（"待机"这一族的抽象层）
///   是什么：Idle 族（一个模块状态）的公共底座——唯一职责是声明本族属于【自由根态】。
///   管什么：根态归属（Free：进入/退出都不需要条件，切换自由）。
///   不管什么：待机的具体行为（在点态 PlayerIdleState 里写）。
///   点态：PlayerIdleState（待机）。
///   三层定位：自由根态 → Idle 基态（本类）→ Idle 点态（PlayerIdleState）。
///   结构说明：Idle 族目前只有 1 个点态，基态与点态的界线很薄；仍保留基态层，
///             是为了与 Walk 族 / Run 族（各自 3 个点态）结构一致——
///             将来 Idle 族扩展（如不同待机变体）时，公共行为直接加在本类，不必动点态。
/// </summary>
public abstract class PlayerIdleStateBase : PlayerState
{
    protected PlayerIdleStateBase(PlayerBehaviour player) : base(player) { }

    #region ▸ 根态归属（三层抽象的第一层）
    /// <summary>根态归属：自由根态——不需要持续输入维持，随时可切入、随时可切出</summary>
    public override PlayerStateRoot Root => PlayerStateRoot.Free;
    #endregion
}
