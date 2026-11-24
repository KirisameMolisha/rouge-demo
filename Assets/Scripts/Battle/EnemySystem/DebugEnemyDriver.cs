using UnityEngine;

/// <summary>
/// ▸ 模块：DebugEnemyDriver（敌人演示键 —— **临时验收件**）
///   是什么：B0 做完敌人实体后，"它还不会自己行动"（AI 属 B1），所以用数字键 1~6 手动下达指令，
///           把五套动画与伤害/死亡链路当场演出来。用户 2026-09-19 拍板用数字键演示。
///   管什么：读键盘 → 调 EnemyEntity 的决策层入口（Command* / TakeDamage / Kill）。
///   不管什么：动画怎么播（EnemyAnimation）、规则怎么算（Entity）——本文件一行业务规则都没有。
///   ⚠️ 生命周期：**B1 接入真实索敌/追击后删除本文件**（连同场景上挂的组件）。
///   键位（可在 Inspector 改）：
///     1 = 待机 · 2 = 移动 · 3 = 攻击 · 4 = 受击（走真实伤害链路，会扣血）· 5 = 血量归零死亡 ·
///     6 = **测试加血**（把血上限设成 Test Max Hp 并回满——免得几刀就死、测不动）
///   ⚠️ 敌人侧**只有"血量归零"这一种死因**："污染满"是**玩家（角色）独有的机制**，敌人不持有
///      （用户 2026-09-19 验收意见；A1 的 DeathCause.CorruptionFull 仍归玩家侧使用）。
///   依赖组件：EnemyEntity（同物体上）。
///   目录归属：Battle 场景 → EnemySystem 敌人系统（B0 临时件）。
/// </summary>
#if UNITY_EDITOR
[DisallowMultipleComponent]
public class DebugEnemyDriver : MonoBehaviour
{
    #region ▸ 调试调参区（不影响玩法规则）
    [Header("★★调试★★：演示键位（B1 后整件删除）")]
    [SerializeField] private KeyCode keyIdle = KeyCode.Alpha1;
    [SerializeField] private KeyCode keyMove = KeyCode.Alpha2;
    [SerializeField] private KeyCode keyAttack = KeyCode.Alpha3;
    [SerializeField] private KeyCode keyHurt = KeyCode.Alpha4;
    [SerializeField] private KeyCode keyDeathByHp = KeyCode.Alpha5;
    [SerializeField] private KeyCode keyRestoreHp = KeyCode.Alpha6;

    [Tooltip("按 4 时扣多少血（受击演示；敌人满血 100，连按 4 次就会被这套伤害打死——这是预期的）")]
    [SerializeField] private int hurtDamage = 30;

    [Tooltip("按 5 时扣多少血：设成大于满血的数 = 必定血量归零（演示死亡走 HpZero 路径）")]
    [SerializeField] private int lethalDamage = 999;

    [Tooltip("按 6 时把这只怪的血量上限设成该值并回满。测试用——100 血几刀就死、测不动，" +
             "按一下变肉；想改回小数值直接改这里")]
    [SerializeField] private int testMaxHp = 1000;
    #endregion

    #region ▸ 模块初始化
    private EnemyEntity enemy;

    private void Awake()
    {
        enemy = GetComponent<EnemyEntity>();
        if (enemy == null)
        {
            Debug.LogWarning("[DebugEnemyDriver] 本物体上没有 EnemyEntity，演示键不会起作用。");
        }
    }
    #endregion

    #region ▸ 功能点：Update（读演示键）
    /// ▸ 功能点：Update（演示键入口）
    ///   是什么：每帧看 6 个键有没有被按下——按 1~3 切动画状态、按 4/5 走真实伤害链路、按 6 测试加血。
    ///   进入条件：物体启用即每帧执行（B0 验收期）。
    ///   退出条件：B1 删除本组件后不再执行。
    ///   与其他模块的互动：只调用 EnemyEntity 的公开接口（决策层入口 + Entity 的伤害入口）。
    private void Update()
    {
        if (enemy == null)
        {
            return;
        }

        if (Input.GetKeyDown(keyIdle))
        {
            enemy.CommandIdle();
            Debug.Log("[演示键 1] 敌人 → 待机");
        }
        if (Input.GetKeyDown(keyMove))
        {
            enemy.CommandMove();
            Debug.Log("[演示键 2] 敌人 → 移动（B0 只播动画，不会真的位移——位移属 B1）");
        }
        if (Input.GetKeyDown(keyAttack))
        {
            enemy.CommandAttack();
            Debug.Log("[演示键 3] 敌人 → 攻击动作（B0 只播动画，没有出手判定——判定属 B2）");
        }
        if (Input.GetKeyDown(keyHurt))
        {
            enemy.TakeDamage(hurtDamage, Vector2.zero);
            Debug.Log("[演示键 4] 敌人受击：走真实伤害链路（扣血 + 闪色 + 打断当前动画）");
        }
        if (Input.GetKeyDown(keyDeathByHp))
        {
            enemy.TakeDamage(lethalDamage, Vector2.zero);
            Debug.Log("[演示键 5] 敌人受到致死伤害：血量归零 → Kill(HpZero)");
        }
        if (Input.GetKeyDown(keyRestoreHp))
        {
            enemy.SetMaxHp(testMaxHp);   // ①先把血上限抬上去（否则回满也只有 100）
            enemy.SetCurrentHp(testMaxHp); // ②再回满（走 Entity 的血量接口）
            Debug.Log("[演示键 6] 血量上限 -> " + testMaxHp + "，并回满（剩余 HP " + enemy.CurrentHp + "/" + enemy.MaxHp + "）");
        }
    }
    #endregion
}
#else
// Player 构建只保留空壳，避免场景引用变成 Missing Script；调试逻辑不进入正式包。
[DisallowMultipleComponent]
public class DebugEnemyDriver : MonoBehaviour
{
}
#endif
