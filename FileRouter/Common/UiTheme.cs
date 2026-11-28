using System;
using System.Drawing;
using System.Windows.Forms;

namespace FileRouter.Common
{
    /// <summary>
    /// 全局 UI 主题：统一字体、配色、控件样式，保证各界面风格一致。
    /// 设计基准：1920x1080 / 21-22 寸。
    /// </summary>
    public static class UiTheme
    {
        // ------- 配色 -------
        public static readonly Color Primary = Color.FromArgb(0, 120, 212);
        public static readonly Color PrimaryDark = Color.FromArgb(0, 99, 177);
        public static readonly Color PrimaryLight = Color.FromArgb(232, 243, 253);

        public static readonly Color FormBack = Color.FromArgb(244, 246, 249);
        public static readonly Color PanelBack = Color.White;
        public static readonly Color Border = Color.FromArgb(223, 227, 233);
        public static readonly Color BorderLight = Color.FromArgb(237, 240, 244);
        public static readonly Color DisabledBack = Color.FromArgb(238, 240, 243);

        public static readonly Color TextPrimary = Color.FromArgb(32, 36, 40);
        public static readonly Color TextSecondary = Color.FromArgb(108, 116, 124);
        public static readonly Color TextDisabled = Color.FromArgb(160, 167, 174);

        public static readonly Color Success = Color.FromArgb(16, 137, 62);
        public static readonly Color Warning = Color.FromArgb(214, 122, 0);
        /// <summary>提醒条的浅琥珀底（v2.9：日历设置页「两套日历不一致」横幅）</summary>
        public static readonly Color WarningLight = Color.FromArgb(253, 246, 234);
        public static readonly Color Danger = Color.FromArgb(209, 52, 56);
        public static readonly Color DangerLight = Color.FromArgb(253, 236, 236);

        public static readonly Color GridHeaderBack = Color.FromArgb(247, 249, 252);
        public static readonly Color GridAltRow = Color.FromArgb(250, 251, 253);
        public static readonly Color GridSelectBack = Color.FromArgb(217, 234, 251);

        public static readonly Color ConsoleBack = Color.FromArgb(28, 32, 38);
        public static readonly Color ConsoleText = Color.FromArgb(214, 220, 228);

        /// <summary>标签页「当前页」指示线的颜色。比主色浅、不刺眼，但仍有明确的指示作用。</summary>
        public static readonly Color TabAccent = Color.FromArgb(120, 175, 228);

        /// <summary>
        /// 「停止监控」状态的按钮底色：柔和琥珀（浅底）。
        /// 一是刻意避开刺眼的大红色 —— 停止监控是可恢复的常规操作，不需要用危险色来渲染；
        /// 二是做成**浅底 + 深字**而不是实心深色底，避免与白色页面背景形成强反差。
        /// </summary>
        public static readonly Color MonitorStop = Color.FromArgb(242, 210, 164);

        /// <summary>
        /// 「停止监控」按钮的**文字**色（浅琥珀底上的深琥珀字，保证文字清晰可读）。
        /// 文字是细笔画，同样的颜色下视觉重量远小于实心图标，所以文字保持较深。
        /// </summary>
        public static readonly Color MonitorStopFore = Color.FromArgb(122, 70, 12);

        /// <summary>
        /// 「停止监控」按钮的**图标**色：比文字色浅一档。
        /// 图标是整块实心图形，用与文字相同的深琥珀会显得很「重」，
        /// 所以单独降到这一档 —— 与浅琥珀底仍有 3.5:1 以上对比（≥3:1 即可辨认），
        /// 但整体观感比实心深色图标轻得多。
        /// </summary>
        public static readonly Color MonitorStopIcon = Color.FromArgb(146, 100, 36);

        /// <summary>「停止监控」按钮的描边色：淡淡一圈，让浅底按钮在白底页面上仍有轮廓</summary>
        public static readonly Color MonitorStopBorder = Color.FromArgb(228, 194, 146);

        // ------- 字体 -------
        private const string FontFamilyName = "微软雅黑";

        public static readonly Font FontNormal = new Font(FontFamilyName, 9F, FontStyle.Regular);
        public static readonly Font FontBold = new Font(FontFamilyName, 9F, FontStyle.Bold);
        public static readonly Font FontTitle = new Font(FontFamilyName, 12F, FontStyle.Bold);
        public static readonly Font FontSubTitle = new Font(FontFamilyName, 10F, FontStyle.Bold);
        public static readonly Font FontSmall = new Font(FontFamilyName, 8.25F, FontStyle.Regular);
        public static readonly Font FontConsole = new Font("Consolas", 9F, FontStyle.Regular);
        /// <summary>【关于】弹窗里产品名的字号（v2.9.5）：比 FontTitle 再大一档，撑得住 64px 图标</summary>
        public static readonly Font FontAppName = new Font(FontFamilyName, 17F, FontStyle.Bold);

