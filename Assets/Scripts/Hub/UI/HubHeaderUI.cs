using System;
using System.Text;
using Rouge.Core.Data;
using Rouge.Hub.Services;
using Rouge.Save;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rouge.Hub.UI
{
    /// <summary>
    /// ▸ 模块：HubHeaderUI（据点常驻头 / 侧栏）。
    ///   顶栏：据点标题、存档槽、物资、欠债摘要、「下潜出击」、「返回主菜单」。
    ///   侧栏：当前出战佣兵名称 / 等级 / 状态 / 腐化与理智 / Q·E 配装 / 备战提示。
    ///   两个入口按钮都带二次确认（需求：点击有确认步骤），确认后抛事件由 <see cref="HubRootPanelUI"/> 执行跳转。
    ///   本组件不持有场景跳转逻辑，也不直接改数据，只负责展示与弹确认。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HubHeaderUI : MonoBehaviour
    {
        public event Action DeployRequested;
        public event Action ReturnRequested;

        [Header("顶栏（构建器绑定；留空时自动构建）")]
        [SerializeField] private RectTransform topBar;
        [SerializeField] private Image topBarBackground;
        [SerializeField] private TextMeshProUGUI titleText;
        [SerializeField] private TextMeshProUGUI slotText;
        [SerializeField] private TextMeshProUGUI suppliesText;
        [SerializeField] private TextMeshProUGUI debtText;
        [SerializeField] private Button deployButton;
        [SerializeField] private TextMeshProUGUI deployLabel;
        [SerializeField] private Button menuButton;
        [SerializeField] private TextMeshProUGUI menuLabel;

        [Header("侧栏（构建器绑定；留空时自动构建）")]
        [SerializeField] private RectTransform sidebar;
        [SerializeField] private Image sidebarBackground;
        [SerializeField] private TextMeshProUGUI sidebarTitleText;
        [SerializeField] private TextMeshProUGUI mercNameText;
        [SerializeField] private TextMeshProUGUI mercLevelText;
        [SerializeField] private TextMeshProUGUI mercStatusText;
        [SerializeField] private TextMeshProUGUI vitalsText;
        [SerializeField] private TextMeshProUGUI skillsText;
        [SerializeField] private TextMeshProUGUI sidebarHintText;
        [SerializeField] private TextMeshProUGUI bannerText;

        [Header("资源与行为")]
        [SerializeField] private TMP_FontAsset fontAsset;
        [SerializeField] private bool autoBuildIfMissing = true;

        private IHubPanelHost host;
        private int slotIndex;
        private bool built;
        private bool wired;

        public Button DeployButton { get { return deployButton; } }
        public Button ReturnButton { get { return menuButton; } }
        public TextMeshProUGUI SuppliesText { get { return suppliesText; } }
        public TextMeshProUGUI DebtText { get { return debtText; } }
        public TextMeshProUGUI MercenaryNameText { get { return mercNameText; } }
        public TextMeshProUGUI MercenaryStatusText { get { return mercStatusText; } }
        public TextMeshProUGUI BannerText { get { return bannerText; } }
        public RectTransform TopBar { get { return topBar; } }
        public RectTransform Sidebar { get { return sidebar; } }

        public void Initialize(IHubPanelHost panelHost, int currentSlotIndex)
        {
            host = panelHost;
            slotIndex = currentSlotIndex;
            if (fontAsset == null && host != null)
            {
                fontAsset = host.FontAsset;
            }

            fontAsset = HubUIFactory.ResolveFont(fontAsset);
            EnsureBuiltLayout();
            Wire();
            HubUIFactory.ApplyFontRecursive(transform, fontAsset);
            Refresh();
        }

        public void EnsureBuiltLayout()
        {
            if (built)
            {
                return;
            }

            built = true;
            if (!autoBuildIfMissing)
            {
                // 关闭自动补齐时保留检查器里的手工绑定，只在这里打一条提示，方便定位缺失引用。
                if (topBar == null || sidebar == null)
                {
                    Debug.LogWarning("[HubUI] HubHeaderUI 关闭了 autoBuildIfMissing，但 topBar/sidebar 仍未绑定。", this);
                }

                return;
            }

            if (topBar == null)
            {
                BuildTopBar();
            }

            if (sidebar == null)
            {
                BuildSidebar();
            }
        }

        public void Refresh()
        {
            EnsureBuiltLayout();

            HubDataService service = host != null ? host.Service : null;
            if (service == null)
            {
                ApplyEmptyState(ConfigUITexts.Hub.PageDataNotLoaded);
                return;
            }

            if (slotText != null)
            {
                string displayName = service.SlotData != null && !string.IsNullOrEmpty(service.SlotData.displayName)
                    ? service.SlotData.displayName
                    : "无名冒险者";
                int index = service.SlotIndex >= 0 ? service.SlotIndex : slotIndex;
                slotText.text = UIText.Format(ConfigUITexts.Hub.HeaderSlotWithName, index + 1, displayName);
            }

            if (suppliesText != null)
            {
                suppliesText.text = UIText.Format(ConfigUITexts.Hub.HeaderSupplies, service.Supplies);
            }

            RefreshDebt(service);
            RefreshMercenary(service);
        }

        private void RefreshDebt(HubDataService service)
        {
            if (debtText == null)
            {
                return;
            }

            int debtAmount = service.DebtAmount;
            if (debtAmount <= 0)
            {
                debtText.text = ConfigUITexts.Hub.HeaderDebtPlaceholder;
                debtText.color = HubPalette.TextFaint;
                return;
            }

            float ratio = service.Economy != null ? service.Economy.DebtRepayRatio : 0.5f;
            debtText.color = HubPalette.Danger;
            debtText.text = UIText.Format(
                ConfigUITexts.Hub.HeaderDebtSuffix,
                HubMercenaryFormat.DebtText(debtAmount),
                HubUIFactory.Percent(ratio));
        }

        private void RefreshMercenary(HubDataService service)
        {
            SaveMercenary active = service.GetMercenary(service.ActiveMercenaryId);

            if (active == null)
            {
                if (mercNameText != null)
                {
                    mercNameText.text = ConfigUITexts.Hub.HeaderMercNone;
                    mercNameText.color = HubPalette.Warning;
                }

                if (mercLevelText != null)
                {
                    mercLevelText.text = "Lv —";
                }

                if (mercStatusText != null)
                {
                    mercStatusText.text = ConfigUITexts.Hub.HeaderStatusPlaceholder;
                    mercStatusText.color = HubPalette.TextFaint;
                }

                if (vitalsText != null)
                {
                    vitalsText.text = ConfigUITexts.Hub.HeaderVitalsPlaceholder;
                }

                if (skillsText != null)
                {
                    skillsText.text = ConfigUITexts.Hub.HeaderSkillsPlaceholder;
                }
            }
            else
            {
                if (mercNameText != null)
                {
                    mercNameText.text = active.name;
                    mercNameText.color = HubPalette.Accent;
                }

                if (mercLevelText != null)
                {
                    mercLevelText.text = UIText.Format(ConfigUITexts.Hub.HeaderLevelExp, active.level, active.experience);
                }

                if (mercStatusText != null)
                {
                    mercStatusText.text = UIText.Format(ConfigUITexts.Hub.HeaderMercStatus, BuildStatusText(active));
                    mercStatusText.color = StatusColor(active);
                }

                if (vitalsText != null)
                {
                    vitalsText.text = UIText.Format(
                        ConfigUITexts.Hub.HeaderMercVitals,
                        active.corruption,
                        active.sanity,
                        active.permanentCorruptionFloor);
                }

                if (skillsText != null)
                {
                    string q = host != null && host.Catalog != null ? host.Catalog.GetSkillName(active.equippedQSkillId) : active.equippedQSkillId;
                    string e = host != null && host.Catalog != null ? host.Catalog.GetSkillName(active.equippedESkillId) : active.equippedESkillId;
                    string qName = string.IsNullOrEmpty(q) ? ConfigUITexts.Common.Unassigned : q;
                    string eName = string.IsNullOrEmpty(e) ? ConfigUITexts.Common.Unassigned : e;
                    skillsText.text = UIText.Format(ConfigUITexts.Hub.HeaderSkillsFormat, qName, eName);
                }
            }

            RefreshBanner(service, active);
        }

        private static string BuildStatusText(SaveMercenary mercenary)
        {
            string status = mercenary.GetStatusDisplayName();
            if (mercenary.status == MercenaryStatus.Recovering)
            {
                status += UIText.Format(ConfigUITexts.Hub.HeaderRecoverySuffix, Mathf.Max(0, mercenary.recoveryRunsRemaining));
            }

            return status;
        }

        private static Color StatusColor(SaveMercenary mercenary)
        {
            switch (mercenary.status)
            {
                case MercenaryStatus.Available:
                    return HubPalette.Success;
                case MercenaryStatus.Recovering:
                    return HubPalette.Warning;
                default:
                    return HubPalette.Danger;
            }
        }

        private void RefreshBanner(HubDataService service, SaveMercenary active)
        {
            if (bannerText == null)
            {
                return;
            }

            SaveMercenary available = service.GetFirstAvailableMercenary();
            if (available == null)
            {
                bannerText.text = active != null
                    ? ConfigUITexts.Hub.HeaderBannerBlocked
                    : ConfigUITexts.Hub.HeaderBannerNoMerc;
                bannerText.color = HubPalette.Danger;
                return;
            }

            int loadoutCount = service.PreRunLoadoutItems != null ? service.PreRunLoadoutItems.Count : 0;
            if (loadoutCount > 0)
            {
                bannerText.text = UIText.Format(ConfigUITexts.Hub.HeaderBannerReady, available.name, loadoutCount);
                bannerText.color = HubPalette.Success;
            }
            else
            {
                bannerText.text = UIText.Format(ConfigUITexts.Hub.HeaderBannerReadyNoloadout, available.name);
                bannerText.color = HubPalette.TextDim;
            }
        }

        private void ApplyEmptyState(string message)
        {
            if (slotText != null)
            {
                slotText.text = UIText.Format(ConfigUITexts.Hub.HeaderSlot, slotIndex + 1);
            }

            if (suppliesText != null)
            {
                suppliesText.text = ConfigUITexts.Hub.HeaderSuppliesEmpty;
            }

            if (debtText != null)
            {
                debtText.text = message;
                debtText.color = HubPalette.TextFaint;
            }

            if (mercNameText != null)
            {
                mercNameText.text = ConfigUITexts.Hub.HeaderMercNone;
                mercNameText.color = HubPalette.TextFaint;
            }

            if (mercLevelText != null)
            {
                mercLevelText.text = string.Empty;
            }

            if (mercStatusText != null)
            {
                mercStatusText.text = string.Empty;
            }

            if (vitalsText != null)
            {
                vitalsText.text = string.Empty;
            }

            if (skillsText != null)
            {
                skillsText.text = string.Empty;
            }

            if (bannerText != null)
            {
                bannerText.text = message;
                bannerText.color = HubPalette.Warning;
            }
        }

        private void OnDeployClicked()
        {
            HubDataService service = host != null ? host.Service : null;
            if (service == null)
            {
                if (host != null)
                {
                    host.ShowToast(ConfigUITexts.Hub.HeaderErrorNoData, true);
                }

                return;
            }

            SaveMercenary active = service.GetMercenary(service.ActiveMercenaryId);
            string who = active != null
                ? UIText.Format(ConfigUITexts.Hub.HeaderWhoFormat, active.name, active.level, active.GetStatusDisplayName())
                : ConfigUITexts.Hub.HeaderWhoNone;
            int loadoutCount = service.PreRunLoadoutItems != null ? service.PreRunLoadoutItems.Count : 0;

            StringBuilder builder = new StringBuilder();
            builder.Append(UIText.Format(ConfigUITexts.Hub.HeaderDeployBodyHead, who, loadoutCount));
            if (service.DebtAmount > 0)
            {
                float ratio = service.Economy != null ? service.Economy.DebtRepayRatio : 0.5f;
                builder.Append(UIText.Format(
                    ConfigUITexts.Hub.HeaderDeployBodyDebt,
                    service.DebtAmount,
                    HubUIFactory.Percent(ratio)));
            }

            if (service.GetFirstAvailableMercenary() == null)
            {
                builder.Append(ConfigUITexts.Hub.HeaderDeployBodyNoMerc);
            }

            builder.Append(ConfigUITexts.Hub.HeaderDeployConfirmTail);

            if (host != null)
            {
                host.ShowConfirm(
                    ConfigUITexts.Hub.HeaderDeploy,
                    builder.ToString(),
                    ConfigUITexts.Hub.HeaderDeployOk,
                    ConfigUITexts.Hub.HeaderThinkAgain,
                    () => { if (DeployRequested != null) { DeployRequested(); } });
            }
        }

        private void OnReturnClicked()
        {
            if (host == null)
            {
                return;
            }

            host.ShowConfirm(
                ConfigUITexts.Hub.HeaderReturnMenu,
                ConfigUITexts.Hub.HeaderReturnBody,
                ConfigUITexts.Hub.HeaderReturnMenu,
                ConfigUITexts.Hub.HeaderStay,
                () => { if (ReturnRequested != null) { ReturnRequested(); } });
        }

        private void Wire()
        {
            if (wired)
            {
                return;
            }

            wired = true;
            if (deployButton != null)
            {
                deployButton.onClick.AddListener(OnDeployClicked);
            }

            if (menuButton != null)
            {
                menuButton.onClick.AddListener(OnReturnClicked);
            }
        }

        private void Unwire()
        {
            if (!wired)
            {
                return;
            }

            wired = false;
            if (deployButton != null)
            {
                deployButton.onClick.RemoveListener(OnDeployClicked);
            }

            if (menuButton != null)
            {
                menuButton.onClick.RemoveListener(OnReturnClicked);
            }
        }

        private void OnDestroy()
        {
            Unwire();
        }

        // ── 兜底构建 ────────────────────────────────────────────────────────────

        private void BuildTopBar()
        {
            topBar = HubUIFactory.CreateAnchored(
                "TopBar",
                transform,
                new Vector2(0f, 1f),
                new Vector2(0f, 1f),
                new Vector2(20f, -20f),
                new Vector2(1816f, 96f));

            topBarBackground = HubUIFactory.CreateImage("Background", topBar, HubPalette.Panel, false);

            titleText = Place(
                HubUIFactory.CreateText("Title", topBar, ConfigUITexts.Hub.HeaderTitle, HubPalette.TitleSize, TextAlignmentOptions.MidlineLeft, HubPalette.Accent, fontAsset),
                new Vector2(0f, 0.5f),
                new Vector2(0f, 0.5f),
                new Vector2(0f, 0f),
                new Vector2(280f, 48f));

            slotText = Place(
                HubUIFactory.CreateText("Slot", topBar, UIText.Format(ConfigUITexts.Hub.HeaderSlot, 1), HubPalette.SmallSize, TextAlignmentOptions.MidlineLeft, HubPalette.TextDim, fontAsset),
                new Vector2(0f, 0.5f),
                new Vector2(0f, 0.5f),
                new Vector2(290f, 2f),
                new Vector2(320f, 34f));

            suppliesText = Place(
                HubUIFactory.CreateText("Supplies", topBar, UIText.Format(ConfigUITexts.Hub.HeaderSupplies, 0), HubPalette.SectionSize, TextAlignmentOptions.Center, HubPalette.AccentSoft, fontAsset),
                new Vector2(0.5f, 1f),
                new Vector2(0.5f, 1f),
                new Vector2(-90f, -16f),
                new Vector2(360f, 36f));

            debtText = Place(
                HubUIFactory.CreateText("Debt", topBar, ConfigUITexts.Hub.HeaderDebtPlaceholder, HubPalette.SmallSize, TextAlignmentOptions.Center, HubPalette.TextFaint, fontAsset),
                new Vector2(0.5f, 0f),
                new Vector2(0.5f, 0f),
                new Vector2(-90f, 14f),
                new Vector2(520f, 28f));

            menuButton = HubUIFactory.CreateButton(
                "ReturnButton", topBar, ConfigUITexts.Hub.HeaderReturnMenu, HubPalette.ButtonNormal, fontAsset, out menuLabel, HubPalette.ButtonSize);
            RectTransform menuRect = menuButton.GetComponent<RectTransform>();
            menuRect.anchorMin = new Vector2(1f, 0.5f);
            menuRect.anchorMax = new Vector2(1f, 0.5f);
            menuRect.pivot = new Vector2(1f, 0.5f);
            menuRect.anchoredPosition = new Vector2(-20f, 0f);
            menuRect.sizeDelta = new Vector2(200f, 58f);

            deployButton = HubUIFactory.CreateButton(
                "DeployButton", topBar, ConfigUITexts.Hub.HeaderDeploy, HubPalette.Accent, fontAsset, out deployLabel, HubPalette.ButtonSize);
            RectTransform deployRect = deployButton.GetComponent<RectTransform>();
            deployRect.anchorMin = new Vector2(1f, 0.5f);
            deployRect.anchorMax = new Vector2(1f, 0.5f);
            deployRect.pivot = new Vector2(1f, 0.5f);
            deployRect.anchoredPosition = new Vector2(-244f, 0f);
            deployRect.sizeDelta = new Vector2(248f, 62f);
            if (deployLabel != null)
            {
                deployLabel.color = HubPalette.Frame;
                deployLabel.fontStyle = FontStyles.Bold;
            }
        }

        private void BuildSidebar()
        {
            sidebar = HubUIFactory.CreateAnchored(
                "Sidebar",
                transform,
                new Vector2(0f, 1f),
                new Vector2(0f, 1f),
                new Vector2(20f, -128f),
                new Vector2(360f, 868f));

            sidebarBackground = HubUIFactory.CreateImage("Background", sidebar, HubPalette.Panel, false);

            sidebarTitleText = Place(
                HubUIFactory.CreateText("SidebarTitle", sidebar, ConfigUITexts.Hub.HeaderSidebarTitle, HubPalette.SectionSize, TextAlignmentOptions.MidlineLeft, HubPalette.Text, fontAsset),
                new Vector2(0f, 1f),
                new Vector2(0f, 1f),
                new Vector2(18f, -16f),
                new Vector2(324f, 32f));

            mercNameText = Place(
                HubUIFactory.CreateText("MercName", sidebar, ConfigUITexts.Hub.HeaderMercNone, 28f, TextAlignmentOptions.MidlineLeft, HubPalette.Accent, fontAsset),
                new Vector2(0f, 1f),
                new Vector2(0f, 1f),
                new Vector2(18f, -56f),
                new Vector2(324f, 42f));

            mercLevelText = Place(
                HubUIFactory.CreateText("MercLevel", sidebar, "Lv —", HubPalette.BodySize, TextAlignmentOptions.MidlineLeft, HubPalette.TextDim, fontAsset),
                new Vector2(0f, 1f),
                new Vector2(0f, 1f),
                new Vector2(18f, -100f),
                new Vector2(324f, 30f));

            mercStatusText = Place(
                HubUIFactory.CreateText("MercStatus", sidebar, ConfigUITexts.Hub.HeaderStatusPlaceholder, HubPalette.BodySize, TextAlignmentOptions.MidlineLeft, HubPalette.TextFaint, fontAsset),
                new Vector2(0f, 1f),
                new Vector2(0f, 1f),
                new Vector2(18f, -132f),
                new Vector2(324f, 30f));

            Image divider = HubUIFactory.CreateDivider(sidebar, 2f);
            RectTransform dividerRect = divider.GetComponent<RectTransform>();
            dividerRect.anchorMin = new Vector2(0f, 1f);
            dividerRect.anchorMax = new Vector2(0f, 1f);
            dividerRect.pivot = new Vector2(0f, 1f);
            dividerRect.anchoredPosition = new Vector2(18f, -168f);
            dividerRect.sizeDelta = new Vector2(324f, 2f);

            vitalsText = Place(
                HubUIFactory.CreateText("Vitals", sidebar, ConfigUITexts.Hub.HeaderVitalsInitial, HubPalette.BodySize, TextAlignmentOptions.TopLeft, HubPalette.Text, fontAsset),
                new Vector2(0f, 1f),
                new Vector2(0f, 1f),
                new Vector2(18f, -182f),
                new Vector2(324f, 72f));

            skillsText = Place(
                HubUIFactory.CreateText("Skills", sidebar, ConfigUITexts.Hub.HeaderSkillsPlaceholder, HubPalette.BodySize, TextAlignmentOptions.TopLeft, HubPalette.Text, fontAsset),
                new Vector2(0f, 1f),
                new Vector2(0f, 1f),
                new Vector2(18f, -262f),
                new Vector2(324f, 72f));

            Image divider2 = HubUIFactory.CreateDivider(sidebar, 2f);
            RectTransform dividerRect2 = divider2.GetComponent<RectTransform>();
            dividerRect2.anchorMin = new Vector2(0f, 1f);
            dividerRect2.anchorMax = new Vector2(0f, 1f);
            dividerRect2.pivot = new Vector2(0f, 1f);
            dividerRect2.anchoredPosition = new Vector2(18f, -344f);
            dividerRect2.sizeDelta = new Vector2(324f, 2f);

            sidebarHintText = Place(
                HubUIFactory.CreateText(
                    "SidebarHint",
                    sidebar,
                    ConfigUITexts.Hub.HeaderHint,
                    HubPalette.SmallSize,
                    TextAlignmentOptions.TopLeft,
                    HubPalette.TextFaint,
                    fontAsset),
                new Vector2(0f, 1f),
                new Vector2(0f, 1f),
                new Vector2(18f, -358f),
                new Vector2(324f, 220f));

            bannerText = Place(
                HubUIFactory.CreateText("Banner", sidebar, string.Empty, HubPalette.SmallSize, TextAlignmentOptions.BottomLeft, HubPalette.TextDim, fontAsset),
                new Vector2(0f, 0f),
                new Vector2(0f, 0f),
                new Vector2(18f, 18f),
                new Vector2(324f, 180f));
        }

        private static TextMeshProUGUI Place(
            TextMeshProUGUI text,
            Vector2 anchor,
            Vector2 pivot,
            Vector2 position,
            Vector2 size)
        {
            if (text == null)
            {
                return null;
            }

            RectTransform rect = text.rectTransform;
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            text.enableWordWrapping = true;
            return text;
        }
    }
}
