using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FileRouter.Common;
using FileRouter.Core.Remote;
using FileRouter.Core.Logging;
using FileRouter.Data;
using FileRouter.Models;

namespace FileRouter.Core
{
    /// <summary>
    /// 路由规则执行引擎。
    /// 负责：源路径解析（日期通配符 + * 通配符）→ 复制/移动 → 解压 → 递归展平 →
    /// 按「筛选文件方式」决定哪些文件写进目标目录 → 记录日志。
    ///
    /// v2.3 定案的两条口径（改代码前务必先读）：
    /// ① **筛选只作用于「本次路由进来的文件」**（压缩包解压出来的、源文件夹复制/移动过来的），
    ///    目标目录里原本就存在的文件一概不碰。
    /// ② **筛选在任何写入之前判定** —— 被筛掉的文件根本不会写进目标目录，
    ///    所以既不会覆盖目标目录里的同名文件，也不会出现「先覆盖、再删除」这种破坏性动作。
    ///    为此解压统一改成「解压到唯一临时目录 → 展平 → 筛选 → 把留下的复制到目标目录」。
    ///
    /// v2.4 追加一条：
    /// ③ **解压以「源文件」为单位只做一次**（<see cref="PrepareSharedExtract"/>），同一规则下
    ///    多个路由共享同一份解压结果 —— 各路由只负责各自筛选、各自写入自己的目标目录。
    ///    压缩包本身的去留（KeepArchive）仍是**按路由**决定的。
    ///
    /// v2.9.8 追加一条（性能，改回去之前先读）：
    /// ④ **逐文件的成功记录只进「执行内容明细」，不再写运行日志**（复制了 / 移动了 / 已过滤 走 Debug）。
    ///    一个 60 GB、几万个文件的目录手动执行一次，这几行 Info 会刷出几万条：当天运行日志涨到几百 MB，
    ///    主界面控制台也要跟着刷几万行 —— 而控制台的渲染与裁剪全在 UI 线程上（每 400 ms 一批），
    ///    表现就是「跑完之后点软件卡住、未响应」。失败仍然走 Error/Warn，一条不少。
    ///
    /// v2.9.15 追加一条：
    /// ⑤ **实时触发时「源已经不在」不算一次执行**（<c>skipWhenSourceMissing</c>）——
    ///    不写日志表、不打开始/结束两行，只在调试日志里留一句。
    ///    多个规则共用一个监听器、又共用同一个源文件时，前一条规则把它搬走之后，
    ///    后面那些规则不该再各留一条「源文件不存在」的空记录。
    /// </summary>
    public class RuleExecutor
    {
        private readonly RouteLogRepository _logRepo;

        /// <summary>
        /// 远程服务器查询委托（v2.8）。为 null 时远程规则执行会直接报「服务器不存在」，
        /// 手动执行与调度执行都由 <see cref="AppServices"/> 注入真实实现。
        /// </summary>
        private readonly Func<long, RemoteServer> _serverLookup;

        public RuleExecutor(RouteLogRepository logRepo, Func<long, RemoteServer> serverLookup = null)
        {
            _logRepo = logRepo;
            _serverLookup = serverLookup;
        }

        /// <summary>日志记录动作回调（用于界面提示）</summary>
        public event Action<RouteLogEntry> Executed;

