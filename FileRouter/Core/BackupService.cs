using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using FileRouter.Common;
using FileRouter.Core.Logging;
using FileRouter.Data;

namespace FileRouter.Core
{
    /// <summary>备份包信息（v2.7）</summary>
    public sealed class BackupInfo
    {
        public string FilePath { get; set; }
        public string FileName { get; set; }
        public long Size { get; set; }
        public DateTime CreatedAt { get; set; }
        /// <summary>备份包里的库结构版本（0 = 老包/没读出来）</summary>
        public int SchemaVersion { get; set; }
        /// <summary>备份包里的程序版本</summary>
        public string AppVersion { get; set; }

        public BackupInfo()
        {
            FilePath = string.Empty;
            FileName = string.Empty;
            AppVersion = string.Empty;
        }

        public string SizeText
        {
            get { return FileUtil.FormatSize(Size); }
        }

        public string CreatedAtText
        {
            get { return CreatedAt == DateTime.MinValue ? "-" : CreatedAt.ToString("yyyy-MM-dd HH:mm:ss"); }
        }
    }

    /// <summary>
    /// 一键备份 / 恢复（v2.7 / B1）。
    ///
    /// 为什么用 SQLite 的在线备份接口而不是直接拷文件：三个库都是 **WAL 模式**，
    /// 运行中直接拷 `.db` 可能漏掉还没 checkpoint 的 `.db-wal`，恢复后表现为「数据缺一截」。
    /// `SQLiteConnection.BackupDatabase` 会做一致性快照，无需停监控、无需停程序。
    ///
    /// 备份包结构（zip 根目录）：
    ///   FileRouter.db / RouterLog.db / Calendar.db —— 三个库
    ///   backup.txt —— 清单（库结构版本、程序版本、时间、标签），恢复前用它做版本校验
    /// </summary>
    public static class BackupService
    {
        /// <summary>备份包清单文件名</summary>
        public const string ManifestName = "backup.txt";
        private const string FilePrefix = "FileRouter-Backup-";

