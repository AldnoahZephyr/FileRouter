using System;
using System.Collections.Generic;
using FileRouter.Common;
using FileRouter.Core.Logging;
using FileRouter.Models;

namespace FileRouter.Data
{
    /// <summary>系统参数仓储（键值表）</summary>
    public class SettingRepository
    {
        private readonly Dictionary<string, string> _cache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly object _lock = new object();

        public string Get(string key, string defaultValue)
        {
            lock (_lock)
            {
                string v;
                if (_cache.TryGetValue(key, out v)) return v;
            }
            object o = SqliteHelper.ExecuteScalar("SELECT Value FROM AppSetting WHERE Key = @k;", SqliteHelper.P("@k", key));
            string value = (o == null || o == DBNull.Value) ? defaultValue : o.ToString();
            lock (_lock) { _cache[key] = value; }
            return value;
        }

        public int GetInt(string key, int defaultValue)
        {
            int v;
            if (int.TryParse(Get(key, defaultValue.ToString()), out v)) return v;
            return defaultValue;
        }

        public void Set(string key, string value)
        {
            SqliteHelper.ExecuteNonQuery("INSERT OR REPLACE INTO AppSetting(Key, Value) VALUES(@k, @v);",
                SqliteHelper.P("@k", key), SqliteHelper.P("@v", value ?? string.Empty));
            lock (_lock) { _cache[key] = value ?? string.Empty; }
        }

        public void SetInt(string key, int value)
        {
            Set(key, value.ToString());
        }

        public List<AppSettingItem> GetAll()
        {
            var list = SqliteHelper.QueryList(
                "SELECT Key, Value FROM AppSetting ORDER BY Key",
                delegate (System.Data.DataRow row)
                {
                    return new AppSettingItem(SqliteHelper.ToStr(row["Key"]), SqliteHelper.ToStr(row["Value"]));
                });
            return list;
        }

        /// <summary>日志文件保留天数（默认 60）</summary>
        public int LogFileRetentionDays
        {
            get { return GetInt(SettingKeys.LogFileRetentionDays, 60); }
            set { SetInt(SettingKeys.LogFileRetentionDays, value); }
        }

        /// <summary>
        /// 单个日志文件大小上限（MB，v2.6.4；10 ~ 500，默认 100）。
        ///
        /// 读的时候统一走 <see cref="LogService.NormalizeFileSizeMB"/> 夹取：
        /// 库里被手工改成 1 或 99999 时不会让日志切成几千个碎片、也不会等于没限。
        /// 真正的切分动作由 <see cref="LogService.CheckAndRotateNow"/> 负责。
        /// </summary>
        public int LogMaxFileSizeMB
        {
            get { return LogService.NormalizeFileSizeMB(GetInt(SettingKeys.LogMaxFileSizeMB, SettingKeys.DefaultLogMaxFileSizeMB)); }
            set { SetInt(SettingKeys.LogMaxFileSizeMB, LogService.NormalizeFileSizeMB(value)); }
        }

        /// <summary>系统日志（数据库）保留天数（默认 60）</summary>
        public int LogDbRetentionDays
        {
            get { return GetInt(SettingKeys.LogDbRetentionDays, 60); }
            set { SetInt(SettingKeys.LogDbRetentionDays, value); }
        }

        /// <summary>控制台最大行数（默认 5000）</summary>
        public int ConsoleMaxLines
        {
            get { return GetInt(SettingKeys.ConsoleMaxLines, 5000); }
            set { SetInt(SettingKeys.ConsoleMaxLines, value); }
        }

        /// <summary>日志级别默认值（Trace/Debug/Info/Warn/Error 之一）</summary>
        public const string DefaultLogLevelName = "Info";

        /// <summary>
        /// 写入日志文件与主界面控制台的最低级别（默认 Info）。
        /// 取值：Trace / Debug / Info / Warn / Error；非法值由 LogService.ParseLevel 回退为 Info。
        /// </summary>
        public string LogLevel
        {
            get { return Get(SettingKeys.LogLevel, DefaultLogLevelName); }
            set { Set(SettingKeys.LogLevel, value); }
        }

        /// <summary>控制台配色方案 Key（默认 dark）</summary>
        public string ConsoleThemeKey
        {
            get { return Get(SettingKeys.ConsoleTheme, Common.ConsoleThemes.DefaultKey); }
            set { Set(SettingKeys.ConsoleTheme, value); }
        }

        /// <summary>删除文件时是否移入回收站（默认否，直接删除）</summary>
        public bool DeleteUseRecycleBin
        {
            get { return GetInt(SettingKeys.DeleteUseRecycleBin, 0) != 0; }
            set { SetInt(SettingKeys.DeleteUseRecycleBin, value ? 1 : 0); }
        }