        /// <summary>
        /// 执行单条规则。
        /// </summary>
        /// <param name="rule">规则（需已加载 FileItems / Targets 子表）</param>
        /// <param name="businessDate">业务日期</param>
        /// <param name="taskName">触发任务名称（手动执行为“-”）</param>
        /// <param name="trigger">触发方式描述，如：启动触发、结束触发、实时触发、定时触发、手动触发</param>
        /// <param name="targets">仅执行指定路由目标；为 null 时执行全部</param>
        /// <param name="source">执行来源：自动执行 / 手动执行（写入日志表）</param>
        /// <param name="skipWhenSourceMissing">
        /// 源文件/源目录不存在时**直接跳过、不写执行日志**（v2.9.15）。
        ///
        /// 只给「实时触发」用：同一个目录下挂 N 条规则共用一个监听器，事件是按路径精确匹配的，
        /// 但匹配只能按「日期通配后的路径模式」判，且**执行发生在合并窗口之后**——
        /// 到那一刻源文件可能已经不在了（最常见：上一条同名源文件的规则「不保留源文件」把它搬走了，
        /// 或者上一次执行自己搬走源文件后留下的删除事件又把规则叫醒了一次）。
        /// 这时再去执行，只会得到一条「源文件不存在」的空日志，既有误导性又白占日志表。
        ///
        /// 手动执行、启动触发、结束触发**不传这个开关**：那是用户/调度明确要求跑一次，
        /// 源不存在必须照旧说出来。
        /// </param>
        public RouteLogEntry Execute(RouteRule rule, DateTime businessDate, string taskName, string trigger,
            IEnumerable<RouteTarget> targets = null, ExecutionSource source = ExecutionSource.Auto,
            bool skipWhenSourceMissing = false)
        {
            // 耗时从「进方法」起算到「写日志前」：含远程物化（下载）与回写删除，
            // 这是用户感知的「这一次规则执行花了多久」的完整口径。
            var swElapsed = System.Diagnostics.Stopwatch.StartNew();
            var lines = new ExecLines();
            var stats = new ExecStats();
            var entry = new RouteLogEntry
            {
                BusinessDate = businessDate.ToString("yyyy-MM-dd"),
                TaskName = taskName ?? string.Empty,
                RuleName = rule == null ? string.Empty : rule.RuleName,
                ExecTime = DateTime.Now,
                ExecutionSource = source
            };

            if (rule == null)
            {
                entry.Content = "规则为空，无法执行";
                entry.FailCount = 1;
                entry.ElapsedMs = (int)swElapsed.ElapsedMilliseconds;
                Save(entry);
                return entry;
            }

            // v2.9.15：实时触发下「这次事件跟这条规则无关」的情形在这里就收口 ——
            // 连「开始执行规则」都不打，也不往 RouteLog 里插空记录，界面上不会再多出一条
            // 「源文件不存在」的自动执行行。
            //
            // 判据只看**此刻**源还在不在：事件是路径精确匹配进来的，走到这里却没了，
            // 说明它已经被别人消费掉（或上一次执行自己搬走）。
            // 远程规则不在这里判：它的源在远端，要连上去才知道，那个判断已经在 MaterializeRemote 里。
            if (skipWhenSourceMissing && !rule.IsRemote && ShouldSkipMissingLocalSource(rule, businessDate))
            {
                LogService.Debug("【{0}】任务[{1}] 规则[{2}] 本次触发时源已不存在（{3}），静默跳过，不写执行日志",
                    trigger, taskName, rule.RuleName, PathResolver.ResolveText(rule.SourcePath, businessDate));
                return null;
            }

            LogService.Info("【{0}】任务[{1}] 开始执行规则[{2}]，业务日期：{3}",
                trigger, taskName, rule.DisplayName, entry.BusinessDate);

            // v2.8：远程源的执行方式是「先物化到本地临时目录，再走原来的执行链路」——
            // 解压 / 筛选 / 复制 / 移动 / 计数 / 明细收集全部复用，不需要为远程再写一套。
            RemoteMaterial material = null;
            try
            {
                RouteRule effective = rule;
                bool canRun = true;

                if (rule.IsRemote)
                {
                    material = MaterializeRemote(rule, businessDate, lines, stats);
                    if (material == null)
                    {
                        // 失败原因已经写进明细（认证失败 / 服务器不存在 / 网络错误）
                        canRun = false;
                    }
                    else if (material.Count == 0)
                    {
                        canRun = false;
                        lines.AddNote("远程源未匹配到任何文件：" + material.DisplayPath);
                        LogService.Warn("规则[{0}] 远程源未匹配到任何文件：{1}", rule.RuleName, material.DisplayPath);
                    }
                    else
                    {
                        effective = material.BuildProxyRule(rule);
                    }
                }

                if (canRun) ExecuteBody(effective, businessDate, targets, lines, stats);
            }
            catch (Exception ex)
            {
                stats.Failures++;
                lines.AddAction("执行异常：" + ex.Message);
                LogService.Error(ex, "规则[{0}]执行异常", rule.RuleName);
            }
            finally
            {
                if (material != null)
                {
                    // 先把「被搬走的文件」回写到远端（不保留源文件时），再清理本地临时目录
                    try { WriteBackRemoteDeletes(rule, material, lines, stats); }
                    catch (Exception ex)
                    {
                        stats.Failures++;
                        lines.AddNote("回写删除远程源文件时出错：" + ex.Message);
                        LogService.Error(ex, "规则[{0}] 回写删除远程源文件失败", rule.RuleName);
                    }
                    material.Dispose();
                }
            }

            entry.Content = lines.Build();
            // v2.7：本次执行的计数（供「按任务汇总」与失败提示使用）
            entry.FileCount = stats.Files;
            entry.FailCount = stats.Failures;
            // v2.9.7：本次执行耗时（毫秒）
            entry.ElapsedMs = (int)swElapsed.ElapsedMilliseconds;

            Save(entry);
            LogService.Info("【{0}】任务[{1}] 规则[{2}] 执行结束，共 {3} 条明细（成功 {4} 个文件，失败 {5} 项，耗时 {6}）",
                trigger, taskName, rule.RuleName, lines.Count, stats.Files, stats.Failures, entry.ElapsedText);
            return entry;
        }

        /// <summary>
        /// 单次执行的计数器（v2.7）。**按调用传参**而不是放在字段上：
        /// 同一份执行器可能被不同线程使用（手动执行 / 调度队列），字段会串数据。
        /// </summary>
        private sealed class ExecStats
        {
            /// <summary>成功写入目标目录的文件数（复制 + 移动）</summary>
            public int Files;
            /// <summary>失败的操作数（复制/移动/解压失败、执行异常）</summary>
            public int Failures;
        }

        /// <summary>
        /// 一次执行的明细收集器（v2.7.2）。**分两段输出**：
        ///   ① <b>动作段</b>：真正动过文件的 —— 解压 / 复制 / 移动，以及这些动作的失败；
        ///   ② <b>说明段</b>：压根没参与动作的 —— 未匹配到文件 / 命中筛选被过滤 / 源不存在 / 主动跳过。
        ///
        /// 只改「拼进日志的先后」，**执行与筛选的次序一步没变**：
        /// 筛选依然发生在写入之前（<see cref="SelectTargetFiles"/> 先判定、后写入），
        /// 「已过滤」这类说明照样在判定的那一刻就产生，只是最后才拼到正文末尾。
        ///
        /// 动机：以前说明行混在动作行中间，一次执行有几百个文件时，开头一屏全是
        /// 「未匹配到文件[…]」「已过滤（…）」，要往下翻很久才看到到底复制了什么。
        /// </summary>
        private sealed class ExecLines
        {
            /// <summary>动作行（解压 / 复制 / 移动 / 失败），排在前面</summary>
            private readonly List<string> _actions = new List<string>();

            /// <summary>说明行（未匹配 / 已过滤 / 源不存在 / 跳过），排在后面</summary>
            private readonly List<string> _notes = new List<string>();

            public int Count
            {
                get { return _actions.Count + _notes.Count; }
            }

            /// <summary>实际动过文件（含动作失败）—— 排在前面</summary>
            public void AddAction(string text)
            {
                _actions.Add(text);
            }

            /// <summary>没参与动作（未匹配 / 被过滤 / 不存在 / 主动跳过）—— 排在后面</summary>
            public void AddNote(string text)
            {
                _notes.Add(text);
            }

            /// <summary>拼成写进日志表的正文：动作在前、说明在后</summary>
            public string Build()
            {
                if (_actions.Count == 0 && _notes.Count == 0) return "无任何文件需要处理。";

                var all = new List<string>(_actions.Count + _notes.Count);
                all.AddRange(_actions);
                all.AddRange(_notes);
                return string.Join("\r\n", all);
            }
        }

        private void Save(RouteLogEntry entry)
        {
            try
            {
                entry.Id = _logRepo.Insert(entry);
            }
            catch (Exception ex)
            {
                LogService.Error(ex, "写入路由日志表失败");
            }

            var handler = Executed;
            if (handler != null)
            {
                try { handler(entry); } catch { }
            }
        }

