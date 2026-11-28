using System;
using System.Collections.Generic;
using System.Data.SQLite;
using FileRouter.Common;
using FileRouter.Core;
using FileRouter.Data;
using FileRouter.Models;

namespace FileRouterE2E
{
    /// <summary>
    /// 场景 X（v2.9）：双日历（交易所 / 银行间）—— 两套数据必须互不干扰。
    ///
    /// 这个场景守的是三件最容易写错、且错了也「看起来正常」的事：
    ///   ① 同一年的两套日历在**缓存**里必须分开（缓存键没带日历种类 → 先查银行间再查交易所会拿到同一份）；
    ///   ② 同一天可以「交易所休市、银行间上班」，业务日期按工作日偏移时结论不同；
    ///   ③ 任务的日历种类要能存住、取回（老库补列后默认 0 = 交易所，不会把现有任务改成银行间）。
    ///
    /// ⚠ 用的都是**2099 年**这个肯定没人用的年份，跑完把这一年的行删干净，不留任何痕迹。
    /// </summary>
    internal static partial class Program
    {
        private static void CaseX_DualCalendar(string root)
        {
            Console.WriteLine("---- 场景 X：双日历 交易所 / 银行间（v2.9）----");

            var repo = new CalendarRepository();
            const int Year = 2099;

            try
            {
                // ---- X1：同一天、两套日历存不同的值，互不覆盖 ----
                var day = new DateTime(Year, 1, 5);                 // 2099-01-05
                repo.SaveDay(day, CalendarKind.Exchange, false);     // 交易所休市
                repo.SaveDay(day, CalendarKind.Interbank, true);      // 银行间上班
                bool? ex = repo.GetDay(day, CalendarKind.Exchange);
                bool? ib = repo.GetDay(day, CalendarKind.Interbank);
                Check("X1 同一天两套日历可以存不同的值（交易所休市 / 银行间上班），互不覆盖",
                    ex == false && ib == true,
                    "交易所=" + (ex.HasValue ? ex.ToString() : "null")
                    + " 银行间=" + (ib.HasValue ? ib.ToString() : "null"));

                // ---- X2：EnsureYear 补齐两套到全年天数，且不覆盖已有行 ----
                int seeded = repo.EnsureYear(Year);
                int total = new DateTime(Year, 12, 31).DayOfYear;
                int cntEx = repo.CountYear(Year, CalendarKind.Exchange);
                int cntIb = repo.CountYear(Year, CalendarKind.Interbank);
                Check("X2 EnsureYear 把两套日历都补齐到全年天数（" + total + " 天）",
                    cntEx == total && cntIb == total,
                    "交易所=" + cntEx + " 银行间=" + cntIb + " 补过=" + seeded);

                bool? keepEx = repo.GetDay(day, CalendarKind.Exchange);
                bool? keepIb = repo.GetDay(day, CalendarKind.Interbank);
                Check("X3 EnsureYear 不覆盖已配置的日期（补齐而不是重写）",
                    keepEx == false && keepIb == true,
                    "交易所=" + keepEx + " 银行间=" + keepIb);

                // ---- X4：WorkdayService 两套缓存分开（先查银行间、再查交易所，结论不能串）----
                var workday = new WorkdayService(repo);
                bool wIb = workday.IsWorkday(day, CalendarKind.Interbank);      // 先查 1
                bool wEx = workday.IsWorkday(day, CalendarKind.Exchange);       // 再查 0
                Check("X4 同一个 WorkdayService 上两套日历的结论不同（缓存键必须带日历种类）",
                    wIb && !wEx, "银行间=" + wIb + " 交易所=" + wEx);

                // 反向再查一次，确认没有「后查的覆盖先查的」
                bool wEx2 = workday.IsWorkday(day, CalendarKind.Exchange);
                bool wIb2 = workday.IsWorkday(day, CalendarKind.Interbank);
                Check("X5 反复交叉查询后结论依然稳定（不会互相污染缓存）",
                    wEx2 == wEx && wIb2 == wIb,
                    "交易所=" + wEx2 + " 银行间=" + wIb2);

                // ---- X6：按工作日偏移的业务日期，两套给出不同结果 ----
                // 先把 2099-01-06 两套都设成休息，这样「从 01-04 往后数 1 个工作日」
                // 在交易所下就是 01-07（跳过 05/06 两天），在银行间下就是 01-05，结论必须不同。
                repo.SaveDay(new DateTime(Year, 1, 6), CalendarKind.Exchange, false);
                repo.SaveDay(new DateTime(Year, 1, 6), CalendarKind.Interbank, false);
                repo.SaveDay(new DateTime(Year, 1, 7), CalendarKind.Exchange, true);
                repo.SaveDay(new DateTime(Year, 1, 7), CalendarKind.Interbank, true);
                workday.Invalidate(Year, CalendarKind.Exchange);
                workday.Invalidate(Year, CalendarKind.Interbank);

                var baseDate = new DateTime(Year, 1, 4);
                DateTime nextByEx = workday.OffsetBusinessDate(
                    baseDate, 1, BusinessDateOffsetMode.TradingDay, CalendarKind.Exchange);
                DateTime nextByIb = workday.OffsetBusinessDate(
                    baseDate, 1, BusinessDateOffsetMode.TradingDay, CalendarKind.Interbank);
                Check("X6 同一个偏移量，两套日历算出的业务日期不同（交易所跳过休市日、银行间照常上班）",
                    nextByEx == new DateTime(Year, 1, 7) && nextByIb == new DateTime(Year, 1, 5),
                    "交易所=" + nextByEx.ToString("yyyy-MM-dd") + " 银行间=" + nextByIb.ToString("yyyy-MM-dd"));

                // ---- X7：任务按自己的日历判断「今天是否在监控时段内」----
                var task = new MonitorTask
                {
                    PeriodType = PeriodType.Day,
                    DayMode = DayMode.Workday,
                    CalendarKind = CalendarKind.Exchange
                };
                bool matchEx = workday.IsTaskMatchingDate(task, day);
                task.CalendarKind = CalendarKind.Interbank;
                bool matchIb = workday.IsTaskMatchingDate(task, day);
                Check("X7 同一个「每天·工作日」任务，选交易所不匹配、选银行间匹配",
                    !matchEx && matchIb, "交易所=" + matchEx + " 银行间=" + matchIb);

                // ---- X8：任务日历种类落库往返 ----
                var taskRepo = new MonitorTaskRepository();
                var saved = new MonitorTask
                {
                    TaskName = "E2E-X-双日历-" + Guid.NewGuid().ToString("N").Substring(0, 6),
                    PeriodType = PeriodType.Day,
                    DayMode = DayMode.Workday,
                    MonitorMode = MonitorMode.Interval,
                    StartTime = new TimeSpan(9, 0, 0),
                    EndTime = new TimeSpan(10, 0, 0),
                    CalendarKind = CalendarKind.Interbank
                };
                long id = taskRepo.Insert(saved);
                MonitorTask back = taskRepo.GetById(id);
                Check("X8 任务的日历种类能存住、读回（银行间）",
                    back != null && back.CalendarKind == CalendarKind.Interbank,
                    back == null ? "没读到" : ("CalendarKind=" + back.CalendarKind));

                taskRepo.Delete(id);
                Check("X8b 测试任务已删除（不污染配置库）", taskRepo.GetById(id) == null);

                // ---- X9：默认值与「下拉下标 → 枚举值」的反查 ----
                var fresh = new MonitorTask();
                Check("X9 新建任务默认选「交易所」日历", fresh.CalendarKind == CalendarKind.Exchange,
                    fresh.CalendarKind.ToString());
                bool roundTrip = true;
                for (int i = 0; i < EnumText.CalendarKindOptions.Length; i++)
                {
                    CalendarKind k = EnumText.CalendarKindAt(i);
                    if (EnumText.CalendarKindIndex(k) != i) roundTrip = false;
                }
                Check("X10 CalendarKindAt / CalendarKindIndex 互为反函数（下拉下标与枚举值不再写死 ±1）",
                    roundTrip && EnumText.CalendarKindOptions.Length == 2
                    && EnumText.CalendarKindAt(1) == CalendarKind.Interbank
                    && EnumText.CalendarKindAt(99) == CalendarKind.Exchange,
                    "选项数=" + EnumText.CalendarKindOptions.Length);

                // ---- X11：日历种类改名 / 说明文案齐全（界面与日志都用它）----
                Check("X11 两套日历有独立的简称/全称/说明文案",
                    EnumText.CalendarKindText(CalendarKind.Exchange) == "交易所"
                    && EnumText.CalendarKindText(CalendarKind.Interbank) == "银行间"
                    && EnumText.CalendarKindFullText(CalendarKind.Exchange) == "交易所日历"
                    && EnumText.CalendarKindFullText(CalendarKind.Interbank) == "银行间日历"
                    && !string.IsNullOrEmpty(EnumText.CalendarKindRemark(CalendarKind.Exchange))
                    && !string.IsNullOrEmpty(EnumText.CalendarKindRemark(CalendarKind.Interbank)),
                    EnumText.CalendarKindFullText(CalendarKind.Exchange) + " / "
                    + EnumText.CalendarKindFullText(CalendarKind.Interbank));

                // ---- X12：月度首/末工作日也按指定日历算 ----
                DateTime firstIb = workday.GetFirstWorkdayOfMonth(Year, 1, CalendarKind.Interbank);
                DateTime firstEx = workday.GetFirstWorkdayOfMonth(Year, 1, CalendarKind.Exchange);
                Check("X12 月初首个工作日按各自日历计算（2099-01-01 起算）",
                    firstIb <= firstEx,
                    "银行间=" + firstIb.ToString("yyyy-MM-dd") + " 交易所=" + firstEx.ToString("yyyy-MM-dd"));
            }
            finally
            {
                // 清场：把 2099 年两套日历的行全删掉，不给下次运行留脏数据
                try
                {
                    SqliteHelper.ExecuteNonQuery(DbKind.Calendar,
                        "DELETE FROM WorkCalendar WHERE Date LIKE '2099-%'");
                }
                catch { }
            }

            int leftEx = repo.CountYear(Year, CalendarKind.Exchange);
            int leftIb = repo.CountYear(Year, CalendarKind.Interbank);
            Check("X13 跑完已清理干净（2099 年不留任何行）",
                leftEx == 0 && leftIb == 0, "交易所=" + leftEx + " 银行间=" + leftIb);
        }
    }
}
