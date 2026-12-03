using System.Collections.Generic;
using Rouge.Core.Data;
using Rouge.Hub.Services;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rouge.Hub.UI
{
    /// <summary>
    /// ▸ 模块：HubWorkshopPageUI（页签二：工作台）。
    ///   四行强化：最大生命强化、仓库变现加成、背包扩充、随身槽扩充。
    ///   前两项可用（等级 / 上限 / 效果 / 下一级费用 / 升级按钮齐全）；
    ///   后两项是 GDD 里的占位符（<see cref="WorkshopUpgradeDefinition.isPlaceholderDisabled"/>），
    ///   M4 统一口径为「占位符」：整行深灰底 + 费用显示「—」 + 按钮文案「占位符」且 interactable=false +
    ///   效果列明写占位原因；回调里再拦一次并明确告知「未扣除任何物资」——
    ///   即使自动化探针强行 Invoke，也不会扣物资（服务端同样会拒绝 PlaceholderDisabled）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HubWorkshopPageUI : HubPageBase
    {
        public override HubTab Tab { get { return HubTab.Workshop; } }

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
            ResetContent();

            SetSubtitle(UIText.Format(
                ConfigUITexts.Hub.WorkshopSubtitle,
                service.WorkshopMaxHpBonus,
                HubUIFactory.Percent(service.WorkshopSellBonusRatio, false),
                service.Supplies));

            HubUIFactory.CreateHint(
                Content,
                ConfigUITexts.Hub.WorkshopHint,
                fontAsset,
                HubPalette.TextFaint,
                62f);

            IReadOnlyList<HubWorkshopUpgradeView> upgrades = service.GetWorkshopUpgrades();
            if (upgrades == null || upgrades.Count == 0)
            {
                HubUIFactory.CreateHint(Content, ConfigUITexts.Hub.WorkshopEmpty, fontAsset, HubPalette.Danger, 46f);
                return;
            }

            for (int i = 0; i < upgrades.Count; i++)
            {
                BuildUpgradeRow(upgrades[i], i);
            }
        }

        private void BuildUpgradeRow(HubWorkshopUpgradeView view, int index)
        {
            if (view == null)
            {
                return;
            }

            bool disabled = view.isDisabled;
            bool maxLevel = view.isMaxLevel;
            Color rowColor = disabled ? HubPalette.RowDisabled : (index % 2 == 1 ? HubPalette.RowAlt : HubPalette.Row);

            RectTransform row = HubUIFactory.CreateRow(Content, 78f, index % 2 == 1, "WorkshopRow_" + index);
            var image = row.GetComponent<Image>();
            if (image != null)
            {
                image.color = rowColor;
            }

            HubUIFactory.AddCell(
                row,
                "Name",
                view.displayName,
                300f,
                disabled ? HubPalette.TextFaint : HubPalette.Text,
                TextAlignmentOptions.Left,
                fontAsset);

            HubUIFactory.AddCell(
                row,
                "Level",
                "Lv " + view.level + " / " + view.maxLevel,
                126f,
                maxLevel ? HubPalette.Warning : HubPalette.TextDim,
                TextAlignmentOptions.Center,
                fontAsset);

            string effectText;
            if (disabled)
            {
                effectText = UIText.Format(
                    ConfigUITexts.Hub.WorkshopDisabledEffect,
                    string.IsNullOrEmpty(view.disabledReason) ? ConfigUITexts.Hub.WorkshopDisabledReason : view.disabledReason);
            }
            else
            {
                effectText = DescribeEffect(view);
            }

            HubUIFactory.AddCell(
                row,
                "Effect",
                effectText,
                0f,
                disabled ? HubPalette.TextFaint : HubPalette.TextDim,
                TextAlignmentOptions.Left,
                fontAsset,
                HubPalette.SmallSize,
                1f);

            string costText;
            if (disabled)
            {
                costText = ConfigUITexts.Common.PlaceholderDash;
            }
            else if (maxLevel)
            {
                costText = ConfigUITexts.Hub.WorkshopMaxLevel;
            }
            else
            {
                costText = UIText.Format(ConfigUITexts.Hub.WorkshopCost, view.nextCost);
            }

            HubUIFactory.AddCell(
                row,
                "Cost",
                costText,
                130f,
                maxLevel ? HubPalette.Warning : HubPalette.AccentSoft,
                TextAlignmentOptions.Right,
                fontAsset);

            string buttonLabel = disabled
                ? ConfigUITexts.Hub.WorkshopPlaceholder
                : (maxLevel
                    ? ConfigUITexts.Hub.WorkshopMaxLevel
                    : UIText.Format(ConfigUITexts.Hub.WorkshopUpgrade, view.nextCost));
            Color buttonColor = disabled ? HubPalette.ButtonDisabled : (maxLevel ? HubPalette.ButtonNormal : HubPalette.ButtonAccent);

            HubWorkshopUpgradeView captured = view;
            Button upgradeButton = HubUIFactory.AddRowButton(
                row,
                buttonLabel,
                150f,
                buttonColor,
                fontAsset,
                () => OnUpgrade(captured),
                18f,
                42f);

            upgradeButton.interactable = !disabled && !maxLevel;
        }

        /// <summary>按强化 id 生成中文效果说明（数值直接取自经济配置，避免界面与数据写死两处）。</summary>
        private static string DescribeEffect(HubWorkshopUpgradeView view)
        {
            switch (view.id)
            {
                case HubEconomyConfigSO.UpgradeMaxHp:
                    return UIText.Format(
                        ConfigUITexts.Hub.WorkshopEffectHp,
                        Mathf.RoundToInt(view.valuePerLevel),
                        Mathf.RoundToInt(view.valuePerLevel * view.level));
                case HubEconomyConfigSO.UpgradeSellBonus:
                    return UIText.Format(
                        ConfigUITexts.Hub.WorkshopEffectSell,
                        HubUIFactory.Percent(view.valuePerLevel, false),
                        HubUIFactory.Percent(view.valuePerLevel * view.level));
                default:
                    return string.IsNullOrEmpty(view.description)
                        ? UIText.Format(ConfigUITexts.Hub.WorkshopEffectGeneric, view.valuePerLevel.ToString("0.##"))
                        : view.description;
            }
        }

        private void OnUpgrade(HubWorkshopUpgradeView view)
        {
            if (view == null)
            {
                return;
            }

            if (view.isDisabled)
            {
                Toast(UIText.Format(ConfigUITexts.Hub.WorkshopToastPlaceholder, view.displayName), true);
                return;
            }

            HubDataService service = Data;
            if (service == null)
            {
                return;
            }

            if (view.isMaxLevel)
            {
                Toast(UIText.Format(ConfigUITexts.Hub.WorkshopToastMax, view.displayName), true);
                return;
            }

            HubOperationResult result = service.PurchaseWorkshopUpgrade(view.id);
            Toast(result.Message, !result.Success);
            RequestRefresh();
        }
    }
}
