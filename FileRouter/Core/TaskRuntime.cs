using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using FileRouter.Common;
using FileRouter.Core.Logging;
using FileRouter.Models;

namespace FileRouter.Core
{
    /// <summary>任务运行状态</summary>
    public enum TaskRunState
    {
        /// <summary>等待到达开始时间</summary>
        Waiting = 0,
        /// <summary>监控中</summary>
        Running = 1,
        /// <summary>已结束</summary>
        Finished = 2,
        /// <summary>已跳过（程序启动时已超过结束时间）</summary>
        Skipped = 3
    }

    /// <summary>
    /// 单个监控任务的运行时对象：管理文件系统监听器、定时扫描快照与触发防抖。
    /// 所有实际执行动作由 MonitorService 的工作线程串行调度。
    ///
    /// ⚠ v2.5.1 起**严格的锁分工**（修生产环境「调度静默停摆 + 点停止监控整个软件冻死」）：
    ///   · `_pending` / `_suppressUntil` / `_snapshots` 一律用 <see cref="ConcurrentDictionary{TKey,TValue}"/>，
    ///     **不再依赖 `_sync`** —— 原来「监听器回调取 `_sync`」与「拆监听线程持 `_sync` 等回调」会成对互锁，
    ///     只要一次事件在飞行中就会永久卡死。
    ///   · `_sync` 只保护「监听器集合 + 监听方案」这几项内存状态，**临界区里绝不做文件/网络 I/O**。
    ///   · 目录解析（`Directory.Exists`）、监听器创建与销毁（`new FileSystemWatcher` / `Dispose`）、
    ///     递归采快照等一切可能阻塞的操作，全部放在**锁外**执行
    ///     （Z: 这类网络盘上，这些调用可能阻塞很久甚至一直不返回）。
    /// </summary>
    public class TaskRuntime : IDisposable
    {
        /// <summary>执行后自我抑制的基础秒数（实际取 max(它, 合并窗口 + 5)，见 SuppressRules）</summary>
        private const int SuppressSeconds = 10;
        /// <summary>「合并处理间隔」未配置时的兜底秒数</summary>
        private const int DefaultMergeSeconds = 5;
        /// <summary>监听目录缺失时的重试间隔（秒）。太短会在网络盘上反复做 Directory.Exists。</summary>
        private const int WatchRetrySeconds = 15;
        /// <summary>监听目录缺失时最多向上回溯的层数（防止退化成「监听整个卷/共享」）</summary>
        private const int MaxClimbLevels = 3;

        public MonitorTask Task { get; private set; }
        public List<RouteRule> Rules { get; private set; }
        public TaskRunState State { get; set; }
        public DateTime? StartedAt { get; set; }
        public DateTime? EndedAt { get; set; }
        public string LastMessage { get; set; }
        public DateTime LastScanTime { get; set; }

        /// <summary>
        /// 「监听器刷新」是否已排队（由 MonitorService 用 Interlocked 读写）：
        /// 刷新要创建/销毁网络盘上的监听器，必须放到后台队列，绝不能在调度线程上做。
        /// </summary>
        public int WatchRefreshQueued;

        /// <summary>
        /// 「本轮定时扫描」是否已排队（v2.7 / A1，由 MonitorService 用 Interlocked 读写）。
        /// 扫描改为「完成后再推 LastScanTime」之后，必须靠这道闸门防止同一次间隔内重复排队。
        /// </summary>
        public int ScanQueued;

        private readonly List<FileSystemWatcher> _watchers = new List<FileSystemWatcher>();
        private readonly List<string> _watchDirs = new List<string>();
        /// <summary>上一次实际挂载的「监听目录 → 规则 Id」方案签名，用于判断是否需要重建监听器</summary>
        private string _watchPlanSignature = string.Empty;
        /// <summary>监听器发生过缓冲区溢出等错误，需要强制重建（否则可能永久收不到事件）</summary>
        private bool _forceWatchRebuild;
        private readonly ConcurrentDictionary<long, DateTime> _pending =
            new ConcurrentDictionary<long, DateTime>();
        /// <summary>
        /// 源文件快照（规则 Id → 快照）。不设 readonly：定时扫描重记基线时是**整体换引用**
        /// （v2.6.3），避免「先清空再逐条填」中间被队列线程读到空快照、误判全量变化。
        /// </summary>
        private ConcurrentDictionary<long, FileStateSnapshot> _snapshots =
            new ConcurrentDictionary<long, FileStateSnapshot>();
        private readonly ConcurrentDictionary<long, DateTime> _suppressUntil =
            new ConcurrentDictionary<long, DateTime>();
        /// <summary>规则 Id → 期望监听的目录（可能尚不存在）</summary>
        private readonly Dictionary<long, string> _desiredDirs = new Dictionary<long, string>();
        /// <summary>规则 Id → 实际挂载监听器的目录（期望目录不存在时会退到最近的上级目录）</summary>
        private readonly Dictionary<long, string> _resolvedDirs = new Dictionary<long, string>();
        /// <summary>下次重试挂载监听器的时间（避免每秒重建）</summary>
        private DateTime _nextWatchRetry = DateTime.MinValue;
        private readonly object _sync = new object();
        private DateTime _businessDate = DateTime.Today;
        /// <summary>本任务所有路由的目标目录 + 运行目录 Temp（带尾分隔符）。
        /// 落在这些目录下的事件是软件自己造成的，直接忽略，从源头掐掉自我触发。</summary>
        private volatile string[] _ownOutputDirs = new string[0];
        private volatile bool _disposed;

        /// <summary>
        /// 监控目录不存在时的处理策略（v2.5.4，参数设置 - 通用，创建运行时时确定）。
        /// 只影响「解析出的监听目录」用什么口径落地，不参与其它任何路径解析。
        /// </summary>
        private readonly MissingDirStrategy _missingDirStrategy;

        /// <summary>
        /// 远程服务器查询委托（v2.8）：给定时快照采集用。
        /// 由 MonitorService 注入（内部走 AppServices.RemoteServerRepository），
        /// 这样 Core 层不必直接依赖服务容器，E2E 也能换成自己的实现。
        /// 为 null 时，远程规则的快照采集会直接跳过并记 WARN。
        /// </summary>
        private readonly Func<long, Models.RemoteServer> _serverLookup;

        /// <summary>
        /// 「本轮运行内是否已经按「自动创建」策略处理过缺失目录」（v2.6.2）。
        ///
        /// 置位：**任务开启监控**那一刻（<see cref="EnsureWatchDirectories"/>，只做一次）；
        /// 清除：任务结束 / 停止监控（<see cref="StopRealtime"/>，两种监控方式共用这条收尾）。
        ///
        /// 为什么必须是一次性的：自动创建要表达的是「任务启动时源目录还没准备好 → 帮它建好」。
        /// 若在运行期反复执行，就变成「谁把目录删了软件就再建回来」——现场反馈的场景是
        /// 监控过程中目录被他人删掉，此时**不该重建**，而应退到上级目录继续听，等任务下次
        /// 启动时再按策略建。见 <see cref="ResolveWatchDirectory"/>。
        /// </summary>
        private bool _autoCreateDone;

