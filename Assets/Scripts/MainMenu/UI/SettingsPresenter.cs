using System;
using Rouge.Save;
using Rouge.UI;
using UnityEngine;

/// <summary>
/// 设置面板 Presenter：维护“草稿 → 保存”的状态流。
///
/// 关键行为：
///   · 音量/分辨率修改只改草稿并即时预览，不写文件；
///   · 保存时才调用 SettingsService.Save（持久化 + 应用）；
///   · 关闭面板时由面板调用 Revert，丢弃未保存的预览，避免“看起来改了其实没存”。
/// </summary>
public sealed class SettingsPresenter : UIPresenter<SettingsPanelUI>
{
    private readonly SettingsService settings;

    public SettingsData Draft { get; private set; }

    public SettingsPresenter(SettingsService settings)
    {
        this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        Draft = settings.Current.Clone();
    }

    /// <summary>草稿与已持久化设置是否存在差异。</summary>
    public bool IsDirty
    {
        get { return !Draft.ValueEquals(settings.Current); }
    }

    protected override void OnBind()
    {
        Draft = settings.Current.Clone();
        if (View != null) View.SyncFromSettings(Draft);
    }

    /// <summary>丢弃草稿，重新读当前生效设置并回显。</summary>
    public void RefreshDraft()
    {
        Draft = settings.Current.Clone();
        if (View != null) View.SyncFromSettings(Draft);
    }

    /// <summary>拖动音量滑条：只预览，不写盘。</summary>
    public void SetMasterVolume(int volume)
    {
        int clamped = Mathf.Clamp(volume, 0, 100);
        if (Draft.masterVolume == clamped) return;

        Draft.masterVolume = clamped;
        settings.ApplyVolumePreview(clamped);
    }

    /// <summary>切换分辨率：只预览，不写盘。</summary>
    public void SetResolution(int width, int height)
    {
        SettingsData probe = new SettingsData
        {
            resolutionWidth = width,
            resolutionHeight = height,
            fullScreenMode = Draft.fullScreenMode,
        };
        probe.Sanitize();

        if (Draft.resolutionWidth == probe.resolutionWidth
            && Draft.resolutionHeight == probe.resolutionHeight)
        {
            return;
        }

        Draft.resolutionWidth = probe.resolutionWidth;
        Draft.resolutionHeight = probe.resolutionHeight;
        settings.ApplyResolutionPreview(Draft.resolutionWidth, Draft.resolutionHeight, Draft.fullScreenMode);
    }

    /// <summary>持久化草稿；成功后草稿同步为磁盘上的新基准。</summary>
    public SaveOperationResult Save()
    {
        SaveOperationResult result = settings.Save(Draft);
        if (result.Success)
        {
            Draft = settings.Current.Clone();
        }

        return result;
    }

    /// <summary>恢复默认值：立即预览默认音量/分辨率，但仍需点“保存设置”才落盘。</summary>
    public void ResetToDefaults()
    {
        Draft = SettingsData.CreateDefault();
        settings.Apply(Draft);
        if (View != null) View.SyncFromSettings(Draft);
    }

    /// <summary>回滚到已持久化设置（关闭面板/放弃修改时调用）。</summary>
    public void Revert()
    {
        settings.Apply(settings.Current);
        Draft = settings.Current.Clone();
        if (View != null) View.SyncFromSettings(Draft);
    }
}
