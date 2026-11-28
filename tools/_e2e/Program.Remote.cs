using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using FileRouter.Common;
using FileRouter.Core.Logging;
using FileRouter.Core.Remote;
using FileRouter.Data;
using FileRouter.Models;

namespace FileRouterE2E
{
    /// <summary>
    /// 场景 U（v2.8）：远程服务器（SMB / FTP / SFTP）的配置面。
    ///
    /// 单独一个文件是因为本节只碰数据层与路径工具，不需要夹具目录；
    /// 拆出来以后 Program.cs 那一坨执行引擎的场景不至于再长一截。
    /// </summary>
    internal static partial class Program
    {
        /// <summary>
        /// 仓储（唯一性 / 分页 / 密码 DPAPI / 引用计数 / 悬空引用清理）、路径拼装与拆分、
        /// 规则上的 SourceKind/RemoteServerId 往返、SecretProtector 往返。
        /// 全程只碰**本程序自己的运行目录**（E2E 的 bin\Data），不碰正式配置。
        /// </summary>
        private static void CaseU_RemoteServer(string root)
        {
            Console.WriteLine("---- 场景 U：远程服务器（SMB/FTP/SFTP）配置与引用（v2.8）----");

            string dataDir = AppPaths.DataDir;
            Directory.CreateDirectory(dataDir);
            foreach (string f in new[] { "FileRouter.db", "RouterLog.db", "Calendar.db" })
            {
                foreach (string suffix in new[] { "", "-wal", "-shm" })
                {
                    string p = Path.Combine(dataDir, f + suffix);
                    try { if (File.Exists(p)) File.Delete(p); } catch { }
                }
            }

            SqliteHelper.Initialize(DbKind.Main, Path.Combine(dataDir, "FileRouter.db"));
            SqliteHelper.Initialize(DbKind.Record, Path.Combine(dataDir, "RouterLog.db"));
            SqliteHelper.Initialize(DbKind.Calendar, Path.Combine(dataDir, "Calendar.db"));
            DbInitializer.EnsureCreated();

            var repo = new RemoteServerRepository();
            var ruleRepo = new RouteRuleRepository();

            // ---- U1：新增 → 读回，密码明文往返（库内存密文）----
            const string plainPwd = "P@ss中文 123";
            long idA = repo.Insert(new RemoteServer
            {
                Name = "E2E-SMB-A",
                ServerType = RemoteServerType.Smb,
                Host = "10.9.9.1",
                Port = 0,
                RootPath = @"share\data",
                Account = "svc",
                Password = plainPwd,
                Remark = "e2e"
            });
            RemoteServer a = repo.GetById(idA);
            Check("U1 新增远程服务器后能按 Id 读回，密码明文往返一致",
                a != null && a.Name == "E2E-SMB-A" && a.Password == plainPwd && a.RootPath == @"share\data",
                a == null ? "没读到" : ("名称=" + a.Name + " 密码一致=" + (a.Password == plainPwd)));

            string rawPwd = SqliteHelper.ToStr(SqliteHelper.ExecuteScalar(
                "SELECT Password FROM RemoteServer WHERE Id = @id;", SqliteHelper.P("@id", idA)));
            Check("U2 数据库 Password 列是 dpapi: 开头的密文，绝不落明文",
                rawPwd.StartsWith("dpapi:", StringComparison.Ordinal) && rawPwd != plainPwd,
                "库内=" + (rawPwd.Length > 20 ? rawPwd.Substring(0, 20) + "..." : rawPwd));

            // ---- U3：名称唯一（大小写不敏感），排自己不算重复 ----
            Check("U3 名称判重大小写不敏感；修改自己时排除自己",
                repo.ExistsName("e2e-smb-a", 0)
                && !repo.ExistsName("E2E-SMB-A", idA)
                && !repo.ExistsName("没有这个", 0));

            // ---- U4：同类型 + IP + 端口 + 账户 判重（端口留空 == 该类型默认端口）----
            int smbDefaultPort = EnumText.DefaultPort(RemoteServerType.Smb);
            var dup = new RemoteServer
            {
                Name = "E2E-DUP",
                ServerType = RemoteServerType.Smb,
                Host = "10.9.9.1",
                Port = smbDefaultPort,
                RootPath = @"share\data",
                Account = "SVC",
                Password = "x"
            };
            Check("U4 同类型+IP+端口+账户判为重复（IP/账户大小写不敏感，端口留空 == 默认端口）",
                smbDefaultPort == 445
                && repo.ExistsEndpoint(dup, 0)
                && !repo.ExistsEndpoint(dup, idA),
                "smb 默认端口=" + smbDefaultPort);

            dup.Port = 446;
            Check("U5 换了端口就不算重复", !repo.ExistsEndpoint(dup, 0), "端口=446");

            dup.Port = smbDefaultPort;
            dup.Account = "svc2";
            Check("U6 换了账户就不算重复", !repo.ExistsEndpoint(dup, 0), "账户=svc2");

            // ---- U7：轻量列表不带密码 ----
            repo.Insert(new RemoteServer
            {
                Name = "E2E-FTP-B",
                ServerType = RemoteServerType.Ftp,
                Host = "10.9.9.2",
                Port = 0,
                RootPath = "in",
                Account = "u2",
                Password = "ftp-pass"
            });
            List<RemoteServer> picks = repo.GetAllForPick();
            bool noPwd = picks.Count >= 2;
            foreach (RemoteServer x in picks)
            {
                if (!string.IsNullOrEmpty(x.Password)) noPwd = false;
            }
            Check("U7 供下拉选择用的轻量列表不带密码（GetAllForPick 的 Password 一律为空）",
                noPwd, "条数=" + picks.Count);

            // ---- U8/U9：查询 / 计数 / 分页 ----
            int totalAll = repo.Count(null, -1);
            int totalFtp = repo.Count(null, (int)RemoteServerType.Ftp);
            List<RemoteServer> page1 = repo.Query(null, -1, null, false, 1, 0);
            Check("U8 查询与计数口径一致：类型过滤只筛出 FTP；分页只返回 1 条",
                totalAll == 2 && totalFtp == 1 && page1.Count == 1,
                "全部=" + totalAll + " FTP=" + totalFtp + " 首页=" + page1.Count);

            int fuzzy = repo.Count("e2e-", -1);
            Check("U9 名称模糊查询命中（LIKE）", fuzzy == 2, "命中=" + fuzzy);

            // ---- U10~U12：路径拼装 ----
            string smbFull = a.BuildFullPath(@"2026\03");
            Check("U10 SMB 拼成 UNC 完整路径（共享名 + 相对路径）",
                smbFull == @"\\10.9.9.1\share\data\2026\03", smbFull);

            List<RemoteServer> ftpOnly = repo.Query(null, (int)RemoteServerType.Ftp, null, false, 0, 0);
            RemoteServer b = ftpOnly.Count > 0 ? ftpOnly[0] : null;
            Check("U11 FTP 拼成「/起始目录/相对路径」（两侧斜杠都归一成 /）",
                b != null && b.BuildFullPath("2026/03") == "/in/2026/03",
                b == null ? "没读到 FTP 服务器" : b.BuildFullPath("2026/03"));

            Check(@"U12 相对路径为空时就是根（SMB = \\host\共享，FTP = /起始目录）",
                a.BuildFullPath(string.Empty) == @"\\10.9.9.1\share\data"
                && b != null && b.BuildFullPath(string.Empty) == "/in",
                a.BuildFullPath(string.Empty) + " | " + (b == null ? "无" : b.BuildFullPath(string.Empty)));

            // ---- U13：远端路径拆分（目录 + 模式）----
            string dir1, pat1, dir2, pat2, dir3, pat3;
            RemotePath.Split(@"2026\03\*.pdf", out dir1, out pat1);
            RemotePath.Split("/data/drop/", out dir2, out pat2);
            RemotePath.Split("abc", out dir3, out pat3);
            Check("U13 远端路径拆分：末段即模式；以分隔符结尾视作目录（模式 *）；单段视作模式",
                dir1 == @"2026\03" && pat1 == "*.pdf"
                && dir2 == "/data/drop" && pat2 == "*"
                && dir3 == string.Empty && pat3 == "abc",
                dir1 + "|" + pat1 + " ; " + dir2 + "|" + pat2 + " ; " + dir3 + "|" + pat3);

            // ---- U14：规则上的源位置与服务器引用能存下来、读回来（含服务器名称回填）----
            var rule = new RouteRule
            {
                Category1 = "E2E",
                RuleName = "E2E-远程规则",
                RuleType = RuleType.Folder,
                SourcePath = @"2026\03",
                Status = EnableStatus.Enabled,
                SourceKind = SourceLocation.Remote,
                RemoteServerId = idA
            };
            ruleRepo.Insert(rule);
            RouteRule readBack = ruleRepo.GetById(rule.Id);
            Check("U14 规则能存住「源位置=远程」与所引用的服务器 Id，读回时还带出服务器名称",
                readBack != null && readBack.IsRemote && readBack.RemoteServerId == idA
                && readBack.RemoteServerName == "E2E-SMB-A",
                readBack == null
                    ? "没读到"
                    : ("远程=" + readBack.IsRemote + " 服务器=" + readBack.RemoteServerName));

            // ---- U15/U16：引用计数（启用中 / 全部）----
            int enabledRefs = repo.CountEnabledRuleRefs(idA);
            int allRefs = repo.CountAllRuleRefs(idA);
            Check("U15 引用计数：启用中的规则计入「不能删」",
                enabledRefs == 1 && allRefs == 1,
                "启用=" + enabledRefs + " 全部=" + allRefs);

            ruleRepo.UpdateStatus(rule.Id, EnableStatus.Disabled);
            Check("U16 规则停用后不再阻止删除服务器（EnabledRefs=0，AllRefs 仍为 1）",
                repo.CountEnabledRuleRefs(idA) == 0 && repo.CountAllRuleRefs(idA) == 1,
                "启用=" + repo.CountEnabledRuleRefs(idA) + " 全部=" + repo.CountAllRuleRefs(idA));

            // ---- U17：服务器被删后，指向它的规则自动退回「本地」（不留悬空引用）----
            repo.Delete(idA);
            repo.ClearDanglingReferences();
            RouteRule after = ruleRepo.GetById(rule.Id);
            Check("U17 服务器被删后，引用它的规则自动退回本地（SourceKind=0、RemoteServerId=0）",
                after != null && !after.IsRemote && after.RemoteServerId == 0,
                after == null ? "规则没了" : ("远程=" + after.IsRemote + " Id=" + after.RemoteServerId));

            // ---- U18：SecretProtector 往返 + 兼容历史明文 ----
            const string secret = @"中文&符号 \ / 混排";
            string cipher = SecretProtector.Protect(secret);
            Check("U18 SecretProtector 加解密往返一致，且历史明文（无前缀）原样返回",
                cipher.StartsWith("dpapi:", StringComparison.Ordinal)
                && SecretProtector.Unprotect(cipher) == secret
                && SecretProtector.Unprotect("旧明文") == "旧明文",
                "密文前缀=" + cipher.Substring(0, Math.Min(6, cipher.Length)));

            // ---- 清场：别把测试配置留在 E2E 的库里 ----
            ruleRepo.Delete(rule.Id);
            foreach (RemoteServer x in repo.GetAll())
            {
                repo.Delete(x.Id);
            }
        }

