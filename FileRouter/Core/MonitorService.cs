using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using FileRouter.Core.Logging;
using FileRouter.Data;
using FileRouter.Models;

namespace FileRouter.Core
{
    /// <summary>手动执行时选中的规则</summary>
    public class ManualSelection
    {
        public long RuleId { get; set; }
        public string RuleName { get; set; }
        public string TaskName { get; set; }

        /// <summary>
        /// 该条规则实际使用的业务日期（已按所属任务的「业务日期偏移」换算）。
        /// 为 null 时回退到 ExecuteManual 传入的统一业务日期
        /// —— 主页任务列表手动执行时，勾选的任务各自带偏移，必须逐条区分。
        /// </summary>
        public DateTime? EffectiveDate { get; set; }

        public ManualSelection()
        {
            RuleName = string.Empty;
            TaskName = string.Empty;
        }
    }

    /// <summary>
    /// 监控调度服务（系统核心）。
    /// 一个**独立后台线程**做调度状态机推进（开始/结束/间隔判断），
    /// 两个后台工作线程分别执行文件操作与监听器维护。
    ///
    /// ⚠ v2.5.1 架构修正（生产环境「调度静默停摆、点停止监控整个软件冻死」）：
    ///   ① 调度从 `System.Threading.Timer`（线程池）换成**专用线程**：线程池被占满时
    ///      Timer 回调会迟迟得不到线程，表现为「界面正常、调度悄悄不动」；
    ///   ② 调度线程**不做任何文件/网络 I/O**：监听器刷新（`Directory.Exists` + 新建/销毁
    ///      `FileSystemWatcher`，在网络盘上可能长时间阻塞）全部丢给 `_watchQueue`；
    ///   ③ 单次 tick 超时会被看门狗记进日志 —— 原先 `_ticking` 一旦卡住就是永久静默停摆，没有任何线索；
    ///   ④ `Stop()` 不再在 UI 线程同步拆监听（拆监听要拿运行时对象的锁），
    ///      否则后台一卡，整个界面直接冻死、只能强杀进程。
    /// </summary>
    public class MonitorService : IDisposable
    {
        /// <summary>单次 tick 超过该毫秒数记 Warn（默认 2 秒；正常 tick 是个位数毫秒）</summary>
        private const int TickSlowWarnMs = 2000;
        /// <summary>单次 tick 超过该毫秒数记 Error（10 秒，基本等同于「已经卡住」）</summary>
        private const int TickStuckErrorMs = 10000;
        /// <summary>停止监控时等调度线程退出的毫秒数（超时就不再等，避免界面上无限等待）</summary>
        private const int SchedulerJoinTimeoutMs = 3000;

        private readonly RouteRuleRepository _ruleRepo;
        private readonly MonitorTaskRepository _taskRepo;
        private readonly RouteLogRepository _logRepo;
        private readonly SettingRepository _settings;
        private readonly WorkdayService _workday;
        private readonly RuleExecutor _executor;
        private readonly LogCleanupService _cleanup;

        private readonly ActionQueue _queue = new ActionQueue("FileRouter.RuleWorker");
        /// <summary>监听器维护队列：与执行队列**分离**，执行再忙也不会挡住「目录出现后重新挂监听」</summary>
        private readonly ActionQueue _watchQueue = new ActionQueue("FileRouter.WatchWorker");
        /// <summary>
        /// 定时扫描队列（v2.7 / A1）：与执行队列**分离**。
        /// 扫描要遍历源目录（几万文件、网络盘上更慢），此前与执行共用一条线程 ——
        /// 一次大目录扫描会把其它任务的执行整个堵在后面。
        /// 现在扫描只做「遍历 + 比对快照 + 判定变化」，**真正的执行仍回执行队列**，
        /// 于是「全局串行写文件」的保证不变，只是扫描不再占用执行线程。
        /// 线程优先级调成 Lowest：闲时不影响其它工作。
        /// </summary>
        private readonly ActionQueue _scanQueue = new ActionQueue("FileRouter.ScanWorker", ThreadPriority.Lowest);
        private readonly List<TaskRuntime> _runtimes = new List<TaskRuntime>();
        /// <summary>任务 Id -> 本次未参与监控的具体原因（用于界面如实说明，不再用「或」笼统描述）</summary>
        private readonly Dictionary<long, string> _inactiveReasons = new Dictionary<long, string>();
        private readonly object _sync = new object();

        private Thread _tickThread;
        private ManualResetEventSlim _tickStop;
        private volatile bool _ticking;
        private volatile bool _running;
        private DateTime _tickStartedAt;
        private DateTime _lastStuckLog = DateTime.MinValue;
        private DateTime _businessDate = DateTime.Today;
        /// <summary>业务日期是否为人工指定（人工指定后不再被 0 点自动切换逻辑“顶回去”）</summary>
        private bool _manualBusinessDate;
        /// <summary>上一次自动推进业务日期时所在的自然日，用于判断是否真的跨天</summary>
        private DateTime _calendarDate = DateTime.Today;

        /// <summary>业务日期发生变化（0 点自动切换或人工切换）</summary>
        public event Action<DateTime> BusinessDateChanged;
        /// <summary>任务/规则运行时结构发生变化，界面需要刷新</summary>
        public event Action RuntimesChanged;
        /// <summary>执行完成一次规则后触发</summary>
        public event Action<RouteLogEntry> RuleExecuted;
        /// <summary>监控的启动/停止状态发生变化</summary>
        public event Action RunningChanged;

