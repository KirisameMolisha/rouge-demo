using System;
using Newtonsoft.Json.Linq;

namespace Rouge.Save
{
    /// <summary>迁移目标类型。</summary>
    internal enum SaveKind
    {
        Slot = 0,
        Settings = 1,
    }

    /// <summary>
    /// schemaVersion 迁移。
    ///
    /// 约定：
    ///   · 只在 payload 的 JObject 上做“旧字段 → 新字段”的纯数据变换；
    ///   · 每一步必须幂等、可重复执行（读取失败时会从 .bak 重走一遍）；
    ///   · 迁移只补结构与默认值，不做业务判定；字段清洗交给各模型的 Sanitize()；
    ///   · 当前存档槽为 v5（v1 → v2：局内背包/容器/侵蚀状态 + 据点物资/仓库/佣兵/工作台；
    ///     v2 → v3：佣兵 Q/E 配装、据点出战佣兵与冷启动播种标记、战前预装补给；
    ///     v3 → v4：欠债从 SaveMercenary 迁移到 SaveHubSnapshot.debtAmount；
    ///     v4 → v5：佣兵永久技能树解锁节点与击杀经验）。
    /// </summary>
    internal static class SaveMigration
    {
        public static bool TryMigrate(
            JObject payload,
            int fromVersion,
            int toVersion,
            SaveKind kind,
            out string error)
        {
            error = null;

            if (payload == null)
            {
                error = "payload 不是 JSON 对象";
                return false;
            }

            if (fromVersion == toVersion) return true;

            if (fromVersion <= 0 || fromVersion > toVersion)
            {
                error = "不支持的 schemaVersion：" + fromVersion + "（当前程序为 " + toVersion + "）";
                return false;
            }

            for (int version = fromVersion; version < toVersion; version++)
            {
                bool moved;
                switch (kind)
                {
                    case SaveKind.Slot:
                        moved = MigrateSlotStep(payload, version, out error);
                        break;
                    case SaveKind.Settings:
                        moved = MigrateSettingsStep(payload, version, out error);
                        break;
                    default:
                        moved = false;
                        error = "未知迁移类型：" + kind;
                        break;
                }

                if (!moved) return false;
            }

            return true;
        }

        private static bool MigrateSlotStep(JObject payload, int fromVersion, out string error)
        {
            switch (fromVersion)
            {
                case 1:
                    return MigrateSlotV1ToV2(payload, out error);
                case 2:
                    return MigrateSlotV2ToV3(payload, out error);
                case 3:
                    return MigrateSlotV3ToV4(payload, out error);
                case 4:
                    return MigrateSlotV4ToV5(payload, out error);
                default:
                    error = "缺少存档槽 v" + fromVersion + " → v" + (fromVersion + 1) + " 的迁移步骤";
                    return false;
            }
        }

        /// <summary>
        /// v1 → v2：v1 只有 areaId/corruption/sanity/relicIds，其余字段一律补合法默认值。
        /// 旧档的腐化值会推导出腐化阶段与已触发阈值，保证升级后双轴事件状态一致。
        /// </summary>
        private static bool MigrateSlotV1ToV2(JObject payload, out string error)
        {
            error = null;
            try
            {
                JObject run = GetOrCreateObject(payload, "run", "run");

                int corruption = run.Value<int?>("corruption") ?? 0;
                int stage = SaveRunSnapshot.ResolveCorruptionStage(corruption);

                EnsureInt(run, "corruptionStage", stage);
                EnsureInt(run, "corruption", 0);
                EnsureInt(run, "sanity", 100);
                EnsureString(run, "areaId", string.Empty);
                EnsureArray(run, "relicIds");
                EnsureArray(run, "blessingIds");
                EnsureArray(run, "corruptedPerkIds");
                EnsureArray(run, "mutationIds");
                EnsureString(run, "oathId", string.Empty);
                EnsureInt(run, "oathProgress", 0);
                EnsureBool(run, "oathBroken", false);
                EnsureArray(run, "inventory");
                EnsureArray(run, "openedContainerIds");
                EnsureArray(run, "brokenContainerIds");
                EnsureArray(run, "skillSlots");
                EnsureArray(run, "triggeredCorruptionThresholds");

                FillCorruptionThresholds(run, stage);

                JObject hub = GetOrCreateObject(payload, "hub", "hub");
                EnsureInt(hub, "supplies", 0);
                EnsureArray(hub, "warehouseItems");
                EnsureArray(hub, "mercenaries");
                EnsureArray(hub, "workshopUpgrades");

                return true;
            }
            catch (Exception exception)
            {
                error = "存档槽 v1 → v2 迁移失败：" + exception.Message;
                return false;
            }
        }

