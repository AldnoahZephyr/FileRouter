using System;
using System.Text;

namespace FileRouter.Common
{
    /// <summary>
    /// 备注文本的规范化与显示。
    ///
    /// v2.1 备注框改成**两行高**，但当时**把换行折成空格后落库** —— 出发点是
    /// 列表的「备注」列只有一行高，多行内容会把行高撑起来、把列表打乱。
    /// v2.2 起改为**真正支持换行**（备注本来就是给自己看的说明，多行更好写）：
    ///   · <see cref="Normalize"/> 保存前只做「换行符统一 + 去首尾空白」，**保留换行**；
    ///   · <see cref="ToDisplay"/> 供表格这类**单行**场景使用，把换行折成空格，
    ///     保证行高固定、列表不被打乱；完整的原文另由单元格 Tooltip 呈现。
    /// </summary>
    public static class RemarkText
    {
        /// <summary>
        /// 保存前规范化：把各种换行符统一成 CRLF，再去掉首尾空白。
        /// **保留换行** —— 备注内容允许是多行。
        /// </summary>
        public static string Normalize(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            return text
                .Replace("\r\n", "\n")
                .Replace("\r", "\n")
                .Replace("\n", "\r\n")
                .Trim();
        }

        /// <summary>
        /// 表格等**单行**场景的显示文本：把换行 / 制表符折成空格，并把连续空白压成一个，
        /// 避免多行备注把行高撑开。完整原文请用单元格 Tooltip 呈现。
        /// </summary>
        public static string ToDisplay(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;

            string flat = text
                .Replace("\r\n", " ")
                .Replace("\n", " ")
                .Replace("\r", " ")
                .Replace("\t", " ");

            // 连续空白压成一个：折行后如果原本有缩进，会被压成很长一段空格
            StringBuilder sb = new StringBuilder(flat.Length);
            bool lastWasSpace = false;
            foreach (char ch in flat)
            {
                bool isSpace = ch == ' ';
                if (isSpace && lastWasSpace) continue;
                sb.Append(ch);
                lastWasSpace = isSpace;
            }
            return sb.ToString().Trim();
        }
    }
}
