using System;
using System.Collections.Generic;
using System.Data.SQLite;
using FileRouter.Common;
using FileRouter.Models;

namespace FileRouter.Data
{
    /// <summary>
    /// 工作日历仓储（v2.9 起按日历种类分两套：交易所 / 银行间）。
    ///
    /// 一个 (CalendarKind, 日期) 一行，`IsWorkday = 1` 表示该日历下这天是工作日。
    /// 两套互不影响：同一天可以「交易所休市、银行间上班」（调休的周六日就是这种）。
    /// </summary>
    public class CalendarRepository
    {
        /// <summary>获取某日历某年全部已配置的日期</summary>
        public Dictionary<string, bool> GetYear(int year, CalendarKind kind)
        {
            var dict = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            var list = SqliteHelper.QueryList(DbKind.Calendar,
                "SELECT Date, IsWorkday FROM WorkCalendar WHERE CalendarKind = @k AND Date LIKE @p",
                delegate (System.Data.DataRow row)
                {
                    return new CalendarDay
                    {
                        Date = SqliteHelper.ToStr(row["Date"]),
                        IsWorkday = SqliteHelper.ToBool(row["IsWorkday"])
                    };
                },
                SqliteHelper.P("@k", (int)kind),
                SqliteHelper.P("@p", YearPrefix(year) + "%"));
            foreach (var d in list) dict[d.Date] = d.IsWorkday;
            return dict;
        }

        /// <summary>获取某日历某一天的配置；无配置返回 null</summary>
        public bool? GetDay(DateTime date, CalendarKind kind)
        {
            object o = SqliteHelper.ExecuteScalar(DbKind.Calendar,
                "SELECT IsWorkday FROM WorkCalendar WHERE CalendarKind = @k AND Date = @d",
                SqliteHelper.P("@k", (int)kind),
                SqliteHelper.P("@d", date.ToString("yyyy-MM-dd")));
            if (o == null || o == DBNull.Value) return null;
            return SqliteHelper.ToLong(o) != 0;
        }

        /// <summary>批量保存某日历某年的配置（先删后插，单事务）</summary>
        public void SaveYear(int year, CalendarKind kind, IDictionary<string, bool> days)
        {
            SqliteHelper.ExecuteInTransaction(DbKind.Calendar,
                delegate (SQLiteConnection conn, SQLiteTransaction tran)
                {
                    using (var del = new SQLiteCommand(
                        "DELETE FROM WorkCalendar WHERE CalendarKind = @k AND Date LIKE @p", conn, tran))
                    {
                        del.Parameters.AddWithValue("@k", (int)kind);
                        del.Parameters.AddWithValue("@p", YearPrefix(year) + "%");
                        del.ExecuteNonQuery();
                    }
                    foreach (var kv in days)
                    {
                        using (var cmd = new SQLiteCommand(
                            "INSERT INTO WorkCalendar(CalendarKind, Date, IsWorkday) VALUES(@k, @d, @w)", conn, tran))
                        {
                            cmd.Parameters.AddWithValue("@k", (int)kind);
                            cmd.Parameters.AddWithValue("@d", kv.Key);
                            cmd.Parameters.AddWithValue("@w", kv.Value ? 1 : 0);
                            cmd.ExecuteNonQuery();
                        }
                    }
                });
        }

        /// <summary>保存单日</summary>
        public void SaveDay(DateTime date, CalendarKind kind, bool isWorkday)
        {
            SqliteHelper.ExecuteNonQuery(DbKind.Calendar,
                @"INSERT OR REPLACE INTO WorkCalendar(CalendarKind, Date, IsWorkday) VALUES(@k, @d, @w)",
                SqliteHelper.P("@k", (int)kind),
                SqliteHelper.P("@d", date.ToString("yyyy-MM-dd")),
                SqliteHelper.P("@w", isWorkday ? 1 : 0));
        }

        /// <summary>某个日历已配置的年份列表（用于界面下拉）</summary>
        public List<int> GetConfiguredYears(CalendarKind kind)
        {
            var list = SqliteHelper.QueryList(DbKind.Calendar,
                "SELECT DISTINCT substr(Date, 1, 4) AS Y FROM WorkCalendar WHERE CalendarKind = @k ORDER BY Y DESC",
                delegate (System.Data.DataRow row)
                {
                    int y;
                    int.TryParse(SqliteHelper.ToStr(row["Y"]), out y);
                    return y;
                },
                SqliteHelper.P("@k", (int)kind));
            list.RemoveAll(delegate (int y) { return y <= 0; });
            return list;
        }

