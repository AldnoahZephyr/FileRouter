using System;
using System.Collections.Generic;
using System.Data.SQLite;
using FileRouter.Common;
using FileRouter.Models;

namespace FileRouter.Data
{
    /// <summary>监控任务仓储</summary>
    public class MonitorTaskRepository
    {
        public List<MonitorTask> Query(string taskName, int statusFilter)
        {
            return Query(null, taskName, statusFilter, null, false, 0, 0);
        }

        /// <summary>
        /// 按条件查询任务列表（支持排序与分页）。
        /// pageSize &lt;= 0 表示不分页返回全部。
        /// </summary>
        public List<MonitorTask> Query(string taskName, int statusFilter,
            string sortColumn, bool sortDescending, int pageSize, int offset)
        {
            return Query(null, taskName, statusFilter, sortColumn, sortDescending, pageSize, offset);
        }

        /// <summary>
        /// 按条件查询任务列表（v2.7 增加「分组」筛选，位于任务名称之前）。
        /// <paramref name="groupName"/> 为空 = 不按分组筛选；等于「未分组」时匹配分组为空的任务。
        /// </summary>
        public List<MonitorTask> Query(string groupName, string taskName, int statusFilter,
            string sortColumn, bool sortDescending, int pageSize, int offset)
        {
            var sql = new System.Text.StringBuilder(
                "SELECT Id, TaskName, Remark, GroupName, PeriodType, DayMode, WeekOptionCodes, MonthOptionCodes, StartTime, EndTime, MonitorMode, IntervalSeconds, Status, AutoRunOnStart, AutoRunOnEnd, BusinessDateOffset, BusinessDateOffsetMode, CalendarKind FROM MonitorTask WHERE 1=1");
            var ps = new List<SQLiteParameter>();
            AppendFilter(sql, ps, groupName, taskName, statusFilter);
            sql.Append(OrderByClause(sortColumn, sortDescending));

            if (pageSize > 0)
            {
                sql.Append(" LIMIT " + pageSize);
                if (offset > 0) sql.Append(" OFFSET " + offset);
            }

            var list = SqliteHelper.QueryList(sql.ToString(), Map, ps.ToArray());
            // 规则引用一次查完再归组（原来是每个任务各查一次）
            LoadRuleIdsBatch(list);
            return list;
        }

        /// <summary>统计符合条件的任务总数（分页用）</summary>
        public int Count(string taskName, int statusFilter)
        {
            return Count(null, taskName, statusFilter);
        }

        /// <summary>统计符合条件的任务总数（v2.7 支持分组筛选，分页用）</summary>
        public int Count(string groupName, string taskName, int statusFilter)
        {
            var sql = new System.Text.StringBuilder("SELECT COUNT(1) FROM MonitorTask WHERE 1=1");
            var ps = new List<SQLiteParameter>();
            AppendFilter(sql, ps, groupName, taskName, statusFilter);
            return SqliteHelper.ToInt(SqliteHelper.ExecuteScalar(sql.ToString(), ps.ToArray()));
        }

        private static void AppendFilter(System.Text.StringBuilder sql, List<SQLiteParameter> ps,
            string groupName, string taskName, int statusFilter)
        {
            if (!string.IsNullOrWhiteSpace(groupName))
            {
                // 「未分组」是个界面口径（库里存的是空串），因此单独翻译成空分组条件
                string g = groupName.Trim();
                if (string.Equals(g, MonitorTask.UngroupedGroupName, StringComparison.Ordinal))
                {
                    sql.Append(" AND IFNULL(TRIM(GroupName),'') = ''");
                }
                else
                {
                    sql.Append(" AND GroupName = @g COLLATE NOCASE");
                    ps.Add(SqliteHelper.P("@g", g));
                }
            }
            if (!string.IsNullOrWhiteSpace(taskName))
            {
                sql.Append(" AND TaskName LIKE @n");
                ps.Add(SqliteHelper.P("@n", "%" + taskName.Trim() + "%"));
            }
            if (statusFilter >= 0)
            {
                sql.Append(" AND Status = @s");
                ps.Add(SqliteHelper.P("@s", statusFilter));
            }
        }