        // ------- 尺寸 -------
        public const int RowHeight = 34;
        public const int ControlHeight = 26;
        public const int Gap = 10;

        /// <summary>窗体基础样式（同时统一设置左上角图标）</summary>
        public static void ApplyForm(Form form, string title, Size size, bool resizable = true)
        {
            form.Text = title;
            form.Font = FontNormal;
            form.BackColor = FormBack;
            form.ForeColor = TextPrimary;
            form.ClientSize = size;
            form.MinimumSize = new Size(Math.Min(size.Width, 800), Math.Min(size.Height, 560));
            form.StartPosition = FormStartPosition.CenterParent;
            form.FormBorderStyle = resizable ? FormBorderStyle.Sizable : FormBorderStyle.FixedDialog;
            form.MaximizeBox = resizable;
            form.MinimizeBox = resizable;
            form.ShowInTaskbar = resizable;
            form.AutoScaleMode = AutoScaleMode.None;
            try { form.Icon = AppIcon.Window; } catch { }
        }

        /// <summary>创建按钮</summary>
        public static Button CreateButton(string text, bool primary = false, int width = 90)
        {
            var btn = BuildButton(text, primary, width);
            // 禁用态单独着色：否则 WinForms 会保留主色填充，看起来仍像可点击
            Button b = btn;
            bool isPrimary = primary;
            btn.EnabledChanged += (s, e) => ApplyButtonState(b, isPrimary);
            return btn;
        }

        /// <summary>构造按钮外观（不含状态事件）</summary>
        private static Button BuildButton(string text, bool primary, int width)
        {
            var btn = new Button
            {
                Text = text,
                Width = width,
                Height = ControlHeight + 4,
                Font = FontNormal,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                UseVisualStyleBackColor = false,
                BackColor = primary ? Primary : Color.White,
                ForeColor = primary ? Color.White : TextPrimary,
                Margin = new Padding(0, 0, Gap, 0)
            };
            btn.FlatAppearance.BorderSize = primary ? 0 : 1;
            btn.FlatAppearance.BorderColor = Border;
            btn.FlatAppearance.MouseOverBackColor = primary ? PrimaryDark : PrimaryLight;
            btn.FlatAppearance.MouseDownBackColor = primary ? PrimaryDark : Color.FromArgb(220, 234, 248);
            return btn;
        }

        /// <summary>根据 Enabled 状态刷新按钮配色（禁用=浅灰底+灰字）</summary>
        public static void ApplyButtonState(Button btn, bool primary)
        {
            if (btn.Enabled)
            {
                btn.BackColor = primary ? Primary : Color.White;
                btn.ForeColor = primary ? Color.White : TextPrimary;
                btn.FlatAppearance.BorderSize = primary ? 0 : 1;
                btn.FlatAppearance.BorderColor = Border;
                btn.FlatAppearance.MouseOverBackColor = primary ? PrimaryDark : PrimaryLight;
                btn.FlatAppearance.MouseDownBackColor = primary ? PrimaryDark : Color.FromArgb(220, 234, 248);
                btn.Cursor = Cursors.Hand;
            }
            else
            {
                btn.BackColor = DisabledBack;
                btn.ForeColor = TextDisabled;
                btn.FlatAppearance.BorderSize = 1;
                btn.FlatAppearance.BorderColor = BorderLight;
                btn.FlatAppearance.MouseOverBackColor = DisabledBack;
                btn.FlatAppearance.MouseDownBackColor = DisabledBack;
                btn.Cursor = Cursors.Default;
            }
            btn.Invalidate();
        }

        /// <summary>创建危险操作按钮（红字白底）</summary>
        public static Button CreateDangerButton(string text, int width = 90)
        {
            var btn = BuildButton(text, false, width);
            Button b = btn;
            btn.EnabledChanged += (s, e) => ApplyDangerState(b);
            ApplyDangerState(btn);
            return btn;
        }

        /// <summary>刷新危险按钮配色（保留红字语义）</summary>
        private static void ApplyDangerState(Button btn)
        {
            if (btn.Enabled)
            {
                btn.ForeColor = Danger;
                btn.BackColor = Color.White;
                btn.FlatAppearance.MouseOverBackColor = DangerLight;
                btn.Cursor = Cursors.Hand;
            }
            else
            {
                btn.ForeColor = TextDisabled;
                btn.BackColor = DisabledBack;
                btn.FlatAppearance.MouseOverBackColor = DisabledBack;
                btn.Cursor = Cursors.Default;
            }
            btn.Invalidate();
        }

