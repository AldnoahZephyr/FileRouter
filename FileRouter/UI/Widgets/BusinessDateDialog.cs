using System;
using System.Drawing;
using System.Windows.Forms;
using FileRouter.Common;

namespace FileRouter.UI.Widgets
{
    /// <summary>
    /// 业务日期选择窗口：用于「执行」按钮弹出，选择本次执行使用的业务日期。
    /// </summary>
    public class BusinessDateDialog : Form
    {
        private readonly DateTimePicker _picker;

        /// <summary>用户选定的业务日期</summary>
        public DateTime SelectedDate { get; private set; }

        public BusinessDateDialog(string title, string subject, DateTime defaultDate, string hint)
        {
            SelectedDate = defaultDate.Date;

            UiTheme.ApplyForm(this, title, new Size(430, string.IsNullOrEmpty(hint) ? 190 : 230), false);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(18, 16, 18, 12),
                BackColor = UiTheme.PanelBack
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var lblSubject = UiTheme.CreateLabel(subject ?? string.Empty);
            lblSubject.Font = UiTheme.FontBold;
            root.Controls.Add(lblSubject, 0, 0);

            // 只保留业务日期选择框（不再提供「今天 / 昨天 / 前天」快捷按钮）
            var row = new FieldRow { Dock = DockStyle.Top, Height = FieldRow.DefaultRowHeight };

            _picker = new DateTimePicker
            {
                Format = DateTimePickerFormat.Custom,
                CustomFormat = "yyyy-MM-dd",
                Width = 150,
                Font = UiTheme.FontNormal,
                Margin = new Padding(0, 2, UiTheme.Gap, 0)
            };
            _picker.Value = SelectedDate;

            row.Label("业务日期：").Field(_picker);
            root.Controls.Add(row, 0, 1);

            var lblHint = UiTheme.CreateHint(hint ?? "将使用该日期替换规则路径中的日期通配符。");
            lblHint.AutoSize = false;
            lblHint.Width = 380;
            lblHint.Height = 40;
            root.Controls.Add(lblHint, 0, 2);

            var buttons = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.RightToLeft,
                Dock = DockStyle.Fill,
                AutoSize = true,
                Padding = new Padding(0, 8, 0, 0)
            };
            var btnCancel = UiTheme.CreateButton("取消", false, 80);
            btnCancel.DialogResult = DialogResult.Cancel;
            var btnOk = UiTheme.CreateButton("确定执行", true, 100);
            btnOk.Click += BtnOk_Click;
            buttons.Controls.Add(btnCancel);
            buttons.Controls.Add(btnOk);
            root.Controls.Add(buttons, 0, 3);
            CancelButton = btnCancel;

            Controls.Add(root);
        }

        private void BtnOk_Click(object sender, EventArgs e)
        {
            SelectedDate = _picker.Value.Date;
            DialogResult = DialogResult.OK;
            Close();
        }

        /// <summary>便捷调用：返回 null 表示用户取消</summary>
        public static DateTime? Pick(IWin32Window owner, string title, string subject, DateTime defaultDate, string hint = null)
        {
            using (var dlg = new BusinessDateDialog(title, subject, defaultDate, hint))
            {
                if (dlg.ShowDialog(owner) == DialogResult.OK) return dlg.SelectedDate;
            }
            return null;
        }
    }
}
