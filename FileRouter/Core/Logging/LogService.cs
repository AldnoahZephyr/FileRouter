using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using FileRouter.Models;
using NLog;
using NLog.Config;
using NLog.Targets;

namespace FileRouter.Core.Logging
{
    /// <summary>
    /// 全局日志服务（NLog 封装）。
    /// - 文件日志：运行目录\Logs\**yyyyMMdd.log**（一天一个文件，跨零点自动切到新文件）
    /// - 单个文件超过上限（默认 100 MB，可配 10~500）时顺延成 **yyyyMMdd.1.log**（v2.6.4）
    /// - 内存日志：供主界面控制台实时显示最近 N 行
    /// - 支持运行时修改日志级别、保留天数、单文件大小上限
    /// </summary>
    public static class LogService
    {
        private static Logger _logger = LogManager.GetLogger("FileRouter");
        private static MemoryLogTarget _memory;
        private static FileTarget _fileTarget;
        private static readonly object InitLock = new object();

        /// <summary>
        /// NLog 全局变量名：日志文件名里的**顺延序号**（v2.6.4）。
        /// 值为 <c>""</c>（当天第一个文件）或 <c>".1"</c> / <c>".2"</c> …
        ///
        /// 为什么用变量而不是直接改 <c>FileName</c>：<c>FileName</c> 必须保持**动态 Layout**
        /// （含 <c>${date}</c>），跨零点才能由 NLog 自己换新文件；把序号做成第二个变量，
        /// 就等于「日期归 NLog 管、序号归我们管」，两边互不干扰。
        /// </summary>
        public const string SeqVariableName = "FrLogSeq";

        /// <summary>顺延序号的检查间隔（毫秒）。只在后台线程做一次 stat，写入路径零 I/O。</summary>
        private const int SizeCheckIntervalMs = 10000;

        private static string _logDir = string.Empty;
        private static long _maxFileBytes = (long)SettingKeys.DefaultLogMaxFileSizeMB * 1024 * 1024;
        private static int _seq;                 // 0 = 当天第一个文件（yyyyMMdd.log）
        private static long _seqDateTicks;       // _seq 归属日期的 00:00（ticks），用于跨日归零
        private static Timer _sizeTimer;

        /// <summary>
        /// 界面下拉里可选的日志级别（顺序即下拉顺序）。
        /// 默认 <c>Info</c>：像「关闭页签」这类常规操作走 Debug，默认不写进日志文件。
        /// </summary>
        public static readonly string[] LevelNames = { "Trace", "Debug", "Info", "Warn", "Error" };

        /// <summary>默认最低日志级别名（未配置时的取值，与 SettingRepository.DefaultLogLevelName 一致）</summary>
        public const string DefaultLevelName = "Info";

        /// <summary>把界面上的级别名转换成 NLog 级别（非法/空值一律回退 Info）</summary>
        public static LogLevel ParseLevel(string name)
        {
            switch ((name ?? string.Empty).Trim().ToUpperInvariant())
            {
                case "TRACE": return LogLevel.Trace;
                case "DEBUG": return LogLevel.Debug;
                case "WARN":
                case "WARNING": return LogLevel.Warn;
                case "ERROR": return LogLevel.Error;
                default: return LogLevel.Info;
            }
        }

