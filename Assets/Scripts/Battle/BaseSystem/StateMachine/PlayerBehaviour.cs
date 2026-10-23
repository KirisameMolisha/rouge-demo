using UnityEngine;

/// <summary>
/// ▸ 模块：PlayerBehaviour（玩家宿主组件 / 组合根）
///   是什么：挂在玩家的总入口。它负责把四个子模块（移动/朝向/动画/攻击）装配到一起，并持有状态机每帧驱动。
///          同时它**继承 Entity**——玩家也是一个战斗实体（有血量、能被打、血空了会死），
///          这部分能力来自基类（Battle/Combat/Entity.cs）；本文件不重复实现，也不掺任何玩法规则。
///   管什么：模块装配（找齐组件）、状态机登记与驱动；以及 A1 的受击/死亡表现钩子转接
///           （挨打 → 闪色 + 开始无敌提示 + 切受击硬直；死亡 → 失败日志 + 变暗 + 切死亡态）。
///   不管什么：移动规则（MoveControl / 状态类）、朝向规则（FacingControl）、动画同步（AnimControl）、
///             血量与受击结算（由基类 Entity 负责）。
///   依赖组件（必须与它同挂在一个物体上）：PlayerMovement、PlayerFacing、PlayerAnimation、PlayerAttack、
///             Rigidbody2D、Animator、SpriteRenderer。
///   目录归属：Battle 场景 → BaseSystem 基础系统 → StateMachine 状态机模块（本文件是模块宿主）。
///   扩展方式：新增状态 = 写一个状态类 + 在【状态登记区】加一行 Register。
///   走族抽象层：ToWalk/Walk/BreakWalk 三个状态都从属 PlayerWalkStateBase（见 States/Walk/）。
/// </summary>
[DisallowMultipleComponent]
public class PlayerBehaviour : Entity
{
    #region ▸ 策划调参区（数值全部可在这里调）
    [Header("★★策划调参★★：受击硬直")]
    [Tooltip("受击硬直时长（秒）：被打中后失去控制的时长。初版与受击动画时长一致（约 1 秒），待验收调")]
    [SerializeField] private float hurtStunDuration = 1f;
    #endregion

    #region ▸ 子模块公开访问口（状态类通过 owner.Movement 等访问）
    /// <summary>移动模块：状态类用 MoveTo/Stop 下达移动指令，读 HasMoveInput 判断按键</summary>
    public PlayerMovement Movement { get; private set; }
    /// <summary>朝向模块：状态类读 FacingSign（未来攻击判定用），不负责改朝向</summary>
    public PlayerFacing Facing { get; private set; }
    /// <summary>动画模块：状态类用 SetMoving 上报移动/静止，用 IsCurrentClipFinished 查过渡动画播完</summary>
    public PlayerAnimation Animation { get; private set; }
    /// <summary>攻击模块：状态类读 AttackPressed（点击）与 ComboIndex（连到第几段），写连段推进/归零</summary>
    public PlayerAttack Attack { get; private set; }

    /// <summary>攻击判定模块：攻击状态在"伤害判定窗口"内调用它做一次"这一刀打到了谁"的查询与结算</summary>
    public AttackHitbox Hitbox { get; private set; }

    /// <summary>受击反馈模块：逻辑层用它播"受击闪色 / 无敌闪烁 / 死亡变暗"（共用组件，玩家与敌人共享）</summary>
    public HurtFeedback Feedback { get; private set; }

    /// <summary>受击硬直时长（供 PlayerHurtState 读取；数值在 Inspector 调）</summary>
    public float HurtStunDuration { get { return hurtStunDuration; } }

    /// <summary>
    /// 当前状态的【根态】（运转状况分类，见 PlayerStateRoot）——供战斗系统/调试查询"角色现在处于哪种运转状况"。
    /// 装配前（Awake 未跑）按自由根态返回。
    /// </summary>
    public PlayerStateRoot CurrentRoot => fsm != null ? fsm.CurrentRoot : PlayerStateRoot.Free;
    #endregion

    #region ▸ 模块初始化（装配）
    private PlayerStateMachine fsm; // 逻辑状态机：当前在 Idle / 走族 / 以后更多状态族

    protected override void Awake()
    {
        base.Awake(); // ← 先让 Entity 基类把血量填满（漏了这行：玩家血量会一直是 0、一碰就"死"）

        // 装配：四个子模块都在本物体上，自动找齐（缺失会报空引用，属配置错误）
        Movement = GetComponent<PlayerMovement>();
        Facing = GetComponent<PlayerFacing>();
        Animation = GetComponent<PlayerAnimation>();
        Attack = GetComponent<PlayerAttack>();
        Hitbox = GetComponent<AttackHitbox>();
        Feedback = GetComponent<HurtFeedback>();

        // 状态机登记：写一个状态类，在下面登记一行，ChangeTo<T>() 就能用它
        fsm = new PlayerStateMachine();
        #region 状态登记区（新增状态在这里加一行，如 fsm.Register(new PlayerAttackState(this));）
        fsm.Register(new PlayerIdleState(this));
        fsm.Register(new PlayerToWalkState(this));
        fsm.Register(new PlayerWalkState(this));
        fsm.Register(new PlayerBreakWalkState(this));
        fsm.Register(new PlayerToRunState(this));
        fsm.Register(new PlayerRunState(this));
        fsm.Register(new PlayerBreakRunState(this));
        // 攻击族（连携根态·特殊形式：点击起手 + 自动打完一段 + 段内后段预输入接续）
        fsm.Register(new PlayerAttackState(this));
        // 受击族（A1：受击打断——中断当前动作、锁操作、播受击动画，硬直结束回待机）
        fsm.Register(new PlayerHurtState(this));
        // 死亡态（A1：终态——禁止一切操作；重开流程属 U4）
        fsm.Register(new PlayerDeadState(this));
        #endregion

        fsm.ChangeTo<PlayerIdleState>(); // 出生状态：站定

        // 动画事件桥：过渡动画（toWalk/breakWalk）最后一帧的事件 → 转发给状态机
        //（事件链：Animator 事件 → PlayerAnimation.OnMoveTransitionFinished → 本桥 → fsm → 当前状态）
        Animation.BindTransitionFinishedCallback(new System.Action(fsm.NotifyMoveTransitionFinished));
    }
    #endregion

