using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using FileRouter.Common;
using FileRouter.UI.Widgets;

namespace FileRouterE2E
{
    /// <summary>
    /// 场景 AC（v2.9.5）：两件「只靠读源码断言看不出真假」的事。
    ///
    /// ① **导出 CSV 的编码是不是 GBK**：源码里写 `Encoding.GetEncoding(936)` 不代表写文件时真用了它。
    ///    这里直接拿 `LogQueryForm.CsvEncoding` 写一行中文进临时文件，再按字节核对：
    ///    没有 UTF-8 BOM、字节与 GBK 一致、能原样解回来。顺带钉住「gb2312 / 936」这个 WebName，
    ///    防止哪天有人手滑改成 GB2312（那是另一套字符集，不含部分生僻字）或者干脆换回 UTF-8。
    ///
    /// ② **【关于】弹窗的【帮助】按钮在手册缺失时不显示**：这是用户明确要求的行为，
    ///    靠「源码里有 if (helpAvailable)」这种断言太弱（缩进/挪位置就失效）。这里直接
    ///    把窗体 new 出来数按钮 —— 注意**不需要 ShowDialog**，构造完控件树就建好了。
    ///    另外 `PerformClick()` 一下【帮助】，验证事件真的抛出来了（不用真去开浏览器）。
    /// </summary>
    internal static partial class Program
    {
        private static void CaseAC_CsvEncodingAndAbout()
        {
            Console.WriteLine("---- 场景 AC：CSV 导出 GBK / 关于弹窗帮助按钮（v2.9.5）----");
            CaseAC_CsvEncoding();
            CaseAC_AboutButtons();
        }

        #region ① CSV 编码

