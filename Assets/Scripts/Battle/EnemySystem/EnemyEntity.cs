using System.Collections;
using UnityEngine;

/// <summary>
/// ▸ 模块：EnemyEntity（敌人实体 —— 属性齐 / 动画能接 / 状态能切 / 体型可控）
///   是什么：继承 Entity 得到血量与受击/死亡流程；B0 起再补上"看得见、能演"的部分——
///           五套动画（待机/移动/攻击/受击/死亡）、轻量状态、体型与碰撞可调。
///   **它仍然不会自己行动**：索敌与追击属 B1、接触伤害与 Prefab 化属 B2。
///   管什么：①轻量状态（待机 / 移动 / 受击 / 死亡）②把状态变化翻译给动画层（EnemyAnimation）
///           ③体型与碰撞参数化（Inspector 可调）④死亡表现（先播死亡动画 → 再缩小消失）。
///   不管什么：AI 决策（B1）、接触伤害（B2）、扣血与无敌规则（Entity 基类）、动画参数怎么翻译（EnemyAnimation）。
///   依赖组件（都不强求，缺了只是该项表现不生效）：
///             SpriteRenderer（外观）、BoxCollider2D（被打得到 / 挡路）、EnemyAnimation（动画）、
///             HurtFeedback（受击闪色）、Rigidbody2D（B1 移动用；B0 只就位、不加移动逻辑）、YSort（前后排序）。
///   目录归属：Battle 场景 → EnemySystem 敌人系统（M2.5 建立；B0 补全）。
///   ⚠️ 决策层与动画层分开（用户 2026-09-18 拍板）：B1 的 AI 只调本类的 Command* 方法；
///      将来复杂敌人换成玩家同款状态机时，替换的是本类的状态部分，**动画层（EnemyAnimation）不返工**。
/// </summary>
public class EnemyEntity : Entity
{
    #region ▸ 轻量状态（决策层的最小形态）
    /// <summary>
    /// 敌人的轻量状态。**注意"受击"的含义**（用户 2026-09-19 拍板）：
    /// 它只是一次"挨打表现"（打断当前动画、播受击动作），**不会把敌人锁住不动**——
    /// 与玩家不同，敌人不给硬直（敌人被一套连招打 3 段是预期行为）。
    /// </summary>
    public enum EnemyState
    {
        Idle,   // 待机
        Move,   // 移动（由外部指令进入，本模块不含"该不该走"的判断）
        Hurt,   // 受击表现中（不锁操作：随时可被新的移动/攻击指令覆盖）
        Dead    // 死亡（终态，不可逆）
    }

    /// <summary>当前轻量状态（只读；调试与将来的 AI 都从这里查）</summary>
    public EnemyState CurrentState { get; private set; }
    #endregion

    #region ▸ 策划调参区（数值全部可在这里调）
    [Header("★★策划调参★★：体型与碰撞")]
    [Tooltip("外观缩放：碰撞体会跟着一起缩放（世界尺寸 = 碰撞尺寸 × 本值）。1 = 素材原始大小，改完立刻生效")]
    [SerializeField] private float visualScale = 1f;

    [Tooltip("碰撞体尺寸（局部尺寸；世界尺寸 = 本值 × 外观缩放）。俯视游戏通常只要脚下一小块，不必覆盖全身")]
    [SerializeField] private Vector2 colliderSize = new Vector2(0.8f, 1f);

    [Tooltip("碰撞体偏移（相对物体原点）。敌人素材的原点在脚底，所以往画面上的方向是正数")]
    [SerializeField] private Vector2 colliderOffset = new Vector2(0f, 0f);

    [Header("★★策划调参★★：死亡表现")]
    [Tooltip("【旧路径·仅『用粒子消散』关闭时生效】死亡动画播完之后的缩小消失用时（秒）：期间体积从原大小缩到 0，缩完销毁物体。" +
             "0 = 不缩小、直接消失。当前默认走粒子消散，本字段作为回滚开关的配套参数保留")]
    [SerializeField] private float dieDuration = 0.25f;

