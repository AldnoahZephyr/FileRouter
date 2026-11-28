using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using FileRouter.Common;
using FileRouter.Core.Logging;
using FileRouter.Data;

namespace FileRouterE2E
{
    /// <summary>
    /// 场景 AG（v2.9.11）：日志查询「换一天就报 unable to open database file」。
    ///
    /// 真因不是库坏了，是**排序器要用的临时文件建不出来**：
    /// 查询带 `ORDER BY Id DESC`，匹配行一多，SQLite 就把排序溢写到临时文件；
    /// 临时目录不可用时它抛的是 `SQLITE_CANTOPEN` +「unable to open database file」，
    /// 文案指向数据库文件，实际跟数据库一点关系没有。
    /// 「同一天能查、前一天不能查」只是「这一天的数据量够不够把排序器挤到落盘」的差别
    /// —— 生产现场 Nov 3 是 4 条 / 13 KB，Nov 2 是 283 条 / 1.49 MB，正好跨过落盘那条线。
    ///
    /// 两道防线，这里各钉一遍：
    ///   ① 起止同一天时把 `>= AND <=` 改写成 `=`（索引条目是 (BusinessDate, rowid)，
    ///      反向扫天然满足 Id 降序）—— 排序器整套消失，压根不需要临时文件；
    ///   ② 万一还要排序（跨天、按别的列排），第一次失败后重试会用 `temp_store=MEMORY`，
    ///      绕开临时文件把查询救回来，并在日志里留一条「重试成功」。
    ///
    /// 造故障的办法：`PRAGMA temp_store_directory` 是**进程级全局**，
    /// 先指向一个真目录（它会校验可写，指不存在的目录会被拒），再把这个目录删掉 ——
    /// 之后本进程里所有连接要建临时文件都会失败，效果与「机器临时目录坏了」一致。
    /// 不用子进程是因为本机实时防护会拦 `CreateProcess`（抛「拒绝访问」而进程其实起来了），
    /// 让用例结果变得不可信。
    /// </summary>
    internal static partial class Program
    {
        private const string SortTempDay = "2026-11-02";
        private const string SortTempPrevDay = "2026-11-01";

