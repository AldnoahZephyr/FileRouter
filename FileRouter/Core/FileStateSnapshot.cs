using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FileRouter.Common;
using FileRouter.Core.Remote;
using FileRouter.Models;

namespace FileRouter.Core
{
    /// <summary>
    /// 源文件状态快照：用于“定时”监控方式下比较源文件是否发生变化。
    /// </summary>
    public class FileStateSnapshot
    {
        private readonly Dictionary<string, string> _states =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public int Count
        {
            get { return _states.Count; }
        }

        /// <summary>
        /// 采集规则源路径下的文件状态。
        ///
        /// v2.6.3：**排除本规则自己的输出目录**。定时扫描没有 FileSystemWatcher 那层
        /// 「自身输出目录」兜底 —— 若目标路径恰好落在源目录里（历史配置、或复制路由后改路径不彻底），
        /// 快照会把上一轮写进目标目录的文件当成「源目录出现新文件」，下一轮再复制一层，
        /// 目录树每轮加深一层、文件数指数增长。排除之后，这类配置在定时模式下至少不会自我放大
        ///（执行侧 <see cref="RuleExecutor"/> 另有硬拦截，会直接跳过该路由）。
        /// </summary>
        public static FileStateSnapshot Capture(RouteRule rule, DateTime businessDate)
        {
            return Capture(rule, businessDate, null);
        }