        public MonitorService(RouteRuleRepository ruleRepo,
                              MonitorTaskRepository taskRepo,
                              RouteLogRepository logRepo,
                              SettingRepository settings,
                              WorkdayService workday,
                              RuleExecutor executor,
                              LogCleanupService cleanup)
        {
            _ruleRepo = ruleRepo;
            _taskRepo = taskRepo;
            _logRepo = logRepo;
            _settings = settings;
            _workday = workday;
            _executor = executor;
            _cleanup = cleanup;

            _executor.Executed += delegate (RouteLogEntry entry)
            {
                // v2.7（B2）：先记账（连续失败 / 累计失败），再通知界面。
                // 只做内存操作，执行队列线程上不会因此多出任何 I/O。
                try { ExecutionMonitor.Record(entry); } catch { }

                var h = RuleExecuted;
                if (h != null)
                {
                    try { h(entry); } catch { }
                }
            };
        }

        /// <summary>当前业务日期</summary>
        public DateTime BusinessDate
        {
            get { return _businessDate; }
        }

        public bool IsRunning
        {
            get { return _running; }
        }

        #region 生命周期

        /// <summary>启动监控</summary>
        public void Start()
        {
            if (_running) return;
            _running = true;
            _calendarDate = DateTime.Today;

            // 首次启动使用当前日期；若用户此前人工指定过业务日期（停止监控期间选择的），则保留该日期
            if (!_manualBusinessDate) _businessDate = DateTime.Today;

            LogService.Info("========== 开始监控（业务日期 {0}）==========", _businessDate.ToString("yyyy-MM-dd"));
            LogService.Info("软件目录：{0}", Common.AppPaths.BaseDir);

            // 载入清单也走**监听维护队列**：停止时的清理同样在这条队列上，
            // 于是「先停止清理、后重新载入」的顺序天然有序，不会出现「刚点开始就被上一次的
            // 停止清理覆盖成预览清单」的交叉（v2.5.1）。
            _watchQueue.Enqueue(delegate
            {
                try
                {
                    BuildRuntimes(true);
                }
                catch (Exception ex)
                {
                    LogService.Error(ex, "加载监控任务失败");
                }
                finally
                {
                    // 清单就绪后再开调度，避免调度线程在旧/空清单上推进状态机
                    if (_running) StartTickLoop();
                    LogService.Info("监控调度已启动（1 秒精度、独立线程），当前监控任务 {0} 个", GetRuntimes().Count);
                    RaiseRuntimesChanged();
                }
            });

            RaiseRunningChanged();
        }

        /// <summary>
        /// 启动调度专用线程（**不用线程池**：线程池被占满时 Timer 回调会拿不到线程，
        /// 现象就是「界面一切正常、监控却悄悄不再动作」）。
        /// </summary>
        private void StartTickLoop()
        {
            try
            {
                if (_tickStop == null) _tickStop = new ManualResetEventSlim(false);
                else _tickStop.Reset();

                var t = new Thread(TickLoop)
                {
                    IsBackground = true,
                    Name = "FileRouter.Scheduler"
                };
                _tickThread = t;
                t.Start();
            }
            catch (Exception ex)
            {
                LogService.Error(ex, "启动监控调度线程失败");
            }
        }

        /// <summary>让调度线程退出（有超时：调度线程若卡在网络 I/O 上，界面不能跟着一起等）</summary>
        private void StopTickLoop()
        {
            try
            {
                if (_tickStop != null) _tickStop.Set();
                Thread t = _tickThread;
                _tickThread = null;
                if (t != null && t.IsAlive)
                {
                    if (!t.Join(SchedulerJoinTimeoutMs))
                    {
                        LogService.Error("监控调度线程在 {0} ms 内没有退出（很可能卡在文件系统/网络调用上），已放弃等待；" +
                                         "该线程被标记为后台线程，不会阻止程序退出", SchedulerJoinTimeoutMs);
                    }
                }
            }
            catch (Exception ex)
            {
                LogService.Error(ex, "停止监控调度线程时异常");
            }
        }

        private void TickLoop()
        {
            LogService.Info("监控调度线程已启动（1 秒精度、独立线程，不占用线程池）");
            while (_running)
            {
                try { _tickStop.Wait(1000); }
                catch { }
                if (!_running || _tickStop.IsSet) break;
                RunTickSafely();
            }
            LogService.Info("监控调度线程已退出");
        }

        /// <summary>
        /// 跑一次调度并全程留痕：
        /// 原先 `_ticking` 一旦卡住就是**永久静默停摆**（业务日期不再推进、任务状态冻结，
        /// 日志里一个字都没有，现场完全无从判断）。现在慢 tick 与卡住都会明确记日志。
        /// </summary>
        private void RunTickSafely()
        {
            if (_ticking)
            {
                TimeSpan stuck = DateTime.Now - _tickStartedAt;
                if (stuck.TotalSeconds >= 30 && (DateTime.Now - _lastStuckLog).TotalSeconds >= 30)
                {
                    _lastStuckLog = DateTime.Now;
                    LogService.Error("监控调度上一次 tick 已持续 {0:F0} 秒仍未结束（疑似卡在文件系统/网络调用上），" +
                                     "期间的调度已被跳过；请检查源目录/目标目录所在磁盘或网络映射是否可用",
                                     stuck.TotalSeconds);
                }
                return;
            }

            _ticking = true;
            _tickStartedAt = DateTime.Now;
            try
            {
                OnTick();
            }
            catch (Exception ex)
            {
                LogService.Error(ex, "监控调度循环异常");
            }
            finally
            {
                double ms = (DateTime.Now - _tickStartedAt).TotalMilliseconds;
                _ticking = false;
                if (ms >= TickStuckErrorMs)
                {
                    LogService.Error("监控调度一次 tick 耗时 {0:F0} ms（超过 {1} ms），已影响调度精度",
                                     ms, TickStuckErrorMs);
                }
                else if (ms >= TickSlowWarnMs)
                {
                    LogService.Warn("监控调度一次 tick 耗时 {0:F0} ms（超过 {1} ms 阈值）", ms, TickSlowWarnMs);
                }
            }
        }

