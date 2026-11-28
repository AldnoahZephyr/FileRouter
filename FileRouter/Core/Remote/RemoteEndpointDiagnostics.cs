using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Text;
using FileRouter.Common;
using FileRouter.Models;

namespace FileRouter.Core.Remote
{
    /// <summary>
    /// 连接失败后的「这个端口上到底是什么服务」探测（v2.8.1）。
    ///
    /// 起因：生产上有一台「SFTP」怎么都连不上，前台只弹一句
    /// <c>The server response contains a null character at position 0x00000004</c>。
    /// 这句是 SSH.NET 读服务端 banner 时发现非文本字节扔出来的 —— 它不会告诉你
    /// 那串字节其实是 <c>15 03 03 00 02 02 28</c>，也就是一条 **TLS 告警**：
    /// 那个端口上跑的是 HTTPS / FTPS，服务器把 SSH 的握手包当成非法 HTTP 请求直接拒了。
    ///
    /// 与其让用户去猜，不如在失败时**再开一个裸 TCP 连接把 banner 读回来**，
    /// 按首字节判断端口上真实的服务类型，只说「和配置的类型不一致」的情况
    /// （一致就返回 null，绝不干扰原有的错误信息）。
    ///
    /// 成本控制：同一 <c>主机:端口</c> 的结论缓存 10 分钟，避免定时任务每轮都探测。
    /// 端口里换了服务也能在 10 分钟内自愈（缓存 key 含端口，改端口立刻重新探测）。
    /// </summary>
    public static class RemoteEndpointDiagnostics
    {
        private const int ConnectTimeoutMs = 3000;
        /// <summary>先静听：SSH / FTP 的服务端是主动发 banner 的，多半这一步就能拿到</summary>
        private const int FirstReadTimeoutMs = 800;
        /// <summary>再逼一句：TLS 服务端要等客户端开口才回应</summary>
        private const int SecondReadTimeoutMs = 1800;
        private const int MaxReadBytes = 96;
        private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(10);

        private static readonly object _sync = new object();
        private static readonly Dictionary<string, CacheEntry> _cache =
            new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);

        private sealed class CacheEntry
        {
            public string Text;
            public DateTime ExpireUtc;
        }

        /// <summary>
        /// 给出「端口上的服务与配置的类型对不上」的说明；对得上或判断不出时返回 <c>null</c>。
        /// 返回值是可直接拼进错误提示与日志的中文，首字符不是换行。
        /// </summary>
        public static string Probe(RemoteServer server)
        {
            if (server == null) return null;

            string host = (server.Host ?? string.Empty).Trim().TrimStart('\\', '/');
            if (host.Length == 0) return null;

            int port = server.EffectivePort;
            if (port <= 0 || port > 65535) return null;

            string key = CacheKey(host, port, server.ServerType, server.FtpsMode);
            lock (_sync)
            {
                CacheEntry hit;
                if (_cache.TryGetValue(key, out hit) && hit.ExpireUtc > DateTime.UtcNow) return hit.Text;
            }

            string text;
            try { text = ProbeCore(host, port, server.ServerType, server.FtpsMode); }
            catch { text = null; }        // 探测本身绝不能再抛异常，否则会盖掉真正的错因

            lock (_sync) _cache[key] = new CacheEntry { Text = text, ExpireUtc = DateTime.UtcNow + CacheTtl };
            return text;
        }

        /// <summary>
        /// 缓存键。**必须带上期望的类型与 FTPS 加密方式**：同一个端口，配成 FTP 和配成 SFTP 时
        /// 「该不该插话」「插什么话」是相反的（220 banner 对 FTP 是正常的，对 SFTP 就是走错门）；
        /// FTPS 的显式与隐式更是恰好相反 —— 显式该看到 220、隐式该看到 TLS 记录。
        ///
        /// v2.8.2 补上模式这一维：早期只用了 host:port，v2.8.1 补了类型，但「显式/隐式」
        /// 共用同一个键，先探显式再改成隐式会直接命中「请改成隐式」的结论（E2E W10 抓出来的）。
        /// </summary>
        private static string CacheKey(string host, int port, RemoteServerType type, FtpsEncryptionMode mode)
        {
            return host + ":" + port.ToString() + "|" + ((int)type).ToString() + "|" + ((int)mode).ToString();
        }

