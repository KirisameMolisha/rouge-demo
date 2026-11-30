using System;
using System.Collections.Generic;
using Rouge.Battle.Inventory;
using Rouge.Battle.Loot;
using Rouge.Core.Data;
using Rouge.UI;
using UnityEngine;
using UnityEngine.Events;

namespace Rouge.Battle.UI
{
    /// <summary>
    /// ▸ 模块：BattleLootUICoordinator（战斗搜刮 UI 场景协调器）
    ///   是什么：战斗场景里挂一个即可，运行时创建并注册 <see cref="UIRouter"/>，把
    ///           <see cref="InventoryPanelUI"/>（背包）、<see cref="LootPanelUI"/>（双栏搜刮）、
    ///           <see cref="InteractionProgressUI"/>（交互提示）串起来：
    ///             · 背包与搜刮面板互斥显示；
    ///             · 自动把最近的可交互物体交给交互提示跟踪，容器打开时自动弹出双栏搜刮；
    ///             · 面板打开时通过 <see cref="IBattleUIModalSink"/> / UnityEvent 通知玩家暂停攻击与输入；
    ///             · 面板丢弃物品时生成地面 <see cref="WorldLootItem"/>。
    ///   解耦：不引用 JoannaPlayer；玩家侧只需调用
    ///         <see cref="BindInventory(IInventoryService)"/>、<see cref="BindPlayerContext(Transform,IBattleUIModalSink)"/>、
    ///         <see cref="OpenLootFor(LootContainer)"/> / <see cref="OpenLootFor(CorpseLootable)"/> / <see cref="OpenInventory"/>，
    ///         或订阅 <see cref="BattleUIModalTracker.ModalStateChanged"/> 自行暂停攻击。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-100)]
    public sealed class BattleLootUICoordinator : MonoBehaviour, IBattleUIModalSink
    {
        [Header("面板引用（留空自动在子节点查找）")]
        [SerializeField] private InventoryPanelUI inventoryPanel;
        [SerializeField] private LootPanelUI lootPanel;
        [SerializeField] private InteractionProgressUI interactionProgress;

        [Tooltip("自动在子节点里查找未指定的面板。")]
        [SerializeField] private bool autoResolvePanels = true;

        [Tooltip("启动时自动在场景里查找实现了 IInventoryService 的组件并绑定。")]
        [SerializeField] private bool autoFindInventoryService = true;

        [Header("地面掉落")]
        [Tooltip("丢弃物品时生成的地面战利品预制体（需含 WorldLootItem）。留空则只抛事件。")]
        [SerializeField] private GameObject worldLootPrefab;

        [Tooltip("地面掉落物的父节点（可选）。")]
        [SerializeField] private Transform worldLootParent;

        [Header("交互提示自动跟踪")]
        [SerializeField] private bool autoTrackInteractions = true;

        [Tooltip("交互探测原点（通常绑定玩家 Transform）；留空使用本组件所在物体。")]
        [SerializeField] private Transform interactionOrigin;

        [Tooltip("探测半径（世界单位）。")]
        [SerializeField] private float interactionRadius = 2.4f;

        [Tooltip("探测间隔（秒），避免每帧 FindNearest。")]
        [SerializeField] private float interactionPollInterval = 0.12f;

        [Tooltip("容器交互完成（Opened）时自动打开双栏搜刮面板。")]
        [SerializeField] private bool autoOpenLootPanel = true;

        [Header("战斗输入暂停（可选，替代代码接口）")]
        [Tooltip("模态面板打开时触发，可在此禁用玩家攻击组件。")]
        [SerializeField] private UnityEvent onBattleInputBlocked;

        [Tooltip("最后一个模态面板关闭时触发，可在此恢复玩家攻击组件。")]
        [SerializeField] private UnityEvent onBattleInputResumed;

        private UIRouter router;
        private IInventoryService inventory;
        private IBattleUIModalSink externalModalSink;
        private GameObject trackedInteractableObject;
        private LootContainer trackedContainer;
        private float pollTimer;
        private bool battleInputBlocked;
        private bool warnedMissingWorldLootPrefab;

        /// <summary>上一次背包开关所在的帧，用于同帧去重（B 双向开关）。</summary>
        private int lastInventoryToggleFrame = -1;

