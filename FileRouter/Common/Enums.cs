using System;

namespace FileRouter.Common
{
    /// <summary>规则类型：文件 / 文件夹</summary>
    public enum RuleType
    {
        File = 0,
        Folder = 1
    }

    /// <summary>通用启用状态</summary>
    public enum EnableStatus
    {
        Disabled = 0,
        Enabled = 1
    }

    /// <summary>是否解压</summary>
    public enum ExtractOption
    {
        No = 0,
        Yes = 1
    }

    /// <summary>
    /// 路由目标下「筛选文件方式」（v2.3 新增）。
    /// 决定「筛选文件列表」怎么用。判定发生在**写入目标目录之前**，作用范围**仅限本次从源路由进来的文件**
    /// （压缩包解压出来的 / 源文件夹复制或移动过来的），目标目录里原有文件一概不受影响：
    ///   · Exclude —— 其中落点文件名匹配列表的**不写进目标目录**；
    ///   · Include —— 其中只有匹配列表的**写进目标目录**，其余不写。
    /// 两种方式下列表为空都表示「不做任何筛选」，全部照常写入。
    /// </summary>
    public enum TargetFilterMode
    {
        /// <summary>排除文件（默认）</summary>
        Exclude = 0,

        /// <summary>保留文件</summary>
        Include = 1
    }

    /// <summary>监控时段：每天 / 每周 / 每月</summary>
    public enum PeriodType
    {
        Day = 0,
        Week = 1,
        Month = 2
    }

    /// <summary>每天模式：自然日 / 工作日</summary>
    public enum DayMode
    {
        Natural = 0,
        Workday = 1
    }

    /// <summary>监控方式：实时 / 定时</summary>
    public enum MonitorMode
    {
        Realtime = 0,
        Interval = 1
    }

    /// <summary>
    /// 日志执行来源（以整数值落库，**已有取值不可改动** —— 历史日志要靠它解读）。
    /// v2.5.4 起把原来的「自动」再细分：监控开启 / 结束时各触发一次的那两类单独成项，
    /// 真正由文件变化（实时监听或定时扫描）触发的仍记作「自动执行」。
    /// </summary>
    public enum ExecutionSource
    {
        /// <summary>手动执行（界面上手动触发）</summary>
        Manual = 0,
        /// <summary>自动执行（文件变化触发：实时监听 / 定时扫描）</summary>
        Auto = 1,
        /// <summary>开启监控（到达任务开始时间、勾选了「监控开启时自动执行」）</summary>
        MonitorStart = 2,
        /// <summary>结束监控（到达任务结束时间、勾选了「监控结束时自动执行」）</summary>
        MonitorEnd = 3
    }

    /// <summary>
    /// 监控目录不存在时的处理策略（v2.5.4，参数设置 - 通用）。
    ///
    /// 只在**开启监控**这条路径上生效（挂监听前解析监听目录时）：
    /// 手动执行规则/任务不经过该逻辑，因此**永远不会**创建目录。
    /// </summary>
    public enum MissingDirStrategy
    {
        /// <summary>上溯到上级：逐级向上找到第一个已存在的目录去挂监听（默认，与 v2.5.3 及以前一致）</summary>
        ClimbToParent = 0,
        /// <summary>自动创建：把缺失的源文件目录按原路径（含多级父目录）创建出来再挂监听</summary>
        AutoCreate = 1
    }

    /// <summary>业务日期偏移方式：自然日 / 工作日</summary>
    public enum BusinessDateOffsetMode
    {
        NaturalDay = 0,
        TradingDay = 1
    }

    /// <summary>
    /// 定时动作（参数设置 - 通用 →「自动退出/重启」）。
    /// 到达设定时点后，程序要做的动作：直接退出，还是退出后自动重启。
    /// </summary>
    public enum AutoExitAction
    {
        /// <summary>自动退出：停止监控并关闭程序（默认）</summary>
        Exit = 0,
        /// <summary>自动重启：退出后立即启动一个新进程</summary>
        Restart = 1
    }

