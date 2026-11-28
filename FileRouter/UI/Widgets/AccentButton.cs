using System;
using System.Drawing;
using System.Windows.Forms;
using FileRouter.Common;

namespace FileRouter.UI.Widgets
{
    /// <summary>
    /// 强调按钮：整块色底 + 加粗文字（可带图标），用于界面上的关键操作。
    /// 与普通按钮的差别是「实心着色 + 加粗 + 更高」，在同一行里一眼就能认出；
    /// 禁用时自动退化为浅灰底灰字。
    ///
    /// 支持**两种语义共用一个按钮**：通过 <see cref="Accent"/> / <see cref="SetState"/>
    /// 可以在运行期切换主题色、文字与图标（例如【开始监控】↔【停止监控】）。
    ///
    /// 配色分两档：
    ///   · 深色底（默认）—— 白字 + 白图标，例如主题蓝的【开始监控】；
    ///   · 浅色底 —— 指定 <see cref="TextColor"/> 后自动改为「深色文字 + 深色图标 + 描边」，
    ///     例如柔和琥珀的【停止监控】，避免与白色背景形成强反差。
    /// </summary>
    public class AccentButton : Button
    {
        private Color _accent;
        private Color? _textColor;
        private Color? _borderColor;

        public AccentButton(string text, Color accent, int width, int height, int iconSize = 18)
        {
            Text = text;
            Width = width;
            Height = height;
            Font = UiTheme.FontBold;
            FlatStyle = FlatStyle.Flat;
            Cursor = Cursors.Hand;
            UseVisualStyleBackColor = false;
            ImageAlign = ContentAlignment.MiddleCenter;
            TextAlign = ContentAlignment.MiddleCenter;
            TextImageRelation = TextImageRelation.ImageBeforeText;
            _iconSize = iconSize;
            Margin = new Padding(0);
            _accent = accent;
            ApplyState();
        }

        private int _iconSize;

        /// <summary>按钮图标显示边长（正方形）</summary>
        public int IconSize
        {
            get { return _iconSize; }
        }

        /// <summary>主题色。设置后立即刷新配色（禁用态仍保持浅灰）</summary>
        public Color Accent
        {
            get { return _accent; }
            set
            {
                if (_accent == value) return;
                _accent = value;
                ApplyState();
            }
        }

        /// <summary>
        /// 文字/图标颜色。为 null 表示「自动」：深色底用白色文字。
        /// 指定为深色即进入「浅底深字」模式，同时自动加 1px 描边。
        /// </summary>
        public Color? TextColor
        {
            get { return _textColor; }
            set { _textColor = value; ApplyState(); }
        }

        /// <summary>描边颜色。为 null 时无描边（深色底不需要描边）</summary>
        public Color? BorderColor
        {
            get { return _borderColor; }
            set { _borderColor = value; ApplyState(); }
        }

        /// <summary>
        /// 一次性切换「文字 + 图标 + 主题色（+ 文字色 / 描边色）」，减少重绘次数。
        /// textColor 为 null 表示回到「深色底 + 白字」的默认配色。
        /// </summary>
        public void SetState(string text, Image icon, Color accent,
            Color? textColor = null, Color? borderColor = null)
        {
            bool needRedraw = false;
            if (Text != text) { Text = text; needRedraw = true; }
            if (!ReferenceEquals(Image, icon)) { Image = icon; needRedraw = true; }
            if (_accent != accent || _textColor != textColor || _borderColor != borderColor)
            {
                _accent = accent;
                _textColor = textColor;
                _borderColor = borderColor;
                ApplyState();          // 内部已 Invalidate
                needRedraw = false;
            }
            if (needRedraw) Invalidate();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            ApplyState();
        }

        /// <summary>按当前主题色 / 可用状态刷新配色</summary>
        public void ApplyState()
        {
            if (Enabled)
            {
                // 指定了文字色 => 浅底深字模式：加一圈描边，hover/pressed 往文字色方向压暗
                bool soft = _textColor.HasValue;

                BackColor = _accent;
                ForeColor = soft ? _textColor.Value : Color.White;

                FlatAppearance.BorderSize = _borderColor.HasValue ? 1 : 0;
                if (_borderColor.HasValue) FlatAppearance.BorderColor = _borderColor.Value;

                FlatAppearance.MouseOverBackColor = soft
                    ? Blend(_accent, _textColor.Value, 0.10)
                    : Darken(_accent, 0.12);
                FlatAppearance.MouseDownBackColor = soft
                    ? Blend(_accent, _textColor.Value, 0.20)
                    : Darken(_accent, 0.24);
                Cursor = Cursors.Hand;
            }
            else
            {
                BackColor = UiTheme.DisabledBack;
                ForeColor = UiTheme.TextDisabled;
                FlatAppearance.BorderSize = 1;
                FlatAppearance.BorderColor = UiTheme.BorderLight;
                FlatAppearance.MouseOverBackColor = UiTheme.DisabledBack;
                FlatAppearance.MouseDownBackColor = UiTheme.DisabledBack;
                Cursor = Cursors.Default;
            }
            Invalidate();
        }

        /// <summary>按比例调暗颜色（用于深色底的 hover / pressed 态）</summary>
        private static Color Darken(Color c, double k)
        {
            return Color.FromArgb(
                Math.Max(0, (int)(c.R * (1 - k))),
                Math.Max(0, (int)(c.G * (1 - k))),
                Math.Max(0, (int)(c.B * (1 - k))));
        }

        /// <summary>把 base 按比例混向 target（用于浅色底的 hover / pressed 态）</summary>
        private static Color Blend(Color baseColor, Color target, double k)
        {
            return Color.FromArgb(
                (int)Math.Round(baseColor.R + (target.R - baseColor.R) * k),
                (int)Math.Round(baseColor.G + (target.G - baseColor.G) * k),
                (int)Math.Round(baseColor.B + (target.B - baseColor.B) * k));
        }
    }
}