        /// <summary>级别名在 <see cref="LevelNames"/> 里的下标（非法值回退到 Info 的下标）</summary>
        public static int IndexOfLevel(string name)
        {
            string key = (name ?? string.Empty).Trim();
            for (int i = 0; i < LevelNames.Length; i++)
            {
                if (string.Equals(LevelNames[i], key, StringComparison.OrdinalIgnoreCase)) return i;
            }
            for (int i = 0; i < LevelNames.Length; i++)
            {
                if (string.Equals(LevelNames[i], DefaultLevelName, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return 0;
        }

        /// <summary>最低日志级别（当前生效值）</summary>
        public static LogLevel MinimumLevel { get; private set; }

        /// <summary>内存目标（控制台数据源）</summary>
        public static MemoryLogTarget Memory
        {
            get { return _memory; }
        }

        /// <summary>初始化日志系统</summary>
        /// <param name="maxFileSizeMB">
        /// 单个日志文件大小上限（MB，v2.6.4）。10 ~ 500，0 或未传 = 默认 100；
        /// 超过后顺延到 <c>yyyyMMdd.1.log</c>。
        /// </param>
        public static void Initialize(string logDir, int retentionDays, int maxMemoryLines,
            LogLevel minimumLevel = null, int maxFileSizeMB = 0)
        {
            // 扫盘在锁外做（铁律：锁内零 I/O），结果带进锁里用
            int existingSeq = DetectExistingSeq(logDir, DateTime.Today);

            lock (InitLock)
            {
                Directory.CreateDirectory(logDir);
                if (minimumLevel == null) minimumLevel = ParseLevel(DefaultLevelName);
                MinimumLevel = minimumLevel;
                // 保留天数由 CleanupLogFiles 生效（NLog 侧不参与删除），这里先记下来
                _retentionDays = retentionDays == 0 ? 0 : (retentionDays < 0 ? 60 : retentionDays);

                // ---- 单文件大小上限（v2.6.4）----
                _logDir = logDir;
                Interlocked.Exchange(ref _maxFileBytes,
                    (long)NormalizeFileSizeMB(maxFileSizeMB) * 1024 * 1024);
                // 序号归属日期 = 今天；重启后沿用当天已有的最大序号（不覆盖、不改名已有文件）
                _seqDateTicks = DateTime.Today.Ticks;
                _seq = existingSeq;
                GlobalDiagnosticsContext.Set(SeqVariableName, SeqSuffix(_seq));

                var config = new LoggingConfiguration();

                // ---- 文件目标：文件名自带日期，跨零点自动换新文件 ----
                // ⚠ 命名口径（v2.6）：落地文件 = Logs\yyyyMMdd.log（如 20261016.log）。
                // 这里走 NLog 的「动态 FileName」归档逻辑：FileName 是 Layout，${date} 会在写入时求值，
                // 日期一变就切到新文件，**旧文件保持自己的名字不动**。
                //
                // v2.6.4：日期后面再接一个全局变量 ${gdc:item=FrLogSeq}（空串 / ".1" / ".2"），
                // 用于「单个文件超过上限就顺延」—— 日期仍由 NLog 管（跨零点自动切），
                // 序号由 LogService 自己管（跨日由 BeforeWrite 归零）。两者互不干扰。
                //
                // ⚠ 绝不要再叠加 ArchiveEvery / ArchiveNumbering=Date（历史写法）：
                //   NLog 官方明确「动态 FileName 不得与 archiveFileName / archiveEvery 同用」，
                //   而这个混用正是历史上一到跨零点就把文件改名成
                //   `2026-10-14.20261014.log`（日期出现两遍）的原因。
                //   如今 FileName 已经带日期，归档本身已是多余动作 —— 直接去掉。
                //
                // 保留天数同样**不交给 NLog**（MaxArchiveFiles 在没有归档文件时，
                // NLog 会退化成「拿通配符在日志目录里清理」，风险不可控）：
                // 删除过期文件由项目自己的 LogService.CleanupLogFiles()
                // （每日 0 点业务日期切换时触发）负责，那里同时认 yyyyMMdd 与 yyyyMMdd.N 两种名字。
                _fileTarget = new FileTarget("file")
                {
                    FileName = Path.Combine(logDir,
                        "${date:format=yyyyMMdd}${gdc:item=" + SeqVariableName + "}.log"),
                    Layout = "${longdate}|${level:uppercase=true:padding=-5}|${threadid:padding=4}|${message}" +
                             "${onexception:inner= | EX: ${exception:format=tostring}}",
                    Encoding = Encoding.UTF8,
                    KeepFileOpen = true,
                    ConcurrentWrites = true,
                    OpenFileCacheTimeout = 30,
                    AutoFlush = false
                };
                config.AddTarget(_fileTarget);

                // ---- 内存目标：控制台 ----
                _memory = new MemoryLogTarget
                {
                    Name = "memory",
                    MaxLines = maxMemoryLines > 0 ? maxMemoryLines : 5000,
                    Layout = "${longdate}|${level:uppercase=true:padding=-5}|${message}"
                };
                // 控制台最低级别由目标自己判断（ERROR / FATAL 永远显示），
                // 所以这里把规则放到最宽，级别过滤交给 MemoryLogTarget.Write。
                _memory.SetConsoleMinLevel(minimumLevel);
                config.AddTarget(_memory);

                // 文件目标按用户配置的最低级别过滤，
                // 这样「日志级别」在界面上就是一个可预期的开关（默认 Info）。
                config.AddRule(minimumLevel, LogLevel.Fatal, _fileTarget);
                config.AddRule(LogLevel.Trace, LogLevel.Fatal, _memory);

                LogManager.Configuration = config;
                LogManager.ReconfigExistingLoggers();
                _logger = LogManager.GetLogger("FileRouter");

                // 大小检查放到独立的线程池定时器里跑（10 秒一次 stat）：
                // 写入路径上一个字节的 I/O 都不加，也不会占用调度线程。
                StartSizeTimer();
            }
        }

        /// <summary>
        /// 记录日志文件的保留天数。
        ///
        /// v2.6 起**不再把保留天数交给 NLog**：日志文件名本身就带日期（yyyyMMdd.log），
        /// NLog 侧既没有归档动作、也不该由它清理（MaxArchiveFiles 在没有归档文件时会退化成
        /// 「用通配符在日志目录里清理」，删哪个文件不可控）。
        /// 过期文件的删除统一由 <see cref="CleanupLogFiles"/> 负责，保留天数在那里生效。
        /// 本方法保留只为兼容既有调用点（AppServices 初始化、每日 0 点清理），并把值记下来供诊断。
        /// </summary>
        public static void SetRetentionDays(int retentionDays)
        {
            lock (InitLock)
            {
                // 0 = 永久保留；负数视为配置异常，按默认 60 天
                _retentionDays = retentionDays == 0 ? 0 : (retentionDays < 0 ? 60 : retentionDays);
            }
        }

        private static int _retentionDays = 60;

        /// <summary>当前生效的日志文件保留天数（0 = 永久保留）</summary>
        public static int RetentionDays { get { return _retentionDays; } }

        #region 单文件大小上限（v2.6.4）

        /// <summary>
        /// 把任意输入夹到合法范围（10 ~ 500 MB）；0 或负数按默认 100。
        ///
        /// 配置读取与界面保存都走这一个入口，保证「库里手改成 1」不会切成几千个碎片、
        /// 「改成 99999」也不会等于没限。
        /// </summary>
        public static int NormalizeFileSizeMB(int mb)
        {
            if (mb <= 0) return SettingKeys.DefaultLogMaxFileSizeMB;
            if (mb < SettingKeys.MinLogMaxFileSizeMB) return SettingKeys.MinLogMaxFileSizeMB;
            if (mb > SettingKeys.MaxLogMaxFileSizeMB) return SettingKeys.MaxLogMaxFileSizeMB;
            return mb;
        }

        /// <summary>当前生效的单文件大小上限（MB）</summary>
        public static int MaxFileSizeMB
        {
            get { return (int)(Interlocked.Read(ref _maxFileBytes) / (1024 * 1024)); }
        }

        /// <summary>
        /// 运行时修改单文件大小上限（参数设置-日志设置点【保存日志设置】后调用）。
        /// 改完立刻在**后台线程**做一次检查，避免「刚改成 10 MB，还要等 10 秒才切」。
        /// </summary>
        public static void SetMaxFileSizeMB(int mb)
        {
            int normalized = NormalizeFileSizeMB(mb);
            Interlocked.Exchange(ref _maxFileBytes, (long)normalized * 1024 * 1024);
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { CheckAndRotateNow(); } catch { /* 检查失败不能影响主流程 */ }
            });
        }

        /// <summary>
        /// 直接以字节设置上限（供 E2E 用极小阈值做确定性验证，生产走 <see cref="SetMaxFileSizeMB"/>）。
        /// </summary>
        public static void SetMaxFileSizeBytes(long bytes)
        {
            Interlocked.Exchange(ref _maxFileBytes, bytes < 0 ? 0 : bytes);
        }

        /// <summary>
        /// 检查当前日志文件是否达到上限；达到就顺延到下一个序号（yyyyMMdd.1.log → .2 …）。
        ///
        /// ⚠ 这里**只做判断与切换**，真正的写入仍由 NLog 按 FileName 布局渲染完成：
        ///    改了 <see cref="SeqVariableName"/> 之后，下一次写入的路径就变了，
        ///    NLog 检测到路径变化会自己关旧句柄、开新句柄（跨零点换文件靠的是同一套机制）。
        ///
        /// ⚠ 本方法含文件 I/O，只允许在后台线程（定时器 / 保存设置后的线程池任务）调用，
        ///    绝不能在调度线程上调用（项目铁律：调度线程零 I/O）。
        /// </summary>
        public static void CheckAndRotateNow()
        {
            if (_fileTarget == null) return;
            long max = Interlocked.Read(ref _maxFileBytes);
            if (max <= 0) return;

            // 跨日后的第一次检查：先把序号归零，别把昨天的 ".1" 带到今天
            BeforeWrite();

            string path = CurrentLogFilePath();
            long len;
            if (!TryGetFileLength(path, out len)) return;
            if (len < max) return;

            int next;
            string rotated;
            int seenSeq = Volatile.Read(ref _seq);
            lock (InitLock)
            {
                // 锁内只做内存判断、零 I/O（铁律）：
                // 已经有人切过序号就结束本轮，避免两个线程连着跳两号。
                if (Volatile.Read(ref _seq) != seenSeq) return;

                next = seenSeq + 1;
                SetSeqCore(next);
                rotated = CurrentLogFilePath();
            }

            // 日志写在锁外（铁律：不在锁里做 I/O）。这条会落到**新文件**里，作为切割标记。
            Info("日志文件已达上限（{0} MB）：{1}，后续日志写入 {2}",
                max / (1024 * 1024), Path.GetFileName(path), Path.GetFileName(rotated));
        }

        /// <summary>当前应当写入的日志文件全路径（日期取今天，序号取当前值）</summary>
        public static string CurrentLogFilePath()
        {
            return Path.Combine(_logDir,
                DateTime.Today.ToString("yyyyMMdd") + SeqSuffix(_seq) + ".log");
        }

        /// <summary>序号对应的文件名后缀：0 → <c>""</c>，1 → <c>".1"</c></summary>
        private static string SeqSuffix(int seq)
        {
            return seq <= 0 ? string.Empty : "." + seq.ToString();
        }

        /// <summary>改序号并同步到 NLog 全局变量（下一次写入即生效）</summary>
        private static void SetSeqCore(int seq)
        {
            if (seq < 0) seq = 0;
            _seq = seq;
            GlobalDiagnosticsContext.Set(SeqVariableName, SeqSuffix(seq));
        }

        /// <summary>
        /// 每条日志写入前的**极轻量**钩子：只比较日期（纯内存，无 I/O）。
        ///
        /// 为什么必须每条都过一遍：${date} 让 NLog 自己跨日换文件，但序号是我们额外加的，
        /// 跨日那一刻如果不清零，今天的第一条日志就会写进 `20261019.1.log`（而 `20261019.log` 不存在）。
        /// 这里只做一次 ticks 比较，代价可以忽略；真正的扫盘只在「确实跨日了」的那一次发生。
        /// </summary>
        private static void BeforeWrite()
        {
            if (_fileTarget == null) return;
            long today = DateTime.Today.Ticks;
            if (Interlocked.Read(ref _seqDateTicks) == today) return;

            // 扫盘放在锁外（铁律：锁内零 I/O）；只有「确实跨日了」的那一次才会走到这里
            int existing = DetectExistingSeq(_logDir, DateTime.Today);

            lock (InitLock)
            {
                if (_seqDateTicks == today) return;
                _seqDateTicks = today;
                // 新的一天：沿用当天已有的最大序号（通常就是 0）
                SetSeqCore(existing);
            }
        }

        /// <summary>取文件长度；文件不存在或读不到时返回 false（调用方直接放弃本轮判断）</summary>
        private static bool TryGetFileLength(string path, out long length)
        {
            length = 0;
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists) return false;
                length = fi.Length;
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// 扫日志目录，取指定日期下**已有的最大**顺延序号（`yyyyMMdd.N.log` 的 N；没有则 0）。
        /// 重启后据此继续往最后一个文件写，不覆盖也不给已有文件改名。
        /// </summary>
        private static int DetectExistingSeq(string logDir, DateTime day)
        {
            try
            {
                if (!Directory.Exists(logDir)) return 0;
                string prefix = day.ToString("yyyyMMdd") + ".";
                int max = 0;
                foreach (string file in Directory.GetFiles(logDir, "*.log"))
                {
                    string name = Path.GetFileNameWithoutExtension(file);
                    if (name.Length <= prefix.Length) continue;
                    if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;

                    int n;
                    if (int.TryParse(name.Substring(prefix.Length), out n) && n > max) max = n;
                }
                return max;
            }
            catch { return 0; }
        }

        /// <summary>启动大小检查定时器（重复调用只是重置周期，不会叠加多个定时器）</summary>
        private static void StartSizeTimer()
        {
            if (_sizeTimer == null)
            {
                _sizeTimer = new Timer(delegate
                {
                    try { CheckAndRotateNow(); } catch { /* 定时检查失败静默 */ }
                }, null, SizeCheckIntervalMs, SizeCheckIntervalMs);
            }
            else
            {
                _sizeTimer.Change(SizeCheckIntervalMs, SizeCheckIntervalMs);
            }
        }

        #endregion

        /// <summary>运行时修改控制台最大行数</summary>
        public static void SetConsoleMaxLines(int maxLines)
        {
            if (_memory != null && maxLines > 0) _memory.MaxLines = maxLines;
        }

        /// <summary>
        /// 运行时修改日志级别（作用于日志文件；控制台同步调整，但 ERROR / FATAL 始终显示）。
        /// </summary>
        public static void SetMinimumLevel(LogLevel level)
        {
            lock (InitLock)
            {
                if (level == null) level = ParseLevel(DefaultLevelName);
                MinimumLevel = level;
                if (_memory != null) _memory.SetConsoleMinLevel(level);
                if (LogManager.Configuration == null) return;

                foreach (var rule in LogManager.Configuration.LoggingRules)
                {
                    if (rule.Targets.Contains(_fileTarget))
                    {
                        rule.SetLoggingLevels(level, LogLevel.Fatal);
                    }
                }
                LogManager.ReconfigExistingLoggers();
            }
        }

        public static void Shutdown()
        {
            // 先停掉大小检查定时器：程序退出后不该再有线程去 stat 日志文件
            lock (InitLock)
            {
                if (_sizeTimer != null)
                {
                    try { _sizeTimer.Dispose(); } catch { }
                    _sizeTimer = null;
                }
            }
            try { LogManager.Shutdown(); } catch { }
        }

        #region 便捷方法

        // 每个写入口都先过 BeforeWrite()：只做一次日期比较（纯内存），负责「跨日把顺延序号归零」。
        // 大小判断不在写路径上做，由后台定时器调 CheckAndRotateNow() 完成。

        public static void Trace(string message) { BeforeWrite(); _logger.Trace(message); }

        public static void Trace(string format, params object[] args) { BeforeWrite(); _logger.Trace(format, args); }

        public static void Debug(string message) { BeforeWrite(); _logger.Debug(message); }

        public static void Debug(string format, params object[] args) { BeforeWrite(); _logger.Debug(format, args); }

        public static void Info(string message) { BeforeWrite(); _logger.Info(message); }

        public static void Warn(string message) { BeforeWrite(); _logger.Warn(message); }

        public static void Error(string message) { BeforeWrite(); _logger.Error(message); }

        public static void Error(Exception ex, string message) { BeforeWrite(); _logger.Error(ex, message); }

        public static void Fatal(Exception ex, string message) { BeforeWrite(); _logger.Fatal(ex, message); }

        public static void Info(string format, params object[] args)
        {
            BeforeWrite();
            _logger.Info(format, args);
        }

        public static void Warn(string format, params object[] args)
        {
            BeforeWrite();
            _logger.Warn(format, args);
        }

        public static void Error(string format, params object[] args)
        {
            BeforeWrite();
            _logger.Error(format, args);
        }

        public static void Error(Exception ex, string format, params object[] args)
        {
            BeforeWrite();
            _logger.Error(ex, format, args);
        }

        #endregion

        /// <summary>
        /// 清理过期日志文件（保留最近 retentionDays 天的 yyyyMMdd.log，
        /// 同一文件名里带 <c>.N</c> 顺延后缀的一并处理）。
        /// </summary>
        public static int CleanupLogFiles(string logDir, int retentionDays)
        {
            int deleted = 0;
            // 0 = 永久保留，不做任何清理；负数视为配置异常，回退到默认 60 天
            if (retentionDays == 0) return 0;
            if (retentionDays < 0) retentionDays = 60;
            try
            {
                if (!Directory.Exists(logDir)) return 0;
                DateTime cutoff = DateTime.Today.AddDays(-retentionDays + 1);
                foreach (string file in Directory.GetFiles(logDir, "*.log"))
                {
                    try
                    {
                        var fi = new FileInfo(file);
                        DateTime? day = ParseLogFileDate(Path.GetFileNameWithoutExtension(file));
                        // 名字里能解析出日期就按名字判；解析不出来（用户自己拷进来的文件名）
                        // 才退回按修改时间判 —— 两条路都用同一条 cutoff。
                        if (day.HasValue)
                        {
                            if (day.Value.Date < cutoff)
                            {
                                fi.Delete();
                                deleted++;
                            }
                        }
                        else if (fi.LastWriteTime.Date < cutoff)
                        {
                            fi.Delete();
                            deleted++;
                        }
                    }
                    catch { /* 文件被占用则跳过 */ }
                }
            }
            catch (Exception ex)
            {
                _logger.Warn("清理日志文件失败：" + ex.Message);
            }
            return deleted;
        }

        /// <summary>
        /// 从日志文件名（不含扩展名）里解析出它属于哪一天；解析不出来返回 null。
        ///
        /// 认三种写法：
        ///   · <c>yyyyMMdd</c>            —— 当前命名（<c>20261016.log</c>）；
        ///   · <c>yyyyMMdd.N</c>          —— 同一天出现多个文件时的顺延（<c>20261016.1.log</c>）；
        ///   · <c>yyyy-MM-dd[.yyyyMMdd]</c>—— 历史命名（<c>2026-10-16.log</c> /
        ///     跨零点归档产生的 <c>2026-10-15.20261015.log</c>）。
        ///
        /// 取第一个点号之前的部分做日期匹配，其余部分只允许是纯数字后缀，
        /// 这样既能认顺延名，也不会把 <c>20261016.bak</c> 这类名字误判成日志。
        /// </summary>
        internal static DateTime? ParseLogFileDate(string nameWithoutExtension)
        {
            string name = (nameWithoutExtension ?? string.Empty).Trim();
            if (name.Length == 0) return null;

            int dot = name.IndexOf('.');
            string head = dot < 0 ? name : name.Substring(0, dot);
            string tail = dot < 0 ? string.Empty : name.Substring(dot + 1);

            // 尾巴只允许是数字（顺延序号）或空；历史归档的尾巴是 8 位日期数字，同样吃得住
            if (tail.Length > 0)
            {
                for (int i = 0; i < tail.Length; i++)
                {
                    if (!char.IsDigit(tail[i])) return null;
                }
            }

            DateTime day;
            if (DateTime.TryParseExact(head, "yyyyMMdd", null,
                    System.Globalization.DateTimeStyles.None, out day)) return day;
            if (DateTime.TryParseExact(head, "yyyy-MM-dd", null,
                    System.Globalization.DateTimeStyles.None, out day)) return day;
            return null;
        }
    }
}