        private static void CaseAG_SortTempFileAndSingleDay(string root)
        {
            Console.WriteLine("---- 场景 AG：日志查询的排序临时文件 / 单日等值改写（v2.9.11）----");

            string originalPath = SqliteHelper.GetPath(DbKind.Record);
            string originalMain = SqliteHelper.GetPath(DbKind.Main);
            string originalCalendar = SqliteHelper.GetPath(DbKind.Calendar);
            bool hadOriginal = !string.IsNullOrEmpty(originalPath);

            string dir = Path.Combine(root, "ag");
            Directory.CreateDirectory(dir);
            string dbPath = Path.Combine(dir, "RouterLog.db");
            string badTempDir = Path.Combine(dir, "broken_temp");
            bool tempRedirected = false;

            try
            {
                // 建表要走真代码（DbInitializer 一次管三个库），不在这里抄一份 DDL —— 抄了就会漂。
                SqliteHelper.Initialize(DbKind.Main, Path.Combine(dir, "FileRouter.db"));
                SqliteHelper.Initialize(DbKind.Record, dbPath);
                SqliteHelper.Initialize(DbKind.Calendar, Path.Combine(dir, "Calendar.db"));
                DbInitializer.EnsureCreated();

                BuildSortPressureData();

                // ---------- ① 单日改成等值：直接看拼出来的 SQL ----------
                var single = new RouteLogRepository.QueryCondition
                {
                    BusinessDateFrom = DateTime.Parse(SortTempDay),
                    BusinessDateTo = DateTime.Parse(SortTempDay),
                    PageSize = 200
                };
                var multi = new RouteLogRepository.QueryCondition
                {
                    BusinessDateFrom = DateTime.Parse(SortTempPrevDay),
                    BusinessDateTo = DateTime.Parse(SortTempDay),
                    PageSize = 200
                };

                string singleSql, singleArgs, multiSql, multiArgs;
                BuildWhereProbe(single, out singleSql, out singleArgs);
                BuildWhereProbe(multi, out multiSql, out multiArgs);

                Check("AG1 起止同一天时条件写成等值（不再是 >= 加 <=）",
                      singleSql.Contains("BusinessDate = @bd1") && !singleSql.Contains(">= @bd1"),
                      "where=" + singleSql);
                Check("AG2 等值只占一个参数（不会再多带一个上界参数）",
                      singleArgs == "1", "参数个数=" + singleArgs);
                Check("AG3 跨天仍是区间查询（不改语义，两头都含）",
                      multiSql.Contains("BusinessDate >= @bd1") && multiSql.Contains("BusinessDate <= @bd2") &&
                      multiArgs == "2", "where=" + multiSql + " 参数=" + multiArgs);

                // ---------- ② 正常环境：单日查询结果正确、Id 降序、不进重试 ----------
                LogService.Memory.Clear();
                var repo = new RouteLogRepository();
                List<FileRouter.Models.RouteLogEntry> rows = repo.Query(single);
                Check("AG4 单日查询返回 200 行且 Id 严格降序（反向扫索引的顺序与排序一致）",
                      rows.Count == 200 && IsIdDescending(rows),
                      "行数=" + rows.Count + " 首尾=" + FirstLast(rows));

                string normalLog = string.Join("\n", LogService.Memory.Snapshot().ToArray());
                Check("AG5 正常环境下单日查询不产生任何「执行 SQL 失败」（没把正常路径拖进重试）",
                      CountOf(normalLog, "执行 SQL 失败") == 0, Tail(normalLog, 300));

                // ---------- ③ 让临时文件建不出来 ----------
                Directory.CreateDirectory(badTempDir);
                SqliteHelper.ExecuteNonQuery(DbKind.Record,
                    "PRAGMA temp_store_directory='" + badTempDir.Replace("'", "''") + "';");
                tempRedirected = TempRedirected(badTempDir);
                Directory.Delete(badTempDir, true);   // 目录没了 → 建临时文件必然失败

                Check("AG6 已把 SQLite 的临时目录指到一个马上删掉的目录（造故障前提成立）",
                      tempRedirected, "temp_store_directory=" + badTempDir);

                LogService.Memory.Clear();
                List<FileRouter.Models.RouteLogEntry> brokenSingle = repo.Query(single);
                Check("AG7 临时目录不可用时，单日查询一次成功（等值改写后压根不建临时文件）",
                      brokenSingle.Count == 200 && IsIdDescending(brokenSingle) &&
                      CountOf(string.Join("\n", LogService.Memory.Snapshot().ToArray()), "执行 SQL 失败") == 0,
                      "行数=" + brokenSingle.Count + " 首尾=" + FirstLast(brokenSingle));

                LogService.Memory.Clear();
                Exception rangeError = null;
                List<FileRouter.Models.RouteLogEntry> brokenRange = null;
                try { brokenRange = repo.Query(multi); }
                catch (Exception ex) { rangeError = ex; }

                string brokenLog = string.Join("\n", LogService.Memory.Snapshot().ToArray());
                Check("AG8 临时目录不可用时，跨天查询（要排序）靠重试救回来，行数与顺序都对",
                      rangeError == null && brokenRange != null && brokenRange.Count == 200 &&
                      IsIdDescending(brokenRange),
                      rangeError == null
                          ? ("行数=" + (brokenRange == null ? -1 : brokenRange.Count))
                          : (rangeError.GetType().Name + "：" + rangeError.Message));
                Check("AG9 现场是「先失败一次 + 一次重试成功」（说明真的走了兜底那条路）",
                      CountOf(brokenLog, "执行 SQL 失败") >= 1 &&
                      CountOf(brokenLog, "执行 SQL 重试成功") >= 1,
                      "失败=" + CountOf(brokenLog, "执行 SQL 失败") +
                      " 重试成功=" + CountOf(brokenLog, "执行 SQL 重试成功") + " " + Tail(brokenLog, 300));
                // v2.9.13：现场不再打印 TEMP/TMP（那两个值只是环境变量里写的东西，
                // 打出来反而让人误以为程序还在用 —— 生产上就被失效短名误导过）。
                // 现在只报**真正生效的位置**：软件目录 + 探针结果。
                Check("AG10 失败现场带上真正生效的临时目录（软件目录），且不再打印环境变量的 TEMP/TMP",
                      brokenLog.Contains("临时目录") &&
                      brokenLog.Contains(TempWorkspace.Root) &&
                      !brokenLog.Contains("TEMP=") && !brokenLog.Contains("TMP="),
                      Tail(brokenLog, 500));

                // ---------- ④ 还原后不能留下后遗症 ----------
                SqliteHelper.ExecuteNonQuery(DbKind.Record,
                    "PRAGMA temp_store_directory='" + TempWorkspace.Root.Replace("'", "''") + "';");
                tempRedirected = false;

                LogService.Memory.Clear();
                List<FileRouter.Models.RouteLogEntry> restored = repo.Query(multi);
                Check("AG11 临时目录还原后跨天查询恢复正常且不再重试（用例自身没留脏状态）",
                      restored.Count == 200 &&
                      CountOf(string.Join("\n", LogService.Memory.Snapshot().ToArray()), "执行 SQL 失败") == 0,
                      "行数=" + restored.Count);
            }
            finally
            {
                if (tempRedirected)
                {
                    try
                    {
                        SqliteHelper.ExecuteNonQuery(DbKind.Record,
                            "PRAGMA temp_store_directory='" + TempWorkspace.Root.Replace("'", "''") + "';");
                    }
                    catch { }
                }
                if (hadOriginal)
                {
                    try
                    {
                        if (!string.IsNullOrEmpty(originalMain)) SqliteHelper.Initialize(DbKind.Main, originalMain);
                        SqliteHelper.Initialize(DbKind.Record, originalPath);
                        if (!string.IsNullOrEmpty(originalCalendar)) SqliteHelper.Initialize(DbKind.Calendar, originalCalendar);
                    }
                    catch { }
                }
            }
        }

