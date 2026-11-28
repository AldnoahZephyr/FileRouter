using System;
using System.IO;
using System.Reflection;

namespace FileRouter.Common
{
    /// <summary>
    /// 应用路径管理：所有配置文件、数据库、日志均保存在软件运行目录下。
    /// </summary>
    public static class AppPaths
    {
        /// <summary>软件运行目录（exe 所在目录）</summary>
        public static string BaseDir
        {
            get
            {
                string dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                if (string.IsNullOrEmpty(dir))
                {
                    dir = AppDomain.CurrentDomain.BaseDirectory;
                }
                return dir;
            }
        }

        /// <summary>数据目录（sqlite 数据库）</summary>
        public static string DataDir
        {
            get { return Path.Combine(BaseDir, "Data"); }
        }

        /// <summary>日志目录</summary>
        public static string LogDir
        {
            get { return Path.Combine(BaseDir, "Logs"); }
        }

        /// <summary>临时目录（解压中转等）</summary>
        public static string TempDir
        {
            get { return Path.Combine(BaseDir, "Temp"); }
        }

        /// <summary>
        /// 数据备份目录（v2.7）。刻意**不放在 Data 下**：恢复时整目录替换 Data，
        /// 备份若也在里面就会被自己覆盖掉。
        /// </summary>
        public static string BackupDir
        {
            get { return Path.Combine(BaseDir, "Backup"); }
        }

        /// <summary>主数据库文件完整路径（配置、参数、规则、任务）</summary>
        public static string DbFile
        {
            get { return Path.Combine(DataDir, "FileRouter.db"); }
        }

        /// <summary>
        /// 路由执行日志（系统运行日志库）数据库文件完整路径。
        /// v2.3 起文件名由 RouterRecord.db 改为 **RouterLog.db**（按需求只改文件名，
        /// 不做旧文件的自动搬迁 —— 老数据需要保留可自行手工改名）。
        /// </summary>
        public static string RecordDbFile
        {
            get { return Path.Combine(DataDir, "RouterLog.db"); }
        }

        /// <summary>工作日历数据库文件完整路径</summary>
        public static string CalendarDbFile
        {
            get { return Path.Combine(DataDir, "Calendar.db"); }
        }

        /// <summary>
        /// 离线操作手册的完整路径（v2.9.4，v2.9.5 起收口到这里）。
        /// 固定文件名、不带版本号（版本写在手册正文首页）；**放在 exe 同目录**、随包分发。
        /// </summary>
        public const string ManualFileName = "使用手册.html";

        /// <summary>操作手册完整路径（不判断是否存在）</summary>
        public static string ManualFile
        {
            get { return Path.Combine(BaseDir, ManualFileName); }
        }

        /// <summary>
        /// 操作手册是否随包存在。
        /// **关于弹窗要靠它决定显不显示【帮助】按钮** —— 手册没跟着部署时，
        /// 给一个点了必然报错的按钮还不如不给（v2.9.5 需求）。
        /// </summary>
        public static bool ManualExists
        {
            get
            {
                try { return File.Exists(ManualFile); }
                catch { return false; }
            }
        }

        /// <summary>确保所有目录存在</summary>
        public static void EnsureDirectories()
        {
            Directory.CreateDirectory(DataDir);
            Directory.CreateDirectory(LogDir);
            Directory.CreateDirectory(TempDir);
            // v2.7.1 起备份功能暂时停用：不再预建空的 Backup 目录
            // （重新启用时取消下一行注释即可；BackupService.CreateBackup 自己也会建目录）
            // Directory.CreateDirectory(BackupDir);
        }
    }
}
