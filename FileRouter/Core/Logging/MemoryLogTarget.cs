using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using NLog;
using NLog.Targets;

namespace FileRouter.Core.Logging
{
    /// <summary>
    /// 内存日志目标：为控制台界面提供最近 N 行日志。
    /// 使用环形队列（ConcurrentQueue）收集，避免频繁刷新 UI 造成资源占用。
    /// </summary>
    [Target("Memory")]
    public sealed class MemoryLogTarget : TargetWithLayout
    {
        private readonly ConcurrentQueue<string> _lines = new ConcurrentQueue<string>();
        private int _maxLines = 5000;

        /// <summary>
        /// 队列里的**有效行数**（v2.9.8）。
        /// ⚠ 不能直接用 <c>_lines.Count</c>：<see cref="ConcurrentQueue{T}"/> 的 Count 在 .NET Framework
        ///   上是**遍历所有分段累加**（O(n)），而 <see cref="Write"/> 每写一条日志都要判一次溢出。
        ///   一次批量执行几万个文件时，这条路径会被调用十几万次，每次都数一遍 5000 个元素 ——
        ///   纯属自己拖慢自己（实测是批量执行期间最主要的隐形开销之一）。
        /// </summary>
        private int _count;

        /// <summary>
        /// 控制台显示的最低级别（默认 Info）。
        /// 注意：**ERROR / FATAL 不受此限制，永远进控制台** ——
        /// 用户常把「日志级别」调高来抑制 Info 刷屏，但报错信息一旦被一并滤掉，
        /// 界面上就完全看不到问题，排查成本极高。
        /// </summary>
        private LogLevel _consoleMinLevel = LogLevel.Info;

        /// <summary>最大缓存行数（默认 5000）</summary>
        public int MaxLines
        {
            get { return _maxLines; }
            set { _maxLines = value > 0 ? value : 5000; }
        }

        /// <summary>设置控制台显示的最低级别（ERROR 及以上始终显示）</summary>
        public void SetConsoleMinLevel(LogLevel level)
        {
            _consoleMinLevel = level ?? LogLevel.Info;
        }

        /// <summary>当前控制台最低级别</summary>
        public LogLevel ConsoleMinLevel
        {
            get { return _consoleMinLevel; }
        }

        /// <summary>有新日志写入时触发（由日志线程触发，订阅方需自行切线程）</summary>
        public event Action<string> LineWritten;

        protected override void Write(LogEventInfo logEvent)
        {
            if (logEvent == null) return;

            // ERROR / FATAL 无条件显示；更低的级别按「控制台最低级别」过滤
            if (logEvent.Level.CompareTo(LogLevel.Error) < 0 &&
                logEvent.Level.CompareTo(_consoleMinLevel) < 0)
            {
                return;
            }

            string line;
            try
            {
                line = Layout == null ? logEvent.FormattedMessage : Layout.Render(logEvent);
            }
            catch
            {
                line = logEvent.FormattedMessage;
            }

            _lines.Enqueue(line);
            System.Threading.Interlocked.Increment(ref _count);
            Trim();

            var handler = LineWritten;
            if (handler != null)
            {
                try { handler(line); } catch { /* 订阅方异常不影响日志 */ }
            }
        }

        private void Trim()
        {
            // 一次多清理一些，降低 Trim 频率；计数走 _count，不做 O(n) 的 Count 遍历
            int overflow = System.Threading.Volatile.Read(ref _count) - _maxLines;
            if (overflow <= 0) return;

            string discard;
            int removed = 0;
            for (int i = 0; i < overflow; i++)
            {
                if (!_lines.TryDequeue(out discard)) break;
                removed++;
            }
            if (removed > 0) System.Threading.Interlocked.Add(ref _count, -removed);
        }

        /// <summary>获取当前所有缓存行</summary>
        public List<string> Snapshot()
        {
            return new List<string>(_lines.ToArray());
        }

        /// <summary>清空缓存</summary>
        public void Clear()
        {
            string discard;
            int removed = 0;
            while (_lines.TryDequeue(out discard)) removed++;
            if (removed > 0) System.Threading.Interlocked.Add(ref _count, -removed);
        }

        /// <summary>当前行数</summary>
        public int Count
        {
            get { return System.Threading.Volatile.Read(ref _count); }
        }
    }
}
