using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using SharpCompress.Archives;
using SharpCompress.Common;

namespace FileRouter.Common
{
    /// <summary>
    /// 压缩包解压工具：支持 .zip / .rar / .7z / .tar / .gz 等（zip 走系统库，其余走 SharpCompress）。
    /// </summary>
    public static class ArchiveExtractor
    {
        private static readonly HashSet<string> SupportedExt =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".zip", ".rar", ".7z", ".tar", ".gz", ".tgz", ".bz2", ".xz"
            };

        /// <summary>是否为支持的压缩文件</summary>
        public static bool IsArchive(string filePath)
        {
            if (string.IsNullOrEmpty(filePath)) return false;
            return SupportedExt.Contains(Path.GetExtension(filePath));
        }

        /// <summary>
        /// 解压到指定目录（目录不存在自动创建）。返回解压出的文件数量。
        /// </summary>
        public static int ExtractTo(string archivePath, string destDir, Action<string> log)
        {
            if (!File.Exists(archivePath))
            {
                throw new FileNotFoundException("压缩文件不存在：" + archivePath, archivePath);
            }
            Directory.CreateDirectory(destDir);

            string ext = Path.GetExtension(archivePath).ToLowerInvariant();
            if (ext == ".zip")
            {
                return ExtractZip(archivePath, destDir, log);
            }
            return ExtractBySharpCompress(archivePath, destDir, log);
        }

        private static int ExtractZip(string zipPath, string destDir, Action<string> log)
        {
            // 中文文件名兼容：先尝试 GBK（国内老压缩工具默认），失败再退回 UTF8。
            // ⚠ 第一次尝试可能已经解出一部分文件后才失败，重试前**必须清空目标目录**，
            //   否则 `ZipFile.ExtractToDirectory` 会因为「同名文件已存在」再次失败（v2.3 修正）。
            //   这里只在重试路径上清目录；正常路径下 destDir 是调用方给的唯一临时目录。
            try
            {
                // v2.6.3：原实现是 `Encoding.RegisterProvider(CodePagesEncodingProviderSafe())`，
                // 而该方法在 .NET Framework 下恒返回 null —— RegisterProvider(null) 会抛
                // ArgumentNullException，异常立刻被下面的 catch 接住，GBK 分支**从未执行过**，
                // 每次都是 UTF-8；且异常被静默吞掉，日志里一个字都没有（中文名压缩包必然乱码）。
                EncodingProvider provider = CodePagesEncodingProviderSafe();
                if (provider != null) Encoding.RegisterProvider(provider);
                Encoding gbk = Encoding.GetEncoding("GBK");
                ZipFile.ExtractToDirectory(zipPath, destDir, gbk);
            }
            catch (Exception ex)
            {
                if (log != null)
                {
                    log(string.Format("按 GBK 解压失败，改用 UTF-8 重试：{0}，原因：{1}", zipPath, ex.Message));
                }
                FileUtil.ClearDirectory(destDir);
                ZipFile.ExtractToDirectory(zipPath, destDir, Encoding.UTF8);
            }

            int count = Directory.GetFiles(destDir, "*", SearchOption.AllDirectories).Length;
            if (log != null) log(string.Format("使用系统库解压 {0} 到 {1}，共 {2} 个文件", zipPath, destDir, count));
            return count;
        }

        /// <summary>
        /// .NET Framework 4.8 自带 GBK 等代码页，不需要（也无法）注册提供程序；
        /// 这里恒返回 null，上面的调用点已做判空 —— **绝不能再把 null 传给 RegisterProvider**。
        /// </summary>
        private static System.Text.EncodingProvider CodePagesEncodingProviderSafe()
        {
            return null;
        }

