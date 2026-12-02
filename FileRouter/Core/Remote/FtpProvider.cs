using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using FileRouter.Models;

namespace FileRouter.Core.Remote
{
    /// <summary>
    /// FTP 访问实现（v2.8），基于 .NET 自带的 <see cref="FtpWebRequest"/>，不引第三方库。
    ///
    /// 取舍说明：
    ///   · 列目录用 <c>LIST</c>（<see cref="WebRequestMethods.Ftp.ListDirectoryDetails"/>）并解析文本 ——
    ///     <c>FtpWebRequest</c> 不支持 <c>MLSD</c>（RFC 3659），而 <c>LIST</c> 的格式随服务器实现而异。
    ///     这里同时支持两种最常见的格式：UNIX（<c>-rw-r--r-- ...</c>）与 IIS/Windows（<c>10-23-26  07:29PM</c>）；
    ///     解析不出的行会被跳过并记 Debug，不会让整轮扫描失败。
    ///   · 时间戳是**服务器本地时间**、精度通常只到分钟。快照比对只看「有没有变」，
    ///     口径一致即可；但「同一分钟内改两次且大小不变」在这些服务器上确实判断不出来。
    ///   · 中文文件名依赖服务器对 UTF-8 的支持：路径按 UTF-8 百分号编码发出，
    ///     服务器若按 GBK 解释会得到乱码文件名（表现为识别不到规则里的文件）。
    /// </summary>
    public class FtpProvider : IRemoteProvider
    {
        private const int ConnectTimeoutMs = 15000;
        private const int TransferTimeoutMs = 120000;

        private readonly string _host;
        private readonly int _port;

        public RemoteServer Server { get; private set; }

        public FtpProvider(RemoteServer server)
        {
            if (server == null) throw new ArgumentNullException("server");
            Server = server;
            _host = (server.Host ?? string.Empty).Trim().TrimStart('\\', '/');
            _port = server.EffectivePort > 0 ? server.EffectivePort : 21;
        }

        #region 请求构造

        private FtpWebRequest Create(string remotePath, string method)
        {
            Uri uri = BuildUri(remotePath);
            var req = (FtpWebRequest)WebRequest.Create(uri);
            req.Method = method;
            req.Credentials = new NetworkCredential(Server.Account ?? string.Empty, Server.Password ?? string.Empty);
            req.UseBinary = true;
            req.UsePassive = true;          // 被动模式：客户端在内网/防火墙后更可靠
            req.KeepAlive = false;          // 每轮独立连接，避免控制连接空闲断开后僵死
            req.Timeout = ConnectTimeoutMs;
            req.ReadWriteTimeout = TransferTimeoutMs;
            return req;
        }

        /// <summary>
        /// 把远端路径转成 ftp:// 地址。逐段做 UTF-8 百分号编码，
        /// 这样文件名里的空格、中文、# 等不会把 URI 拆坏。
        /// </summary>
        private Uri BuildUri(string remotePath)
        {
            string normalized = (remotePath ?? string.Empty).Replace('\\', '/');
            var parts = new List<string>();
            foreach (string seg in normalized.Split('/'))
            {
                if (seg.Length > 0) parts.Add(Uri.EscapeDataString(seg));
            }
            string path = string.Join("/", parts.ToArray());
            return new Uri(string.Format("ftp://{0}:{1}/{2}", _host, _port, path));
        }

        #endregion

        #region IRemoteProvider

        public void Test()
        {
            FtpWebRequest req = Create(Server.BuildFullPath(string.Empty), WebRequestMethods.Ftp.ListDirectoryDetails);
            try
            {
                using (var resp = (FtpWebResponse)req.GetResponse())
                using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string first = reader.ReadLine();
                    if (first == null)
                    {
                        throw new IOException("已登录，但目录为空或没有读取权限");
                    }
                }
            }
            catch (WebException ex)
            {
                throw Translate(ex, "校验连接失败");
            }
        }

