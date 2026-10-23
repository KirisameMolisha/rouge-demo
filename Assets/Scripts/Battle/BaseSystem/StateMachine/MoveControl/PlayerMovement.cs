using UnityEngine;

/// <summary>
/// ▸ 模块：PlayerMovement（玩家移动模块）
///   是什么：读取 WASD/方向键输入，维护"当前移动方向"，并按状态层的指令把角色移动速度交给物理引擎。
///   管什么：只负责"怎么动"（输入读取 + 速度应用）。
///   不管什么：朝向（PlayerFacing）、动画（PlayerAnimation）、状态决策（PlayerBehaviour 的状态机）。
///   依赖组件：Rigidbody2D（本物体上，物理移动必须）。
///   策划调参：移动速度 [moveSpeed]。
/// </summary>
[DisallowMultipleComponent]
public class PlayerMovement : MonoBehaviour
{
    #region ▸ 策划调参区（数值全部可在这里调）
    [Header("★★策划调参★★：移动")]
    [Tooltip("走路速度（世界单位/秒），调大走快、调小走慢")]
    [SerializeField] private float moveSpeed = 4f;

    [Tooltip("跑步速度（世界单位/秒），一般比走路快 1.5~2 倍")]
    [SerializeField] private float runSpeed = 7f;

    [Tooltip("输入死区：忽略小于该值的输入（防手柄/键盘抖动）；正常键盘取 0.01 即可")]
    [SerializeField] private float inputDeadZone = 0.01f;

    [Header("★★策划调参★★：跑步触发键")]
    [Tooltip("按住该键 + 移动键 = 跑步（默认 Shift；键盘右 Shift 也视为生效）")]
    [SerializeField] private KeyCode runKey = KeyCode.LeftShift;

    [Tooltip("刹车缓冲（秒）：松开移动键后等这么久才算真的停车——防换向瞬间（松D按A的空隙）误触发刹车")]
    [SerializeField] private float stopBuffer = 0.08f;

    /// <summary>停车缓冲时间（供跑步状态用：换向瞬间容忍无输入帧）</summary>
    public float StopBuffer => stopBuffer;
    #endregion

    #region ▸ 核心数据（对外的只读数据）
    /// <summary>当前移动方向（已归一化；无按键时为 (0,0)）</summary>
    public Vector2 CurrentMoveDir { get; private set; }
    /// <summary>有没有移动按键被按着（True=有）</summary>
    public bool HasMoveInput => CurrentMoveDir.sqrMagnitude > inputDeadZone * inputDeadZone;
    /// <summary>走路速度（供其他模块读取）</summary>
    public float MoveSpeed => moveSpeed;
    /// <summary>跑步速度（供其他模块读取）</summary>
    public float RunSpeed => runSpeed;
    /// <summary>跑步键是否按着（Shift；状态层用它决定"走路还是跑步"）</summary>
    public bool IsRunHeld => Input.GetKey(runKey) || Input.GetKey(KeyCode.RightShift) || Input.GetKey(KeyCode.LeftShift);
    #endregion

    #region ▸ 模块初始化
    private Rigidbody2D rb;
    private Vector2 pendingVelocity; // 状态层下达的"目标速度"，物理帧再应用

    private void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
    }
    #endregion

    #region ▸ 功能点：读取移动输入
    /// ▸ 功能点：读取移动输入（每帧执行）
    ///   是什么：读老输入系统的 Horizontal/Vertical 轴（WASD 与方向键都算），合成八向移动方向。
    ///   进入条件：本物体存在即每帧执行。
    ///   退出条件：无（常驻更新）。
    ///   与其他模块的互动：只更新自身数据 CurrentMoveDir/HasMoveInput，不直接调用别人；
    ///                    但 PlayerFacing 会读同一输入源的横向分量，两者数据天然一致。
    ///   在本模块中的作用：源数据入口——所有移动相关的判断（状态切换、走路方向）都以这里为事实来源。
    private void Update()
    {
        // 轴输入：Horizontal=A/D/←/→，Vertical=W/S/↑/↓（值为 -1/0/1）
        Vector2 dir = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));

        // 归一化：斜向输入(a+w)的长度是 √2 倍，必须拉回 1，否则斜走比直走快 40%
        // 只拉"大于 1"的情况，单方向输入保持原样
        if (dir.sqrMagnitude > 1f)
        {
            dir = dir.normalized;
        }
        CurrentMoveDir = dir;
    }
    #endregion

    #region ▸ 功能点：下达移动速度（状态层调用）
    /// ▸ 功能点：MoveTo（下令"朝某方向行走"）
    ///   是什么：把行走速度写入待执行队列，物理帧应用；不改变 CurrentMoveDir（那由输入决定）。
    ///   进入条件：处于 Walk 状态时每帧被状态层调用一次。
    ///   退出条件：被 Stop() 或下一次 MoveTo() 覆盖。
    ///   与其他模块的互动：调用方是状态类（PlayerWalkState），它负责判断"什么时候该走"。
    ///   在本模块中的作用：行为执行口——速度怎么算（方向×速度）在这里，策划只改一个数值。
    public void MoveTo(Vector2 direction)
    {
        pendingVelocity = direction * moveSpeed;
    }

    /// ▸ 功能点：RunTo（下令"朝某方向奔跑"）
    ///   是什么：把跑步速度写入待执行队列，物理帧应用（与 MoveTo 同构，仅速度档不同）。
    ///   进入条件：处于 Run 族状态（PlayerRunState）时每帧被调用一次。
    ///   退出条件：被 Stop() 或下一次 MoveTo()/RunTo() 覆盖。
    ///   与其他模块的互动：调用方是跑步状态类；它负责判断什么时候该保持跑步。
    ///   在本模块中的作用：跑速指令口——走路/跑步的速度差在此隔离，策划各调各的。
    public void RunTo(Vector2 direction)
    {
        pendingVelocity = direction * runSpeed;
    }

    /// ▸ 功能点：Stop（下令"停住"）
    ///   是什么：速度清零，角色立即停在原地。
    ///   进入条件：进入 Idle 状态（或任何不移动的行为）时调用。
    ///   退出条件：被下一次 MoveTo() 覆盖。
    ///   与其他模块的互动：由状态类调用；调用后动画模块会同步把人"刹住"的过渡交给动画状态机处理。
    ///   在本模块中的作用：速度指令的另一半——快速响应停止，避免惯性滑行（俯视动作规范：即时响应）。
    public void Stop()
    {
        pendingVelocity = Vector2.zero;
    }
    #endregion

    #region ▸ 功能点：应用速度到物理引擎
    /// ▸ 功能点：应用速度（物理帧执行）
    ///   是什么：把待执行速度写入 Rigidbody2D.velocity，让物理系统负责位置推进。
    ///   进入条件：物体启用即每物理帧执行。
    ///   退出条件：无（常驻）。
    ///   与其他模块的互动：只吃 pendingVelocity（MoveTo/Stop 写入），不碰其他模块。
    ///   在本模块中的作用：物理落地点——在 FixedUpdate 设速度，碰撞检测/移动节奏才稳定。
    private void FixedUpdate()
    {
        rb.velocity = pendingVelocity;
    }
    #endregion
}
