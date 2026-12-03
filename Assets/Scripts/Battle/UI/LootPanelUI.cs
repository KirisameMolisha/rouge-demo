using System;
using System.Collections.Generic;
using Rouge.Battle.Inventory;
using Rouge.Battle.Loot;
using Rouge.Core.Data;
using Rouge.UI;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Rouge.Battle.UI
{
    /// <summary>
    /// ▸ 模块：LootPanelUI（双栏搜刮面板，UIPanelId.Loot）
    ///   是什么：左侧列出容器 / 尸体的战利品堆（<see cref="LootEntryUI"/>），右侧复用
    ///           <see cref="InventoryGridView"/> 展示玩家背包，形成“左取右放”的对比界面。
    ///   规则：
    ///     · 点击左栏物品 → 走来源的 TryTake → <see cref="InventoryLootCollector"/> → IInventoryService.TryAddItem；
    ///     · 格位满或总重量达负重上限 100% 时 **不自动替换**，分别提示「背包格位已满…」与「负重已达上限（100%）…」；
    ///     · 右侧右键 / 点击丢弃可腾出格位后继续拾取；
    ///     · 来源 Depleted / 点击关闭 / Esc → 关闭面板。
    ///   解耦：通过 <see cref="BindInventory"/>、<see cref="OpenForContainer"/>、<see cref="OpenForCorpse"/>
    ///         由协调器或玩家控制器注入，不引用 JoannaPlayer。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class LootPanelUI : UIPanel
    {
        [Header("左栏：战利品列表")]
        [Tooltip("战利品行父节点（通常带 Vertical Layout Group）。")]
        [SerializeField] private RectTransform leftContent;

        [Tooltip("战利品行预制体（含 LootEntryUI）。")]
        [SerializeField] private LootEntryUI entryPrefab;

        [Tooltip("场景里已摆好的行；为空则运行时实例化。")]
        [SerializeField] private List<LootEntryUI> existingEntries = new List<LootEntryUI>();

        [SerializeField] private TextMeshProUGUI titleText;
        [SerializeField] private TextMeshProUGUI emptyLeftText;

        [Tooltip("“全部拾取”按钮（可选）。")]
        [SerializeField] private Button takeAllButton;

        [Header("右栏：玩家背包")]
        [Tooltip("背包网格视图（复用 InventoryGridView）。")]
        [SerializeField] private InventoryGridView inventoryGrid;

        [Header("公用")]
        [Tooltip("物品详情浮窗（左右两栏共用）。")]
        [SerializeField] private ItemTooltipUI tooltip;

        [SerializeField] private Button closeButton;

        [Tooltip("操作提示文本（背包已满 / 已拾取 / 已丢弃）。")]
        [SerializeField] private TextMeshProUGUI messageText;

        [SerializeField] private Color messageColor = new Color(0.86f, 0.9f, 0.96f, 1f);
        [SerializeField] private Color warningColor = new Color(1f, 0.42f, 0.38f, 1f);

        [Tooltip("提示停留时长（秒）。")]
        [SerializeField] private float messageDuration = 4f;

        [Header("关闭 / 暂停")]
        [Tooltip("来源被搜刮一空时自动关闭。")]
        [SerializeField] private bool closeWhenDepleted = true;

        [Tooltip("面板打开时通知玩家暂停攻击 / 输入。")]
        [SerializeField] private bool pauseBattleInputWhenOpen = true;

        [Header("丢弃位置")]
        [Tooltip("丢弃物品的参考点（通常绑定玩家 Transform）。")]
        [SerializeField] private Transform dropOrigin;

        [Tooltip("相对参考点的偏移。")]
        [SerializeField] private Vector3 dropOffset = new Vector3(0f, -0.4f, 0f);

        [Header("外部钩子（可选，替代代码接口）")]
        [SerializeField] private UnityEvent onOpenedForExternal;
        [SerializeField] private UnityEvent onClosedForExternal;

        private readonly List<LootEntryUI> rows = new List<LootEntryUI>();
        private readonly HashSet<LootEntryUI> hookedRows = new HashSet<LootEntryUI>();
        private IInventoryService inventory;
        private InventoryLootCollector collector;
        private IBattleUIModalSink modalSink;
        private ILootSource source;
        private float messageTimer;

        /// <summary>物品被丢弃（item, count, 世界坐标, 是否来自随身槽），由协调器生成地面 WorldLootItem。</summary>
        public event Action<ItemDefinitionSO, int, Vector3, bool> ItemDropped;

        /// <summary>当前绑定的背包服务。</summary>
        public IInventoryService InventoryService { get { return inventory; } }

        /// <summary>当前战利品来源。</summary>
        public ILootSource Source { get { return source; } }

        /// <summary>右栏背包网格。</summary>
        public InventoryGridView InventoryGrid { get { return inventoryGrid; } }

        protected override UIPanelId DefaultPanelId
        {
            get { return UIPanelId.Loot; }
        }

        /// <summary>与背包面板同组互斥（由 UIRouter 统一保证，不再只靠协调器特判）。</summary>
        protected override UIPanelGroup DefaultPanelGroup
        {
            get { return UIPanelGroup.BattleModal; }
        }

        protected override void OnInitialize()
        {
            EnsureInventoryGrid();

            if (tooltip == null)
            {
                tooltip = GetComponentInChildren<ItemTooltipUI>(true);
            }

            if (inventoryGrid != null)
            {
                inventoryGrid.SetTooltip(tooltip);
                inventoryGrid.ItemDropped += HandleGridItemDropped;
                if (inventory != null)
                {
                    inventoryGrid.Bind(inventory, tooltip);
                }
            }

            if (closeButton != null)
            {
                closeButton.onClick.AddListener(Close);
            }

            if (takeAllButton != null)
            {
                takeAllButton.onClick.AddListener(TakeAll);
            }
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();

            if (closeButton != null)
            {
                closeButton.onClick.RemoveListener(Close);
            }

            if (takeAllButton != null)
            {
                takeAllButton.onClick.RemoveListener(TakeAll);
            }

            if (inventoryGrid != null)
            {
                inventoryGrid.ItemDropped -= HandleGridItemDropped;
            }

            DisposeSource();
            BattleUIModalTracker.Set(this, false);
        }

        /// <summary>绑定背包数据源（右栏）。</summary>
        public void BindInventory(IInventoryService service)
        {
            inventory = service;
            inventoryGrid?.Bind(service, tooltip);
        }

        /// <summary>绑定战斗输入暂停接收方（可选）。</summary>
        public void BindModalSink(IBattleUIModalSink sink)
        {
            modalSink = sink;
        }

        /// <summary>绑定丢弃参考点（通常传玩家 Transform）。</summary>
        public void BindDropOrigin(Transform origin)
        {
            dropOrigin = origin;
        }

        /// <summary>打开容器战利品。</summary>
        public void OpenForContainer(LootContainer container)
        {
            if (container == null)
            {
                return;
            }

            OpenSource(new ContainerLootSource(container));
        }

        /// <summary>打开尸体战利品。</summary>
        public void OpenForCorpse(CorpseLootable corpse)
        {
            if (corpse == null)
            {
                return;
            }

            OpenSource(new CorpseLootSource(corpse));
        }

        /// <summary>按场景对象类型自动适配并打开（LootContainer / CorpseLootable）。</summary>
        public bool OpenFor(object sourceObject)
        {
            ILootSource created;
            if (!LootSourceFactory.TryCreate(sourceObject, out created))
            {
                Debug.LogWarning("[LootPanelUI] 无法识别的战利品来源：" + (sourceObject != null ? sourceObject.ToString() : "null"), this);
                return false;
            }

            OpenSource(created);
            return true;
        }

        /// <summary>直接打开一个已适配的来源。</summary>
        public void OpenSource(ILootSource lootSource)
        {
            if (lootSource == null)
            {
                return;
            }

            if (source == lootSource)
            {
                Open();
                return;
            }

            DisposeSource();
            source = lootSource;
            source.Changed += HandleSourceChanged;
            source.Depleted += HandleSourceDepleted;

            Open();
            if (IsOpen)
            {
                RefreshLeft();
            }
        }

        /// <summary>
        /// 把左栏第 index 堆尽量拾取进背包。
        /// 判定顺序与 <see cref="Rouge.Battle.Player.PlayerInventory.TryCollect"/> 语义对齐：
        /// 负重上限是硬闸；未达上限时先让收集器尝试同族同级融合，剩余件再按格位/负重放置。
        /// 因此这里不再预先判定 FreeSlots，避免主背包满格时可融合的 Build 被提前拒收。
        /// </summary>
        public bool TakeStack(int index)
        {
            if (source == null)
            {
                ShowMessage(ConfigUITexts.Loot.NoSource, true);
                return false;
            }

            if (inventory == null)
            {
                ShowMessage(ConfigUITexts.Loot.NoInventory, true);
                return false;
            }

            if (!source.CanTake)
            {
                ShowMessage(
                    string.IsNullOrEmpty(source.TakeBlockedReason)
                        ? ConfigUITexts.Loot.Unavailable
                        : source.TakeBlockedReason,
                    true);
                return false;
            }

            // 负重上限是硬闸：总重 ≥ maxWeight 时禁止任何拾取（纯融合也不例外），
            // 与 PlayerInventory.TryCollect「剩余件不得绕过负重判定」保持一致。
            if (inventory.IsWeightCapped)
            {
                ShowMessage(ConfigUITexts.Loot.WeightCapped, true);
                return false;
            }

            // 不再在调用收集器之前预判 FreeSlots：收集器内部（PlayerInventory.TryCollect）
            // 先尝试同族同级融合、剩余件再按格位/负重放置；满格时纯融合仍可成功并把原格升阶。
            if (collector == null)
            {
                collector = new InventoryLootCollector(inventory);
            }

            ItemDefinitionSO item;
            int count;
            bool taken = source.TryTake(index, collector, out item, out count);
            if (!taken)
            {
                ShowMessage(inventory.FreeSlots <= 0
                    ? ConfigUITexts.Loot.BagFull
                    : ConfigUITexts.Loot.BagOrWeightShort, true);
                return false;
            }

            if (tooltip != null)
            {
                tooltip.Hide();
            }

            ShowMessage(UIText.Format(
                ConfigUITexts.Loot.TakenStack,
                ItemDisplayUtility.GetDisplayName(item),
                count));
            inventoryGrid?.Refresh();
            RefreshLeft();
            return true;
        }

        /// <summary>依次拾取左栏第一堆，直到背包满或来源为空。</summary>
        public void TakeAll()
        {
            if (source == null || inventory == null)
            {
                return;
            }

            int guard = 0;
            int total = 0;
            while (source != null && source.CanTake && source.StackCount > 0 && guard++ < 128)
            {
                if (inventory.IsWeightCapped)
                {
                    ShowMessage(ConfigUITexts.Loot.WeightCapped, true);
                    return;
                }

                if (!TakeStack(0))
                {
                    return;
                }

                total++;
            }

            if (total > 0)
            {
                ShowMessage(UIText.Format(ConfigUITexts.Loot.TakenAll, total));
            }
        }

        /// <summary>重新渲染左右两栏。</summary>
        public void RefreshAll()
        {
            RefreshLeft();
            inventoryGrid?.Refresh();
        }

        protected override void OnWillShow()
        {
            base.OnWillShow();

            EnsureInventoryGrid();

            if (inventoryGrid != null && inventory != null)
            {
                if (!inventoryGrid.IsBound)
                {
                    inventoryGrid.Bind(inventory, tooltip);
                }

                inventoryGrid.Refresh();
            }

            RefreshLeft();
            ClearMessage();

            if (pauseBattleInputWhenOpen)
            {
                BattleUIModalTracker.Set(this, true);
                modalSink?.OnBattleUIModalOpened(this);
                onOpenedForExternal?.Invoke();
            }
        }

        protected override void OnDidHide()
        {
            base.OnDidHide();

            if (tooltip != null)
            {
                tooltip.Hide();
            }

            ClearMessage();
            DisposeSource();

            BattleUIModalTracker.Set(this, false);
            if (pauseBattleInputWhenOpen)
            {
                modalSink?.OnBattleUIModalClosed(this);
                onClosedForExternal?.Invoke();
            }
        }

        protected override bool HandleBack()
        {
            Close();
            return true;
        }

        protected override void Update()
        {
            base.Update();

            if (messageTimer <= 0f)
            {
                return;
            }

            messageTimer -= Time.unscaledDeltaTime;
            if (messageTimer <= 0f)
            {
                ClearMessage();
            }
        }

        private void EnsureInventoryGrid()
        {
            if (inventoryGrid == null)
            {
                inventoryGrid = GetComponentInChildren<InventoryGridView>(true);
            }
        }

        private void EnsureRows(int needed)
        {
            if (needed <= 0)
            {
                return;
            }

            if (entryPrefab == null && existingEntries.Count == 0)
            {
                Debug.LogWarning("[LootPanelUI] 未配置 entryPrefab 且 existingEntries 为空，无法生成战利品行。", this);
                return;
            }

            Transform parent = leftContent != null ? leftContent : transform;

            while (rows.Count < needed)
            {
                int index = rows.Count;
                LootEntryUI row = index < existingEntries.Count ? existingEntries[index] : null;
                if (row == null && entryPrefab != null)
                {
                    row = Instantiate(entryPrefab, parent);
                    row.name = "LootRow_" + (index + 1);
                }

                if (row == null)
                {
                    break;
                }

                rows.Add(row);
                HookRow(row);
            }
        }

        private void HookRow(LootEntryUI row)
        {
            if (row == null || !hookedRows.Add(row))
            {
                return;
            }

            row.PointerEntered += HandleRowPointerEntered;
            row.PointerMoved += HandleRowPointerMoved;
            row.PointerExited += HandleRowPointerExited;
            row.Clicked += HandleRowClicked;
        }

        private void RefreshLeft()
        {
            IReadOnlyList<LootStack> entries = source != null ? source.Entries : null;
            int count = entries != null ? entries.Count : 0;

            if (titleText != null)
            {
                titleText.text = source != null
                    ? UIText.Format(ConfigUITexts.Loot.TitleFormat, source.Title, count, source.TotalItemCount)
                    : ConfigUITexts.Loot.TitleDefault;
            }

            EnsureRows(count);
            for (int i = 0; i < rows.Count; i++)
            {
                LootEntryUI row = rows[i];
                if (row == null)
                {
                    continue;
                }

                if (i < count && entries != null)
                {
                    row.gameObject.SetActive(true);
                    row.Bind(i, entries[i], source != null && source.CanTake);
                }
                else
                {
                    row.Clear();
                    row.gameObject.SetActive(false);
                }
            }

            if (emptyLeftText != null)
            {
                bool showEmpty = count <= 0;
                emptyLeftText.gameObject.SetActive(showEmpty);
                if (showEmpty)
                {
                    if (source == null)
                    {
                        emptyLeftText.text = ConfigUITexts.Loot.EmptyNoSource;
                    }
                    else if (!source.IsAvailable)
                    {
                        emptyLeftText.text = ConfigUITexts.Loot.EmptySourceInvalid;
                    }
                    else
                    {
                        emptyLeftText.text = ConfigUITexts.Loot.EmptyDepleted;
                    }
                }
            }

            if (source != null && !source.CanTake && !string.IsNullOrEmpty(source.TakeBlockedReason))
            {
                ShowMessage(source.TakeBlockedReason, true);
            }
        }

        private void HandleRowClicked(LootEntryUI row)
        {
            if (row == null || row.IsEmpty)
            {
                return;
            }

            TakeStack(row.Index);
        }

        private void HandleRowPointerEntered(LootEntryUI row, Vector2 screenPosition)
        {
            if (tooltip == null || row == null || row.IsEmpty)
            {
                return;
            }

            tooltip.Show(row.Stack.Item, row.Stack.Count, screenPosition);
        }

        private void HandleRowPointerMoved(LootEntryUI row, Vector2 screenPosition)
        {
            if (tooltip != null)
            {
                tooltip.MoveTo(screenPosition);
            }
        }

        private void HandleRowPointerExited(LootEntryUI row)
        {
            if (tooltip != null)
            {
                tooltip.Hide();
            }
        }

        private void HandleGridItemDropped(ItemDefinitionSO item, int count, bool fromQuickSlot)
        {
            Vector3 position = dropOrigin != null ? dropOrigin.position + dropOffset : transform.position;
            ItemDropped?.Invoke(item, count, position, fromQuickSlot);
            ShowMessage(UIText.Format(
                ConfigUITexts.Loot.DroppedHint,
                ItemDisplayUtility.GetDisplayName(item),
                count));
            RefreshLeft();
        }

        private void HandleSourceChanged()
        {
            RefreshLeft();
        }

        private void HandleSourceDepleted()
        {
            RefreshLeft();
            if (closeWhenDepleted && IsOpen)
            {
                ShowMessage(ConfigUITexts.Loot.ContainerDepleted);
                Close();
            }
        }

        private void DisposeSource()
        {
            if (source == null)
            {
                return;
            }

            source.Changed -= HandleSourceChanged;
            source.Depleted -= HandleSourceDepleted;
            source.Dispose();
            source = null;
        }

        private void ShowMessage(string message, bool warning = false)
        {
            if (messageText == null)
            {
                return;
            }

            bool show = !string.IsNullOrEmpty(message);
            messageText.text = show ? message : string.Empty;
            messageText.color = warning ? warningColor : messageColor;
            messageText.gameObject.SetActive(show);
            messageTimer = show ? Mathf.Max(0.5f, messageDuration) : 0f;
        }

        private void ClearMessage()
        {
            messageTimer = 0f;
            if (messageText != null)
            {
                messageText.text = string.Empty;
                messageText.gameObject.SetActive(false);
            }
        }
    }
}
