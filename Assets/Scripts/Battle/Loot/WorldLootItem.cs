using Rouge.Core.Data;
using UnityEngine;

namespace Rouge.Battle.Loot
{
    /// <summary>
    /// ▸ 模块：WorldLootItem（地面可拾取掉落物）
    ///   是什么：容器被破坏后散落、或敌人尸体搜刮后弹出的单堆物品实体；支持直接拾取（短读条 / 瞬时），
    ///           也支持"弹出搜刮面板"模式交给 T4 的双栏 UI。
    ///   怎么复用：<see cref="Spawn"/> 走 <see cref="LootObjectPool"/>，池不够用时退回 Instantiate；
    ///             <see cref="Despawn"/> 归还池，预制体丢失时自毁。
    ///   注意：不读 <see cref="ItemDefinitionSO"/> 的任何成员（T1 并行创建中），图标由 T5 在预制体上摆，
    ///         需要动态换图标时调 <see cref="SetIcon"/>（T4 可从物品定义取 icon 后传入）。
    /// </summary>
    [AddComponentMenu("Rouge/搜刮/地面掉落物")]
    [DisallowMultipleComponent]
    public sealed class WorldLootItem : MonoBehaviour, IInteractable, IInteractionProgressSource
    {
        [Header("数据（运行期由容器 / 尸体写入）")]
        [SerializeField] private ItemDefinitionSO item;
        [SerializeField, Min(1)] private int count = 1;

        [Header("拾取规则")]
        [SerializeField]
        [Tooltip("瞬时拾取（无读条）。")]
        private bool instantPickup;

        [SerializeField, Min(0f)]
        [Tooltip("非瞬时拾取时的读条时长（秒）。")]
        private float pickupDuration = 0.15f;

        [SerializeField]
        [Tooltip("不直接入包，改为弹出搜刮面板（由 T4 监听 PickupRequested）。")]
        private bool openLootPanelInsteadOfPickup;

        [SerializeField]
        [Tooltip("交互提示按键标签。")]
        private string interactKeyLabel = "F";

        [Header("表现")]
        [SerializeField]
        [Tooltip("图标渲染器；拾取后随实体一起回收。")]
        private SpriteRenderer iconRenderer;

        [SerializeField]
        [Tooltip("预制体自带图标（不依赖物品定义里的 icon 字段）。")]
        private Sprite fallbackIcon;

        [SerializeField]
        [Tooltip("上下漂浮的目标（留空则用图标渲染器，不会移动带碰撞体的根节点）。")]
        private Transform bobTarget;

        [SerializeField, Min(0f)]
        private float bobAmplitude = 0.05f;

        [SerializeField, Min(0f)]
        private float bobSpeed = 2.2f;

        [Header("生命周期")]
        [SerializeField, Min(0f)]
        [Tooltip("自动消失时间（秒）；0 = 一直留着（GDD 的\"离开区域后消失\"另由 T5 的区域清理接管）。")]
        private float despawnAfterSeconds;

        private InteractionChannel _channel;
        private Vector3 _bobBasePosition;
        private float _spawnTime;
        private bool _collected;
        private bool _instantCompleted;
        private bool _fromPool;

        /// <summary>物品定义（可能为 null）。</summary>
        public ItemDefinitionSO Item
        {
            get { return item; }
        }

        /// <summary>剩余数量。</summary>
        public int Count
        {
            get { return count; }
        }

        /// <summary>是否已被拾取 / 回收。</summary>
        public bool IsCollected
        {
            get { return _collected; }
        }

        /// <summary>交互提示（"按 F 拾取 物品名 ×3"）。</summary>
        public string InteractPrompt
        {
            get
            {
                if (!CanInteract)
                {
                    return string.Empty;
                }

                string label = item != null
                    ? (string.IsNullOrEmpty(item.displayName) ? item.name : item.displayName)
                    : "物品";
                return count > 1
                    ? "按 " + interactKeyLabel + " 拾取 " + label + " ×" + count
                    : "按 " + interactKeyLabel + " 拾取 " + label;
            }
        }