        #region 远程源物化（v2.8）

        /// <summary>
        /// 实时触发时「这次事件跟这条规则无关，直接跳过」（v2.9.15 / v2.9.17）。
        ///
        /// 只在「源确实不该在」时跳过。**位置本身连不上**（网络盘掉线、凭据失效）不算无关：
        /// 那是一个必须让人看见的错误，跳过就等于把它藏了 —— 交给执行链路去报「源位置连接失败」。
        /// </summary>
        private static bool ShouldSkipMissingLocalSource(RouteRule rule, DateTime businessDate)
        {
            if (HasLocalSource(rule, businessDate)) return false;
            return SourceLocationProbe.DescribeUnreachable(
                PathResolver.ResolveText(rule.SourcePath, businessDate)) == null;
        }

        /// <summary>
        /// 规则此刻是否还有「可处理的源」（v2.9.15，只给实时触发的过滤用）。
        ///
        /// 文件型 → 解析出来的路径里至少有一个真存在；文件夹型 → 至少有一个目录存在。
        /// 解析本身要和 <see cref="ExecuteFileRule"/> 用同一套口径（<see cref="PathResolver"/>），
        /// 否则会出现「这里说有、执行时说没有」的错位。
        ///
        /// ⚠ 判断不出来（解析抛异常，典型是网络盘瞬断）一律返回 **true**：
        ///    宁可多跑一次、多留一条「源文件不存在」的记录，也不能因为一次探不到就把真实数据漏掉。
        /// </summary>
        private static bool HasLocalSource(RouteRule rule, DateTime businessDate)
        {
            try
            {
                if (rule.RuleType == RuleType.File)
                {
                    foreach (string f in PathResolver.ResolveFiles(rule.SourcePath, businessDate))
                    {
                        if (File.Exists(f)) return true;
                    }
                    return false;
                }

                foreach (string d in PathResolver.ResolveDirectories(rule.SourcePath, businessDate))
                {
                    if (Directory.Exists(d)) return true;
                }
                return false;
            }
            catch
            {
                return true;
            }
        }

        /// <summary>按规则类型分派到文件 / 文件夹的执行分支</summary>
        private void ExecuteBody(RouteRule rule, DateTime businessDate, IEnumerable<RouteTarget> targets,
            ExecLines lines, ExecStats stats)
        {
            if (rule.RuleType == RuleType.File)
            {
                ExecuteFileRule(rule, businessDate, targets, lines, stats);
            }
            else
            {
                ExecuteFolderRule(rule, businessDate, targets, lines, stats);
            }
        }

        /// <summary>
        /// 远程源「物化」结果：把远端匹配到的文件先下载到本地临时目录，
        /// 之后原执行链路（解压 / 筛选 / 复制 / 移动）把它当普通本地文件处理。
        /// </summary>
        private sealed class RemoteMaterial : IDisposable
        {
            /// <summary>本地临时目录根</summary>
            public string TempRoot { get; private set; }

            /// <summary>远端源路径（仅日志展示用）</summary>
            public string DisplayPath;

            /// <summary>是否文件夹型规则（决定要不要保留相对目录结构）</summary>
            public bool IsFolder;

            /// <summary>物化成功的文件数</summary>
            public int Count;

            /// <summary>「本地临时文件 → 远端完整路径」，回写删除时用</summary>
            public readonly Dictionary<string, string> RemoteByLocal =
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            public RemoteMaterial()
            {
                TempRoot = FileUtil.CreateUniqueTempDir(AppPaths.TempDir, "remote");
                DisplayPath = string.Empty;
            }

            /// <summary>
            /// 构造一条「看起来像本地规则」的代理规则交给原执行链路：
            /// 源路径指向临时目录，其余（文件项 / 路由目标 / 规则类型）原样沿用。
            /// </summary>
            public RouteRule BuildProxyRule(RouteRule origin)
            {
                var proxy = new RouteRule
                {
                    Id = origin.Id,
                    Category1 = origin.Category1,
                    Category2 = origin.Category2,
                    RuleName = origin.RuleName,
                    Remark = origin.Remark,
                    RuleType = origin.RuleType,
                    SourcePath = IsFolder ? TempRoot : Path.Combine(TempRoot, "*"),
                    SourceKind = SourceLocation.Local,
                    RemoteServerId = 0,
                    RemoteServerName = string.Empty,
                    Status = origin.Status,
                    FileItems = new List<RuleFileItem>(origin.FileItems),
                    Targets = new List<RouteTarget>(origin.Targets)
                };
                return proxy;
            }

            public void Dispose()
            {
                FileUtil.TryDeleteDirectory(TempRoot);
            }
        }

