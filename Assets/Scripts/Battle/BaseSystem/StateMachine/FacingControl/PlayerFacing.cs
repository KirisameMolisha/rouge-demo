using UnityEngine;

/// <summary>
/// ▸ 模块：PlayerFacing（玩家朝向模块）
///   是什么：决定角色"面向左还是面向右"，并翻 SpriteRenderer 的左右镜像。
///   管什么：只负责朝左/朝右（2.5D 横版素材只有左右两向；上下方向素材 M1 后按需扩展）。
///   不管什么：移动（PlayerMovement）、动画状态（PlayerAnimation/状态机）。
///   朝向规则（策划定稿）：两个输入各自独立生效——
///      ① AD 键（含左右方向键）：按 A 朝左、按 D 朝右（纯 W/S 上下走不改变朝向）；
///      ② 鼠标点击（鼠标左键）：点击点在角色右侧则朝右、左侧则朝左（点击同侧则不变）。
///   依赖组件：SpriteRenderer（本物体上）。
///   备注：M2 的"攻击朝向"会复用本模块（攻击时若点击在另一侧，先转向再出刀）。
/// </summary>
[DisallowMultipleComponent]
public class PlayerFacing : MonoBehaviour
{
    #region ▸ 系统标定区（素材校准，非玩法数值）
    [Header("★★系统标定★★：素材朝向（M1 实测后确定）")]
    [Tooltip("素材原始姿势是否面朝右？true=面朝右（实测确认：Idle/Walk 基础动画均朝右）。翻转逻辑以此为准")]
    [SerializeField] private bool spriteFacesRight = true;

    [Tooltip("点按判定死区：点击点与角色横坐标相差小于该值，视为点在身上，不转向")]
    [SerializeField] private float clickDeadZone = 0.1f;
    #endregion

    #region ▸ 核心数据
    /// <summary>当前朝向：+1=朝右，-1=朝左（供其他模块读取，如攻击扇形判断）</summary>
    public int FacingSign { get; private set; } = 1;
    #endregion

    #region ▸ 功能点：SetFacingInputEnabled（朝向输入开关——攻击等"动作承诺"期间用）
    /// ▸ 功能点：SetFacingInputEnabled（开/关"朝向输入"）
    ///   是什么：关闭后，本模块不再读取任何朝向输入（AD 键、鼠标点击都不再改变朝向）——
    ///           相当于把方向盘锁住；再打开时恢复响应。
    ///   进入条件：进入攻击等"一旦起手就必须做完"的状态时关闭（由该状态族基态调用）。
    ///   退出条件：离开该状态族时打开（由该状态族的 Exit 调用）。
    ///   与其他模块的互动：只影响本模块的输入处理，不改 FacingSign、不动画面——
    ///                     所以"锁住"期间朝向冻结在当前值，不会自己变。
    ///   在本模块中的作用：解决"攻击中点击另一侧导致出刀方向被改"的问题——
    ///                     转向不再由输入驱动，而由状态层决定何时允许。
    public void SetFacingInputEnabled(bool enabled)
    {
        facingInputEnabled = enabled;
    }
    #endregion

    #region ▸ 功能点：SetMirrorEnabled（镜像开关——跑步状态用）
    /// ▸ 功能点：SetMirrorEnabled（关/开 左右镜像翻转）
    ///   是什么：走路/待机靠 flipX 镜像一张素材；跑步的左/右循环与转身用的是**两套真实素材**
    ///           （RunningLeft/RunningRight/TurnLeft/TurnRight），跑步期间必须**关闭镜像**（否则左跑素材会被翻反）。
    ///   进入条件：状态层换状态时调用（跑族进入时关、其他状态进入时开）。
    ///   退出条件：一次性设置。
    ///   与其他模块的互动：调用方是各状态类；关闭时会立即把 flipX 复位为 false（素材自带方向）。
    ///   在本模块中的作用：解决"镜像素材"与"双素材"共存冲突的总开关——这是跑步引入的新维度。
    public void SetMirrorEnabled(bool enabled)
    {
        canMirror = enabled;
        if (enabled)
        {
            ApplyFlip(); // 按当前朝向重新翻转（如刹车时恢复朝向显示）
        }
        else
        {
            spriteRenderer.flipX = false; // 跑步素材自带方向，不做镜像
        }
    }
    #endregion

    #region ▸ 模块初始化
    private SpriteRenderer spriteRenderer;
    private Transform selfTransform;
    private bool canMirror = true; // 镜像开关：走路/待机开，跑步关（跑族用双素材）
    private bool facingInputEnabled = true; // 朝向输入开关：默认响应；攻击族进入时关闭（见 SetFacingInputEnabled）

    private void Awake()
    {
        spriteRenderer = GetComponent<SpriteRenderer>();
        selfTransform = transform;
        FacingSign = spriteFacesRight ? 1 : -1; // 初始朝向：与素材默认方向一致
        ApplyFlip();
    }
    #endregion

    #region ▸ 调试区（排查朝向用的观察窗，不影响任何逻辑）
    [Header("★★调试★★（不影响玩法）")]
    [Tooltip("勾选后：角色每次切换为面向右侧时向控制台发一条日志，用于排查左跑时串帧朝右的问题")]
    [SerializeField] private bool logFacingDebug = false;
    private bool lastLoggedRight = true; // 上次是否已处于右侧（避免每帧刷屏，只在"切换瞬间"打印）
    #endregion

