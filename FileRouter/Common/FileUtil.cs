using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using FileRouter.Core.Logging;

namespace FileRouter.Common
{
    /// <summary>文件相关杂项工具</summary>
    public static class FileUtil
    {
        /// <summary>
        /// 用资源管理器打开目录（目录不存在就先建）。
        /// </summary>
        /// <remarks>
        /// ⚠ 界面上**不要**再直接写 `Process.Start("explorer.exe", 路径)`，两个坑都收到这里：
        ///   ① 路径会被按空格拆成多个参数 —— `D:\My Docs\Log` 不加引号时资源管理器拿到的是
        ///      `D:\My` 和 `Docs\Log` 两个参数，表现是「点了没反应」或打开了错误的位置；
        ///      本方法直接把**目录本身**当 FileName 交给 Shell，根本不经过参数解析；
        ///   ② 裸调 explorer.exe 拿不到异常之外的信息，Shell 关联被改坏的机器上只能干瞪眼，
        ///      所以失败时要退回带引号的 explorer 命令行（v2.9.4 修）。
        /// </remarks>
        public static void OpenDirectory(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return;
            EnsureDirectory(dir);

            try
            {
                // UseShellExecute 必须为 true：走 Shell 关联，由系统决定用资源管理器打开。
                Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
            }
            catch
            {
                // 兜底：命令行方式。此时**必须加引号**，否则空格路径被拆成两个参数。
                // 盘符根（C:\）保留结尾分隔符，去掉就变成「C:」＝该盘的当前目录，语义完全不同。
                string arg = dir;
                if (arg.Length > 3 && arg.EndsWith("\\", StringComparison.Ordinal))
                {
                    arg = arg.Substring(0, arg.Length - 1);
                }
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + arg + "\"")
                {
                    UseShellExecute = true
                });
            }
        }

        /// <summary>安全创建目录</summary>
        public static void EnsureDirectory(string dir)
        {
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
        }

        /// <summary>
        /// 多大以上的文件「开始复制」才写 Info 运行日志（v2.9.8）。
        /// 10 MB：小文件批量复制的进度没有观察价值，但运行日志与控制台的代价极不对称 ——
        /// 几万个小文件 = 几万条 Info = 当天日志几百 MB + 主界面控制台长时间刷屏（UI 线程）。
        /// </summary>
        private const long LargeFileLogThresholdBytes = 10L * 1024 * 1024;

        /// <summary>
        /// 带重试的文件复制（应对上游仍在写入、被占用等情况）。
        ///
        /// 覆盖语义（v2.6.3 加固）：先复制到目标目录内的临时名，成功后再一次性改名/替换到正式名。
        /// 原来的 `File.Copy(..., true)` 是就地覆盖，复制到一半失败（网络盘掉线、磁盘满）
        /// 会在目标目录留下一个**半截文件**，看起来像「复制成功」却内容不全。
        ///
        /// v2.7 追加（A3「复制可见性」）：
        ///   ① **目标盘空间预检**：已知目标盘可用空间不足时直接给出明确原因（不白写一遍再报错）；
        ///      取不到可用空间（网络盘 / 无盘符路径 / 权限不足）时**只跳过预检，绝不阻断**；
        ///   ② **开始 / 完成各一条日志**：文件名、大小、耗时 —— 大文件复制时控制台能看出正在处理谁；
        ///   ③ **复制后校验长度**：临时文件比「复制前的源长度」还短，判定为内容截断（网络盘常见），
        ///      删掉半截文件后重试，避免「看着成功、内容不全」。
        /// </summary>
        public static bool CopyWithRetry(string source, string dest, int retry = 3, int delayMs = 300)
        {
            EnsureDirectory(Path.GetDirectoryName(dest));

            long lengthBefore = -1;
            try { lengthBefore = new FileInfo(source).Length; }
            catch { }

            // ① 空间预检（未知就跳过，不阻断）
            long freeBytes;
            if (lengthBefore > 0 && TryGetFreeSpace(Path.GetDirectoryName(dest), out freeBytes) && freeBytes < lengthBefore)
            {
                string lack = string.Format("目标磁盘剩余空间不足：{0} 需要 {1}，可用 {2}",
                    Path.GetDirectoryName(dest), FormatSize(lengthBefore), FormatSize(freeBytes));
                LogService.Error("{0}（源文件：{1}）", lack, source);
                throw new IOException(lack);
            }

            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            if (lengthBefore >= 0)
            {
                // v2.9.8：只有**足够大**的文件才写 Info。小文件批量复制时（一次几万个），
                //   每个文件两条 Info 会把运行日志和控制台一起刷爆 —— 控制台刷新在 UI 线程上，
                //   表现就是「跑完点软件卡住」。小文件照样留 Debug 记录，排查时把日志级别调低即可。
                if (lengthBefore >= LargeFileLogThresholdBytes)
                {
                    LogService.Info("开始复制：{0}（{1}）→ {2}", Path.GetFileName(source), FormatSize(lengthBefore), dest);
                }
                else
                {
                    LogService.Debug("开始复制：{0}（{1}）→ {2}", Path.GetFileName(source), FormatSize(lengthBefore), dest);
                }
            }

            Exception last = null;
            for (int i = 0; i < retry; i++)
            {
                string tmp = null;
                try
                {
                    string full = Path.GetFullPath(dest);
                    tmp = full + ".frtmp-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                    File.Copy(source, tmp, true);

                    // ③ 长度校验：比复制前记录的源长度还短 ⇒ 内容被截断（网络盘掉线 / 磁盘满）
                    long tmpLength = new FileInfo(tmp).Length;
                    if (lengthBefore >= 0 && tmpLength < lengthBefore)
                    {
                        throw new IOException(string.Format(
                            "复制后校验失败：目标 {0} 小于源 {1}（可能被截断）",
                            FormatSize(tmpLength), FormatSize(lengthBefore)));
                    }

                    if (File.Exists(full))
                    {
                        // 同目录内替换：原子改名，目标要么是旧内容、要么是新内容，不会出现半截文件
                        File.Replace(tmp, full, null, true);
                    }
                    else
                    {
                        File.Move(tmp, full);
                    }

                    watch.Stop();
                    // v2.9.8：完成记录一律 Debug（大文件的耗时在「开始复制」那条 Info 的上下文里已足够定位问题）
                    LogService.Debug("复制完成：{0}，大小 {1}，耗时 {2} 毫秒",
                        Path.GetFileName(source), FormatSize(tmpLength), watch.ElapsedMilliseconds);
                    return true;
                }
                catch (Exception ex)
                {
                    last = ex;
                    if (tmp != null)
                    {
                        try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                    }
                    if (i < retry - 1) System.Threading.Thread.Sleep(delayMs);
                }
            }
            throw new IOException(string.Format("复制文件失败：{0} → {1}，原因：{2}", source, dest, last == null ? "" : last.Message), last);
        }

        /// <summary>
        /// 取目标目录所在盘的可用空间（v2.7）。
        /// 只处理「盘符根」形式（C:\、D:\）；UNC 共享（\\server\share）与无盘符路径一律返回 false，
        /// 由调用方**跳过预检**——取不到可用空间绝不能变成「拒绝转发」。
        ///
        /// v2.9.8：按盘符缓存 60 秒。原来每复制一个文件就 new 一次 <see cref="DriveInfo"/> 并读
        /// <c>AvailableFreeSpace</c>（一次设备查询）；批量复制几万个文件就是几万次，
        /// 在网络盘/慢盘上是可观的开销，而空间是否够用根本不需要精确到每个文件。
        /// 代价：磁盘空间刚变化时判断最多滞后 60 秒 —— 真的不够时 File.Copy 仍会抛异常并按失败处理。
        /// </summary>
        public static bool TryGetFreeSpace(string dir, out long freeBytes)
        {
            freeBytes = 0;
            if (string.IsNullOrWhiteSpace(dir)) return false;

            string root;
            try
            {
                root = Path.GetPathRoot(Path.GetFullPath(dir));
            }
            catch { return false; }
            if (string.IsNullOrEmpty(root) || root.Length < 3) return false;   // 不是盘符根

            // 读缓存（锁内只碰内存，不做 I/O）
            lock (FreeSpaceCacheLock)
            {
                FreeSpaceCacheEntry cached;
                if (FreeSpaceCache.TryGetValue(root, out cached) &&
                    unchecked((uint)(Environment.TickCount - cached.TickCount)) < FreeSpaceCacheMs)
                {
                    freeBytes = cached.Bytes;
                    return freeBytes > 0;
                }
            }

            long bytes;
            try
            {
                var di = new DriveInfo(root);
                if (!di.IsReady) return false;
                bytes = di.AvailableFreeSpace;
            }
            catch
            {
                return false;
            }
            if (bytes <= 0) return false;

            lock (FreeSpaceCacheLock)
            {
                FreeSpaceCache[root] = new FreeSpaceCacheEntry
                {
                    Bytes = bytes,
                    TickCount = Environment.TickCount
                };
            }
            freeBytes = bytes;
            return true;
        }

        /// <summary>磁盘可用空间缓存多久（毫秒）</summary>
        private const int FreeSpaceCacheMs = 60000;

        private sealed class FreeSpaceCacheEntry
        {
            public long Bytes;
            public int TickCount;
        }

        private static readonly Dictionary<string, FreeSpaceCacheEntry> FreeSpaceCache =
            new Dictionary<string, FreeSpaceCacheEntry>(StringComparer.OrdinalIgnoreCase);
        private static readonly object FreeSpaceCacheLock = new object();

        /// <summary>
        /// 带重试的「直接删除」（不走回收站）。
        /// 注意：业务流程中的文件删除请改用 <see cref="FileDeletePolicy.Delete"/>，
        /// 它支持“移入回收站 / 删除节流”，可显著降低被安全软件误判为勒索行为的概率。
        /// </summary>
        public static bool DeleteWithRetry(string path, int retry = 3, int delayMs = 200)
        {
            if (!File.Exists(path)) return false;
            for (int i = 0; i < retry; i++)
            {
                try
                {
                    File.SetAttributes(path, FileAttributes.Normal);
                    File.Delete(path);
                    return true;
                }
                catch
                {
                    System.Threading.Thread.Sleep(delayMs);
                }
            }
            throw new IOException("删除文件失败：" + path);
        }

        /// <summary>
        /// 枚举目录下文件（可选递归），带异常保护。
        ///
        /// ⚠ 必须**逐目录** try/catch（v2.6.3 修正）：原来是一句
        ///   `list.AddRange(Directory.GetFiles(dir, "*", AllDirectories))` 包在 try 里，
        ///   而 AllDirectories 是「先完整枚举、再一次性返回」—— 只要树里有一个子目录拒绝访问
        ///   （系统目录、他人私有目录、网络盘上某个受限子目录），整句就抛异常，
        ///   一个文件都没 Add 进去，表现为「源目录里明明有文件，规则却静默不执行」。
        ///   现在改成手写递归，每个目录单独兜底，坏掉的那个子目录跳过、其余照常返回。
        /// </summary>
        public static List<string> SafeGetFiles(string dir, bool recursive)
        {
            var list = new List<string>();
            CollectFiles(dir, recursive, list, 0);
            return list;
        }

        private static void CollectFiles(string dir, bool recursive, List<string> list, int depth)
        {
            if (string.IsNullOrEmpty(dir) || depth > MaxEnumerateDepth) return;
            if (!Directory.Exists(dir)) return;

            try
            {
                foreach (string f in Directory.GetFiles(dir)) list.Add(f);
            }
            catch (Exception ex)
            {
                // 该目录本身不可读：跳过它，但不影响其它目录/文件
                FileRouter.Core.Logging.LogService.Debug("枚举目录失败，已跳过：{0}，原因：{1}", dir, ex.Message);
            }

            if (!recursive) return;

            string[] subs;
            try
            {
                subs = Directory.GetDirectories(dir);
            }
            catch (Exception ex)
            {
                FileRouter.Core.Logging.LogService.Debug("枚举子目录失败，已跳过：{0}，原因：{1}", dir, ex.Message);
                return;
            }

            foreach (string sub in subs)
            {
                CollectFiles(sub, true, list, depth + 1);
            }
        }

        /// <summary>递归枚举的最大深度（防止符号链接/联接点造成的环）</summary>
        private const int MaxEnumerateDepth = 64;

        /// <summary>
        /// 在 <paramref name="root"/> 下创建一个**不会重名**的临时目录（时间戳 + GUID 后缀）并返回其绝对路径。
        /// 用途：解压压缩包时先解到这种隔离目录，避免与目标目录里已有的同名文件冲突
        /// （<c>ZipFile.ExtractToDirectory</c> 遇到已存在文件会直接抛异常）。
        /// </summary>
        public static string CreateUniqueTempDir(string root, string prefix = "temp")
        {
            // v2.9.12：兜底也不再落到系统临时目录 —— 中间文件一律放软件运行目录（AppPaths.TempDir）。
            // 调用方本来就都显式传了 AppPaths.TempDir，这里只是防止以后有人漏传时又写回 C 盘。
            if (string.IsNullOrWhiteSpace(root)) root = AppPaths.TempDir;
            EnsureDirectory(root);
            string name = string.Format("{0}_{1:yyyyMMddHHmmss}_{2}",
                string.IsNullOrEmpty(prefix) ? "temp" : prefix,
                DateTime.Now,
                Guid.NewGuid().ToString("N").Substring(0, 8));
            string dir = Path.Combine(root, name);
            Directory.CreateDirectory(dir);
            return dir;
        }

        /// <summary>尽力删除整个目录（递归、忽略失败）。用于清理临时目录，清理失败不影响主流程</summary>
        public static void TryDeleteDirectory(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            try
            {
                // 先清掉只读属性，否则部分文件删不掉
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try { File.SetAttributes(f, FileAttributes.Normal); }
                    catch { }
                }
                Directory.Delete(dir, true);
            }
            catch
            {
                // 临时目录清理失败是可接受的（下次启动可另行清理），不能因此影响路由结果
            }
        }

        /// <summary>清空目录内容但保留目录本身（尽力而为）</summary>
        public static void ClearDirectory(string dir)
        {
            TryDeleteDirectory(dir);
            EnsureDirectory(dir);
        }

        /// <summary>格式化文件大小为可读文本</summary>
        public static string FormatSize(long bytes)
        {
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            double v = bytes;
            int i = 0;
            while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
            return string.Format("{0:0.##}{1}", v, units[i]);
        }

        /// <summary>判断路径是否合法（不含非法字符）</summary>
        public static bool IsValidPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            try
            {
                string p = path.Trim();
                if (p.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return false;
                return Path.IsPathRooted(p);
            }
            catch
            {
                return false;
            }
        }
    }
}
