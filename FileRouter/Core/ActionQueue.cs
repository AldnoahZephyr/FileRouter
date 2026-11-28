using System;
using System.Collections.Concurrent;
using System.Threading;
using FileRouter.Core.Logging;

namespace FileRouter.Core
{
    /// <summary>
    /// 串行后台任务队列：文件复制/解压/删除动作在这个后台线程上顺序执行，
    /// 避免并发写同一目录、避免抢占主线程，同时把资源占用降到最低。
    ///
    /// v2.7（A1「队列与扫描解耦」）改了入队语义：
    ///   · **不再丢批次**。原实现是 `if (_queue.Count > 500) { 记一条 Error; return; }`，
    ///     丢掉的正是**待执行的路由动作** —— 上游连续写入、目标盘很慢时队列打满，
    ///     结果「少转发一批」，而界面上完全看不见（用户不会去翻日志）。
    ///     现在改为**无上限继续排队**，超过阈值只做**限频告警**（每分钟最多一条），
    ///     积压数量由界面状态栏实时展示（<see cref="Count"/> / <see cref="IsBacklogged"/>）。
    ///   · 队列长度只用于提示，不用于拒绝。真正的「不重复执行」由 TaskRuntime 的
    ///     合并窗口与快照基线保证，与队列长度无关。
    /// </summary>
    public sealed class ActionQueue : IDisposable
    {
        /// <summary>积压告警阈值（超过就开始在状态栏提示并限频写 WARN，但**照样入队**）</summary>
        public const int BacklogThreshold = 500;

        /// <summary>同一队列两条积压告警之间的最小间隔</summary>
        private static readonly long WarnIntervalTicks = TimeSpan.TicksPerMinute;

        private readonly BlockingCollection<Action> _queue =
            new BlockingCollection<Action>(new ConcurrentQueue<Action>());

        private readonly Thread _worker;
        private volatile bool _disposed;

        private long _peak;
        private long _lastWarnTicks;
        private long _processed;

        public ActionQueue(string name) : this(name, ThreadPriority.BelowNormal)
        {
        }

        public ActionQueue(string name, ThreadPriority priority)
        {
            _worker = new Thread(Run)
            {
                IsBackground = true,
                Name = string.IsNullOrEmpty(name) ? "FileRouter.Worker" : name,
                Priority = priority
            };
            _worker.Start();
        }

        /// <summary>当前待处理任务数</summary>
        public int Count
        {
            get { return _queue.Count; }
        }

        /// <summary>是否已启动且空闲</summary>
        public bool IsIdle
        {
            get { return _queue.Count == 0; }
        }

        /// <summary>当前积压是否已超过告警阈值（界面用于标色提示）</summary>
        public bool IsBacklogged
        {
            get { return _queue.Count > BacklogThreshold; }
        }

        /// <summary>历史最高积压（诊断 / 状态栏用）</summary>
        public long PeakBacklog
        {
            get { return Interlocked.Read(ref _peak); }
        }

        /// <summary>已处理的任务总数（诊断 / 端到端验收用）</summary>
        public long ProcessedCount
        {
            get { return Interlocked.Read(ref _processed); }
        }

        /// <summary>入队（**永不丢弃**；积压超过阈值时限频告警，由界面展示积压数量）</summary>
        public void Enqueue(Action action)
        {
            if (action == null || _disposed) return;

            int count = _queue.Count;
            if (count > BacklogThreshold) WarnBacklog(count);

            try
            {
                _queue.Add(action);
            }
            catch (InvalidOperationException)
            {
                // 已 CompleteAdding（程序退出中）—— 这是唯一会「排不上」的情况
                return;
            }

            int after = _queue.Count;
            long peak = Interlocked.Read(ref _peak);
            while (after > peak)
            {
                long old = Interlocked.CompareExchange(ref _peak, after, peak);
                if (old == peak) break;
                peak = old;
            }
        }

        private void WarnBacklog(int count)
        {
            long now = DateTime.UtcNow.Ticks;
            long last = Interlocked.Read(ref _lastWarnTicks);
            if (now - last < WarnIntervalTicks) return;
            if (Interlocked.CompareExchange(ref _lastWarnTicks, now, last) != last) return;

            LogService.Warn("后台队列积压 {0} 项（告警阈值 {1}）：将继续按顺序执行、**不丢弃**任何批次；" +
                            "若长时间居高不下，请检查目标磁盘/网络盘写入速度，或调整任务的合并处理间隔/扫描间隔",
                count, BacklogThreshold);
        }

        /// <summary>清空未处理的任务</summary>
        public void Clear()
        {
            Action item;
            while (_queue.TryTake(out item)) { }
        }

        private void Run()
        {
            try
            {
                foreach (Action action in _queue.GetConsumingEnumerable())
                {
                    if (_disposed) break;
                    try
                    {
                        action();
                    }
                    catch (Exception ex)
                    {
                        LogService.Error(ex, "后台任务执行异常");
                    }
                    Interlocked.Increment(ref _processed);
                }
            }
            catch (ObjectDisposedException) { }
            catch (Exception ex)
            {
                LogService.Error(ex, "后台工作线程异常退出");
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _queue.CompleteAdding(); } catch { }
        }
    }
}
