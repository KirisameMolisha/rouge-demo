using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ▸ 模块：AttackHitbox（攻击判定 —— "这一刀打到了谁"）
///   是什么：攻击方身上的一件"判定器"。在动画的伤害判定窗口内，按本段的形状在身前做一次范围查询，
///           从目标层里找出被打到的对象，逐个走统一入口结算伤害；**同一次挥砍、同一个目标只结算一次**。
///   管什么：每段的判定档（形状 / 尺寸 / 窗口帧 / 伤害）、目标层筛选、本次挥砍的已命中名单去重。
///   不管什么：什么时候出刀（状态机）、什么时候算打完（动画事件）、扣血与死亡怎么写（Entity 基类）。
///   依赖组件（必须与它同挂在一个物体上）：PlayerAnimation —— 用来查"本段播到几成"与"帧→进度"换算。
///   目录归属：Battle 场景 → Combat 战斗系统 → 攻击判定模块（M2② 建立）。
///   扩展方式：加形状 = 在 AttackSegmentProfile.HitShape 加枚举值 + 在 QueryByShape 里加一个分支；
///             换目标 = 改 targetLayers（默认只勾 Enemy）。
///   怎么"看"范围：Scene 视图里选中本物体 → 编辑模式画 previewSegment 指定的那一段；
///             运行时一出刀就自动画"当前段"，且**判定窗口打开的那几帧变亮红色**（不用选中也看得见）。
///   为什么不做独立冷却：攻击动画时长本身就是最短间隔（前提＝攻击承诺 + 攻击不可取消，
///             防"同一刀重复结算"靠本类的去重名单，不靠冷却。
/// </summary>
[DisallowMultipleComponent]
public class AttackHitbox : MonoBehaviour
{
    #region ▸ 策划调参区（数值全部可在这里调）
    [Header("★★策划调参★★：目标筛选（判定打谁）")]
    [Tooltip("判定要从哪些层里找目标。默认只勾 Enemy —— 不勾 Player 就不可能打到自己；" +
             "漏勾会导致『明明砍到了却不掉血』")]
    [SerializeField] private LayerMask targetLayers;

    [Header("★★策划调参★★：每段攻击的判定档（顺序 = 连段号 1 / 2 / 3）")]
    [Tooltip("一行 = 一段攻击。形状 / 尺寸 / 判定窗口帧 / 伤害都在这里改；" +
             "按动画表现配——某段用扇形、某段用矩形都可以")]
    [SerializeField] private AttackSegmentProfile[] segments = new AttackSegmentProfile[3];
    #endregion

    #region ▸ 调试区（排查"打不到"用的观察窗，不影响任何判定逻辑）
    [Header("★★调试★★（不影响玩法）")]
    [Tooltip("勾选后：每次判定窗口开/关时向控制台发一条日志，用于确认窗口落在动画的哪几帧")]
    [SerializeField] private bool logWindowDebug = false;

    [Tooltip("Scene 视图里预览第几段的判定范围（1/2/3）。编辑模式下选中角色就能看到；" +
             "调形状时把它切到对应段，对着角色动作比对『看起来打到哪』")]
    [SerializeField] private int previewSegment = 1;

    [Tooltip("非运行时预览时角色朝右（true）/ 朝左（false）。运行时一律以真实朝向为准，本开关只管编辑模式")]
    [SerializeField] private bool previewFacingRight = true;
    #endregion

    #region ▸ 模块初始化
    private PlayerAnimation playerAnimation;      // 动画模块：提供"本段播到几成"与"帧→进度"换算
    private ContactFilter2D filter;               // 查询过滤器：把"只看目标层、不看触发器"固化成一份设置
    private readonly List<Collider2D> hitBuffer = new List<Collider2D>();          // 查询结果缓存（复用以避免每次查询产生垃圾回收）
    private readonly HashSet<IDamageable> hitThisSwing = new HashSet<IDamageable>(); // 本次挥砍已结算过的目标（去重名单）
    private int lastLoggedSegment = -1;           // 调试用：上一次打印日志的段号（避免逐帧刷屏）
    private bool lastLoggedWindowOpen = false;    // 调试用：上一次打印时窗口是否开着
    private bool swingActive;                     // 是否正在一次挥砍中（供 Scene 视图可视化判断"要不要画"）
    private int activeSegment = -1;               // 本次挥砍正出到第几段（供可视化画"当前段"）
    private bool windowOpen;                     // 本帧判定窗口是否打开（供可视化换颜色）

