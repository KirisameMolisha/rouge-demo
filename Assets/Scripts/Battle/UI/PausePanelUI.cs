using System;
using Rouge.Battle.Run;
using Rouge.Core.Data;
using Rouge.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rouge.Battle.UI
{
    /// <summary>
    /// ▸ 模块：PausePanelUI（战斗内暂停菜单 / UIPanelId.Pause）
    ///   是什么：Esc 呼出的系统菜单，提供「继续游戏 / 游戏设置 / 放弃撤离」三个入口。
    ///   冻结：打开时通过 <c>BattleTimeScaleLock.Acquire(this)</c> 冻结战斗时间，
    ///         关闭时 <c>Release(this)</c>；同时登记 <see cref="BattleUIModalTracker"/>，
    ///         让玩家控制器（<see cref="BattlePlayerUIBridge"/>) 暂停攻击并禁用热键。
    ///   设置：与战斗内 SettingsPanelUI 同属 <see cref="UIPanelGroup.BattleSystemModal"/>。
    ///         打开设置会把暂停关掉（同组互斥），此时<strong>不释放</strong>时间锁与输入暂停，
    ///         并订阅路由的 PanelClosed；设置关闭后自动重开暂停，形成「设置 → 暂停 → 游戏」
    ///         的逐层返回，全程不解除冻结。
    ///   放弃：测试与试玩阶段的快速离场入口 —— 弹出 <see cref="ConfirmDialogUI"/> 二次确认，
    ///         确认后调用 <c>RunOutcomeArbitrator.NotifyAbandoned(out RunEndReport)</c>
    ///         按失败丢包逻辑结算并返回据点；只提供离场便利，不改变撤离/终局/存档规则。
    ///   Esc ：<see cref="escapeHandledCentrally"/> 默认 true，本面板不自行处理 Esc，
    ///         统一交给 <see cref="BattlePauseCoordinator"/>，避免「关确认框」与「关暂停」
    ///         被同一次按键在同一帧触发两次。
    ///
    /// ▸ Phase24SceneBuilder 接入约定：
    ///   · 字段全部可序列化，构建器在预制体/场景里绑定即可；
    ///   · 也可只挂组件调用 <see cref="BuildRuntimeUI"/> 代码生成最小界面；
    ///   · 通过 <see cref="ConfigureBindings"/> 一次性注入全部引用；
    ///   · 组件需位于 Canvas 之下（UIPanel 会兜底补 CanvasGroup）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PausePanelUI : UIPanel
    {
        [Header("面板结构（构建器绑定；留空时自动查找 / 兜底构建）")]
        [Tooltip("面板内容根节点（Plate）。仅用于构建期定位；显隐由 UIPanel 控制整个面板物体。")]
        [SerializeField] private GameObject panelRoot;

        [Tooltip("全屏半透明遮罩；负责拦截背后点击。")]
        [SerializeField] private Image backdrop;

        [Tooltip("标题文本。")]
        [SerializeField] private TextMeshProUGUI titleText;

        [Tooltip("状态文本（快速离场定位与结算提示）。")]
        [SerializeField] private TextMeshProUGUI statusText;

        [Tooltip("底部操作提示文本。")]
        [SerializeField] private TextMeshProUGUI hintText;

        [Header("按钮")]
        [SerializeField] private Button resumeButton;
        [SerializeField] private Button settingsButton;
        [SerializeField] private Button abandonButton;
        [SerializeField] private TextMeshProUGUI resumeLabelText;
        [SerializeField] private TextMeshProUGUI settingsLabelText;
        [SerializeField] private TextMeshProUGUI abandonLabelText;

        [Header("依赖面板")]
        [Tooltip("放弃撤离的二次确认弹窗；留空时自动查找/构建。")]
        [SerializeField] private ConfirmDialogUI confirmDialog;

        [Tooltip("战斗内设置面板；留空时按 UIPanelId.Settings 查找，再回退到场景搜索。")]
        [SerializeField] private SettingsPanelUI settingsPanel;

        [Header("文案")]
        [SerializeField] private string title = ConfigUITexts.Pause.Title;
        [SerializeField] private string resumeLabel = ConfigUITexts.Pause.Resume;
        [SerializeField] private string settingsLabel = ConfigUITexts.Pause.Settings;
        [SerializeField] private string abandonLabel = ConfigUITexts.Pause.Abandon;
        [SerializeField] private string statusLine = ConfigUITexts.Pause.Status;
        [SerializeField] private string hintLine = ConfigUITexts.Pause.Hint;
        [SerializeField] private string abandonConfirmTitle = ConfigUITexts.Pause.AbandonConfirmTitle;
        [SerializeField]
        [TextArea(3, 8)]
        private string abandonConfirmBody = ConfigUITexts.Pause.AbandonBody;
        [SerializeField] private string abandonConfirmYes = ConfigUITexts.Pause.AbandonYes;
        [SerializeField] private string abandonConfirmNo = ConfigUITexts.Pause.AbandonNo;

        [Header("行为")]
        [Tooltip("打开时冻结战斗时间（BattleTimeScaleLock）。")]
        [SerializeField] private bool pauseTimeWhenOpen = true;

        [Tooltip("打开时登记模态并暂停战斗输入/攻击（BattleUIModalTracker + IBattleUIModalSink）。")]
        [SerializeField] private bool pauseBattleInputWhenOpen = true;

        [Tooltip("Esc 是否交给 BattlePauseCoordinator 统一处理。\n" +
                 "默认开启：避免「关闭确认框」与「关闭暂停」同帧双触发；\n" +
                 "只有在没有协调器的独立测试场景里才建议关掉。")]
        [SerializeField] private bool escapeHandledCentrally = true;

        [Tooltip("缺少界面引用时，是否在运行时用代码构建一套最小界面。")]
        [SerializeField] private bool autoBuildIfMissing = true;

        [Tooltip("缺少确认弹窗时，是否在运行时自动创建一个（挂在同一个 Canvas 下）。")]
        [SerializeField] private bool autoBuildConfirmDialog = true;

        private UIRouter subscribedRouter;
        private IBattleUIModalSink modalSink;
        private BattlePauseCoordinator coordinator;
        private float nextCoordinatorLookupTime;

        private bool frozen;
        private bool modalRegistered;

        /// <summary>本次关闭是否由「打开设置」引起；在 OnWillHide 里消费。</summary>
        private bool settingsRequested;

        /// <summary>暂停已暂时让位给设置面板：保持冻结与模态登记，等设置关闭后重开。</summary>
        private bool settingsSession;

        private bool warnedMissingSettings;
        private bool warnedMissingArbitrator;
        private bool warnedMissingDialog;
        private int suppressEscapeFrame = -1;

        /// <summary>当前是否持有时间锁（调试/探针断言用）。</summary>
        public bool IsFrozen { get { return frozen; } }

        /// <summary>是否处于「设置打开、暂停暂时隐藏」的会话中。</summary>
        public bool InSettingsSession { get { return settingsSession; } }

        /// <summary>确认弹窗引用（供协调器/构建器注册与探针读取）。</summary>
        public ConfirmDialogUI ConfirmDialog { get { return confirmDialog; } }

        /// <summary>战斗内设置面板引用（可能为空：战斗场景尚未接入设置面板）。</summary>
        public SettingsPanelUI SettingsPanel { get { return settingsPanel; } }

        /// <summary>内容根节点（供构建器/探针读取）。</summary>
        public GameObject PanelRoot { get { return panelRoot; } }

        protected override UIPanelId DefaultPanelId
        {
            get { return UIPanelId.Pause; }
        }

        protected override UIPanelGroup DefaultPanelGroup
        {
            get { return UIPanelGroup.BattleSystemModal; }
        }

        protected override void OnInitialize()
        {
            base.OnInitialize();

            ResolveRefs();

            if (autoBuildIfMissing && NeedsBuild())
            {
                BuildRuntimeUI();
            }
            BindButtons();
            RefreshTexts();
            EnsureRuntimeDependencies();
        }

        protected override void OnWillShow()
        {
            base.OnWillShow();

            ResolveRefs();
            RefreshTexts();
            EnsureFrozen();
            RegisterModal();
        }

        protected override void OnWillHide()
        {
            base.OnWillHide();

            if (settingsRequested)
            {
                // 本次关闭是「打开战斗内设置」引起的：保持时间锁与战斗输入暂停，
                // 等设置面板关闭后再重开暂停，避免设置界面背后游戏继续跑。
                settingsRequested = false;
                settingsSession = true;
                SubscribeRouter();
                return;
            }

            if (settingsSession)
            {
                // 设置会话期间被外部直接关闭（例如 CloseAll）：不在这里解冻，
                // 由 HandleRouterPanelClosed / OnDestroy 收口，避免设置还开着却放行游戏。
                return;
            }

            Thaw();
            UnregisterModal();
        }

        protected override void OnDestroy()
        {
            UnsubscribeRouter();
            Thaw();
            UnregisterModal();
            base.OnDestroy();
        }

        /// <summary>
        /// Esc 统一由 <see cref="BattlePauseCoordinator"/> 处理（默认）。
        /// 原因：本面板是“按一次 Esc 关一层”的中间层，若同时让 UIPanel.Update 与协调器各处理一次，
        /// 关闭确认框的同一帧会连带把暂停也关掉。独立测试场景可通过关掉 <see cref="escapeHandledCentrally"/>
        /// 恢复 UIPanel 的本地 Esc 语义；若忘记挂协调器，这里也会自动回退到本地语义，避免玩家被卡在暂停里。
        /// </summary>
        protected override void Update()
        {
            if (Time.frameCount <= suppressEscapeFrame)
            {
                return;
            }

            if (escapeHandledCentrally && HasActiveCoordinator())
            {
                return;
            }

            base.Update();
        }

        /// <summary>
        /// 场景里是否有可用的 <see cref="BattlePauseCoordinator"/>。
        /// 协调器被禁用/迟挂时回退到本地 Esc；最多每秒重查一次，避免在 Update 里反复 FindObjectOfType。
        /// </summary>
        private bool HasActiveCoordinator()
        {
            if (coordinator != null && coordinator.isActiveAndEnabled)
            {
                return true;
            }

            if (Time.unscaledTime < nextCoordinatorLookupTime)
            {
                return false;
            }

            nextCoordinatorLookupTime = Time.unscaledTime + 1f;
            coordinator = FindObjectOfType<BattlePauseCoordinator>(true);
            return coordinator != null && coordinator.isActiveAndEnabled;
        }

        /// <summary>由 <see cref="BattlePauseCoordinator"/> 在「无面板时按下 Esc」调用：打开暂停并吃掉本帧 Esc。</summary>
        public void OpenFromEscape()
        {
            suppressEscapeFrame = Time.frameCount;
            Open();
        }

        /// <summary>由 <see cref="BattlePauseCoordinator"/> 在「暂停是栈顶且按下 Esc」调用：关闭暂停并吃掉本帧 Esc。</summary>
        public void CloseFromEscape()
        {
            suppressEscapeFrame = Time.frameCount;
            Close();
        }

        /// <summary>
        /// 外部（构建器 / 探针 / 结算收尾）直接调用 <c>Open()</c> 时也先接入路由：
        /// 只有进了路由栈，Esc 才能走 <see cref="BattlePauseCoordinator"/> 的「栈顶面板」分支逐层返回。
        /// 本类内部的 <c>Router.Open</c> 走的是 <c>ShowInternal</c>，不会重入到这里。
        /// </summary>
        public override void Open()
        {
            EnsureRouter();
            base.Open();
        }

        /// <summary>「继续游戏」按钮。</summary>
        public void Resume()
        {
            if (IsOpen)
            {
                Close();
            }
        }

        /// <summary>
        /// 「游戏设置」按钮：打开战斗内设置面板。
        ///
        /// 与暂停同属 <see cref="UIPanelGroup.BattleSystemModal"/>，因此 <c>Router.Open</c> 会先关闭暂停，
        /// 暂停在 OnWillHide 里转入 settingsSession（保留冻结），设置关闭后由路由事件自动重开暂停。
        /// </summary>
        public void OpenSettings()
        {
            if (!IsOpen || settingsSession)
            {
                return;
            }

            UIRouter router = EnsureRouter();
            SettingsPanelUI panel = ResolveSettingsPanel(router);
            if (panel == null)
            {
                WarnMissingSettings();
                return;
            }

            panel.ConfigurePanelGroup(UIPanelGroup.BattleSystemModal);

            if (router == null)
            {
                // 没有可用路由时不要直接 Open：设置面板若属于主菜单路由，会把主菜单的返回栈串掉。
                WarnMissingSettings();
                return;
            }

            settingsRequested = true;
            // 走 id 重载：与任务契约一致，且在面板由 Phase24SceneBuilder 提前注册时
            // 能直接命中路由表里的设置面板（找不到会由 Router 打印未注册警告）。
            router.Open(UIPanelId.Settings);

            if (!router.IsOpen(panel))
            {
                settingsRequested = false;
                WarnMissingSettings();
                return;
            }

            if (IsOpen)
            {
                // 暂停没有被关掉（面板序列化分组被显式覆盖成了别的组）：两层叠加，
                // 设置关闭后自然回到暂停，不需要 settingsSession。
                settingsRequested = false;
                SubscribeRouter();
            }
        }

        /// <summary>
        /// 「放弃撤离」按钮：测试与试玩阶段的快速离场入口，先弹二次确认，确认后走 <see cref="AbandonNow"/>。
        /// </summary>
        public void RequestAbandon()
        {
            if (!IsOpen)
            {
                return;
            }

            ConfirmDialogUI dialog = EnsureConfirmDialog();
            if (dialog == null)
            {
                WarnMissingDialog();
                return;
            }

            dialog.Show(
                abandonConfirmTitle,
                abandonConfirmBody,
                AbandonNow,
                null,
                abandonConfirmYes,
                abandonConfirmNo);
        }

        /// <summary>
        /// 执行「放弃撤离」：测试与试玩阶段的快速离场入口，按失败丢包逻辑结算并返回据点
        /// （详见 <see cref="RunOutcomeArbitrator.NotifyAbandoned"/>）。
        /// 结算内部会同步触发 RunEnded，结算界面可能在本方法返回前就把暂停面板与确认弹窗关闭，
        /// 因此这里的收尾全部是幂等的。
        /// </summary>
        public void AbandonNow()
        {
            RunOutcomeArbitrator arbitrator = RunOutcomeArbitrator.Active;
            if (arbitrator == null)
            {
                WarnMissingArbitrator();
                return;
            }

            RunEndReport report;
            if (!arbitrator.NotifyAbandoned(out report))
            {
                // 已结算，或同帧存在待决死亡 / 撤离请求：交给对应结局，避免重复落盘。
                return;
            }

            Thaw();
            UnregisterModal();

            if (IsOpen)
            {
                Close();
            }
        }

        /// <summary>绑定确认弹窗（构建器/协调器用）。</summary>
        public void BindConfirmDialog(ConfirmDialogUI dialog)
        {
            confirmDialog = dialog;
            RegisterConfirmDialog();
        }

        /// <summary>绑定战斗内设置面板（构建器/协调器用）。</summary>
        public void BindSettingsPanel(SettingsPanelUI panel)
        {
            settingsPanel = panel;
        }

        /// <summary>绑定战斗输入暂停接收方（协调器 Navigation 用）。</summary>
        public void BindModalSink(IBattleUIModalSink sink)
        {
            modalSink = sink;
        }

        /// <summary>
        /// 构建器注入入口：一次性绑定全部控件引用，语义与同名字段一一对应。
        /// </summary>
        public void ConfigureBindings(
            GameObject root,
            Image backdropImage,
            TextMeshProUGUI titleLabel,
            TextMeshProUGUI statusLabel,
            TextMeshProUGUI hintLabel,
            Button resume,
            Button settingsButtonRef,
            Button abandon,
            TextMeshProUGUI resumeLabelTextRef,
            TextMeshProUGUI settingsLabelTextRef,
            TextMeshProUGUI abandonLabelTextRef,
            ConfirmDialogUI dialog,
            SettingsPanelUI settingsPanelRef)
        {
            panelRoot = root;
            backdrop = backdropImage;
            titleText = titleLabel;
            statusText = statusLabel;
            hintText = hintLabel;
            resumeButton = resume;
            settingsButton = settingsButtonRef;
            abandonButton = abandon;
            resumeLabelText = resumeLabelTextRef;
            settingsLabelText = settingsLabelTextRef;
            abandonLabelText = abandonLabelTextRef;
            confirmDialog = dialog;
            settingsPanel = settingsPanelRef;

            EnsureInitialized();
            BindButtons();
            RefreshTexts();
            EnsureRuntimeDependencies();
        }

        /// <summary>
        /// 确保依赖面板就绪（确认弹窗、设置面板引用、路由注册）。可在场景构建完毕后由外部再调一次。
        /// </summary>
        public void EnsureRuntimeDependencies()
        {
            ResolveRefs();
            EnsureConfirmDialog();
            ResolveSettingsPanel(EnsureRouter());
        }

        /// <summary>
        /// 用代码构建一套最小可用的暂停界面（全屏遮罩 + 居中 Plate + 标题/状态/三个按钮/提示）。
        /// 已有界面引用时直接返回；构建器接管预制体后不要再调用。
        /// </summary>
        [ContextMenu("构建最小暂停界面")]
        public void BuildRuntimeUI()
        {
            if (!NeedsBuild())
            {
                return;
            }

            // 只有「运行时只挂组件」的兜底场景才会补画布；正式预制体位于 Canvas 下时为空操作。
            BattleSystemPanelBuilder.EnsureCanvas(gameObject, 50);

            if (GetComponent<CanvasGroup>() == null)
            {
                gameObject.AddComponent<CanvasGroup>();
            }

            RectTransform self = transform as RectTransform;
            if (self != null)
            {
                self.anchorMin = Vector2.zero;
                self.anchorMax = Vector2.one;
                self.offsetMin = Vector2.zero;
                self.offsetMax = Vector2.zero;
            }

            if (backdrop == null)
            {
                backdrop = BattleSystemPanelBuilder.CreateBackdrop(transform, 0.72f);
            }

            RectTransform plate = BattleSystemPanelBuilder.CreatePlate(
                transform,
                new Vector2(760f, 480f),
                new Color(0.06f, 0.07f, 0.09f, 0.98f));
            panelRoot = plate.gameObject;

            titleText = BattleSystemPanelBuilder.CreateText(
                "Title",
                plate,
                46f,
                TextAlignmentOptions.Center,
                new Vector2(0f, 172f),
                new Vector2(680f, 64f),
                Color.white);

            statusText = BattleSystemPanelBuilder.CreateText(
                "Status",
                plate,
                22f,
                TextAlignmentOptions.Center,
                new Vector2(0f, 116f),
                new Vector2(680f, 40f),
                new Color(0.72f, 0.76f, 0.84f, 1f));

            resumeButton = BattleSystemPanelBuilder.CreateButton(
                "Btn_Resume",
                plate,
                new Vector2(0f, 32f),
                new Vector2(380f, 66f),
                resumeLabel,
                new Color(0.2f, 0.27f, 0.36f, 1f),
                out resumeLabelText);

            settingsButton = BattleSystemPanelBuilder.CreateButton(
                "Btn_Settings",
                plate,
                new Vector2(0f, -50f),
                new Vector2(380f, 66f),
                settingsLabel,
                new Color(0.18f, 0.22f, 0.3f, 1f),
                out settingsLabelText);

            abandonButton = BattleSystemPanelBuilder.CreateButton(
                "Btn_Abandon",
                plate,
                new Vector2(0f, -132f),
                new Vector2(380f, 66f),
                abandonLabel,
                new Color(0.42f, 0.19f, 0.19f, 1f),
                out abandonLabelText);

            hintText = BattleSystemPanelBuilder.CreateText(
                "Hint",
                plate,
                20f,
                TextAlignmentOptions.Center,
                new Vector2(0f, -200f),
                new Vector2(680f, 32f),
                new Color(0.55f, 0.6f, 0.68f, 1f));

            RefreshTexts();
            BindButtons();

            // 兜底构建常见于「探针把组件直接挂到活动对象」：构建完先收起，
            // 等 Open() 再按正常生命周期显示，避免暂停界面在场景开始时直接铺满屏幕。
            if (!IsOpen)
            {
                CanvasGroup group = GetComponent<CanvasGroup>();
                if (group != null)
                {
                    group.alpha = 0f;
                    group.interactable = false;
                    group.blocksRaycasts = false;
                }

                gameObject.SetActive(false);
            }
        }

        // ── 路由 / 设置会话 ──────────────────────────────────────────────

        /// <summary>取当前路由；没有的话尝试从 <see cref="BattleLootUICoordinator"/> 借一个并注册自身。</summary>
        public UIRouter EnsureRouter()
        {
            if (Router != null)
            {
                return Router;
            }

            BattleLootUICoordinator coordinator = FindObjectOfType<BattleLootUICoordinator>(true);
            if (coordinator != null && coordinator.Router != null)
            {
                coordinator.RegisterPanel(this);
            }

            return Router;
        }

        private void SubscribeRouter()
        {
            UIRouter router = Router;
            if (router == null)
            {
                return;
            }

            if (ReferenceEquals(subscribedRouter, router))
            {
                return;
            }

            UnsubscribeRouter();
            subscribedRouter = router;
            subscribedRouter.PanelClosed += HandleRouterPanelClosed;
        }

        private void UnsubscribeRouter()
        {
            if (subscribedRouter == null)
            {
                return;
            }

            subscribedRouter.PanelClosed -= HandleRouterPanelClosed;
            subscribedRouter = null;
        }

        /// <summary>设置面板关闭后回到暂停；结算已经发生时直接解冻收尾。</summary>
        private void HandleRouterPanelClosed(UIPanel panel)
        {
            if (!settingsSession || !(panel is SettingsPanelUI))
            {
                return;
            }

            settingsSession = false;

            RunOutcomeArbitrator arbitrator = RunOutcomeArbitrator.Active;
            if (arbitrator != null && arbitrator.IsSettled)
            {
                Thaw();
                UnregisterModal();
                return;
            }

            // 设置会话期间暂停面板是「被路由关闭」的状态（GameObject 不激活），
            // 但对象仍然有效，Open() 可以直接把它重新激活 —— 不能因为 !isActiveAndEnabled 放弃回退。
            // 同帧重开：吃掉本帧 Esc，避免设置被 Esc 关闭后暂停又被同一次按键关掉。
            suppressEscapeFrame = Time.frameCount;
            Open();

            if (!IsOpen)
            {
                Thaw();
                UnregisterModal();
            }
        }

        private SettingsPanelUI ResolveSettingsPanel(UIRouter router)
        {
            if (settingsPanel == null && router != null)
            {
                settingsPanel = router.Find(UIPanelId.Settings) as SettingsPanelUI;
            }

            if (settingsPanel == null)
            {
                settingsPanel = FindObjectOfType<SettingsPanelUI>(true);
            }

            if (settingsPanel == null)
            {
                return null;
            }

            if (router != null && settingsPanel.Router == null)
            {
                router.Register(settingsPanel);
            }

            if (router != null && settingsPanel.Router != null && settingsPanel.Router != router)
            {
                // 属于别的路由（例如主菜单路由）：不能塞进战斗路由，否则返回栈会串。
                return null;
            }

            return settingsPanel;
        }

        // ── 确认弹窗 ──────────────────────────────────────────────────────

        private ConfirmDialogUI EnsureConfirmDialog()
        {
            if (confirmDialog == null)
            {
                confirmDialog = GetComponentInChildren<ConfirmDialogUI>(true);
            }

            if (confirmDialog == null)
            {
                confirmDialog = FindObjectOfType<ConfirmDialogUI>(true);
            }

            if (confirmDialog == null && autoBuildConfirmDialog)
            {
                confirmDialog = BuildConfirmDialogRuntime();
            }

            RegisterConfirmDialog();
            return confirmDialog;
        }

        private void RegisterConfirmDialog()
        {
            if (confirmDialog == null)
            {
                return;
            }

            UIRouter router = EnsureRouter();
            if (router != null && confirmDialog.Router == null)
            {
                router.Register(confirmDialog);
            }
        }

        /// <summary>在同一个 Canvas 下创建确认弹窗（兄弟节点，避免被暂停的 CanvasGroup 连带隐藏）。</summary>
        private ConfirmDialogUI BuildConfirmDialogRuntime()
        {
            Transform parent = transform.parent;
            if (parent == null)
            {
                // 根节点上的暂停面板没有兄弟层：单独建一个常驻根放确认弹窗，
                // 否则弹窗会成为暂停的子节点，随暂停一起被隐藏而留下“逻辑打开”的脏状态。
                parent = new GameObject("BattleSystemOverlays").transform;
            }

            var gameObject = new GameObject("ConfirmDialog", typeof(RectTransform), typeof(CanvasGroup));
            var rect = (RectTransform)gameObject.transform;
            rect.SetParent(parent, false);
            rect.localScale = Vector3.one;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            ConfirmDialogUI dialog = gameObject.AddComponent<ConfirmDialogUI>();
            dialog.BuildRuntimeUI();
            gameObject.transform.SetAsLastSibling();
            gameObject.SetActive(false);
            return dialog;
        }

        // ── 冻结 / 模态登记 ───────────────────────────────────────────────

        private void EnsureFrozen()
        {
            if (!pauseTimeWhenOpen || frozen)
            {
                return;
            }

            frozen = true;
            BattleTimeScaleLock.Acquire(this);
        }

        private void Thaw()
        {
            if (!frozen)
            {
                return;
            }

            frozen = false;
            BattleTimeScaleLock.Release(this);
        }

        private void RegisterModal()
        {
            if (!pauseBattleInputWhenOpen || modalRegistered)
            {
                return;
            }

            modalRegistered = true;
            BattleUIModalTracker.Set(this, true);

            IBattleUIModalSink sink = ResolveModalSink();
            if (sink != null)
            {
                sink.OnBattleUIModalOpened(this);
            }
        }

        private void UnregisterModal()
        {
            if (!modalRegistered)
            {
                return;
            }

            modalRegistered = false;

            // 顺序敏感：先清 tracker，再通知 sink；否则 BattlePlayerUIBridge 会看到
            // 自己还在计数而拒绝恢复玩家控制器（见 InventoryPanelUI.OnDidHide 的约定）。
            BattleUIModalTracker.Set(this, false);

            IBattleUIModalSink sink = ResolveModalSink();
            if (sink != null)
            {
                sink.OnBattleUIModalClosed(this);
            }
        }

        private IBattleUIModalSink ResolveModalSink()
        {
            if (modalSink != null)
            {
                return modalSink;
            }

            BattleLootUICoordinator coordinator = FindObjectOfType<BattleLootUICoordinator>(true);
            if (coordinator != null)
            {
                modalSink = coordinator;
            }

            return modalSink;
        }

        // ── 引用解析 / 绑定 / 文案 ────────────────────────────────────────

        private bool NeedsBuild()
        {
            return backdrop == null
                && titleText == null
                && resumeButton == null
                && settingsButton == null
                && abandonButton == null;
        }

        private void ResolveRefs()
        {
            if (backdrop == null) backdrop = FindDescendant<Image>("Backdrop");
            if (titleText == null) titleText = FindDescendant<TextMeshProUGUI>("Title");
            if (statusText == null) statusText = FindDescendant<TextMeshProUGUI>("Status");
            if (hintText == null) hintText = FindDescendant<TextMeshProUGUI>("Hint");
            if (resumeButton == null) resumeButton = FindDescendant<Button>("Btn_Resume");
            if (settingsButton == null) settingsButton = FindDescendant<Button>("Btn_Settings");
            if (abandonButton == null) abandonButton = FindDescendant<Button>("Btn_Abandon");

            if (resumeLabelText == null && resumeButton != null)
            {
                resumeLabelText = resumeButton.GetComponentInChildren<TextMeshProUGUI>(true);
            }

            if (settingsLabelText == null && settingsButton != null)
            {
                settingsLabelText = settingsButton.GetComponentInChildren<TextMeshProUGUI>(true);
            }

            if (abandonLabelText == null && abandonButton != null)
            {
                abandonLabelText = abandonButton.GetComponentInChildren<TextMeshProUGUI>(true);
            }
        }

        private T FindDescendant<T>(string objectName) where T : Component
        {
            T[] components = GetComponentsInChildren<T>(true);
            for (int i = 0; i < components.Length; i++)
            {
                if (components[i] != null && components[i].name == objectName)
                {
                    return components[i];
                }
            }

            return null;
        }

        private void BindButtons()
        {
            if (resumeButton != null)
            {
                resumeButton.onClick.RemoveListener(Resume);
                resumeButton.onClick.AddListener(Resume);
            }

            if (settingsButton != null)
            {
                settingsButton.onClick.RemoveListener(OpenSettings);
                settingsButton.onClick.AddListener(OpenSettings);
            }

            if (abandonButton != null)
            {
                abandonButton.onClick.RemoveListener(RequestAbandon);
                abandonButton.onClick.AddListener(RequestAbandon);
            }
        }

        private void RefreshTexts()
        {
            SetText(titleText, title);
            SetText(statusText, statusLine);
            SetText(hintText, hintLine);
            SetText(resumeLabelText, resumeLabel);
            SetText(settingsLabelText, settingsLabel);
            SetText(abandonLabelText, abandonLabel);
        }

        private static void SetText(TextMeshProUGUI target, string value)
        {
            if (target != null)
            {
                target.text = value ?? string.Empty;
            }
        }

        private void WarnMissingSettings()
        {
            if (warnedMissingSettings)
            {
                return;
            }

            warnedMissingSettings = true;
            Debug.LogWarning(
                "[PausePanelUI] 战斗场景里没有可用的 SettingsPanelUI（未注册 UIPanelId.Settings）。" +
                "请由 Phase24SceneBuilder 在战斗 UI 画布下创建设置面板并绑定，或调用 ConfigureBindings 注入。",
                this);
        }

        private void WarnMissingArbitrator()
        {
            if (warnedMissingArbitrator)
            {
                return;
            }

            warnedMissingArbitrator = true;
            Debug.LogWarning(
                "[PausePanelUI] 场景中未找到 RunOutcomeArbitrator，放弃撤离无法结算。",
                this);
        }

        private void WarnMissingDialog()
        {
            if (warnedMissingDialog)
            {
                return;
            }

            warnedMissingDialog = true;
            Debug.LogWarning(
                "[PausePanelUI] 未配置 ConfirmDialogUI，放弃撤离的二次确认无法弹出。",
                this);
        }
    }
}