        /// <summary>停止监控。**不阻塞调用方（UI 线程）**，资源拆解转到监听维护队列上完成。</summary>
        public void Stop()
        {
            if (!_running) return;
            _running = false;
            LogService.Info("正在停止监控...");

            // 1) 先让调度线程退出，之后不会再产生任何新的待执行动作
            StopTickLoop();

            // 2) 界面状态立刻翻转，用户不必等拆解完成
            RaiseRunningChanged();

            // 3) 拆监听 / 重载清单转到后台：销毁网络盘上的 FileSystemWatcher 可能很久，
            //    历史实现把它放在 UI 线程同步做 —— 生产环境实测「一点停止监控整个软件卡死」，
            //    只能强杀进程。现在即便拆解卡住，界面依然可用。
            _watchQueue.Enqueue(delegate
            {
                try
                {
                    DisposeRuntimes();
                    // 停止后仍按当前业务日期加载一份任务清单，供界面预览（状态机不会推进）
                    BuildRuntimes(false);
                    LogService.Info("监控已停止");
                }
                catch (Exception ex)
                {
                    LogService.Error(ex, "停止监控时清理资源失败");
                }
                finally
                {
                    RaiseRuntimesChanged();
                }
            });
        }

        public void Dispose()
        {
            Stop();
            _queue.Dispose();
            _watchQueue.Dispose();
            _scanQueue.Dispose();
        }

        #endregion

        #region 业务日期

        /// <summary>
        /// 人工切换业务日期（仅在监控停止状态下允许，由界面负责约束）。
        /// 人工指定后，当天不再被 0 点自动切换逻辑覆盖。
        /// </summary>
        public void SetBusinessDate(DateTime date)
        {
            if (date.Date == _businessDate)
            {
                _manualBusinessDate = true;
                return;
            }
            if (_running)
            {
                LogService.Warn("监控运行中不允许切换业务日期，请先停止监控");
                return;
            }

            LogService.Info("人工切换业务日期：{0} → {1}",
                _businessDate.ToString("yyyy-MM-dd"), date.ToString("yyyy-MM-dd"));
            _businessDate = date.Date;
            _manualBusinessDate = true;
            // 拆监听 + 重载清单都走监听维护队列（销毁网络盘监听器可能阻塞，不能放在 UI 线程上）
            _watchQueue.Enqueue(delegate
            {
                try
                {
                    DisposeRuntimes();
                    BuildRuntimes(false);
                }
                catch (Exception ex)
                {
                    LogService.Error(ex, "切换业务日期后重载监控任务失败");
                }
                finally
                {
                    RaiseBusinessDateChanged();
                }
            });
        }

        private void AutoAdvanceBusinessDate(DateTime newDate)
        {
            LogService.Info("业务日期自动切换：{0} → {1}",
                _businessDate.ToString("yyyy-MM-dd"), newDate.ToString("yyyy-MM-dd"));
            _businessDate = newDate;
            _manualBusinessDate = false;

            // ⚠ 跨零点的「拆监听 + 重建」同样会创建/销毁监听器、解析目录、查库，
            //    全部挪到监听维护队列上执行：调度线程必须立刻返回，绝不能卡在网络/文件系统调用上（v2.5.1）。
            _watchQueue.Enqueue(delegate
            {
                try
                {
                    // 0) v2.9：跨入新年（1 月 1 日）时，检查新年份的两套日历是否已初始化，
                    //    没有就按「周六日休息」补一份。放在监听维护队列上做，调度线程不碰 I/O。
                    _workday.EnsureYear(newDate.Year);

                    // 1) 停止全部监控任务
                    DisposeRuntimes();

                    // 2) 触发日志清理
                    _queue.Enqueue(delegate { _cleanup.Cleanup(); });

                    // 3) 按新业务日期重建监控任务
                    BuildRuntimes(false);
                }
                catch (Exception ex)
                {
                    LogService.Error(ex, "跨天自动切换业务日期失败");
                }
                finally
                {
                    RaiseBusinessDateChanged();
                }
            });
        }

        private void RaiseRunningChanged()
        {
            var h = RunningChanged;
            if (h != null)
            {
                try { h(); } catch { }
            }
        }

        private void RaiseBusinessDateChanged()
        {
            var h = BusinessDateChanged;
            if (h != null)
            {
                try { h(_businessDate); } catch { }
            }
        }

        private void RaiseRuntimesChanged()
        {
            var h = RuntimesChanged;
            if (h != null)
            {
                try { h(); } catch { }
            }
        }

        #endregion

        #region 任务加载

        private void BuildRuntimes(bool firstLoad)
        {
            // 启动/切换业务日期时都会走这里，是「打开软件要等好几秒」最可能的耗时点，
            // 把耗时记进日志（Debug 级）便于生产环境定位。
            var sw = System.Diagnostics.Stopwatch.StartNew();

            var ruleMap = CollectEnabledRules();
            List<MonitorTask> tasks = _taskRepo.GetEnabled();
            Dictionary<long, string> reasons = ComputeInactiveReasons(ruleMap, tasks, true);

            var newList = new List<TaskRuntime>();
            DateTime now = DateTime.Now;
            foreach (MonitorTask task in tasks)
            {
                if (reasons.ContainsKey(task.Id)) continue;   // 未参与监控：原因已记入 reasons
                var rules = PickRules(task, ruleMap);
                if (rules.Count == 0) continue;
                newList.Add(CreateRuntime(task, rules, now));
            }

            lock (_sync)
            {
                _runtimes.Clear();
                _runtimes.AddRange(newList);
                _inactiveReasons.Clear();
                foreach (var kv in reasons) _inactiveReasons[kv.Key] = kv.Value;
            }

            LogService.Info("业务日期 {0} 已加载监控任务 {1} 个（共启用任务 {2} 个）",
                _businessDate.ToString("yyyy-MM-dd"), newList.Count, tasks.Count);
            LogService.Debug("加载监控任务清单耗时 {0} ms（规则 {1} 条）", sw.ElapsedMilliseconds, ruleMap.Count);

            RaiseRuntimesChanged();
        }