    /// ▸ 功能点：Awake（抓引用 + 固化查询过滤器）
    ///   是什么：找到动画模块，并把"只看目标层、忽略触发器"这份筛选条件预先装好一份复用。
    ///   进入条件：进入 Play 时由 Unity 自动调用一次。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：GetComponent&lt;PlayerAnimation&gt;（同一物体上）；不做任何反向通知。
    ///   在本模块中的作用：把每次判定都要用的东西提前备好，判定那一帧只做查询与结算。
    private void Awake()
    {
        playerAnimation = GetComponent<PlayerAnimation>();

        // 过滤器 = 一份"筛选条件"：①按层筛（targetLayers）②忽略触发器（只认实体碰撞体）
        filter = new ContactFilter2D();
        filter.useTriggers = false;
        filter.useLayerMask = true;
        filter.layerMask = targetLayers;

        // 配置自检：目标层没勾 → 无论怎么挥刀都打不到人（静默失败最难查，提前喊出来）
        if (targetLayers.value == 0)
        {
            Debug.LogWarning("[AttackHitbox] 目标层（targetLayers）一个都没勾，攻击将永远打不到任何目标。"
                             + "请在 Inspector 的『策划调参』区勾上 Enemy 层。");
        }
    }
    #endregion

    #region ▸ 功能点：挥砍的开始与结束（BeginSwing / EndSwing）
    /// ▸ 功能点：BeginSwing（开始一次新的挥砍）
    ///   是什么：把"本次挥砍已经打过谁"的名单清空，并标记"正在挥砍"。
    ///   进入条件：每一次挥砍开始时——攻击状态进入时（第一段）、以及段与段之间接续时（第 2/3 段）。
    ///   退出条件：一次性动作（由 EndSwing 收尾）。
    ///   与其他模块的互动：由攻击状态类调用；本模块只维护自己的名单与标记。
    ///   在本模块中的作用：**去重的另一半**。判定窗口内有多帧，每帧都会查出同一批目标，
    ///                     若不清名单就会在窗口内反复结算——那表现就是"一刀秒杀"。
    ///                     （"正在挥砍"这个标记只服务于 Scene 视图可视化，不参与判定。）
    public void BeginSwing()
    {
        hitThisSwing.Clear();
        swingActive = true;
        activeSegment = -1;
        windowOpen = false;
    }

    /// ▸ 功能点：EndSwing（本次挥砍结束）
    ///   是什么：把"正在挥砍"标记清掉——用于 Scene 视图可视化判断"要不要画当前段"。
    ///   进入条件：攻击状态退出时（一套连招打完/断开，回待机）。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：由攻击状态类（PlayerAttackState.Exit）调用。
    ///   在本模块中的作用：让可视化"出刀才显示"，不在平时白占画面。
    ///   注意：**它不影响判定**——判定该不该发生只看动画进度是否在窗口内。
    public void EndSwing()
    {
        swingActive = false;
        windowOpen = false;
    }
    #endregion

