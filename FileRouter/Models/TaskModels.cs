using System;
using System.Collections.Generic;
using FileRouter.Common;

namespace FileRouter.Models
{
    /// <summary>监控任务</summary>
    public class MonitorTask
    {
        /// <summary>实时模式下「合并处理间隔」的默认秒数（同一时间窗内的多次变动视为一次）</summary>
        public const int RealtimeMergeSecondsDefault = 5;
        /// <summary>定时模式下「定时扫描间隔」的默认秒数</summary>
        public const int IntervalScanSecondsDefault = 60;
        /// <summary>
        /// 实时模式下「合并处理间隔」的**建议**上限（合并窗口太长会让实时监控变得迟钝）。
        /// 仅用于文档与取值建议 —— 输入控件**不再**按它卡上限（v2.1 需求 6）：
        /// 控件上限一旦低于配置里已经存着的值，重新打开编辑窗给 Value 赋值就会抛
        /// ArgumentOutOfRangeException，取值范围交由保存时的逻辑校验把关。
        /// </summary>
        public const int RealtimeMergeSecondsMax = 600;

        public long Id { get; set; }
        /// <summary>任务名称，必填且唯一</summary>
        public string TaskName { get; set; }

        /// <summary>备注（可空，仅供人工标注，不参与任何逻辑判断）</summary>
        public string Remark { get; set; }

        /// <summary>
        /// 分组（可空，v2.6）。仅供主页「任务列表按分组展示」归类用，
        /// 不参与监控时段、执行顺序等任何逻辑判断；为空的任务在分组视图里归入「未分组」。
        /// </summary>
        public string GroupName { get; set; }

        /// <summary>
        /// 分组为空时界面上显示的归类名（v2.6.2）。
        /// **单一出处**：主页的分组视图与任务列表的「分组」列共用同一个常量，
        /// 避免两处各写一份字面量、改一处漏一处。
        /// </summary>
        public const string UngroupedGroupName = "未分组";

        /// <summary>界面展示用的分组名：去空白；为空时返回 <see cref="UngroupedGroupName"/>。</summary>
        public string GroupDisplayName
        {
            get
            {
                string g = (GroupName ?? string.Empty).Trim();
                return g.Length == 0 ? UngroupedGroupName : g;
            }
        }

        public PeriodType PeriodType { get; set; }

        /// <summary>每天模式：自然日 / 工作日（PeriodType=Day 时有效）</summary>
        public DayMode DayMode { get; set; }

        /// <summary>每周选项编码集合（PeriodType=Week 时有效）</summary>
        public List<int> WeekOptionCodes { get; set; }

        /// <summary>每月选项编码集合（PeriodType=Month 时有效）</summary>
        public List<int> MonthOptionCodes { get; set; }

        /// <summary>开始时间</summary>
        public TimeSpan StartTime { get; set; }

        /// <summary>结束时间</summary>
        public TimeSpan EndTime { get; set; }

        public MonitorMode MonitorMode { get; set; }

        /// <summary>扫描间隔秒数（MonitorMode=Interval 时有效；0 表示单次执行）</summary>
        public int IntervalSeconds { get; set; }

        public EnableStatus Status { get; set; }

        /// <summary>监控开启时自动执行（默认勾选）：到达开始时间、或开启监控时已超过开始时间且未超过结束时间时触发一次</summary>
        public bool AutoRunOnStart { get; set; }

        /// <summary>监控结束时自动执行（默认勾选）：到达结束时间时触发一次</summary>
        public bool AutoRunOnEnd { get; set; }

        /// <summary>业务日期偏移量（-7 ~ 7）</summary>
        public int BusinessDateOffset { get; set; }

        /// <summary>业务日期偏移方式：自然日 / 工作日</summary>
        public BusinessDateOffsetMode BusinessDateOffsetMode { get; set; }

        /// <summary>
        /// 该任务按哪套工作日历解析「工作日」（v2.9，必填，默认交易所）。
        /// 影响三处：每天模式选「工作日」、业务日期偏移选「工作日」、
        /// 每周/每月的「首个/最后一个工作日」—— 全部走同一个 <c>CalendarKind</c>。
        /// </summary>
        public CalendarKind CalendarKind { get; set; }

        /// <summary>日历的界面文案（交易所 / 银行间）</summary>
        public string CalendarText
        {
            get { return EnumText.CalendarKindText(CalendarKind); }
        }

        /// <summary>引用的规则 Id 列表</summary>
        public List<long> RuleIds { get; set; }