        /// <summary>当前启用中的规则，做成 Id -> 规则的字典（供构建运行清单复用）。</summary>
        private Dictionary<long, RouteRule> CollectEnabledRules()
        {
            var ruleMap = new Dictionary<long, RouteRule>();
            foreach (RouteRule r in _ruleRepo.GetEnabled()) ruleMap[r.Id] = r;
            return ruleMap;
        }

        /// <summary>把任务引用到的规则里、处于启用状态的那些挑出来（顺序保持配置顺序）。</summary>
        private static List<RouteRule> PickRules(MonitorTask task, Dictionary<long, RouteRule> ruleMap)
        {
            var rules = new List<RouteRule>();
            foreach (long rid in task.RuleIds)
            {
                RouteRule rule;
                if (ruleMap.TryGetValue(rid, out rule)) rules.Add(rule);
            }
            return rules;
        }

        /// <summary>
        /// 算出「本次未参与监控的任务 -> 具体原因」。任务列表的「当前运行状态」列直接读它。
        ///
        /// **必须由 BuildRuntimes 与 Reload 共用**：原先只有首次加载会填这张表，
        /// 配置变更走 Reload 时只重建了运行清单、没有刷新原因表，
        /// 于是「新增的、不在监控时段内的任务」会一直显示
        /// 「未在监控（原因未知，请点击【刷新】）」，而且点刷新也不会好
        /// —— 因为刷新只是重查列表，并不会重新计算原因（v1.9b 修复）。
        /// </summary>
        private Dictionary<long, string> ComputeInactiveReasons(
            Dictionary<long, RouteRule> ruleMap, List<MonitorTask> tasks, bool verbose)
        {
            var reasons = new Dictionary<long, string>();
            foreach (MonitorTask task in tasks)
            {
                if (!_workday.IsTaskMatchingDate(task, _businessDate))
                {
                    reasons[task.Id] = "监控时段不含当前日期";
                    if (verbose)
                    {
                        LogService.Debug("任务[{0}] 监控时段不包含业务日期 {1}，今日不参与监控",
                            task.TaskName, _businessDate.ToString("yyyy-MM-dd"));
                    }
                    continue;
                }

                if (PickRules(task, ruleMap).Count == 0)
                {
                    reasons[task.Id] = "未关联启用中的规则";
                    if (verbose)
                    {
                        LogService.Warn("任务[{0}] 未关联任何启用中的规则，今日不参与监控", task.TaskName);
                    }
                }
            }
            return reasons;
        }

        /// <summary>
        /// 取某个任务**本次未参与监控的具体原因**（如「监控时段不含当前日期」「未关联启用中的规则」）。
        /// 返回 null / 空串表示该任务已进入监控清单；任务不存在于清单且拿不到原因时返回 null。
        /// </summary>
        public string GetInactiveReason(long taskId)
        {
            lock (_sync)
            {
                string reason;
                return _inactiveReasons.TryGetValue(taskId, out reason) ? reason : null;
            }
        }

        private TaskRuntime CreateRuntime(MonitorTask task, List<RouteRule> rules, DateTime now)
        {
            // v2.5.4：把「监控目录不存在时处理策略」注入运行时（参数设置 - 通用）。
            // 该策略在创建运行时时确定，改了参数需要重新开始监控才生效。
            // v2.8：把「远程服务器查询」注入运行时 —— 定时扫描采集远程源快照时要用。
            var rt = new TaskRuntime(task, rules, _settings.MissingWatchDirStrategy,
                delegate (long serverId) { return AppServices.RemoteServerRepository.GetById(serverId); });
            TimeSpan tod = now.TimeOfDay;

            if (task.EndTime == task.StartTime)
            {
                if (tod >= task.StartTime)
                {
                    rt.State = TaskRunState.Skipped;
                    rt.LastMessage = "已跳过（单次执行时间已过）";
                    LogService.Warn("任务[{0}] 为单次执行任务，开始时间 {1} 已过，今日跳过",
                        task.TaskName, task.StartTime);
                }
                else
                {
                    rt.State = TaskRunState.Waiting;
                    rt.LastMessage = "等待开始";
                }
            }
            else if (tod >= task.EndTime)
            {
                rt.State = TaskRunState.Skipped;
                rt.LastMessage = "已跳过（已超过结束时间）";
                LogService.Warn("任务[{0}] 已超过结束时间 {1}，今日不再执行", task.TaskName, task.EndTime);
            }
            else
            {
                rt.State = TaskRunState.Waiting;
                rt.LastMessage = tod >= task.StartTime ? "等待启动（补执行）" : "等待开始";
            }
            return rt;
        }

