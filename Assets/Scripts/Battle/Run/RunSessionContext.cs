using System;
using Rouge.Save;
using Rouge.UI;
using UnityEngine;

namespace Rouge.Battle.Run
{
    /// <summary>
    /// 单局会话上下文：记录本次出战使用的存档槽位与佣兵。
    ///
    /// 约定：
    /// · 默认槽位为 0，默认佣兵回退为槽位中首名 <see cref="SaveMercenary.CanDeploy"/> 的佣兵；
    /// · 若槽位不存在或没有可出战佣兵，则回退到 <see cref="DefaultMercenaryId"/>；
    /// · 本类只保存轻量静态状态，不持有场景对象，不负责存档读写失败时的流程中断。
    /// </summary>
    public static class RunSessionContext
    {
        /// <summary>没有可解析佣兵时使用的兜底佣兵 Id。</summary>
        public const string DefaultMercenaryId = "mercenary_joanna";

        private static int s_activeSlotIndex;
        private static string s_activeMercenaryId;
        private static string s_cachedFallbackMercenaryId;
        private static int s_cachedFallbackSlotIndex = int.MinValue;

        /// <summary>当前出战槽位（不会小于 0）。</summary>
        public static int ActiveSlotIndex
        {
            get { return Mathf.Max(0, s_activeSlotIndex); }
        }

        /// <summary>
        /// 当前出战佣兵 Id。
        /// 显式设置的值优先；未设置时按“首名可出战佣兵 → 默认佣兵 Id”的顺序回退。
        /// </summary>
        public static string ActiveMercenaryId
        {
            get
            {
                if (!string.IsNullOrEmpty(s_activeMercenaryId))
                {
                    return s_activeMercenaryId;
                }

                if (s_cachedFallbackSlotIndex == ActiveSlotIndex
                    && !string.IsNullOrEmpty(s_cachedFallbackMercenaryId))
                {
                    return s_cachedFallbackMercenaryId;
                }

                string resolved = ResolveMercenaryIdFromSave(null) ?? DefaultMercenaryId;
                s_cachedFallbackMercenaryId = resolved;
                s_cachedFallbackSlotIndex = ActiveSlotIndex;
                return resolved;
            }
        }

        /// <summary>是否通过 <see cref="SetActiveSession"/> 显式指定了佣兵 Id。</summary>
        public static bool HasExplicitMercenaryId
        {
            get { return !string.IsNullOrEmpty(s_activeMercenaryId); }
        }

        /// <summary>
        /// 设置本次出战会话。
        /// </summary>
        /// <param name="slotIndex">存档槽位，小于 0 时按 0 处理。</param>
        /// <param name="mercenaryId">佣兵 Id；传 null / 空串表示自动回退。</param>
        public static void SetActiveSession(int slotIndex, string mercenaryId)
        {
            s_activeSlotIndex = Mathf.Max(0, slotIndex);
            s_activeMercenaryId = string.IsNullOrWhiteSpace(mercenaryId) ? null : mercenaryId.Trim();
            InvalidateCache();
        }

        /// <summary>恢复默认会话（槽位 0、佣兵自动回退）。</summary>
        public static void ResetToDefault()
        {
            s_activeSlotIndex = 0;
            s_activeMercenaryId = null;
            InvalidateCache();
        }

        /// <summary>
        /// 解析当前出战佣兵 Id，可显式注入存档服务以隔离 EditMode 测试环境。
        /// </summary>
        public static string ResolveActiveMercenaryId(ISaveService saveService)
        {
            if (!string.IsNullOrEmpty(s_activeMercenaryId))
            {
                return s_activeMercenaryId;
            }

            string resolved = ResolveMercenaryIdFromSave(saveService);
            return string.IsNullOrEmpty(resolved) ? DefaultMercenaryId : resolved;
        }

        /// <summary>清空自动回退缓存；存档内容变化后可主动调用。</summary>
        public static void InvalidateCache()
        {
            s_cachedFallbackMercenaryId = null;
            s_cachedFallbackSlotIndex = int.MinValue;
        }

        private static string ResolveMercenaryIdFromSave(ISaveService saveService)
        {
            try
            {
                ISaveService save = saveService;
                if (save == null)
                {
                    if (!AppServices.IsInitialized)
                    {
                        return null;
                    }

                    save = AppServices.Save;
                }

                if (save == null)
                {
                    return null;
                }

                SaveSlotData data;
                SaveError error;
                string message;
                if (!save.TryLoadSlot(ActiveSlotIndex, out data, out error, out message)
                    || data == null
                    || data.hub == null)
                {
                    return null;
                }

                var mercenaries = data.hub.mercenaries;
                if (mercenaries == null)
                {
                    return null;
                }

                for (int i = 0; i < mercenaries.Count; i++)
                {
                    SaveMercenary mercenary = mercenaries[i];
                    if (mercenary != null && mercenary.CanDeploy())
                    {
                        return mercenary.id;
                    }
                }
            }
            catch (Exception)
            {
                // 会话上下文不得因存档异常阻塞战斗场景加载。
            }

            return null;
        }
    }
}