        /// <param name="missingDirStrategy">
        /// 监控目录不存在时的处理策略。默认「上溯到上级」= v2.5.3 及以前的行为；
        /// 选「自动创建」时，**任务开启监控那一刻**把缺失的源文件目录建出来（只建一次，
        /// 见 <see cref="EnsureWatchDirectories"/>），运行期目录被删不再重建。
        /// ⚠ 手动执行规则/任务不会走监听目录解析，因此**不会创建目录**。
        /// </param>
        public TaskRuntime(MonitorTask task, List<RouteRule> rules,
                           MissingDirStrategy missingDirStrategy = MissingDirStrategy.ClimbToParent,
                           Func<long, Models.RemoteServer> serverLookup = null)
        {
            Task = task;
            Rules = rules ?? new List<RouteRule>();
            State = TaskRunState.Waiting;
            LastMessage = "等待开始时间";
            _missingDirStrategy = missingDirStrategy;
            _serverLookup = serverLookup;
        }

        public int IntervalSeconds
        {
            get
            {
                if (Task.MonitorMode != MonitorMode.Interval) return 0;
                return Task.IntervalSeconds > 0 ? Task.IntervalSeconds : MonitorTask.IntervalScanSecondsDefault;
            }
        }

        /// <summary>
        /// 实时模式下的「合并处理间隔」秒数：该时间窗内源文件/文件夹的多次变动只触发一次。
        /// 源文件在短时间内常被反复写入（写一半、追加、加时间戳…），不去重就会一次变动触发多次。
        ///
        /// ⚠ **只对实时模式有意义**（v2.6.3 修正）：原实现没判监控方式，定时任务也会返回
        ///   扫描间隔（默认 60 秒），于是启动时的自身抑制窗口被算成 max(10, 60+5)=65 秒，
        ///   而定时任务的第一次扫描正好落在 60 秒 —— 被自己的抑制窗口罩住，
        ///   整轮变更在「先推进快照基线」的逻辑下被永久丢弃（详见 <see cref="DetectChangedRules"/>）。
        /// </summary>
        public int MergeWindowSeconds
        {
            get
            {
                if (Task.MonitorMode != MonitorMode.Realtime) return DefaultMergeSeconds;
                int v = Task.IntervalSeconds;
                if (v <= 0) v = DefaultMergeSeconds;
                return v < 1 ? 1 : v;
            }
        }

        public RouteRule GetRule(long ruleId)
        {
            foreach (RouteRule r in Rules)
            {
                if (r.Id == ruleId) return r;
            }
            return null;
        }

        /// <summary>当前实际挂载的监听器数量（诊断 / 端到端验收用）</summary>
        public int WatchCount
        {
            get { lock (_sync) { return _watchers.Count; } }
        }

        /// <summary>当前实际挂载监听的目录（诊断 / 端到端验收用，用于区分「上溯到上级」与「自动创建」落在哪一层）</summary>
        public List<string> WatchDirectories
        {
            get { lock (_sync) { return new List<string>(_watchDirs); } }
        }

        public string StateText
        {
            get
            {
                switch (State)
                {
                    case TaskRunState.Waiting: return "等待开始";
                    case TaskRunState.Running: return "监控中";
                    case TaskRunState.Finished: return "已结束";
                    case TaskRunState.Skipped: return "已跳过";
                    default: return string.Empty;
                }
            }
        }

        #region 实时监听

        /// <summary>开启实时监听</summary>
        public void StartRealtime(DateTime businessDate)
        {
            _businessDate = businessDate;
            if (_disposed) return;

            // 方案签名要在**锁外**算：它包含 Directory.Exists（网络盘上可能很慢）
            string plan = ComputeWatchPlanSignature(businessDate);

            // v2.6.3：自身输出目录集合也必须在**提前 return 之前**刷新。
            // 原实现只在 RebuildWatchers 里算，而「改目标路径但没改源路径」时监听方案签名不变、
            // StartRealtime 直接 return —— 集合仍是旧值，新目标目录不在「自身输出」里，
            // 一旦它落在监听范围内，软件就会把自己的输出当成上游新文件持续自我触发。
            _ownOutputDirs = CollectOwnOutputDirs(businessDate);

            lock (_sync)
            {
                // 一致就**不再拆掉重建**：拆—建之间有一段空隙，这期间到达的文件变动会永久丢失；
                // 只有监听方案真的变了（换规则 / 换日期导致目录变化 / 监听器报过错）才重建。
                if (!_forceWatchRebuild && _watchers.Count > 0 &&
                    string.Equals(plan, _watchPlanSignature, StringComparison.Ordinal))
                {
                    _nextWatchRetry = DateTime.MinValue;
                    return;
                }
            }
            RebuildWatchers(businessDate, plan, true);
        }

        /// <summary>
        /// 「监听方案」的签名：把「实际监听的目录 + 该目录覆盖的规则 Id + 该规则的**文件名筛选条件**」
        /// 逐条列出并排序后拼成一个字符串。用于判断配置变更后是否真的需要拆掉监听器重建 —— 方案没变就不拆。
        ///
        /// v2.9.16 起签名里带上筛选条件：匹配器里存的是**已经换过日期占位符**的文件名模式
        /// （`清算_[yyyyMMdd].rar` → `清算_20261128.rar`），业务日期一变、或者用户改了文件列表/筛选列表，
        /// 只要签名跟着变，下一次刷新就会重挂监听器，匹配器随之换成新的口径。
        /// 不带的话：跨天之后匹配器还在用昨天的文件名，当真文件叫 `清算_20261129.rar` 时会被判成
        /// 「不在列表里」而**静默漏触发** —— 这正是这类缓存最容易埋的坑。
        /// </summary>
        private string ComputeWatchPlanSignature(DateTime businessDate)
        {
            var parts = new List<string>();
            List<RouteRule> rules = Rules;
            foreach (RouteRule rule in rules)
            {
                string desired = ComputeWatchDirectory(rule, businessDate);
                if (string.IsNullOrEmpty(desired)) continue;
                string watchDir = ResolveWatchDirectory(desired);
                if (string.IsNullOrEmpty(watchDir)) continue;
                parts.Add(watchDir.ToLowerInvariant() + "#" + rule.Id
                    + "#" + BuildFileFilter(rule, businessDate).Signature);
            }
            parts.Sort(StringComparer.Ordinal);
            return string.Join("|", parts.ToArray());
        }

        /// <summary>重建监听器的结果（在锁外算好，再进锁登记）</summary>
        private sealed class WatchPlan
        {
            public readonly Dictionary<long, string> DesiredDirs = new Dictionary<long, string>();
            public readonly Dictionary<long, string> ResolvedDirs = new Dictionary<long, string>();
            public readonly List<FileSystemWatcher> Watchers = new List<FileSystemWatcher>();
            public readonly List<string> Dirs = new List<string>();
            public string[] OwnOutputDirs = new string[0];
        }

