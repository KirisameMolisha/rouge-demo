using System.Collections.Generic;
using Rouge.Battle.Player;
using Rouge.Battle.Run;
using Rouge.Core.Input;
using Rouge.UI;
using UnityEngine;

namespace Rouge.Battle.UI
{
    /// <summary>
    /// ▸ 模块：BattlePauseCoordinator（战斗内全局 Esc 协调器）
    ///   是什么：战斗场景里唯一处理 Esc 的组件。
    ///   Esc 语义（自顶向下逐层返回）：
    ///     · 暂停菜单在栈顶 → 关闭暂停；
    ///     · 其它 UIPanel 在栈顶 → 交给该面板自己的 UIPanel.Update 处理（本组件不重复处理），
    ///       仅在它显式关闭了 closeOnEscape 时由本组件代劳 Router.Back()；
    ///     · 栈为空且没有强制模态 → 打开暂停菜单；
    ///     · 赐福三选一 / 突变等非 UIPanel 的强制模态打开时 → 不响应，避免把暂停叠在强制选择上；
    ///     · 已结算（结算界面已弹出）→ 不响应。
    ///
    ///   为什么需要独立协调器：
    ///     · 面板基类 UIPanel.Update 在栈顶处理 Esc 时会被“下一层”面板同帧再次读到同一次按键，
    ///       「关闭确认框」会连带「关闭暂停」；本组件用 <see cref="DefaultExecutionOrder"/> 提前到
    ///       面板之前，并让暂停面板在协调器存在时不处理本地 Esc，保证一次按键只关一层。
    ///     · 暂停面板不是场景里预先存在的节点（由 Phase24SceneBuilder 构建），
    ///       需要运行时发现、注册到战斗 UIRouter，并在没有 BattleLootUICoordinator 时自建路由；
    ///       若本组件缺失或被禁用，暂停面板会自动回退到 UIPanel 的本地 Esc 语义（不会卡死）。
    ///
    /// ▸ Phase24SceneBuilder 接入约定：
    ///   · 在战斗场景根节点挂本组件，或调用 <see cref="Configure"/> 注入引用；
    ///   · 引用留空时自动在场景中查找 PausePanelUI / ConfirmDialogUI / SettingsPanelUI；
    ///   · Start 时会把暂停、确认弹窗、设置面板注册进战斗路由（<see cref="BattleLootUICoordinator.RegisterPanel"/>）。
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    [DisallowMultipleComponent]
    public sealed class BattlePauseCoordinator : MonoBehaviour
    {
        [Header("引用（留空自动查找）")]
        [Tooltip("暂停菜单面板。")]
        [SerializeField] private PausePanelUI pausePanel;

        [Tooltip("战斗 UI 协调器；提供战斗路由与模态接收方。")]
        [SerializeField] private BattleLootUICoordinator lootCoordinator;

        [Tooltip("确认弹窗（可留空，由暂停面板自动解析/构建）。")]
        [SerializeField] private ConfirmDialogUI confirmDialog;

        [Tooltip("战斗内设置面板（可留空，由暂停面板按 UIPanelId.Settings 解析）。")]
        [SerializeField] private SettingsPanelUI settingsPanel;

        [Header("行为")]
        [Tooltip("是否启用全局 Esc。")]
        [SerializeField] private bool enableEscapeHotkey = true;

        [Tooltip("引用为空时是否自动在场景中查找（构建器注入引用后可关掉）。")]
        [SerializeField] private bool autoResolveReferences = true;

        private UIRouter fallbackRouter;
        private UIRouter registeredRouter;
        private readonly HashSet<UIPanel> registeredPanels = new HashSet<UIPanel>();
        private float nextResolveTime;
        private InputService resolvedInput;
        private float nextInputResolveTime;

        /// <summary>当前暂停面板（供探针/外部读取）。</summary>
        public PausePanelUI PausePanel { get { return pausePanel; } }

        private void Awake()
        {
            ResolveReferences();
        }

        private void Start()
        {
            // 所有 Awake 完成后 BattleLootUICoordinator 的 Router 才一定就绪（它自身是 -100）。
            ResolveReferences();

            if (pausePanel != null)
            {
                pausePanel.EnsureRuntimeDependencies();
                confirmDialog = pausePanel.ConfirmDialog;
                settingsPanel = pausePanel.SettingsPanel;
            }

            EnsureRegistered(ResolveRouter());
        }

        private void OnDestroy()
        {
            if (fallbackRouter != null)
            {
                fallbackRouter.Clear();
                fallbackRouter = null;
            }
        }

        private void Update()
        {
            if (!enableEscapeHotkey)
            {
                return;
            }

            if (!IsPausePressedThisFrame())
            {
                return;
            }

            RunOutcomeArbitrator arbitrator = RunOutcomeArbitrator.Active;
            if (arbitrator != null && arbitrator.IsSettled)
            {
                // 结算界面已弹出（Result 层不是 UIPanel），Esc 不应再叠一层暂停。
                return;
            }

            PausePanelUI pause = ResolvePausePanel();
            if (pause == null)
            {
                return;
            }

            UIRouter router = ResolveRouter();
            EnsureRegistered(router);

            if (router != null)
            {
                UIPanel top = router.Top;
                if (top != null)
                {
                    if (ReferenceEquals(top, pause))
                    {
                        pause.CloseFromEscape();
                        return;
                    }

                    if (top.CloseOnEscape)
                    {
                        // 栈顶面板会在自己的 UIPanel.Update 里消费 Esc；
                        // 这里提前返回，避免同一次按键被处理两次。
                        return;
                    }

                    // 面板显式关闭了 Esc（例如内部有输入框/重绑定），由协调器代劳返回。
                    router.Back();
                    return;
                }
            }

            if (BattleUIModalTracker.AnyModalOpen)
            {
                // 赐福三选一 / 突变等非 UIPanel 的强制模态：不允许用 Esc 叠暂停。
                return;
            }

            pause.OpenFromEscape();
        }