    /// <summary>每周可选项编码</summary>
    public static class WeekOptions
    {
        public const int Monday = 1;
        public const int Tuesday = 2;
        public const int Wednesday = 3;
        public const int Thursday = 4;
        public const int Friday = 5;
        public const int Saturday = 6;
        public const int Sunday = 7;
        public const int FirstWorkday = 8;
        public const int LastWorkday = 9;

        /// <summary>编码 -> 显示文本</summary>
        public static string GetText(int code)
        {
            switch (code)
            {
                case Monday: return "周一";
                case Tuesday: return "周二";
                case Wednesday: return "周三";
                case Thursday: return "周四";
                case Friday: return "周五";
                case Saturday: return "周六";
                case Sunday: return "周日";
                case FirstWorkday: return "首个工作日";
                case LastWorkday: return "最后一个工作日";
                default: return code.ToString();
            }
        }

        public static readonly int[] AllCodes =
        {
            Monday, Tuesday, Wednesday, Thursday, Friday, Saturday, Sunday, FirstWorkday, LastWorkday
        };
    }

    /// <summary>每月可选项编码</summary>
    public static class MonthOptions
    {
        public const int FirstDay = 1;
        public const int LastDay = 2;
        public const int FirstWorkday = 3;
        public const int LastWorkday = 4;

        public static string GetText(int code)
        {
            switch (code)
            {
                case FirstDay: return "首日";
                case LastDay: return "最后一日";
                case FirstWorkday: return "首个工作日";
                case LastWorkday: return "最后一个工作日";
                default: return code.ToString();
            }
        }

        public static readonly int[] AllCodes = { FirstDay, LastDay, FirstWorkday, LastWorkday };
    }

    /// <summary>
    /// 规则的「源位置」（v2.8）：本地路径 / 远程服务器。
    /// 远程时源文件从配置好的远程服务器（SMB / FTP / SFTP）读取，
    /// 采集与下载都走 <c>Core/Remote</c> 里的协议实现，调度与快照比对逻辑不变。
    /// </summary>
    public enum SourceLocation
    {
        /// <summary>本地路径或 UNC 共享（默认，与 v2.7 及以前完全一致）</summary>
        Local = 0,

        /// <summary>远程服务器（SMB / FTP / SFTP）</summary>
        Remote = 1
    }

    /// <summary>远程服务器类型（v2.8；v2.8.2 增加 FTPS）</summary>
    public enum RemoteServerType
    {
        /// <summary>Windows 共享（SMB），路径形如 <c>\\host\share\...</c>，默认端口 445</summary>
        Smb = 0,

        /// <summary>FTP（明文），默认端口 21</summary>
        Ftp = 1,

        /// <summary>SFTP（SSH 文件传输），默认端口 22</summary>
        Sftp = 2,

        /// <summary>
        /// FTPS（FTP over TLS），v2.8.2。
        /// 与 <see cref="Ftp"/> 是同一条协议（命令集、LIST 格式、路径规则全部一样），
        /// 区别只在**整条连接套了 TLS**：账号密码与文件内容都不再明文传输。
        /// 具体是「显式」还是「隐式」由 <see cref="FtpsEncryptionMode"/> 再分一档。
        /// </summary>
        Ftps = 3
    }

    /// <summary>
    /// FTPS 的加密方式（v2.8.2）。两者的差别是「什么时候开始加密」：
    ///
    ///   · 显式（Explicit，AUTH TLS）—— 先按明文连上、服务器发 220 欢迎语，
    ///     客户端发 <c>AUTH TLS</c> 把连接升级成 TLS。默认端口仍是 21。
    ///   · 隐式（Implicit）—— 端口一连接上就必须是 TLS 握手，不发任何明文命令。
    ///     默认端口 990，非标端口（如现场那台 20088）几乎都是这种。
    ///
    /// ⚠ 判断错了的现象：把显式配成隐式，客户端会拿 TLS 握手包去敲一个正在等
    /// 明文命令的服务器，对方回 <c>500 Unknown command</c> 或直接断开；
    /// 反过来则是一直等不到 banner 然后超时。
    /// </summary>
    public enum FtpsEncryptionMode
    {
        /// <summary>显式（AUTH TLS），默认端口 21</summary>
        Explicit = 0,