        /// <summary>
        /// 场景 V（v2.8.1）：连接失败时「这个端口上到底是什么服务」的诊断。
        ///
        /// 起因是现场一台「SFTP」怎么都连不上，界面只给一句
        /// <c>The server response contains a null character at position 0x00000004</c>。
        /// 那串字节其实是 TLS 告警 <c>15 03 03 00 02 02 28</c> —— 端口上跑的是 HTTPS / FTPS。
        /// 这里用本地 TcpListener 把这几种真实响应都造出来，逐个对文案。
        ///
        /// 注意假服务的两种工作方式，对应真实世界的两种服务端：
        ///   · <c>waitForClientFirst = false</c>：SSH / FTP 那样**一连接就发 banner**；
        ///   · <c>waitForClientFirst = true</c> ：HTTPS 那样**等客户端先开口**再回应 ——
        ///     这一条是重点，光「连上静听」是拿不到 TLS 告警的，必须把探测包发出去。
        /// </summary>
        private static void CaseV_RemoteDiagnostics(string root)
        {
            Console.WriteLine("---- 场景 V：远程连接失败的端口诊断（v2.8.1）----");

            // 现场那台服务器回的原始字节：TLS1.2 Alert，fatal / handshake_failure
            byte[] tlsAlert = new byte[] { 0x15, 0x03, 0x03, 0x00, 0x02, 0x02, 0x28 };

            // ---- V1/V2：TLS 告警，且服务端要等客户端开口（真实 HTTPS 的行为）----
            int tlsPort = StartFakeServer(tlsAlert, true);
            var fakeSftp = new RemoteServer
            {
                Name = "V-假SFTP", ServerType = RemoteServerType.Sftp,
                Host = "127.0.0.1", Port = tlsPort, Account = "u", Password = "p"
            };
            string hint = RemoteEndpointDiagnostics.Probe(fakeSftp);
            Check("V1 端口回 TLS 告警时判为「TLS 加密服务、不是 SSH」（服务端不主动开口也能逼出来）",
                hint != null && hint.Contains("TLS") && hint.Contains("不是 SSH"),
                hint == null ? "没给诊断" : hint);
            Check("V2 诊断里带上原始字节，方便用户拿去问运维",
                hint != null && hint.Contains("15 03 03"),
                hint == null ? "没给诊断" : hint);

            // ---- V3：同主机+端口第二次探测走缓存 ----
            string hintAgain = RemoteEndpointDiagnostics.Probe(fakeSftp);
            Check("V3 同一主机+端口的结论被缓存，第二次探测结果一致",
                hintAgain == hint, "第二次=" + (hintAgain == null ? "null" : "有值"));

            // ---- V4：TryTest 把诊断拼进错误信息 ----
            string err = RemoteProviderFactory.TryTest(fakeSftp);
            Check("V4 校验连接失败时错误信息里带【诊断】段（不再只有 SSH.NET 的英文）",
                err != null && err.Contains("【诊断】") && err.Contains("TLS"),
                err);

            // ---- V5：SSH banner 与配置一致 → 不插话 ----
            int sshPort = StartFakeServer(Encoding.ASCII.GetBytes("SSH-2.0-OpenSSH_8.9\r\n"), false);
            var realSsh = new RemoteServer { ServerType = RemoteServerType.Sftp, Host = "127.0.0.1", Port = sshPort };
            Check("V5 端口确实是 SSH（banner 对得上）时不额外插话，交给原有错误",
                RemoteEndpointDiagnostics.Probe(realSsh) == null);

            // ---- V6/V7：220 banner（FTP）----
            int ftpPort = StartFakeServer(Encoding.ASCII.GetBytes("220 Microsoft FTP Service\r\n"), false);
            var sftpOnFtp = new RemoteServer { ServerType = RemoteServerType.Sftp, Host = "127.0.0.1", Port = ftpPort };
            string h6 = RemoteEndpointDiagnostics.Probe(sftpOnFtp);
            Check("V6 端口回 220（FTP）却配成 SFTP → 直接指出「这是 FTP，请改类型」",
                h6 != null && h6.Contains("FTP") && h6.Contains("不是 SFTP"), h6);

            var realFtp = new RemoteServer { ServerType = RemoteServerType.Ftp, Host = "127.0.0.1", Port = ftpPort };
            Check("V7 端口确实是 FTP（220）且配成 FTP 时不多嘴",
                RemoteEndpointDiagnostics.Probe(realFtp) == null);

            // ---- V8：HTTP 响应 ----
            int httpPort = StartFakeServer(
                Encoding.ASCII.GetBytes("HTTP/1.1 400 Bad Request\r\nServer: nginx\r\n\r\n"), true);
            var sftpOnHttp = new RemoteServer { ServerType = RemoteServerType.Sftp, Host = "127.0.0.1", Port = httpPort };
            string h8 = RemoteEndpointDiagnostics.Probe(sftpOnHttp);
            Check("V8 端口回 HTTP 响应 → 指出「这是 HTTP 服务」",
                h8 != null && h8.Contains("HTTP"), h8);

            // ---- V9：端口没人监听 ----
            int deadPort = FindClosedPort();
            var dead = new RemoteServer { ServerType = RemoteServerType.Sftp, Host = "127.0.0.1", Port = deadPort };
            string h9 = RemoteEndpointDiagnostics.Probe(dead);
            Check("V9 端口连不上 → 提示「被防火墙挡住或服务没启动」，而不是干巴巴的超时",
                h9 != null && h9.Contains("连不上"), h9);

            // ---- V10：失败真的写进日志（现场反馈「只有前台提示、日志没记录」的缺口）----
            string logDir = Path.Combine(root, "logs-v");
            try { if (Directory.Exists(logDir)) Directory.Delete(logDir, true); } catch { }
            LogService.Initialize(logDir, 0, 200, null, 10);
            var logServer = new RemoteServer
            {
                Name = "V-日志", ServerType = RemoteServerType.Sftp,
                Host = "127.0.0.1", Port = tlsPort, Account = "u", Password = "p"
            };
            RemoteProviderFactory.TryTest(logServer);
            LogService.Shutdown();

            var sb = new StringBuilder();
            foreach (string f in Directory.GetFiles(logDir, "*.log", SearchOption.AllDirectories))
            {
                try { sb.Append(File.ReadAllText(f)); } catch { }
            }
            string logged = sb.ToString();
            Check("V10 校验连接失败写进了日志文件：有服务器名、有端点、有【诊断】",
                logged.Contains("校验连接失败") && logged.Contains("V-日志") && logged.Contains("【诊断】"),
                logged.Length == 0 ? "日志目录里没有文件" : logged.Substring(0, Math.Min(200, logged.Length)));
            Check("V11 日志保持「一条一行」（多行诊断被压平，不会把一条记录拆成好几行）",
                !logged.Contains("【诊断】" + Environment.NewLine),
                "行数=" + logged.Split('\n').Length);
        }

