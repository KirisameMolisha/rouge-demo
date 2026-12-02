using Rouge.Save;
using UnityEngine;

namespace Rouge.Hub.UI
{
    /// <summary>
    /// ▸ 模块：据点佣兵展示格式化（《佣兵管理》页与《疗养院》页共用）。
    ///   为什么单独抽出来：状态文案 / 配色 / 欠债摘要原本写死在 <see cref="HubMercenaryPageUI"/> 内部，
    ///   M4 拆出独立疗养院页后两处必须完全一致，否则同一名佣兵会在两个页签显示不同口径。
    ///   这里只做纯展示映射（无状态、无副作用）；能不能出战 / 能不能疗养一律以
    ///   <see cref="SaveMercenary.CanDeploy"/> 与服务端校验为准，展示层不复制规则。
    /// </summary>
    internal static class HubMercenaryFormat
    {
        /// <summary>状态文案；疗养中附带剩余局数（"疗养 · 剩 2 局"）。</summary>
        public static string StatusText(SaveMercenary mercenary)
        {
            if (mercenary == null)
            {
                return "未知";
            }

            string text = mercenary.GetStatusDisplayName();
            if (mercenary.status == MercenaryStatus.Recovering && mercenary.recoveryRunsRemaining > 0)
            {
                text += " · 剩 " + mercenary.recoveryRunsRemaining + " 局";
            }

            return text;
        }

        /// <summary>状态配色：可用=绿、疗养=黄、其它（疯狂 / 真死 / 篡夺）=红。</summary>
        public static Color StatusColor(MercenaryStatus status)
        {
            switch (status)
            {
                case MercenaryStatus.Available:
                    return HubPalette.Success;
                case MercenaryStatus.Recovering:
                    return HubPalette.Warning;
                default:
                    return HubPalette.Danger;
            }
        }

        /// <summary>玩家欠债摘要（玩家级；0 表示无欠债）。</summary>
        public static string DebtText(int debtAmount)
        {
            return debtAmount > 0 ? "玩家欠债 " + debtAmount + " 物资" : "玩家无欠债";
        }

        /// <summary>理智 / 腐化摘要。</summary>
        public static string VitalsText(SaveMercenary mercenary)
        {
            if (mercenary == null)
            {
                return "理智 — · 腐化 —";
            }

            return "理智 " + mercenary.sanity + " / 100 · 腐化 " + mercenary.corruption + " / 100";
        }

        /// <summary>不能出战的原因（用于按钮置灰时的说明，避免玩家猜）。</summary>
        public static string DeployBlockedReason(SaveMercenary mercenary)
        {
            if (mercenary == null)
            {
                return "佣兵不存在";
            }

            switch (mercenary.status)
            {
                case MercenaryStatus.Available:
                    return string.Empty;
                case MercenaryStatus.Recovering:
                    return mercenary.recoveryRunsRemaining > 0
                        ? "疗养中，还需 " + mercenary.recoveryRunsRemaining + " 局才能出战"
                        : "疗养中，暂不可出战";
                case MercenaryStatus.Insane:
                    return "疯狂滞留，需在《佣兵管理》页放弃除名";
                case MercenaryStatus.Dead:
                    return "已真死，无法出战";
                case MercenaryStatus.Usurped:
                    return "已被篡夺，需在《佣兵管理》页放弃除名";
                default:
                    return "状态不可出战";
            }
        }
    }
}
