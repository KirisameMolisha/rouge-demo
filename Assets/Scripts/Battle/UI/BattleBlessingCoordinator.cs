using Rouge.Battle.Blessing;
using Rouge.Battle.Run;
using Rouge.Core.Data;
using UnityEngine;

namespace Rouge.Battle.UI
{
    /// <summary>
    /// ▸ 模块：BattleBlessingCoordinator（战斗赐福协调器）
    ///   是什么：把 <see cref="BlessingRunState"/> 的待处理三选一接到 <see cref="BlessingPanelUI"/>，
    ///           弹窗期间通过 BattlePlayerUIBridge 暂停 JoannaPlayer、登记到 BattleUIModalTracker，
    ///           并通过 <see cref="BattleTimeScaleLock"/> 冻结战斗时间。
    ///   怎么用：挂在战斗场景 UI 根节点；引用留空时自动查找同场景状态 / 面板 / 桥接。
    ///           进场 0.5 秒（可在检视器配置）后自动请求一次区域 0 的赐福三选一。
    ///   约束：只做串联，不改写赐福数值；接受后的属性与腐化由 BlessingRunState 统一落地。
    ///         时间冻结必须走 BattleTimeScaleLock（多模态共享同一把锁），禁止直接写 Time.timeScale。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-40)]
    public sealed class BattleBlessingCoordinator : MonoBehaviour, IBattleUIModalSink
    {
        /// <summary>当前场景中的赐福协调器；不存在时为 null。</summary>
        public static BattleBlessingCoordinator Active { get; private set; }

        [Header("引用（留空自动查找）")]
        [Tooltip("本局赐福状态；留空时查找场景内的 BlessingRunState。")]
        [SerializeField] private BlessingRunState runState;

        [Tooltip("三选一弹窗；留空时从子节点或场景内查找 BlessingPanelUI。")]
        [SerializeField] private BlessingPanelUI panel;

        [Tooltip("战斗玩家 UI 桥接；留空时查找场景内的 BattlePlayerUIBridge。")]
        [SerializeField] private BattlePlayerUIBridge playerUIBridge;

        [Header("进场自动赐福")]
        [Tooltip("战斗开始后自动请求一次三选一；场景构建器也可改为由赐福区触发。")]
        [SerializeField] private bool autoOfferOnBattleStart = true;

        [Tooltip("进场后延迟多少秒弹出（秒，使用不受时间缩放影响的计时）。")]
        [Min(0f)]
        [SerializeField] private float autoOfferDelaySeconds = 0.5f;

        [Tooltip("进场自动赐福使用的区域编号（0 表示进场赐福）。")]
        [SerializeField] private int autoOfferSegmentIndex = 0;

        private bool _stateSubscribed;
        private bool _panelSubscribed;
        private bool _modalOpen;
        private float _autoOfferTimer = -1f;

        /// <summary>三选一面板当前是否打开（BattlePlayerUIBridge 据此轮询 1/2/3/0）。</summary>
        public bool IsModalOpen
        {
            get { return _modalOpen; }
        }

        /// <summary>当前绑定的赐福状态。</summary>
        public BlessingRunState RunState
        {
            get { return runState; }
        }

        /// <summary>当前绑定的赐福面板。</summary>
        public BlessingPanelUI Panel
        {
            get { return panel; }
        }

        /// <summary>当前绑定的玩家 UI 桥接。</summary>
        public BattlePlayerUIBridge PlayerUIBridge
        {
            get { return playerUIBridge; }
        }

        private void Awake()
        {
            Active = this;
            ResolveReferences();
            Subscribe();
        }

        private void Start()
        {
            ResolveReferences();
            Subscribe();

            if (runState != null && runState.HasPendingOffer)
            {
                HandleOfferPresented(runState.PendingOffer);
            }

            if (autoOfferOnBattleStart
                && runState != null
                && !runState.HasPendingOffer
                && !runState.IsExhausted)
            {
                _autoOfferTimer = Mathf.Max(0f, autoOfferDelaySeconds);
            }
        }

        private void Update()
        {
            if (_autoOfferTimer < 0f)
            {
                return;
            }

            _autoOfferTimer -= Time.unscaledDeltaTime;
            if (_autoOfferTimer > 0f)
            {
                return;
            }

            _autoOfferTimer = -1f;
            if (runState == null)
            {
                ResolveReferences();
            }

            if (runState == null || runState.HasPendingOffer || runState.IsExhausted)
            {
                return;
            }

            string reason;
            if (!runState.RequestOffer(autoOfferSegmentIndex, out reason))
            {
                Debug.LogWarning("[赐福] 进场自动赐福失败：" + reason);
            }
        }

        private void OnDisable()
        {
            Close();
            Unsubscribe();
        }

        private void OnDestroy()
        {
            Close();
            Unsubscribe();
            if (Active == this)
            {
                Active = null;
            }
        }

