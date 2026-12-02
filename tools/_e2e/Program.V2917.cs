using System;
using System.IO;
using System.Collections.Generic;
using FileRouter.Common;
using FileRouter.Core;
using FileRouter.Core.Remote;
using FileRouter.Models;

namespace FileRouterE2E
{
    /// <summary>
    /// 场景 AL（v2.9.17）：**连不上 ≠ 没有文件**。
    ///
    /// 现场：远程服务器的密码到期（或写错）之后，执行日志写的是「源文件不存在：…」——
    /// 运维拿着这句话去核对上游有没有发文件，方向完全错了；真实原因是**连登录都没成功**。
    ///
    /// 根因有两层：
    ///   ① 远程规则的「认证」发生得比想象中晚：SMB 的 `LogonUser(NEW_CREDENTIALS)` **不校验密码**，
    ///      明文 FTP 的 `FtpWebRequest` 在构造函数里根本不连；真正被拒是在第一次访问远端时，
    ///      而那次访问的调用点（`DirectoryExists`）把所有异常都吞成了「不存在」；
    ///   ② 本地规则在**网络盘掉线 / 凭据失效**时 `File.Exists` 也只是返回 false —— 同样说成「不存在」。
    ///
    /// 本场景验的就是新口径：
    ///   连不上 → 「远程连接失败 / 源位置连接失败」并计入失败数；
    ///   连得上但没有 → 仍然是「源文件 / 源文件夹不存在」，不算失败。
    /// </summary>
    internal static partial class Program
    {
        private static void CaseAL_ConnectionVsMissing(string root)
        {
            Console.WriteLine();
            Console.WriteLine("=== 场景 AL：连接失败与源不存在分开说（v2.9.17） ===");

            string dir = Path.Combine(root, "al");
            string outDir = Path.Combine(dir, "out");
            Directory.CreateDirectory(outDir);

            // ---------------- ① 远程：认证不过（SMB，账号不存在） ----------------
            var badLogin = new RemoteServer
            {
                Id = 7101,
                Name = "AL-认证错误",
                ServerType = RemoteServerType.Smb,
                Host = "127.0.0.1",
                RootPath = "no_such_share_al",
                Account = @"no_such_user_al",
                Password = "bad-password"
            };

            RouteLogEntry auth = RunRemote(NewRemoteFileRule("AL-远程认证", @"share\recv\某数据.txt", 7101),
                badLogin, outDir);

            Check("AL1 远程认证失败时，日志说的是「远程连接失败」",
                  auth.Content.IndexOf("远程连接失败", StringComparison.Ordinal) >= 0,
                  OneLine(auth.Content));

            Check("AL2 远程认证失败**不再**被说成「源文件不存在」（本次问题的核心）",
                  auth.Content.IndexOf("源文件不存在", StringComparison.Ordinal) < 0
                  && auth.Content.IndexOf("源文件夹不存在", StringComparison.Ordinal) < 0,
                  OneLine(auth.Content));

            Check("AL3 认证失败计入失败数（不是一次「空跑」）", auth.FailCount > 0,
                  "失败=" + auth.FailCount);

            // ---------------- ② 远程：连不上（FTP，端口无人监听） ----------------
            var deadPort = new RemoteServer
            {
                Id = 7102,
                Name = "AL-端口不通",
                ServerType = RemoteServerType.Ftp,
                Host = "127.0.0.1",
                Port = 1,                       // 保留端口，正常不会有服务在听
                RootPath = "/recv",
                Account = "u",
                Password = "p"
            };

            RouteLogEntry net = RunRemote(NewRemoteFolderRule("AL-远程连不上", "/recv", 7102), deadPort, outDir);

            Check("AL4 端口不通时同样是「远程连接失败」，不是「源文件夹不存在」",
                  net.Content.IndexOf("远程连接失败", StringComparison.Ordinal) >= 0
                  && net.Content.IndexOf("源文件夹不存在", StringComparison.Ordinal) < 0,
                  OneLine(net.Content));

            Check("AL5 连不上也计入失败数", net.FailCount > 0, "失败=" + net.FailCount);

            // ---------------- ③ 远程：服务器配置已被删除 ----------------
            RouteLogEntry gone = RunRemote(NewRemoteFileRule("AL-服务器已删", @"recv\a.txt", 7199), null, outDir);
            Check("AL6 引用的服务器不存在时，说的是「远程服务器不存在」，同样不冒充「文件不存在」",
                  gone.Content.IndexOf("远程服务器不存在", StringComparison.Ordinal) >= 0
                  && gone.Content.IndexOf("源文件不存在", StringComparison.Ordinal) < 0,
                  OneLine(gone.Content));

            // ---------------- ④ 本地：网络盘 / 驱动器不可用 ----------------
            // Q: 在本机是空盘符（IsReady=false），等价于「网络盘没连上」
            string deadDrive = @"Q:\fr_e2e_al\recv\某数据.txt";
            RouteLogEntry localDead = RunLocal(NewLocalFileRule("AL-盘不可用", deadDrive), outDir);

            Check("AL7 驱动器不可用时说「源位置连接失败」，而不是「源文件不存在」",
                  localDead.Content.IndexOf("源位置连接失败", StringComparison.Ordinal) >= 0
                  && localDead.Content.IndexOf("源文件不存在", StringComparison.Ordinal) < 0,
                  OneLine(localDead.Content));

            Check("AL8 话里点明了根因方向（网络盘未连接 / 凭据失效），运维不用猜",
                  localDead.Content.IndexOf("凭据", StringComparison.Ordinal) >= 0
                  || localDead.Content.IndexOf("不可用", StringComparison.Ordinal) >= 0,
                  OneLine(localDead.Content));

            Check("AL9 连接失败计入失败数（界面能看出来这次有问题）", localDead.FailCount > 0,
                  "失败=" + localDead.FailCount);

            // ---------------- ⑤ 本地：盘可用、文件确实没有（回归护栏） ----------------
            string reallyMissing = Path.Combine(dir, "没有这个目录", "某数据.txt");
            RouteLogEntry localMissing = RunLocal(NewLocalFileRule("AL-确实没有", reallyMissing), outDir);

            Check("AL10 盘可用但文件确实没有时，仍然是「源文件不存在」（别把正常缺失误报成连接问题）",
                  localMissing.Content.IndexOf("源文件不存在", StringComparison.Ordinal) >= 0
                  && localMissing.Content.IndexOf("源位置连接失败", StringComparison.Ordinal) < 0,
                  OneLine(localMissing.Content));

            Check("AL11 「确实没有」不计失败（沿用原来的口径，不制造噪音）",
                  localMissing.FailCount == 0, "失败=" + localMissing.FailCount);

            // ---------------- ⑥ 文件夹型规则的同两档 ----------------
            RouteLogEntry folderDead = RunLocal(NewLocalFolderRule("AL-目录盘不可用", @"Q:\fr_e2e_al\recv"), outDir);
            Check("AL12 文件夹型规则：驱动器不可用同样报「源位置连接失败」",
                  folderDead.Content.IndexOf("源位置连接失败", StringComparison.Ordinal) >= 0
                  && folderDead.Content.IndexOf("源文件夹不存在", StringComparison.Ordinal) < 0,
                  OneLine(folderDead.Content));

            RouteLogEntry folderMissing = RunLocal(
                NewLocalFolderRule("AL-目录确实没有", Path.Combine(dir, "另一个不存在的目录")), outDir);
            Check("AL13 文件夹型规则：目录确实没有时仍是「源文件夹不存在」",
                  folderMissing.Content.IndexOf("源文件夹不存在", StringComparison.Ordinal) >= 0
                  && folderMissing.Content.IndexOf("源位置连接失败", StringComparison.Ordinal) < 0,
                  OneLine(folderMissing.Content));

            // ---------------- ⑦ 探测器本身的口径 ----------------
            Check("AL14 探测器对「空路径 / 可达路径」不下结论（返回 null，不误报）",
                  SourceLocationProbe.DescribeUnreachable("") == null
                  && SourceLocationProbe.DescribeUnreachable(null) == null
                  && SourceLocationProbe.DescribeUnreachable(Path.Combine(dir, "没有这个目录", "a.txt")) == null,
                  "probe");

            Check("AL15 探测器对不可用盘符给出原因（含盘符字母）",
                  (SourceLocationProbe.DescribeUnreachable(@"Q:\a\b.txt") ?? "").IndexOf("Q:") >= 0,
                  SourceLocationProbe.DescribeUnreachable(@"Q:\a\b.txt") ?? "<null>");

            // ---------------- ⑧ 直测：VerifySession 对不通的端口必须抛异常 ----------------
            string verifyDetail;
            bool verifyThrew = false;
            try
            {
                using (IRemoteProvider p = RemoteProviderFactory.Open(deadPort))
                {
                    p.VerifySession();
                    verifyDetail = "没有抛异常";
                }
            }
            catch (Exception ex)
            {
                verifyThrew = true;
                verifyDetail = ex.GetType().Name + "：" + ex.Message;
            }

            Check("AL16 端口不通时 VerifySession 必须抛异常（FtpWebRequest 的连接失败会挂一个 StatusCode=0 的空壳响应，只看 Response 非空会误判成「已连接」）",
                  verifyThrew, verifyDetail);
        }