        /// <summary>
        /// 把远端源下载到本地临时目录。
        ///
        /// 失败（服务器不存在 / 认证失败 / 网络错误 / 暂停期）时返回 null，并把原因写进明细；
        /// 成功但一个文件都没匹配到时返回空 material（由调用方记「未匹配到任何文件」）。
        /// </summary>
        private RemoteMaterial MaterializeRemote(RouteRule rule, DateTime businessDate, ExecLines lines, ExecStats stats)
        {
            RemoteServer server = (_serverLookup == null || rule.RemoteServerId <= 0)
                ? null : _serverLookup(rule.RemoteServerId);

            if (server == null)
            {
                stats.Failures++;
                lines.AddNote(string.Format("远程服务器不存在（可能已被删除），规则无法执行：{0}", rule.RuleName));
                LogService.Warn("规则[{0}] 引用的远程服务器 Id={1} 不存在", rule.RuleName, rule.RemoteServerId);
                return null;
            }

            if (RemoteFailureGuard.IsBlocked(server.Id))
            {
                stats.Failures++;
                lines.AddNote(string.Format("远程服务器[{0}] 认证连续失败，已暂停重试（剩余 {1} 秒），本次跳过",
                    server.Name, RemoteFailureGuard.RemainingSeconds(server.Id)));
                return null;
            }

            string relative = DatePlaceholder.Replace(rule.SourcePath ?? string.Empty, businessDate);
            string remotePath = server.BuildFullPath(relative);

            var material = new RemoteMaterial();
            material.IsFolder = rule.RuleType != RuleType.File;
            material.DisplayPath = remotePath;

            bool ok = false;
            try
            {
                using (IRemoteProvider provider = RemoteProviderFactory.Open(server))
                {
                    // v2.9.17：**先确认连接，再判断源是否存在**。
                    // SMB 的 LogonUser 不校验密码、FTP 的 FtpWebRequest 根本不连，
                    // 密码过期 / 写错时下面那些「取不到东西」的分支会一路退化成本地口径
                    // （「源文件不存在」），把连接问题说成没有数据 —— 现场就是这么被误导的。
                    provider.VerifySession();
                    RemoteFailureGuard.Reset(server.Id);

                    if (rule.RuleType == RuleType.File)
                    {
                        string dir, pattern;
                        RemotePath.Split(remotePath, out dir, out pattern);

                        List<RemoteFileInfo> listed = provider.ListFiles(dir, pattern);
                        if (listed.Count == 0)
                        {
                            // 连接已经确认过（上面那一步），这里才轮到判「源到底在不在」：
                            // 目录都没有 ≠ 目录里有但不匹配，两者给的话必须不一样。
                            if (!provider.DirectoryExists(dir))
                            {
                                stats.Failures++;
                                lines.AddNote("已连接远端，但源目录不存在：" + dir);
                                LogService.Warn("规则[{0}] 远程源目录不存在：{1}", rule.RuleName, dir);
                                return null;
                            }

                            // 目录在、只是没有匹配的文件：交给调用方记「远程源未匹配到任何文件」
                        }

                        foreach (RemoteFileInfo f in listed)
                        {
                            string local = Path.Combine(material.TempRoot, f.Name);
                            provider.DownloadFile(f.FullPath, local);
                            material.RemoteByLocal[local] = f.FullPath;
                            material.Count++;
                            lines.AddAction(string.Format("下载了：{0} → 本地临时目录（{1}）",
                                f.FullPath, FileUtil.FormatSize(f.Size)));
                        }
                    }
                    else
                    {
                        if (!provider.DirectoryExists(remotePath))
                        {
                            stats.Failures++;
                            lines.AddNote("已连接远端，但源文件夹不存在：" + remotePath);
                            LogService.Warn("规则[{0}] 远程源文件夹不存在：{1}", rule.RuleName, remotePath);
                            return null;
                        }

                        foreach (RemoteFileInfo f in provider.ListFilesRecursive(remotePath, "*"))
                        {
                            // 保留相对目录结构：文件夹型规则的路由目标是按相对路径落盘的
                            string rel = f.FullPath.Substring(remotePath.Length).TrimStart('\\', '/');
                            if (rel.Length == 0) rel = f.Name;
                            string local = Path.Combine(material.TempRoot, rel.Replace('/', '\\'));

                            provider.DownloadFile(f.FullPath, local);
                            material.RemoteByLocal[local] = f.FullPath;
                            material.Count++;
                            lines.AddAction(string.Format("下载了：{0} → 本地临时目录（{1}）",
                                f.FullPath, FileUtil.FormatSize(f.Size)));
                        }
                    }
                }
                ok = true;
            }
            catch (RemoteAuthException ex)
            {
                RemoteFailureGuard.MarkAuthFailure(server.Id, server.Name);
                stats.Failures++;
                // v2.9.17：把「连接阶段就失败」和「连上了但源没有」分开说 ——
                // 以前一律落在「源文件不存在」上，运维会去核对上游有没有发文件，方向全错。
                lines.AddAction("远程连接失败（认证未通过）：" + ex.Message
                    + "；请检查账号密码是否已过期或被修改");
                LogService.Warn("规则[{0}] 远程服务器[{1}] 连接失败（认证）：{2}", rule.RuleName, server.Name, ex.Message);
            }
            catch (Exception ex)
            {
                stats.Failures++;
                lines.AddAction(string.Format("远程连接失败（{0}）：{1}", server.DisplayText, ex.Message));
                LogService.Error(ex, "规则[{0}] 连接远程服务器失败", rule.RuleName);
            }
            finally
            {
                if (!ok)
                {
                    material.Dispose();
                    material = null;
                }
            }

            return material;
        }

        /// <summary>
        /// 「不保留源文件」的回写（v2.8）：远程文件被搬走后，本地临时文件也会消失，
        /// 这里根据物化时的映射找出「已经不在的临时文件」，把对应的远端文件删掉。
        ///
        /// 判据刻意复用原链路的真实结果（Move 成功 = 源文件消失），
        /// 而不是再解析一遍规则配置 —— 多个路由目标、筛选、Move 失败等情况都已由原链路处理过。
        /// </summary>
        private void WriteBackRemoteDeletes(RouteRule rule, RemoteMaterial material, ExecLines lines, ExecStats stats)
        {
            if (material.IsFolder == false || material.RemoteByLocal.Count == 0) return;

            var pending = new List<string>();
            foreach (var kv in material.RemoteByLocal)
            {
                if (!File.Exists(kv.Key)) pending.Add(kv.Value);
            }
            if (pending.Count == 0) return;

            RemoteServer server = _serverLookup == null ? null : _serverLookup(rule.RemoteServerId);
            if (server == null) return;
            if (RemoteFailureGuard.IsBlocked(server.Id))
            {
                lines.AddNote(string.Format("远程服务器[{0}] 处于认证暂停期，未能删除 {1} 个远端源文件", server.Name, pending.Count));
                return;
            }

            try
            {
                using (IRemoteProvider provider = RemoteProviderFactory.Open(server))
                {
                    RemoteFailureGuard.Reset(server.Id);
                    foreach (string remotePath in pending)
                    {
                        try
                        {
                            provider.DeleteFile(remotePath);
                            lines.AddAction("已删除远程源文件：" + remotePath);
                            LogService.Info("已删除远程源文件：{0}", remotePath);
                        }
                        catch (Exception ex)
                        {
                            stats.Failures++;
                            lines.AddAction(string.Format("删除远程源文件失败：{0}，原因：{1}", remotePath, ex.Message));
                            LogService.Error(ex, "删除远程源文件失败：{0}", remotePath);
                        }
                    }
                }
            }
            catch (RemoteAuthException ex)
            {
                RemoteFailureGuard.MarkAuthFailure(server.Id, server.Name);
                stats.Failures++;
                lines.AddNote("回写删除远程源文件失败（认证失败）：" + ex.Message);
            }
            catch (Exception ex)
            {
                stats.Failures++;
                lines.AddNote("回写删除远程源文件失败：" + ex.Message);
            }
        }

