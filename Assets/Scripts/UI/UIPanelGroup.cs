namespace Rouge.UI
{
    /// <summary>
    /// 面板互斥分组：同组面板任意时刻只允许一个打开。
    ///
    /// 为什么需要：
    ///   · 主菜单里「设置」与「存档槽」都是全屏模态，叠在一起会出现
    ///     两个返回按钮、两套 Esc 语义，视觉上两层 Plate 互相压；
    ///   · 战斗里「背包」与「搜刮」同样互斥（旧实现写死在 BattleLootUICoordinator 里，
    ///     只能覆盖这一对，加第三个战斗模态就得再写一次）。
    ///
    /// 约定：<see cref="UIRouter.Open(Rouge.UI.UIPanel)"/> 打开同组新面板前，
    /// 会先把该组其它已打开面板关掉（走正常 Close 流程，保留返回栈语义）。
    /// </summary>
    public enum UIPanelGroup
    {
        /// <summary>不参与互斥（HUD、交互提示等常驻或非模态 UI）。</summary>
        None = 0,

        /// <summary>主菜单模态：设置面板 / 存档槽面板。</summary>
        MainMenuModal = 1,

        /// <summary>战斗模态：背包面板 / 双栏搜刮面板。</summary>
        BattleModal = 2,
    }
}
