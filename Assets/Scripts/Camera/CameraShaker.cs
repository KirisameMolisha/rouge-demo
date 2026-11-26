using Cinemachine;
using UnityEngine;

namespace Rouge.CameraSystem
{
    /// <summary>
    /// 基于 CinemachineImpulseSource 的震屏实现。
    ///
    /// 说明：
    ///   · 2D 俯视角只取 x/y 方向的速度，z 固定 0；
    ///   · 用 unscaledTime 做冷却，暂停/子弹时间下也能正常表现；
    ///   · 真正的“接收端”是挂在 Virtual Camera 上的 CinemachineImpulseListener（由 CameraRig 负责创建）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CameraShaker : MonoBehaviour, ICameraShaker
    {
        [Header("震屏参数")]
        [Tooltip("两次震屏之间的最小间隔（秒），避免连击时抖动叠加成癫痫")]
        [SerializeField] private float cooldown = 0.05f;

        [Tooltip("力度倍率")]
        [SerializeField] private float forceScale = 1f;

        [Tooltip("随机方向里向上/向下的偏置，0 表示完全随机")]
        [Range(0f, 1f)]
        [SerializeField] private float verticalBias = 0.15f;

        private CinemachineImpulseSource impulseSource;
        private float nextShakeTime;

        /// <summary>由 CameraRig 注入已配置好的 ImpulseSource。</summary>
        public void Configure(CinemachineImpulseSource source, float shakeCooldown)
        {
            impulseSource = source;
            cooldown = Mathf.Max(0f, shakeCooldown);
        }

        public void Shake(float force = 1f)
        {
            CinemachineImpulseSource source = ResolveSource();
            if (source == null || !CanShake()) return;

            Vector3 direction = RandomDirection();
            source.GenerateImpulseWithVelocity(direction * (force * forceScale));
        }

        public void ShakeAt(Vector3 position, float force = 1f)
        {
            CinemachineImpulseSource source = ResolveSource();
            if (source == null || !CanShake()) return;

            Vector3 direction = RandomDirection();
            source.GenerateImpulseAtPositionWithVelocity(position, direction * (force * forceScale));
        }

        private bool CanShake()
        {
            float now = Time.unscaledTime;
            if (now < nextShakeTime) return false;

            nextShakeTime = now + cooldown;
            return true;
        }

        private Vector3 RandomDirection()
        {
            float x = Random.Range(-1f, 1f);
            // verticalBias 让抖动方向整体略微偏上，避免俯视角下看起来"只往下砸"
            float y = Random.Range(-1f, 1f) + verticalBias;
            if (Mathf.Abs(x) < 0.01f && Mathf.Abs(y) < 0.01f) x = 1f;

            Vector3 direction = new Vector3(x, y, 0f).normalized;
            return direction;
        }

        private CinemachineImpulseSource ResolveSource()
        {
            if (impulseSource == null) impulseSource = GetComponent<CinemachineImpulseSource>();
            return impulseSource;
        }
    }
}