        /// <summary>
        /// 创建「强调按钮」：实心色底 + 白字加粗（可带图标），用于关键操作（监控开关、执行）。
        /// 与普通按钮的差别是「整块实心着色 + 加粗 + 更高」，在同一行里一眼就能认出。
        /// 禁用时自动退化为浅灰底灰字，因此一行里只要有一个可用就能明确看出该点哪个。
        /// </summary>
        /// <param name="icon">按钮图标（可为 null）；建议使用透明底的白色图形，落在任何底色上都清晰</param>
        /// <param name="iconSize">图标显示边长（正方形）</param>
        public static UI.Widgets.AccentButton CreateAccentButton(
            string text, Color accent, int width = 100, int height = 34, Image icon = null, int iconSize = 18)
        {
            var btn = new UI.Widgets.AccentButton(text, accent, width, height, iconSize);
            if (icon != null) btn.Image = icon;
            return btn;
        }

        /// <summary>创建标签</summary>
        public static Label CreateLabel(string text, int width = 0)
        {
            var lb = new Label
            {
                Text = text,
                Font = FontNormal,
                ForeColor = TextPrimary,
                AutoSize = width <= 0,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0, 0, 6, 0)
            };
            if (width > 0)
            {
                lb.Width = width;
                lb.Height = ControlHeight;
            }
            return lb;
        }

        /// <summary>创建次要说明标签</summary>
        public static Label CreateHint(string text)
        {
            return new Label
            {
                Text = text,
                Font = FontSmall,
                ForeColor = TextSecondary,
                AutoSize = true,
                Margin = new Padding(0, 2, 0, 2)
            };
        }

        /// <summary>创建文本框</summary>
        public static TextBox CreateTextBox(int width = 240)
        {
            return new TextBox
            {
                Width = width,
                Font = FontNormal,
                BorderStyle = BorderStyle.FixedSingle,
                Margin = new Padding(0, 2, Gap, 0)
            };
        }

        /// <summary>创建下拉框（统一自绘样式：有边框、下拉项与背景区分明显）</summary>
        public static ComboBox CreateComboBox(int width = 160)
        {
            return new UI.Widgets.FlatComboBox
            {
                Width = width,
                Font = FontNormal,
                Margin = new Padding(0, 2, Gap, 0)
            };
        }

        /// <summary>创建勾选框</summary>
        public static CheckBox CreateCheckBox(string text, bool isChecked = false)
        {
            return new CheckBox
            {
                Text = text,
                Checked = isChecked,
                Font = FontNormal,
                AutoSize = true,
                ForeColor = TextPrimary,
                Margin = new Padding(0, 4, Gap, 0)
            };
        }

        /// <summary>创建分数输入</summary>
        public static NumericUpDown CreateNumeric(int min, int max, int value, int width = 100)
        {
            return new NumericUpDown
            {
                Minimum = min,
                Maximum = max,
                Value = value,
                Width = width,
                Font = FontNormal,
                BorderStyle = BorderStyle.FixedSingle,
                Margin = new Padding(0, 2, Gap, 0)
            };
        }

        /// <summary>创建白色卡片面板</summary>
        public static Panel CreateCard(DockStyle dock = DockStyle.Fill, int padding = 12)
        {
            return new Panel
            {
                Dock = dock,
                BackColor = PanelBack,
                Padding = new Padding(padding),
                Margin = new Padding(0)
            };
        }

        /// <summary>创建分组框</summary>
        public static GroupBox CreateGroup(string title)
        {
            return new GroupBox
            {
                Text = "  " + title,
                Font = FontSubTitle,
                ForeColor = TextPrimary,
                BackColor = PanelBack,
                Padding = new Padding(10, 8, 10, 10),
                Margin = new Padding(0, 0, 0, Gap)
            };
        }

