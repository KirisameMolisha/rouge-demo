using UnityEngine;

/// <summary>
/// ▸ 模块：EnemyAnimation（敌人动画驱动层 —— "逻辑说的话，翻译成动画"）
///   是什么：把逻辑层给的四个语义动作（移动 / 攻击 / 受击 / 死亡）翻译成 Animator 参数；
///           逻辑层永远不直接碰 Animator，动画参数名只在本文件里出现一次。
///   为什么要单独一层（用户 2026-09-18 拍板）：**决策层与动画层分开**——
///           轻量敌人用轻量状态、复杂敌人将来换成玩家同款状态机，**换的只是决策层**，
///           本文件与动画器不用返工（任务单 §3.1 第 4 条）。
///   管什么：四个语义动作 + "受击/死亡动画有多长"的查询（供逻辑层决定何时收尾）。
///   不管什么：什么时候该移动（B1 的 AI）、受击与死亡的规则（Entity）、状态集合（EnemyEntity）。
///   依赖组件：Animator（本物体上）。**没有 Animator 时（灰盒敌人）所有调用静默跳过、不报错**。
///   参数约定（必须与控制器里一字不差，不一致 = 动画静默不播）：
///           isMoving（bool）/ attack（trigger）/ hurt（trigger）/ death（trigger）。
///   可选技能动作（2026-09-23 扩展，Rogue/Warlock 接入）：
///           SpecialAttack（trigger）/ Spellcast（trigger）/ Throw（trigger）——**默认不启用**，
///           敌人若没有这些动作（Skeleton/NightBorne/Bringer/Necro）**不会有任何新增警告**；
///           要用就在 Inspector 的 expectedStateNames 里追加对应**小写状态名**
///           （`specialattack` / `spellcast` / `throw`），自检与门控会自动跟随。
///           ⚠️ 参数名与状态名大小写可能不同（本项目 `Spellcast` 参数 ↔ `spellcast` 状态），
///              门控 key 一律用**小写状态名**、参数名按控制器实际值配。
///   目录归属：Battle 场景 → EnemySystem 敌人系统（B0 建立）。
///   ⚠️ 静默失效防护（2026-09-22 加固）：Animator 对**不存在的参数**调用 SetBool/SetTrigger
///      既不报错也不生效（实测确认），"参数名写错"因此表现为**动画不播、控制台一片安静**，
///      是本项目最难查的一类问题。故本模块在 Start 时做一次**启动自检**，
///      把"参数名对不上 / 片段没挂 / 控制器缺状态"当场喊成一条明确警告（见 ValidateAgainstController）。
/// </summary>
[DisallowMultipleComponent]
public class EnemyAnimation : MonoBehaviour
{
    #region ▸ 系统标定区（与动画器对齐，一般不改）
    [Header("★★系统标定★★：动画参数名（与 Animator 两端一致）")]
    [Tooltip("移动开关参数名（bool）：true = 移动动画，false = 待机动画")]
    [SerializeField] private string movingParamName = "isMoving";

    [Tooltip("攻击参数名（trigger）：播一次攻击动作。与控制器里的名字必须一字不差，否则攻击动画静默不播")]
    [SerializeField] private string attackParamName = "attack";

    [Tooltip("受击参数名（trigger）：播一次受击动作（打断当前动画）。与控制器里的名字必须一字不差")]
    [SerializeField] private string hurtParamName = "hurt";

    [Tooltip("死亡参数名（trigger）：播一次死亡动作。与控制器里的名字必须一字不差")]
    [SerializeField] private string deathParamName = "death";

    [Tooltip("特殊攻击参数名（trigger）——可选动作。控制器里没有该动作时，把 'specialattack' 从『启动自检』的 " +
             "expectedStateNames 里去掉即可，不会报警。默认值 = 本项目 Rogue 控制器的实际参数名")]
    [SerializeField] private string specialAttackParamName = "SpecialAttack";

    [Tooltip("施法参数名（trigger）——可选动作。⚠️ 注意大小写：本项目控制器里是 Spellcast（小写 c），与状态名 spellcast 不同")]
    [SerializeField] private string spellcastParamName = "Spellcast";

    [Tooltip("投掷参数名（trigger）——可选动作。控制器里没有该动作时从 expectedStateNames 去掉即可")]
    [SerializeField] private string throwParamName = "Throw";

    [Header("★★系统标定★★：动画片段（取时长用）")]
    [Tooltip("受击动画片段：逻辑层用它决定'受击表现'持续多久（播完了就回待机）")]
    [SerializeField] private AnimationClip hurtClip;