        /// <summary>隐式（连接即 TLS），默认端口 990</summary>
        Implicit = 1
    }

    /// <summary>
    /// 工作日历种类（v2.9）。交易所与银行间的工作日**不一样**：
    ///
    ///   · 交易所（沪深）：周末**永不开市** —— 即使国务院把某个周六定为调休上班日，
    ///     交易所那天也不开；节假日按交易所公告休市。
    ///   · 银行间：按国务院法定工作日，调休的周六日**照常上班**。
    ///
    /// 所以同一个日期在两套日历里可能「一个是工作日、一个不是」，任务必须指定按哪套解析
    /// （见 <c>MonitorTask.CalendarKind</c>）。一年里两套通常只差 4~8 天，
    /// 全部集中在「调休上班的周末」，这正是 <see cref="CalendarKind.Exchange"/> 与
    /// <see cref="CalendarKind.Interbank"/> 的存在意义。
    ///
    /// ⚠ 以后加第三套：这里加一个枚举值 + <c>EnumText.CalendarKindOptions</c> 加一项，
    ///   库里直接存枚举值。**不要**把「下拉下标」当枚举值用（v2.8.2 踩过：
    ///   类型下拉顺序与枚举值不再一一对应，把 FTPS 筛成了 SFTP）。
    /// </summary>
    public enum CalendarKind
    {
        /// <summary>交易所交易日历（任务默认；周末一律休市）</summary>
        Exchange = 0,

        /// <summary>银行间工作日历（按国务院法定工作日，调休的周末上班）</summary>
        Interbank = 1
    }

    /// <summary>
    /// 日志查询的「日期按哪个字段筛」（v2.9.2）。
    ///
    /// 现场场景：日志页原来只能按**业务日期**（yyyy-MM-dd）查，可业务日期是「任务算出来的那天」，
    /// 与实际动手的那一刻可能差好几天（业务日期偏移、补跑历史日期的任务）。
    /// 排查「今天上午到底跑了几次」时，按业务日期根本筛不出来 —— 现在可以在查询条件最前面
    /// 切换成按**执行时间**（精确到秒）。
    /// </summary>
    public enum LogDateField
    {
        /// <summary>按业务日期（yyyy-MM-dd，按天比较，含首尾两天）</summary>
        BusinessDate = 0,

        /// <summary>按执行时间（yyyy-MM-dd HH:mm:ss，精确到秒，含首尾两端）</summary>
        ExecTime = 1
    }

    /// <summary>通用文本转换</summary>
    public static class EnumText
    {
        /// <summary>「查询日期按」下拉项（v2.9.2）。顺序即界面顺序。</summary>
        public static readonly LogDateField[] LogDateFieldOptions = new[]
        {
            LogDateField.BusinessDate, LogDateField.ExecTime
        };

        /// <summary>查询日期字段文案（下拉、标签）：业务日期 / 执行时间</summary>
        public static string LogDateFieldText(LogDateField f)
        {
            return f == LogDateField.ExecTime ? "执行时间" : "业务日期";
        }

        /// <summary>下拉下标 → 枚举值（**必须反查数组**，不能写 SelectedIndex - 1）</summary>
        public static LogDateField LogDateFieldAt(int index)
        {
            if (index < 0 || index >= LogDateFieldOptions.Length) return LogDateField.BusinessDate;
            return LogDateFieldOptions[index];
        }

        /// <summary>枚举值 → 下拉下标</summary>
        public static int LogDateFieldIndex(LogDateField f)
        {
            int i = Array.IndexOf(LogDateFieldOptions, f);
            return i < 0 ? 0 : i;
        }

        /// <summary>「日历」下拉项（v2.9）：交易所 / 银行间。顺序即界面顺序。</summary>
        public static readonly CalendarKind[] CalendarKindOptions = new[]
        {
            CalendarKind.Exchange, CalendarKind.Interbank
        };

        /// <summary>日历简称（下拉、列表列、日志）：交易所 / 银行间</summary>
        public static string CalendarKindText(CalendarKind k)
        {
            return k == CalendarKind.Interbank ? "银行间" : "交易所";
        }