        /// <summary>
        /// 重建监听器。
        /// ⚠ 顺序刻意写成「锁内摘除 → 锁外 Dispose → 锁外创建 → 锁内登记」：
        ///   创建/销毁 FileSystemWatcher 在网络盘上可能阻塞很久，一旦持锁做，
        ///   所有需要这把锁的路径（拆监听、任务状态查询、调度）都会被一起拖死。
        /// </summary>
        private void RebuildWatchers(DateTime businessDate, string plan, bool log)
        {
            List<FileSystemWatcher> old;
            lock (_sync)
            {
                old = new List<FileSystemWatcher>(_watchers);
                _watchers.Clear();
                _watchDirs.Clear();
            }
            DisposeWatchers(old);

            WatchPlan built = BuildWatchers(businessDate, log);
            if (plan == null) plan = ComputeWatchPlanSignature(businessDate);

            lock (_sync)
            {
                _desiredDirs.Clear();
                foreach (var kv in built.DesiredDirs) _desiredDirs[kv.Key] = kv.Value;
                _resolvedDirs.Clear();
                foreach (var kv in built.ResolvedDirs) _resolvedDirs[kv.Key] = kv.Value;
                _watchers.AddRange(built.Watchers);
                _watchDirs.AddRange(built.Dirs);
                _watchPlanSignature = plan;
                _nextWatchRetry = DateTime.MinValue;
            }
            _ownOutputDirs = built.OwnOutputDirs;

            if (log && built.Watchers.Count > 0)
            {
                // 把本次真正生效的监听目录逐条写进日志，便于排查「到底在听哪个目录」
                LogService.Info("任务[{0}] 已开启实时监听，实际监听目录 {1} 个：{2}",
                    Task.TaskName, built.Watchers.Count, string.Join("；", built.Dirs.ToArray()));
            }
        }

        /// <summary>
        /// 挂载监听器（**纯 I/O，必须在锁外调用**）。
        /// 若规则的监听目录尚不存在，则退而监听「最近存在的上级目录」（含子目录），
        /// 这样目录稍后被创建时仍能收到 Created 事件并触发规则；
        /// 但**绝不允许退到盘符根 / 共享根** —— 那等于把整个卷纳入触发范围，该卷上任何写入
        /// 都会触发这些规则（含软件自己的日志、数据库与目标目录）。
        /// </summary>
        private WatchPlan BuildWatchers(DateTime businessDate, bool log)
        {
            var plan = new WatchPlan();
            if (_disposed) return plan;

            var previous = new Dictionary<long, string>();
            lock (_sync)
            {
                foreach (var kv in _resolvedDirs) previous[kv.Key] = kv.Value;
            }

            // 按目录合并，减少 FileSystemWatcher 数量。
            // 键是 ComputeWatchDirectory 归一化后的字符串（去掉尾分隔符、统一反斜杠），
            // 所以 `…\recv` 与 `…\recv\` 会正确并成一条，每个目录只建一个监听器。
            // 值是**该目录下每条规则的路径匹配器**（v2.5.3）：共用监听器，但触发时按路径精确区分。
            var dirRules = new Dictionary<string, List<RulePathMatcher>>(StringComparer.OrdinalIgnoreCase);

            foreach (RouteRule rule in Rules)
            {
                // v2.8：远程源不挂实时监听（SMB/FTP/SFTP 都没有可用的变更通知），
                // 实时任务在选择规则时就被限制为本地规则，这里再兜一道。
                if (rule.IsRemote) continue;

                string desired = ComputeWatchDirectory(rule, businessDate);
                if (string.IsNullOrEmpty(desired)) continue;
                plan.DesiredDirs[rule.Id] = desired;

                string watchDir = ResolveWatchDirectory(desired);
                if (string.IsNullOrEmpty(watchDir))
                {
                    if (log)
                    {
                        LogService.Warn("任务[{0}] 规则[{1}] 监听目录不存在（{2}），且向上找不到可用的上级目录（已到盘符/共享根，为避免监听范围过大不再上溯），暂不挂实时监听，该目录被创建后将自动纳入监控",
                            Task.TaskName, rule.RuleName, desired);
                    }
                    continue;
                }

                if (!string.Equals(watchDir, desired, StringComparison.OrdinalIgnoreCase))
                {
                    if (log)
                    {
                        LogService.Warn("任务[{0}] 规则[{1}] 监听目录不存在（{2}），已改为监听最近存在的上级目录：{3}，该目录被创建后将自动纳入监控",
                            Task.TaskName, rule.RuleName, desired, watchDir);
                    }
                }
                else
                {
                    string before;
                    bool had = previous.TryGetValue(rule.Id, out before);
                    if (log && (!had || !string.Equals(before, watchDir, StringComparison.OrdinalIgnoreCase)))
                    {
                        LogService.Info("任务[{0}] 规则[{1}] 已开始监听目标目录：{2}",
                            Task.TaskName, rule.RuleName, watchDir);
                    }
                }

                plan.ResolvedDirs[rule.Id] = watchDir;

                // v2.5.3：同一目录下的每条规则各自带一个「路径匹配器」，
                // 事件进来时按事件路径分别判定，而不是无条件叫醒该目录下的全部规则。
                List<RulePathMatcher> matchers;
                if (!dirRules.TryGetValue(watchDir, out matchers))
                {
                    matchers = new List<RulePathMatcher>();
                    dirRules[watchDir] = matchers;
                }
                bool known = false;
                for (int i = 0; i < matchers.Count; i++)
                {
                    if (matchers[i].RuleId == rule.Id) { known = true; break; }
                }
                if (!known) matchers.Add(BuildPathMatcher(rule, businessDate));
            }

            plan.OwnOutputDirs = CollectOwnOutputDirs(businessDate);

            foreach (var kv in dirRules)
            {
                try
                {
                    var watcher = new FileSystemWatcher(kv.Key)
                    {
                        IncludeSubdirectories = true,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName |
                                       NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
                        // 64KB 是这个缓冲区在 Win32 上的实际上限：目录树大、短时间写入密集时，
                        // 缓冲区越小越容易溢出，而一旦溢出就会丢事件（表现为「文件夹变了却没触发」）。
                        InternalBufferSize = 64 * 1024,
                        Filter = "*"
                    };
                    List<RulePathMatcher> matchers = kv.Value;
                    watcher.Changed += delegate (object s, FileSystemEventArgs e) { MarkPendingForPath(matchers, e.FullPath, false); };
                    watcher.Created += delegate (object s, FileSystemEventArgs e) { MarkPendingForPath(matchers, e.FullPath, false); };
                    // v2.9.15：删除事件对**文件型**规则没有任何可执行内容（源都删了，无从复制/移动），
                    // 却会把规则叫醒一次、在合并窗口后得到一条「源文件不存在」的自动执行记录。
                    // 最常见的来源就是它自己：规则「不保留源文件」把源搬走 → 删除事件 → 又叫醒自己。
                    watcher.Deleted += delegate (object s, FileSystemEventArgs e) { MarkPendingForPath(matchers, e.FullPath, true); };
                    watcher.Renamed += delegate (object s, RenamedEventArgs e) { MarkPendingForPath(matchers, e.FullPath, false); };
                    watcher.Error += Watcher_Error;
                    watcher.EnableRaisingEvents = true;
                    plan.Watchers.Add(watcher);
                    plan.Dirs.Add(kv.Key);
                }
                catch (Exception ex)
                {
                    LogService.Error(ex, "任务[{0}] 创建文件监听失败：{1}", Task.TaskName, kv.Key);
                }
            }
            return plan;
        }