    #region ▸ 功能点：Tick（朝向输入监听 —— 由组合根显式驱动，每帧一次）
    /// ▸ 功能点：Tick（朝向输入监听）
    ///   是什么：检查两种朝向输入——AD 键与鼠标点击；满足任一就调用 Face(±1) 翻面。
    ///   ⚠️ **为什么从 `Update()` 改成 `Tick()`（R2a 修复，2026-09-23）**：
    ///       Unity 按**组件顺序**隐式调用 `Update()`，实测 Joanna 上是
    ///       `PlayerBehaviour`(6) → `PlayerMovement`(7) → **`PlayerFacing`(8)** → `PlayerAnimation`(9)。
    ///       于是 `PlayerBehaviour.Update()` 里那句 `SyncFacing(Facing.FacingSign)` 读到的
    ///       是**上一帧的旧朝向**，而本帧的新朝向要等 `PlayerFacing.Tick()`（原先的 `Update()`）才写入
    ///       → **`facingDir` 参数永远滞后 `FacingSign` 一帧**。
    ///       表现就是用户报的 R2a：**反向起跑那一帧动画器拿到旧方向 → 先朝左闪一下**。
    ///       改为由 `PlayerBehaviour` **显式按序调用**（`Facing.Tick()` → `SyncFacing()` → `fsm.Update()`）
    ///       → **同帧一致**，且不再依赖脆弱的隐式脚本顺序（组件增删会改变顺序）。
    ///   进入条件：由 `PlayerBehaviour.Update()` 每帧调用**一次**。
    ///   退出条件：无（常驻；不点击、不按 A/D 时保持当前朝向）。
    ///   与其他模块的互动：与 PlayerMovement 读同一输入轴（Horizontal），横向数据一致；
    ///                    只修改自身的 SpriteRenderer.flipX，不打扰移动与动画。
    ///   在本模块中的作用：朝向的唯一决策入口——这里读输入、判左右，别处只消费 FacingSign。
    public void Tick()
    {
        // 调试日志：角色"变为朝右"的瞬间打印（含时间戳，供比对动画帧）
        if (logFacingDebug)
        {
            bool rightNow = FacingSign > 0;
            if (rightNow && !lastLoggedRight)
            {
                Debug.Log("[朝向调试] 角色切换为面向右侧 @ Time=" + Time.time.ToString("F3"));
            }
            lastLoggedRight = rightNow;
        }
        // 朝向锁定：攻击等"动作承诺"期间不响应任何朝向输入（鼠标与键盘一视同仁）
        if (!facingInputEnabled)
        {
            return;
        }

        // 输入一：AD 键（横向输入非零才生效；W/S 不改变朝向）
        float horizontal = Input.GetAxisRaw("Horizontal");
        if (horizontal < -clickDeadZone)
        {
            Face(-1);
            return;
        }
        if (horizontal > clickDeadZone)
        {
            Face(1);
            return;
        }

        // 输入二：鼠标点击（点击瞬间判定一次）
        ApplyClickFacing();
    }

    /// ▸ 功能点：ApplyClickFacing（按鼠标点击位置决定一次朝向）
    ///   是什么：把"点击点在角色右侧就朝右、左侧就朝左"这段判定单独成一个方法，供两处复用。
    ///   进入条件：① PlayerFacing.Tick 每帧调用（常规转向，由 PlayerBehaviour 显式驱动）；
    ///             ② 攻击起手瞬间由 PlayerState.TryStartAttack 调用——
    ///                保证"点击在另一侧时先转向、再出刀"，且不受两脚本执行先后顺序影响。
    ///   退出条件：一次性判定（有点击才动作）。
    ///   与其他模块的互动：只改自身朝向；被 TryStartAttack 调用以实现"出刀方向 = 点击侧"。
    ///   在本模块中的作用：让"点击决定朝向"成为可复用的公开动作，而不是埋在 Update 里。
    public void ApplyClickFacing()
    {
        if (!Input.GetMouseButtonDown(0))
        {
            return;
        }
        // 屏幕坐标 → 世界坐标（正交相机可直接用），与角色横坐标比大小判断左右
        Vector3 mouseWorld = Camera.main.ScreenToWorldPoint(Input.mousePosition);
        float dx = mouseWorld.x - selfTransform.position.x;
        if (dx > clickDeadZone) Face(1);
        else if (dx < -clickDeadZone) Face(-1);
        // 点在身上（|dx| 很小）→ 不转向
    }
    #endregion

    #region ▸ 功能点：朝向翻转执行
    /// ▸ 功能点：Face（设定朝向并翻面）
    ///   是什么：按目标朝向更新 FacingSign，并设置 SpriteRenderer.flipX（同侧调用不重复翻面）。
    ///   进入条件：朝向输入判定"需要改变方向"时。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：FacingSign 未来被攻击判定（扇形判断的基准方向）读取。
    ///   在本模块中的作用：落地点——数据（FacingSign）与表现（flipX）在此一次性对齐。
    private void Face(int sign)
    {
        if (FacingSign == sign) return; // 已是同侧：不重复翻
        FacingSign = sign;
        ApplyFlip();
    }
    #endregion

    #region ▸ 功能点：左右镜像应用
    /// ▸ 功能点：ApplyFlip（把朝向反映到画面）
    ///   是什么：根据"要朝右"与"素材默认朝哪边"，计算 flipX 值。
    ///   进入条件：Awake 时 + Face() 每次改变时。
    ///   退出条件：仅刷新 renderer 属性。
    ///   与其他模块的互动：无（纯表现）。
    ///   在本模块中的作用：把数据朝向翻译成人眼能看到的左右转身。
    private void ApplyFlip()
    {
        if (!canMirror)
        {
            return; // 跑族关闭镜像：素材自带方向，不参与 flipX
        }
        bool shouldFaceRight = FacingSign > 0;
        // 素材默认朝右(true=朝右)时：要朝右则不用翻转 -> flipX = (shouldFaceRight != spriteFacesRight)
        spriteRenderer.flipX = (shouldFaceRight != spriteFacesRight);
    }
    #endregion
}
