using UnityEngine;

/// <summary>
/// ▸ 模块：PlayerAttack（玩家攻击模块）
///   是什么：普通攻击的"输入 + 连段状态"集中地——读"攻击键是否刚按下"，并记住当前连到第几段。
///   管什么：攻击键点击（AttackPressed）、当前连段号（ComboIndex，1~3）、连段上限与接续窗口时长（策划调参）。
///   不管什么：状态怎么切（在 States/Attack/ 里）、动画怎么播（PlayerAnimation）、打没打中/掉多少血
///             （属"攻击判定"模块，本次不做）。
///   依赖组件：无（纯逻辑模块，不挂物理/渲染）。
///   目录归属：Battle 场景 → BaseSystem 基础系统 → StateMachine 状态机模块 → AttackControl 功能点。
///   扩展方式：若要加"重击/技能"，在此加各自的按键与状态，再在 States/Attack/ 下建对应状态族。
/// </summary>
[DisallowMultipleComponent]
public class PlayerAttack : MonoBehaviour
{
    #region ▸ 策划调参区（数值全部可在这里调）
    [Header("★★策划调参★★：普通攻击")]
    [Tooltip("攻击键（默认鼠标左键）。注意：点击还会顺带决定角色朝向，见 PlayerFacing")]
    [SerializeField] private KeyCode attackKey = KeyCode.Mouse0;

    [Tooltip("普通攻击最多连几段（现有素材 ComboAtk-1/2/3 共 3 段）")]
    [SerializeField] private int maxCombo = 3;

    [Range(0f, 1f)]
    [Tooltip("预输入窗口：本段动画播放进度超过这个比例后，点击才算数（会被记住，段一播完立刻接下一段）。" +
             "调小=窗口更早开、连招更宽松；调大=要求点得更晚")]
    [SerializeField] private float comboWindowStartRatio = 0.5f;
    #endregion

    #region ▸ 核心数据（对外的只读数据）
    /// <summary>本帧是否刚按下攻击键（只在按下的那一帧为 true；状态类用它判断"起手攻击"）</summary>
    public bool AttackPressed => Input.GetKeyDown(attackKey);

    /// <summary>当前连段号（1 起）：从非攻击态起手时归 1，接续时 +1</summary>
    public int ComboIndex { get; private set; } = 1;

    /// <summary>普通攻击最大段数（供状态类判断"还能不能接续"）</summary>
    public int MaxCombo => maxCombo;

    /// <summary>预输入窗口开启比例（0~1）：本段动画播过该比例后，点击才会被记住（供攻击段状态读取）</summary>
    public float WindowStartRatio => comboWindowStartRatio;

    /// <summary>还能不能接续下一段（当前段号未到上限）</summary>
    public bool CanAdvance => ComboIndex < maxCombo;
    #endregion

    #region ▸ 功能点：连段状态维护
    /// ▸ 功能点：ResetCombo（连段归零到第一段）
    ///   是什么：把 ComboIndex 拨回 1——无论上一次连到第几段，下一次攻击都从第一段开始。
    ///   进入条件：从非攻击态起手攻击时（由 PlayerState.TryStartAttack 调用），以及收招结束时。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：只改自身数据；动画层由状态类另行通知（SetAttackCombo）。
    ///   在本模块中的作用：连招的"起点锚"——保证"不在窗口内连点 → 只能反复出第一段"这条规则成立。
    public void ResetCombo()
    {
        ComboIndex = 1;
    }

    /// ▸ 功能点：AdvanceCombo（接续下一段）
    ///   是什么：ComboIndex +1；已到上限时不动（防越界访问不存在的片段）。
    ///   进入条件：本段播完、且预输入标记为真、且 CanAdvance 也为真时（由 PlayerAttackState 调用）。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：只改自身数据；动画层由状态类另行通知。
    ///   在本模块中的作用：连招的"推进器"。
    public void AdvanceCombo()
    {
        if (ComboIndex < maxCombo)
        {
            ComboIndex++;
        }
    }
    #endregion
}
