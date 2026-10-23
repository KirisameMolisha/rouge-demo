using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ▸ 模块：PlayerAnimation（动画同步模块）
///   是什么：把"逻辑层说现在是移动还是静止"翻译成动画状态机的参数，并提供"过渡动画播完"的查询。
///   管什么：写动画参数（moveSpeed）、查询当前动画是否播完；动画切换的细节由 Animator 状态机负责。
///   不管什么：输入、移动、朝向（都归各自模块）。
///   依赖组件：Animator（本物体上，挂 Player.controller 状态机）。
///   对应动画状态机：Idle→ToWalk→Walk→BreakWalk；ToWalk/BreakWalk 是一次性过渡动作（播完即切），
///                  Walk/Idle 循环——本模块只需给 0/速度值与"播完"信号，过渡自动衔接。
///                  普通攻击：给段号（attackCombo 1/2/3）→ 动画层选 attack1/2/3；并可查询本段播放进度，
///                  供状态层判断"是否已进入预输入窗口"。
///   目录归属：Battle 场景 → BaseSystem 基础系统 → StateMachine 状态机模块 → AnimControl 功能点。
/// </summary>
[DisallowMultipleComponent]
public class PlayerAnimation : MonoBehaviour
{
    #region ▸ 系统标定区（与 Animator 状态机对齐，一般不改）
    [Header("★★系统标定★★：动画参数")]
    [Tooltip("AnimatorController 里的速度参数名，两端必须一字不差（不一致动画不切换）")]
    [SerializeField] private string speedParamName = "moveSpeed";

    [Tooltip("速度死区：等于或小于 0 一律算静止（防极小值抖动）")]
    [SerializeField] private float speedDeadZone = 0.01f;

    [Header("★★系统标定★★：普通攻击片段（顺序 = 连段号 1/2/3）")]
    [Tooltip("用于判断'当前这一段的播放进度'——预输入窗口靠它定位。必须按 1→2→3 段顺序排列，两端一字不差")]
    [SerializeField] private AnimationClip[] attackClips = new AnimationClip[3];
    #endregion

    #region ▸ 模块初始化
    private Animator animator;
    private int speedParamHash; // 参数哈希：运行时字符串转哈希更快，避免每帧字符串查找
    private int runningParamHash; // 跑步档位（0=走路 1=跑步）
    private int facingDirHash; // 朝向方向（+1 右 / -1 左），跑步动画选路用
    private int attackComboHash; // 普通攻击段号（0=非攻击 / 1/2/3=正在播第几段）
    private int hurtParamHash;   // 受击触发器（A1：受击硬直时触发一次受击动画）
    private int deathParamHash;  // 死亡触发器（进入死亡态时触发一次死亡动画）
    private readonly List<AnimatorClipInfo> clipInfoBuffer = new List<AnimatorClipInfo>(); // 查当前片段用的缓存（复用以避免每帧分配）
    private System.Action transitionFinishedCallback; // 动画事件下游（由 PlayerBehaviour 绑定）
    private int turnLeftStateHash;   // 转身状态哈希（R2b 守卫用：判断"是否正在转身"）
    private int turnRightStateHash;
    private int lastFacing;          // 上一次真正推给动画层的朝向（R2b 守卫用：判断"是否在推反向"）

    private void Awake()
    {
        animator = GetComponent<Animator>();
        speedParamHash = Animator.StringToHash(speedParamName);
        runningParamHash = Animator.StringToHash("isRunning");
        facingDirHash = Animator.StringToHash("facingDir");
        turnLeftStateHash = Animator.StringToHash("turnLeft");    // R2b 守卫：转身状态识别
        turnRightStateHash = Animator.StringToHash("turnRight");
        attackComboHash = Animator.StringToHash("attackCombo");
        hurtParamHash = Animator.StringToHash("hurt");
        deathParamHash = Animator.StringToHash("death");

        // 配置自检：攻击片段没挂全 → 预输入窗口会永远打不开（表现为"点了也连不上"），提前报出来
        if (attackClips == null || attackClips.Length < 3 || attackClips[0] == null
            || attackClips[1] == null || attackClips[2] == null)
        {
            Debug.LogWarning("[PlayerAnimation] 攻击片段（attackClips）未配置完整，连招预输入窗口将无法开启。"
                             + "请在 Inspector 的『系统标定』区按 1→2→3 段顺序挂上 ComboAtk 片段。");
        }
    }
    #endregion

