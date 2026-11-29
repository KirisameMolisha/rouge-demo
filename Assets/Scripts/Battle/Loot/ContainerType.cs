namespace Rouge.Battle.Loot
{
    /// <summary>
    /// 搜刮容器分级。
    /// Demo 只投放 <see cref="Normal"/> 与 <see cref="Hidden"/> 两类；<see cref="Locked"/> 与
    /// <see cref="GuardedLocked"/> 为代码预留（规则已接线，缺撬锁器 / 守卫存活判定由 T5 接资产）。
    /// </summary>
    public enum ContainerType
    {
        /// <summary>普通容器：直接可见、可读条、可被敌我攻击破坏。</summary>
        Normal = 0,

        /// <summary>隐藏容器：仅当理智低于阈值时显形，未显形不可见 / 不可交互 / 不可被盲打破坏。</summary>
        Hidden = 1,

        /// <summary>上锁容器：需要 1 个撬锁器，解锁前不可破坏。</summary>
        Locked = 2,

        /// <summary>守卫锁定容器：守卫存活期间禁止开启，解锁前不可破坏。</summary>
        GuardedLocked = 3
    }

    /// <summary>
    /// 四种容器的默认读条时长与声响半径（用户 2026-11 拍板的数值，配置资产的"使用类型默认值"开关会读这里）。
    /// </summary>
    public static class ContainerTypeDefaults
    {
        /// <summary>普通容器读条时长（秒）。</summary>
        public const float NormalChannelDuration = 1.5f;

        /// <summary>隐藏容器读条时长（秒）。</summary>
        public const float HiddenChannelDuration = 2.0f;

        /// <summary>上锁容器读条时长（秒）。</summary>
        public const float LockedChannelDuration = 2.5f;

        /// <summary>守卫锁定容器读条时长（秒）。</summary>
        public const float GuardedLockedChannelDuration = 2.5f;

        /// <summary>普通容器声响半径（米）。</summary>
        public const float NormalRippleRadius = 5f;

        /// <summary>隐藏容器声响半径（米）。</summary>
        public const float HiddenRippleRadius = 6f;

        /// <summary>上锁容器声响半径（米）。</summary>
        public const float LockedRippleRadius = 8f;

        /// <summary>守卫锁定容器声响半径（米）。</summary>
        public const float GuardedLockedRippleRadius = 9f;

        /// <summary>默认读条时长。</summary>
        public static float GetChannelDuration(ContainerType type)
        {
            switch (type)
            {
                case ContainerType.Hidden:
                    return HiddenChannelDuration;
                case ContainerType.Locked:
                    return LockedChannelDuration;
                case ContainerType.GuardedLocked:
                    return GuardedLockedChannelDuration;
                default:
                    return NormalChannelDuration;
            }
        }

        /// <summary>默认声响半径。</summary>
        public static float GetRippleRadius(ContainerType type)
        {
            switch (type)
            {
                case ContainerType.Hidden:
                    return HiddenRippleRadius;
                case ContainerType.Locked:
                    return LockedRippleRadius;
                case ContainerType.GuardedLocked:
                    return GuardedLockedRippleRadius;
                default:
                    return NormalRippleRadius;
            }
        }

        /// <summary>策划 / UI 用中文名。</summary>
        public static string GetDisplayName(ContainerType type)
        {
            switch (type)
            {
                case ContainerType.Hidden:
                    return "隐藏容器";
                case ContainerType.Locked:
                    return "上锁容器";
                case ContainerType.GuardedLocked:
                    return "守卫锁定容器";
                default:
                    return "普通容器";
            }
        }

        /// <summary>交互提示动词。</summary>
        public static string GetInteractVerb(ContainerType type)
        {
            switch (type)
            {
                case ContainerType.Hidden:
                    return "搜索";
                case ContainerType.Locked:
                    return "撬锁";
                case ContainerType.GuardedLocked:
                    return "开启";
                default:
                    return "搜刮";
            }
        }

        /// <summary>只有普通容器与已显形的隐藏容器可被攻击破坏。</summary>
        public static bool IsBreakableByType(ContainerType type)
        {
            return type == ContainerType.Normal || type == ContainerType.Hidden;
        }
    }
}
