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

        [Header("行为")]
        [Tooltip("模态面板打开时临时禁用 JoannaPlayer，关闭后恢复。")]
        [SerializeField] private bool suspendPlayerWhenModalOpen = true;

        [Tooltip("启动时自动把背包数据源与玩家上下文注入协调器。")]
        [SerializeField] private bool bindOnStart = true;

        [Tooltip("把 Loot 层并入玩家攻击判定，使可破坏宝箱能被普通攻击打碎。")]
        [SerializeField] private bool extendAttackToLootLayer = true;

        private bool subscribed;
        private bool playerSuspended;

        public JoannaPlayer Player { get { return player; } }
        public BattleLootUICoordinator Coordinator { get { return coordinator; } }
        public PlayerHudUI PlayerHud { get { return playerHud; } }
        public bool IsPlayerSuspended { get { return playerSuspended; } }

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

        /// <summary>测试/外部控制：暂停或恢复玩家控制器。</summary>
        public void SetPlayerSuspended(bool suspended)
        {
            ResolveReferences();
            if (player == null)
            {
                return;
            }

            playerSuspended = suspended;
            player.enabled = !suspended;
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
            if (!playerSuspended)
            {
                return;
            }

            playerSuspended = false;
            if (player != null)
            {
                player.enabled = true;
            }
        }
    }
}
