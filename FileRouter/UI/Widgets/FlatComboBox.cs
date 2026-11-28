using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using FileRouter.Common;

namespace FileRouter.UI.Widgets
{
    /// <summary>
    /// 统一样式的下拉框，解决原生 Flat 下拉框“没有边框、下拉项与背景同色”的问题：
    ///   1) FlatStyle.Flat + 自绘 1px 边框（悬停/获得焦点时边框变为主题色）；
    ///   2) DrawMode.OwnerDrawFixed 自绘下拉项：白底深字，选中项高亮蓝底，鼠标悬停浅蓝底；
    ///   3) 可输入（DropDown）样式通过 EM_SETMARGINS 增加左右内边距，文字不贴边。
    /// </summary>
    public class FlatComboBox : ComboBox
    {
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        private const int WM_PAINT = 0x000F;
        private const int EM_SETMARGINS = 0xD3;
        private const int EC_LEFTMARGIN = 0x0001;
        private const int EC_RIGHTMARGIN = 0x0002;

        private const int TextIndent = 6;
        private bool _hover;

        public FlatComboBox()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            DropDownStyle = ComboBoxStyle.DropDownList;
            FlatStyle = FlatStyle.Flat;
            ItemHeight = 18;
            MaxDropDownItems = 14;
            BackColor = Color.White;
            ForeColor = UiTheme.TextPrimary;
            Font = UiTheme.FontNormal;
            Margin = new Padding(0, 2, 10, 0);
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        /// <summary>下拉项高度（用于对齐标签）</summary>
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // 加大内边距，避免文字贴住边框
            try
            {
                int margins = (TextIndent << 16) | TextIndent;
                SendMessage(Handle, EM_SETMARGINS, (IntPtr)(EC_LEFTMARGIN | EC_RIGHTMARGIN), (IntPtr)margins);
            }
            catch { }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnGotFocus(EventArgs e)
        {
            Invalidate();
            base.OnGotFocus(e);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            Invalidate();
            base.OnLostFocus(e);
        }

        protected override void OnDropDown(EventArgs e)
        {
            base.OnDropDown(e);
        }

        /// <summary>自绘下拉项</summary>
        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count) return;

            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            bool hovered = (e.State & DrawItemState.HotLight) == DrawItemState.HotLight;

            Color back = selected ? UiTheme.GridSelectBack : (hovered ? UiTheme.PrimaryLight : Color.White);

            using (var brush = new SolidBrush(back))
            {
                e.Graphics.FillRectangle(brush, e.Bounds);
            }

            string text = GetItemText(Items[e.Index]);
            Rectangle textRect = new Rectangle(
                e.Bounds.X + TextIndent, e.Bounds.Y,
                Math.Max(0, e.Bounds.Width - TextIndent * 2), e.Bounds.Height);

            TextRenderer.DrawText(e.Graphics, text, Font, textRect,
                selected ? UiTheme.TextPrimary : UiTheme.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis
                | TextFormatFlags.NoPrefix);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);

            if (m.Msg == WM_PAINT && IsHandleCreated)
            {
                PaintFrame();
            }
        }

        /// <summary>在原生绘制完成后补画 1px 边框</summary>
        private void PaintFrame()
        {
            Color color = (Focused || _hover) ? UiTheme.Primary : UiTheme.Border;
            try
            {
                using (Graphics g = Graphics.FromHwnd(Handle))
                using (var pen = new Pen(color))
                {
                    g.DrawRectangle(pen, 0, 0, Math.Max(0, Width - 1), Math.Max(0, Height - 1));
                }
            }
            catch { }
        }
    }
}
