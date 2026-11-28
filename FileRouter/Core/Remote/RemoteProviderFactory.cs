using System;
using FileRouter.Common;
using FileRouter.Models;

namespace FileRouter.Core.Remote
{
    /// <summary>
    /// 远程访问的入口（v2.8）：按类型创建对应实现。
    ///
    /// 上层只认 <see cref="IRemoteProvider"/>，加新协议（WebDAV 之类）只需在这里多一个分支，
    /// 扫描、执行、界面都不用改。
    /// </summary>
    public static class RemoteProviderFactory
    {
        /// <summary>
        /// 打开一个会话（已认证）。用完必须 Dispose —— SMB 的线程级身份模拟就靠它还原。
        /// 认证失败会抛 <see cref="RemoteAuthException"/>，其它网络错误抛 <see cref="System.IO.IOException"/>。
        /// </summary>
        public static IRemoteProvider Open(RemoteServer server)
        {
            if (server == null) throw new ArgumentNullException("server");

            switch (server.ServerType)
            {
                case RemoteServerType.Smb:
                    return new SmbProvider(server);
                case RemoteServerType.Ftp:
                    return new FtpProvider(server);
                case RemoteServerType.Ftps:
                    // v2.8.2：FTPS 走 FluentFTP（显式 / 隐式都支持），与明文 FTP 是两条独立链路
                    return new FtpsProvider(server);
                case RemoteServerType.Sftp:
                    return new SftpProvider(server);
                default:
                    throw new NotSupportedException("不支持的远程服务器类型：" + server.ServerType);
            }
        }

        /// <summary>
        /// 校验连接：成功返回 <c>null</c>，失败返回可直接展示给用户的中文错误。
        /// 成功时会清掉该服务器的「认证失败」计数（用户刚确认过密码是对的）。
        ///
        /// v2.8.1：**成功与失败都写日志**。
        /// 以前这里只把错误扔给界面标签，日志里一个字都没有 —— 现场反馈「连不上，但日志没记录」
        /// 就是这么来的。校验连接是人工动作、频率极低，留痕的成本可以忽略，排查价值很大。
        /// </summary>
        public static string TryTest(RemoteServer server)
        {
            if (server == null) return "服务器配置为空";

            string endpoint = string.Format("{0} {1}", server.ServerTypeText, server.EndpointText);
            try
            {
                using (IRemoteProvider provider = Open(server))
                {
                    provider.Test();
                }
                if (server.Id > 0) RemoteFailureGuard.Reset(server.Id);
                Logging.LogService.Info("远程服务器[{0}] 校验连接成功：{1}", server.Name, endpoint);
                return null;
            }
            catch (RemoteAuthException ex)
            {
                // 密码错不是程序缺陷，用 Warn 不用 Error；但一定要留痕
                Logging.LogService.Warn("远程服务器[{0}] 校验连接失败（认证）：{1} → {2}",
                    server.Name, endpoint, ex.Message);
                return ex.Message;
            }
            catch (Exception ex)
            {
                string message = ex.Message;

                // Provider 层（SFTP）可能已经拼过诊断，别重复
                if (message.IndexOf("【诊断】", StringComparison.Ordinal) < 0)
                {
                    string hint = RemoteEndpointDiagnostics.Probe(server);
                    if (!string.IsNullOrEmpty(hint))
                    {
                        message += Environment.NewLine + Environment.NewLine + "【诊断】" + hint;
                    }
                }

                // 日志保持「一条一行」，多行诊断压成空格（否则日志里一条记录会被拆成好几行）
                string flat = (message ?? string.Empty).Replace("\r\n", " ").Replace('\n', ' ');
                Logging.LogService.Warn("远程服务器[{0}] 校验连接失败：{1} → {2}", server.Name, endpoint, flat);
                Logging.LogService.Debug(ex.ToString());
                return message;
            }
        }
    }
}
