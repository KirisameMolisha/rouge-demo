using System;
using System.IO;
using System.Text;

namespace Rouge.Save
{
    /// <summary>
    /// 原子文件读写。
    ///
    /// 写入流程（保证任何时刻磁盘上都有一份完整文件）：
    ///   1. 把新内容写进同目录的 *.tmp；
    ///   2. 目标已存在 → File.Replace(tmp, 目标, *.bak)，旧文件自动变成备份；
    ///   3. 目标不存在 → File.Move(tmp, 目标)。
    ///
    /// 某些文件系统/沙盒不支持 File.Replace（跨卷、权限受限），此时退化为
    /// “复制旧文件到 .bak → 删除旧文件 → 移动 tmp”，虽然中间有一个短暂空窗，
    /// 但备份已经先落盘，仍可从 .bak 恢复。
    /// </summary>
    public static class AtomicFileStore
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false, true);

        public static string GetBackupPath(string path)
        {
            return path + SaveConstants.BackupSuffix;
        }

        public static string GetTempPath(string path)
        {
            return path + SaveConstants.TempSuffix;
        }

        /// <summary>原子写入文本；目录不存在会自动创建。</summary>
        public static void WriteAllText(string path, string content)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("path 不能为空", nameof(path));
            if (content == null) content = string.Empty;

            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            string tempPath = GetTempPath(path);
            string backupPath = GetBackupPath(path);

            using (FileStream stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (StreamWriter writer = new StreamWriter(stream, Utf8NoBom))
            {
                writer.Write(content);
                writer.Flush();
                // 让内容真正刷到磁盘，再执行替换，降低断电留下 0 字节文件的风险
                stream.Flush(true);
            }

            if (!File.Exists(path))
            {
                File.Move(tempPath, path);
                return;
            }

            try
            {
                File.Replace(tempPath, path, backupPath, true);
            }
            catch (Exception)
            {
                // 退化路径：先备份旧文件，再删除旧文件，最后把临时文件顶上
                if (File.Exists(backupPath)) File.Delete(backupPath);
                File.Copy(path, backupPath, true);
                File.Delete(path);
                File.Move(tempPath, path);
            }
        }

        /// <summary>
        /// 读取文本。文件不存在返回 false（不是错误）；文件过大/读失败返回 false 并给出原因。
        /// </summary>
        public static bool TryReadAllText(string path, out string content, out string error)
        {
            content = null;
            error = null;

            if (string.IsNullOrEmpty(path))
            {
                error = "路径为空";
                return false;
            }

            try
            {
                FileInfo info = new FileInfo(path);
                if (!info.Exists)
                {
                    error = "文件不存在";
                    return false;
                }

                if (info.Length > SaveConstants.MaxSaveFileBytes)
                {
                    error = "文件超过 " + SaveConstants.MaxSaveFileBytes + " 字节上限";
                    return false;
                }

                content = File.ReadAllText(path, Encoding.UTF8);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        /// <summary>删除主文件、备份、临时文件。返回是否真的删掉了至少一个文件。</summary>
        public static bool TryDeleteAll(string path, out string error)
        {
            error = null;
            bool deleted = false;

            if (string.IsNullOrEmpty(path))
            {
                error = "路径为空";
                return false;
            }

            deleted |= TryDelete(path, ref error);
            deleted |= TryDelete(GetBackupPath(path), ref error);
            deleted |= TryDelete(GetTempPath(path), ref error);
            return deleted;
        }

        private static bool TryDelete(string path, ref string error)
        {
            try
            {
                if (!File.Exists(path)) return false;
                File.Delete(path);
                return true;
            }
            catch (Exception ex)
            {
                if (string.IsNullOrEmpty(error)) error = ex.Message;
                return false;
            }
        }
    }
}