        public MonitorTask()
        {
            TaskName = string.Empty;
            Remark = string.Empty;
            GroupName = string.Empty;
            PeriodType = PeriodType.Day;
            DayMode = DayMode.Natural;
            WeekOptionCodes = new List<int>();
            MonthOptionCodes = new List<int>();
            StartTime = new TimeSpan(0, 0, 0);
            EndTime = new TimeSpan(0, 0, 0);
            MonitorMode = MonitorMode.Realtime;
            IntervalSeconds = IntervalScanSecondsDefault;
            Status = EnableStatus.Enabled;
            AutoRunOnStart = true;
            AutoRunOnEnd = true;
            BusinessDateOffset = 0;
            BusinessDateOffsetMode = BusinessDateOffsetMode.NaturalDay;
            CalendarKind = CalendarKind.Exchange;
            RuleIds = new List<long>();
        }

        /// <summary>是否「单次执行」（定时方式且开始时间 == 结束时间）</summary>
        public bool IsSingleShot
        {
            get { return MonitorMode == MonitorMode.Interval && EndTime == StartTime; }
        }

        /// <summary>
        /// 实时模式的「合并处理间隔」秒数：该时间窗内的多次文件变动只触发一次。
        /// 未配置（&lt;=0）时回退默认 5 秒。
        /// </summary>
        public int MergeWindowSeconds
        {
            get { return IntervalSeconds > 0 ? IntervalSeconds : RealtimeMergeSecondsDefault; }
        }

        /// <summary>业务日期偏移的可读描述，如「-1 个工作日」</summary>
        public string BusinessDateOffsetDescription
        {
            get
            {
                return string.Format("{0} 个{1}", BusinessDateOffset,
                    EnumText.BusinessDateOffsetModeText(BusinessDateOffsetMode));
            }
        }

        /// <summary>监控时段的可读描述</summary>
        public string PeriodDescription
        {
            get
            {
                switch (PeriodType)
                {
                    case PeriodType.Day:
                        return "每天/" + EnumText.DayModeText(DayMode);
                    case PeriodType.Week:
                        var w = new List<string>();
                        foreach (int c in WeekOptionCodes) w.Add(WeekOptions.GetText(c));
                        return "每周/" + (w.Count == 0 ? "未选择" : string.Join("、", w));
                    case PeriodType.Month:
                        var m = new List<string>();
                        foreach (int c in MonthOptionCodes) m.Add(MonthOptions.GetText(c));
                        return "每月/" + (m.Count == 0 ? "未选择" : string.Join("、", m));
                    default:
                        return string.Empty;
                }
            }
        }

        /// <summary>时间范围描述</summary>
        public string TimeRangeDescription
        {
            get
            {
                return string.Format("{0:hh\\:mm\\:ss} - {1:hh\\:mm\\:ss}", StartTime, EndTime);
            }
        }

        public string MonitorModeDescription
        {
            get
            {
                if (MonitorMode == MonitorMode.Realtime) return "实时";
                // 单次执行（开始时间 == 结束时间）：间隔无意义，不再显示「定时/60秒」这种误导性文案
                if (EndTime == StartTime) return "定时/单次执行";
                return string.Format("定时/{0}秒", IntervalSeconds > 0 ? IntervalSeconds : IntervalScanSecondsDefault);
            }
        }
    }

    /// <summary>路由日志记录</summary>
    public class RouteLogEntry
    {
        public long Id { get; set; }
        /// <summary>业务日期 yyyy-MM-dd</summary>
        public string BusinessDate { get; set; }
        public string TaskName { get; set; }
        public string RuleName { get; set; }
        /// <summary>执行内容（源路径、目标路径、删除记录等）</summary>
        public string Content { get; set; }
        /// <summary>执行时间（精确到毫秒）</summary>
        public DateTime ExecTime { get; set; }

        /// <summary>执行来源：手动执行 / 自动执行</summary>
        public ExecutionSource ExecutionSource { get; set; }

        /// <summary>
        /// 本次执行**成功写入目标目录**的文件数（复制 + 移动，v2.7）。
        /// 只用于「按任务汇总」统计，不参与任何业务判断；老库里默认 0。
        /// </summary>
        public int FileCount { get; set; }

        /// <summary>
        /// 本次执行**失败的操作数**（复制失败 / 移动失败 / 解压失败 / 执行异常，v2.7）。
        /// 判定口径与执行明细里写进 Content 的「…失败」行一一对应，
        /// 供「按任务汇总」与托盘失败提示使用。
        /// </summary>
        public int FailCount { get; set; }

        /// <summary>
        /// 本次执行的耗时（毫秒）。从进入执行到写日志前一刻，
        /// 含远程物化（下载）与回写删除；老库（升级前写入的记录）默认 0，展示为「-」。
        /// </summary>
        public int ElapsedMs { get; set; }

        /// <summary>本次执行是否有失败操作（<see cref="FailCount"/> &gt; 0）</summary>
        public bool HasFailure
        {
            get { return FailCount > 0; }
        }

