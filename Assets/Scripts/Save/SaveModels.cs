using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Rouge.Save
{
    /// <summary>存档操作错误码。UI 用它决定提示文案，而不是解析字符串。</summary>
    public enum SaveError
    {
        None = 0,
        InvalidSlot = 1,
        NotFound = 2,
        CorruptData = 3,
        UnsupportedVersion = 4,
        ValidationFailed = 5,
        SlotOccupied = 6,
        IoFailure = 7,
        Unknown = 99,
    }

    /// <summary>存档/设置读写结果。所有失败都带可读原因，方便 UI 与日志排查。</summary>
    public readonly struct SaveOperationResult
    {
        public bool Success { get; }
        public SaveError Error { get; }
        public string Message { get; }

        private SaveOperationResult(bool success, SaveError error, string message)
        {
            Success = success;
            Error = error;
            Message = message ?? string.Empty;
        }

        public static SaveOperationResult Ok(string message = null)
        {
            return new SaveOperationResult(true, SaveError.None, message);
        }

        public static SaveOperationResult Fail(SaveError error, string message)
        {
            return new SaveOperationResult(false, error, message);
        }

        public override string ToString()
        {
            return Success ? "OK" : Error + ": " + Message;
        }
    }

    /// <summary>
    /// 全局设置（与存档槽分离，独立文件 settings.json）。
    ///
    /// 只放“跨存档、跨场景”的用户偏好；键位重绑定后续由 Input System 接管，
    /// 本阶段不落盘，避免和 task-7 的 rebinding 方案冲突。
    /// </summary>
    [Serializable]
    public sealed class SettingsData
    {
        public int masterVolume = SaveConstants.DefaultMasterVolume;
        public int resolutionWidth = SaveConstants.DefaultResolutionWidth;
        public int resolutionHeight = SaveConstants.DefaultResolutionHeight;
        public FullScreenMode fullScreenMode = FullScreenMode.FullScreenWindow;

        public static SettingsData CreateDefault()
        {
            return new SettingsData();
        }

        public SettingsData Clone()
        {
            return (SettingsData)MemberwiseClone();
        }

        /// <summary>把非法值收敛到可应用范围（读文件与写文件前都会调用）。</summary>
        public void Sanitize()
        {
            masterVolume = Mathf.Clamp(masterVolume, 0, 100);

            if (resolutionWidth <= 0) resolutionWidth = SaveConstants.DefaultResolutionWidth;
            if (resolutionHeight <= 0) resolutionHeight = SaveConstants.DefaultResolutionHeight;
            resolutionWidth = Mathf.Clamp(resolutionWidth, 640, 7680);
            resolutionHeight = Mathf.Clamp(resolutionHeight, 360, 4320);

            if (!Enum.IsDefined(typeof(FullScreenMode), fullScreenMode))
            {
                fullScreenMode = FullScreenMode.FullScreenWindow;
            }
        }

        /// <summary>值比较（用于判断草稿是否有未保存修改）。</summary>
        public bool ValueEquals(SettingsData other)
        {
            if (ReferenceEquals(other, null)) return false;
            return masterVolume == other.masterVolume
                && resolutionWidth == other.resolutionWidth
                && resolutionHeight == other.resolutionHeight
                && fullScreenMode == other.fullScreenMode;
        }
    }

    /// <summary>
    /// 单次跑局快照。本阶段先定义最小字段集，等 RunData 系统落地后再扩字段
    /// （扩字段必须提升 <see cref="SaveConstants.CurrentSlotSchemaVersion"/> 并补迁移）。
    /// </summary>
    [Serializable]
    public sealed class SaveRunSnapshot
    {
        public string areaId = string.Empty;
        public int corruption;
        public int sanity = 100;
        public List<string> relicIds = new List<string>();

        public SaveRunSnapshot Clone()
        {
            SaveRunSnapshot copy = (SaveRunSnapshot)MemberwiseClone();
            copy.relicIds = relicIds != null ? new List<string>(relicIds) : new List<string>();
            return copy;
        }

        public void Sanitize()
        {
            areaId = areaId != null ? areaId.Trim() : string.Empty;
            corruption = Mathf.Max(0, corruption);
            sanity = Mathf.Max(0, sanity);
            if (relicIds == null) relicIds = new List<string>();
            for (int i = relicIds.Count - 1; i >= 0; i--)
            {
                if (string.IsNullOrWhiteSpace(relicIds[i])) relicIds.RemoveAt(i);
            }
        }
    }

    /// <summary>一个存档槽的完整数据（文件 payload）。</summary>
    [Serializable]
    public sealed class SaveSlotData
    {
        public string displayName = SaveConstants.DefaultDisplayName;
        public string createdAtUtc = string.Empty;
        public string lastSavedUtc = string.Empty;
        public double playtimeSeconds;
        public float progress01;
        public string areaName = string.Empty;
        public string sceneName = string.Empty;
        public SaveRunSnapshot run = new SaveRunSnapshot();

        public static SaveSlotData CreateNew(string displayName = null)
        {
            string now = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            SaveSlotData data = new SaveSlotData();
            data.displayName = string.IsNullOrWhiteSpace(displayName)
                ? SaveConstants.DefaultDisplayName
                : displayName.Trim();
            data.createdAtUtc = now;
            data.lastSavedUtc = now;
            return data;
        }

        public SaveSlotData Clone()
        {
            SaveSlotData copy = (SaveSlotData)MemberwiseClone();
            copy.run = run != null ? run.Clone() : new SaveRunSnapshot();
            return copy;
        }

        public void Sanitize()
        {
            if (string.IsNullOrWhiteSpace(displayName)) displayName = SaveConstants.DefaultDisplayName;
            displayName = displayName.Trim();
            if (displayName.Length > 24) displayName = displayName.Substring(0, 24);

            if (double.IsNaN(playtimeSeconds) || double.IsInfinity(playtimeSeconds) || playtimeSeconds < 0d)
            {
                playtimeSeconds = 0d;
            }

            if (float.IsNaN(progress01)) progress01 = 0f;
            progress01 = Mathf.Clamp01(progress01);

            areaName = areaName != null ? areaName.Trim() : string.Empty;
            sceneName = sceneName != null ? sceneName.Trim() : string.Empty;

            createdAtUtc = NormalizeTimestamp(createdAtUtc);
            lastSavedUtc = NormalizeTimestamp(lastSavedUtc);

            if (run == null) run = new SaveRunSnapshot();
            run.Sanitize();
        }

        private static string NormalizeTimestamp(string value)
        {
            DateTime parsed;
            if (!string.IsNullOrEmpty(value)
                && DateTime.TryParse(value, CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out parsed))
            {
                return parsed.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);
            }

            return DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// 面板展示用的槽位摘要：只含 UI 需要的字段，不把整个存档对象暴露给 View。
    /// </summary>
    public sealed class SaveSlotSummary
    {
        public int slotIndex;
        public bool exists;
        public bool isCorrupt;
        public string displayName = string.Empty;
        public string lastSavedUtc = string.Empty;
        public double playtimeSeconds;
        public float progress01;
        public string areaName = string.Empty;
        public string errorMessage = string.Empty;

        public static SaveSlotSummary Empty(int slotIndex)
        {
            return new SaveSlotSummary
            {
                slotIndex = slotIndex,
                exists = false,
                isCorrupt = false,
                displayName = string.Empty,
            };
        }

        public static SaveSlotSummary Corrupt(int slotIndex, string error)
        {
            return new SaveSlotSummary
            {
                slotIndex = slotIndex,
                exists = true,
                isCorrupt = true,
                displayName = "存档损坏",
                errorMessage = TrimError(error),
            };
        }

        public static SaveSlotSummary From(int slotIndex, SaveSlotData data)
        {
            if (data == null) return Empty(slotIndex);

            return new SaveSlotSummary
            {
                slotIndex = slotIndex,
                exists = true,
                isCorrupt = false,
                displayName = data.displayName,
                lastSavedUtc = data.lastSavedUtc,
                playtimeSeconds = data.playtimeSeconds,
                progress01 = data.progress01,
                areaName = data.areaName,
            };
        }

        public DateTime GetLastSavedLocalTime()
        {
            DateTime parsed;
            if (!string.IsNullOrEmpty(lastSavedUtc)
                && DateTime.TryParse(lastSavedUtc, CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out parsed))
            {
                return parsed.ToLocalTime();
            }

            return DateTime.MinValue;
        }

        private static string TrimError(string error)
        {
            if (string.IsNullOrEmpty(error)) return "未知错误";
            return error.Length <= SaveConstants.MaxErrorMessageLength
                ? error
                : error.Substring(0, SaveConstants.MaxErrorMessageLength);
        }
    }
}
