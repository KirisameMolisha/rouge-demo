namespace Rouge.Battle.Player
{
    /// <summary>
    /// Joanna 的动作状态。移动层只有 Idle/Move/Run 三个循环表现，
    /// 不实现旧版 ToRun/BreakRun 过渡状态；左右方向由 VisualFacing 翻精灵复用。
    /// </summary>
    public enum JoannaState
    {
        Idle,
        Move,
        Run,
        Dodge,
        Attack,
        SkillQ,
        SkillE,
        Hurt,
        Dead,
        /// <summary>
        /// 搜刮 / 交互读条：站定读条，期间不可移动 / 攻击 / 闪避 / 放技能，
        /// 任意这些输入、受击或死亡都会立即打断且不消耗资源（GDD 3.1）。
        /// </summary>
        Interact
    }
}