    [Tooltip("死亡动画片段：逻辑层用它决定'播完死亡动画'再开始缩小消失（没有则直接缩小）")]
    [SerializeField] private AnimationClip deathClip;

    [Header("★★系统标定★★：启动自检（防止动画静默失效）")]
    [Tooltip("勾选后：进入 Play 时核对'参数名 / 片段 / 状态名'是否与控制器对得上，对不上就发明确警告。" +
             "灰盒敌人（没有 Animator）不受影响。建议保持勾选——它是'动画不播'这类问题的唯一提示")]
    [SerializeField] private bool validateOnStart = true;

    [Tooltip("★自检的唯一真源★：本敌人『声明拥有的动作集』——状态名，全小写（idle/move/attack/hurt/death）。" +
             "默认 = B0 Skeleton 的五个状态。规则：**声明了才检查、没声明就不查**（参数/状态/剪辑三者都跟随它）。" +
             "例：Slime 本来没有受击与攻击动作 → 去掉 hurt/attack，受击/攻击相关的参数与剪辑就不会再报警。" +
             "⚠️ 配错它会『静默削弱自检』（如漏写 hurt → 受击相关三项全不查），改完请确认 Console 仍符合预期")]
    [SerializeField] private string[] expectedStateNames = new string[] { "idle", "move", "attack", "hurt", "death" };
    #endregion

    #region ▸ 模块初始化
    private Animator animator;
    private int movingParamHash;
    private int attackParamHash;
    private int hurtParamHash;
    private int deathParamHash;
    private int specialAttackParamHash;
    private int spellcastParamHash;
    private int throwParamHash;

    private void Awake()
    {
        animator = GetComponent<Animator>();
        if (animator == null)
        {
            return; // 灰盒敌人没有 Animator：下面所有动作都静默跳过（不报错、不刷日志）
        }
        movingParamHash = Animator.StringToHash(movingParamName);
        attackParamHash = Animator.StringToHash(attackParamName);
        hurtParamHash = Animator.StringToHash(hurtParamName);
        deathParamHash = Animator.StringToHash(deathParamName);
        specialAttackParamHash = Animator.StringToHash(specialAttackParamName);
        spellcastParamHash = Animator.StringToHash(spellcastParamName);
        throwParamHash = Animator.StringToHash(throwParamName);
    }

    /// ▸ 功能点：Start（启动自检 —— 把"静默失效"变成"看得见的警告"）
    ///   是什么：进 Play 后核对本组件配置与 Animator 控制器是否对得上，逐项报告问题。
    ///   为什么放在 Start 而不是 Awake：Animator 的控制器要到 Start 阶段才**保证**已就绪，
    ///           Awake 里读 parameters 可能拿到空表，会误报"参数全缺"。
    ///   进入条件：物体启用后第一帧（Unity 自动调用一次）。
    ///   退出条件：一次性动作（只自检一次，不参与任何运行期逻辑）。
    ///   与其他模块的互动：只读 Animator，不写任何数据、不改任何状态——**绝不影响既有行为**。
    ///   在本模块中的作用：把"参数名写错 / 片段忘挂 / 控制器缺状态"这三类静默失效当场喊出来。
    private void Start()
    {
        if (animator == null)
        {
            return; // 灰盒敌人（没有 Animator）：自检一并跳过——**保持"无 Animator 时完全静默"的既有契约**
        }
        if (!validateOnStart)
        {
            return;
        }
        ValidateAgainstController();
    }
    #endregion

