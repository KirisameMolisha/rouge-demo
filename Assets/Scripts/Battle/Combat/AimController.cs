using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Rouge.Battle.Combat
{
    /// <summary>
    /// 360° 指针瞄准。只负责算方向/角度，不负责朝向翻转（VisualFacing）和攻击判定（HitResolver）。
    /// 指针在角色中心死区内时保持上一次有效角度，避免角色脚边抖动。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AimController : MonoBehaviour
    {
        [Header("引用")]
        [SerializeField] private Camera aimCamera;
        [SerializeField] private Transform aimOrigin;

        [Header("死区")]
        [Tooltip("指针距角色屏幕中心小于该像素数时，保持上一次角度。")]
        [SerializeField] private float deadZonePixels = 12f;

        [Tooltip("用世界坐标直接喂瞄准点时使用的世界死区。")]
        [SerializeField] private float deadZoneWorld = 0.1f;

        [Header("开关")]
        [SerializeField] private bool aimEnabled = true;
        [SerializeField] private bool readMouseEveryFrame = true;

        private Plane _groundPlane;

        public Vector2 AimDirection { get; private set; }
        public float AimAngle { get; private set; }
        public Vector2 AimWorldPoint { get; private set; }
        public bool HasAim { get; private set; }
        public bool AimEnabled { get { return aimEnabled; } }
        public Transform AimOrigin
        {
            get
            {
                // EditMode 测试不会触发 Awake：属性访问时补齐默认锚点，保证测试与运行时行为一致。
                if (aimOrigin == null)
                {
                    aimOrigin = transform;
                }

                return aimOrigin;
            }
        }

        public event Action<Vector2, float> AimChanged;

        /// <summary>
        /// 幂等地补齐引用与地面平面。Awake 与 EditMode 测试（不触发 Awake）共用同一套初始化逻辑。
        /// </summary>
        public void EnsureInitialized()
        {
            if (aimCamera == null)
            {
                aimCamera = Camera.main;
            }

            if (aimOrigin == null)
            {
                aimOrigin = transform;
            }

            _groundPlane = new Plane(Vector3.forward, aimOrigin.position);
        }

        private void Awake()
        {
            EnsureInitialized();

            AimDirection = Vector2.right;
            AimAngle = 0f;
        }

        private void Update()
        {
            if (!aimEnabled || !readMouseEveryFrame)
            {
                return;
            }

            Mouse mouse = Mouse.current;
            if (mouse == null)
            {
                return;
            }

            SetAimScreenPosition(mouse.position.ReadValue());
        }

        public void SetAimEnabled(bool enabled)
        {
            aimEnabled = enabled;
        }

        /// <summary>用屏幕坐标瞄准（鼠标、虚拟摇杆、UI 指针都走这里）。</summary>
        public void SetAimScreenPosition(Vector2 screenPosition)
        {
            if (!aimEnabled)
            {
                return;
            }

            if (aimCamera == null)
            {
                aimCamera = Camera.main;
            }

            if (aimCamera == null || aimOrigin == null)
            {
                return;
            }

            Vector3 originScreen = aimCamera.WorldToScreenPoint(aimOrigin.position);
            if (originScreen.z < 0f)
            {
                return;
            }

            Vector2 delta = screenPosition - (Vector2)originScreen;
            if (delta.sqrMagnitude < deadZonePixels * deadZonePixels)
            {
                return;
            }

            Vector3 world = ScreenToWorld(screenPosition);
            ApplyAim(new Vector2(world.x, world.y));
        }

        /// <summary>用世界坐标瞄准（手柄右摇杆、测试脚本可用）。</summary>
        public void SetAimWorldPoint(Vector2 worldPoint)
        {
            if (!aimEnabled || aimOrigin == null)
            {
                return;
            }

            Vector2 delta = worldPoint - (Vector2)aimOrigin.position;
            if (delta.sqrMagnitude < deadZoneWorld * deadZoneWorld)
            {
                return;
            }

            ApplyAim(worldPoint);
        }

        /// <summary>直接设置方向（测试/手柄/强制瞄准），会同步 AimWorldPoint。</summary>
        public void SetAimDirection(Vector2 direction)
        {
            if (!aimEnabled || aimOrigin == null || direction.sqrMagnitude <= 0.000001f)
            {
                return;
            }

            Vector2 normalized = direction.normalized;
            ApplyAim((Vector2)aimOrigin.position + normalized);
        }

        private Vector3 ScreenToWorld(Vector2 screenPosition)
        {
            _groundPlane.SetNormalAndPosition(Vector3.forward, aimOrigin.position);
            Ray ray = aimCamera.ScreenPointToRay(new Vector3(screenPosition.x, screenPosition.y, 0f));
            float distance;
            if (_groundPlane.Raycast(ray, out distance))
            {
                return ray.GetPoint(distance);
            }

            return aimOrigin.position;
        }

        private void ApplyAim(Vector2 worldPoint)
        {
            Vector2 direction = worldPoint - (Vector2)aimOrigin.position;
            if (direction.sqrMagnitude <= 0.000001f)
            {
                return;
            }

            direction.Normalize();
            float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
            if (angle < 0f)
            {
                angle += 360f;
            }

            bool changed = !HasAim || Vector2.Dot(AimDirection, direction) < 0.99999f;
            AimDirection = direction;
            AimAngle = angle;
            AimWorldPoint = worldPoint;
            HasAim = true;

            if (changed)
            {
                AimChanged?.Invoke(AimDirection, AimAngle);
            }
        }

        private void OnValidate()
        {
            deadZonePixels = Mathf.Max(0f, deadZonePixels);
            deadZoneWorld = Mathf.Max(0f, deadZoneWorld);
        }
    }
}
