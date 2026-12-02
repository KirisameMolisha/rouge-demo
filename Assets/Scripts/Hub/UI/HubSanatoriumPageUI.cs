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
    /// ▸ 模块：HubSanatoriumPageUI（页签四：疗养院 · M4 从「佣兵与疗养院」拆出的独立页）。
    ///   为什么拆：原第三页把名册、技能装配与疗养操作挤在一屏，验收时「疗养」这条主流程被名册淹没；
    ///   M4 把页签重排为 仓库与商店 / 工作台 / 佣兵管理 / 疗养院，本页只负责疗养这一条链路：
    ///     · 顶部：疗养费用、时长、效果与「出战位自动改派」等规则摘要；
    ///     · 疗养中：剩余局数与本局结算后的预期回归；
    ///     · 可疗养：理智 / 腐化现状 + 疗养后预期值 + 送往疗养（二次确认）；
    ///     · 其它状态：只解释为什么不能疗养，并指路《佣兵管理》。
    ///   所有状态判定照抄服务端（仅 <see cref="MercenaryStatus.Available"/> 可送），
    ///   按钮只是第一道闸；即使探针绕过按钮直接调用，<see cref="HubDataService.SendToSanatorium"/> 仍会拒绝。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HubSanatoriumPageUI : HubPageBase
    {
        public override HubTab Tab { get { return HubTab.Sanatorium; } }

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
            // 旧场景里页面标题可能是旧口径（"佣兵与疗养院" / "技能装配"），这里按当前页签口径就地纠正，
            // 避免构建器尚未重建场景时出现「页签写疗养院、标题写技能装配」的错位。
            SetTitle(HubTabs.GetTitle(Tab));
            ResetContent();

            int total = 0;
            int available = 0;
            int recovering = 0;
            int blocked = 0;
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
                    switch (mercenary.status)
                    {
                        case MercenaryStatus.Available:
                            available++;
                            break;
                        case MercenaryStatus.Recovering:
                            recovering++;
                            break;
                        default:
                            blocked++;
                            break;
                    }
                }
            }

            SetSubtitle(
                "名册 " + total + " 人 · 疗养中 " + recovering + " 人 · 可疗养 " + available + " 人 · 现有 " +
                service.Supplies + " 物资");

            BuildRules(service);
            BuildRecovering(service, mercenaries, recovering);
            BuildCandidates(service, mercenaries, available);
            BuildBlocked(service, mercenaries, blocked);
        }

        // ── 顶部规则摘要 ──────────────────────────────────────────────────────

        private void BuildRules(HubDataService service)
        {
            HubEconomyConfigSO economy = service.Economy;
            int cost = economy != null ? economy.SanatoriumCost : 0;
            int runs = economy != null ? economy.SanatoriumDurationRuns : 0;
            int sanityGain = economy != null ? economy.SanatoriumSanityGain : 0;
            int corruptionReduce = economy != null ? economy.SanatoriumCorruptionReduce : 0;

            SaveMercenary active = service.GetMercenary(service.ActiveMercenaryId);
            string activeText = active != null
                ? "当前出战：" + active.name + "  " + HubMercenaryFormat.StatusText(active)
                : "当前出战：无（请先到《佣兵管理》页设置出战佣兵）";
            HubUIFactory.CreateHint(Content, activeText, fontAsset, HubPalette.Text, 38f);

            HubUIFactory.CreateHint(
                Content,
                "疗养规则：消耗 " + cost + " 物资，送入后 " + runs + " 局回归；疗养期间无法出战。\n" +
                "疗养效果：理智 +" + sanityGain + "，腐化 -" + corruptionReduce + "（理智上限 100，腐化不低于永久腐化底）。\n" +
                "送往疗养的是当前出战佣兵时，出战位会自动改派给其它可用佣兵；没有可用佣兵时会触发应急贷款招募。",
                fontAsset,
                HubPalette.TextFaint,
                92f);
        }

        // ── 分组：疗养中 ──────────────────────────────────────────────────────

        private void BuildRecovering(HubDataService service, IReadOnlyList<SaveMercenary> mercenaries, int count)
        {
            TextMeshProUGUI title;
            HubUIFactory.CreateSectionHeader(Content, "疗养中（" + count + " 人）", out title);

            if (count == 0)
            {
                HubUIFactory.CreateHint(Content, "当前没有佣兵在疗养院。下面列出的可用佣兵可以直接送入疗养。", fontAsset, HubPalette.TextFaint, 38f);
                return;
            }

            int row = 0;
            for (int i = 0; i < mercenaries.Count; i++)
            {
                SaveMercenary mercenary = mercenaries[i];
                if (mercenary == null || mercenary.status != MercenaryStatus.Recovering)
                {
                    continue;
                }

                BuildRecoveringRow(service, mercenary, row);
                row++;
            }
        }

        private void BuildRecoveringRow(HubDataService service, SaveMercenary mercenary, int index)
        {
            RectTransform row = HubUIFactory.CreateRow(Content, 60f, index % 2 == 1, "RecoveringRow_" + index);
            AddNameCell(row, mercenary);

            HubUIFactory.AddCell(
                row,
                "Remaining",
                mercenary.recoveryRunsRemaining > 0 ? "剩 " + mercenary.recoveryRunsRemaining + " 局" : "即将回归",
                110f,
                HubPalette.Warning,
                TextAlignmentOptions.Center,
                fontAsset,
                HubPalette.SmallSize);

            HubUIFactory.AddCell(
                row,
                "Vitals",
                HubMercenaryFormat.VitalsText(mercenary),
                260f,
                HubPalette.TextDim,
                TextAlignmentOptions.Left,
                fontAsset,
                HubPalette.SmallSize);

            HubUIFactory.AddCell(
                row,
                "Regression",
                "回归时恢复【可用】",
                0f,
                HubPalette.TextFaint,
                TextAlignmentOptions.Left,
                fontAsset,
                HubPalette.SmallSize,
                1f);

            Button button = HubUIFactory.AddRowButton(
                row,
                "疗养中",
                104f,
                HubPalette.ButtonDisabled,
                fontAsset,
                null,
                17f,
                40f);
            button.interactable = false;
        }

        // ── 分组：可疗养 ──────────────────────────────────────────────────────

        private void BuildCandidates(HubDataService service, IReadOnlyList<SaveMercenary> mercenaries, int count)
        {
            TextMeshProUGUI title;
            HubUIFactory.CreateSectionHeader(Content, "可疗养（" + count + " 人）", out title);

            if (count == 0)
            {
                HubUIFactory.CreateHint(Content, "当前没有可送入疗养的佣兵（只有【可用】状态的佣兵可以疗养）。", fontAsset, HubPalette.TextDim, 38f);
                return;
            }

            HubUIFactory.CreateHint(
                Content,
                "同一时间只要求【可用】状态即可送入；疗养费在确认后立即扣除，中途不解雇也不退费。",
                fontAsset,
                HubPalette.TextFaint,
                34f);

            int row = 0;
            for (int i = 0; i < mercenaries.Count; i++)
            {
                SaveMercenary mercenary = mercenaries[i];
                if (mercenary == null || mercenary.status != MercenaryStatus.Available)
                {
                    continue;
                }

                BuildCandidateRow(service, mercenary, row);
                row++;
            }
        }

        private void BuildCandidateRow(HubDataService service, SaveMercenary mercenary, int index)
        {
            HubEconomyConfigSO economy = service.Economy;
            int cost = economy != null ? economy.SanatoriumCost : 0;
            bool canAfford = service.Supplies >= cost;

            RectTransform row = HubUIFactory.CreateRow(Content, 72f, index % 2 == 1, "SanatoriumRow_" + index);
            var image = row.GetComponent<Image>();
            if (image != null && !canAfford)
            {
                image.color = HubPalette.RowDisabled;
            }

            AddNameCell(row, mercenary);

            HubUIFactory.AddCell(
                row,
                "Vitals",
                HubMercenaryFormat.VitalsText(mercenary),
                255f,
                HubPalette.TextDim,
                TextAlignmentOptions.Left,
                fontAsset,
                HubPalette.SmallSize);

            HubUIFactory.AddCell(
                row,
                "Effect",
                DescribeEffect(service, mercenary),
                0f,
                HubPalette.Success,
                TextAlignmentOptions.Left,
                fontAsset,
                HubPalette.SmallSize,
                1f);

            string capturedId = mercenary.id;
            string capturedName = mercenary.name;
            Button button = HubUIFactory.AddRowButton(
                row,
                canAfford ? "送往疗养 · " + cost : "物资不足",
                148f,
                canAfford ? HubPalette.ButtonAccent : HubPalette.ButtonDisabled,
                fontAsset,
                () => OnSend(capturedId, capturedName),
                17f,
                42f);
            button.interactable = canAfford;
        }

        /// <summary>疗养后预期值：与服务端同样的 Clamp 口径（理智封顶 100，腐化不低于永久底）。</summary>
        private static string DescribeEffect(HubDataService service, SaveMercenary mercenary)
        {
            HubEconomyConfigSO economy = service.Economy;
            int sanityGain = economy != null ? economy.SanatoriumSanityGain : 0;
            int corruptionReduce = economy != null ? economy.SanatoriumCorruptionReduce : 0;
            int afterSanity = Mathf.Clamp(mercenary.sanity + sanityGain, 0, 100);
            int afterCorruption = Mathf.Max(mercenary.permanentCorruptionFloor, mercenary.corruption - corruptionReduce);
            string text = "疗养后 理智 " + afterSanity + " · 腐化 " + afterCorruption;
            if (afterSanity == mercenary.sanity && afterCorruption == mercenary.corruption)
            {
                text += "（已到上限）";
            }

            return text;
        }

        // ── 分组：不可疗养 ────────────────────────────────────────────────────

        private void BuildBlocked(HubDataService service, IReadOnlyList<SaveMercenary> mercenaries, int count)
        {
            if (count == 0)
            {
                return;
            }

            TextMeshProUGUI title;
            HubUIFactory.CreateSectionHeader(Content, "不可疗养（" + count + " 人）", out title);
            HubUIFactory.CreateHint(
                Content,
                "疯狂滞留 / 篡夺滞留 / 真死的佣兵无法送入疗养院，需要在《佣兵管理》页选择【放弃除名】处理。",
                fontAsset,
                HubPalette.TextFaint,
                38f);

            int row = 0;
            for (int i = 0; i < mercenaries.Count; i++)
            {
                SaveMercenary mercenary = mercenaries[i];
                if (mercenary == null || mercenary.status == MercenaryStatus.Available || mercenary.status == MercenaryStatus.Recovering)
                {
                    continue;
                }

                RectTransform item = HubUIFactory.CreateRow(Content, 52f, row % 2 == 1, "BlockedRow_" + row);
                AddNameCell(item, mercenary);
                HubUIFactory.AddCell(
                    item,
                    "Status",
                    HubMercenaryFormat.StatusText(mercenary),
                    150f,
                    HubMercenaryFormat.StatusColor(mercenary.status),
                    TextAlignmentOptions.Left,
                    fontAsset,
                    HubPalette.SmallSize);
                HubUIFactory.AddCell(
                    item,
                    "Reason",
                    HubMercenaryFormat.DeployBlockedReason(mercenary),
                    0f,
                    HubPalette.TextFaint,
                    TextAlignmentOptions.Left,
                    fontAsset,
                    HubPalette.SmallSize,
                    1f);
                row++;
            }
        }

        // ── 行内公共格 ────────────────────────────────────────────────────────

        private void AddNameCell(RectTransform row, SaveMercenary mercenary)
        {
            bool isActive = Data != null && Data.ActiveMercenaryId == mercenary.id;
            HubUIFactory.AddCell(
                row,
                "Name",
                isActive ? mercenary.name + " 【出战中】" : mercenary.name,
                190f,
                isActive ? HubPalette.Accent : HubPalette.Text,
                TextAlignmentOptions.Left,
                fontAsset,
                HubPalette.BodySize);
        }

        // ── 操作 ──────────────────────────────────────────────────────────────

        private void OnSend(string mercenaryId, string mercenaryName)
        {
            HubDataService service = Data;
            if (service == null)
            {
                return;
            }

            HubEconomyConfigSO economy = service.Economy;
            int cost = economy != null ? economy.SanatoriumCost : 0;
            int runs = economy != null ? economy.SanatoriumDurationRuns : 0;
            int sanityGain = economy != null ? economy.SanatoriumSanityGain : 0;
            int corruptionReduce = economy != null ? economy.SanatoriumCorruptionReduce : 0;

            Confirm(
                "送往疗养院",
                "将 " + mercenaryName + " 送入疗养院：消耗 " + cost + " 物资，\n" +
                runs + " 局后回归；期间无法出战。\n" +
                "疗养效果：理智 +" + sanityGain + "，腐化 -" + corruptionReduce + "。\n\n是否继续？",
                "送往疗养",
                "取消",
                () =>
                {
                    HubOperationResult result = service.SendToSanatorium(mercenaryId);
                    Toast(result.Message, !result.Success);
                    RequestRefresh();
                });
        }
    }
}
