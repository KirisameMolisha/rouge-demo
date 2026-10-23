/// <summary>
/// ▸ 点态：PlayerAttackState（攻击段——把当前这一段的动作打完，并接收"下一段"的预输入）
///   是什么：攻击族唯一的点态。进入时把"现在是第几段"上报给动画层；本段播放期间做两件事——
///           ①在**伤害判定窗口**内做命中判定（打到了谁、掉多少血，交给 AttackHitbox）；
///           ②在**预输入窗口**内把玩家点的"下一段请求"记下来；本段播完的瞬间执行这个请求。
///   负责：锁定移动与朝向、驱动动画层播第 N 段、驱动命中判定、记录预输入、段末一次性决定去向。
///   不负责：判定范围与伤害数值（属攻击判定模块 AttackHitbox）、动画帧数本身（在动画层）。
///   转移关系：任意可移动状态 --(点击)--> 本状态
///                                       ├─(段末·有预输入且还有下一段)--> 留在本状态播下一段
///                                       │                              （动画 attackN → attack(N+1) 直接对接）
///                                       └─(段末·无预输入 / 已是第 3 段)--> PlayerIdleState
///   三层定位：连携根态 → Attack 基态 → Attack 攻击段点态（本类）。
///
///   ⚠️ 为什么攻击族只有"攻击段"一个点态（2026-09-13 改为预输入方案后）：
///     预输入方案下，**段末那一刻就是唯一的决策点**——有预输入就接、没有就回待机，中间不需要"等待状态"。
///     原先的 `PlayerBreakAttackState`（接续窗口）是为"段末之后还得停着等玩家点"而设的，
///     那种做法会让角色停在攻击末帧等窗口，视觉上就是"卡一下"；改用预输入后它没有存在必要，已删除。
/// </summary>
public class PlayerAttackState : PlayerAttackStateBase
{
    public PlayerAttackState(PlayerBehaviour player) : base(player) { }

    /// <summary>预输入标记：本段播放期间、在窗口内点过"下一段"，等本段播完就执行。</summary>
    private bool nextComboQueued;

    #region ▸ 功能点：Enter（起手本段攻击）
    /// ▸ 功能点：Enter（起手本段攻击）
    ///   是什么：①锁定移动与朝向（攻击期间站定、方向冻结）；②清掉上一段留下的预输入标记；
    ///           ③清空"本次挥砍已命中名单"（去重的起点）；④把当前连段号写进动画参数 attackCombo，
    ///           动画层据此播放对应的 ComboAtk 片段。
    ///   进入条件：可移动状态检测到点击（起手第一段）。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：LockMovement()（本基态）；owner.Hitbox.BeginSwing()（攻击判定模块）；
    ///                     owner.Animation.SetAttackCombo(owner.Attack.ComboIndex)。
    ///   在本模块中的作用：攻击画面的起点——"播哪一段"由数据（ComboIndex）决定，动画层只照着播。
    public override void Enter()
    {
        LockMovement();
        nextComboQueued = false;
        owner.Hitbox.BeginSwing(); // 新一次挥砍：清空命中名单，否则第二刀的同一目标会被当成"已经打过"
        owner.Animation.SetAttackCombo(owner.Attack.ComboIndex);
    }
    #endregion

