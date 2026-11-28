using System;
using System.Collections.Generic;
using System.Windows.Forms;
using FileRouter.Common;
using FileRouter.Core.Logging;
using FileRouter.Data;
using FileRouter.Models;

namespace FileRouter.Core
{
    /// <summary>
    /// 定时自动退出 / 重启服务（参数设置 - 通用）。
    ///
    /// 组成只有两块：
    /// ① <see cref="IsTimeInTaskRange"/> / <see cref="FindConflictingTask"/> —— **纯内存**的时点冲突判定，
    ///    参数设置保存与任务保存共用同一份口径，E2E 也直接测这两个函数；
    /// ② 一个 5 秒一跳的 UI 线程定时器 —— 到达设定时点后触发 <see cref="Triggered"/> 事件，
    ///    由主窗体订阅执行真正的退出 / 重启（退出的收尾动作都在主窗体里，这里不重复造）。
    ///
    /// 为什么用 Forms.Timer 而不是线程定时器：触发后要关窗、停监控、弹提示，
    /// 全是 UI 线程的活，从后台线程再 BeginInvoke 一道纯属绕路。
    /// </summary>
    public sealed class AutoExitService : IDisposable
    {
        /// <summary>轮询间隔（毫秒）。5 秒足够准 —— 时点精确到秒，用户不需要秒级触发。</summary>
        private const int TickIntervalMs = 5000;

        private readonly SettingRepository _settings;
        private readonly Func<IEnumerable<MonitorTask>> _taskSource;
        private readonly Timer _timer;

        /// <summary>上次轮询时刻。用「上次 < 目标 ≤ 现在」的区间判定跨点，
        /// 而不是「现在恰好等于目标」—— 程序忙起来跳过某一秒是常事。</summary>
        private DateTime _lastCheck;

        /// <summary>到达设定时点后触发。参数 = 设定的动作。**在 UI 线程触发**。</summary>
        public event Action<AutoExitAction> Triggered;

        public AutoExitService(SettingRepository settings, Func<IEnumerable<MonitorTask>> taskSource)
        {
            _settings = settings;
            _taskSource = taskSource;
            _lastCheck = DateTime.Now;
            _timer = new Timer { Interval = TickIntervalMs };
            _timer.Tick += delegate { Check(); };
        }

        /// <summary>启动轮询（Main 窗体加载后调用一次）</summary>
        public void Start()
        {
            _timer.Start();
        }

        public void Dispose()
        {
            _timer.Dispose();
        }

        private void Check()
        {
            try
            {
                DateTime now = DateTime.Now;
                DateTime last = _lastCheck;
                _lastCheck = now;

                if (!_settings.AutoExitEnabled) return;
                if (Triggered == null) return;

                // 目标时点在今天的位置；用 (last, now] 判定是否跨过它
                DateTime target = now.Date + _settings.AutoExitTime;
                if (target > last && target <= now)
                {
                    AutoExitAction action = _settings.AutoExitAction;
                    LogService.Info("定时{0}时点已到（每日 {1:hh\\:mm\\:ss}），开始执行",
                        EnumText.AutoExitActionText(action), _settings.AutoExitTime);
                    _timer.Stop();          // 只触发一次；重启后的新进程会重新起定时器
                    Triggered(action);
                }
            }
            catch (Exception ex)
            {
                // 后台巡检绝不能把 UI 线程炸了
                LogService.Error(ex, "自动退出/重启巡检异常");
            }
        }

        // ================================================================
        // 时点冲突判定（纯内存，设置保存与任务保存共用）
        // ================================================================

        /// <summary>
        /// 时点是否落在任务运行区间 [start, end] 内（**两端含** —— 恰好压在开始/结束
        /// 时间上也会和「开始/结束触发」抢窗口，同样算冲突）。
        /// end &lt; start 属于数据异常（任务保存处已拦），这里按「不算冲突」放过，不扩大拦截面。
        /// </summary>
        public static bool IsTimeInTaskRange(TimeSpan time, TimeSpan start, TimeSpan end)
        {
            if (end < start) return false;
            return time >= start && time <= end;
        }

        /// <summary>
        /// 在任务列表里找「运行区间包含时点」的任务。
        /// 只看 **启用中** 的任务 —— 停用的任务本来就不跑，不为它拦设置；
        /// 以后重新启用时，任务保存处的校验会把冲突拦下来。
        /// </summary>
        /// <returns>第一个冲突任务的名称；没有冲突返回 null</returns>
        public static string FindConflictingTask(IEnumerable<MonitorTask> tasks, TimeSpan time)
        {
            if (tasks == null) return null;
            foreach (MonitorTask t in tasks)
            {
                if (t == null || t.Status != EnableStatus.Enabled) continue;
                if (IsTimeInTaskRange(time, t.StartTime, t.EndTime)) return t.TaskName;
            }
            return null;
        }
    }
}