        /// <summary>
        /// 取所有出现过的分组名（去空白、去重、忽略大小写，按名称排序）。用于查询条件下的分组下拉。
        /// 空分组不入列表（界面用「未分组」表示）。
        /// </summary>
        public List<string> GetDistinctGroupNames()
        {
            var list = SqliteHelper.QueryList(
                "SELECT DISTINCT GroupName FROM MonitorTask WHERE IFNULL(TRIM(GroupName),'') <> '' ORDER BY GroupName COLLATE NOCASE",
                delegate (System.Data.DataRow row) { return SqliteHelper.ToStr(row["GroupName"]).Trim(); });

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<string>();
            foreach (string g in list)
            {
                if (g.Length == 0 || !seen.Add(g)) continue;
                result.Add(g);
            }
            return result;
        }

        /// <summary>拼装 ORDER BY（字段走白名单，避免拼接注入）</summary>
        private static string OrderByClause(string sortColumn, bool sortDescending)
        {
            if (string.IsNullOrWhiteSpace(sortColumn))
            {
                // 默认排序：状态（启用 > 停用）→ ID（倒序）
                return " ORDER BY Status DESC, Id DESC";
            }

            string col;
            switch (sortColumn.Trim())
            {
                case "Id": col = "Id"; break;
                case "TaskName": col = "TaskName COLLATE NOCASE"; break;
                // v2.6.3：v2.6 新加的「分组」列此前漏了白名单，落 default 按 Id 排 ——
                // 表头箭头亮了、列表也重载了，顺序却与所点列无关。
                case "GroupName": col = "GroupName COLLATE NOCASE"; break;
                case "Remark": col = "Remark COLLATE NOCASE"; break;
                case "PeriodType": col = "PeriodType"; break;
                case "StartTime": col = "StartTime"; break;
                case "EndTime": col = "EndTime"; break;
                case "MonitorMode": col = "MonitorMode"; break;
                case "BusinessDateOffset": col = "BusinessDateOffset"; break;
                // 「规则数」不是表里的列，用关联子查询算出来排（与界面上的 RuleIds.Count 同口径）
                case "RuleCount": col = "(SELECT COUNT(1) FROM TaskRuleRef tr WHERE tr.TaskId = MonitorTask.Id)"; break;
                case "Status": col = "Status"; break;
                default: col = "Id"; break;
            }
            string dir = sortDescending ? " DESC" : " ASC";
            return " ORDER BY " + col + dir + ", Id DESC";
        }

        public List<MonitorTask> GetAll()
        {
            return Query(null, -1);
        }

        public List<MonitorTask> GetEnabled()
        {
            return Query(null, (int)EnableStatus.Enabled);
        }

        public MonitorTask GetById(long id)
        {
            var list = SqliteHelper.QueryList(
                "SELECT Id, TaskName, Remark, GroupName, PeriodType, DayMode, WeekOptionCodes, MonthOptionCodes, StartTime, EndTime, MonitorMode, IntervalSeconds, Status, AutoRunOnStart, AutoRunOnEnd, BusinessDateOffset, BusinessDateOffsetMode, CalendarKind FROM MonitorTask WHERE Id = @id",
                Map, SqliteHelper.P("@id", id));
            if (list.Count == 0) return null;
            LoadRuleIds(list[0]);
            return list[0];
        }

        public bool ExistsName(string taskName, long excludeId)
        {
            object o = SqliteHelper.ExecuteScalar(
                "SELECT COUNT(1) FROM MonitorTask WHERE TaskName = @n COLLATE NOCASE AND Id <> @id",
                SqliteHelper.P("@n", taskName), SqliteHelper.P("@id", excludeId));
            return SqliteHelper.ToLong(o) > 0;
        }

        private static MonitorTask Map(System.Data.DataRow row)
        {
            var t = new MonitorTask
            {
                Id = SqliteHelper.ToLong(row["Id"]),
                TaskName = SqliteHelper.ToStr(row["TaskName"]),
                Remark = SqliteHelper.ToStr(row["Remark"]),
                GroupName = SqliteHelper.ToStr(row["GroupName"]),
                PeriodType = (PeriodType)SqliteHelper.ToInt(row["PeriodType"]),
                DayMode = (DayMode)SqliteHelper.ToInt(row["DayMode"]),
                StartTime = SqliteHelper.ToTimeSpan(row["StartTime"]),
                EndTime = SqliteHelper.ToTimeSpan(row["EndTime"]),
                MonitorMode = (MonitorMode)SqliteHelper.ToInt(row["MonitorMode"]),
                IntervalSeconds = SqliteHelper.ToInt(row["IntervalSeconds"]),
                Status = (EnableStatus)SqliteHelper.ToInt(row["Status"]),
                AutoRunOnStart = SqliteHelper.ToBool(row["AutoRunOnStart"]),
                AutoRunOnEnd = SqliteHelper.ToBool(row["AutoRunOnEnd"]),
                BusinessDateOffset = SqliteHelper.ToInt(row["BusinessDateOffset"]),
                BusinessDateOffsetMode = (BusinessDateOffsetMode)SqliteHelper.ToInt(row["BusinessDateOffsetMode"]),
                // v2.9：日历（0 = 交易所）。老库补列默认 0，升级后既有任务不变。
                CalendarKind = (CalendarKind)SqliteHelper.ToInt(row["CalendarKind"])
            };
            t.WeekOptionCodes = ParseCodes(SqliteHelper.ToStr(row["WeekOptionCodes"]));
            t.MonthOptionCodes = ParseCodes(SqliteHelper.ToStr(row["MonthOptionCodes"]));
            return t;
        }