    #region ▸ 启动自检（只读 + 只发警告；不改变任何既有行为）
    /// ▸ 功能点：ValidateAgainstController（核对配置与控制器）
    ///   是什么：检查四件事并各发一条明确警告——①控制器本身没挂 ②四个参数名对不上控制器（或**类型**不对）
    ///           ③片段没挂 ④控制器里缺某个预期状态。全部正常则**一条日志都不发**。
    ///   进入条件：Start 时（validateOnStart 勾选）。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：无（纯只读自检）。
    ///   在本模块中的作用：静默失效的"报警器"。**发现问题不会自动修**——配置要人去 Inspector 改，
    ///                     本模块只负责让它不再安静。
    private void ValidateAgainstController()
    {
        if (animator.runtimeAnimatorController == null)
        {
            Debug.LogWarning("[EnemyAnimation] " + name + " 的 Animator 上没有挂控制器（Controller），"
                             + "四个动作全部不会生效。请在 Animator 组件上指定 Assets/Animators/Enemies/ 下的控制器。");
            return; // 控制器都没挂：下面的参数/状态核对没有意义
        }

        CheckParameter(movingParamName, "move", AnimatorControllerParameterType.Bool, "移动开关（bool）");
        CheckParameter(attackParamName, "attack", AnimatorControllerParameterType.Trigger, "攻击（trigger）");
        CheckParameter(hurtParamName, "hurt", AnimatorControllerParameterType.Trigger, "受击（trigger）");
        CheckParameter(deathParamName, "death", AnimatorControllerParameterType.Trigger, "死亡（trigger）");
        CheckParameter(specialAttackParamName, "specialattack", AnimatorControllerParameterType.Trigger, "特殊攻击（trigger）");
        CheckParameter(spellcastParamName, "spellcast", AnimatorControllerParameterType.Trigger, "施法（trigger）");
        CheckParameter(throwParamName, "throw", AnimatorControllerParameterType.Trigger, "投掷（trigger）");

        if (IsStateExpected("hurt") && hurtClip == null)
        {
            Debug.LogWarning("[EnemyAnimation] " + name + " 的『受击动画片段（hurtClip）』没有挂："
                             + "受击表现时长会按 0 处理（动画播不完就收回状态，表现为受击动画被截断）。"
                             + "请在 Inspector 的『系统标定区』挂上 <敌人>_Hurt 剪辑。");
        }
        if (IsStateExpected("death") && deathClip == null)
        {
            Debug.LogWarning("[EnemyAnimation] " + name + " 的『死亡动画片段（deathClip）』没有挂："
                             + "死亡时会跳过『等动画播完』这一步、直接开始缩小消失。"
                             + "请在 Inspector 的『系统标定区』挂上 <敌人>_Death 剪辑。");
        }

        CheckStates();
    }

    /// ▸ 功能点：IsStateExpected（本敌人是否"声明拥有"某个动作）
    ///   是什么：在 `expectedStateNames` 里查这个名字——**自检的唯一真源**。
    ///   语义（重要）：`expectedStateNames` = 本敌人**声明拥有的动作集**。
    ///           未声明的动作 → **不检查其参数 / 状态 / 剪辑**（视为该敌人本就没有这个动作）。
    ///           ⚠️ 因此**配错它会静默削弱自检**（如漏写 `hurt` → 受击相关的三项全部不查）。
    ///   为什么需要它（2026-09-22 用户需求）：Slime 这类敌人**本来就没有受击动作**
    ///           （只有 Idle / Move / Death）——若自检一刀切要求所有动作都有剪辑/参数，
    ///           就会对每个这种敌人各刷若干条**假警告**，污染"Console 零警告"的验收口径。
    ///           有了本方法，**"该有的没有就喊、本就没有的不喊"**，自检才既严格又准确。
    ///   进入条件：ValidateAgainstController 内，逐项检查前。
    ///   退出条件：只读查询（不改任何状态）。
    ///   与其他模块的互动：无。
    ///   参数：stateName —— 状态名（`idle` / `move` / `attack` / `hurt` / `death`）。
    ///         注意：gate 的 key 是**状态名**，不是参数名——`move` 状态对应的是 `isMoving` 参数（名字不同）。
    ///   返回值：true = 声明里有（应当检查）；false = 未声明（跳过检查）。
    ///           数组为空/为 null 时**恒为 false** → 所有检查全部跳过（"没有声明任何动作" = 不检查）。
    private bool IsStateExpected(string stateName)
    {
        if (expectedStateNames == null || expectedStateNames.Length == 0)
        {
            return false;
        }
        for (int i = 0; i < expectedStateNames.Length; i++)
        {
            if (expectedStateNames[i] == stateName)
            {
                return true;
            }
        }
        return false;
    }

