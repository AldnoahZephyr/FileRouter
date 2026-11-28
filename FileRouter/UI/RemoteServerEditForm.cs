using System;
using System.Drawing;
using System.Windows.Forms;
using FileRouter.Common;
using FileRouter.Core;
using FileRouter.Core.Remote;
using FileRouter.Models;
using FileRouter.UI.Widgets;

namespace FileRouter.UI
{
    /// <summary>
    /// 远程服务器新增/修改窗口（v2.8）。
    ///
    /// 字段与校验：
    ///   · 名称必填且唯一；
    ///   · 「类型 + IP + 端口 + 账户」组合不能重复（端口留空按该类型默认端口算）；
    ///   · 密码必填，保存时由仓储用 DPAPI 加密，界面上只显示掩码。
    /// 「校验连接」用**当前输入**直接连一次，不要求先保存 —— 配错了当场就能发现。
    /// </summary>
    public class RemoteServerEditForm : Form
    {
        private readonly RemoteServer _server;
        private readonly bool _isNew;

        private readonly TextBox _txtName;
        private readonly ComboBox _cmbType;
        private readonly Label _lblEncryption;
        private readonly ComboBox _cmbEncryption;
        private readonly TextBox _txtHost;
        private readonly TextBox _txtPort;
        private readonly TextBox _txtRootPath;
        private readonly TextBox _txtAccount;
        private readonly TextBox _txtPassword;
        private readonly TextBox _txtRemark;
        private readonly Label _lblRootHint;
        private readonly Label _lblTestResult;

        private Button _btnOk;
        private Button _btnCancel;
        private Button _btnTest;

        public RemoteServer Result { get; private set; }

