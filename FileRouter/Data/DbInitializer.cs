using System;
using System.Data.SQLite;

namespace FileRouter.Data
{
    /// <summary>
    /// 数据库初始化：分库建表、建索引、旧单库拆分迁移、版本升级。
    /// v1.5 起数据拆分为三个物理库：
    ///   FileRouter.db —— 规则、任务、参数等全部配置
    ///   RouterLog.db  —— 路由执行日志（v2.3 起由 RouterRecord.db 改名而来）
    ///   Calendar.db   —— 工作日历设置
    /// </summary>
    public static class DbInitializer
    {
        /// <summary>
        /// 配置库结构版本。
        /// v1.5 拆库；v2.0：
        ///   · RouteRule / MonitorTask 各增加 Remark（备注）列；
        ///   · 实时模式的 IntervalSeconds 语义由「未使用」变成「合并处理间隔」，
        ///     旧数据里残留的默认值 60 秒一次性归一为 5 秒（见 MigrateRealtimeInterval）。
        /// v2.3：
        ///   · RouteTarget 增加 KeepArchive（是否保留压缩包，默认 1 = 是）与
        ///     FilterMode（筛选文件方式，0 = 排除文件 / 1 = 保留文件）两列。
    /// v2.6：
    ///   · MonitorTask 增加 GroupName（分组，可空），供主页「任务列表按分组展示」用。
    /// v2.7：
    ///   · RouteLog 增加 FileCount / FailCount（本次执行的成功文件数 / 失败操作数），
    ///     供「按任务汇总」统计与托盘失败提示使用；
    ///   · RouteLog 补两条组合索引 (BusinessDate, TaskName) / (BusinessDate, RuleName)，
    ///     让「按业务日期 + 任务/规则名称」的查询能走索引（名称下拉选中的是等值条件）。
    /// v2.8：
    ///   · 新增 RemoteServer 表（SMB / FTP / SFTP 的地址与加密后的密码），见【远程服务器】；
    ///   · RouteRule 增加 SourceKind（0 = 本地 / 1 = 远程）与 RemoteServerId 两列，
    ///     老规则默认 0 / 0，即「全部按本地路径」，升级后行为不变。
    /// v2.9.7（库 10）：
    ///   · RouteLog 增加 ElapsedMs（本次规则执行耗时，毫秒），
    ///     供「日志查询」列表、执行内容明细与导出 CSV 展示；老记录默认 0，展示为「-」。
    /// </summary>
    public const int CurrentSchemaVersion = 10;

        public static void EnsureCreated()
        {
            CreateMainTables();
            CreateRecordTables();
            CreateCalendarTables();
            MigrateLegacySingleDatabase();
            UpgradeSchema();
            SeedDefaults();
        }

        /// <summary>主库：规则、任务与配置</summary>
        private static void CreateMainTables()
        {
            string[] ddls =
            {
                @"CREATE TABLE IF NOT EXISTS RouteRule (
                    Id          INTEGER PRIMARY KEY AUTOINCREMENT,
                    Category1   TEXT    NOT NULL DEFAULT '',
                    Category2   TEXT    NOT NULL DEFAULT '',
                    RuleName    TEXT    NOT NULL COLLATE NOCASE UNIQUE,
                    Remark      TEXT    NOT NULL DEFAULT '',
                    RuleType    INTEGER NOT NULL DEFAULT 0,
                    SourcePath  TEXT    NOT NULL DEFAULT '',
                    SourceKind      INTEGER NOT NULL DEFAULT 0,
                    RemoteServerId  INTEGER NOT NULL DEFAULT 0,
                    Status      INTEGER NOT NULL DEFAULT 1,
                    CreateTime  TEXT    NOT NULL DEFAULT '',
                    UpdateTime  TEXT    NOT NULL DEFAULT ''
                );",

                @"CREATE TABLE IF NOT EXISTS RuleFileItem (
                    Id         INTEGER PRIMARY KEY AUTOINCREMENT,
                    RuleId     INTEGER NOT NULL,
                    FileName   TEXT    NOT NULL DEFAULT '',
                    KeepSource INTEGER NOT NULL DEFAULT 1
                );",