        /// <summary>是否启用删除节流（默认启用）</summary>
        public bool DeleteThrottleEnabled
        {
            get { return GetInt(SettingKeys.DeleteThrottleEnabled, 1) != 0; }
            set { SetInt(SettingKeys.DeleteThrottleEnabled, value ? 1 : 0); }
        }

        /// <summary>每删除多少个文件暂停一次（默认 20）</summary>
        public int DeleteThrottleBatch
        {
            get { return GetInt(SettingKeys.DeleteThrottleBatch, 20); }
            set { SetInt(SettingKeys.DeleteThrottleBatch, value); }
        }

        /// <summary>每次暂停的毫秒数（默认 150）</summary>
        public int DeleteThrottleDelayMs
        {
            get { return GetInt(SettingKeys.DeleteThrottleDelayMs, 150); }
            set { SetInt(SettingKeys.DeleteThrottleDelayMs, value); }
        }

        /// <summary>规则设置列表每页条数（默认 100）</summary>
        public int RuleListPageSize
        {
            get { return NormalizePageSize(GetInt(SettingKeys.RuleListPageSize, 100)); }
            set { SetInt(SettingKeys.RuleListPageSize, NormalizePageSize(value)); }
        }

        /// <summary>远程服务器列表每页条数（v2.8，默认 100）</summary>
        public int RemoteServerListPageSize
        {
            get { return NormalizePageSize(GetInt(SettingKeys.RemoteServerListPageSize, 100)); }
            set { SetInt(SettingKeys.RemoteServerListPageSize, NormalizePageSize(value)); }
        }

        /// <summary>任务设置列表每页条数（默认 100）</summary>
        public int TaskListPageSize
        {
            get { return NormalizePageSize(GetInt(SettingKeys.TaskListPageSize, 100)); }
            set { SetInt(SettingKeys.TaskListPageSize, NormalizePageSize(value)); }
        }

        /// <summary>日志查询列表每页条数（默认 100）</summary>
        public int LogQueryPageSize
        {
            get { return NormalizePageSize(GetInt(SettingKeys.LogQueryPageSize, 100)); }
            set { SetInt(SettingKeys.LogQueryPageSize, NormalizePageSize(value)); }
        }

        /// <summary>主页是否展示控制台（默认展示）</summary>
        public bool HomeShowConsole
        {
            get { return GetInt(SettingKeys.HomeShowConsole, 1) != 0; }
            set { SetInt(SettingKeys.HomeShowConsole, value ? 1 : 0); }
        }

        /// <summary>主页是否展示开始/停止监控按钮（默认不展示）</summary>
        public bool HomeShowMonitorButton
        {
            get { return GetInt(SettingKeys.HomeShowMonitorButton, 0) != 0; }
            set { SetInt(SettingKeys.HomeShowMonitorButton, value ? 1 : 0); }
        }

        /// <summary>主页任务列表是否允许手动执行（默认不允许）</summary>
        public bool HomeAllowManualExecute
        {
            get { return GetInt(SettingKeys.HomeAllowManualExecute, 0) != 0; }
            set { SetInt(SettingKeys.HomeAllowManualExecute, value ? 1 : 0); }
        }

        /// <summary>
        /// 主页任务列表是否按分组展示（v2.6，默认不分组）。
        /// 开启后任务树多一层：**分组 → 任务 → 规则**；为空分组归入「未分组」。
        /// </summary>
        public bool HomeGroupTasks
        {
            get { return GetInt(SettingKeys.HomeGroupTasks, 0) != 0; }
            set { SetInt(SettingKeys.HomeGroupTasks, value ? 1 : 0); }
        }

        /// <summary>
        /// 监控目录不存在时的处理策略（v2.5.4，参数设置 - 通用）。
        /// 默认「上溯到上级」= v2.5.3 及以前的行为，老库升级后行为不变。
        /// 「自动创建」只在**开启监控**时生效；手动执行规则/任务永远不会创建目录。
        /// </summary>
        public Common.MissingDirStrategy MissingWatchDirStrategy
        {
            get
            {
                int v = GetInt(SettingKeys.MonitorMissingDirStrategy, (int)Common.MissingDirStrategy.ClimbToParent);
                return v == (int)Common.MissingDirStrategy.AutoCreate
                    ? Common.MissingDirStrategy.AutoCreate
                    : Common.MissingDirStrategy.ClimbToParent;
            }
            set { SetInt(SettingKeys.MonitorMissingDirStrategy, (int)value); }
        }