    [Tooltip("死亡时是否用『粒子消散』替代旧的『缩小消失』（用户 2026-09-22 需求：缩到最小再删视觉上不好）。" +
             "关掉 = 回到旧的缩小消失。⚠️ 灰盒敌人（没有 EnemyAnimation）一律走旧路径，保持 B0 兼容")]
    [SerializeField] private bool useParticleDissolve = true;

    [Header("★★策划调参★★：死亡粒子消散")]
    [Tooltip("粒子用的 Shader。留空 = 自动用 Sprites/Default（零新增资产，且已在 Always Included Shaders 里 → 打包安全）。" +
             "⚠️ 不要填 Particles/Standard Unlit：它不在 Always Included 里，打包后会被剥离、粒子变洋红")]
    [SerializeField] private Shader particleShader;

    [Tooltip("喷发粒子数量（个）。调大 = 更浓密")]
    [SerializeField] private int particleCount = 28;

    [Tooltip("粒子尺寸 = 本值 × 敌人【可见】身体宽度（世界单位；已按体型与素材留白自动归一 → 大小怪视觉一致）。" +
             "0.12 ≈ 可见身体宽度的 12%")]
    [SerializeField] private float particleSizeRatio = 0.12f;

    [Tooltip("粒子初速度 = 本值 × 敌人【可见】身体宽度（世界单位/秒）。调大 = 炸得更开")]
    [SerializeField] private float particleSpeedRatio = 2.2f;

    [Tooltip("单个粒子存活时长（秒）。调大 = 飘更久")]
    [SerializeField] private float particleLifetime = 0.6f;

    [Tooltip("粒子受重力（正 = 下坠，负 = 上飘，0 = 四散）。想做『灵魂上升』就填负值")]
    [SerializeField] private float particleGravity = 0.6f;

    [Tooltip("粒子颜色是否取敌人当前外观色（勾上 = 骷髅灰白 / 史莱姆蓝 / 死灵暗紫各具其色）；取消 = 用下面手填的颜色")]
    [SerializeField] private bool particleColorFromSprite = true;

    [Tooltip("手填的粒子颜色（仅当『粒子颜色取敌人外观色』取消时生效）")]
    [SerializeField] private Color particleColor = Color.white;

    [Tooltip("本体淡出时长（秒）：粒子喷出后，本体透明度从 1 淡到 0 用时；淡完销毁本体。0 = 不淡出、立刻消失")]
    [SerializeField] private float bodyFadeDuration = 0.18f;
    #endregion

    #region ▸ 模块初始化
    private SpriteRenderer spriteRenderer; // 外观（死亡还原用）
    private BoxCollider2D bodyCollider;
    private HurtFeedback feedback;         // 受击反馈（共用的"那张脸"：闪色 / 闪烁）
    private EnemyAnimation enemyAnimation;      // 动画驱动层（语义动作 → Animator 参数）
    private Vector3 originScale;           // 原本的体积（死亡缩小用；已含体型缩放）
    private float hurtEndTime;             // 受击表现结束时刻（只用于"什么时候收回状态"）
    private float hurtDuration;            // 受击表现时长（= 受击动画长度；没有动画则为 0）
    private EnemyState stateBeforeHurt = EnemyState.Idle; // 挨打前在干什么（受击表现结束后回到它）

    /// ▸ 功能点：Awake（装配引用 + 应用体型参数 + 初始状态）
    ///   是什么：先让基类把血量填满，再缓存外观/碰撞/反馈/动画引用，把 Inspector 上的体型与碰撞参数应用下去，
    ///           最后把状态置为"待机"。
    ///   进入条件：进入 Play 时由 Unity 自动调用一次。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：base.Awake() 是基类初始化（**必须先调**，否则血量为 0）；
    ///                     EnemyAnimation / HurtFeedback 可缺（灰盒敌人就没有动画）。
    ///   在本模块中的作用：把"策划在 Inspector 改的体型"真正落到物体上——不写死在场景里（B0 任务项）。
    protected override void Awake()
    {
        base.Awake(); // ← 先初始化血量（基类职责），不要删

        spriteRenderer = GetComponent<SpriteRenderer>();
        bodyCollider = GetComponent<BoxCollider2D>();
        feedback = GetComponent<HurtFeedback>();
        enemyAnimation = GetComponent<EnemyAnimation>();

        ApplyBodySettings();          // 应用体型与碰撞（同时记下死亡缩小的基准体积）
        CurrentState = EnemyState.Idle;
    }

