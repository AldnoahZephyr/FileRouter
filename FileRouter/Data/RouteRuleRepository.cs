using System;
using System.Collections.Generic;
using System.Data.SQLite;
using FileRouter.Common;
using FileRouter.Models;

namespace FileRouter.Data
{
    /// <summary>
    /// 路由规则仓储：负责规则主表 + 文件列表 + 路由目标 + 排除文件的读写。
    /// </summary>
    public class RouteRuleRepository
    {
        #region 查询

        /// <summary>按条件查询规则列表</summary>
        public List<RouteRule> Query(string category1, string category2, string ruleName, int statusFilter)
        {
            return Query(category1, category2, ruleName, statusFilter, -1, null, false, 0, 0);
        }

        /// <summary>按条件查询（v2.8：额外支持「源位置」过滤，sourceKindFilter &lt; 0 表示不限）</summary>
        public List<RouteRule> Query(string category1, string category2, string ruleName, int statusFilter,
            int sourceKindFilter, string sortColumn, bool sortDescending, int pageSize, int offset)
        {
            var sql = new System.Text.StringBuilder(
                "SELECT Id, Category1, Category2, RuleName, Remark, RuleType, SourcePath, SourceKind, RemoteServerId, Status, CreateTime, UpdateTime FROM RouteRule WHERE 1=1");
            var ps = new List<SQLiteParameter>();
            AppendFilter(sql, ps, category1, category2, ruleName, statusFilter, sourceKindFilter);
            sql.Append(OrderByClause(sortColumn, sortDescending));

            if (pageSize > 0)
            {
                sql.Append(" LIMIT " + pageSize);
                if (offset > 0) sql.Append(" OFFSET " + offset);
            }

            var list = SqliteHelper.QueryList(sql.ToString(), MapRule, ps.ToArray());
            LoadChildrenBatch(list);
            FillRemoteServerNames(list);
            return list;
        }

        /// <summary>
        /// 按条件查询规则列表（支持排序与分页）。
        /// pageSize &lt;= 0 表示不分页返回全部。
        /// </summary>
        public List<RouteRule> Query(string category1, string category2, string ruleName, int statusFilter,
            string sortColumn, bool sortDescending, int pageSize, int offset)
        {
            return Query(category1, category2, ruleName, statusFilter, -1, sortColumn, sortDescending, pageSize, offset);
        }

        /// <summary>统计符合条件的规则总数（分页用）</summary>
        public int Count(string category1, string category2, string ruleName, int statusFilter)
        {
            return Count(category1, category2, ruleName, statusFilter, -1);
        }

        /// <summary>统计符合条件的总数（v2.8：支持「源位置」过滤）</summary>
        public int Count(string category1, string category2, string ruleName, int statusFilter, int sourceKindFilter)
        {
            var sql = new System.Text.StringBuilder("SELECT COUNT(1) FROM RouteRule WHERE 1=1");
            var ps = new List<SQLiteParameter>();
            AppendFilter(sql, ps, category1, category2, ruleName, statusFilter, sourceKindFilter);
            return SqliteHelper.ToInt(SqliteHelper.ExecuteScalar(sql.ToString(), ps.ToArray()));
        }

        private static void AppendFilter(System.Text.StringBuilder sql, List<SQLiteParameter> ps,
            string category1, string category2, string ruleName, int statusFilter, int sourceKindFilter)
        {
            if (!string.IsNullOrWhiteSpace(category1))
            {
                sql.Append(" AND Category1 LIKE @c1");
                ps.Add(SqliteHelper.P("@c1", "%" + category1.Trim() + "%"));
            }
            if (!string.IsNullOrWhiteSpace(category2))
            {
                sql.Append(" AND Category2 LIKE @c2");
                ps.Add(SqliteHelper.P("@c2", "%" + category2.Trim() + "%"));
            }
            if (!string.IsNullOrWhiteSpace(ruleName))
            {
                sql.Append(" AND RuleName LIKE @rn");
                ps.Add(SqliteHelper.P("@rn", "%" + ruleName.Trim() + "%"));
            }
            if (statusFilter >= 0)
            {
                sql.Append(" AND Status = @st");
                ps.Add(SqliteHelper.P("@st", statusFilter));
            }
            if (sourceKindFilter >= 0)
            {
                sql.Append(" AND SourceKind = @sk");
                ps.Add(SqliteHelper.P("@sk", sourceKindFilter));
            }
        }