        /// <summary>配置变更后重新加载（尽量保留正在运行任务的监控状态）</summary>
        public void Reload()
        {
            LogService.Info("检测到配置变更，正在重新加载监控任务...");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                Dictionary<long, RouteRule> ruleMap = CollectEnabledRules();
                List<MonitorTask> tasks = _taskRepo.GetEnabled();

                // 关键：配置变更时必须**一起**重算「未参与监控的原因」，
                // 否则新增的「不在监控时段内」的任务会一直显示「原因未知」（v1.9b 修复）。
                Dictionary<long, string> reasons = ComputeInactiveReasons(ruleMap, tasks, true);

                var next = new List<TaskRuntime>();

                foreach (MonitorTask task in tasks)
                {
                    if (reasons.ContainsKey(task.Id)) continue;
                    List<RouteRule> rules = PickRules(task, ruleMap);
                    if (rules.Count == 0) continue;

                    TaskRuntime existing = null;
                    lock (_sync)
                    {
                        foreach (TaskRuntime rt in _runtimes)
                        {
                            if (rt.Task.Id == task.Id) { existing = rt; break; }
                        }
                    }

                    if (existing != null && IsSameDefinition(existing.Task, task))
                    {
                        next.Add(existing);

                        // 定义没变的运行中任务：只需要「换掉任务/规则引用 + 重建监听 + 重采快照」。
                        // 重建 FileSystemWatcher、递归采集源目录快照都可能很慢（目录很大 / 网络路径），
                        // 而 Reload 是保存配置后**在 UI 线程上**同步调用的，
                        // 放在这里就会把界面整个卡死（生产环境反馈「保存任务时软件卡在哪都点不了」）。
                        // 因此这部分挪到后台工作队列，做完再补一次界面刷新 —— 界面不会再被阻塞。
                        TaskRuntime target = existing;
                        MonitorTask newTask = task;
                        List<RouteRule> newRules = rules;
                        _watchQueue.Enqueue(delegate
                        {
                            try
                            {
                                target.Update(newTask, newRules, _businessDate);
                            }
                            catch (Exception ex)
                            {
                                LogService.Error(ex, "任务[{0}] 重载后重建监控失败", newTask.TaskName);
                            }
                            RaiseRuntimesChanged();
                        });
                    }
                    else
                    {
                        // 定义变了：旧的运行时连同监听器一起作废。
                        // **这里不 Dispose** —— 它不在 next 里，会被下面的 removed 收走，
                        // 统一在锁外销毁（Dispose 要拆监听器，网络盘上可能阻塞很久）。
                        next.Add(CreateRuntime(task, rules, DateTime.Now));
                    }
                }

                var removed = new List<TaskRuntime>();
                lock (_sync)
                {
                    foreach (TaskRuntime rt in _runtimes)
                    {
                        if (!next.Contains(rt)) removed.Add(rt);
                    }
                    _runtimes.Clear();
                    _runtimes.AddRange(next);
                    _inactiveReasons.Clear();
                    foreach (var kv in reasons) _inactiveReasons[kv.Key] = kv.Value;
                }
                // 锁外销毁：Dispose 要拆监听器，网络盘上可能阻塞很久（v2.5.1）
                // 而且这里是**在 UI 线程上**被调用的（保存配置后 Reload），更不能同步做。
                if (removed.Count > 0)
                {
                    List<TaskRuntime> dropped = removed;
                    _watchQueue.Enqueue(delegate { DisposeRuntimeList(dropped); });
                }

                LogService.Info("监控任务重新加载完成，当前监控任务 {0} 个（未参与 {1} 个）",
                    next.Count, reasons.Count);
            }
            catch (Exception ex)
            {
                LogService.Error(ex, "重新加载监控任务失败");
            }
            // 把耗时记下来（默认 Debug，不刷屏）：生产环境若再反馈卡顿，日志里能直接看到是哪一步慢
            LogService.Debug("重新加载监控任务耗时 {0} ms", sw.ElapsedMilliseconds);
            RaiseRuntimesChanged();
        }

        private static bool IsSameDefinition(MonitorTask a, MonitorTask b)
        {
            if (a == null || b == null) return false;
            if (a.Id != b.Id) return false;
            if (a.PeriodType != b.PeriodType) return false;
            if (a.DayMode != b.DayMode) return false;
            if (a.StartTime != b.StartTime) return false;
            if (a.EndTime != b.EndTime) return false;
            if (a.MonitorMode != b.MonitorMode) return false;
            if (a.IntervalSeconds != b.IntervalSeconds) return false;
            if (a.AutoRunOnStart != b.AutoRunOnStart) return false;
            if (a.AutoRunOnEnd != b.AutoRunOnEnd) return false;
            if (a.BusinessDateOffset != b.BusinessDateOffset) return false;
            if (a.BusinessDateOffsetMode != b.BusinessDateOffsetMode) return false;
            return SameCodes(a.WeekOptionCodes, b.WeekOptionCodes) && SameCodes(a.MonthOptionCodes, b.MonthOptionCodes);
        }

        private static bool SameCodes(List<int> a, List<int> b)
        {
            if (a == null) a = new List<int>();
            if (b == null) b = new List<int>();
            if (a.Count != b.Count) return false;
            foreach (int v in a) { if (!b.Contains(v)) return false; }
            return true;
        }

        private void DisposeRuntimes()
        {
            List<TaskRuntime> old;
            lock (_sync)
            {
                old = new List<TaskRuntime>(_runtimes);
                _runtimes.Clear();
            }
            // 锁外逐个销毁：TaskRuntime.Dispose 会销毁实时监听器（网络盘上可能阻塞很久），
            // 持着 _sync 做会把 GetRuntimes / 停止监控 / 界面刷新一起拖死（v2.5.1 修正）。
            DisposeRuntimeList(old);
        }

        private static void DisposeRuntimeList(List<TaskRuntime> list)
        {
            if (list == null) return;
            foreach (TaskRuntime rt in list)
            {
                try { rt.Dispose(); }
                catch (Exception ex) { LogService.Error(ex, "销毁任务运行时失败"); }
            }
        }

        /// <summary>获取当前监控任务快照（供界面展示）</summary>
        public List<TaskRuntime> GetRuntimes()
        {
            lock (_sync)
            {
                return new List<TaskRuntime>(_runtimes);
            }
        }

        #endregion

        #region 调度主循环

        /// <summary>
        /// 调度状态机推进（由专用调度线程每秒调用一次）。
        /// ⚠ 这里**只允许做内存操作与入队**，绝不做文件/网络 I/O：
        ///   原先本方法直接调 `rt.TryRefreshRealtime()`，会在任务运行时的锁里
        ///   解析目录、创建/销毁网络盘上的监听器，一旦阻塞，整个调度线程就永久停摆。
        /// </summary>
        private void OnTick()
        {
            DateTime now = DateTime.Now;

            // 1) 只有真正跨过自然日时，才自动推进业务日期
            //    （人工指定的业务日期在当天不会被“顶回去”，这正是此前日期总是自动切回今天的根因）
            if (now.Date != _calendarDate.Date)
            {
                _calendarDate = now.Date;
                AutoAdvanceBusinessDate(now.Date);
                return;
            }

            // 2) 推进每个任务的状态机
            List<TaskRuntime> list;
            lock (_sync) { list = new List<TaskRuntime>(_runtimes); }

            foreach (TaskRuntime rt in list)
            {
                try
                {
                    ProcessRuntime(rt, now);
                }
                catch (Exception ex)
                {
                    LogService.Error(ex, "处理任务[{0}]状态时发生异常", rt.Task.TaskName);
                }
            }
        }

