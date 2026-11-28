using System;
using FileRouter.Common;

namespace FileRouter.Models
{
    /// <summary>
    /// 远程服务器配置（v2.8）：SMB / FTP / SFTP 的地址与凭据。
    ///
    /// 规则的「源位置 = 远程」时，源文件从这里的服务器读取：
    ///   · SMB  —— <see cref="RootPath"/> 填**共享名**（可带子目录，如 <c>share\data</c>），
    ///             完整路径 = <c>\\Host\RootPath\相对路径</c>；
    ///   · FTP / SFTP —— <see cref="RootPath"/> 填**起始目录**（可空 = 登录后的默认目录），
    ///             完整路径 = <c>RootPath/相对路径</c>（统一用正斜杠）。
    /// 规则里只填「相对于根路径」的那一段，换共享/换起始目录时不用改每条规则。
    /// </summary>
    public class RemoteServer
    {
        public long Id { get; set; }

        /// <summary>名称，必填且唯一（界面上就是靠它区分服务器）</summary>
        public string Name { get; set; }

        public RemoteServerType ServerType { get; set; }

        /// <summary>
        /// FTPS 加密方式（v2.8.2）：显式 / 隐式。**只对 <see cref="RemoteServerType.Ftps"/> 有意义**，
        /// 其它类型一律按 Explicit 存（读写都保留原值，切换类型再切回来不至于丢配置）。
        /// </summary>
        public FtpsEncryptionMode FtpsMode { get; set; }

        /// <summary>主机名或 IP，必填</summary>
        public string Host { get; set; }

        /// <summary>端口；&lt;= 0 表示按类型取默认值（445 / 21 / 22 / FTPS 显式 21、隐式 990）</summary>
        public int Port { get; set; }

        /// <summary>根路径：SMB = 共享名（可带子目录）；FTP / SFTP = 起始目录（可空）</summary>
        public string RootPath { get; set; }

        /// <summary>账户，必填</summary>
        public string Account { get; set; }

        /// <summary>
        /// 密码**明文**，只在内存里存在：
        /// 写入数据库时由 <see cref="Data.RemoteServerRepository"/> 加密，
        /// 读出时解密。**不要再把它写进日志**。
        /// </summary>
        public string Password { get; set; }

        /// <summary>备注（可空，不参与任何逻辑）</summary>
        public string Remark { get; set; }

        public DateTime CreateTime { get; set; }
        public DateTime UpdateTime { get; set; }

        public RemoteServer()
        {
            Name = string.Empty;
            ServerType = RemoteServerType.Smb;
            FtpsMode = FtpsEncryptionMode.Explicit;
            Host = string.Empty;
            Port = 0;
            RootPath = string.Empty;
            Account = string.Empty;
            Password = string.Empty;
            Remark = string.Empty;
            CreateTime = DateTime.Now;
            UpdateTime = DateTime.Now;
        }

        /// <summary>该类型（含 FTPS 加密方式）的默认端口：SMB 445 / FTP 21 / SFTP 22 / FTPS 显式 21、隐式 990</summary>
        public int DefaultPort
        {
            get { return EnumText.DefaultPort(ServerType, FtpsMode); }
        }

        /// <summary>实际使用的端口（未配置时按类型取默认值）</summary>
        public int EffectivePort
        {
            get { return Port > 0 ? Port : DefaultPort; }
        }

        /// <summary>
        /// 类型文案。FTPS 会带上加密方式（<c>FTPS（隐式）</c>）——
        /// 列表和日志里只写「FTPS」的话，同一台机器的两种模式就分不出来了。
        /// </summary>
        public string ServerTypeText
        {
            get
            {
                if (ServerType != RemoteServerType.Ftps) return EnumText.RemoteServerTypeText(ServerType);
                return string.Format("FTPS（{0}）", EnumText.FtpsEncryptionModeShortText(FtpsMode));
            }
        }

        /// <summary>地址 + 端口，如 <c>192.168.1.10:445</c></summary>
        public string EndpointText
        {
            get { return string.Format("{0}:{1}", Host, EffectivePort); }
        }

        /// <summary>列表里显示的完整标识：名称（类型 地址）</summary>
        public string DisplayText
        {
            get { return string.Format("{0}（{1} {2}）", Name, ServerTypeText, EndpointText); }
        }

        /// <summary>根路径在界面上的提示文案（按类型不同）</summary>
        public string RootPathHint
        {
            get
            {
                return ServerType == RemoteServerType.Smb
                    ? "共享名（如 share，可带子目录 share\\data）"
                    : "起始目录（可空，如 /data；留空表示登录后的默认目录）";
            }
        }

        /// <summary>
        /// 把「规则的远程相对路径」拼成协议上的完整路径。
        /// 相对路径允许以分隔符开头，会被自动裁掉，避免拼出 <c>\\host\share\\sub</c> 这种双分隔符。
        /// </summary>
        public string BuildFullPath(string relativePath)
        {
            string rel = (relativePath ?? string.Empty).Trim();
            string root = (RootPath ?? string.Empty).Trim();

            if (ServerType == RemoteServerType.Smb)
            {
                rel = rel.Replace('/', '\\').Trim('\\');
                root = root.Replace('/', '\\').Trim('\\');
                string basePath = "\\\\" + (Host ?? string.Empty).Trim();
                if (root.Length > 0) basePath += "\\" + root;
                return rel.Length == 0 ? basePath : basePath + "\\" + rel;
            }

            rel = rel.Replace('\\', '/').Trim('/');
            root = root.Replace('\\', '/').Trim('/');
            string baseDir = root.Length == 0 ? string.Empty : "/" + root;
            if (rel.Length == 0) return baseDir.Length == 0 ? "/" : baseDir;
            return baseDir + "/" + rel;
        }

        /// <summary>复制一份（界面编辑用，避免直接改到原始对象）</summary>
        public RemoteServer Clone()
        {
            return new RemoteServer
            {
                Id = Id,
                Name = Name,
                ServerType = ServerType,
                FtpsMode = FtpsMode,
                Host = Host,
                Port = Port,
                RootPath = RootPath,
                Account = Account,
                Password = Password,
                Remark = Remark,
                CreateTime = CreateTime,
                UpdateTime = UpdateTime
            };
        }
    }
}