        // ---------------------------------------------------------------- 夹具

        private static RouteRule NewLocalFileRule(string name, string sourcePath)
        {
            return new RouteRule { RuleName = name, RuleType = RuleType.File, SourcePath = sourcePath };
        }

        private static RouteRule NewLocalFolderRule(string name, string sourcePath)
        {
            return new RouteRule { RuleName = name, RuleType = RuleType.Folder, SourcePath = sourcePath };
        }

        private static RouteRule NewRemoteFileRule(string name, string remotePath, long serverId)
        {
            return new RouteRule
            {
                RuleName = name,
                RuleType = RuleType.File,
                SourcePath = remotePath,
                SourceKind = SourceLocation.Remote,
                RemoteServerId = serverId,
                RemoteServerName = "AL"
            };
        }

        private static RouteRule NewRemoteFolderRule(string name, string remotePath, long serverId)
        {
            return new RouteRule
            {
                RuleName = name,
                RuleType = RuleType.Folder,
                SourcePath = remotePath,
                SourceKind = SourceLocation.Remote,
                RemoteServerId = serverId,
                RemoteServerName = "AL"
            };
        }

        private static RouteLogEntry RunLocal(RouteRule rule, string outDir)
        {
            rule.Targets.Add(NewTarget(outDir, null, TargetFilterMode.Exclude));
            var executor = new RuleExecutor(null);
            return executor.Execute(rule, DateTime.Today, "E2E", "手动触发", null, ExecutionSource.Manual);
        }

        private static RouteLogEntry RunRemote(RouteRule rule, RemoteServer server, string outDir)
        {
            rule.Targets.Add(NewTarget(outDir, null, TargetFilterMode.Exclude));
            RemoteServer s = server;
            var executor = new RuleExecutor(null, id => s != null && s.Id == id ? s : null);
            return executor.Execute(rule, DateTime.Today, "E2E", "手动触发", null, ExecutionSource.Manual);
        }

        /// <summary>把多行明细压成一行，失败时打印用</summary>
        private static string OneLine(string content)
        {
            if (content == null) return "<null>";
            string s = content.Replace("\r\n", " | ").Replace('\n', '|');
            return s.Length > 160 ? s.Substring(0, 160) + "…" : s;
        }
    }
}