        /// <summary>本次运行共享的路由（注册了本场景的面板）。</summary>
        public UIRouter Router { get { return router; } }

        public InventoryPanelUI InventoryPanel { get { return inventoryPanel; } }

        public LootPanelUI LootPanel { get { return lootPanel; } }

        public InteractionProgressUI InteractionProgress { get { return interactionProgress; } }

        /// <summary>当前是否处于“战斗输入应暂停”的模态状态。</summary>
        public bool IsBattleInputBlocked { get { return battleInputBlocked; } }

        /// <summary>物品被丢弃（item, count, 世界坐标, 是否来自随身槽）。</summary>
        public event Action<ItemDefinitionSO, int, Vector3, bool> ItemDropped;

        /// <summary>战斗输入暂停状态变化。</summary>
        public event Action<bool> BattleInputBlockedChanged;

        /// <summary>面板打开（转发路由事件）。</summary>
        public event Action<UIPanel> PanelOpened;

        /// <summary>面板关闭（转发路由事件）。</summary>
        public event Action<UIPanel> PanelClosed;

        private void Awake()
        {
            if (interactionOrigin == null)
            {
                interactionOrigin = transform;
            }

            ResolvePanels();
            BuildRouter();
            HookPanels();
        }

        private void Start()
        {
            if (inventory == null && autoFindInventoryService)
            {
                TryAutoBindInventory();
            }
        }

        private void Update()
        {
            if (!autoTrackInteractions || interactionProgress == null)
            {
                return;
            }

            if (BattleUIModalTracker.AnyModalOpen)
            {
                interactionProgress.Hide();
                return;
            }

            pollTimer -= Time.unscaledDeltaTime;
            if (pollTimer > 0f)
            {
                return;
            }

            pollTimer = Mathf.Max(0.03f, interactionPollInterval);
            UpdateNearestInteractable();
        }

        private void OnDestroy()
        {
            if (router != null)
            {
                router.PanelOpened -= HandlePanelOpened;
                router.PanelClosed -= HandlePanelClosed;
                router.Clear();
                router = null;
            }

            DetachTrackedContainer();

            if (inventoryPanel != null)
            {
                inventoryPanel.ItemDropped -= HandlePanelItemDropped;
            }

            if (lootPanel != null)
            {
                lootPanel.ItemDropped -= HandleLootPanelItemDropped;
            }

            SetBattleInputBlocked(false);
            BattleUIModalTracker.Set(this, false);
        }

        // ── 公开绑定接口（供 T3 玩家控制器 / T5 场景集成调用） ─────────────

        /// <summary>绑定背包数据源（IInventoryService），同时注入背包面板与搜刮面板右栏。</summary>
        public void BindInventory(IInventoryService service)
        {
            inventory = service;
            if (inventoryPanel != null)
            {
                inventoryPanel.BindInventory(service);
            }

            if (lootPanel != null)
            {
                lootPanel.BindInventory(service);
            }
        }

        /// <summary>绑定玩家上下文：交互探测原点、丢弃落点、战斗输入暂停接收方。</summary>
        public void BindPlayerContext(Transform player, IBattleUIModalSink modalSink = null)
        {
            if (player != null)
            {
                interactionOrigin = player;
                if (lootPanel != null)
                {
                    lootPanel.BindDropOrigin(player);
                }
            }

            if (modalSink != null)
            {
                externalModalSink = modalSink;
            }
        }

        /// <summary>绑定外部模态接收方（例如 JoannaPlayer 实现的接口）。</summary>
        public void BindModalSink(IBattleUIModalSink modalSink)
        {
            externalModalSink = modalSink;
        }

        /// <summary>手动注册额外面板（默认已注册子节点内的全部 UIPanel）。</summary>
        public void RegisterPanel(UIPanel panel)
        {
            if (router != null && panel != null)
            {
                router.Register(panel);
            }
        }

        /// <summary>打开背包面板。</summary>
        public void OpenInventory()
        {
            if (inventoryPanel == null)
            {
                Debug.LogWarning("[BattleLootUICoordinator] 未配置 InventoryPanelUI。", this);
                return;
            }

            inventoryPanel.Open();
        }

