using System;
using System.Collections.Generic;
using Rouge.Save;
using Rouge.UI;
using UnityEngine;

namespace Rouge.Battle.Run
{
    /// <summary>
    /// 单局会话上下文：记录本次出战使用的存档槽位、佣兵、Q/E 配装、工作台加成与战前预装补给。
    ///
    /// 约定：
    /// · 默认槽位为 0，默认佣兵回退为槽位中首名 <see cref="SaveMercenary.CanDeploy"/> 的佣兵；
    /// · 若槽位不存在或没有可出战佣兵，则回退到 <see cref="DefaultMercenaryId"/>；
    /// · 直接启动 battle.unity（没有经过据点面板）时，Q/E/工作台/预装补给全部回退到默认值，
    ///   保证旧测试与场景直启不因缺少上下文而报错；
    /// · 本类只保存轻量静态状态，不持有场景对象，不负责存档读写失败时的流程中断。
    /// </summary>
    public static class RunSessionContext
    {
        /// <summary>没有可解析佣兵时使用的兜底佣兵 Id。</summary>
        public const string DefaultMercenaryId = "mercenary_joanna";

        /// <summary>未显式配装时使用的默认 Q 技能 Id。</summary>
        public const string DefaultQSkillId = SaveConstants.DefaultQSkillId;

        /// <summary>未显式配装时使用的默认 E 技能 Id。</summary>
        public const string DefaultESkillId = SaveConstants.DefaultESkillId;

        /// <summary>
        /// 主菜单「开始 / 继续」与结算「返回据点」的目标场景名（M4 起据点作为跨场景枢纽）。
        /// 场景需加入 Build Settings；未加入时调用方会退回主菜单并在控制台报错。
        /// </summary>
        public const string HubSceneName = "Hub";

        private static int s_activeSlotIndex;
        private static string s_activeMercenaryId;
        private static string s_cachedFallbackMercenaryId;
        private static int s_cachedFallbackSlotIndex = int.MinValue;

        private static string s_equippedQSkillId;
        private static string s_equippedESkillId;
        private static int s_workshopMaxHpBonus;
        private static float s_workshopSellBonusRatio;
        private static List<SaveItemStack> s_preRunLoadoutItems = new List<SaveItemStack>();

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

        /// <summary>本局 Q 技能 id（未显式设置时回退到默认技能）。</summary>
        public static string EquippedQSkillId
        {
            get { return NormalizeSkillId(s_equippedQSkillId, DefaultQSkillId); }
        }

        /// <summary>本局 E 技能 id（未显式设置时回退到默认技能）。</summary>
        public static string EquippedESkillId
        {
            get { return NormalizeSkillId(s_equippedESkillId, DefaultESkillId); }
        }

        /// <summary>工作台 max_hp 提供的生命上限加成（默认 0，直接启动 battle 时无加成）。</summary>
        public static int WorkshopMaxHpBonus
        {
            get { return Mathf.Max(0, s_workshopMaxHpBonus); }
        }

        /// <summary>工作台 sell_bonus 提供的变现比例加成（0.05 = +5%；默认 0）。</summary>
        public static float WorkshopSellBonusRatio
        {
            get { return Mathf.Max(0f, s_workshopSellBonusRatio); }
        }

        /// <summary>战前预装补给数量（不含空堆）。</summary>
        public static int PreRunLoadoutCount
        {
            get { return s_preRunLoadoutItems != null ? s_preRunLoadoutItems.Count : 0; }
        }

        /// <summary>是否有战前预装补给。</summary>
        public static bool HasPreRunLoadout
        {
            get { return PreRunLoadoutCount > 0; }
        }

        /// <summary>
        /// 是否存在任何「战前上下文」：显式佣兵 / 非空预装补给 / 工作台生命加成。
        /// 直接启动 battle.unity（未经主菜单或据点）时三者全为假，战斗侧据此保持预制体默认行为不变。
        /// </summary>
        public static bool HasPreRunPayload
        {
            get { return HasExplicitMercenaryId || HasPreRunLoadout || WorkshopMaxHpBonus > 0; }
        }