    #region ▸ 功能点：Detect（本帧做一次命中判定）
    /// ▸ 功能点：Detect（本帧做一次命中判定）
    ///   是什么：判断"本帧是否落在本段的伤害判定窗口内"——是，就按本段形状做一次范围查询并结算；
    ///           否，直接返回（**窗口外一帧都不查物理**）。
    ///   进入条件：攻击状态每帧调用一次（由 PlayerAttackState.Update 调）。
    ///   退出条件：一次性动作（每帧各调一次）。
    ///   与其他模块的互动：向 PlayerAnimation 查进度与换算窗口；
    ///                     命中的目标走 IDamageable.TakeDamage（与 M2.5 完全同一条结算链路）。
    ///   在本模块中的作用：本模块的主入口——把"动画播到哪一帧"翻译成"这一刻该不该判定"。
    ///   参数：
    ///     comboIndex —— 当前第几段（1 起，与动画段号一致）
    ///     facingSign —— 当前朝向（+1 朝右 / -1 朝左），判定范围的朝向基准
    public void Detect(int comboIndex, int facingSign)
    {
        AttackSegmentProfile profile = GetSegmentProfile(comboIndex);
        if (profile == null || playerAnimation == null)
        {
            return; // 该段没配判定档（或动画模块缺失）：不判定，不报错
        }

        // 记录给 Scene 视图可视化用（纯观察数据，不参与判定）
        activeSegment = comboIndex;
        windowOpen = false;

        // ① 本段还没开始播（还在切换中）→ 进度不可用，不判定（避免误读上一段的进度）
        float progress = playerAnimation.GetAttackSegmentProgress(comboIndex);
        if (progress < 0f)
        {
            return;
        }

        // ② 把"第 X~Y 帧"换算成本段的进度区间：帧写在 Inspector 上，动画变速后相对位置不变
        float startProgress;
        float endProgress;
        if (!playerAnimation.TryConvertFramesToProgress(comboIndex, profile.hitWindowStartFrame,
                                                       profile.hitWindowEndFrame, out startProgress, out endProgress))
        {
            return;
        }

        // ③ 本帧在窗口内吗？不在就直接返回（这就是"只在窗口帧区间内做查询"的落点）
        bool inWindow = progress >= startProgress && progress < endProgress;
        windowOpen = inWindow; // 可视化：窗口打开的那几帧，Scene 视图里的范围框会变亮红
        if (logWindowDebug)
        {
            LogWindowState(comboIndex, inWindow);
        }
        if (!inWindow)
        {
            return;
        }

        // ④ 在窗口内 → 做一次范围查询并结算（以玩家为原点、朝向为基准，每帧只查一次）
        Vector2 origin = transform.position;
        Vector2 faceDir = new Vector2(facingSign >= 0 ? 1f : -1f, 0f);
        QueryByShape(origin, faceDir, profile);
    }
    #endregion

    #region ▸ 功能点：范围查询（两种形状）
    /// ▸ 功能点：QueryByShape（按本段配置的形状做一次查询）
    ///   是什么：把形状中心推到角色身前（forwardOffset），再按形状查一次候选；扇形多一步角度过滤。
    ///   进入条件：Detect 判定"本帧在窗口内"时调用。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：只读物理世界（Physics2D 查询）；命中后交给 ApplyDamage。
    ///   在本模块中的作用：判定范围的落点——"打得到谁"完全由这里的形状与尺寸决定。
    private void QueryByShape(Vector2 origin, Vector2 faceDir, AttackSegmentProfile profile)
    {
        Vector2 center = origin + faceDir * profile.forwardOffset; // 形状中心 = 角色身前 forwardOffset 处
        hitBuffer.Clear();

        if (profile.shape == AttackSegmentProfile.HitShape.Sector)
        {
            // 扇形 = 先查一个圆（半径够大就"可能命中"），再用"朝向夹角"把身后的筛掉
            int count = Physics2D.OverlapCircle(center, profile.radius, filter, hitBuffer);
            // 张角的一半换算成余弦阈值：目标方向与朝向的夹角 ≤ 半张角 → 点积 ≥ cos(半张角)
            float halfAngleCos = Mathf.Cos(profile.angle * 0.5f * Mathf.Deg2Rad);
            for (int i = 0; i < count; i++)
            {
                Vector2 to = (Vector2)hitBuffer[i].bounds.center - center;
                if (to.sqrMagnitude > 0.0001f)
                {
                    // 角度过滤：目标在"朝向 ± 半张角"之外（含正后方）→ 不算命中
                    if (Vector2.Dot(to.normalized, faceDir) < halfAngleCos)
                    {
                        continue;
                    }
                }
                ApplyDamage(hitBuffer[i], faceDir, profile.damage);
            }
            return;
        }

        // 矩形 = 身前一个方框。角度给 0：角色只有左右朝向，方框跟着朝向左右平移，不需要旋转
        int boxCount = Physics2D.OverlapBox(center, new Vector2(profile.boxWidth, profile.boxHeight),
                                           0f, filter, hitBuffer);
        for (int i = 0; i < boxCount; i++)
        {
            ApplyDamage(hitBuffer[i], faceDir, profile.damage);
        }
    }

