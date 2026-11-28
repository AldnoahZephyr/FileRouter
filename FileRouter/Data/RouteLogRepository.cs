using System;
using System.Collections.Generic;
using System.Text;
using FileRouter.Common;
using FileRouter.Models;

namespace FileRouter.Data
{
    /// <summary>路由执行日志仓储（数据存放于 RouterLog.db，v2.3 前为 RouterRecord.db）</summary>
    public class RouteLogRepository
    {
        private const DbKind Db = DbKind.Record;

        /// <summary>日志查询条件</summary>
        public class QueryCondition
        {
            public DateTime? BusinessDateFrom { get; set; }
            public DateTime? BusinessDateTo { get; set; }

            /// <summary>
            /// 日期区间按哪个字段筛（v2.9.2）。`BusinessDate`（默认）用上面两个业务日期；
            /// `ExecTime` 改用 <see cref="ExecTimeFrom"/> / <see cref="ExecTimeTo"/>，精确到秒。
            /// </summary>
            public LogDateField DateField { get; set; }

            /// <summary>执行时间下界（含）。仅 <see cref="DateField"/> = ExecTime 时生效。</summary>
            public DateTime? ExecTimeFrom { get; set; }

            /// <summary>执行时间上界（含，按「该秒的最后一毫秒」处理）。仅 ExecTime 模式生效。</summary>
            public DateTime? ExecTimeTo { get; set; }

            public string TaskName { get; set; }
            public string RuleName { get; set; }

            /// <summary>
            /// 任务名称是否按**等值**匹配（v2.7）。名称框本身是下拉，选中的值完全可以走 `=`，
            /// 这样 (BusinessDate, TaskName) 组合索引才用得上；手工输入的仍走模糊匹配。
            /// </summary>
            public bool TaskNameExact { get; set; }

            /// <summary>规则名称是否按等值匹配（v2.7，口径同 <see cref="TaskNameExact"/>）</summary>
            public bool RuleNameExact { get; set; }

            /// <summary>执行来源筛选（null 表示不筛选）</summary>
            public ExecutionSource? ExecutionSource { get; set; }

            /// <summary>排序字段（仅允许 Id / BusinessDate / TaskName / RuleName / Content / ExecTime / ExecutionSource）</summary>
            public string SortColumn { get; set; }

            /// <summary>是否降序</summary>
            public bool SortDescending { get; set; }

            /// <summary>每页条数（&lt;= 0 表示不分页，返回全部）</summary>
            public int PageSize { get; set; }

            /// <summary>分页偏移（从 0 开始）</summary>
            public int Offset { get; set; }

            public QueryCondition()
            {
                TaskName = string.Empty;
                RuleName = string.Empty;
                SortColumn = "Id";
                SortDescending = true;
                PageSize = 0;
                Offset = 0;
            }
        }

        public List<RouteLogEntry> Query(QueryCondition condition)
        {
            var sql = new StringBuilder(
                "SELECT Id, BusinessDate, TaskName, RuleName, Content, ExecTime, ExecutionSource, FileCount, FailCount, ElapsedMs FROM RouteLog WHERE 1=1");
            var ps = new List<System.Data.SQLite.SQLiteParameter>();
            AppendWhere(sql, ps, condition);
            sql.Append(OrderByClause(condition));

            if (condition.PageSize > 0)
            {
                sql.Append(" LIMIT " + condition.PageSize);
                if (condition.Offset > 0) sql.Append(" OFFSET " + condition.Offset);
            }

            return SqliteHelper.QueryList(Db, sql.ToString(), Map, ps.ToArray());
        }

        /// <summary>统计符合条件的日志总数（分页用）</summary>
        public int Count(QueryCondition condition)
        {
            var sql = new StringBuilder("SELECT COUNT(1) FROM RouteLog WHERE 1=1");
            var ps = new List<System.Data.SQLite.SQLiteParameter>();
            AppendWhere(sql, ps, condition);
            return SqliteHelper.ToInt(SqliteHelper.ExecuteScalar(Db, sql.ToString(), ps.ToArray()));
        }

