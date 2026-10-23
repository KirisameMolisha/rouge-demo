using UnityEngine;

/// <summary>
/// ▸ 模块：EnemyProjectileCaster（敌人投射物生成 —— 动画事件驱动）
///   是什么：给"投掷 / 施法"类敌人（Rogue / Warlock）挂的**唯一新增件**——
///           接收投掷动画末尾的 `SpawnProjectile` **动画事件**，在身前生成一枚投射物。
///   为什么独立成这一个类，而不照抄素材包的 `Demo/Scripts/Rogue.cs`（134 行）：
///           原文件里绝大部分是"玩家输入 → 移动 → 动画参数"
///           （`Input.GetAxis` / `Rigidbody2D.velocity` / `SetInteger("AnimState")` / `SetTrigger(...)`）。
///           这些在敌人侧**已有现成落点**：
///             · 输入        → 敌人不需要（由 AI / 外部指令驱动）
///             · 移动 / 朝向 → `EnemyEntity`（CommandMove 等；**位移属 B1**，本类不碰）
///             · 动画参数    → `EnemyAnimation`（SetMoving / PlayAttack / PlayHurt / PlayDeath）
///           照抄会**重复既有能力**，违反项目"如无必要勿增实体"与"子模块互不引用、唯一中转站"。
///           **真正在敌人侧空缺的只有"投射物生成"**，故本类只做这一件。
///   管什么：动画事件 → 生成投射物（位置偏移按朝向镜像）。
///   不管什么：投射物飞多远 / 打谁（属投射物自身组件）、什么时候投（属 AI 决策）。
///   依赖组件：SpriteRenderer（判朝向；缺了则默认朝右，不报错）。
///   目录归属：`Assets/Generated/`（脚本与工具生成物统一放这里）。
///   用法：挂在敌人身上；`projectilePrefab` 挂投射物预制体（如
///         `Assets/Pixel Heroes Pack/Demo/Effects Prefabs/Shuriken.prefab`）。
///         ⚠️ **留空 = 只播动画、不生成投射物**（不报错），方便先跑通动画再接投射物。
///   ⚠️ 素材包投射物脚本 `Effects_Projectile.cs` 的语义注意点（**禁改**，只记录）：
///         它 `OnTriggerEnter2D` 里是"**碰到非 Player 就自毁**"——原为**玩家**投射物；
///         用作敌人投射物时，会"碰到任何非 Player 物体即消失"（含碰到地形/其它敌人）。
///         若要严格的敌人投射物语义，应另做投射物脚本，**不要改素材包**。
/// </summary>
[DisallowMultipleComponent]
public class EnemyProjectileCaster : MonoBehaviour
{
    #region ▸ 策划调参区（数值全部可在这里调）
    [Header("★★策划调参★★：投射物")]
    [Tooltip("投射物预制体。留空 = 只播动画、不生成投射物（不报错）")]
    [SerializeField] private GameObject projectilePrefab;

    [Tooltip("生成位置偏移（相对敌人原点）。x 会按当前朝向镜像——朝右用正值、朝左自动取负")]
    [SerializeField] private Vector3 spawnOffset = new Vector3(0.5f, 0.5f, 0f);

    [Tooltip("生成后是否按朝向水平镜像投射物（让投射物朝敌人面向的方向飞）")]
    [SerializeField] private bool mirrorByFacing = true;

    [Tooltip("投射物生成后多少秒自动销毁（防止没打到东西时永久残留）。0 = 不自动销毁")]
    [SerializeField] private float projectileLifetime = 3f;
    #endregion

    #region ▸ 模块初始化
    private SpriteRenderer spriteRenderer;

    private void Awake()
    {
        spriteRenderer = GetComponent<SpriteRenderer>();
    }
    #endregion

    #region ▸ 功能点：SpawnProjectile（动画事件入口）
    /// ▸ 功能点：SpawnProjectile（生成一枚投射物）
    ///   是什么：在"敌人身前 + spawnOffset"处实例化投射物；按朝向镜像位置与缩放。
    ///   为什么是**动画事件**驱动：出手那一帧由动画本身决定（节拍准确、与动作对齐），
    ///           逻辑层不需要"猜"什么时候该生成——沿用项目既有的"动画事件驱动"做法
    ///           （与玩家侧 toWalk/breakWalk 的 `OnMoveTransitionFinished` 同一套机制）。
    ///   进入条件：投掷 / 施法动画在"出手那一帧"调用（**动画事件名必须是 `SpawnProjectile`**）。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：只读自身 `SpriteRenderer.flipX` 判朝向；不通知任何人。
    ///   在本模块中的作用：把"投掷动作"变成"真的扔出一枚投射物"——表现层的最后半截。
    public void SpawnProjectile()
    {
        if (projectilePrefab == null)
        {
            return; // 没配预制体：只播动画、不生成（不报错）
        }

        int facingSign = ResolveFacingSign();
        Vector3 offset = spawnOffset;
        offset.x *= facingSign; // 朝左时偏移取负 → 从身前另一侧出来

        Vector3 spawnPosition = transform.position + offset;
        GameObject projectile = Instantiate(projectilePrefab, spawnPosition, transform.rotation);

        if (mirrorByFacing)
        {
            Vector3 scale = projectile.transform.localScale;
            scale.x = Mathf.Abs(scale.x) * facingSign; // 保留原大小，只改方向
            projectile.transform.localScale = scale;
        }

        if (projectileLifetime > 0f)
        {
            Destroy(projectile, projectileLifetime); // 兜底：没打到东西也不会永久残留
        }
    }
    #endregion

    #region ▸ 工具方法
    /// ▸ 功能点：ResolveFacingSign（取当前朝向）
    ///   是什么：读 `SpriteRenderer.flipX` 反推朝向（+1 朝右 / -1 朝左）；没有渲染器时默认 +1。
    ///   进入条件：SpawnProjectile 调用。
    ///   退出条件：只读查询。
    ///   与其他模块的互动：无（只读自身渲染器）。
    ///   在本模块中的作用：让投射物"朝敌人面向的方向"飞出，而不是永远朝右。
    ///   注意：敌人侧的朝向翻转属 B1（G2），本轮尚无 EnemyFacing；
    ///         故这里直接读 `flipX`（与素材包原做法一致，且将来接了 EnemyFacing 也不用改）。
    private int ResolveFacingSign()
    {
        if (spriteRenderer == null)
        {
            return 1; // 没有渲染器：默认朝右，不报错
        }
        return spriteRenderer.flipX ? -1 : 1;
    }
    #endregion
}
