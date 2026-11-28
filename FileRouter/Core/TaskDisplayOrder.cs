using System;
using System.Collections.Generic;
using FileRouter.Models;

namespace FileRouter.Core
{
    /// <summary>
    /// 主页任务列表的显示顺序（v2.7.3）。
    ///
    /// 现场诉求：一屏里任务多了以后，已经过了结束时间的任务还夹在中间，
    /// 找「接下来要跑哪个」得来回扫。现在统一按下面四条排：
    ///   ① **已过结束时间的沉底**（当天时段已经走完的任务排在后面）；
    ///   ② 其余按**开始时间升序**（离现在最近的排在前面）；
    ///   ③ 开始时间相同的，按**结束时间升序**（时段短的在前）；
    ///   ④ 再相同按任务名称（不区分大小写）、最后按 Id 兜底。
    ///
    /// ⚠ ④ 的兜底不是可有可无：主页树每 3 秒就可能重建一次，
    ///   如果没有一个「全序」的兜底键，两条完全同参数的任务会随 `List.Sort` 的不稳定
    ///   在每次重建时互换位置，用户会看到节点自己跳来跳去。
    ///
    /// 分组视图下（v2.9.2）：**分组之间**先按「整组是否都已走完」分成两段（走完的沉底），
    /// 同段内再按分组名称排（未分组固定最后，见 `MainForm.CompareGroupName`），
    /// **组内**用本类的顺序 —— 与「先分组、再按时间」的诉求一致。
    /// 平铺视图不分组，直接按本类的顺序。
    /// </summary>
    public static class TaskDisplayOrder
    {
        /// <summary>
        /// 该任务的时间段是否已经走完（当前时刻已到 / 已过结束时间）。
        ///
        /// 单次执行任务（开始时间 == 结束时间）同口径：过了这个时刻就算走完，
        /// 与调度侧把它判成 `Skipped（单次执行时间已过）` 的时机保持一致。
        /// </summary>
        public static bool IsTimeExpired(MonitorTask task, TimeSpan timeOfDay)
        {
            if (task == null) return false;
            return timeOfDay >= task.EndTime;
        }

        /// <summary>
        /// 一组任务是否**全部**都已经过了结束时间（v2.9.2，分组视图整组沉底用）。
        ///
        /// 口径：
        ///   · 组里只要还有**一个**没走完的任务 → 整组不算走完（否则正在跑的任务会被一起埋到后面）；
        ///   · **空组**（一个任务都没有）返回 false —— 空组本不该出现，别让它跟着沉底制造困惑；
        ///   · null 元素忽略。
        /// </summary>
        public static bool IsAllExpired(IEnumerable<MonitorTask> tasks, TimeSpan timeOfDay)
        {
            bool any = false;
            if (tasks != null)
            {
                foreach (MonitorTask t in tasks)
                {
                    if (t == null) continue;
                    any = true;
                    if (!IsTimeExpired(t, timeOfDay)) return false;
                }
            }
            return any;
        }

        /// <summary>
        /// 按主页显示顺序比较两个任务（<paramref name="timeOfDay"/> 取本次重建时刻，
        /// 由调用方统一取一次，避免同一批排序里跨过整点导致前后判定不一致）。
        /// </summary>
        public static int Compare(MonitorTask a, MonitorTask b, TimeSpan timeOfDay)
        {
            if (ReferenceEquals(a, b)) return 0;
            if (a == null) return 1;          // null 沉底（正常不会出现，防御性处理）
            if (b == null) return -1;

            // ① 已过结束时间的排在后面
            bool expiredA = IsTimeExpired(a, timeOfDay);
            bool expiredB = IsTimeExpired(b, timeOfDay);
            if (expiredA != expiredB) return expiredA ? 1 : -1;

            // ② 开始时间升序
            int c = a.StartTime.CompareTo(b.StartTime);
            if (c != 0) return c;

            // ③ 开始时间相同 → 结束时间升序
            c = a.EndTime.CompareTo(b.EndTime);
            if (c != 0) return c;

            // ④ 兜底：任务名称 → Id（保证顺序稳定，不随重建抖动）
            c = string.Compare(a.TaskName ?? string.Empty, b.TaskName ?? string.Empty,
                StringComparison.CurrentCultureIgnoreCase);
            if (c != 0) return c;

            return a.Id.CompareTo(b.Id);
        }

        /// <summary>
        /// 返回按显示顺序排好的**新列表**（不改动入参的顺序）。
        /// 供平铺视图 / 分组视图共用，避免两处各写一份排序逻辑。
        /// </summary>
        public static List<MonitorTask> Sort(IEnumerable<MonitorTask> tasks, TimeSpan timeOfDay)
        {
            var list = new List<MonitorTask>();
            if (tasks != null)
            {
                foreach (MonitorTask t in tasks) if (t != null) list.Add(t);
            }
            TimeSpan tod = timeOfDay;
            list.Sort(delegate (MonitorTask x, MonitorTask y) { return Compare(x, y, tod); });
            return list;
        }
    }
}