    /// ▸ 功能点：ApplyBodySettings（应用体型与碰撞参数）
    ///   是什么：把 Inspector 的"外观缩放 / 碰撞尺寸 / 碰撞偏移"写到 Transform 与 BoxCollider2D 上。
    ///   进入条件：Awake 时一次。
    ///   退出条件：一次性动作（运行期改 Inspector 参数不生效，需重进 Play——Unity 序列化值口径）。
    ///   与其他模块的互动：改的是碰撞体 → M2② 的命中判定按 Collider 找目标，所以**碰撞尺寸会直接影响好不好打中**。
    ///   在本模块中的作用：体型/碰撞参数化的落点（原先把 0.8×1 写死在场景里）。
    private void ApplyBodySettings()
    {
        float s = Mathf.Max(0.01f, visualScale); // 防止手滑调成 0（物体消失、碰撞退化）
        transform.localScale = new Vector3(s, s, 1f);

        if (bodyCollider != null)
        {
            bodyCollider.size = colliderSize;
            bodyCollider.offset = colliderOffset;
        }
        originScale = transform.localScale; // 死亡缩小以"应用体型之后"的体积为起点
    }
    #endregion

    #region ▸ 功能点：决策层入口（B1 的 AI 只调这三句）
    /// ▸ 功能点：CommandIdle（下令：待机）
    ///   是什么：把敌人切到待机状态，并让动画层播待机。
    ///   进入条件：外部决策（B0 是演示键；B1 起是 AI 判定"没发现玩家"）。
    ///   退出条件：被下一条指令覆盖。
    ///   与其他模块的互动：转交 EnemyAnimation.SetMoving(false)。
    public void CommandIdle()
    {
        if (CurrentState == EnemyState.Dead)
        {
            return; // 死了不再听指令
        }
        CurrentState = EnemyState.Idle;
        if (enemyAnimation != null)
        {
            enemyAnimation.SetMoving(false);
        }
    }

    /// ▸ 功能点：CommandMove（下令：移动）
    ///   是什么：把敌人切到移动状态，并让动画层播移动。
    ///   ⚠️ **本模块不会真的位移**——移动速度（stats.moveSpeed）与位移都属 B1；
    ///      B0 这里只把"状态与动画"跑通，让 AI 接进来时有一套现成的落点。
    ///   进入条件：外部决策（B1 的追击判定）。
    ///   退出条件：被下一条指令覆盖。
    ///   与其他模块的互动：转交 EnemyAnimation.SetMoving(true)。
    public void CommandMove()
    {
        if (CurrentState == EnemyState.Dead)
        {
            return;
        }
        CurrentState = EnemyState.Move;
        if (enemyAnimation != null)
        {
            enemyAnimation.SetMoving(true);
        }
    }

    /// ▸ 功能点：CommandAttack（下令：出一次手）
    ///   是什么：触发一次攻击动作（纯表现）。**本次不产生任何伤害判定**——出手判定与接触伤害属 B2。
    ///   进入条件：外部决策（B0 演示键；B2 起由真实的出手时机触发）。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：转交 EnemyAnimation.PlayAttack()。
    public void CommandAttack()
    {
        if (CurrentState == EnemyState.Dead)
        {
            return;
        }
        if (enemyAnimation != null)
        {
            enemyAnimation.PlayAttack();
        }
    }
    #endregion

