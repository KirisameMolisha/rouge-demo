using System.Collections.Generic;
using Rouge.Core.Data;
using Rouge.Hub.Services;
using Rouge.Save;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rouge.Hub.UI
{
    /// <summary>
    /// ▸ 模块：HubMercenaryPageUI（页签三：佣兵管理 · M4 重写为「名册 + 详情」双栏）。
    ///   为什么重写：旧版把名册、当前出战摘要、技能装配和疗养操作全塞在一列纵向滚动里，
    ///   名册行一多，「谁的技能有问题 / 谁该去疗养」只能靠横向读 7 个格子猜；
    ///   M4 拆出《疗养院》页后，本页只保留两条线：
    ///     · 左栏：名册（点行选中，状态用颜色区分，出战佣兵带标记）；
    ///     · 右栏：所选佣兵详情（基础信息 / 属性 / 技能装配 / 技能树占位 / 战绩占位 / 操作）。
    ///   技能装配从小页《技能装配》并入右栏，装配规则不变（Q 与 E 不能同技能、空槽用默认技能补齐、装配即保存）。
    ///   疗养已独立到《疗养院》页，本页不再提供「送往疗养」按钮，只在操作区给出跳转提示。
    ///   注意：佣兵存档只记录等级、经验、理智、腐化等字段，没有战斗基础属性，
    ///   因此右栏「基础属性」只展示存档字段与工作台加成，不编造生命/攻击数值。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HubMercenaryPageUI : HubPageBase
    {
        /// <summary>双栏区域固定高度：两列各自内部滚动，页面整体只保留一条纵向滚动条。</summary>
        private const float ColumnsHeight = 620f;

        private string selectedMercenaryId = string.Empty;
        private RectTransform rosterColumn;
        private RectTransform detailColumn;
        private RectTransform rosterContent;
        private RectTransform detailContent;

        public override HubTab Tab { get { return HubTab.Mercenaries; } }

        /// <summary>当前选中的佣兵 id（供 Wave 2 探针断言「点行 → 右栏切换」）。</summary>
        public string SelectedMercenaryId { get { return selectedMercenaryId; } }

        public RectTransform RosterContent { get { return rosterContent; } }

        public RectTransform DetailContent { get { return detailContent; } }

        /// <summary>左栏容器（Wave 2 探针可断言「名册 / 详情」两列都在）。</summary>
        public RectTransform RosterColumn { get { return rosterColumn; } }

        /// <summary>右栏容器（Wave 2 探针可断言双栏布局）。</summary>
        public RectTransform DetailColumn { get { return detailColumn; } }

        protected override void RefreshCore()
        {
            if (!IsBuilt)
            {
                EnsureBuiltLayout();
            }

            if (!EnsureService())
            {
                SetSubtitle(string.Empty);
                return;
            }

            HubDataService service = Data;
            // 旧场景里本页标题是「佣兵与疗养院」，页签改名后就地纠正，避免与页签文案错位。
            SetTitle(HubTabs.GetTitle(Tab));
            ResetContent();

            int total = 0;
            int available = 0;
            IReadOnlyList<SaveMercenary> mercenaries = service.Mercenaries;
            if (mercenaries != null)
            {
                for (int i = 0; i < mercenaries.Count; i++)
                {
                    SaveMercenary mercenary = mercenaries[i];
                    if (mercenary == null)
                    {
                        continue;
                    }

                    total++;
                    if (mercenary.CanDeploy())
                    {
                        available++;
                    }
                }
            }

            SetSubtitle(UIText.Format(
                ConfigUITexts.Hub.MercenarySubtitle,
                total,
                available,
                service.Supplies));

            EnsureSelection(service);
            BuildToolbar(service, available);
            BuildColumns(service);
        }

        // ── 选中状态 ──────────────────────────────────────────────────────────

        private void EnsureSelection(HubDataService service)
        {
            if (service.GetMercenary(selectedMercenaryId) != null)
            {
                return;
            }

            selectedMercenaryId = string.Empty;

            SaveMercenary active = service.GetMercenary(service.ActiveMercenaryId);
            if (active != null)
            {
                selectedMercenaryId = active.id;
                return;
            }

            IReadOnlyList<SaveMercenary> mercenaries = service.Mercenaries;
            if (mercenaries != null)
            {
                for (int i = 0; i < mercenaries.Count; i++)
                {
                    if (mercenaries[i] != null)
                    {
                        selectedMercenaryId = mercenaries[i].id;
                        return;
                    }
                }
            }
        }

        // ── 顶部工具条 ────────────────────────────────────────────────────────

        private void BuildToolbar(HubDataService service, int available)
        {
            HubEconomyConfigSO economy = service.Economy;
            int recruitCost = economy != null ? economy.RecruitCost : 0;
            bool canAfford = service.Supplies >= recruitCost;

            // 工具条只放按钮（右对齐）：提示文案改用整行 Hint，避免在窄栏里被省略号截断。
            RectTransform toolbar = HubUIFactory.CreateRow(Content, 44f, false, "MercenaryToolbar");
            HubUIFactory.AddCell(
                toolbar,
                "Spacer",
                string.Empty,
                0f,
                HubPalette.TextDim,
                TextAlignmentOptions.Left,
                fontAsset,
                HubPalette.SmallSize,
                1f);

            Button recruit = HubUIFactory.AddRowButton(
                toolbar,
                UIText.Format(ConfigUITexts.Hub.MercenaryRecruit, recruitCost),
                232f,
                canAfford ? HubPalette.ButtonAccent : HubPalette.ButtonDisabled,
                fontAsset,
                OnRecruit,
                18f,
                38f);
            recruit.interactable = canAfford;

            HubUIFactory.CreateHint(
                Content,
                canAfford
                    ? UIText.Format(ConfigUITexts.Hub.MercenaryRecruitHint, recruitCost)
                    : UIText.Format(ConfigUITexts.Hub.MercenaryRecruitHintPoor, recruitCost),
                fontAsset,
                canAfford ? HubPalette.TextDim : HubPalette.Warning,
                38f);

            if (available <= 0)
            {
                Button emergency = HubUIFactory.AddRowButton(
                    toolbar,
                    ConfigUITexts.Hub.MercenaryEmergencyRecruit,
                    176f,
                    HubPalette.ButtonDanger,
                    fontAsset,
                    OnEmergencyRecruit,
                    17f,
                    38f);
                emergency.interactable = true;
            }

            if (available <= 0)
            {
                HubUIFactory.CreateHint(
                    Content,
                    ConfigUITexts.Hub.MercenaryWarningNoMerc,
                    fontAsset,
                    HubPalette.Danger,
                    40f);
            }

            HubUIFactory.CreateHint(
                Content,
                ConfigUITexts.Hub.MercenaryOpsHint,
                fontAsset,
                HubPalette.TextFaint,
                34f);
        }

        // ── 双栏骨架 ──────────────────────────────────────────────────────────

        private void BuildColumns(HubDataService service)
        {
            RectTransform columns = HubUIFactory.CreateRect("MercenaryColumns", Content);
            LayoutElement columnsLayout = columns.gameObject.AddComponent<LayoutElement>();
            columnsLayout.minHeight = ColumnsHeight;
            columnsLayout.preferredHeight = ColumnsHeight;
            columnsLayout.flexibleHeight = 0f;

            HorizontalLayoutGroup layout = columns.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(0, 0, 0, 0);
            layout.spacing = 12f;
            layout.childAlignment = TextAnchor.UpperLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = true;

            rosterColumn = BuildColumnPanel(columns, "RosterColumn", 0.36f, 280f, ConfigUITexts.Hub.MercenaryRosterTitle, out rosterContent);
            detailColumn = BuildColumnPanel(columns, "DetailColumn", 0.64f, 480f, ConfigUITexts.Hub.MercenaryDetailTitle, out detailContent);

            BuildRoster(service);
            BuildDetail(service);
        }

        private RectTransform BuildColumnPanel(
            RectTransform parent,
            string name,
            float flexibleWidth,
            float minWidth,
            string title,
            out RectTransform scrollContent)
        {
            RectTransform column = HubUIFactory.CreateRect(name, parent);
            Image background = column.gameObject.AddComponent<Image>();
            background.color = HubPalette.Panel;
            background.raycastTarget = false;

            LayoutElement columnLayout = column.gameObject.AddComponent<LayoutElement>();
            columnLayout.minWidth = minWidth;
            columnLayout.flexibleWidth = flexibleWidth;
            columnLayout.minHeight = 320f;
            columnLayout.flexibleHeight = 1f;

            TextMeshProUGUI titleText = HubUIFactory.CreateText(
                "ColumnTitle",
                column,
                title,
                HubPalette.SectionSize,
                TextAlignmentOptions.Left,
                HubPalette.Accent,
                fontAsset,
                TextOverflowModes.Ellipsis);
            RectTransform titleRect = titleText.rectTransform;
            titleRect.anchorMin = new Vector2(0f, 1f);
            titleRect.anchorMax = new Vector2(1f, 1f);
            titleRect.pivot = new Vector2(0.5f, 1f);
            titleRect.anchoredPosition = new Vector2(0f, 0f);
            titleRect.sizeDelta = new Vector2(0f, 40f);

            ScrollRect scroll = HubUIFactory.CreateScrollView("Scroll", column, fontAsset, out scrollContent, 10, 8f);
            RectTransform scrollRect = scroll.GetComponent<RectTransform>();
            scrollRect.anchorMin = Vector2.zero;
            scrollRect.anchorMax = Vector2.one;
            scrollRect.pivot = new Vector2(0.5f, 0.5f);
            scrollRect.offsetMin = Vector2.zero;
            scrollRect.offsetMax = new Vector2(0f, -44f);

            return column;
        }

        // ── 左栏：名册 ────────────────────────────────────────────────────────

        private void BuildRoster(HubDataService service)
        {
            if (rosterContent == null)
            {
                return;
            }

            IReadOnlyList<SaveMercenary> mercenaries = service.Mercenaries;
            if (mercenaries == null || mercenaries.Count == 0)
            {
                HubUIFactory.CreateHint(
                    rosterContent,
                    ConfigUITexts.Hub.MercenaryRosterEmpty,
                    fontAsset,
                    HubPalette.Warning,
                    60f);
                return;
            }

            int index = 0;
            for (int i = 0; i < mercenaries.Count; i++)
            {
                SaveMercenary mercenary = mercenaries[i];
                if (mercenary == null)
                {
                    continue;
                }

                BuildRosterRow(service, mercenary, index);
                index++;
            }
        }

        private void BuildRosterRow(HubDataService service, SaveMercenary mercenary, int index)
        {
            bool isSelected = mercenary.id == selectedMercenaryId;
            bool isActive = mercenary.id == service.ActiveMercenaryId;

            RectTransform row = HubUIFactory.CreateRow(rosterContent, 58f, index % 2 == 1, "RosterRow_" + index);
            Image background = row.GetComponent<Image>();
            if (background != null)
            {
                background.color = isSelected
                    ? HubPalette.AccentSoft
                    : (index % 2 == 1 ? HubPalette.RowAlt : HubPalette.Row);
                background.raycastTarget = true;

                Button click = row.gameObject.AddComponent<Button>();
                click.targetGraphic = background;
                click.transition = Selectable.Transition.None;
                string capturedId = mercenary.id;
                click.onClick.AddListener(() => SelectMercenary(capturedId));
            }

            HubUIFactory.AddCell(
                row,
                "Name",
                isActive
                    ? UIText.Format(ConfigUITexts.Hub.MercenaryRosterActivePrefix, mercenary.name)
                    : mercenary.name,
                0f,
                isSelected ? HubPalette.Frame : (isActive ? HubPalette.Accent : HubPalette.Text),
                TextAlignmentOptions.Left,
                fontAsset,
                HubPalette.BodySize,
                1f,
                150f);

            HubUIFactory.AddCell(
                row,
                "Level",
                "Lv " + mercenary.level,
                48f,
                isSelected ? HubPalette.Frame : HubPalette.TextDim,
                TextAlignmentOptions.Center,
                fontAsset,
                HubPalette.SmallSize);

            HubUIFactory.AddCell(
                row,
                "Status",
                HubMercenaryFormat.StatusText(mercenary),
                112f,
                isSelected
                    ? Color.Lerp(HubMercenaryFormat.StatusColor(mercenary.status), HubPalette.Frame, 0.6f)
                    : HubMercenaryFormat.StatusColor(mercenary.status),
                TextAlignmentOptions.Left,
                fontAsset,
                HubPalette.SmallSize);

            string detailId = mercenary.id;
            Button detailButton = HubUIFactory.AddRowButton(
                row,
                ConfigUITexts.Hub.MercenaryDetailButton,
                60f,
                isSelected ? HubPalette.ButtonAccent : HubPalette.ButtonNormal,
                fontAsset,
                () => SelectMercenary(detailId),
                15f,
                32f);
            detailButton.interactable = !isSelected;
        }

        private void SelectMercenary(string mercenaryId)
        {
            if (string.IsNullOrEmpty(mercenaryId) || mercenaryId == selectedMercenaryId)
            {
                return;
            }

            selectedMercenaryId = mercenaryId;
            // 只重建本页（名册高亮 + 右栏内容），不触碰其它页签。
            Refresh();
        }

        // ── 右栏：详情 ────────────────────────────────────────────────────────

        private void BuildDetail(HubDataService service)
        {
            if (detailContent == null)
            {
                return;
            }

            SaveMercenary mercenary = service.GetMercenary(selectedMercenaryId);
            if (mercenary == null)
            {
                HubUIFactory.CreateHint(
                    detailContent,
                    ConfigUITexts.Hub.MercenaryNoSelection,
                    fontAsset,
                    HubPalette.TextFaint,
                    60f);
                return;
            }

            BuildDetailHeader(service, mercenary);
            BuildDetailAttributes(service, mercenary);
            BuildDetailSkills(service, mercenary);
            BuildDetailSkillTree(service, mercenary);
            BuildDetailHistory(mercenary);
            BuildDetailActions(service, mercenary);
        }

        private void BuildDetailHeader(HubDataService service, SaveMercenary mercenary)
        {
            bool isActive = mercenary.id == service.ActiveMercenaryId;
            HubUIFactory.CreateSectionHeader(detailContent, mercenary.name + (isActive ? ConfigUITexts.Hub.MercenaryActiveSuffix : string.Empty), out _);

            HubUIFactory.CreateHint(
                detailContent,
                "Lv " + mercenary.level + " · " + HubMercenaryFormat.StatusText(mercenary) + "\n" +
                HubMercenaryFormat.VitalsText(mercenary),
                fontAsset,
                isActive ? HubPalette.Accent : HubPalette.TextDim,
                60f,
                HubPalette.SmallSize);
        }

        private void BuildDetailAttributes(HubDataService service, SaveMercenary mercenary)
        {
            HubUIFactory.CreateSectionHeader(detailContent, ConfigUITexts.Hub.MercenarySectionBase, out _);

            AddAttributeRow(ConfigUITexts.Hub.MercenaryAttrLevel, UIText.Format(ConfigUITexts.Hub.MercenaryLevelValue, mercenary.level));
            AddAttributeRow(ConfigUITexts.Hub.MercenaryAttrStatus, HubMercenaryFormat.StatusText(mercenary), HubMercenaryFormat.StatusColor(mercenary.status));
            AddAttributeRow(ConfigUITexts.Hub.MercenaryAttrSanity, UIText.Format(ConfigUITexts.Hub.MercenaryValueOver100, mercenary.sanity));
            AddAttributeRow(ConfigUITexts.Hub.MercenaryAttrCorruption, UIText.Format(ConfigUITexts.Hub.MercenaryValueOver100, mercenary.corruption));
            AddAttributeRow(ConfigUITexts.Hub.MercenaryAttrCorruptionFloor, mercenary.permanentCorruptionFloor.ToString());
            AddAttributeRow(
                ConfigUITexts.Hub.MercenaryAttrSlot,
                mercenary.id == service.ActiveMercenaryId
                    ? ConfigUITexts.Hub.MercenarySlotActive
                    : ConfigUITexts.Hub.MercenarySlotInactive);
            AddAttributeRow(
                ConfigUITexts.Hub.MercenaryAttrMaxHp,
                UIText.Format(ConfigUITexts.Hub.MercenaryMaxHpValue, service.WorkshopMaxHpBonus),
                HubPalette.Success);
            AddAttributeRow(ConfigUITexts.Hub.MercenaryAttrAttack, ConfigUITexts.Hub.MercenaryUnrecorded, HubPalette.TextDim);
            AddAttributeRow(ConfigUITexts.Hub.MercenaryAttrMove, ConfigUITexts.Hub.MercenaryUnrecorded, HubPalette.TextDim);
            AddAttributeRow(
                ConfigUITexts.Hub.MercenaryAttrSellBonus,
                UIText.Format(ConfigUITexts.Hub.MercenarySellBonusValue, HubUIFactory.Percent(service.WorkshopSellBonusRatio)));

            HubUIFactory.CreateHint(
                detailContent,
                ConfigUITexts.Hub.MercenaryStatsHint,
                fontAsset,
                HubPalette.TextFaint,
                100f);
        }

        private void AddAttributeRow(string label, string value, Color? valueColor = null)
        {
            RectTransform row = HubUIFactory.CreateRow(detailContent, 44f, false, "Attr_" + label);
            Image background = row.GetComponent<Image>();
            if (background != null)
            {
                background.color = HubPalette.Row;
                background.raycastTarget = false;
            }

            HubUIFactory.AddCell(
                row,
                "Label",
                label,
                128f,
                HubPalette.TextFaint,
                TextAlignmentOptions.Left,
                fontAsset,
                HubPalette.SmallSize);

            HubUIFactory.AddCell(
                row,
                "Value",
                value,
                0f,
                valueColor ?? HubPalette.Text,
                TextAlignmentOptions.Left,
                fontAsset,
                HubPalette.SmallSize,
                1f);
        }

        // ── 右栏：技能装配 ────────────────────────────────────────────────────

        private void BuildDetailSkills(HubDataService service, SaveMercenary mercenary)
        {
            HubUIFactory.CreateSectionHeader(detailContent, ConfigUITexts.Hub.MercenarySectionSkills, out _);
            HubUIFactory.CreateHint(
                detailContent,
                ConfigUITexts.Hub.MercenarySkillsHint,
                fontAsset,
                HubPalette.TextFaint,
                68f);

            string qSkillId = NormalizeSlotSkillId(mercenary.equippedQSkillId);
            string eSkillId = NormalizeSlotSkillId(mercenary.equippedESkillId);
            BuildSkillSlotRow(ConfigUITexts.Hub.MercenaryKeyQ, qSkillId);
            BuildSkillSlotRow(ConfigUITexts.Hub.MercenaryKeyE, eSkillId);

            IReadOnlyList<string> skillIds = service.AvailableSkillIds;
            if (skillIds == null || skillIds.Count == 0)
            {
                HubUIFactory.CreateHint(
                    detailContent,
                    ConfigUITexts.Hub.MercenarySkillPoolEmpty,
                    fontAsset,
                    HubPalette.Danger,
                    42f);
                return;
            }

            HubUIFactory.CreateSectionHeader(detailContent, ConfigUITexts.Hub.MercenarySkillPool, out _);
            for (int i = 0; i < skillIds.Count; i++)
            {
                string skillId = skillIds[i];
                bool unlocked = service.IsSkillUnlockedForMercenary(mercenary.id, skillId);
                BuildSkillPoolRow(skillId, qSkillId, eSkillId, i, unlocked);
            }
        }

        /// <summary>槽位 id 只做去空白；空串是「未装配」，页面由 HubContentCatalog.GetSkillName 显示为「未装配」。</summary>
        private static string NormalizeSlotSkillId(string slotValue)
        {
            return slotValue != null ? slotValue.Trim() : string.Empty;
        }

        private void BuildSkillSlotRow(string slotLabel, string skillId)
        {
            RectTransform row = HubUIFactory.CreateRow(detailContent, 50f, false, "SkillSlot_" + slotLabel);
            HubUIFactory.AddCell(
                row,
                "Slot",
                slotLabel,
                72f,
                HubPalette.Accent,
                TextAlignmentOptions.Center,
                fontAsset,
                HubPalette.SmallSize);

            HubUIFactory.AddCell(
                row,
                "Skill",
                SkillName(skillId),
                0f,
                HubPalette.Text,
                TextAlignmentOptions.Left,
                fontAsset,
                HubPalette.BodySize,
                1f);

            SkillDefinitionSO skill = Catalog != null ? Catalog.GetSkill(skillId) : null;
            HubUIFactory.AddCell(
                row,
                "Info",
                skill != null ? (Catalog != null ? Catalog.DescribeSkill(skill) : string.Empty) : "—",
                0f,
                HubPalette.TextFaint,
                TextAlignmentOptions.Right,
                fontAsset,
                HubPalette.SmallSize,
                1.2f);
        }

        private void BuildSkillPoolRow(string skillId, string qSkillId, string eSkillId, int index, bool unlocked)
        {
            bool equippedQ = skillId == qSkillId;
            bool equippedE = skillId == eSkillId;
            bool equipped = equippedQ || equippedE;
            // 门禁以技能树解锁为准：未解锁技能即使旧档已装备，按钮也保持置灰，只展示当前装配状态。
            bool usable = unlocked;

            RectTransform row = HubUIFactory.CreateRow(detailContent, 52f, index % 2 == 1, "SkillPoolRow_" + index);

            SkillDefinitionSO skill = Catalog != null ? Catalog.GetSkill(skillId) : null;
            string suffix;
            if (!unlocked)
            {
                // 未解锁：按钮置灰，并在同一行显示门禁说明；旧档已装备时同时标注槽位，避免误以为配置丢失。
                string equippedSuffix = equippedQ && equippedE
                    ? ConfigUITexts.Hub.MercenaryEquippedBoth
                    : (equippedQ
                        ? ConfigUITexts.Hub.MercenaryEquippedQ
                        : (equippedE ? ConfigUITexts.Hub.MercenaryEquippedE : string.Empty));
                suffix = equippedSuffix + ConfigUITexts.Hub.MercenaryNeedUnlock;
            }
            else
            {
                suffix = equippedQ && equippedE
                    ? ConfigUITexts.Hub.MercenaryQeEquipped
                    : (equippedQ
                        ? ConfigUITexts.Hub.MercenaryEquippedQ
                        : (equippedE ? ConfigUITexts.Hub.MercenaryEquippedE : string.Empty));
            }

            // 技能池行只保留「名字 + 装配按钮」：右栏宽度有限，冷却/伤害改由槽位行展示，避免名称被挤成省略号。
            string skillName = skill != null && !string.IsNullOrEmpty(skill.displayName) ? skill.displayName : SkillName(skillId);
            HubUIFactory.AddCell(
                row,
                "Name",
                skillName + suffix,
                0f,
                !usable ? HubPalette.TextFaint : (equipped ? HubPalette.AccentSoft : HubPalette.Text),
                TextAlignmentOptions.Left,
                fontAsset,
                HubPalette.SmallSize,
                1f);

            string capturedSkillId = skillId;
            Button qButton = HubUIFactory.AddRowButton(
                row,
                ConfigUITexts.Hub.MercenaryAssignQ,
                80f,
                !usable || equippedQ ? HubPalette.ButtonDisabled : HubPalette.ButtonNormal,
                fontAsset,
                () => OnAssignSkill(capturedSkillId, true),
                16f,
                34f);
            qButton.interactable = usable && !equippedQ;

            Button eButton = HubUIFactory.AddRowButton(
                row,
                ConfigUITexts.Hub.MercenaryAssignE,
                80f,
                !usable || equippedE ? HubPalette.ButtonDisabled : HubPalette.ButtonNormal,
                fontAsset,
                () => OnAssignSkill(capturedSkillId, false),
                16f,
                34f);
            eButton.interactable = usable && !equippedE;
        }

        private void OnAssignSkill(string skillId, bool toQSlot)
        {
            HubDataService service = Data;
            if (service == null)
            {
                return;
            }

            SaveMercenary mercenary = service.GetMercenary(selectedMercenaryId);
            if (mercenary == null)
            {
                Toast(ConfigUITexts.Hub.MercenaryToastGone, true);
                RequestRefresh();
                return;
            }

            string qSkillId = NormalizeSlotSkillId(mercenary.equippedQSkillId);
            string eSkillId = NormalizeSlotSkillId(mercenary.equippedESkillId);
            if (toQSlot)
            {
                qSkillId = skillId;
            }
            else
            {
                eSkillId = skillId;
            }

            if (qSkillId == eSkillId)
            {
                Toast(ConfigUITexts.Hub.MercenaryToastSameSkill, true);
                return;
            }

            HubOperationResult result = service.AssignSkills(mercenary.id, qSkillId, eSkillId);
            Toast(result.Message, !result.Success);
            RequestRefresh();
        }

        // ── 右栏：真技能树进度（与战斗内 20 节点目录一致） ────────────────────

        // 与战斗内 SkillTreePlaceholderUI.ResolveBranchName 的分支归属保持一致：
        // u1 起为盾卫分支（u42 为盾系终极占位）；u3 起为剑术分支；
        // u4 起为圣光分支（u20 只依赖 u19/u21，归入圣光）；u9/u23/u36 需要剑术 + 圣光，归入汇聚。
        private static readonly string[] ShieldBranchNodeIds = { "u1", "u40", "u41", "u42" };
        private static readonly string[] SwordBranchNodeIds = { "u3", "u10", "u7", "u8", "u11" };
        private static readonly string[] HolyBranchNodeIds = { "u4", "u19", "u21", "u22", "u25", "u24", "u20" };
        private static readonly string[] ConvergeBranchNodeIds = { "u9", "u23", "u36" };

        private void BuildDetailSkillTree(HubDataService service, SaveMercenary mercenary)
        {
            IReadOnlyList<string> unlockedIds = service.GetUnlockedSkillNodeIds(mercenary.id);
            HashSet<string> unlocked = new HashSet<string>(System.StringComparer.Ordinal);
            for (int i = 0; i < unlockedIds.Count; i++)
            {
                if (string.IsNullOrEmpty(unlockedIds[i])) continue;
                if (SkillTreeCatalog.Contains(unlockedIds[i])) unlocked.Add(unlockedIds[i]);
            }

            int totalNodes = SkillTreeCatalog.NodeCount;
            int unlockedCount = unlocked.Count;
            int spentPoints = 0;
            for (int i = 0; i < SkillTreeCatalog.Nodes.Count; i++)
            {
                SkillTreeNodeDefinition node = SkillTreeCatalog.Nodes[i];
                if (node != null && unlocked.Contains(node.Id)) spentPoints += node.PointCost;
            }

            int earnedPoints = Mathf.Max(0, mercenary.skillKillExp) / SkillTreeCatalog.ExpPerSkillPoint;
            int availablePoints = Mathf.Max(0, earnedPoints - spentPoints);

            HubUIFactory.CreateSectionHeader(
                detailContent,
                UIText.Format(ConfigUITexts.Hub.MercenarySkilltreeProgress, unlockedCount, totalNodes),
                out _);
            HubUIFactory.CreateHint(
                detailContent,
                ConfigUITexts.Hub.MercenarySkilltreeHint,
                fontAsset,
                HubPalette.TextFaint,
                62f);

            AddAttributeRow(
                ConfigUITexts.Hub.MercenaryAttrPoints,
                UIText.Format(ConfigUITexts.Hub.MercenaryPointsValue, availablePoints, earnedPoints, spentPoints));
            AddAttributeRow(
                ConfigUITexts.Hub.MercenaryAttrKillExp,
                UIText.Format(ConfigUITexts.Hub.MercenaryKillExpValue, Mathf.Max(0, mercenary.skillKillExp), SkillTreeCatalog.ExpPerSkillPoint));
            AddAttributeRow(ConfigUITexts.Hub.MercenaryAttrCore, unlocked.Contains(SkillTreeCatalog.RootNodeId)
                ? ConfigUITexts.Hub.MercenaryCoreUnlocked
                : ConfigUITexts.Hub.MercenaryCoreLocked);
            AddAttributeRow(ConfigUITexts.Hub.MercenaryBranchShield, FormatNodeProgress(ShieldBranchNodeIds, unlocked, availablePoints, ShieldBranchNodeIds.Length));
            AddAttributeRow(ConfigUITexts.Hub.MercenaryBranchSword, FormatNodeProgress(SwordBranchNodeIds, unlocked, availablePoints, SwordBranchNodeIds.Length));
            AddAttributeRow(ConfigUITexts.Hub.MercenaryBranchHoly, FormatNodeProgress(HolyBranchNodeIds, unlocked, availablePoints, HolyBranchNodeIds.Length));
            AddAttributeRow(ConfigUITexts.Hub.MercenaryBranchConverge, FormatNodeProgress(ConvergeBranchNodeIds, unlocked, availablePoints, ConvergeBranchNodeIds.Length));
            AddAttributeRow(
                ConfigUITexts.Hub.MercenaryAttrPlaceholderNodes,
                UIText.Format(
                    ConfigUITexts.Hub.MercenaryPlaceholderNodesValue,
                    SkillTreeCatalog.PlaceholderNodeIds.Count,
                    string.Join(" / ", SkillTreeCatalog.PlaceholderNodeIds)));

            HubUIFactory.CreateHint(
                detailContent,
                UIText.Format(ConfigUITexts.Hub.MercenaryUnlockedList, BuildUnlockedNodeList(unlocked)),
                fontAsset,
                HubPalette.AccentSoft,
                96f);
        }

        private static string FormatNodeProgress(string[] nodeIds, HashSet<string> unlocked, int availablePoints, int total)
        {
            int unlockedCount = 0;
            int unlockableCount = 0;
            int affordableMissing = 0;
            int reachableCount = 0;
            for (int i = 0; i < nodeIds.Length; i++)
            {
                string nodeId = nodeIds[i];
                SkillTreeNodeDefinition node = SkillTreeCatalog.GetNode(nodeId);
                bool placeholder = node == null || node.IsPlaceholder;
                if (!placeholder) reachableCount++;

                if (unlocked.Contains(nodeId))
                {
                    unlockedCount++;
                    continue;
                }

                if (placeholder || node.IsRoot) continue;

                bool prerequisitesMet = true;
                IReadOnlyList<string> prerequisites = node.Prerequisites;
                for (int k = 0; k < prerequisites.Count; k++)
                {
                    if (!unlocked.Contains(prerequisites[k]))
                    {
                        prerequisitesMet = false;
                        break;
                    }
                }

                if (!prerequisitesMet) continue;
                if (node.PointCost > availablePoints) affordableMissing++;
                else unlockableCount++;
            }

            string state;
            if (reachableCount > 0 && unlockedCount >= reachableCount)
            {
                state = ConfigUITexts.Hub.MercenaryStateDone;
            }
            else if (unlockableCount > 0)
            {
                state = UIText.Format(ConfigUITexts.Hub.MercenaryStateUnlockable, unlockableCount);
            }
            else if (affordableMissing > 0)
            {
                state = ConfigUITexts.Hub.MercenaryStateNoPoints;
            }
            else
            {
                state = ConfigUITexts.Hub.MercenaryStatePrereq;
            }

            string placeholderNote = total > reachableCount
                ? UIText.Format(ConfigUITexts.Hub.MercenaryPlaceholderNote, total - reachableCount)
                : string.Empty;
            return UIText.Format(
                ConfigUITexts.Hub.MercenaryNodeProgress,
                unlockedCount,
                reachableCount,
                placeholderNote,
                state);
        }

        private static string BuildUnlockedNodeList(HashSet<string> unlocked)
        {
            if (unlocked.Count == 0) return ConfigUITexts.Hub.MercenaryUnlockedEmpty;

            System.Text.StringBuilder builder = new System.Text.StringBuilder();
            for (int i = 0; i < SkillTreeCatalog.Nodes.Count; i++)
            {
                SkillTreeNodeDefinition node = SkillTreeCatalog.Nodes[i];
                if (node == null || !unlocked.Contains(node.Id)) continue;
                if (builder.Length > 0) builder.Append("、");
                builder.Append(node.DisplayName);
            }

            return builder.ToString();
        }

        // ── 右栏：战绩（占位说明） ────────────────────────────────────────────

        private void BuildDetailHistory(SaveMercenary mercenary)
        {
            HubUIFactory.CreateSectionHeader(detailContent, ConfigUITexts.Hub.MercenarySectionHistory, out _);
            HubUIFactory.CreateHint(
                detailContent,
                ConfigUITexts.Hub.MercenaryHistoryHint,
                fontAsset,
                HubPalette.TextFaint,
                68f);
            AddAttributeRow(ConfigUITexts.Hub.MercenaryAttrRecovery, mercenary.status == MercenaryStatus.Recovering
                ? (mercenary.recoveryRunsRemaining > 0
                    ? UIText.Format(ConfigUITexts.Hub.MercenaryRecoveryRuns, mercenary.recoveryRunsRemaining)
                    : ConfigUITexts.Hub.MercenaryReturning)
                : ConfigUITexts.Common.PlaceholderDash);
            AddAttributeRow(ConfigUITexts.Hub.MercenaryAttrTotalExp, mercenary.experience.ToString());
        }

        // ── 右栏：操作 ────────────────────────────────────────────────────────

        private void BuildDetailActions(HubDataService service, SaveMercenary mercenary)
        {
            HubUIFactory.CreateSectionHeader(detailContent, ConfigUITexts.Hub.MercenarySectionActions, out _);

            bool canDeploy = mercenary.CanDeploy() && mercenary.id != service.ActiveMercenaryId;
            bool canDismiss = mercenary.status == MercenaryStatus.Available || mercenary.status == MercenaryStatus.Recovering;
            // M7：真实死亡即永久丧失，旧档残留条目允许走“除名”清理；新档真死佣兵在结算时已移除。
            bool canPurge = mercenary.status == MercenaryStatus.Insane
                || mercenary.status == MercenaryStatus.Usurped
                || mercenary.status == MercenaryStatus.Dead;
            bool isActive = mercenary.id == service.ActiveMercenaryId;

            string capturedId = mercenary.id;
            string capturedName = mercenary.name;

            BuildActionRow(
                isActive ? ConfigUITexts.Hub.MercenaryActionActive : ConfigUITexts.Hub.MercenaryActionSetActive,
                HubPalette.ButtonAccent,
                () => OnSetActive(capturedId, capturedName),
                canDeploy,
                isActive
                    ? ConfigUITexts.Hub.MercenaryHintAlreadyActive
                    : (canDeploy
                        ? ConfigUITexts.Hub.MercenaryHintSetActive
                        : UIText.Format(ConfigUITexts.Hub.MercenaryHintCannotDeploy, HubMercenaryFormat.DeployBlockedReason(mercenary))));

            BuildActionRow(
                ConfigUITexts.Hub.MercenaryActionDismiss,
                HubPalette.ButtonNormal,
                () => OnDismiss(capturedId, capturedName),
                canDismiss,
                canDismiss ? ConfigUITexts.Hub.MercenaryHintDismiss : ConfigUITexts.Hub.MercenaryHintDismissBlocked);

            string purgeHint;
            if (mercenary.status == MercenaryStatus.Dead)
            {
                purgeHint = "真实死亡：永久丧失，仅可清理名册（不可恢复）。";
            }
            else
            {
                purgeHint = canPurge ? ConfigUITexts.Hub.MercenaryHintPurge : ConfigUITexts.Hub.MercenaryHintPurgeBlocked;
            }

            BuildActionRow(
                ConfigUITexts.Hub.MercenaryActionPurge,
                HubPalette.ButtonDanger,
                () => OnPurge(capturedId, capturedName),
                canPurge,
                purgeHint);

            HubUIFactory.CreateHint(
                detailContent,
                ConfigUITexts.Hub.MercenaryHintSanatorium,
                fontAsset,
                HubPalette.TextFaint,
                96f);
        }

        private void BuildActionRow(string label, Color color, UnityEngine.Events.UnityAction onClick, bool interactable, string hint)
        {
            RectTransform row = HubUIFactory.CreateRow(detailContent, 46f, false, "Action_" + label);
            Button button = HubUIFactory.AddRowButton(
                row,
                label,
                148f,
                interactable ? color : HubPalette.ButtonDisabled,
                fontAsset,
                onClick,
                17f,
                36f);
            button.interactable = interactable;

            HubUIFactory.AddCell(
                row,
                "Hint",
                hint,
                0f,
                interactable ? HubPalette.TextFaint : HubPalette.TextDim,
                TextAlignmentOptions.Left,
                fontAsset,
                HubPalette.SmallSize,
                1f);
        }

        // ── 操作实现 ──────────────────────────────────────────────────────────

        private void OnRecruit()
        {
            HubDataService service = Data;
            if (service == null)
            {
                return;
            }

            HubRecruitResult result = service.RecruitMercenary();
            if (!result.Success &&
                result.Error == HubError.InsufficientSupplies &&
                service.GetFirstAvailableMercenary() == null)
            {
                result = service.EnsureDebtEmergencyRecruit();
            }

            if (result.Success)
            {
                selectedMercenaryId = result.MercenaryId;
            }

            Toast(result.Message, !result.Success);
            RequestRefresh();
        }

        private void OnEmergencyRecruit()
        {
            HubDataService service = Data;
            if (service == null)
            {
                return;
            }

            HubRecruitResult result = service.EnsureDebtEmergencyRecruit();
            if (result.Success)
            {
                selectedMercenaryId = result.MercenaryId;
            }

            Toast(result.Message, !result.Success);
            RequestRefresh();
        }

        private void OnSetActive(string mercenaryId, string mercenaryName)
        {
            HubDataService service = Data;
            if (service == null)
            {
                return;
            }

            HubOperationResult result = service.SetActiveMercenary(mercenaryId);
            Toast(result.Success ? UIText.Format(ConfigUITexts.Hub.MercenaryToastActiveSet, mercenaryName) : result.Message, !result.Success);
            RequestRefresh();
        }

        private void OnDismiss(string mercenaryId, string mercenaryName)
        {
            HubDataService service = Data;
            if (service == null)
            {
                return;
            }

            Confirm(
                ConfigUITexts.Hub.MercenaryDismissTitle,
                UIText.Format(ConfigUITexts.Hub.MercenaryDismissBody, mercenaryName),
                ConfigUITexts.Hub.MercenaryDismissOk,
                ConfigUITexts.Common.Cancel,
                () =>
                {
                    HubOperationResult result = service.DismissMercenary(mercenaryId);
                    Toast(result.Message, !result.Success);
                    RequestRefresh();
                });
        }

        private void OnPurge(string mercenaryId, string mercenaryName)
        {
            HubDataService service = Data;
            if (service == null)
            {
                return;
            }

            Confirm(
                ConfigUITexts.Hub.MercenaryPurgeTitle,
                UIText.Format(ConfigUITexts.Hub.MercenaryPurgeBody, mercenaryName),
                ConfigUITexts.Hub.MercenaryPurgeOk,
                ConfigUITexts.Common.Cancel,
                () =>
                {
                    HubOperationResult result = service.PurgeMercenary(mercenaryId);
                    Toast(result.Message, !result.Success);
                    RequestRefresh();
                });
        }
    }
}
