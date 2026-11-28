using System;
using System.Text.RegularExpressions;

namespace FileRouter.Common
{
    /// <summary>
    /// 日期通配符处理。
    /// 配置中使用中括号包裹，例如：[yyyyMMdd]、[yyyy-MM-dd]、[MMdd]、[yyyy_MM_dd]。
    /// 执行时使用“当前业务日期”替换。
    ///
    /// v2.5 起另有一个**固定写法** <c>[Add]</c>：输出 3 位「月日码」——
    /// 月份为 1~9 时直接用一位阿拉伯数字，10 / 11 / 12 月分别用 a / b / c；
    /// 日为两位阿拉伯数字（不足两位补 0）。例如：
    /// 1月5日 → <c>105</c>、9月30日 → <c>930</c>、10月5日 → <c>a05</c>、12月31日 → <c>c31</c>。
    /// 它只作为**独立**占位符使用（不参与 .NET 日期格式串，因此不存在 [AddHHmm] 这种写法）。
    /// </summary>
    public static class DatePlaceholder
    {
        /// <summary>
        /// 仅匹配由日期格式字符组成的中括号占位符，避免误伤 [backup] 之类的普通目录名。
        /// </summary>
        private static readonly Regex PlaceholderRegex =
            new Regex(@"\[(?<fmt>[yMdHms\-_/\.]{1,20})\]", RegexOptions.Compiled);

        private static readonly Regex ValidFormatRegex =
            new Regex(@"^(?=.*[yMd])([yMdHms\-_/\.]+)$", RegexOptions.Compiled);

        /// <summary>
        /// 任意「像占位符」的中括号写法（允许大小写字母与分隔符）。
        /// 只用于**检测写错的占位符**（v2.7），不参与任何替换逻辑。
        /// </summary>
        private static readonly Regex AnyCaseBracketRegex =
            new Regex(@"\[(?<fmt>[A-Za-z\-_/\.]{1,20})\]", RegexOptions.Compiled);