    #region ▸ 表现钩子（覆写基类空钩子）
    /// ▸ 功能点：OnDamaged（受击 —— 闪色 + 打断当前动画）
    ///   是什么：扣血成功后：①闪一下受击色（A1 的共用反馈组件）；②有配置无敌时长的话开启无敌闪烁
    ///           （敌人默认 0，即不给无敌）；③**受击打断**——立刻播受击动画，把当前在播的动作打断。
    ///   进入条件：基类 TakeDamage 成功扣血后调用。
    ///   退出条件：一次性回调（表现由 HurtFeedback 与动画器自行结束）。
    ///   与其他模块的互动：HurtFeedback（颜色）、EnemyAnimation（动画）、基类（扣血与无敌已在 TakeDamage 里算完）。
    ///   在本模块中的作用：B0"受击打断"的落点——与玩家侧口径一致：**受击是唯一能打断动作的东西**；
    ///                     区别是敌人**不给硬直**（不锁操作，AI 下一帧照样能下指令）。
    protected override void OnDamaged(int amount)
    {
        Debug.Log("[敌人] " + name + " 受到 " + amount + " 点伤害，剩余 HP " + CurrentHp + "/" + MaxHp);

        // 这一下会致死 → 跳过受击表现（闪色 / 打断 / 受击动画都不需要）：
        // 否则动画器会在同一帧先切受击、再切死亡（肉眼一闪，不干净）；死亡表现由 OnDied 全权接手。
        if (CurrentHp <= 0)
        {
            return;
        }

        if (feedback != null)
        {
            feedback.PlayHurtFlash(); // 受击闪色（A1 起共用 HurtFeedback；参数在它身上配）
            if (InvincibleDuration > 0f)
            {
                feedback.PlayInvincibleBlink(InvincibleDuration); // 敌人默认无敌 0 → 不会闪
            }
        }

        if (enemyAnimation != null)
        {
            enemyAnimation.PlayHurt(); // 打断当前动画，改播受击动作
        }
        if (CurrentState != EnemyState.Hurt && CurrentState != EnemyState.Dead)
        {
            stateBeforeHurt = CurrentState; // 记住"挨打前在干什么"，受击表现结束后回到它
        }
        hurtDuration = enemyAnimation != null ? enemyAnimation.HurtClipLength : 0f;
        hurtEndTime = Time.time + hurtDuration;
        CurrentState = EnemyState.Hurt; // 记"正在受击表现中"（不锁操作：新的指令可以直接覆盖它）
    }

    /// ▸ 功能点：OnDied（死亡 —— 关碰撞 + 播死亡动画 + 缩小消失）
    ///   是什么：死亡时按顺序做三件事：①关掉碰撞体（尸体不再挡路、也不会被再次判定命中）；
    ///           ②清掉受击闪色残留；③播死亡动画，**等动画播完**再按 dieDuration 缩小消失。
    ///   进入条件：基类 Kill 判定死亡后调用（血量归零路径 / 污染满路径都走这里，只调用一次）。
    ///   退出条件：一次性回调（物体最终被销毁）。
    ///   与其他模块的互动：关碰撞是给 M2② 的命中查询"让路"；播完动画再缩小由 DieRoutine 负责。
    ///   在本模块中的作用：死亡表现的落点——"先播动画、再缩小消失"（用户 2026-09-19 拍板顺序）。
    protected override void OnDied()
    {
        Debug.Log("[敌人] " + name + " 死亡（原因：" + LastDeathCause + "）");

        CurrentState = EnemyState.Dead; // 终态
        if (bodyCollider != null)
        {
            bodyCollider.enabled = false;
        }
        if (feedback != null)
        {
            feedback.ResetNow(); // 若死在闪烁中途，先把颜色还原，避免尸体停在受击色
        }
        if (enemyAnimation != null)
        {
            enemyAnimation.PlayDeath(); // ①先播死亡动画（播完定格在倒地帧）
        }
        StartCoroutine(DieRoutine()); // ②等动画播完 → 再缩小消失
    }
    #endregion

    #region ▸ 状态计时（轻量状态的唯一每帧逻辑）
    /// ▸ 功能点：Update（受击表现结束 → 回到挨打前的状态）
    ///   是什么：受击动画播完就把状态收回"挨打前在干什么"（不是硬摊回待机）——
    ///           这样"逻辑状态"与"动画表现"始终一致：挨打前在走，受击完继续走。
    ///   ⚠️ 这里**不是硬直**：期间任何 Command* 都能直接改状态（"只打断动画、不锁操作"，用户 2026-09-19 拍板）。
    ///   进入条件：物体启用即每帧执行。
    private void Update()
    {
        if (CurrentState == EnemyState.Hurt && Time.time >= hurtEndTime)
        {
            CurrentState = stateBeforeHurt; // 回到挨打前的意图（Move 就回 Move、Idle 就回 Idle）
        }
    }
    #endregion

