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

    /// <summary>物品在背包体系中的位置（v2）。</summary>
    public enum ItemPlacement
    {
        /// <summary>主背包格位，受背包容量与槽位索引约束，死亡/失败会掉落。</summary>
        Backpack = 0,

        /// <summary>贴身安全格，死亡/撤离失败不会掉落。</summary>
        SafePocket = 1,

        /// <summary>随身补给槽，由快捷使用（R）读取。</summary>
        CarrySlot = 2,
    }

    /// <summary>佣兵在据点名册中的状态（v2）。</summary>
    public enum MercenaryStatus
    {
        /// <summary>可用，可派遣进入下一局。</summary>
        Available = 0,

        /// <summary>疗养中，需等待若干局后恢复。</summary>
        Recovering = 1,

        /// <summary>疯狂滞留，理智归零后滞留据点，需事件/治疗解救。</summary>
        Insane = 2,

        /// <summary>真死，进度清空且不可恢复。</summary>
        Dead = 3,

        /// <summary>篡夺滞留，腐化满值后被深渊占据，仅作据点状态保留。</summary>
        Usurped = 4,
    }

    /// <summary>
    /// 存档模型通用的清洗工具（内部使用）。
    /// 集中放在这里，保证各模型 Sanitize 的裁剪/去重规则一致。
    /// </summary>
    internal static class SaveModelUtility
    {
        /// <summary>裁剪 ID：去空白、截断到 <see cref="SaveConstants.MaxIdLength"/>。</summary>
        public static string TrimId(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;
            string trimmed = value.Trim();
            return trimmed.Length <= SaveConstants.MaxIdLength
                ? trimmed
                : trimmed.Substring(0, SaveConstants.MaxIdLength);
        }

        /// <summary>原地清洗 ID 列表：去空白、去重、保持首次出现顺序。</summary>
        public static void SanitizeIdList(List<string> ids)
        {
            if (ids == null) return;

            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            int write = 0;
            for (int read = 0; read < ids.Count; read++)
            {
                string id = TrimId(ids[read]);
                if (id.Length == 0) continue;
                if (!seen.Add(id)) continue;
                ids[write] = id;
                write++;
            }

            if (write < ids.Count) ids.RemoveRange(write, ids.Count - write);
        }

        /// <summary>枚举值非法时回退到默认值（可疑数据不猜语义）。</summary>
        public static T SanitizeEnum<T>(T value, T fallback) where T : struct
        {
            return Enum.IsDefined(typeof(T), value) ? value : fallback;
        }

        /// <summary>把 id 收敛到合法长度；为空时回退到默认 id（用于旧档缺字段的兼容）。</summary>
        public static string TrimIdOrDefault(string value, string fallbackId)
        {
            string trimmed = TrimId(value);
            return trimmed.Length > 0 ? trimmed : TrimId(fallbackId);
        }

        /// <summary>原地移除列表中的 null 元素。</summary>
        public static void RemoveNulls<T>(List<T> list) where T : class
        {
            if (list == null) return;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i] == null) list.RemoveAt(i);
            }
        }

        /// <summary>
        /// 原地清洗物品堆叠列表：去 null、去空堆、同格同物品合并（不丢数量），
        /// 指定了合法槽位索引时保证一格只保留一种物品。
        /// </summary>
        public static void SanitizeStackList(List<SaveItemStack> stacks)
        {
            if (stacks == null) return;

            Dictionary<string, int> keptIndexBySlot = new Dictionary<string, int>(StringComparer.Ordinal);
            int write = 0;
            for (int read = 0; read < stacks.Count; read++)
            {
                SaveItemStack stack = stacks[read];
                if (stack == null) continue;

                stack.Sanitize();
                if (stack.IsEmpty()) continue;

                string slotKey = null;
                if (stack.slotIndex >= 0)
                {
                    slotKey = ((int)stack.placement).ToString(CultureInfo.InvariantCulture)
                        + ":" + stack.slotIndex.ToString(CultureInfo.InvariantCulture);
                }

                int keptIndex;
                if (slotKey != null && keptIndexBySlot.TryGetValue(slotKey, out keptIndex))
                {
                    SaveItemStack kept = stacks[keptIndex];
                    if (kept.itemId == stack.itemId)
                    {
                        kept.count = Mathf.Clamp(kept.count + stack.count, 0, SaveConstants.MaxItemStackCount);
                    }

                    continue;
                }

                if (slotKey != null) keptIndexBySlot[slotKey] = write;
                stacks[write] = stack;
                write++;
            }

            if (write < stacks.Count) stacks.RemoveRange(write, stacks.Count - write);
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
    /// 单件物品堆叠（v2 背包 / 仓库共用）。
    /// slotIndex 为 -1 表示“尚未放入具体格位”，用于拾取动画或迁移过程中的临时态。
    /// </summary>
    [Serializable]
    public sealed class SaveItemStack
    {
        public int slotIndex = -1;
        public string itemId = string.Empty;
        public int count = 1;
        public ItemPlacement placement = ItemPlacement.Backpack;

        public static SaveItemStack Create(string itemId, int count, int slotIndex, ItemPlacement placement)
        {
            SaveItemStack stack = new SaveItemStack();
            stack.itemId = itemId ?? string.Empty;
            stack.count = count;
            stack.slotIndex = slotIndex;
            stack.placement = placement;
            stack.Sanitize();
            return stack;
        }

        public SaveItemStack Clone()
        {
            return (SaveItemStack)MemberwiseClone();
        }

        /// <summary>空堆（无 itemId 或数量为 0）不参与落盘。</summary>
        public bool IsEmpty()
        {
            return string.IsNullOrEmpty(itemId) || count <= 0;
        }

        public void Sanitize()
        {
            itemId = SaveModelUtility.TrimId(itemId);
            count = Mathf.Clamp(count, 0, SaveConstants.MaxItemStackCount);
            if (slotIndex < -1) slotIndex = -1;
            placement = SaveModelUtility.SanitizeEnum(placement, ItemPlacement.Backpack);
        }
    }

    /// <summary>技能槽的侵蚀/堕化状态（v2）。</summary>
    [Serializable]
    public sealed class SaveSkillSlotState
    {
        public int slotIndex = -1;
        public string skillId = string.Empty;

        /// <summary>被堕化词条改写后的技能 ID；为空表示该槽未被堕化。</summary>
        public string corruptedSkillId = string.Empty;

        /// <summary>是否已发生侵蚀（技能被替换/强化为堕化形态）。</summary>
        public bool eroded;

        public SaveSkillSlotState Clone()
        {
            return (SaveSkillSlotState)MemberwiseClone();
        }

        public void Sanitize()
        {
            if (slotIndex < -1) slotIndex = -1;
            skillId = SaveModelUtility.TrimId(skillId);
            corruptedSkillId = SaveModelUtility.TrimId(corruptedSkillId);
            if (corruptedSkillId.Length > 0) eroded = true;
        }
    }

    /// <summary>
    /// 单次跑局快照（v2）。
    ///
    /// v1 字段（areaId / corruption / sanity / relicIds）保持不变以兼容旧档；
    /// v2 增加：腐化阶段、赐福/堕化词条/突变、誓约、背包与容器状态、技能槽侵蚀状态。
    /// 任何结构变更都必须提升 <see cref="SaveConstants.CurrentSlotSchemaVersion"/> 并补迁移。
    /// </summary>
    [Serializable]
    public sealed class SaveRunSnapshot
    {
        public string areaId = string.Empty;

        /// <summary>腐化值，0~100。</summary>
        public int corruption;

        /// <summary>理智值，0~100；0 表示疯狂。</summary>
        public int sanity = 100;

        /// <summary>腐化阶段：0 正常 / 1 异变(30) / 2 深渊(60) / 3 临界(85) / 4 篡夺(100)。</summary>
        public int corruptionStage;

        /// <summary>已经触发过的腐化阈值，避免重复播报与重复事件。</summary>
        public List<int> triggeredCorruptionThresholds = new List<int>();

        /// <summary>v1 遗留的通用遗物/持有物 ID 列表，保留以无损读取旧档。</summary>
        public List<string> relicIds = new List<string>();

        /// <summary>本局获得的赐福词条 ID。</summary>
        public List<string> blessingIds = new List<string>();

        /// <summary>本局获得的堕化词条 ID（技能堕化方向）。</summary>
        public List<string> corruptedPerkIds = new List<string>();

        /// <summary>本局获得的深渊突变 ID。</summary>
        public List<string> mutationIds = new List<string>();

        /// <summary>当前生效的誓约 ID；为空表示未立誓。</summary>
        public string oathId = string.Empty;

        /// <summary>誓约进度（计数由具体誓约定义解释）。</summary>
        public int oathProgress;

        /// <summary>誓约是否已破裂（破裂后只保留记录，不再给予奖励）。</summary>
        public bool oathBroken;

        /// <summary>局内背包：主背包格 + 贴身安全格 + 随身补给槽。</summary>
        public List<SaveItemStack> inventory = new List<SaveItemStack>();

        /// <summary>本局已开启过的容器 ID（防止重复掉落）。</summary>
        public List<string> openedContainerIds = new List<string>();

        /// <summary>本局已破坏的容器 ID（可破坏容器被打碎后不再交互）。</summary>
        public List<string> brokenContainerIds = new List<string>();

        /// <summary>技能槽侵蚀/堕化状态。</summary>
        public List<SaveSkillSlotState> skillSlots = new List<SaveSkillSlotState>();

        /// <summary>由腐化值推导阶段，保证阶段与数值永远一致。</summary>
        public static int ResolveCorruptionStage(int corruptionValue)
        {
            if (corruptionValue >= 100) return 4;
            if (corruptionValue >= 85) return 3;
            if (corruptionValue >= 60) return 2;
            if (corruptionValue >= 30) return 1;
            return 0;
        }

        /// <summary>取随身补给槽的第一件可用物品（快捷使用 R 的读取入口）。</summary>
        public SaveItemStack FindFirstCarrySlotItem()
        {
            if (inventory == null) return null;
            for (int i = 0; i < inventory.Count; i++)
            {
                SaveItemStack stack = inventory[i];
                if (stack == null || stack.IsEmpty()) continue;
                if (stack.placement == ItemPlacement.CarrySlot) return stack;
            }

            return null;
        }

        public SaveRunSnapshot Clone()
        {
            SaveRunSnapshot copy = (SaveRunSnapshot)MemberwiseClone();

            copy.triggeredCorruptionThresholds = triggeredCorruptionThresholds != null
                ? new List<int>(triggeredCorruptionThresholds)
                : new List<int>();
            copy.relicIds = relicIds != null ? new List<string>(relicIds) : new List<string>();
            copy.blessingIds = blessingIds != null ? new List<string>(blessingIds) : new List<string>();
            copy.corruptedPerkIds = corruptedPerkIds != null ? new List<string>(corruptedPerkIds) : new List<string>();
            copy.mutationIds = mutationIds != null ? new List<string>(mutationIds) : new List<string>();
            copy.openedContainerIds = openedContainerIds != null
                ? new List<string>(openedContainerIds)
                : new List<string>();
            copy.brokenContainerIds = brokenContainerIds != null
                ? new List<string>(brokenContainerIds)
                : new List<string>();

            copy.inventory = new List<SaveItemStack>();
            if (inventory != null)
            {
                for (int i = 0; i < inventory.Count; i++)
                {
                    if (inventory[i] != null) copy.inventory.Add(inventory[i].Clone());
                }
            }

            copy.skillSlots = new List<SaveSkillSlotState>();
            if (skillSlots != null)
            {
                for (int i = 0; i < skillSlots.Count; i++)
                {
                    if (skillSlots[i] != null) copy.skillSlots.Add(skillSlots[i].Clone());
                }
            }

            return copy;
        }

        public void Sanitize()
        {
            areaId = areaId != null ? areaId.Trim() : string.Empty;

            corruption = Mathf.Clamp(corruption, 0, 100);
            sanity = Mathf.Clamp(sanity, 0, 100);
            corruptionStage = ResolveCorruptionStage(corruption);

            if (triggeredCorruptionThresholds == null) triggeredCorruptionThresholds = new List<int>();
            for (int i = triggeredCorruptionThresholds.Count - 1; i >= 0; i--)
            {
                int threshold = triggeredCorruptionThresholds[i];
                if (threshold != 30 && threshold != 60 && threshold != 85 && threshold != 100)
                {
                    triggeredCorruptionThresholds.RemoveAt(i);
                }
            }

            if (corruptionStage >= 1) AddThreshold(triggeredCorruptionThresholds, 30);
            if (corruptionStage >= 2) AddThreshold(triggeredCorruptionThresholds, 60);
            if (corruptionStage >= 3) AddThreshold(triggeredCorruptionThresholds, 85);
            if (corruptionStage >= 4) AddThreshold(triggeredCorruptionThresholds, 100);
            triggeredCorruptionThresholds.Sort();

            if (relicIds == null) relicIds = new List<string>();
            if (blessingIds == null) blessingIds = new List<string>();
            if (corruptedPerkIds == null) corruptedPerkIds = new List<string>();
            if (mutationIds == null) mutationIds = new List<string>();
            if (openedContainerIds == null) openedContainerIds = new List<string>();
            if (brokenContainerIds == null) brokenContainerIds = new List<string>();

            SaveModelUtility.SanitizeIdList(relicIds);
            SaveModelUtility.SanitizeIdList(blessingIds);
            SaveModelUtility.SanitizeIdList(corruptedPerkIds);
            SaveModelUtility.SanitizeIdList(mutationIds);
            SaveModelUtility.SanitizeIdList(openedContainerIds);
            SaveModelUtility.SanitizeIdList(brokenContainerIds);

            oathId = SaveModelUtility.TrimId(oathId);
            oathProgress = Mathf.Max(0, oathProgress);
            if (oathId.Length == 0)
            {
                oathProgress = 0;
                oathBroken = false;
            }

            if (inventory == null) inventory = new List<SaveItemStack>();
            SaveModelUtility.SanitizeStackList(inventory);

            if (skillSlots == null) skillSlots = new List<SaveSkillSlotState>();
            SanitizeSkillSlots();
        }

        private void SanitizeSkillSlots()
        {
            HashSet<int> seenSlots = new HashSet<int>();
            int write = 0;
            for (int read = 0; read < skillSlots.Count; read++)
            {
                SaveSkillSlotState state = skillSlots[read];
                if (state == null) continue;

                state.Sanitize();
                if (state.skillId.Length == 0 && state.corruptedSkillId.Length == 0)
                {
                    state.eroded = false;
                    continue;
                }

                if (state.slotIndex >= 0 && !seenSlots.Add(state.slotIndex)) continue;

                skillSlots[write] = state;
                write++;
            }

            if (write < skillSlots.Count) skillSlots.RemoveRange(write, skillSlots.Count - write);
        }

        private static void AddThreshold(List<int> thresholds, int value)
        {
            if (!thresholds.Contains(value)) thresholds.Add(value);
        }
    }

    /// <summary>据点佣兵名册中的一名佣兵（v2）。</summary>
    [Serializable]
    public sealed class SaveMercenary
    {
        public string id = string.Empty;
        public string name = SaveConstants.DefaultMercenaryName;
        public string classId = string.Empty;

        /// <summary>
        /// 战前配装的 Q 技能 id（v3 新增，跨局保存）。新档默认空槽（空串）：
        /// GDD 只允许装配「已解锁」技能，圣光斩 / 光切必须先在技能树解锁，不能再当新档默认。
        /// 是否存在于全局技能池 / 是否已解锁由据点服务（HubDataService）校验，模型层只做 id 清洗。
        /// </summary>
        public string equippedQSkillId = string.Empty;

        /// <summary>战前配装的 E 技能 id（v3 新增，跨局保存）。新档默认空槽（空串）。</summary>
        public string equippedESkillId = string.Empty;

        public int level = 1;
        public int experience;

        public MercenaryStatus status = MercenaryStatus.Available;

        /// <summary>疗养剩余局数；0 表示本局结束后可归队。仅 Recovering 有意义。</summary>
        public int recoveryRunsRemaining;

        /// <summary>
        /// 【v3 遗留字段，禁止业务代码读写】佣兵个人欠债已废弃。
        /// v4 起欠债统一记在 <see cref="SaveHubSnapshot.debtAmount"/>（玩家级）；
        /// 保留这两个字段只为让 v3 旧档能被反序列化 + 让迁移步骤把值搬走，
        /// 加载后由 <see cref="SaveHubSnapshot.Sanitize"/> 汇总并清零。
        /// </summary>
        public bool isInDebt;

        /// <summary>【v3 遗留字段，禁止业务代码读写】见 <see cref="isInDebt"/>。</summary>
        public int debtAmount;

        /// <summary>腐化值，0~100，跨局绑定的双轴之一。</summary>
        public int corruption;

        /// <summary>理智值，0~100，跨局绑定的双轴之一。</summary>
        public int sanity = 100;

        /// <summary>永久腐化下限：由真死/深渊事件写入，随佣兵档案保留，不因单局结束而回落。</summary>
        public int permanentCorruptionFloor;

        /// <summary>
        /// 【v5 新增】已解锁的技能树节点 id 列表（<see cref="Rouge.Core.Data.SkillTreeCatalog"/> 的节点 id）。
        /// 技能树是永久成长：解锁后跨局保留，真死也不清空。加载时由服务按前置关系重新清洗。
        /// </summary>
        public List<string> unlockedSkillNodeIds = new List<string>();

        /// <summary>
        /// 【v5 新增】技能树击杀经验累计值（每击杀 +15，每 30 点换 1 个技能点）。
        /// 与 <see cref="experience"/>（角色等级经验）相互独立，互不换算。
        /// </summary>
        public int skillKillExp;

        public static SaveMercenary Create(string id, string name, string classId = null)
        {
            SaveMercenary mercenary = new SaveMercenary();
            mercenary.id = id ?? string.Empty;
            mercenary.name = string.IsNullOrWhiteSpace(name) ? SaveConstants.DefaultMercenaryName : name;
            mercenary.classId = classId ?? string.Empty;
            mercenary.Sanitize();
            return mercenary;
        }

        /// <summary>UI 展示用的中文状态名。</summary>
        public string GetStatusDisplayName()
        {
            switch (status)
            {
                case MercenaryStatus.Available:
                    return "可用";
                case MercenaryStatus.Recovering:
                    return "疗养";
                case MercenaryStatus.Insane:
                    return "疯狂滞留";
                case MercenaryStatus.Dead:
                    return "真死";
                case MercenaryStatus.Usurped:
                    return "篡夺滞留";
                default:
                    return "未知";
            }
        }

        /// <summary>是否仍在名册中“活着”（真死不参与派遣与疗养倒计时）。</summary>
        public bool IsAlive()
        {
            return status != MercenaryStatus.Dead;
        }

        /// <summary>该佣兵本次是否可以被派遣进入跑局。</summary>
        public bool CanDeploy()
        {
            return status == MercenaryStatus.Available;
        }

        public SaveMercenary Clone()
        {
            SaveMercenary clone = (SaveMercenary)MemberwiseClone();
            // MemberwiseClone 是浅拷贝：v5 的技能树解锁列表必须单独复制，避免两局共享同一个 List。
            clone.unlockedSkillNodeIds = unlockedSkillNodeIds != null
                ? new List<string>(unlockedSkillNodeIds)
                : new List<string>();
            return clone;
        }

        public void Sanitize()
        {
            id = SaveModelUtility.TrimId(id);
            name = name != null ? name.Trim() : string.Empty;
            if (name.Length == 0) name = SaveConstants.DefaultMercenaryName;
            if (name.Length > 24) name = name.Substring(0, 24);

            classId = SaveModelUtility.TrimId(classId);

            // v3：Q/E 配装跨局保存。口径（GDD v3.1:403）：只允许装配「已解锁」技能，因此新档默认空槽；
            // 这里只清洗 id，不再回退默认技能——否则空槽会被强行塞回圣光斩 / 光切，
            // 让技能树 u23 / u9 的解锁链条失去意义（这正是本次修复要消除的旧行为）。
            // 旧档兼容：v2→v3 迁移（SaveMigration.MigrateSlotV2ToV3）会为缺字段的旧档补写默认技能，
            // 已进入 v3+ 的存档若玩家清空过槽位，则保持空槽，不被重新灌入默认值。
            equippedQSkillId = SaveModelUtility.TrimId(equippedQSkillId);
            equippedESkillId = SaveModelUtility.TrimId(equippedESkillId);

            level = Mathf.Max(1, level);
            experience = Mathf.Max(0, experience);

            status = SaveModelUtility.SanitizeEnum(status, MercenaryStatus.Available);
            recoveryRunsRemaining = Mathf.Max(0, recoveryRunsRemaining);
            if (status == MercenaryStatus.Available || status == MercenaryStatus.Dead)
            {
                recoveryRunsRemaining = 0;
            }

            debtAmount = Mathf.Max(0, debtAmount);
            if (debtAmount > 0) isInDebt = true;
            if (!isInDebt) debtAmount = 0;

            corruption = Mathf.Clamp(corruption, 0, 100);
            sanity = Mathf.Clamp(sanity, 0, 100);
            permanentCorruptionFloor = Mathf.Clamp(permanentCorruptionFloor, 0, corruption);

            SanitizeSkillTree();
        }

        /// <summary>
        /// v5：技能树解锁列表去空 / 去重 / 去非法 id，击杀经验夹取为非负。
        /// 前置关系不在模型层校验（由 <see cref="Rouge.Core.Data.SkillTreeCatalog"/> 与服务负责）。
        /// </summary>
        private void SanitizeSkillTree()
        {
            if (unlockedSkillNodeIds == null)
            {
                unlockedSkillNodeIds = new List<string>();
            }

            List<string> cleaned = new List<string>(unlockedSkillNodeIds.Count);
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < unlockedSkillNodeIds.Count; i++)
            {
                string nodeId = SaveModelUtility.TrimId(unlockedSkillNodeIds[i]);
                if (nodeId.Length == 0 || !Rouge.Core.Data.SkillTreeCatalog.Contains(nodeId) || !seen.Add(nodeId))
                {
                    continue;
                }

                cleaned.Add(nodeId);
            }

            unlockedSkillNodeIds = cleaned;
            skillKillExp = Mathf.Max(0, skillKillExp);
        }
    }

    /// <summary>工作台永久强化项（v2）。</summary>
    [Serializable]
    public sealed class SaveWorkshopUpgrade
    {
        public string upgradeId = string.Empty;
        public int level;

        public static SaveWorkshopUpgrade Create(string upgradeId, int level)
        {
            SaveWorkshopUpgrade upgrade = new SaveWorkshopUpgrade();
            upgrade.upgradeId = upgradeId ?? string.Empty;
            upgrade.level = level;
            upgrade.Sanitize();
            return upgrade;
        }

        public SaveWorkshopUpgrade Clone()
        {
            return (SaveWorkshopUpgrade)MemberwiseClone();
        }

        public bool IsEmpty()
        {
            return string.IsNullOrEmpty(upgradeId) || level <= 0;
        }

        public void Sanitize()
        {
            upgradeId = SaveModelUtility.TrimId(upgradeId);
            level = Mathf.Max(0, level);
        }
    }

    /// <summary>
    /// 据点（Hub）状态（v2）。
    /// 只持久化“跨跑局”的资产与人员：物资货币、仓库、佣兵名册、工作台强化等级。
    /// </summary>
    [Serializable]
    public sealed class SaveHubSnapshot
    {
        /// <summary>据点唯一软货币「物资」。</summary>
        public int supplies;

        /// <summary>
        /// 玩家欠债（玩家级，单位物资；v4 新增）。&gt;0 时一键变现收益会按比例自动扣缴还债。
        /// 旧档记录在佣兵个人身上的欠债，会在 <see cref="Sanitize"/> 中汇总到这里并清零。
        /// </summary>
        public int debtAmount;

        /// <summary>仓库物品（无容量惩罚，格子索引复用 ItemPlacement.Backpack 语义）。</summary>
        public List<SaveItemStack> warehouseItems = new List<SaveItemStack>();

        /// <summary>佣兵名册。</summary>
        public List<SaveMercenary> mercenaries = new List<SaveMercenary>();

        /// <summary>工作台永久强化等级列表（ID 唯一，等级 &gt; 0 才保留）。</summary>
        public List<SaveWorkshopUpgrade> workshopUpgrades = new List<SaveWorkshopUpgrade>();

        /// <summary>
        /// 当前选中的出战佣兵 id（v3 新增）。空串表示尚未指定，由 HubDataService 在出战时兜底选择。
        /// </summary>
        public string activeMercenaryId = string.Empty;

        /// <summary>
        /// 是否已完成冷启动播种（v3 新增）。false 时由 HubDataService.EnsureSeeded() 播种初始物资与首发佣兵。
        /// </summary>
        public bool isSeeded;

        /// <summary>
        /// 战前预装补给（v3 新增）：用据点物资购买、准备带进下一局的消耗品。
        /// placement 为 CarrySlot（随身补给槽）或 Backpack（主背包），slotIndex 由据点服务分配；
        /// 下潜时由战斗场景导入局内背包，结算后清空，避免跨局重复带入。
        /// </summary>
        public List<SaveItemStack> preRunLoadoutItems = new List<SaveItemStack>();

        /// <summary>按 ID 查找佣兵，找不到返回 null。</summary>
        public SaveMercenary FindMercenary(string mercenaryId)
        {
            if (mercenaries == null || string.IsNullOrEmpty(mercenaryId)) return null;
            for (int i = 0; i < mercenaries.Count; i++)
            {
                SaveMercenary mercenary = mercenaries[i];
                if (mercenary != null && mercenary.id == mercenaryId) return mercenary;
            }

            return null;
        }

        /// <summary>读取工作台强化等级，未解锁返回 0。</summary>
        public int GetWorkshopLevel(string upgradeId)
        {
            if (workshopUpgrades == null || string.IsNullOrEmpty(upgradeId)) return 0;
            for (int i = 0; i < workshopUpgrades.Count; i++)
            {
                SaveWorkshopUpgrade upgrade = workshopUpgrades[i];
                if (upgrade != null && upgrade.upgradeId == upgradeId) return upgrade.level;
            }

            return 0;
        }

        /// <summary>写入工作台强化等级；level &lt;= 0 时移除该项。</summary>
        public void SetWorkshopLevel(string upgradeId, int level)
        {
            string id = SaveModelUtility.TrimId(upgradeId);
            if (id.Length == 0) return;

            if (workshopUpgrades == null) workshopUpgrades = new List<SaveWorkshopUpgrade>();

            for (int i = 0; i < workshopUpgrades.Count; i++)
            {
                SaveWorkshopUpgrade upgrade = workshopUpgrades[i];
                if (upgrade == null || upgrade.upgradeId != id) continue;

                if (level <= 0) workshopUpgrades.RemoveAt(i);
                else upgrade.level = level;
                return;
            }

            if (level > 0) workshopUpgrades.Add(SaveWorkshopUpgrade.Create(id, level));
        }

        public SaveHubSnapshot Clone()
        {
            SaveHubSnapshot copy = (SaveHubSnapshot)MemberwiseClone();

            copy.warehouseItems = new List<SaveItemStack>();
            if (warehouseItems != null)
            {
                for (int i = 0; i < warehouseItems.Count; i++)
                {
                    if (warehouseItems[i] != null) copy.warehouseItems.Add(warehouseItems[i].Clone());
                }
            }

            copy.mercenaries = new List<SaveMercenary>();
            if (mercenaries != null)
            {
                for (int i = 0; i < mercenaries.Count; i++)
                {
                    if (mercenaries[i] != null) copy.mercenaries.Add(mercenaries[i].Clone());
                }
            }

            copy.workshopUpgrades = new List<SaveWorkshopUpgrade>();
            if (workshopUpgrades != null)
            {
                for (int i = 0; i < workshopUpgrades.Count; i++)
                {
                    if (workshopUpgrades[i] != null) copy.workshopUpgrades.Add(workshopUpgrades[i].Clone());
                }
            }

            copy.preRunLoadoutItems = new List<SaveItemStack>();
            if (preRunLoadoutItems != null)
            {
                for (int i = 0; i < preRunLoadoutItems.Count; i++)
                {
                    if (preRunLoadoutItems[i] != null) copy.preRunLoadoutItems.Add(preRunLoadoutItems[i].Clone());
                }
            }

            return copy;
        }

        public void Sanitize()
        {
            supplies = Mathf.Max(0, supplies);

            if (warehouseItems == null) warehouseItems = new List<SaveItemStack>();
            SaveModelUtility.SanitizeStackList(warehouseItems);

            if (mercenaries == null) mercenaries = new List<SaveMercenary>();
            SanitizeMercenaries();
            MergeLegacyMercenaryDebt();

            if (workshopUpgrades == null) workshopUpgrades = new List<SaveWorkshopUpgrade>();
            SanitizeWorkshopUpgrades();

            // v3：出战佣兵必须指向名册中真实存在的条目，否则视为未指定，交给 HubDataService 兜底。
            activeMercenaryId = SaveModelUtility.TrimId(activeMercenaryId);
            if (activeMercenaryId.Length > 0 && FindMercenary(activeMercenaryId) == null)
            {
                activeMercenaryId = string.Empty;
            }

            if (preRunLoadoutItems == null) preRunLoadoutItems = new List<SaveItemStack>();
            SaveModelUtility.SanitizeStackList(preRunLoadoutItems);
        }

        private void SanitizeMercenaries()
        {
            HashSet<string> seenIds = new HashSet<string>(StringComparer.Ordinal);
            int write = 0;
            for (int read = 0; read < mercenaries.Count; read++)
            {
                SaveMercenary mercenary = mercenaries[read];
                if (mercenary == null) continue;

                mercenary.Sanitize();
                if (mercenary.id.Length == 0) continue;
                if (!seenIds.Add(mercenary.id)) continue;

                mercenaries[write] = mercenary;
                write++;
            }

            if (write < mercenaries.Count) mercenaries.RemoveRange(write, mercenaries.Count - write);
        }

        /// <summary>
        /// 把 v3 旧档留在佣兵身上的欠债汇总到玩家级 <see cref="debtAmount"/>，并清空遗留字段。
        /// 幂等：迁移完成后旧字段恒为 false / 0，正常新档不会改变 debtAmount。
        /// </summary>
        private void MergeLegacyMercenaryDebt()
        {
            long legacyDebt = 0;
            for (int i = 0; i < mercenaries.Count; i++)
            {
                SaveMercenary mercenary = mercenaries[i];
                if (mercenary == null) continue;

                if (mercenary.isInDebt && mercenary.debtAmount > 0) legacyDebt += mercenary.debtAmount;
                mercenary.isInDebt = false;
                mercenary.debtAmount = 0;
            }

            long mergedDebt = Math.Max((long)Mathf.Max(0, debtAmount), legacyDebt);
            debtAmount = mergedDebt > int.MaxValue ? int.MaxValue : (int)mergedDebt;
        }

        private void SanitizeWorkshopUpgrades()
        {
            Dictionary<string, int> keptIndexById = new Dictionary<string, int>(StringComparer.Ordinal);
            int write = 0;
            for (int read = 0; read < workshopUpgrades.Count; read++)
            {
                SaveWorkshopUpgrade upgrade = workshopUpgrades[read];
                if (upgrade == null) continue;

                upgrade.Sanitize();
                if (upgrade.IsEmpty()) continue;

                int keptIndex;
                if (keptIndexById.TryGetValue(upgrade.upgradeId, out keptIndex))
                {
                    SaveWorkshopUpgrade kept = workshopUpgrades[keptIndex];
                    if (upgrade.level > kept.level) kept.level = upgrade.level;
                    continue;
                }

                keptIndexById[upgrade.upgradeId] = write;
                workshopUpgrades[write] = upgrade;
                write++;
            }

            if (write < workshopUpgrades.Count) workshopUpgrades.RemoveRange(write, workshopUpgrades.Count - write);
        }
    }

    /// <summary>一个存档槽的完整数据（文件 payload，v3）。</summary>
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

        /// <summary>据点状态（v2 新增）。</summary>
        public SaveHubSnapshot hub = new SaveHubSnapshot();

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
            copy.hub = hub != null ? hub.Clone() : new SaveHubSnapshot();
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

            if (hub == null) hub = new SaveHubSnapshot();
            hub.Sanitize();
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