        /// <summary>
        /// 确认登录这一步真的过了（v2.9.17）：<see cref="FtpWebRequest"/> 每次请求独立连接，
        /// 构造函数里什么都没发生，530 要等第一次列目录才回来 —— 而那时的调用点
        /// （<see cref="DirectoryExists"/>）把所有异常都吞成了「不存在」。
        ///
        /// 这里用 <c>PWD</c> 探一次：它最轻，不列目录、不碰文件。
        /// 服务器只要有回应就说明登录已通过（有的服务器不支持 PWD 会回 500，那也说明已经登上了）；
        /// 只有 530 与「压根没响应」才算连接失败。
        /// </summary>
        public void VerifySession()
        {
            string root = Server.BuildFullPath(string.Empty);
            if (string.IsNullOrWhiteSpace(root)) root = "/";

            FtpWebRequest req = Create(root, WebRequestMethods.Ftp.PrintWorkingDirectory);
            try
            {
                using (FtpWebResponse resp = (FtpWebResponse)req.GetResponse())
                {
                    if (resp.StatusCode == FtpStatusCode.NotLoggedIn)
                    {
                        throw new RemoteAuthException("FTP 认证失败：用户名或密码错误");
                    }
                }
            }
            catch (WebException ex)
            {
                var ftp = ex.Response as FtpWebResponse;

                // ⚠ 连接失败时 `ex.Response` **不是 null**：FtpWebRequest 会挂一个空壳，
                //    StatusCode 是 0（Undefined）—— 只看「有没有 Response」会把「没连上」当成「连上了」。
                //    真正可信的判据只有一个：服务器回了协议级状态码（ProtocolError）且码值非 0。
                bool serverAnswered = ftp != null
                    && ftp.StatusCode != FtpStatusCode.Undefined
                    && ex.Status == WebExceptionStatus.ProtocolError;

                if (!serverAnswered) throw Translate(ex, "确认连接失败");
                if (ftp.StatusCode == FtpStatusCode.NotLoggedIn) throw Translate(ex, "确认连接失败");

                // 其它状态码（500 不支持 PWD 之类）说明服务器已经认了这次登录
                FileRouter.Core.Logging.LogService.Debug("FTP PWD 返回 {0}，按「已登录」处理", (int)ftp.StatusCode);
            }
        }

