using System;
using System.Collections.Generic;
using System.IO;

namespace FileRouter.Common
{
    /// <summary>
    /// 路径解析：先替换日期通配符，再展开 * / ? 通配符，得到实际存在的路径集合。
    /// </summary>
    public static class PathResolver
    {
        private static readonly char[] Separators = { '\\', '/' };

        /// <summary>仅替换日期通配符，不做通配符展开</summary>
        public static string ResolveText(string pathTemplate, DateTime businessDate)
        {
            if (string.IsNullOrWhiteSpace(pathTemplate)) return string.Empty;
            return DatePlaceholder.Replace(pathTemplate.Trim(), businessDate);
        }

        /// <summary>是否包含 * / ? 通配符</summary>
        public static bool HasWildcard(string pathTemplate)
        {
            if (string.IsNullOrWhiteSpace(pathTemplate)) return false;
            string s = pathTemplate.Trim();
            // 去掉日期占位符（含 [Add]）后再判断，避免 [yyyy-MM-dd] 被误判。
            // 统一走 DatePlaceholder.Strip()，保证「哪些是占位符」只有一处口径。
            s = DatePlaceholder.Strip(s);
            return s.IndexOf('*') >= 0 || s.IndexOf('?') >= 0;
        }

        /// <summary>
        /// 解析文件路径模板，返回匹配到的实际文件绝对路径列表。
        /// 无通配符时返回单元素列表（不校验存在性，由调用方判断）。
        /// </summary>
        public static List<string> ResolveFiles(string pathTemplate, DateTime businessDate)
        {
            string resolved = ResolveText(pathTemplate, businessDate);
            if (string.IsNullOrEmpty(resolved)) return new List<string>();

            if (!HasWildcard(pathTemplate) && !HasWildcard(resolved))
            {
                return new List<string> { Normalize(resolved) };
            }
            return Expand(resolved, true);
        }

        /// <summary>
        /// 解析文件夹路径模板，返回匹配到的实际文件夹绝对路径列表。
        /// </summary>
        public static List<string> ResolveDirectories(string pathTemplate, DateTime businessDate)
        {
            string resolved = ResolveText(pathTemplate, businessDate);
            if (string.IsNullOrEmpty(resolved)) return new List<string>();

            if (!HasWildcard(pathTemplate) && !HasWildcard(resolved))
            {
                return new List<string> { Normalize(resolved) };
            }
            return Expand(resolved, false);
        }

        /// <summary>
        /// 文件/目录路径归一化：去掉结尾分隔符。
        ///
        /// ⚠ **盘符根 / 共享根必须原样保留**（v2.6.3 修正）：`D:\` 削成 `D:` 之后，
        ///   `Directory.Exists("D:")` 仍然为 true，但语义变成「D 盘的当前工作目录」——
        ///   只扫那一个目录而不是整盘；`Path.Combine("D:", "x")` 还会拼出 `D:x`。
        ///   这里与 <see cref="NormalizeDirectory"/> 采用同一口径（那一处早就有护栏，
        ///   本方法此前漏了，导致两个出口不一致）。
        /// </summary>
        private static string Normalize(string path)
        {
            string trimmed = path.TrimEnd(Separators);
            if (trimmed.Length == 0 || trimmed.EndsWith(":")) return path;
            return trimmed;
        }

        /// <summary>
        /// 判断 <paramref name="path"/> 是否就是 <paramref name="dir"/> 本身、或位于其**下级**。
        ///
        /// 用途（v2.6.3）：拦「路由目标填到源目录内部」——文件夹规则是递归枚举的，
        /// 目标落在源目录里会让每轮扫描都把自己上一轮的产出当成新文件，目录树逐轮加深直到撑爆磁盘。
        /// 比较按**整段路径**做（`D:\a\bc` 不会被误判成在 `D:\a\b` 之下），并忽略大小写与首尾分隔符。
        /// </summary>
        public static bool IsSameOrUnder(string path, string dir)
        {
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(dir)) return false;

            string p = NormalizeDirectory(path);
            string d = NormalizeDirectory(dir);
            if (string.IsNullOrEmpty(p) || string.IsNullOrEmpty(d)) return false;

