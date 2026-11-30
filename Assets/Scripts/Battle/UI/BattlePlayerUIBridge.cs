using Rouge.Battle.Combat;
using Rouge.Battle.Inventory;
using Rouge.Battle.Loot;
using Rouge.Battle.Player;
using UnityEngine;

namespace Rouge.Battle.UI
{
    /// <summary>
    /// T5 场景桥接：把 JoannaPlayer 的背包/搜刮事件接到 BattleLootUICoordinator，
    /// 并在背包/搜刮等模态面板打开期间暂停玩家控制器，避免点击 UI 左键时误触发攻击。
    /// 仅做串联，不修改 Player/Loot/Inventory 模块内部逻辑。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-50)]
    public sealed class BattlePlayerUIBridge : MonoBehaviour, IBattleUIModalSink
    {
        [Header("引用（留空自动查找）")]
        [SerializeField] private JoannaPlayer player;
        [SerializeField] private BattleLootUICoordinator coordinator;

        [Tooltip("左上角常驻 HUD（生命条 / [R] 补给槽 / 提示），留空自动查找。")]
        [SerializeField] private PlayerHudUI playerHud;

        [Tooltip("赐福三选一协调器；留空自动查找，并在弹窗打开期间轮询 1 / 2 / 3 / 0。")]
        [SerializeField] private BattleBlessingCoordinator blessingCoordinator;

        [Header("行为")]
        [Tooltip("模态面板打开时临时禁用 JoannaPlayer，关闭后恢复。")]
        [SerializeField] private bool suspendPlayerWhenModalOpen = true;

        [Tooltip("赐福三选一打开时轮询 1 / 2 / 3 / 0 快捷键（不依赖 JoannaPlayer 是否启用）。")]
        [SerializeField] private bool pollBlessingHotkeys = true;

        [Tooltip("启动时自动把背包数据源与玩家上下文注入协调器。")]
        [SerializeField] private bool bindOnStart = true;

        [Tooltip("把 Loot 层并入玩家攻击判定，使可破坏宝箱能被普通攻击打碎。")]
        [SerializeField] private bool extendAttackToLootLayer = true;

        private bool subscribed;
        private bool playerSuspended;
        private bool modalSuspended;
        private bool interactionSuspended;

        public JoannaPlayer Player { get { return player; } }
        public BattleLootUICoordinator Coordinator { get { return coordinator; } }
        public PlayerHudUI PlayerHud { get { return playerHud; } }
        public BattleBlessingCoordinator BlessingCoordinator { get { return blessingCoordinator; } }
        public bool IsPlayerSuspended { get { return playerSuspended; } }
        public bool IsInteractionSuspended { get { return interactionSuspended; } }

        private void Awake()
        {
            ResolveReferences();
        }

        private void OnEnable()
        {
            ResolveReferences();
            SubscribePlayer();
        }

        private void Start()
        {
            ResolveReferences();
            SubscribePlayer();

            if (bindOnStart)
            {
                BindAll();
            }
        }

        private void OnDisable()
        {
            UnsubscribePlayer();
            RestorePlayer();
        }

        private void OnDestroy()
        {
            UnsubscribePlayer();
            RestorePlayer();
        }

        /// <summary>
        /// 背包「B 关闭」的兜底：模态打开期间 <see cref="suspendPlayerWhenModalOpen"/> 会禁用玩家控制器，
        /// JoannaPlayer 的背包热键随之停止运行，因此这里在暂停期间补一次 B 轮询。
        /// 打开仍由玩家控制器广播；关闭同样走协调器的 ToggleInventory（它按帧去重，避免同帧被开/关两次）。
        /// </summary>
        private void Update()
        {
            // 赐福三选一打开时，JoannaPlayer 可能已被禁用，热键轮询必须留在桥接上。
            if (blessingCoordinator != null && blessingCoordinator.IsModalOpen)
            {
                if (pollBlessingHotkeys)
                {
                    HandleBlessingHotkey();
                }

                return;
            }

            if (!playerSuspended || coordinator == null)
            {
                return;
            }

            InventoryPanelUI panel = coordinator.InventoryPanel;
            if (panel == null || !panel.IsOpen)
            {
                return;
            }

            if (IsBagKeyPressedThisFrame())
            {
                coordinator.ToggleInventory();
            }
        }

        /// <summary>
        /// 读取背包热键（B）。双后端写法与 UIPanel 的 Esc 处理一致：
        /// 优先新 Input System，同时兼容旧 Input Manager 项目设置。
        /// </summary>
        private static bool IsBagKeyPressedThisFrame()
        {
            bool pressed = false;
#if ENABLE_INPUT_SYSTEM
            if (UnityEngine.InputSystem.Keyboard.current != null
                && UnityEngine.InputSystem.Keyboard.current.bKey.wasPressedThisFrame)
            {
                pressed = true;
            }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetKeyDown(KeyCode.B))
            {
                pressed = true;
            }
#endif
            return pressed;
        }