        private static void AppendWhere(StringBuilder sql, List<System.Data.SQLite.SQLiteParameter> ps, QueryCondition condition)
        {
            if (condition.DateField == LogDateField.ExecTime)
            {
                // 执行时间：库里存的是 "yyyy-MM-dd HH:mm:ss.fff"（定长字符串），
                // 直接按字符串比较即可，且能走 IX_RouteLog_ExecTime。
                // 上界补 .999：用户选到 10:23:45 时，要含「10:23:45 这一秒」里写进去的记录。
                if (condition.ExecTimeFrom.HasValue)
                {
                    sql.Append(" AND ExecTime >= @et1");
                    ps.Add(SqliteHelper.P("@et1", condition.ExecTimeFrom.Value.ToString("yyyy-MM-dd HH:mm:ss") + ".000"));
                }
                if (condition.ExecTimeTo.HasValue)
                {
                    sql.Append(" AND ExecTime <= @et2");
                    ps.Add(SqliteHelper.P("@et2", condition.ExecTimeTo.Value.ToString("yyyy-MM-dd HH:mm:ss") + ".999"));
                }
            }
            else if (IsSingleDay(condition))
            {
                // v2.9.11：起止是同一天时写成**等值**，而不是写成 >= 且 <=。
                //
                // 这不是为了好看，是为了让查询规划器认得出「ORDER BY Id DESC 不需要排序」：
                // 索引 IX_RouteLog_BusinessDate 的条目就是 (BusinessDate, rowid)，等值定位之后
                // 反向扫天然就是 Id 降序，临时 B 树整套消失。
                //
                // 写成区间时规划器只看得到「一个范围」，就得建临时 B 树排序；匹配的行一多，
                // 排序器要落盘建临时文件，而机器临时目录建不出文件时，SQLite 抛的是
                // 「unable to open database file」—— 文案指向库文件，实际跟库毫无关系（v2.9.11 生产问题）。
                sql.Append(" AND BusinessDate = @bd1");
                ps.Add(SqliteHelper.P("@bd1", condition.BusinessDateFrom.Value.ToString("yyyy-MM-dd")));
            }
            else
            {
                if (condition.BusinessDateFrom.HasValue)
                {
                    sql.Append(" AND BusinessDate >= @bd1");
                    ps.Add(SqliteHelper.P("@bd1", condition.BusinessDateFrom.Value.ToString("yyyy-MM-dd")));
                }
                if (condition.BusinessDateTo.HasValue)
                {
                    sql.Append(" AND BusinessDate <= @bd2");
                    ps.Add(SqliteHelper.P("@bd2", condition.BusinessDateTo.Value.ToString("yyyy-MM-dd")));
                }
            }
            if (!string.IsNullOrWhiteSpace(condition.TaskName))
            {
                // v2.7：下拉选中的值走等值（走 (BusinessDate, TaskName) 组合索引），
                // 手工输入仍按「包含」模糊匹配（此时索引帮不上忙，但这是用户主动要的语义）。
                if (condition.TaskNameExact)
                {
                    sql.Append(" AND TaskName = @tn COLLATE NOCASE");
                    ps.Add(SqliteHelper.P("@tn", condition.TaskName.Trim()));
                }
                else
                {
                    sql.Append(" AND TaskName LIKE @tn");
                    ps.Add(SqliteHelper.P("@tn", "%" + condition.TaskName.Trim() + "%"));
                }
            }
            if (!string.IsNullOrWhiteSpace(condition.RuleName))
            {
                if (condition.RuleNameExact)
                {
                    sql.Append(" AND RuleName = @rn COLLATE NOCASE");
                    ps.Add(SqliteHelper.P("@rn", condition.RuleName.Trim()));
                }
                else
                {
                    sql.Append(" AND RuleName LIKE @rn");
                    ps.Add(SqliteHelper.P("@rn", "%" + condition.RuleName.Trim() + "%"));
                }
            }
            if (condition.ExecutionSource.HasValue)
            {
                sql.Append(" AND ExecutionSource = @src");
                ps.Add(SqliteHelper.P("@src", (int)condition.ExecutionSource.Value));
            }
        }

        /// <summary>
        /// 起止是不是「同一天」（v2.9.11，供 <see cref="AppendWhere"/> 决定写等值还是写区间）。
        /// 只认两端都有值且日期相同；界面上两个日期框都是纯日期（`Value.Date`），
        /// 但这里仍按 `.Date` 比较，免得将来有人给上界带上时分秒时被误判成同一天。
        /// </summary>
        private static bool IsSingleDay(QueryCondition condition)
        {
            if (!condition.BusinessDateFrom.HasValue || !condition.BusinessDateTo.HasValue) return false;
            return condition.BusinessDateFrom.Value.Date == condition.BusinessDateTo.Value.Date;
        }

