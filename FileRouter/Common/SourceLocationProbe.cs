using System;
using System.IO;

namespace FileRouter.Common
{
    /// <summary>
    /// 判定「源路径此刻是**真的没有**，还是**根本连不上**」（v2.9.17）。
    ///
    /// 背景：生产环境把远端共享映射成盘符（`Z:\…\recv`）用本地规则跑，服务器密码到期之后
    /// `File.Exists` 只是返回 false，日志里就成了「源文件不存在：Z:\…」——
    /// 运维看到这句会去核对上游有没有发文件，而真正的原因是登录不上去。
    /// 同理，远程服务器规则在认证失败时也可能一路退化成本地「文件不存在」。
    ///
    /// 判据只做**一次极轻量的探测**（不问文件、只问根）：
    ///   · 盘符路径 → <see cref="DriveInfo.IsReady"/> 为假即「不可用」；根目录不存在也算不可用；
    ///   · UNC 路径 → 共享根 `\\server\share` 不存在即「不可访问」。
    /// 根都摸不到的时候，说「文件不存在」是不成立的 —— 压根没走通。
    ///
    /// ⚠ 判不出来（路径非法、探测本身抛异常）一律返回 null（＝按「可达」处理）：
    ///    宁可少报一句「连接失败」，也不能把真正的「源文件不存在」误报成连接问题。
    /// </summary>
    public static class SourceLocationProbe
    {
        /// <summary>
        /// 位置不可达时返回一句可直接拼进日志的中文原因；可达（或判不出来）返回 <c>null</c>。
        /// </summary>
        public static string DescribeUnreachable(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;

            try
            {
                string root = Path.GetPathRoot(path.Trim());
                if (string.IsNullOrEmpty(root)) return null;

                // 盘符路径：D:\ src\a.dat
                if (root.Length >= 2 && root[1] == ':')
                {
                    string letter = root.Substring(0, 2);

                    DriveInfo drive = new DriveInfo(letter);
                    if (!drive.IsReady)
                    {
                        return string.Format("驱动器 {0} 当前不可用，可能是网络盘未连接、登录凭据已失效或被移除", letter);
                    }

                    // 盘可用但根都列不出来（极少见，通常是权限或重定向问题）
                    if (!Directory.Exists(root))
                    {
                        return string.Format("路径根不可访问：{0}", root);
                    }

                    return null;
                }

                // UNC 路径：\\server\share\dir\a.dat
                if (root.StartsWith(@"\\", StringComparison.Ordinal))
                {
                    if (!Directory.Exists(root))
                    {
                        return string.Format("共享 {0} 当前无法访问，可能是服务器不可达、共享名不对或登录凭据已失效",
                            root.TrimEnd('\\'));
                    }

                    return null;
                }

                return null;
            }
            catch
            {
                // 探测本身出错（路径非法 / 卷被拔掉）→ 不下结论，让调用方按原来的「不存在」口径说
                return null;
            }
        }
    }
}