        /// <summary>统一美化 DataGridView</summary>
        public static void StyleGrid(DataGridView grid)
        {
            grid.BackgroundColor = PanelBack;
            grid.BorderStyle = BorderStyle.None;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            grid.GridColor = BorderLight;
            grid.EnableHeadersVisualStyles = false;
            grid.RowHeadersVisible = false;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.ReadOnly = true;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.MultiSelect = false;
            grid.RowTemplate.Height = 28;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.ColumnHeadersHeight = 32;

            grid.ColumnHeadersDefaultCellStyle.BackColor = GridHeaderBack;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = TextPrimary;
            grid.ColumnHeadersDefaultCellStyle.Font = FontBold;
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = GridHeaderBack;
            grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = TextPrimary;
            grid.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
            grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(6, 0, 0, 0);

            grid.DefaultCellStyle.BackColor = PanelBack;
            grid.DefaultCellStyle.ForeColor = TextPrimary;
            grid.DefaultCellStyle.Font = FontNormal;
            grid.DefaultCellStyle.SelectionBackColor = GridSelectBack;
            grid.DefaultCellStyle.SelectionForeColor = TextPrimary;
            grid.DefaultCellStyle.Padding = new Padding(6, 0, 0, 0);

            grid.AlternatingRowsDefaultCellStyle.BackColor = GridAltRow;
            grid.RowHeadersWidthSizeMode = DataGridViewRowHeadersWidthSizeMode.DisableResizing;
        }

        /// <summary>
        /// 整行置灰/恢复正常：用于“已停用”的记录，一眼可辨。
        /// </summary>
        public static void StyleGridRow(DataGridViewRow row, bool grayed)
        {
            if (row == null) return;
            foreach (DataGridViewCell cell in row.Cells)
            {
                cell.Style.ForeColor = grayed ? TextDisabled : TextPrimary;
                cell.Style.SelectionForeColor = grayed ? TextDisabled : TextPrimary;
            }
        }

        /// <summary>设置某一列的文字颜色（在整行着色之后调用）</summary>
        public static void StyleGridCell(DataGridViewRow row, string columnName, Color color, bool bold = false)
        {
            if (row == null) return;
            DataGridViewCell cell = row.Cells[columnName];
            if (cell == null) return;
            cell.Style.ForeColor = color;
            cell.Style.SelectionForeColor = color;
            if (bold) cell.Style.Font = FontBold;
        }

        /// <summary>注册网格右键菜单（默认：复制单元格 / 复制整行）</summary>
        public static void AttachGridMenu(DataGridView grid)
        {
            grid.ContextMenuStrip = CreateGridMenu(grid);
        }

        /// <summary>创建「复制单元格 / 复制整行」右键菜单</summary>
        public static ContextMenuStrip CreateGridMenu(DataGridView grid)
        {
            var menu = new ContextMenuStrip { Font = FontNormal };
            var copy = new ToolStripMenuItem("复制单元格");
            copy.Click += delegate
            {
                if (grid.CurrentCell != null && grid.CurrentCell.Value != null)
                {
                    try { Clipboard.SetText(grid.CurrentCell.Value.ToString()); } catch { }
                }
            };
            var copyAll = new ToolStripMenuItem("复制整行");
            copyAll.Click += delegate
            {
                if (grid.CurrentRow == null) return;
                var sb = new System.Text.StringBuilder();
                foreach (DataGridViewCell c in grid.CurrentRow.Cells)
                {
                    if (sb.Length > 0) sb.Append('\t');
                    sb.Append(c.Value == null ? string.Empty : c.Value.ToString());
                }
                try { Clipboard.SetText(sb.ToString()); } catch { }
            };
            menu.Items.Add(copy);
            menu.Items.Add(copyAll);
            return menu;
        }

        /// <summary>创建空的右键菜单（自带统一字体）</summary>
        public static ContextMenuStrip CreateMenu()
        {
            return new ContextMenuStrip { Font = FontNormal };
        }

        /// <summary>给表格挂一个已有的右键菜单</summary>
        public static void AttachGridMenu(DataGridView grid, ContextMenuStrip menu)
        {
            grid.ContextMenuStrip = menu;
        }

        /// <summary>取表格当前行上挂载的业务对象（T 类型不匹配时返回 null）</summary>
        public static T CurrentTag<T>(DataGridView grid) where T : class
        {
            if (grid == null || grid.CurrentRow == null) return null;
            return grid.CurrentRow.Tag as T;
        }

        /// <summary>创建工具条面板（横向平铺按钮）</summary>
        public static FlowLayoutPanel CreateToolbar()
        {
            return new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                AutoSize = false,
                BackColor = Color.Transparent,
                Margin = new Padding(0)
            };
        }

        /// <summary>为控件统一套用表单底色</summary>
        public static void ApplyChildStyle(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                if (c is Label || c is CheckBox || c is RadioButton)
                {
                    c.ForeColor = TextPrimary;
                    c.Font = FontNormal;
                }
                else if (c is TextBox || c is ComboBox || c is NumericUpDown || c is DateTimePicker)
                {
                    c.Font = FontNormal;
                }
                if (c.HasChildren) ApplyChildStyle(c);
            }
        }
    }
}
