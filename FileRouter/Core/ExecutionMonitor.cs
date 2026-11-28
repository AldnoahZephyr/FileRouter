using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using FileRouter.Models;

namespace FileRouter.Core
{
    /// <summary>某个任务的执行失败概况（v2.7）</summary>
    public sealed class TaskFailureInfo
    {
        /// <summary>任务名称（手动执行时可能是 "-"）</summary>
        public string TaskName { get; set; }
        /// <summary>最近一次失败的规则名</summary>
        public string RuleName { get; set; }
        /// <summary>连续失败次数（中间只要有一次「全成功」的执行就清零）</summary>
        public int ConsecutiveFailures { get; set; }
        /// <summary>最近一次失败时间</summary>
        public DateTime LastFailureTime { get; set; }
        /// <summary>最近一次失败的操作数（复制/移动/解压失败之和）</summary>
        public int LastFailCount { get; set; }
        /// <summary>本次进程内累计失败的操作数</summary>
        public int TotalFailCount { get; set; }
    }

    /// <summary>
    /// 执行失败跟踪器（v2.7 / B2「失败可见化」）。
    ///
    /// 背景：执行异常此前**只在日志里留一行 ERROR** —— 托盘不提示、任务列表也不标红，
    /// 现场要靠人翻日志才知道「某个任务其实一直在失败」。
    /// 现在把每次执行的 <see cref="RouteLogEntry.FailCount"/> 汇总到内存里，供三处使用：
    ///   · 任务列表「状态」列标红 + 悬停说明；
    ///   · 主界面托盘气泡（同一任务限频，避免刷屏）；
    ///   · 日志查询页的「按任务汇总」（那份是查库，这里是即时的）。
    ///
    /// 说明：状态只存在内存里，**重启即清零** —— 历史失败请查日志库，不在这里持久化。
    /// </summary>
    public static class ExecutionMonitor
    {
        private sealed class State
        {
            public readonly object Sync = new object();
            public int Consecutive;
            public int LastFailCount;
            public int Total;
            public DateTime LastTime = DateTime.MinValue;
            public string RuleName = string.Empty;
        }

        private static readonly ConcurrentDictionary<string, State> States =
            new ConcurrentDictionary<string, State>(StringComparer.OrdinalIgnoreCase);

        /// <summary>连续失败达到多少次才提示（默认 1 = 每次失败都提示）；由参数 Notify.FailThreshold 设置</summary>
        private static int _threshold = 1;

        /// <summary>达到阈值时触发（参数：任务名称、概况快照）</summary>
        public static event Action<string, TaskFailureInfo> Failed;

        /// <summary>设置提示阈值（&lt; 1 按 1 处理）</summary>
        public static void SetThreshold(int threshold)
        {
            _threshold = threshold < 1 ? 1 : threshold;
        }

        public static int Threshold
        {
            get { return _threshold; }
        }

        /// <summary>
        /// 记录一次执行结果：有失败则累加连续失败次数（达到阈值抛事件），全成功则清零。
        /// 线程安全；由执行队列线程调用，不会在锁里做任何 I/O。
        /// </summary>
        public static void Record(RouteLogEntry entry)
        {
            if (entry == null) return;
            string task = string.IsNullOrWhiteSpace(entry.TaskName) ? "-" : entry.TaskName.Trim();

            State state = States.GetOrAdd(task, delegate { return new State(); });
            TaskFailureInfo snapshot = null;
            bool fire = false;

            lock (state.Sync)
            {
                if (!entry.HasFailure)
                {
                    // 本次执行全成功 → 连续失败清零（历史累计仍保留，供状态列说明用）
                    state.Consecutive = 0;
                    return;
                }

                state.Consecutive++;
                state.LastFailCount = entry.FailCount;
                state.Total += entry.FailCount;
                state.LastTime = entry.ExecTime;
                state.RuleName = entry.RuleName ?? string.Empty;

                if (state.Consecutive >= _threshold)
                {
                    fire = true;
                    snapshot = new TaskFailureInfo
                    {
                        TaskName = task,
                        RuleName = state.RuleName,
                        ConsecutiveFailures = state.Consecutive,
                        LastFailureTime = state.LastTime,
                        LastFailCount = state.LastFailCount,
                        TotalFailCount = state.Total
                    };
                }
            }

            if (!fire) return;
            Action<string, TaskFailureInfo> handler = Failed;
            if (handler != null)
            {
                try { handler(task, snapshot); } catch { }
            }
        }

        /// <summary>取某个任务的失败概况（没有记录返回 null）</summary>
        public static TaskFailureInfo Get(string taskName)
        {
            if (string.IsNullOrWhiteSpace(taskName)) return null;
            State state;
            if (!States.TryGetValue(taskName.Trim(), out state)) return null;

            lock (state.Sync)
            {
                if (state.Consecutive <= 0) return null;
                return new TaskFailureInfo
                {
                    TaskName = taskName.Trim(),
                    RuleName = state.RuleName,
                    ConsecutiveFailures = state.Consecutive,
                    LastFailureTime = state.LastTime,
                    LastFailCount = state.LastFailCount,
                    TotalFailCount = state.Total
                };
            }
        }

        /// <summary>该任务当前是否处于「连续失败」状态（任务列表状态列标红用）</summary>
        public static bool HasFailure(string taskName)
        {
            return Get(taskName) != null;
        }

        /// <summary>清空某个任务的失败标记（例如任务被重新启用时）</summary>
        public static void Reset(string taskName)
        {
            if (string.IsNullOrWhiteSpace(taskName)) return;
            State state;
            if (States.TryGetValue(taskName.Trim(), out state))
            {
                lock (state.Sync)
                {
                    state.Consecutive = 0;
                }
            }
        }

        /// <summary>清空全部（端到端验收 / 退出时用）</summary>
        public static void ResetAll()
        {
            States.Clear();
        }

        /// <summary>拼一句可读的失败概括（托盘气泡 / 悬停提示共用）</summary>
        public static string Describe(TaskFailureInfo info)
        {
            if (info == null) return string.Empty;
            var sb = new StringBuilder();
            sb.AppendFormat("任务[{0}] 连续 {1} 次执行有失败：最近一次在 {2:yyyy-MM-dd HH:mm:ss}（{3} 项失败",
                info.TaskName, info.ConsecutiveFailures, info.LastFailureTime, info.LastFailCount);
            if (!string.IsNullOrWhiteSpace(info.RuleName)) sb.AppendFormat("，规则：{0}", info.RuleName);
            sb.Append("）");
            return sb.ToString();
        }
    }
}