        /// <summary>
        /// 周期性重试：当此前不存在的监听目录（或其上级）已经出现时，重新挂载监听器。
        /// **必须在后台线程调用**（内部有目录解析与监听器创建，都是阻塞 I/O，不能在调度线程上做）。
        /// </summary>
        public bool TryRefreshRealtime()
        {
            if (_disposed) return false;

            bool force;
            lock (_sync)
            {
                if (_desiredDirs.Count == 0) return false;

                DateTime now = DateTime.Now;
                if (now < _nextWatchRetry) return false;
                _nextWatchRetry = now.AddSeconds(WatchRetrySeconds);

                // 监听器报过错（缓冲区溢出等）时必须无条件重建：溢出之后这个监听器
                // 可能已经漏掉一批事件、个别情况下不再回调，只重建才能继续可靠地收到变动。
                force = _forceWatchRebuild;
                _forceWatchRebuild = false;
            }

            if (!force)
            {
                // 只有某条规则可用的监听目录发生变化时才需要重建监听器
                string plan = ComputeWatchPlanSignature(_businessDate);
                lock (_sync)
                {
                    if (_watchers.Count > 0 &&
                        string.Equals(plan, _watchPlanSignature, StringComparison.Ordinal)) return false;
                }
                RebuildWatchers(_businessDate, plan, true);
            }
            else
            {
                RebuildWatchers(_businessDate, null, true);
            }
            return true;
        }

        /// <summary>
        /// 任务**开启监控**这一刻，按「监控目录不存在时处理策略」处理缺失的源目录。
        ///
        /// 语义（v2.6.2 收紧）：**一轮运行里只做一次**，即任务到点开始监控的那一瞬间。
        /// 之后运行期间无论目录被谁删掉，都**不再重建**（由 <see cref="ResolveWatchDirectory"/>
        /// 退到最近的上级目录继续监听），只有任务结束、下次重新启动才会再建。
        ///
        /// 为什么需要这个独立入口（v2.6.1 修复）：实时模式挂监听时会顺带解析目录，
        /// 但**定时扫描模式根本不挂 FileSystemWatcher**，原实现因此从不解析目录 ——
        /// 表现就是「选了自动创建，定时任务到了自己的开启时间，目录也没被建出来」。
        /// v2.6.2 起把「建目录」与「挂监听」彻底解耦：这个方法是**唯一的创建入口**，
        /// 两种监控方式（实时 / 定时）在开启监控时都调用它；挂监听只负责听，永不建目录。
        ///
        /// ⚠ 只创建、不挂监听；「上溯到上级」策略下是空操作。
        /// ⚠ **只处理本地源规则**（v2.9）：远程源规则直接跳过，不在远程路径上建任何目录。
        /// ⚠ 手动执行规则/任务**不会**走到这里，因此依然不会创建任何目录。
        /// ⚠ 含目录 I/O，只能在后台线程（监听维护队列）上调用。
        /// </summary>
        public void EnsureWatchDirectories(DateTime businessDate)
        {
            if (_disposed) return;
            if (_missingDirStrategy != MissingDirStrategy.AutoCreate) return;

            // 一次性闸门：只在这里「查 + 置位」用了锁，真正的目录 I/O 在锁外做
            lock (_sync)
            {
                if (_autoCreateDone) return;
                _autoCreateDone = true;
            }

            foreach (RouteRule rule in Rules)
            {
                // v2.9：**自动创建只针对本地源**。远程源（SMB / FTP / FTPS / SFTP）一律只走定时扫描，
                // 目录在服务器侧由运维维护，本地既没有权限也不该替它建；
                // 何况这里会对远程路径做目录 I/O，网络不通时会长时间阻塞监听维护队列。
                // 只由扫描去「列目录」，列不到就按「源不存在」处理即可（见 FileStateSnapshot.CaptureRemote）。
                if (rule.IsRemote) continue;

                string desired = ComputeWatchDirectory(rule, businessDate);
                if (string.IsNullOrEmpty(desired)) continue;
                EnsureDirectory(desired);
            }
        }

        /// <summary>
        /// 「自动创建」策略的落地：目录不存在就按原路径（**含多级父目录**）建出来。
        /// 创建失败只记日志（权限不足 / 网络盘不可达 / 路径非法），**绝不抛异常**，
        /// 由 <see cref="ResolveWatchDirectory"/> 自然退到最近的上级目录，不让监控整体失效。
        /// ⚠ 唯一调用方是 <see cref="EnsureWatchDirectories"/>（＝任务启动那一刻）。
        /// ⚠ 含目录 I/O，只能在后台线程调用。
        /// </summary>
        private void EnsureDirectory(string desired)
        {
            try
            {
                if (Directory.Exists(desired)) return;
                Directory.CreateDirectory(desired);
                LogService.Info("任务[{0}] 监控目录不存在，按「自动创建」策略已创建：{1}", Task.TaskName, desired);
            }
            catch (Exception ex)
            {
                LogService.Warn("任务[{0}] 监控目录 {1} 自动创建失败（本次退到最近存在的上级目录监听）：{2}",
                    Task.TaskName, desired, ex.Message);
            }
        }

        /// <summary>
        /// 「期望的监听目录」→「实际挂 FileSystemWatcher 的目录」。
        ///
        /// **永不创建任何目录**（v2.6.2 起）：只做「逐级向上找第一个已存在的目录」这一步，
        /// 找不到（或只到盘符根/共享根）就返回 null、该规则暂不挂监听。
        ///
        /// 每个目录只创建一次、且只在任务启动那一刻 —— 那条路径是
        /// <see cref="EnsureWatchDirectories"/>（由 MonitorService 在开启监控时显式调用，
        /// 实时 / 定时两种方式都调）。本方法只负责「听哪里」：
        ///   · 目录存在（含刚被 EnsureWatchDirectories 建好的）→ 直接听原路径；
        ///   · 目录在监控过程中被删掉 → **不重建**，退到最近的上级目录继续听
        ///     （上级被写入 / 目标目录被重新创建时仍能收到事件并触发规则），
        ///     直到任务下次启动才按「自动创建」策略把它建回来。
        ///
        /// ⚠ 手动执行规则/任务不解析监听目录，所以无论如何都不会创建目录。
        /// ⚠ 本方法含目录 I/O，只能在后台线程（监听维护队列）上调用。
        /// </summary>
        private string ResolveWatchDirectory(string desired)
        {
            if (string.IsNullOrWhiteSpace(desired)) return null;
            return ResolveNearestExistingDirectory(desired);
        }