        /// <summary>拼装 ORDER BY（字段走白名单，避免拼接注入）</summary>
        private static string OrderByClause(QueryCondition condition)
        {
            string col;
            switch ((condition.SortColumn ?? string.Empty).Trim())
            {
                case "BusinessDate": col = "BusinessDate"; break;
                case "TaskName": col = "TaskName"; break;
                case "RuleName": col = "RuleName"; break;
                case "Content": col = "Content"; break;
                case "ExecTime": col = "ExecTime"; break;
                case "ExecutionSource": col = "ExecutionSource"; break;
                case "ElapsedMs": col = "ElapsedMs"; break;
                default: col = "Id"; break;
            }
            string dir = condition.SortDescending ? " DESC" : " ASC";
            // 附加 Id 作为次级排序，保证分页结果稳定
            return col == "Id"
                ? " ORDER BY Id" + dir
                : " ORDER BY " + col + dir + ", Id DESC";
        }

        public long Insert(RouteLogEntry entry)
        {
            return SqliteHelper.ExecuteInsert(Db,
                "INSERT INTO RouteLog(BusinessDate, TaskName, RuleName, Content, ExecTime, ExecutionSource, FileCount, FailCount, ElapsedMs) VALUES(@bd, @tn, @rn, @ct, @et, @src, @fc, @fl, @el); SELECT last_insert_rowid();",
                SqliteHelper.P("@bd", entry.BusinessDate ?? string.Empty),
                SqliteHelper.P("@tn", entry.TaskName ?? string.Empty),
                SqliteHelper.P("@rn", entry.RuleName ?? string.Empty),
                SqliteHelper.P("@ct", entry.Content ?? string.Empty),
                SqliteHelper.P("@et", entry.ExecTime.ToString("yyyy-MM-dd HH:mm:ss.fff")),
                SqliteHelper.P("@src", (int)entry.ExecutionSource),
                SqliteHelper.P("@fc", entry.FileCount),
                SqliteHelper.P("@fl", entry.FailCount),
                SqliteHelper.P("@el", entry.ElapsedMs));
        }

        /// <summary>
        /// 按任务汇总（v2.7）：时间范围等条件与日志列表一致，把逐条日志聚合成每个任务一行。
        /// 统计口径：执行次数 = 日志条数；处理文件数 / 失败操作数 = 各次执行的 FileCount / FailCount 之和。
        /// 老库（v2.7 之前写入的记录）这两列为 0，因此历史区间的数字会偏小 —— 这是刻意的，
        /// 不去解析 Content 猜数字（口径不唯一，猜出来更容易误导）。
        /// </summary>
        public List<TaskLogSummary> GetTaskSummary(QueryCondition condition)
        {
            var sql = new StringBuilder(
                "SELECT TaskName, COUNT(1) AS ExecCount, IFNULL(SUM(FileCount),0) AS FileCount," +
                " IFNULL(SUM(FailCount),0) AS FailCount, MAX(ExecTime) AS LastExecTime" +
                " FROM RouteLog WHERE 1=1");
            var ps = new List<System.Data.SQLite.SQLiteParameter>();
            AppendWhere(sql, ps, condition);
            sql.Append(" GROUP BY TaskName ORDER BY ExecCount DESC, TaskName COLLATE NOCASE");

            return SqliteHelper.QueryList(Db, sql.ToString(), delegate (System.Data.DataRow row)
            {
                return new TaskLogSummary
                {
                    TaskName = SqliteHelper.ToStr(row["TaskName"]),
                    ExecCount = SqliteHelper.ToInt(row["ExecCount"]),
                    FileCount = SqliteHelper.ToInt(row["FileCount"]),
                    FailCount = SqliteHelper.ToInt(row["FailCount"]),
                    LastExecTime = SqliteHelper.ToDate(row["LastExecTime"])
                };
            }, ps.ToArray());
        }