        /// <summary>
        /// v2 → v3：只补 v3 新增的字段与默认值，不做据点播种、不改写既有经济数据。
        ///   · hub.activeMercenaryId（空串 = 尚未指定，交给 HubDataService 兜底）；
        ///   · hub.isSeeded（false = 由 HubDataService.EnsureSeeded() 判定是否补种）；
        ///   · hub.preRunLoadoutItems（空数组 = 无预装补给）；
        ///   · 每个 mercenary 的 equippedQSkillId / equippedESkillId（缺省补默认技能，见下方取舍说明）。
        /// 老档的据点物资、仓库、佣兵与工作台等级全部原样保留；迁移本身不触发任何业务判定。
        /// </summary>
        private static bool MigrateSlotV2ToV3(JObject payload, out string error)
        {
            error = null;
            try
            {
                JObject hub = GetOrCreateObject(payload, "hub", "hub");
                EnsureString(hub, "activeMercenaryId", string.Empty);
                EnsureBool(hub, "isSeeded", false);
                EnsureArray(hub, "preRunLoadoutItems");

                JArray mercenaries = hub["mercenaries"] as JArray;
                if (mercenaries != null)
                {
                    for (int i = 0; i < mercenaries.Count; i++)
                    {
                        JObject mercenary = mercenaries[i] as JObject;
                        if (mercenary == null) continue;

                        // 取舍（task-122）：新档默认 Q/E 空槽，但 v2 旧档不能清空——玩家可能在旧版本里
                        // 已实际解锁并使用过这两个技能，直接抹成空槽会让老玩家「莫名丢技能」。
                        // 因此迁移只对缺字段的旧档补写默认技能；v3+ 存档若显式为空则保持为空。
                        EnsureString(mercenary, "equippedQSkillId", SaveConstants.DefaultQSkillId);
                        EnsureString(mercenary, "equippedESkillId", SaveConstants.DefaultESkillId);
                    }
                }

                return true;
            }
            catch (Exception exception)
            {
                error = "存档槽 v2 → v3 迁移失败：" + exception.Message;
                return false;
            }
        }

        /// <summary>
        /// v3 → v4：欠债从「佣兵个人」改为「玩家（据点）级」。
        ///   · 汇总每个 mercenary 的 isInDebt / debtAmount，写入 hub.debtAmount；
        ///   · 删除 mercenary 上的旧字段（反序列化缺省后为 false / 0）；
        ///   · 旧档若已存在 hub.debtAmount，取较大值而不是累加，避免同一笔债务重复计入。
        /// </summary>
        private static bool MigrateSlotV3ToV4(JObject payload, out string error)
        {
            error = null;
            try
            {
                JObject hub = GetOrCreateObject(payload, "hub", "hub");
                long legacyDebt = 0;

                JArray mercenaries = hub["mercenaries"] as JArray;
                if (mercenaries != null)
                {
                    for (int i = 0; i < mercenaries.Count; i++)
                    {
                        JObject mercenary = mercenaries[i] as JObject;
                        if (mercenary == null) continue;

                        bool isInDebt = mercenary.Value<bool?>("isInDebt") ?? false;
                        int debtAmount = mercenary.Value<int?>("debtAmount") ?? 0;
                        if (isInDebt && debtAmount > 0) legacyDebt += debtAmount;

                        mercenary.Remove("isInDebt");
                        mercenary.Remove("debtAmount");
                    }
                }

                // 旧档理论上不存在 hub.debtAmount；若存在（手工改档/半升级），取较大值而不是累加，
                // 避免同一次迁移把同一笔债务重复计入。
                long existingDebt = hub.Value<long?>("debtAmount") ?? 0L;
                long mergedDebt = Math.Max(existingDebt, legacyDebt);
                if (mergedDebt < 0L) mergedDebt = 0L;
                if (mergedDebt > int.MaxValue) mergedDebt = int.MaxValue;
                hub["debtAmount"] = (int)mergedDebt;

                return true;
            }
            catch (Exception exception)
            {
                error = "存档槽 v3 → v4 迁移失败：" + exception.Message;
                return false;
            }
        }

