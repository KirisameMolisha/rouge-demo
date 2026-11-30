using System;
using Rouge.Battle.Inventory;
using Rouge.Core.Data;
using Rouge.UI;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Rouge.Battle.UI
{
    /// <summary>战斗 UI 模态接收方：面板打开/关闭时暂停或恢复玩家攻击与输入。</summary>
    public interface IBattleUIModalSink
    {
        /// <summary>某个战斗 UI 面板打开（战斗输入应暂停）。</summary>
        void OnBattleUIModalOpened(UnityEngine.Object panel);

        /// <summary>某个战斗 UI 面板关闭（若已无其他面板可恢复战斗输入）。</summary>
        void OnBattleUIModalClosed(UnityEngine.Object panel);
    }

    /// <summary>
    /// ▸ 模块：InventoryPanelUI（背包面板，UIPanelId.Inventory）
    ///   是什么：B 开关的背包界面，内部复用 <see cref="InventoryGridView"/> 渲染主背包 6 格
    ///           （前 2 格安全格金色高亮）+ 1 格随身补给槽，底部展示「占格：x/y · 总重量：a/b（p%）」，
    ///           总重量超过负重上限 70% 变色预警，达到 100% 显示上限禁拾提示。
    ///   解耦：通过 <see cref="BindInventory(IInventoryService)"/> 由协调器或玩家控制器注入数据源，
    ///         本类不引用 JoannaPlayer；丢弃通过 <see cref="ItemDropped"/> 事件抛给外部生成地面掉落物。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class InventoryPanelUI : UIPanel
    {
        [Header("绑定")]
        [Tooltip("背包网格视图；留空时自动在本面板子节点查找。")]
        [SerializeField] private InventoryGridView grid;

        [Tooltip("关闭按钮（右上角 ×）。")]
        [SerializeField] private Button closeButton;

        [Tooltip("标题文本，默认“背包”。")]
        [SerializeField] private TextMeshProUGUI titleText;

        [Header("三栏内容区")]
        [Tooltip("右轨页签（u4 背包 / u5 技能树）；点击后在内容区切换主背包网格与技能树占位页。")]
        [SerializeField] private InventoryTabRailUI tabRail;

        [Tooltip("左栏属性区：Joanna 头像。")]
        [SerializeField] private Image portraitImage;

        [Tooltip("左栏属性文本（生命 / 攻击 / 移速 / 当前总重）。")]
        [SerializeField] private TextMeshProUGUI statText;

        [Tooltip("左栏理智进度条填充图（占位）。")]
        [SerializeField] private Image sanityStatFill;

        [Tooltip("左栏理智进度条文本（占位）。")]
        [SerializeField] private TextMeshProUGUI sanityStatText;

        [Tooltip("左栏腐化进度条填充图（占位）。")]
        [SerializeField] private Image corruptionStatFill;

        [Tooltip("左栏腐化进度条文本（占位）。")]
        [SerializeField] private TextMeshProUGUI corruptionStatText;

        [Tooltip("内容区：主背包网格页根节点（u5 页签时隐藏）。")]
        [SerializeField] private GameObject backpackPage;

        [Tooltip("内容区：局内技能树占位页（u5 页签时显示）。")]
        [SerializeField] private SkillTreePlaceholderUI skillTreePage;

        [Header("行为")]
        [Tooltip("面板打开时通知玩家暂停攻击 / 输入（通过 IBattleUIModalSink 或下方事件）。")]
        [SerializeField] private bool pauseBattleInputWhenOpen = true;

        [Header("外部钩子（可选，替代代码接口）")]
        [Tooltip("面板打开时触发，可在此暂停玩家攻击。")]
        [SerializeField] private UnityEvent onOpenedForExternal;

        [Tooltip("面板关闭时触发，可在此恢复玩家攻击。")]
        [SerializeField] private UnityEvent onClosedForExternal;

        private IInventoryService inventory;
        private IBattleUIModalSink modalSink;
        private Rouge.Battle.Combat.Health health;

        /// <summary>物品被丢弃（item, count, 是否来自随身槽），由协调器生成地面 WorldLootItem。</summary>
        public event Action<ItemDefinitionSO, int, bool> ItemDropped;

        /// <summary>当前绑定的背包服务。</summary>
        public IInventoryService InventoryService { get { return inventory; } }

        /// <summary>网格视图（外部可读取 Tooltip / 提示区）。</summary>
        public InventoryGridView Grid { get { return grid; } }

        /// <summary>当前总重量占负重上限的比例（无数据源时为 0）。</summary>
        public float WeightRatio { get { return inventory != null ? inventory.WeightRatio : 0f; } }

        /// <summary>是否已达负重硬上限（100%），此时禁止继续拾取。</summary>
        public bool IsWeightCapped { get { return inventory != null && inventory.IsWeightCapped; } }

        /// <summary>当前内容页（背包网格 / 技能树占位）。</summary>
        public InventoryTab ActiveTab { get { return tabRail != null ? tabRail.ActiveTab : InventoryTab.Backpack; } }

        /// <summary>右轨页签（供探针点击 u4 / u5）。</summary>
        public InventoryTabRailUI TabRail { get { return tabRail; } }

        /// <summary>局内技能树占位页（供探针断言）。</summary>
        public SkillTreePlaceholderUI SkillTreePage { get { return skillTreePage; } }

        /// <summary>主背包网格页根节点（供探针断言显示/隐藏）。</summary>
        public GameObject BackpackPage { get { return backpackPage; } }

        /// <summary>左栏属性文本（生命 / 攻击 / 移速 / 当前总重）。</summary>
        public string StatLabel { get { return statText != null ? statText.text : string.Empty; } }

        /// <summary>左栏理智占位条文本。</summary>
        public string SanityStatLabel { get { return sanityStatText != null ? sanityStatText.text : string.Empty; } }

        /// <summary>左栏腐化占位条文本。</summary>
        public string CorruptionStatLabel { get { return corruptionStatText != null ? corruptionStatText.text : string.Empty; } }

        /// <summary>
        /// 切换内容区：背包网格 ↔ 局内技能树占位页（u4 / u5 页签调用）。
        /// 只切显示，不改背包数据。
        /// </summary>
        public void ShowTab(InventoryTab tab)
        {
            if (tabRail != null)
            {
                tabRail.SetActiveTab(tab);
            }

            ApplyTab(tab);
        }

        /// <summary>绑定玩家生命组件（可选）；未绑定时左栏生命显示占位符。</summary>
        public void BindHealth(Rouge.Battle.Combat.Health target)
        {
            health = target;
            RefreshStatText();
        }

        /// <summary>刷新左栏属性文本：生命（真实值或占位）/ 攻击 / 移速 / 当前总重。</summary>
        public void RefreshStatText()
        {
            if (statText == null)
            {
                return;
            }

            string hpLine = "生命：— / —";
            if (health != null)
            {
                hpLine = "生命：" + Mathf.Max(0, health.CurrentHp) + " / " + Mathf.Max(1, health.MaxHp);
            }

            string weightLine = "当前总重：0 / 0（0%）";
            if (inventory != null)
            {
                int percent = Mathf.RoundToInt(inventory.WeightRatio * 100f);
                weightLine = "当前总重：" + FormatWeight(inventory.CurrentTotalWeight) + " / " +
                             FormatWeight(inventory.MaxWeight) + "（" + percent + "%）";
            }

            statText.text = hpLine + "\n攻击：待接入\n移速：待接入\n" + weightLine;
        }

        /// <summary>
        /// 面板负重汇总文案：占格 + 总重量 + 百分比，并在超过 70% / 达到 100% 时追加提示。
        /// 与网格底部文本同源（都取自 IInventoryService），供 HUD / 探针复用。
        /// </summary>
        public string BuildWeightSummaryText()
        {
            if (inventory == null)
            {
                return string.Empty;
            }

            int weightPercent = Mathf.RoundToInt(inventory.WeightRatio * 100f);
            string text = "占格：" + inventory.UsedSlots + "/" + inventory.Capacity +
                          " · 总重量：" + FormatWeight(inventory.CurrentTotalWeight) + "/" +
                          FormatWeight(inventory.MaxWeight) + "（" + weightPercent + "%）";

            if (inventory.IsWeightCapped)
            {
                text += " · 已达负重上限（100%）：无法继续拾取";
            }
            else if (inventory.IsOverweight)
            {
                text += " · 负重过高：移动速度 -" +
                        Mathf.RoundToInt((1f - inventory.CurrentSpeedMultiplier) * 100f) + "%";
            }

            return text;
        }

        private static string FormatWeight(float weight)
        {
            return weight.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        }

        protected override UIPanelId DefaultPanelId
        {
            get { return UIPanelId.Inventory; }
        }

        /// <summary>与双栏搜刮面板同组互斥（由 UIRouter 统一保证，不再只靠协调器特判）。</summary>
        protected override UIPanelGroup DefaultPanelGroup
        {
            get { return UIPanelGroup.BattleModal; }
        }

        protected override void OnInitialize()
        {
            EnsureGrid();

            if (closeButton != null)
            {
                closeButton.onClick.AddListener(Close);
            }

            if (titleText != null && string.IsNullOrEmpty(titleText.text))
            {
                titleText.text = "背包";
            }

            if (grid != null)
            {
                grid.ItemDropped += HandleItemDropped;
                if (inventory != null)
                {
                    grid.Bind(inventory);
                }
            }

            // 右轨页签：u4 背包（默认）/ u5 技能树占位，点击只切换内容区显示。
            if (tabRail != null)
            {
                tabRail.Bind(ApplyTab);
                tabRail.SetActiveTab(InventoryTab.Backpack);
            }

            ApplyTab(InventoryTab.Backpack);
            ConfigurePlaceholderStats();
            RefreshStatText();
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();

            if (closeButton != null)
            {
                closeButton.onClick.RemoveListener(Close);
            }

            if (grid != null)
            {
                grid.ItemDropped -= HandleItemDropped;
            }

            BattleUIModalTracker.Set(this, false);
        }

        /// <summary>绑定背包数据源（协调器 / 玩家控制器调用）。</summary>
        public void BindInventory(IInventoryService service)
        {
            inventory = service;
            EnsureGrid();
            if (grid != null)
            {
                grid.Bind(service);
            }

            RefreshStatText();
        }

        /// <summary>绑定战斗输入暂停接收方（可选）。</summary>
        public void BindModalSink(IBattleUIModalSink sink)
        {
            modalSink = sink;
        }

        /// <summary>供外部按钮调用：打开背包。</summary>
        public void OpenPanel()
        {
            Open();
        }

        protected override void OnWillShow()
        {
            base.OnWillShow();

            EnsureGrid();
            if (grid != null)
            {
                if (inventory != null && !grid.IsBound)
                {
                    grid.Bind(inventory);
                }

                grid.Refresh();
            }

            ShowTab(ActiveTab);
            RefreshStatText();

            if (pauseBattleInputWhenOpen)
            {
                BattleUIModalTracker.Set(this, true);
                if (modalSink != null)
                {
                    modalSink.OnBattleUIModalOpened(this);
                }

                if (onOpenedForExternal != null)
                {
                    onOpenedForExternal.Invoke();
                }
            }
        }

        protected override void OnDidHide()
        {
            base.OnDidHide();

            BattleUIModalTracker.Set(this, false);
            if (pauseBattleInputWhenOpen && modalSink != null)
            {
                modalSink.OnBattleUIModalClosed(this);
            }

            if (pauseBattleInputWhenOpen && onClosedForExternal != null)
            {
                onClosedForExternal.Invoke();
            }
        }

        protected override bool HandleBack()
        {
            Close();
            return true;
        }

        private void EnsureGrid()
        {
            if (grid == null)
            {
                grid = GetComponentInChildren<InventoryGridView>(true);
            }
        }

        /// <summary>应用页签：背包页显示主背包网格，技能树页显示占位页。</summary>
        private void ApplyTab(InventoryTab tab)
        {
            bool backpack = tab == InventoryTab.Backpack;

            if (backpackPage != null)
            {
                backpackPage.SetActive(backpack);
            }

            if (skillTreePage != null)
            {
                skillTreePage.gameObject.SetActive(!backpack);
            }

            if (titleText != null)
            {
                titleText.text = backpack ? "背包" : "技能树（占位）";
            }
        }

        /// <summary>左栏理智 / 腐化占位条：没有数值来源，只写成固定占位比例与文案。</summary>
        private void ConfigurePlaceholderStats()
        {
            ConfigurePlaceholderBar(sanityStatFill, 1f);
            ConfigurePlaceholderBar(corruptionStatFill, 0f);

            if (sanityStatText != null)
            {
                sanityStatText.text = "理智 100%（占位）";
            }

            if (corruptionStatText != null)
            {
                corruptionStatText.text = "腐化 0%（占位）";
            }

            if (portraitImage != null && portraitImage.sprite == null)
            {
                portraitImage.enabled = false;
            }
        }

        private static void ConfigurePlaceholderBar(Image fill, float amount)
        {
            if (fill == null)
            {
                return;
            }

            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.fillOrigin = 0;
            fill.fillAmount = Mathf.Clamp01(amount);
        }

        private void HandleItemDropped(ItemDefinitionSO item, int count, bool fromQuickSlot)
        {
            ItemDropped?.Invoke(item, count, fromQuickSlot);
        }
    }

    /// <summary>
    /// 战斗 UI 模态计数：任意面板打开时 <see cref="AnyModalOpen"/> 为 true，并广播 <see cref="ModalStateChanged"/>。
    /// 玩家控制器可订阅该事件暂停/恢复攻击，无需场景里手工连线。
    /// </summary>
    public static class BattleUIModalTracker
    {
        private static readonly System.Collections.Generic.HashSet<UnityEngine.Object> openPanels =
            new System.Collections.Generic.HashSet<UnityEngine.Object>();

        /// <summary>模态开关变化（true=有面板打开）。</summary>
        public static event Action<bool> ModalStateChanged;

        /// <summary>当前是否有任意战斗 UI 面板打开。</summary>
        public static bool AnyModalOpen { get { return openPanels.Count > 0; } }

        /// <summary>当前打开的面板数量。</summary>
        public static int OpenCount { get { return openPanels.Count; } }

        /// <summary>登记/注销一个打开的面板。</summary>
        public static void Set(UnityEngine.Object requester, bool isOpen)
        {
            if (requester == null)
            {
                return;
            }

            bool before = AnyModalOpen;
            if (isOpen)
            {
                openPanels.Add(requester);
            }
            else
            {
                openPanels.Remove(requester);
            }

            bool after = AnyModalOpen;
            if (before != after)
            {
                ModalStateChanged?.Invoke(after);
            }
        }

        /// <summary>清空（切场景时由协调器调用）。</summary>
        public static void Clear()
        {
            openPanels.Clear();
        }
    }
}