    #region ▸ 表现协程（协程 = 可以"分帧做一段动画"的方法）
    /// ▸ 功能点：DieRoutine（死亡流程：先播完死亡动画 → 再粒子消散 / 缩小消失）
    ///   是什么：①若有死亡动画，等它播完（时长取自 EnemyAnimation）；②按开关二选一：
    ///           **粒子消散**（默认，用户 2026-09-22 需求）= 喷粒子 + 本体淡出 → 销毁；
    ///           **缩小消失**（旧路径，`useParticleDissolve = false` 或灰盒敌人）= 体积 1→0 → 销毁。
    ///   进入条件：OnDied 调用时启动。
    ///   退出条件：淡出/缩小结束后 Destroy 销毁本物体。
    ///   与其他模块的互动：销毁后本物体从场景消失（不再被任何查询/状态机看到）；
    ///                     粒子挂在**独立根级临时物体**上，本体销毁后仍存活。
    ///   在本模块中的作用：死亡表现的第二个半截——"倒地"看得清，再消散，玩家能确认这个怪已经死了。
    private IEnumerator DieRoutine()
    {
        float animTime = enemyAnimation != null ? enemyAnimation.DeathClipLength : 0f;
        if (animTime > 0f)
        {
            yield return new WaitForSeconds(animTime); // ①等死亡动画播完（定格在倒地帧）——B0 既定顺序，不动
        }

        // ② 粒子消散路径：灰盒敌人（没有 EnemyAnimation）没有死亡动画，为保持 B0 兼容一律走旧路径
        if (useParticleDissolve && enemyAnimation != null)
        {
            yield return StartCoroutine(DissolveRoutine());
            yield break;
        }

        // ③ 旧路径：缩小消失（回滚开关 / 灰盒敌人）
        if (dieDuration <= 0f)
        {
            Destroy(gameObject); // 参数 = 0：不缩小，直接消失
            yield break;
        }

        float elapsed = 0f;
        while (elapsed < dieDuration)
        {
            elapsed += Time.deltaTime;
            float k = Mathf.Clamp01(elapsed / dieDuration); // 进度 0→1
            transform.localScale = originScale * (1f - k);   // 体积 1→0
            yield return null;                               // 等下一帧继续（分帧推进）
        }
        Destroy(gameObject);
    }

    /// ▸ 功能点：DissolveRoutine（粒子消散：喷粒子 + 本体淡出）
    ///   是什么：①在当前位置喷一簇粒子（粒子挂独立物体，本体销毁后仍存活）；
    ///           ②在 bodyFadeDuration 秒内把本体 SpriteRenderer 的透明度从原值淡到 0；
    ///           ③销毁本体。粒子由引擎在播完后自动回收（`stopAction = Destroy`）。
    ///   进入条件：DieRoutine 判定走粒子路径时。
    ///   退出条件：本体销毁；粒子物体由引擎自行回收。
    ///   与其他模块的互动：⚠️ 写 `spriteRenderer.color`——本模块**只在死亡时**写它，
    ///                     且 OnDied 已先调 `feedback.ResetNow()` 停掉闪色/闪烁协程，故**不会互相覆盖**。
    ///   在本模块中的作用：用户 2026-09-22 需求"化为粒子消散"的落点，替代"缩到最小再删"。
    private IEnumerator DissolveRoutine()
    {
        SpawnDeathParticles(); // ①先喷粒子（此刻位置/外观都还是完整的）

        // ② 本体淡出（从当前透明度淡到 0，避免覆盖 HurtFeedback 已还原的基准色）
        if (spriteRenderer != null && bodyFadeDuration > 0f)
        {
            float startAlpha = spriteRenderer.color.a;
            float elapsed = 0f;
            while (elapsed < bodyFadeDuration)
            {
                elapsed += Time.deltaTime;
                float k = Mathf.Clamp01(elapsed / bodyFadeDuration);
                Color c = spriteRenderer.color;
                c.a = Mathf.Lerp(startAlpha, 0f, k);
                spriteRenderer.color = c;
                yield return null;
            }
        }

        Destroy(gameObject); // ③本体消失（粒子留在世界上继续飘）
    }
    #endregion