        /// <summary>成功连接后清掉缓存（用户改完配置重试，不该被旧结论挡住）</summary>
        public static void Forget(RemoteServer server)
        {
            if (server == null) return;
            string host = (server.Host ?? string.Empty).Trim().TrimStart('\\', '/');
            int port = server.EffectivePort;
            if (host.Length == 0 || port <= 0) return;

            string prefix = host + ":" + port.ToString() + "|";
            lock (_sync)
            {
                var dead = new List<string>();
                foreach (string k in _cache.Keys)
                {
                    if (k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) dead.Add(k);
                }
                foreach (string k in dead) _cache.Remove(k);
            }
        }

        private static string ProbeCore(string host, int port, RemoteServerType expected, FtpsEncryptionMode ftpsMode)
        {
            byte[] buf;
            int n;
            bool connected;
            TryReadBanner(host, port, expected, out buf, out n, out connected);

            string endpoint = host + ":" + port.ToString();

            if (!connected)
            {
                // 连都连不上：对三种类型都是同一个原因，值得说一句（比「超时」清楚）
                return string.Format(
                    "端口 {0} 根本连不上：可能被防火墙 / 安全组挡住了，或者服务没在监听这个端口。", endpoint);
            }

            if (n <= 0)
            {
                // 连上了但对方不主动说话。SMB 就是这样（客户端先发协商包），不当作异常。
                if (expected == RemoteServerType.Smb) return null;
                // 隐式 FTPS 也是「连接后等客户端先发 ClientHello」，本来就不说话
                if (expected == RemoteServerType.Ftps && ftpsMode == FtpsEncryptionMode.Implicit) return null;

                // 其余三种（明文 FTP / 显式 FTPS / SFTP）的服务器**一连接就发 banner**，
                // 沉默本身就说明「不是它」。现场那台隐式 FTPS 收到明文命令会直接断开，
                // 读回来的字节数就是 0 —— 没有这一条，用户只会看到 FtpWebRequest 的「校验失败：0」。
                if (expected == RemoteServerType.Sftp)
                {
                    return "端口 " + endpoint + " 连上了，但没有发来 SSH 的握手标识（SSH-2.0-…）。" +
                           "SSH 服务器一连接就会发它，所以这个端口多半不是 SFTP。" +
                           "如果对方提供的是 FTPS，请把类型改成 FTPS 并选择「显式」或「隐式」。";
                }
                // 已经是 FTPS 类型了，就只说加密方式；还是 FTP 类型才提「改类型」
                string tail = expected == RemoteServerType.Ftps
                    ? "请把加密方式改成「隐式」。"
                    : "如果对方提供的是 FTPS，请把类型改成 FTPS 并把加密方式选为「隐式」。";

                return "端口 " + endpoint + " 连上了，但没有发来明文的 FTP 欢迎语（220）。" +
                       "FTP 服务器一连接就会发 220，所以它多半不是明文 FTP —— " +
                       "可能是隐式加密的 FTPS（一连接就 TLS），也可能是别的服务。" + tail;
            }

            byte b0 = buf[0];

            // ---- TLS 记录：0x14 ChangeCipherSpec / 0x15 Alert / 0x16 Handshake / 0x17 ApplicationData
            // 服务端在收到 SSH 握手包后回一条 TLS 告警，是本项目现场碰到过的真实情形。
            if (b0 == 0x14 || b0 == 0x15 || b0 == 0x16 || b0 == 0x17)
            {
                string hex = HexHead(buf, n, 8);

                // v2.8.2：配的就是「隐式 FTPS」时，一连接就是 TLS —— 这恰恰说明端口没配错，不插话
                if (expected == RemoteServerType.Ftps && ftpsMode == FtpsEncryptionMode.Implicit) return null;

                // 配成「显式 FTPS」却一上来就收到 TLS 记录：端口根本不给明文 220，是隐式加密端口
                if (expected == RemoteServerType.Ftps)
                {
                    return "端口 " + endpoint + " 一连接就是 TLS（返回的不是明文欢迎语，而是 TLS 记录：" + hex + "）。" +
                           "这说明它是「隐式 FTPS」，请把加密方式改成「隐式」；" + Environment.NewLine +
                           "如果对方其实是 HTTPS（网页服务），那这个地址不是文件服务。";
                }

                string guess = expected == RemoteServerType.Sftp
                    ? "这个端口上跑的不是 SSH / SFTP，而是 TLS 加密服务（HTTPS 或 FTPS）。" +
                      "服务器把 SSH 的握手包当成非法请求直接拒了，回了一条 TLS 告警：" + hex + "。" + Environment.NewLine +
                      "请核对：① SFTP 的端口通常是 22；② 如果对方提供的是 FTPS（FTP over TLS），" +
                      "请把类型改成 FTPS，并按其说明选择「显式」或「隐式」（v2.8.2 起已支持）。"
                    : "这个端口上是 TLS 加密服务（HTTPS / FTPS），与本机配置的协议对不上，返回的是 TLS 记录：" + hex + "。" +
                      "如果对方提供的是 FTPS（FTP over TLS），请把类型改成 FTPS，并按其说明选择「显式」或「隐式」；" +
                      "如果对方是 HTTPS / 网页服务，那这个地址不是文件服务。";
                return guess;
            }

            string head = Printable(buf, n);

            // ---- SSH banner：说明端口没填错，失败原因在别处
            if (head.StartsWith("SSH-", StringComparison.Ordinal))
            {
                if (expected == RemoteServerType.Sftp) return null;      // 一致，不多嘴
                return string.Format(
                    "端口 {0} 上跑的是 SSH / SFTP 服务（banner：{1}），不是 {2}。可能端口或类型填错了。",
                    endpoint, Shorten(head), EnumText.RemoteServerTypeText(expected));
            }

            // ---- FTP 欢迎语：220 开头
            // v2.8.2：显式 FTPS 也是先回 220 再 AUTH TLS，对 FTPS（显式）同样算「没配错」
            if (head.StartsWith("220", StringComparison.Ordinal))
            {
                if (expected == RemoteServerType.Ftp) return null;
                if (expected == RemoteServerType.Ftps && ftpsMode == FtpsEncryptionMode.Explicit) return null;

                // 配成「隐式 FTPS」却收到了明文 220：这个端口根本不是「一连接就 TLS」
                if (expected == RemoteServerType.Ftps)
                {
                    return "端口 " + endpoint + " 回的是明文欢迎语（banner：" + Shorten(head) + "），" +
                           "说明它不是隐式加密端口。请把加密方式改成「显式」；如果对方压根没加密，类型请改成 FTP。";
                }

                return string.Format(
                    "端口 {0} 上跑的是 FTP 服务（banner：{1}），不是 {2}。请把类型改成 FTP，或确认 {2} 该用哪个端口。",
                    endpoint, Shorten(head), EnumText.RemoteServerTypeText(expected));
            }

            // ---- HTTP 响应
            if (head.StartsWith("HTTP/", StringComparison.OrdinalIgnoreCase))
            {
                return string.Format(
                    "端口 {0} 上跑的是 HTTP 服务（banner：{1}），不是 {2}。",
                    endpoint, Shorten(head), EnumText.RemoteServerTypeText(expected));
            }

            // ---- 其它可打印文本：原样给一行，方便用户拿去问运维
            if (head.Length >= 3 && IsMostlyPrintable(buf, n))
            {
                return string.Format(
                    "端口 {0} 返回了这段内容，与本机配置的 {1} 对不上：{2}",
                    endpoint, EnumText.RemoteServerTypeText(expected), Shorten(head));
            }

            // ---- 一堆二进制、又不像 TLS：只能把开头字节给出来
            return string.Format(
                "端口 {0} 返回的不是 {1} 协议的数据，开头字节：{2}。",
                endpoint, EnumText.RemoteServerTypeText(expected), HexHead(buf, n, 12));
        }

