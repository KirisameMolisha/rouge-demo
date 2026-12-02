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

            SetSubtitle(
                "生命加成 +" + service.WorkshopMaxHpBonus +
                " · 变现加成 " + HubUIFactory.Percent(service.WorkshopSellBonusRatio, false) +
                " · 现有 " + service.Supplies + " 物资");

            HubUIFactory.CreateHint(
                Content,
                "工作台强化永久生效，并作用于之后的所有下潜。标为【占位符】的强化（背包扩充 / 随身槽扩充）本版本仅占位：\n不显示费用、按钮置灰，点击也不会扣除任何物资；开放时间以版本记录为准。",
                fontAsset,
                HubPalette.TextFaint,
                62f);

            IReadOnlyList<HubWorkshopUpgradeView> upgrades = service.GetWorkshopUpgrades();
            if (upgrades == null || upgrades.Count == 0)
            {
                HubUIFactory.CreateHint(Content, "工作台暂无可用强化（经济配置缺少 workshopUpgrades）。", fontAsset, HubPalette.Danger, 46f);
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
                effectText = "占位符 · " +
                             (string.IsNullOrEmpty(view.disabledReason) ? "该强化暂未开放" : view.disabledReason) +
                             "；本版本不开放，升级按钮置灰。";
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
                costText = "—";
            }
            else if (maxLevel)
            {
                costText = "已满级";
            }
            else
            {
                costText = view.nextCost + " 物资";
            }

            HubUIFactory.AddCell(
                row,
                "Cost",
                costText,
                130f,
                maxLevel ? HubPalette.Warning : HubPalette.AccentSoft,
                TextAlignmentOptions.Right,
                fontAsset);

            string buttonLabel = disabled ? "占位符" : (maxLevel ? "已满级" : "升级 · " + view.nextCost);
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
                    return "每级 +" + Mathf.RoundToInt(view.valuePerLevel) + " 最大生命（当前累计 +" +
                           Mathf.RoundToInt(view.valuePerLevel * view.level) + "）";
                case HubEconomyConfigSO.UpgradeSellBonus:
                    return "每级 +" + HubUIFactory.Percent(view.valuePerLevel, false) +
                           " 仓库变现收益（当前累计 " +
                           HubUIFactory.Percent(view.valuePerLevel * view.level) + "）";
                default:
                    return string.IsNullOrEmpty(view.description)
                        ? "每级 +" + view.valuePerLevel.ToString("0.##")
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
                Toast("《" + view.displayName + "》为占位符，本版本尚未开放；未扣除任何物资。", true);
                return;
            }

            HubDataService service = Data;
            if (service == null)
            {
                return;
            }

            if (view.isMaxLevel)
            {
                Toast("《" + view.displayName + "》已达等级上限。", true);
                return;
            }

            HubOperationResult result = service.PurchaseWorkshopUpgrade(view.id);
            Toast(result.Message, !result.Success);
            RequestRefresh();
        }
    }
}