        private static void CaseAC_CsvEncoding()
        {
            FieldInfo f = typeof(FileRouter.UI.LogQueryForm).GetField(
                "CsvEncoding", BindingFlags.Public | BindingFlags.Static);
            if (f == null)
            {
                Check("AC1 LogQueryForm.CsvEncoding 是 public static（E2E 要能读到它）", false, "字段不存在");
                return;
            }
            Check("AC1 LogQueryForm.CsvEncoding 是 public static（E2E 要能读到它）", true);

            var enc = (Encoding)f.GetValue(null);
            Check("AC2 导出 CSV 用的是 GBK（代码页 936，WebName=gb2312）",
                  enc.CodePage == 936, "实际：" + enc.CodePage + " / " + enc.WebName);

            // 中文一行：表头 + 一条带中文的记录（就是真实导出的样子）
            string line = "日志ID,业务日期,任务名称\r\n1,2026-10-26,发票转发\r\n";
            byte[] bytes = enc.GetBytes(line);

            Check("AC3 没有 UTF-8 BOM（EF BB BF）",
                  !(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                  "前三字节：" + BitConverter.ToString(bytes, 0, Math.Min(3, bytes.Length)));

            // 「业」的 GBK 是 D2 B5；若是 UTF-8 则会是 E4 B8 9A —— 用这一个字定性
            int idx = IndexOf(bytes, enc.GetBytes("业"));
            Check("AC4 中文字节是 GBK 双字节（「业」= D2 B5），不是 UTF-8 三字节",
                  idx >= 0 && enc.GetBytes("业").Length == 2,
                  "「业」的字节：" + BitConverter.ToString(enc.GetBytes("业")));

            Check("AC5 用 GBK 能原样解回来（写进 Excel 不会变问号）",
                  enc.GetString(bytes) == line,
                  "解回：" + enc.GetString(bytes).Replace("\r\n", "\\r\\n"));

            // ---- 首字段不能是 "ID"（v2.9.6）----
            // Excel 打开 .csv 时先看文件头两个字节：是 "ID" 就当成 **SYLK** 去解析，
            // 然后弹「文件格式无效」。这条直接验真表头，比 grep 源码可靠。
            FieldInfo hf = typeof(FileRouter.UI.LogQueryForm).GetField(
                "CsvHeader", BindingFlags.Public | BindingFlags.Static);
            string header = hf == null ? null : (string)hf.GetValue(null);
            Check("AC2b 导出表头是 public static 常量（E2E 能读真值）", header != null, "字段不存在");
            if (header == null) return;

            Check("AC2c 表头首字段不是 \"ID\"（Excel 会把它当 SYLK 格式，报「文件格式无效」）",
                  !header.StartsWith("ID", StringComparison.Ordinal), "表头：" + header);

            byte[] headBytes = enc.GetBytes(header);
            Check("AC2d 文件头两字节不是 'I''D'（SYLK 判定条件），首个字是 GBK 的「日」",
                  !(headBytes.Length >= 2 && headBytes[0] == (byte)'I' && headBytes[1] == (byte)'D'),
                  "前两字节：" + BitConverter.ToString(headBytes, 0, Math.Min(2, headBytes.Length)));

            // 真落一次盘，确认磁盘上的字节与预期一致（顺带验证 GetBytes 之外没有别的处理）
            string path = Path.Combine(Path.GetTempPath(), "fr_e2e_ac_" + Guid.NewGuid().ToString("N") + ".csv");
            try
            {
                File.WriteAllText(path, line, enc);
                byte[] disk = File.ReadAllBytes(path);
                Check("AC6 落盘后的字节与 GBK 编码一致（长度 " + bytes.Length + "）",
                      BytesEqual(disk, bytes),
                      "磁盘 " + disk.Length + " 字节 / 预期 " + bytes.Length + " 字节");
            }
            finally
            {
                try { if (File.Exists(path)) File.Delete(path); } catch { }
            }
        }

        private static bool BytesEqual(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        private static int IndexOf(byte[] hay, byte[] needle)
        {
            for (int i = 0; i + needle.Length <= hay.Length; i++)
            {
                bool ok = true;
                for (int j = 0; j < needle.Length; j++)
                    if (hay[i + j] != needle[j]) { ok = false; break; }
                if (ok) return i;
            }
            return -1;
        }

        #endregion

        #region ② 关于弹窗的帮助按钮

        private static void CaseAC_AboutButtons()
        {
            // ---- 手册在（helpAvailable = true）：帮助 + 关闭 ----
            using (var dlg = new AboutForm(true))
            {
                // ⚠ 必须真 Show 一下：`Button.PerformClick()` 走的是 CanSelect，
                //   窗体没显示过时控件 Visible 链为 false ⇒ PerformClick **静默什么都不做**
                //   （第一版就栽在这：点了没反应，AC10 报「触发 0 次」，查了半天以为是事件没绑上）。
                dlg.Show();
                Application.DoEvents();
                try
                {
                    List<Button> btns = Buttons(dlg);
                    Check("AC7 手册在时：关于窗有【帮助】和【关闭】两个按钮",
                          Find(btns, "帮助") != null && Find(btns, "关闭") != null,
                          "按钮：" + Names(btns));

                    Button help = Find(btns, "帮助");
                    Button close = Find(btns, "关闭");
                    Check("AC8 【帮助】在【关闭】左边（主按钮在前）",
                          help != null && close != null && help.Left + help.Parent.Left < close.Left + close.Parent.Left,
                          "帮助 Left=" + (help == null ? "无" : (help.Left + help.Parent.Left).ToString())
                          + " / 关闭 Left=" + (close == null ? "无" : (close.Left + close.Parent.Left).ToString()));

                    Check("AC9 回车 / ESC 都只关窗（AcceptButton 与 CancelButton 都是【关闭】）",
                          dlg.AcceptButton == close && dlg.CancelButton == close,
                          "AcceptButton=" + (dlg.AcceptButton == null ? "null" : ((Button)dlg.AcceptButton).Text));

                    // 点【帮助】必须抛事件（窗体自身不碰文件，由主窗体去开手册）
                    int fired = 0;
                    dlg.ManualOpenRequested += delegate { fired++; };
                    if (help != null) help.PerformClick();
                    Check("AC10 点【帮助】会抛出 ManualOpenRequested（主窗体据此打开手册）", fired == 1,
                          "触发次数：" + fired);

                    // 版本号必须是完整四段
                    string all = AllText(dlg);
                    Check("AC11 关于窗里是完整四段版本号（v1.2.3.4 形态，不是 v1.2.3）",
                          System.Text.RegularExpressions.Regex.IsMatch(all, @"v\d+\.\d+\.\d+\.\d+"),
                          all.Substring(0, Math.Min(80, all.Length)));
                    Check("AC12 关于窗只有【主要功能】一个小节，没有目录/指纹等残留",
                          all.Contains("【主要功能】") && !all.Contains("程序指纹") && !all.Contains("软件目录"));
                    Check("AC12b 窗里没有任何 F1 提示（v2.9.6 取消 F1，手册入口只剩【帮助】按钮）",
                          !all.Contains("F1"), all.Substring(0, Math.Min(80, all.Length)));
                }
                finally
                {
                    dlg.Close();
                }
            }

            // ---- 手册不在（helpAvailable = false）：只剩【关闭】 ----
            using (var dlg = new AboutForm(false))
            {
                List<Button> btns = Buttons(dlg);
                Check("AC13 手册缺失时：关于窗**没有**【帮助】按钮",
                      Find(btns, "帮助") == null, "按钮：" + Names(btns));
                Check("AC14 手册缺失时：【关闭】还在（窗不能关不掉）",
                      Find(btns, "关闭") != null, "按钮：" + Names(btns));
                Check("AC15 手册缺失时：窗里没有 F1 提示，也不提示一个不存在的入口",
                      !AllText(dlg).Contains("F1"), AllText(dlg).Substring(0, Math.Min(80, AllText(dlg).Length)));
            }
        }

        /// <summary>递归收集窗体里所有按钮</summary>
        private static List<Button> Buttons(Control root)
        {
            var list = new List<Button>();
            foreach (Control c in root.Controls)
            {
                Button b = c as Button;
                if (b != null) list.Add(b);
                if (c.Controls.Count > 0) list.AddRange(Buttons(c));
            }
            return list;
        }

        private static Button Find(List<Button> btns, string text)
        {
            foreach (Button b in btns) if (b.Text == text) return b;
            return null;
        }

        private static string Names(List<Button> btns)
        {
            var parts = new List<string>();
            foreach (Button b in btns) parts.Add(b.Text);
            return "[" + string.Join(",", parts.ToArray()) + "]";
        }

        /// <summary>递归拼出窗体里所有 Label / Button 的文字（模拟 UI 自动化读到的内容）</summary>
        private static string AllText(Control root)
        {
            var sb = new StringBuilder();
            foreach (Control c in root.Controls)
            {
                if (!string.IsNullOrEmpty(c.Text)) sb.Append(c.Text).Append(" | ");
                if (c.Controls.Count > 0) sb.Append(AllText(c));
            }
            return sb.ToString();
        }

        #endregion
    }
}