        /// <summary>拼装 ORDER BY（字段走白名单，避免拼接注入）</summary>
        private static string OrderByClause(string sortColumn, bool sortDescending)
        {
            if (string.IsNullOrWhiteSpace(sortColumn))
            {
                // 默认排序：状态（启用 > 停用）→ 分类一（升序）→ 分类二（升序）→ ID（倒序）
                return " ORDER BY Status DESC, Category1 COLLATE NOCASE ASC, Category2 COLLATE NOCASE ASC, Id DESC";
            }

            string col;
            switch (sortColumn.Trim())
            {
                case "Id": col = "Id"; break;
                case "Category1": col = "Category1 COLLATE NOCASE"; break;
                case "Category2": col = "Category2 COLLATE NOCASE"; break;
                case "RuleName": col = "RuleName COLLATE NOCASE"; break;
                case "Remark": col = "Remark COLLATE NOCASE"; break;
                case "RuleType": col = "RuleType"; break;
                case "SourcePath": col = "SourcePath COLLATE NOCASE"; break;
                // 「路由数」不是表里的列，用关联子查询算（与界面上的 Targets.Count 同口径）
                case "TargetCount": col = "(SELECT COUNT(1) FROM RouteTarget rt WHERE rt.RuleId = RouteRule.Id)"; break;
                case "Status": col = "Status"; break;
                case "UpdateTime": col = "UpdateTime"; break;
                default: col = "Id"; break;
            }
            string dir = sortDescending ? " DESC" : " ASC";
            return " ORDER BY " + col + dir + ", Id DESC";
        }

        /// <summary>获取全部规则（含子表）</summary>
        public List<RouteRule> GetAll()
        {
            return Query(null, null, null, -1);
        }

        /// <summary>获取启用状态的规则（含子表）</summary>
        public List<RouteRule> GetEnabled()
        {
            return Query(null, null, null, (int)EnableStatus.Enabled);
        }

        public RouteRule GetById(long id)
        {
            var list = SqliteHelper.QueryList(
                "SELECT Id, Category1, Category2, RuleName, Remark, RuleType, SourcePath, SourceKind, RemoteServerId, Status, CreateTime, UpdateTime FROM RouteRule WHERE Id = @id",
                delegate (System.Data.DataRow row) { return MapRule(row); },
                SqliteHelper.P("@id", id));
            if (list.Count == 0) return null;
            LoadChildrenBatch(list);
            FillRemoteServerNames(list);
            return list[0];
        }

        /// <summary>
        /// 按 Id 集合批量取规则（含子表）。
        ///
        /// 用于「任务编辑窗载入它引用的规则」这类场景：一个任务下挂 12 条规则时，
        /// 原来要 12 次 GetById（每次 3+N 条 SQL），现在是固定的 4 条 SQL。
        /// 返回顺序为 Id 升序，调用方若需要保持配置顺序请自行按 Id 重排。
        /// </summary>
        public List<RouteRule> GetByIds(IEnumerable<long> ids)
        {
            var idList = new List<long>(ids ?? new long[0]);
            if (idList.Count == 0) return new List<RouteRule>();

            var result = new List<RouteRule>();
            foreach (long[] chunk in SqliteHelper.ChunkIds(idList))
            {
                SQLiteParameter[] ps;
                string inList = SqliteHelper.InList(chunk, out ps);
                result.AddRange(SqliteHelper.QueryList(
                    "SELECT Id, Category1, Category2, RuleName, Remark, RuleType, SourcePath, SourceKind, RemoteServerId, Status, CreateTime, UpdateTime " +
                    "FROM RouteRule WHERE Id IN (" + inList + ") ORDER BY Id",
                    delegate (System.Data.DataRow row) { return MapRule(row); }, ps));
            }

            LoadChildrenBatch(result);
            FillRemoteServerNames(result);
            return result;
        }

