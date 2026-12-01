using Rouge.Battle.Blessing;
using Rouge.Battle.Build;
using Rouge.Battle.Combat;
using Rouge.Battle.Encounter;
using Rouge.Battle.Inventory;
using Rouge.Battle.Loot;
using Rouge.Battle.Player;
using Rouge.Battle.Run;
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

        [Tooltip("角色详情页视图（背包面板第三页签；C 键 / 点击 HUD 头像打开）；留空自动查找。")]
        [SerializeField] private CharacterPanelUI characterPanel;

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
        private bool hudSubscribed;
        private bool playerSuspended;
        private bool modalSuspended;
        private bool interactionSuspended;

        // 战斗系统缓存（不落序列化：全部按 Active 静态实例 / 场景查找解析，局域网/测试场景换成员也不用重新绑 prefab）。
        private RunAxesController runAxes;
        private CorruptionErosionDriver erosionDriver;
        private PlayerSkillController skillController;

        public JoannaPlayer Player { get { return player; } }
        public BattleLootUICoordinator Coordinator { get { return coordinator; } }
        public PlayerHudUI PlayerHud { get { return playerHud; } }
        public BattleBlessingCoordinator BlessingCoordinator { get { return blessingCoordinator; } }
        public CharacterPanelUI CharacterPanel { get { return characterPanel; } }
        public bool IsPlayerSuspended { get { return playerSuspended; } }
        public bool IsInteractionSuspended { get { return interactionSuspended; } }

        /// <summary>HUD 已接线的腐化 / 理智双轴（可能为空：场景里没有 RunAxesController）。</summary>
        public RunAxesController RunAxes { get { return runAxes; } }

        /// <summary>HUD 已接线的腐化侵蚀驱动（可能为空）。</summary>
        public CorruptionErosionDriver ErosionDriver { get { return erosionDriver; } }

        /// <summary>HUD 已接线的技能控制器（可能为空）。</summary>
        public PlayerSkillController SkillController { get { return skillController; } }

        private void Awake()
        {
            ResolveReferences();
        }

        private void OnEnable()
        {
            ResolveReferences();
            SubscribePlayer();
            SubscribeHud();
        }

        private void Start()
        {
            ResolveReferences();
            SubscribePlayer();
            SubscribeHud();

            if (bindOnStart)
            {
                BindAll();
            }
        }

        private void OnDisable()
        {
            UnsubscribePlayer();
            UnsubscribeHud();
            RestorePlayer();
        }

        private void OnDestroy()
        {
            UnsubscribePlayer();
            UnsubscribeHud();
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

            // C 键 / 头像按钮：打开背包面板并切到「角色详情」页签（已在角色详情页时关闭面板）。
            // 面板打开后会登记战斗模态并禁用玩家，所以这里必须在 playerSuspended 判断之前处理。
            if (IsCharacterKeyPressedThisFrame())
            {
                ToggleCharacterPanel();
            }

            if (!playerSuspended || coordinator == null)
            {
                return;
            }

            if (IsBagKeyPressedThisFrame())
            {
                ToggleBackpackPanel();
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

        /// <summary>角色详情热键（C）。双后端写法与 B 键一致。</summary>
        private static bool IsCharacterKeyPressedThisFrame()
        {
            bool pressed = false;
#if ENABLE_INPUT_SYSTEM
            if (UnityEngine.InputSystem.Keyboard.current != null
                && UnityEngine.InputSystem.Keyboard.current.cKey.wasPressedThisFrame)
            {
                pressed = true;
            }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetKeyDown(KeyCode.C))
            {
                pressed = true;
            }
#endif
            return pressed;
        }

        /// <summary>
        /// C 键 / 点击 HUD 头像：打开背包面板并切到「角色详情」页签。
        /// 已经停在「角色详情」页签时再按一次关闭面板；停在「背包 / 技能树」时只切页签不关面板。
        /// 暂停 / 战斗内设置 / 放弃确认属于 BattleSystemModal，优先级更高，它们打开时直接忽略。
        /// </summary>
        public void ToggleCharacterPanel()
        {
            ResolveReferences();

            InventoryPanelUI panel = coordinator != null ? coordinator.InventoryPanel : null;
            if (panel == null)
            {
                return;
            }

            if (IsBattleSystemModalOpen())
            {
                return;
            }

            if (panel.IsOpen && panel.ActiveTab == InventoryTab.Character)
            {
                panel.Close();
                return;
            }

            if (!panel.IsOpen)
            {
                panel.ShowTab(InventoryTab.Character);
                panel.Open();
                return;
            }

            panel.ShowTab(InventoryTab.Character);
        }

        /// <summary>
        /// B 键：打开背包面板并切到「背包」页签；已经停在「背包」页签时再按一次关闭面板。
        /// 停在「技能树 / 角色详情」时只切回背包页，不关面板。
        /// </summary>
        public void ToggleBackpackPanel()
        {
            ResolveReferences();

            InventoryPanelUI panel = coordinator != null ? coordinator.InventoryPanel : null;
            if (panel == null)
            {
                return;
            }

            if (IsBattleSystemModalOpen())
            {
                return;
            }

            if (panel.IsOpen && panel.ActiveTab == InventoryTab.Backpack)
            {
                panel.Close();
                return;
            }

            if (!panel.IsOpen)
            {
                panel.ShowTab(InventoryTab.Backpack);
                panel.Open();
                return;
            }

            panel.ShowTab(InventoryTab.Backpack);
        }

        /// <summary>当前是否有暂停 / 战斗内设置 / 放弃确认这类系统级模态挡住角色面板。</summary>
        private bool IsBattleSystemModalOpen()
        {
            PausePanelUI pause = FindObjectOfType<PausePanelUI>(true);
            if (pause != null && pause.IsOpen)
            {
                return true;
            }

            SettingsPanelUI settings = FindObjectOfType<SettingsPanelUI>(true);
            if (settings != null && settings.IsOpen)
            {
                return true;
            }

            ConfirmDialogUI dialog = FindObjectOfType<ConfirmDialogUI>(true);
            if (dialog != null && dialog.IsShowing)
            {
                return true;
            }

            return false;
        }

        private void HandlePortraitClicked()
        {
            ToggleCharacterPanel();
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

            // 双轴 / 侵蚀刻度 / 技能冷却与堕化 / 区域提示：能解析到就注入，解析不到就保持旧占位渲染，绝不报错。
            BindHudBattleSystems();

            // 背包整备页左栏同样显示实时生命（BindHealth 内部可重复调用）。
            if (player != null && coordinator != null && coordinator.InventoryPanel != null)
            {
                coordinator.InventoryPanel.BindHealth(player.GetComponent<Health>());
            }

            // 角色详情面板（C / 头像）：注入玩家上下文、双轴、侵蚀、赐福与浮窗。
            BindCharacterPanel();
        }

        /// <summary>
        /// 把玩家上下文一次性注入背包面板的「角色详情」页视图。
        /// 页视图自己在 EnsureInitialized 里也会用 Active 静态实例兜底解析，这里提前注入可避免
        /// 首帧切到该页时出现「—（无数据源）」。页视图不是独立模态，无需登记 UIRouter / 模态通道。
        /// </summary>
        public void BindCharacterPanel()
        {
            ResolveReferences();

            if (characterPanel == null && coordinator != null && coordinator.InventoryPanel != null)
            {
                characterPanel = coordinator.InventoryPanel.CharacterPage;
            }

            if (characterPanel == null)
            {
                return;
            }

            if (player == null)
            {
                return;
            }

            characterPanel.BindAll(
                player.GetComponent<Health>(),
                player.GetComponent<PlayerCombat>(),
                player.Motor,
                player.GetComponent<PlayerSkillController>(),
                player.Inventory,
                runAxes,
                PlayerStatAggregator.Active,
                erosionDriver,
                BlessingRunState.Active);
        }

        /// <summary>
        /// 把腐化 / 理智双轴、侵蚀驱动、技能控制器、污染区注入 HUD。
        /// 与 <see cref="BindAll"/> 分开是为了让外部（测试 / 场景加载较晚）能单独刷新接线。
        /// </summary>
        public void BindHudBattleSystems()
        {
            ResolveReferences();

            if (playerHud == null)
            {
                return;
            }

            if (runAxes != null)
            {
                playerHud.BindAxes(runAxes, erosionDriver);
            }

            if (skillController != null)
            {
                playerHud.BindSkills(skillController);
            }

            playerHud.BindPollutionZones(PollutionZone.ActiveZones);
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

            if (characterPanel == null && coordinator != null && coordinator.InventoryPanel != null)
            {
                characterPanel = coordinator.InventoryPanel.CharacterPage;
            }

            if (characterPanel == null)
            {
                characterPanel = FindObjectOfType<CharacterPanelUI>(true);
            }

            if (blessingCoordinator == null)
            {
                blessingCoordinator = GetComponent<BattleBlessingCoordinator>();
            }

            if (blessingCoordinator == null)
            {
                blessingCoordinator = FindObjectOfType<BattleBlessingCoordinator>(true);
            }

            ResolveBattleSystems();
        }

        /// <summary>
        /// 解析 HUD 需要的战斗系统。优先用 <c>Active</c> 静态实例（系统自己会注册），
        /// 静态实例尚未就绪（Awake 顺序晚于桥接）时退回场景查找，下一帧还能再补。
        /// </summary>
        private void ResolveBattleSystems()
        {
            if (runAxes == null)
            {
                runAxes = RunAxesController.Active;
            }

            if (runAxes == null)
            {
                runAxes = FindObjectOfType<RunAxesController>(true);
            }

            if (erosionDriver == null)
            {
                erosionDriver = CorruptionErosionDriver.Active;
            }

            if (erosionDriver == null)
            {
                erosionDriver = FindObjectOfType<CorruptionErosionDriver>(true);
            }

            if (skillController == null && player != null)
            {
                skillController = player.GetComponent<PlayerSkillController>();
            }

            if (skillController == null)
            {
                skillController = FindObjectOfType<PlayerSkillController>(true);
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

        /// <summary>订阅 HUD 头像点击（C 键之外的第二个角色详情入口）。</summary>
        private void SubscribeHud()
        {
            if (hudSubscribed || playerHud == null)
            {
                return;
            }

            playerHud.PortraitClicked += HandlePortraitClicked;
            hudSubscribed = true;
        }

        private void UnsubscribeHud()
        {
            if (!hudSubscribed)
            {
                return;
            }

            if (playerHud != null)
            {
                playerHud.PortraitClicked -= HandlePortraitClicked;
            }

            hudSubscribed = false;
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