        /// <summary>交互判定坐标。</summary>
        public Vector2 InteractPosition
        {
            get { return transform.position; }
        }

        /// <summary>是否还能交互。</summary>
        public bool CanInteract
        {
            get { return !_collected && item != null && count > 0; }
        }

        /// <summary>读条时长（秒）。</summary>
        public float InteractDuration
        {
            get { return instantPickup ? 0f : Mathf.Max(0f, pickupDuration); }
        }

        /// <summary>读条进度 0~1。</summary>
        public float InteractProgress
        {
            get { return _channel != null ? _channel.Progress : 0f; }
        }

        /// <summary>是否正在读条。</summary>
        public bool IsInteracting
        {
            get { return _channel != null && _channel.IsRunning; }
        }

        /// <summary>当前交互者。</summary>
        public GameObject Interactor
        {
            get { return _channel != null ? _channel.Interactor : null; }
        }

        /// <summary>成功收下若干件（参数：掉落物、实际收下数量）。</summary>
        public event System.Action<WorldLootItem, int> Collected;

        /// <summary>整堆被拿光（之后会归还池 / 自毁）。</summary>
        public event System.Action<WorldLootItem> Depleted;

        /// <summary>请求 UI 接管拾取（面板模式 / 找不到背包接收方时触发）。</summary>
        public event System.Action<WorldLootItem> PickupRequested;

        private void Awake()
        {
            _channel = new InteractionChannel(this);
            if (iconRenderer == null)
            {
                iconRenderer = GetComponentInChildren<SpriteRenderer>(true);
            }
        }

        private void OnEnable()
        {
            LootInteractables.Register(this);
            _spawnTime = Time.time;
            if (_bobBasePosition == Vector3.zero && bobTarget != null)
            {
                _bobBasePosition = bobTarget.localPosition;
            }
        }

        private void OnDisable()
        {
            LootInteractables.Unregister(this);

            if (_channel != null)
            {
                _channel.Cancel("禁用");
            }
        }

        private void Update()
        {
            if (_collected)
            {
                return;
            }

            if (despawnAfterSeconds > 0f && Time.time - _spawnTime >= despawnAfterSeconds)
            {
                Despawn();
                return;
            }

            if (bobTarget != null && bobAmplitude > 0f && bobSpeed > 0f)
            {
                float offset = Mathf.Sin((Time.time - _spawnTime) * bobSpeed * Mathf.PI * 2f) * bobAmplitude;
                bobTarget.localPosition = _bobBasePosition + new Vector3(0f, offset, 0f);
            }
        }

        /// <summary>
        /// 生成一堆地面掉落物（有池走池，无池 Instantiate）。
        /// </summary>
        public static WorldLootItem Spawn(GameObject prefab, ItemDefinitionSO item, int count, Vector3 position, Transform parent = null)
        {
            if (prefab == null)
            {
                Debug.LogWarning("[WorldLootItem] 缺少掉落物预制体，无法生成地面掉落物（物品：" +
                                 (item != null ? item.name : "null") + "）。请在 T5 的容器/尸体预制体上配置。");
                return null;
            }

            GameObject instance = LootObjectPool.Get(prefab, position, Quaternion.identity, parent);
            bool fromPool = instance != null;
            if (instance == null)
            {
                instance = Object.Instantiate(prefab, position, Quaternion.identity, parent);
            }

            WorldLootItem loot = instance.GetComponent<WorldLootItem>();
            if (loot == null)
            {
                Debug.LogWarning("[WorldLootItem] 预制体 " + prefab.name + " 上没有 WorldLootItem 组件。");
                Object.Destroy(instance);
                return null;
            }

            loot._fromPool = fromPool;
            loot.Initialize(item, count);
            return loot;
        }

