#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Rouge.Battle.Combat;
using Rouge.Battle.Inventory;
using Rouge.Battle.Player;
using Rouge.Battle.Run;
using Rouge.Battle.Build;
using Rouge.Battle.UI;
using Rouge.Core.Data;
using Rouge.Hub;
using Rouge.Hub.Services;
using Rouge.Hub.UI;
using Rouge.Save;

namespace Rouge.Hub.EditorTools
{
    /// <summary>
    /// M4 Wave2 据点 PlayMode 探针。
    /// 由 HubPlayModeBootstrap 在 Play 模式启动时创建，脚本化跑完「据点场景/UI 结构 → 数据层行为 → 跨场景闭环」三段并写 B:/Unity/Hub_playtest.txt。
    /// </summary>
    public sealed class HubPlayModeProbe : MonoBehaviour
    {
        public const string ResultPath = "B:/Unity/Hub_playtest.txt";
        public const string TempSaveRoot = "B:/Unity/HubProbeSaves";

        private const string EconomyPath = "Assets/ScriptableObjects/Configs/HubEconomy_Default.asset";
        private const string InventoryConfigPath = "Assets/ScriptableObjects/Configs/InventoryConfig_Default.asset";
        private const string ItemsFolder = "Assets/ScriptableObjects/Items";
        private const string SkillsFolder = "Assets/ScriptableObjects/Skills";
        private const string HubSceneAssetPath = "Assets/Scenes/Hub.unity";
        private const string QSkillId = "skill_q_holyslash";
        private const string ESkillId = "skill_e_lightcut";
        private const string HealPotionId = "consumable_heal_potion";
        private const string GoldCoinId = "loot_gold_coin";

        private readonly StringBuilder _out = new StringBuilder();
        private readonly List<string> _failures = new List<string>();
        private int _pass;
        private int _fail;
        private int _skip;
        private bool _finished;