    #region ▸ 功能点：状态机每帧驱动
    /// ▸ 功能点：状态机驱动（每帧执行）
    ///   是什么：把当前状态类的 Update 交给状态机执行（当前状态判断"该干什么、要不要换状态"）。
    ///   进入条件：物体启用即每帧执行。
    ///   退出条件：无（常驻）。
    ///   与其他模块的互动：这里是总调度——所有模块的动作都源于状态机的指令。
    ///   在本模块中的作用：唯一驱动点，让"行为逻辑"与 Unity 生命周期衔接。
    private void Update()
    {
        // ⚠️ 顺序固定、且由本组合根**显式**驱动（R2a 修复，2026-09-23）：
        //    ① Facing.Tick()      —— 先读输入、更新 FacingSign（含 flipX）
        //    ② SyncFacing(...)    —— 再把**本帧最新**朝向写给动画层
        //    ③ fsm.Update()       —— 最后驱动状态机（可能切状态）
        //    为什么不能靠 Unity 隐式 Update 顺序：Unity 按组件顺序调用，
        //    实测 PlayerBehaviour 排在 PlayerFacing 之前 → ②会读到**上一帧的旧朝向**
        //    → facingDir 滞后一帧 → 反向起跑时"先朝左闪一下"（用户报的 R2a）。
        Facing.Tick();                            // ① 朝向输入（唯一决策入口）
        Animation.SyncFacing(Facing.FacingSign);  // ② 同帧一致：用本帧最新朝向驱动动画层
        fsm.Update();                             // ③ 状态机
    }
    #endregion

    #region ▸ 受击与死亡表现（覆写 Entity 的表现钩子 —— A1）
    /// ▸ 功能点：OnDamaged（玩家受击 —— 闪色 + 无敌提示 + 受击打断）
    ///   是什么：扣血成功后一次做三件事——① 闪一下受击色；② 按无敌时长启动闪烁提示；
    ///           ③ 切进受击硬直状态（中断当前动作：走、跑、攻击都会被打断）。
    ///   进入条件：基类 TakeDamage 成功扣血后调用（验收键 H / 将来敌人的接触伤害都走这里）。
    ///   退出条件：一次性回调（表现由 HurtFeedback 协程结束；硬直由状态自行计时退出）。
    ///   与其他模块的互动：HurtFeedback（表现）、状态机（打断）；无敌窗已在基类扣血时开启。
    ///   在本模块中的作用：把"挨打"的三种后果接在一起——A1 玩家受击的落点。
    protected override void OnDamaged(int amount)
    {
        Debug.Log("[玩家] 受到 " + amount + " 点伤害，剩余 HP " + CurrentHp + "/" + MaxHp);

        if (Feedback != null)
        {
            Feedback.PlayHurtFlash();                         // ①受击闪色
            Feedback.PlayInvincibleBlink(InvincibleDuration); // ②无敌提示（免疫期间一直闪）
        }
        SwitchState<PlayerHurtState>();                       // ③受击打断（用户 2026-09-18 拍板）
    }

    /// ▸ 功能点：OnDied（玩家死亡 —— 失败信号 + 反馈清理 + 死亡态）
    ///   是什么：血量归零（或将来"污染满"判定）时：打一条"本局失败"日志（占位，流程属 U4）→
    ///           清掉受击反馈（闪色 / 闪烁，避免"尸体还在闪"）→ 切进死亡态（禁止一切操作）。
    ///           死亡表现＝播放死亡动画（Joanna-death），由死亡态触发。
    ///   进入条件：基类 Kill 判定死亡后调用（血量路径；污染路径接口已留）。
    ///   退出条件：一次性回调。
    ///   与其他模块的互动：U4 将来把这条日志换成真正的"一局失败"信号；HurtFeedback 清效果；状态机切终态。
    ///   在本模块中的作用：A1 的玩家死亡落点——死因可区分（读 LastDeathCause），清理与状态一次到位。
    protected override void OnDied()
    {
        Debug.Log("[本局失败] " + name + " 死亡（原因：" + LastDeathCause + "）");

        if (Feedback != null)
        {
            Feedback.ResetNow(); // 清掉闪色 / 闪烁（死亡表现改由死亡动画承担，见 PlayerDeadState）
        }
        SwitchState<PlayerDeadState>();
    }
    #endregion

    #region ▸ 功能点：SwitchState（状态切换入口）
    /// ▸ 功能点：SwitchState（状态类用来请求切换）
    ///   是什么：在状态登记区中寻找对应类型、执行"退出旧状态 → 进入新状态"。
    ///   进入条件：状态类在 Update 里判定"该换状态了"时调用。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：Enter/Exit 由具体状态类实现，内部会调用 Movement/Animation/Facing。
    ///   在本模块中的作用：状态切换的唯一通道——换状态逻辑集中处理，避免状态类之间互相拉扯。
    public void SwitchState<T>() where T : PlayerState
    {
        fsm.ChangeTo<T>();
    }
    #endregion
}