        /// <summary>
        /// 战前预装补给的只读视图（下潜时由战斗场景导入局内背包）。
        /// 不要直接修改返回对象；需要改动请调用 <see cref="SetPreRunLoadout(IEnumerable{SaveItemStack})"/>。
        /// </summary>
        public static IReadOnlyList<SaveItemStack> PreRunLoadoutItems
        {
            get
            {
                if (s_preRunLoadoutItems == null) s_preRunLoadoutItems = new List<SaveItemStack>();
                return s_preRunLoadoutItems;
            }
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

        /// <summary>设置本次出战会话，同时写入 Q/E 配装（据点服务下潜准备使用）。</summary>
        public static void SetActiveSession(
            int slotIndex,
            string mercenaryId,
            string equippedQSkillId,
            string equippedESkillId)
        {
            SetActiveSession(slotIndex, mercenaryId);
            SetEquippedSkills(equippedQSkillId, equippedESkillId);
        }

        /// <summary>写入本局 Q/E 配装；空值回退默认技能。</summary>
        public static void SetEquippedSkills(string equippedQSkillId, string equippedESkillId)
        {
            s_equippedQSkillId = NormalizeSkillId(equippedQSkillId, DefaultQSkillId);
            s_equippedESkillId = NormalizeSkillId(equippedESkillId, DefaultESkillId);
        }

        /// <summary>写入本局工作台加成。</summary>
        public static void SetWorkshopBonuses(int maxHpBonus, float sellBonusRatio)
        {
            s_workshopMaxHpBonus = Mathf.Max(0, maxHpBonus);
            s_workshopSellBonusRatio = Mathf.Max(0f, sellBonusRatio);
        }

        /// <summary>一次性写入下潜所需的全部上下文（据点服务 PrepareDeployment 使用）。</summary>
        public static void SetPreRunLoadout(
            string equippedQSkillId,
            string equippedESkillId,
            int workshopMaxHpBonus,
            float workshopSellBonusRatio,
            IEnumerable<SaveItemStack> items)
        {
            SetEquippedSkills(equippedQSkillId, equippedESkillId);
            SetWorkshopBonuses(workshopMaxHpBonus, workshopSellBonusRatio);
            SetPreRunLoadout(items);
        }

        /// <summary>写入战前预装补给（会深拷贝，调用方之后修改源列表不影响本上下文）。</summary>
        public static void SetPreRunLoadout(IEnumerable<SaveItemStack> items)
        {
            if (s_preRunLoadoutItems == null) s_preRunLoadoutItems = new List<SaveItemStack>();
            s_preRunLoadoutItems.Clear();

            if (items == null) return;
            foreach (SaveItemStack stack in items)
            {
                if (stack == null || stack.IsEmpty()) continue;
                s_preRunLoadoutItems.Add(stack.Clone());
            }
        }

        /// <summary>清空战前预装补给。</summary>
        public static void ClearPreRunLoadout()
        {
            if (s_preRunLoadoutItems != null) s_preRunLoadoutItems.Clear();
        }

        /// <summary>返回战前预装补给的深拷贝（战斗导入背包时使用，避免直接改动上下文状态）。</summary>
        public static List<SaveItemStack> CopyPreRunLoadoutItems()
        {
            List<SaveItemStack> copy = new List<SaveItemStack>();
            if (s_preRunLoadoutItems == null) return copy;

            for (int i = 0; i < s_preRunLoadoutItems.Count; i++)
            {
                SaveItemStack stack = s_preRunLoadoutItems[i];
                if (stack != null && !stack.IsEmpty()) copy.Add(stack.Clone());
            }

            return copy;
        }

        /// <summary>恢复默认会话（槽位 0、佣兵自动回退、清空 Q/E/工作台/预装补给）。</summary>
        public static void ResetToDefault()
        {
            s_activeSlotIndex = 0;
            s_activeMercenaryId = null;
            s_equippedQSkillId = null;
            s_equippedESkillId = null;
            s_workshopMaxHpBonus = 0;
            s_workshopSellBonusRatio = 0f;
            if (s_preRunLoadoutItems != null) s_preRunLoadoutItems.Clear();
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

                // v3：优先使用据点记录的出战佣兵（activeMercenaryId），失效时再回退首名可出战佣兵。
                SaveMercenary active = data.hub.FindMercenary(data.hub.activeMercenaryId);
                if (active != null && active.CanDeploy())
                {
                    return active.id;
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

        private static string NormalizeSkillId(string value, string fallbackId)
        {
            string trimmed = value != null ? value.Trim() : string.Empty;
            return trimmed.Length > 0 ? trimmed : fallbackId;
        }
    }
}