        /// <summary>耗时文案（列表、明细与导出共用）：0 显示「-」，1 秒内显示毫秒，其余显示到百分之一秒</summary>
        public string ElapsedText
        {
            get
            {
                if (ElapsedMs <= 0) return "-";
                if (ElapsedMs < 1000) return ElapsedMs + " 毫秒";
                return (ElapsedMs / 1000.0).ToString("0.##") + " 秒";
            }
        }

        public RouteLogEntry()
        {
            BusinessDate = string.Empty;
            TaskName = string.Empty;
            RuleName = string.Empty;
            Content = string.Empty;
            ExecTime = DateTime.Now;
            ExecutionSource = ExecutionSource.Auto;
            FileCount = 0;
            FailCount = 0;
            ElapsedMs = 0;
        }

        public string ExecTimeText
        {
            get { return ExecTime.ToString("yyyy-MM-dd HH:mm:ss.fff"); }
        }

        /// <summary>执行来源文本（日志表格与导出用）</summary>
        public string ExecutionSourceText
        {
            get { return EnumText.ExecutionSourceText(ExecutionSource); }
        }
    }

    /// <summary>
    /// 「按任务汇总」的一行（日志查询页，v2.7）。
    /// 时间范围等条件与日志列表完全相同，只是把逐条日志聚合成每个任务一行。
    /// </summary>
    public class TaskLogSummary
    {
        /// <summary>任务名称（手动执行且未关联任务时会是 "-"）</summary>
        public string TaskName { get; set; }
        /// <summary>执行次数（日志条数，一条日志 = 一次规则执行）</summary>
        public int ExecCount { get; set; }
        /// <summary>处理文件数（各次执行成功写入目标目录的文件总数）</summary>
        public int FileCount { get; set; }
        /// <summary>失败操作数（复制/移动/解压失败、执行异常的总数）</summary>
        public int FailCount { get; set; }
        /// <summary>最近一次执行时间（无记录时为 <see cref="DateTime.MinValue"/>）</summary>
        public DateTime LastExecTime { get; set; }

        public TaskLogSummary()
        {
            TaskName = string.Empty;
            LastExecTime = DateTime.MinValue;
        }

        public string LastExecTimeText
        {
            get
            {
                return LastExecTime == DateTime.MinValue
                    ? "-"
                    : LastExecTime.ToString("yyyy-MM-dd HH:mm:ss");
            }
        }
    }

    /// <summary>日历设置中的单日</summary>
    public class CalendarDay
    {
        public string Date { get; set; }
        public bool IsWorkday { get; set; }
    }

    /// <summary>键值参数</summary>
    public class AppSettingItem
    {
        public string Key { get; set; }
        public string Value { get; set; }

        public AppSettingItem() { Key = string.Empty; Value = string.Empty; }
        public AppSettingItem(string key, string value) { Key = key; Value = value; }
    }

    /// <summary>参数键名常量</summary>
    public static class SettingKeys
    {
        /// <summary>日志文件保留天数</summary>
        public const string LogFileRetentionDays = "Log.FileRetentionDays";
        /// <summary>系统日志（数据库）保留天数</summary>
        public const string LogDbRetentionDays = "Log.DbRetentionDays";

        /// <summary>
        /// 单个日志文件大小上限（MB，v2.6.4）。超过后自动切换到 <c>yyyyMMdd.1.log</c> 顺延写，
        /// 只影响「单个文件多大」，不影响按天分文件与保留天数清理。
        /// </summary>
        public const string LogMaxFileSizeMB = "Log.MaxFileSizeMB";

        /// <summary>单个日志文件大小上限的最小可选值（MB）</summary>
        public const int MinLogMaxFileSizeMB = 10;
        /// <summary>单个日志文件大小上限的最大可选值（MB）</summary>
        public const int MaxLogMaxFileSizeMB = 500;
        /// <summary>单个日志文件大小上限的默认值（MB）</summary>
        public const int DefaultLogMaxFileSizeMB = 100;

        /// <summary>控制台最大显示行数</summary>
        public const string ConsoleMaxLines = "Console.MaxLines";
        /// <summary>写入日志的最低级别（Trace/Debug/Info/Warn/Error，默认 Info）</summary>
        public const string LogLevel = "Log.Level";
        /// <summary>控制台配色方案（ConsoleThemes.Key）</summary>
        public const string ConsoleTheme = "Console.Theme";

        /// <summary>
        /// 监控目录不存在时的处理策略（v2.5.4）。0 = 上溯到上级（默认）、1 = 自动创建；
        /// 只影响**开启监控**时挂监听用哪个目录，手动执行不会创建目录。
        /// </summary>
        public const string MonitorMissingDirStrategy = "Monitor.MissingDirStrategy";

