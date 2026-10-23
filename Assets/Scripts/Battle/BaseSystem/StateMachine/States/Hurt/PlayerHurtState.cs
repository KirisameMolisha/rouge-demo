using UnityEngine;

/// <summary>
/// ▸ 状态：PlayerHurtState（受击硬直 —— 被打中后"短时间失去控制"的那一段）
///   是什么：玩家被打中时被强制切入的状态——中断当前动作（走 / 跑 / 攻击都会被打断）、
///           播放受击动画、锁住操作，硬直时长走完自动回待机。
///   为什么要有它（用户 2026-09-18 拍板"受击要打断动作"）：
///           "攻击不可取消"是本项目的手感规则，但**受击是它唯一的例外**——会被打断，"挨打"才有重量。
///   负责：打断旧动作、锁操作、播受击动画、计时退出。
///   不负责：扣血 / 无敌 / 闪烁 / 死亡（Entity 与 HurtFeedback 负责）；受击动画的帧内容（动画器负责）。
///   转移关系：任意状态 --(被击中)--> 本状态 --(硬直时长走完)--> PlayerIdleState。
///   三层定位：自由根态 → Hurt 族（本类为族内唯一状态）。
///   ⚠️ 根态归属说明：按任务单口径"新增状态 Root 归 Free"（现为分类标记、运行期不拦截）；
///      严格说受击是"触发后自动运行到底"，更接近技能根态的运转方式——是否调整根态语义属 B4 议题，本期不动。
/// </summary>
public class PlayerHurtState : PlayerState
{
    public PlayerHurtState(PlayerBehaviour player) : base(player) { }

    private float stunEndTime; // 硬直结束时刻（Time.time 口径）

    #region ▸ 根态归属（三层抽象的第一层）
    /// <summary>根态归属：自由根态（按任务单口径；分类标记，运行期不拦截）</summary>
    public override PlayerStateRoot Root { get { return PlayerStateRoot.Free; } }
    #endregion

    #region ▸ 功能点：Enter（进入硬直：打断 + 锁操作 + 播受击动画）
    /// ▸ 功能点：Enter（进入硬直）
    ///   是什么：①停移动、把动画层从"攻击段"等中间状态里拉出来；②锁朝向输入（硬直期间不接受任何操作）；
    ///           ③触发受击动画；④记下硬直结束时刻。
    ///   进入条件：PlayerBehaviour.OnDamaged（扣血成功后切进来）——被打中一律走这里。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：Movement / Animation / Facing / Attack 各自收口；硬直时长在宿主（Joanna）的 Inspector 上调。
    ///   在本模块中的作用：**"受击打断"的落点**——进这里就等于把玩家当前在做的动作全部中断。
    public override void Enter()
    {
        owner.Movement.Stop();                                      // 停速度（即时响应）
        owner.Animation.SetMoving(false, owner.Movement.MoveSpeed); // 动画层：不是移动态
        owner.Animation.SetRunning(false);
        owner.Animation.SetAttackCombo(0);                          // 若被打断的是攻击：先把动画层拉出攻击段
        owner.Attack.ResetCombo();                                  // 连段归零（下一刀从第一段起）
        owner.Facing.SetMirrorEnabled(true);
        owner.Facing.SetFacingInputEnabled(false);                  // 锁朝向输入（硬直期间禁止一切操作）
        owner.Animation.SetHurt();                                  // 播受击动画（动画器的"受击"状态）
        stunEndTime = Time.time + owner.HurtStunDuration;           // 记下硬直结束时刻
    }
    #endregion

    #region ▸ 功能点：Update（硬直计时）
    /// ▸ 功能点：Update（等硬直走完）
    ///   是什么：时间一到就切回待机——硬直时长是"手感旋钮"（在 Joanna 的 PlayerBehaviour 上调，初版 1 秒）。
    ///   进入条件：本状态是当前状态时每帧执行。
    ///   退出条件：切到 PlayerIdleState 后不再执行。
    ///   与其他模块的互动：owner.SwitchState<PlayerIdleState>()（恢复操作）。
    ///   在本模块中的作用：唯一的出口——受击期间不看任何输入。
    public override void Update()
    {
        if (Time.time >= stunEndTime)
        {
            owner.SwitchState<PlayerIdleState>();
        }
    }
    #endregion

    #region ▸ 功能点：Exit（退出硬直：恢复操作）
    /// ▸ 功能点：Exit（退出硬直）
    ///   是什么：恢复朝向输入的响应——"硬直结束 = 重新能操作"。
    ///   进入条件：切到 Idle（或任何其他状态）前。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：owner.Facing.SetFacingInputEnabled(true)。
    ///   在本模块中的作用：把 Enter 里锁上的东西还回去，保证操作权不会丢失。
    public override void Exit()
    {
        owner.Facing.SetFacingInputEnabled(true);
    }
    #endregion
}