        /// <summary>
        /// 场景 W（v2.8.2）：FTPS —— 显式 / 隐式两种加密方式。
        ///
        /// 这里**不连真服务器**（E2E 必须在任何机器上都能跑），只验：
        ///   · 默认端口与类型文案（显式 21 / 隐式 990，列表里能分得出来）；
        ///   · 仓储能把 FtpsMode 存住、读回；
        ///   · 判重口径（同主机同账户、端口都留空时，显式与隐式是两条不同的配置）；
        ///   · 端口探测在四种「类型/模式配错」下给出的结论。
        ///
        /// 真实 FTPS 连通的验收（连接 → 列目录 → 下载 → 删除）需要一台 FTPS 服务器，
        /// 用 tools/_ftps_test_server.py 起本地假服务器手工跑，步骤见 tools/TESTING.md。
        /// </summary>
        private static void CaseW_Ftps(string root)
        {
            Console.WriteLine("---- 场景 W：FTPS 显式 / 隐式（v2.8.2）----");

            var repo = new RemoteServerRepository();

            // ---- W1：默认端口 ----
            var ftpsExplicit = new RemoteServer
            {
                Name = "W-显式", ServerType = RemoteServerType.Ftps,
                FtpsMode = FtpsEncryptionMode.Explicit, Host = "10.9.9.8", Port = 0,
                Account = "u", Password = "p"
            };
            var ftpsImplicit = new RemoteServer
            {
                Name = "W-隐式", ServerType = RemoteServerType.Ftps,
                FtpsMode = FtpsEncryptionMode.Implicit, Host = "10.9.9.8", Port = 0,
                Account = "u", Password = "p"
            };
            Check("W1 FTPS 默认端口：显式 21、隐式 990（端口留空时由「类型 + 加密方式」共同决定）",
                ftpsExplicit.EffectivePort == 21 && ftpsImplicit.EffectivePort == 990,
                "显式=" + ftpsExplicit.EffectivePort + " 隐式=" + ftpsImplicit.EffectivePort);

            // ---- W2：类型文案能区分两种模式 ----
            Check("W2 类型文案带加密方式（FTPS（显式）/ FTPS（隐式）），列表与日志里分得清",
                ftpsExplicit.ServerTypeText == "FTPS（显式）" && ftpsImplicit.ServerTypeText == "FTPS（隐式）",
                ftpsExplicit.ServerTypeText + " / " + ftpsImplicit.ServerTypeText);

            // ---- W3：下拉顺序与枚举值不再一一对应 ----
            RemoteServerType[] opts = EnumText.RemoteServerTypeOptions;
            Check("W3 类型下拉顺序是 SMB/FTP/FTPS/SFTP，而枚举值是 Sftp=2、Ftps=3 —— 界面必须反查数组，不能拿下标当值",
                opts.Length == 4
                && opts[0] == RemoteServerType.Smb && opts[1] == RemoteServerType.Ftp
                && opts[2] == RemoteServerType.Ftps && opts[3] == RemoteServerType.Sftp
                && (int)RemoteServerType.Sftp == 2 && (int)RemoteServerType.Ftps == 3,
                string.Join("/", Array.ConvertAll(opts,
                    delegate (RemoteServerType t) { return EnumText.RemoteServerTypeText(t) + "=" + (int)t; })));

            // ---- W4：仓储往返（FtpsMode 必须存住）----
            ftpsImplicit.Port = 20088;      // 现场那台：非标端口 + 隐式
            long idImplicit = repo.Insert(ftpsImplicit);
            RemoteServer readBack = repo.GetById(idImplicit);
            Check("W4 FtpsMode 存进库再读回来还是「隐式」（旧库补列默认 0 = 显式，不会把现有配置改成隐式）",
                readBack != null && readBack.FtpsMode == FtpsEncryptionMode.Implicit
                && readBack.ServerType == RemoteServerType.Ftps && readBack.Port == 20088,
                readBack == null ? "没读到" : ("模式=" + readBack.FtpsMode + " 端口=" + readBack.Port));

            // ---- W5：判重 —— 端口都留空时，显式(21) 与隐式(990) 不是重复 ----
            var sameHostExplicit = new RemoteServer
            {
                Name = "W-同主机-显式", ServerType = RemoteServerType.Ftps,
                FtpsMode = FtpsEncryptionMode.Explicit, Host = "10.9.9.9", Port = 0,
                Account = "svc", Password = "p"
            };
            long idExplicit = repo.Insert(sameHostExplicit);

            var sameHostImplicit = new RemoteServer
            {
                Name = "W-同主机-隐式", ServerType = RemoteServerType.Ftps,
                FtpsMode = FtpsEncryptionMode.Implicit, Host = "10.9.9.9", Port = 0,
                Account = "svc", Password = "p"
            };
            Check("W5 同主机同账户、端口都留空时：显式(21) 与隐式(990) 不算重复（默认端口按每行的模式分别算）",
                !repo.ExistsEndpoint(sameHostImplicit, 0),
                "隐式被判重复=" + repo.ExistsEndpoint(sameHostImplicit, 0));

            // ---- W6：同端口同模式才算重复 ----
            var dupExplicit = new RemoteServer
            {
                Name = "W-重复", ServerType = RemoteServerType.Ftps,
                FtpsMode = FtpsEncryptionMode.Explicit, Host = "10.9.9.9", Port = 0,
                Account = "svc", Password = "p"
            };
            Check("W6 同主机 + 同账户 + 同模式（显式、端口留空）判为重复，且修改自己时排除自己",
                repo.ExistsEndpoint(dupExplicit, 0) && !repo.ExistsEndpoint(dupExplicit, idExplicit),
                "对别人重复=" + repo.ExistsEndpoint(dupExplicit, 0) + " 对自己重复=" + repo.ExistsEndpoint(dupExplicit, idExplicit));

            // ---- W7：schema 升到 8，且 FtpsMode 列真的在 ----
            object schemaVer = SqliteHelper.ExecuteScalar("SELECT Value FROM AppSetting WHERE Key = 'SchemaVersion';");
            bool hasColumn = false;
            using (var conn = SqliteHelper.OpenConnection(DbKind.Main))
            using (var cmd = new System.Data.SQLite.SQLiteCommand("PRAGMA table_info(RemoteServer);", conn))
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    if (string.Equals(Convert.ToString(reader["name"]), "FtpsMode", StringComparison.OrdinalIgnoreCase))
                        hasColumn = true;
                }
            }
            // v2.9 起库结构是 9（双日历 + 任务 CalendarKind），这里只能要求「≥ 8」，
            // 否则每升一版都要来改这条与 FTPS 毫不相干的断言。
            Check("W7 库结构版本 ≥ 8，RemoteServer 表有 FtpsMode 列（老库由 UpgradeSchema 补，默认 0 = 显式）",
                SqliteHelper.ToInt(schemaVer) >= 8 && hasColumn,
                "SchemaVersion=" + SqliteHelper.ToInt(schemaVer) + " 有FtpsMode列=" + hasColumn);

