using System;
using System.Collections.Generic;
using Rouge.Save;
using UnityEngine;

namespace Rouge.Core.Audio
{
    /// <summary>
    /// 轻量音频服务骨架（T0 占位，T4 接入正式资源）。
    ///
    /// 设计目标：
    ///   · 不持有任何 AudioClip 资源，未注册的 ID 只打印一次占位日志并返回 false，绝不抛异常；
    ///   · 由 Composition Root 创建并注入 <see cref="SettingsService"/>，无设置服务时按 100% 音量工作；
    ///   · 主音量由 <see cref="SettingsService"/> 统一写入 AudioListener.volume，
    ///     本服务不再对 source.volume 乘一次主音量，避免双重衰减；
    ///   · 非播放模式（编辑器编辑态/批处理）只记录日志，不创建场景对象，避免污染场景。
    /// </summary>
    public sealed class AudioService : IDisposable
    {
        private const string HostObjectName = "[Rouge.AudioService]";
        private const float DefaultVolume = 1f;

        private sealed class AudioCue
        {
            public AudioClip clip;
            public float volume = DefaultVolume;
        }

        private readonly SettingsService settingsService;
        private readonly Dictionary<string, AudioCue> sfxCues =
            new Dictionary<string, AudioCue>(StringComparer.Ordinal);
        private readonly Dictionary<string, AudioCue> bgmCues =
            new Dictionary<string, AudioCue>(StringComparer.Ordinal);
        private readonly HashSet<string> missingIdsLogged =
            new HashSet<string>(StringComparer.Ordinal);

        private GameObject host;
        private AudioSource sfxSource;
        private AudioSource bgmSource;
        private string currentBgmId = string.Empty;

        public AudioService(SettingsService settingsService = null)
        {
            this.settingsService = settingsService;
        }

        /// <summary>是否已 Dispose（Dispose 后所有播放请求都安全地返回 false）。</summary>
        public bool IsDisposed { get; private set; }

        /// <summary>当前 BGM ID；空字符串表示没有 BGM 在播。</summary>
        public string CurrentBgmId { get { return currentBgmId; } }

        /// <summary>已注册音效数量（诊断用）。</summary>
        public int RegisteredSfxCount { get { return sfxCues.Count; } }

        /// <summary>已注册 BGM 数量（诊断用）。</summary>
        public int RegisteredBgmCount { get { return bgmCues.Count; } }

        /// <summary>
        /// 当前主音量（0~1）。只读，用于 UI/调试展示；
        /// 实际衰减由 SettingsService 写入的 AudioListener.volume 完成。
        /// </summary>
        public float MasterVolume01
        {
            get
            {
                if (settingsService == null) return DefaultVolume;

                int volume = settingsService.AppliedVolume;
                if (volume < 0) volume = settingsService.Current.masterVolume;
                return Mathf.Clamp(volume, 0, 100) / 100f;
            }
        }

        /// <summary>注册（或覆盖）一个音效。clip 为空时等同于注销该 ID。</summary>
        public void RegisterSfx(string id, AudioClip clip, float volume = DefaultVolume)
        {
            Register(sfxCues, id, clip, volume);
            missingIdsLogged.Remove(id ?? string.Empty);
        }

        /// <summary>注册（或覆盖）一个 BGM。clip 为空时等同于注销该 ID 并停止当前 BGM。</summary>
        public void RegisterBgm(string id, AudioClip clip, float volume = DefaultVolume)
        {
            Register(bgmCues, id, clip, volume);
            missingIdsLogged.Remove(id ?? string.Empty);

            if (clip == null && currentBgmId == id)
            {
                StopBgm();
            }
        }

        /// <summary>注销音效；正在播放的实例会自然播完。</summary>
        public void UnregisterSfx(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            sfxCues.Remove(id);
            missingIdsLogged.Remove(id);
        }

        /// <summary>注销 BGM；若正在播放则立即停止。</summary>
        public void UnregisterBgm(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            bgmCues.Remove(id);
            missingIdsLogged.Remove(id);
            if (currentBgmId == id) StopBgm();
        }

        /// <summary>是否已注册可播放的音效。</summary>
        public bool HasSfx(string id)
        {
            return TryGetCue(sfxCues, id) != null;
        }

        /// <summary>是否已注册可播放的 BGM。</summary>
        public bool HasBgm(string id)
        {
            return TryGetCue(bgmCues, id) != null;
        }

