using System;
using Rouge.Core.Data;
using Rouge.Hub.Services;
using TMPro;

namespace Rouge.Hub.UI
{
    /// <summary>
    /// 据点单面板的四个页签（右侧竖向页签栏）。
    /// M4 重构：原「技能装配」页签并入 <see cref="Mercenaries"/> 页的右栏详情（佣兵管理 + 详情双栏），
    /// 腾出的第 4 个页签位改挂 <see cref="Sanatorium"/>（疗养院）。
    /// </summary>
    public enum HubTab
    {
        /// <summary>页签一：仓库与商店。</summary>
        Warehouse = 0,

        /// <summary>页签二：工作台。</summary>
        Workshop = 1,

        /// <summary>页签三：佣兵管理（左栏名册 + 右栏详情，技能装配在详情里）。</summary>
        Mercenaries = 2,

        /// <summary>页签四：疗养院（送入疗养 / 疗养进度 / 规则说明）。</summary>
        Sanatorium = 3,

        /// <summary>
        /// 已废弃的兼容别名：M4 前的「技能装配」页。值等于 <see cref="Sanatorium"/>，
        /// 只为旧场景序列化枚举序号、旧构建器脚本与 HubSkillsPageUI 空壳保留；
        /// 新代码请使用 <see cref="Sanatorium"/>。
        /// </summary>
        Skills = Sanatorium,
    }

    /// <summary>页签文案（页签栏与页面标题共用，避免两处硬编码）。</summary>
    public static class HubTabs
    {
        public const int Count = 4;

        public static string GetTitle(HubTab tab)
        {
            switch (tab)
            {
                case HubTab.Workshop:
                    return ConfigUITexts.Hub.TabWorkshop;
                case HubTab.Mercenaries:
                    return ConfigUITexts.Hub.TabMercenaries;
                case HubTab.Sanatorium:
                    return ConfigUITexts.Hub.TabSanatorium;
                default:
                    return ConfigUITexts.Hub.TabWarehouse;
            }
        }

        public static string GetShortTitle(HubTab tab)
        {
            switch (tab)
            {
                case HubTab.Workshop:
                    return ConfigUITexts.Hub.TabWorkshop;
                case HubTab.Mercenaries:
                    return ConfigUITexts.Hub.TabMercenariesShort;
                case HubTab.Sanatorium:
                    return ConfigUITexts.Hub.TabSanatorium;
                default:
                    return ConfigUITexts.Hub.TabWarehouseShort;
            }
        }
    }

    /// <summary>
    /// ▸ 模块：据点页签页面向宿主（<see cref="HubRootPanelUI"/>）汇报的窄接口。
    ///   为什么用接口：四个页签各自是独立组件，既要能单独放进预制体，又要在运行时拿到
    ///   服务、内容目录、字体与「提示 / 确认」能力；接口把耦合压到最小，探针也能用假宿主替换。
    /// </summary>
    public interface IHubPanelHost
    {
        /// <summary>据点数据服务（可能为 null：界面先建好、稍后绑定）。</summary>
        HubDataService Service { get; }

        /// <summary>内容目录（物品 / 技能定义）。</summary>
        HubContentCatalog Catalog { get; }

        /// <summary>中文 TMP 字体（可能为 null，由工厂兜底解析）。</summary>
        TMP_FontAsset FontAsset { get; }

        /// <summary>确认弹窗当前是否打开（Esc 先关弹窗再谈返回）。</summary>
        bool IsConfirmOpen { get; }

        /// <summary>弹一条轻提示（2 秒级，不打断操作）。</summary>
        void ShowToast(string message, bool isError = false);

        /// <summary>弹二次确认；onConfirm 在弹窗关闭后回调。</summary>
        void ShowConfirm(
            string title,
            string body,
            string confirmLabel,
            string cancelLabel,
            Action onConfirm,
            Action onCancel = null);

        /// <summary>请求宿主刷新全部页签（服务已自行落盘，这里只重绘）。</summary>
        void RequestRefresh();
    }
}