        #endregion

        #region 文件类型规则

        /// <summary>
        /// 源取不到时的收口（v2.9.17）：**先判「连不上」，再判「确实没有」**。
        ///
        /// 生产把远端共享映射成盘符（`Z:\…\recv`）当本地规则跑，服务器密码到期后
        /// `File.Exists` 只是返回 false —— 旧代码直接写「源文件不存在：Z:\…」，
        /// 运维拿着这句话去核对上游发没发文件，方向完全错了。
        ///
        /// 现在多问一句「根还摸得到吗」（<see cref="SourceLocationProbe"/>）：
        ///   · 摸不到 → 「源位置连接失败：…」并计入失败数（这是要人来处理的错，不是空跑）；
        ///   · 摸得到 → 维持原来的「源文件 / 源文件夹不存在：…」（确实没有，不算失败）。
        /// </summary>
        private static void ReportMissingSource(ExecLines lines, RouteRule rule, string shownPath,
            bool isFolder, ExecStats stats)
        {
            string unreachable = SourceLocationProbe.DescribeUnreachable(shownPath);
            if (unreachable != null)
            {
                stats.Failures++;
                string msg = string.Format("源位置连接失败：{0}（{1}）—— 未能确认源{2}是否存在，本次未执行",
                    shownPath, unreachable, isFolder ? "文件夹" : "文件");
                lines.AddAction(msg);
                LogService.Warn("规则[{0}] {1}", rule.RuleName, msg);
                return;
            }

            string text = isFolder ? "源文件夹不存在：" : "源文件不存在：";
            lines.AddNote(text + shownPath);
            LogService.Warn("规则[{0}] {1}{2}", rule.RuleName, text, shownPath);
        }

        private void ExecuteFileRule(RouteRule rule, DateTime businessDate, IEnumerable<RouteTarget> targets, ExecLines lines, ExecStats stats)
        {
            List<string> candidates = PathResolver.ResolveFiles(rule.SourcePath, businessDate);
            var existing = new List<string>();
            foreach (string f in candidates)
            {
                if (File.Exists(f)) existing.Add(f);
            }

            if (existing.Count == 0)
            {
                ReportMissingSource(lines, rule, PathResolver.ResolveText(rule.SourcePath, businessDate),
                    false, stats);
                return;
            }

            var targetList = ToList(targets, rule.Targets);
            if (targetList.Count == 0)
            {
                lines.AddNote("规则未配置任何路由目标，已跳过。");
                return;
            }

            foreach (string sourceFile in existing)
            {
                // v2.4：解压提升到「源文件」这一层 —— 同一个压缩包**只全量解压一次**，
                // 解压结果（临时目录 + 展平后的文件清单）由本规则下所有路由共享；
                // 各路由只是各自筛选、各自写入自己的目标目录，各自决定压缩包去留（KeepArchive 是按路由配的）。
                // 这样「N 个路由」不再产生 N 次全量解压。
                ExtractedArchive extract = PrepareSharedExtract(sourceFile, targetList, lines, stats);
                try
                {
                    foreach (RouteTarget target in targetList)
                    {
                        ExecuteFileToTarget(sourceFile, rule, target, businessDate, lines, extract, stats);
                    }
                }
                finally
                {
                    // 共享临时目录在所有路由都处理完之后才清理（源文件层，一次）
                    FileUtil.TryDeleteDirectory(extract.TempDir);
                }
            }
        }

        /// <summary>
        /// 一个源压缩包「解压一次」的结果，供同一规则下的所有路由共享（v2.4）。
        ///
        /// 解压按**源文件**为单位执行，而不是按路由：只要该规则下有**任意一个**路由
        /// 「是否解压 = 是」，就全量解压一次；各路由从同一份 <see cref="Files"/> 里各自筛选。
        /// </summary>
        private sealed class ExtractedArchive
        {
            /// <summary>是否需要做解压（该规则下至少有一个路由的解压 = 是）</summary>
            public bool Requested;
            /// <summary>源文件是不是受支持的压缩包（仅在 <see cref="Requested"/> 时有意义）</summary>
            public bool IsArchive;
            /// <summary>解压是否成功（仅在 <see cref="IsArchive"/> 为真时有意义）</summary>
            public bool Ok;
            /// <summary>共享临时目录，由源文件层统一清理</summary>
            public string TempDir;
            /// <summary>解压并展平后得到的文件清单（目标目录里的落点文件名取自这里）</summary>
            public List<string> Files;

            public ExtractedArchive()
            {
                Files = new List<string>();
            }
        }

        /// <summary>
        /// 按源文件准备（共享的）解压结果。只在确有路由需要解压、且源文件确是压缩包时才真正解压。
        /// 失败不抛异常 —— 失败信息记进日志，各路由会各自回退成「把源文件送过去」兜底。
        /// </summary>
        private ExtractedArchive PrepareSharedExtract(string sourceFile, List<RouteTarget> targets, ExecLines lines, ExecStats stats)
        {
            var result = new ExtractedArchive();

            foreach (RouteTarget t in targets)
            {
                if (t.IsExtract == ExtractOption.Yes) { result.Requested = true; break; }
            }
            if (!result.Requested) return result;

            // 后缀就不在支持列表里：不必丢给解压库去抛一个看不懂的异常
            result.IsArchive = ArchiveExtractor.IsArchive(sourceFile);
            if (!result.IsArchive) return result;

            try
            {
                result.TempDir = FileUtil.CreateUniqueTempDir(AppPaths.TempDir, "extract");
                int count = ArchiveExtractor.ExtractTo(sourceFile, result.TempDir, delegate (string msg) { LogService.Debug(msg); });
                lines.AddAction(string.Format("解压了：{0}，共 {1} 个文件", sourceFile, count));

                // 递归展平：压缩包里内层套的文件夹提到根（同名追加 _1、_2…）
                ArchiveExtractor.FlattenFolder(result.TempDir, delegate (string msg) { LogService.Debug(msg); });

                result.Files.AddRange(FileUtil.SafeGetFiles(result.TempDir, false));
                result.Ok = true;
            }
            catch (Exception ex)
            {
                result.Ok = false;
                if (stats != null) stats.Failures++;
                lines.AddAction(string.Format("解压失败：{0}，原因：{1}", sourceFile, ex.Message));
                LogService.Error(ex, "解压失败：{0}", sourceFile);
            }
            return result;
        }

