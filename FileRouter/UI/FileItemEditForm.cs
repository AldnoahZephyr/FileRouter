using System;
using System.Drawing;
using System.Windows.Forms;
using FileRouter.Common;
using FileRouter.Models;
using FileRouter.UI.Widgets;

namespace FileRouter.UI
{
    /// <summary>
    /// 文件列表项编辑窗口（规则类型为“文件夹”时使用）。
    /// 支持输入文件名通配符 *，以及“是否保留原文件”。
    /// </summary>
    public class FileItemEditForm : Form
    {
        private readonly TextBox _txtFileName;
        private readonly CheckBox _chkKeep;

        /// <summary>编辑结果（仅在 DialogResult.OK 时有效）</summary>
        public RuleFileItem Result { get; private set; }

        public FileItemEditForm(RuleFileItem item, bool isNew)
        {
            Result = item ?? new RuleFileItem();

            UiTheme.ApplyForm(this, isNew ? "新增文件" : "编辑文件", new Size(500, 280), false);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 5,
                Padding = new Padding(18, 16, 18, 12),
                BackColor = UiTheme.PanelBack
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var lbl = UiTheme.CreateLabel("文件名：");
            lbl.Font = UiTheme.FontBold;
            root.Controls.Add(lbl, 0, 0);

            _txtFileName = UiTheme.CreateTextBox(440);
            _txtFileName.Text = Result.FileName;
            _txtFileName.Margin = new Padding(0, 4, 0, 0);
            root.Controls.Add(_txtFileName, 0, 1);

            var hint = new Label
            {
                Text = "支持通配符 * ，例如：*.txt、A*.csv、result_*.xml" + Environment.NewLine +
                       "也支持日期通配符，例如：data_[yyyyMMdd].txt、report_[Add].csv" + Environment.NewLine +
                       "[Add]：3 位月日码（1-9 月一位数，10/11/12 月 a/b/c，日为两位）",
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.TextSecondary,
                AutoSize = false,
                Width = 440,
                Height = 64,
                Margin = new Padding(0, 6, 0, 0)
            };
            root.Controls.Add(hint, 0, 2);

            _chkKeep = UiTheme.CreateCheckBox("保留原文件（不勾选时，源文件会被剪切到目标目录）", Result.KeepSource);
            root.Controls.Add(_chkKeep, 0, 3);

            var buttons = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.RightToLeft,
                Dock = DockStyle.Fill,
                AutoSize = true,
                Padding = new Padding(0, 10, 0, 0)
            };
            var btnCancel = UiTheme.CreateButton("取消", false, 80);
            btnCancel.DialogResult = DialogResult.Cancel;
            var btnOk = UiTheme.CreateButton("保存", true, 80);
            btnOk.Click += BtnOk_Click;
            buttons.Controls.Add(btnCancel);
            buttons.Controls.Add(btnOk);
            root.Controls.Add(buttons, 0, 4);

            CancelButton = btnCancel;
            Controls.Add(root);
            Shown += delegate { _txtFileName.Focus(); _txtFileName.SelectAll(); };
        }

        private void BtnOk_Click(object sender, EventArgs e)
        {
            string name = _txtFileName.Text.Trim();
            if (string.IsNullOrEmpty(name))
            {
                Dialogs.Warn(this, "文件名不能为空。");
                _txtFileName.Focus();
                return;
            }
            if (name.IndexOfAny(new[] { '\\', '/', ':', '"', '<', '>', '|' }) >= 0)
            {
                Dialogs.Warn(this, "文件名中不能包含 \\ / : \" < > | 字符。");
                _txtFileName.Focus();
                return;
            }

            // 不勾选“保留原文件”时给出明确警告。
            // 口径必须是「剪切」而不是「删除」：规则执行时源文件是**移动到目标目录**去了，
            // 不是被删掉 —— 说成「删除源文件」会让用户以为数据丢了。
            // v2.2：删掉「同分区相当于一次改名」这类实现细节 —— 那是我们自己的优化，
            // 使用者关心的是「文件去哪了」，解释底层反而增加噪音。
            if (!_chkKeep.Checked)
            {
                bool ok = Dialogs.ConfirmYesNo(this,
                    "您未勾选【保留原文件】。" + Environment.NewLine + Environment.NewLine +
                    "规则执行时，匹配到该文件并转发到目标目录后，会把源文件【剪切走】" +
                    "（即从源目录移动到目标目录，源目录中不再保留该文件）。" + Environment.NewLine + Environment.NewLine +
                    "确认继续保存吗？",
                    "危险操作确认");
                if (!ok) return;
            }

            Result.FileName = name;
            Result.KeepSource = _chkKeep.Checked;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