        /// <summary>
        /// 读取赐福热键：1 / 2 / 3 选卡，0 全部拒绝。双后端写法与背包 B 键一致；
        /// 无按键时返回 -1。轮询发生在桥接自身的 Update，因此不依赖 JoannaPlayer.enabled。
        /// </summary>
        private static int ReadBlessingHotkey()
        {
#if ENABLE_INPUT_SYSTEM
            UnityEngine.InputSystem.Keyboard keyboard = UnityEngine.InputSystem.Keyboard.current;
            if (keyboard != null)
            {
                if (keyboard.digit1Key.wasPressedThisFrame || keyboard.numpad1Key.wasPressedThisFrame)
                {
                    return 1;
                }

                if (keyboard.digit2Key.wasPressedThisFrame || keyboard.numpad2Key.wasPressedThisFrame)
                {
                    return 2;
                }

                if (keyboard.digit3Key.wasPressedThisFrame || keyboard.numpad3Key.wasPressedThisFrame)
                {
                    return 3;
                }

                if (keyboard.digit0Key.wasPressedThisFrame || keyboard.numpad0Key.wasPressedThisFrame)
                {
                    return 0;
                }
            }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Keypad1))
            {
                return 1;
            }

            if (Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2))
            {
                return 2;
            }

            if (Input.GetKeyDown(KeyCode.Alpha3) || Input.GetKeyDown(KeyCode.Keypad3))
            {
                return 3;
            }

            if (Input.GetKeyDown(KeyCode.Alpha0) || Input.GetKeyDown(KeyCode.Keypad0))
            {
                return 0;
            }