        private void ProcessRuntime(TaskRuntime rt, DateTime now)
        {
            MonitorTask task = rt.Task;
            TimeSpan tod = now.TimeOfDay;

            switch (rt.State)
            {
                case TaskRunState.Waiting:
                    if (tod >= task.StartTime) BeginTask(rt, now);
                    break;

                case TaskRunState.Running:
                    // 到达结束时间：最后执行一次并停止
                    if (task.EndTime > task.StartTime && tod >= task.EndTime)
                    {
                        EndTask(rt, now);
                        break;
                    }

                    if (task.MonitorMode == Common.MonitorMode.Realtime)
                    {
                        // 目录此前不存在导致未能挂载监听器时，这里周期性重试；
                        // 目录一旦被创建就重新挂载，不再出现「启动时目录不存在 → 永不监听」的问题。
                        // ⚠ 刷新监听器要解析目录 + 新建/销毁 FileSystemWatcher（网络盘上可能阻塞很久），
                        //    必须丢到**监听维护队列**上做，绝不能在调度线程上同步执行（v2.5.1 修正）。
                        QueueWatchRefresh(rt);

                        List<long> pending = rt.CollectPendingRules(now);
                        if (pending.Count > 0)
                        {
                            rt.SuppressRules(pending, now);
                            // v2.9.15：实时触发时「源已不在」的规则直接跳过（不写执行日志）。
                            // 多个规则共用一个监听器、又共用同一个源文件时，前一条把它搬走之后，
                            // 后几条不该再各留一条「源文件不存在」的空记录。
                            EnqueueExecute(rt, pending, "实时触发", Common.ExecutionSource.Auto, true);
                        }
                    }
                    else
                    {
                        // v2.6.3：单次执行任务（结束时间 = 开始时间）在队列繁忙时，State 可能仍是
                        // Running（真正置 Finished 的动作为在队列线程上），这里若继续走扫描分支，
                        // `(now - LastScanTime) >= interval` 会成立 → 再排一次扫描 → 快照为空 →
                        // 「全部规则都变了」→ 单次任务被执行两遍。直接不作为即可。
                        if (task.EndTime == task.StartTime) break;

                        int interval = rt.IntervalSeconds;
                        if (interval <= 0) interval = 60;
                        if ((now - rt.LastScanTime).TotalSeconds >= interval)
                        {
                            // v2.7（A1）：三处改动
                            //   ①「本轮扫描是否已排队」用一次性闸门挡住 —— 原来靠『入队前先推 LastScanTime』
                            //     来限频，现在 LastScanTime 只在扫描**真正完成**后才更新（③），
                            //     没有闸门的话下一个 tick 会立刻再排一轮，扫描会越堆越多；
                            //   ② 扫描丢到**独立队列**（最低优先级），大目录遍历不再堵住执行线程；
                            //   ③ 扫描完成后才推进 LastScanTime —— 扫描被拖慢/失败时，
                            //     下一轮不会「假装已经扫过」，避免整个扫描周期被跳过。
                            if (Interlocked.CompareExchange(ref rt.ScanQueued, 1, 0) == 0)
                            {
                                TaskRuntime captured = rt;
                                DateTime scanTime = now;
                                _scanQueue.Enqueue(delegate
                                {
                                    try
                                    {
                                        List<long> changed = captured.DetectChangedRules(scanTime);
                                        captured.LastScanTime = DateTime.Now;

                                        if (changed.Count > 0)
                                        {
                                            LogService.Info("任务[{0}] 定时扫描发现 {1} 条规则源文件发生变化",
                                                captured.Task.TaskName, changed.Count);
                                            // 执行仍回到**执行队列**：全局串行写文件的保证不变
                                            EnqueueExecute(captured, changed, "定时触发");
                                        }
                                    }
                                    catch (Exception ex)
                                    {
                                        LogService.Error(ex, "任务[{0}] 定时扫描失败", captured.Task.TaskName);
                                    }
                                    finally
                                    {
                                        Interlocked.Exchange(ref captured.ScanQueued, 0);
                                    }
                                });
                            }
                        }
                    }
                    break;
            }
        }

