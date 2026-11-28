using System;
using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;

namespace FileRouter.Common
{
    /// <summary>
    /// 「路径模式」匹配工具（v2.5.3）。
    ///
    /// 与 <see cref="GlobMatcher"/> 的关键区别：<c>*</c> 只在**一个路径段内**匹配、**不跨分隔符** ——
    /// 这与 <see cref="PathResolver"/> 逐段展开（对每一段调用 `Directory.GetFiles(dir, 段)`）的口径一致。
    /// 否则把日期占位符换成 `*` 之后，`Z:\in\[yyyyMMdd]` 会退化成「`Z:\in\` 下的任意层级」，
    /// 连 `Z:\in\a.csv` 这种顶层文件都会被算成命中。
    ///
    /// 用途：判断「一个文件系统事件路径该不该触发某条规则」
    /// （见 <c>TaskRuntime.RulePathMatcher</c>）。匹配一律忽略大小写。
    /// </summary>
    public static class PathPatternMatcher
    {
        private static readonly ConcurrentDictionary<string, Regex> SegCache =
            new ConcurrentDictionary<string, Regex>(StringComparer.Ordinal);

        /// <summary>按分隔符切段（统一成反斜杠；忽略空段，兼容盘符根 `C:\` 与共享根 `\\srv\share`）</summary>
        public static string[] Split(string path)
        {
            if (string.IsNullOrEmpty(path)) return new string[0];
            return path.Replace('/', '\\').Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
        }

        /// <summary>单个路径段的通配匹配（段内不含分隔符，所以 `*` → `.*` 是安全的）</summary>
        public static bool SegmentMatch(string segment, string pattern)
        {
            if (string.IsNullOrEmpty(pattern)) return string.IsNullOrEmpty(segment);
            Regex re = SegCache.GetOrAdd(pattern, delegate (string p)
            {
                var sb = new StringBuilder("^");
                foreach (char c in p)
                {
                    if (c == '*') sb.Append(".*");
                    else if (c == '?') sb.Append('.');
                    else sb.Append(Regex.Escape(c.ToString()));
                }
                sb.Append("$");
                return new Regex(sb.ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            });
            return re.IsMatch(segment ?? string.Empty);
        }

        /// <summary>
        /// 路径是否**完全**匹配模式（段数必须相同）—— 文件型规则用。
        /// 例如模式 <c>Z:\in\a_*.csv</c> 只认 <c>Z:\in\a_1.csv</c>，不认 <c>Z:\in\sub\a_1.csv</c>。
        /// </summary>
        public static bool IsMatch(string path, string pattern)
        {
            if (string.IsNullOrEmpty(pattern)) return false;
            string[] p = Split(path);
            string[] q = Split(pattern);
            if (p.Length != q.Length) return false;
            for (int i = 0; i < p.Length; i++)
            {
                if (!SegmentMatch(p[i], q[i])) return false;
            }
            return true;
        }

        /// <summary>
        /// 路径是否**等于**模式、或落在模式**之下**（段数 ≥ 模式段数）—— 文件夹型规则用。
        /// 例如模式 <c>Z:\in\recv</c> 认 <c>Z:\in\recv</c>（目录本身）与 <c>Z:\in\recv\a\b.txt</c>，
        /// 但不认 <c>Z:\in\recv2\x.txt</c>（前缀段不一致）。
        ///
        /// <paramref name="requireBelow"/> = true 时**不允许**与模式同层（段数必须更多）：
        /// 用于「模式的最后一段本身就是纯通配符」的情形（典型是 `[yyyyMMdd]` 被换成 `*`）——
        /// 此时同层的路径在字符串层面分不清「那个日期目录」还是「同层的一个文件」，
        /// 按「必须严格在下面」处理，才能不把顶层文件误认成日期目录。
        /// 目录本身被创建这类事件随之不再命中，但紧随其后的写入事件一定会命中，不影响功能。
        /// </summary>
        public static bool IsMatchOrBelow(string path, string pattern, bool requireBelow)
        {
            if (string.IsNullOrEmpty(pattern)) return false;
            string[] p = Split(path);
            string[] q = Split(pattern);
            if (p.Length < q.Length) return false;
            if (requireBelow && p.Length == q.Length) return false;
            for (int i = 0; i < q.Length; i++)
            {
                if (!SegmentMatch(p[i], q[i])) return false;
            }
            return true;
        }

        /// <summary>模式的最后一段是否「纯通配符」（如 `*`、`??`）</summary>
        public static bool EndsWithBareWildcard(string pattern)
        {
            string[] q = Split(pattern);
            if (q.Length == 0) return false;
            string seg = q[q.Length - 1];
            if (string.IsNullOrEmpty(seg)) return false;
            for (int i = 0; i < seg.Length; i++)
            {
                if (seg[i] != '*' && seg[i] != '?') return false;
            }
            return true;
        }
    }
}