            if (string.Equals(p, d, StringComparison.OrdinalIgnoreCase)) return true;
            string prefix = d.TrimEnd(Separators) + Path.DirectorySeparatorChar;
            return p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 目录路径归一化（v2.5.2）：去掉结尾分隔符、并把正斜杠统一成反斜杠，
        /// 但**盘符根 / 共享根必须保留**（`C:\` 不能变成 `C:` —— 冒号是卷分隔符，
        /// 会被 Windows 当成「C 盘当前目录」，正是 <see cref="Expand"/> 里踩过的那个坑）。
        ///
        /// 用途：**监听器去重是按字符串做的**（`TaskRuntime` 先把规则按监听目录归并、
        /// 每个目录只建一个 FileSystemWatcher）。若同一目录被写成 `…\recv` 与 `…\recv\`
        /// 两种形式，就会被当成两个目录、白建两个监听器（生产环境某任务的 7 个 vs 实际 5 个）。
        /// 统一走本方法后，用户怎么写都只算一个。
        /// </summary>
        public static string NormalizeDirectory(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return dir;
            string s = dir.Trim();
            // Windows 下 "Z:/a/b" 与 "Z:\a\b" 是同一个目录，但作为字符串键是两个 → 统一成反斜杠
            if (s.IndexOf('/') >= 0) s = s.Replace('/', '\\');

            string trimmed = s.TrimEnd(Separators);
            if (trimmed.Length == 0 || trimmed.EndsWith(":")) return dir;   // 盘符根（"C:\"）原样保留
            return trimmed;
        }

        /// <summary>
        /// 逐级展开通配符路径。
        /// </summary>
        private static List<string> Expand(string path, bool wantFiles)
        {
            var results = new List<string>();
            path = path.Trim();

            string root = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root))
            {
                // 相对路径，按运行目录处理
                root = AppPaths.BaseDir;
                path = Path.Combine(root, path);
                root = Path.GetPathRoot(path);
            }

            string remainder = path.Substring(root.Length);
            string[] segments = remainder.Split(Separators, StringSplitOptions.RemoveEmptyEntries);

            // ⚠ 盘符根必须保留末尾分隔符：Path.Combine("C:\\", "Users") → "C:\Users"，
            //   而 Path.Combine("C:", "Users") → "C:Users"（冒号是卷分隔符，Path.Combine 不会补 '\'），
            //   后者会被 Windows 当成「C 盘当前目录下的 Users」，展开时永远匹配不到任何文件。
            //   这里曾经写成 root.TrimEnd(Separators)，等于让所有绝对路径的 * 展开全部失效。
            string rootBase = root.TrimEnd(Separators);
            if (rootBase.Length == 0 || rootBase.EndsWith(":")) rootBase = root;
            var current = new List<string> { rootBase };

            for (int i = 0; i < segments.Length; i++)
            {
                string seg = segments[i];
                bool isLast = (i == segments.Length - 1);
                var next = new List<string>();

                foreach (string cur in current)
                {
                    string dir = string.IsNullOrEmpty(cur) ? root : cur;
                    try
                    {
                        if (!Directory.Exists(dir)) continue;

                        if (!GlobMatcher.HasWildcard(seg))
                        {
                            next.Add(Path.Combine(dir, seg));
                            continue;
                        }

                        if (isLast && wantFiles)
                        {
                            foreach (string f in Directory.GetFiles(dir, seg))
                            {
                                next.Add(f);
                            }
                            // 兼容“目录也能匹配”的场景
                            foreach (string d in Directory.GetDirectories(dir, seg))
                            {
                                next.Add(d);
                            }
                        }
                        else
                        {
                            foreach (string d in Directory.GetDirectories(dir, seg))
                            {
                                next.Add(d);
                            }
                        }
                    }
                    catch (Exception)
                    {
                        // 无权限等异常直接跳过该分支
                    }
                }

                current = next;
                if (current.Count == 0) break;
            }

            foreach (string p in current)
            {
                results.Add(Normalize(p));
            }
            return results;
        }

        /// <summary>获取相对路径（.NET Framework 无 Path.GetRelativePath）</summary>
        public static string GetRelativePath(string baseDir, string fullPath)
        {
            if (string.IsNullOrEmpty(baseDir)) return fullPath;
            string b = baseDir.TrimEnd(Separators) + Path.DirectorySeparatorChar;
            if (fullPath.StartsWith(b, StringComparison.OrdinalIgnoreCase))
            {
                return fullPath.Substring(b.Length);
            }
            return Path.GetFileName(fullPath);
        }
    }
}
