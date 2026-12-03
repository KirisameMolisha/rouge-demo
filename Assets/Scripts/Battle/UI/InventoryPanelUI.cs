using System;
using Rouge.Battle.Inventory;
using Rouge.Battle.Player;
using Rouge.Battle.Run;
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
    ///   是什么：B 开关的背包界面，内部复用 <see cref="InventoryGridView"/> 渲染主背包 11 格
    ///           （前 2 格安全格金色高亮）+ 1 格随身补给槽，底部展示「占格：x/y · 总重量：a/b（p%）」，
    ///           总重量超过负重上限 70% 变色预警，达到 100% 显示上限禁拾提示。
    ///   左栏：真实生命 / 攻击（倍率 + 三段估算伤害）/ 移速（已含负重与构筑乘区）/ 当前总重，
    ///         以及双轴（理智 / 腐化）实时条（读 <see cref="RunAxesController"/>）。
    ///   解耦：通过 <see cref="BindInventory(IInventoryService)"/> 由协调器或玩家控制器注入数据源，
    ///         本类不引用 JoannaPlayer；攻击 / 移速 / 双轴全部走可选绑定 + 自动查找，
    ///         找不到时只显示「—」，不写死任何数值或「待接入」占位。
    ///         丢弃通过 <see cref="ItemDropped"/> 事件抛给外部生成地面掉落物。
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
        [Tooltip("右轨页签（u4 背包 / u5 技能树）；点击后在内容区切换主背包网格与真技能树页。")]
        [SerializeField] private InventoryTabRailUI tabRail;

        [Tooltip("左栏属性区：Joanna 头像。")]
        [SerializeField] private Image portraitImage;

        [Tooltip("中栏「随身补给 / 安全格」整列（u2）；仅在「背包」页签显示，切到技能树 / 角色详情时隐藏。")]
        [SerializeField] private GameObject quickColumn;

        [Tooltip("左栏属性文本（生命 / 攻击 / 移速 / 当前总重）。")]
        [SerializeField] private TextMeshProUGUI statText;

        public GameObject QuickColumn
        {
            get { return quickColumn; }
        }

        [Tooltip("左栏理智进度条填充图（读 RunAxesController.Sanity；无数据源时置 0）。")]
        [SerializeField] private Image sanityStatFill;

        [Tooltip("左栏理智进度条文本。")]
        [SerializeField] private TextMeshProUGUI sanityStatText;

        [Tooltip("左栏腐化进度条填充图（读 RunAxesController.Corruption；无数据源时置 0）。")]
        [SerializeField] private Image corruptionStatFill;

        [Tooltip("左栏腐化进度条文本。")]
        [SerializeField] private TextMeshProUGUI corruptionStatText;

        [Tooltip("内容区：主背包网格页根节点（u5 页签时隐藏）。")]
        [SerializeField] private GameObject backpackPage;

        [Tooltip("内容区：局内真技能树页（技能树页签时显示）。")]
        [SerializeField] private SkillTreePlaceholderUI skillTreePage;

        [Tooltip("内容区：角色详情页（原独立角色面板；角色详情页签时经由 CanvasGroup 显示）。")]
        [SerializeField] private CharacterPanelUI characterPage;

        [Tooltip("角色详情页根节点；仅用于兼容旧场景引用（页签切换靠 CharacterPanelUI.SetPageVisible 控制显隐）。")]
        [SerializeField] private GameObject characterPageRoot;

        [Header("真实属性数据源（留空自动查找）")]
        [Tooltip("双轴（腐化 / 理智）控制器；留空时用 RunAxesController.Active，再退化为场景内查找。")]
        [SerializeField] private RunAxesController axes;

        [Tooltip("普攻组件（读伤害倍率与三段伤害）；留空时从生命组件所在对象上查找。")]
        [SerializeField] private PlayerCombat combat;

        [Tooltip("移动组件（读移速与负重 / 构筑乘区）；留空时从生命组件所在对象上查找。")]
        [SerializeField] private PlayerMotor motor;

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

        /// <summary>局内真技能树页（供探针断言）。</summary>
        public SkillTreePlaceholderUI SkillTreePage { get { return skillTreePage; } }

        /// <summary>角色详情页（原独立角色面板，现为第三个页签的内容视图）。</summary>
        public CharacterPanelUI CharacterPage { get { return characterPage; } }

        /// <summary>角色详情页根节点（供探针断言节点存在）。</summary>
        public GameObject CharacterPageRoot { get { return characterPageRoot; } }

        /// <summary>主背包网格页根节点（供探针断言显示/隐藏）。</summary>
        public GameObject BackpackPage { get { return backpackPage; } }

        /// <summary>左栏属性文本（生命 / 攻击 / 移速 / 当前总重）。</summary>
        public string StatLabel { get { return statText != null ? statText.text : string.Empty; } }

        /// <summary>左栏理智条文本（读 RunAxesController.Sanity；无数据源时为「理智：—（无数据源）」）。</summary>
        public string SanityStatLabel { get { return sanityStatText != null ? sanityStatText.text : string.Empty; } }

        /// <summary>左栏腐化条文本（读 RunAxesController.Corruption；无数据源时为「腐化：—（无数据源）」）。</summary>
        public string CorruptionStatLabel { get { return corruptionStatText != null ? corruptionStatText.text : string.Empty; } }

        /// <summary>当前双轴控制器（供探针断言是否已接入真实数据源）。</summary>
        public RunAxesController Axes { get { return axes; } }

        /// <summary>当前普攻组件（供探针断言攻击行是否读到真实倍率）。</summary>
        public PlayerCombat Combat { get { return combat; } }

        /// <summary>当前移动组件（供探针断言移速行是否读到真实数值）。</summary>
        public PlayerMotor Motor { get { return motor; } }

        /// <summary>
        /// 切换内容区：背包网格 ↔ 局内真技能树页（u4 / u5 页签调用）。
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

            // 顺手从玩家对象上补齐攻击 / 移动组件（已有显式绑定时不覆盖）。
            if (health != null)
            {
                if (combat == null) combat = health.GetComponent<PlayerCombat>();
                if (motor == null) motor = health.GetComponent<PlayerMotor>();
            }

            RefreshStatText();
        }

        /// <summary>
        /// 刷新左栏属性文本：生命 / 攻击（倍率 + 三段估算）/ 移速 / 当前总重。
        /// 攻击与移速改为真实数值（<see cref="PlayerCombat"/>、<see cref="PlayerMotor"/>），
        /// 缺数据源时降级为「—」，不再出现「待接入」字样。
        /// </summary>
        public void RefreshStatText()
        {
            ResolveAttributeSources();

            if (statText == null)
            {
                return;
            }

            string hpLine = ConfigUITexts.Inventory.HpPlaceholder;
            if (health != null)
            {
                hpLine = UIText.Format(
                    ConfigUITexts.Hud.HpFormat,
                    Mathf.Max(0, health.CurrentHp),
                    Mathf.Max(1, health.MaxHp));
            }

            string weightLine = ConfigUITexts.Inventory.WeightPlaceholder;
            if (inventory != null)
            {
                int percent = Mathf.RoundToInt(inventory.WeightRatio * 100f);
                weightLine = UIText.Format(
                    ConfigUITexts.Inventory.CurrentWeight,
                    FormatWeight(inventory.CurrentTotalWeight),
                    FormatWeight(inventory.MaxWeight),
                    percent);
            }

            statText.text = hpLine + "\n" +
                            BattleStatFormat.CompactAttackLine(combat) + "\n" +
                            BattleStatFormat.CompactMoveSpeedLine(motor) + "\n" +
                            weightLine;
        }

        /// <summary>绑定双轴（腐化 / 理智）控制器；传 null 表示回到自动查找。</summary>
        public void BindAxes(RunAxesController target)
        {
            if (axes != null)
            {
                axes.AxesChanged -= HandleAxesChanged;
            }

            axes = target;

            if (axes == null)
            {
                ResolveAttributeSources();
            }

            if (axes != null)
            {
                axes.AxesChanged -= HandleAxesChanged;
                axes.AxesChanged += HandleAxesChanged;
            }

            RefreshAxisStats();
        }

        /// <summary>绑定普攻组件（攻击倍率与三段伤害来源）；传 null 表示回到自动查找。</summary>
        public void BindCombat(PlayerCombat target)
        {
            combat = target;
            RefreshStatText();
        }

        /// <summary>绑定移动组件（移速来源）；传 null 表示回到自动查找。</summary>
        public void BindMotor(PlayerMotor target)
        {
            motor = target;
            RefreshStatText();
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
            string text = UIText.Format(
                              ConfigUITexts.Inventory.SlotsWeight,
                              inventory.UsedSlots,
                              inventory.Capacity,
                              FormatWeight(inventory.CurrentTotalWeight),
                              FormatWeight(inventory.MaxWeight))
                          + UIText.Format(ConfigUITexts.Inventory.WeightPercentSuffix, weightPercent);

            if (inventory.IsWeightCapped)
            {
                text += ConfigUITexts.Inventory.WeightCappedLine;
            }
            else if (inventory.IsOverweight)
            {
                text += UIText.Format(
                    ConfigUITexts.Inventory.WeightOverSpeed,
                    Mathf.RoundToInt((1f - inventory.CurrentSpeedMultiplier) * 100f));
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
                titleText.text = ConfigUITexts.Inventory.Title;
            }

            if (grid != null)
            {
                grid.ItemDropped += HandleItemDropped;
                if (inventory != null)
                {
                    grid.Bind(inventory);
                }
            }

            // 右轨页签：背包（默认）/ 技能树占位 / 角色详情，点击只切换内容区显示。
            if (tabRail != null)
            {
                tabRail.Bind(ApplyTab);
                tabRail.SetActiveTab(InventoryTab.Backpack);
            }

            ResolveCharacterPage();
            ApplyTab(InventoryTab.Backpack);
            ResolveAttributeSources();
            RefreshAxisStats();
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

            if (axes != null)
            {
                axes.AxesChanged -= HandleAxesChanged;
            }

            if (characterPage != null)
            {
                characterPage.CloseRequested -= Close;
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
            ResolveAttributeSources();
            RefreshAxisStats();
            RefreshStatText();

            // 左栏基础属性常驻显示：打开面板即开启 0.15 秒轮询，保证与实时数值同步。
            if (characterPage != null)
            {
                characterPage.SetMonitorActive(true);
            }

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

            // 面板关闭时把角色详情页一并收起（停止轮询），避免后台空转。
            if (characterPage != null)
            {
                characterPage.SetPageVisible(false);
                characterPage.SetMonitorActive(false);
            }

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
            // Esc 两段式：角色详情页的悬停浮窗打开时，第一次 Esc 只关浮窗，面板保持。
            if (characterPage != null && characterPage.HandleBack())
            {
                return true;
            }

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

        /// <summary>兜底查找角色详情页：新场景由构建器显式写入，旧场景按子节点收编。</summary>
        private void ResolveCharacterPage()
        {
            if (characterPage == null)
            {
                characterPage = GetComponentInChildren<CharacterPanelUI>(true);
            }

            if (characterPageRoot == null && characterPage != null)
            {
                characterPageRoot = characterPage.gameObject;
            }

            // 页内「关闭」按钮没有面板上下文，统一冒泡到背包面板关闭整屏。
            if (characterPage != null)
            {
                characterPage.CloseRequested -= Close;
                characterPage.CloseRequested += Close;
            }
        }

        /// <summary>应用页签：背包网格 / 真技能树页 / 角色详情页三者互斥。</summary>
        private void ApplyTab(InventoryTab tab)
        {
            bool backpack = tab == InventoryTab.Backpack;
            bool skillTree = tab == InventoryTab.SkillTree;
            bool character = tab == InventoryTab.Character;

            // 中栏「随身补给 + 安全格」只在背包页签显示；技能树 / 角色详情页需要完整的右侧宽度。
            if (quickColumn != null)
            {
                quickColumn.SetActive(backpack);
            }

            if (backpackPage != null)
            {
                // 背包整列（BackpackColumn：背景 + 标题 + 网格）随页签整列隐藏，
                // 否则技能树 / 角色详情页右上方会露出“主背包”页头与背景板。
                Transform backpackColumn = backpackPage.transform.parent;
                if (backpackColumn != null && backpackColumn != transform)
                {
                    backpackColumn.gameObject.SetActive(backpack);
                }

                backpackPage.SetActive(backpack);
            }

            if (skillTreePage != null)
            {
                skillTreePage.gameObject.SetActive(skillTree);
            }

            // 角色详情页常驻激活（内部用 CanvasGroup 控制可见/可交互），
            // 这样 Awake 只跑一次，切页签不会反复重建视图。
            if (characterPageRoot != null && !characterPageRoot.activeSelf)
            {
                characterPageRoot.SetActive(true);
            }

            if (characterPage != null)
            {
                characterPage.SetPageVisible(character);
                if (character)
                {
                    characterPage.RefreshNow();
                }
            }

            if (titleText != null)
            {
                titleText.text = InventoryTabRailUI.GetTabTitle(tab);
            }
        }

        /// <summary>
        /// 左栏双轴（理智 / 腐化）刷新：读 <see cref="RunAxesController"/> 的真实值，
        /// 无数据源时写「—（无数据源）」并把进度条归零（不再有「占位」字样）。
        /// </summary>
        private void RefreshAxisStats()
        {
            bool hasAxes = axes != null;

            float sanityRatio = hasAxes
                ? Mathf.Clamp01((float)axes.Sanity / RunAxesController.AxisMax)
                : 0f;
            float corruptionRatio = hasAxes
                ? Mathf.Clamp01((float)axes.Corruption / RunAxesController.AxisMax)
                : 0f;

            ConfigureBar(sanityStatFill, sanityRatio);
            ConfigureBar(corruptionStatFill, corruptionRatio);

            if (sanityStatText != null)
            {
                sanityStatText.text = BattleStatFormat.CompactSanityLine(axes);
            }

            if (corruptionStatText != null)
            {
                corruptionStatText.text = BattleStatFormat.CompactCorruptionLine(axes);
            }

            if (portraitImage != null && portraitImage.sprite == null)
            {
                portraitImage.enabled = false;
            }
        }

        /// <summary>补齐属性数据源：先看序列化字段，再从生命组件所在对象 / 场景 / 静态 Active 兜底。</summary>
        private void ResolveAttributeSources()
        {
            if (combat == null && health != null)
            {
                combat = health.GetComponent<PlayerCombat>();
            }

            if (motor == null && health != null)
            {
                motor = health.GetComponent<PlayerMotor>();
            }

            if (combat == null)
            {
                combat = FindObjectOfType<PlayerCombat>(true);
            }

            if (motor == null)
            {
                motor = FindObjectOfType<PlayerMotor>(true);
            }

            if (axes == null)
            {
                axes = RunAxesController.Active;
                if (axes == null)
                {
                    axes = FindObjectOfType<RunAxesController>(true);
                }
            }

            if (axes != null)
            {
                // 先减后加：避免重复订阅，也保证一次刷新只触发一次。
                axes.AxesChanged -= HandleAxesChanged;
                axes.AxesChanged += HandleAxesChanged;
            }
        }

        private void HandleAxesChanged(int corruption, int sanity)
        {
            RefreshAxisStats();
        }

        private static void ConfigureBar(Image fill, float amount)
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
