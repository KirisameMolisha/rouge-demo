using System;
using UnityEngine;

namespace Rouge.Save
{
    /// <summary>
    /// 全局设置服务：负责设置的加载/保存/应用，以及“只预览不落盘”的即时反馈。
    ///
    /// 与 SaveService 的分工：
    ///   · SaveService 只认识文件；
    ///   · SettingsService 认识 Unity 运行时（AudioListener / Screen），
    ///     并把“草稿（Draft）—持久化（Save）—运行时应用（Apply）”拆开，
    ///     让设置面板可以边拖滑块边试听、关闭面板时回滚。
    /// </summary>
    public sealed class SettingsService
    {
        private readonly ISaveService saveService;

        private SettingsData current;
        private bool loaded;
        private int appliedVolume = -1;

        public SettingsService(ISaveService saveService)
        {
            this.saveService = saveService ?? throw new ArgumentNullException(nameof(saveService));
            current = SettingsData.CreateDefault();
        }

        public ISaveService SaveService { get { return saveService; } }

        /// <summary>是否读到过玩家持久化的设置文件。</summary>
        public bool HasPersistedSettings { get; private set; }

        /// <summary>当前生效的设置（已加载则为磁盘内容，否则为默认值）。</summary>
        public SettingsData Current
        {
            get
            {
                EnsureLoaded();
                return current;
            }
        }

        // 以下三个属性主要给自动化测试/诊断用。
        public int AppliedWidth { get; private set; }
        public int AppliedHeight { get; private set; }
        public FullScreenMode AppliedFullScreenMode { get; private set; }
        public bool AppliedResolutionSkippedInEditor { get; private set; }
        public int AppliedVolume { get { return appliedVolume; } }

        /// <summary>
        /// 首次访问时从磁盘读取设置并应用到运行时。读取失败（含文件不存在）时回退默认值。
        /// </summary>
        public SettingsData EnsureLoaded()
        {
            if (loaded) return current;
            loaded = true;

            SettingsData data;
            SaveError error;
            string message;
            if (saveService.TryLoadSettings(out data, out error, out message) && data != null)
            {
                current = data;
                HasPersistedSettings = true;
                Apply(current);
            }
            else if (error != SaveError.NotFound)
            {
                Debug.LogWarning("[SettingsService] 读取设置失败（" + error + "）：" + message + "，使用默认设置");
            }

            return current;
        }

        /// <summary>丢弃内存中的当前值，重新从磁盘加载并应用（用于“恢复默认/外部修改”场景）。</summary>
        public SettingsData Reload()
        {
            loaded = false;
            HasPersistedSettings = false;
            current = SettingsData.CreateDefault();
            return EnsureLoaded();
        }

        /// <summary>
        /// 持久化一份设置并立即应用。成功后 <see cref="Current"/> 同步为新值。
        /// </summary>
        public SaveOperationResult Save(SettingsData data)
        {
            if (data == null)
            {
                return SaveOperationResult.Fail(SaveError.ValidationFailed, "设置数据为空");
            }

            SettingsData copy = data.Clone();
            copy.Sanitize();

            SaveOperationResult result = saveService.SaveSettings(copy);
            if (!result.Success) return result;

            current = copy;
            loaded = true;
            HasPersistedSettings = true;
            Apply(copy);
            return result;
        }

        /// <summary>把一份设置应用到运行时（音量 + 分辨率）并记录下来。</summary>
        public void Apply(SettingsData data)
        {
            if (data == null) return;
            data.Sanitize();
            ApplyVolumePreview(data.masterVolume);
            ApplyResolutionPreview(data.resolutionWidth, data.resolutionHeight, data.fullScreenMode);
        }

        /// <summary>
        /// 只应用音量（滑块实时试听）。不会写文件。
        /// </summary>
        public void ApplyVolumePreview(int masterVolume)
        {
            int clamped = Mathf.Clamp(masterVolume, 0, 100);
            appliedVolume = clamped;
            AudioListener.volume = clamped / 100f;
        }

        /// <summary>
        /// 只应用分辨率（下拉框实时反馈）。不会写文件。
        /// Editor 下 Screen.SetResolution 无效且会刷警告，因此只记录不调用。
        /// </summary>
        public void ApplyResolutionPreview(int width, int height, FullScreenMode fullScreenMode)
        {
            SettingsData probe = new SettingsData
            {
                resolutionWidth = width,
                resolutionHeight = height,
                fullScreenMode = fullScreenMode,
            };
            probe.Sanitize();

            AppliedWidth = probe.resolutionWidth;
            AppliedHeight = probe.resolutionHeight;
            AppliedFullScreenMode = probe.fullScreenMode;

            if (Application.isEditor)
            {
                AppliedResolutionSkippedInEditor = true;
                return;
            }

            AppliedResolutionSkippedInEditor = false;
            if (Screen.width == probe.resolutionWidth
                && Screen.height == probe.resolutionHeight
                && Screen.fullScreenMode == probe.fullScreenMode)
            {
                return;
            }

            Screen.SetResolution(probe.resolutionWidth, probe.resolutionHeight, probe.fullScreenMode);
        }
    }
}