        /// <summary>构建器注入入口（可选）。</summary>
        public void Configure(
            PausePanelUI pause,
            ConfirmDialogUI confirm,
            SettingsPanelUI settings,
            BattleLootUICoordinator loot)
        {
            pausePanel = pause;
            confirmDialog = confirm;
            settingsPanel = settings;
            lootCoordinator = loot;
            autoResolveReferences = false;

            EnsureRegistered(ResolveRouter());
        }

        /// <summary>主动注册所有面板到当前战斗路由（构建器构建完毕后调用）。</summary>
        public void RegisterPanels()
        {
            ResolveReferences();
            EnsureRegistered(ResolveRouter());
        }

        private void ResolveReferences()
        {
            if (!autoResolveReferences)
            {
                return;
            }

            if (pausePanel == null)
            {
                pausePanel = FindObjectOfType<PausePanelUI>(true);
            }

            if (lootCoordinator == null)
            {
                lootCoordinator = FindObjectOfType<BattleLootUICoordinator>(true);
            }

            if (pausePanel != null)
            {
                if (confirmDialog == null)
                {
                    confirmDialog = pausePanel.ConfirmDialog;
                }

                if (settingsPanel == null)
                {
                    settingsPanel = pausePanel.SettingsPanel;
                }

                if (lootCoordinator != null)
                {
                    pausePanel.BindModalSink(lootCoordinator);
                }
            }

            if (confirmDialog == null)
            {
                confirmDialog = FindObjectOfType<ConfirmDialogUI>(true);
            }

            if (settingsPanel == null)
            {
                settingsPanel = FindObjectOfType<SettingsPanelUI>(true);
            }
        }

        private PausePanelUI ResolvePausePanel()
        {
            if (pausePanel != null)
            {
                return pausePanel;
            }

            if (Time.unscaledTime < nextResolveTime)
            {
                return null;
            }

            nextResolveTime = Time.unscaledTime + 1f;
            ResolveReferences();
            return pausePanel;
        }

        private UIRouter ResolveRouter()
        {
            if (lootCoordinator == null)
            {
                lootCoordinator = FindObjectOfType<BattleLootUICoordinator>(true);
            }

            if (lootCoordinator != null && lootCoordinator.Router != null)
            {
                return lootCoordinator.Router;
            }

            // 没有战斗 UI 协调器（独立测试场景 / 只放了暂停面板）时自建一个，
            // 保证暂停与确认弹窗仍有栈顺序与逐层返回语义。
            if (fallbackRouter == null)
            {
                fallbackRouter = new UIRouter();
            }

            return fallbackRouter;
        }

        private void EnsureRegistered(UIRouter router)
        {
            if (router == null)
            {
                return;
            }

            if (!ReferenceEquals(registeredRouter, router))
            {
                registeredRouter = router;
                registeredPanels.Clear();
            }

            RegisterIfNeeded(router, pausePanel);
            RegisterIfNeeded(router, confirmDialog);
            RegisterIfNeeded(router, settingsPanel);
        }

        private void RegisterIfNeeded(UIRouter router, UIPanel panel)
        {
            if (panel == null || registeredPanels.Contains(panel))
            {
                return;
            }

            if (panel.PanelId != UIPanelId.None && ReferenceEquals(router.Find(panel.PanelId), panel))
            {
                // 已被 BattleLootUICoordinator 在 Awake 里批量注册过（例如面板是它的子节点）。
                registeredPanels.Add(panel);
                return;
            }

            router.Register(panel);
            registeredPanels.Add(panel);
        }

        /// <summary>
        /// 全局 Esc：优先消费玩家控制的 <see cref="InputService.PausePressed"/>（与所有战斗热键同源），
        /// 玩家被模态禁用 / 探针场景没有 JoannaPlayer 时退回直接读键盘，
        /// 保证「暂停期间按 Esc 继续游戏」始终有效。
        /// </summary>
        private bool IsPausePressedThisFrame()
        {
            InputService input = ResolveInputService();
            if (input != null && input.PausePressed)
            {
                return true;
            }

            return IsEscapePressedThisFrame();
        }

        private InputService ResolveInputService()
        {
            if (resolvedInput != null)
            {
                return resolvedInput;
            }

            // 玩家可能晚于本组件生成（构建器/异步生成），最多每秒重查一次。
            if (Time.unscaledTime < nextInputResolveTime)
            {
                return null;
            }

            nextInputResolveTime = Time.unscaledTime + 1f;

            JoannaPlayer player = FindObjectOfType<JoannaPlayer>(true);
            if (player != null)
            {
                resolvedInput = player.Input;
            }

            return resolvedInput;
        }

        private static bool IsEscapePressedThisFrame()
        {
            bool pressed = false;

#if ENABLE_INPUT_SYSTEM
            if (UnityEngine.InputSystem.Keyboard.current != null
                && UnityEngine.InputSystem.Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                pressed = true;
            }
#endif

#if ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                pressed = true;
            }
#endif

            return pressed;
        }
    }
}
