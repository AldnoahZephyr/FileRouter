using System;
using System.Collections.Generic;
using FileRouter.Common;
using FileRouter.Data;

namespace FileRouterE2E
{
    /// <summary>
    /// 场景 Y（v2.9.1）：两套日历之间的「同步」（<see cref="CalendarSync"/>）。
    ///
    /// 这个功能最怕的不是算错，而是**悄悄多改**：
    ///   · 同步 1 月却动了 2 月；
    ///   · 全年同步把「本来一致的天」也算成「未保存」，提示「有 365 处未保存」；
    ///   · 少算一天（区间没含端点），于是年底最后一天永远同步不过去。
    /// 所以这里全部用边界日期（1/1、1/31、12/31、闰年 2/29）来盯，而且**不写死星期几**：
    /// 「默认值」一律用 <see cref="CalendarSync.IsWeekday"/> 现算，「差异」一律取反 —— 闰年算错也不会误判。
    /// 纯内存计算，不碰库。
    /// </summary>
    internal static partial class Program
    {
        private static void CaseY_CalendarSync()
        {
            Console.WriteLine("---- 场景 Y：日历同步（整月 / 全年，v2.9.1）----");

            const int Year = 2028;                  // 闰年，2 月 29 天

            Func<int, int, bool> Def = delegate (int m, int d)
            {
                return CalendarSync.IsWeekday(new DateTime(Year, m, d));
            };
            // 把某天设成「与默认相反」，保证一定是差异
            Action<Dictionary<string, bool>, int, int> Flip = delegate (
                Dictionary<string, bool> map, int m, int d)
            {
                map[new DateTime(Year, m, d).ToString("yyyy-MM-dd")] = !Def(m, d);
            };
            Func<Dictionary<string, bool>, int, int, bool> Get = delegate (
                Dictionary<string, bool> map, int m, int d)
            {
                return CalendarSync.Lookup(map, new DateTime(Year, m, d));
            };

            var ex = CalendarRepository.BuildDefaultYear(Year);   // 目标
            var ib = CalendarRepository.BuildDefaultYear(Year);   // 源

            // ---- Y1：整月范围只动那一个月 ----
            Flip(ib, 1, 3);          // 1 月里 1 天
            Flip(ib, 2, 29);         // 闰日
            Flip(ib, 12, 31);        // 年底最后一天

            DateTime from, to;
            CalendarSync.ScopeRange(Year, 1, out from, out to);
            Check("Y1 范围「1 月」= 1/1 ~ 1/31（含端点）",
                from == new DateTime(Year, 1, 1) && to == new DateTime(Year, 1, 31),
                from.ToString("yyyy-MM-dd") + " ~ " + to.ToString("yyyy-MM-dd"));

            int changed = CalendarSync.ApplyDays(ib, ex, from, to, null);
            Check("Y1 整月同步只改 1 月里那 1 天", changed == 1, "变动=" + changed);
            Check("Y1 同步后 1 月那天的值与源一致", Get(ex, 1, 3) == Get(ib, 1, 3));
            Check("Y1 范围外的 2/29 与 12/31 一点没动",
                Get(ex, 2, 29) == Def(2, 29) && Get(ex, 12, 31) == Def(12, 31));
            Check("Y1 整月同步后仍剩 2 天差异（2/29、12/31）",
                CalendarSync.CountDiff(ex, ib, new DateTime(Year, 1, 1), new DateTime(Year, 12, 31)) == 2);

            // ---- Y2：全年同步把剩下的差异也抹平，且两个边界日都对 ----
            CalendarSync.ScopeRange(Year, 0, out from, out to);
            Check("Y2 范围「全年」= 1/1 ~ 12/31（含端点，闰年共 366 天）",
                from == new DateTime(Year, 1, 1) && to == new DateTime(Year, 12, 31)
                && CalendarSync.CountDays(from, to) == 366,
                CalendarSync.CountDays(from, to) + " 天");
            changed = CalendarSync.ApplyDays(ib, ex, from, to, null);
            Check("Y2 全年同步只补了剩下那 2 天", changed == 2, "变动=" + changed);
            Check("Y2 全年同步后两套完全一致（差异 0 天）",
                CalendarSync.CountDiff(ex, ib, from, to) == 0);
            Check("Y2 同步覆盖到年底最后一天 12/31", Get(ex, 12, 31) == Get(ib, 12, 31));
            Check("Y2 同步覆盖到闰日 2/29", Get(ex, 2, 29) == Get(ib, 2, 29));

            // ---- Y3：幂等 —— 再同步一次应该 0 改动（否则「未保存」会一直挂着）----
            Check("Y3 已经一致后再同步 = 0 天变化（幂等）",
                CalendarSync.ApplyDays(ib, ex, from, to, null) == 0);

            // ---- Y4：只记真正变化的天（这是「未保存」提示的数字来源）----
            var dst = CalendarRepository.BuildDefaultYear(Year);
            var src = CalendarRepository.BuildDefaultYear(Year);
            Flip(src, 3, 15);
            Flip(src, 3, 16);
            var marked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CalendarSync.ScopeRange(Year, 3, out from, out to);
            int n = CalendarSync.ApplyDays(src, dst, from, to, marked);
            Check("Y4 3 月同步：变化 2 天、标记也只有 2 天（不是 31 天）",
                n == 2 && marked.Count == 2, "变动=" + n + " 标记=" + marked.Count);
            Check("Y4 标记的正是那两天",
                marked.Contains("2028-03-15") && marked.Contains("2028-03-16"));

            // ---- Y5：某一侧缺这天（老库只存了改过的几天）时按「周末休息」兜底 ----
            var sparse = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            sparse["2028-04-30"] = !Def(4, 30);          // 只存了一天，且与默认相反
            DateTime a1, a2;
            CalendarSync.ScopeRange(Year, 4, out a1, out a2);
            Check("Y5 稀疏数据里缺的天按「周一~周五上班」兜底",
                Get(sparse, 4, 3) == Def(4, 3) && Get(sparse, 4, 1) == Def(4, 1),
                "4/3=" + Get(sparse, 4, 3) + " 4/1=" + Get(sparse, 4, 1));
            var dst4 = CalendarRepository.BuildDefaultYear(Year);
            int n4 = CalendarSync.ApplyDays(sparse, dst4, a1, a2, null);
            Check("Y5 同步稀疏数据：只把「4/30」这一处带过来",
                n4 == 1 && Get(dst4, 4, 30) == Get(sparse, 4, 30), "变动=" + n4);

            // ---- Y6：边界——单日区间算 1 天、反向区间不炸 ----
            var s1 = new DateTime(Year, 5, 1);
            Check("Y6 单日区间算 1 天", CalendarSync.CountDays(s1, s1) == 1);
            Check("Y6 反向区间返回 0，不抛异常",
                CalendarSync.CountDays(s1, s1.AddDays(-1)) == 0
                && CalendarSync.ApplyDays(src, dst, s1, s1.AddDays(-1), null) == 0
                && CalendarSync.CountDiff(src, dst, s1, s1.AddDays(-1)) == 0);

            // ---- Y7：null 兜底（界面在极端情况下可能传空）----
            Check("Y7 源/目标为空时返回 0，不抛异常",
                CalendarSync.ApplyDays(null, dst, s1, s1, null) == 0
                && CalendarSync.ApplyDays(src, null, s1, s1, null) == 0);

            // ---- Y8：月份边界干净（同步 12 月不能顺手改掉 1 月）----
            var one = CalendarRepository.BuildDefaultYear(Year);
            var two = CalendarRepository.BuildDefaultYear(Year);
            Flip(two, 1, 3);
            CalendarSync.ScopeRange(Year, 12, out from, out to);
            CalendarSync.ApplyDays(two, one, from, to, null);
            Check("Y8 同步 12 月不会顺手改掉 1/3",
                Get(one, 1, 3) == Def(1, 3) && Get(one, 12, 1) == Def(12, 1));
        }
    }
}
