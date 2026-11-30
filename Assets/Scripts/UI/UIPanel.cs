using UnityEngine;

namespace Rouge.UI
{
    /// <summary>
    /// 轻量 MVP 面板基类：负责显隐生命周期、CanvasGroup 兜底、路由注册与 Esc 返回。
    ///
    /// 设计约束（为了兼容已有场景而不改预制体/序列化引用）：
    ///   · 不强制要求面板自带 UIPanelFade，有就用，没有就退化为直接开关；
    ///   · 面板真正的打开/关闭必须走 UIRouter，保证栈顺序和 Esc 返回一致；
    ///   · 子类只在 OnInitialize 里绑定控件，不覆写 Awake/Update；
    ///   · 子类若需要先消费 Esc（例如先关下拉框），覆写 HandleBack 返回 true。
    /// </summary>
    [RequireComponent(typeof(CanvasGroup))]
    public abstract class UIPanel : MonoBehaviour
    {
        [SerializeField] private UIPanelId panelId = UIPanelId.None;

        [Tooltip("互斥分组：同组面板只有最后一个能打开（None = 不参与互斥）。")]
        [SerializeField] private UIPanelGroup panelGroup = UIPanelGroup.None;

        [SerializeField] private bool closeOnEscape = true;

        private CanvasGroup canvasGroup;
        private UIPanelFade fade;
        private bool initialized;

        /// <summary>面板标识；未显式配置时使用子类的 DefaultPanelId。</summary>
        public UIPanelId PanelId
        {
            get { return panelId == UIPanelId.None ? DefaultPanelId : panelId; }
        }

        /// <summary>子类给出的默认面板标识，避免改场景序列化字段。</summary>
        protected virtual UIPanelId DefaultPanelId { get { return UIPanelId.None; } }

        /// <summary>互斥分组；场景里未显式配置时使用子类给出的默认分组。</summary>
        public UIPanelGroup PanelGroup
        {
            get { return panelGroup == UIPanelGroup.None ? DefaultPanelGroup : panelGroup; }
        }

        /// <summary>子类给出的默认互斥分组，避免逐个改场景序列化字段。</summary>
        protected virtual UIPanelGroup DefaultPanelGroup { get { return UIPanelGroup.None; } }

        /// <summary>所属路由（由 UIRouter.Register 注入）。</summary>
        public UIRouter Router { get; internal set; }

        public bool IsOpen { get; private set; }

        public bool CloseOnEscape
        {
            get { return closeOnEscape; }
            set { closeOnEscape = value; }
        }

        public CanvasGroup CanvasGroup
        {
            get
            {
                EnsureInitialized();
                return canvasGroup;
            }
        }

        protected UIPanelFade Fade
        {
            get
            {
                EnsureInitialized();
                return fade;
            }
        }

        protected virtual void Awake()
        {
            EnsureInitialized();
        }

        protected virtual void OnDestroy()
        {
            if (Router != null) Router.Unregister(this);
        }

        /// <summary>幂等初始化：解析组件并调用一次 OnInitialize。</summary>
        public void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;

            canvasGroup = GetComponent<CanvasGroup>();
            if (canvasGroup == null) canvasGroup = gameObject.AddComponent<CanvasGroup>();

            fade = GetComponent<UIPanelFade>();
            OnInitialize();
        }

        /// <summary>绑定控件/创建 Presenter。只会调用一次。</summary>
        protected virtual void OnInitialize() { }

        protected virtual void OnWillShow() { }
        protected virtual void OnDidShow() { }
        protected virtual void OnWillHide() { }
        protected virtual void OnDidHide() { }

        /// <summary>
        /// 返回 true 表示本面板已消费这次“返回”（例如关掉内部下拉/弹窗），路由不会关闭面板。
        /// </summary>
        protected virtual bool HandleBack()
        {
            return false;
        }

        internal bool HandleBackInternal()
        {
            return HandleBack();
        }

        /// <summary>打开面板。注册到路由后走路由（维护栈顺序），否则直接显示。</summary>
        public virtual void Open()
        {
            EnsureInitialized();
            if (Router != null)
            {
                Router.Open(this);
                return;
            }

            ShowInternal();
        }

        /// <summary>关闭面板。注册到路由后走路由，否则直接隐藏。</summary>
        public virtual void Close()
        {
            EnsureInitialized();
            if (Router != null && Router.IsOpen(this))
            {
                Router.Close(this);
                return;
            }

            HideInternal();
        }

        internal void ShowInternal()
        {
            EnsureInitialized();
            if (IsOpen) return;

            OnWillShow();
            IsOpen = true;

            if (fade != null)
            {
                fade.Show();
            }
            else
            {
                gameObject.SetActive(true);
                canvasGroup.alpha = 1f;
                canvasGroup.interactable = true;
                canvasGroup.blocksRaycasts = true;
            }

            OnDidShow();
        }

        internal void HideInternal()
        {
            EnsureInitialized();
            if (!IsOpen) return;

            OnWillHide();
            IsOpen = false;

            if (fade != null)
            {
                fade.Hide();
            }
            else
            {
                canvasGroup.alpha = 0f;
                canvasGroup.interactable = false;
                canvasGroup.blocksRaycasts = false;
                gameObject.SetActive(false);
            }

            OnDidHide();
        }

        /// <summary>
        /// 统一的 Esc 处理：只有栈顶面板响应；先给子类一次消费机会，再交给路由关闭。
        /// </summary>
        protected virtual void Update()
        {
            if (!closeOnEscape || !IsOpen) return;

            // 兼容新旧输入后端：新 Input System（PlayMode 探针 / 新设备）与旧 Input Manager
            // （历史 Input.GetKeyDown 绑定）任一按下 Esc 都算一次「返回」。
            bool escapePressed = false;
#if ENABLE_INPUT_SYSTEM
            if (UnityEngine.InputSystem.Keyboard.current != null
                && UnityEngine.InputSystem.Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                escapePressed = true;
            }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                escapePressed = true;
            }
#endif
            if (!escapePressed) return;

            if (Router != null)
            {
                if (Router.Top != this) return;
                Router.Back();
                return;
            }

            if (!HandleBack()) Close();
        }
    }
}