    /// ▸ 功能点：ApplyDamage（给一个候选目标结算伤害）
    ///   是什么：先确认它挂了"可被打"标签、且本次挥砍还没打过它，然后走统一入口 TakeDamage。
    ///   进入条件：范围查询查到候选碰撞体后，逐个调用。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：调用 IDamageable.TakeDamage —— **攻击方只认接口、不认具体类型**
    ///                     （换成木桶 / 精英怪，本文件一行都不用改）。
    ///   在本模块中的作用：把"查到的东西"变成"真的扣血"，并在这里完成去重。
    private void ApplyDamage(Collider2D targetCollider, Vector2 knockbackDir, int damage)
    {
        // 标签在碰撞体所在物体或它的父物体上（碰撞体挂子物体也能正确找到）
        IDamageable target = targetCollider.GetComponentInParent<IDamageable>();
        if (target == null)
        {
            return; // 这一层上有物体没挂"可被打"标签（如纯装饰物）：跳过，不报错
        }
        if (hitThisSwing.Contains(target))
        {
            return; // 本次挥砍已经打过它 → 不重复结算（窗口内多帧的重复命中在这里被挡掉）
        }

        hitThisSwing.Add(target);
        target.TakeDamage(damage, knockbackDir); // 击退方向本期只占位、不产生位移（留 M3）
    }
    #endregion

    #region ▸ 工具方法
    /// ▸ 功能点：GetSegmentProfile（取某一段的判定档）
    ///   是什么：按段号（1 起）从配置表里取那一行；越界或没配返回 null。
    ///   进入条件：Detect 每帧调用一次。
    ///   退出条件：只读查询。
    ///   在本模块中的作用：把"段号"与"Inspector 上的那一行"对应起来（顺序不能错）。
    private AttackSegmentProfile GetSegmentProfile(int comboIndex)
    {
        if (segments == null || comboIndex < 1 || comboIndex > segments.Length)
        {
            return null;
        }
        return segments[comboIndex - 1];
    }

    /// ▸ 功能点：LogWindowState（窗口开/关时打印一条日志）
    ///   是什么：只在"窗口状态发生变化"的那一帧打印，用于核对窗口落在动画的哪几帧，不刷屏。
    ///   进入条件：logWindowDebug 勾选时，每帧判定后调用。
    ///   退出条件：无（只读打印）。
    ///   在本模块中的作用：把"打不到"这类问题定位到具体帧的排查手段。
    private void LogWindowState(int comboIndex, bool inWindow)
    {
        if (comboIndex == lastLoggedSegment && inWindow == lastLoggedWindowOpen)
        {
            return;
        }
        lastLoggedSegment = comboIndex;
        lastLoggedWindowOpen = inWindow;
        Debug.Log("[攻击判定] 第 " + comboIndex + " 段 判定窗口 " + (inWindow ? "开" : "关"));
    }
    #endregion

    #region ▸ 编辑器可视化（在 Scene 视图里画出判定范围；只画不看，不参与任何判定）
    /// ▸ 功能点：OnDrawGizmosSelected / OnDrawGizmos（Scene 视图绘制判定范围）
    ///   是什么：把"本段判定档"的形状按当前朝向画到 Scene 视图里——青色线框 = 判定范围，
    ///           **亮红色 = 判定窗口正开着（这几帧真的能打到人）**。
    ///   进入条件：Scene 视图渲染时——编辑模式下物体被选中画"预览段"；运行时一出刀就自动画"当前段"。
    ///   退出条件：无（只读绘制，不写任何数据）。
    ///   与其他模块的互动：只读自身配置与 PlayerFacing 的朝向，不调用任何人。
    ///   在本模块中的作用：把"看不见的判定数字"变成"看得见的形状"——调手感时最直接的辅助：
    ///                     形状画得离角色太近/太远、太宽/太窄，一眼就能看出该改哪个数字。
    ///   注意：Gizmos 只是**编辑器里的辅助线**，运行时玩家看不到，也不影响判定结果。
    private void OnDrawGizmosSelected()
    {
        if (Application.isPlaying && swingActive)
        {
            return; // 运行时正在出刀：交给 OnDrawGizmos 画"当前段"，避免同一帧画两遍
        }
        int maxSegment = segments != null ? segments.Length : 1;
        DrawHitboxGizmo(Mathf.Clamp(previewSegment, 1, Mathf.Max(1, maxSegment)), false);
    }

    private void OnDrawGizmos()
    {
        if (!Application.isPlaying || !swingActive || activeSegment < 1)
        {
            return; // 只有"运行时正在出刀"才自动画：平时不占画面（编辑模式请看 OnDrawGizmosSelected）
        }
        DrawHitboxGizmo(activeSegment, windowOpen);
    }