            // ---- W8：隐式配到「回明文 220 的端口」→ 直接点名「请改成显式」----
            int plainFtpPort = StartFakeServer(Encoding.ASCII.GetBytes("220 FileZilla Server 1.7.0\r\n"), false);
            var implicitOnPlain = new RemoteServer
            {
                ServerType = RemoteServerType.Ftps, FtpsMode = FtpsEncryptionMode.Implicit,
                Host = "127.0.0.1", Port = plainFtpPort
            };
            string h8 = RemoteEndpointDiagnostics.Probe(implicitOnPlain);
            Check("W8 隐式模式遇到明文 220 → 指出「不是隐式加密端口，请把加密方式改成显式」",
                h8 != null && h8.Contains("显式") && h8.Contains("220"), h8);

            // ---- W9：显式配到「一连接就 TLS 的端口」→ 直接点名「请改成隐式」----
            int implicitPort = StartFakeServer(new byte[] { 0x16, 0x03, 0x03, 0x00, 0x40 }, true);
            var explicitOnImplicit = new RemoteServer
            {
                ServerType = RemoteServerType.Ftps, FtpsMode = FtpsEncryptionMode.Explicit,
                Host = "127.0.0.1", Port = implicitPort
            };
            string h9 = RemoteEndpointDiagnostics.Probe(explicitOnImplicit);
            Check("W9 显式模式却一上来就收到 TLS 记录 → 指出「这是隐式加密端口，请改成隐式」",
                h9 != null && h9.Contains("隐式") && h9.Contains("TLS"), h9);

