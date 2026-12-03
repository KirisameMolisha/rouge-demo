using System;
using System.Collections.Generic;
using Rouge.Core.Data;
using Rouge.Save;
using Rouge.UI;

/// <summary>
/// 存档槽列表面板 Presenter：读取三槽摘要、处理新建/删除/继续。
///
/// 本阶段边界（用户已拍板）：
///   · 读档成功后只抛出 ContinueRequested 事件，不切场景；
///   · 跨场景流程 / MainMenu 持久化留到后期，由 Lead 统一接入。
/// </summary>
public sealed class SaveSlotListPresenter : UIPresenter<SaveSlotPanelUI>
{
    private readonly ISaveService saveService;

    public IReadOnlyList<SaveSlotSummary> Slots { get; private set; }

    /// <summary>继续游戏请求：槽位下标 + 已读取的完整存档（供后续 SceneFlow 接）。</summary>
    public event Action<int, SaveSlotData> ContinueRequested;

    public SaveSlotListPresenter(ISaveService saveService)
    {
        this.saveService = saveService ?? throw new ArgumentNullException(nameof(saveService));
        Slots = new List<SaveSlotSummary>();
    }

    protected override void OnBind()
    {
        Refresh();
    }

    /// <summary>重新读取三槽摘要并刷新面板。</summary>
    public void Refresh()
    {
        Slots = saveService.GetSlotSummaries();
        if (View != null) View.RenderSlots(Slots);
    }

    public SaveOperationResult CreateSlot(int slotIndex)
    {
        SaveOperationResult result = saveService.CreateSlot(slotIndex);
        if (result.Success) Refresh();
        return result;
    }

    public SaveOperationResult DeleteSlot(int slotIndex)
    {
        SaveOperationResult result = saveService.DeleteSlot(slotIndex);
        if (result.Success) Refresh();
        return result;
    }

    /// <summary>读取完整存档并广播继续请求；失败时在面板上提示原因。</summary>
    public void RequestContinue(int slotIndex)
    {
        SaveSlotData data;
        SaveError error;
        string message;
        if (!saveService.TryLoadSlot(slotIndex, out data, out error, out message))
        {
            if (View != null) View.ShowToast(UIText.Format(ConfigUITexts.Mainmenu.SaveslotLoadFailed, message));
            return;
        }

        if (ContinueRequested != null) ContinueRequested(slotIndex, data);
        if (View != null)
        {
            View.ShowToast(UIText.Format(ConfigUITexts.Mainmenu.SaveslotLoaded, data.displayName));
        }
    }
}
