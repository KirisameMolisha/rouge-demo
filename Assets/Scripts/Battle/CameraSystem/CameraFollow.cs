using UnityEngine;

/// <summary>
/// 平滑跟随相机：镜头慢慢追目标，而不是瞬间贴上去（M1）
/// 原理：每帧把当前位置向目标位置"推进"一点点（Lerp 插值），距离越近推得越少，画面就会平滑不抖
/// 依赖组件：Camera（要求正交相机，2.5D 方案 A 场景）
/// </summary>
public class CameraFollow : MonoBehaviour
{
    [Header("★★策划调参★★：相机跟随")]
    [Tooltip("要跟随的目标（场景里拖入玩家对象）")]
    [SerializeField] private Transform target;

    [Tooltip("平滑灵敏度：越大跟得越紧越直接；越小越平滑但会拖尾")]
    [SerializeField] private float smoothSpeed = 5f;

    [Header("★★系统标定★★")]
    [Tooltip("相机相对目标的深度偏移（2D 沿屏幕向外看是 z 轴，保持 -10）")]
    [SerializeField] private float zOffset = -10f;

    private void LateUpdate()
    {
        if (target == null)
        {
            return; // 没拖目标就原地不动（避免报错）
        }

        // 目标点 = 玩家位置 + 深度偏移；用 "每帧移动当前距离的 1 - e^(-smoothSpeed·dt)" 的近似写法：Vector3.Lerp
        Vector3 desired = target.position + new Vector3(0f, 0f, zOffset);
        transform.position = Vector3.Lerp(transform.position, desired, smoothSpeed * Time.deltaTime);
    }
}