        /// <summary>写入数据并复位表现（池复用时会再次调用）。</summary>
        public void Initialize(ItemDefinitionSO definition, int itemCount)
        {
            item = definition;
            count = Mathf.Max(1, itemCount);
            _collected = false;
            _instantCompleted = false;
            _spawnTime = Time.time;

            if (_channel == null)
            {
                _channel = new InteractionChannel(this);
            }

            if (_channel.IsRunning)
            {
                _channel.Cancel("重新初始化");
            }

            if (bobTarget == null && iconRenderer != null)
            {
                bobTarget = iconRenderer.transform;
            }

            if (bobTarget != null)
            {
                _bobBasePosition = bobTarget.localPosition;
            }

            if (iconRenderer != null)
            {
                // 物品定义自带图标时优先用它；否则保留预制体上的占位图标。
                Sprite icon = definition != null && definition.icon != null ? definition.icon : fallbackIcon;
                if (icon != null)
                {
                    iconRenderer.sprite = icon;
                }
            }
        }

        /// <summary>更换图标（T4 可从物品定义取 icon 后传入；本类不直接读 SO 成员）。</summary>
        public void SetIcon(Sprite sprite)
        {
            if (iconRenderer != null && sprite != null)
            {
                iconRenderer.sprite = sprite;
            }
        }

        /// <summary>开始交互。</summary>
        public bool BeginInteract(GameObject interactor)
        {
            if (!CanInteract || interactor == null)
            {
                return false;
            }

            if (_channel == null)
            {
                _channel = new InteractionChannel(this);
            }

            if (openLootPanelInsteadOfPickup)
            {
                PickupRequested?.Invoke(this);
                return false;
            }

            _channel.Duration = InteractDuration;
            if (!_channel.Begin(interactor))
            {
                return false;
            }

            if (InteractDuration <= 0f)
            {
                // 瞬时拾取：Begin 后立刻结算，TickInteract 再返回一次"完成"给调用方。
                _instantCompleted = TryPickup(interactor);
            }

            return true;
        }

        /// <summary>推进拾取读条。</summary>
        public bool TickInteract(float deltaTime)
        {
            if (_collected)
            {
                return true;
            }

            if (_instantCompleted)
            {
                _instantCompleted = false;
                return true;
            }

            if (_channel == null)
            {
                return false;
            }

            GameObject interactor = _channel.Interactor;
            InteractTickResult result = _channel.Tick(deltaTime);
            if (result == InteractTickResult.Completed)
            {
                return TryPickup(interactor);
            }

            return false;
        }

        /// <summary>取消拾取。</summary>
        public void CancelInteract()
        {
            if (_channel != null)
            {
                _channel.Cancel("主动取消");
            }
        }

        /// <summary>立刻回收（超时 / 被脚本清理）。</summary>
        public void Despawn()
        {
            if (_collected)
            {
                return;
            }

            _collected = true;
            if (_channel != null)
            {
                _channel.Cancel("回收");
            }

            if (_fromPool)
            {
                _fromPool = false;
                LootObjectPool.Release(gameObject);
                return;
            }

            Object.Destroy(gameObject);
        }

        private bool TryPickup(GameObject interactor)
        {
            if (item == null || count <= 0)
            {
                Despawn();
                return true;
            }

            ILootCollector collector = LootInteractorUtility.FindCollector(interactor);
            if (collector == null)
            {
                // 没有背包接收方：交给 UI / 事件，地面实体保留（可再次交互）。
                PickupRequested?.Invoke(this);
                return false;
            }

            int accepted = Mathf.Clamp(collector.TryCollect(item, count), 0, count);
            if (accepted <= 0)
            {
                // 背包满：物品留在原地，GDD 允许开箱查看整理但不能放入。
                return false;
            }

            count -= accepted;
            Collected?.Invoke(this, accepted);

            if (count <= 0)
            {
                _collected = true;
                Depleted?.Invoke(this);
                if (_fromPool)
                {
                    _fromPool = false;
                    LootObjectPool.Release(gameObject);
                }
                else
                {
                    Object.Destroy(gameObject);
                }

                return true;
            }

            return false;
        }
    }
}
