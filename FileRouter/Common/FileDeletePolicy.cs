using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace FileRouter.Common
{
    /// <summary>
    /// 文件删除策略。
    ///
    /// 背景：本软件会在目标目录中按通配符删除“排除文件”，在文件夹规则中还会删除已转发的源文件。
    /// 这类「短时间内在业务目录里批量删除文件」的行为，很容易命中亚信、深信服、火绒、Windows Defender 等
    /// 安全软件的「疑似勒索病毒」启发式规则，从而被拦截或告警。
    ///
    /// 本类提供两种降低误判概率的手段（均可在【参数设置 - 安全】中配置）：
    ///   1) 移入回收站：把 Delete 换成 Shell 的可撤销删除（FOF_ALLOWUNDO）。
    ///      勒索软件的典型特征是绕过回收站直接抹除文件，改用回收站后行为特征完全不同；
    ///      同时对误删也更友好，可从回收站恢复。
    ///   2) 删除节流：每删除 N 个文件后暂停 X 毫秒，避免出现「一秒删除上百个文件」的爆发式特征。
    /// </summary>
    public static class FileDeletePolicy
    {
        // ---------------- 配置 ----------------

        /// <summary>是否移入回收站（false = 直接删除）</summary>
        public static bool UseRecycleBin { get; private set; }

        /// <summary>是否启用删除节流</summary>
        public static bool ThrottleEnabled { get; private set; }

        /// <summary>每删除多少个文件暂停一次</summary>
        public static int ThrottleBatch { get; private set; }

        /// <summary>每次暂停的毫秒数</summary>
        public static int ThrottleDelayMs { get; private set; }

        /// <summary>配置变化通知（供界面提示）</summary>
        public static event Action Changed;

        private static int _deletedSincePause;
        private static readonly object _throttleLock = new object();

        /// <summary>应用配置（由 AppServices 启动时与【安全】设置保存时调用）</summary>
        public static void Apply(bool useRecycleBin, bool throttleEnabled, int throttleBatch, int throttleDelayMs)
        {
            UseRecycleBin = useRecycleBin;
            ThrottleEnabled = throttleEnabled;
            ThrottleBatch = throttleBatch < 1 ? 1 : throttleBatch;
            ThrottleDelayMs = throttleDelayMs < 0 ? 0 : throttleDelayMs;

            lock (_throttleLock) { _deletedSincePause = 0; }

            var h = Changed;
            if (h != null)
            {
                try { h(); } catch { }
            }
        }

        /// <summary>当前策略的文字描述（供界面显示）</summary>
        public static string Description
        {
            get
            {
                string mode = UseRecycleBin ? "移入回收站（可恢复）" : "直接删除";
                string throttle = (ThrottleEnabled && ThrottleDelayMs > 0)
                    ? string.Format("，每删除 {0} 个文件暂停 {1} 毫秒", ThrottleBatch, ThrottleDelayMs)
                    : "，未启用节流";
                return mode + throttle;
            }
        }

        // ---------------- 删除实现 ----------------

        /// <summary>
        /// 按当前策略删除单个文件。
        /// 移入回收站失败（网络路径、回收站被禁用等）时自动回退为直接删除。
        /// </summary>
        public static bool Delete(string path, int retry = 3, int delayMs = 200)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            if (!File.Exists(path)) return false;

            Exception last = null;
            for (int i = 0; i < retry; i++)
            {
                try
                {
                    File.SetAttributes(path, FileAttributes.Normal);

                    if (UseRecycleBin && ShellDeleteToRecycleBin(path))
                    {
                        Throttle();
                        return true;
                    }

                    File.Delete(path);
                    Throttle();
                    return true;
                }
                catch (Exception ex)
                {
                    last = ex;
                    Thread.Sleep(delayMs);
                }
            }

            throw new IOException("删除文件失败：" + path + "，原因：" + (last == null ? "未知" : last.Message), last);
        }

        /// <summary>删除前的节流：避免连续删除形成爆发式行为特征</summary>
        private static void Throttle()
        {
            if (!ThrottleEnabled || ThrottleDelayMs <= 0) return;

            bool pause = false;
            lock (_throttleLock)
            {
                _deletedSincePause++;
                if (_deletedSincePause >= ThrottleBatch)
                {
                    _deletedSincePause = 0;
                    pause = true;
                }
            }
            if (pause) Thread.Sleep(ThrottleDelayMs);
        }

        // ---------------- Shell 删除 ----------------

        private const uint FO_DELETE = 0x0003;
        private const ushort FOF_SILENT = 0x0004;
        private const ushort FOF_NOCONFIRMATION = 0x0010;
        private const ushort FOF_ALLOWUNDO = 0x0040;
        private const ushort FOF_NOCONFIRMMKDIR = 0x0200;
        private const ushort FOF_NOERRORUI = 0x0400;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = false)]
        private static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);

        /// <summary>调用 Shell 把文件移入回收站；返回值表示是否成功</summary>
        private static bool ShellDeleteToRecycleBin(string path)
        {
            try
            {
                var op = new SHFILEOPSTRUCT
                {
                    hwnd = IntPtr.Zero,
                    wFunc = FO_DELETE,
                    // pFrom 需要以双 null 结尾：这里补一个，封送时还会自动再加一个
                    pFrom = path + "\0",
                    pTo = null,
                    fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT |
                                      FOF_NOERRORUI | FOF_NOCONFIRMMKDIR),
                    fAnyOperationsAborted = false,
                    hNameMappings = IntPtr.Zero,
                    lpszProgressTitle = null
                };
                int rc = SHFileOperation(ref op);
                if (rc != 0) return false;
                if (op.fAnyOperationsAborted) return false;
                return !File.Exists(path);
            }
            catch
            {
                return false;
            }
        }
    }
}