            // ---- W10：隐式模式配到「一连接就 TLS」的端口 → 与配置一致，不插话 ----
            var implicitOnImplicit = new RemoteServer
            {
                ServerType = RemoteServerType.Ftps, FtpsMode = FtpsEncryptionMode.Implicit,
                Host = "127.0.0.1", Port = implicitPort
            };
            Check("W10 隐式模式遇上 TLS 端口：判定与配置一致，不额外插话（交给真正的连接错误）",
                RemoteEndpointDiagnostics.Probe(implicitOnImplicit) == null,
                RemoteEndpointDiagnostics.Probe(implicitOnImplicit));

            // ---- W11：FTPS 配到 SSH banner 端口 → 指出「这是 SSH/SFTP」----
            int sshPort = StartFakeServer(Encoding.ASCII.GetBytes("SSH-2.0-OpenSSH_8.9\r\n"), false);
            var ftpsOnSsh = new RemoteServer
            {
                ServerType = RemoteServerType.Ftps, FtpsMode = FtpsEncryptionMode.Implicit,
                Host = "127.0.0.1", Port = sshPort
            };
            string h11 = RemoteEndpointDiagnostics.Probe(ftpsOnSsh);
            Check("W11 FTPS 配到 SSH 端口 → 指出「端口跑的是 SSH/SFTP，不是 FTPS」",
                h11 != null && h11.Contains("SSH"), h11);