        /// <summary>
        /// 读服务端响应。<paramref name="connected"/> 区分「没连上」与「连上但没数据」——
        /// 这两者对用户的含义完全不同。
        ///
        /// 分两步，是因为不同协议谁先开口不一样：
        ///   · SSH / FTP 的服务端**一连接就发 banner** —— 静听即可；
        ///   · HTTPS / FTPS 要等客户端先发 ClientHello，光连着不说话它就一直憋着。
        ///     所以静听落空后要**发一个像模像样的协议头**把它逼出响应：
        ///     拿 SSH 的 banner 去敲 HTTPS 端口，服务器会把它当非法 HTTP 请求，
        ///     回一条 TLS 告警 —— 这正是现场那台服务器干的事。
        /// </summary>
        private static void TryReadBanner(string host, int port, RemoteServerType expected,
                                          out byte[] buffer, out int count, out bool connected)
        {
            buffer = new byte[MaxReadBytes];
            count = 0;
            connected = false;

            using (var client = new TcpClient())
            {
                try
                {
                    IAsyncResult ar = client.BeginConnect(host, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(ConnectTimeoutMs)) return;
                    client.EndConnect(ar);
                    connected = true;
                }
                catch
                {
                    connected = false;
                    return;
                }

                NetworkStream ns;
                try { ns = client.GetStream(); }
                catch { return; }

                // 第一步：静听 800ms。**读超时必须单独兜住** —— 早期写成一个大 try 包住两步，
                // 结果超时异常直接跳出整个方法，探测包根本没发出去，HTTPS 端口永远拿不到证据。
                try
                {
                    client.ReceiveTimeout = FirstReadTimeoutMs;
                    count = ns.Read(buffer, 0, buffer.Length);
                }
                catch { count = 0; }

                if (count > 0) return;

                // 第二步：对方没主动说话 → 发一个探测包把它逼出响应
                byte[] probe = BuildProbe(expected);
                if (probe == null) return;
                try
                {
                    ns.Write(probe, 0, probe.Length);
                    ns.Flush();
                }
                catch { return; }

                try
                {
                    client.ReceiveTimeout = SecondReadTimeoutMs;
                    count = ns.Read(buffer, 0, buffer.Length);
                }
                catch { count = 0; }
            }
        }