        private void ExecuteFileToTarget(string sourceFile, RouteRule rule, RouteTarget target, DateTime businessDate,
            ExecLines lines, ExtractedArchive extract, ExecStats stats)
        {
            string destDir = PathResolver.ResolveText(target.TargetPath, businessDate);
            if (string.IsNullOrWhiteSpace(destDir)) return;

            try
            {
                FileUtil.EnsureDirectory(destDir);
            }
            catch (Exception ex)
            {
                if (stats != null) stats.Failures++;
                lines.AddAction(string.Format("创建目标目录失败：{0}，原因：{1}", destDir, ex.Message));
                LogService.Error(ex, "创建目标目录失败：{0}", destDir);
                return;
            }

            string destFile = Path.Combine(destDir, Path.GetFileName(sourceFile));

            // 本次「准备写进目标目录」的文件清单。**先按筛选规则过一遍，只有留下的才真正写**，
            // 所以被筛掉的文件既不会覆盖目标目录里的同名文件，也不会白写一遍再删掉。
            var planned = new List<PendingFile>();

            if (target.IsExtract == ExtractOption.Yes)
            {
                // 解压已在「源文件」这一层做过一次（PrepareSharedExtract），这里只消费结果，
                // 不再自己解压 —— 同一压缩包下 N 个路由也只解压一次。
                if (!extract.IsArchive)
                {
                    lines.AddNote(string.Format("不是压缩包，跳过解压：{0}", Path.GetFileName(sourceFile)));
                }
                else if (extract.Ok)
                {
                    // 解压出来的文件 = 本次路由进来的文件（压缩包本身是「被解压的源」，不参与筛选）
                    foreach (string f in extract.Files)
                    {
                        planned.Add(new PendingFile(f, Path.Combine(destDir, Path.GetFileName(f)), false));
                    }
                }
                // 解压失败：planned 保持为空，下面把源文件送过去兜底
            }
            else
            {
                planned.Add(new PendingFile(sourceFile, destFile, false));
            }

            // 筛选 → 只把留下的文件写进目标目录（同名覆盖）
            foreach (PendingFile p in SelectTargetFiles(target, planned, businessDate, lines))
            {
                try
                {
                    FileUtil.CopyWithRetry(p.Source, p.Dest);
                    if (stats != null) stats.Files++;
                    lines.AddAction(string.Format("复制了：{0} → {1}", p.Source, p.Dest));
                    LogService.Debug("复制了：{0} → {1}", p.Source, p.Dest);
                }
                catch (Exception ex)
                {
                    if (stats != null) stats.Failures++;
                    lines.AddAction(string.Format("复制失败：{0} → {1}，原因：{2}", p.Source, p.Dest, ex.Message));
                    LogService.Error(ex, "复制失败：{0} → {1}", p.Source, p.Dest);
                }
            }

            // 压缩包本身的去留（按各路由自己的配置，同一规则下不同路由可以不同）：
            //   · 解压成功 + 「是否保留压缩包 = 否」→ 根本不用写进目标目录（也就不存在“删除压缩包”）；
            //   · 解压成功 + 保留 → 原样复制过去；
            //   · 解压失败 / 源文件不是压缩包 → 必须把源文件送过去，否则这次路由等于什么都没做。
            if (target.IsExtract == ExtractOption.Yes)
            {
                if (!extract.Ok || target.KeepArchive)
                {
                    try
                    {
                        FileUtil.CopyWithRetry(sourceFile, destFile);
                        if (stats != null) stats.Files++;
                        string what = extract.IsArchive ? "压缩包" : "源文件";
                        lines.AddAction(string.Format("复制了{0}：{1} → {2}", what, sourceFile, destFile));
                        LogService.Debug("复制了{0}：{1} → {2}", what, sourceFile, destFile);
                    }
                    catch (Exception ex)
                    {
                        if (stats != null) stats.Failures++;
                        lines.AddAction(string.Format("复制失败：{0} → {1}，原因：{2}", sourceFile, destFile, ex.Message));
                        LogService.Error(ex, "复制失败：{0} → {1}", sourceFile, destFile);
                    }
                }
                else
                {
                    lines.AddAction("不保留压缩包：未写入目标目录。");
                }
            }
        }

        #endregion

        #region 文件夹类型规则

        private void ExecuteFolderRule(RouteRule rule, DateTime businessDate, IEnumerable<RouteTarget> targets, ExecLines lines, ExecStats stats)
        {
            List<string> candidates = PathResolver.ResolveDirectories(rule.SourcePath, businessDate);
            var existing = new List<string>();
            foreach (string d in candidates)
            {
                if (Directory.Exists(d)) existing.Add(d);
            }

            if (existing.Count == 0)
            {
                ReportMissingSource(lines, rule, PathResolver.ResolveText(rule.SourcePath, businessDate),
                    true, stats);
                return;
            }

            var targetList = ToList(targets, rule.Targets);
            if (targetList.Count == 0)
            {
                lines.AddNote("规则未配置任何路由目标，已跳过。");
                return;
            }

            foreach (string sourceDir in existing)
            {
                // 源目录的文件清单只枚举一次：有文件列表时每条通配符都要用，别在循环里反复扫盘
                //（性能红线：禁止 N+1 次目录扫描）。
                List<string> sourceFiles = FileUtil.SafeGetFiles(sourceDir, true);
                for (int i = 0; i < targetList.Count; i++)
                {
                    // v2.6.3：把「是不是最后一个目标」传下去 —— 文件项勾了「不保留原文件」时，
                    // 只有**最后一个**目标做移动，前面的目标一律复制。
                    // 原实现是每个目标都按同一份 sourceFiles 去 Move：第一个目标把源文件搬走后，
                    // 第二个目标拿到的是已经不存在的文件，Move 返回 false 而调用方不看返回值，
                    // 日志里照样写「移动了：…」—— 后面的目标目录始终是空的，日志还在骗人。
                    ExecuteFolderToTarget(sourceDir, sourceFiles, rule, targetList[i], businessDate, lines,
                        i == targetList.Count - 1, stats);
                }
            }
        }