            // ---- W12：明文 FTP 连「连上但不说话」的端口 → 不再只报一个「0」----
            int silentPort = StartFakeServer(new byte[0], true);
            var ftpOnSilent = new RemoteServer
            {
                ServerType = RemoteServerType.Ftp, Host = "127.0.0.1", Port = silentPort
            };
            string h12 = RemoteEndpointDiagnostics.Probe(ftpOnSilent);
            Check("W12 明文 FTP 连上却没有 220 → 解释「多半是隐式加密的 FTPS」，而不是干巴巴的「校验失败：0」",
                h12 != null && h12.Contains("220") && h12.Contains("隐式"), h12);

            // ---- W13：SFTP 配到 TLS 端口 → 文案已更新为「改成 FTPS（v2.8.2 起支持）」----
            var sftpOnTls = new RemoteServer
            {
                ServerType = RemoteServerType.Sftp, Host = "127.0.0.1", Port = implicitPort
            };
            string h13 = RemoteEndpointDiagnostics.Probe(sftpOnTls);
            Check("W13 SFTP 配到 TLS 端口 → 提示改类型为 FTPS（不再说「本程序暂不支持 FTPS」）",
                h13 != null && h13.Contains("FTPS") && !h13.Contains("暂不支持"), h13);
        }

        /// <summary>
        /// 起一个假服务端口，返回分配的端口号。
        /// <paramref name="waitForClientFirst"/> = true 时先读一包再回应（模拟 HTTPS：不主动开口）。
        /// </summary>
        private static int StartFakeServer(byte[] reply, bool waitForClientFirst)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;

            var th = new Thread(delegate ()
            {
                while (true)
                {
                    TcpClient client;
                    try { client = listener.AcceptTcpClient(); }
                    catch { break; }

                    ThreadPool.QueueUserWorkItem(delegate (object state)
                    {
                        var cl = (TcpClient)state;
                        try
                        {
                            NetworkStream ns = cl.GetStream();
                            if (waitForClientFirst)
                            {
                                byte[] tmp = new byte[64];
                                cl.ReceiveTimeout = 3000;
                                ns.Read(tmp, 0, tmp.Length);
                            }
                            ns.Write(reply, 0, reply.Length);
                            ns.Flush();
                            Thread.Sleep(200);      // 留给对端读完的时间，别急着关
                        }
                        catch { }
                        finally { try { cl.Close(); } catch { } }
                    }, client);
                }
            });
            th.IsBackground = true;
            th.Start();
            return port;
        }

        /// <summary>找一个「刚被释放、当前没人监听」的本机端口，用于验证「连不上」的分支</summary>
        private static int FindClosedPort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return port;
        }
    }
}