        private static int ExtractBySharpCompress(string archivePath, string destDir, Action<string> log)
        {
            int count = 0;
            int rejected = 0;
            string baseDir = Path.GetFullPath(destDir);
            string basePrefix = baseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                                + Path.DirectorySeparatorChar;

            using (var archive = ArchiveFactory.Open(archivePath))
            {
                foreach (var entry in archive.Entries)
                {
                    if (entry.IsDirectory) continue;

                    string key = entry.Key;
                    if (string.IsNullOrEmpty(key)) continue;

                    // v2.6.3：**Zip-Slip 防护**。entry.Key 完全来自压缩包，原实现直接 Path.Combine，
                    //   `..\..\Windows\x.dll` 会拼到临时目录之外，`C:\...` 这种绝对路径会让 Combine
                    //   直接丢弃 destDir，等于「谁往监控目录扔个压缩包，就能往任意可写路径写文件」（CWE-22）。
                    //   这里先规范化，再校验它确实落在 destDir 之下，否则整条跳过并记日志。
                    //   （zip 分支走 ZipFile.ExtractToDirectory，.NET 内部已有同等防护。）
                    string target;
                    try
                    {
                        target = Path.GetFullPath(Path.Combine(baseDir, key.Replace('/', Path.DirectorySeparatorChar)));
                    }
                    catch (Exception ex)
                    {
                        rejected++;
                        if (log != null) log(string.Format("跳过非法条目（路径无法解析）：{0}，原因：{1}", key, ex.Message));
                        continue;
                    }
                    if (!target.StartsWith(basePrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        rejected++;
                        if (log != null) log(string.Format("跳过非法条目（路径越出解压目录）：{0}", key));
                        continue;
                    }

                    string dir = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                    using (var entryStream = entry.OpenEntryStream())
                    using (var fs = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        entryStream.CopyTo(fs);
                    }
                    count++;
                }
            }
            if (log != null)
            {
                string text = string.Format("解压 {0} 到 {1}，共 {2} 个文件", archivePath, destDir, count);
                if (rejected > 0) text += string.Format("（已拒绝 {0} 个越界条目）", rejected);
                log(text);
            }
            return count;
        }

        /// <summary>
        /// 将目标目录下所有子文件夹中的文件递归移动到根目录，并清理空目录。
        /// 同名文件自动重命名（追加 _1、_2 ...）。
        /// </summary>
        public static List<string> FlattenFolder(string destDir, Action<string> log)
        {
            var moved = new List<string>();
            if (!Directory.Exists(destDir)) return moved;

            string[] subDirs = Directory.GetDirectories(destDir);
            if (subDirs.Length == 0) return moved;

            foreach (string sub in subDirs)
            {
                foreach (string file in Directory.GetFiles(sub, "*", SearchOption.AllDirectories))
                {
                    string fileName = Path.GetFileName(file);
                    string target = Path.Combine(destDir, fileName);

                    if (File.Exists(target))
                    {
                        string nameNoExt = Path.GetFileNameWithoutExtension(fileName);
                        string ext = Path.GetExtension(fileName);
                        int idx = 1;
                        while (File.Exists(target))
                        {
                            target = Path.Combine(destDir, string.Format("{0}_{1}{2}", nameNoExt, idx, ext));
                            idx++;
                        }
                    }

                    try
                    {
                        File.Move(file, target);
                        moved.Add(string.Format("移动了：{0} → {1}", file, target));
                    }
                    catch (Exception ex)
                    {
                        moved.Add(string.Format("移动失败：{0} → {1}，原因：{2}", file, target, ex.Message));
                    }
                }
            }

            // 清理空目录
            DeleteEmptyDirectories(destDir);
            return moved;
        }

        private static void DeleteEmptyDirectories(string root)
        {
            try
            {
                foreach (string dir in Directory.GetDirectories(root))
                {
                    DeleteEmptyDirectories(dir);
                    if (Directory.GetFiles(dir).Length == 0 && Directory.GetDirectories(dir).Length == 0)
                    {
                        try { Directory.Delete(dir); } catch { /* 忽略 */ }
                    }
                }
            }
            catch { /* 忽略 */ }
        }
    }
}
