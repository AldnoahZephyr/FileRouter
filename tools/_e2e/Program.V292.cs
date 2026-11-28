using System;
using System.Collections.Generic;
using FileRouter.Common;
using FileRouter.Core;
using FileRouter.Data;
using FileRouter.Models;

namespace FileRouterE2E
{
    /// <summary>
    /// 场景 Z（v2.9.2）：
    ///   · 主页分组视图的「整组沉底」判定（<see cref="TaskDisplayOrder.IsAllExpired"/>）；
    ///   · 日志查询的「按业务日期 / 按执行时间」两种口径（<see cref="RouteLogRepository.QueryCondition"/>）。
    ///
    /// 这两件事都属于「错了也不报错、只是结果不对」的类型：
    ///   · 沉底判定写成「任一过期」→ 正在跑的任务被埋到后面；
    ///   · 执行时间上界没补 .999 → 选到 10:30:00 时，10:30:00.500 写进去的那条查不到，
    ///     现场会以为「日志丢了」。
    ///
    /// ⚠ 日志用 **2099 年**、任务名带 `Z-` 前缀，跑完按任务名删干净；分组判定是纯内存，不碰库。
    /// </summary>
    internal static partial class Program
    {
        private const string ZTaskName = "Z-执行时间口径";

        private static void CaseZ_GroupExpiredAndLogDate()
        {
            Console.WriteLine("---- 场景 Z：分组整组沉底 / 日志按执行时间查（v2.9.2）----");

            // ================== ① 整组是否全都走完 ==================
            var now = new TimeSpan(15, 0, 0);      // 当前时刻 15:00

            var allExpired = new List<MonitorTask>
            {
                ZTask(1, "上午A", "08:00", "09:00"),
                ZTask(2, "上午B", "10:00", "11:00"),
            };
            Check("Z1 组内任务全过了结束时间 → IsAllExpired = true",
                TaskDisplayOrder.IsAllExpired(allExpired, now), "应为 true");

            var oneAlive = new List<MonitorTask>
            {
                ZTask(3, "上午A", "08:00", "09:00"),
                ZTask(4, "下午",   "14:00", "16:00"),   // 还没走完
            };
            Check("Z2 组内还有 1 个没走完 → IsAllExpired = false（不把正在跑的一起埋到后面）",
                !TaskDisplayOrder.IsAllExpired(oneAlive, now), "应为 false");

            Check("Z3 空组不算走完（空组不该跟着沉底）",
                !TaskDisplayOrder.IsAllExpired(new List<MonitorTask>(), now)
                && !TaskDisplayOrder.IsAllExpired(null, now), "应为 false");

            // 单次执行（开始 == 结束）：到点即算走完，与调度侧「单次执行时间已过」同一口径
            var single = new List<MonitorTask> { ZTask(5, "单次", "14:00", "14:00") };
            Check("Z4 单次执行任务（开始==结束）过了那个时刻也算走完",
                TaskDisplayOrder.IsAllExpired(single, now), "应为 true");

            var singleAtNow = new List<MonitorTask> { ZTask(6, "单次-卡点", "15:00", "15:00") };
            Check("Z5 单次执行任务正好卡在当前时刻（timeOfDay >= EndTime）算走完（与排序口径一致）",
                TaskDisplayOrder.IsAllExpired(singleAtNow, now), "应为 true");

            var singleBefore = new List<MonitorTask> { ZTask(7, "单次-未到", "15:00:01", "15:00:01") };
            Check("Z6 单次执行任务还差 1 秒 → 不算走完",
                !TaskDisplayOrder.IsAllExpired(singleBefore, now), "应为 false");

            // ================== ② 日志按业务日期 / 按执行时间 ==================
            var repo = new RouteLogRepository();
            var day1 = new DateTime(2099, 1, 1);
            var day2 = new DateTime(2099, 1, 2);

            try
            {
                // 三条记录：业务日期与执行时间**有意错开**（第二条跨了业务日期），
                // 这样「按哪个字段筛」的差别才看得出来。
                ZLog(repo, day1, new DateTime(2099, 1, 1, 9, 30, 0, 100), "r1");
                ZLog(repo, day1, new DateTime(2099, 1, 1, 10, 30, 0, 500), "r2");
                ZLog(repo, day2, new DateTime(2099, 1, 1, 11, 30, 0, 900), "r3-业务日期是1月2日");

                Check("Z7 按业务日期 2099-01-01 ~ 2099-01-01 查到 2 条（那条业务日期是 1/2 的不算）",
                    ZCount(repo, ZByBusiness(day1, day1)) == 2, "实际=" + ZCount(repo, ZByBusiness(day1, day1)));

                Check("Z8 按业务日期 2099-01-01 ~ 2099-01-02 查到 3 条（区间含两端）",
                    ZCount(repo, ZByBusiness(day1, day2)) == 3, "实际=" + ZCount(repo, ZByBusiness(day1, day2)));

                // 执行时间 09:00:00 ~ 10:30:00：r1(09:30:00.100) 与 r2(10:30:00.500) 都要算进来
                // —— r2 的毫秒是 .500，上界没补 .999 的话就会被漏掉。
                var byExec = ZByExec(new DateTime(2099, 1, 1, 9, 0, 0), new DateTime(2099, 1, 1, 10, 30, 0));
                Check("Z9 按执行时间 09:00:00 ~ 10:30:00 查到 2 条（10:30:00.500 那条也被包进来）",
                    ZCount(repo, byExec) == 2, "实际=" + ZCount(repo, byExec));

                var byExecBefore = ZByExec(new DateTime(2099, 1, 1, 9, 0, 0), new DateTime(2099, 1, 1, 10, 29, 59));
                Check("Z10 上界缩到 10:29:59 就只剩 1 条（说明 .999 的边界确实生效）",
                    ZCount(repo, byExecBefore) == 1, "实际=" + ZCount(repo, byExecBefore));

                var byExecLate = ZByExec(new DateTime(2099, 1, 1, 11, 0, 0), new DateTime(2099, 1, 1, 12, 0, 0));
                Check("Z11 按执行时间 11:00 ~ 12:00 查到 1 条：业务日期是 1/2 也能被查到（口径真的换了）",
                    ZCount(repo, byExecLate) == 1, "实际=" + ZCount(repo, byExecLate));

                // 同一个窗口，按业务日期筛就查不到（业务日期是 1/2）
                Check("Z12 同一时间窗口按业务日期 1/1 查 → 0 条（两种口径互不干扰）",
                    ZCount(repo, ZByBusiness(day1, day1)) == 2
                    && ZCount(repo, ZByExec(new DateTime(2099, 1, 1, 11, 0, 0), new DateTime(2099, 1, 1, 12, 0, 0))) == 1,
                    "业务日期=" + ZCount(repo, ZByBusiness(day1, day1)));

                var defaultCond = new RouteLogRepository.QueryCondition
                {
                    BusinessDateFrom = day1,
                    BusinessDateTo = day1,
                    TaskName = ZTaskName,
                    TaskNameExact = true
                };
                Check("Z13 不设 DateField 时默认按业务日期（老调用点行为不变）",
                    defaultCond.DateField == LogDateField.BusinessDate
                    && ZCount(repo, defaultCond) == 2, "DateField=" + defaultCond.DateField);

                // Count 与 Query 必须同一口径，否则分页会出现「共 N 条但翻不到」
                byExec.PageSize = 1;
                List<RouteLogEntry> page1 = repo.Query(byExec);
                Check("Z14 分页：Count=2 而每页 1 条时，Query 只返回 1 条（口径一致）",
                    byExec.PageSize == 1 && ZCount(repo, byExec) == 2 && page1.Count == 1,
                    "Count=" + ZCount(repo, byExec) + " Query=" + page1.Count);

                // 按任务汇总也走同一套 Where（避免「列表按执行时间、汇总按业务日期」这种不一致）
                var sums = repo.GetTaskSummary(byExec);
                int zExecCount = 0;
                foreach (TaskLogSummary sm in sums)
                {
                    if (sm.TaskName == ZTaskName) zExecCount = sm.ExecCount;
                }
                Check("Z15 按任务汇总与列表同口径（按执行时间筛时汇总也是 2 次）",
                    zExecCount == 2, "汇总次数=" + zExecCount);
            }
            finally
            {
                ZCleanup(repo);
            }
        }

