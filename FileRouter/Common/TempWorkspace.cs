using System;
using System.IO;

namespace FileRouter.Common
{
    /// <summary>
    /// 运行期中间文件的收口点（v2.9.12）。
    ///
    /// 需求：软件运行过程中产生的中间数据 / 文件，一律放在**软件自己的运行目录**下
    /// （&lt;安装目录&gt;\Temp），不写系统（C 盘）临时目录。
    ///
    /// 覆盖四类：
    ///   ① 解压压缩包的中转目录（RuleExecutor）
    ///   ② 远程文件物化的中转目录（RuleExecutor）
    ///   ③ 数据库备份 / 恢复的中转目录（BackupService）
    ///   ④ **SQLite 排序 / 分组用的临时文件**（etilqs_*）—— 这类不走我们的代码，
    ///      由 SQLite 自己按「进程临时目录」建，只能用 PRAGMA temp_store_directory 指定
    ///      （见 SqliteHelper.ApplyTempStoreDirectory）。
    ///
    /// 为什么不直接把目录一改了事：程序目录可能不可写（装在 Program Files、被杀软锁住、
    /// 只读共享目录）。所以这里必须先用探针**真写 1 MB** 确认可用。
    ///
    /// 不可用时**绝不回落到系统临时目录**（v2.9.13 明确要求：不碰环境变量里的 TEMP / TMP）：
    ///   · SQLite 的排序临时数据改放内存（见 SqliteHelper.SwitchToMemoryTempStore）；
    ///   · 解压 / 备份中转没有别的落点，直接报错并写日志 —— 宁可让这一个任务失败，
    ///     也不把中间文件丢到环境变量指的陌生目录去。
    ///
    /// 探针为什么写 1 MB 而不是 1 字节：磁盘将满时 1 字节仍能写进去，那种探针会给出
    /// 「可写」的假阳性，而 SQLite 要建的是 MB 级文件，照样失败。
    /// </summary>
    public static class TempWorkspace
    {
        /// <summary>探针文件名前缀（启动清理也认它，保证探针不会变成垃圾）</summary>
        private const string ProbePrefix = "fr_probe_";

        /// <summary>探针写入的字节数</summary>
        private const int ProbeBytes = 1024 * 1024;

        /// <summary>中间文件根目录（软件运行目录\Temp）</summary>
        public static string Root
        {
            get { return AppPaths.TempDir; }
        }

        /// <summary>启动探测结果：目录可写</summary>
        public static bool IsUsable { get; private set; }

        /// <summary>启动探测失败的原因（可写时为空）</summary>
        public static string LastError { get; private set; }

        /// <summary>
        /// 启动时调用一次：确保目录存在并探测可写。
        /// 返回 false 时调用方**不许回落到系统临时目录** —— SQLite 改放内存，
        /// 解压 / 备份中转直接失败并写日志。
        /// </summary>
        public static bool Initialize()
        {
            LastError = null;
            IsUsable = false;

            string root = Root;
            try
            {
                if (!Directory.Exists(root)) Directory.CreateDirectory(root);
            }
            catch (Exception ex)
            {
                LastError = "建目录失败：" + ex.GetType().Name + "：" + ex.Message;
                return false;
            }

            string error;
            IsUsable = TryProbe(out error);
            LastError = error;
            return IsUsable;
        }

        /// <summary>
        /// 现场探测（只在失败现场调用）：现写现删，返回「可写」或「**写不进去**（原因）」。
        /// 与 Initialize 的区别是它**总是重新测一次** —— 启动时可用不代表现在可用（跑久了磁盘会满）。
        /// </summary>
        public static string ProbeNow()
        {
            string root = Root;
            if (string.IsNullOrEmpty(root)) return "**取不到**";
            if (!Directory.Exists(root)) return "**目录不存在**";

            string error;
            return TryProbe(out error) ? "可写" : ("**写不进去**（" + error + "）");
        }

        /// <summary>日志用描述</summary>
        public static string Describe()
        {
            string state = IsUsable ? "可写" : ("**不可用**（" + (LastError ?? "未探测") + "）");
            return Root + "〔" + state + "〕";
        }

        /// <summary>
        /// 清空上次运行留下的中间文件，返回删除的条目数（释放字节数由 freedBytes 带回）。
        ///
        /// 为什么敢直接清空：程序是单实例（Program 里的 Global Mutex），启动这一刻不会有
        /// 别的进程在用这些目录。崩溃 / 断电 / 任务管理器强杀留下的解压中转、备份中转
        /// 不会被自动删掉，长期跑下去会白占几十 GB —— 这正是「尽可能少占用系统资源」的落点。
        ///
        /// 删不掉的（比如刚退出、句柄还没释放完的）直接忽略，不影响启动。
        /// </summary>
        public static int CleanupStale(out long freedBytes)
        {
            freedBytes = 0;
            int removed = 0;
            string root = Root;
            if (!Directory.Exists(root)) return 0;

            try
            {
                foreach (string dir in Directory.GetDirectories(root))
                {
                    long size = SizeOf(dir);
                    FileUtil.TryDeleteDirectory(dir);
                    if (!Directory.Exists(dir))
                    {
                        freedBytes += size;
                        removed++;
                    }
                }
            }
            catch { }

            try
            {
                foreach (string file in Directory.GetFiles(root))
                {
                    try
                    {
                        long size = new FileInfo(file).Length;
                        File.Delete(file);
                        freedBytes += size;
                        removed++;
                    }
                    catch { }
                }
            }
            catch { }

            return removed;
        }

        /// <summary>写一个 1 MB 探针文件再删掉；失败时通过 error 带回原因</summary>
        private static bool TryProbe(out string error)
        {
            error = null;
            string probe = Path.Combine(Root, ProbePrefix + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                byte[] buffer = new byte[ProbeBytes];
                using (var fs = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.Write(buffer, 0, buffer.Length);
                    fs.Flush();
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + "：" + ex.Message;
                return false;
            }
            finally
            {
                try { if (File.Exists(probe)) File.Delete(probe); }
                catch { }
            }
        }

        /// <summary>递归统计目录占用（容错：读不到的文件忽略）</summary>
        private static long SizeOf(string dir)
        {
            long total = 0;
            try
            {
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try { total += new FileInfo(f).Length; }
                    catch { }
                }
            }
            catch { }
            return total;
        }
    }
}