        /// <summary>
        /// 列表列宽记忆的键名前缀（v2.4）。完整键名 = 前缀 + 列表标识，
        /// 如 <c>Grid.Columns.RuleList</c>；值形如 <c>colId=N:80;colName=F:22</c>。
        /// </summary>
        public const string GridColumnsKeyPrefix = "Grid.Columns.";

        // ---- 删除策略（降低被安全软件误判为勒索行为的概率，见【参数设置 - 安全】）----

        /// <summary>删除文件时是否移入回收站（1 = 移入回收站可恢复；0 = 直接删除）</summary>
        public const string DeleteUseRecycleBin = "Delete.UseRecycleBin";
        /// <summary>是否启用删除节流</summary>
        public const string DeleteThrottleEnabled = "Delete.ThrottleEnabled";
        /// <summary>每删除多少个文件暂停一次</summary>
        public const string DeleteThrottleBatch = "Delete.ThrottleBatch";
        /// <summary>每次暂停的毫秒数</summary>
        public const string DeleteThrottleDelayMs = "Delete.ThrottleDelayMs";

        // ---- 列表每页条数（记忆用户上次选择）----

        /// <summary>规则设置列表每页条数</summary>
        public const string RuleListPageSize = "RuleList.PageSize";
        /// <summary>任务设置列表每页条数</summary>
        public const string TaskListPageSize = "TaskList.PageSize";
        /// <summary>日志查询列表每页条数</summary>
        public const string LogQueryPageSize = "LogQuery.PageSize";
        /// <summary>远程服务器列表每页条数（v2.8）</summary>
        public const string RemoteServerListPageSize = "RemoteServerList.PageSize";

        // ---- 主页通用开关（【参数设置 - 通用】）----

        /// <summary>主页是否展示控制台（1 = 展示；默认 1）</summary>
        public const string HomeShowConsole = "Home.ShowConsole";
        /// <summary>主页是否展示开始/停止监控按钮（1 = 展示；默认 0）</summary>
        public const string HomeShowMonitorButton = "Home.ShowMonitorButton";
        /// <summary>主页任务列表是否允许手动执行（1 = 允许，展示勾选项与【执行】按钮；默认 0）</summary>
        public const string HomeAllowManualExecute = "Home.AllowManualExecute";
        /// <summary>
        /// 主页任务列表是否按分组展示（1 = 分组，树多一层「分组 → 任务 → 规则」；默认 0 = 平铺任务）
        /// </summary>
        public const string HomeGroupTasks = "Home.GroupTasks";

        // ---- 数据备份（v2.7，【参数设置 - 安全】）----

        /// <summary>自动备份最多保留的份数（v2.7，默认 7）</summary>
        public const string BackupKeepCount = "Backup.KeepCount";
        /// <summary>备份保留份数的最小值</summary>
        public const int MinBackupKeepCount = 1;
        /// <summary>备份保留份数的最大值</summary>
        public const int MaxBackupKeepCount = 99;
        /// <summary>备份保留份数的默认值</summary>
        public const int DefaultBackupKeepCount = 7;

        // ---- 失败提示（v2.7，【参数设置 - 通用】）----

        /// <summary>
        /// 连续失败多少次后弹托盘提示（v2.7，默认 1 = 每次失败都提示，范围 1 ~ 50）。
        /// 只影响**提示频率**，不影响日志与「按任务汇总」的统计。
        /// </summary>
        public const string NotifyFailThreshold = "Notify.FailThreshold";
        /// <summary>失败提示阈值的最小值</summary>
        public const int MinNotifyFailThreshold = 1;
        /// <summary>失败提示阈值的最大值</summary>
        public const int MaxNotifyFailThreshold = 50;
        /// <summary>失败提示阈值的默认值</summary>
        public const int DefaultNotifyFailThreshold = 1;

        // ---- 定时自动退出 / 重启（【参数设置 - 通用】）----

        /// <summary>是否启用定时自动退出/重启（1 = 启用；默认 0 = 不启用）</summary>
        public const string AutoExitEnabled = "AutoExit.Enabled";
        /// <summary>定时动作的触发时点，"HH:mm:ss"（默认 "02:00:00"）。
        /// 该时点不得落在任何启用中任务的运行区间内 —— 两处都会校验：
        /// 保存本参数时对照已有任务，保存任务时对照本参数。</summary>
        public const string AutoExitTime = "AutoExit.Time";
        /// <summary>到达时点后的动作（0 = 自动退出；1 = 自动重启）</summary>
        public const string AutoExitAction = "AutoExit.Action";
        /// <summary>定时动作时点的默认值（凌晨 2 点，避开常规业务时段）</summary>
        public const string DefaultAutoExitTime = "02:00:00";
    }
}