    #region ▸ 功能点：SetMoving（状态层上报移动/静止）
    /// ▸ 功能点：SetMoving（上报当前是否移动）
    ///   是什么：把"移动中/静止"翻译成动画参数值：移动中=速度值（播 Idle 转 ToWalk 再进 Walk），
    ///           静止=0（播 Walk 转 BreakWalk 再回 Idle）。
    ///   进入条件：走族各状态换状态时调用（进 ToWalk/Walk 传 true，进 BreakWalk/Idle 传 false）。
    ///   退出条件：下一次 SetMoving 覆盖。
    ///   与其他模块的互动：调用方是状态类（走族）；速度值取自 PlayerMovement.MoveSpeed。
    ///   在本模块中的作用：逻辑层↔动画层的唯一桥梁——逻辑只关心"动不动"，过渡动画交给 Animator 状态机。
    public void SetMoving(bool isMoving, float speed)
    {
        animator.SetFloat(speedParamHash, isMoving && speed > speedDeadZone ? speed : 0f);
    }

    /// ▸ 功能点：SetRunning（上报"走路/跑步"档位）
    ///   是什么：把"是否跑步"写进动画参数 isRunning（0=走路 1=跑步）——动画状态机靠它分岔走/跑两族。
    ///   进入条件：状态层换状态时调用（进 Run 族传 true；进 Idle/走族传 false）。
    ///   退出条件：下一次 SetRunning 覆盖。
    ///   与其他模块的互动：调用方是状态类；配合 PlayerMovement.IsRunHeld（按键来源）使用。
    ///   在本模块中的作用：走/跑分歧参数——动画状态机唯一的"跑步开关"。
    public void SetRunning(bool isRunning)
    {
        animator.SetInteger(runningParamHash, isRunning ? 1 : 0);
    }

    /// ▸ 功能点：SyncFacing（同步朝向给动画状态机）
    ///   是什么：把当前朝向（+1 右/-1 左）写进 facingDir 参数——跑步动画按它选 runLeft/runRight 与 Turn 方向。
    ///   进入条件：宿主每帧调用（PlayerBehaviour.Update，在 Facing.Tick() 之后 → 同帧一致）。
    ///   退出条件：无（常驻每帧同步）。
    ///   与其他模块的互动：数据源 PlayerFacing.FacingSign。
    ///   在本模块中的作用：跑步"选路"的方向盘——动画状态机靠它决定左跑右跑与转身方向。
    ///
    ///   ⚠️ **转身守卫（R2b 修复，2026-09-23）—— 防止"快速 AD 转向卡死"**：
    ///       控制器里 `turnLeft` 的**唯一出口**要求 `facingDir < 0`，`turnRight` 要求 `facingDir > 0`
    ///       —— **出口条件与入口条件同符号**（用户定稿的控制器，不可改）。
    ///       于是"跑步中先按 A 进 turnLeft，转身没播完又按 D"会让 `facingDir` 变 +1
    ///       → `turnLeft` 的出口条件**永远不可能成立** → **永久卡死**
    ///       （实测 `normalizedTime` 一路涨到 78.457，即循环了 78 次）。
    ///       **本守卫**：动画器正处于 `turnLeft`/`turnRight` 时，**不推送反向的 facingDir**
    ///       （保持转身方向不变）→ 出口条件始终成立 → 必然出口；转身结束后下一帧自动推最新方向。
    ///       视觉取舍：快速 AD 表现为"转身→再转身"（承诺型动作，成熟做法），而不是卡死。
    public void SyncFacing(int facing)
    {
        // 转身期间锁住方向：让当前转身动画能正常走完并出口（否则出口条件永不成立 → 卡死）
        if (IsTurning() && facing != lastFacing)
        {
            return;
        }
        lastFacing = facing;
        animator.SetInteger(facingDirHash, facing);
    }

    /// ▸ 功能点：IsTurning（当前是否处于转身状态）
    ///   是什么：用 `AnimatorStateInfo.shortNameHash` 判定动画器当前是否在 `turnLeft` / `turnRight`。
    ///   为什么不用 `Animator.IsName()`：环境坑文档明确记载**子状态机里 IsName 单名会误判**，故不用。
    ///   `shortNameHash` 已实测可靠（逐帧验证：处于 turnLeft 时 `snh == StringToHash("turnLeft")`）。
    ///   进入条件：SyncFacing 每帧调用一次。
    ///   退出条件：只读查询。
    ///   与其他模块的互动：无（只读自身 Animator）。
    ///   在本模块中的作用：R2b 守卫的判据来源——"转身期间"才锁方向。
    private bool IsTurning()
    {
        if (animator == null)
        {
            return false;
        }
        int shortName = animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
        return shortName == turnLeftStateHash || shortName == turnRightStateHash;
    }