        /// <summary>
        /// 填充「远程服务器名称」（v2.8，仅界面展示用）。
        /// 规则表只存 RemoteServerId，列表要显示服务器名，这里一次批量查出来，
        /// 避免每行各查一次；服务器被删掉的脏引用会被 <see cref="RemoteServerRepository.ClearDanglingReferences"/> 清掉。
        /// </summary>
        private static void FillRemoteServerNames(List<RouteRule> rules)
        {
            if (rules == null || rules.Count == 0) return;

            var ids = new List<long>();
            foreach (RouteRule r in rules)
            {
                if (r.IsRemote && r.RemoteServerId > 0 && !ids.Contains(r.RemoteServerId)) ids.Add(r.RemoteServerId);
            }
            if (ids.Count == 0) return;

            var map = new Dictionary<long, string>();
            foreach (long[] chunk in SqliteHelper.ChunkIds(ids))
            {
                SQLiteParameter[] ps;
                string inList = SqliteHelper.InList(chunk, out ps);
                System.Data.DataTable table = SqliteHelper.Query(
                    "SELECT Id, Name FROM RemoteServer WHERE Id IN (" + inList + ")", ps);
                foreach (System.Data.DataRow row in table.Rows)
                {
                    map[SqliteHelper.ToLong(row["Id"])] = SqliteHelper.ToStr(row["Name"]);
                }
            }

            foreach (RouteRule r in rules)
            {
                string name;
                if (r.IsRemote && map.TryGetValue(r.RemoteServerId, out name)) r.RemoteServerName = name;
            }
        }

        /// <summary>判断规则名是否重复（排除指定 Id）</summary>
        public bool ExistsName(string ruleName, long excludeId)
        {
            object o = SqliteHelper.ExecuteScalar(
                "SELECT COUNT(1) FROM RouteRule WHERE RuleName = @n COLLATE NOCASE AND Id <> @id",
                SqliteHelper.P("@n", ruleName), SqliteHelper.P("@id", excludeId));
            return SqliteHelper.ToLong(o) > 0;
        }

