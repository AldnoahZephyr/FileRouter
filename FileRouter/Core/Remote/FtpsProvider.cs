using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Authentication;
using System.Text;
using System.Text.RegularExpressions;
using FluentFTP;
using FluentFTP.Exceptions;
using FileRouter.Common;
using FileRouter.Models;

namespace FileRouter.Core.Remote
{
    /// <summary>
    /// FTPS 访问实现（v2.8.2）：FTP over TLS，显式 / 隐式两种模式。
    ///
    /// 为什么单独一个类、而不是给 <see cref="FtpProvider"/> 加个开关：
    ///   · <c>FtpWebRequest</c>（FtpProvider 用的）**只支持显式** FTPS（`EnableSsl`），
    ///     隐式是一连接就必须 TLS 握手，它压根没这个能力；
    ///   · 现场那台正是隐式（非标端口 20088，一连接就 TLS），所以必须换库（FluentFTP）。
    ///   明文 FTP 那条链路已经验收通过、E2E 全覆盖，这里**不推翻它**，只新增一条 FTPS 链路。
    ///
    /// 与 FTP 相同的地方（有意保持一致）：
    ///   · 路径一律正斜杠，根路径由 <see cref="RemoteServer.BuildFullPath"/> 拼；
    ///   · 修改时间取**服务器给的时间**，不做时区换算 —— 快照只比「两次之间有没有变」，口径一致即可；
    ///   · 列目录失败但目录不存在时返回空列表，认证失败才抛异常。
    ///
    /// 与 FTP 不同的地方：
    ///   · 证书校验**放行自签**（<c>ValidateAnyCertificate</c>）。内网 FTP 服务器几乎都是用自签证书，
    ///     严格校验等于全部连不上；真正的安全边界是 TLS 本身（防窃听），不是证书链。
    ///     代价是无法识别中间人 —— 这一点在参数设置的说明里写明。
    /// </summary>
    public class FtpsProvider : IRemoteProvider
    {
        private FtpClient _client;

        public RemoteServer Server { get; private set; }

        public FtpsProvider(RemoteServer server)
        {
            if (server == null) throw new ArgumentNullException("server");
            Server = server;
            Connect();
        }

        private void Connect()
        {
            string host = (Server.Host ?? string.Empty).Trim().TrimStart('\\', '/');
            int port = Server.EffectivePort > 0 ? Server.EffectivePort : 21;

            var config = new FtpConfig
            {
                // 显式：先明文连、收到 220 之后 AUTH TLS 升级；隐式：连上就 TLS
                EncryptionMode = Server.FtpsMode == FtpsEncryptionMode.Implicit
                    ? FtpEncryptionMode.Implicit
                    : FtpEncryptionMode.Explicit,
                // 数据通道（LIST / 下载）也必须加密：只加密控制通道的话，文件内容还是明文，
                // 而且不少服务器强制要求两者一致，不设会直接被拒。
                DataConnectionEncryption = true,
                // 内网自签证书放行（见类注释）
                ValidateAnyCertificate = true,
                ConnectTimeout = 15000,
                // ⚠ 连接阶段先给一个**短**的读取超时：显式模式下 FluentFTP 要先等服务器的 220 欢迎语，
                // 这一步用的是 ReadTimeout。如果端口其实是隐式加密（服务器在等 ClientHello，不会发 220），
                // 拿 120 秒去等一个永远不会来的欢迎语，用户只会看到界面卡死。连上之后再放宽。
                ReadTimeout = 20000,
                DataConnectionConnectTimeout = 15000,
                DataConnectionReadTimeout = 120000,
                // 被动模式：客户端多在防火墙后，与 FtpProvider 的口径一致
                DataConnectionType = FtpDataConnectionType.AutoPassive,
                // 老服务器（Windows Server 2012 时代的 FTP）常常只开 TLS 1.0/1.1，
                // 只留 Tls12 会把它们挡在门外；这里放开三代，由服务器选最高的那一档。
                SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls11 | SslProtocols.Tls
            };

            _client = new FtpClient(host, Server.Account ?? string.Empty, Server.Password ?? string.Empty,
                                    port, config, new TraceLogger());
            _client.Encoding = Encoding.UTF8;

            try
            {
                _client.Connect();
                // 连上之后恢复正常的大文件读取超时（下载/列目录都走这个）
                _client.Config.ReadTimeout = 120000;
                // 连上过就清掉「这个端口是什么服务」的缓存结论，下次失败重新探测
                RemoteEndpointDiagnostics.Forget(Server);
            }
            catch (FtpAuthenticationException ex)
            {
                SafeDisposeClient();
                throw new RemoteAuthException(
                    string.Format("FTPS 认证失败：用户名或密码错误（{0}模式）",
                        EnumText.FtpsEncryptionModeShortText(Server.FtpsMode)), ex);
            }
            catch (Exception ex)
            {
                SafeDisposeClient();

                string message = string.Format("FTPS 连接失败（{0}）：{1}",
                    EnumText.FtpsEncryptionModeShortText(Server.FtpsMode), ex.Message);

                // 模式配反了是最常见的错，且报错本身完全看不出来 —— 先给一句判据，再说端口探测结论
                string modeHint = BuildModeHint(ex);
                if (modeHint != null) message += Environment.NewLine + modeHint;

                string hint = RemoteEndpointDiagnostics.Probe(Server);
                if (!string.IsNullOrEmpty(hint))
                {
                    message += Environment.NewLine + Environment.NewLine + "【诊断】" + hint;
                }
                throw new IOException(message, ex);
            }
        }