        /// <summary>按配置的类型造一个「最小可识别的协议起始包」，只用于逼对方回应，不参与认证</summary>
        private static byte[] BuildProbe(RemoteServerType expected)
        {
            switch (expected)
            {
                case RemoteServerType.Sftp:
                    // SSH 客户端 banner（RFC 4253 §4.2），SSL/TLS 端口收到会当成非法 HTTP 请求
                    return Encoding.ASCII.GetBytes("SSH-2.0-FileRouter_Probe\r\n");
                case RemoteServerType.Ftp:
                case RemoteServerType.Ftps:
                    // 明文 FTP 与显式 FTPS 都会先回 220；隐式 FTPS 收到这串明文会回一条 TLS 告警，
                    // 那也正好证明「端口确实是 TLS 服务」，与配置一致（见 ProbeCore 里对 Ftps 的放行）。
                    return Encoding.ASCII.GetBytes("USER anonymous\r\n");
                default:
                    return null;    // SMB 的服务端只在收到协商包后才回，发了也没用
            }
        }

        private static string HexHead(byte[] buf, int n, int max)
        {
            var sb = new StringBuilder();
            int take = Math.Min(n, Math.Min(max, buf.Length));
            for (int i = 0; i < take; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(buf[i].ToString("X2"));
            }
            return sb.ToString();
        }

        private static string Printable(byte[] buf, int n)
        {
            var sb = new StringBuilder();
            int take = Math.Min(n, buf.Length);
            for (int i = 0; i < take; i++)
            {
                byte b = buf[i];
                if (b == 0) break;                        // 遇到 null 就截断，和 SSH.NET 的判据一致
                if (b == (byte)'\r' || b == (byte)'\n') break;
                sb.Append(b >= 0x20 && b < 0x7F ? (char)b : '?');
            }
            return sb.ToString();
        }

        private static bool IsMostlyPrintable(byte[] buf, int n)
        {
            int take = Math.Min(n, buf.Length);
            if (take <= 0) return false;
            int ok = 0;
            for (int i = 0; i < take; i++)
            {
                byte b = buf[i];
                if ((b >= 0x20 && b < 0x7F) || b == (byte)'\r' || b == (byte)'\n' || b == (byte)'\t') ok++;
            }
            return ok * 10 >= take * 9;     // 九成以上是可打印字符才当成文本
        }

        private static string Shorten(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            text = text.Trim();
            return text.Length <= 60 ? text : text.Substring(0, 60) + "…";
        }
    }
}
