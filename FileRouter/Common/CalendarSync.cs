using System;
using System.Collections.Generic;

namespace FileRouter.Common
{
    /// <summary>
    /// 「一套日历的设置在指定范围内复制到另一套」（v2.9.1）。
    ///
    /// 背景：交易所和银行间的休市安排绝大多数是一样的，真正不同的只有调休那几天
    /// （例如调休的周六，银行间照常上班、交易所照样休市）。与其两套各点一遍 365 天，
    /// 不如按「整月 / 全年」把另一套抄过来，再改掉那么几天。
    ///
    /// 这里只做**纯内存计算**：不碰库、不碰界面，所以 E2E 能直接验证口径；
    /// 「刷进界面 + 标记未保存 + 落库」由 <c>UI.CalendarForm</c> 负责。
    ///
    /// 三条口径要守住：
    ///   ① 范围**含端点**（1 月 = 1/1 ~ 1/31，全年 = 1/1 ~ 12/31，闰年 2 月 = 29 天）；
    ///   ② 只改**真正不一致**的天，一致的天不写、也不计入「未保存」，否则一次全年同步会报「有 365 处未保存」；
    ///   ③ 某一侧缺这天（老库只存了改过的几天）时按「周一~周五上班、周六周日休息」兜底，
    ///     口径与 <c>CalendarRepository.BuildDefaultYear</c> 完全一致。
    /// </summary>
    public static class CalendarSync
    {
        /// <summary>默认口径：周一~周五上班、周六周日休息</summary>
        public static bool IsWeekday(DateTime date)
        {
            return date.DayOfWeek != DayOfWeek.Saturday && date.DayOfWeek != DayOfWeek.Sunday;
        }

        /// <summary>取某天的配置；没有这一行时按默认口径兜底</summary>
        public static bool Lookup(IDictionary<string, bool> map, DateTime date)
        {
            bool v;
            if (map != null && map.TryGetValue(date.ToString("yyyy-MM-dd"), out v)) return v;
            return IsWeekday(date);
        }

        /// <summary>把「年 + 月」换算成日期区间（月 = 0 表示全年，含端点）</summary>
        public static void ScopeRange(int year, int month, out DateTime from, out DateTime to)
        {
            if (month <= 0)
            {
                from = new DateTime(year, 1, 1);
                to = new DateTime(year, 12, 31);
            }
            else
            {
                from = new DateTime(year, month, 1);
                to = new DateTime(year, month, DateTime.DaysInMonth(year, month));
            }
        }

        /// <summary>区间内的天数（含端点）</summary>
        public static int CountDays(DateTime from, DateTime to)
        {
            if (from > to) return 0;
            return (to.Date - from.Date).Days + 1;
        }

        /// <summary>两套设置在区间内不一致的天数</summary>
        public static int CountDiff(IDictionary<string, bool> a, IDictionary<string, bool> b,
            DateTime from, DateTime to)
        {
            if (from > to) return 0;
            int n = 0;
            for (DateTime d = from.Date; d <= to.Date; d = d.AddDays(1))
            {
                if (Lookup(a, d) != Lookup(b, d)) n++;
            }
            return n;
        }

        /// <summary>
        /// 把 <paramref name="src"/> 在 [from, to] 内的设置复制到 <paramref name="dst"/>（原地修改 dst）。
        ///
        /// 只写真正不一致的天；<paramref name="changed"/> 收的也是这些天的日期键
        /// （null 表示不收集）。返回实际变化的天数 —— 已经一致的天不算。
        /// </summary>
        public static int ApplyDays(IDictionary<string, bool> src, IDictionary<string, bool> dst,
            DateTime from, DateTime to, ICollection<string> changed)
        {
            if (src == null || dst == null || from > to) return 0;

            int n = 0;
            for (DateTime d = from.Date; d <= to.Date; d = d.AddDays(1))
            {
                string key = d.ToString("yyyy-MM-dd");
                bool want = Lookup(src, d);
                bool old = Lookup(dst, d);
                if (old == want) continue;                 // 一致的不动，也不记「未保存」

                dst[key] = want;
                if (changed != null) changed.Add(key);
                n++;
            }
            return n;
        }
    }
}