        /// <summary>确认 `temp_store_directory` 真的被改成指定目录了（有的构建会忽略这个 pragma）</summary>
        private static bool TempRedirected(string expected)
        {
            try
            {
                object value = SqliteHelper.ExecuteScalar(DbKind.Record, "PRAGMA temp_store_directory;");
                string text = value == null ? string.Empty : Convert.ToString(value);
                if (string.IsNullOrEmpty(text)) return false;
                return string.Equals(Path.GetFullPath(text).TrimEnd('\\'),
                                     Path.GetFullPath(expected).TrimEnd('\\'),
                                     StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        /// <summary>
        /// 造「排序必须落盘」的数据：两天各 300 条、每条 6 KB，合计约 3.6 MB。
        /// SQLite 排序器默认能用的内存额度只有 1 MB 左右，这个量必然溢写到临时文件。
        /// </summary>
        private static void BuildSortPressureData()
        {
            string content = new string('x', 6000);
            foreach (string day in new string[] { SortTempPrevDay, SortTempDay })
            {
                for (int i = 0; i < 300; i++)
                {
                    SqliteHelper.ExecuteNonQuery(DbKind.Record,
                        "INSERT INTO RouteLog(BusinessDate, TaskName, RuleName, Content, ExecTime, ExecutionSource, FileCount, FailCount, ElapsedMs) " +
                        "VALUES(@bd, @tn, @rn, @ct, @et, 1, 1, 0, 10);",
                        SqliteHelper.P("@bd", day),
                        SqliteHelper.P("@tn", "压测任务"),
                        SqliteHelper.P("@rn", "压测规则" + (i % 5)),
                        SqliteHelper.P("@ct", content),
                        SqliteHelper.P("@et", day + string.Format(" 10:{0:00}:00.000", i % 60)));
                }
            }
        }

        /// <summary>
        /// 用反射调私有的 `AppendWhere`，看真实拼出来的 WHERE。
        /// 断言「拼成什么样」比断言「结果一样」更直接：等值改写一旦被改回区间，
        /// 结果照样正确，只有 SQL 文本能发现（这正是这次 bug 的隐蔽之处）。
        /// </summary>
        private static void BuildWhereProbe(RouteLogRepository.QueryCondition condition,
            out string where, out string paramCount)
        {
            MethodInfo mi = typeof(RouteLogRepository).GetMethod("AppendWhere",
                BindingFlags.NonPublic | BindingFlags.Static);
            var sb = new StringBuilder();
            var ps = new List<System.Data.SQLite.SQLiteParameter>();
            mi.Invoke(null, new object[] { sb, ps, condition });
            where = sb.ToString().Trim();
            paramCount = ps.Count.ToString();
        }

        private static bool IsIdDescending(List<FileRouter.Models.RouteLogEntry> rows)
        {
            for (int i = 1; i < rows.Count; i++)
            {
                if (rows[i - 1].Id <= rows[i].Id) return false;
            }
            return true;
        }

        private static string FirstLast(List<FileRouter.Models.RouteLogEntry> rows)
        {
            if (rows == null || rows.Count == 0) return "(空)";
            return rows[0].Id + " … " + rows[rows.Count - 1].Id;
        }
    }
}
