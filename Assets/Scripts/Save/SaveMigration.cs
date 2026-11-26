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
    /// schemaVersion 迁移骨架。
    ///
    /// 约定：
    ///   · 只在 payload 的 JObject 上做“旧字段 → 新字段”的纯数据变换；
    ///   · 每一步必须幂等、可重复执行（读取失败时会从 .bak 重走一遍）；
    ///   · 当前两个 payload 都是 v1，尚无迁移步骤；升级版本时在对应 Step 里补代码。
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

        // v1 → v2：预留。实现示例：
        //   payload["newField"] = payload.Value<int?>("oldField") ?? 0;
        //   payload.Remove("oldField");
        private static bool MigrateSlotStep(JObject payload, int fromVersion, out string error)
        {
            error = "缺少存档槽 v" + fromVersion + " → v" + (fromVersion + 1) + " 的迁移步骤";
            return false;
        }

        private static bool MigrateSettingsStep(JObject payload, int fromVersion, out string error)
        {
            error = "缺少设置 v" + fromVersion + " → v" + (fromVersion + 1) + " 的迁移步骤";
            return false;
        }
    }
}