        /// <summary>
        /// 播放一次性音效。ID 未注册/资源缺失/非播放模式时返回 false（占位日志只打一次）。
        /// </summary>
        public bool PlaySfx(string id, float volumeScale = DefaultVolume)
        {
            if (IsDisposed)
            {
                Debug.LogWarning("[AudioService] 已释放，忽略音效请求：" + id);
                return false;
            }

            AudioCue cue = TryGetCue(sfxCues, id);
            if (cue == null || cue.clip == null)
            {
                LogMissingOnce("音效", id);
                return false;
            }

            if (!Application.isPlaying)
            {
                LogMissingOnce("音效（非播放模式）", id);
                return false;
            }

            float volume = Mathf.Clamp01(cue.volume * Mathf.Clamp01(volumeScale));
            if (volume <= 0f) return false;

            AudioSource source = EnsureSfxSource();
            if (source == null) return false;

            source.PlayOneShot(cue.clip, volume);
            return true;
        }

        /// <summary>
        /// 切换 BGM。与当前曲目相同且在播放时直接返回 true；未注册/资源缺失/非播放模式返回 false。
        /// </summary>
        public bool PlayBgm(string id, float volumeScale = DefaultVolume)
        {
            if (IsDisposed)
            {
                Debug.LogWarning("[AudioService] 已释放，忽略 BGM 请求：" + id);
                return false;
            }

            AudioCue cue = TryGetCue(bgmCues, id);
            if (cue == null || cue.clip == null)
            {
                LogMissingOnce("BGM", id);
                return false;
            }

            if (!Application.isPlaying)
            {
                LogMissingOnce("BGM（非播放模式）", id);
                return false;
            }

            if (currentBgmId == id && bgmSource != null && bgmSource.isPlaying)
            {
                return true;
            }

            AudioSource source = EnsureBgmSource();
            if (source == null) return false;

            source.clip = cue.clip;
            source.loop = true;
            source.volume = Mathf.Clamp01(cue.volume * Mathf.Clamp01(volumeScale));
            source.Play();
            currentBgmId = id;
            return true;
        }

        /// <summary>停止 BGM（无 BGM 时也是安全的空操作）。</summary>
        public void StopBgm()
        {
            if (bgmSource != null)
            {
                bgmSource.Stop();
                bgmSource.clip = null;
            }

            currentBgmId = string.Empty;
        }

        /// <summary>停止所有声音（保留注册表，便于场景切换后重播）。</summary>
        public void StopAll()
        {
            StopBgm();
            if (sfxSource != null) sfxSource.Stop();
        }

        public void Dispose()
        {
            if (IsDisposed) return;
            IsDisposed = true;

            StopAll();
            sfxCues.Clear();
            bgmCues.Clear();
            missingIdsLogged.Clear();

            if (host != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(host);
                else UnityEngine.Object.DestroyImmediate(host);
            }

            host = null;
            sfxSource = null;
            bgmSource = null;
        }

        private static void Register(Dictionary<string, AudioCue> cues, string id, AudioClip clip, float volume)
        {
            if (string.IsNullOrEmpty(id)) return;

            if (clip == null)
            {
                cues.Remove(id);
                return;
            }

            AudioCue cue = new AudioCue();
            cue.clip = clip;
            cue.volume = Mathf.Clamp01(volume);
            cues[id] = cue;
        }

        private static AudioCue TryGetCue(Dictionary<string, AudioCue> cues, string id)
        {
            if (string.IsNullOrEmpty(id)) return null;

            AudioCue cue;
            return cues.TryGetValue(id, out cue) ? cue : null;
        }

        private void LogMissingOnce(string kind, string id)
        {
            string key = kind + ":" + (id ?? string.Empty);
            if (!missingIdsLogged.Add(key)) return;

            Debug.Log("[AudioService] 占位：" + kind + " 资源尚未接入（id=" + id + "），本次播放被安全跳过");
        }

        private AudioSource EnsureSfxSource()
        {
            if (sfxSource != null) return sfxSource;

            GameObject createdHost = EnsureHost();
            if (createdHost == null) return null;

            sfxSource = createdHost.AddComponent<AudioSource>();
            sfxSource.playOnAwake = false;
            sfxSource.loop = false;
            sfxSource.spatialBlend = 0f;
            sfxSource.volume = 1f;
            return sfxSource;
        }

        private AudioSource EnsureBgmSource()
        {
            if (bgmSource != null) return bgmSource;

            GameObject createdHost = EnsureHost();
            if (createdHost == null) return null;

            bgmSource = createdHost.AddComponent<AudioSource>();
            bgmSource.playOnAwake = false;
            bgmSource.loop = true;
            bgmSource.spatialBlend = 0f;
            bgmSource.volume = 1f;
            return bgmSource;
        }

        private GameObject EnsureHost()
        {
            if (host != null) return host;

            if (!Application.isPlaying)
            {
                LogMissingOnce("音频宿主", "非播放模式");
                return null;
            }

            host = new GameObject(HostObjectName);
            UnityEngine.Object.DontDestroyOnLoad(host);
            return host;
        }
    }
}
