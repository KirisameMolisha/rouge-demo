using System;
using Rouge.Battle.Run;
using Rouge.Core.Data;
using Rouge.Hub.Services;
using Rouge.Hub.UI;
using Rouge.Save;
using Rouge.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Rouge.Hub
{
    /// <summary>
    /// ▸ 模块：HubSceneController（据点场景装配 / 生命周期入口，M4-Wave1-B2）。
    ///   职责：
    ///     1) 启动时装配存档服务（<see cref="SaveService"/>）、经济配置（<see cref="HubEconomyConfigSO"/>）、
    ///        内容目录（物品 / 技能 ScriptableObject）与领域服务（<see cref="HubDataService"/>）；
    ///     2) 读取 <see cref="RunSessionContext.ActiveSlotIndex"/> 决定当前存档槽（默认槽 0），加载并播种；
    ///     3) 把服务注入 <see cref="HubRootPanelUI"/> 并打开据点单面板；
    ///     4) 承接「下潜出击」（PrepareDeployment → battle）与「返回主菜单」（保存 → MainMenu）。
    ///   容错：场景里没有 Canvas / EventSystem / HubRootPanelUI 时自动补建，保证空场景也能跑起来自检。
    ///   写域约定：本文件不修改任何场景/预制体；所有引用都可用 Inspector 注入，也可完全靠运行时兜底。
    /// </summary>
    [DefaultExecutionOrder(-50)]
    [DisallowMultipleComponent]
    public sealed class HubSceneController : MonoBehaviour
    {
        [Header("数据配置")]
        [Tooltip("据点经济配置；留空时优先从 Resources/Configs 或编辑器目录加载，仍为空则使用代码默认值。")]
        [SerializeField] private HubEconomyConfigSO economyConfig;

        [Tooltip("背包 / 随身槽配置；留空时从 Resources/Configs 或编辑器目录加载，仍为空则使用代码默认值。")]
        [SerializeField] private InventoryConfigSO inventoryConfig;

        [Header("内容资产（留空时自动扫描）")]
        [Tooltip("物品定义；留空时依次尝试 Resources/Items 与 Assets/ScriptableObjects/Items。")]
        [SerializeField] private ItemDefinitionSO[] itemDefinitions;

        [Tooltip("技能定义；留空时依次尝试 Resources/Skills 与 Assets/ScriptableObjects/Skills。")]
        [SerializeField] private SkillDefinitionSO[] skillDefinitions;

        [Header("界面")]
        [Tooltip("中文 TMP 字体（cat SDF）；留空时自动解析。")]
        [SerializeField] private TMP_FontAsset fontAsset;

        [Tooltip("据点 UI 所在画布；留空时自动查找或创建。")]
        [SerializeField] private Canvas canvasTarget;

        [Tooltip("已预构建的据点面板；留空时自动查找或创建。")]
        [SerializeField] private HubRootPanelUI panel;

        [Tooltip("场景里找不到面板时，是否自动创建（空场景自检用）。")]
        [SerializeField] private bool autoCreateUI = true;

        [Header("存档槽")]
        [Tooltip("强制指定存档槽；-1 表示读取 RunSessionContext.ActiveSlotIndex（默认 0）。")]
        [SerializeField] private int slotIndexOverride = -1;

        [Header("场景跳转")]
        [SerializeField] private string battleSceneName = "battle";

        [SerializeField] private string mainMenuSceneName = "MainMenu";

        [Header("调试")]
        [SerializeField] private bool logBootInfo = true;

        private UIRouter router;
        private bool booted;
        private bool bootSucceeded;
        private bool panelEventsBound;

        /// <summary>据点领域服务（可能为 null，表示装配失败）。</summary>
        public HubDataService DataService { get; private set; }

        /// <summary>物品 / 技能内容目录。</summary>
        public HubContentCatalog ContentCatalog { get; private set; }

        /// <summary>据点面板（可能为 null，表示界面未创建）。</summary>
        public HubRootPanelUI Panel { get { return panel; } }

        /// <summary>当前使用的存档槽下标。</summary>
        public int SlotIndex { get; private set; }

        /// <summary>装配是否完成（探针断言用）。</summary>
        public bool IsBootstrapped { get { return bootSucceeded && DataService != null; } }

        /// <summary>最近一次装配错误（无错误时为空串；探针断言用）。</summary>
        public string LastBootError { get; private set; } = string.Empty;

        private void Awake()
        {
            Boot();
        }

        private void Start()
        {
            // 首帧兜底：Awake 阶段画布 / EventSystem 可能尚未就绪导致装配失败，
            // 这里再补一次；成功装配过则 Boot 直接返回，不会重复建 UI。
            if (!IsBootstrapped)
            {
                Boot(true);
            }
        }

        private void OnDestroy()
        {
            UnbindPanelEvents();
        }

        /// <summary>装配据点（默认幂等；<paramref name="force"/> 为 true 时强制重建，供 Start 兜底与探针复跑）。</summary>
        public void Boot(bool force = false)
        {
            if (booted && !force)
            {
                return;
            }

            booted = true;
            bootSucceeded = false;
            LastBootError = string.Empty;

            try
            {
                DataService = null;
                ContentCatalog = null;

                economyConfig = ResolveEconomyConfig(economyConfig);
                inventoryConfig = ResolveInventoryConfig(inventoryConfig);

                itemDefinitions = LoadDefinitions(itemDefinitions, "Items", "Assets/ScriptableObjects/Items");
                skillDefinitions = LoadDefinitions(skillDefinitions, "Skills", "Assets/ScriptableObjects/Skills");

                ContentCatalog = new HubContentCatalog(itemDefinitions, skillDefinitions);

                SaveService saveService = new SaveService();
                SlotIndex = ResolveSlotIndex(saveService);
                DataService = new HubDataService(
                    saveService,
                    economyConfig,
                    ContentCatalog.GetItem,
                    inventoryConfig,
                    ContentCatalog.SkillIds);

                HubOperationResult loadResult = DataService.LoadSlot(SlotIndex);
                if (!loadResult.Success)
                {
                    LastBootError = loadResult.Message;
                    Debug.LogError("[HubSceneController] 读取存档槽失败：" + loadResult.Message, this);
                }
                else
                {
                    HubOperationResult seedResult = DataService.EnsureSeeded();
                    if (!seedResult.Success)
                    {
                        LastBootError = seedResult.Message;
                        Debug.LogWarning("[HubSceneController] 据点冷启动播种失败：" + seedResult.Message, this);
                    }
                }

                fontAsset = HubUIFactory.ResolveFont(fontAsset);
                EnsureEventSystem();
                Canvas canvas = EnsureCanvas();
                EnsurePanel(canvas);

                if (panel != null)
                {
                    panel.Initialize(DataService, ContentCatalog, fontAsset, SlotIndex);
                    BindPanelEvents();
                    OpenPanel();
                }
                else
                {
                    LastBootError = ConfigUITexts.Hub.ScenePanelCreateFailed;
                    Debug.LogError("[HubSceneController] 据点面板创建失败：请检查 Canvas 与 autoCreateUI。", this);
                }

                if (logBootInfo)
                {
                    Debug.Log(
                        "[HubSceneController] 据点点装配完成：存档槽 " + (SlotIndex + 1) +
                        "，物资 " + (DataService != null ? DataService.Supplies : 0) +
                        "，佣兵 " + (DataService != null ? DataService.Mercenaries.Count : 0) +
                        " 人，物品定义 " + ContentCatalog.Items.Count +
                        "，技能定义 " + ContentCatalog.Skills.Count + "。",
                        this);
                }

                bootSucceeded = DataService != null && panel != null;
            }
            catch (Exception exception)
            {
                LastBootError = exception.Message;
                Debug.LogException(exception, this);
            }
        }

        // ── 对外入口 ────────────────────────────────────────────────────────
        /// <summary>下潜出击：准备出战上下文后切换到战斗场景。失败时只在据点内提示，不切场景。</summary>
        public void DeployToBattle()
        {
            if (DataService == null)
            {
                ShowToast(ConfigUITexts.Hub.SceneDataNotReady, true);
                return;
            }

            HubDeployResult result = DataService.PrepareDeployment();
            if (!result.Success)
            {
                ShowToast(result.Message, true);
                return;
            }

            if (logBootInfo)
            {
                Debug.Log(
                    "[HubSceneController] 出击准备完成：槽 " + result.SlotIndex +
                    "，佣兵 " + result.MercenaryId +
                    "，Q " + result.QSkillId + "，E " + result.ESkillId +
                    "，生命加成 +" + result.WorkshopMaxHpBonus +
                    "，变现加成 +" + result.WorkshopSellBonusRatio +
                    "，预装 " + result.LoadoutItemCount + " 件。",
                    this);
            }

            SceneManager.LoadScene(battleSceneName);
        }

        /// <summary>返回主菜单：先落盘据点进度，再切场景。</summary>
        public void ReturnToMainMenu()
        {
            if (DataService != null)
            {
                HubOperationResult save = DataService.Save();
                if (!save.Success)
                {
                    Debug.LogWarning("[HubSceneController] 返回主菜单前保存失败：" + save.Message, this);
                }
            }

            SceneManager.LoadScene(mainMenuSceneName);
        }

        /// <summary>从外部弹一条据点提示（调试/其他系统用）。</summary>
        public void ShowToast(string message, bool isError = false)
        {
            if (panel != null)
            {
                panel.ShowToast(message, isError);
                return;
            }

            Debug.Log("[HubSceneController] " + message, this);
        }

        /// <summary>切换页签（探针 / 外部入口用）。</summary>
        public void SelectTab(HubTab tab)
        {
            if (panel != null)
            {
                panel.SelectTab(tab);
            }
        }

        // ── 装配辅助 ────────────────────────────────────────────────────────
        private void BindPanelEvents()
        {
            if (panel == null || panelEventsBound)
            {
                return;
            }

            panel.DeployRequested += DeployToBattle;
            panel.ReturnRequested += ReturnToMainMenu;
            panelEventsBound = true;
        }

        private void UnbindPanelEvents()
        {
            if (panel == null || !panelEventsBound)
            {
                return;
            }

            panel.DeployRequested -= DeployToBattle;
            panel.ReturnRequested -= ReturnToMainMenu;
            panelEventsBound = false;
        }

        private void OpenPanel()
        {
            if (panel == null)
            {
                return;
            }

            if (router == null)
            {
                router = new UIRouter();
            }

            router.Register(panel);
            panel.Open();
        }

        private int ResolveSlotIndex(ISaveService saveService)
        {
            if (slotIndexOverride >= 0)
            {
                return Mathf.Clamp(slotIndexOverride, 0, saveService.SlotCount - 1);
            }

            return Mathf.Clamp(RunSessionContext.ActiveSlotIndex, 0, saveService.SlotCount - 1);
        }

        private void EnsurePanel(Canvas canvas)
        {
            if (panel != null)
            {
                return;
            }

            // 构建器可能把面板预先摆好并设为未激活：这里连未激活对象一起找，找到就接管。
            panel = FindSceneComponent<HubRootPanelUI>(transform);
            if (panel != null)
            {
                if (!panel.gameObject.activeSelf)
                {
                    panel.gameObject.SetActive(true);
                }

                Canvas panelCanvas = panel.GetComponentInParent<Canvas>();
                if (panelCanvas != null)
                {
                    canvasTarget = panelCanvas;
                }

                return;
            }

            if (!autoCreateUI || canvas == null)
            {
                return;
            }

            GameObject panelObject = new GameObject("HubPanel", typeof(RectTransform));
            RectTransform panelRect = (RectTransform)panelObject.transform;
            panelRect.SetParent(canvas.transform, false);
            panelRect.anchorMin = Vector2.zero;
            panelRect.anchorMax = Vector2.one;
            panelRect.pivot = new Vector2(0.5f, 0.5f);
            panelRect.offsetMin = Vector2.zero;
            panelRect.offsetMax = Vector2.zero;
            panelRect.localScale = Vector3.one;

            panel = panelObject.AddComponent<HubRootPanelUI>();
        }

        private Canvas EnsureCanvas()
        {
            if (canvasTarget != null)
            {
                return canvasTarget;
            }

            // 优先接管场景里已启用的根画布；没有启用的就找未启用的根画布并启用；都没有才新建。
            Canvas[] canvases = FindObjectsOfType<Canvas>(true);
            Canvas inactiveFallback = null;
            for (int i = 0; i < canvases.Length; i++)
            {
                Canvas candidate = canvases[i];
                if (candidate == null || !candidate.gameObject.scene.IsValid() || !candidate.isRootCanvas)
                {
                    continue;
                }

                if (candidate.gameObject.activeInHierarchy)
                {
                    canvasTarget = candidate;
                    return canvasTarget;
                }

                if (inactiveFallback == null)
                {
                    inactiveFallback = candidate;
                }
            }

            if (inactiveFallback != null)
            {
                inactiveFallback.gameObject.SetActive(true);
                canvasTarget = inactiveFallback;
                return canvasTarget;
            }

            GameObject canvasObject = new GameObject(
                "HubCanvas",
                typeof(RectTransform),
                typeof(Canvas),
                typeof(CanvasScaler),
                typeof(GraphicRaycaster));

            Canvas canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 0;

            CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            canvasTarget = canvas;
            return canvasTarget;
        }

        private void EnsureEventSystem()
        {
            EventSystem existing = FindSceneComponent<EventSystem>(transform);
            if (existing != null)
            {
                if (!existing.gameObject.activeSelf)
                {
                    existing.gameObject.SetActive(true);
                }

                if (!existing.enabled)
                {
                    existing.enabled = true;
                }

                return;
            }

            GameObject eventObject = new GameObject("EventSystem", typeof(EventSystem));
#if ENABLE_INPUT_SYSTEM
            eventObject.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
#elif ENABLE_LEGACY_INPUT_MANAGER
            eventObject.AddComponent<StandaloneInputModule>();
#endif
        }

        /// <summary>
        /// 在控制器所在场景内查找组件（连未激活对象一起找）。主要用于接管构建器预先摆好的画布 / 面板 / EventSystem。
        /// 找不到同场景对象时退回到任意已加载场景中的可用对象。
        /// </summary>
        private T FindSceneComponent<T>(Transform requester) where T : Component
        {
            T[] candidates = FindObjectsOfType<T>(true);
            Scene ownScene = requester != null ? requester.gameObject.scene : gameObject.scene;
            T fallback = null;
            for (int i = 0; i < candidates.Length; i++)
            {
                T candidate = candidates[i];
                if (candidate == null || !candidate.gameObject.scene.IsValid())
                {
                    continue;
                }

                if (candidate.gameObject.scene == ownScene)
                {
                    return candidate;
                }

                if (fallback == null)
                {
                    fallback = candidate;
                }
            }

            return fallback;
        }

        private HubEconomyConfigSO ResolveEconomyConfig(HubEconomyConfigSO assigned)
        {
            if (assigned != null)
            {
                return assigned;
            }

            HubEconomyConfigSO loaded = Resources.Load<HubEconomyConfigSO>("Configs/HubEconomy_Default");
            if (loaded != null)
            {
                return loaded;
            }

#if UNITY_EDITOR
            loaded = UnityEditor.AssetDatabase.LoadAssetAtPath<HubEconomyConfigSO>(
                "Assets/ScriptableObjects/Configs/HubEconomy_Default.asset");
            if (loaded != null)
            {
                return loaded;
            }
#endif

            HubEconomyConfigSO fallback = ScriptableObject.CreateInstance<HubEconomyConfigSO>();
            fallback.EnsureDefaultUpgrades();
            return fallback;
        }

        private InventoryConfigSO ResolveInventoryConfig(InventoryConfigSO assigned)
        {
            if (assigned != null)
            {
                return assigned;
            }

            InventoryConfigSO loaded = Resources.Load<InventoryConfigSO>("Configs/InventoryConfig_Default");
            if (loaded != null)
            {
                return loaded;
            }

#if UNITY_EDITOR
            loaded = UnityEditor.AssetDatabase.LoadAssetAtPath<InventoryConfigSO>(
                "Assets/ScriptableObjects/Configs/InventoryConfig_Default.asset");
            if (loaded != null)
            {
                return loaded;
            }
#endif

            return ScriptableObject.CreateInstance<InventoryConfigSO>();
        }

        private T[] LoadDefinitions<T>(T[] assigned, string resourcesFolder, string editorFolder) where T : UnityEngine.Object
        {
            if (assigned != null && assigned.Length > 0)
            {
                return assigned;
            }

            T[] loaded = Resources.LoadAll<T>(resourcesFolder);
            if (loaded != null && loaded.Length > 0)
            {
                return loaded;
            }

#if UNITY_EDITOR
            string[] guids = UnityEditor.AssetDatabase.FindAssets("t:" + typeof(T).Name, new[] { editorFolder });
            if (guids != null && guids.Length > 0)
            {
                System.Collections.Generic.List<T> found = new System.Collections.Generic.List<T>(guids.Length);
                for (int i = 0; i < guids.Length; i++)
                {
                    string path = UnityEditor.AssetDatabase.GUIDToAssetPath(guids[i]);
                    T asset = UnityEditor.AssetDatabase.LoadAssetAtPath<T>(path);
                    if (asset != null)
                    {
                        found.Add(asset);
                    }
                }

                if (found.Count > 0)
                {
                    return found.ToArray();
                }
            }
#endif

            return Array.Empty<T>();
        }
    }
}