        /// <summary>
        /// v2.5 新增的固定占位符 <c>[Add]</c>（3 位月日码），大小写不敏感。
        /// 它**不**属于上面的 .NET 日期格式串体系：格式串只允许 yMdHms-_/. 这些字符，
        /// 'A' 不在其中，因此两者不会互相误伤（<c>[Add]</c> 不会被当成格式串，反之亦然）。
        /// </summary>
        private static readonly Regex MonthDayCodeRegex =
            new Regex(@"\[Add\]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>
        /// 3 位「月日码」：1~9 月 → '1'~'9'；10 / 11 / 12 月 → 'a' / 'b' / 'c'；日为两位数字。
        /// </summary>
        public static string MonthDayCode(DateTime date)
        {
            int month = date.Month;
            char head = month <= 9 ? (char)('0' + month) : (char)('a' + (month - 10));
            return head + date.Day.ToString("00");
        }

        /// <summary>判断字符串中是否包含合法的日期占位符</summary>
        public static bool Contains(string input)
        {
            if (string.IsNullOrEmpty(input)) return false;
            if (MonthDayCodeRegex.IsMatch(input)) return true;
            foreach (Match m in PlaceholderRegex.Matches(input))
            {
                if (ValidFormatRegex.IsMatch(m.Groups["fmt"].Value)) return true;
            }
            return false;
        }

        /// <summary>
        /// 去掉所有日期占位符（含 <c>[Add]</c>），返回骨架文本。
        /// 供 <see cref="PathResolver.HasWildcard"/> 在判定 * / ? 之前清理，保证两处口径一致。
        /// </summary>
        public static string Strip(string input)
        {
            if (string.IsNullOrEmpty(input)) return input;
            string s = MonthDayCodeRegex.Replace(input, string.Empty);
            return PlaceholderRegex.Replace(s, string.Empty);
        }

        /// <summary>
        /// 把所有日期占位符（含 <c>[Add]</c>）替换成通配符 <c>*</c>，得到「路径模式」。
        ///
        /// 用途（v2.5.3）：判断「某个文件系统事件路径是否该触发某条规则」时，
        /// 事件的真实日期事先无法知道（可能是今天、也可能是补跑的历史日期），
        /// 所以日期占位符只能按通配处理。非法的中括号写法（如 <c>[backup]</c>）保持原样，
        /// 与 <see cref="Strip"/> / <see cref="Replace"/> 的口径一致。
        /// </summary>
        public static string ToWildcard(string input)
        {
            if (string.IsNullOrEmpty(input)) return input;
            string s = MonthDayCodeRegex.Replace(input, "*");
            return PlaceholderRegex.Replace(s, delegate (Match m)
            {
                return ValidFormatRegex.IsMatch(m.Groups["fmt"].Value) ? "*" : m.Value;
            });
        }

        /// <summary>使用业务日期替换所有日期占位符</summary>
        public static string Replace(string input, DateTime businessDate)
        {
            if (string.IsNullOrEmpty(input)) return input;

            // 先替换固定占位符 [Add]：结果是纯数字/小写字母，不含中括号，
            // 不会再被下面的格式串规则命中（顺序上先做它可以省一次判断）。
            string replaced = MonthDayCodeRegex.Replace(input,
                delegate (Match m) { return MonthDayCode(businessDate); });

            return PlaceholderRegex.Replace(replaced, delegate (Match m)
            {
                string fmt = m.Groups["fmt"].Value;
                if (!ValidFormatRegex.IsMatch(fmt)) return m.Value;
                try
                {
                    return businessDate.ToString(fmt);
                }
                catch
                {
                    return m.Value;
                }
            });
        }

        /// <summary>
        /// 找出「很像日期占位符、但含大写字母」的写法（v2.7，如 <c>[YYYYMMDD]</c>）。
        ///
        /// 背景：<see cref="Replace"/> 的正则只认小写 yMdHms，因此 <c>[YYYYMMDD]</c> 既不替换、
        /// 也不报错，路径里会原样留着一个方括号目录名 —— 现场很难自己看出问题。
        /// 判定方式：把格式串转小写后**能匹配合法格式**的，才认为用户是想写日期占位符；
        /// <c>[backup]</c> 这类普通目录名不会被误判；<c>[Add]</c> 是固定占位符，排除在外。
        /// </summary>
        public static System.Collections.Generic.List<string> FindInvalidCasePlaceholders(string input)
        {
            var list = new System.Collections.Generic.List<string>();
            if (string.IsNullOrEmpty(input)) return list;

            foreach (Match m in AnyCaseBracketRegex.Matches(input))
            {
                string fmt = m.Groups["fmt"].Value;
                if (ValidFormatRegex.IsMatch(fmt)) continue;                    // 合法写法
                if (string.Equals(fmt, "Add", StringComparison.OrdinalIgnoreCase)) continue;  // 固定占位符
                if (!ValidFormatRegex.IsMatch(fmt.ToLowerInvariant())) continue; // 本来就不是日期格式

                if (!list.Contains(m.Value)) list.Add(m.Value);
            }
            return list;
        }

        /// <summary>
        /// 汇总一组文本里的「大写占位符」写法，拼成一句可直接弹给用户的提示；没有则返回 null。
        /// </summary>
        public static string DescribeInvalidCasePlaceholders(params string[] texts)
        {
            if (texts == null) return null;
            var found = new System.Collections.Generic.List<string>();
            foreach (string text in texts)
            {
                foreach (string token in FindInvalidCasePlaceholders(text))
                {
                    if (!found.Contains(token)) found.Add(token);
                }
            }
            if (found.Count == 0) return null;

            return "以下写法与日期占位符很像，但含大写字母，执行时**不会被替换**（会原样作为目录/文件名）："
                + string.Join("、", found.ToArray()) + Environment.NewLine
                + "日期占位符必须全小写，例如 [yyyyMMdd]、[yyyy-MM-dd]、[MMdd]；"
                + "月日码固定写 [Add]（大小写均可）。";
        }

        /// <summary>示例文本，用于界面提示</summary>
        public const string Hint =
            "支持日期通配符（使用中括号包裹，按业务日期替换）：[yyyyMMdd]、[yyyy-MM-dd]、[MMdd]、[yyyyMM]、[yyyy_MM_dd]、[yyyy] 等；" +
            "[Add] 为 3 位月日码（1~9 月用一位数字、10/11/12 月用 a/b/c，日为两位数字，如 [Add] → 105、a05）。";
    }
}
