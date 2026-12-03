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
    /// ▸ 模块：HubWarehousePageUI（页签一：仓库与商店）。
    ///   包含三块：
    ///   1) 仓库：逐格显示名称 / 数量 / 单件卖价，支持单卖与整堆卖；顶部「一键全部变现」显示预计总价，
    ///      并把「欠债佣兵扣缴 50% 收益」的规则写在按钮与提示里（单卖 100% 入账，见 HubDataService.SellItem）；
    ///   2) 商店：治疗药水 / 理智补剂 / 净化药剂 三件必需品，显示单价与效果；
    ///      随身槽放不下时弹「是否放入主背包」确认（对应 HubError.NeedsConfirmation，此时服务尚未扣费）；
    ///   3) 战前预装：显示 preRunLoadoutItems 的位置与数量，退回按买价全额退款（HubDataService.ReturnPreRunItem）。
    ///   所有写操作都由服务内部落盘并广播 Changed，页面只负责重绘。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HubWarehousePageUI : HubPageBase
    {
        public override HubTab Tab { get { return HubTab.Warehouse; } }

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

            int warehouseCount = service.WarehouseItems != null ? service.WarehouseItems.Count : 0;
            int liquidation = service.GetWarehouseLiquidationValue();
            SetSubtitle(UIText.Format(
                ConfigUITexts.Hub.WarehouseSubtitle,
                warehouseCount,
                liquidation,
                service.Supplies));

            BuildWarehouseSection(service, liquidation);
            BuildShopSection(service);
            BuildLoadoutSection(service);
        }

        // ── 仓库 ───────────────────────────────────────────────────────────────

        private void BuildWarehouseSection(HubDataService service, int liquidation)
        {
            TextMeshProUGUI title;
            RectTransform header = HubUIFactory.CreateSectionHeader(Content, ConfigUITexts.Hub.WarehouseSection, out title);

            string sellAllLabel = liquidation > 0
                ? UIText.Format(ConfigUITexts.Hub.WarehouseSellAllAmount, liquidation)
                : ConfigUITexts.Hub.WarehouseSellAll;

            Button sellAllButton = HubUIFactory.AddRowButton(
                header,
                sellAllLabel,
                300f,
                liquidation > 0 ? HubPalette.ButtonAccent : HubPalette.ButtonDisabled,
                fontAsset,
                () => OnSellAll(liquidation),
                18f,
                36f);
            sellAllButton.interactable = liquidation > 0;

            int debtAmount = service.DebtAmount;
            float repayRatio = service.Economy != null ? service.Economy.DebtRepayRatio : 0.5f;
            if (debtAmount > 0)
            {
                HubUIFactory.CreateHint(
                    Content,
                    UIText.Format(
                        ConfigUITexts.Hub.WarehouseDebtHint,
                        debtAmount,
                        HubUIFactory.Percent(repayRatio)),
                    fontAsset,
                    HubPalette.Warning,
                    68f);
            }
            else
            {
                HubUIFactory.CreateHint(
                    Content,
                    ConfigUITexts.Hub.WarehouseHint,
                    fontAsset,
                    HubPalette.TextFaint,
                    40f);
            }

            IReadOnlyList<SaveItemStack> stacks = service.WarehouseItems;
            if (stacks == null || stacks.Count == 0)
            {
                HubUIFactory.CreateHint(Content, ConfigUITexts.Hub.WarehouseEmpty, fontAsset, HubPalette.TextDim, 46f);
                return;
            }

            for (int i = 0; i < stacks.Count; i++)
            {
                SaveItemStack stack = stacks[i];
                if (stack == null || stack.IsEmpty())
                {
                    continue;
                }

                ItemDefinitionSO item = Catalog != null ? Catalog.GetItem(stack.itemId) : null;
                int unitPrice = service.GetSellUnitPrice(stack.itemId);
                int stackPrice = service.GetWarehouseSellPrice(i);
                bool sellable = item != null && unitPrice > 0;

                RectTransform row = HubUIFactory.CreateRow(Content, 54f, i % 2 == 1, "WarehouseRow_" + i);
                if (!sellable)
                {
                    var rowImage = row.GetComponent<Image>();
                    if (rowImage != null)
                    {
                        rowImage.color = HubPalette.RowDisabled;
                    }
                }

                HubUIFactory.AddCell(
                    row,
                    "Name",
                    ItemName(stack.itemId),
                    0f,
                    sellable ? HubPalette.Text : HubPalette.TextFaint,
                    TextAlignmentOptions.Left,
                    fontAsset,
                    HubPalette.BodySize,
                    1f,
                    160f);

                HubUIFactory.AddCell(
                    row,
                    "Count",
                    "x" + stack.count,
                    76f,
                    HubPalette.TextDim,
                    TextAlignmentOptions.Center,
                    fontAsset);

                HubUIFactory.AddCell(
                    row,
                    "UnitPrice",
                    sellable
                        ? UIText.Format(ConfigUITexts.Hub.WarehouseUnitPrice, unitPrice)
                        : ConfigUITexts.Hub.WarehouseNoPrice,
                    130f,
                    HubPalette.AccentSoft,
                    TextAlignmentOptions.Right,
                    fontAsset);

                int index = i;
                int count = stack.count;
                Button sellButton = HubUIFactory.AddRowButton(
                    row,
                    ConfigUITexts.Hub.WarehouseSell,
                    88f,
                    HubPalette.ButtonNormal,
                    fontAsset,
                    () => OnSell(index, 1),
                    18f,
                    36f);
                sellButton.interactable = sellable;

                if (count > 1)
                {
                    Button sellStackButton = HubUIFactory.AddRowButton(
                        row,
                        UIText.Format(ConfigUITexts.Hub.WarehouseSellStack, stackPrice),
                        118f,
                        HubPalette.ButtonNormal,
                        fontAsset,
                        () => OnSell(index, count),
                        17f,
                        36f);
                    sellStackButton.interactable = sellable;
                }
            }
        }

        private void OnSell(int warehouseIndex, int count)
        {
            HubDataService service = Data;
            if (service == null)
            {
                return;
            }

            HubSellResult result = service.SellItem(warehouseIndex, count);
            Toast(result.Message, !result.Success);
            RequestRefresh();
        }

        private void OnSellAll(int expectedValue)
        {
            HubDataService service = Data;
            if (service == null)
            {
                return;
            }

            if (expectedValue <= 0)
            {
                Toast(ConfigUITexts.Hub.WarehouseToastEmpty, true);
                return;
            }

            int debtAmount = service.DebtAmount;
            if (debtAmount > 0)
            {
                float repayRatio = service.Economy != null ? service.Economy.DebtRepayRatio : 0.5f;
                Confirm(
                    ConfigUITexts.Hub.WarehouseSellAllTitle,
                    UIText.Format(ConfigUITexts.Hub.WarehouseSellAllBody, expectedValue, debtAmount, HubUIFactory.Percent(repayRatio)),
                    ConfigUITexts.Hub.WarehouseSellAllOk,
                    ConfigUITexts.Hub.WarehouseCancel,
                    () =>
                    {
                        HubSellResult result = service.SellAll();
                        Toast(result.Message, !result.Success);
                        RequestRefresh();
                    });
                return;
            }

            HubSellResult sellResult = service.SellAll();
            Toast(sellResult.Message, !sellResult.Success);
            RequestRefresh();
        }

        /// <summary>物品的真实存档 id：优先 SO 的 id，其次资产名（老资产可能没填 id）。</summary>
        private static string ResolveItemId(ItemDefinitionSO item, string fallbackKey)
        {
            if (item == null)
            {
                return fallbackKey;
            }

            if (!string.IsNullOrEmpty(item.Id))
            {
                return item.Id;
            }

            return string.IsNullOrEmpty(item.name) ? fallbackKey : item.name;
        }

        // ── 商店 ───────────────────────────────────────────────────────────────

        private void BuildShopSection(HubDataService service)
        {
            TextMeshProUGUI title;
            HubUIFactory.CreateSectionHeader(Content, ConfigUITexts.Hub.WarehouseShopSection, out title);

            HubUIFactory.CreateHint(
                Content,
                UIText.Format(
                    ConfigUITexts.Hub.WarehouseShopHint,
                    Mathf.RoundToInt(service.Economy.BuyPriceRatio * 100f)),
                fontAsset,
                HubPalette.TextFaint,
                40f);

            string[] keys = HubShopDefaults.ItemAssetNames;
            for (int i = 0; i < keys.Length; i++)
            {
                ItemDefinitionSO item = Catalog != null ? Catalog.GetItem(keys[i]) : null;
                int price = item != null ? service.GetBuyUnitPrice(ResolveItemId(item, keys[i])) : 0;
                bool affordable = item != null && service.Supplies >= price && price > 0;

                RectTransform row = HubUIFactory.CreateRow(Content, 58f, i % 2 == 0, "ShopRow_" + i);
                HubUIFactory.AddCell(
                    row,
                    "Name",
                    item != null
                        ? item.displayName
                        : UIText.Format(ConfigUITexts.Hub.WarehouseItemMissing, keys[i]),
                    240f,
                    item != null ? HubPalette.Text : HubPalette.Danger,
                    TextAlignmentOptions.Left,
                    fontAsset);

                HubUIFactory.AddCell(
                    row,
                    "Description",
                    item != null && Catalog != null
                        ? Catalog.DescribeItem(item)
                        : ConfigUITexts.Hub.WarehouseItemMissingDesc,
                    0f,
                    HubPalette.TextDim,
                    TextAlignmentOptions.Left,
                    fontAsset,
                    HubPalette.SmallSize,
                    1f);

                HubUIFactory.AddCell(
                    row,
                    "Price",
                    item != null
                        ? UIText.Format(ConfigUITexts.Hub.WarehousePrice, price)
                        : ConfigUITexts.Common.PlaceholderDash,
                    120f,
                    affordable ? HubPalette.Accent : HubPalette.Danger,
                    TextAlignmentOptions.Right,
                    fontAsset);

                ItemDefinitionSO captured = item;
                Button buyButton = HubUIFactory.AddRowButton(
                    row,
                    ConfigUITexts.Hub.WarehouseBuy,
                    104f,
                    affordable ? HubPalette.ButtonAccent : HubPalette.ButtonDisabled,
                    fontAsset,
                    () => OnBuy(captured),
                    18f,
                    38f);
                buyButton.interactable = affordable;
            }
        }

        private void OnBuy(ItemDefinitionSO item)
        {
            HubDataService service = Data;
            if (service == null)
            {
                return;
            }

            if (item == null)
            {
                Toast(ConfigUITexts.Hub.WarehouseToastBuyMissing, true);
                return;
            }

            string itemId = ResolveItemId(item, item.name);
            if (string.IsNullOrEmpty(itemId))
            {
                Toast(ConfigUITexts.Hub.WarehouseToastBuyNoId, true);
                return;
            }

            HubPurchaseResult result = service.PurchaseItem(itemId, 1, false);
            if (result.Success)
            {
                Toast(result.Message);
                RequestRefresh();
                return;
            }

            if (result.Error == HubError.NeedsConfirmation)
            {
                string pendingItemId = itemId;
                Confirm(
                    ConfigUITexts.Hub.WarehouseCarryFullTitle,
                    result.Message + ConfigUITexts.Hub.WarehouseCarryFullTail,
                    ConfigUITexts.Hub.WarehouseCarryFullOk,
                    ConfigUITexts.Common.Cancel,
                    () =>
                    {
                        HubPurchaseResult forced = service.PurchaseItem(pendingItemId, 1, true);
                        Toast(forced.Message, !forced.Success);
                        RequestRefresh();
                    });
                return;
            }

            Toast(result.Message, true);
            RequestRefresh();
        }

        // ── 战前预装 ───────────────────────────────────────────────────────────

        private void BuildLoadoutSection(HubDataService service)
        {
            TextMeshProUGUI title;
            RectTransform header = HubUIFactory.CreateSectionHeader(Content, ConfigUITexts.Hub.WarehouseLoadoutSection, out title);

            IReadOnlyList<SaveItemStack> loadout = service.PreRunLoadoutItems;
            int loadoutCount = loadout != null ? loadout.Count : 0;

            if (loadoutCount > 0)
            {
                Button returnAllButton = HubUIFactory.AddRowButton(
                    header,
                    ConfigUITexts.Hub.WarehouseReturnAll,
                    190f,
                    HubPalette.ButtonNormal,
                    fontAsset,
                    OnReturnAllLoadout,
                    18f,
                    36f);
                returnAllButton.interactable = true;
            }

            HubUIFactory.CreateHint(
                Content,
                ConfigUITexts.Hub.WarehouseLoadoutHint,
                fontAsset,
                HubPalette.TextFaint,
                40f);

            if (loadoutCount == 0)
            {
                HubUIFactory.CreateHint(Content, ConfigUITexts.Hub.WarehouseLoadoutEmpty, fontAsset, HubPalette.TextDim, 46f);
                return;
            }

            for (int i = 0; i < loadout.Count; i++)
            {
                SaveItemStack stack = loadout[i];
                if (stack == null || stack.IsEmpty())
                {
                    continue;
                }

                ItemDefinitionSO item = Catalog != null ? Catalog.GetItem(stack.itemId) : null;
                int refundUnit = item != null ? service.GetBuyUnitPrice(ResolveItemId(item, stack.itemId)) : 0;
                int refund = refundUnit * stack.count;

                RectTransform row = HubUIFactory.CreateRow(Content, 54f, i % 2 == 1, "LoadoutRow_" + i);
                HubUIFactory.AddCell(
                    row,
                    "Name",
                    ItemName(stack.itemId),
                    0f,
                    HubPalette.Text,
                    TextAlignmentOptions.Left,
                    fontAsset,
                    HubPalette.BodySize,
                    1f);

                HubUIFactory.AddCell(
                    row,
                    "Placement",
                    HubContentCatalog.DescribePlacement(stack.placement),
                    120f,
                    HubPalette.TextDim,
                    TextAlignmentOptions.Center,
                    fontAsset);

                HubUIFactory.AddCell(
                    row,
                    "Count",
                    "x" + stack.count,
                    76f,
                    HubPalette.TextDim,
                    TextAlignmentOptions.Center,
                    fontAsset);

                HubUIFactory.AddCell(
                    row,
                    "Refund",
                    item != null
                        ? UIText.Format(ConfigUITexts.Hub.WarehouseRefund, refund)
                        : ConfigUITexts.Hub.WarehouseRefundUnknown,
                    150f,
                    item != null ? HubPalette.AccentSoft : HubPalette.Danger,
                    TextAlignmentOptions.Right,
                    fontAsset);

                int index = i;
                Button returnButton = HubUIFactory.AddRowButton(
                    row,
                    ConfigUITexts.Hub.WarehouseReturnItem,
                    104f,
                    HubPalette.ButtonNormal,
                    fontAsset,
                    () => OnReturnLoadoutItem(index),
                    18f,
                    36f);
                returnButton.interactable = item != null;
            }
        }

        private void OnReturnLoadoutItem(int loadoutIndex)
        {
            HubDataService service = Data;
            if (service == null)
            {
                return;
            }

            var result = service.ReturnPreRunItem(loadoutIndex, 0);
            Toast(result.Message, !result.Success);
            RequestRefresh();
        }

        private void OnReturnAllLoadout()
        {
            HubDataService service = Data;
            if (service == null)
            {
                return;
            }

            Confirm(
                ConfigUITexts.Hub.WarehouseReturnAllTitle,
                ConfigUITexts.Hub.WarehouseReturnAllBody,
                ConfigUITexts.Hub.WarehouseReturnAllOk,
                ConfigUITexts.Common.Cancel,
                () =>
                {
                    int guard = 0;
                    int totalRefund = 0;
                    while (service.PreRunLoadoutItems != null &&
                           service.PreRunLoadoutItems.Count > 0 &&
                           guard < 128)
                    {
                        int suppliesBefore = service.Supplies;
                        var result = service.ReturnPreRunItem(0, 0);
                        totalRefund += Mathf.Max(0, service.Supplies - suppliesBefore);
                        if (!result.Success)
                        {
                            Toast(result.Message, true);
                            break;
                        }

                        guard++;
                    }

                    Toast(UIText.Format(ConfigUITexts.Hub.WarehouseToastReturned, totalRefund));
                    RequestRefresh();
                });
        }
    }
}