        /// <summary>统计某个规则下路由目标名称是否重复</summary>
        public static bool ContainsDuplicateTargetName(IEnumerable<RouteTarget> targets, string name, long excludeIndex)
        {
            foreach (var t in targets)
            {
                if (t.Id == excludeIndex) continue;
                if (string.Equals(t.TargetName, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static RouteRule MapRule(System.Data.DataRow row)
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
                SourceKind = (SourceLocation)SqliteHelper.ToInt(row["SourceKind"]),
                RemoteServerId = SqliteHelper.ToLong(row["RemoteServerId"]),
                Status = (EnableStatus)SqliteHelper.ToInt(row["Status"]),
                CreateTime = SqliteHelper.ToDate(row["CreateTime"]),
                UpdateTime = SqliteHelper.ToDate(row["UpdateTime"])
            };
        }

        private void LoadChildren(RouteRule rule)
        {
            if (rule == null) return;
            LoadChildrenBatch(new List<RouteRule> { rule });
        }

        /// <summary>
        /// 一次性把一批规则的子表（文件列表 / 路由目标 / 排除文件）全部载入并按 RuleId / TargetId 归组。
        ///
        /// 这是 v2.1 处理「打开软件卡好几秒、列表与重载也慢」的关键改动：
        /// 原实现是「每条规则分别查 2 次 + 每个路由目标再查 1 次」，
        /// 一二十条规则、每个规则两三个路由目标，就是上百次连接打开 / 查询；
        /// 现在固定为「文件列表 1 次 + 路由目标 1 次 + 排除文件 1 次」（超过 400 个 Id 时才分批）。
        /// </summary>
        private void LoadChildrenBatch(List<RouteRule> rules)
        {
            if (rules == null || rules.Count == 0) return;

            var map = new Dictionary<long, RouteRule>();
            foreach (RouteRule r in rules)
            {
                r.FileItems.Clear();
                r.Targets.Clear();
                map[r.Id] = r;
            }

            // ---- 文件列表 ----
            foreach (long[] chunk in SqliteHelper.ChunkIds(map.Keys))
            {
                SQLiteParameter[] ps;
                string inList = SqliteHelper.InList(chunk, out ps);
                var items = SqliteHelper.QueryList(
                    "SELECT Id, RuleId, FileName, KeepSource FROM RuleFileItem WHERE RuleId IN (" + inList + ") ORDER BY Id",
                    delegate (System.Data.DataRow row)
                    {
                        return new RuleFileItem
                        {
                            Id = SqliteHelper.ToLong(row["Id"]),
                            RuleId = SqliteHelper.ToLong(row["RuleId"]),
                            FileName = SqliteHelper.ToStr(row["FileName"]),
                            KeepSource = SqliteHelper.ToBool(row["KeepSource"])
                        };
                    }, ps);
                foreach (RuleFileItem item in items)
                {
                    RouteRule owner;
                    if (map.TryGetValue(item.RuleId, out owner)) owner.FileItems.Add(item);
                }
            }

            // ---- 路由目标 ----
            var targetOwner = new Dictionary<long, RouteTarget>();
            foreach (long[] chunk in SqliteHelper.ChunkIds(map.Keys))
            {
                SQLiteParameter[] ps;
                string inList = SqliteHelper.InList(chunk, out ps);
                var targets = SqliteHelper.QueryList(
                    "SELECT Id, RuleId, TargetName, TargetPath, IsExtract, KeepArchive, FilterMode, SortIndex FROM RouteTarget WHERE RuleId IN (" + inList + ") ORDER BY SortIndex, Id",
                    delegate (System.Data.DataRow row)
                    {
                        return new RouteTarget
                        {
                            Id = SqliteHelper.ToLong(row["Id"]),
                            RuleId = SqliteHelper.ToLong(row["RuleId"]),
                            TargetName = SqliteHelper.ToStr(row["TargetName"]),
                            TargetPath = SqliteHelper.ToStr(row["TargetPath"]),
                            IsExtract = (ExtractOption)SqliteHelper.ToInt(row["IsExtract"]),
                            KeepArchive = SqliteHelper.ToBool(row["KeepArchive"]),
                            FilterMode = (TargetFilterMode)SqliteHelper.ToInt(row["FilterMode"]),
                            SortIndex = SqliteHelper.ToInt(row["SortIndex"])
                        };
                    }, ps);
                foreach (RouteTarget t in targets)
                {
                    RouteRule owner;
                    if (!map.TryGetValue(t.RuleId, out owner)) continue;
                    owner.Targets.Add(t);
                    targetOwner[t.Id] = t;
                }
            }

            // ---- 排除文件 ----
            if (targetOwner.Count == 0) return;
            foreach (long[] chunk in SqliteHelper.ChunkIds(targetOwner.Keys))
            {
                SQLiteParameter[] ps;
                string inList = SqliteHelper.InList(chunk, out ps);
                var excludes = SqliteHelper.QueryList(
                    "SELECT Id, TargetId, FileName FROM TargetExcludeItem WHERE TargetId IN (" + inList + ") ORDER BY Id",
                    delegate (System.Data.DataRow row)
                    {
                        return new TargetExcludeItem
                        {
                            Id = SqliteHelper.ToLong(row["Id"]),
                            TargetId = SqliteHelper.ToLong(row["TargetId"]),
                            FileName = SqliteHelper.ToStr(row["FileName"])
                        };
                    }, ps);
                foreach (TargetExcludeItem e in excludes)
                {
                    RouteTarget owner;
                    if (targetOwner.TryGetValue(e.TargetId, out owner)) owner.ExcludeItems.Add(e);
                }
            }
        }

        #endregion

        #region 写入

        /// <summary>新增规则（含子表），返回新 Id</summary>
        public long Insert(RouteRule rule)
        {
            long id = 0;
            SqliteHelper.ExecuteInTransaction(delegate (SQLiteConnection conn, SQLiteTransaction tran)
            {
                id = InsertRuleRow(conn, tran, rule);
                InsertChildren(conn, tran, rule, id);
            });
            rule.Id = id;
            return id;
        }

        /// <summary>更新规则（含子表）</summary>
        public void Update(RouteRule rule)
        {
            SqliteHelper.ExecuteInTransaction(delegate (SQLiteConnection conn, SQLiteTransaction tran)
            {
                using (var cmd = new SQLiteCommand(
                    @"UPDATE RouteRule SET Category1=@c1, Category2=@c2, RuleName=@rn, Remark=@rk, RuleType=@rt,
                      SourcePath=@sp, SourceKind=@sk, RemoteServerId=@rs, Status=@st, UpdateTime=@ut WHERE Id=@id", conn, tran))
                {
                    cmd.Parameters.AddWithValue("@c1", rule.Category1 ?? string.Empty);
                    cmd.Parameters.AddWithValue("@c2", rule.Category2 ?? string.Empty);
                    cmd.Parameters.AddWithValue("@rn", rule.RuleName ?? string.Empty);
                    cmd.Parameters.AddWithValue("@rk", rule.Remark ?? string.Empty);
                    cmd.Parameters.AddWithValue("@rt", (int)rule.RuleType);
                    cmd.Parameters.AddWithValue("@sp", rule.SourcePath ?? string.Empty);
                    cmd.Parameters.AddWithValue("@sk", (int)rule.SourceKind);
                    cmd.Parameters.AddWithValue("@rs", rule.RemoteServerId);
                    cmd.Parameters.AddWithValue("@st", (int)rule.Status);
                    cmd.Parameters.AddWithValue("@ut", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                    cmd.Parameters.AddWithValue("@id", rule.Id);
                    cmd.ExecuteNonQuery();
                }

                Exec(conn, tran, "DELETE FROM RuleFileItem WHERE RuleId = @r", rule.Id);
                Exec(conn, tran, "DELETE FROM TargetExcludeItem WHERE TargetId IN (SELECT Id FROM RouteTarget WHERE RuleId = @r)", rule.Id);
                Exec(conn, tran, "DELETE FROM RouteTarget WHERE RuleId = @r", rule.Id);

                InsertChildren(conn, tran, rule, rule.Id);
            });
        }

        /// <summary>仅更新状态</summary>
        public void UpdateStatus(long id, EnableStatus status)
        {
            SqliteHelper.ExecuteNonQuery(
                "UPDATE RouteRule SET Status = @s, UpdateTime = @t WHERE Id = @id",
                SqliteHelper.P("@s", (int)status),
                SqliteHelper.P("@t", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")),
                SqliteHelper.P("@id", id));
        }

        /// <summary>批量更新状态（单事务）</summary>
        public void UpdateStatusMany(IEnumerable<long> ids, EnableStatus status)
        {
            var list = new List<long>(ids);
            if (list.Count == 0) return;
            string now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            SqliteHelper.ExecuteInTransaction(delegate (SQLiteConnection conn, SQLiteTransaction tran)
            {
                foreach (long id in list)
                {
                    using (var cmd = new SQLiteCommand(
                        "UPDATE RouteRule SET Status = @s, UpdateTime = @t WHERE Id = @id", conn, tran))
                    {
                        cmd.Parameters.AddWithValue("@s", (int)status);
                        cmd.Parameters.AddWithValue("@t", now);
                        cmd.Parameters.AddWithValue("@id", id);
                        cmd.ExecuteNonQuery();
                    }
                }
            });
        }

        /// <summary>物理删除规则及其子表</summary>
        public void Delete(long id)
        {
            DeleteMany(new[] { id });
        }

        /// <summary>批量物理删除规则、子表与任务引用（单事务）</summary>
        public void DeleteMany(IEnumerable<long> ids)
        {
            var list = new List<long>(ids);
            if (list.Count == 0) return;
            SqliteHelper.ExecuteInTransaction(delegate (SQLiteConnection conn, SQLiteTransaction tran)
            {
                foreach (long id in list)
                {
                    Exec(conn, tran, "DELETE FROM TargetExcludeItem WHERE TargetId IN (SELECT Id FROM RouteTarget WHERE RuleId = @r)", id);
                    Exec(conn, tran, "DELETE FROM RouteTarget WHERE RuleId = @r", id);
                    Exec(conn, tran, "DELETE FROM RuleFileItem WHERE RuleId = @r", id);
                    Exec(conn, tran, "DELETE FROM TaskRuleRef WHERE RuleId = @r", id);
                    Exec(conn, tran, "DELETE FROM RouteRule WHERE Id = @r", id);
                }
            });
        }

        private static long InsertRuleRow(SQLiteConnection conn, SQLiteTransaction tran, RouteRule rule)
        {
            using (var cmd = new SQLiteCommand(
                @"INSERT INTO RouteRule(Category1, Category2, RuleName, Remark, RuleType, SourcePath, SourceKind, RemoteServerId, Status, CreateTime, UpdateTime)
                  VALUES(@c1, @c2, @rn, @rk, @rt, @sp, @sk, @rs, @st, @ct, @ut); SELECT last_insert_rowid();", conn, tran))
            {
                string now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                cmd.Parameters.AddWithValue("@c1", rule.Category1 ?? string.Empty);
                cmd.Parameters.AddWithValue("@c2", rule.Category2 ?? string.Empty);
                cmd.Parameters.AddWithValue("@rn", rule.RuleName ?? string.Empty);
                cmd.Parameters.AddWithValue("@rk", rule.Remark ?? string.Empty);
                cmd.Parameters.AddWithValue("@rt", (int)rule.RuleType);
                cmd.Parameters.AddWithValue("@sp", rule.SourcePath ?? string.Empty);
                cmd.Parameters.AddWithValue("@sk", (int)rule.SourceKind);
                cmd.Parameters.AddWithValue("@rs", rule.RemoteServerId);
                cmd.Parameters.AddWithValue("@st", (int)rule.Status);
                cmd.Parameters.AddWithValue("@ct", now);
                cmd.Parameters.AddWithValue("@ut", now);
                object o = cmd.ExecuteScalar();
                return SqliteHelper.ToLong(o);
            }
        }

        private static void InsertChildren(SQLiteConnection conn, SQLiteTransaction tran, RouteRule rule, long ruleId)
        {
            foreach (var item in rule.FileItems)
            {
                using (var cmd = new SQLiteCommand(
                    "INSERT INTO RuleFileItem(RuleId, FileName, KeepSource) VALUES(@r, @f, @k)", conn, tran))
                {
                    cmd.Parameters.AddWithValue("@r", ruleId);
                    cmd.Parameters.AddWithValue("@f", item.FileName ?? string.Empty);
                    cmd.Parameters.AddWithValue("@k", item.KeepSource ? 1 : 0);
                    cmd.ExecuteNonQuery();
                }
            }

            int sort = 0;
            foreach (var target in rule.Targets)
            {
                long targetId;
                using (var cmd = new SQLiteCommand(
                    @"INSERT INTO RouteTarget(RuleId, TargetName, TargetPath, IsExtract, KeepArchive, FilterMode, SortIndex)
                      VALUES(@r, @n, @p, @e, @k, @f, @s); SELECT last_insert_rowid();", conn, tran))
                {
                    cmd.Parameters.AddWithValue("@r", ruleId);
                    cmd.Parameters.AddWithValue("@n", target.TargetName ?? string.Empty);
                    cmd.Parameters.AddWithValue("@p", target.TargetPath ?? string.Empty);
                    cmd.Parameters.AddWithValue("@e", (int)target.IsExtract);
                    cmd.Parameters.AddWithValue("@k", target.KeepArchive ? 1 : 0);
                    cmd.Parameters.AddWithValue("@f", (int)target.FilterMode);
                    cmd.Parameters.AddWithValue("@s", sort++);
                    targetId = SqliteHelper.ToLong(cmd.ExecuteScalar());
                }
                target.Id = targetId;
                target.RuleId = ruleId;

                foreach (var ex in target.ExcludeItems)
                {
                    using (var cmd = new SQLiteCommand(
                        "INSERT INTO TargetExcludeItem(TargetId, FileName) VALUES(@t, @f)", conn, tran))
                    {
                        cmd.Parameters.AddWithValue("@t", targetId);
                        cmd.Parameters.AddWithValue("@f", ex.FileName ?? string.Empty);
                        cmd.ExecuteNonQuery();
                    }
                }
            }
        }

        private static void Exec(SQLiteConnection conn, SQLiteTransaction tran, string sql, long id)
        {
            using (var cmd = new SQLiteCommand(sql, conn, tran))
            {
                cmd.Parameters.AddWithValue("@r", id);
                cmd.ExecuteNonQuery();
            }
        }

        #endregion

        #region 引用检查（供删除/停用校验使用）

        /// <summary>获取引用了指定规则的已启用任务名称列表</summary>
        public List<string> GetEnabledTaskNamesUsingRule(long ruleId)
        {
            return SqliteHelper.QueryList(
                @"SELECT t.TaskName FROM TaskRuleRef r
                  INNER JOIN MonitorTask t ON t.Id = r.TaskId
                  WHERE r.RuleId = @rid AND t.Status = 1",
                delegate (System.Data.DataRow row) { return SqliteHelper.ToStr(row["TaskName"]); },
                SqliteHelper.P("@rid", ruleId));
        }

        /// <summary>获取引用了指定规则的全部任务名称列表（含停用）</summary>
        public List<string> GetAllTaskNamesUsingRule(long ruleId)
        {
            return SqliteHelper.QueryList(
                @"SELECT t.TaskName FROM TaskRuleRef r
                  INNER JOIN MonitorTask t ON t.Id = r.TaskId
                  WHERE r.RuleId = @rid",
                delegate (System.Data.DataRow row) { return SqliteHelper.ToStr(row["TaskName"]); },
                SqliteHelper.P("@rid", ruleId));
        }

        #endregion
    }
}
