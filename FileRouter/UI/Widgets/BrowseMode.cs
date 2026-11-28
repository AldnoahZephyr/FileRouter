using System;
using System.Drawing;
using System.Windows.Forms;
using FileRouter.Common;

namespace FileRouter.UI.Widgets
{
    /// <summary>
    /// 「浏览（只读）」模式工具。
    ///
    /// 主界面双击任务 / 规则时不再弹独立的只读详情窗，而是直接复用原来的
    /// 新增-修改窗口 —— 但必须把整窗控件置为只读，避免“看起来能改、
    /// 点保存却改了数据”的误会。
    /// </summary>
    public static class BrowseMode
    {
        /// <summary>
        /// 递归把窗口内所有可交互控件置为只读。
        ///
        /// 规则：
        ///   · 文本框  -> ReadOnly = true 且底色变浅，文字仍清晰可复制；
        ///   · 下拉框 / 数字框 / 日期框 / 勾选框 / 复选列表 / 按钮 -> Enabled = false；
        ///   · 表格    -> ReadOnly = true，但保留 Enabled，
        ///               这样仍然可以滚动、选中、复制内容（只读浏览时很有用）；
        ///   · 布局容器（Panel / TableLayoutPanel / GroupBox / TabControl）继续递归。
        /// </summary>
        public static void Apply(Control root)
        {
            if (root == null) return;
            foreach (Control c in root.Controls)
            {
                if (c is TextBox)
                {
                    var tb = (TextBox)c;
                    tb.ReadOnly = true;
                    if (!tb.Multiline) tb.BackColor = UiTheme.DisabledBack;
                    tb.TabStop = false;
                }
                else if (c is DataGridView)
                {
                    var grid = (DataGridView)c;
                    grid.ReadOnly = true;
                    grid.AllowUserToAddRows = false;
                    grid.AllowUserToDeleteRows = false;
                    grid.ContextMenuStrip = null;   // 浏览模式下不提供行操作右键菜单
                    grid.TabStop = false;
                }
                else if (c is ComboBox || c is NumericUpDown || c is DateTimePicker
                         || c is CheckBox || c is CheckedListBox || c is RadioButton
                         || c is Button || c is RichTextBox)
                {
                    c.Enabled = false;
                }
                else if (c is Label)
                {
                    // 标签无需处理
                }

                if (c.HasChildren) Apply(c);
            }
        }

        /// <summary>给只读的文本框统一配色（浏览器风格的浅灰底）</summary>
        public static void TintReadOnly(Control root)
        {
            if (root == null) return;
            foreach (Control c in root.Controls)
            {
                var tb = c as TextBox;
                if (tb != null && tb.ReadOnly)
                {
                    tb.BackColor = UiTheme.DisabledBack;
                    tb.ForeColor = Color.FromArgb(60, 66, 72);
                }
                if (c.HasChildren) TintReadOnly(c);
            }
        }
    }
}
