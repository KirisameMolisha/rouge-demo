using Cinemachine;
using UnityEngine;

namespace Rouge.CameraSystem
{
    /// <summary>
    /// 2D 俯视角相机底座：把“主相机 + CinemachineBrain + 2D Virtual Camera +
    /// FramingTransposer + Confiner2D + ImpulseListener/Source”一次性装配好。
    ///
    /// 使用方式（战斗场景由 task-9 接入，本类不改场景）：
    ///   1. 把本组件挂到 Main Camera 上（或任意含 Camera 子物体的物体）；
    ///   2. 在 Inspector 指定 followTarget / boundingShape；
    ///   3. 其它系统通过 CameraRig.Instance.Shake(...) 震屏，或 SetTarget/SetBounds 切镜头。
    ///
    /// 与旧 CameraFollow 的关系：
    ///   · 旧脚本保留原样，避免其它引用编译失败；
    ///   · 本组件启用时会自动禁用同物体上名为 "CameraFollow" 的脚本，
    ///     避免“手写跟随 + Cinemachine”两套逻辑每帧互相拉扯。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CameraRig : MonoBehaviour
    {
        [Header("跟随目标")]
        [Tooltip("留空时按 Tag 自动找玩家（仅在该场景需要时开启自动查找）")]
        [SerializeField] private Transform followTarget;

        [SerializeField] private bool autoFindPlayer = true;
        [SerializeField] private string playerTag = "Player";

        [Header("2D 相机")]
        [Tooltip("正交尺寸（半高），5 = 屏幕高度 10 个世界单位")]
        [SerializeField] private float orthographicSize = 5f;

        [Tooltip("跟随阻尼，越大越“拖影”")]
        [SerializeField] private Vector2 followDamping = new Vector2(0.15f, 0.15f);

        [Tooltip("相机到战斗平面的距离（2D 下只影响裁剪/排序）")]
        [SerializeField] private float cameraDistance = 10f;

        [Header("场景边界")]
        [Tooltip("相机活动范围（多边形/复合碰撞体）。留空时按名字自动查找")]
        [SerializeField] private Collider2D boundingShape;

        [Tooltip("自动查找的边界物体名；留空则不自动找")]
        [SerializeField] private string boundingShapeObjectName = "CameraBounds";

        [Tooltip("到达边界时的阻尼")]
        [SerializeField] private float confinerDamping = 0.2f;

        [Header("兼容 / 震屏")]
        [Tooltip("启用时自动禁用同物体上的旧 CameraFollow")]
        [SerializeField] private bool disableLegacyFollowers = true;

        [SerializeField] private float shakeCooldown = 0.05f;

        private Camera targetCamera;
        private CinemachineBrain brain;
        private CinemachineVirtualCamera virtualCamera;
        private CinemachineFramingTransposer transposer;
        private CinemachineConfiner2D confiner;
        private CinemachineImpulseSource impulseSource;
        private CameraShaker shaker;

        /// <summary>当前场景的相机底座；没有则为 null。</summary>
        public static CameraRig Instance { get; private set; }

        public Camera TargetCamera
        {
            get
            {
                EnsureRig();
                return targetCamera;
            }
        }

        public CinemachineVirtualCamera VirtualCamera
        {
            get
            {
                EnsureRig();
                return virtualCamera;
            }
        }

        public ICameraShaker Shaker
        {
            get
            {
                EnsureRig();
                return shaker;
            }
        }

        public Transform FollowTarget { get { return followTarget; } }

        private void Awake()
        {
            Instance = this;
            EnsureRig();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>幂等装配；可在运行时安全重复调用。</summary>
        public void EnsureRig()
        {
            if (virtualCamera != null) return;

            targetCamera = GetComponent<Camera>();
            if (targetCamera == null) targetCamera = GetComponentInChildren<Camera>(true);
            if (targetCamera == null)
            {
                Debug.LogError("[CameraRig] 未找到 Camera，组件应挂在主相机或其父物体上");
                enabled = false;
                return;
            }

            DisableLegacyFollowers();

            brain = targetCamera.GetComponent<CinemachineBrain>();
            if (brain == null) brain = targetCamera.gameObject.AddComponent<CinemachineBrain>();
            // 2D 跟随目标通常在 Update 中移动，SmartUpdate 会自动选择 Update/LateUpdate
            brain.m_UpdateMethod = CinemachineBrain.UpdateMethod.SmartUpdate;

            GameObject vcamObject = new GameObject("CM_VCam_2D");
            vcamObject.transform.SetParent(transform, false);
            vcamObject.transform.localPosition = new Vector3(0f, 0f, -cameraDistance);

            virtualCamera = vcamObject.AddComponent<CinemachineVirtualCamera>();
            virtualCamera.Priority = 100;

            LensSettings lens = virtualCamera.m_Lens;
            lens.ModeOverride = LensSettings.OverrideModes.Orthographic;
            lens.OrthographicSize = Mathf.Max(0.1f, orthographicSize);
            virtualCamera.m_Lens = lens;

            transposer = virtualCamera.AddCinemachineComponent<CinemachineFramingTransposer>();
            if (transposer != null)
            {
                transposer.m_XDamping = Mathf.Max(0f, followDamping.x);
                transposer.m_YDamping = Mathf.Max(0f, followDamping.y);
                transposer.m_CameraDistance = cameraDistance;
                transposer.m_TrackedObjectOffset = Vector3.zero;
            }

            // 2D 边界：必须挂在 Virtual Camera 所在的物体上
            confiner = vcamObject.AddComponent<CinemachineConfiner2D>();
            confiner.m_Damping = Mathf.Max(0f, confinerDamping);

            // 震屏接收端同样必须挂在 vcam 物体上（CinemachineExtension 的硬性要求）
            CinemachineImpulseListener listener = vcamObject.AddComponent<CinemachineImpulseListener>();
            listener.m_Gain = 1f;

            impulseSource = GetComponent<CinemachineImpulseSource>();
            if (impulseSource == null) impulseSource = gameObject.AddComponent<CinemachineImpulseSource>();
            ConfigureImpulseSource(impulseSource);

            shaker = GetComponent<CameraShaker>();
            if (shaker == null) shaker = gameObject.AddComponent<CameraShaker>();
            shaker.Configure(impulseSource, shakeCooldown);

            Collider2D bounds = ResolveBoundingShape();
            SetBounds(bounds, false);
            SetTarget(ResolveFollowTarget());
        }

        /// <summary>切换跟随目标（玩家/载具/镜头焦点）。</summary>
        public void SetTarget(Transform target)
        {
            followTarget = target;
            if (virtualCamera == null) return;

            virtualCamera.m_Follow = target;
            virtualCamera.m_LookAt = null; // 2D 俯视角保持相机不旋转
        }

        /// <summary>设置/清除相机活动边界。</summary>
        public void SetBounds(Collider2D bounds, bool invalidateCache = true)
        {
            boundingShape = bounds;
            if (confiner == null) return;

            confiner.m_BoundingShape2D = bounds;
            // 没有边界时禁用扩展，避免空引用警告/无意义缓存
            confiner.enabled = bounds != null;

            if (bounds != null && invalidateCache) confiner.InvalidateCache();
        }

        /// <summary>修改正交尺寸（含 Confiner2D 缓存失效，否则边界会按旧视野计算）。</summary>
        public void SetOrthographicSize(float size)
        {
            orthographicSize = Mathf.Max(0.1f, size);
            if (virtualCamera == null) return;

            LensSettings lens = virtualCamera.m_Lens;
            lens.OrthographicSize = orthographicSize;
            virtualCamera.m_Lens = lens;

            if (confiner != null && confiner.enabled) confiner.InvalidateCache();
        }

        /// <summary>边界物体运行时变形/移动后调用，让 Confiner2D 重新烘焙。</summary>
        public void InvalidateConfiner()
        {
            if (confiner != null && confiner.enabled) confiner.InvalidateCache();
        }

        /// <summary>震屏便捷入口（无 shaker 时安全忽略）。</summary>
        public void Shake(float force = 1f)
        {
            EnsureRig();
            if (shaker != null) shaker.Shake(force);
        }

        /// <summary>在指定世界坐标震屏（爆炸/远处命中）。</summary>
        public void ShakeAt(Vector3 position, float force = 1f)
        {
            EnsureRig();
            if (shaker != null) shaker.ShakeAt(position, force);
        }

        private Transform ResolveFollowTarget()
        {
            if (followTarget != null) return followTarget;
            if (!autoFindPlayer || string.IsNullOrEmpty(playerTag)) return null;

            try
            {
                GameObject player = GameObject.FindGameObjectWithTag(playerTag);
                if (player != null) return player.transform;
            }
            catch (UnityException)
            {
                Debug.LogWarning("[CameraRig] Tag 未定义：" + playerTag + "，请手动指定 Follow Target");
            }

            return null;
        }

        private Collider2D ResolveBoundingShape()
        {
            if (boundingShape != null) return boundingShape;
            if (string.IsNullOrEmpty(boundingShapeObjectName)) return null;

            GameObject found = GameObject.Find(boundingShapeObjectName);
            if (found == null)
            {
                // 不是错误：battle 场景可能还没配边界，禁用 Confiner 即可
                return null;
            }

            Collider2D collider = found.GetComponent<Collider2D>();
            if (collider == null)
            {
                Debug.LogWarning("[CameraRig] 边界物体没有 Collider2D：" + boundingShapeObjectName);
            }

            return collider;
        }

        private static void ConfigureImpulseSource(CinemachineImpulseSource source)
        {
            if (source == null) return;

            CinemachineImpulseDefinition definition = source.m_ImpulseDefinition;
            if (definition == null)
            {
                definition = new CinemachineImpulseDefinition();
                source.m_ImpulseDefinition = definition;
            }

            // Legacy + Bump：最接近“像素游戏受击抖一下”的手感，也最容易和 2D 相机配合
            definition.m_ImpulseType = CinemachineImpulseDefinition.ImpulseTypes.Legacy;
            definition.m_ImpulseShape = CinemachineImpulseDefinition.ImpulseShapes.Bump;
            definition.m_ImpulseDuration = 0.2f;
            definition.m_AmplitudeGain = 1f;
            definition.m_FrequencyGain = 1f;
            definition.m_ImpulseChannel = 1;
        }

        private void DisableLegacyFollowers()
        {
            if (!disableLegacyFollowers) return;

            MonoBehaviour[] behaviours = GetComponents<MonoBehaviour>();
            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour behaviour = behaviours[i];
                if (behaviour == null || behaviour == this) continue;
                if (behaviour.GetType().Name != "CameraFollow") continue;

                behaviour.enabled = false;
                Debug.Log("[CameraRig] 已禁用旧的 CameraFollow，改由 Cinemachine 接管相机");
            }
        }
    }
}