    /// ▸ 功能点：CheckParameter（核对一个参数名与类型是否存在于控制器）
    ///   是什么：先看该动作**是否被声明**（`IsStateExpected`）——未声明的动作**整个跳过**；
    ///           声明了才核对：把参数名转成哈希，在控制器的参数表里找同名项——**名字和类型都要对**：
    ///           ①找不到 → 发警告并列出实际有哪些参数；
    ///           ②找到了但类型不对（如 `hurt` 被误建成 Bool 而不是 Trigger）→ 发警告说明"名字能过检、
    ///             运行期仍然静默失效"这个盲区。
    ///   进入条件：ValidateAgainstController 逐个调用。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：无（只读 animator.parameters）。
    ///   在本模块中的作用：专治"参数名写错 → 动画静默不播"，**并补上"类型写错"这个更难查的盲区**
    ///                     （Animator 对不存在的参数、以及类型不符的 Set 调用都是既不报错也不生效）。
    ///   参数：
    ///     paramName        —— 本模块配置的参数名
    ///     stateName        —— 该参数对应的**状态名**（gate 的 key；⚠️ `move` 状态 ↔ `isMoving` 参数，名字不同）
    ///     expectedType     —— 本模块调用它时用的类型（Bool / Trigger）
    ///     roleDescription  —— 人话说明它是干什么的（方便策划定位）
    private void CheckParameter(string paramName, string stateName,
                                AnimatorControllerParameterType expectedType, string roleDescription)
    {
        if (!IsStateExpected(stateName))
        {
            return; // 本敌人没声明这个动作（如 Slime 没有 hurt）：其参数一并跳过检查，不发假警告
        }

        if (string.IsNullOrEmpty(paramName))
        {
            Debug.LogWarning("[EnemyAnimation] " + name + " 的" + roleDescription + "参数名为空，该动作不会生效。");
            return;
        }

        AnimatorControllerParameter[] parameters = animator.parameters;
        for (int i = 0; i < parameters.Length; i++)
        {
            if (parameters[i].name != paramName)
            {
                continue; // 不是这一项，继续找
            }

            // 名字对上了 → 再核对类型（类型不符同样会静默失效，且比名字错更难查）
            if (parameters[i].type != expectedType)
            {
                Debug.LogWarning("[EnemyAnimation] " + name + " 的参数『" + paramName + "』（" + roleDescription
                                 + "）类型不对：本模块按 " + expectedType + " 调用，但控制器里它是 "
                                 + parameters[i].type + "。**名字能过检、运行期该动作仍不会生效且不报错**。"
                                 + "请在 Animator 窗口把它改成 " + expectedType + "。");
            }
            return; // 找到即返回（名字已确认存在）
        }

        Debug.LogWarning("[EnemyAnimation] " + name + " 的参数名『" + paramName + "』（" + roleDescription
                         + "）在控制器 " + animator.runtimeAnimatorController.name + " 里不存在，"
                         + "该动作的动画**不会播放且不会报错**。控制器现有参数："
                         + ListParameterNames(parameters) + "。请在 Inspector 改成本物体控制器里的实际名字。");
    }

    /// ▸ 功能点：CheckStates（核对控制器是否含预期状态）
    ///   是什么：按 expectedStateNames 逐个用 Animator.HasState 查，缺哪个就报哪个。
    ///   进入条件：ValidateAgainstController 最后调用。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：无（只读 HasState）。
    ///   在本模块中的作用：兜住"控制器做了、但少了一个状态"（如漏做 hurt）→ 表现为某个动作永远不播。
    ///   注意：状态名可能因敌人而异，故 expectedStateNames 做成 Inspector 可改；**只警告、不阻断**。
    private void CheckStates()
    {
        if (expectedStateNames == null || expectedStateNames.Length == 0)
        {
            return;
        }
        for (int i = 0; i < expectedStateNames.Length; i++)
        {
            string stateName = expectedStateNames[i];
            if (string.IsNullOrEmpty(stateName))
            {
                continue;
            }
            if (!animator.HasState(0, Animator.StringToHash(stateName)))
            {
                Debug.LogWarning("[EnemyAnimation] " + name + " 的控制器 " + animator.runtimeAnimatorController.name
                                 + " 里找不到状态『" + stateName + "』，对应动作将没有动画可播。"
                                 + "若该敌人本来就用别的状态名，请在 Inspector 的『启动自检』区把状态名改成实际值。");
            }
        }
    }

    /// ▸ 功能点：ListParameterNames（把控制器现有参数名拼成一行）
    ///   是什么：纯字符串工具——把参数表拼成 "a, b, c" 便于在警告里直接对照。
    ///   进入条件：CheckParameter 发现参数缺失时。
    ///   退出条件：无（纯函数）。
    ///   在本模块中的作用：让警告本身自带"正确答案"，不用再开 Animator 窗口一个个对。
    private static string ListParameterNames(AnimatorControllerParameter[] parameters)
    {
        if (parameters == null || parameters.Length == 0)
        {
            return "（空——控制器里一个参数都没有）";
        }
        string result = "";
        for (int i = 0; i < parameters.Length; i++)
        {
            if (i > 0)
            {
                result += ", ";
            }
            result += parameters[i].name;
        }
        return result;
    }
    #endregion