    /// ▸ 功能点：SetAttackCombo（上报"正在打第几段"）
    ///   是什么：把普通攻击的段号写进动画参数 attackCombo——0=不在攻击，1/2/3=正在播第 1/2/3 段。
    ///           动画状态机按这个值在 attack1/attack2/attack3 之间选片段。
    ///   进入条件：攻击状态类的 Enter（起手某一段）与收招结束（写 0 离开攻击）时调用。
    ///   退出条件：下一次 SetAttackCombo 覆盖。
    ///   与其他模块的互动：调用方是 States/Attack/ 的状态类；段号数据源 PlayerAttack.ComboIndex。
    ///   在本模块中的作用：普通攻击的"选段开关"——逻辑层只报段号，播哪条片子由动画状态机决定。
    public void SetAttackCombo(int combo)
    {
        animator.SetInteger(attackComboHash, combo);
    }

    /// ▸ 功能点：SetHurt（触发一次受击动画）
    ///   是什么：把"受击"写进动画参数（触发器）——动画状态机收到后播一次受击动作（Joanna-hurt）。
    ///   进入条件：进入受击硬直状态时由 PlayerHurtState 调用一次。
    ///   退出条件：一次性触发（动画器那边"播完自动退出"，逻辑侧不需要再清）。
    ///   与其他模块的互动：参数名"hurt"必须与动画器里新增的触发器一字不差（不一致 = 动画不播、静默失效）。
    ///   在本模块中的作用：A1"受击打断动作"的表现半截——逻辑切状态，这里让它播出来。
    public void SetHurt()
    {
        animator.SetTrigger(hurtParamHash);
    }

    /// ▸ 功能点：SetDeath（触发一次死亡动画）
    ///   是什么：把"死亡"写进动画参数（触发器）——动画状态机收到后播一次死亡动作（Joanna-death），
    ///           播完**定格在倒地帧**（不循环、没有出口）。
    ///   进入条件：进入死亡态时由 PlayerDeadState 调用一次。
    ///   退出条件：一次性触发（死亡是终态，不需要清）。
    ///   与其他模块的互动：参数名"death"必须与动画器里的触发器一字不差（不一致 = 动画不播、静默失效）。
    ///   在本模块中的作用：死亡表现（替换 A1 初版的"变暗"占位）。
    public void SetDeath()
    {
        animator.SetTrigger(deathParamHash);
    }

    /// ▸ 功能点：GetAttackSegmentProgress（查询"第 N 段攻击播到几成"）
    ///   是什么：返回当前播放进度 0~1；**如果此刻动画并不在播放该段**（例如刚发出指令、动画还在切换中），
    ///           返回 -1 表示"进度不可用"——调用方据此跳过本次判断，不会误读上一段/待机的进度。
    ///   进入条件：攻击段状态在"检测到点击的那一帧"调用（频次极低，几乎无开销）。
    ///   退出条件：无（只读查询）。
    ///   与其他模块的互动：调用方是 States/Attack/PlayerAttackState；比对依据是序列化的 attackClips。
    ///   在本模块中的作用：给"预输入窗口"提供定位依据——逻辑层因此不需要知道任何剪辑名字或帧数。
    public float GetAttackSegmentProgress(int comboIndex)
    {
        if (attackClips == null || comboIndex < 1 || comboIndex > attackClips.Length)
        {
            return -1f;
        }
        AnimationClip expected = attackClips[comboIndex - 1];
        if (expected == null)
        {
            return -1f;
        }

        // 用 List 重载查询（不产生每帧垃圾回收）；确认"当前播的就是这一段"再取进度
        clipInfoBuffer.Clear();
        animator.GetCurrentAnimatorClipInfo(0, clipInfoBuffer);
        if (clipInfoBuffer.Count == 0 || clipInfoBuffer[0].clip != expected)
        {
            return -1f; // 还没切到本段：进度不可用
        }

        float normalized = animator.GetCurrentAnimatorStateInfo(0).normalizedTime;
        if (normalized < 0f)
        {
            return 0f;
        }
        return normalized > 1f ? 1f : normalized;
    }