#endif
            return -1;
        }

        private void HandleBlessingHotkey()
        {
            int hotkey = ReadBlessingHotkey();
            if (hotkey == 0)
            {
                blessingCoordinator.RejectAll();
            }
            else if (hotkey > 0)
            {
                blessingCoordinator.SelectOption(hotkey - 1);
            }
        }

        /// <summary>手动绑定（测试或场景加载较晚时调用）。</summary>
        public void BindAll()
        {
            ResolveReferences();

            if (coordinator != null && player != null)
            {
                PlayerInventory playerInventory = player.Inventory;
                if (playerInventory != null && playerInventory.Inventory != null)
                {
                    coordinator.BindInventory(playerInventory.Inventory);
                }

                coordinator.BindPlayerContext(player.transform, this);
                coordinator.BindModalSink(this);
                ApplyAttackLayers();
            }
            else if (coordinator != null)
            {
                coordinator.BindPlayerContext(transform, this);
                coordinator.BindModalSink(this);
            }

            // HUD 不依赖协调器，只要拿到玩家就绑定生命与背包（Bind 内部可重复调用）。
            if (playerHud != null && player != null)
            {
                playerHud.Bind(player.GetComponent<Health>(), player.Inventory);
            }

            // 背包整备页左栏同样显示实时生命（BindHealth 内部可重复调用）。
            if (player != null && coordinator != null && coordinator.InventoryPanel != null)
            {
                coordinator.InventoryPanel.BindHealth(player.GetComponent<Health>());
            }
        }

        /// <summary>测试 / 外部控制：暂停或恢复玩家控制器（模态面板通道）。</summary>
        public void SetPlayerSuspended(bool suspended)
        {
            ResolveReferences();
            modalSuspended = suspended;
            ApplySuspension();
        }

        /// <summary>
        /// 赐福三选一专用暂停通道：与模态面板通道分开记账，
        /// 关闭赐福时不会把仍打开的背包 / 搜刮面板也一并恢复。
        /// </summary>
        public void SetInteractionSuspended(bool suspended)
        {
            ResolveReferences();
            interactionSuspended = suspended;
            ApplySuspension();
        }

        /// <summary>绑定赐福协调器（协调器在 Awake / Configure 时反向注入）。</summary>
        public void BindBlessingCoordinator(BattleBlessingCoordinator blessing)
        {
            blessingCoordinator = blessing;
        }

        /// <summary>
        /// 独立移动锁通道：即使外部把 JoannaPlayer 重新启用，也能保证模态面板期间位移为 0。
        /// 与 <see cref="SetInteractionSuspended"/> 叠加使用，幂等。
        /// </summary>
        public void SetMovementLocked(bool locked)
        {
            ResolveReferences();
            PlayerMotor motor = player != null ? player.Motor : null;
            if (motor == null)
            {
                motor = FindObjectOfType<PlayerMotor>();
            }

            if (motor != null)
            {
                motor.SetMovementLocked(locked);
            }
        }

        private void ApplySuspension()
        {
            bool shouldSuspend = modalSuspended || interactionSuspended;
            playerSuspended = shouldSuspend;

            // 痛点头砍头：模态期间目标速度直接按 0 处理（保留朝向与 Idle 动画）。
            // 移动锁由 PlayerMotor 执行；player.enabled 只留给背包/搜刮/终局这类真正会
            // 接管整屏的模态（T5 PlayMode 探针依赖那些模态下 enabled=false）。
            // 赐福面板（interactionSuspended）保持角色启用，只锁速度，避免输入与动画一起停。
            if (player != null)
            {
                if (player.Motor != null)
                {
                    player.Motor.SetMovementLocked(shouldSuspend);
                }

                player.enabled = !modalSuspended;
            }
        }

        public void OnBattleUIModalOpened(Object panel)
        {
            if (!suspendPlayerWhenModalOpen)
            {
                return;
            }

            SetPlayerSuspended(true);
        }

        public void OnBattleUIModalClosed(Object panel)
        {
            if (!suspendPlayerWhenModalOpen)
            {
                return;
            }

            // 仍有关闭中的/并存的模态面板时保持暂停，等最后一个关闭再恢复。
            if (BattleUIModalTracker.AnyModalOpen)
            {
                return;
            }

            SetPlayerSuspended(false);
        }

        /// <summary>把 Loot 层并入玩家攻击判定，避免 PlayerCombat 把判定层固定为 Enemy 后打不碎宝箱。</summary>
        private void ApplyAttackLayers()
        {
            if (!extendAttackToLootLayer || player == null)
            {
                return;
            }

            HitResolver resolver = player.GetComponent<HitResolver>();
            if (resolver == null)
            {
                return;
            }

            int lootLayer = LayerMask.NameToLayer("Loot");
            if (lootLayer >= 0)
            {
                resolver.SetTargetLayers(resolver.TargetLayers | (1 << lootLayer));
            }
        }

        /// <summary>
        /// 背包热键（B 双向开关）：没开就打开，已打开就关掉。
        /// Esc 与右上角关闭按钮仍然可以关闭背包；Tab 保持不注册，避免和页签按键混淆。
        /// </summary>
        private void HandleInventoryToggleRequested()
        {
            if (coordinator != null)
            {
                coordinator.ToggleInventory();
            }
        }

        private void HandleLootContainerOpened(LootContainer container)
        {
            if (coordinator != null && container != null)
            {
                coordinator.OpenLootFor(container);
            }
        }

        private void HandleCorpseLootCompleted(CorpseLootable corpse)
        {
            if (coordinator != null && corpse != null)
            {
                coordinator.OpenLootFor(corpse);
            }
        }

        private void ResolveReferences()
        {
            if (player == null)
            {
                player = FindObjectOfType<JoannaPlayer>(true);
            }

            if (coordinator == null)
            {
                coordinator = GetComponent<BattleLootUICoordinator>();
            }

            if (coordinator == null)
            {
                coordinator = FindObjectOfType<BattleLootUICoordinator>(true);
            }

            if (playerHud == null)
            {
                playerHud = FindObjectOfType<PlayerHudUI>(true);
            }

            if (blessingCoordinator == null)
            {
                blessingCoordinator = GetComponent<BattleBlessingCoordinator>();
            }

            if (blessingCoordinator == null)
            {
                blessingCoordinator = FindObjectOfType<BattleBlessingCoordinator>(true);
            }
        }

        private void SubscribePlayer()
        {
            if (subscribed || player == null)
            {
                return;
            }

            player.InventoryToggleRequested += HandleInventoryToggleRequested;
            player.LootContainerOpened += HandleLootContainerOpened;
            player.CorpseLootCompleted += HandleCorpseLootCompleted;
            subscribed = true;
        }

        private void UnsubscribePlayer()
        {
            if (!subscribed || player == null)
            {
                subscribed = false;
                return;
            }

            player.InventoryToggleRequested -= HandleInventoryToggleRequested;
            player.LootContainerOpened -= HandleLootContainerOpened;
            player.CorpseLootCompleted -= HandleCorpseLootCompleted;
            subscribed = false;
        }

        private void RestorePlayer()
        {
            if (!playerSuspended && !modalSuspended && !interactionSuspended)
            {
                return;
            }

            modalSuspended = false;
            interactionSuspended = false;
            playerSuspended = false;
            if (player != null)
            {
                if (player.Motor != null)
                {
                    player.Motor.SetMovementLocked(false);
                }

                player.enabled = true;
            }
        }
    }
}
