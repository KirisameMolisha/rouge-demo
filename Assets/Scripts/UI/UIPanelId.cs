namespace Rouge.UI
{
    /// <summary>
    /// 面板路由标识。新增面板时同步在 UIRouter 注册表里出现即可。
    /// 数值一旦发布就不要复用/改号，避免场景里序列化的面板引用错位。
    /// </summary>
    public enum UIPanelId
    {
        None = 0,
        MainMenu = 1,
        Settings = 2,
        SaveSlots = 3,

        /// <summary>局内 HUD（血条/双轴/快捷栏）。</summary>
        HUD = 4,

        /// <summary>主背包面板。</summary>
        Inventory = 5,

        /// <summary>战利品/容器搜刮面板。</summary>
        Loot = 6,

        /// <summary>角色面板（属性、技能槽、侵蚀状态）。</summary>
        Character = 7,

        /// <summary>赐福选择面板。</summary>
        Blessing = 8,

        /// <summary>誓约签订/进度面板。</summary>
        Oath = 9,

        /// <summary>暂停菜单。</summary>
        Pause = 10,

        /// <summary>局内结算面板（成功撤离/死亡）。</summary>
        Result = 11,

        /// <summary>据点（Hub）主界面。</summary>
        Hub = 12,
    }
}
