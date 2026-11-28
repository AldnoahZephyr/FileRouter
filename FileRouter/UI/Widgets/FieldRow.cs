using System;
using System.Drawing;
using System.Windows.Forms;
using FileRouter.Common;

namespace FileRouter.UI.Widgets
{
    /// <summary>
    /// 一行「文字标签 + 输入控件 + 按钮」的横向排布容器。
    ///
    /// 用 FlowLayoutPanel 时所有子控件都是「按顶边对齐」，而标签（约 15px）、
    /// 输入框/下拉框（约 25px）、按钮（30px）高度各不相同，视觉上就参差不齐。
    ///
    /// 这里改用 TableLayoutPanel：每个单元格里的控件 Anchor 只保留 Left
    /// （不含 Top / Bottom），TableLayoutPanel 便会把它在单元格内**垂直居中**，
    /// 于是整行的文字、输入框、下拉框、按钮都落在同一条水平线上。
    /// </summary>
    public class FieldRow : TableLayoutPanel
    {
        /// <summary>默认行高：刚好容纳 30px 高的按钮并留出上下呼吸空间</summary>
        public const int DefaultRowHeight = 34;

        public FieldRow(int height = DefaultRowHeight)
        {
            Dock = DockStyle.Fill;
            RowCount = 1;
            ColumnCount = 0;
            Margin = new Padding(0);
            Padding = new Padding(0);
            AutoSize = false;
            Height = height;
            RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        }

        /// <summary>把一个控件放进新的一列并垂直居中</summary>
        private void AddCell(Control control, bool autoWidth, int gapAfter)
        {
            control.Anchor = AnchorStyles.Left;      // 只锚左 -> 单元格内垂直居中

            if (autoWidth)
            {
                control.Margin = new Padding(0, 0, gapAfter, 0);
                ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            }
            else
            {
                control.Margin = new Padding(0);
                ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, control.Width + gapAfter));
            }

            Controls.Add(control, ColumnCount, 0);
            ColumnCount++;
        }

        /// <summary>加「文字：」标签（宽度自适应）</summary>
        public FieldRow Label(string text, int gapAfter = 6)
        {
            LabelRef(text, gapAfter);
            return this;
        }

        /// <summary>
        /// 同上，但把新建的标签**返回**出来 —— 需要按条件切换它的 Visible 时用
        /// （例如「是否保留压缩包：」只在「是否解压 = 是」时展示）。
        /// </summary>
        public Label LabelRef(string text, int gapAfter = 6)
        {
            var lb = UiTheme.CreateLabel(text);
            lb.Margin = new Padding(0, 0, gapAfter, 0);
            AddCell(lb, true, gapAfter);
            return lb;
        }

        /// <summary>加输入控件（列宽 = 控件自身宽度 + 后置间距）</summary>
        public FieldRow Field(Control control, int gapAfter = 14)
        {
            AddCell(control, false, gapAfter);
            return this;
        }

        /// <summary>
        /// 加一个「宽度自适应」的控件并垂直居中（勾选框 / AutoSize 标签等）。
        /// 与 <see cref="Label"/> 的差别只是语义：列宽交给控件自己量，
        /// 不必事先知道它有多宽（勾选框的文字长度不定）。
        /// </summary>
        public FieldRow Auto(Control control, int gapAfter = 10)
        {
            AddCell(control, true, gapAfter);
            return this;
        }

        /// <summary>加按钮</summary>
        public FieldRow Button(Control button, int gapAfter = 10)
        {
            AddCell(button, false, gapAfter);
            return this;
        }

        /// <summary>加一段可以横向拉伸的空白（把后面的控件推到右边）</summary>
        public FieldRow Spacer(float weight = 100F)
        {
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, weight));
            ColumnCount++;
            return this;
        }

        /// <summary>
        /// 清空已排布的内容（控件本身不销毁），用于按条件重建同一行。
        /// 典型场景：「时间间隔」只在监控方式为「定时」时出现，实时时整行无需为它预留空白。
        /// </summary>
        public FieldRow Clear()
        {
            Controls.Clear();
            ColumnStyles.Clear();
            ColumnCount = 0;
            return this;
        }

        /// <summary>自定义宽度的标签（用于让后续字段左边界对齐）</summary>
        public FieldRow FixedLabel(string text, int width, int gapAfter = 6)
        {
            var lb = UiTheme.CreateLabel(text, width);
            lb.Margin = new Padding(0);
            AddCell(lb, false, gapAfter);
            return this;
        }

        /// <summary>加一段随行垂直居中的次要说明文字（固定宽度，灰字小号）</summary>
        public FieldRow Hint(string text, int width, int gapAfter = 0)
        {
            Label lb = UiTheme.CreateLabel(text, width);
            lb.Font = UiTheme.FontSmall;
            lb.ForeColor = UiTheme.TextSecondary;
            lb.Margin = new Padding(0);
            AddCell(lb, false, gapAfter);
            return this;
        }
    }
}