        /// <summary>某日历某年已配置的天数（0 = 这一年还没初始化）</summary>
        public int CountYear(int year, CalendarKind kind)
        {
            object o = SqliteHelper.ExecuteScalar(DbKind.Calendar,
                "SELECT COUNT(1) FROM WorkCalendar WHERE CalendarKind = @k AND Date LIKE @p",
                SqliteHelper.P("@k", (int)kind),
                SqliteHelper.P("@p", YearPrefix(year) + "%"));
            return SqliteHelper.ToInt(o);
        }

        /// <summary>
        /// 保证某一年的两套日历都存在（v2.9）。
        ///
        /// 规则：**当年没有该日历的任何一行，就按「周一~周五上班、周六周日休息」初始化**。
        /// 触发点只有两处（统一收口在 <c>WorkdayService.EnsureYear</c>）：
        ///   ① 系统启动时检查当前年；② 业务日期跨入新的一年（1 月 1 日）时检查新年。
        /// 已经配置过的日期**绝不覆盖**；只有「这一年一行都没有」或「只存了零星几天」时才补。
        /// （后者来自老版本：只改过几天的年份在库里就只存那几天，补齐而不是重写。）
        ///
        /// ⚠ 含数据库写入，只能在后台线程调用（启动阶段与监听维护队列上）。
        /// </summary>
        /// <returns>本次实际补过数据的日历套数（0 / 1 / 2），便于日志与界面提示</returns>
        public int EnsureYear(int year)
        {
            int total = new DateTime(year, 12, 31).DayOfYear;
            int seeded = 0;
            foreach (CalendarKind kind in EnumText.CalendarKindOptions)
            {
                int exists = CountYear(year, kind);
                if (exists >= total) continue;

                if (exists == 0)
                {
                    // 整年都没有：按默认口径整年写一份
                    var map = BuildDefaultYear(year);
                    SaveYear(year, kind, map);
                    seeded++;
                    FileRouter.Core.Logging.LogService.Info(
                        "{0} {1} 年没有日历设置，已按「周一至周五上班、周六周日休息」初始化 {2} 天",
                        EnumText.CalendarKindFullText(kind), year, map.Count);
                }
                else
                {
                    // 只存了零星几天（老库只登记改过的日期）：补齐缺口，已有的一行不动
                    var filled = FillMissing(year, kind);
                    if (filled > 0)
                    {
                        seeded++;
                        FileRouter.Core.Logging.LogService.Info(
                            "{0} {1} 年原有 {2} 天设置，已按「周末休息」补齐缺少的 {3} 天",
                            EnumText.CalendarKindFullText(kind), year, exists, filled);
                    }
                }
            }
            return seeded;
        }

        /// <summary>补齐某年缺失的日期（已有行一律不动），返回补了多少天</summary>
        private int FillMissing(int year, CalendarKind kind)
        {
            Dictionary<string, bool> existing = GetYear(year, kind);
            var todo = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            DateTime d = new DateTime(year, 1, 1);
            while (d.Year == year)
            {
                string key = d.ToString("yyyy-MM-dd");
                if (!existing.ContainsKey(key)) todo[key] = d.DayOfWeek != DayOfWeek.Saturday
                                                            && d.DayOfWeek != DayOfWeek.Sunday;
                d = d.AddDays(1);
            }
            if (todo.Count == 0) return 0;

            SqliteHelper.ExecuteInTransaction(DbKind.Calendar,
                delegate (SQLiteConnection conn, SQLiteTransaction tran)
                {
                    foreach (var kv in todo)
                    {
                        using (var cmd = new SQLiteCommand(
                            "INSERT INTO WorkCalendar(CalendarKind, Date, IsWorkday) VALUES(@k, @d, @w)", conn, tran))
                        {
                            cmd.Parameters.AddWithValue("@k", (int)kind);
                            cmd.Parameters.AddWithValue("@d", kv.Key);
                            cmd.Parameters.AddWithValue("@w", kv.Value ? 1 : 0);
                            cmd.ExecuteNonQuery();
                        }
                    }
                });
            return todo.Count;
        }

        /// <summary>按默认口径生成整年数据：周一~周五 = 工作日，周六周日 = 节假日</summary>
        public static Dictionary<string, bool> BuildDefaultYear(int year)
        {
            var map = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            DateTime d = new DateTime(year, 1, 1);
            while (d.Year == year)
            {
                map[d.ToString("yyyy-MM-dd")] =
                    d.DayOfWeek != DayOfWeek.Saturday && d.DayOfWeek != DayOfWeek.Sunday;
                d = d.AddDays(1);
            }
            return map;
        }

        private static string YearPrefix(int year)
        {
            return year.ToString("0000") + "-";
        }
    }
}