        private void ExecuteFolderToTarget(string sourceDir, List<string> sourceFiles, RouteRule rule, RouteTarget target,
            DateTime businessDate, ExecLines lines, bool isLastTarget, ExecStats stats)
        {
            string destDir = PathResolver.ResolveText(target.TargetPath, businessDate);
            if (string.IsNullOrWhiteSpace(destDir)) return;

            // v2.6.3：目标路径落在源目录内部（或与源目录相同）时必须拒绝执行。
            // 文件夹规则是**递归**枚举的（SafeGetFiles(sourceDir, true) + 快照同样递归），
            // 目标在源目录里就会「每一轮把上一轮的产出当成新文件再搬一层」，
            // 目录树逐轮加深、文件数指数增长，磁盘很快被写满。实时模式还有「自身输出目录」兜底，
            // **定时扫描模式没有任何兜底**，所以这道护栏必须放在执行侧（界面校验只是防新增，
            // 已经保存下来的历史配置同样要挡住）。
            if (PathResolver.IsSameOrUnder(destDir, sourceDir))
            {
                string msg = string.Format("目标路径位于源目录内部，已跳过该路由：{0}（源目录：{1}）", destDir, sourceDir);
                lines.AddNote(msg);
                LogService.Warn("规则[{0}] {1}", rule.RuleName, msg);
                return;
            }

            try
            {
                FileUtil.EnsureDirectory(destDir);
            }
            catch (Exception ex)
            {
                if (stats != null) stats.Failures++;
                lines.AddAction(string.Format("创建目标目录失败：{0}，原因：{1}", destDir, ex.Message));
                LogService.Error(ex, "创建目标目录失败：{0}", destDir);
                return;
            }

            // 本次「准备写进目标目录」的文件清单（源 → 目标）。同样先筛选、后写入。
            var planned = new List<PendingFile>();

            if (rule.FileItems.Count == 0)
            {
                // 无文件列表：整个文件夹内容全部写过去（保留相对子目录结构）
                foreach (string file in sourceFiles)
                {
                    string relative = PathResolver.GetRelativePath(sourceDir, file);
                    planned.Add(new PendingFile(file, Path.Combine(destDir, relative), false));
                }
            }
            else
            {
                // 有文件列表：按通配符挑文件，落到目标目录根
                foreach (RuleFileItem item in rule.FileItems)
                {
                    if (string.IsNullOrWhiteSpace(item.FileName)) continue;
                    string pattern = DatePlaceholder.Replace(item.FileName.Trim(), businessDate);

                    bool matched = false;
                    foreach (string file in sourceFiles)
                    {
                        string fileName = Path.GetFileName(file);
                        if (!GlobMatcher.IsMatch(fileName, pattern)) continue;

                        matched = true;
                        // 只有最后一个目标才搬走源文件（见 ExecuteFolderRule 的说明）
                        planned.Add(new PendingFile(file, Path.Combine(destDir, fileName),
                            !item.KeepSource && isLastTarget));
                    }

                    if (!matched)
                    {
                        string msg = string.Format("未匹配到文件[{0}]（源目录：{1}）", pattern, sourceDir);
                        lines.AddNote(msg);
                        LogService.Warn("规则[{0}] {1}", rule.RuleName, msg);
                    }
                }
            }

            foreach (PendingFile p in SelectTargetFiles(target, planned, businessDate, lines))
            {
                try
                {
                    FileUtil.EnsureDirectory(Path.GetDirectoryName(p.Dest));
                    if (p.Move)
                    {
                        // 不保留原文件：直接把源文件移动到目标目录。
                        // 以前是「复制 + 删除源文件」，现在是「移动」：同分区只是一次改名（几乎无 IO），
                        // 同时避免出现「批量写新文件 + 批量删旧文件」这种接近勒索软件的行为特征。
                        // v2.6.3：**必须检查返回值**。Move 在源文件已不存在时返回 false（不抛异常），
                        // 原实现忽略返回值照样记「移动了」，日志与磁盘实际状态不符。
                        if (!FileMovePolicy.Move(p.Source, p.Dest))
                        {
                            string skip = string.Format("未移动（源文件已不存在）：{0}", p.Source);
                            lines.AddNote(skip);
                            LogService.Warn("规则[{0}] {1}", rule.RuleName, skip);
                            continue;
                        }
                        if (stats != null) stats.Files++;
                        lines.AddAction(string.Format("移动了：{0} → {1}", p.Source, p.Dest));
                        LogService.Debug("移动了：{0} → {1}", p.Source, p.Dest);
                    }
                    else
                    {
                        FileUtil.CopyWithRetry(p.Source, p.Dest);
                        if (stats != null) stats.Files++;
                        lines.AddAction(string.Format("复制了：{0} → {1}", p.Source, p.Dest));
                        LogService.Debug("复制了：{0} → {1}", p.Source, p.Dest);
                    }
                }
                catch (Exception ex)
                {
                    if (stats != null) stats.Failures++;
                    lines.AddAction(string.Format("{0}失败：{1} → {2}，原因：{3}",
                        p.Move ? "移动" : "复制", p.Source, p.Dest, ex.Message));
                    LogService.Error(ex, "{0}失败：{1} → {2}", p.Move ? "移动" : "复制", p.Source, p.Dest);
                }
            }
        }

        #endregion

        #region 落地筛选（v2.3：排除 / 保留 两种方式）

        /// <summary>
        /// 本次「准备写进目标目录」的一个文件：<see cref="Source"/> 是磁盘上实际存在的文件
        /// （源文件、或解压临时目录里的文件），<see cref="Dest"/> 是它在目标目录里的落点。
        /// </summary>
        private sealed class PendingFile
        {
            public readonly string Source;
            public readonly string Dest;
            /// <summary>true = 移动（「不保留原文件」），false = 复制</summary>
            public readonly bool Move;

