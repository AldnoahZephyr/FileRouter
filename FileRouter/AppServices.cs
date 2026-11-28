using System;
using System.Windows.Forms;
using FileRouter.Common;
using FileRouter.Core;
using FileRouter.Core.Logging;
using FileRouter.Data;

namespace FileRouter
{
    /// <summary>
    /// 全局服务容器（轻量级服务定位器）。
    /// 集中管理仓储与核心服务的生命周期，便于后续替换为依赖注入。
    /// </summary>
    public static class AppServices
    {
        public static RouteRuleRepository RuleRepository { get; private set; }
        public static MonitorTaskRepository TaskRepository { get; private set; }
        public static RouteLogRepository LogRepository { get; private set; }
        public static CalendarRepository CalendarRepository { get; private set; }
        public static SettingRepository SettingRepository { get; private set; }
        /// <summary>远程服务器（v2.8，SMB / FTP / SFTP 的地址与凭据）</summary>
        public static RemoteServerRepository RemoteServerRepository { get; private set; }

        public static WorkdayService Workday { get; private set; }
        public static RuleExecutor Executor { get; private set; }
        public static LogCleanupService Cleanup { get; private set; }
        public static MonitorService Monitor { get; private set; }

        public static bool Initialized { get; private set; }

        /// <summary>初始化数据库与所有服务</summary>
        public static void Initialize()
        {
            if (Initialized) return;

            AppPaths.EnsureDirectories();

            // v2.9.12：中间文件目录（<安装目录>\Temp）先探测可写。
            // 必须排在数据库初始化之前 —— SqliteHelper.Initialize 要拿它的可用性去决定
            // SQLite 的排序临时文件放哪儿（不可用就改放内存，绝不回落系统临时目录）。
            TempWorkspace.Initialize();

            // 1) 先以默认参数启动日志，保证后续异常可记录
            LogService.Initialize(AppPaths.LogDir, 60, 5000);

            // v2.9.12：清掉上次运行留下的中间文件。
            // 崩溃 / 断电 / 强杀之后，解压中转、备份中转这些目录不会被自动删，
            // 长期跑下去会白占几十 GB —— 单实例启动这一刻没有别的进程在用，直接清空是安全的。
            if (TempWorkspace.IsUsable)
            {
                long freedBytes;
                int removed = TempWorkspace.CleanupStale(out freedBytes);
                if (removed > 0)
                {
                    LogService.Info("已清理上次运行残留的中间文件：{0} 项，释放 {1}",
                        removed, FileUtil.FormatSize(freedBytes));
                }
            }
            else
            {
                // v2.9.13：不再回落系统临时目录。解压 / 备份中转必须有真实目录，
                // 这类任务会直接报错；SQLite 的排序临时数据则由 SqliteHelper 改放内存。
                LogService.Warn("中间文件目录不可用（{0}：{1}）：解压与备份中转将无法使用；SQLite 临时数据改放内存",
                    TempWorkspace.Root, TempWorkspace.LastError ?? "未探测");
            }

            // 2) 数据库（v1.5 起按用途拆分为三个物理库）
            SqliteHelper.Initialize(DbKind.Main, AppPaths.DbFile);
            SqliteHelper.Initialize(DbKind.Record, AppPaths.RecordDbFile);
            SqliteHelper.Initialize(DbKind.Calendar, AppPaths.CalendarDbFile);
            DbInitializer.EnsureCreated();

            // 3) 仓储
            RuleRepository = new RouteRuleRepository();
            TaskRepository = new MonitorTaskRepository();
            LogRepository = new RouteLogRepository();
            CalendarRepository = new CalendarRepository();
            SettingRepository = new SettingRepository();
            RemoteServerRepository = new RemoteServerRepository();
            // v2.8：清掉「服务器已被删、规则还指着旧 Id」的脏引用（引用完整性由代码维持）
            RemoteServerRepository.ClearDanglingReferences();

            // 4) 按参数重启日志（保留天数 / 控制台行数 / 日志级别 / 单文件大小上限），并载入控制台配色
            LogService.Initialize(AppPaths.LogDir,
                SettingRepository.LogFileRetentionDays,
                SettingRepository.ConsoleMaxLines,
                LogService.ParseLevel(SettingRepository.LogLevel),
                SettingRepository.LogMaxFileSizeMB);
            ConsoleThemes.SetCurrent(SettingRepository.ConsoleThemeKey);
            ApplyDeletePolicy();
            // v2.7：失败提示阈值（连续失败多少次后弹托盘提示）
            ExecutionMonitor.SetThreshold(SettingRepository.NotifyFailThreshold);

            // 5) 核心服务
            Workday = new WorkdayService(CalendarRepository);
            // v2.9：启动时检查「当年」两套日历，没有就按「周一~周五上班、周六周日休息」初始化。
            // 跨年（1 月 1 日业务日期切换）时由 MonitorService 再检查一次新年份。
            try
            {
                Workday.EnsureYear(DateTime.Today.Year);
            }
            catch (Exception ex)
            {
                LogService.Warn("初始化 {0} 年工作日历失败（本次按「周末休息」的默认口径继续运行）：{1}",
                    DateTime.Today.Year, ex.Message);
            }
            // v2.8：注入远程服务器查询 —— 远程规则执行时先物化到本地临时目录
            Executor = new RuleExecutor(LogRepository,
                delegate (long serverId) { return RemoteServerRepository.GetById(serverId); });
            Cleanup = new LogCleanupService(SettingRepository, LogRepository);
            Monitor = new MonitorService(RuleRepository, TaskRepository, LogRepository,
                SettingRepository, Workday, Executor, Cleanup);

            Initialized = true;
        }

        /// <summary>应用参数变更（日志保留天数、日志级别、控制台行数、日志单文件大小上限）</summary>
        public static void ApplySettings()
        {
            LogService.SetRetentionDays(SettingRepository.LogFileRetentionDays);
            LogService.SetConsoleMaxLines(SettingRepository.ConsoleMaxLines);
            LogService.SetMinimumLevel(LogService.ParseLevel(SettingRepository.LogLevel));
            LogService.SetMaxFileSizeMB(SettingRepository.LogMaxFileSizeMB);
            // v2.7：失败提示阈值随即生效，不需要重启
            ExecutionMonitor.SetThreshold(SettingRepository.NotifyFailThreshold);
        }

        /// <summary>把【参数设置 - 安全】中的删除策略应用到文件删除通道</summary>
        public static void ApplyDeletePolicy()
        {
            FileDeletePolicy.Apply(
                SettingRepository.DeleteUseRecycleBin,
                SettingRepository.DeleteThrottleEnabled,
                SettingRepository.DeleteThrottleBatch,
                SettingRepository.DeleteThrottleDelayMs);
        }

        /// <summary>
        /// 【参数设置 - 通用】里的主页开关发生变化时触发（主界面订阅后立即刷新布局，
        /// 不需要关闭再打开页面即可看到效果）。
        /// </summary>
        public static event Action HomeSettingsChanged;

        /// <summary>通知主界面重新应用主页通用开关</summary>
        public static void RaiseHomeSettingsChanged()
        {
            Action h = HomeSettingsChanged;
            if (h != null)
            {
                try { h(); } catch { }
            }
        }

        /// <summary>关闭所有服务</summary>
        public static void Shutdown()
        {
            try
            {
                if (Monitor != null) Monitor.Dispose();
            }
            catch { }
            LogService.Info("========== 文件路由系统退出 ==========");
            LogService.Shutdown();
        }
    }
}
