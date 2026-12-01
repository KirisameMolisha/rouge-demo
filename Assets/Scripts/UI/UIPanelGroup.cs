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

        /// <summary>
        /// 战斗系统模态：暂停菜单 / 战斗内设置。
        ///
        /// 与 <see cref="BattleModal"/> 分开的原因：
        ///   · 背包/搜刮属于“局内操作界面”，暂停/设置属于“全局系统界面”，
        ///     两者的打开来源与返回语义不同（暂停时不允许再用 B 打开背包）；
        ///   · 打开战斗内设置会先关掉暂停菜单（同组互斥），设置关闭后由
        ///     PausePanelUI 自动回退重开暂停，形成「设置 → 暂停 → 游戏」的逐层返回，
        ///     期间时间锁与战斗输入暂停始终不释放。
        /// </summary>
        BattleSystemModal = 3,
    }
}