    #region ▸ 死亡粒子（零素材新增：运行时生成贴图 + 静态共用材质）
    // ⚠️ 静态共用：贴图与材质**全项目只创建一份**，所有敌人/所有死亡复用 →
    //    没有 per-death 分配，也就不需要在销毁时释放（避免泄漏）。
    private static Texture2D sharedParticleTexture;
    private static Material sharedParticleMaterial;

    /// ▸ 功能点：GetSharedParticleTexture（取共用的粒子贴图，首次调用时生成）
    ///   是什么：运行时生成一张 4×4 纯白方块贴图（`FilterMode.Point`）——配合粒子颜色就是"像素方块"。
    ///   为什么这么做：**不新增任何素材文件**，且与所有敌人通用。
    ///   进入条件：首次需要喷粒子时。
    ///   退出条件：常驻（静态字段，随会话存活；仅 4×4 = 64 字节）。
    ///   与其他模块的互动：无（纯运行时资源）。
    ///   在本模块中的作用：粒子外观的"底图"——颜色由每个粒子的顶点色决定，所以这张图只需是白的。
    private static Texture2D GetSharedParticleTexture()
    {
        if (sharedParticleTexture != null)
        {
            return sharedParticleTexture; // 已有：复用（这是"零 per-death 分配"的关键）
        }

        const int size = 4;
        sharedParticleTexture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        sharedParticleTexture.name = "EnemyDeathParticleTexture(Generated)";
        sharedParticleTexture.filterMode = FilterMode.Point;      // 像素风关键：不插值、不糊
        sharedParticleTexture.wrapMode = TextureWrapMode.Clamp;

        Color32[] pixels = new Color32[size * size];
        for (int i = 0; i < pixels.Length; i++)
        {
            pixels[i] = new Color32(255, 255, 255, 255);          // 纯白：颜色交给顶点色
        }
        sharedParticleTexture.SetPixels32(pixels);
        sharedParticleTexture.Apply();
        return sharedParticleTexture;
    }

    /// ▸ 功能点：GetSharedParticleMaterial（取共用的粒子材质，首次调用时创建）
    ///   是什么：用指定 shader（留空则 `Sprites/Default`）创建**一份**材质，贴上共用白贴图。
    ///   为什么用 `Sprites/Default`：它**已在 GraphicsSettings 的 Always Included Shaders 里** → **打包后不会被剥离**。
    ///           ⚠️ 而 `Particles/Standard Unlit` **不在**该列表里：Editor 里 `Shader.Find` 能找到，
    ///           但打包后会被剥离 → 粒子变洋红/不可见（**典型的"编辑器正常、打包才炸"**）。
    ///   进入条件：首次需要喷粒子时。
    ///   退出条件：常驻（静态字段，随会话存活；共 1 份材质）。
    ///   与其他模块的互动：无（纯运行时资源）。
    ///   在本模块中的作用：粒子渲染的材质来源——颜色走粒子顶点色，所以**各敌人可共用同一份材质**。
    private static Material GetSharedParticleMaterial(Shader overrideShader)
    {
        if (sharedParticleMaterial != null)
        {
            return sharedParticleMaterial; // 已有：复用
        }

        Shader shader = overrideShader != null ? overrideShader : Shader.Find("Sprites/Default");
        if (shader == null)
        {
            // 不静默：打包后 shader 被剥离会走到这里（这正是上面那条坑的兜底）
            Debug.LogWarning("[EnemyEntity] 找不到粒子 Shader（Sprites/Default 也不可用），死亡粒子将不显示。"
                             + "请在 Inspector 的『死亡粒子消散』区手动指定一个 Shader。");
            return null;
        }

        sharedParticleMaterial = new Material(shader);
        sharedParticleMaterial.name = "EnemyDeathParticleMaterial(Generated)";
        sharedParticleMaterial.mainTexture = GetSharedParticleTexture();
        return sharedParticleMaterial;
    }