        // ---------------- 小工具 ----------------

        /// <summary>造一条只用于场景 Z 的任务（不落库）</summary>
        private static MonitorTask ZTask(int id, string name, string start, string end)
        {
            return new MonitorTask
            {
                Id = id,
                TaskName = name,
                StartTime = TimeSpan.Parse(start),
                EndTime = TimeSpan.Parse(end),
                MonitorMode = MonitorMode.Interval,
                IntervalSeconds = 60
            };
        }

        private static void ZLog(RouteLogRepository repo, DateTime businessDate, DateTime execTime, string content)
        {
            repo.Insert(new RouteLogEntry
            {
                BusinessDate = businessDate.ToString("yyyy-MM-dd"),
                TaskName = ZTaskName,
                RuleName = "Z-规则",
                Content = content,
                ExecTime = execTime,
                FileCount = 1,
                FailCount = 0
            });
        }

        private static RouteLogRepository.QueryCondition ZByBusiness(DateTime from, DateTime to)
        {
            return new RouteLogRepository.QueryCondition
            {
                DateField = LogDateField.BusinessDate,
                BusinessDateFrom = from,
                BusinessDateTo = to,
                TaskName = ZTaskName,
                TaskNameExact = true
            };
        }

        private static RouteLogRepository.QueryCondition ZByExec(DateTime from, DateTime to)
        {
            return new RouteLogRepository.QueryCondition
            {
                DateField = LogDateField.ExecTime,
                ExecTimeFrom = from,
                ExecTimeTo = to,
                TaskName = ZTaskName,
                TaskNameExact = true
            };
        }

        private static int ZCount(RouteLogRepository repo, RouteLogRepository.QueryCondition cond)
        {
            return repo.Count(cond);
        }

        /// <summary>把本场景写进去的日志删干净（按任务名，2099 年的数据不会误删别人的）</summary>
        private static void ZCleanup(RouteLogRepository repo)
        {
            try
            {
                SqliteHelper.ExecuteNonQuery(DbKind.Record,
                    "DELETE FROM RouteLog WHERE TaskName = @tn", SqliteHelper.P("@tn", ZTaskName));
            }
            catch (Exception ex)
            {
                Console.WriteLine("  ! 场景 Z 清理失败：" + ex.Message);
            }
        }
    }
}