        /// <summary>日历全称（日历设置页标题）：交易所日历 / 银行间日历</summary>
        public static string CalendarKindFullText(CalendarKind k)
        {
            return CalendarKindText(k) + "日历";
        }

        /// <summary>日历的一句话说明（日历设置页标题下的副标题）</summary>
        public static string CalendarKindRemark(CalendarKind k)
        {
            return k == CalendarKind.Interbank
                ? "按国务院法定工作日，调休的周末照常上班"
                : "周末一律休市，节假日按交易所休市安排";
        }

        /// <summary>下拉下标 → 枚举值。**必须反查数组**，不能写 SelectedIndex - 1。</summary>
        public static CalendarKind CalendarKindAt(int index)
        {
            if (index < 0 || index >= CalendarKindOptions.Length) return CalendarKind.Exchange;
            return CalendarKindOptions[index];
        }

        /// <summary>枚举值 → 下拉下标</summary>
        public static int CalendarKindIndex(CalendarKind k)
        {
            int i = Array.IndexOf(CalendarKindOptions, k);
            return i < 0 ? 0 : i;
        }

        public static string RuleTypeText(RuleType t)
        {
            return t == Common.RuleType.File ? "文件" : "文件夹";
        }

        public static string StatusText(EnableStatus s)
        {
            return s == EnableStatus.Enabled ? "启用" : "停用";
        }

        public static string ExtractText(ExtractOption e)
        {
            return e == ExtractOption.Yes ? "是" : "否";
        }

        /// <summary>是 / 否（布尔量在界面与列表里的统一写法）</summary>
        public static string YesNoText(bool b)
        {
            return b ? "是" : "否";
        }

        /// <summary>筛选文件方式：排除文件 / 保留文件</summary>
        public static string FilterModeText(TargetFilterMode m)
        {
            return m == TargetFilterMode.Include ? "保留文件" : "排除文件";
        }

        public static string PeriodText(PeriodType p)
        {
            switch (p)
            {
                case PeriodType.Day: return "每天";
                case PeriodType.Week: return "每周";
                case PeriodType.Month: return "每月";
                default: return string.Empty;
            }
        }

        public static string MonitorModeText(MonitorMode m)
        {
            return m == MonitorMode.Realtime ? "实时" : "定时";
        }

        public static string DayModeText(DayMode d)
        {
            return d == DayMode.Natural ? "自然日" : "工作日";
        }

        /// <summary>执行来源文案（日志表 / 导出 / 下拉筛选共用同一套用词）</summary>
        public static string ExecutionSourceText(ExecutionSource s)
        {
            switch (s)
            {
                case ExecutionSource.Manual: return "手动执行";
                case ExecutionSource.MonitorStart: return "开启监控";
                case ExecutionSource.MonitorEnd: return "结束监控";
                default: return "自动执行";
            }
        }

        /// <summary>「执行来源」下拉筛选项（第 0 项为「全部」，其余与 <see cref="ExecutionSourceText"/> 一一对应）</summary>
        public static readonly ExecutionSource[] ExecutionSourceFilterOptions = new[]
        {
            ExecutionSource.Auto, ExecutionSource.MonitorStart, ExecutionSource.MonitorEnd, ExecutionSource.Manual
        };

        /// <summary>「监控目录不存在时处理策略」下拉项（顺序即界面顺序，默认选中第 1 项「上溯到上级」）</summary>
        public static readonly MissingDirStrategy[] MissingDirStrategyOptions = new[]
        {
            MissingDirStrategy.AutoCreate, MissingDirStrategy.ClimbToParent
        };

        /// <summary>监控目录缺失策略文案</summary>
        public static string MissingDirStrategyText(MissingDirStrategy s)
        {
            return s == MissingDirStrategy.AutoCreate ? "自动创建" : "上溯到上级";
        }

        /// <summary>业务日期偏移方式文案</summary>
        public static string BusinessDateOffsetModeText(BusinessDateOffsetMode m)
        {
            // 业务日期偏移的可选方式：自然日 / 工作日（原「交易日」统一改称「工作日」）
            return m == BusinessDateOffsetMode.TradingDay ? "工作日" : "自然日";
        }