        private void LoadRuleIds(MonitorTask task)
        {
            if (task == null) return;
            LoadRuleIdsBatch(new List<MonitorTask> { task });
        }

        /// <summary>
        /// 一次性把一批任务引用的规则 Id 全部载入（按 TaskId 归组）。
        /// 与规则子表同理：原来是每个任务各查一次，任务一多就是几十次连接。
        /// </summary>
        private void LoadRuleIdsBatch(List<MonitorTask> tasks)
        {
            if (tasks == null || tasks.Count == 0) return;

            var map = new Dictionary<long, MonitorTask>();
            foreach (MonitorTask t in tasks)
            {
                t.RuleIds.Clear();
                map[t.Id] = t;
            }

            foreach (long[] chunk in SqliteHelper.ChunkIds(map.Keys))
            {
                SQLiteParameter[] ps;
                string inList = SqliteHelper.InList(chunk, out ps);
                var refs = SqliteHelper.QueryList(
                    "SELECT TaskId, RuleId FROM TaskRuleRef WHERE TaskId IN (" + inList + ") ORDER BY Id",
                    delegate (System.Data.DataRow row)
                    {
                        return new long[] { SqliteHelper.ToLong(row["TaskId"]), SqliteHelper.ToLong(row["RuleId"]) };
                    }, ps);
                foreach (long[] pair in refs)
                {
                    MonitorTask owner;
                    if (map.TryGetValue(pair[0], out owner)) owner.RuleIds.Add(pair[1]);
                }
            }
        }

        private static List<int> ParseCodes(string s)
        {
            var list = new List<int>();
            if (string.IsNullOrWhiteSpace(s)) return list;
            foreach (string part in s.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int v;
                if (int.TryParse(part.Trim(), out v)) list.Add(v);
            }
            return list;
        }

        private static string JoinCodes(List<int> codes)
        {
            if (codes == null || codes.Count == 0) return string.Empty;
            return string.Join(",", codes);
        }