        public bool DirectoryExists(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory)) return false;
            try
            {
                FtpWebRequest req = Create(directory, WebRequestMethods.Ftp.ListDirectory);
                using (var resp = (FtpWebResponse)req.GetResponse())
                {
                    return resp.StatusCode == FtpStatusCode.OpeningData
                        || resp.StatusCode == FtpStatusCode.DataAlreadyOpen
                        || resp.StatusCode == FtpStatusCode.ClosingData
                        || resp.StatusCode == FtpStatusCode.FileStatus;
                }
            }
            catch
            {
                // 550 目录不存在 / 530 认证失败，统一按「不存在」处理，由调用方决定要不要提示
                return false;
            }
        }

        public List<RemoteFileInfo> ListFiles(string directory, string pattern)
        {
            var all = ListDirectory(directory);
            return Filter(all, pattern);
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
            List<RemoteFileInfo> files = ListDirectory(dir, out subDirs);
            result.AddRange(Filter(files, pattern));

            foreach (string sub in subDirs)
            {
                CollectRecursive(sub, pattern, result, depth + 1);
            }
        }

        public void DownloadFile(string remotePath, string localPath)
        {
            string dir = Path.GetDirectoryName(localPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = localPath + ".frtmp-" + Guid.NewGuid().ToString("N").Substring(0, 8);

            try
            {
                FtpWebRequest req = Create(remotePath, WebRequestMethods.Ftp.DownloadFile);
                using (var resp = (FtpWebResponse)req.GetResponse())
                using (Stream src = resp.GetResponseStream())
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    src.CopyTo(fs);
                }

                if (File.Exists(localPath)) File.Delete(localPath);
                File.Move(tmp, localPath);
            }
            catch (WebException ex)
            {
                throw Translate(ex, "下载失败：" + remotePath);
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
                FtpWebRequest req = Create(remotePath, WebRequestMethods.Ftp.DeleteFile);
                using (var resp = (FtpWebResponse)req.GetResponse())
                {
                    if (resp.StatusCode != FtpStatusCode.FileActionOK && resp.StatusCode != FtpStatusCode.ClosingData)
                    {
                        throw new IOException("FTP 删除未成功，状态：" + resp.StatusDescription);
                    }
                }
            }
            catch (WebException ex)
            {
                throw Translate(ex, "删除失败：" + remotePath);
            }
        }

        #endregion

        #region 列目录与解析

        private List<RemoteFileInfo> ListDirectory(string directory)
        {
            List<string> ignored;
            return ListDirectory(directory, out ignored);
        }

        /// <summary>
        /// 列一个目录，分别返回文件与子目录名（子目录用于递归）。
        /// 目录不存在时返回空列表；认证失败则抛异常（那是需要让用户看到的错误）。
        /// </summary>
        private List<RemoteFileInfo> ListDirectory(string directory, out List<string> subDirectories)
        {
            var files = new List<RemoteFileInfo>();
            subDirectories = new List<string>();
            if (string.IsNullOrWhiteSpace(directory)) return files;

            string listing;
            try
            {
                FtpWebRequest req = Create(directory, WebRequestMethods.Ftp.ListDirectoryDetails);
                using (var resp = (FtpWebResponse)req.GetResponse())
                using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    listing = reader.ReadToEnd();
                }
            }
            catch (WebException ex)
            {
                var ftp = ex.Response as FtpWebResponse;
                if (ftp != null && ftp.StatusCode == FtpStatusCode.ActionNotTakenFileUnavailable)
                {
                    // 目录不存在：按空目录处理（与本地「源目录不存在」的判定分开，由调用方看 DirectoryExists）
                    return files;
                }
                throw Translate(ex, "列出目录失败：" + directory);
            }

            string baseDir = directory.Replace('\\', '/').TrimEnd('/');
            foreach (string rawLine in listing.Split('\n'))
            {
                string line = rawLine.TrimEnd('\r');
                if (line.Length == 0) continue;

                bool isDir;
                long size;
                DateTime modified;
                string name;

                if (!FtpListParser.TryParse(line, out isDir, out size, out modified, out name))
                {
                    FileRouter.Core.Logging.LogService.Debug("FTP 目录行无法解析，已跳过：{0}", line);
                    continue;
                }
                if (name == "." || name == "..") continue;

                if (isDir)
                {
                    subDirectories.Add(baseDir + "/" + name);
                    continue;
                }

                files.Add(new RemoteFileInfo
                {
                    FullPath = baseDir + "/" + name,
                    Name = name,
                    Size = size,
                    LastWriteTimeUtc = modified
                });
            }

            return files;
        }

        /// <summary>按文件名通配符筛选（只在客户端匹配，不把 pattern 发给服务器）</summary>
        private static List<RemoteFileInfo> Filter(List<RemoteFileInfo> files, string pattern)
        {
            if (string.IsNullOrWhiteSpace(pattern) || pattern == "*") return files;

            var regex = new Regex("^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            var list = new List<RemoteFileInfo>();
            foreach (RemoteFileInfo f in files)
            {
                if (regex.IsMatch(f.Name)) list.Add(f);
            }
            return list;
        }

        #endregion

        /// <summary>
        /// 把 WebException 转成可读的中文；530（未登录）单独翻成 <see cref="RemoteAuthException"/>，
        /// 好让 <see cref="RemoteFailureGuard"/> 只对「密码错」计数，不把网络抖动也算进去。
        /// </summary>
        private static Exception Translate(WebException ex, string action)
        {
            var ftp = ex.Response as FtpWebResponse;
            if (ftp != null && ftp.StatusCode == FtpStatusCode.NotLoggedIn)
            {
                return new RemoteAuthException("FTP 认证失败：用户名或密码错误", ex);
            }
            return new IOException(Describe(ex, action), ex);
        }

        /// <summary>把 WebException 转成可读的中文（界面与日志都会直接用到）</summary>
        private static string Describe(WebException ex, string action)
        {
            var ftp = ex.Response as FtpWebResponse;

            // 连接失败时 FtpWebRequest 会挂一个 StatusCode=0 的空壳响应：
            // 那种情况没有状态码可讲，直接用异常本身的文字（「无法连接到远程服务器」）。
            if (ftp != null && ftp.StatusCode != FtpStatusCode.Undefined)
            {
                string hint = ftp.StatusCode == FtpStatusCode.NotLoggedIn
                    ? "（用户名或密码错误）"
                    : (ftp.StatusCode == FtpStatusCode.ActionNotTakenFileUnavailable
                        ? "（路径不存在或没有权限）" : string.Empty);
                return string.Format("{0}：{1} {2}{3}", action, (int)ftp.StatusCode, ftp.StatusDescription, hint);
            }
            return string.Format("{0}：{1}", action, ex.Message);
        }

        public void Dispose()
        {
            // FtpWebRequest 每次都独立连接（KeepAlive=false），无需显式关闭
        }
    }

    /// <summary>
    /// 解析 FTP 的 <c>LIST</c> 行（v2.8）。
    /// 支持两种最常见格式：
    ///   UNIX：<c>-rw-r--r-- 1 owner group 12345 Oct 23 19:29 abc.xlsx</c>
    ///   IIS ：<c>10-23-26  07:29PM       &lt;DIR&gt;          abc</c>
    /// 解析不出来就返回 false，由调用方跳过该行（不同服务器差异太大，不硬猜）。
    /// </summary>
    internal static class FtpListParser
    {
        private static readonly Regex UnixPattern = new Regex(
            @"^(?<type>[-dl])[rwxstST-]{9}[.+@]?\s+\d+\s+\S+\s+\S+\s+(?<size>\d+)\s+(?<mon>[A-Za-z]{3})\s+(?<day>\d{1,2})\s+(?<when>\d{4}|\d{1,2}:\d{2})\s+(?<name>.+)$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex IisPattern = new Regex(
            @"^(?<mm>\d{2})-(?<dd>\d{2})-(?<yy>\d{2,4})\s+(?<hh>\d{1,2}):(?<mi>\d{2})\s*(?<ampm>AM|PM)?\s+(?<size><DIR>|\d+)\s+(?<name>.+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static bool TryParse(string line, out bool isDirectory, out long size, out DateTime modified, out string name)
        {
            isDirectory = false;
            size = 0;
            modified = DateTime.MinValue;
            name = null;

            Match m = UnixPattern.Match(line);
            if (m.Success)
            {
                isDirectory = m.Groups["type"].Value == "d";
                long.TryParse(m.Groups["size"].Value, out size);
                modified = ParseUnixTime(m.Groups["mon"].Value, m.Groups["day"].Value, m.Groups["when"].Value);
                name = m.Groups["name"].Value.Trim();
                return name.Length > 0;
            }

            m = IisPattern.Match(line);
            if (m.Success)
            {
                string sizeText = m.Groups["size"].Value;
                isDirectory = string.Equals(sizeText, "<DIR>", StringComparison.OrdinalIgnoreCase);
                if (!isDirectory) long.TryParse(sizeText, out size);
                modified = ParseIisTime(m);
                name = m.Groups["name"].Value.Trim();
                return name.Length > 0;
            }

            return false;
        }

        private static DateTime ParseUnixTime(string mon, string day, string when)
        {
            var months = new[] { "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec" };
            int month = Array.IndexOf(months, mon.ToLowerInvariant()) + 1;
            int d;
            if (month <= 0 || !int.TryParse(day, out d)) return DateTime.MinValue;

            int year;
            int hour = 0, minute = 0;
            if (when.Contains(":"))
            {
                // 只给了时间 → 是当年（若算出来比现在晚，说明是去年的）
                string[] hm = when.Split(':');
                int.TryParse(hm[0], out hour);
                int.TryParse(hm[1], out minute);
                year = DateTime.Now.Year;
                if (month > DateTime.Now.Month) year--;
            }
            else
            {
                if (!int.TryParse(when, out year)) year = DateTime.Now.Year;
            }

            try { return new DateTime(year, month, Math.Min(d, DateTime.DaysInMonth(year, month)), Math.Min(hour, 23), Math.Min(minute, 59), 0); }
            catch { return DateTime.MinValue; }
        }

        private static DateTime ParseIisTime(Match m)
        {
            int mm, dd, yy, hh, mi;
            if (!int.TryParse(m.Groups["mm"].Value, out mm)) return DateTime.MinValue;
            if (!int.TryParse(m.Groups["dd"].Value, out dd)) return DateTime.MinValue;
            if (!int.TryParse(m.Groups["yy"].Value, out yy)) return DateTime.MinValue;
            if (!int.TryParse(m.Groups["hh"].Value, out hh)) return DateTime.MinValue;
            if (!int.TryParse(m.Groups["mi"].Value, out mi)) return DateTime.MinValue;

            if (yy < 100) yy += 2000;

            string ampm = m.Groups["ampm"].Value.ToUpperInvariant();
            if (ampm == "PM" && hh < 12) hh += 12;
            if (ampm == "AM" && hh == 12) hh = 0;

            try { return new DateTime(yy, mm, Math.Min(dd, DateTime.DaysInMonth(yy, mm)), Math.Min(hh, 23), Math.Min(mi, 59), 0); }
            catch { return DateTime.MinValue; }
        }
    }
}