    /// ▸ 功能点：TryConvertFramesToProgress（把"第 X~Y 帧"换算成"动画进度区间"）
    ///   是什么：把策划填的"帧号"翻译成本段动画的"进度区间"（0~1）。
    ///   进入条件：攻击判定每帧判定前调用一次（AttackHitbox 用）。
    ///   退出条件：只读查询。
    ///   与其他模块的互动：数据源是本模块序列化的 attackClips（片段的时长与采样帧率）。
    ///   在本模块中的作用：**判定窗口为什么用帧当参数、却按进度判断**——
    ///                     帧号直观、策划好填；但动画一旦加速/变速，按帧数直接比较就会飘，
    ///                     换算成进度后"窗口落在动作的哪个位置"永远不变。
    ///   参数：
    ///     comboIndex  —— 第几段（1 起）
    ///     startFrame  —— 窗口起始帧（1 起，含）
    ///     endFrame    —— 窗口结束帧（1 起，含）
    ///     startProgress / endProgress —— 输出：窗口对应的进度区间（左闭右开）
    ///   返回值：换算成功为 true；片段没挂或帧区间无效为 false（调用方应当跳过本次判定）。
    ///
    ///   换算约定：**第 k 帧（1 起）显示在进度 [(k-1)/N, k/N) 区间里**（N = 片段总帧数）。
    ///   总帧数由"片段时长 × 采样帧率"算出，不写死数字——以后换长一点的攻击片段自动适配。
    public bool TryConvertFramesToProgress(int comboIndex, int startFrame, int endFrame,
                                           out float startProgress, out float endProgress)
    {
        startProgress = 0f;
        endProgress = 1f;

        AnimationClip clip = GetAttackClip(comboIndex);
        if (clip == null)
        {
            return false;
        }

        float totalFrames = clip.length * clip.frameRate;
        if (totalFrames <= 0f)
        {
            return false;
        }

        startProgress = Mathf.Clamp01((startFrame - 1) / totalFrames);
        endProgress = Mathf.Clamp01(endFrame / totalFrames);
        return endProgress > startProgress;
    }

    /// ▸ 功能点：GetAttackClip（取第 N 段对应的动画片段）
    ///   是什么：按段号（1 起）从标定表里取出片段；段号越界或没挂返回 null。
    ///   进入条件：本模块内部的查询方法调用（进度查询 / 帧换算）。
    ///   退出条件：只读查询。
    ///   在本模块中的作用：让"段号 ↔ 片段"的映射只在这一处定义，多处复用不重复判空。
    private AnimationClip GetAttackClip(int comboIndex)
    {
        if (attackClips == null || comboIndex < 1 || comboIndex > attackClips.Length)
        {
            return null;
        }
        return attackClips[comboIndex - 1];
    }
    #endregion

    #region ▸ 功能点：OnMoveTransitionFinished（动画事件回调——过渡动画播完）
    /// ▸ 功能点：OnMoveTransitionFinished（Unity 动画事件回调）
    ///   是什么：当当前播放的 clip 带有同名动画事件（toWalk/breakWalk 的最后一帧挂的事件）时，
    ///           Animator 在事件帧调用本方法——报告"过渡动画已完整播完"，并沿着委托上抛。
    ///   进入条件：clip 播放到事件帧（动画事件放最后一帧，即"播完瞬间"）。
    ///   退出条件：一次性回调（每个播放周期触发一次）。
    ///   与其他模块的互动：通过 BindTransitionFinishedCallback 注入的下游（PlayerBehaviour→状态机）接收；
    ///                    不关心谁听，只管如实转告——事件来源层的单向通知。
    ///   在本模块中的作用：动画完成信号的源头——让逻辑层的状态切换与"最后一帧"精确同步（零轮询、零估算）。
    private void OnMoveTransitionFinished()
    {
        if (transitionFinishedCallback != null)
        {
            transitionFinishedCallback.Invoke();
        }
    }

    /// ▸ 功能点：BindTransitionFinishedCallback（绑定播完通知的下游）
    ///   是什么：注册"当过渡动画播完"时的接收方（PlayerBehaviour 在 Awake 时注入状态机转发）。
    ///   进入条件：宿主 Awake 装配时。
    ///   退出条件：常驻绑定。
    ///   与其他模块的互动：由 PlayerBehaviour 调用；通知目标是 PlayerStateMachine.NotifyMoveTransitionFinished。
    ///   在本模块中的作用：把事件流接到状态机——保持本模块不知道状态机的存在（低耦合）。
    public void BindTransitionFinishedCallback(System.Action callback)
    {
        transitionFinishedCallback = callback;
    }
    #endregion
}
