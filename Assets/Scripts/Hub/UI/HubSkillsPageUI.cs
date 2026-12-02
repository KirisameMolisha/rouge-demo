using UnityEngine;

namespace Rouge.Hub.UI
{
    /// <summary>
    /// ▸ 模块：HubSkillsPageUI（已停用的旧「技能装配」页 · M4 兼容空壳）。
    ///   为什么保留：<see cref="HubRootPanelUI"/> 的旧序列化字段 <c>skillsPage</c> 已被 Hub.unity 引用
    ///   （场景里存在该组件的 fileID），直接删类型会让旧场景出现 Missing Script；
    ///   因此保留类型与 <see cref="HubPageBase.Tab"/> 契约，但把页面内容清空、由面板在运行时停用。
    ///   功能去哪了：Q / E 技能装配已并入《佣兵管理》页右栏「技能装配」区，
    ///   规则与实现完全一致（Q 与 E 不能同技能、空槽用默认技能补齐、装配即保存）。
    ///   何时可删：Wave 2 用 HubSceneBuilder 重建 Hub.unity、并把 <c>skillsPage</c> 字段从面板上移除之后，
    ///   本文件可整文件删除（连同其 .meta）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HubSkillsPageUI : HubPageBase
    {
        public override HubTab Tab { get { return HubTab.Skills; } }

        protected override void RefreshCore()
        {
            // 空壳：即使被误激活也不渲染任何内容，避免旧场景出现「技能装配」页与佣兵页功能重复。
            ResetContent();
        }
    }
}