        /// <summary>
        /// 测试 / 场景构建器注入：绑定状态、面板与桥接，并重新订阅事件。
        /// </summary>
        public void Configure(BlessingRunState state, BlessingPanelUI panelUI, BattlePlayerUIBridge bridge)
        {
            Unsubscribe();
            runState = state;
            panel = panelUI;
            if (bridge != null)
            {
                playerUIBridge = bridge;
            }

            ResolveReferences();
            Subscribe();
        }

        /// <summary>接受当前待处理三选一中的第 index 张；返回是否成功。</summary>
        public bool SelectOption(int index)
        {
            if (runState == null)
            {
                Debug.LogWarning("[赐福] 缺少 BlessingRunState，无法接受赐福。");
                return false;
            }

            bool accepted = runState.Accept(index);
            if (!accepted)
            {
                Debug.LogWarning("[赐福] 接受第 " + (index + 1) + " 张失败（无待处理弹窗或索引无效）。");
            }

            return accepted;
        }

        /// <summary>全部拒绝当前三选一；返回是否成功。</summary>
        public bool RejectAll()
        {
            if (runState == null)
            {
                return false;
            }

            return runState.RejectAll();
        }

        /// <summary>关闭弹窗并解除暂停（幂等）。</summary>
        public void Close()
        {
            if (panel != null)
            {
                panel.SetShown(false);
            }

            SetModalOpen(false);
        }

        /// <inheritdoc />
        /// <remarks>本协调器自身就是模态拥有者，其它面板的开关由 BattleUIModalTracker 统一计数。</remarks>
        public void OnBattleUIModalOpened(Object otherPanel)
        {
        }

        /// <inheritdoc />
        public void OnBattleUIModalClosed(Object otherPanel)
        {
        }

        private void HandleOfferPresented(BlessingOffer offer)
        {
            if (panel == null)
            {
                Debug.LogWarning("[赐福] 未找到 BlessingPanelUI，已放弃本次三选一。");
                if (runState != null)
                {
                    runState.RejectAll();
                }

                return;
            }

            panel.Present(offer);
            SetModalOpen(true);
        }

        private void HandleOfferResolved(BlessingDefinitionSO accepted)
        {
            Close();
        }

        private void HandleOptionClicked(int index)
        {
            SelectOption(index);
        }

        private void HandleRejectClicked()
        {
            RejectAll();
        }

        private void SetModalOpen(bool open)
        {
            if (_modalOpen == open)
            {
                return;
            }

            _modalOpen = open;

            // M3 #46：模态打开期间冻结战斗时间。
            // 走 BattleTimeScaleLock 而不是直接写 Time.timeScale：赐福三选一与深渊突变三选一
            // （乃至后续结算 UI）可能叠开，各面板自缓存 timeScale 会互相覆盖——后关闭的那个
            // 会把先关闭那个写回的 1 再写回它缓存的 0，导致战斗永久冻死或带面板开打。
            if (open)
            {
                BattleTimeScaleLock.Acquire(this);
            }
            else
            {
                BattleTimeScaleLock.Release(this);
            }

            if (playerUIBridge != null)
            {
                // 双保险：桥接内部按 modalSuspended/interactionSuspended 聚合，
                // 协调器这里再显式同步一次移动锁，确保打开锁死、关闭必定解锁。
                playerUIBridge.SetInteractionSuspended(open);
                playerUIBridge.SetMovementLocked(open);
            }

            BattleUIModalTracker.Set(this, open);
        }

        private void ResolveReferences()
        {
            if (runState == null)
            {
                runState = BlessingRunState.Active;
            }

            if (runState == null)
            {
                runState = FindObjectOfType<BlessingRunState>(true);
            }

            if (panel == null)
            {
                panel = GetComponentInChildren<BlessingPanelUI>(true);
            }

            if (panel == null)
            {
                panel = FindObjectOfType<BlessingPanelUI>(true);
            }

            if (playerUIBridge == null)
            {
                playerUIBridge = GetComponent<BattlePlayerUIBridge>();
            }

            if (playerUIBridge == null)
            {
                playerUIBridge = FindObjectOfType<BattlePlayerUIBridge>(true);
            }

            if (playerUIBridge != null)
            {
                playerUIBridge.BindBlessingCoordinator(this);
            }
        }

        private void Subscribe()
        {
            if (!_stateSubscribed && runState != null)
            {
                runState.OfferPresented += HandleOfferPresented;
                runState.OfferResolved += HandleOfferResolved;
                _stateSubscribed = true;
            }

            if (!_panelSubscribed && panel != null)
            {
                panel.OptionClicked += HandleOptionClicked;
                panel.RejectClicked += HandleRejectClicked;
                _panelSubscribed = true;
            }
        }

        private void Unsubscribe()
        {
            if (_stateSubscribed && runState != null)
            {
                runState.OfferPresented -= HandleOfferPresented;
                runState.OfferResolved -= HandleOfferResolved;
            }

            _stateSubscribed = false;

            if (_panelSubscribed && panel != null)
            {
                panel.OptionClicked -= HandleOptionClicked;
                panel.RejectClicked -= HandleRejectClicked;
            }

            _panelSubscribed = false;
        }
    }
}