        private IEnumerator Start()
        {
            _out.AppendLine("== Rouge M4 Wave2 据点 PlayMode 探针 ==");
            _out.AppendLine("时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            _out.AppendLine("Unity: " + Application.unityVersion + " / 启动场景: " + SceneManager.GetActiveScene().name);
            _out.AppendLine("存档根: " + Application.persistentDataPath + "/RougeSaves（数据层测试另用 " + TempSaveRoot + "）");
            _out.AppendLine();

            yield return null;
            yield return null;

            Section("A. 据点场景与 UI 结构");
            yield return UiSection();

            Section("B. 数据层行为（临时存档根，独立隔离）");
            yield return DataSection();

            Section("C. 跨场景闭环（真实存档根）");
            yield return ClosedLoopSection();

            Finish();
        }

        // ---------------------------------------------------------------- A 段

        private IEnumerator UiSection()
        {
            string hubScenePath = Path.Combine(Directory.GetCurrentDirectory(), HubSceneAssetPath);
            FileInfo sceneFile = null;
            try { sceneFile = new FileInfo("B:/Unity/Rouge/Assets/Scenes/Hub.unity"); } catch (Exception) { }
            Check("A1.scene.file", sceneFile != null && sceneFile.Exists && sceneFile.Length > 10000,
                "Hub.unity " + (sceneFile != null && sceneFile.Exists ? (sceneFile.Length / 1024) + " KB" : "缺失（" + hubScenePath + "）"));

            string[] buildOrder = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            bool buildOk = buildOrder.Length >= 3
                && buildOrder[0].EndsWith("MainMenu.unity", StringComparison.Ordinal)
                && buildOrder[1].EndsWith("Hub.unity", StringComparison.Ordinal)
                && buildOrder[2].EndsWith("battle.unity", StringComparison.Ordinal);
            Check("A2.build.settings", buildOk, string.Join(" > ", buildOrder));

            HubSceneController hub = FindInScene<HubSceneController>();
            bool booted = hub != null && hub.IsBootstrapped && hub.DataService != null && string.IsNullOrEmpty(hub.LastBootError);
            Check("A3.controller.boot", booted,
                booted
                    ? ("槽 " + hub.SlotIndex + " 物资 " + hub.DataService.Supplies + " 佣兵 " + hub.DataService.Mercenaries.Count + " 物品定义 " + (hub.ContentCatalog != null ? hub.ContentCatalog.Items.Count : -1) + " 技能定义 " + (hub.ContentCatalog != null ? hub.ContentCatalog.Skills.Count : -1))
                    : ("未就绪 " + (hub != null ? hub.LastBootError : "找不到 HubSceneController")));

            if (hub == null)
            {
                Skip("A4-A14", "HubSceneController 缺失，UI 段无法继续");
                yield break;
            }

            Camera cam = Camera.main;
            Check("A4.camera", cam != null && cam.orthographic && Mathf.Approximately(cam.orthographicSize, 5.5f),
                cam != null ? ("正交=" + cam.orthographic + " size=" + cam.orthographicSize + " 背景=" + ColorUtility.ToHtmlStringRGBA(cam.backgroundColor)) : "无主相机");

            Canvas canvas = hub.Panel != null ? hub.Panel.GetComponentInParent<Canvas>() : null;
            CanvasScaler scaler = canvas != null ? canvas.GetComponent<CanvasScaler>() : null;
            Check("A5.canvas", canvas != null && canvas.renderMode == RenderMode.ScreenSpaceOverlay && scaler != null && scaler.uiScaleMode == CanvasScaler.ScaleMode.ScaleWithScreenSize && Mathf.Approximately(scaler.referenceResolution.x, 1920f) && Mathf.Approximately(scaler.referenceResolution.y, 1080f),
                canvas != null ? ("模式=" + canvas.renderMode + " 参考分辨率=" + (scaler != null ? scaler.referenceResolution.ToString() : "-")) : "无画布");

            EventSystem es = EventSystem.current != null ? EventSystem.current : FindInScene<EventSystem>();
            BaseInputModule[] mods = es != null ? es.GetComponents<BaseInputModule>() : new BaseInputModule[0];
            string moduleName = mods.Length > 0 ? mods[0].GetType().Name : "无";
            Check("A6.event.system", es != null && mods.Any(m => m != null && m.GetType().Name.Contains("InputSystemUIInputModule")), "输入模块=" + moduleName);

            string missingController = MissingFields(hub, new[]
            {
                "economyConfig", "inventoryConfig", "itemDefinitions", "skillDefinitions", "fontAsset", "canvasTarget", "panel"
            });
            int itemDefCount = ArrayLength(hub, "itemDefinitions");
            int skillDefCount = ArrayLength(hub, "skillDefinitions");
            string[] skillDefIds = SkillDefinitionIds(hub);
            string[] requiredSkillIds = { "skill_sword_heavyatk", "skill_holy_saintheal", "skill_e_lightcut", "skill_q_holyslash" };
            List<string> missingSkills = new List<string>();
            for (int i = 0; i < requiredSkillIds.Length; i++)
            {
                if (Array.IndexOf(skillDefIds, requiredSkillIds[i]) < 0) missingSkills.Add(requiredSkillIds[i]);
            }
            Check("A7.controller.refs", missingController.Length == 0 && itemDefCount == 6 && skillDefCount == 4 && missingSkills.Count == 0,
                (missingController.Length == 0 ? "引用齐全" : "未绑定: " + missingController)
                + "；物品定义=" + itemDefCount + " 技能定义=" + skillDefCount
                + "；技能=" + string.Join("、", skillDefIds)
                + (missingSkills.Count > 0 ? "；缺=" + string.Join("、", missingSkills) : string.Empty));

            HubRootPanelUI panel = hub.Panel;
            bool panelFontBound = MissingFields(panel, new[] { "fontAsset" }).Length == 0;
            Check("A8.panel.built", panel != null && panel.IsBuilt && panel.gameObject.activeInHierarchy && panelFontBound,
                panel != null ? ("已构建=" + panel.IsBuilt + " 激活=" + panel.gameObject.activeInHierarchy + " 字体绑定=" + panelFontBound) : "无 RootPanel");

            string missingPanel = MissingFields(panel, new[]
            {
                "backdrop", "frame", "pageRoot", "header", "tabRail", "toast", "confirmDialog",
                "warehousePage", "workshopPage", "mercenaryPage", "sanatoriumPage", "fontAsset"
            });
            Check("A8.panel.refs", panel != null && missingPanel.Length == 0, missingPanel.Length == 0 ? "12 个序列化引用全部绑定" : "未绑定: " + missingPanel);

            HubHeaderUI header = panel != null ? panel.Header : null;
            Check("A9.header", header != null && header.TopBar != null && header.Sidebar != null && header.DeployButton != null && header.ReturnButton != null
                && header.SuppliesText != null && header.SuppliesText.text.Contains("物资")
                && header.MercenaryNameText != null && !string.IsNullOrEmpty(header.MercenaryNameText.text)
                && header.DeployButton.gameObject.activeInHierarchy,
                header != null
                    ? ("顶栏标题=" + (header.TopBar != null ? "有" : "无") + " 侧栏=" + (header.Sidebar != null) + " 物资文本=" + (header.SuppliesText != null ? header.SuppliesText.text : "-") + " 佣兵=" + (header.MercenaryNameText != null ? header.MercenaryNameText.text : "-"))
                    : "无顶栏");

            bool confirmActivated = panel != null && panel.ConfirmDialog != null && panel.ConfirmDialog.gameObject.activeSelf;
            bool off = panel != null && !panel.IsConfirmOpen && !confirmActivated;
            Check("A10.confirm.hidden", off, off ? "确认层默认关闭" : ("IsConfirmOpen=" + (panel != null ? panel.IsConfirmOpen.ToString() : "-") + " active=" + confirmActivated));

            bool onConfirmCalled = false;
            bool offConfirmCalled = false;
            if (panel != null)
            {
                panel.ShowConfirm("探针确认", "据点探针校验确认层。", "确定", "取消", delegate { onConfirmCalled = true; }, null);
                bool opened = panel.IsConfirmOpen && panel.ConfirmDialog.gameObject.activeSelf
                    && panel.ConfirmDialog.CurrentTitle == "探针确认"
                    && panel.ConfirmDialog.CurrentBody != null && panel.ConfirmDialog.CurrentBody.Contains("确认层");
                if (opened) panel.ConfirmDialog.Confirm();
                Check("A10.confirm.enabled", opened && onConfirmCalled && !panel.IsConfirmOpen && !panel.ConfirmDialog.gameObject.activeSelf,
                    "打开=" + opened + " 回调=" + onConfirmCalled + " 关闭=" + !panel.IsConfirmOpen);

                panel.ShowConfirm("探针取消", "校验取消分支。", "确定", "取消", null, null);
                bool openedCancel = panel.IsConfirmOpen;
                if (openedCancel) panel.ConfirmDialog.Cancel();
                Check("A10.confirm.cancel", openedCancel && !panel.IsConfirmOpen && !offConfirmCalled,
                    "打开=" + openedCancel + " 取消后关闭=" + !panel.IsConfirmOpen);
            }
            else
            {
                Skip("A10.confirm.enabled / cancel", "无 RootPanel");
            }

            Button[] tabButtons = ReadTabButtons(panel != null ? panel.TabRail : null);
            Check("A11.tabs.count", tabButtons.Length == HubTabs.Count && tabButtons.All(b => b != null && b.onClick != null && b.gameObject.activeInHierarchy),
                "页签按钮 " + tabButtons.Length + "/" + HubTabs.Count);

            HubTabRailUI tabRail = panel != null ? panel.TabRail : null;
            string tabLabelDetail = string.Empty;
            bool tabLabelsOk = tabRail != null && HubTabs.Count == 4;
            for (int i = 0; i < HubTabs.Count; i++)
            {
                HubTab tab = (HubTab)i;
                TextMeshProUGUI label = tabRail != null ? tabRail.GetTabLabel(tab) : null;
                string expectedTitle = HubTabs.GetTitle(tab);
                bool labelOk = label != null && string.Equals(label.text, expectedTitle, StringComparison.Ordinal);
                if (!labelOk)
                {
                    tabLabelsOk = false;
                    tabLabelDetail += "[" + i + "]=" + (label != null ? label.text : "空") + "（应为 " + expectedTitle + "）;";
                }
            }
            Check("A11.tabs.labels", tabLabelsOk && tabLabelDetail.Length == 0,
                tabLabelsOk ? "页签文案=仓库与商店 / 工作台 / 佣兵管理 / 疗养院" : tabLabelDetail);
            Check("A11.tabs.enum",
                (int)HubTab.Warehouse == 0 && (int)HubTab.Workshop == 1 && (int)HubTab.Mercenaries == 2
                    && (int)HubTab.Sanatorium == 3 && HubTabs.Count == 4,
                "Warehouse=" + (int)HubTab.Warehouse + " Workshop=" + (int)HubTab.Workshop +
                " Mercenaries=" + (int)HubTab.Mercenaries + " Sanatorium=" + (int)HubTab.Sanatorium +
                " Count=" + HubTabs.Count);

            bool tabsWork = true;
            string tabDetail = string.Empty;
            for (int i = 0; i < tabButtons.Length; i++)
            {
                if (tabButtons[i] == null) { tabsWork = false; tabDetail += "[" + i + "]空;"; continue; }
                tabButtons[i].onClick.Invoke();
                yield return null;
                HubTab expected = (HubTab)i;
                bool ok = panel.ActiveTab == expected && tabButtons[i].interactable;
                if (!ok) { tabsWork = false; tabDetail += "[" + HubTabs.GetShortTitle(expected) + "]未切到;"; }
            }
            Check("A11.tabs.click", tabsWork, tabsWork ? "四个页签点击均生效" : tabDetail);
            if (panel != null) panel.SelectTab(HubTab.Warehouse);
            yield return null;

            bool pagesBuilt = true;
            string pageDetail = string.Empty;
            for (int i = 0; i < HubTabs.Count; i++)
            {
                HubTab tab = (HubTab)i;
                HubPageBase page = panel != null ? panel.GetPage(tab) : null;
                // 页面骨架在运行期构建：页面根下是 PageContent(state 私有序列化 contentRoot)，标题头与滚动区挂在 contentRoot 下。
                bool ok = page != null && page.IsBuilt && page.gameObject != null
                    && page.ContentRoot != null && page.ContentRoot.childCount >= 2
                    && page.TitleText != null && page.TitleText.text.Contains(HubTabs.GetTitle(tab));
                if (!ok)
                {
                    pagesBuilt = false;
                    pageDetail += "[" + HubTabs.GetShortTitle(tab) + "] page=" + (page != null) + " built=" + (page != null && page.IsBuilt)
                        + " contentRoot=" + (page != null && page.ContentRoot != null) + " contentChildren=" + (page != null && page.ContentRoot != null ? page.ContentRoot.childCount : -1)
                        + " title=" + (page != null && page.TitleText != null ? page.TitleText.text : "-") + ";";
                }
            }
            Check("A12.pages.built", pagesBuilt, pagesBuilt ? "四个页面均已构建且标题中文正确" : pageDetail);

            // A12.1 佣兵管理：左选右切 + 右栏详情（基础属性 / Q·E 技能装配 / 技能树占位）。
            if (panel != null) panel.SelectTab(HubTab.Mercenaries);
            yield return null;
            HubMercenaryPageUI mercenaryPage = panel != null ? panel.MercenaryPage : null;
            IReadOnlyList<SaveMercenary> roster = hub.DataService != null ? hub.DataService.Mercenaries : null;
            string selectedBefore = mercenaryPage != null ? mercenaryPage.SelectedMercenaryId : string.Empty;
            bool mercenaryStructure = mercenaryPage != null && mercenaryPage.IsBuilt && mercenaryPage.gameObject.activeInHierarchy
                && mercenaryPage.RosterColumn != null && mercenaryPage.DetailColumn != null
                && mercenaryPage.RosterContent != null && mercenaryPage.DetailContent != null
                && mercenaryPage.RosterColumn != mercenaryPage.DetailColumn
                && mercenaryPage.RosterContent.childCount >= 1 && mercenaryPage.DetailContent.childCount >= 1;
            string mercenaryText = mercenaryPage != null ? CollectText(mercenaryPage.DetailContent) : string.Empty;
            bool mercenarySections = mercenaryText.Contains(ConfigUITexts.Hub.MercenarySectionBase) && mercenaryText.Contains(ConfigUITexts.Hub.MercenarySectionSkills)
                && mercenaryText.Contains(ConfigUITexts.Hub.MercenaryKeyQ) && mercenaryText.Contains(ConfigUITexts.Hub.MercenaryKeyE)
                && mercenaryText.Contains(ConfigUITexts.Hub.MercenarySkilltreeHint)
                && mercenaryText.Contains(ConfigUITexts.Hub.MercenarySectionHistory);
            Check("A12.mercenary.detail",
                mercenaryStructure && mercenarySections && !string.IsNullOrEmpty(selectedBefore),
                "选中=" + (selectedBefore.Length > 0 ? selectedBefore : "无")
                + " 左栏子节点=" + (mercenaryPage != null && mercenaryPage.RosterContent != null ? mercenaryPage.RosterContent.childCount : -1)
                + " 右栏子节点=" + (mercenaryPage != null && mercenaryPage.DetailContent != null ? mercenaryPage.DetailContent.childCount : -1)
                + " 基础属性=" + mercenaryText.Contains("基础属性")
                + " Q/E=" + (mercenaryText.Contains("Q 键") && mercenaryText.Contains("E 键"))
                + " 真树进度=" + mercenaryText.Contains("技能树进度"));

            // A12.skillTree（M5 Wave 2）：4 技能池 + 技能树节点映射 + 右栏真树进度（只读，不写存档）。
            bool skillPoolOk = false;
            bool skillNamesOk = false;
            bool skillNodeMetaOk = false;
            bool treeProgressOk = false;
            string skillTreeDetail = hub.DataService == null ? "无 HubDataService" : "无选中佣兵";
            if (hub.DataService != null && mercenaryPage != null && !string.IsNullOrEmpty(mercenaryPage.SelectedMercenaryId))
            {
                string mercenaryId = mercenaryPage.SelectedMercenaryId;
                IReadOnlyList<string> pool = hub.DataService.AvailableSkillIds;
                string[] expectSkills = { "skill_sword_heavyatk", "skill_holy_saintheal", "skill_e_lightcut", "skill_q_holyslash" };
                skillPoolOk = pool != null;
                for (int i = 0; skillPoolOk && i < expectSkills.Length; i++) skillPoolOk = pool.Contains(expectSkills[i]);

                skillNamesOk = mercenaryText.Contains("破阵重斩") && mercenaryText.Contains("圣疗术")
                    && mercenaryText.Contains("光切") && mercenaryText.Contains("圣光斩");

                skillNodeMetaOk = HubDataService.IsSkillTreeGated("skill_sword_heavyatk")
                    && HubDataService.GetSkillTreeNodeId("skill_sword_heavyatk") == "u10"
                    && HubDataService.IsSkillTreeGated("skill_holy_saintheal")
                    && HubDataService.GetSkillTreeNodeId("skill_holy_saintheal") == "u21"
                    && HubDataService.IsSkillTreeGated("skill_e_lightcut")
                    && HubDataService.GetSkillTreeNodeId("skill_e_lightcut") == "u9"
                    && HubDataService.IsSkillTreeGated("skill_q_holyslash")
                    && HubDataService.GetSkillTreeNodeId("skill_q_holyslash") == "u23"
                    && HubDataService.IsSkillTreeGated("mining_chop") == false;

                IReadOnlyList<string> unlockedNodes = hub.DataService.GetUnlockedSkillNodeIds(mercenaryId);
                bool rootUnlocked = unlockedNodes != null && unlockedNodes.Count >= 1 && unlockedNodes.Contains(SkillTreeCatalog.RootNodeId);
                bool treeTextOk = mercenaryText.Contains(ConfigUITexts.Hub.MercenarySkilltreeProgress.Split('（')[0]) && mercenaryText.Contains(ConfigUITexts.Hub.MercenaryAttrPoints)
                    && mercenaryText.Contains(ConfigUITexts.Hub.MercenaryAttrKillExp) && mercenaryText.Contains(ConfigUITexts.Hub.MercenaryAttrCore);
                treeProgressOk = rootUnlocked && treeTextOk;
                skillTreeDetail = "技能池=" + (pool != null ? pool.Count : -1)
                    + " 四技能齐=" + skillPoolOk
                    + " 技能名=" + skillNamesOk
                    + " 节点映射=" + skillNodeMetaOk
                    + " 已解锁节点=" + (unlockedNodes != null ? string.Join("、", unlockedNodes) : "-")
                    + " 真树文案=" + treeTextOk;
            }
            Check("A12.skillTree", skillPoolOk && skillNamesOk && skillNodeMetaOk && treeProgressOk, skillTreeDetail);

            // M4 Wave2 回归防线：强制刷新布局后，名册「Name」文本必须真实生成且行高未被压缩到 26px。
            int rosterNameCount;
            string rosterNameDetail;
            bool rosterNamesVisible = CheckNameCellsVisible(
                mercenaryPage != null ? mercenaryPage.RosterContent : null, out rosterNameCount, out rosterNameDetail);
            Check("A12.mercenary.rosterVisible", rosterNamesVisible,
                "姓名格=" + rosterNameCount + (rosterNameDetail.Length > 0 ? "；" + rosterNameDetail : "；全部完整显示且行高>=1.45×字号"));

            bool mercenarySwitchOk = true;
            string mercenarySwitchDetail = "名册不足 2 人，跳过左选右切";
            if (roster != null && roster.Count >= 2 && mercenaryPage != null && mercenaryPage.RosterContent != null)
            {
                Transform firstRow = mercenaryPage.RosterContent.Find("RosterRow_0");
                Transform secondRow = mercenaryPage.RosterContent.Find("RosterRow_1");
                Button firstButton = firstRow != null ? firstRow.GetComponent<Button>() : null;
                Button secondButton = secondRow != null ? secondRow.GetComponent<Button>() : null;
                if (firstButton == null || secondButton == null)
                {
                    mercenarySwitchOk = false;
                    mercenarySwitchDetail = "找不到 RosterRow_0 / RosterRow_1 的整行按钮";
                }
                else
                {
                    firstButton.onClick.Invoke();
                    yield return null;
                    if (mercenaryPage.SelectedMercenaryId == selectedBefore)
                    {
                        secondButton.onClick.Invoke();
                        yield return null;
                    }

                    mercenarySwitchOk = mercenaryPage.SelectedMercenaryId != selectedBefore
                        && mercenaryPage.DetailContent != null && mercenaryPage.DetailContent.childCount >= 1;
                    mercenarySwitchDetail = "左选 " + selectedBefore + " → " + mercenaryPage.SelectedMercenaryId;
                }
            }
            Check("A12.mercenary.switch", mercenarySwitchOk, mercenarySwitchDetail);

            // A12.2 疗养院：独立页签（不并入佣兵页）+ 规则摘要 + 「送往疗养」二次确认（取消不扣物资）。
            HubEconomyConfigSO economy = hub.DataService != null ? hub.DataService.Economy : null;
            int sanatoriumCost = economy != null ? economy.SanatoriumCost : 0;
            TopUp(hub.DataService, Mathf.Max(0, sanatoriumCost + 10));
            if (panel != null) panel.SelectTab(HubTab.Sanatorium);
            if (panel != null) panel.RequestRefresh();
            yield return null;
            HubSanatoriumPageUI sanatoriumPage = panel != null ? panel.SanatoriumPage : null;
            string sanatoriumText = sanatoriumPage != null ? CollectText(sanatoriumPage.ContentRoot) : string.Empty;
            bool sanatoriumStructure = sanatoriumPage != null && sanatoriumPage.IsBuilt && sanatoriumPage.gameObject.activeInHierarchy
                && sanatoriumPage.TitleText != null && string.Equals(sanatoriumPage.TitleText.text, HubTabs.GetTitle(HubTab.Sanatorium), StringComparison.Ordinal)
                && sanatoriumPage.SubtitleText != null && sanatoriumPage.SubtitleText.text.Contains(ConfigUITexts.Hub.SanatoriumSubtitle.Split('·')[2].Split(' ')[0])
                && sanatoriumText.Contains(ConfigUITexts.Hub.SanatoriumRules.Split('：')[0]) && sanatoriumText.Contains(ConfigUITexts.Hub.SanatoriumSectionRecovering.Split('（')[0])
                && sanatoriumText.Contains(ConfigUITexts.Hub.SanatoriumSend.Split(' ')[0]);
            Check("A12.sanatorium.page", sanatoriumStructure,
                "独立页=" + (sanatoriumPage != null) + " 激活=" + (sanatoriumPage != null && sanatoriumPage.gameObject.activeInHierarchy)
                + " 标题=" + (sanatoriumPage != null && sanatoriumPage.TitleText != null ? sanatoriumPage.TitleText.text : "-")
                + " 副标题=" + (sanatoriumPage != null && sanatoriumPage.SubtitleText != null ? sanatoriumPage.SubtitleText.text : "-")
                + " 规则=" + sanatoriumText.Contains(ConfigUITexts.Hub.SanatoriumRules.Split('：')[0]) + " 分组=" + sanatoriumText.Contains(ConfigUITexts.Hub.SanatoriumSectionRecovering.Split('（')[0])
                + " 送往按钮=" + sanatoriumText.Contains(ConfigUITexts.Hub.SanatoriumSend.Split(' ')[0]));

            // M4 Wave2 回归防线：疗养院每一行的佣兵姓名文本必须真实生成且行高正常。
            int sanatoriumNameCount;
            string sanatoriumNameDetail;
            bool sanatoriumNamesVisible = CheckNameCellsVisible(
                sanatoriumPage != null ? sanatoriumPage.ContentRoot : null, out sanatoriumNameCount, out sanatoriumNameDetail);
            Check("A12.sanatorium.rosterVisible", sanatoriumNamesVisible,
                "姓名格=" + sanatoriumNameCount + (sanatoriumNameDetail.Length > 0 ? "；" + sanatoriumNameDetail : "；全部完整显示且行高>=1.45×字号"));

            Button sendButton = FindButtonByText(sanatoriumPage != null ? sanatoriumPage.ContentRoot : null, "送往疗养");
            string sanatoriumOperationDetail = "没有可点击的「送往疗养」按钮（名册可能没有《可用》佣兵）";
            bool sanatoriumOperationOk = sendButton != null;
            if (sendButton != null)
            {
                int suppliesBefore = hub.DataService.Supplies;
                string candidateId = FindFirstAvailableId(hub.DataService);
                sendButton.onClick.Invoke();
                yield return null;
                bool confirmOpened = panel.IsConfirmOpen && panel.ConfirmDialog != null
                    && panel.ConfirmDialog.CurrentTitle == ConfigUITexts.Hub.SanatoriumConfirmTitle;
                string confirmTitle = panel.ConfirmDialog != null ? panel.ConfirmDialog.CurrentTitle : "-";
                if (confirmOpened) panel.ConfirmDialog.Cancel();
                yield return null;
                SaveMercenary candidate = hub.DataService.GetMercenary(candidateId);
                bool unchanged = hub.DataService.Supplies == suppliesBefore
                    && candidate != null && candidate.status == MercenaryStatus.Available;
                sanatoriumOperationOk = confirmOpened && !panel.IsConfirmOpen && unchanged
                    && panel.ActiveTab == HubTab.Sanatorium;
                sanatoriumOperationDetail = "确认弹窗=" + confirmOpened + " 标题=" + confirmTitle
                    + " 取消后关闭=" + !panel.IsConfirmOpen
                    + " 物资=" + suppliesBefore + "→" + hub.DataService.Supplies
                    + " 佣兵状态=" + (candidate != null ? candidate.status.ToString() : "无");
            }
            Check("A12.sanatorium.confirmCancel", sanatoriumOperationOk, sanatoriumOperationDetail);

            // A12.3 工作台：占位强化统一写「占位符」，不得残留「敬请期待 / 占位项」。
            if (panel != null) panel.SelectTab(HubTab.Workshop);
            yield return null;
            HubWorkshopPageUI workshopPage = panel != null ? panel.WorkshopPage : null;
            string workshopText = workshopPage != null ? CollectText(workshopPage.ContentRoot) : string.Empty;
            bool workshopOk = workshopPage != null && workshopPage.IsBuilt && workshopPage.gameObject.activeInHierarchy
                && workshopText.Contains(ConfigUITexts.Hub.WorkshopPlaceholder)
                && !workshopText.Contains("敬请期待") && !workshopText.Contains("占位项");
            Check("A12.workshop.placeholder", workshopOk,
                "激活=" + (workshopPage != null && workshopPage.gameObject.activeInHierarchy)
                + " 占位符=" + workshopText.Contains(ConfigUITexts.Hub.WorkshopPlaceholder)
                + " 敬请期待=" + workshopText.Contains("敬请期待")
                + " 占位项=" + workshopText.Contains("占位项"));

            if (panel != null) panel.SelectTab(HubTab.Warehouse);
            yield return null;

            bool toastShown = false;
            bool toastHidden = false;
            if (panel != null)
            {
                panel.ShowToast("据点探针提示", false);
                toastShown = panel.Toast != null && panel.Toast.IsVisible && panel.Toast.CurrentMessage != null && panel.Toast.CurrentMessage.Contains("据点探针提示");
                yield return new WaitForSecondsRealtime(3.4f);
                toastHidden = panel.Toast != null && !panel.Toast.IsVisible;
            }
            Check("A13.toast", toastShown && toastHidden, "显示=" + toastShown + " 3.4s 后隐藏=" + toastHidden);

            TextMeshProUGUI[] texts = panel != null ? panel.GetComponentsInChildren<TextMeshProUGUI>(true) : new TextMeshProUGUI[0];
            int nullFonts = texts.Count(t => t != null && t.font == null);
            string fontNames = string.Join(",", texts.Where(t => t != null && t.font != null).Select(t => t.font.name).Distinct().ToArray());
            Check("A14.font", texts.Length >= 40 && nullFonts == 0 && !fontNames.Contains("LiberationSans"),
                "文本 " + texts.Length + " 个，缺字体 " + nullFonts + "，字体集合=" + fontNames);

            HashSet<string> names = new HashSet<string>();
            if (panel != null) CollectNames(panel.transform, names);
            string[] expectedNames =
            {
                "遮罩", "窗体", "顶栏", "页面区域", "页签栏", "提示层", "确认层",
                "仓库与商店页", "工作台页", "佣兵管理页", "疗养院页",
                "顶栏横条", "侧栏", "据点标题", "存档槽", "物资", "欠债",
                "下潜出击按钮", "返回主菜单按钮", "佣兵姓名", "生存值", "技能列表", "侧栏提示", "事件横幅"
            };
            string[] missingNames = expectedNames.Where(n => !names.Contains(n)).ToArray();
            string[] legacyNames = { "佣兵与疗养院页", "技能装配页" };
            string[] remainingLegacy = legacyNames.Where(n => names.Contains(n)).ToArray();
            Check("A15.names", missingNames.Length == 0 && remainingLegacy.Length == 0,
                missingNames.Length == 0 && remainingLegacy.Length == 0
                    ? ("中文命名节点 " + names.Count + " 个，无旧页签节点")
                    : ("缺: " + string.Join(",", missingNames) + "；旧节点残留: " + string.Join(",", remainingLegacy)));

            // 只检查构建期写进场景的序列化节点（运行期由 autoBuildUI 兜底生成的内部节点如按钮文字「Label」不计入）。
            List<Transform> scopes = new List<Transform>();
            if (panel != null)
            {
                scopes.Add(panel.transform);
                string[] containerNames = { "窗体", "顶栏", "顶栏横条", "侧栏", "页面区域" };
                for (int i = 0; i < containerNames.Length; i++)
                {
                    Transform container = FindChildByName(panel.transform, containerNames[i]);
                    if (container != null) scopes.Add(container);
                }
            }
            int scannedChildren = 0;
            List<string> asciiLeaks = new List<string>();
            for (int i = 0; i < scopes.Count; i++)
            {
                Transform scope = scopes[i];
                for (int c = 0; c < scope.childCount; c++)
                {
                    string childName = scope.GetChild(c).name;
                    scannedChildren++;
                    if (!ContainsCjk(childName)) asciiLeaks.Add(scope.name + "/" + childName);
                }
            }
            Check("A16.names.noAscii", scopes.Count >= 6 && scannedChildren >= 25 && asciiLeaks.Count == 0,
                asciiLeaks.Count == 0 ? ("构建期序列化节点 " + scannedChildren + " 个全部中文命名") : ("英文残留: " + string.Join(",", asciiLeaks.ToArray())));
        }

        // ---------------------------------------------------------------- B 段

        private IEnumerator DataSection()
        {
            try { if (Directory.Exists(TempSaveRoot)) Directory.Delete(TempSaveRoot, true); }
            catch (Exception e) { Note("B0.temp.clean", e.Message); }

            HubEconomyConfigSO econ = AssetDatabase.LoadAssetAtPath<HubEconomyConfigSO>(EconomyPath);
            InventoryConfigSO inv = AssetDatabase.LoadAssetAtPath<InventoryConfigSO>(InventoryConfigPath);
            ItemDefinitionSO[] items = LoadAll<ItemDefinitionSO>(ItemsFolder);
            SkillDefinitionSO[] skills = LoadAll<SkillDefinitionSO>(SkillsFolder);
            Dictionary<string, ItemDefinitionSO> map = new Dictionary<string, ItemDefinitionSO>();
            for (int i = 0; i < items.Length; i++)
            {
                if (items[i] != null && !string.IsNullOrEmpty(items[i].id)) map[items[i].id] = items[i];
            }
            List<string> skillIds = new List<string>();
            for (int i = 0; i < skills.Length; i++)
            {
                if (skills[i] != null && !string.IsNullOrEmpty(skills[i].id)) skillIds.Add(skills[i].id);
            }
            Check("B1.assets", econ != null && inv != null && map.Count >= 6 && skillIds.Count >= 4
                && skillIds.Contains("skill_sword_heavyatk") && skillIds.Contains("skill_holy_saintheal"),
                "经济配置=" + (econ != null) + " 库存配置=" + (inv != null) + " 物品=" + map.Count + " 技能=" + skillIds.Count
                + "（" + string.Join("、", skillIds) + "）");
            if (econ == null || inv == null)
            {
                Skip("B2-B18", "配置资产缺失");
                yield break;
            }

            SaveService save = new SaveService(TempSaveRoot);
            HubDataService ds = new HubDataService(save, econ, delegate (string key) { return Lookup(map, key); }, inv, skillIds, 20251202);

            HubOperationResult load = ds.LoadSlot(0);
            HubOperationResult seed = ds.EnsureSeeded();
            SaveMercenary joanna = ds.GetMercenary(SaveConstants.DefaultStarterMercenaryId);
            // task-122：新档 Q/E 默认空槽（不再预装圣光斩 / 光切），解锁链恢复意义。
            Check("B2.seed", load.Success && seed.Success && ds.Supplies == econ.InitialSupplies && ds.Mercenaries.Count == 1
                && joanna != null && joanna.name == "乔安娜" && joanna.level == 1 && joanna.status == MercenaryStatus.Available
                && joanna.equippedQSkillId == string.Empty && joanna.equippedESkillId == string.Empty
                && ds.Hub != null && ds.Hub.debtAmount == 0 && ds.Hub.isSeeded && ds.ActiveMercenaryId == SaveConstants.DefaultStarterMercenaryId,
                "物资=" + ds.Supplies + "(期望 " + econ.InitialSupplies + ") 佣兵=" + ds.Mercenaries.Count + " 身份=" + (joanna != null ? joanna.name + "/" + joanna.id : "-")
                + " Q/E=" + (joanna != null ? (string.IsNullOrEmpty(joanna.equippedQSkillId) ? "空" : joanna.equippedQSkillId) + "/" + (string.IsNullOrEmpty(joanna.equippedESkillId) ? "空" : joanna.equippedESkillId) : "-"));

            HubOperationResult seed2 = ds.EnsureSeeded();
            ds.Save();
            SaveService saveReload = new SaveService(TempSaveRoot);
            HubDataService dsReload = new HubDataService(saveReload, econ, delegate (string key) { return Lookup(map, key); }, inv, skillIds, 20251202);
            HubOperationResult loadReload = dsReload.LoadSlot(0);
            Check("B3.seed.idempotent", seed2.Success && loadReload.Success && dsReload.Supplies == econ.InitialSupplies && dsReload.Mercenaries.Count == 1 && dsReload.Hub != null && dsReload.Hub.isSeeded,
                "二次播种后 物资=" + dsReload.Supplies + " 佣兵=" + dsReload.Mercenaries.Count);

            ds.Hub.warehouseItems.Add(SaveItemStack.Create(GoldCoinId, 5, -1, ItemPlacement.Backpack));
            ds.Save();
            int unitPrice = ds.GetSellUnitPrice(GoldCoinId);
            int expectedUnit = Mathf.RoundToInt(100 * econ.SellPriceRatio);
            int before = ds.Supplies;
            HubSellResult sellOne = ds.SellItem(0, 1);
            Check("B4.sell.single", sellOne.Success && unitPrice == expectedUnit && ds.Supplies == before + unitPrice
                && ds.WarehouseItems.Count == 1 && ds.WarehouseItems[0].count == 4 && sellOne.TotalRevenue == unitPrice && sellOne.DebtRepaid == 0,
                "单价=" + unitPrice + "(期望 " + expectedUnit + ") 物资 " + before + "→" + ds.Supplies);

            before = ds.Supplies;
            int expectedTotal = unitPrice * 4;
            HubSellResult sellAll = ds.SellAll();
            Check("B5.sell.all", sellAll.Success && sellAll.TotalRevenue == expectedTotal && sellAll.DebtRepaid == 0 && sellAll.SuppliesGained == expectedTotal
                && ds.Supplies == before + expectedTotal && ds.WarehouseItems.Count == 0,
                "收益=" + sellAll.TotalRevenue + " 入账=" + sellAll.SuppliesGained + " 物资 " + before + "→" + ds.Supplies);

            TopUp(ds, 600);
            ds.ClearPreRunLoadout();
            HubPurchaseResult buyCarry = ds.PurchaseItem(HealPotionId, 2);
            Check("B6.buy.carry", buyCarry.Success && buyCarry.Destination == HubPurchaseDestination.CarrySlot && buyCarry.AddedToCarry == 2
                && buyCarry.AddedToBackpack == 0 && buyCarry.UnitPrice == 50 && buyCarry.TotalPrice == 100 && ds.PreRunLoadoutItems.Count == 1,
                "单价=" + buyCarry.UnitPrice + " 总价=" + buyCarry.TotalPrice + " 随身=" + buyCarry.AddedToCarry + " 主背包=" + buyCarry.AddedToBackpack);

            before = ds.Supplies;
            HubPurchaseResult buyConfirm = ds.PurchaseItem(HealPotionId, 2);
            Check("B7.buy.needsConfirm", !buyConfirm.Success && buyConfirm.NeedsConfirmation && buyConfirm.Error == HubError.NeedsConfirmation
                && ds.Supplies == before && ds.PreRunLoadoutItems.Count == 1,
                "NeedsConfirmation=" + buyConfirm.NeedsConfirmation + " 报价=" + buyConfirm.TotalPrice + " 物资未变=" + (ds.Supplies == before));

            HubPurchaseResult buyOverflow = ds.PurchaseItem(HealPotionId, 2, true);
            Check("B7.buy.overflow", buyOverflow.Success && buyOverflow.AddedToCarry == 1 && buyOverflow.AddedToBackpack == 1
                && ds.PreRunLoadoutItems.Count == 2 && ds.Supplies == before - buyOverflow.TotalPrice,
                "随身=" + buyOverflow.AddedToCarry + " 主背包=" + buyOverflow.AddedToBackpack + " 花费=" + buyOverflow.TotalPrice);

            int backpackIndex = FindLoadoutIndex(ds, ItemPlacement.Backpack);
            before = ds.Supplies;
            HubOperationResult refund = ds.ReturnPreRunItem(backpackIndex, 0);
            Check("B8.return.refund", refund.Success && ds.Supplies == before + 50 && ds.PreRunLoadoutItems.Count == 1,
                "退还=" + (ds.Supplies - before) + " 剩余载荷=" + ds.PreRunLoadoutItems.Count);
            HubOperationResult clear = ds.ClearPreRunLoadout();
            Check("B8.loadout.clear", clear.Success && ds.PreRunLoadoutItems.Count == 0, "清空后=" + ds.PreRunLoadoutItems.Count);

            IReadOnlyList<HubWorkshopUpgradeView> views = ds.GetWorkshopUpgrades();
            HubWorkshopUpgradeView maxHpView = FindUpgrade(views, HubEconomyConfigSO.UpgradeMaxHp);
            HubWorkshopUpgradeView bagView = FindUpgrade(views, HubEconomyConfigSO.UpgradeBagExpansion);
            Check("B9.workshop.views", views != null && views.Count == 4 && maxHpView != null && bagView != null
                && bagView.isDisabled && !string.IsNullOrEmpty(bagView.disabledReason) && maxHpView.maxLevel == 5,
                "条目=" + (views != null ? views.Count : -1) + " 背包扩容置灰=" + (bagView != null && bagView.isDisabled) + " 理由=" + (bagView != null ? bagView.disabledReason : "-"));

            TopUp(ds, 600);
            int levelBefore = maxHpView != null ? maxHpView.level : 0;
            int cost = maxHpView != null ? maxHpView.nextCost : -1;
            before = ds.Supplies;
            HubOperationResult upgrade = ds.PurchaseWorkshopUpgrade(HubEconomyConfigSO.UpgradeMaxHp);
            Check("B9.upgrade.maxHp", upgrade.Success && ds.Supplies == before - cost && ds.WorkshopMaxHpBonus == (maxHpView != null ? maxHpView.valuePerLevel * (levelBefore + 1) : 10),
                "等级 " + levelBefore + "→" + (levelBefore + 1) + " 花费=" + (before - ds.Supplies) + " 加成=" + ds.WorkshopMaxHpBonus);

            before = ds.Supplies;
            HubOperationResult placeholder = ds.PurchaseWorkshopUpgrade(HubEconomyConfigSO.UpgradeBagExpansion);
            Check("B9.upgrade.placeholder", !placeholder.Success && placeholder.Error == HubError.PlaceholderDisabled && ds.Supplies == before,
                "错误=" + placeholder.Error + " 提示=" + placeholder.Message);

            ds.Hub.supplies = 0;
            ds.Save();
            HubOperationResult poor = ds.PurchaseWorkshopUpgrade(HubEconomyConfigSO.UpgradeMaxHp);
            Check("B9.upgrade.poor", !poor.Success && poor.Error == HubError.InsufficientSupplies, "错误=" + poor.Error);

            TopUp(ds, 300);
            int mercCountBefore = ds.Mercenaries.Count;
            before = ds.Supplies;
            HubRecruitResult recruit = ds.RecruitMercenary();
            SaveMercenary newMerc = !string.IsNullOrEmpty(recruit.MercenaryId) ? ds.GetMercenary(recruit.MercenaryId) : null;
            Check("B10.recruit", recruit.Success && recruit.Cost == econ.RecruitCost && ds.Supplies == before - econ.RecruitCost
                && ds.Mercenaries.Count == mercCountBefore + 1 && newMerc != null && ContainsCjk(newMerc.name) && newMerc.status == MercenaryStatus.Available && !recruit.IsDebtEmergency,
                "新兵=" + (newMerc != null ? newMerc.name + "/" + newMerc.id : "-") + " 花费=" + (before - ds.Supplies));

            if (newMerc != null)
            {
                newMerc.status = MercenaryStatus.Recovering;
                HubOperationResult guard = ds.SetActiveMercenary(newMerc.id);
                Check("B11.active.guard", !guard.Success && guard.Error == HubError.InvalidMercenaryStatus, "错误=" + guard.Error);
                newMerc.status = MercenaryStatus.Available;
                HubOperationResult setActive = ds.SetActiveMercenary(newMerc.id);
                Check("B11.active.set", setActive.Success && ds.ActiveMercenaryId == newMerc.id, "出战=" + ds.ActiveMercenaryId);
                ds.SetActiveMercenary(joanna != null ? joanna.id : newMerc.id);
            }

            if (newMerc != null && joanna != null)
            {
                newMerc.sanity = 50;
                newMerc.corruption = 50;
                newMerc.permanentCorruptionFloor = 15;
                newMerc.status = MercenaryStatus.Available;
                before = ds.Supplies;
                int expectedSanity = Mathf.Min(100, 50 + econ.SanatoriumSanityGain);
                int expectedCorruption = Mathf.Max(newMerc.permanentCorruptionFloor, 50 - econ.SanatoriumCorruptionReduce);
                HubOperationResult sanatorium = ds.SendToSanatorium(newMerc.id);
                Check("B12.sanatorium", sanatorium.Success && ds.Supplies == before - econ.SanatoriumCost
                    && newMerc.status == MercenaryStatus.Recovering && newMerc.recoveryRunsRemaining == econ.SanatoriumDurationRuns
                    && newMerc.sanity == expectedSanity && newMerc.corruption == expectedCorruption && ds.ActiveMercenaryId != newMerc.id,
                    "花费=" + (before - ds.Supplies) + " 剩余局数=" + newMerc.recoveryRunsRemaining + " 理智=" + newMerc.sanity + "(期望" + expectedSanity + ") 腐化=" + newMerc.corruption + "(期望" + expectedCorruption + ")");
            }
            else
            {
                Skip("B12.sanatorium", "缺少可用佣兵");
            }

            HubDeployResult deploy = ds.PrepareDeployment(0);
            Check("B13.deploy.payload", deploy.Success && deploy.SlotIndex == 0 && deploy.MercenaryId == ds.ActiveMercenaryId
                && deploy.QSkillId == (ds.GetMercenary(ds.ActiveMercenaryId) != null ? ds.GetMercenary(ds.ActiveMercenaryId).equippedQSkillId : "-")
                && deploy.WorkshopMaxHpBonus == ds.WorkshopMaxHpBonus
                && RunSessionContext.ActiveSlotIndex == 0 && RunSessionContext.ActiveMercenaryId == ds.ActiveMercenaryId && RunSessionContext.HasPreRunPayload,
                "出战=" + deploy.MercenaryId + " Q=" + deploy.QSkillId + " E=" + deploy.ESkillId + " 加成=" + deploy.WorkshopMaxHpBonus);

            TopUp(ds, 300);
            HubRecruitResult recruit2 = ds.RecruitMercenary();
            SaveMercenary dismissMerc = !string.IsNullOrEmpty(recruit2.MercenaryId) ? ds.GetMercenary(recruit2.MercenaryId) : null;
            if (dismissMerc != null)
            {
                mercCountBefore = ds.Mercenaries.Count;
                before = ds.Supplies;
                HubOperationResult dismiss = ds.DismissMercenary(dismissMerc.id);
                Check("B14.dismiss", dismiss.Success && ds.Mercenaries.Count == mercCountBefore - 1 && ds.Supplies == before,
                    "解雇=" + dismissMerc.name + " 无退费=" + (ds.Supplies == before));
            }
            else
            {
                Skip("B14.dismiss", "招募失败");
            }

            if (joanna != null)
            {
                HubOperationResult purgeGuard = ds.PurgeMercenary(joanna.id);
                Check("B15.purge.guard", !purgeGuard.Success && purgeGuard.Error == HubError.InvalidMercenaryStatus, "错误=" + purgeGuard.Error);
                joanna.status = MercenaryStatus.Insane;
                HubOperationResult purge = ds.PurgeMercenary(joanna.id);
                Check("B15.purge", purge.Success && ds.GetMercenary(joanna.id) == null, "除名后查询=" + (ds.GetMercenary(joanna.id) == null ? "已移除" : "仍在"));
            }

            for (int i = 0; i < ds.Mercenaries.Count; i++)
            {
                ds.Mercenaries[i].status = MercenaryStatus.Recovering;
                ds.Mercenaries[i].recoveryRunsRemaining = 2;
            }
            ds.Hub.supplies = 0;
            ds.Hub.warehouseItems.Clear();
            ds.Save();
            HubRecruitResult debt = ds.EnsureDebtEmergencyRecruit();
            SaveMercenary debtMerc = !string.IsNullOrEmpty(debt.MercenaryId) ? ds.GetMercenary(debt.MercenaryId) : null;
            Check("B16.debt.emergency", debt.Success && debt.IsDebtEmergency && debt.Cost == 0 && debtMerc != null
                && ds.Hub.debtAmount == econ.RecruitCost && ds.HasDebt
                && ds.ActiveMercenaryId == (debtMerc != null ? debtMerc.id : "-"),
                "应急新兵=" + (debtMerc != null ? debtMerc.name : "-")
                + " 玩家欠债=" + ds.Hub.debtAmount + "(期望 " + econ.RecruitCost + ") HasDebt=" + ds.HasDebt);

            ds.Hub.warehouseItems.Add(SaveItemStack.Create(GoldCoinId, 5, -1, ItemPlacement.Backpack));
            ds.Save();
            before = ds.Supplies;
            int oldDebt = ds.Hub.debtAmount;
            HubSellResult repay = ds.SellAll();
            int revenue = unitPrice * 5;
            int expectedRepay = Mathf.Min(Mathf.FloorToInt(revenue * econ.DebtRepayRatio), oldDebt);
            Check("B17.liquidate.repayDebt", repay.Success && repay.TotalRevenue == revenue && repay.DebtRepaid == expectedRepay
                && repay.SuppliesGained == revenue - expectedRepay && ds.Supplies == before + revenue - expectedRepay
                && ds.Hub.debtAmount == oldDebt - expectedRepay,
                "变现=" + repay.TotalRevenue + " 还债=" + repay.DebtRepaid + "(期望 " + expectedRepay + ")"
                + " 剩余欠债=" + ds.Hub.debtAmount + "(期望 " + (oldDebt - expectedRepay) + ")"
                + " 入账=" + repay.SuppliesGained + " 物资=" + ds.Supplies);

            ds.Save();
            SaveService saveFinal = new SaveService(TempSaveRoot);
            HubDataService dsFinal = new HubDataService(saveFinal, econ, delegate (string key) { return Lookup(map, key); }, inv, skillIds, 20251202);
            HubOperationResult loadFinal = dsFinal.LoadSlot(0);
            Check("B18.persist", loadFinal.Success && dsFinal.Hub != null && dsFinal.Hub.isSeeded
                && dsFinal.Supplies == ds.Supplies && dsFinal.Mercenaries.Count == ds.Mercenaries.Count,
                "重载 物资=" + dsFinal.Supplies + " 佣兵=" + dsFinal.Mercenaries.Count);

            try { if (Directory.Exists(TempSaveRoot)) Directory.Delete(TempSaveRoot, true); }
            catch (Exception e) { Note("B18.temp.clean", e.Message); }
        }

        // ---------------------------------------------------------------- C 段

        private IEnumerator ClosedLoopSection()
        {
            HubSceneController hub = FindInScene<HubSceneController>();
            if (hub == null || hub.DataService == null)
            {
                Skip("C0", "据点未就绪，跳过跨场景闭环");
                yield break;
            }

            HubDataService ds = hub.DataService;
            HubEconomyConfigSO econ = ds.Economy;
            SaveMercenary deployMerc = PickDeployable(ds);
            if (deployMerc == null)
            {
                HubRecruitResult emergency = ds.RecruitMercenary();
                deployMerc = !string.IsNullOrEmpty(emergency.MercenaryId) ? ds.GetMercenary(emergency.MercenaryId) : null;
            }
            if (deployMerc == null)
            {
                Skip("C0.merc", "没有可出战佣兵且招募失败");
                yield break;
            }
            ds.SetActiveMercenary(deployMerc.id);

            SaveMercenary sanatoriumMerc = FindOtherAvailable(ds, deployMerc.id);
            if (sanatoriumMerc == null)
            {
                TopUp(ds, 300);
                int beforeRecruit = ds.Supplies;
                HubRecruitResult recruit = ds.RecruitMercenary();
                sanatoriumMerc = !string.IsNullOrEmpty(recruit.MercenaryId) ? ds.GetMercenary(recruit.MercenaryId) : null;
                Check("C1.recruit", recruit.Success && sanatoriumMerc != null && ContainsCjk(sanatoriumMerc.name) && ds.Supplies == beforeRecruit - econ.RecruitCost,
                    "招募=" + (sanatoriumMerc != null ? sanatoriumMerc.name : "-") + " 花费=" + (beforeRecruit - ds.Supplies));
            }
            else
            {
                Note("C1.recruit", "使用既有佣兵 " + sanatoriumMerc.name);
            }

            if (sanatoriumMerc != null)
            {
                int beforeSan = ds.Supplies;
                HubOperationResult send = ds.SendToSanatorium(sanatoriumMerc.id);
                Check("C2.sanatorium.send", send.Success && sanatoriumMerc.status == MercenaryStatus.Recovering
                    && sanatoriumMerc.recoveryRunsRemaining == econ.SanatoriumDurationRuns && ds.Supplies == beforeSan - econ.SanatoriumCost,
                    "疗养=" + sanatoriumMerc.name + " 剩余=" + sanatoriumMerc.recoveryRunsRemaining + " 局 花费=" + (beforeSan - ds.Supplies));
                ds.SetActiveMercenary(deployMerc.id);
            }
            else
            {
                Skip("C2.sanatorium", "没有可送疗养的佣兵");
            }

            // C3（task-122 新档空槽）：新档 Q/E 默认空槽，据点佣兵页必须显示「未装配」；
            // 未在技能树点亮 u9 光切 / u23 圣光斩之前，任何装配都必须被拒绝。
            // 探针会先把该佣兵临时清空，后续 C4 在战斗内真实解锁，C6 再重新装配，因此不会留下坏档。
            deployMerc.equippedQSkillId = string.Empty;
            deployMerc.equippedESkillId = string.Empty;
            ds.Save();
            bool c3RowSelected = SelectMercenaryRow(hub.Panel, ds, deployMerc.id);
            yield return null;
            string c3QText = SlotRowText(hub.Panel, ConfigUITexts.Hub.MercenaryKeyQ);
            string c3EText = SlotRowText(hub.Panel, ConfigUITexts.Hub.MercenaryKeyE);
            bool c3EmptySlots = c3RowSelected && deployMerc.equippedQSkillId == string.Empty && deployMerc.equippedESkillId == string.Empty
                && c3QText.Contains(ConfigUITexts.Common.Unassigned) && c3EText.Contains(ConfigUITexts.Common.Unassigned);

            string gateQBefore = deployMerc.equippedQSkillId;
            HubOperationResult gatedAssign = ds.AssignSkills(deployMerc.id, "skill_sword_heavyatk", QSkillId);
            Check("C3.skills.gated", c3EmptySlots && !gatedAssign.Success && !string.IsNullOrEmpty(gatedAssign.Message)
                && gatedAssign.Message.Contains("技能树") && deployMerc.equippedQSkillId == gateQBefore,
                "空槽/未装配=" + c3EmptySlots + " 选中=" + c3RowSelected + " Q文案=" + c3QText.Replace("\n", "/")
                + " 结果=" + gatedAssign.Success + " 文案=" + gatedAssign.Message + " Q=" + deployMerc.equippedQSkillId);

            // 未解锁前装配光切/圣光斩必须失败（旧行为只要池内可用就成功，正是本轮要修的 bug）。
            HubOperationResult assign = ds.AssignSkills(deployMerc.id, ESkillId, QSkillId);
            Check("C3.skills.assign", !assign.Success && !string.IsNullOrEmpty(assign.Message) && assign.Message.Contains("技能树")
                && deployMerc.equippedQSkillId == string.Empty && deployMerc.equippedESkillId == string.Empty,
                "未解锁装配=" + assign.Success + " 文案=" + assign.Message + " Q=" + deployMerc.equippedQSkillId + " E=" + deployMerc.equippedESkillId);

            ds.ClearPreRunLoadout();
            TopUp(ds, 600);
            HubPurchaseResult carry = ds.PurchaseItem(HealPotionId, 2);
            Check("C3.loadout", carry.Success && carry.Destination == HubPurchaseDestination.CarrySlot
                && ds.PreRunLoadoutItems.Count == 1 && ds.PreRunLoadoutItems[0].count == 2 && ds.PreRunLoadoutItems[0].placement == ItemPlacement.CarrySlot,
                "随身=" + carry.AddedToCarry + " 载荷栈=" + ds.PreRunLoadoutItems.Count);

            int guardLoop = 0;
            while (ds.WorkshopMaxHpBonus < 10 && guardLoop < 6)
            {
                TopUp(ds, 300);
                if (!ds.PurchaseWorkshopUpgrade(HubEconomyConfigSO.UpgradeMaxHp).Success) break;
                guardLoop++;
            }
            int bonus1 = ds.WorkshopMaxHpBonus;
            Check("C3.workshop.maxHp", bonus1 >= 10 && bonus1 % 10 == 0, "工作台生命加成=" + bonus1);

            hub.DeployToBattle();
            yield return WaitScene("battle", 30f, "C4.scene.battle");
            yield return WaitUntil(delegate { return BattlePreRunLoadout.Active != null && BattlePreRunLoadout.Active.Applied; }, 15f, "C4.loadout.applied");

            BattlePreRunLoadout loadout = BattlePreRunLoadout.Active;
            // M5 Wave 2：技能树门禁在出击装载阶段同样生效——只有技能树里已点亮的技能才会真正装进 Q/E 槽，
            // 未解锁的会被清空（圣光斩 / 光切不再是默认解锁技能）。期望值按「当前是否已解锁」动态推导，兼容旧档与已养成的佣兵。
            PlayerSkillTreeService c4Tree = PlayerSkillTreeService.Active;
            bool c4TreeReady = c4Tree != null && c4Tree.IsInitialized;
            bool c4QLightCut = c4TreeReady && c4Tree.IsSkillUnlocked("skill_e_lightcut");
            bool c4ESholySlash = c4TreeReady && c4Tree.IsSkillUnlocked("skill_q_holyslash");
            Check("C4.loadout.applied", loadout != null && loadout.Applied
                && (c4QLightCut ? loadout.AppliedQSkillId == ESkillId : loadout.AppliedQSkillId == null)
                && (c4ESholySlash ? loadout.AppliedESkillId == QSkillId : loadout.AppliedESkillId == null)
                && loadout.UnresolvedItemStacks == 0 && loadout.AppliedItemUnits >= 2,
                loadout != null ? ("Q=" + (loadout.AppliedQSkillId ?? "空（门禁）") + " E=" + (loadout.AppliedESkillId ?? "空（门禁）")
                    + " 物品单位=" + loadout.AppliedItemUnits + " 未解析=" + loadout.UnresolvedItemStacks
                    + " 技能树已解锁=" + c4QLightCut + "/" + c4ESholySlash + " 走聚合=" + loadout.WorkshopAppliedViaAggregator) : "未挂载");


            // task-122：空槽出击时装载阶段不得写回默认技能，会话上下文也必须是空串。
            Check("C4.session", RunSessionContext.ActiveMercenaryId == deployMerc.id && RunSessionContext.EquippedQSkillId == string.Empty
                && RunSessionContext.EquippedESkillId == string.Empty && RunSessionContext.WorkshopMaxHpBonus == bonus1 && RunSessionContext.PreRunLoadoutCount >= 1,
                "会话 出战=" + RunSessionContext.ActiveMercenaryId + " Q=" + (string.IsNullOrEmpty(RunSessionContext.EquippedQSkillId) ? "空" : RunSessionContext.EquippedQSkillId)
                + " E=" + (string.IsNullOrEmpty(RunSessionContext.EquippedESkillId) ? "空" : RunSessionContext.EquippedESkillId)
                + " 加成=" + RunSessionContext.WorkshopMaxHpBonus + " 载荷=" + RunSessionContext.PreRunLoadoutCount);


            PlayerSkillController skills = FindInScene<PlayerSkillController>();
            SkillDefinitionSO qDef = skills != null ? skills.GetSlotDefinition(PlayerSkillController.SlotQ) : null;
            SkillDefinitionSO eDef = skills != null ? skills.GetSlotDefinition(PlayerSkillController.SlotE) : null;
            // 门禁口径：已解锁 → 槽位必须是装配的技能；未解锁 → 槽位必须被清空（不回退预制体默认）。
            bool c4QSlotOk = c4QLightCut
                ? (qDef != null && qDef.id == ESkillId)
                : (qDef == null && skills != null && skills.IsSlotCleared(PlayerSkillController.SlotQ));
            bool c4ESlotOk = c4ESholySlash
                ? (eDef != null && eDef.id == QSkillId)
                : (eDef == null && skills != null && skills.IsSlotCleared(PlayerSkillController.SlotE));
            Check("C4.skills.battle", c4TreeReady && c4QSlotOk && c4ESlotOk,
                "Q槽=" + (qDef != null ? qDef.id : "空") + " E槽=" + (eDef != null ? eDef.id : "空")
                + " 技能树已初始化=" + c4TreeReady + " 已解锁=" + c4QLightCut + "/" + c4ESholySlash);
            bool c4LookupOk = BattleDefinitionLookup.FindSkill("skill_sword_heavyatk") != null
                && BattleDefinitionLookup.FindSkill("skill_holy_saintheal") != null
                && BattleDefinitionLookup.FindSkill("skill_e_lightcut") != null
                && BattleDefinitionLookup.FindSkill("skill_q_holyslash") != null;

            // task-122 验收 2：空槽出击后，在战斗内真实走「升级 → 解锁 u3/u10/u4/u19 → 解锁 u9 光切、u23 圣光斩
            // → 装配光切到 Q → 施放」，确认解锁链恢复意义，且伤害 / 冷却正常。
            bool c4UnlockOk = false;
            bool c4EquipOk = false;
            bool c4CastOk = false;
            int c4CastDamage = 0;
            int c4CastExpected = 0;
            float c4CastCooldown = 0f;
            string c4EquipReason = "技能树未就绪";
            if (c4TreeReady && skills != null)
            {
                c4Tree.AddKillProgress(240);
                c4UnlockOk = c4Tree.TryUnlock("u3", out c4EquipReason) && c4Tree.TryUnlock("u10", out c4EquipReason)
                    && c4Tree.TryUnlock("u4", out c4EquipReason) && c4Tree.TryUnlock("u19", out c4EquipReason)
                    && c4Tree.TryUnlock("u9", out c4EquipReason) && c4Tree.TryUnlock("u23", out c4EquipReason);
                if (c4UnlockOk)
                {
                    c4EquipOk = c4Tree.TryEquipUnlockedSkill(skills, PlayerSkillController.SlotQ, "skill_e_lightcut", out c4EquipReason);
                }

                SkillDefinitionSO c4LightCut = c4EquipOk ? skills.GetSlotDefinition(PlayerSkillController.SlotQ) : null;
                if (c4LightCut != null)
                {
                    skills.EndCast();
                    skills.ResetCooldowns();
                    bool began = skills.TryBeginCast(PlayerSkillController.SlotQ);
                    if (began) skills.TickCast(c4LightCut.HitTime + 0.05f);
                    c4CastExpected = Mathf.Max(1, Mathf.RoundToInt(skills.BaseDamage * c4LightCut.DamageMultiplier));
                    c4CastDamage = skills.LastResolvedDamage;
                    c4CastCooldown = skills.GetCooldownRemaining(PlayerSkillController.SlotQ);
                    c4CastOk = began && c4CastDamage == c4CastExpected && c4CastCooldown > 0f;
                    skills.EndCast();
                    skills.ResetCooldowns();
                }
            }

            Check("C4.skills.lookup", c4LookupOk && c4UnlockOk && c4EquipOk && c4CastOk,
                "四技能资产可解析=" + c4LookupOk + " 解锁=" + c4UnlockOk + " 装配=" + c4EquipOk + " 施放=" + c4CastOk
                + " 伤害=" + c4CastDamage + "/" + c4CastExpected + " 冷却=" + c4CastCooldown.ToString("0.00") + "s 原因=" + c4EquipReason);

            PlayerInventory playerInventory = FindInScene<PlayerInventory>();
            InventorySlotEntry quick = playerInventory != null && playerInventory.Inventory != null ? playerInventory.Inventory.QuickSlot : null;
            Check("C4.inventory.quickSlot", quick != null && !quick.IsEmpty && quick.Item != null && quick.Item.id == HealPotionId && quick.Count == 2,
                quick != null && quick.Item != null ? ("随身槽=" + quick.Item.id + " x" + quick.Count) : "随身槽为空");

            int maxHp1 = ReadMaxHp();
            Check("C4.maxHp.battle", maxHp1 > 0, "出击最大生命=" + maxHp1 + "（工作台加成 " + bonus1 + "）");

            yield return SettleAndReturnAsync("C5");

            hub = FindInScene<HubSceneController>();
            if (hub == null || hub.DataService == null)
            {
                Check("C6.hub.back", false, "返回据点后未找到 HubSceneController");
                yield break;
            }

            HubDataService live = hub.DataService;
            Check("C6.hub.back", hub.IsBootstrapped && hub.Panel != null && hub.Panel.IsBuilt && string.IsNullOrEmpty(hub.LastBootError),
                "返回据点 物资=" + live.Supplies + " 佣兵=" + live.Mercenaries.Count);

            SaveMercenary sanAfter1 = sanatoriumMerc != null ? live.GetMercenary(sanatoriumMerc.id) : null;
            if (sanatoriumMerc != null)
            {
                Check("C6.sanatorium.afterRun1", sanAfter1 != null && sanAfter1.status == MercenaryStatus.Recovering && sanAfter1.recoveryRunsRemaining == 1,
                    sanAfter1 != null ? ("剩余=" + sanAfter1.recoveryRunsRemaining + " 局 状态=" + sanAfter1.GetStatusDisplayName()) : "佣兵丢失");
            }
            else
            {
                Skip("C6.sanatorium.afterRun1", "未创建疗养佣兵");
            }

            SaveMercenary deployedAfter = live.GetMercenary(deployMerc.id);
            // 结算会写回本局解锁的节点；空槽必须原样保留（不能又被回填默认技能）。
            bool c6TreePersisted = deployedAfter != null && deployedAfter.unlockedSkillNodeIds != null
                && deployedAfter.unlockedSkillNodeIds.Contains("u9") && deployedAfter.unlockedSkillNodeIds.Contains("u23");
            bool c6EmptyKept = deployedAfter != null && deployedAfter.equippedQSkillId == string.Empty && deployedAfter.equippedESkillId == string.Empty;
            // 解锁落盘后，据点装配必须成功，并能在佣兵页看到技能名（不再显示「未装配」）。
            HubOperationResult c6Assign = live.AssignSkills(deployMerc.id, ESkillId, QSkillId);
            bool c6RowSelected = SelectMercenaryRow(hub.Panel, live, deployMerc.id);
            yield return null;
            string c6QText = SlotRowText(hub.Panel, ConfigUITexts.Hub.MercenaryKeyQ);
            string c6EText = SlotRowText(hub.Panel, ConfigUITexts.Hub.MercenaryKeyE);
            Check("C6.skills.persist", c6TreePersisted && c6EmptyKept && c6Assign.Success
                && deployedAfter.equippedQSkillId == ESkillId && deployedAfter.equippedESkillId == QSkillId
                && c6RowSelected && c6QText.Contains("光切") && c6EText.Contains("圣光斩")
                && !c6QText.Contains(ConfigUITexts.Common.Unassigned) && !c6EText.Contains(ConfigUITexts.Common.Unassigned),
                deployedAfter != null
                    ? ("存档 Q=" + (string.IsNullOrEmpty(deployedAfter.equippedQSkillId) ? "空" : deployedAfter.equippedQSkillId)
                        + " E=" + (string.IsNullOrEmpty(deployedAfter.equippedESkillId) ? "空" : deployedAfter.equippedESkillId)
                        + " 节点持久化=" + c6TreePersisted + " 空槽保留=" + c6EmptyKept + " 解锁后装配=" + c6Assign.Success
                        + " 文案=" + c6Assign.Message + " Q槽文案=" + c6QText.Replace("\n", "/") + " E槽文案=" + c6EText.Replace("\n", "/"))
                    : "出战佣兵丢失");

            HubWorkshopUpgradeView view = FindUpgrade(live.GetWorkshopUpgrades(), HubEconomyConfigSO.UpgradeMaxHp);
            int bonus2 = bonus1;
            if (view == null || view.isMaxLevel)
            {
                Skip("C7.upgrade.second", "工作台生命强化已满级");
            }
            else
            {
                TopUp(live, 600);
                int beforeUpgrade = live.Supplies;
                int expectedCost = view.nextCost;
                int valuePerLevel = Mathf.RoundToInt(view.valuePerLevel);
                HubOperationResult upgrade2 = live.PurchaseWorkshopUpgrade(HubEconomyConfigSO.UpgradeMaxHp);
                bonus2 = live.WorkshopMaxHpBonus;
                Check("C7.upgrade.second", upgrade2.Success && bonus2 - bonus1 == valuePerLevel && beforeUpgrade - live.Supplies == expectedCost,
                    "加成 " + bonus1 + "→" + bonus2 + "（每级 " + valuePerLevel + "）花费=" + (beforeUpgrade - live.Supplies) + " 期望 " + expectedCost);

                hub.DeployToBattle();
                yield return WaitScene("battle", 30f, "C8.scene.battle");
                yield return WaitUntil(delegate { return BattlePreRunLoadout.Active != null && BattlePreRunLoadout.Active.Applied; }, 15f, "C8.loadout.applied");
                int maxHp2 = ReadMaxHp();
                // task-122 验收 2：解锁并装配后再次出击，Q 槽应真装配光切且可施放、有伤害与冷却。
                BattlePreRunLoadout loadout2 = BattlePreRunLoadout.Active;
                PlayerSkillController skills2 = FindInScene<PlayerSkillController>();
                SkillDefinitionSO qDef2 = skills2 != null ? skills2.GetSlotDefinition(PlayerSkillController.SlotQ) : null;
                bool c8LoadoutOk = loadout2 != null && loadout2.AppliedQSkillId == ESkillId && loadout2.AppliedESkillId == QSkillId
                    && qDef2 != null && qDef2.id == ESkillId && RunSessionContext.EquippedQSkillId == ESkillId;
                bool c8CastOk = false;
                int c8CastDamage = 0;
                int c8CastExpected = 0;
                float c8CastCooldown = 0f;
                if (c8LoadoutOk)
                {
                    skills2.EndCast();
                    skills2.ResetCooldowns();
                    bool began = skills2.TryBeginCast(PlayerSkillController.SlotQ);
                    if (began) skills2.TickCast(qDef2.HitTime + 0.05f);
                    c8CastExpected = Mathf.Max(1, Mathf.RoundToInt(skills2.BaseDamage * qDef2.DamageMultiplier));
                    c8CastDamage = skills2.LastResolvedDamage;
                    c8CastCooldown = skills2.GetCooldownRemaining(PlayerSkillController.SlotQ);
                    c8CastOk = began && c8CastDamage == c8CastExpected && c8CastCooldown > 0f;
                    skills2.EndCast();
                    skills2.ResetCooldowns();
                }
                // 工作台加成必须真的落到出战生命上；但 C6 已解锁的技能树节点可能额外提供生命加成，
                // 因此这里断言「增量不低于工作台加成」，多出来的部分记为技能树贡献。
                int workshopDelta = bonus2 - bonus1;
                int maxHpDelta = maxHp2 - maxHp1;
                int treeExtra = maxHpDelta - workshopDelta;
                bool workshopApplied = maxHpDelta >= workshopDelta && treeExtra < 200;
                Check("C8.maxHp.perLevel", workshopApplied && c8LoadoutOk && c8CastOk,
                    "最大生命 " + maxHp1 + "→" + maxHp2 + "（+" + maxHpDelta + "，工作台 +" + workshopDelta + "，技能树额外 +" + treeExtra + "）"
                    + " 加成 " + bonus1 + "→" + bonus2
                    + " 二次装配=" + c8LoadoutOk + " 施放=" + c8CastOk + " 伤害=" + c8CastDamage + "/" + c8CastExpected
                    + " 冷却=" + c8CastCooldown.ToString("0.00") + "s");

                yield return SettleAndReturnAsync("C9");

                hub = FindInScene<HubSceneController>();
                HubDataService live2 = hub != null ? hub.DataService : null;
                SaveMercenary sanAfter2 = live2 != null && sanatoriumMerc != null ? live2.GetMercenary(sanatoriumMerc.id) : null;
                if (sanatoriumMerc != null)
                {
                    Check("C10.sanatorium.afterRun2", sanAfter2 != null && sanAfter2.status == MercenaryStatus.Available && sanAfter2.recoveryRunsRemaining == 0,
                        sanAfter2 != null ? ("状态=" + sanAfter2.GetStatusDisplayName() + " 剩余=" + sanAfter2.recoveryRunsRemaining) : "佣兵丢失");
                }
                else
                {
                    Skip("C10.sanatorium.afterRun2", "未创建疗养佣兵");
                }

                if (live2 != null)
                {
                    SaveService disk = new SaveService();
                    SaveSlotData diskData;
                    SaveError loadError;
                    string loadMessage;
                    bool diskOk = disk.TryLoadSlot(hub.SlotIndex, out diskData, out loadError, out loadMessage);
                    Check("C10.persist", diskOk && diskData != null && diskData.hub != null && diskData.hub.isSeeded
                        && diskData.hub.mercenaries != null && diskData.hub.mercenaries.Count == live2.Mercenaries.Count
                        && diskData.hub.supplies == live2.Supplies && diskData.hub.activeMercenaryId == live2.ActiveMercenaryId,
                        "磁盘 物资=" + (diskData != null && diskData.hub != null ? diskData.hub.supplies : -1) + " 内存物资=" + live2.Supplies
                        + " 磁盘佣兵=" + (diskData != null && diskData.hub != null && diskData.hub.mercenaries != null ? diskData.hub.mercenaries.Count : -1)
                        + " 内存佣兵=" + live2.Mercenaries.Count);

                    Check("C10.playable", hub.IsBootstrapped && hub.Panel != null && hub.Panel.IsBuilt && hub.DataService.Supplies >= 0,
                        "回到据点可继续游玩（物资 " + live2.Supplies + "）");
                }
            }
        }

        // ---------------------------------------------------------------- 结算/返回

        private IEnumerator SettleAndReturnAsync(string tag)
        {
            RunOutcomeArbitrator arb = null;
            float waited = 0f;
            while (arb == null && waited < 10f)
            {
                arb = RunOutcomeArbitrator.Active != null ? RunOutcomeArbitrator.Active : FindInScene<RunOutcomeArbitrator>();
                if (arb != null) break;
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            Check(tag + ".arbitrator", arb != null, arb != null ? "结算器已就位" : "找不到 RunOutcomeArbitrator");
            if (arb == null) yield break;

            bool accepted = arb.TryFinishByExtraction(true);
            waited = 0f;
            while (!arb.IsSettled && waited < 8f)
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            if (!arb.IsSettled)
            {
                RunEndReport abandoned;
                bool notified = arb.NotifyAbandoned(out abandoned);
                Note(tag + ".settle.fallback", "快速撤离被拒（" + accepted + "），改用放弃结算=" + notified);
            }

            RunEndReport report = arb.LastReport;
            Check(tag + ".settle", arb.IsSettled && report != null,
                "撤离接口=" + accepted + " 原因=" + (report != null ? report.Reason.ToString() : "-"));

            RunOutcomePanelUI outcome = FindInScene<RunOutcomePanelUI>();
            if (outcome != null && !outcome.IsShown && report != null) outcome.ShowReport(report);
            yield return new WaitForSecondsRealtime(0.35f);

            bool canReturn = outcome != null && outcome.IsShown && outcome.CanReturnToHub;
            Check(tag + ".panel.returnHub", canReturn,
                outcome != null ? ("显示=" + outcome.IsShown + " 可回据点=" + outcome.CanReturnToHub + " 目标场景=" + outcome.ResolveReturnSceneName()) : "未找到结算面板");

            if (outcome != null) outcome.ReturnToMainMenu();
            yield return WaitScene("Hub", 30f, tag + ".backToHub");
            yield return WaitUntil(delegate
            {
                HubSceneController c = FindInScene<HubSceneController>();
                return c != null && c.IsBootstrapped;
            }, 20f, tag + ".hub.boot");

            Check(tag + ".timescale", Mathf.Approximately(Time.timeScale, 1f) && !BattleTimeScaleLock.IsLocked,
                "timeScale=" + Time.timeScale + " 锁定=" + BattleTimeScaleLock.IsLocked);
        }

        // ---------------------------------------------------------------- 工具

        private void Section(string title)
        {
            _out.AppendLine("---- " + title + " ----");
            Debug.Log("[HubProbe] ---- " + title + " ----");
        }

        private void Check(string id, bool ok, string detail)
        {
            if (ok) _pass++;
            else { _fail++; _failures.Add(id); }
            Append((ok ? "PASS | " : "FAIL | ") + id + " | " + detail);
        }

        private void Note(string id, string detail)
        {
            Append("NOTE | " + id + " | " + detail);
        }

        private void Skip(string id, string reason)
        {
            _skip++;
            Append("SKIP | " + id + " | " + reason);
        }

        private void Append(string line)
        {
            string clean = line == null ? string.Empty : line.Replace("\r", " ").Replace("\n", " ").Replace("|", "/");
            if (clean.Length > 600) clean = clean.Substring(0, 600) + "…";
            _out.AppendLine(clean);
            Debug.Log("[HubProbe] " + clean);
        }

        private void Finish()
        {
            if (_finished) return;
            _finished = true;
            Time.timeScale = 1f;
            BattleTimeScaleLock.ResetAll();

            string tail = "== RESULT: PASS=" + _pass + " FAIL=" + _fail + " SKIP=" + _skip + " ==";
            _out.AppendLine();
            _out.AppendLine(tail);
            if (_failures.Count > 0) _out.AppendLine("失败项: " + string.Join(", ", _failures.ToArray()));
            try
            {
                File.WriteAllText(ResultPath, _out.ToString(), new UTF8Encoding(false));
                Debug.Log("[HubProbe] 结果写入 " + ResultPath);
            }
            catch (Exception e)
            {
                Debug.LogError("[HubProbe] 写结果失败: " + e);
            }
            Debug.Log("[HubProbe] " + tail);
        }

        private IEnumerator WaitUntil(Func<bool> condition, float timeoutSeconds, string label)
        {
            float waited = 0f;
            while (true)
            {
                bool ok;
                try { ok = condition(); }
                catch (Exception e) { Note(label + ".exception", e.Message); yield break; }
                if (ok) yield break;
                if (waited >= timeoutSeconds)
                {
                    Note(label + ".timeout", "等待超时 " + timeoutSeconds + "s");
                    yield break;
                }
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
        }

        private IEnumerator WaitScene(string sceneName, float timeoutSeconds, string label)
        {
            float waited = 0f;
            while (!string.Equals(SceneManager.GetActiveScene().name, sceneName, StringComparison.Ordinal) && waited < timeoutSeconds)
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            Check(label, string.Equals(SceneManager.GetActiveScene().name, sceneName, StringComparison.Ordinal),
                "当前场景=" + SceneManager.GetActiveScene().name + " 期望=" + sceneName);
        }

        private static T FindInScene<T>() where T : Component
        {
            T[] all = FindObjectsOfType<T>(true);
            if (all == null || all.Length == 0) return null;
            for (int i = 0; i < all.Length; i++)
            {
                T item = all[i];
                if (item != null && item.gameObject.scene.IsValid()) return item;
            }
            return all[0];
        }

        private static T LoadAsset<T>(string path) where T : UnityEngine.Object
        {
            return AssetDatabase.LoadAssetAtPath<T>(path);
        }

        private static T[] LoadAll<T>(string folder) where T : UnityEngine.Object
        {
            string[] guids = AssetDatabase.FindAssets("t:" + typeof(T).Name, new[] { folder });
            List<T> list = new List<T>();
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                T asset = AssetDatabase.LoadAssetAtPath<T>(path);
                if (asset != null) list.Add(asset);
            }
            return list.ToArray();
        }

        private static ItemDefinitionSO Lookup(Dictionary<string, ItemDefinitionSO> map, string key)
        {
            ItemDefinitionSO item;
            return map != null && !string.IsNullOrEmpty(key) && map.TryGetValue(key, out item) ? item : null;
        }

        private static string MissingFields(object target, string[] names)
        {
            if (target == null) return "对象为空";
            Type type = target.GetType();
            List<string> missing = new List<string>();
            for (int i = 0; i < names.Length; i++)
            {
                FieldInfo field = type.GetField(names[i], BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (field == null) missing.Add(names[i] + "(无此字段)");
                else if (field.GetValue(target) == null) missing.Add(names[i]);
            }
            return string.Join(",", missing.ToArray());
        }

        private static int ArrayLength(object target, string fieldName)
        {
            if (target == null) return -1;
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (field == null) return -1;
            Array array = field.GetValue(target) as Array;
            return array != null ? array.Length : -1;
        }

        /// <summary>读取 HubSceneController.skillDefinitions 里实际注入的技能 id（M5 Wave 2 应为 4 个）。</summary>
        private static string[] SkillDefinitionIds(object target)
        {
            if (target == null) return new string[0];
            FieldInfo field = target.GetType().GetField("skillDefinitions", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Array array = field != null ? field.GetValue(target) as Array : null;
            List<string> ids = new List<string>();
            if (array != null)
            {
                for (int i = 0; i < array.Length; i++)
                {
                    SkillDefinitionSO definition = array.GetValue(i) as SkillDefinitionSO;
                    if (definition != null && !string.IsNullOrEmpty(definition.id)) ids.Add(definition.id);
                }
            }
            return ids.ToArray();
        }

        private static Button[] ReadTabButtons(HubTabRailUI rail)
        {
            List<Button> buttons = new List<Button>();
            if (rail == null) return buttons.ToArray();
            FieldInfo tabsField = rail.GetType().GetField("tabs", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (tabsField == null) return buttons.ToArray();
            Array tabs = tabsField.GetValue(rail) as Array;
            if (tabs == null) return buttons.ToArray();
            for (int i = 0; i < tabs.Length; i++)
            {
                object binding = tabs.GetValue(i);
                if (binding == null) { buttons.Add(null); continue; }
                FieldInfo buttonField = binding.GetType().GetField("button", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                buttons.Add(buttonField != null ? buttonField.GetValue(binding) as Button : null);
            }
            return buttons.ToArray();
        }

        private static void CollectNames(Transform root, HashSet<string> names)
        {
            if (root == null) return;
            names.Add(root.name);
            for (int i = 0; i < root.childCount; i++) CollectNames(root.GetChild(i), names);
        }

        private static string CollectText(Transform root)
        {
            if (root == null) return string.Empty;
            StringBuilder builder = new StringBuilder();
            TextMeshProUGUI[] texts = root.GetComponentsInChildren<TextMeshProUGUI>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                if (texts[i] != null && !string.IsNullOrEmpty(texts[i].text)) builder.AppendLine(texts[i].text);
            }

            return builder.ToString();
        }

        /// <summary>task-122：按佣兵 id 定位并点击佣兵页 RosterRow，确保后续读取到的槽位文案属于该佣兵。</summary>
        private static bool SelectMercenaryRow(HubRootPanelUI panel, HubDataService ds, string mercenaryId)
        {
            if (panel == null || ds == null || string.IsNullOrEmpty(mercenaryId))
            {
                return false;
            }

            panel.SelectTab(HubTab.Mercenaries);
            HubMercenaryPageUI page = panel.MercenaryPage;
            if (page == null)
            {
                return false;
            }

            IReadOnlyList<SaveMercenary> mercs = ds.Mercenaries;
            for (int i = 0; mercs != null && i < mercs.Count; i++)
            {
                if (mercs[i] == null || mercs[i].id != mercenaryId)
                {
                    continue;
                }

                Transform row = page.RosterContent != null ? page.RosterContent.Find("RosterRow_" + i) : null;
                Button button = row != null ? row.GetComponent<Button>() : null;
                if (button != null)
                {
                    button.onClick.Invoke();
                }

                return page.SelectedMercenaryId == mercenaryId;
            }

            return false;
        }

        /// <summary>task-122：读取佣兵页某个技能槽行（如 "Q 键"）的全部文案，用于断言「未装配」/技能名。</summary>
        private static string SlotRowText(HubRootPanelUI panel, string slotKey)
        {
            HubMercenaryPageUI page = panel != null ? panel.MercenaryPage : null;
            Transform row = page != null && page.DetailContent != null ? page.DetailContent.Find("SkillSlot_" + slotKey) : null;
            return CollectText(row);
        }

        /// <summary>
        /// 强制刷新布局后检查所有名为 Name 的文本格：TMP 必须完成字符生成（characterCount == text.Length 且 >0），
        /// 且 LayoutElement.preferredHeight 不小于字号 × 1.45，防止历史回归中行高被压缩到 26px 导致姓名不可见。
        /// </summary>
        private static bool CheckNameCellsVisible(Transform root, out int count, out string detail)
        {
            count = 0;
            detail = string.Empty;
            if (root == null)
            {
                detail = "容器为空";
                return false;
            }

            Canvas.ForceUpdateCanvases();
            RectTransform rootRect = root as RectTransform;
            if (rootRect != null) LayoutRebuilder.ForceRebuildLayoutImmediate(rootRect);

            bool ok = true;
            Transform[] all = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                Transform target = all[i];
                if (target == null || !string.Equals(target.name, "Name", StringComparison.Ordinal)) continue;
                TextMeshProUGUI text = target.GetComponent<TextMeshProUGUI>();
                if (text == null) continue;

                count++;
                RectTransform nameRect = target as RectTransform;
                if (nameRect != null) LayoutRebuilder.ForceRebuildLayoutImmediate(nameRect);
                text.ForceMeshUpdate();
                LayoutElement element = target.GetComponent<LayoutElement>();
                int characters = text.textInfo != null ? text.textInfo.characterCount : -1;
                bool textOk = !string.IsNullOrEmpty(text.text) && characters == text.text.Length && characters > 0;
                float preferred = element != null ? element.preferredHeight : -1f;
                bool heightOk = element != null && preferred >= text.fontSize * 1.45f;
                float width = nameRect != null ? nameRect.rect.width : -1f;
                bool widthOk = width > 0f;
                if (!textOk || !heightOk || !widthOk)
                {
                    ok = false;
                    detail += "[chars=" + characters + "/" + (text.text != null ? text.text.Length : -1)
                        + " pref=" + preferred + " font=" + text.fontSize + " width=" + width
                        + " text=" + (text.text ?? "null") + "]";
                }
            }

            if (count <= 0)
            {
                detail = "未找到 Name 文本格";
                return false;
            }
            return ok;
        }

        private static Button FindButtonByText(Transform root, string textPrefix)
        {
            if (root == null) return null;
            Button[] buttons = root.GetComponentsInChildren<Button>(true);
            for (int i = 0; i < buttons.Length; i++)
            {
                if (buttons[i] == null) continue;
                TextMeshProUGUI label = buttons[i].GetComponentInChildren<TextMeshProUGUI>(true);
                if (label != null && !string.IsNullOrEmpty(label.text)
                    && label.text.StartsWith(textPrefix, StringComparison.Ordinal))
                {
                    return buttons[i];
                }
            }

            return null;
        }

        private static string FindFirstAvailableId(HubDataService service)
        {
            if (service == null || service.Mercenaries == null) return string.Empty;
            for (int i = 0; i < service.Mercenaries.Count; i++)
            {
                SaveMercenary mercenary = service.Mercenaries[i];
                if (mercenary != null && mercenary.status == MercenaryStatus.Available) return mercenary.id;
            }

            return string.Empty;
        }

        private static Transform FindChildByName(Transform root, string name)
        {
            if (root == null) return null;
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindChildByName(root.GetChild(i), name);
                if (found != null) return found;
            }
            return null;
        }

        private static bool ContainsCjk(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c >= '\u4e00' && c <= '\u9fff') return true;
            }
            return false;
        }

        private static void TopUp(HubDataService service, int minimum)
        {
            if (service == null || service.Hub == null) return;
            if (service.Supplies >= minimum) return;
            service.Hub.supplies = minimum;
            service.Save();
        }

        private static SaveMercenary PickDeployable(HubDataService service)
        {
            if (service == null) return null;
            SaveMercenary starter = service.GetMercenary(SaveConstants.DefaultStarterMercenaryId);
            if (starter != null && starter.status == MercenaryStatus.Available) return starter;
            for (int i = 0; i < service.Mercenaries.Count; i++)
            {
                if (service.Mercenaries[i] != null && service.Mercenaries[i].status == MercenaryStatus.Available) return service.Mercenaries[i];
            }
            return null;
        }

        private static SaveMercenary FindOtherAvailable(HubDataService service, string excludeId)
        {
            if (service == null) return null;
            for (int i = 0; i < service.Mercenaries.Count; i++)
            {
                SaveMercenary merc = service.Mercenaries[i];
                if (merc != null && merc.id != excludeId && merc.status == MercenaryStatus.Available) return merc;
            }
            return null;
        }

        private static HubWorkshopUpgradeView FindUpgrade(IReadOnlyList<HubWorkshopUpgradeView> views, string id)
        {
            if (views == null) return null;
            for (int i = 0; i < views.Count; i++)
            {
                if (views[i] != null && views[i].id == id) return views[i];
            }
            return null;
        }

        private static int FindLoadoutIndex(HubDataService service, ItemPlacement placement)
        {
            if (service == null) return -1;
            for (int i = 0; i < service.PreRunLoadoutItems.Count; i++)
            {
                if (service.PreRunLoadoutItems[i] != null && service.PreRunLoadoutItems[i].placement == placement) return i;
            }
            return -1;
        }

        private static int ReadMaxHp()
        {
            JoannaPlayer player = FindInScene<JoannaPlayer>();
            if (player == null) return -1;
            Health health = player.GetComponent<Health>();
            return health != null ? health.MaxHp : -1;
        }
    }

