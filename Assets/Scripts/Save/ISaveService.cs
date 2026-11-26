using System.Collections.Generic;

namespace Rouge.Save
{
    /// <summary>
    /// 存档数据层抽象。UI / 游戏流程只依赖这个接口，测试可换成内存实现。
    ///
    /// 约定：
    ///   · 槽位下标从 0 开始（0..2），文件名为 slot_1..slot_3；
    ///   · 设置与存档槽分离，设置文件为 settings.json；
    ///   · 所有方法不抛异常，失败通过返回值/出参表达。
    /// </summary>
    public interface ISaveService
    {
        /// <summary>存档根目录（测试时可注入临时目录）。</summary>
        string RootDirectory { get; }

        /// <summary>槽位数量。</summary>
        int SlotCount { get; }

        /// <summary>全局设置文件路径。</summary>
        string SettingsFilePath { get; }

        /// <summary>返回槽位文件路径；下标越界返回空串。</summary>
        string GetSlotFilePath(int slotIndex);

        /// <summary>槽位是否有文件（主文件或可恢复的 .bak）。</summary>
        bool SlotExists(int slotIndex);

        /// <summary>只读取 UI 需要的摘要；读不到时返回空/损坏摘要，不抛异常。</summary>
        SaveSlotSummary GetSlotSummary(int slotIndex);

        /// <summary>返回全部槽位摘要，长度固定为 <see cref="SlotCount"/>。</summary>
        IReadOnlyList<SaveSlotSummary> GetSlotSummaries();

        /// <summary>读取完整槽位数据。失败时 data 为 null，error/message 说明原因。</summary>
        bool TryLoadSlot(int slotIndex, out SaveSlotData data, out SaveError error, out string message);

        /// <summary>新建槽位；槽位已有存档时返回 <see cref="SaveError.SlotOccupied"/>。</summary>
        SaveOperationResult CreateSlot(int slotIndex, SaveSlotData data = null);

        /// <summary>覆盖写入槽位（用于继续游戏后保存）。</summary>
        SaveOperationResult SaveSlot(int slotIndex, SaveSlotData data);

        /// <summary>删除槽位（主文件 + 备份 + 临时文件）。</summary>
        SaveOperationResult DeleteSlot(int slotIndex);

        /// <summary>读取全局设置。文件不存在时返回 false（不是错误）。</summary>
        bool TryLoadSettings(out SettingsData data, out SaveError error, out string message);

        /// <summary>写入全局设置。</summary>
        SaveOperationResult SaveSettings(SettingsData data);

        /// <summary>删除全局设置（恢复出厂/测试用）。</summary>
        SaveOperationResult DeleteSettings();
    }
}