        /// <summary>
        /// 按「空闲页占比」决定是否收缩日志库（v2.7）。
        ///
        /// SQLite 的 DELETE 只把页标成空闲，**文件不会变小**；7×24 跑一年，RouterLog.db 会一直
        /// 占着历史峰值的体积。这里在每日清理之后（0 点低峰）统计一次空闲页占比，
        /// 超过阈值才 VACUUM（VACUUM 会重写整个库、期间独占），避免每次都白跑一趟。
        /// </summary>
        /// <param name="freePagePercent">空闲页占比达到多少才收缩（默认 20%）</param>
        /// <returns>真正执行了 VACUUM 返回 true</returns>
        public bool TryShrink(int freePagePercent = 20)
        {
            try
            {
                long pages = SqliteHelper.ToLong(SqliteHelper.ExecuteScalar(Db, "PRAGMA page_count;"));
                long free = SqliteHelper.ToLong(SqliteHelper.ExecuteScalar(Db, "PRAGMA freelist_count;"));
                if (pages <= 0 || free <= 0) return false;

                long percent = free * 100 / pages;
                if (percent < freePagePercent) return false;

                SqliteHelper.ExecuteNonQuery(Db, "VACUUM;");
                FileRouter.Core.Logging.LogService.Info(
                    "日志库已收缩（VACUUM）：空闲页 {0}/{1}（{2}%），文件已归还磁盘", free, pages, percent);
                return true;
            }
            catch (Exception ex)
            {
                // 收缩失败绝不影响清理主流程（库被占用 / 只读 / 磁盘满都只是「这次没缩」）
                FileRouter.Core.Logging.LogService.Warn("日志库收缩失败（不影响使用）：{0}", ex.Message);
                return false;
            }
        }

        /// <summary>获取所有出现过的任务名称（用于查询条件下拉）</summary>
        public List<string> GetDistinctTaskNames()
        {
            return SqliteHelper.QueryList(Db,
                "SELECT DISTINCT TaskName FROM RouteLog WHERE TaskName <> '' ORDER BY TaskName",
                delegate (System.Data.DataRow row) { return SqliteHelper.ToStr(row["TaskName"]); });
        }

        public List<string> GetDistinctRuleNames()
        {
            return SqliteHelper.QueryList(Db,
                "SELECT DISTINCT RuleName FROM RouteLog WHERE RuleName <> '' ORDER BY RuleName",
                delegate (System.Data.DataRow row) { return SqliteHelper.ToStr(row["RuleName"]); });
        }

        /// <summary>删除指定业务日期之前的日志，返回删除条数</summary>
        public int DeleteBefore(DateTime cutoffDate)
        {
            return SqliteHelper.ExecuteNonQuery(Db,
                "DELETE FROM RouteLog WHERE BusinessDate < @d",
                SqliteHelper.P("@d", cutoffDate.ToString("yyyy-MM-dd")));
        }

        /// <summary>清空全部日志</summary>
        public int DeleteAll()
        {
            return SqliteHelper.ExecuteNonQuery(Db, "DELETE FROM RouteLog;");
        }

        /// <summary>保留最近 N 天的日志</summary>
        public int PurgeByRetentionDays(int retentionDays)
        {
            // 0 = 永久保留，不做任何清理；负数视为配置异常，回退到默认 60 天
            if (retentionDays == 0) return 0;
            if (retentionDays < 0) retentionDays = 60;
            DateTime cutoff = DateTime.Today.AddDays(-retentionDays + 1);
            return DeleteBefore(cutoff);
        }

        public long Count()
        {
            return SqliteHelper.ToLong(SqliteHelper.ExecuteScalar(Db, "SELECT COUNT(1) FROM RouteLog;"));
        }

        private static RouteLogEntry Map(System.Data.DataRow row)
        {
            var entry = new RouteLogEntry
            {
                Id = SqliteHelper.ToLong(row["Id"]),
                BusinessDate = SqliteHelper.ToStr(row["BusinessDate"]),
                TaskName = SqliteHelper.ToStr(row["TaskName"]),
                RuleName = SqliteHelper.ToStr(row["RuleName"]),
                Content = SqliteHelper.ToStr(row["Content"]),
                ExecTime = SqliteHelper.ToDate(row["ExecTime"]),
                // v2.7：成功文件数 / 失败操作数（老库升级后这两个列默认 0）
                FileCount = SqliteHelper.ToInt(row["FileCount"]),
                FailCount = SqliteHelper.ToInt(row["FailCount"]),
                // v2.9.7：耗时（老记录默认 0 → 展示「-」）
                ElapsedMs = SqliteHelper.ToInt(row["ElapsedMs"])
            };
            // v2.5.4：执行来源细分后直接还原枚举值（旧库里只存 0/1，天然兼容）；
            // 遇到无法识别的值（例如降级回旧版本后又被写脏的数据）一律按「自动执行」兜底。
            int src = SqliteHelper.ToInt(row["ExecutionSource"]);
            entry.ExecutionSource = Enum.IsDefined(typeof(ExecutionSource), src)
                ? (ExecutionSource)src
                : ExecutionSource.Auto;
            return entry;
        }
    }
}
