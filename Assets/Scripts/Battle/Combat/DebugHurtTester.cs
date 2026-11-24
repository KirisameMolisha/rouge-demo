using UnityEngine;

/// <summary>
/// ▸ 模块：DebugHurtTester（【临时】"揍自己"验收键 —— A1 验收期间用、B2 后删除）
///   是什么：按住 H 键时，每 0.1 秒对自己结算一次伤害——走正式入口 TakeDamage，
///           与真实被打**同一条代码路径**（不是旁路）。
///   为什么需要它：A1 期间场景里还没有任何东西会打玩家（敌人接触伤害属 B2）——
///                 没有它，用户就没法亲手验收"无敌帧 / 受击打断 / 死亡"。
///   ⚠️ 删除时机：B2 接入真实接触伤害后，**整个文件连同 Joanna 上的本组件一起删除**（任务单 §六）。
///   依赖组件：Entity（本物体上；实际是 PlayerBehaviour）——只调用它的公开伤害入口。
///   目录归属：Battle 场景 → Combat 战斗系统（临时验收件，A1 建立、B2 删除）。
/// </summary>
#if UNITY_EDITOR
[DisallowMultipleComponent]
public class DebugHurtTester : MonoBehaviour
{
    #region ▸ 调试区（仅验收用，不影响玩法逻辑）
    [Header("★★调试★★：A1 验收用（B2 后删除）")]
    [Tooltip("触发键：按住时按下面的间隔反复对自己结算伤害（默认 H）")]
    [SerializeField] private KeyCode key = KeyCode.H;

    [Tooltip("每次结算的伤害值。初版 30：与一段普攻一致，满血 100 需要 4 次")]
    [SerializeField] private int damage = 30;

    [Tooltip("按住时的连打间隔（秒）。0.1 秒一次，用于验收'1 秒内只掉一次血'（无敌帧生效）")]
    [SerializeField] private float interval = 0.1f;
    #endregion

    private Entity self;
    private float nextHitTime;

    private void Awake()
    {
        self = GetComponent<Entity>();
    }

    private void Update()
    {
        if (self == null || self.IsDead)
        {
            return; // 没挂实体组件 / 已死亡：不动作
        }
        if (!Input.GetKey(key))
        {
            nextHitTime = 0f; // 松手：重置节奏（下一次按下立刻生效）
            return;
        }
        if (Time.time < nextHitTime)
        {
            return; // 连打节奏未到
        }
        nextHitTime = Time.time + interval;
        self.TakeDamage(damage, Vector2.zero); // 走正式伤害入口（同一条链路）
    }
}
#else
// Player 构建只保留空壳，避免场景引用变成 Missing Script；调试逻辑不进入正式包。
[DisallowMultipleComponent]
public class DebugHurtTester : MonoBehaviour
{
}
#endif
