using System;
using System.Drawing;
using System.Windows.Forms;
using FileRouter.Common;

namespace FileRouter.UI.Widgets
{
    /// <summary>统一的提示对话框封装，保证所有弹窗风格一致</summary>
    public static class Dialogs
    {
        public static void Info(IWin32Window owner, string message, string title = "提示")
        {
            MessageBox.Show(owner, message, title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        public static void Warn(IWin32Window owner, string message, string title = "警告")
        {
            MessageBox.Show(owner, message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        public static void Error(IWin32Window owner, string message, string title = "错误")
        {
            MessageBox.Show(owner, message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        public static bool Confirm(IWin32Window owner, string message, string title = "确认")
        {
            return MessageBox.Show(owner, message, title, MessageBoxButtons.OKCancel,
                MessageBoxIcon.Question) == DialogResult.OK;
        }

        public static bool ConfirmYesNo(IWin32Window owner, string message, string title = "确认")
        {
            return MessageBox.Show(owner, message, title, MessageBoxButtons.YesNo,
                MessageBoxIcon.Question) == DialogResult.Yes;
        }
    }

    /// <summary>
    /// 通用文本/路径输入对话框。
    /// </summary>
    public class TextInputDialog : Form
    {
        private readonly TextBox _textBox;
        private readonly bool _isPath;

        public string InputValue
        {
            get { return _textBox.Text.Trim(); }
        }

        public TextInputDialog(string title, string label, string defaultValue, string hint, bool isPath = false)
        {
            _isPath = isPath;

            UiTheme.ApplyForm(this, title, new Size(480, hint == null ? 190 : 220), false);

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

            var lbl = UiTheme.CreateLabel(label);
            lbl.Font = UiTheme.FontBold;
            root.Controls.Add(lbl, 0, 0);

            var inputPanel = new FlowLayoutPanel
            {
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Margin = new Padding(0, 6, 0, 0)
            };
            _textBox = UiTheme.CreateTextBox(isPath ? 340 : 400);
            _textBox.Text = defaultValue ?? string.Empty;
            inputPanel.Controls.Add(_textBox);

            if (isPath)
            {
                var btnBrowse = UiTheme.CreateButton("浏览...", false, 70);
                btnBrowse.Click += BtnBrowse_Click;
                inputPanel.Controls.Add(btnBrowse);
            }
            root.Controls.Add(inputPanel, 0, 1);

            if (!string.IsNullOrEmpty(hint))
            {
                var lbHint = new Label
                {
                    Text = hint,
                    Font = UiTheme.FontSmall,
                    ForeColor = UiTheme.TextSecondary,
                    AutoSize = false,
                    Width = 430,
                    Height = 40,
                    Margin = new Padding(0, 8, 0, 0)
                };
                root.Controls.Add(lbHint, 0, 2);
            }

            root.Controls.Add(BuildButtons(), 0, 3);
            Controls.Add(root);

            AcceptButton = null;
            Shown += delegate { _textBox.Focus(); _textBox.SelectAll(); };
        }

        private Panel BuildButtons()
        {
            var panel = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.RightToLeft,
                Dock = DockStyle.Fill,
                AutoSize = true,
                Padding = new Padding(0, 8, 0, 0)
            };
            var btnCancel = UiTheme.CreateButton("取消", false, 80);
            btnCancel.DialogResult = DialogResult.Cancel;
            var btnOk = UiTheme.CreateButton("确定", true, 80);
            btnOk.Click += BtnOk_Click;
            panel.Controls.Add(btnCancel);
            panel.Controls.Add(btnOk);
            CancelButton = btnCancel;
            return panel;
        }

        private void BtnOk_Click(object sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_textBox.Text) && _isPath)
            {
                Dialogs.Warn(this, "内容不能为空。");
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        }

        private void BtnBrowse_Click(object sender, EventArgs e)
        {
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "请选择文件夹";
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _textBox.Text = dlg.SelectedPath;
                }
            }
        }

        /// <summary>便捷调用：返回 null 表示取消</summary>
        public static string Prompt(IWin32Window owner, string title, string label, string defaultValue,
            string hint = null, bool isPath = false)
        {
            using (var dlg = new TextInputDialog(title, label, defaultValue, hint, isPath))
            {
                if (dlg.ShowDialog(owner) == DialogResult.OK) return dlg.InputValue;
            }
            return null;
        }
    }

    /// <summary>
    /// 程序指纹查看窗口：只读展示程序指纹（SHA-256 等），并提供「复制程序指纹」按钮。
    /// v1.7：去掉「程序指纹（只读）：」标题，文本框风格与【日志查询 - 执行内容明细】保持一致
    ///       （等宽字体 + 双向滚动条 + 不自动换行，占满整个窗口）。
    /// </summary>
    public class FingerprintDialog : Form
    {
        private readonly TextBox _text;

        public FingerprintDialog()
        {
            UiTheme.ApplyForm(this, "程序指纹", new Size(660, 430), true);
            ShowInTaskbar = false;

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                Padding = new Padding(0),
                BackColor = UiTheme.PanelBack
            };
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // 与【日志查询 - 执行内容明细】里的文本框样式完全一致
            _text = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                WordWrap = false,
                ScrollBars = ScrollBars.Both,
                Font = UiTheme.FontConsole,
                Text = AppFingerprint.Describe()
            };
            root.Controls.Add(_text, 0, 0);

            var bottom = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                Padding = new Padding(0, 10, 12, 10)
            };
            var btnClose = UiTheme.CreateButton("关闭", false, 90);
            btnClose.Click += delegate { Close(); };
            var btnCopy = UiTheme.CreateButton("复制程序指纹", true, 130);
            btnCopy.Click += delegate
            {
                try
                {
                    Clipboard.SetText(_text.Text);
                    Dialogs.Info(this, "程序指纹已复制到剪贴板，可直接粘贴到安全软件的信任 / 白名单配置中。");
                }
                catch (Exception ex)
                {
                    Dialogs.Error(this, "复制失败：" + ex.Message);
                }
            };
            bottom.Controls.Add(btnClose);
            bottom.Controls.Add(btnCopy);
            root.Controls.Add(bottom, 0, 1);

            CancelButton = btnClose;
            Controls.Add(root);
        }
    }
}