        /// <summary>
        /// 采集规则源路径下的文件状态。
        ///
        /// v2.8：<paramref name="serverLookup"/> 不为空且规则「源位置 = 远程」时，
        /// 改为连远程服务器列目录，判定字段仍然是**大小 + 修改时间** ——
        /// 与本地完全同一套口径，所以 <see cref="Differs"/> 一行没改。
        /// 远程认证失败会交给 <see cref="Remote.RemoteFailureGuard"/> 计数退避，避免把账号试锁。
        ///
        /// v2.6.3：**排除本规则自己的输出目录**。定时扫描没有 FileSystemWatcher 那层
        /// 「自身输出目录」兜底 —— 若目标路径恰好落在源目录里（历史配置、或复制路由后改路径不彻底），
        /// 快照会把上一轮写进目标目录的文件当成「源目录出现新文件」，下一轮再复制一层，
        /// 目录树每轮加深一层、文件数指数增长。排除之后，这类配置在定时模式下至少不会自我放大
        ///（执行侧 <see cref="RuleExecutor"/> 另有硬拦截，会直接跳过该路由）。
        /// </summary>
        public static FileStateSnapshot Capture(RouteRule rule, DateTime businessDate,
            Func<long, RemoteServer> serverLookup)
        {
            var snapshot = new FileStateSnapshot();
            if (rule == null) return snapshot;

            if (rule.IsRemote)
            {
                CaptureRemote(rule, businessDate, serverLookup, snapshot);
                return snapshot;
            }

            List<string> ownOutput = ResolveOwnOutputDirs(rule, businessDate);

            try
            {
                if (rule.RuleType == RuleType.File)
                {
                    List<string> files = PathResolver.ResolveFiles(rule.SourcePath, businessDate);
                    foreach (string f in files)
                    {
                        if (IsUnderAny(f, ownOutput)) continue;
                        snapshot.AddFile(f);
                    }
                }
                else
                {
                    List<string> dirs = PathResolver.ResolveDirectories(rule.SourcePath, businessDate);
                    foreach (string dir in dirs)
                    {
                        if (!Directory.Exists(dir)) continue;
                        foreach (string f in FileUtil.SafeGetFiles(dir, true))
                        {
                            if (IsUnderAny(f, ownOutput)) continue;
                            snapshot.AddFile(f);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logging.LogService.Warn("采集源文件状态失败（规则：{0}）：{1}", rule.RuleName, ex.Message);
            }
            return snapshot;
        }

        /// <summary>
        /// 远程源的快照采集（v2.8）：连服务器列目录，按「大小 + 修改时间」记录。
        ///
        /// 判定字段与本地完全相同，所以 <see cref="Differs"/> 不需要任何改动 ——
        /// 「一处变化就全量执行、没变化就不执行」的策略对远程一样成立。
        /// 认证失败、目录不存在都只记日志并返回空快照：采集跑在后台扫描线程上，
        /// 不能因为一条规则的网络问题中断整轮扫描。
        /// </summary>
        private static void CaptureRemote(RouteRule rule, DateTime businessDate,
            Func<long, RemoteServer> serverLookup, FileStateSnapshot snapshot)
        {
            RemoteServer server = (serverLookup == null || rule.RemoteServerId <= 0)
                ? null : serverLookup(rule.RemoteServerId);

            if (server == null)
            {
                Logging.LogService.Warn("规则[{0}] 的远程服务器不存在（可能已被删除），本轮跳过采集", rule.RuleName);
                return;
            }
            if (RemoteFailureGuard.IsBlocked(server.Id))
            {
                Logging.LogService.Debug("规则[{0}] 的远程服务器[{1}] 处于认证暂停期（剩余 {2} 秒），本轮跳过采集",
                    rule.RuleName, server.Name, RemoteFailureGuard.RemainingSeconds(server.Id));
                return;
            }

            string relative = DatePlaceholder.Replace(rule.SourcePath ?? string.Empty, businessDate);
            string fullPath = server.BuildFullPath(relative);

            try
            {
                using (IRemoteProvider provider = RemoteProviderFactory.Open(server))
                {
                    // 能连上就说明密码是对的，清掉历史失败计数
                    RemoteFailureGuard.Reset(server.Id);

                    if (rule.RuleType == RuleType.File)
                    {
                        string dir, pattern;
                        RemotePath.Split(fullPath, out dir, out pattern);
                        foreach (RemoteFileInfo f in provider.ListFiles(dir, pattern))
                        {
                            snapshot.AddRemoteFile(f);
                        }
                    }
                    else
                    {
                        if (!provider.DirectoryExists(fullPath)) return;
                        foreach (RemoteFileInfo f in provider.ListFilesRecursive(fullPath, "*"))
                        {
                            snapshot.AddRemoteFile(f);
                        }
                    }
                }
            }
            catch (RemoteAuthException ex)
            {
                RemoteFailureGuard.MarkAuthFailure(server.Id, server.Name);
                Logging.LogService.Warn("规则[{0}] 远程服务器[{1}] 认证失败：{2}", rule.RuleName, server.Name, ex.Message);
            }
            catch (Exception ex)
            {
                Logging.LogService.Warn("规则[{0}] 采集远程源状态失败（{1}）：{2}",
                    rule.RuleName, server.DisplayText, ex.Message);
            }
        }

        /// <summary>本规则所有路由目标目录（已替换日期通配符），用于从快照里排除自身产出</summary>
        private static List<string> ResolveOwnOutputDirs(RouteRule rule, DateTime businessDate)
        {
            var list = new List<string>();
            if (rule.Targets == null) return list;
            foreach (RouteTarget t in rule.Targets)
            {
                if (t == null || string.IsNullOrWhiteSpace(t.TargetPath)) continue;
                try
                {
                    string d = PathResolver.ResolveText(t.TargetPath, businessDate);
                    if (!string.IsNullOrWhiteSpace(d)) list.Add(PathResolver.NormalizeDirectory(d));
                }
                catch
                {
                    // 目标路径解析失败不影响快照采集
                }
            }
            return list;
        }

        private static bool IsUnderAny(string path, List<string> dirs)
        {
            if (dirs == null || dirs.Count == 0) return false;
            for (int i = 0; i < dirs.Count; i++)
            {
                if (PathResolver.IsSameOrUnder(path, dirs[i])) return true;
            }
            return false;
        }

        /// <summary>记录一条远端文件状态（v2.8）：键是远端完整路径，值是「大小|修改时间」</summary>
        private void AddRemoteFile(RemoteFileInfo file)
        {
            if (file == null || string.IsNullOrEmpty(file.FullPath)) return;
            _states[file.FullPath] = string.Format("{0}|{1}", file.Size, file.LastWriteTimeUtc.Ticks);
        }

        private void AddFile(string path)
        {
            try
            {
                var fi = new FileInfo(path);
                if (fi.Exists)
                {
                    _states[path] = string.Format("{0}|{1}", fi.Length, fi.LastWriteTimeUtc.Ticks);
                }
                else
                {
                    _states[path] = "missing";
                }
            }
            catch
            {
                _states[path] = "error";
            }
        }

        /// <summary>与另一个快照比较，是否存在差异（新增/删除/大小或时间变化）</summary>
        public bool Differs(FileStateSnapshot other)
        {
            if (other == null) return true;
            if (other._states.Count != _states.Count) return true;

            foreach (var kv in _states)
            {
                string v;
                if (!other._states.TryGetValue(kv.Key, out v)) return true;
                if (!string.Equals(v, kv.Value, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        public FileStateSnapshot Clone()
        {
            var s = new FileStateSnapshot();
            foreach (var kv in _states) s._states[kv.Key] = kv.Value;
            return s;
        }

        /// <summary>序列化（备用，便于排查问题）</summary>
        public string Serialize()
        {
            var sb = new StringBuilder();
            foreach (var kv in _states)
            {
                sb.Append(kv.Key).Append('\t').Append(kv.Value).Append('\n');
            }
            return sb.ToString();
        }
    }
}