        /// <summary>
        /// 开关背包面板（B 键双向开关）。
        /// 键位约定（#4 修订）：<c>B</c> 打开 / 再次 <c>B</c> 关闭；<c>Tab</c> 仍保持解绑（不注册）。
        /// <c>Esc</c>（UIPanel 的返回语义）与右上角关闭按钮依旧可以关闭背包。
        /// </summary>
        public void ToggleInventory()
        {
            if (inventoryPanel == null)
            {
                Debug.LogWarning("[BattleLootUICoordinator] 未配置 InventoryPanelUI。", this);
                return;
            }

            // 同一帧只认一次：玩家控制器（B 打开）与桥接的「暂停期间 B 关闭」轮询可能在同一帧各触发一次，
            // 也可能出现「刚关闭、玩家控制器立刻被唤醒又按到同一次 B」的情况；统一在这里去重。
            if (Time.frameCount == lastInventoryToggleFrame)
            {
                return;
            }

            lastInventoryToggleFrame = Time.frameCount;

            if (inventoryPanel.IsOpen)
            {
                inventoryPanel.Close();
            }
            else
            {
                inventoryPanel.Open();
            }
        }

        /// <summary>打开容器双栏搜刮。</summary>
        public void OpenLootFor(LootContainer container)
        {
            if (lootPanel == null || container == null)
            {
                return;
            }

            lootPanel.OpenForContainer(container);
        }

        /// <summary>打开尸体双栏搜刮。</summary>
        public void OpenLootFor(CorpseLootable corpse)
        {
            if (lootPanel == null || corpse == null)
            {
                return;
            }

            lootPanel.OpenForCorpse(corpse);
        }

        /// <summary>按对象类型自动打开双栏搜刮（LootContainer / CorpseLootable）。</summary>
        public bool OpenLootFor(object sourceObject)
        {
            if (lootPanel == null)
            {
                return false;
            }

            return lootPanel.OpenFor(sourceObject);
        }

        /// <summary>关闭全部战斗 UI 面板。</summary>
        public void CloseAll()
        {
            router?.CloseAll();
        }

        // ── IBattleUIModalSink ────────────────────────────────────────────

        public void OnBattleUIModalOpened(UnityEngine.Object panel)
        {
            externalModalSink?.OnBattleUIModalOpened(panel);
            SetBattleInputBlocked(true);
        }

        public void OnBattleUIModalClosed(UnityEngine.Object panel)
        {
            externalModalSink?.OnBattleUIModalClosed(panel);
            if (!BattleUIModalTracker.AnyModalOpen)
            {
                SetBattleInputBlocked(false);
            }
        }

        // ── 内部 ──────────────────────────────────────────────────────────

        private void ResolvePanels()
        {
            if (!autoResolvePanels)
            {
                return;
            }

            if (inventoryPanel == null)
            {
                inventoryPanel = GetComponentInChildren<InventoryPanelUI>(true);
            }

            if (lootPanel == null)
            {
                lootPanel = GetComponentInChildren<LootPanelUI>(true);
            }

            if (interactionProgress == null)
            {
                interactionProgress = GetComponentInChildren<InteractionProgressUI>(true);
            }
        }

        private void BuildRouter()
        {
            if (router != null)
            {
                return;
            }

            router = new UIRouter();
            router.PanelOpened += HandlePanelOpened;
            router.PanelClosed += HandlePanelClosed;

            UIPanel[] panels = GetComponentsInChildren<UIPanel>(true);
            router.RegisterAll(panels);

            if (inventoryPanel != null)
            {
                router.Register(inventoryPanel);
            }

            if (lootPanel != null)
            {
                router.Register(lootPanel);
            }
        }

        private void HookPanels()
        {
            if (inventoryPanel != null)
            {
                inventoryPanel.BindModalSink(this);
                inventoryPanel.ItemDropped += HandlePanelItemDropped;
                if (inventory != null)
                {
                    inventoryPanel.BindInventory(inventory);
                }
            }

            if (lootPanel != null)
            {
                lootPanel.BindModalSink(this);
                lootPanel.ItemDropped += HandleLootPanelItemDropped;
                if (interactionOrigin != null)
                {
                    lootPanel.BindDropOrigin(interactionOrigin);
                }

                if (inventory != null)
                {
                    lootPanel.BindInventory(inventory);
                }
            }
        }

