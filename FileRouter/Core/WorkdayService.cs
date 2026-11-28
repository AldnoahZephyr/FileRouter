using System;
using System.Collections.Generic;
using FileRouter.Common;
using FileRouter.Data;
using FileRouter.Models;

namespace FileRouter.Core
{
    /// <summary>
    /// 工作日服务：结合手动配置的工作日历判断工作日，并计算某月的首个/最后一个工作日。
    ///
    /// v2.9 起日历分两套（<see cref="CalendarKind"/>：交易所 / 银行间），
    /// 所有方法都必须带上「按哪套算」—— 任务用哪套由 <c>MonitorTask.CalendarKind</c> 决定。
    /// 未配置的日期默认：周一至周五 = 工作日，周六周日 = 节假日。
    /// </summary>
    public class WorkdayService
    {
        private readonly CalendarRepository _repo;

        /// <summary>
        /// 年份缓存。key = (year &lt;&lt; 8) | (int)CalendarKind —— 两套日历**必须分开缓存**，
        /// 否则先查银行间再查交易所会拿到同一份数据（这是两套日历最容易出的错）。
        /// </summary>
        private readonly Dictionary<long, Dictionary<string, bool>> _yearCache =
            new Dictionary<long, Dictionary<string, bool>>();
        private readonly object _sync = new object();

        public WorkdayService(CalendarRepository repo)
        {
            _repo = repo;
        }

        private static long CacheKey(int year, CalendarKind kind)
        {
            return ((long)year << 8) | (uint)(int)kind;
        }

        /// <summary>
        /// 确保某年的两套日历都已初始化（v2.9）。
        /// 启动时检查当年、业务日期跨入新年时检查新年；已经有数据则什么都不做。
        /// ⚠ 含数据库写入，只能在后台线程调用。
        /// </summary>
        public void EnsureYear(int year)
        {
            int seeded = _repo.EnsureYear(year);
            if (seeded > 0)
            {
                // 初始化后必须让缓存失效，否则会继续用「空 map + 周末默认」算一整天
                foreach (CalendarKind kind in EnumText.CalendarKindOptions) Invalidate(year, kind);
            }
        }

        private Dictionary<string, bool> GetYearMap(int year, CalendarKind kind)
        {
            long key = CacheKey(year, kind);
            lock (_sync)
            {
                Dictionary<string, bool> map;
                if (_yearCache.TryGetValue(key, out map)) return map;
            }
            var loaded = _repo.GetYear(year, kind);
            lock (_sync)
            {
                _yearCache[key] = loaded;
            }
            return loaded;
        }

        /// <summary>某套日历的某一年被修改后调用，清除该年缓存</summary>
        public void Invalidate(int year, CalendarKind kind)
        {
            lock (_sync)
            {
                _yearCache.Remove(CacheKey(year, kind));
            }
        }

        public void InvalidateAll()
        {
            lock (_sync)
            {
                _yearCache.Clear();
            }
        }

        /// <summary>判断指定日历下是否工作日</summary>
        public bool IsWorkday(DateTime date, CalendarKind kind)
        {
            var map = GetYearMap(date.Year, kind);
            bool v;
            if (map.TryGetValue(date.ToString("yyyy-MM-dd"), out v)) return v;

            // 未配置：默认周六周日为节假日
            return date.DayOfWeek != DayOfWeek.Saturday && date.DayOfWeek != DayOfWeek.Sunday;
        }

        /// <summary>某月首个工作日（按指定日历）</summary>
        public DateTime GetFirstWorkdayOfMonth(int year, int month, CalendarKind kind)
        {
            DateTime d = new DateTime(year, month, 1);
            int days = DateTime.DaysInMonth(year, month);
            for (int i = 0; i < days; i++)
            {
                if (IsWorkday(d, kind)) return d;
                d = d.AddDays(1);
            }
            return new DateTime(year, month, 1);
        }

