using UnityEngine;

namespace Rouge.CameraSystem
{
    /// <summary>
    /// 相机震屏接口。战斗/受击反馈只依赖这个接口，不直接碰 Cinemachine。
    /// </summary>
    public interface ICameraShaker
    {
        /// <summary>按力度触发一次随机方向震屏（1 = 默认力度）。</summary>
        void Shake(float force = 1f);

        /// <summary>在世界坐标 position 处触发一次震屏（用于爆炸/远程命中）。</summary>
        void ShakeAt(Vector3 position, float force = 1f);
    }
}