    /// ▸ 功能点：DrawHitboxGizmo（画一段的判定范围）
    ///   是什么：按本段判定档画形状——扇形画"两条边界射线 + 一段圆弧"，矩形画一个线框方框；
    ///           形状中心（距离从这个点起算）再点一个小圈标出来。
    ///   进入条件：上面两个绘制回调调用。
    ///   退出条件：一次性绘制。
    ///   与其他模块的互动：取朝向时——运行时读 PlayerFacing 的真实朝向；编辑模式读 previewFacingRight。
    ///   在本模块中的作用：可视化主体。**用的是与判定完全相同的参数与中心点**，
    ///                     所以"看到的"就是"判定的"，不会出现两套口径。
    ///   参数：segmentIndex —— 画第几段（1 起）；highlight —— true 表示"判定窗口正打开"（画成亮红）
    private void DrawHitboxGizmo(int segmentIndex, bool highlight)
    {
        AttackSegmentProfile profile = GetSegmentProfile(segmentIndex);
        if (profile == null)
        {
            return; // 该段没配判定档：没有东西可画
        }

        Vector2 faceDir = new Vector2(ResolveFacingSign() >= 0 ? 1f : -1f, 0f);
        Vector2 origin = transform.position;
        Vector2 center = origin + faceDir * profile.forwardOffset; // 与判定逻辑同一个"形状中心"，口径一致

        // 颜色即状态：亮红 = 判定窗口开着（此刻能打到人）；青蓝 = 只是范围预览
        Gizmos.color = highlight ? new Color(1f, 0.2f, 0.1f, 1f) : new Color(0.25f, 0.9f, 1f, 0.9f);

        if (profile.shape == AttackSegmentProfile.HitShape.Sector)
        {
            // 扇形 = 两条边界射线 + 一段圆弧。Gizmos 只能画线段，所以把圆弧拆成若干小段
            float halfAngle = profile.angle * 0.5f;
            int steps = Mathf.Clamp(Mathf.RoundToInt(profile.angle / 6f), 4, 60); // 每 6 度一小段
            Vector2 prev = center + Rotate(faceDir, -halfAngle) * profile.radius;
            Gizmos.DrawLine(center, prev); // 起始边界射线
            for (int i = 1; i <= steps; i++)
            {
                float angle = -halfAngle + profile.angle * (i / (float)steps);
                Vector2 next = center + Rotate(faceDir, angle) * profile.radius;
                Gizmos.DrawLine(prev, next); // 圆弧
                prev = next;
            }
            Gizmos.DrawLine(center, prev); // 结束边界射线
            Gizmos.DrawWireSphere(center, 0.06f); // 形状中心（半径从这里量）
            return;
        }

        // 矩形：角度恒为 0（角色只有左右朝向），画成贴地的薄盒子，避免在 Scene 视图的透视里被压扁看不见
        Gizmos.DrawWireCube(center, new Vector3(profile.boxWidth, profile.boxHeight, 0.02f));
        Gizmos.DrawWireSphere(center, 0.06f); // 形状中心
    }

    /// ▸ 功能点：ResolveFacingSign（取"画框时按哪个方向"）
    ///   是什么：运行时用角色真实朝向；非运行时用调试开关 previewFacingRight。
    ///   进入条件：绘制时调用。
    ///   退出条件：只读查询。
    ///   在本模块中的作用：让编辑模式的预览也能看左右两侧——运行期朝向是算出来的，编辑模式里还不存在。
    private int ResolveFacingSign()
    {
        if (Application.isPlaying)
        {
            PlayerFacing facing = GetComponent<PlayerFacing>();
            if (facing != null)
            {
                return facing.FacingSign;
            }
        }
        return previewFacingRight ? 1 : -1;
    }

    /// ▸ 功能点：Rotate（把方向向量绕原点转一个角度）
    ///   是什么：纯数学的小工具——给"画扇形圆弧"用（Gizmos 没有现成的扇形接口）。
    ///   进入条件：绘制扇形时逐段调用。
    ///   退出条件：无（纯函数）。
    ///   在本模块中的作用：让扇形边界落在"朝向 ± 半张角"上，和判定里的角度过滤用同一套算法。
    private static Vector2 Rotate(Vector2 v, float degrees)
    {
        float rad = degrees * Mathf.Deg2Rad;
        float cos = Mathf.Cos(rad);
        float sin = Mathf.Sin(rad);
        return new Vector2(v.x * cos - v.y * sin, v.x * sin + v.y * cos);
    }
    #endregion
}
