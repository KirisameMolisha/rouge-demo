using System;
using Rouge.Hub.Services;
using Rouge.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rouge.Hub.UI
{
    /// <summary>
    /// ▸ 模块：HubRootPanelUI（据点单面板容器，M4-Wave1-B2 核心）。
    ///   结构：一个面板（<see cref="UIPanelId.Hub"/>，单画布、单 CanvasGroup）内分四块 ——
    ///         常驻头/侧栏（<see cref="HubHeaderUI"/>）＋ 右侧竖向页签（<see cref="HubTabRailUI"/>）
    ///         ＋ 页签内容区（仓库与商店 / 工作台 / 佣兵管理 / 疗养院）＋ 轻提示与二次确认层。
    ///   M4 重构：原第 4 页「技能装配」并入《佣兵管理》右栏详情，页签四改挂《疗养院》；
    ///         旧场景里序列化挂载的 <see cref="HubSkillsPageUI"/> 只保留为空壳并在运行时停用（见 DisableLegacyPages）。
    ///   数据：外部（<see cref="Rouge.Hub.HubSceneController"/>）把 <see cref="HubDataService"/> 与
    ///         <see cref="HubContentCatalog"/> 注入进来；本面板同时实现 <see cref="IHubPanelHost"/>，
    ///         子页面通过窄接口拿服务、弹提示、弹确认、请求刷新。
    ///   刷新：订阅 HubDataService.Changed（服务内部写操作已落盘并广播），因此页面里的按钮回调无需再点保存。
    ///   双通道：构建器可预先绑定全部序列化引用；引用缺失且 autoBuildIfMissing 时用纯代码补建（无贴图依赖）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HubRootPanelUI : UIPanel, IHubPanelHost
    {
        /// <summary>「下潜出击」被确认（由 HubSceneController 负责真正切场景）。</summary>
        public event Action DeployRequested;

        /// <summary>「返回主菜单」被确认。</summary>
        public event Action ReturnRequested;

        [Header("面板骨架（构建器绑定；留空时自动构建）")]
        [Tooltip("全屏遮罩；留空时自动创建。")]
        [SerializeField] private Image backdrop;

        [Tooltip("主窗体外框；留空时自动创建。")]
        [SerializeField] private RectTransform frame;

        [Tooltip("页签内容区；留空时自动创建。")]
        [SerializeField] private RectTransform pageRoot;

        [Header("区块组件（构建器绑定；留空时自动挂载）")]
        [SerializeField] private HubHeaderUI header;
        [SerializeField] private HubTabRailUI tabRail;
        [SerializeField] private HubToastUI toast;
        [SerializeField] private HubConfirmDialogUI confirmDialog;
        [SerializeField] private HubWarehousePageUI warehousePage;
        [SerializeField] private HubWorkshopPageUI workshopPage;
        [SerializeField] private HubMercenaryPageUI mercenaryPage;
        [SerializeField] private HubSanatoriumPageUI sanatoriumPage;

        // 兼容旧场景：M4 前第 4 页是「技能装配」，Hub.unity 已把该组件序列化进 pageRoot。
        // 字段名/类型保持不变（否则场景引用丢失或产生 Missing Script），运行时由 DisableLegacyPages 停用；
        // 技能装配能力已迁移到《佣兵管理》右栏详情。Wave2 重建场景后可连同脚本一起删除。
        [HideInInspector]
        [SerializeField] private HubSkillsPageUI skillsPage;

        [Header("资源")]
        [Tooltip("中文字体（cat SDF）；留空时自动解析。")]
        [SerializeField] private TMP_FontAsset fontAsset;

        [Header("行为")]
        [Tooltip("缺少引用时，是否在运行时用代码补建整个据点界面。")]
        [SerializeField] private bool autoBuildIfMissing = true;

        [Tooltip("默认打开的页签。")]
        [SerializeField] private HubTab defaultTab = HubTab.Warehouse;

        private HubDataService service;
        private HubContentCatalog catalog;
        private int slotIndex;
        private bool built;
        private bool serviceBound;
        private bool headerWired;
        private bool tabRailBound;
        private HubTab activeTab = HubTab.Warehouse;

        // ── 探针 / UI 测试钩子 ──────────────────────────────────────────────
        public HubHeaderUI Header { get { return header; } }
        public HubTabRailUI TabRail { get { return tabRail; } }
        public HubToastUI Toast { get { return toast; } }
        public HubConfirmDialogUI ConfirmDialog { get { return confirmDialog; } }
        public HubWarehousePageUI WarehousePage { get { return warehousePage; } }
        public HubWorkshopPageUI WorkshopPage { get { return workshopPage; } }
        public HubMercenaryPageUI MercenaryPage { get { return mercenaryPage; } }

        /// <summary>页签四：疗养院（运行时缺失时会自动补建）。</summary>
        public HubSanatoriumPageUI SanatoriumPage { get { return sanatoriumPage; } }

        /// <summary>已废弃：旧「技能装配」页空壳（M4 起并入佣兵详情，运行时保持停用）。</summary>
        public HubSkillsPageUI SkillsPage { get { return skillsPage; } }
        public HubTab ActiveTab { get { return activeTab; } }
        public HubDataService Service { get { return service; } }
        public HubContentCatalog Catalog { get { return catalog; } }
        public bool IsBuilt { get { return built; } }

        // ── IHubPanelHost ──────────────────────────────────────────────────
        TMP_FontAsset IHubPanelHost.FontAsset { get { return fontAsset; } }

        HubDataService IHubPanelHost.Service { get { return service; } }

        HubContentCatalog IHubPanelHost.Catalog { get { return catalog; } }

        public bool IsConfirmOpen
        {
            get { return confirmDialog != null && confirmDialog.IsOpen; }
        }

        public void ShowToast(string message, bool isError = false)
        {
            EnsureBuiltLayout();
            if (toast != null)
            {
                toast.Show(message, isError);
                return;
            }

            Debug.Log("[HubUI] " + message, this);
        }

        public void ShowConfirm(
            string title,
            string body,
            string confirmLabel,
            string cancelLabel,
            Action onConfirm,
            Action onCancel = null)
        {
            EnsureBuiltLayout();
            if (confirmDialog != null)
            {
                confirmDialog.Show(title, body, confirmLabel, cancelLabel, onConfirm, onCancel);
                return;
            }

            // 兜底：确认层缺失时绝不静默执行破坏性操作，只记录错误，等待构建器补齐绑定。
            Debug.LogError("[HubUI] 确认弹窗缺失，已取消本次操作：" + title, this);
        }

        public void RequestRefresh()
        {
            RefreshAll();
        }

        protected override UIPanelId DefaultPanelId { get { return UIPanelId.Hub; } }

        protected override UIPanelGroup DefaultPanelGroup { get { return UIPanelGroup.None; } }

        /// <summary>
        /// 注入数据并完成首次刷新；由 HubSceneController 在 AddComponent 后立即调用。
        /// 可重复调用：换服务时会自动解绑旧事件。
        /// </summary>
        public void Initialize(
            HubDataService dataService,
            HubContentCatalog contentCatalog,
            TMP_FontAsset font,
            int currentSlotIndex = 0)
        {
            service = dataService;
            catalog = contentCatalog;
            slotIndex = Mathf.Max(0, currentSlotIndex);
            if (font != null)
            {
                fontAsset = font;
            }

            fontAsset = HubUIFactory.ResolveFont(fontAsset);
            CloseOnEscape = false;
            EnsureInitialized();
            EnsureBuiltLayout();
            BindService();
            BindHeaderAndTabs();
            EnsureHeaderInitialized();
            // 默认页签由序列化字段 defaultTab 决定（构建器可改），而不是写死「仓库」。
            SetActiveTab(defaultTab);
            RefreshAll();
        }

        /// <summary>切换页签（探针可直接调用；同一页签会强制刷新一次）。</summary>
        public void SelectTab(HubTab tab)
        {
            EnsureBuiltLayout();
            if (tab == activeTab)
            {
                RefreshActivePage();
                return;
            }

            if (tabRail != null)
            {
                tabRail.Select(tab);
                return;
            }

            SetActiveTab(tab);
        }

        /// <summary>取某页签对应的页面组件（自动化探针用；可能为 null）。</summary>
        public HubPageBase GetPage(HubTab tab)
        {
            switch (tab)
            {
                case HubTab.Workshop:
                    return workshopPage;
                case HubTab.Mercenaries:
                    return mercenaryPage;
                case HubTab.Sanatorium:
                    return sanatoriumPage;
                default:
                    return warehousePage;
            }
        }

        // ── UIPanel 生命周期 ────────────────────────────────────────────────
        protected override void OnInitialize()
        {
            CanvasGroup group = GetComponent<CanvasGroup>();
            if (group != null)
            {
                group.alpha = 0f;
                group.interactable = false;
                group.blocksRaycasts = false;
            }

            EnsureBuiltLayout();
            BindHeaderAndTabs();
        }

        protected override void OnWillShow()
        {
            EnsureBuiltLayout();
            BindService();
            RefreshAll();
        }

        protected override void OnWillHide()
        {
            if (confirmDialog != null && confirmDialog.IsOpen)
            {
                confirmDialog.Hide();
            }
        }

        /// <summary>据点面板不响应 Esc 关闭：吃掉返回键，避免玩家在空场景里关掉唯一界面。</summary>
        protected override bool HandleBack()
        {
            if (confirmDialog != null && confirmDialog.IsOpen)
            {
                confirmDialog.Cancel();
            }

            return true;
        }

        protected override void OnDestroy()
        {
            UnbindService();
            UnwireHeader();
            if (tabRailBound && tabRail != null)
            {
                tabRail.Unbind();
                tabRailBound = false;
            }

            base.OnDestroy();
        }

        // ── 构建 ────────────────────────────────────────────────────────────
        private void EnsureBuiltLayout()
        {
            if (built)
            {
                return;
            }

            built = true;
            fontAsset = HubUIFactory.ResolveFont(fontAsset);

            RectTransform self = transform as RectTransform;
            if (self != null)
            {
                self.anchorMin = Vector2.zero;
                self.anchorMax = Vector2.one;
                self.pivot = new Vector2(0.5f, 0.5f);
                self.offsetMin = Vector2.zero;
                self.offsetMax = Vector2.zero;
            }

            if (!autoBuildIfMissing && pageRoot == null)
            {
                return;
            }

            if (backdrop == null)
            {
                backdrop = HubUIFactory.CreateBackdrop("Backdrop", transform);
            }

            if (frame == null)
            {
                frame = HubUIFactory.CreateStretch("Frame", transform, 32f, 32f, 32f, 32f);
                Image frameImage = frame.gameObject.GetComponent<Image>();
                if (frameImage == null)
                {
                    frameImage = frame.gameObject.AddComponent<Image>();
                }

                frameImage.color = HubPalette.Frame;
                frameImage.raycastTarget = false;
            }

            BuildHeader();
            BuildPageArea();
            BuildTabRail();
            BuildToast();
            BuildConfirmLayer();
            BuildPages();

            HubUIFactory.ApplyFontRecursive(transform, fontAsset);
        }

        private void BuildHeader()
        {
            if (header == null)
            {
                RectTransform headerRoot = HubUIFactory.CreateStretch("Header", frame);
                header = headerRoot.gameObject.GetComponent<HubHeaderUI>();
                if (header == null)
                {
                    header = headerRoot.gameObject.AddComponent<HubHeaderUI>();
                }
            }
            else if (header.transform.parent == null)
            {
                header.transform.SetParent(frame, false);
            }
        }

        private void BuildPageArea()
        {
            if (pageRoot == null)
            {
                pageRoot = HubUIFactory.CreateStretch("PageArea", frame, 384f, 20f, 204f, 128f);
            }
        }

        private void BuildTabRail()
        {
            if (tabRail == null)
            {
                RectTransform railRoot = HubUIFactory.CreateAnchored(
                    "TabRail",
                    frame,
                    new Vector2(1f, 1f),
                    new Vector2(1f, 1f),
                    new Vector2(-20f, -128f),
                    new Vector2(172f, 868f));
                tabRail = railRoot.gameObject.GetComponent<HubTabRailUI>();
                if (tabRail == null)
                {
                    tabRail = railRoot.gameObject.AddComponent<HubTabRailUI>();
                }
            }
            else if (tabRail.transform.parent == null)
            {
                tabRail.transform.SetParent(frame, false);
            }
        }

        private void BuildToast()
        {
            if (toast == null)
            {
                RectTransform toastRoot = HubUIFactory.CreateStretch("ToastLayer", transform);
                toast = toastRoot.gameObject.GetComponent<HubToastUI>();
                if (toast == null)
                {
                    toast = toastRoot.gameObject.AddComponent<HubToastUI>();
                }
            }
            else if (toast.transform.parent == null)
            {
                toast.transform.SetParent(transform, false);
            }
        }

        private void BuildConfirmLayer()
        {
            if (confirmDialog == null)
            {
                RectTransform confirmRoot = HubUIFactory.CreateStretch("ConfirmLayer", transform);
                confirmDialog = confirmRoot.gameObject.GetComponent<HubConfirmDialogUI>();
                if (confirmDialog == null)
                {
                    confirmDialog = confirmRoot.gameObject.AddComponent<HubConfirmDialogUI>();
                }
            }
            else if (confirmDialog.transform.parent == null)
            {
                confirmDialog.transform.SetParent(transform, false);
            }

            // 保证确认层永远在最上层（toast 之后、最后创建）。
            confirmDialog.transform.SetAsLastSibling();
        }

        private void BuildPages()
        {
            warehousePage = EnsurePage(warehousePage, "WarehousePage");
            workshopPage = EnsurePage(workshopPage, "WorkshopPage");
            mercenaryPage = EnsurePage(mercenaryPage, "MercenaryPage");
            sanatoriumPage = EnsurePage(sanatoriumPage, "SanatoriumPage");
            DisableLegacyPages();
        }

        /// <summary>
        /// 停用旧「技能装配」页空壳：它仍可能被旧场景序列化引用（Hub.unity → skillsPage），
        /// 若保持激活会出现第五个内容块并在其上叠一份技能按钮。停用后不参与任何刷新与可见性切换。
        /// </summary>
        private void DisableLegacyPages()
        {
            if (skillsPage != null && skillsPage.gameObject.activeSelf)
            {
                skillsPage.gameObject.SetActive(false);
            }
        }

        private TPage EnsurePage<TPage>(TPage existing, string pageName) where TPage : HubPageBase
        {
            TPage page = existing;
            if (page == null)
            {
                RectTransform pageRootRect = HubUIFactory.CreateStretch(pageName, pageRoot);
                page = pageRootRect.gameObject.GetComponent<TPage>();
                if (page == null)
                {
                    page = pageRootRect.gameObject.AddComponent<TPage>();
                }
            }
            else if (page.transform.parent != pageRoot)
            {
                page.transform.SetParent(pageRoot, false);
            }

            RectTransform pageRect = page.transform as RectTransform;
            if (pageRect != null)
            {
                pageRect.anchorMin = Vector2.zero;
                pageRect.anchorMax = Vector2.one;
                pageRect.pivot = new Vector2(0.5f, 0.5f);
                pageRect.offsetMin = Vector2.zero;
                pageRect.offsetMax = Vector2.zero;
            }

            return page;
        }

        // ── 绑定 ────────────────────────────────────────────────────────────
        private void EnsureHeaderInitialized()
        {
            if (header == null)
            {
                return;
            }

            header.Initialize(this, slotIndex);
            header.DeployRequested -= OnHeaderDeploy;
            header.DeployRequested += OnHeaderDeploy;
            header.ReturnRequested -= OnHeaderReturn;
            header.ReturnRequested += OnHeaderReturn;
            headerWired = true;
        }

        private void BindHeaderAndTabs()
        {
            EnsureBuiltLayout();
            if (header != null && !headerWired)
            {
                EnsureHeaderInitialized();
            }

            if (tabRail != null && !tabRailBound)
            {
                tabRail.Bind(OnTabSelected);
                tabRail.SetActiveTab(activeTab);
                tabRailBound = true;
            }

            // 页签页需要宿主（Service/Catalog/Toast/Confirm 都从本面板取）。
            // 注意：这里不以 header 是否存在为前提——构建器可能只绑定了页面而把头部交给别的脚本。
            if (warehousePage != null && IsPageUninitialized(warehousePage))
            {
                warehousePage.Initialize(this, fontAsset);
            }

            if (workshopPage != null && IsPageUninitialized(workshopPage))
            {
                workshopPage.Initialize(this, fontAsset);
            }

            if (mercenaryPage != null && IsPageUninitialized(mercenaryPage))
            {
                mercenaryPage.Initialize(this, fontAsset);
            }

            if (sanatoriumPage != null && IsPageUninitialized(sanatoriumPage))
            {
                sanatoriumPage.Initialize(this, fontAsset);
            }
        }

        private static bool IsPageUninitialized(HubPageBase page)
        {
            // 以「是否已注入宿主」为准：页面骨架可能由构建器预先建好，但宿主仍需注入才能刷新。
            return page != null && !page.IsBound;
        }

        private void BindService()
        {
            if (service == null)
            {
                return;
            }

            if (serviceBound)
            {
                service.Changed -= OnServiceChanged;
            }

            service.Changed += OnServiceChanged;
            serviceBound = true;
        }

        private void UnbindService()
        {
            if (serviceBound && service != null)
            {
                service.Changed -= OnServiceChanged;
            }

            serviceBound = false;
        }

        private void UnwireHeader()
        {
            if (!headerWired || header == null)
            {
                return;
            }

            header.DeployRequested -= OnHeaderDeploy;
            header.ReturnRequested -= OnHeaderReturn;
            headerWired = false;
        }

        // ── 刷新 ────────────────────────────────────────────────────────────
        public void RefreshAll()
        {
            if (!built)
            {
                return;
            }

            if (header != null)
            {
                header.Refresh();
            }

            if (tabRail != null)
            {
                tabRail.SetActiveTab(activeTab);
            }

            ApplyTabVisibility();
            RefreshActivePage();
        }

        private void RefreshActivePage()
        {
            switch (activeTab)
            {
                case HubTab.Workshop:
                    if (workshopPage != null)
                    {
                        workshopPage.Refresh();
                    }

                    break;
                case HubTab.Mercenaries:
                    if (mercenaryPage != null)
                    {
                        mercenaryPage.Refresh();
                    }

                    break;
                case HubTab.Sanatorium:
                    if (sanatoriumPage != null)
                    {
                        sanatoriumPage.Refresh();
                    }

                    break;
                default:
                    if (warehousePage != null)
                    {
                        warehousePage.Refresh();
                    }

                    break;
            }
        }

        private void ApplyTabVisibility()
        {
            SetPageActive(warehousePage, activeTab == HubTab.Warehouse);
            SetPageActive(workshopPage, activeTab == HubTab.Workshop);
            SetPageActive(mercenaryPage, activeTab == HubTab.Mercenaries);
            SetPageActive(sanatoriumPage, activeTab == HubTab.Sanatorium);
            SetPageActive(skillsPage, false);
        }

        private static void SetPageActive(HubPageBase page, bool active)
        {
            if (page != null && page.gameObject.activeSelf != active)
            {
                page.gameObject.SetActive(active);
            }
        }

        // ── 事件 ────────────────────────────────────────────────────────────
        private void OnServiceChanged(HubDataService changedService)
        {
            RefreshAll();
        }

        private void OnTabSelected(HubTab tab)
        {
            SetActiveTab(tab);
        }

        private void SetActiveTab(HubTab tab)
        {
            activeTab = tab;
            if (tabRail != null)
            {
                tabRail.SetActiveTab(tab);
            }

            ApplyTabVisibility();
            RefreshActivePage();
        }

        private void OnHeaderDeploy()
        {
            if (DeployRequested != null)
            {
                DeployRequested();
            }
        }

        private void OnHeaderReturn()
        {
            if (ReturnRequested != null)
            {
                ReturnRequested();
            }
        }
    }
}