    #region ▸ 功能点：Update（本段播放 + 预输入窗口）
    /// ▸ 功能点：Update（本段播放 + 预输入窗口）
    ///   是什么：本段播放期间**不响应任何操作**（这正是"点击一次自动打完一段"的代码含义），
    ///           只做两件事：
    ///           ①**命中判定**——交给 AttackHitbox；它自己判断"本帧在不在伤害判定窗口内"，
    ///             窗口外一帧都不查物理，所以这里每帧调用一次不等于每帧做查询；
    ///           ②**预输入窗口**——当动画播过 `comboWindowStartRatio` 之后，把玩家的点击**记下来**（不立即执行）。
    ///   进入条件：本状态是当前状态时每帧执行。
    ///   退出条件：段末事件到达并切走后不再执行。
    ///   与其他模块的互动：owner.Hitbox.Detect(段号, 朝向)（攻击判定）；
    ///                     读 owner.Attack.AttackPressed / WindowStartRatio；
    ///                     读 owner.Animation.GetAttackSegmentProgress(段号)（当前段播放进度 0~1）。
    ///   在本模块中的作用：①把"这一刀打中了谁"接到动画节拍上（判定帧由动画片段决定）；
    ///                     ②预输入窗口的落点——**只有窗口内的点击才会被记下**，点太早不会被记住。
    ///
    ///   为什么"先判点击、再查进度"：`AttackPressed` 只在按下的那一帧为真，
    ///   所以"查动画进度"每段只发生寥寥几次，不会给每帧增加开销。
    public override void Update()
    {
        // 命中判定：窗口内每帧一次，以玩家为原点、朝向为基准（窗口判断在 AttackHitbox 内部完成）
        owner.Hitbox.Detect(owner.Attack.ComboIndex, owner.Facing.FacingSign);

        if (nextComboQueued)
        {
            return; // 已经记下了：本段剩下的时间不再重复处理
        }
        if (!owner.Attack.AttackPressed)
        {
            return; // 本帧没点击 → 连进度都不用查
        }

        float progress = owner.Animation.GetAttackSegmentProgress(owner.Attack.ComboIndex);
        if (progress >= 0f && progress >= owner.Attack.WindowStartRatio)
        {
            nextComboQueued = true; // 窗口内点击 → 记下"要下一段"，等本段播完执行
        }
    }
    #endregion

    #region ▸ 功能点：OnMoveTransitionFinished（本段播完——唯一的决策点）
    /// ▸ 功能点：OnMoveTransitionFinished（本段攻击播完）
    ///   是什么：本段片段播完（clip 末帧事件）的瞬间做一次判断——
    ///           ① 有预输入、且还有下一段 → 连段 +1，把新段号写给动画层，**留在本状态继续播**；
    ///           ② 其他情况（没预输入 / 已是第 3 段）→ 通知动画层离开攻击、连段归零、回待机。
    ///   进入条件：ComboAtk-N 片段末帧的动画事件触发（与 toWalk/breakWalk 同一套机制）。
    ///   退出条件：一次性回调。
    ///   与其他模块的互动：owner.Attack.AdvanceCombo() / CanAdvance / ResetCombo；
    ///                     owner.Animation.SetAttackCombo(...)；owner.SwitchState<PlayerIdleState>()。
    ///   在本模块中的作用：把"这一段打完了"的节拍完全交给动画本身（以后改帧数也不会错位），
    ///                     并在此一次性决定去向——所以**段与段之间直接对接，中间不经过 Idle，没有停顿**。
    public override void OnMoveTransitionFinished()
    {
        if (nextComboQueued && owner.Attack.CanAdvance)
        {
            owner.Attack.AdvanceCombo();
            nextComboQueued = false;
            owner.Hitbox.BeginSwing(); // 新的一段 = 新的一次挥砍：清空命中名单（每段各能打中一次）
            // 只换段号、不切逻辑状态 → 动画层从 attackN 直接切到 attack(N+1)，不插入 Idle
            owner.Animation.SetAttackCombo(owner.Attack.ComboIndex);
            return;
        }

        // 收招：通知动画层离开攻击（动画回 Idle），连段归零，回待机
        owner.Animation.SetAttackCombo(0);
        owner.Attack.ResetCombo();
        owner.SwitchState<PlayerIdleState>();
    }
    #endregion

    #region ▸ 功能点：Exit（离开攻击段）
    /// ▸ 功能点：Exit（离开攻击段）
    ///   是什么：解锁朝向输入——离开攻击就恢复转向能力；并通知判定模块"这次挥砍结束了"
    ///           （只影响 Scene 视图可视化的显示，不影响判定本身）。
    ///           注意：段与段之间的推进是**留在本状态内**完成的（不切状态），所以不会触发 Exit/Enter，
    ///           朝向锁与移动锁自然保持到整段连招结束。
    public override void Exit()
    {
        UnlockFacing();
        owner.Hitbox.EndSwing();
    }
    #endregion
}