    /// <summary>
    /// 探针启动器：菜单写请求文件并进入 Play，Play 启动后创建探针对象（DontDestroyOnLoad）。
    /// </summary>
    public static class HubPlayModeBootstrap
    {
        public const string RequestPath = "B:/Unity/Hub_playtest_request.txt";
        private const string HubScenePath = "Assets/Scenes/Hub.unity";

        [MenuItem("Rouge/Phase 2.5/① 打开据点场景 (Hub)", false, 2501)]
        public static void OpenHubScene()
        {
            if (EditorApplication.isPlaying)
            {
                Debug.LogWarning("[HubProbe] Play 模式下不能切换场景，请先退出 Play。");
                return;
            }
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene(HubScenePath, UnityEditor.SceneManagement.OpenSceneMode.Single);
            Debug.Log("[HubProbe] 已打开 " + HubScenePath);
        }

        [MenuItem("Rouge/Phase 2.5/③ 运行 Wave2 据点 PlayMode 探针", false, 2503)]
        public static void RequestRunFromMenu()
        {
            if (EditorApplication.isPlaying)
            {
                Debug.LogWarning("[HubProbe] 已在 Play 模式中，忽略请求。");
                return;
            }

            Scene active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (active.path != HubScenePath)
            {
                UnityEditor.SceneManagement.EditorSceneManager.OpenScene(HubScenePath, UnityEditor.SceneManagement.OpenSceneMode.Single);
            }

            try
            {
                File.WriteAllText(RequestPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), new UTF8Encoding(false));
                Debug.Log("[HubProbe] 已写入探针请求，进入 Play 模式。");
                EditorApplication.isPlaying = true;
            }
            catch (Exception e)
            {
                Debug.LogError("[HubProbe] 写请求文件失败: " + e);
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void LaunchAfterSceneLoad()
        {
            if (!File.Exists(RequestPath)) return;
            try { File.Delete(RequestPath); }
            catch (Exception) { }

            if (FindInScene<HubPlayModeProbe>() != null) return;
            GameObject go = new GameObject("[HubPlayModeProbe]");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<HubPlayModeProbe>();
            Debug.Log("[HubProbe] 探针已启动，结果将写入 " + HubPlayModeProbe.ResultPath);
        }

        private static T FindInScene<T>() where T : Component
        {
            T[] all = UnityEngine.Object.FindObjectsOfType<T>(true);
            return all != null && all.Length > 0 ? all[0] : null;
        }
    }
}
#endif
