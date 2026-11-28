using System;
using System.Collections.Generic;
using FileRouter.Models;

namespace FileRouter.Core.Remote
{
    /// <summary>
    /// 远端文件条目（v2.8）。大小与修改时间是**定时扫描判定「有没有变化」的唯一依据**，
    /// 与本地 <c>FileInfo.Length / LastWriteTimeUtc</c> 同口径。
    /// </summary>
    public class RemoteFileInfo
    {
        /// <summary>远端完整路径（协议原样：SMB 用反斜杠，FTP/SFTP 用正斜杠）</summary>
        public string FullPath { get; set; }

        /// <summary>文件名（不含目录）</summary>
        public string Name { get; set; }

        /// <summary>大小（字节）</summary>
        public long Size { get; set; }

        /// <summary>
        /// 修改时间。
        /// ⚠ SMB 是真正的 UTC；FTP/SFTP 协议返回的是**服务器本地时间**（无时区信息），
        /// 这里不做换算 —— 快照只比较「两次采集之间有没有变」，口径一致即可。
        /// </summary>
        public DateTime LastWriteTimeUtc { get; set; }

        public RemoteFileInfo()
        {
            FullPath = string.Empty;
            Name = string.Empty;
            LastWriteTimeUtc = DateTime.MinValue;
        }
    }

    /// <summary>
    /// 远程文件访问的统一接口（v2.8）：SMB / FTP / SFTP 各实现一份。
    ///
    /// 用法固定为「一次操作用一个 using」：
    /// <code>
    /// using (IRemoteProvider p = RemoteProviderFactory.Open(server))
    /// {
    ///     foreach (RemoteFileInfo f in p.ListFiles(dir, "*.xlsx")) { ... }
    /// }
    /// </code>
    /// 连接/身份切换在 <see cref="RemoteProviderFactory.Open"/> 里建立、在 Dispose 里释放，
    /// **不要跨线程复用**（SMB 用的是线程级身份模拟）。
    /// </summary>
    public interface IRemoteProvider : IDisposable
    {
        /// <summary>当前使用的服务器配置</summary>
        RemoteServer Server { get; }

        /// <summary>
        /// 校验连接：能认证、能列目录即视为成功；失败抛异常，
        /// 异常消息会直接显示在【远程服务器 → 校验连接】的提示里，请写成人能看懂的中文。
        /// </summary>
        void Test();

        /// <summary>目录是否存在（不抛异常，权限/认证错误时返回 false）</summary>
        bool DirectoryExists(string directory);

        /// <summary>
        /// 列出目录下的文件（不含子目录）。pattern 为空或 <c>*</c> 表示全部；
        /// 只支持 <c>*</c> 与 <c>?</c>，由实现内部转成协议可用的形式。
        /// </summary>
        List<RemoteFileInfo> ListFiles(string directory, string pattern);

        /// <summary>递归列出（文件夹型规则的源目录用）</summary>
        List<RemoteFileInfo> ListFilesRecursive(string directory, string pattern);

        /// <summary>把远端文件下载到本地路径（覆盖同名文件），用于「先物化到临时目录再走原执行链路」</summary>
        void DownloadFile(string remotePath, string localPath);

        /// <summary>删除远端文件（规则配置了「不保留源文件」时回写）</summary>
        void DeleteFile(string remotePath);
    }
}