        private void BeginTask(TaskRuntime rt, DateTime now)
        {
            MonitorTask task = rt.Task;
            bool singleShot = task.EndTime == task.StartTime;

            rt.StartedAt = now;
            rt.State = TaskRunState.Running;
            rt.LastMessage = "监控中";

            LogService.Info("任务[{0}] 到达开始时间 {1}：{2}；{3}",
                task.TaskName, task.StartTime,
                task.AutoRunOnStart ? "触发一次全部规则" : "未勾选「监控开启时自动执行」，跳过启动执行",
                singleShot ? "仅执行一次" :
                    (task.MonitorMode == Common.MonitorMode.Realtime
                        ? string.Format("开启实时监听（合并处理间隔 {0} 秒）", rt.MergeWindowSeconds)
                        : string.Format("开启定时扫描（扫描间隔 {0} 秒）", rt.IntervalSeconds)));

            // v2.6.3：**无条件**初始化最近扫描时间（单次任务也要）。
            // 原实现只在 `!singleShot` 里设，单次任务的 LastScanTime 停在 DateTime.MinValue，
            // 而 State 立刻变 Running —— 队列里还有别的任务在跑（>1 秒）时，
            // 下一次 tick 就会算成「早就该扫了」，于是单次任务被排第二遍扫描。
            rt.LastScanTime = now;

            if (!singleShot)
            {

                // 「按策略处理缺失的监控目录」= **任务启动的独立一步**（v2.6.1 引入 / v2.6.2 定型）：
                //   · v2.6.0 及以前它只是「挂实时监听的副作用」（写在 ResolveWatchDirectory 里），
                //     于是**定时扫描模式**（不挂 FileSystemWatcher）选了「自动创建」也从不建目录；
                //   · v2.6.2 起把它提到启动这一步、两种监控方式都做，并且**整轮运行只做一次** ——
                //     目录只允许在任务启动时创建，运行期被他人删掉不再重建（要重建就重启任务）。
                // 与挂监听一起排队，靠监听维护队列的 FIFO 保证「先建目录、再挂监听」的顺序。
                QueueEnsureWatchDirs(rt, _businessDate);
                if (task.MonitorMode == Common.MonitorMode.Realtime)
                {
                    // 挂监听要解析目录 + 新建 FileSystemWatcher（网络盘上可能阻塞很久）→ 丢监听维护队列
                    QueueRealtimeStart(rt, _businessDate);
                }
            }

            TaskRuntime captured = rt;
            bool shot = singleShot;
            bool autoRun = task.AutoRunOnStart;
            _queue.Enqueue(delegate
            {
                if (autoRun)
                {
                    ExecuteRules(captured, null, "启动触发", Common.ExecutionSource.MonitorStart);
                }
                captured.SuppressRules(GetRuleIds(captured), DateTime.Now);

                if (!shot && captured.Task.MonitorMode == Common.MonitorMode.Interval)
                {
                    captured.CaptureSnapshots(_businessDate);
                }
                if (shot)
                {
                    captured.State = TaskRunState.Finished;
                    captured.EndedAt = DateTime.Now;
                    captured.LastMessage = "已结束";
                    LogService.Info("任务[{0}] 为单次执行任务，执行结束", captured.Task.TaskName);
                }
                RaiseRuntimesChanged();
            });
        }

        private void EndTask(TaskRuntime rt, DateTime now)
        {
            MonitorTask task = rt.Task;
            LogService.Info("任务[{0}] 到达结束时间 {1}，停止监控{2}", task.TaskName, task.EndTime,
                task.AutoRunOnEnd ? "并执行最后一次" : "（未勾选「监控结束时自动执行」，不执行）");

            // 拆监听同样会销毁网络盘上的 FileSystemWatcher（可能阻塞很久）→ 丢监听维护队列，
            // 调度线程只改状态（v2.5.1）。
            QueueRealtimeStop(rt);
            rt.State = TaskRunState.Finished;
            rt.EndedAt = now;
            rt.LastMessage = "已结束";

            TaskRuntime captured = rt;
            bool autoRun = task.AutoRunOnEnd;
            _queue.Enqueue(delegate
            {
                if (autoRun)
                {
                    ExecuteRules(captured, null, "结束触发", Common.ExecutionSource.MonitorEnd);
                }
                captured.SuppressRules(GetRuleIds(captured), DateTime.Now);
                RaiseRuntimesChanged();
            });
        }

        #endregion

        #region 监听器维护（全部在监听维护队列上执行，调度线程不做 I/O）

        /// <summary>
        /// 把「刷新实时监听」排进监听维护队列。
        /// 用 `WatchRefreshQueued` 抑制重复入队：目录不存在时每个 tick 都会想刷新，
        /// 没有这道闸门会把队列灌满。
        /// </summary>
        private void QueueWatchRefresh(TaskRuntime rt)
        {
            if (rt == null) return;
            if (Interlocked.CompareExchange(ref rt.WatchRefreshQueued, 1, 0) != 0) return;
            _watchQueue.Enqueue(delegate
            {
                try { rt.TryRefreshRealtime(); }
                catch (Exception ex) { LogService.Error(ex, "刷新任务[{0}]实时监听失败", rt.Task.TaskName); }
                finally { Interlocked.Exchange(ref rt.WatchRefreshQueued, 0); }
            });
        }

        /// <summary>把「首次挂载实时监听」排进监听维护队列</summary>
        private void QueueRealtimeStart(TaskRuntime rt, DateTime businessDate)
        {
            if (rt == null) return;
            DateTime date = businessDate;
            _watchQueue.Enqueue(delegate
            {
                try { rt.StartRealtime(date); }
                catch (Exception ex) { LogService.Error(ex, "任务[{0}]开启实时监听失败", rt.Task.TaskName); }
            });
        }

        /// <summary>
        /// 把「按策略补建缺失的监控目录」排进监听维护队列（**任务启动那一刻，实时 / 定时都排**）。
        /// 队列是单线程 FIFO，实时模式下它排在 <see cref="QueueRealtimeStart"/> 之前，
        /// 所以目录会先建好、再挂监听，监听器一定能落在原路径上。
        /// 整轮运行只会真正生效一次（TaskRuntime 内的一次性闸门），重复入队无副作用。
        /// </summary>
        private void QueueEnsureWatchDirs(TaskRuntime rt, DateTime businessDate)
        {
            if (rt == null) return;
            DateTime date = businessDate;
            _watchQueue.Enqueue(delegate
            {
                try { rt.EnsureWatchDirectories(date); }
                catch (Exception ex) { LogService.Error(ex, "任务[{0}] 按策略创建监控目录失败", rt.Task.TaskName); }
            });
        }

        /// <summary>把「关闭实时监听」排进监听维护队列</summary>
        private void QueueRealtimeStop(TaskRuntime rt)
        {
            if (rt == null) return;
            _watchQueue.Enqueue(delegate
            {
                try { rt.StopRealtime(); }
                catch (Exception ex) { LogService.Error(ex, "任务[{0}]关闭实时监听失败", rt.Task.TaskName); }
            });
        }

        #endregion

        #region 执行