        public long Insert(MonitorTask task)
        {
            long id = 0;
            SqliteHelper.ExecuteInTransaction(delegate (SQLiteConnection conn, SQLiteTransaction tran)
            {
                using (var cmd = new SQLiteCommand(
                    @"INSERT INTO MonitorTask(TaskName, Remark, GroupName, PeriodType, DayMode, WeekOptionCodes, MonthOptionCodes, StartTime, EndTime, MonitorMode, IntervalSeconds, Status, AutoRunOnStart, AutoRunOnEnd, BusinessDateOffset, BusinessDateOffsetMode, CalendarKind)
                      VALUES(@n, @rm, @gn, @pt, @dm, @wk, @mo, @st, @et, @mm, @iv, @sta, @ars, @are, @bdo, @bom, @cal); SELECT last_insert_rowid();", conn, tran))
                {
                    FillParams(cmd, task);
                    id = SqliteHelper.ToLong(cmd.ExecuteScalar());
                }
                InsertRefs(conn, tran, task, id);
            });
            task.Id = id;
            return id;
        }

        public void Update(MonitorTask task)
        {
            SqliteHelper.ExecuteInTransaction(delegate (SQLiteConnection conn, SQLiteTransaction tran)
            {
                using (var cmd = new SQLiteCommand(
                    @"UPDATE MonitorTask SET TaskName=@n, Remark=@rm, GroupName=@gn, PeriodType=@pt, DayMode=@dm, WeekOptionCodes=@wk,
                      MonthOptionCodes=@mo, StartTime=@st, EndTime=@et, MonitorMode=@mm, IntervalSeconds=@iv, Status=@sta,
                      AutoRunOnStart=@ars, AutoRunOnEnd=@are, BusinessDateOffset=@bdo, BusinessDateOffsetMode=@bom,
                      CalendarKind=@cal
                      WHERE Id=@id", conn, tran))
                {
                    FillParams(cmd, task);
                    cmd.Parameters.AddWithValue("@id", task.Id);
                    cmd.ExecuteNonQuery();
                }
                using (var cmd = new SQLiteCommand("DELETE FROM TaskRuleRef WHERE TaskId = @t", conn, tran))
                {
                    cmd.Parameters.AddWithValue("@t", task.Id);
                    cmd.ExecuteNonQuery();
                }
                InsertRefs(conn, tran, task, task.Id);
            });
        }

        public void UpdateStatus(long id, EnableStatus status)
        {
            SqliteHelper.ExecuteNonQuery("UPDATE MonitorTask SET Status = @s WHERE Id = @id",
                SqliteHelper.P("@s", (int)status), SqliteHelper.P("@id", id));
        }

        /// <summary>批量更新状态（单事务）</summary>
        public void UpdateStatusMany(IEnumerable<long> ids, EnableStatus status)
        {
            var list = new List<long>(ids);
            if (list.Count == 0) return;
            SqliteHelper.ExecuteInTransaction(delegate (SQLiteConnection conn, SQLiteTransaction tran)
            {
                foreach (long id in list)
                {
                    using (var cmd = new SQLiteCommand("UPDATE MonitorTask SET Status = @s WHERE Id = @id", conn, tran))
                    {
                        cmd.Parameters.AddWithValue("@s", (int)status);
                        cmd.Parameters.AddWithValue("@id", id);
                        cmd.ExecuteNonQuery();
                    }
                }
            });
        }

        public void Delete(long id)
        {
            DeleteMany(new[] { id });
        }

        /// <summary>批量删除任务及其规则引用（单事务）</summary>
        public void DeleteMany(IEnumerable<long> ids)
        {
            var list = new List<long>(ids);
            if (list.Count == 0) return;
            SqliteHelper.ExecuteInTransaction(delegate (SQLiteConnection conn, SQLiteTransaction tran)
            {
                foreach (long id in list)
                {
                    using (var cmd = new SQLiteCommand("DELETE FROM TaskRuleRef WHERE TaskId = @t", conn, tran))
                    {
                        cmd.Parameters.AddWithValue("@t", id);
                        cmd.ExecuteNonQuery();
                    }
                    using (var cmd = new SQLiteCommand("DELETE FROM MonitorTask WHERE Id = @t", conn, tran))
                    {
                        cmd.Parameters.AddWithValue("@t", id);
                        cmd.ExecuteNonQuery();
                    }
                }
            });
        }

        /// <summary>查询引用了指定规则的已启用任务（用于规则停用校验）</summary>
        public List<MonitorTask> GetEnabledTasksByRule(long ruleId)
        {
            var list = SqliteHelper.QueryList(
                @"SELECT t.Id, t.TaskName, t.Remark, t.GroupName, t.PeriodType, t.DayMode, t.WeekOptionCodes, t.MonthOptionCodes, t.StartTime, t.EndTime, t.MonitorMode, t.IntervalSeconds, t.Status, t.AutoRunOnStart, t.AutoRunOnEnd, t.BusinessDateOffset, t.BusinessDateOffsetMode, t.CalendarKind
                  FROM MonitorTask t INNER JOIN TaskRuleRef r ON r.TaskId = t.Id
                  WHERE r.RuleId = @rid AND t.Status = 1",
                Map, SqliteHelper.P("@rid", ruleId));
            return list;
        }

        /// <summary>查询任务中引用了停用规则的名称列表（用于任务启用校验）</summary>
        public List<string> GetDisabledRuleNamesInTask(long taskId, string taskName)
        {
            return SqliteHelper.QueryList(
                @"SELECT r.RuleName FROM RouteRule r
                  WHERE r.Status = 0 AND r.Id IN (SELECT RuleId FROM TaskRuleRef WHERE TaskId = @tid)",
                delegate (System.Data.DataRow row) { return SqliteHelper.ToStr(row["RuleName"]); },
                SqliteHelper.P("@tid", taskId));
        }

        /// <summary>
        /// 查询任务下所有规则（含停用），**按任务里引用的顺序**返回（顺序即执行顺序）。
        ///
        /// ⚠ v2.6.3 修正：原实现是
        ///   `WHERE Id IN (SELECT RuleId FROM TaskRuleRef WHERE TaskId=@tid) ORDER BY Id`，
        ///   排的是 **RouteRule.Id**（规则的创建顺序），与中间表里的引用顺序毫无关系，
        ///   而且 `IN (子查询)` 本身也不保序。结果就是【任务设置】列表里点【执行】时，
        ///   规则按创建顺序跑，而自动执行走 <c>task.RuleIds</c>（中间表 Id 顺序）——
        ///   对「前一条规则把源文件移走、后一条依赖它」这种链式配置，手动执行会直接失败。
        ///   这里改成 join 中间表并按 tr.Id 排序，与 <see cref="LoadRuleIdsBatch"/> 完全同一口径。
        /// </summary>
        public List<RouteRule> GetRulesOfTask(long taskId)
        {
            var list = SqliteHelper.QueryList(
                @"SELECT r.Id, r.Category1, r.Category2, r.RuleName, r.Remark, r.RuleType, r.SourcePath, r.Status, r.CreateTime, r.UpdateTime
                  FROM RouteRule r INNER JOIN TaskRuleRef tr ON tr.RuleId = r.Id
                  WHERE tr.TaskId = @tid ORDER BY tr.Id",
                delegate (System.Data.DataRow row)
                {
                    return new RouteRule
                    {
                        Id = SqliteHelper.ToLong(row["Id"]),
                        Category1 = SqliteHelper.ToStr(row["Category1"]),
                        Category2 = SqliteHelper.ToStr(row["Category2"]),
                        RuleName = SqliteHelper.ToStr(row["RuleName"]),
                        Remark = SqliteHelper.ToStr(row["Remark"]),
                        RuleType = (RuleType)SqliteHelper.ToInt(row["RuleType"]),
                        SourcePath = SqliteHelper.ToStr(row["SourcePath"]),
                        Status = (EnableStatus)SqliteHelper.ToInt(row["Status"]),
                        CreateTime = SqliteHelper.ToDate(row["CreateTime"]),
                        UpdateTime = SqliteHelper.ToDate(row["UpdateTime"])
                    };
                },
                SqliteHelper.P("@tid", taskId));
            return list;
        }

        private static void FillParams(SQLiteCommand cmd, MonitorTask task)
        {
            cmd.Parameters.AddWithValue("@n", task.TaskName ?? string.Empty);
            cmd.Parameters.AddWithValue("@rm", task.Remark ?? string.Empty);
            cmd.Parameters.AddWithValue("@gn", (task.GroupName ?? string.Empty).Trim());
            cmd.Parameters.AddWithValue("@pt", (int)task.PeriodType);
            cmd.Parameters.AddWithValue("@dm", (int)task.DayMode);
            cmd.Parameters.AddWithValue("@wk", JoinCodes(task.WeekOptionCodes));
            cmd.Parameters.AddWithValue("@mo", JoinCodes(task.MonthOptionCodes));
            cmd.Parameters.AddWithValue("@st", task.StartTime.ToString(@"hh\:mm\:ss"));
            cmd.Parameters.AddWithValue("@et", task.EndTime.ToString(@"hh\:mm\:ss"));
            cmd.Parameters.AddWithValue("@mm", (int)task.MonitorMode);
            cmd.Parameters.AddWithValue("@iv", task.IntervalSeconds);
            cmd.Parameters.AddWithValue("@sta", (int)task.Status);
            cmd.Parameters.AddWithValue("@ars", task.AutoRunOnStart ? 1 : 0);
            cmd.Parameters.AddWithValue("@are", task.AutoRunOnEnd ? 1 : 0);
            cmd.Parameters.AddWithValue("@bdo", task.BusinessDateOffset);
            cmd.Parameters.AddWithValue("@bom", (int)task.BusinessDateOffsetMode);
            cmd.Parameters.AddWithValue("@cal", (int)task.CalendarKind);
        }

        private static void InsertRefs(SQLiteConnection conn, SQLiteTransaction tran, MonitorTask task, long taskId)
        {
            foreach (long rid in task.RuleIds)
            {
                using (var cmd = new SQLiteCommand(
                    "INSERT OR IGNORE INTO TaskRuleRef(TaskId, RuleId) VALUES(@t, @r)", conn, tran))
                {
                    cmd.Parameters.AddWithValue("@t", taskId);
                    cmd.Parameters.AddWithValue("@r", rid);
                    cmd.ExecuteNonQuery();
                }
            }
        }
    }
}