    #region ▸ 核心数据（只读查询）
    /// <summary>受击动画时长（秒）：0 = 没有受击动画</summary>
    public float HurtClipLength { get { return hurtClip != null ? hurtClip.length : 0f; } }

    /// <summary>死亡动画时长（秒）：0 = 没有死亡动画（此时死亡表现只剩"缩小消失"）</summary>
    public float DeathClipLength { get { return deathClip != null ? deathClip.length : 0f; } }
    #endregion

    #region ▸ 语义接口（逻辑层只说"要干什么"，翻译在这里）
    /// ▸ 功能点：SetMoving（切"移动 / 待机"）
    ///   是什么：把"敌人在不在走"写进动画参数——动画器据此在 move / idle 两个状态之间切。
    ///   进入条件：决策层下令移动或停下时（EnemyEntity.CommandMove / CommandIdle）。
    public void SetMoving(bool isMoving)
    {
        if (animator == null)
        {
            return;
        }
        animator.SetBool(movingParamHash, isMoving);
    }

    /// ▸ 功能点：PlayAttack（播一次攻击动作）
    ///   是什么：触发一次攻击动画——播完自动回待机/移动（由动画器里的转移负责）。
    ///   进入条件：决策层下令攻击时（B0 由演示键触发；B2 起由真实出手触发）。
    public void PlayAttack()
    {
        if (animator == null)
        {
            return;
        }
        animator.SetTrigger(attackParamHash);
    }

    /// ▸ 功能点：PlayHurt（播一次受击动作 —— 打断当前动画）
    ///   是什么：触发一次受击动画。**这是"打断"的表现半截**：不论当前在播待机 / 移动 / 攻击，
    ///           动画都会被立刻切到受击；播完后由动画器转回待机（若逻辑层仍在下令移动则立刻接移动）。
    ///   进入条件：敌人受到有效伤害时（EnemyEntity.OnDamaged）。
    public void PlayHurt()
    {
        if (animator == null)
        {
            return;
        }
        animator.SetTrigger(hurtParamHash);
    }

    /// ▸ 功能点：PlayDeath（播一次死亡动作，播完定格）
    ///   是什么：触发死亡动画；动画器里的死亡状态**没有出口**，所以播完会停在倒地帧，
    ///           等逻辑层（EnemyEntity）播完这段时间再缩小消失。
    ///   进入条件：敌人死亡时（EnemyEntity.OnDied，走 Kill 单一入口）。
    public void PlayDeath()
    {
        if (animator == null)
        {
            return;
        }
        animator.SetTrigger(deathParamHash);
    }

    /// ▸ 功能点：PlaySpecialAttack（播一次特殊攻击动作）
    ///   是什么：触发一次特殊攻击动画；播完由动画器转回待机
    ///           （控制器里 `specialattack → idle` 是 exitTime=1 无条件出口）。
    ///   进入条件：决策层下令放特殊攻击时。**"何时放"属 AI 决策 + 玩法（本轮不做）**，
    ///           本方法只保证"接口可用"——将来 AI 接进来时不必再改动画层。
    ///   ⚠️ 可选动作：控制器里没有该参数时**静默跳过、不报错**
    ///       （与"无 Animator 时静默"同一口径；配置核对由启动自检负责）。
    public void PlaySpecialAttack()
    {
        if (animator == null)
        {
            return;
        }
        animator.SetTrigger(specialAttackParamHash);
    }

    /// ▸ 功能点：PlaySpellcast（播一次施法动作）
    ///   是什么：触发一次施法动画；播完由动画器转回待机。
    ///   进入条件：决策层下令施法时（**何时放属 AI 决策，本轮不做**）。
    ///   ⚠️ 可选动作：控制器里没有该参数时静默跳过。
    public void PlaySpellcast()
    {
        if (animator == null)
        {
            return;
        }
        animator.SetTrigger(spellcastParamHash);
    }

    /// ▸ 功能点：PlayThrow（播一次投掷动作）
    ///   是什么：触发一次投掷动画；播完由动画器转回待机。
    ///   ⚠️ 投掷动画里通常挂有 `SpawnProjectile` **动画事件**（由 EnemyProjectileCaster 接收）——
    ///      本方法只负责触发动画，"投射物何时生成"由动画事件决定（动画驱动，节拍准确）。
    ///   进入条件：决策层下令投掷时（**何时放属 AI 决策，本轮不做**）。
    ///   ⚠️ 可选动作：控制器里没有该参数时静默跳过。
    public void PlayThrow()
    {
        if (animator == null)
        {
            return;
        }
        animator.SetTrigger(throwParamHash);
    }
    #endregion
}
