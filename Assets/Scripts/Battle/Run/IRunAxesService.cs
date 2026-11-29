using System;
using Rouge.Save;

namespace Rouge.Battle.Run
{
    /// <summary>
    /// 单局双风险轴与经验的服务契约。
    ///
    /// 实现方负责把数值收敛到 0~100，并在跨越阈值时只触发一次终局事件：
    /// · 腐化达到 100 → <see cref="CorruptionReachedFull"/>（篡夺）；
    /// · 理智降到 0 → <see cref="SanityReachedZero"/>（疯狂）。
    /// </summary>
    public interface IRunAxesService
    {
        /// <summary>当前腐化值（0~100）。</summary>
        int Corruption { get; }

        /// <summary>当前理智值（0~100）。</summary>
        int Sanity { get; }

        /// <summary>本局累计但尚未结算的经验。</summary>
        int GainedExp { get; }

        /// <summary>腐化下限（永久腐化基底，0~100）。</summary>
        int PermanentCorruptionFloor { get; }

        /// <summary>腐化或理智变化后触发，参数为（腐化, 理智）。</summary>
        event Action<int, int> AxesChanged;

        /// <summary>腐化首次达到 100 时触发一次。</summary>
        event Action CorruptionReachedFull;

        /// <summary>理智首次降到 0 时触发一次。</summary>
        event Action SanityReachedZero;

        /// <summary>用出战佣兵的存档数据初始化双轴与腐化下限，并清空本局经验。</summary>
        void InitializeFromMercenary(SaveMercenary mercenary);

        /// <summary>增加腐化（负数为降低），结果收敛到 [PermanentCorruptionFloor, 100]。</summary>
        void AddCorruption(int delta);

        /// <summary>增加理智（负数为降低），结果收敛到 [0, 100]。</summary>
        void AddSanity(int delta);

        /// <summary>累计本局经验（仅接受正数）。</summary>
        void AddExperience(int amount);
    }
}