        private void HandlePanelOpened(UIPanel panel)
        {
            PanelOpened?.Invoke(panel);
            if (panel == null || router == null)
            {
                return;
            }

            if (panel is LootPanelUI)
            {
                if (inventoryPanel != null && inventoryPanel.IsOpen)
                {
                    router.Close(inventoryPanel);
                }
            }
            else if (panel is InventoryPanelUI)
            {
                if (lootPanel != null && lootPanel.IsOpen)
                {
                    router.Close(lootPanel);
                }
            }
        }

        private void HandlePanelClosed(UIPanel panel)
        {
            PanelClosed?.Invoke(panel);
        }

        private void UpdateNearestInteractable()
        {
            Vector2 position = interactionOrigin != null ? (Vector2)interactionOrigin.position : Vector2.zero;
            GameObject interactor = interactionOrigin != null ? interactionOrigin.gameObject : gameObject;
            IInteractable nearest = LootInteractables.FindNearest(position, interactionRadius, interactor);
            Component component = nearest as Component;
            GameObject target = component != null ? component.gameObject : null;

            if (target == trackedInteractableObject)
            {
                return;
            }

            DetachTrackedContainer();
            trackedInteractableObject = target;

            if (nearest == null)
            {
                interactionProgress.Untrack();
                interactionProgress.Hide();
                return;
            }

            if (component != null)
            {
                interactionProgress.Track(target);
            }
            else
            {
                interactionProgress.Bind(nearest, nearest as IInteractionProgressSource);
            }

            LootContainer container = nearest as LootContainer;
            if (container != null && autoOpenLootPanel)
            {
                trackedContainer = container;
                container.Opened += HandleTrackedContainerOpened;
            }
        }

        private void HandleTrackedContainerOpened(LootContainer container)
        {
            if (container == null)
            {
                return;
            }

            OpenLootFor(container);
        }

        private void DetachTrackedContainer()
        {
            if (trackedContainer != null)
            {
                trackedContainer.Opened -= HandleTrackedContainerOpened;
                trackedContainer = null;
            }
        }

        private void HandlePanelItemDropped(ItemDefinitionSO item, int count, bool fromQuickSlot)
        {
            SpawnWorldLoot(item, count, ResolveDropPosition(), fromQuickSlot);
        }

        private void HandleLootPanelItemDropped(ItemDefinitionSO item, int count, Vector3 position, bool fromQuickSlot)
        {
            SpawnWorldLoot(item, count, position, fromQuickSlot);
        }

        private void SpawnWorldLoot(ItemDefinitionSO item, int count, Vector3 position, bool fromQuickSlot)
        {
            ItemDropped?.Invoke(item, count, position, fromQuickSlot);

            if (item == null || count <= 0)
            {
                return;
            }

            if (worldLootPrefab == null)
            {
                if (!warnedMissingWorldLootPrefab)
                {
                    warnedMissingWorldLootPrefab = true;
                    Debug.LogWarning("[BattleLootUICoordinator] 未配置地面掉落预制体，丢弃的物品不会出现在地面上。", this);
                }

                return;
            }

            WorldLootItem.Spawn(worldLootPrefab, item, count, position, worldLootParent);
        }

        private Vector3 ResolveDropPosition()
        {
            return interactionOrigin != null ? interactionOrigin.position : transform.position;
        }

        private void SetBattleInputBlocked(bool blocked)
        {
            if (battleInputBlocked == blocked)
            {
                return;
            }

            battleInputBlocked = blocked;
            if (blocked)
            {
                onBattleInputBlocked?.Invoke();
            }
            else
            {
                onBattleInputResumed?.Invoke();
            }

            BattleInputBlockedChanged?.Invoke(blocked);
        }

        private void TryAutoBindInventory()
        {
            MonoBehaviour[] behaviours = FindObjectsOfType<MonoBehaviour>(true);
            for (int i = 0; i < behaviours.Length; i++)
            {
                IInventoryService service = behaviours[i] as IInventoryService;
                if (service != null)
                {
                    BindInventory(service);
                    return;
                }
            }
        }
    }
}