        private void EnqueueExecute(TaskRuntime rt, List<long> ruleIds, string trigger,
                                    Common.ExecutionSource source = Common.ExecutionSource.Auto,
                                    bool skipWhenSourceMissing = false)
        {
            if (ruleIds == null || ruleIds.Count == 0) return;
            TaskRuntime captured = rt;
            var ids = new List<long>(ruleIds);
            _queue.Enqueue(delegate
            {
                ExecuteRules(captured, ids, trigger, source, skipWhenSourceMissing);
                RaiseRuntimesChanged();
            });
        }

        /// <summary>执行指定规则（ruleIds 为 null 表示执行任务下全部规则）</summary>
        /// <param name="source">
        /// 写入日志表的执行来源（v2.5.4 起细分）：文件变化触发 = 自动执行，
        /// 任务开始/结束时的批量执行分别记「开启监控」「结束监控」，手动执行记「手动执行」。
        /// </param>
        private void ExecuteRules(TaskRuntime rt, List<long> ruleIds, string trigger,
                                  Common.ExecutionSource source = Common.ExecutionSource.Auto,
                                  bool skipWhenSourceMissing = false)
        {
            if (rt == null || rt.Rules == null || rt.Rules.Count == 0) return;

            // 按任务的「业务日期偏移」处理后，再用于替换规则路径中的日期通配符
            // v2.9：偏移里的「工作日」按任务自己选的日历算（交易所 / 银行间）
            DateTime effective = _workday.OffsetBusinessDate(
                _businessDate, rt.Task.BusinessDateOffset, rt.Task.BusinessDateOffsetMode, rt.Task.CalendarKind);

            if (effective != _businessDate)
            {
                LogService.Info("任务[{0}] 业务日期偏移 {1}：{2} → {3}",
                    rt.Task.TaskName, rt.Task.BusinessDateOffsetDescription,
                    _businessDate.ToString("yyyy-MM-dd"), effective.ToString("yyyy-MM-dd"));
            }

            // v2.9.15：本次触发里有几条规则「源已经不在」被静默跳过。
            // 一条都不记会让人误以为事件丢了；逐条记又太吵（每次实时执行都可能有一条），
            // 所以整批只留一行调试日志 —— 正常看日志时看不到，排查时能把链路串起来。
            int skipped = 0;

            foreach (RouteRule rule in rt.Rules)
            {
                if (ruleIds != null && !ruleIds.Contains(rule.Id)) continue;
                try
                {
                    RouteLogEntry entry = _executor.Execute(rule, effective, rt.Task.TaskName, trigger, null, source,
                        skipWhenSourceMissing);
                    if (entry == null) skipped++;
                }
                catch (Exception ex)
                {
                    LogService.Error(ex, "任务[{0}] 规则[{1}] 执行异常", rt.Task.TaskName, rule.RuleName);
                }
            }

            if (skipped > 0)
            {
                LogService.Debug("任务[{0}] 本次「{1}」共 {2} 条规则因源文件已不存在被跳过（不写执行日志）",
                    rt.Task.TaskName, trigger, skipped);
            }
        }

        private static List<long> GetRuleIds(TaskRuntime rt)
        {
            var ids = new List<long>();
            foreach (RouteRule r in rt.Rules) ids.Add(r.Id);
            return ids;
        }

        /// <summary>
        /// 手动执行：对选中的规则触发一次路由。
        /// 每条可选地携带自己的业务日期（<see cref="ManualSelection.EffectiveDate"/>，
        /// 由调用方按任务的「业务日期偏移」换算好）；未携带时统一使用 businessDate。
        /// </summary>
        public int ExecuteManual(IEnumerable<ManualSelection> selections, DateTime businessDate)
        {
            var list = new List<ManualSelection>(selections);
            if (list.Count == 0) return 0;

            LogService.Info("手动执行开始：业务日期 {0}，选中规则 {1} 条", businessDate.ToString("yyyy-MM-dd"), list.Count);

            _queue.Enqueue(delegate
            {
                foreach (ManualSelection sel in list)
                {
                    try
                    {
                        RouteRule rule = _ruleRepo.GetById(sel.RuleId);
                        if (rule == null)
                        {
                            LogService.Warn("手动执行：规则[{0}] 不存在或已被删除，已跳过", sel.RuleName);
                            continue;
                        }
                        DateTime useDate = sel.EffectiveDate.HasValue ? sel.EffectiveDate.Value : businessDate;
                        // v2.2：日志要记**来源任务**的名称。
                        // 主页任务列表 / 任务列表执行时，调用方已经把所属任务名放进 sel.TaskName；
                        // 只有「规则设置」里直接执行才关联不到任务（那时调用方传的是 "-"），保持 "-"。
                        string taskName = string.IsNullOrWhiteSpace(sel.TaskName)
                            ? "-" : sel.TaskName.Trim();
                        _executor.Execute(rule, useDate, taskName, "手动触发", null, Common.ExecutionSource.Manual);
                    }
                    catch (Exception ex)
                    {
                        LogService.Error(ex, "手动执行规则[{0}]失败", sel.RuleName);
                    }
                }
                LogService.Info("手动执行结束");
                RaiseRuntimesChanged();
            });
            return list.Count;
        }

        /// <summary>待处理任务数（供界面显示，v2.7 起只统计**执行队列**的积压）</summary>
        public int PendingTaskCount
        {
            get { return _queue.Count; }
        }

        /// <summary>待扫描任务数（v2.7：扫描队列独立后单独统计）</summary>
        public int PendingScanCount
        {
            get { return _scanQueue.Count; }
        }

        /// <summary>
        /// 执行队列是否已积压（超过 <see cref="ActionQueue.BacklogThreshold"/>）。
        /// 注意：积压**不会丢弃批次**，只是提示「后台处理速度跟不上上游变化」。
        /// </summary>
        public bool IsBacklogged
        {
            get { return _queue.IsBacklogged; }
        }

        /// <summary>执行队列历史最高积压（状态栏诊断用）</summary>
        public long PeakBacklog
        {
            get { return _queue.PeakBacklog; }
        }

        #endregion
    }
}