        /// <summary>
        /// 立即备份三个库，返回生成的 zip 路径。
        /// </summary>
        /// <param name="keepCount">备份保留份数（&lt;=0 用默认 7）</param>
        /// <param name="tag">文件名后缀（如 before-restore），可空</param>
        public static string CreateBackup(int keepCount, string tag = null)
        {
            Directory.CreateDirectory(AppPaths.BackupDir);

            string stamp = DateTime.Now.ToString("yyyyMMddHHmmss");
            string name = string.IsNullOrWhiteSpace(tag)
                ? string.Format("{0}{1}.zip", FilePrefix, stamp)
                : string.Format("{0}{1}-{2}.zip", FilePrefix, stamp, tag);
            string zipPath = Path.Combine(AppPaths.BackupDir, name);

            string temp = FileUtil.CreateUniqueTempDir(AppPaths.TempDir, "backup");
            try
            {
                BackupDb(DbKind.Main, Path.Combine(temp, "FileRouter.db"));
                BackupDb(DbKind.Record, Path.Combine(temp, "RouterLog.db"));
                BackupDb(DbKind.Calendar, Path.Combine(temp, "Calendar.db"));

                var manifest = new StringBuilder();
                manifest.AppendLine("schema=" + DbInitializer.CurrentSchemaVersion.ToString(CultureInfo.InvariantCulture));
                manifest.AppendLine("app=" + AppFingerprint.ShortVersion);
                manifest.AppendLine("time=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                manifest.AppendLine("tag=" + (tag ?? string.Empty));
                File.WriteAllText(Path.Combine(temp, ManifestName), manifest.ToString(), Encoding.UTF8);

                if (File.Exists(zipPath)) File.Delete(zipPath);
                ZipFile.CreateFromDirectory(temp, zipPath, CompressionLevel.Optimal, false);
            }
            finally
            {
                FileUtil.TryDeleteDirectory(temp);
            }

            Prune(keepCount);

            long size = 0;
            try { size = new FileInfo(zipPath).Length; } catch { }
            LogService.Info("数据备份完成：{0}（{1}）", name, FileUtil.FormatSize(size));
            return zipPath;
        }

        /// <summary>用 SQLite 在线备份接口把某个库写成一致性快照</summary>
        private static void BackupDb(DbKind kind, string destPath)
        {
            if (File.Exists(destPath)) File.Delete(destPath);
            using (SQLiteConnection src = SqliteHelper.OpenConnection(kind))
            using (var dest = new SQLiteConnection("Data Source=" + destPath + ";Version=3;Pooling=False;"))
            {
                dest.Open();
                src.BackupDatabase(dest, "main", "main", -1, null, 0);
            }
        }

        /// <summary>列出备份目录里的备份包（按时间倒序，最新的在前）</summary>
        public static List<BackupInfo> ListBackups()
        {
            var list = new List<BackupInfo>();
            try
            {
                if (!Directory.Exists(AppPaths.BackupDir)) return list;
                foreach (string path in Directory.GetFiles(AppPaths.BackupDir, FilePrefix + "*.zip"))
                {
                    var info = new BackupInfo
                    {
                        FilePath = path,
                        FileName = Path.GetFileName(path)
                    };
                    try
                    {
                        var fi = new FileInfo(path);
                        info.Size = fi.Length;
                        info.CreatedAt = fi.LastWriteTime;
                    }
                    catch { }

                    try
                    {
                        using (ZipArchive zip = ZipFile.OpenRead(path))
                        {
                            ZipArchiveEntry entry = zip.GetEntry(ManifestName);
                            if (entry != null)
                            {
                                using (var reader = new StreamReader(entry.Open(), Encoding.UTF8))
                                {
                                    string line;
                                    while ((line = reader.ReadLine()) != null)
                                    {
                                        int eq = line.IndexOf('=');
                                        if (eq <= 0) continue;
                                        string key = line.Substring(0, eq).Trim();
                                        string value = line.Substring(eq + 1).Trim();
                                        int schema;
                                        if (key == "schema" && int.TryParse(value, out schema)) info.SchemaVersion = schema;
                                        else if (key == "app") info.AppVersion = value;
                                    }
                                }
                            }
                        }
                    }
                    catch { }

                    list.Add(info);
                }
            }
            catch (Exception ex)
            {
                LogService.Warn("读取备份列表失败：{0}", ex.Message);
            }

            list.Sort(delegate (BackupInfo a, BackupInfo b) { return string.CompareOrdinal(b.FileName, a.FileName); });
            return list;
        }

        /// <summary>只保留最近 <paramref name="keepCount"/> 份备份（文件名里的时间戳可直接排序）</summary>
        public static int Prune(int keepCount)
        {
            if (keepCount <= 0) keepCount = FileRouter.Models.SettingKeys.DefaultBackupKeepCount;
            int removed = 0;
            try
            {
                List<BackupInfo> all = ListBackups();
                for (int i = keepCount; i < all.Count; i++)
                {
                    try
                    {
                        File.Delete(all[i].FilePath);
                        removed++;
                    }
                    catch (Exception ex)
                    {
                        LogService.Warn("删除旧备份失败（{0}）：{1}", all[i].FileName, ex.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                LogService.Warn("清理旧备份失败：{0}", ex.Message);
            }
            return removed;
        }

        /// <summary>
        /// 从备份包恢复三个库。
        ///
        /// 顺序（每一步失败都会中止，绝不会「恢复一半」后继续跑）：
        ///   ① 解包到临时目录 → 读清单；
        ///   ② 备份包库结构版本**高于**当前程序 → 明确拒绝（旧程序读新库会错列）；
        ///   ③ 先把当前数据自动备份一份（before-restore）；
        ///   ④ 清连接池 → 覆盖三个库（顺带清掉 -wal/-shm，否则残留的 WAL 会盖回旧数据）。
        /// 恢复后必须**重启程序**才生效（内存里的任务清单/监控运行时都是旧库的）。
        /// </summary>
        /// <returns>给用户看的说明文本</returns>
        public static string Restore(string zipPath, int keepCount)
        {
            if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
                throw new FileNotFoundException("备份包不存在：" + zipPath);

            string temp = FileUtil.CreateUniqueTempDir(AppPaths.TempDir, "restore");
            try
            {
                ZipFile.ExtractToDirectory(zipPath, temp);

                int schema = 0;
                string manifestPath = Path.Combine(temp, ManifestName);
                if (File.Exists(manifestPath))
                {
                    foreach (string line in File.ReadAllLines(manifestPath, Encoding.UTF8))
                    {
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        if (line.Substring(0, eq).Trim() == "schema")
                        {
                            int.TryParse(line.Substring(eq + 1).Trim(), out schema);
                        }
                    }
                }

                if (schema > DbInitializer.CurrentSchemaVersion)
                {
                    throw new InvalidOperationException(string.Format(
                        "该备份的库结构版本为 {0}，当前程序只支持到 {1} —— 旧程序直接读新库可能写错列，已拒绝恢复。\r\n" +
                        "请改用与之匹配的程序版本再做恢复。", schema, DbInitializer.CurrentSchemaVersion));
                }

                // ③ 恢复前再备份当前数据（自动，不必用户确认 —— 这是「后悔药」）
                string safety = CreateBackup(keepCount, "before-restore");

                // ④ 清池 + 覆盖
                SQLiteConnection.ClearAllPools();
                string[] files = { "FileRouter.db", "RouterLog.db", "Calendar.db" };
                int restored = 0;
                foreach (string file in files)
                {
                    string src = Path.Combine(temp, file);
                    if (!File.Exists(src)) continue;          // 旧备份可能没有 Calendar.db，跳过即可

                    string dest = Path.Combine(AppPaths.DataDir, file);
                    TryDelete(dest + "-wal");
                    TryDelete(dest + "-shm");
                    File.Copy(src, dest, true);
                    restored++;
                }

                if (restored == 0)
                {
                    throw new InvalidOperationException("备份包里没有可识别的数据库文件（FileRouter.db / RouterLog.db / Calendar.db），已中止恢复。");
                }

                LogService.Warn("已从备份恢复数据：{0}（恢复前数据已另存为 {1}）",
                    Path.GetFileName(zipPath), Path.GetFileName(safety));

                return string.Format(
                    "已恢复备份：{0}\r\n恢复前的数据已自动另存为：Backup\\{1}\r\n\r\n" +
                    "请**关闭并重新启动**程序后生效（当前界面里还是恢复前的配置）。",
                    Path.GetFileName(zipPath), Path.GetFileName(safety));
            }
            finally
            {
                FileUtil.TryDeleteDirectory(temp);
            }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }
}
