using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using FileRouter.Models;

namespace FileRouter.Core.Remote
{
    /// <summary>
    /// SMB（Windows 共享）访问实现（v2.8）。
    ///
    /// 凭据用 <c>LogonUser(LOGON32_LOGON_NEW_CREDENTIALS)</c> + <see cref="WindowsIdentity.Impersonate"/>：
    ///   · 只替换**网络访问**凭据，不改变进程的本地身份 → 不影响用户自己在资源管理器里的登录身份；
    ///   · 作用域是**当前线程**，Dispose 时 <c>Undo()</c> 立即还原 —— 这正是选它而不是
    ///     <c>WNetAddConnection2</c> 的原因：后者会把凭据写到**登录会话**上，和用户自己访问同一台
    ///     服务器的身份打架（1219 多重连接冲突），还会影响同会话里的其它程序。
    ///   · 因此**不要跨线程复用同一个 provider 实例**（扫描队列 / 执行队列各开各的）。
    ///
    /// 之后的所有文件操作都用 System.IO 的普通 API —— UNC 路径对它们是透明的。
    /// </summary>
    public class SmbProvider : IRemoteProvider
    {
        private const int LOGON32_LOGON_NEW_CREDENTIALS = 9;
        private const int LOGON32_PROVIDER_WINNT50 = 3;

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool LogonUser(string lpszUsername, string lpszDomain, string lpszPassword,
            int dwLogonType, int dwLogonProvider, out IntPtr phToken);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        private IntPtr _token = IntPtr.Zero;
        private WindowsIdentity _identity;
        private WindowsImpersonationContext _context;

        public RemoteServer Server { get; private set; }

        public SmbProvider(RemoteServer server)
        {
            if (server == null) throw new ArgumentNullException("server");
            Server = server;
            Connect();
        }

        #region 连接

        private void Connect()
        {
            string account = (Server.Account ?? string.Empty).Trim();
            string user = account;
            string domain = null;

            // 支持「域\账户」写法；UPN（user@domain）原样交给 LogonUser，domain 传 null
            int slash = account.IndexOf('\\');
            if (slash > 0)
            {
                domain = account.Substring(0, slash);
                user = account.Substring(slash + 1);
            }

            if (!LogonUser(user, domain, Server.Password ?? string.Empty,
                    LOGON32_LOGON_NEW_CREDENTIALS, LOGON32_PROVIDER_WINNT50, out _token))
            {
                int err = Marshal.GetLastWin32Error();
                throw new RemoteAuthException(string.Format("SMB 认证失败（{0}）：{1}",
                    DescribeLogonError(err), new Win32Exception(err).Message));
            }

            try
            {
                _identity = new WindowsIdentity(_token);
                _context = _identity.Impersonate();
            }
            catch
            {
                // 拿到令牌但模拟失败：把句柄释放掉，避免泄漏
                ReleaseToken();
                throw;
            }
        }

        /// <summary>把常见的 Windows 登录错误翻译成人话（1326/1327/1909 是最常见的那几个）</summary>
        private static string DescribeLogonError(int code)
        {
            switch (code)
            {
                case 1326: return "用户名或密码错误";
                case 1327: return "账户限制（例如空密码不允许网络登录）";
                case 1331: return "账户已被禁用";
                case 1385: return "该账户没有「从网络访问此计算机」的权限";
                case 1909: return "账户已被锁定";
                default: return "错误码 " + code;
            }
        }

        /// <summary>
        /// 把「访问共享失败」的异常翻译成认证失败 / 普通的连接失败（v2.9.17）。
        ///
        /// 为什么要看 HResult：<c>LogonUser(NEW_CREDENTIALS)</c> **不校验密码**，
        /// 密码过期或写错时它照样返回成功，真正的拒绝要到访问共享那一刻才回来 ——
        /// 形式是一条 <see cref="IOException"/>，Win32 码藏在 HResult 的低 16 位里（1326 之类）。
        /// 不按码分开，这些就都成了「目录不存在」，日志里于是写着「源文件不存在」。
        /// </summary>
        private static Exception TranslateShareError(Exception ex, string shareRoot)
        {
            int code = ex.HResult & 0xFFFF;

            if (code == 1326 || code == 1327 || code == 1331 || code == 1385 || code == 1909)
            {
                return new RemoteAuthException(string.Format("SMB 认证失败（{0}）：{1}",
                    DescribeLogonError(code), ex.Message), ex);
            }

            if (ex is UnauthorizedAccessException)
            {
                return new IOException(string.Format(
                    "已连上服务器，但当前账户没有读取共享 {0} 的权限：{1}", shareRoot, ex.Message), ex);
            }

            return new IOException(string.Format("无法访问共享 {0}：{1}", shareRoot, ex.Message), ex);
        }

        private void ReleaseToken()
        {
            if (_identity != null) { _identity.Dispose(); _identity = null; }
            if (_token != IntPtr.Zero) { CloseHandle(_token); _token = IntPtr.Zero; }
        }

        #endregion

        #region IRemoteProvider