        /// <summary>把每页条数收敛到合法取值（100/200/500/1000，非法时回退 100）</summary>
        public static int NormalizePageSize(int value)
        {
            if (value == 200 || value == 500 || value == 1000) return value;
            return 100;
        }

        /// <summary>
        /// 数据备份最多保留的份数（v2.7，默认 7，范围 1 ~ 99）。
        /// 读数同样夹取：库里被改成 0 会让「备份完立刻删掉自己」，改成 10000 会白占磁盘。
        /// </summary>
        public int BackupKeepCount
        {
            get { return NormalizeBackupKeepCount(GetInt(SettingKeys.BackupKeepCount, SettingKeys.DefaultBackupKeepCount)); }
            set { SetInt(SettingKeys.BackupKeepCount, NormalizeBackupKeepCount(value)); }
        }

        /// <summary>把备份保留份数收敛到 1 ~ 99（非法时回退默认 7）</summary>
        public static int NormalizeBackupKeepCount(int value)
        {
            if (value <= 0) return SettingKeys.DefaultBackupKeepCount;
            if (value < SettingKeys.MinBackupKeepCount) return SettingKeys.MinBackupKeepCount;
            if (value > SettingKeys.MaxBackupKeepCount) return SettingKeys.MaxBackupKeepCount;
            return value;
        }

        /// <summary>
        /// 连续失败多少次后弹托盘提示（v2.7，默认 1，范围 1 ~ 50）。
        /// 只影响提示频率，不影响日志与统计。
        /// </summary>
        public int NotifyFailThreshold
        {
            get { return NormalizeNotifyFailThreshold(GetInt(SettingKeys.NotifyFailThreshold, SettingKeys.DefaultNotifyFailThreshold)); }
            set { SetInt(SettingKeys.NotifyFailThreshold, NormalizeNotifyFailThreshold(value)); }
        }

        /// <summary>把失败提示阈值收敛到 1 ~ 50（非法时回退默认 1）</summary>
        public static int NormalizeNotifyFailThreshold(int value)
        {
            if (value <= 0) return SettingKeys.DefaultNotifyFailThreshold;
            if (value < SettingKeys.MinNotifyFailThreshold) return SettingKeys.MinNotifyFailThreshold;
            if (value > SettingKeys.MaxNotifyFailThreshold) return SettingKeys.MaxNotifyFailThreshold;
            return value;
        }

        // ---- 定时自动退出 / 重启 ----

        /// <summary>是否启用定时自动退出/重启（默认不启用）</summary>
        public bool AutoExitEnabled
        {
            get { return GetInt(SettingKeys.AutoExitEnabled, 0) != 0; }
            set { SetInt(SettingKeys.AutoExitEnabled, value ? 1 : 0); }
        }

        /// <summary>
        /// 定时动作的触发时点。库里存 "HH:mm:ss"；
        /// 解析失败（手工改库写脏）时回退默认值，绝不让读属性这条路抛异常 ——
        /// 调用方有后台定时器（每几秒读一次），一次坏值不该把它打断。
        /// </summary>
        public TimeSpan AutoExitTime
        {
            get { return ParseAutoExitTime(Get(SettingKeys.AutoExitTime, SettingKeys.DefaultAutoExitTime)); }
            set { Set(SettingKeys.AutoExitTime, value.ToString(@"hh\:mm\:ss")); }
        }

        /// <summary>到达时点后的动作：自动退出（默认）/ 自动重启。非法值回退「自动退出」。</summary>
        public AutoExitAction AutoExitAction
        {
            get
            {
                int v = GetInt(SettingKeys.AutoExitAction, (int)AutoExitAction.Exit);
                return v == (int)AutoExitAction.Restart ? AutoExitAction.Restart : AutoExitAction.Exit;
            }
            set { SetInt(SettingKeys.AutoExitAction, (int)value); }
        }

        /// <summary>解析 "HH:mm:ss"（容忍 "HH:mm"）；不合法一律回退默认时点</summary>
        public static TimeSpan ParseAutoExitTime(string text)
        {
            TimeSpan t;
            if (!string.IsNullOrWhiteSpace(text) && TimeSpan.TryParseExact(text.Trim(), @"hh\:mm\:ss", null, out t))
            {
                return t;
            }
            // "HH:mm" 也接受（设置界面不会产生这种值，容忍手工改库）
            if (!string.IsNullOrWhiteSpace(text) && TimeSpan.TryParseExact(text.Trim(), @"hh\:mm", null, out t))
            {
                return t;
            }
            return TimeSpan.Parse(SettingKeys.DefaultAutoExitTime);
        }
    }
}
