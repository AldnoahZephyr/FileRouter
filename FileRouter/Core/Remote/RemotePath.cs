using System;
using FileRouter.Common;

namespace FileRouter.Core.Remote
{
    /// <summary>
    /// 远程路径的拆分与拼接工具（v2.8）。
    ///
    /// 本地路径用 <see cref="System.IO.Path"/> 与 FileUtil，远程路径**不能用它们**：
    ///   · <c>Path.GetDirectoryName("/data/a.txt")</c> 在 Windows 上返回 <c>\data</c>（反斜杠），
    ///     拼回 FTP 地址就错了；
    ///   · <c>Path.GetFullPath("\\\\host\\share\\a")</c> 会按本地路径处理。
    /// 所以统一走这里：同时认 <c>\</c> 与 <c>/</c>，不改变原路径的分隔符风格。
    /// </summary>
    public static class RemotePath
    {
        /// <summary>
        /// 把「远端完整路径」拆成「目录 + 文件名模式」。
        ///   · 以分隔符结尾 → 视作目录，目录 = 去掉尾分隔符，模式 = <c>*</c>；
        ///   · 否则按**最后一个分隔符**拆：目录 = 前半段，模式 = 最后一段（有没有通配符都一样）。
        /// 调用方若不确定传进来的是文件还是目录，先用 <see cref="IRemoteProvider.DirectoryExists"/> 判一下。
        /// </summary>
        public static void Split(string fullPath, out string directory, out string pattern)
        {
            directory = string.Empty;
            pattern = "*";

            string path = (fullPath ?? string.Empty).Trim();
            if (path.Length == 0) return;

            if (path.EndsWith("\\") || path.EndsWith("/"))
            {
                directory = path.TrimEnd('\\', '/');
                if (directory.Length == 0) directory = path.Substring(0, 1); // 根目录 "/" 或 "\"
                return;
            }

            int idx = path.LastIndexOfAny(new[] { '\\', '/' });
            if (idx < 0)
            {
                pattern = path;
                return;
            }

            directory = path.Substring(0, idx);
            pattern = path.Substring(idx + 1);
            if (directory.Length == 0) directory = "/";
        }

        /// <summary>取父目录</summary>
        public static string GetDirectoryName(string path)
        {
            string dir, pattern;
            Split(path, out dir, out pattern);
            return dir;
        }

        /// <summary>取文件名（最后一段）</summary>
        public static string GetFileName(string path)
        {
            string p = (path ?? string.Empty).TrimEnd('\\', '/');
            int idx = p.LastIndexOfAny(new[] { '\\', '/' });
            return idx < 0 ? p : p.Substring(idx + 1);
        }

        /// <summary>是否含通配符</summary>
        public static bool HasWildcard(string path)
        {
            return !string.IsNullOrEmpty(path) && (path.IndexOf('*') >= 0 || path.IndexOf('?') >= 0);
        }

        /// <summary>把远程路径里的分隔符统一成该协议的写法（SMB 用 \，其它用 /）</summary>
        public static string NormalizeFor(RemoteServerType type, string path)
        {
            if (string.IsNullOrEmpty(path)) return string.Empty;
            return type == RemoteServerType.Smb
                ? path.Replace('/', '\\')
                : path.Replace('\\', '/');
        }
    }
}