        public void Test()
        {
            string root = Server.BuildFullPath(string.Empty);
            if (string.IsNullOrEmpty((Server.RootPath ?? string.Empty).Trim()))
            {
                throw new IOException("请先填写根路径（SMB 是共享名，例如 share）");
            }

            if (!Directory.Exists(root))
            {
                throw new IOException(string.Format("无法访问共享：{0}（请检查共享名是否正确、账户是否有读权限）", root));
            }

            // 真正列一次：能连上但没权限时 Directory.Exists 可能仍为 true，列目录才会报错
            try
            {
                Directory.GetFileSystemEntries(root);
            }
            catch (UnauthorizedAccessException)
            {
                throw new IOException(string.Format("已连接 {0}，但当前账户没有读取该共享的权限", root));
            }
        }

        /// <summary>
        /// 真的访问一次共享根（v2.9.17）：<c>LogonUser(NEW_CREDENTIALS)</c> 不校验密码，
        /// 密码过期 / 写错时构造函数照样成功 —— 只有摸一下共享才会被服务器拒绝。
        /// 这里把拒绝按 Win32 码分成「认证失败」与「其它连接问题」，避免下游一律说成「目录不存在」。
        /// </summary>
        public void VerifySession()
        {
            if (string.IsNullOrEmpty((Server.RootPath ?? string.Empty).Trim())) return;   // 没配根路径，交给 Test() 提示

            string root = Server.BuildFullPath(string.Empty);
            try
            {
                // 只取第一条：够证明「这次凭据能列共享」，又不把几万条目录项整个读进内存
                using (IEnumerator<string> e = Directory.EnumerateFileSystemEntries(root).GetEnumerator())
                {
                    e.MoveNext();
                }
            }
            catch (DirectoryNotFoundException ex)
            {
                // 登录已通过，只是共享名不对 —— 这不是认证问题，但也不是「源文件不存在」
                throw new IOException(string.Format("已登录，但共享不存在：{0}（请检查根路径）", root), ex);
            }
            catch (Exception ex)
            {
                throw TranslateShareError(ex, root);
            }
        }

        public bool DirectoryExists(string directory)
        {
            try { return !string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory); }
            catch { return false; }
        }

        public List<RemoteFileInfo> ListFiles(string directory, string pattern)
        {
            if (string.IsNullOrWhiteSpace(directory)) return new List<RemoteFileInfo>();
            string p = string.IsNullOrWhiteSpace(pattern) ? "*" : pattern;
            try
            {
                return MapFiles(Directory.GetFiles(directory, p, SearchOption.TopDirectoryOnly));
            }
            catch (DirectoryNotFoundException)
            {
                return new List<RemoteFileInfo>();
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new IOException(string.Format("没有权限读取共享目录：{0}", directory), ex);
            }
        }

        public List<RemoteFileInfo> ListFilesRecursive(string directory, string pattern)
        {
            if (string.IsNullOrWhiteSpace(directory)) return new List<RemoteFileInfo>();
            string p = string.IsNullOrWhiteSpace(pattern) ? "*" : pattern;

            // 不用 Directory.GetFiles(..., AllDirectories)：遇到一个无权限子目录就整批抛异常。
            // 这里逐层枚举、单层失败只跳过该层（与 FileUtil.SafeGetFiles 的口径一致）。
            var result = new List<RemoteFileInfo>();
            CollectRecursive(directory, p, result, 0);
            return result;
        }

        private const int MaxDepth = 64;

        private void CollectRecursive(string dir, string pattern, List<RemoteFileInfo> result, int depth)
        {
            if (depth > MaxDepth) return;
            try
            {
                if (!Directory.Exists(dir)) return;
                result.AddRange(MapFiles(Directory.GetFiles(dir, pattern, SearchOption.TopDirectoryOnly)));
                foreach (string sub in Directory.GetDirectories(dir))
                {
                    CollectRecursive(sub, pattern, result, depth + 1);
                }
            }
            catch (Exception ex)
            {
                // 单个子目录不可读：跳过，不影响其它目录
                FileRouter.Core.Logging.LogService.Debug("枚举共享目录失败，已跳过：{0}，原因：{1}", dir, ex.Message);
            }
        }

        public void DownloadFile(string remotePath, string localPath)
        {
            string dir = Path.GetDirectoryName(localPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.Copy(remotePath, localPath, true);
        }

        public void DeleteFile(string remotePath)
        {
            if (File.Exists(remotePath)) File.Delete(remotePath);
        }

        #endregion

        private static List<RemoteFileInfo> MapFiles(string[] files)
        {
            var list = new List<RemoteFileInfo>(files.Length);
            foreach (string f in files)
            {
                try
                {
                    var fi = new FileInfo(f);
                    if (!fi.Exists) continue;
                    list.Add(new RemoteFileInfo
                    {
                        FullPath = f,
                        Name = fi.Name,
                        Size = fi.Length,
                        LastWriteTimeUtc = fi.LastWriteTimeUtc
                    });
                }
                catch (Exception ex)
                {
                    FileRouter.Core.Logging.LogService.Debug("读取共享文件信息失败，已跳过：{0}，原因：{1}", f, ex.Message);
                }
            }
            return list;
        }

        public void Dispose()
        {
            try
            {
                if (_context != null) _context.Undo();
            }
            catch { }
            finally
            {
                if (_context != null) { _context.Dispose(); _context = null; }
                ReleaseToken();
            }
        }
    }
}
