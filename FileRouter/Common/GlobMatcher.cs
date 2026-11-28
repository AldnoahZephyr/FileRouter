using System;
using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;

namespace FileRouter.Common
{
    /// <summary>
    /// 通配符匹配工具：支持 * （任意多个字符）与 ? （单个字符），不区分大小写。
    /// </summary>
    public static class GlobMatcher
    {
        private static readonly ConcurrentDictionary<string, Regex> Cache =
            new ConcurrentDictionary<string, Regex>(StringComparer.Ordinal);

        /// <summary>是否包含通配符</summary>
        public static bool HasWildcard(string pattern)
        {
            return !string.IsNullOrEmpty(pattern) && (pattern.IndexOf('*') >= 0 || pattern.IndexOf('?') >= 0);
        }

        /// <summary>把通配符表达式转换为正则</summary>
        public static Regex ToRegex(string pattern)
        {
            if (pattern == null) pattern = string.Empty;
            return Cache.GetOrAdd(pattern, delegate (string p)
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
        }

        /// <summary>名称是否匹配通配符表达式（无通配符时为全等比较，忽略大小写）</summary>
        public static bool IsMatch(string name, string pattern)
        {
            if (string.IsNullOrEmpty(pattern)) return false;
            if (name == null) name = string.Empty;
            if (!HasWildcard(pattern))
            {
                return string.Equals(name, pattern, StringComparison.OrdinalIgnoreCase);
            }
            return ToRegex(pattern).IsMatch(name);
        }
    }
}