    /// ▸ 功能点：SpawnDeathParticles（在当前位置喷一簇死亡粒子）
    ///   是什么：创建一个**独立于本体**的临时 GameObject（挂 ParticleSystem），配置好后立即喷发，
    ///           并设 `stopAction = Destroy` 让引擎在粒子播完后**自动回收**它。
    ///   为什么用独立物体：粒子若挂在本体子物体上，`Destroy(本体)` 会把它一起销毁（粒子立刻消失）；
    ///           而"脱离子物体"会让它变成没人回收的孤儿（泄漏）。**独立根物体 + stopAction=Destroy** 两者都避免。
    ///   ⚠️ 为什么不用本体的 scale：本物体的 `localScale` 是"素材归一化缩放"（各敌人不同，实测
    ///           NightBorne/Slime=0.5、Bringer/Necro=0.25），而粒子是**根级对象、不继承**本体 scale。
    ///           所以这里用**身体世界宽度**（`spriteRenderer.bounds.size.x`）作基准，
    ///           让"粒子大小/速度"在所有敌人身上**视觉一致**（而不是小的怪粒子巨大）。
    ///   进入条件：DissolveRoutine 开始时。
    ///   退出条件：一次性（粒子物体由引擎回收）。
    ///   与其他模块的互动：无（只读自身外观尺寸）。
    ///   在本模块中的作用：把"死亡"变成看得见的"消散"——用户 2026-09-22 需求的表现落点。
    private void SpawnDeathParticles()
    {
        if (particleCount <= 0)
        {
            return; // 数量配 0 = 不喷（纯淡出）
        }

        Material material = GetSharedParticleMaterial(particleShader);
        if (material == null)
        {
            return; // 材质拿不到（已在上面发过警告）：跳过粒子，本体仍会淡出
        }

        // 尺寸基准 = 敌人【死亡那一刻】的**可见身体宽度**（世界单位）；取不到外观时退回 1。
        // ⚠️ 不能用 spriteRenderer.bounds.size.x —— 它恒等于"整格 cell 宽"（rect.width / PPU），
        //    **含透明留白**。实测各素材留白差异极大：Necro 3.48× / Bringer 3.18× / NightBorne 1.73× /
        //    Slime 1.00× → 用它作基准会让"粒子 / 身体"的视觉比例在敌人间相差 3.5 倍
        //    （即"大留白的怪粒子巨大"）。改用 sprite 网格顶点的 x 极差（Tight 网格已裁掉全透明列）。
        // 注：读 spriteRenderer.sprite = **死亡那一刻正在播的帧**（各动作画布宽不同，用当帧才不会跳变）。
        float bodyWidth = 1f;
        Sprite currentSprite = spriteRenderer != null ? spriteRenderer.sprite : null;
        if (currentSprite != null)
        {
            Vector2[] vertices = currentSprite.vertices;
            if (vertices != null && vertices.Length > 0)
            {
                float minX = float.MaxValue;
                float maxX = float.MinValue;
                for (int i = 0; i < vertices.Length; i++)
                {
                    if (vertices[i].x < minX) { minX = vertices[i].x; }
                    if (vertices[i].x > maxX) { maxX = vertices[i].x; }
                }
                float meshWidth = maxX - minX; // sprite 本地单位
                if (meshWidth > 0.0001f)
                {
                    // ⚠️ vertices 是**本地**单位，必须乘缩放才是世界单位（bounds 原本已含缩放）
                    bodyWidth = meshWidth * Mathf.Abs(transform.lossyScale.x);
                }
            }
        }

        GameObject particleObject = new GameObject("EnemyDeathParticles");
        particleObject.transform.position = transform.position; // 根级物体：用世界坐标，不继承本体 scale

        ParticleSystem ps = particleObject.AddComponent<ParticleSystem>(); // 会自动带上 ParticleSystemRenderer
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);    // 先停住，配置完再喷（避免默认自动播放）