            public PendingFile(string source, string dest, bool move)
            {
                Source = source;
                Dest = dest;
                Move = move;
            }
        }

        /// <summary>
        /// 按路由的「筛选文件方式」从 <paramref name="planned"/> 里挑出**真正要写进目标目录**的文件：
        ///   · 排除文件：落点文件名匹配列表的 → **不写**；
        ///   · 保留文件：落点文件名匹配列表的 → 才写；其余不写。
        /// 列表为空（或全是空白项）表示不筛选，全部照常写入。
        ///
        /// ⚠ 这里**纯按文件名判定，不做任何磁盘操作**，也**不碰目标目录里已有的文件**。
        /// 因为判定发生在写入之前，被筛掉的文件从头到尾都不会在目标目录里出现过，
        /// 于是「保留文件模式下会删掉目标目录原有文件」「先覆盖再删除」这两类问题从根上不存在。
        /// </summary>
        private List<PendingFile> SelectTargetFiles(RouteTarget target, List<PendingFile> planned, DateTime businessDate, ExecLines lines)
        {
            var kept = new List<PendingFile>();
            if (planned == null || planned.Count == 0) return kept;

            var patterns = new List<string>();
            if (target.ExcludeItems != null)
            {
                foreach (TargetExcludeItem item in target.ExcludeItems)
                {
                    if (string.IsNullOrWhiteSpace(item.FileName)) continue;
                    patterns.Add(DatePlaceholder.Replace(item.FileName.Trim(), businessDate));
                }
            }

            bool keepMode = target.FilterMode == TargetFilterMode.Include;
            string reason = keepMode ? "不在保留列表中" : "命中排除列表";

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (PendingFile p in planned)
            {
                if (p == null || string.IsNullOrWhiteSpace(p.Dest)) continue;
                if (!seen.Add(p.Dest)) continue;      // 同一落点被重复规划（如通配符重叠）只算一次

                string fileName = Path.GetFileName(p.Dest);
                bool matched = false;
                foreach (string pattern in patterns)
                {
                    if (GlobMatcher.IsMatch(fileName, pattern)) { matched = true; break; }
                }

                // 没配筛选列表 → 全留；否则：保留模式留命中的，排除模式留没命中的
                bool keep = patterns.Count == 0 || (keepMode ? matched : !matched);
                if (keep)
                {
                    kept.Add(p);
                    continue;
                }

                lines.AddNote(string.Format("已过滤（{0}，未写入目标目录）：{1}", reason, p.Dest));
                LogService.Debug("已过滤（{0}，未写入目标目录）：{1}", reason, p.Dest);
            }

            return kept;
        }

        #endregion

        private static List<RouteTarget> ToList(IEnumerable<RouteTarget> specified, List<RouteTarget> all)
        {
            if (specified == null) return new List<RouteTarget>(all);
            return new List<RouteTarget>(specified);
        }

        /// <summary>
        /// 预检查：验证规则配置是否可用（源路径是否有通配符残留、目标路径是否为空等）。
        /// </summary>
        public static List<string> Validate(RouteRule rule)
        {
            var errors = new List<string>();
            if (rule == null) { errors.Add("规则为空"); return errors; }
            if (string.IsNullOrWhiteSpace(rule.RuleName)) errors.Add("规则名称不能为空");
            if (string.IsNullOrWhiteSpace(rule.SourcePath)) errors.Add("源文件路径不能为空");
            if (rule.Targets == null || rule.Targets.Count == 0) errors.Add("至少需要配置一个路由目标");
            else
            {
                foreach (RouteTarget t in rule.Targets)
                {
                    if (string.IsNullOrWhiteSpace(t.TargetName)) errors.Add("路由名称不能为空");
                    if (string.IsNullOrWhiteSpace(t.TargetPath)) errors.Add(string.Format("路由[{0}]的目标路径不能为空", t.TargetName));
                }
                errors.AddRange(ValidateTargetPaths(rule, DateTime.Now));
            }
            return errors;
        }

        /// <summary>
        /// 校验路由目标路径（v2.6.3）：
        ///   ① 同一规则内目标路径不得重复（【复制路由】会把 TargetPath 原样带出来，
        ///      只改名不改路径是最容易踩的姿势，结果是同一份文件被写两遍、日志也重复）；
        ///   ② **文件夹型**规则的目标路径不得等于/位于源文件夹内部 —— 执行侧是递归枚举的，
        ///      目标在源目录里会「每轮把上一轮的产出当新文件再搬一层」，目录树逐轮加深直到撑爆磁盘。
        ///      （文件型规则不递归枚举，目标放在源目录旁边不构成自我复制，因此不拦。）
        ///
        /// ⚠ 执行侧 <see cref="ExecuteFolderToTarget"/> 里还有一道**运行期**护栏：
        ///   已经保存下来的历史错误配置同样会被挡住，不能只靠保存校验。
        /// </summary>
        public static List<string> ValidateTargetPaths(RouteRule rule, DateTime businessDate)
        {
            var errors = new List<string>();
            if (rule == null || rule.Targets == null) return errors;

            bool folderRule = rule.RuleType != RuleType.File;
            string sourceResolved = PathResolver.ResolveText(rule.SourcePath, businessDate);
            string sourceDir = string.IsNullOrWhiteSpace(sourceResolved)
                ? null
                : (folderRule ? sourceResolved : Path.GetDirectoryName(sourceResolved));

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (RouteTarget t in rule.Targets)
            {
                if (t == null || string.IsNullOrWhiteSpace(t.TargetPath)) continue;
                string dest = PathResolver.ResolveText(t.TargetPath, businessDate);
                if (string.IsNullOrWhiteSpace(dest)) continue;

                if (!seen.Add(PathResolver.NormalizeDirectory(dest)))
                {
                    errors.Add(string.Format("路由[{0}]的目标路径与其它路由重复：{1}", t.TargetName, dest));
                }

                if (folderRule && !string.IsNullOrWhiteSpace(sourceDir) &&
                    PathResolver.IsSameOrUnder(dest, sourceDir))
                {
                    errors.Add(string.Format("路由[{0}]的目标路径不能位于源文件夹内部（会造成无限自我复制）：{1}",
                        t.TargetName, dest));
                }
            }
            return errors;
        }
    }
}
