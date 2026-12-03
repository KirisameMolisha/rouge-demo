using UnityEngine;

/// <summary>
/// 树木静态主帧 + 根节点微幅摇摆（task-113）。
/// 背景：树图集虽然切了 10 帧，但只有第 0 帧有像素；逐帧动画会让树在 11/12 的时间里隐形。
/// 因此树木只使用第 0 帧静态 Sprite，改由本组件对根节点做 ±1.2° 的正弦旋转：
/// - 不改变 SpriteRenderer.sprite，永远不会出现"换帧变空"；
/// - 每棵树按 instanceID 生成独立的周期（3.5~4.5s）与相位，避免整片树同频摆动；
/// - 只旋转根节点，树干底座 BoxCollider2D 的接触范围变化可忽略（±1.2°）。
/// </summary>
[DisallowMultipleComponent]
public class TreeSway : MonoBehaviour
{
    [Header("摇摆参数")]
    [Tooltip("最大摆角（度），默认 ±1.2°")]
    [SerializeField] private float angleDegrees = 1.2f;

    [Tooltip("周期下限（秒）")]
    [SerializeField] private float periodMin = 3.5f;

    [Tooltip("周期上限（秒）")]
    [SerializeField] private float periodMax = 4.5f;

    private float period;
    private float phase;

    private void Awake()
    {
        // 用实例 ID 派生确定性随机：同一实例每次进入 Play 的相位一致，不同树之间互不相同。
        System.Random rng = new System.Random(unchecked(GetInstanceID() * 397) ^ name.GetHashCode());
        period = Mathf.Lerp(periodMin, periodMax, (float)rng.NextDouble());
        phase = (float)rng.NextDouble() * Mathf.PI * 2f;
    }

    private void Update()
    {
        float omega = Mathf.PI * 2f / Mathf.Max(0.1f, period);
        float z = Mathf.Sin(Time.time * omega + phase) * angleDegrees;
        transform.localRotation = Quaternion.Euler(0f, 0f, z);
    }

    private void OnDisable()
    {
        // 退出 Play / 对象池回收时恢复，避免把旋转后的姿态留在场景里。
        transform.localRotation = Quaternion.identity;
    }
}
