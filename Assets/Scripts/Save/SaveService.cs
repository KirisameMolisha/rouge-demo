using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Rouge.Save
{
    /// <summary>
    /// 基于 Newtonsoft.Json 的存档服务。
    ///
    /// 文件格式（外层信封 + 内层 payload）：
    /// {
    ///   "schemaVersion": 2,
    ///   "savedAtUtc": "2026-11-25T...",
    ///   "checksum": "payload 规范化 JSON 的 SHA256",
    ///   "payload": { ...业务数据... }
    /// }
    ///
    /// 可靠性设计：
    ///   · 原子写：先写 .tmp，再用 File.Replace 顶上并自动留下 .bak；
    ///   · 校验和：防止半截文件/手动改坏 JSON 被当成有效存档；
    ///   · 主文件损坏时自动回退 .bak，并把 .bak 内容自愈回主文件；
    ///   · schemaVersion 高于当前程序时拒绝读取，不静默丢字段。
    /// </summary>
    public sealed class SaveService : ISaveService
    {
        private static readonly JsonSerializerSettings JsonSettings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            DateParseHandling = DateParseHandling.None,
            NullValueHandling = NullValueHandling.Include,
            MissingMemberHandling = MissingMemberHandling.Ignore,
            TypeNameHandling = TypeNameHandling.None,
            MetadataPropertyHandling = MetadataPropertyHandling.Ignore,
            Culture = CultureInfo.InvariantCulture,
        };

        private static readonly JsonSerializer Serializer = JsonSerializer.Create(JsonSettings);

        private readonly object syncRoot = new object();

        public string RootDirectory { get; }
        public int SlotCount { get { return SaveConstants.SlotCount; } }
        public string SettingsFilePath { get { return Path.Combine(RootDirectory, SaveConstants.SettingsFileName); } }

        /// <summary>
        /// 构造存档服务。
        /// </summary>
        /// <param name="rootDirectory">
        /// 存档根目录；传 null 时使用 persistentDataPath/RougeSaves。
        /// 自动化测试传临时目录，避免污染玩家真实存档。
        /// </param>
        public SaveService(string rootDirectory = null)
        {
            RootDirectory = string.IsNullOrWhiteSpace(rootDirectory)
                ? Path.Combine(Application.persistentDataPath, SaveConstants.SaveFolderName)
                : rootDirectory.Trim();
        }

        public string GetSlotFilePath(int slotIndex)
        {
            if (!IsValidSlot(slotIndex)) return string.Empty;
            string fileName = SaveConstants.SlotFilePrefix
                + (slotIndex + 1).ToString(CultureInfo.InvariantCulture)
                + SaveConstants.SlotFileExtension;
            return Path.Combine(RootDirectory, SaveConstants.SlotsFolderName, fileName);
        }

        public bool SlotExists(int slotIndex)
        {
            string path = GetSlotFilePath(slotIndex);
            if (string.IsNullOrEmpty(path)) return false;
            return File.Exists(path) || File.Exists(AtomicFileStore.GetBackupPath(path));
        }

        public SaveSlotSummary GetSlotSummary(int slotIndex)
        {
            if (!IsValidSlot(slotIndex)) return SaveSlotSummary.Empty(slotIndex);

            SaveSlotData data;
            SaveError error;
            string message;
            if (TryLoadSlot(slotIndex, out data, out error, out message))
            {
                return SaveSlotSummary.From(slotIndex, data);
            }

            if (error == SaveError.NotFound) return SaveSlotSummary.Empty(slotIndex);
            return SaveSlotSummary.Corrupt(slotIndex, message);
        }

        public IReadOnlyList<SaveSlotSummary> GetSlotSummaries()
        {
            SaveSlotSummary[] summaries = new SaveSlotSummary[SaveConstants.SlotCount];
            for (int i = 0; i < summaries.Length; i++)
            {
                summaries[i] = GetSlotSummary(i);
            }

            return summaries;
        }

        public bool TryLoadSlot(int slotIndex, out SaveSlotData data, out SaveError error, out string message)
        {
            data = null;
            if (!IsValidSlot(slotIndex))
            {
                error = SaveError.InvalidSlot;
                message = "槽位下标越界：" + slotIndex;
                return false;
            }

            string path = GetSlotFilePath(slotIndex);
            JObject payload;
            if (!TryReadPayload(path, SaveKind.Slot, SaveConstants.CurrentSlotSchemaVersion,
                    out payload, out error, out message))
            {
                return false;
            }

            try
            {
                data = payload.ToObject<SaveSlotData>(Serializer);
            }
            catch (Exception ex)
            {
                data = null;
                error = SaveError.CorruptData;
                message = "存档 JSON 无法映射到 SaveSlotData：" + ex.Message;
                return false;
            }

            if (data == null)
            {
                error = SaveError.CorruptData;
                message = "存档 payload 为空";
                return false;
            }

            data.Sanitize();
            error = SaveError.None;
            message = null;
            return true;
        }

        public SaveOperationResult CreateSlot(int slotIndex, SaveSlotData data = null)
        {
            if (!IsValidSlot(slotIndex))
            {
                return SaveOperationResult.Fail(SaveError.InvalidSlot, "槽位下标越界：" + slotIndex);
            }

            if (SlotExists(slotIndex))
            {
                return SaveOperationResult.Fail(SaveError.SlotOccupied,
                    "第 " + (slotIndex + 1) + " 个槽位已有存档，请先删除");
            }

            SaveSlotData fresh = data != null ? data.Clone() : SaveSlotData.CreateNew();
            string now = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            if (string.IsNullOrEmpty(fresh.createdAtUtc)) fresh.createdAtUtc = now;
            fresh.lastSavedUtc = now;
            return WriteSlot(slotIndex, fresh);
        }

        public SaveOperationResult SaveSlot(int slotIndex, SaveSlotData data)
        {
            if (!IsValidSlot(slotIndex))
            {
                return SaveOperationResult.Fail(SaveError.InvalidSlot, "槽位下标越界：" + slotIndex);
            }

            if (data == null)
            {
                return SaveOperationResult.Fail(SaveError.ValidationFailed, "存档数据为空");
            }

            SaveSlotData copy = data.Clone();
            if (string.IsNullOrEmpty(copy.createdAtUtc))
            {
                copy.createdAtUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            }

            copy.lastSavedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            return WriteSlot(slotIndex, copy);
        }

        public SaveOperationResult DeleteSlot(int slotIndex)
        {
            if (!IsValidSlot(slotIndex))
            {
                return SaveOperationResult.Fail(SaveError.InvalidSlot, "槽位下标越界：" + slotIndex);
            }

            if (!SlotExists(slotIndex))
            {
                return SaveOperationResult.Fail(SaveError.NotFound,
                    "第 " + (slotIndex + 1) + " 个槽位没有存档");
            }

            string error;
            lock (syncRoot)
            {
                AtomicFileStore.TryDeleteAll(GetSlotFilePath(slotIndex), out error);
            }

            if (!string.IsNullOrEmpty(error))
            {
                return SaveOperationResult.Fail(SaveError.IoFailure, "删除存档失败：" + error);
            }

            return SaveOperationResult.Ok("已删除第 " + (slotIndex + 1) + " 个槽位");
        }

        public bool TryLoadSettings(out SettingsData data, out SaveError error, out string message)
        {
            data = null;
            JObject payload;
            if (!TryReadPayload(SettingsFilePath, SaveKind.Settings,
                    SaveConstants.CurrentSettingsSchemaVersion, out payload, out error, out message))
            {
                return false;
            }

            try
            {
                data = payload.ToObject<SettingsData>(Serializer);
            }
            catch (Exception ex)
            {
                data = null;
                error = SaveError.CorruptData;
                message = "设置 JSON 无法映射到 SettingsData：" + ex.Message;
                return false;
            }

            if (data == null)
            {
                error = SaveError.CorruptData;
                message = "设置 payload 为空";
                return false;
            }

            data.Sanitize();
            error = SaveError.None;
            message = null;
            return true;
        }

        public SaveOperationResult SaveSettings(SettingsData data)
        {
            if (data == null)
            {
                return SaveOperationResult.Fail(SaveError.ValidationFailed, "设置数据为空");
            }

            SettingsData copy = data.Clone();
            copy.Sanitize();
            return WritePayload(SettingsFilePath, SaveKind.Settings,
                SaveConstants.CurrentSettingsSchemaVersion, copy);
        }

        public SaveOperationResult DeleteSettings()
        {
            string error;
            bool deleted;
            lock (syncRoot)
            {
                deleted = AtomicFileStore.TryDeleteAll(SettingsFilePath, out error);
            }

            if (!string.IsNullOrEmpty(error))
            {
                return SaveOperationResult.Fail(SaveError.IoFailure, "删除设置失败：" + error);
            }

            return deleted
                ? SaveOperationResult.Ok("设置文件已删除")
                : SaveOperationResult.Fail(SaveError.NotFound, "设置文件不存在");
        }

        // ---------- 内部实现 ----------

        private bool IsValidSlot(int slotIndex)
        {
            return slotIndex >= 0 && slotIndex < SaveConstants.SlotCount;
        }

        private SaveOperationResult WriteSlot(int slotIndex, SaveSlotData data)
        {
            data.Sanitize();
            return WritePayload(GetSlotFilePath(slotIndex), SaveKind.Slot,
                SaveConstants.CurrentSlotSchemaVersion, data);
        }

        private SaveOperationResult WritePayload(string path, SaveKind kind, int schemaVersion, object payload)
        {
            if (string.IsNullOrEmpty(path))
            {
                return SaveOperationResult.Fail(SaveError.InvalidSlot, "存档路径为空");
            }

            try
            {
                JToken payloadToken = JToken.FromObject(payload, Serializer);
                string payloadJson = payloadToken.ToString(Formatting.None);
                string checksum = ComputeSha256(payloadJson);

                JObject document = new JObject
                {
                    ["schemaVersion"] = schemaVersion,
                    ["kind"] = kind == SaveKind.Slot ? "slot" : "settings",
                    ["savedAtUtc"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                    ["checksum"] = checksum,
                    ["payload"] = payloadToken,
                };

                string text = document.ToString(Formatting.Indented);
                if (Encoding.UTF8.GetByteCount(text) > SaveConstants.MaxSaveFileBytes)
                {
                    return SaveOperationResult.Fail(SaveError.ValidationFailed,
                        "序列化结果超过 " + SaveConstants.MaxSaveFileBytes + " 字节上限");
                }

                lock (syncRoot)
                {
                    AtomicFileStore.WriteAllText(path, text);
                }

                return SaveOperationResult.Ok();
            }
            catch (Exception ex)
            {
                return SaveOperationResult.Fail(SaveError.IoFailure, "写入存档失败：" + ex.Message);
            }
        }

        /// <summary>
        /// 读取信封 + 校验 + 迁移。主文件失败时尝试 .bak，成功后自愈主文件。
        /// </summary>
        private bool TryReadPayload(
            string path,
            SaveKind kind,
            int currentVersion,
            out JObject payload,
            out SaveError error,
            out string message)
        {
            payload = null;
            string backupPath = AtomicFileStore.GetBackupPath(path);
            string firstError = null;
            SaveError firstErrorCode = SaveError.NotFound;
            bool firstAttempted = false;

            string[] candidates = { path, backupPath };
            for (int i = 0; i < candidates.Length; i++)
            {
                string candidate = candidates[i];
                if (!File.Exists(candidate)) continue;

                bool fromBackup = i > 0;
                JObject candidatePayload;
                SaveError candidateError;
                string candidateMessage;
                if (TryReadPayloadFromFile(candidate, kind, currentVersion,
                        out candidatePayload, out candidateError, out candidateMessage))
                {
                    if (fromBackup)
                    {
                        Debug.LogWarning("[SaveService] 主文件损坏，已从备份恢复：" + path + "（原因：" + firstError + "）");
                        TrySelfHeal(path, backupPath);
                    }

                    payload = candidatePayload;
                    error = SaveError.None;
                    message = null;
                    return true;
                }

                if (!firstAttempted || firstErrorCode == SaveError.NotFound)
                {
                    firstAttempted = true;
                    firstErrorCode = candidateError;
                    firstError = candidateMessage;
                }
            }

            error = firstErrorCode == SaveError.NotFound ? SaveError.NotFound : firstErrorCode;
            message = firstError ?? "存档文件不存在";
            return false;
        }

        private bool TryReadPayloadFromFile(
            string path,
            SaveKind kind,
            int currentVersion,
            out JObject payload,
            out SaveError error,
            out string message)
        {
            payload = null;

            string text;
            string readError;
            if (!AtomicFileStore.TryReadAllText(path, out text, out readError))
            {
                error = SaveError.IoFailure;
                message = "读取失败（" + path + "）：" + readError;
                return false;
            }

            JObject document;
            try
            {
                // 必须沿用 DateParseHandling.None：否则 payload 中的 ISO 时间串会被转成
                // DateTime，回写 checksum 时丢失第 7 位小数，导致第二次存档必然校验失败。
                document = JsonConvert.DeserializeObject<JObject>(text, JsonSettings);
            }
            catch (Exception ex)
            {
                error = SaveError.CorruptData;
                message = "JSON 解析失败（" + path + "）：" + ex.Message;
                return false;
            }

            if (document == null)
            {
                error = SaveError.CorruptData;
                message = "JSON 文档为空（" + path + "）";
                return false;
            }

            int schemaVersion = document.Value<int?>("schemaVersion") ?? 0;
            if (schemaVersion <= 0)
            {
                error = SaveError.CorruptData;
                message = "缺少有效的 schemaVersion（" + path + "）";
                return false;
            }

            string expectedKind = kind == SaveKind.Slot ? "slot" : "settings";
            string actualKind = document.Value<string>("kind");
            if (!string.IsNullOrEmpty(actualKind) && actualKind != expectedKind)
            {
                error = SaveError.CorruptData;
                message = "文件类型不匹配：期望 " + expectedKind + "，实际 " + actualKind;
                return false;
            }

            if (schemaVersion > currentVersion)
            {
                error = SaveError.UnsupportedVersion;
                message = "存档版本 " + schemaVersion + " 高于当前程序支持的 " + currentVersion;
                return false;
            }

            JToken payloadToken = document["payload"];
            if (payloadToken == null || payloadToken.Type != JTokenType.Object)
            {
                error = SaveError.CorruptData;
                message = "payload 缺失或不是 JSON 对象（" + path + "）";
                return false;
            }

            string expectedChecksum = document.Value<string>("checksum");
            if (string.IsNullOrEmpty(expectedChecksum))
            {
                error = SaveError.CorruptData;
                message = "缺少 checksum（" + path + "）";
                return false;
            }

            string actualChecksum = ComputeSha256(payloadToken.ToString(Formatting.None));
            if (!string.Equals(expectedChecksum, actualChecksum, StringComparison.OrdinalIgnoreCase))
            {
                error = SaveError.CorruptData;
                message = "校验和不匹配，文件可能被截断或篡改（" + path + "）";
                return false;
            }

            JObject payloadObject = payloadToken as JObject;
            if (payloadObject == null)
            {
                error = SaveError.CorruptData;
                message = "payload 不是 JSON 对象（" + path + "）";
                return false;
            }

            string migrationError;
            if (!SaveMigration.TryMigrate(payloadObject, schemaVersion, currentVersion, kind, out migrationError))
            {
                error = SaveError.UnsupportedVersion;
                message = migrationError;
                return false;
            }

            payload = payloadObject;
            error = SaveError.None;
            message = null;
            return true;
        }

        /// <summary>把 .bak 的完整内容写回主文件，并让 .bak 也保持为同一份好数据。</summary>
        private void TrySelfHeal(string path, string backupPath)
        {
            try
            {
                string backupText;
                string readError;
                if (!AtomicFileStore.TryReadAllText(backupPath, out backupText, out readError)) return;

                lock (syncRoot)
                {
                    AtomicFileStore.WriteAllText(path, backupText);
                    File.Copy(path, backupPath, true);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[SaveService] 备份自愈失败：" + ex.Message);
            }
        }

        private static string ComputeSha256(string text)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] bytes = Encoding.UTF8.GetBytes(text ?? string.Empty);
                byte[] hash = sha.ComputeHash(bytes);
                StringBuilder builder = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                {
                    builder.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                }

                return builder.ToString();
            }
        }
    }
}