        public RemoteServerEditForm(RemoteServer server, bool isNew)
        {
            _isNew = isNew;
            _server = server ?? new RemoteServer();
            Result = _server;

            // 「加密方式」不再单独占一行（挪到「根路径」右侧，见下面的行布局），
            // 所以窗体同比收 34（= UiTheme.RowHeight），保证说明区高度与之前一致，不会突然空出一截。
            UiTheme.ApplyForm(this, isNew ? "新增远程服务器" : "修改远程服务器", new Size(680, 432), true);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(16, 14, 16, 12),
                BackColor = UiTheme.FormBack
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            #region 基础信息

            var grpBase = UiTheme.CreateGroup("服务器信息");
            grpBase.Dock = DockStyle.Top;
            grpBase.AutoSize = true;
            grpBase.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var table = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 4,
                RowCount = 5
            };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96F));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96F));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));

            // 行序：0 名称 / 1 IP+端口 / 2 根路径 + 加密方式（仅 FTPS 时露出右半边）/ 3 账户+密码 / 4 备注
            for (int i = 0; i < 4; i++)
            {
                table.RowStyles.Add(new RowStyle(SizeType.Absolute, UiTheme.RowHeight));
            }
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 66F));   // 备注两行

            _txtName = UiTheme.CreateTextBox(180);
            // 右半列（类型/端口/加密方式/密码）四个控件**统一 200 宽**，上下边缘对齐才不难看；
            // 基准是「加密方式」——它要放得下「隐式（连接即 TLS）」整句，140 会把后半截截掉（实测），
            // 其余三个跟着它取 200，而不是各写各的。
            _cmbType = UiTheme.CreateComboBox(200);
            foreach (RemoteServerType t in EnumText.RemoteServerTypeOptions)
            {
                _cmbType.Items.Add(EnumText.RemoteServerTypeText(t));
            }

            _lblEncryption = UiTheme.CreateLabel("加密方式：");
            _cmbEncryption = UiTheme.CreateComboBox(200);
            foreach (FtpsEncryptionMode m in EnumText.FtpsEncryptionModeOptions)
            {
                _cmbEncryption.Items.Add(EnumText.FtpsEncryptionModeText(m));
            }
            _cmbEncryption.SelectedIndex = 0;

            _txtHost = UiTheme.CreateTextBox(180);
            _txtPort = UiTheme.CreateTextBox(200);

            _txtRootPath = UiTheme.CreateTextBox(180);
            _lblRootHint = UiTheme.CreateHint(string.Empty);
            _lblRootHint.AutoSize = false;
            _lblRootHint.Dock = DockStyle.Fill;
            _lblRootHint.ForeColor = UiTheme.TextSecondary;

            _txtAccount = UiTheme.CreateTextBox(180);
            _txtPassword = UiTheme.CreateTextBox(200);
            _txtPassword.UseSystemPasswordChar = true;

            _txtRemark = UiTheme.CreateTextBox(180);
            _txtRemark.Multiline = true;
            _txtRemark.Height = 56;
            _txtRemark.Dock = DockStyle.Fill;

            table.Controls.Add(UiTheme.CreateLabel("名称："), 0, 0);
            table.Controls.Add(_txtName, 1, 0);
            table.Controls.Add(UiTheme.CreateLabel("类型："), 2, 0);
            table.Controls.Add(_cmbType, 3, 0);

            table.Controls.Add(UiTheme.CreateLabel("IP / 主机："), 0, 1);
            table.Controls.Add(_txtHost, 1, 1);
            table.Controls.Add(UiTheme.CreateLabel("端口："), 2, 1);
            table.Controls.Add(_txtPort, 3, 1);

            // 「根路径」原来横跨 3 列，右边那一大片是空的；现在正好把「加密方式」放进去，
            // 少一行、不留白。非 FTPS 类型把这两个控件藏起来，右边空着就空着（本来也没别的字段）。
            table.Controls.Add(UiTheme.CreateLabel("根路径："), 0, 2);
            table.Controls.Add(_txtRootPath, 1, 2);
            table.Controls.Add(_lblEncryption, 2, 2);
            table.Controls.Add(_cmbEncryption, 3, 2);

            table.Controls.Add(UiTheme.CreateLabel("账户："), 0, 3);
            table.Controls.Add(_txtAccount, 1, 3);
            table.Controls.Add(UiTheme.CreateLabel("密码："), 2, 3);
            table.Controls.Add(_txtPassword, 3, 3);

            table.Controls.Add(UiTheme.CreateLabel("备注："), 0, 4);
            table.Controls.Add(_txtRemark, 1, 4);
            table.SetColumnSpan(_txtRemark, 3);

            grpBase.Controls.Add(table);
            root.Controls.Add(grpBase, 0, 0);

            #endregion

            #region 提示与测试

            var mid = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.FormBack };
            _lblRootHint.Dock = DockStyle.Top;
            _lblRootHint.Height = 40;
            _lblRootHint.Padding = new Padding(4, 6, 4, 0);

            _lblTestResult = UiTheme.CreateHint(string.Empty);
            _lblTestResult.Dock = DockStyle.Top;
            _lblTestResult.Height = 40;
            _lblTestResult.Padding = new Padding(4, 6, 4, 0);
            _lblTestResult.ForeColor = UiTheme.TextSecondary;

            mid.Controls.Add(_lblTestResult);
            mid.Controls.Add(_lblRootHint);
            root.Controls.Add(mid, 0, 1);

            #endregion

            #region 底部按钮

            var bottom = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                WrapContents = false,
                Padding = new Padding(0, 8, 0, 0)
            };
            _btnCancel = UiTheme.CreateButton("取消", false, 90);
            _btnCancel.DialogResult = DialogResult.Cancel;
            _btnOk = UiTheme.CreateButton("保存", true, 90);
            _btnOk.Click += BtnOk_Click;
            _btnTest = UiTheme.CreateButton("校验连接", false, 110);
            _btnTest.Click += BtnTest_Click;

            bottom.Controls.Add(_btnCancel);
            bottom.Controls.Add(_btnOk);
            bottom.Controls.Add(_btnTest);
            root.Controls.Add(bottom, 0, 2);
            CancelButton = _btnCancel;

            #endregion

            Controls.Add(root);

            _cmbType.SelectedIndexChanged += delegate { OnTypeChanged(); };
            _cmbEncryption.SelectedIndexChanged += delegate { OnTypeChanged(); };

            BindServer(_server);
        }

        /// <summary>把模型值刷到控件上</summary>
        private void BindServer(RemoteServer server)
        {
            _txtName.Text = server.Name;
            _cmbType.SelectedIndex = Math.Max(0, Array.IndexOf(EnumText.RemoteServerTypeOptions, server.ServerType));
            _cmbEncryption.SelectedIndex = Math.Max(0, Array.IndexOf(EnumText.FtpsEncryptionModeOptions, server.FtpsMode));
            _txtHost.Text = server.Host;
            _txtPort.Text = server.Port > 0 ? server.Port.ToString() : string.Empty;
            _txtRootPath.Text = server.RootPath;
            _txtAccount.Text = server.Account;
            _txtPassword.Text = server.Password;
            _txtRemark.Text = server.Remark;
            OnTypeChanged();
        }

        private RemoteServerType SelectedType
        {
            get
            {
                int i = _cmbType.SelectedIndex;
                if (i < 0 || i >= EnumText.RemoteServerTypeOptions.Length) return RemoteServerType.Smb;
                return EnumText.RemoteServerTypeOptions[i];
            }
        }

        /// <summary>
        /// 选中的加密方式（v2.8.2）。注意：**不能拿 SelectedIndex 当枚举值**，
        /// 这里同样走反查，避免以后下拉顺序调整时悄悄错位。
        /// </summary>
        private FtpsEncryptionMode SelectedFtpsMode
        {
            get
            {
                int i = _cmbEncryption.SelectedIndex;
                if (i < 0 || i >= EnumText.FtpsEncryptionModeOptions.Length) return FtpsEncryptionMode.Explicit;
                return EnumText.FtpsEncryptionModeOptions[i];
            }
        }

        /// <summary>
        /// 「加密方式」只在 FTPS 时出现（v2.8.2）。
        /// 它跟「根路径」同一行、占右半边 —— 所以这里**只藏控件、不动行高**：
        /// 这一行还有根路径要用，把行高收成 0 会把根路径一起压没。
        /// </summary>
        private void SetEncryptionVisible(bool visible)
        {
            _lblEncryption.Visible = visible;
            _cmbEncryption.Visible = visible;
        }

        /// <summary>切换类型/加密方式时更新「根路径」说明与默认端口提示，避免填错语义</summary>
        private void OnTypeChanged()
        {
            RemoteServerType type = SelectedType;
            bool isFtps = type == RemoteServerType.Ftps;
            SetEncryptionVisible(isFtps);

            int def = EnumText.DefaultPort(type, SelectedFtpsMode);

            string rootText = type == RemoteServerType.Smb
                ? "填共享名（如 share，可带子目录 share\\data）；规则的远程路径填它下面的相对路径"
                : "填起始目录（可空，如 /data）；规则的远程路径填它下面的相对路径";

            string modeText = string.Empty;
            if (isFtps)
            {
                // 端口默认值上面已经说过一次，这里只解释两种模式的区别（否则「21」会连说两遍）
                modeText = string.Format("　加密方式：{0}。",
                    SelectedFtpsMode == FtpsEncryptionMode.Implicit
                        ? "隐式 = 连接即 TLS（多为 990 或非标端口）"
                        : "显式 = 先明文再 AUTH TLS（多为 21）");
            }

            _lblRootHint.Text = string.Format("根路径：{0}。端口留空表示按类型默认值 {1}。{2}",
                rootText, def, modeText);

            if (string.IsNullOrWhiteSpace(_txtPort.Text))
            {
                // 端口留空 = 用该类型的默认端口（445 / 21 / 990 / 22），保存时不会写死
                _txtPort.Text = string.Empty;
            }
        }

        /// <summary>把当前输入收集成模型（不做校验）</summary>
        private RemoteServer Collect()
        {
            int port;
            int.TryParse((_txtPort.Text ?? string.Empty).Trim(), out port);

            return new RemoteServer
            {
                Id = _server.Id,
                Name = (_txtName.Text ?? string.Empty).Trim(),
                ServerType = SelectedType,
                FtpsMode = SelectedFtpsMode,
                Host = (_txtHost.Text ?? string.Empty).Trim(),
                Port = port,
                RootPath = (_txtRootPath.Text ?? string.Empty).Trim(),
                Account = (_txtAccount.Text ?? string.Empty).Trim(),
                Password = _txtPassword.Text ?? string.Empty,
                Remark = _txtRemark.Text ?? string.Empty,
                CreateTime = _server.CreateTime,
                UpdateTime = _server.UpdateTime
            };
        }

        /// <summary>
        /// 本地校验（不连网）：返回第一条错误，全部通过返回 null。
        /// 唯一性查询走数据库，所以「校验连接」前也能先挡住明显错误。
        /// </summary>
        private string ValidateInput(RemoteServer input)
        {
            if (string.IsNullOrWhiteSpace(input.Name)) return "名称不能为空";
            if (input.Host.Trim().Length == 0) return "IP / 主机不能为空";
            if (input.Account.Length == 0) return "账户不能为空";
            if (input.Password.Length == 0) return "密码不能为空";

            if ((_txtPort.Text ?? string.Empty).Trim().Length > 0)
            {
                if (input.Port <= 0 || input.Port > 65535) return "端口必须是 1 ~ 65535 之间的数字（留空表示用默认端口）";
            }
            if (input.ServerType == RemoteServerType.Smb && input.RootPath.Length == 0)
            {
                return "SMB 类型必须填写根路径（共享名）";
            }

            if (AppServices.RemoteServerRepository.ExistsName(input.Name, _isNew ? 0 : input.Id))
            {
                return string.Format("名称已被占用：{0}", input.Name);
            }
            if (AppServices.RemoteServerRepository.ExistsEndpoint(input, _isNew ? 0 : input.Id))
            {
                return string.Format("同类型、同 IP、同端口、同账户的服务器已存在（{0} {1}）",
                    input.ServerTypeText, input.EndpointText);
            }
            return null;
        }

        private void BtnOk_Click(object sender, EventArgs e)
        {
            RemoteServer input = Collect();
            string error = ValidateInput(input);
            if (error != null)
            {
                Dialogs.Warn(this, error);
                return;
            }

            try
            {
                if (_isNew)
                {
                    AppServices.RemoteServerRepository.Insert(input);
                }
                else
                {
                    AppServices.RemoteServerRepository.Update(input);
                }
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "保存失败：" + ex.Message);
                return;
            }

            Result = input;
            DialogResult = DialogResult.OK;
            Close();
        }

        private void BtnTest_Click(object sender, EventArgs e)
        {
            RemoteServer input = Collect();
            // 测试不校验唯一性（可能就是个待保存的新配置），只挡必填项
            if (string.IsNullOrWhiteSpace(input.Name)) { Dialogs.Warn(this, "请先填写名称"); return; }
            if (input.Host.Length == 0) { Dialogs.Warn(this, "请先填写 IP / 主机"); return; }
            if (input.Account.Length == 0) { Dialogs.Warn(this, "请先填写账户"); return; }
            if (input.Password.Length == 0) { Dialogs.Warn(this, "请先填写密码"); return; }

            _btnTest.Enabled = false;
            _btnOk.Enabled = false;
            _lblTestResult.ForeColor = UiTheme.TextSecondary;
            _lblTestResult.Text = "正在连接（最长 15 秒）…";
            Cursor = Cursors.WaitCursor;
            try
            {
                string error = RemoteProviderFactory.TryTest(input);
                if (error == null)
                {
                    _lblTestResult.ForeColor = UiTheme.Success;
                    _lblTestResult.Text = "连接成功：" + input.ServerTypeText + " " + input.EndpointText;
                }
                else
                {
                    // v2.8.1：错误里可能带一大段「端口上到底是什么服务」的诊断，横幅只有两行高
                    // （现场就是被截断，用户只看到半句 SSH.NET 的英文报错）。
                    // 横幅放摘要，完整内容走对话框；TryTest 同时已经把整段写进日志。
                    _lblTestResult.ForeColor = UiTheme.Danger;
                    _lblTestResult.Text = "连接失败：" + FirstLine(error);
                    Dialogs.Error(this,
                        "连接失败：" + Environment.NewLine + Environment.NewLine + error,
                        "校验连接失败");
                }
            }
            finally
            {
                Cursor = Cursors.Default;
                _btnTest.Enabled = true;
                _btnOk.Enabled = true;
            }
        }

        /// <summary>取错误的第一行做横幅摘要（太长再截一刀，横幅只有两行高）</summary>
        private static string FirstLine(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            int i = text.IndexOfAny(new[] { '\r', '\n' });
            string line = (i >= 0 ? text.Substring(0, i) : text).Trim();
            return line.Length <= 72 ? line : line.Substring(0, 72) + "…";
        }
    }
}