        /// <summary>
        /// 逐级向上寻找第一个已存在的目录；全部不存在、或只到盘符根/共享根时返回 null。
        /// 最多上溯 <see cref="MaxClimbLevels"/> 层，避免把监听范围放大到整个卷（见 BuildWatchers 的说明）。
        /// </summary>
        private static string ResolveNearestExistingDirectory(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return null;
            string current = dir;
            int guard = 0;
            while (!string.IsNullOrEmpty(current) && guard++ <= MaxClimbLevels)
            {
                if (Directory.Exists(current) && !IsDriveOrShareRoot(current)) return current;
                string parent = Path.GetDirectoryName(current);
                if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.OrdinalIgnoreCase)) break;
                current = parent;
            }
            return null;
        }

        /// <summary>
        /// 是否为盘符根（`C:\`）或共享根（`\\server\share`）。
        /// 这类目录一律不挂监听：源目录暂时不存在时上溯会落到根目录，
        /// 于是「目录创建后自动纳入监控」实际保护的是一整个卷 ——
        /// 该卷上任何写入都会触发这些规则，包括软件自己的日志、数据库、其它任务的目标目录。
        /// </summary>
        public static bool IsDriveOrShareRoot(string path)
        {
            try
            {
                string p = (path ?? string.Empty).Trim();
                // 裸盘符 "C:"（没有反斜杠）语义上是「C 盘当前目录」，用户想表达的多半是 C 盘根 —— 一并按根处理，
                // 否则会被当成一个合法目录挂上监听（`Path.GetFullPath("C:")` 会解析成 C 盘上的当前工作目录）。
                if (p.Length == 2 && p[1] == ':') return true;

                string full = Path.GetFullPath(p);
                string root = Path.GetPathRoot(full);
                if (string.IsNullOrEmpty(root)) return false;
                return string.Equals(full.TrimEnd('\\', '/'), root.TrimEnd('\\', '/'),
                                     StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 本任务所有路由的目标目录 + 运行目录 Temp（带尾分隔符）。
        /// 落在这些目录下的文件事件一律忽略 —— 那是软件自己写出来的，不是上游的新数据。
        /// </summary>
        private string[] CollectOwnOutputDirs(DateTime businessDate)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (RouteRule rule in Rules)
                {
                    if (rule == null || rule.Targets == null) continue;
                    foreach (RouteTarget target in rule.Targets)
                    {
                        if (target == null) continue;
                        string n = NormalizeDir(PathResolver.ResolveText(target.TargetPath, businessDate));
                        if (!string.IsNullOrEmpty(n)) set.Add(n);
                    }
                }
                string temp = NormalizeDir(AppPaths.TempDir);
                if (!string.IsNullOrEmpty(temp)) set.Add(temp);
            }
            catch (Exception ex)
            {
                LogService.Debug("采集任务[{0}]自身输出目录失败：{1}", Task.TaskName, ex.Message);
            }
            return new List<string>(set).ToArray();
        }

        private static string NormalizeDir(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return null;
            try
            {
                dir = Path.GetFullPath(dir);
            }
            catch { }
            return dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                   + Path.DirectorySeparatorChar;
        }

        private bool IsOwnOutput(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath)) return false;
            string[] dirs = _ownOutputDirs;
            for (int i = 0; i < dirs.Length; i++)
            {
                if (fullPath.StartsWith(dirs[i], StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>
        /// 记录待执行标记（监听器回调线程调用）。
        /// 只用无锁字典，**绝不能再取 `_sync`** —— 拆监听时要等监听器回调跑完，
        /// 回调再取 `_sync` 就会和「拆监听线程持锁等回调」互锁（生产环境的永久卡死）。
        ///
        /// v2.5.3 起**按事件路径精确匹配**：同一个目录的 N 条规则共用 1 个监听器，
        /// 但只有「事件路径能对上自己源路径」的那些规则才会被标记（见 <see cref="RulePathMatcher"/>）。
        /// 匹配是纯内存运算（GlobMatcher 内部带 Regex 缓存），回调里依然不做任何 I/O。
        /// </summary>
        /// <param name="deleted">
        /// 这次事件是不是「删除」（v2.9.15）。为 true 时**只叫醒文件夹型规则**：
        /// 文件型规则要的源文件已经不在了，叫醒它必然只能得到一条「源文件不存在」。
        ///
        /// 为什么不做成「整个删除事件都忽略」：文件夹型规则是按目录整体处理的，
        /// 子目录被删可能意味着整批文件需要重新同步，保留原来的行为更安全。
        /// </param>
        private void MarkPendingForPath(List<RulePathMatcher> matchers, string fullPath, bool deleted)
        {
            if (_disposed) return;
            if (IsOwnOutput(fullPath)) return;
            if (matchers == null || matchers.Count == 0) return;

            DateTime now = DateTime.Now;
            for (int i = 0; i < matchers.Count; i++)
            {
                RulePathMatcher m = matchers[i];
                if (m == null) continue;
                if (deleted && !m.IsFolderRule) continue;
                if (m.Matches(fullPath)) _pending[m.RuleId] = now;
            }
        }

        /// <summary>
        /// 规则的「事件路径匹配器」（v2.5.3）。
        ///
        /// 背景：监听器是**按目录**合并的（同一目录 N 条规则共用 1 个 FileSystemWatcher），
        /// 而系统事件只告诉「哪个路径变了」、不知道「这条规则关不关心」。改造前是无条件把
        /// 该目录下的**全部**规则都标记为待执行 —— 生产环境 `Z:\…\K0001_示例券商A\recv`
        /// 一个目录挂了 9 条文件型规则，上游写入 1 个文件就让 9 条全部执行
        /// （其中 8 条在重复复制自己那份早就躺在源目录里的历史文件，白占网络盘 I/O）。
        ///
        /// 做法：把规则源路径里的**日期占位符换成通配符 `*`**（事件发生在哪一天事先无法预判，
        /// 只能按通配处理），得到一条「路径模式」，事件路径命中它才标记这条规则：
        ///   · 文件型规则 → 段数必须相同、逐段通配比对（<see cref="PathPatternMatcher.IsMatch"/>）；
        ///   · 文件夹型规则 → 等于源目录、或落在源目录**之下**（含子目录与目录本身）。
        ///
        /// ⚠ 用 <see cref="PathPatternMatcher"/> 而不是 <see cref="GlobMatcher"/>：
        ///    后者的 `*` 会**跨分隔符**，于是 `Z:\in\[yyyyMMdd]` 会退化成「`Z:\in\` 下任意层级」，
        ///    连顶层的 `Z:\in\a.csv` 都算命中（E2E 场景 K 抓到过这个）。
        ///
        /// ⚠ 判定必须**宁松勿紧**：漏触发 = 功能失效，多触发只是退回改造前的行为。
        ///    所以凡是"算不出来"的情形（模式为空、路径为空、比对抛异常）一律按**命中**处理。
        /// ⚠ 不做「只比文件名」的兜底：那样会把**子目录里的同名文件**也算成自己。
        ///    而带占位符的源路径在逐段通配下本来就能正确命中、源目录被上溯时也只是路径前缀更长，
        ///    不存在因此漏触发的场景。
        ///
        /// 已知取舍：若用户拿通配符当**目录名**（`Z:\in\[yyyyMMdd]`），字符串层面无法区分
        /// 「这一段的 `*` 命中的是日期目录还是同层的一个文件」，所以同层路径也会命中 —— 属于宽松侧。
        /// </summary>
        private sealed class RulePathMatcher
        {
            public readonly long RuleId;

            /// <summary>文件夹型规则（删除事件只叫醒这一类，见 MarkPendingForPath）</summary>
            public bool IsFolderRule { get { return _isFolderRule; } }

            private readonly bool _isFolderRule;
            private readonly string _pattern;       // 源路径模式（日期占位符 → *）
            private readonly bool _requireBelow;    // 模式末段是纯通配符时，必须严格落在下一层
            private readonly RuleFileFilter _fileFilter;   // 文件名筛选条件（v2.9.16，仅文件夹型规则）

            public RulePathMatcher(long ruleId, bool isFolderRule, string pattern, RuleFileFilter fileFilter)
            {
                RuleId = ruleId;
                _isFolderRule = isFolderRule;
                _pattern = pattern ?? string.Empty;
                _requireBelow = isFolderRule && PathPatternMatcher.EndsWithBareWildcard(_pattern);
                _fileFilter = fileFilter ?? RuleFileFilter.AcceptAll;
            }

            public bool Matches(string fullPath)
            {
                if (string.IsNullOrEmpty(fullPath) || _pattern.Length == 0) return true;

                bool pathHit;
                try
                {
                    pathHit = _isFolderRule
                        ? PathPatternMatcher.IsMatchOrBelow(fullPath, _pattern, _requireBelow)
                        : PathPatternMatcher.IsMatch(fullPath, _pattern);
                }
                catch
                {
                    return true;    // 兜底：宁可多跑一次，也不能漏
                }

                if (!pathHit) return false;

                // 文件型规则的源路径本身就是「目录 + 文件名模式」，上面的路径比对已经把文件名算过了；
                // 文件夹型规则的源路径只是个目录，**路径命中不代表这条规则关心这个文件** ——
                // 还要再按规则的文件列表 / 目标筛选过一遍（v2.9.16）。
                if (!_isFolderRule) return true;

                try
                {
                    return _fileFilter.Accepts(Path.GetFileName(fullPath));
                }
                catch
                {
                    return true;    // 兜底同上
                }
            }
        }

        /// <summary>
        /// 一条规则对「文件名」的接受条件（v2.9.16）。
        ///
        /// 背景：文件夹型规则的源路径是个**目录**，路径比对只能判出「这个事件落在源目录下面」，
        /// 判不出「这条规则要不要这个文件」。生产现场就是这样：实时任务下一条文件夹型规则配了
        /// 文件列表（`*.rar`），源目录里任何一个文件被动一下都会把它叫醒，跑一遍却只得到
        /// 「未匹配到文件」—— 白占一次执行、日志里还多一条空记录。
        ///
        /// 判据刻意与执行侧**同一套口径**（不另写一份规则）：
        ///   · 规则「文件列表」（`RuleFileItem`）：非空时，文件名必须命中其中一条；
        ///   · 各路由目标的「筛选文件」（`RouteTarget.FilterMode` + `ExcludeItems`）：
        ///     **任一目标愿意接收**就算这条规则有事可做（多个目标各有各的筛选，不能因为 A 排除就整条不跑）。
        /// 两者都在 `RuleExecutor` 里原样使用，这里只是把「同一个文件会不会被写出去」提前算一遍。
        ///
        /// ⚠ 这里允许用 <see cref="GlobMatcher"/>：它被禁的是**路径**匹配（`*` 会跨分隔符，
        ///    会把别的目录也算进来），而**文件名**匹配本来就是执行侧的实现，用同一份才算口径一致。
        /// ⚠ 判定只在拿得到文件名时收紧；文件名取不到、模式算不出来、比对抛异常，一律**放行**。
        /// </summary>
        private sealed class RuleFileFilter
        {
            /// <summary>不筛：所有文件都能让这条规则有事可做</summary>
            public static readonly RuleFileFilter AcceptAll =
                new RuleFileFilter(new List<string>(), new List<TargetNameFilter>(), false);

            private readonly List<string> _patterns;           // 规则文件列表（已换日期占位符）
            private readonly List<TargetNameFilter> _targets;  // **配了筛选**的路由目标
            private readonly bool _hasUnfilteredTarget;        // 有没有「不筛选、什么都收」的目标

            /// <summary>签名：条件一变就重挂监听器（见 ComputeWatchPlanSignature）</summary>
            public readonly string Signature;

            public RuleFileFilter(List<string> patterns, List<TargetNameFilter> targets, bool hasUnfilteredTarget)
            {
                _patterns = patterns ?? new List<string>();
                _targets = targets ?? new List<TargetNameFilter>();
                _hasUnfilteredTarget = hasUnfilteredTarget;
                Signature = BuildSignature(_patterns, _targets, _hasUnfilteredTarget);
            }

            public bool IsAcceptAll
            {
                get { return _patterns.Count == 0 && _targets.Count == 0 && !_hasUnfilteredTarget; }
            }

            /// <summary>这个文件名能不能让规则「有事可做」</summary>
            public bool Accepts(string fileName)
            {
                if (IsAcceptAll) return true;
                if (string.IsNullOrEmpty(fileName)) return true;   // 判不出来 → 放行

                // 名字里连点都没有的，多半是**目录**（新建/整体移入的子目录），一律放行。
                //
                // 为什么需要这一条：上游把一整个子目录搬进源目录时，Windows 只投递一条「目录已创建」，
                // 里面每个文件**不会有单独的事件**。按文件名筛掉这条目录事件，那一批文件就要等到
                // 下一次有别的动作（或定时扫描）才被处理 —— 实时任务里等于「文件进来了却不动」。
                //
                // 为什么不查磁盘区分文件/目录：watcher 回调里做 I/O，网络盘断线时一次 stat 能挂几十秒，
                // 回调线程被堵住 ⇒ 监听缓冲区溢出 ⇒ 丢的是一整批事件。这里宁可放宽：
                // 代价只是「无扩展名的文件变化也会叫醒规则」，跑一遍没东西可做而已。
                if (fileName.IndexOf('.') < 0) return true;

                if (_patterns.Count > 0)
                {
                    bool inList = false;
                    for (int i = 0; i < _patterns.Count; i++)
                    {
                        if (GlobMatcher.IsMatch(fileName, _patterns[i])) { inList = true; break; }
                    }
                    if (!inList) return false;   // 不在文件列表里 → 这条规则无事可做
                }

                // 只要有一个目标「不筛选」，它对任何文件都收 → 这条规则必然有事可做。
                // 这一条不能省：把不筛选的目标当「不存在」会让「目标 A 排除 rar + 目标 B 什么都收」
                // 被错判成「所有目标都会筛掉 rar」，于是真的漏触发（E2E 场景 AK8 抓到过）。
                if (_hasUnfilteredTarget) return true;

                if (_targets.Count > 0)
                {
                    for (int i = 0; i < _targets.Count; i++)
                    {
                        if (_targets[i].Keeps(fileName)) return true;
                    }
                    return false;   // 每个目标都会把它筛掉 → 跑一遍也不会写出任何东西
                }
                return true;
            }

            private static string BuildSignature(List<string> patterns, List<TargetNameFilter> targets,
                                                 bool hasUnfilteredTarget)
            {
                if (patterns.Count == 0 && targets.Count == 0 && !hasUnfilteredTarget) return "-";

                var parts = new List<string>();
                for (int i = 0; i < patterns.Count; i++) parts.Add("F:" + patterns[i]);
                if (hasUnfilteredTarget) parts.Add("T:*");
                for (int i = 0; i < targets.Count; i++) parts.Add(targets[i].Signature);
                return string.Join("\u0001", parts.ToArray());
            }
        }

        /// <summary>
        /// 一个路由目标的「筛选文件」条件（v2.9.16），语义与 `RuleExecutor.SelectTargetFiles` 完全一致：
        /// 列表为空 = 不筛、全留；保留模式 = 只有命中的才留；排除模式 = 命中的不留。
        /// </summary>
        private sealed class TargetNameFilter
        {
            private readonly bool _keepMode;
            private readonly List<string> _patterns;

            public TargetNameFilter(bool keepMode, List<string> patterns)
            {
                _keepMode = keepMode;
                _patterns = patterns ?? new List<string>();
            }

            public bool HasPatterns { get { return _patterns.Count > 0; } }

            /// <summary>这个目标会不会把该文件写出去</summary>
            public bool Keeps(string fileName)
            {
                if (_patterns.Count == 0) return true;

                bool matched = false;
                for (int i = 0; i < _patterns.Count; i++)
                {
                    if (GlobMatcher.IsMatch(fileName, _patterns[i])) { matched = true; break; }
                }
                return _keepMode ? matched : !matched;
            }

            public string Signature
            {
                get
                {
                    var parts = new List<string>();
                    parts.Add(_keepMode ? "K" : "X");
                    for (int i = 0; i < _patterns.Count; i++) parts.Add(_patterns[i]);
                    return "T:" + string.Join("\u0002", parts.ToArray());
                }
            }
        }

        /// <summary>
        /// 为一条规则构造路径匹配器（v2.5.3；v2.9.16 起带上文件名筛选条件）。
        /// 日期占位符一律换成 `*`（`[yyyyMMdd]`、`[Add]` 都一样），非法的中括号写法保持字面量。
        /// </summary>
        private static RulePathMatcher BuildPathMatcher(RouteRule rule, DateTime businessDate)
        {
            string pattern = null;
            try
            {
                if (rule != null && !string.IsNullOrWhiteSpace(rule.SourcePath))
                {
                    pattern = DatePlaceholder.ToWildcard(rule.SourcePath.Trim());
                }
            }
            catch
            {
                pattern = null;      // 算不出来 → 交给匹配器按「总是命中」兜底
            }
            bool isFolder = rule == null || rule.RuleType != RuleType.File;
            RuleFileFilter filter = isFolder ? BuildFileFilter(rule, businessDate) : RuleFileFilter.AcceptAll;
            return new RulePathMatcher(rule == null ? 0 : rule.Id, isFolder, pattern, filter);
        }

        /// <summary>
        /// 把规则的「文件列表」与各目标的「筛选文件」解析成可判定的条件（v2.9.16）。
        /// 日期占位符按**业务日期**展开 —— 与执行侧 `RuleExecutor` 用的是同一个日期、同一个
        /// <see cref="DatePlaceholder.Replace"/>，否则会出现「触发时说不在列表、执行时说在列表」。
        /// </summary>
        private static RuleFileFilter BuildFileFilter(RouteRule rule, DateTime businessDate)
        {
            if (rule == null) return RuleFileFilter.AcceptAll;
            if (rule.RuleType == RuleType.File) return RuleFileFilter.AcceptAll;

            try
            {
                var patterns = new List<string>();
                if (rule.FileItems != null)
                {
                    foreach (RuleFileItem item in rule.FileItems)
                    {
                        if (item == null || string.IsNullOrWhiteSpace(item.FileName)) continue;
                        string p = DatePlaceholder.Replace(item.FileName.Trim(), businessDate);
                        if (!string.IsNullOrWhiteSpace(p)) patterns.Add(p);
                    }
                }

                var targets = new List<TargetNameFilter>();
                bool anyTargetFilter = false;
                bool hasUnfilteredTarget = false;
                if (rule.Targets != null)
                {
                    foreach (RouteTarget target in rule.Targets)
                    {
                        if (target == null) continue;
                        var tp = new List<string>();
                        if (target.ExcludeItems != null)
                        {
                            foreach (TargetExcludeItem it in target.ExcludeItems)
                            {
                                if (it == null || string.IsNullOrWhiteSpace(it.FileName)) continue;
                                string p = DatePlaceholder.Replace(it.FileName.Trim(), businessDate);
                                if (!string.IsNullOrWhiteSpace(p)) tp.Add(p);
                            }
                        }

                        var filter = new TargetNameFilter(target.FilterMode == TargetFilterMode.Include, tp);
                        if (!filter.HasPatterns)
                        {
                            // 不筛选的目标对任何文件都收 —— 它只影响「最宽松」，不影响「筛掉」
                            hasUnfilteredTarget = true;
                            continue;
                        }
                        anyTargetFilter = true;
                        targets.Add(filter);
                    }
                }

                if (patterns.Count == 0 && !anyTargetFilter && !hasUnfilteredTarget)
                    return RuleFileFilter.AcceptAll;
                return new RuleFileFilter(patterns, targets, hasUnfilteredTarget);
            }
            catch
            {
                return RuleFileFilter.AcceptAll;   // 算不出来 → 按「都关心」放行
            }
        }

        private void Watcher_Error(object sender, ErrorEventArgs e)
        {
            LogService.Error(e.GetException(), "任务[{0}] 文件监听异常（可能缓冲区溢出），已触发全量扫描并重建监听器", Task.TaskName);
            // 除了「全量扫描兜底」，还要**强制重建监听器**：
            // 缓冲区溢出意味着已经丢了一批事件，个别情况下监听器甚至不再回调，
            // 不重建就会出现「规则下的文件夹明明变了、软件却没有任何动作」。
            DateTime arm = DateTime.Now.AddSeconds(-MergeWindowSeconds);
            foreach (RouteRule r in Rules) _pending[r.Id] = arm;
            lock (_sync)
            {
                _forceWatchRebuild = true;
                _nextWatchRetry = DateTime.MinValue;
            }
        }

        private static string ComputeWatchDirectory(RouteRule rule, DateTime businessDate)
        {
            string resolved = PathResolver.ResolveText(rule.SourcePath, businessDate);
            if (string.IsNullOrWhiteSpace(resolved)) return null;

            string dir = rule.RuleType == RuleType.File ? Path.GetDirectoryName(resolved) : resolved;
            if (string.IsNullOrEmpty(dir)) dir = resolved;

            // 逐级向上找到不含通配符且存在的目录
            int guard = 0;
            while (GlobMatcher.HasWildcard(dir) && guard++ < 64)
            {
                string parent = Path.GetDirectoryName(dir);
                if (string.IsNullOrEmpty(parent) || string.Equals(parent, dir, StringComparison.OrdinalIgnoreCase)) break;
                dir = parent;
            }
            // ⚠ 必须归一化后再返回（v2.5.2）：监听目录是「按字符串去重」的键，
            //   否则同一条目录写成 `…\recv` 与 `…\recv\` 会被当成两个目录、白建两个监听器
            //   （`RuleType.File` 走 Path.GetDirectoryName 本来就不带尾分隔符，
            //     而**文件夹型**规则直接返回用户原文，正是踩这个坑的那一类）。
            return PathResolver.NormalizeDirectory(dir);
        }

        /// <summary>
        /// 停止实时监听 / 结束本轮运行。
        ///
        /// ⚠ 定时扫描模式的任务**也**会走到这里（MonitorService 在任务结束时对两种监控方式
        ///   都调用它做统一收尾），因此这里顺带把「本轮是否已按策略建过目录」的闸门清零：
        ///   语义就是「这一轮跑完了，下次重新启动任务才允许再按「自动创建」策略建目录」。
        /// </summary>
        public void StopRealtime()
        {
            List<FileSystemWatcher> old;
            lock (_sync)
            {
                old = new List<FileSystemWatcher>(_watchers);
                _watchers.Clear();
                _watchDirs.Clear();
                _desiredDirs.Clear();
                _resolvedDirs.Clear();
                _nextWatchRetry = DateTime.MinValue;
                _watchPlanSignature = string.Empty;
                _forceWatchRebuild = false;
                _autoCreateDone = false;   // 本轮结束：下次任务启动重新按策略建目录
            }
            // 锁外销毁：Dispose 网络盘上的监听器可能长时间阻塞
            DisposeWatchers(old);
        }

        private void DisposeWatchers(List<FileSystemWatcher> watchers)
        {
            if (watchers == null || watchers.Count == 0) return;
            foreach (FileSystemWatcher w in watchers)
            {
                try { w.EnableRaisingEvents = false; } catch { }
                try { w.Dispose(); } catch { }
            }
            LogService.Info("任务[{0}] 已关闭实时监听", Task.TaskName);
        }

        /// <summary>取出「合并处理间隔」已到期、且未被抑制的待执行规则</summary>
        public List<long> CollectPendingRules(DateTime now)
        {
            var result = new List<long>();
            if (_disposed || _pending.IsEmpty) return result;

            int window = MergeWindowSeconds;
            foreach (var kv in _pending)
            {
                DateTime when;
                if (!_pending.TryRemove(kv.Key, out when)) continue;

                // 期间又被刷新过 → 按新的时间戳重新排队（合并窗口的语义）
                if ((now - when).TotalSeconds < window)
                {
                    _pending[kv.Key] = when;
                    continue;
                }

                DateTime until;
                if (_suppressUntil.TryGetValue(kv.Key, out until) && now < until)
                {
                    // 被抑制（多半是本次执行自己的写入）：**不能直接丢掉**，
                    // 否则抑制期间真正的上游变动会被一并吞掉。顺延到合并窗口之外再看。
                    _pending[kv.Key] = when.AddSeconds(window);
                    continue;
                }
                result.Add(kv.Key);
            }
            return result;
        }

        /// <summary>执行后自我抑制，避免自身写操作再次触发规则</summary>
        public void SuppressRules(IEnumerable<long> ruleIds, DateTime now)
        {
            if (ruleIds == null) return;

            // v2.6.3：定时扫描**不需要**自身抑制。
            // 「抑制」是为了挡住「自己写目标目录 → 监听器又来事件」这条回路；
            // 定时扫描是按快照比对源路径的，自身写入落在目标目录、本就不在扫描范围里；
            // 反过来，这层抑制会把启动后的第一轮扫描吞掉（见 MergeWindowSeconds 的说明）。
            if (Task.MonitorMode != MonitorMode.Realtime) return;

            // ⚠ 抑制窗口必须 ≥ 合并窗口：抑制时间戳是在**入队时**打的，而真正的写入发生在
            //    工作线程上（队列积压时可能晚很久）。窗口比合并窗口短（历史实现固定 3 秒）就必然自我触发。
            int seconds = Math.Max(SuppressSeconds, MergeWindowSeconds + 5);
            DateTime until = now.AddSeconds(seconds);
            foreach (long id in ruleIds)
            {
                _suppressUntil[id] = until;
                DateTime ignored;
                _pending.TryRemove(id, out ignored);
            }
        }

        #endregion

        #region 定时扫描

        /// <summary>记录当前源文件状态（采集在锁外，避免大目录/网络盘遍历时持锁）</summary>
        public void CaptureSnapshots(DateTime businessDate)
        {
            _businessDate = businessDate;

            // 定时模式不挂 FileSystemWatcher，_ownOutputDirs 之前只在 RebuildWatchers 里算，
            // 这里补算一次（纯路径运算、不含磁盘 I/O），供 <see cref="IsOwnOutput"/> 与快照排除使用。
            _ownOutputDirs = CollectOwnOutputDirs(businessDate);

            var fresh = new Dictionary<long, FileStateSnapshot>();
            foreach (RouteRule rule in Rules)
            {
                fresh[rule.Id] = FileStateSnapshot.Capture(rule, businessDate, _serverLookup);
            }

            // v2.6.3：整体替换而不是「先 Clear 再逐条填」。
            // 原实现存在一个清空窗口：队列线程上的 DetectChangedRules 正好在 Clear 之后、
            // 填充之前读到「空快照」，于是把全部规则都判成「源文件全变了」→ 白跑一次全量执行。
            var next = new ConcurrentDictionary<long, FileStateSnapshot>();
            foreach (var kv in fresh) next[kv.Key] = kv.Value;
            _snapshots = next;

            LogService.Debug("任务[{0}] 已记录源文件状态，共 {1} 条规则", Task.TaskName, fresh.Count);
        }

        /// <summary>
        /// 比较源文件状态，返回发生变化的规则 Id（并更新快照）。
        ///
        /// ⚠ 顺序必须是「**先判抑制、后推进快照**」（v2.6.3 修正）：
        ///   原实现先 `_snapshots[rule.Id] = current` 再判抑制并 continue，被抑制的那次变化
        ///   不只是「晚点执行」，而是**永远消失**（下一轮比较已经没有差异了）。
        ///   正确语义与实时模式的「顺延」一致：被抑制就保留旧基线，留到下一轮再比。
        /// </summary>
        public List<long> DetectChangedRules(DateTime now)
        {
            var changed = new List<long>();
            foreach (RouteRule rule in Rules)
            {
                FileStateSnapshot current = FileStateSnapshot.Capture(rule, _businessDate, _serverLookup);
                FileStateSnapshot old;
                _snapshots.TryGetValue(rule.Id, out old);

                // 首次记录（没有基线）视为「全部有变化」，与历史行为一致
                if (old == null)
                {
                    _snapshots[rule.Id] = current;
                    changed.Add(rule.Id);
                    continue;
                }

                if (!current.Differs(old)) continue;

                DateTime until;
                if (_suppressUntil.TryGetValue(rule.Id, out until) && now < until)
                {
                    // 被抑制：**不**推进基线，下一轮再比 —— 变化不能丢
                    continue;
                }

                _snapshots[rule.Id] = current;
                changed.Add(rule.Id);
            }
            return changed;
        }

        #endregion

        public void Dispose()
        {
            _disposed = true;
            StopRealtime();
        }

        /// <summary>
        /// 配置变更后原地刷新任务定义与规则清单（保留当前运行状态，避免重复触发）。
        /// </summary>
        public void Update(MonitorTask task, System.Collections.Generic.List<RouteRule> rules, DateTime businessDate)
        {
            Task = task;
            Rules = rules ?? new System.Collections.Generic.List<RouteRule>();
            _businessDate = businessDate;

            if (State != TaskRunState.Running) return;
            // 运行中的任务：监听目录可能已变化，重建监听 / 重新记录快照
            if (Task.MonitorMode == MonitorMode.Realtime)
            {
                StartRealtime(businessDate);
            }
            else
            {
                // ⚠ 这里**刻意不再**按「自动创建」策略补建目录（v2.6.2）：
                //   目录只允许在任务启动那一刻（EnsureWatchDirectories）创建一次，
                //   运行期改配置属于「任务已经在跑」，不是新的启动 —— 缺目录就按
                //   最近存在的上级目录继续扫，重启任务时才会再建。
                CaptureSnapshots(businessDate);
            }
            LastScanTime = DateTime.Now;
        }
    }
}
