using UnityEngine;

/// <summary>
/// Y-Sorting 深度排序（2.5D 纸片人的"排队"规则）：世界 Y 越小的对象越靠前（后画、挡住别人）
/// 兜底方案（AGENTS/02-系统说明.md §5.1）：若全局 Transparency Sort Mode 未生效，用本组件按 -y*100 计算绘制顺序
/// 依赖组件：SpriteRenderer
/// 用法：挂到所有需要按 Y 排序的物体上（玩家/敌人/道具/门等）
/// </summary>
public class YSort : MonoBehaviour
{
    [Header("★★系统标定★★")]
    [Tooltip("1 个世界单位对应多少排序层级（越大排序越精细）")]
    [SerializeField] private float unitsToOrder = 100f;

    private SpriteRenderer spriteRenderer;
    private Transform cachedTransform;      // 缓存自身 Transform（每帧要用；顺便让"组件已销毁"能被判空拦下）
    private bool missingDependencyWarned;   // 只在第一次缺依赖时喊一声，避免每帧刷屏

    private void Awake()
    {
        spriteRenderer = GetComponent<SpriteRenderer>();
        cachedTransform = transform;
    }

    private void LateUpdate()
    {
        // 防御性判空：本组件挂到了没有 SpriteRenderer 的物体上（或渲染器 / 自身已被销毁）时，
        // 直接跳过本次排序——**不再抛空引用异常**。既有行为（有渲染器时照常排序）完全不变。
        if (spriteRenderer == null || cachedTransform == null)
        {
            WarnMissingDependencyOnce();
            return;
        }

        // 取负号：Y 越大（画面越"后"）越先画（sortingOrder 越小）；Y 越小越后画、盖住后面的
        spriteRenderer.sortingOrder = Mathf.RoundToInt(-cachedTransform.position.y * unitsToOrder);
    }

    /// ▸ 功能点：WarnMissingDependencyOnce（缺依赖时只提醒一次）
    ///   是什么：本组件缺 SpriteRenderer（或自身已销毁）时，向控制台发**一条**警告，说明"本物体的 Y 排序不生效"。
    ///   为什么必须有这条：判空之后异常没了，问题就变成**静默失效**——物体不会按 Y 排前后，却毫无提示
    ///           （与 AttackHitbox 的"目标层没勾"警告同一口径：配置错误必须自己喊出来）。
    ///   进入条件：LateUpdate 判定依赖缺失时；靠 missingDependencyWarned 保证只喊一次。
    ///   退出条件：一次性（本次 Play 内不再重复）。
    ///   与其他模块的互动：无（纯日志，不改任何数据、不影响判定与渲染）。
    private void WarnMissingDependencyOnce()
    {
        if (missingDependencyWarned)
        {
            return;
        }
        missingDependencyWarned = true;

        if (spriteRenderer == null)
        {
            Debug.LogWarning("[YSort] " + name + " 上没有 SpriteRenderer，Y 排序不会生效（本组件已跳过，不再报错）。"
                             + "请给它加一个 SpriteRenderer，或从该物体上移除 YSort 组件。");
        }
        else
        {
            Debug.LogWarning("[YSort] " + name + " 的 Transform 已失效（物体可能正在被销毁），Y 排序已跳过。");
        }
    }
}