        /// <summary>某月最后一个工作日（按指定日历）</summary>
        public DateTime GetLastWorkdayOfMonth(int year, int month, CalendarKind kind)
        {
            int days = DateTime.DaysInMonth(year, month);
            DateTime d = new DateTime(year, month, days);
            for (int i = 0; i < days; i++)
            {
                if (IsWorkday(d, kind)) return d;
                d = d.AddDays(-1);
            }
            return new DateTime(year, month, days);
        }

        /// <summary>按自然日偏移</summary>
        public static DateTime AddNaturalDays(DateTime date, int offset)
        {
            return date.Date.AddDays(offset);
        }

        /// <summary>
        /// 按工作日偏移：向前/向后逐日查找第 offset 个工作日（跳过非工作日）。
        /// 起点当天不计入偏移；offset = 0 时直接返回原日期。
        /// 查不到时（极端情况）最多搜索 400 天，返回最后一次结果。
        /// </summary>
        public DateTime AddTradingDays(DateTime date, int offset, CalendarKind kind)
        {
            if (offset == 0) return date.Date;

            int step = offset > 0 ? 1 : -1;
            int remain = Math.Abs(offset);
            DateTime cursor = date.Date;
            int guard = 0;

            while (remain > 0 && guard++ < 400)
            {
                cursor = cursor.AddDays(step);
                if (IsWorkday(cursor, kind)) remain--;
            }
            return cursor;
        }

        /// <summary>按指定的偏移方式计算业务日期（工作日口径用任务自己的日历）</summary>
        public DateTime OffsetBusinessDate(DateTime date, int offset, BusinessDateOffsetMode mode, CalendarKind kind)
        {
            if (mode == BusinessDateOffsetMode.TradingDay) return AddTradingDays(date, offset, kind);
            return AddNaturalDays(date, offset);
        }

        /// <summary>
        /// 判断监控任务的「监控时段」是否覆盖指定业务日期。
        /// **工作日判断一律走任务自己选的日历**（v2.9）。
        /// </summary>
        public bool IsTaskMatchingDate(MonitorTask task, DateTime date)
        {
            if (task == null) return false;

            CalendarKind kind = task.CalendarKind;

            switch (task.PeriodType)
            {
                case PeriodType.Day:
                    if (task.DayMode == DayMode.Workday) return IsWorkday(date, kind);
                    return true;

                case PeriodType.Week:
                    foreach (int code in task.WeekOptionCodes)
                    {
                        switch (code)
                        {
                            case WeekOptions.Monday:
                            case WeekOptions.Tuesday:
                            case WeekOptions.Wednesday:
                            case WeekOptions.Thursday:
                            case WeekOptions.Friday:
                            case WeekOptions.Saturday:
                            case WeekOptions.Sunday:
                                // 编码 1..7 对应 周一..周日；DayOfWeek: 周日=0，周一=1 ... 周六=6
                                if ((int)date.DayOfWeek == (code % 7)) return true;
                                break;
                            case WeekOptions.FirstWorkday:
                                if (date.Date == GetFirstWorkdayOfMonth(date.Year, date.Month, kind).Date) return true;
                                break;
                            case WeekOptions.LastWorkday:
                                if (date.Date == GetLastWorkdayOfMonth(date.Year, date.Month, kind).Date) return true;
                                break;
                        }
                    }
                    return false;

                case PeriodType.Month:
                    foreach (int code in task.MonthOptionCodes)
                    {
                        switch (code)
                        {
                            case MonthOptions.FirstDay:
                                if (date.Day == 1) return true;
                                break;
                            case MonthOptions.LastDay:
                                if (date.Day == DateTime.DaysInMonth(date.Year, date.Month)) return true;
                                break;
                            case MonthOptions.FirstWorkday:
                                if (date.Date == GetFirstWorkdayOfMonth(date.Year, date.Month, kind).Date) return true;
                                break;
                            case MonthOptions.LastWorkday:
                                if (date.Date == GetLastWorkdayOfMonth(date.Year, date.Month, kind).Date) return true;
                                break;
                        }
                    }
                    return false;

                default:
                    return false;
            }
        }
    }
}