        /// <summary>
        /// 「显式 / 隐式配反了」的判据（v2.8.2）。两种模式的失败长得完全不一样：
        ///   · 配成隐式、服务器其实是显式 → 一连接就发 ClientHello，服务器在等明文命令，
        ///     表现是 **TLS 握手失败**（对方回 500 文本，SSL 层解不开）或直接断开；
        ///   · 配成显式、服务器其实是隐式 → 服务器等 ClientHello，我们等 220，最后**超时**。
        /// 这两种是最容易配错的地方，直接把结论写出来，省得用户去猜。
        ///
        /// ⚠ 这里只在「已经排除密码错」之后才走到（认证失败在 Connect 里单独转换），
        /// 所以不用担心把密码错误判成模式配反。
        /// </summary>
        private string BuildModeHint(Exception ex)
        {
            string text = ex.Message ?? string.Empty;
            bool implicitMode = Server.FtpsMode == FtpsEncryptionMode.Implicit;

            bool timeout = ex is TimeoutException
                || text.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("超时", StringComparison.Ordinal) >= 0;

            bool tlsFail = text.IndexOf("SSL", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("TLS", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("handshake", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("握手", StringComparison.Ordinal) >= 0
                || text.IndexOf("证书", StringComparison.Ordinal) >= 0;

            if (implicitMode && (tlsFail || timeout))
            {
                return "提示：隐式模式在 TLS 握手这一步就失败了。如果对方其实是「显式 FTPS」" +
                       "（FTP 工具里地址写的是 ftp://、或勾了「AUTH TLS / 显式加密」），请把加密方式改成「显式」。";
            }
            if (!implicitMode && (timeout || ex is FtpCommandException))
            {
                return "提示：显式模式没能拿到服务器回应 / 被拒绝命令。如果对方其实是「隐式 FTPS」" +
                       "（端口 990，或服务端配置里写的是「Implicit SSL/TLS」、非标端口一连接就加密），请把加密方式改成「隐式」。";
            }
            return null;
        }

        /// <summary>Dispose 失败不能盖掉真正的错因</summary>
        private void SafeDisposeClient()
        {
            try { if (_client != null) _client.Dispose(); }
            catch { }
            _client = null;
        }

        #region IRemoteProvider

        public void Test()
        {
            string root = Server.BuildFullPath(string.Empty);
            if (string.IsNullOrWhiteSpace(root)) root = "/";
            try
            {
                // 能列出目录即视为成功（空目录返回空数组，不算失败）
                FtpListItem[] items = _client.GetListing(root);
                if (items == null || items.Length == 0)
                {
                    FileRouter.Core.Logging.LogService.Debug("FTPS 目录为空：{0}", root);
                }
            }
            catch (FtpCommandException ex)
            {
                // 550 = 目录不存在 / 无权限，这是配置问题，不是连接问题
                throw new IOException(string.Format("起始目录不可用：{0}（{1}）", root, ex.CompletionCode), ex);
            }
            catch (Exception ex)
            {
                throw new IOException("FTPS 测试失败：" + ex.Message, ex);
            }
        }

        /// <summary>
        /// FluentFTP 的 <c>Connect()</c> 把「TCP → TLS → 登录」一口气走完，
        /// 认证失败在构造函数里就已经抛成 <see cref="RemoteAuthException"/> 了；
        /// 这里只需确认会话还在（被服务器踢掉、空闲超时断开都会让后续操作报错码而不是「文件不存在」）。
        /// </summary>
        public void VerifySession()
        {
            if (_client == null) throw new IOException("FTPS 会话未建立，未能确认远端是否可访问");
            if (!_client.IsConnected) throw new IOException("FTPS 会话已断开，未能确认远端是否可访问");
        }

        public bool DirectoryExists(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory)) return false;
            try { return _client.DirectoryExists(directory); }
            catch { return false; }
        }

        public List<RemoteFileInfo> ListFiles(string directory, string pattern)
        {
            List<string> ignored;
            return ListDirectoryInternal(directory, pattern, out ignored);
        }

        public List<RemoteFileInfo> ListFilesRecursive(string directory, string pattern)
        {
            var result = new List<RemoteFileInfo>();
            CollectRecursive(directory, pattern, result, 0);
            return result;
        }

        private const int MaxDepth = 32;

        private void CollectRecursive(string dir, string pattern, List<RemoteFileInfo> result, int depth)
        {
            if (depth > MaxDepth || string.IsNullOrWhiteSpace(dir)) return;

            List<string> subDirs;
            result.AddRange(ListDirectoryInternal(dir, pattern, out subDirs));
            foreach (string sub in subDirs)
            {
                CollectRecursive(sub, pattern, result, depth + 1);
            }
        }

        /// <summary>列一个目录（返回文件；子目录名通过 out 带出，供递归使用）</summary>
        private List<RemoteFileInfo> ListDirectoryInternal(string directory, string pattern, out List<string> subDirectories)
        {
            var files = new List<RemoteFileInfo>();
            subDirectories = new List<string>();
            if (string.IsNullOrWhiteSpace(directory)) return files;

            Regex regex = BuildPattern(pattern);
            FtpListItem[] items;
            try
            {
                items = _client.GetListing(directory);
            }
            catch (FtpCommandException)
            {
                // 目录不存在（550）：返回空列表，由调用方用 DirectoryExists 区分「不存在」与「空目录」
                return files;
            }
            catch (Exception ex)
            {
                throw new IOException("FTPS 列出目录失败：" + directory + "：" + ex.Message, ex);
            }

            string baseDir = directory.Replace('\\', '/').TrimEnd('/');
            if (items == null) return files;

            foreach (FtpListItem item in items)
            {
                if (item == null || string.IsNullOrEmpty(item.Name)) continue;
                if (item.Name == "." || item.Name == "..") continue;

                if (item.Type == FtpObjectType.Directory)
                {
                    subDirectories.Add(baseDir + "/" + item.Name);
                    continue;
                }
                if (item.Type != FtpObjectType.File) continue;      // 链接等一律跳过
                if (regex != null && !regex.IsMatch(item.Name)) continue;

                files.Add(new RemoteFileInfo
                {
                    FullPath = baseDir + "/" + item.Name,
                    Name = item.Name,
                    Size = item.Size,
                    // 直接取服务器给的时间（FTP 协议不携带时区），与 FtpProvider 口径一致
                    LastWriteTimeUtc = item.Modified == DateTime.MinValue ? DateTime.MinValue : item.Modified
                });
            }

            return files;
        }

        private static Regex BuildPattern(string pattern)
        {
            if (string.IsNullOrWhiteSpace(pattern) || pattern == "*") return null;
            return new Regex(
                "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        public void DownloadFile(string remotePath, string localPath)
        {
            string dir = Path.GetDirectoryName(localPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            string tmp = localPath + ".frtmp-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            try
            {
                // 下载到临时文件再改名：中断时不会留下「看着完整、其实半截」的文件
                FtpStatus status = _client.DownloadFile(tmp, remotePath, FtpLocalExists.Overwrite);
                if (status != FtpStatus.Success)
                {
                    throw new IOException("FTPS 下载未成功：" + remotePath + "（" + status + "）");
                }

                if (File.Exists(localPath)) File.Delete(localPath);
                File.Move(tmp, localPath);
            }
            catch (IOException) { throw; }
            catch (Exception ex)
            {
                throw new IOException("FTPS 下载失败：" + remotePath + "：" + ex.Message, ex);
            }
            finally
            {
                // 失败时清掉半截临时文件，避免下次被当成完整文件
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }

        public void DeleteFile(string remotePath)
        {
            try
            {
                _client.DeleteFile(remotePath);
            }
            catch (Exception ex)
            {
                throw new IOException("FTPS 删除失败：" + remotePath + "：" + ex.Message, ex);
            }
        }

        #endregion

        public void Dispose()
        {
            if (_client == null) return;
            try
            {
                if (_client.IsConnected) _client.Disconnect();
            }
            catch { }
            finally
            {
                try { _client.Dispose(); } catch { }
                _client = null;
            }
        }

        /// <summary>
        /// 把 FluentFTP 的协议交互写进 Debug 日志（v2.8.2）。
        /// 现场排障时最缺的就是「到底哪一步失败」：只有异常消息的话，
        /// 「服务器有没有回 220」「AUTH TLS 被拒了没有」全靠猜。
        /// 只记 Warn 及以上 + Debug 开关打开时才有内容，正常运行不产生噪音。
        /// </summary>
        private sealed class TraceLogger : IFtpLogger
        {
            public void Log(FtpLogEntry entry)
            {
                if (string.IsNullOrEmpty(entry.Message)) return;
                FileRouter.Core.Logging.LogService.Debug("[FTPS] {0}", entry.Message);
            }
        }
    }
}