        // —— 主模块 ——
        ParticleSystem.MainModule main = ps.main;
        main.loop = false;                                          // 一次性
        main.playOnAwake = false;                                   // 由我们显式 Play
        main.duration = particleLifetime;                           // 时长 ≥ 生命周期，保证只喷一轮
        // 每个粒子在 0.6~1.0 倍之间随机寿命/尺寸 → 参差不齐，才像"消散"而不是"一圈整齐的方块"
        main.startLifetime = new ParticleSystem.MinMaxCurve(particleLifetime * 0.6f, particleLifetime);
        main.startSpeed = new ParticleSystem.MinMaxCurve(particleSpeedRatio * bodyWidth * 0.5f,
                                                         particleSpeedRatio * bodyWidth);
        main.startSize = new ParticleSystem.MinMaxCurve(particleSizeRatio * bodyWidth * 0.7f,
                                                        particleSizeRatio * bodyWidth);
        main.startColor = ResolveParticleColor();                   // 各敌人"各具其色"
        main.gravityModifier = particleGravity;
        main.simulationSpace = ParticleSystemSimulationSpace.World; // 世界空间：本体消失后粒子不被带走
        main.maxParticles = Mathf.Max(1, particleCount);
        main.stopAction = ParticleSystemStopAction.Destroy;         // ★ 播完自动销毁该物体（无泄漏）

        // —— 发射：把这一轮粒子一次性全部放出 ——
        ParticleSystem.EmissionModule emission = ps.emission;
        emission.enabled = true;
        emission.rateOverTime = 0f;                                 // 不按时间持续喷

        // —— 形状：控制喷发方向与张角 ——
        // ⚠️ 若用默认的"圆周边缘发射"，粒子会排成一个**规则圆环**（很不自然，像特效圈）。
        //    所以这里做三件事让它"散"：
        //      ① shapeType = Sphere：三维方向随机（在 2D 里表现为各方向都有人）
        //      ② radiusThickness = 1：整个**圆面**发射（而非只有边缘一圈）
        //      ③ randomPositionAmount > 0：起点也带随机偏移，避免"从一个点整齐炸开"
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.01f;                    // 从身体中心附近发出
        shape.radiusThickness = 1f;              // ★ 实心发射（不是空心环）
        shape.randomPositionAmount = 0.5f;       // ★ 起点随机偏移 → 自然
        // 注：此处不设 shape.angle —— 它只对 Cone 形状有效，Sphere 下是无效参数（避免"假旋钮"）。
        //     若将来要做"朝某方向喷"，改用 Cone 并同时设 shape.rotation（见 changes.md「将来扩展」）。

        // —— 渲染：共用材质 + 跟随敌人的排序层级，避免前后穿插 ——
        ParticleSystemRenderer psr = particleObject.GetComponent<ParticleSystemRenderer>();
        if (psr != null)
        {
            psr.material = material;
            psr.renderMode = ParticleSystemRenderMode.Billboard;
            if (spriteRenderer != null)
            {
                psr.sortingLayerID = spriteRenderer.sortingLayerID;
                psr.sortingOrder = spriteRenderer.sortingOrder;
            }
        }

        ps.Emit(particleCount); // ★ 一次性喷发（Emit(Int32) 重载，已确认存在）
        ps.Play();              // 让粒子开始推进生命周期；播完后由 stopAction 自动销毁该物体
    }

    /// ▸ 功能点：ResolveParticleColor（决定粒子颜色）
    ///   是什么：按开关取"敌人当前外观色"或 Inspector 手填色。
    ///   进入条件：SpawnDeathParticles 配置粒子时。
    ///   退出条件：只读查询。
    ///   与其他模块的互动：只读 SpriteRenderer.color（不改它）。
    ///   在本模块中的作用：让骷髅灰白、史莱姆蓝、死灵暗紫**各具其色**——同一套粒子、不同味道。
    private Color ResolveParticleColor()
    {
        if (particleColorFromSprite && spriteRenderer != null)
        {
            Color c = spriteRenderer.color;
            c.a = 1f; // 透明度由粒子自身生命周期淡出，这里固定为不透明
            return c;
        }
        return particleColor;
    }
    #endregion
}