                @"CREATE TABLE IF NOT EXISTS RouteTarget (
                    Id          INTEGER PRIMARY KEY AUTOINCREMENT,
                    RuleId      INTEGER NOT NULL,
                    TargetName  TEXT    NOT NULL DEFAULT '',
                    TargetPath  TEXT    NOT NULL DEFAULT '',
                    IsExtract   INTEGER NOT NULL DEFAULT 0,
                    KeepArchive INTEGER NOT NULL DEFAULT 1,
                    FilterMode  INTEGER NOT NULL DEFAULT 0,
                    SortIndex   INTEGER NOT NULL DEFAULT 0
                );",

                @"CREATE TABLE IF NOT EXISTS TargetExcludeItem (
                    Id       INTEGER PRIMARY KEY AUTOINCREMENT,
                    TargetId INTEGER NOT NULL,
                    FileName TEXT    NOT NULL DEFAULT ''
                );",

                @"CREATE TABLE IF NOT EXISTS MonitorTask (
                    Id                    INTEGER PRIMARY KEY AUTOINCREMENT,
                    TaskName              TEXT    NOT NULL COLLATE NOCASE UNIQUE,
                    Remark                TEXT    NOT NULL DEFAULT '',
                    GroupName             TEXT    NOT NULL DEFAULT '',
                    PeriodType            INTEGER NOT NULL DEFAULT 0,
                    DayMode               INTEGER NOT NULL DEFAULT 0,
                    WeekOptionCodes       TEXT    NOT NULL DEFAULT '',
                    MonthOptionCodes      TEXT    NOT NULL DEFAULT '',
                    StartTime             TEXT    NOT NULL DEFAULT '00:00:00',
                    EndTime               TEXT    NOT NULL DEFAULT '00:00:00',
                    MonitorMode           INTEGER NOT NULL DEFAULT 0,
                    IntervalSeconds       INTEGER NOT NULL DEFAULT 60,
                    Status                INTEGER NOT NULL DEFAULT 1,
                    AutoRunOnStart        INTEGER NOT NULL DEFAULT 1,
                    AutoRunOnEnd          INTEGER NOT NULL DEFAULT 1,
                    BusinessDateOffset    INTEGER NOT NULL DEFAULT 0,
                    BusinessDateOffsetMode INTEGER NOT NULL DEFAULT 0,
                    CalendarKind          INTEGER NOT NULL DEFAULT 0
                );",

                @"CREATE TABLE IF NOT EXISTS TaskRuleRef (
                    Id     INTEGER PRIMARY KEY AUTOINCREMENT,
                    TaskId INTEGER NOT NULL,
                    RuleId INTEGER NOT NULL,
                    UNIQUE(TaskId, RuleId)
                );",

                @"CREATE TABLE IF NOT EXISTS AppSetting (
                    Key   TEXT PRIMARY KEY COLLATE NOCASE,
                    Value TEXT NOT NULL DEFAULT ''
                );",

                // v2.8：远程服务器（SMB / FTP / SFTP）。Password 存 DPAPI 密文（dpapi: 前缀），
                // 明文只在内存里出现，绝不落库、绝不写日志。
                // v2.8.2：增加 FtpsMode（0 = 显式 / 1 = 隐式），老库由 UpgradeSchema 补列。
                @"CREATE TABLE IF NOT EXISTS RemoteServer (
                    Id         INTEGER PRIMARY KEY AUTOINCREMENT,
                    Name       TEXT    NOT NULL COLLATE NOCASE UNIQUE,
                    ServerType INTEGER NOT NULL DEFAULT 0,
                    Host       TEXT    NOT NULL DEFAULT '',
                    Port       INTEGER NOT NULL DEFAULT 0,
                    RootPath   TEXT    NOT NULL DEFAULT '',
                    Account    TEXT    NOT NULL DEFAULT '',
                    Password   TEXT    NOT NULL DEFAULT '',
                    Remark     TEXT    NOT NULL DEFAULT '',
                    FtpsMode   INTEGER NOT NULL DEFAULT 0,
                    CreateTime TEXT    NOT NULL DEFAULT '',
                    UpdateTime TEXT    NOT NULL DEFAULT ''
                );",

                // 索引
                @"CREATE INDEX IF NOT EXISTS IX_RuleFileItem_RuleId ON RuleFileItem(RuleId);",
                @"CREATE INDEX IF NOT EXISTS IX_RouteTarget_RuleId ON RouteTarget(RuleId);",
                @"CREATE INDEX IF NOT EXISTS IX_TargetExcludeItem_TargetId ON TargetExcludeItem(TargetId);",
                @"CREATE INDEX IF NOT EXISTS IX_TaskRuleRef_TaskId ON TaskRuleRef(TaskId);",
                @"CREATE INDEX IF NOT EXISTS IX_TaskRuleRef_RuleId ON TaskRuleRef(RuleId);"
            };

            foreach (string ddl in ddls)
            {
                SqliteHelper.ExecuteNonQuery(DbKind.Main, ddl);
            }
        }

        /// <summary>日志库：路由执行日志</summary>
        private static void CreateRecordTables()
        {
            string[] ddls =
            {
                @"CREATE TABLE IF NOT EXISTS RouteLog (
                    Id              INTEGER PRIMARY KEY AUTOINCREMENT,
                    BusinessDate    TEXT NOT NULL DEFAULT '',
                    TaskName        TEXT NOT NULL DEFAULT '',
                    RuleName        TEXT NOT NULL DEFAULT '',
                    Content         TEXT NOT NULL DEFAULT '',
                    ExecTime        TEXT NOT NULL DEFAULT '',
                    ExecutionSource INTEGER NOT NULL DEFAULT 1,
                    FileCount       INTEGER NOT NULL DEFAULT 0,
                    FailCount       INTEGER NOT NULL DEFAULT 0,
                    ElapsedMs       INTEGER NOT NULL DEFAULT 0
                );",

                @"CREATE INDEX IF NOT EXISTS IX_RouteLog_BusinessDate ON RouteLog(BusinessDate);",
                @"CREATE INDEX IF NOT EXISTS IX_RouteLog_ExecTime ON RouteLog(ExecTime);",
                @"CREATE INDEX IF NOT EXISTS IX_RouteLog_ExecutionSource ON RouteLog(ExecutionSource);",
                // v2.7：查询条件固定是「业务日期区间 + 任务/规则名称」，
                // 名称框选中的值走等值，这两条组合索引才能真正被用上。
                @"CREATE INDEX IF NOT EXISTS IX_RouteLog_BDate_Task ON RouteLog(BusinessDate, TaskName);",
                @"CREATE INDEX IF NOT EXISTS IX_RouteLog_BDate_Rule ON RouteLog(BusinessDate, RuleName);"
            };

            foreach (string ddl in ddls)
            {
                SqliteHelper.ExecuteNonQuery(DbKind.Record, ddl);
            }
        }

        /// <summary>
        /// 日历库：工作日历设置（v2.9 起按日历种类分两套）。
        ///
        /// 唯一键是 **(CalendarKind, Date)** 而不是 Date —— 同一天在交易所日历与
        /// 银行间日历里各有一行，两套可以给出相反的是否工作日。
        /// ⚠ 老库（v8 及以前）是 `Date UNIQUE`，无法就地改约束，见
        /// <see cref="MigrateDualCalendar"/> 的重建流程。
        /// </summary>
        private static void CreateCalendarTables()
        {
            // ⚠ 这里**只建表、不建索引**：老库（v8 及以前）的表没有 CalendarKind 列，
            //   在本方法里建 (CalendarKind, Date) 的唯一索引会直接报
            //   `SQL no such column: CalendarKind` 让程序启动即崩（v2.9 首次编译后实测踩到）。
            //   索引统一放在 UpgradeSchema 里、MigrateDualCalendar 之后建。
            SqliteHelper.ExecuteNonQuery(DbKind.Calendar,
                @"CREATE TABLE IF NOT EXISTS WorkCalendar (
                    Id           INTEGER PRIMARY KEY AUTOINCREMENT,
                    CalendarKind INTEGER NOT NULL DEFAULT 0,
                    Date         TEXT NOT NULL COLLATE NOCASE,
                    IsWorkday    INTEGER NOT NULL DEFAULT 1
                );");
        }

        /// <summary>
        /// 旧版（v1.4 及以前）三张表全部放在 FileRouter.db 中，
        /// 这里把 RouteLog / WorkCalendar 一次性搬到各自的新库，并从主库删除旧表。
        /// 主库中已不再创建这两张表，因此「主库中存在」即为遗留数据。
        /// </summary>
        private static void MigrateLegacySingleDatabase()
        {
            SqliteHelper.MoveTable(DbKind.Main, "RouteLog", DbKind.Record,
                new[] { "Id", "BusinessDate", "TaskName", "RuleName", "Content", "ExecTime" });

            SqliteHelper.MoveTable(DbKind.Main, "WorkCalendar", DbKind.Calendar,
                new[] { "Id", "Date", "IsWorkday" });
        }

        private static void UpgradeSchema()
        {
            // 增量升级：为旧版本已存在的表补充新增字段（幂等，可重复执行）
            SqliteHelper.AddColumnIfMissing(DbKind.Main, "MonitorTask", "AutoRunOnStart", "INTEGER NOT NULL DEFAULT 1");
            SqliteHelper.AddColumnIfMissing(DbKind.Main, "MonitorTask", "AutoRunOnEnd", "INTEGER NOT NULL DEFAULT 1");
            SqliteHelper.AddColumnIfMissing(DbKind.Main, "MonitorTask", "BusinessDateOffset", "INTEGER NOT NULL DEFAULT 0");
            SqliteHelper.AddColumnIfMissing(DbKind.Main, "MonitorTask", "BusinessDateOffsetMode", "INTEGER NOT NULL DEFAULT 0");
            SqliteHelper.AddColumnIfMissing(DbKind.Record, "RouteLog", "ExecutionSource", "INTEGER NOT NULL DEFAULT 1");
            // v2.0：规则与任务都增加「备注」
            SqliteHelper.AddColumnIfMissing(DbKind.Main, "RouteRule", "Remark", "TEXT NOT NULL DEFAULT ''");
            SqliteHelper.AddColumnIfMissing(DbKind.Main, "MonitorTask", "Remark", "TEXT NOT NULL DEFAULT ''");
            // v2.3：路由目标增加「是否保留压缩包」（默认保留）与「筛选文件方式」（默认排除文件）
            SqliteHelper.AddColumnIfMissing(DbKind.Main, "RouteTarget", "KeepArchive", "INTEGER NOT NULL DEFAULT 1");
            SqliteHelper.AddColumnIfMissing(DbKind.Main, "RouteTarget", "FilterMode", "INTEGER NOT NULL DEFAULT 0");
            // v2.6：任务增加「分组」（可空，默认空串 = 未分组）
            SqliteHelper.AddColumnIfMissing(DbKind.Main, "MonitorTask", "GroupName", "TEXT NOT NULL DEFAULT ''");
            // v2.7：日志增加「成功文件数 / 失败操作数」（老库缺列默认 0，历史数据不参与统计）
            SqliteHelper.AddColumnIfMissing(DbKind.Record, "RouteLog", "FileCount", "INTEGER NOT NULL DEFAULT 0");
            SqliteHelper.AddColumnIfMissing(DbKind.Record, "RouteLog", "FailCount", "INTEGER NOT NULL DEFAULT 0");
            // v2.9.7（库 10）：日志增加「耗时」（本次规则执行的毫秒数；老记录默认 0，展示为「-」）
            SqliteHelper.AddColumnIfMissing(DbKind.Record, "RouteLog", "ElapsedMs", "INTEGER NOT NULL DEFAULT 0");
            // v2.8：规则增加「源位置」与「远程服务器」。老规则全部落成 0/0 = 本地路径，升级后行为不变。
            SqliteHelper.AddColumnIfMissing(DbKind.Main, "RouteRule", "SourceKind", "INTEGER NOT NULL DEFAULT 0");
            SqliteHelper.AddColumnIfMissing(DbKind.Main, "RouteRule", "RemoteServerId", "INTEGER NOT NULL DEFAULT 0");
            // 这条索引必须**建在补列之后**：旧库这里才有 RemoteServerId 列
            //（放在 CreateMainTables 里会在旧库上报 "no such column"）
            SqliteHelper.ExecuteNonQuery(DbKind.Main,
                "CREATE INDEX IF NOT EXISTS IX_RouteRule_RemoteServerId ON RouteRule(RemoteServerId);");
            // v2.8.2：远程服务器增加「FTPS 加密方式」。老库补列默认 0 = 显式，
            // 当时的 FTPS 也只是个不存在的类型，所以对已有数据没有任何影响。
            SqliteHelper.AddColumnIfMissing(DbKind.Main, "RemoteServer", "FtpsMode", "INTEGER NOT NULL DEFAULT 0");
            // v2.9：任务增加「日历」（0 = 交易所）。老任务全部落成交易所，
            // 配合「日历升级时把老数据复制给两套」，升级后所有既有任务的判断结果与升级前一致。
            SqliteHelper.AddColumnIfMissing(DbKind.Main, "MonitorTask", "CalendarKind", "INTEGER NOT NULL DEFAULT 0");

            int v = ReadSchemaVersion();

            // v2.6.3：**降级保护**。原实现是 `if (v != CurrentSchemaVersion)` 就改写版本号，
            // 不判方向 —— 用更高版本跑过同一个数据目录后再用旧版本启动（回滚安装、换机拷贝、
            // 多人共用 Data 目录），库版本会被**改小**成本程序的结构版本，等于对外谎称
            // 「这是 v5 结构」：旧程序对新列/新表一无所知、写入可能错列，再切回新版本时
            // 它的迁移分支又会被重新触发。这里直接拒绝启动，并给出可执行的处理建议。
            if (v > CurrentSchemaVersion)
            {
                throw new InvalidOperationException(string.Format(
                    "数据目录已被更高版本的 FileRouter 使用（库结构版本 {0}，本程序支持到 {1}）。" +
                    "继续启动会把库版本改小、可能导致数据错列，因此已停止启动。" +
                    "请改用与之匹配的程序版本，或把数据目录（Data）换成该版本对应的备份。",
                    v, CurrentSchemaVersion));
            }

            // v2.0 一次性数据归一：实时模式此前不使用 IntervalSeconds，库里普遍残留默认值 60。
            // 现在它被用作「合并处理间隔」，若仍是 60 秒会让实时监控明显变迟钝，
            // 因此仅在**从未被使用过**（恰好等于旧默认值 60）时归一为 5 秒，不动用户手工改过的值。
            //
            // v2.6.3：归一失败**不得推进版本号** —— 否则 `v < 3` 下次不再成立，
            // 这段归一永远不会重试（实时任务永远是 60 秒合并窗口，重启多少次都不自愈）。
            bool normalOk = true;
            if (v < 3) normalOk = MigrateRealtimeInterval();

            // v2.9：单套日历 → 两套日历（重建表，见方法注释）。
            // 失败同样**不推进版本号**，下次启动重试，避免留下「版本已升、表还是旧的」的半截状态。
            bool calendarOk = MigrateDualCalendar();
            if (calendarOk)
            {
                // 索引必须在**补列/重建表之后**建：老库这一步之前根本没有 CalendarKind 列
                SqliteHelper.ExecuteNonQuery(DbKind.Calendar,
                    "CREATE UNIQUE INDEX IF NOT EXISTS UX_WorkCalendar_Kind_Date ON WorkCalendar(CalendarKind, Date);");
            }

            if (!normalOk || !calendarOk)
            {
                FileRouter.Core.Logging.LogService.Warn(
                    "数据库升级期的数据归一失败，已保留库结构版本 {0}，下次启动会重试", v);
                return;
            }

            if (v != CurrentSchemaVersion)
            {
                SqliteHelper.ExecuteNonQuery(
                    "INSERT OR REPLACE INTO AppSetting(Key, Value) VALUES('SchemaVersion', @v);",
                    SqliteHelper.P("@v", CurrentSchemaVersion.ToString()));
            }
        }

        /// <summary>
        /// v2.9：把「单套日历」升级成「两套日历」。
        ///
        /// 老库的 WorkCalendar 是 `Date UNIQUE`，SQLite **不能就地改约束**，
        /// 所以走「改名 → 建新表 → 复制 → 删旧表」；SQLite 的 DDL 是可回滚的，
        /// 整段放在一个事务里，失败会整体回退、下次启动重试。
        ///
        /// 复制口径：**老数据原样给两套各写一份**。
        ///   · 任务默认日历 = 交易所 ⇒ 升级后既有任务的判断结果与升级前**完全一致**；
        ///   · 银行间那套继承同一份数据，再由用户按法定工作日调整（差异通常只有几天）。
        /// 反过来的做法（只给一套、另一套留空）会让另一套凭空退化成「仅周末规则」，更危险。
        /// </summary>
        /// <returns>已是新结构或迁移成功 = true；失败 = false（调用方不推进库版本号）</returns>
        private static bool MigrateDualCalendar()
        {
            if (SqliteHelper.ColumnExists(DbKind.Calendar, "WorkCalendar", "CalendarKind")) return true;

            try
            {
                SqliteHelper.ExecuteInTransaction(DbKind.Calendar,
                    delegate (SQLiteConnection conn, SQLiteTransaction tran)
                    {
                        Exec(conn, tran, "ALTER TABLE WorkCalendar RENAME TO WorkCalendar_v8;");
                        Exec(conn, tran,
                            @"CREATE TABLE WorkCalendar (
                                Id           INTEGER PRIMARY KEY AUTOINCREMENT,
                                CalendarKind INTEGER NOT NULL DEFAULT 0,
                                Date         TEXT NOT NULL COLLATE NOCASE,
                                IsWorkday    INTEGER NOT NULL DEFAULT 1
                            );");
                        Exec(conn, tran,
                            @"INSERT INTO WorkCalendar(CalendarKind, Date, IsWorkday)
                              SELECT 0, Date, IsWorkday FROM WorkCalendar_v8;");
                        Exec(conn, tran,
                            @"INSERT INTO WorkCalendar(CalendarKind, Date, IsWorkday)
                              SELECT 1, Date, IsWorkday FROM WorkCalendar_v8;");
                        Exec(conn, tran, "DROP TABLE WorkCalendar_v8;");
                        Exec(conn, tran,
                            "CREATE UNIQUE INDEX IF NOT EXISTS UX_WorkCalendar_Kind_Date ON WorkCalendar(CalendarKind, Date);");
                    });

                FileRouter.Core.Logging.LogService.Info(
                    "库结构升级到 v9：工作日历已拆成「交易所 / 银行间」两套，原有设置已同时复制给两套");
                return true;
            }
            catch (Exception ex)
            {
                FileRouter.Core.Logging.LogService.Error(ex,
                    "工作日历升级到「两套日历」失败，已保留库结构版本，下次启动会重试");
                return false;
            }
        }

        private static void Exec(SQLiteConnection conn, SQLiteTransaction tran, string sql)
        {
            using (var cmd = new SQLiteCommand(sql, conn, tran))
            {
                cmd.ExecuteNonQuery();
            }
        }

        private static int ReadSchemaVersion()
        {
            object version = SqliteHelper.ExecuteScalar("SELECT Value FROM AppSetting WHERE Key = 'SchemaVersion';");
            int v = 0;
            if (version != null && version != DBNull.Value) int.TryParse(version.ToString(), out v);
            return v;
        }

        /// <summary>
        /// 把「监控方式 = 实时 且 时间间隔恰好等于旧默认值 60 秒」的任务归一为
        /// <see cref="FileRouter.Models.MonitorTask.RealtimeMergeSecondsDefault"/>（5 秒）。
        /// </summary>
        /// <returns>成功返回 true；失败返回 false（调用方**不得**推进库版本号，留待下次重试）</returns>
        private static bool MigrateRealtimeInterval()
        {
            try
            {
                SqliteHelper.ExecuteNonQuery(
                    "UPDATE MonitorTask SET IntervalSeconds = @new WHERE MonitorMode = 0 AND IntervalSeconds = @old",
                    SqliteHelper.P("@new", FileRouter.Models.MonitorTask.RealtimeMergeSecondsDefault),
                    SqliteHelper.P("@old", FileRouter.Models.MonitorTask.IntervalScanSecondsDefault));
                return true;
            }
            catch (Exception ex)
            {
                // v2.6.3：原来是空 catch —— 升级期归一失败（库只读 / 被占用 / 磁盘满）被完全吞掉，
                // 但版本号照常推进，于是这段归一永远不会重跑，实时任务的合并窗口一直是 60 秒，
                // 日志里一个字都没有。现在记 Warn 并让调用方保留旧版本号。
                FileRouter.Core.Logging.LogService.Warn(
                    "升级期数据归一失败（MonitorTask.IntervalSeconds）：{0}", ex.Message);
                return false;
            }
        }

        private static void SeedDefaults()
        {
            SetDefault(FileRouter.Models.SettingKeys.LogFileRetentionDays, "60");
            SetDefault(FileRouter.Models.SettingKeys.LogDbRetentionDays, "60");
            // v2.6.4：单个日志文件大小上限（MB）。老库没有这个键时，
            // SettingRepository.LogMaxFileSizeMB 的默认值同样是 100，行为一致。
            SetDefault(FileRouter.Models.SettingKeys.LogMaxFileSizeMB,
                FileRouter.Models.SettingKeys.DefaultLogMaxFileSizeMB.ToString());
            SetDefault(FileRouter.Models.SettingKeys.ConsoleMaxLines, "5000");
            SetDefault(FileRouter.Models.SettingKeys.ConsoleTheme, "dark");
            // 删除策略默认：直接删除 + 启用节流（降低被安全软件判定为勒索的概率）
            SetDefault(FileRouter.Models.SettingKeys.DeleteUseRecycleBin, "0");
            SetDefault(FileRouter.Models.SettingKeys.DeleteThrottleEnabled, "1");
            SetDefault(FileRouter.Models.SettingKeys.DeleteThrottleBatch, "20");
            SetDefault(FileRouter.Models.SettingKeys.DeleteThrottleDelayMs, "150");
            // 列表每页条数默认值
            SetDefault(FileRouter.Models.SettingKeys.RuleListPageSize, "100");
            SetDefault(FileRouter.Models.SettingKeys.TaskListPageSize, "100");
            SetDefault(FileRouter.Models.SettingKeys.LogQueryPageSize, "100");
            SetDefault(FileRouter.Models.SettingKeys.RemoteServerListPageSize, "100");
            // 主页通用开关默认值：控制台展示；监控按钮与主页手动执行默认关闭
            SetDefault(FileRouter.Models.SettingKeys.HomeShowConsole, "1");
            SetDefault(FileRouter.Models.SettingKeys.HomeShowMonitorButton, "0");
            SetDefault(FileRouter.Models.SettingKeys.HomeAllowManualExecute, "0");
            // v2.6：主页任务列表默认**不**按分组展示（保持平铺，与既有习惯一致）
            SetDefault(FileRouter.Models.SettingKeys.HomeGroupTasks, "0");
            // v2.7：数据备份默认保留最近 7 份
            SetDefault(FileRouter.Models.SettingKeys.BackupKeepCount,
                FileRouter.Models.SettingKeys.DefaultBackupKeepCount.ToString());
            // v2.7：连续失败多少次后托盘提示（默认 1 = 每次失败都提示）
            SetDefault(FileRouter.Models.SettingKeys.NotifyFailThreshold,
                FileRouter.Models.SettingKeys.DefaultNotifyFailThreshold.ToString());
        }

        private static void SetDefault(string key, string value)
        {
            object o = SqliteHelper.ExecuteScalar("SELECT Value FROM AppSetting WHERE Key = @k;", SqliteHelper.P("@k", key));
            if (o == null || o == DBNull.Value)
            {
                SqliteHelper.ExecuteNonQuery("INSERT INTO AppSetting(Key, Value) VALUES(@k, @v);",
                    SqliteHelper.P("@k", key), SqliteHelper.P("@v", value));
            }
        }
    }
}