        /// <summary>「自动退出 / 自动重启」下拉项（顺序即界面顺序，默认选中第 0 项「自动退出」）</summary>
        public static readonly AutoExitAction[] AutoExitActionOptions = new[]
        {
            AutoExitAction.Exit, AutoExitAction.Restart
        };

        /// <summary>定时动作文案（下拉项与提示共用，改一处两处同步）</summary>
        public static string AutoExitActionText(AutoExitAction a)
        {
            return a == AutoExitAction.Restart ? "自动重启" : "自动退出";
        }

        /// <summary>源位置文案（v2.8）：本地 / 远程</summary>
        public static string SourceLocationText(SourceLocation k)
        {
            return k == SourceLocation.Remote ? "远程" : "本地";
        }

        /// <summary>「源位置」下拉项（顺序即界面顺序，默认选中第 1 项「本地」）</summary>
        public static readonly SourceLocation[] SourceLocationOptions = new[]
        {
            SourceLocation.Local, SourceLocation.Remote
        };

        /// <summary>
        /// 「远程服务器类型」下拉项（SMB / FTP / FTPS / SFTP）。
        /// ⚠ 顺序是**给人看的**，与枚举值不等价（Sftp=2 排在 Ftps=3 后面）；
        /// 任何「下拉选中项 → 枚举值」的换算都必须反查本数组，不能拿下标减一。
        /// </summary>
        public static readonly RemoteServerType[] RemoteServerTypeOptions = new[]
        {
            RemoteServerType.Smb, RemoteServerType.Ftp, RemoteServerType.Ftps, RemoteServerType.Sftp
        };

        /// <summary>「FTPS 加密方式」下拉项（显式 / 隐式）</summary>
        public static readonly FtpsEncryptionMode[] FtpsEncryptionModeOptions = new[]
        {
            FtpsEncryptionMode.Explicit, FtpsEncryptionMode.Implicit
        };

        /// <summary>远程服务器类型文案（v2.8）：SMB / FTP / SFTP；v2.8.2 增加 FTPS</summary>
        public static string RemoteServerTypeText(RemoteServerType t)
        {
            switch (t)
            {
                case RemoteServerType.Smb: return "SMB";
                case RemoteServerType.Ftp: return "FTP";
                case RemoteServerType.Ftps: return "FTPS";
                case RemoteServerType.Sftp: return "SFTP";
                default: return string.Empty;
            }
        }

        /// <summary>
        /// FTPS 加密方式文案。带括号说明，因为「显式 / 隐式」这两个词本身不直观，
        /// 现场排障时一眼能看出区别在哪。
        /// </summary>
        public static string FtpsEncryptionModeText(FtpsEncryptionMode m)
        {
            return m == FtpsEncryptionMode.Implicit ? "隐式（连接即 TLS）" : "显式（AUTH TLS）";
        }

        /// <summary>不带括号的短文案，用于列表「类型」列（如 <c>FTPS（隐式）</c>）</summary>
        public static string FtpsEncryptionModeShortText(FtpsEncryptionMode m)
        {
            return m == FtpsEncryptionMode.Implicit ? "隐式" : "显式";
        }

        /// <summary>远程服务器类型的默认端口（配置里留空时使用）</summary>
        public static int DefaultPort(RemoteServerType t)
        {
            switch (t)
            {
                case RemoteServerType.Smb: return 445;
                // FTPS 不给加密方式时按「显式」算（更保守：21 是 FTP 的通用端口）
                case RemoteServerType.Ftp:
                case RemoteServerType.Ftps: return 21;
                case RemoteServerType.Sftp: return 22;
                default: return 0;
            }
        }

        /// <summary>
        /// 远程服务器类型的默认端口（v2.8.2）：FTPS 的隐式模式默认 990，其余同单参重载。
        /// </summary>
        public static int DefaultPort(RemoteServerType t, FtpsEncryptionMode mode)
        {
            if (t == RemoteServerType.Ftps && mode == FtpsEncryptionMode.Implicit) return 990;
            return DefaultPort(t);
        }
    }
}