        /// <summary>
        /// v4 → v5：佣兵永久技能树。
        ///   · 每个 mercenary 补 unlockedSkillNodeIds（空数组，由服务在加载时按前置关系重建）；
        ///   · 每个 mercenary 补 skillKillExp = 0；
        ///   · 迁移只补结构，不预设任何已解锁节点（技能树从零开始）。
        /// </summary>
        private static bool MigrateSlotV4ToV5(JObject payload, out string error)
        {
            error = null;
            try
            {
                JObject hub = GetOrCreateObject(payload, "hub", "hub");

                JArray mercenaries = hub["mercenaries"] as JArray;
                if (mercenaries != null)
                {
                    for (int i = 0; i < mercenaries.Count; i++)
                    {
                        JObject mercenary = mercenaries[i] as JObject;
                        if (mercenary == null) continue;

                        EnsureArray(mercenary, "unlockedSkillNodeIds");
                        EnsureInt(mercenary, "skillKillExp", 0);
                    }
                }

                return true;
            }
            catch (Exception exception)
            {
                error = "存档槽 v4 → v5 迁移失败：" + exception.Message;
                return false;
            }
        }

        private static bool MigrateSettingsStep(JObject payload, int fromVersion, out string error)
        {
            error = "缺少设置 v" + fromVersion + " → v" + (fromVersion + 1) + " 的迁移步骤";
            return false;
        }

        /// <summary>取子对象；不存在则创建，存在但不是对象则抛异常由调用方转成迁移错误。</summary>
        private static JObject GetOrCreateObject(JObject parent, string key, string displayName)
        {
            JToken token = parent[key];
            if (token == null || token.Type == JTokenType.Null)
            {
                JObject created = new JObject();
                parent[key] = created;
                return created;
            }

            JObject obj = token as JObject;
            if (obj == null)
            {
                throw new FormatException("字段 " + displayName + " 不是 JSON 对象");
            }

            return obj;
        }

        private static void EnsureInt(JObject obj, string key, int defaultValue)
        {
            JToken token = obj[key];
            if (token == null || token.Type == JTokenType.Null) obj[key] = defaultValue;
        }

        private static void EnsureString(JObject obj, string key, string defaultValue)
        {
            JToken token = obj[key];
            if (token == null || token.Type == JTokenType.Null) obj[key] = defaultValue;
        }

        private static void EnsureBool(JObject obj, string key, bool defaultValue)
        {
            JToken token = obj[key];
            if (token == null || token.Type == JTokenType.Null) obj[key] = defaultValue;
        }

        private static void EnsureArray(JObject obj, string key)
        {
            JToken token = obj[key];
            if (token == null || token.Type == JTokenType.Null)
            {
                obj[key] = new JArray();
                return;
            }

            if (!(token is JArray))
            {
                throw new FormatException("字段 " + key + " 不是 JSON 数组");
            }
        }

        /// <summary>按腐化阶段补齐已触发阈值（只补不删，保留旧档已记录的事件）。</summary>
        private static void FillCorruptionThresholds(JObject run, int stage)
        {
            JArray thresholds = run["triggeredCorruptionThresholds"] as JArray;
            if (thresholds == null) return;

            if (stage >= 1) AddThreshold(thresholds, 30);
            if (stage >= 2) AddThreshold(thresholds, 60);
            if (stage >= 3) AddThreshold(thresholds, 85);
            if (stage >= 4) AddThreshold(thresholds, 100);
        }

        private static void AddThreshold(JArray thresholds, int value)
        {
            for (int i = 0; i < thresholds.Count; i++)
            {
                JToken token = thresholds[i];
                if (token != null && token.Type != JTokenType.Null && token.Value<int>() == value) return;
            }

            thresholds.Add(value);
        }
    }
}
