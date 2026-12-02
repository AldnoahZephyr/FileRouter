using System;
using System.Collections.Generic;
using System.IO;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;
using FileRouter.Models;

namespace FileRouter.Core.Remote
{
    /// <summary>
    /// SFTP 访问实现（v2.8），基于 SSH.NET。
    ///
    /// SFTP 是所有类型里最"规整"的一个：<c>ListDirectory</c> 直接返回文件大小与 UTC 修改时间，
    /// 不需要像 FTP 那样解析文本、也没有精度损失。
    /// 连接在构造时建立、Dispose 时断开，一个 using 块内完成一次操作。
    /// </summary>
    public class SftpProvider : IRemoteProvider
    {
        private SftpClient _client;

        public RemoteServer Server { get; private set; }

        public SftpProvider(RemoteServer server)
        {
            if (server == null) throw new ArgumentNullException("server");
            Server = server;
            Connect();
        }

        private void Connect()
        {
            string host = (Server.Host ?? string.Empty).Trim().TrimStart('\\', '/');
            int port = Server.EffectivePort > 0 ? Server.EffectivePort : 22;

            _client = new SftpClient(host, port, Server.Account ?? string.Empty, Server.Password ?? string.Empty);
            _client.ConnectionInfo.Timeout = TimeSpan.FromSeconds(15);
            _client.OperationTimeout = TimeSpan.FromSeconds(120);
            // 首次连接未知主机时接受指纹（不弹交互式确认，现场无人值守时必须这样做）
            _client.HostKeyReceived += delegate (object sender, HostKeyEventArgs e) { e.CanTrust = true; };

            try
            {
                _client.Connect();
                // 连上过就清掉「这个端口是什么服务」的缓存结论，下次失败重新探测
                RemoteEndpointDiagnostics.Forget(Server);
            }
            catch (SshAuthenticationException ex)
            {
                SafeDisposeClient();
                throw new RemoteAuthException("SFTP 认证失败：用户名或密码错误（也可能是服务器只允许密钥登录）", ex);
            }
            catch (Exception ex)
            {
                SafeDisposeClient();

                // v2.8.1：SSH.NET 的报错对现场几乎没有可操作性 —— 端口上跑的是 HTTPS 时，
                // 它只会说「The server response contains a null character at position 0x00000004」，
                // 因为那串字节是 TLS 记录（15 03 03 ...）。这里补一次探测，把真相说清楚。
                string hint = RemoteEndpointDiagnostics.Probe(Server);
                string message = "SFTP 连接失败：" + ex.Message;
                if (!string.IsNullOrEmpty(hint))
                {
                    message += Environment.NewLine + Environment.NewLine + "【诊断】" + hint;
                }
                throw new IOException(message, ex);
            }
        }

        /// <summary>Dispose 失败不能盖掉真正的错因（否则用户又只能看到一句无关的异常）</summary>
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
                bool any = false;
                foreach (SftpFile f in _client.ListDirectory(root))
                {
                    any = true;
                    break;
                }
                // 目录能列即可（空目录也算成功）
                if (!any) FileRouter.Core.Logging.LogService.Debug("SFTP 目录为空：{0}", root);
            }
            catch (SftpPathNotFoundException ex)
            {
                throw new IOException(string.Format("起始目录不存在：{0}", root), ex);
            }
            catch (SshException ex)
            {
                throw new IOException("SFTP 测试失败：" + ex.Message, ex);
            }
        }

        /// <summary>
        /// SSH.NET 的 <c>Connect()</c> 已经做完认证，认证失败在构造函数里就抛成
        /// <see cref="RemoteAuthException"/> 了；这里只确认会话还在（服务器踢人 / 空闲超时断开）。
        /// </summary>
        public void VerifySession()
        {
            if (_client == null) throw new IOException("SFTP 会话未建立，未能确认远端是否可访问");
            if (!_client.IsConnected) throw new IOException("SFTP 会话已断开，未能确认远端是否可访问");
        }

        public bool DirectoryExists(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory)) return false;
            try { return _client.Exists(directory); }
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

            System.Text.RegularExpressions.Regex regex = BuildPattern(pattern);
            try
            {
                foreach (SftpFile f in _client.ListDirectory(directory))
                {
                    if (f.Name == "." || f.Name == "..") continue;

                    if (f.IsDirectory)
                    {
                        subDirectories.Add(CombinePath(directory, f.Name));
                        continue;
                    }
                    if (!f.IsRegularFile) continue;
                    if (regex != null && !regex.IsMatch(f.Name)) continue;

                    files.Add(new RemoteFileInfo
                    {
                        FullPath = CombinePath(directory, f.Name),
                        Name = f.Name,
                        Size = f.Length,
                        LastWriteTimeUtc = f.LastWriteTimeUtc
                    });
                }
            }
            catch (SftpPathNotFoundException)
            {
                // 目录不存在：返回空列表，由调用方用 DirectoryExists 区分「不存在」与「空目录」
            }
            catch (SshException ex)
            {
                throw new IOException("SFTP 列出目录失败：" + directory + "：" + ex.Message, ex);
            }
            return files;
        }

        private static string CombinePath(string dir, string name)
        {
            string d = (dir ?? string.Empty).Replace('\\', '/');
            if (d.Length == 0) d = "/";
            return d.EndsWith("/") ? d + name : d + "/" + name;
        }

        private static System.Text.RegularExpressions.Regex BuildPattern(string pattern)
        {
            if (string.IsNullOrWhiteSpace(pattern) || pattern == "*") return null;
            return new System.Text.RegularExpressions.Regex(
                "^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        }

        public void DownloadFile(string remotePath, string localPath)
        {
            string dir = Path.GetDirectoryName(localPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            string tmp = localPath + ".frtmp-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            try
            {
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    _client.DownloadFile(remotePath, fs);
                }
                if (File.Exists(localPath)) File.Delete(localPath);
                File.Move(tmp, localPath);
            }
            catch (SftpPathNotFoundException ex)
            {
                throw new IOException("远端文件不存在：" + remotePath, ex);
            }
            catch (SshException ex)
            {
                throw new IOException("SFTP 下载失败：" + remotePath + "：" + ex.Message, ex);
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }

        public void DeleteFile(string remotePath)
        {
            try
            {
                if (_client.Exists(remotePath)) _client.DeleteFile(remotePath);
            }
            catch (SshException ex)
            {
                throw new IOException("SFTP 删除失败：" + remotePath + "：" + ex.Message, ex);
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
                _client.Dispose();
                _client = null;
            }
        }
    }
}
