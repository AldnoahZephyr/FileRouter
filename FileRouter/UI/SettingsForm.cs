using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using FileRouter.Common;
using FileRouter.Core;
using FileRouter.Core.Logging;
using FileRouter.Models;
using FileRouter.UI.Widgets;

namespace FileRouter.UI
{
    /// <summary>
    /// 参数设置页：通用 + 日志 + 安全（v2.9.2 起页签名不再带「设置」；v2.9 起日历已拆成独立页面）。
    /// v1.6：改为内嵌到主界面标签页中的可关闭页面；关闭前的「未保存」校验改由 <see cref="CanClose"/> 提供。
    /// v2.9：日历设置从这里拆出，成为【设置 → 日历设置】独立页面（<see cref="CalendarForm"/>）。
    /// </summary>
    public class SettingsForm : HostedPageForm
    {
        // ---- 通用设置 ----
        private CheckBox _chkHomeConsole;
        private CheckBox _chkHomeMonitorButton;
        private CheckBox _chkHomeManualExecute;
        /// <summary>主页任务列表按分组展示（v2.6，默认不勾选）</summary>
        private CheckBox _chkHomeGroupTasks;
        /// <summary>监控目录不存在时处理策略（v2.5.4）：自动创建 / 上溯到上级</summary>
        private ComboBox _cmbMissingDir;
        /// <summary>连续失败多少次后弹托盘提示（v2.7）</summary>
        private NumericUpDown _numFailThreshold;
        /// <summary>定时自动退出/重启是否启用</summary>
        private CheckBox _chkAutoExit;
        /// <summary>定时动作的触发时点（时分秒；ShowUpDown 才能改时分秒，日历面板只能选日期）</summary>
        private DateTimePicker _dtpAutoExit;
        /// <summary>到达时点后的动作：自动退出 / 自动重启</summary>
        private ComboBox _cmbAutoExitAction;
        private Label _lblGeneralDirty;
        private bool _generalDirty;

        // ---- 日志设置 ----
        private NumericUpDown _numFileDays;
        private NumericUpDown _numDbDays;
        private NumericUpDown _numMaxFileMB;      // v2.6.4：单个日志文件大小上限（MB）
        private NumericUpDown _numConsoleLines;
        private ComboBox _cmbLogLevel;
        private ComboBox _cmbConsoleTheme;
        private Panel _pnlThemePreview;
        private Label _lblThemePreview;
        private Label _lblLogDirty;
        private bool _logDirty;

        // ---- 安全设置 ----
        private ComboBox _cmbDeleteMode;
        private CheckBox _chkThrottle;
        private NumericUpDown _numThrottleBatch;
        private NumericUpDown _numThrottleDelay;
        private Label _lblCurrentPolicy;
        private Label _lblSecurityDirty;
        private bool _securityDirty;

        // ---- 数据备份（v2.7，安全页）----
        // v2.7.1 起暂时停用：界面与相关方法已注释，控件字段一并注释
        // private NumericUpDown _numBackupKeep;
        // private Label _lblBackupInfo;

        private bool _loading;

        public SettingsForm()
        {
            UiTheme.ApplyForm(this, "参数设置", new Size(1000, 720), true);
            StartPosition = FormStartPosition.CenterScreen;

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 1,
                Padding = new Padding(12),
                BackColor = UiTheme.FormBack
            };
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var tabs = new TabControl
            {
                Dock = DockStyle.Fill,
                Font = UiTheme.FontNormal,
                Padding = new Point(18, 6)
            };
            tabs.TabPages.Add(BuildGeneralTab());
            tabs.TabPages.Add(BuildLogTab());
            tabs.TabPages.Add(BuildSecurityTab());
            // v2.0：【通用】是参数设置的默认打开页
            // v2.9：日历设置已拆成独立菜单页（见 <see cref="CalendarForm"/>），本页不再包含日历
            tabs.SelectedIndex = 0;
            root.Controls.Add(tabs, 0, 0);

            // v1.7：去掉三个子页面共用右下角的【关闭】按钮 ——
            // 关闭本页统一走标签页上的 × 或 Ctrl+W，与其它页面保持一致。
            CancelButton = null;
            Controls.Add(root);

            Load += delegate
            {
                _loading = true;
                try
                {
                    LoadGeneralSettings();
                    LoadLogSettings();
                    LoadSecuritySettings();
                }
                finally
                {
                    _loading = false;
                }
            };
        }

        /// <summary>
        /// 宿主关闭本页标签前的校验：有未保存的修改时给出提示。
        /// 返回 false 表示用户选择「否」，取消关闭、返回继续编辑。
        /// </summary>
        public override bool CanClose()
        {
            var pending = new List<string>();
            if (_generalDirty) pending.Add("通用设置");
            if (_logDirty) pending.Add("日志");
            if (_securityDirty) pending.Add("安全设置");
            if (pending.Count == 0) return true;

            var lines = new List<string>();
            foreach (string s in pending) lines.Add("  · " + s);

            return Dialogs.ConfirmYesNo(this,
                "以下页面存在尚未保存的修改：" + Environment.NewLine +
                string.Join(Environment.NewLine, lines.ToArray()) + Environment.NewLine + Environment.NewLine +
                "确定放弃这些修改并关闭本页吗？" + Environment.NewLine +
                "（选择「否」可返回继续编辑，并记得点击对应页面的保存按钮）",
                "有未保存的修改");
        }

        #region 通用设置

        /// <summary>
        /// v2.0 新增：【通用】子页，位于日历设置之前，是参数设置的默认打开页。
        /// 只展示参数本身，不写释义。
        /// </summary>
        private TabPage BuildGeneralTab()
        {
            var page = new TabPage("通用") { BackColor = UiTheme.FormBack, Padding = new Padding(10) };

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 6
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (int i = 0; i < 6; i++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var grp = UiTheme.CreateGroup("主页");
            grp.Dock = DockStyle.Top;
            grp.AutoSize = true;
            grp.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var table = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 4
            };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (int i = 0; i < 4; i++) table.RowStyles.Add(new RowStyle(SizeType.Absolute, 40F));

            _chkHomeConsole = UiTheme.CreateCheckBox("主页展示控制台", true);
            _chkHomeConsole.Anchor = AnchorStyles.Left;          // 行内垂直居中
            table.Controls.Add(_chkHomeConsole, 0, 0);

            _chkHomeMonitorButton = UiTheme.CreateCheckBox("主页展示开始/停止监控按钮");
            _chkHomeMonitorButton.Anchor = AnchorStyles.Left;
            table.Controls.Add(_chkHomeMonitorButton, 0, 1);

            _chkHomeManualExecute = UiTheme.CreateCheckBox("主页任务列表可手动执行");
            _chkHomeManualExecute.Anchor = AnchorStyles.Left;
            table.Controls.Add(_chkHomeManualExecute, 0, 2);

            _chkHomeGroupTasks = UiTheme.CreateCheckBox("任务列表按分组展示");
            _chkHomeGroupTasks.Anchor = AnchorStyles.Left;
            table.Controls.Add(_chkHomeGroupTasks, 0, 3);

            grp.Controls.Add(table);
            layout.Controls.Add(grp, 0, 0);

            // ---- 实时监控（v2.5.4）：监控目录不存在时处理策略 ----
            var grpMonitor = UiTheme.CreateGroup("实时监控");
            grpMonitor.Dock = DockStyle.Top;
            grpMonitor.AutoSize = true;
            grpMonitor.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var monitorTable = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 1,
                Padding = new Padding(0, 6, 0, 6)
            };
            monitorTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            monitorTable.RowStyles.Add(new RowStyle(SizeType.Absolute, UiTheme.RowHeight));

            _cmbMissingDir = UiTheme.CreateComboBox(140);
            _cmbMissingDir.DropDownStyle = ComboBoxStyle.DropDownList;
            foreach (MissingDirStrategy strategy in EnumText.MissingDirStrategyOptions)
            {
                _cmbMissingDir.Items.Add(EnumText.MissingDirStrategyText(strategy));
            }

            var monitorRow = new FieldRow();
            monitorRow.Label("监控目录不存在时处理策略：").Field(_cmbMissingDir, 12)
                      .Hint("「自动创建」只在开启监控时生效；手动执行规则/任务不会创建目录。", 340, 0);
            monitorTable.Controls.Add(monitorRow, 0, 0);
            grpMonitor.Controls.Add(monitorTable);
            layout.Controls.Add(grpMonitor, 0, 1);

            // ---- 失败提示（v2.7 / B2）：连续失败多少次后弹托盘气泡 ----
            var grpNotify = UiTheme.CreateGroup("失败提示");
            grpNotify.Dock = DockStyle.Top;
            grpNotify.AutoSize = true;
            grpNotify.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var notifyTable = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 1,
                Padding = new Padding(0, 6, 0, 6)
            };
            notifyTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            notifyTable.RowStyles.Add(new RowStyle(SizeType.Absolute, UiTheme.RowHeight));

            _numFailThreshold = UiTheme.CreateNumeric(
                SettingKeys.MinNotifyFailThreshold, SettingKeys.MaxNotifyFailThreshold,
                SettingKeys.DefaultNotifyFailThreshold, 90);

            var notifyRow = new FieldRow();
            notifyRow.Label("连续失败：").Field(_numFailThreshold)
                      .Label("次后弹托盘提示")
                      .Hint("范围 1 ~ 50，默认 1（每次失败都提示）。失败本身始终写入日志，「日志查询」页可按任务汇总查看。", 420, 0);
            notifyTable.Controls.Add(notifyRow, 0, 0);
            grpNotify.Controls.Add(notifyTable);
            layout.Controls.Add(grpNotify, 0, 2);

            // ---- 自动退出/重启：到点后停止监控并退出（或退出后自动重启）----
            var grpAutoExit = UiTheme.CreateGroup("自动退出/重启");
            grpAutoExit.Dock = DockStyle.Top;
            grpAutoExit.AutoSize = true;
            grpAutoExit.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var autoExitTable = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 2,
                Padding = new Padding(0, 6, 0, 6)
            };
            autoExitTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            autoExitTable.RowStyles.Add(new RowStyle(SizeType.Absolute, UiTheme.RowHeight));
            autoExitTable.RowStyles.Add(new RowStyle(SizeType.Absolute, UiTheme.RowHeight));

            _chkAutoExit = UiTheme.CreateCheckBox("启用定时自动退出/重启");
            _chkAutoExit.Anchor = AnchorStyles.Left;
            autoExitTable.Controls.Add(_chkAutoExit, 0, 0);

            // DateTimePicker 显示时分秒：CustomFormat + ShowUpDown（日历面板只能选日期）
            _dtpAutoExit = new DateTimePicker
            {
                Format = DateTimePickerFormat.Custom,
                CustomFormat = "HH:mm:ss",
                ShowUpDown = true,
                Width = 96,
                Font = UiTheme.FontNormal
            };
            _cmbAutoExitAction = UiTheme.CreateComboBox(110);
            _cmbAutoExitAction.DropDownStyle = ComboBoxStyle.DropDownList;
            foreach (AutoExitAction a in EnumText.AutoExitActionOptions)
            {
                _cmbAutoExitAction.Items.Add(EnumText.AutoExitActionText(a));
            }

            var autoExitRow = new FieldRow();
            autoExitRow.Label("时间：").Field(_dtpAutoExit)
                      .Label("动作：").Field(_cmbAutoExitAction, 10)
                      .Hint("启用后每天到该时点会停止监控并执行所选动作；时点不能与任何启用中任务的运行区间重叠（保存时校验）。", 430, 0);
            autoExitTable.Controls.Add(autoExitRow, 0, 1);
            grpAutoExit.Controls.Add(autoExitTable);
            layout.Controls.Add(grpAutoExit, 0, 3);

            var footer = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                AutoSize = true,
                Padding = new Padding(0, 10, 0, 0)
            };
            var btnSave = UiTheme.CreateButton("保存通用设置", true, 130);
            btnSave.Click += delegate { SaveGeneralSettings(); };
            footer.Controls.Add(btnSave);

            _lblGeneralDirty = new Label
            {
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.Warning,
                AutoSize = true,
                Margin = new Padding(14, 12, 0, 0),
                Text = string.Empty
            };
            footer.Controls.Add(_lblGeneralDirty);
            layout.Controls.Add(footer, 0, 4);

            // 任一项改动即标记「有未保存的修改」
            _chkHomeConsole.CheckedChanged += delegate { MarkGeneralDirty(); };
            _chkHomeMonitorButton.CheckedChanged += delegate { MarkGeneralDirty(); };
            _chkHomeManualExecute.CheckedChanged += delegate { MarkGeneralDirty(); };
            _chkHomeGroupTasks.CheckedChanged += delegate { MarkGeneralDirty(); };
            _cmbMissingDir.SelectedIndexChanged += delegate { MarkGeneralDirty(); };
            _numFailThreshold.ValueChanged += delegate { MarkGeneralDirty(); };
            _chkAutoExit.CheckedChanged += delegate { MarkGeneralDirty(); };
            _dtpAutoExit.ValueChanged += delegate { MarkGeneralDirty(); };
            _cmbAutoExitAction.SelectedIndexChanged += delegate { MarkGeneralDirty(); };

            page.Controls.Add(layout);
            return page;
        }

        private void LoadGeneralSettings()
        {
            try
            {
                var repo = AppServices.SettingRepository;
                _chkHomeConsole.Checked = repo.HomeShowConsole;
                _chkHomeMonitorButton.Checked = repo.HomeShowMonitorButton;
                _chkHomeManualExecute.Checked = repo.HomeAllowManualExecute;
                _chkHomeGroupTasks.Checked = repo.HomeGroupTasks;

                // 监控目录缺失策略：下拉项顺序 = EnumText.MissingDirStrategyOptions；找不到就回退「上溯到上级」(下标 1)
                int strategyIndex = Array.IndexOf(EnumText.MissingDirStrategyOptions, repo.MissingWatchDirStrategy);
                _cmbMissingDir.SelectedIndex = strategyIndex < 0 ? 1 : strategyIndex;
                _numFailThreshold.Value = Clamp(repo.NotifyFailThreshold, _numFailThreshold);

                // 自动退出/重启：时点控件只显示时分秒，把配置值原样摆上去
                _chkAutoExit.Checked = repo.AutoExitEnabled;
                TimeSpan autoExitTime = repo.AutoExitTime;
                _dtpAutoExit.Value = DateTime.Today + autoExitTime;
                int actionIndex = Array.IndexOf(EnumText.AutoExitActionOptions, repo.AutoExitAction);
                _cmbAutoExitAction.SelectedIndex = actionIndex < 0 ? 0 : actionIndex;

                _generalDirty = false;
                if (_lblGeneralDirty != null) _lblGeneralDirty.Text = string.Empty;
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "加载通用设置失败：" + ex.Message);
            }
        }

        /// <summary>标记通用设置页有未保存的修改</summary>
        private void MarkGeneralDirty()
        {
            if (_loading) return;
            _generalDirty = true;
            if (_lblGeneralDirty != null) _lblGeneralDirty.Text = "（有未保存的修改）";
        }

        private void SaveGeneralSettings()
        {
            try
            {
                var repo = AppServices.SettingRepository;
                repo.HomeShowConsole = _chkHomeConsole.Checked;
                repo.HomeShowMonitorButton = _chkHomeMonitorButton.Checked;
                repo.HomeAllowManualExecute = _chkHomeManualExecute.Checked;
                repo.HomeGroupTasks = _chkHomeGroupTasks.Checked;

                // v2.5.4：监控目录不存在时处理策略（改完需要重新开始监控才生效 —— 策略在创建任务运行时时确定）
                int strategyIndex = _cmbMissingDir.SelectedIndex;
                if (strategyIndex < 0 || strategyIndex >= EnumText.MissingDirStrategyOptions.Length) strategyIndex = 1;
                repo.MissingWatchDirStrategy = EnumText.MissingDirStrategyOptions[strategyIndex];

                // v2.7：失败提示阈值（保存即生效，不需要重启）
                int threshold = (int)_numFailThreshold.Value;
                repo.NotifyFailThreshold = threshold;
                ExecutionMonitor.SetThreshold(threshold);

                // 自动退出/重启：启用时先校验时点不与任何**启用中**任务的运行区间重叠。
                // 校验放在写库**之前** —— 校验不过就一个字都不落库，界面上还停着用户刚改的值，
                // 改完时点再保存即可；反面做法是「先存了再提示」，会让非法配置真正生效到下一次重启。
                TimeSpan autoExitTime = _dtpAutoExit.Value.TimeOfDay;
                if (_chkAutoExit.Checked)
                {
                    string conflict = AutoExitService.FindConflictingTask(
                        AppServices.TaskRepository.GetAll(), autoExitTime);
                    if (conflict != null)
                    {
                        Dialogs.Warn(this,
                            string.Format("所设时点 {0:hh\\:mm\\:ss} 落在启用中的任务【{1}】的运行区间内，不能保存。" + Environment.NewLine +
                                          Environment.NewLine +
                                          "请先调整该任务的运行区间，或换一个不与任何任务重叠的时点。",
                                          autoExitTime, conflict),
                            "无法保存");
                        return;
                    }
                }
                repo.AutoExitEnabled = _chkAutoExit.Checked;
                repo.AutoExitTime = autoExitTime;
                int actionIdx = _cmbAutoExitAction.SelectedIndex;
                repo.AutoExitAction = actionIdx >= 0 && actionIdx < EnumText.AutoExitActionOptions.Length
                    ? EnumText.AutoExitActionOptions[actionIdx]
                    : AutoExitAction.Exit;

                _generalDirty = false;
                if (_lblGeneralDirty != null) _lblGeneralDirty.Text = string.Empty;

                // 通知主页立即按新开关重排（控制台 / 开始-停止监控按钮 / 任务列表手动执行）
                AppServices.RaiseHomeSettingsChanged();

                int savedActionIdx = _cmbAutoExitAction.SelectedIndex < 0 ? 0 : _cmbAutoExitAction.SelectedIndex;
                LogService.Info("通用设置已更新：主页控制台 {0}，监控按钮 {1}，任务列表手动执行 {2}，分组展示 {3}，监控目录缺失策略 {4}，自动退出/重启 {5}",
                    _chkHomeConsole.Checked ? "显示" : "隐藏",
                    _chkHomeMonitorButton.Checked ? "显示" : "隐藏",
                    _chkHomeManualExecute.Checked ? "允许" : "不允许",
                    _chkHomeGroupTasks.Checked ? "开启" : "关闭",
                    EnumText.MissingDirStrategyText(EnumText.MissingDirStrategyOptions[strategyIndex]),
                    _chkAutoExit.Checked
                        ? string.Format("启用，{0}，每日 {1:hh\\:mm\\:ss}",
                            EnumText.AutoExitActionText(EnumText.AutoExitActionOptions[savedActionIdx]),
                            _dtpAutoExit.Value.TimeOfDay)
                        : "未启用");
                Dialogs.Info(this, "保存成功。", "提示");
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "保存失败：" + ex.Message);
            }
        }

        #endregion

        #region 日志设置

        private TabPage BuildLogTab()
        {
            // v2.9.2：页签名「日志设置」改为「日志」（用户口径：子页面名字不带「设置」二字，
            // 因为整页本身已经叫「参数设置 / 设置」了）。按钮仍叫「保存日志设置」，语义更明确。
            var page = new TabPage("日志") { BackColor = UiTheme.FormBack, Padding = new Padding(16) };

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 3,
                // v2.6.4：新增「单个日志文件上限」一行 → 8 行变 9 行
                RowCount = 9
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190F));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150F));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (int i = 0; i < 9; i++) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46F));

            // 系统日志保留天数（0 = 永久保留，不自动清理）
            AddRow(layout, 0, "系统日志保留天数：",
                _numDbDays = UiTheme.CreateNumeric(0, 100000, 60, 120),
                "数据库日志表（RouteLog，即【日志查询】中的数据）的记录保留天数，范围 0 ~ 100000，默认 60；填 0 表示永久保留、不自动清理。");

            // 日志文件保留天数（0 = 永久保留，不自动清理）
            AddRow(layout, 1, "日志文件保留天数：",
                _numFileDays = UiTheme.CreateNumeric(0, 100000, 60, 120),
                "系统路径（运行目录\\Logs）下的 .log 日志文件保留天数，范围 0 ~ 100000，默认 60；填 0 表示永久保留、不自动清理。");

            // 单个日志文件大小上限（v2.6.4）
            AddRow(layout, 2, "单个日志文件上限：",
                _numMaxFileMB = UiTheme.CreateNumeric(
                    SettingKeys.MinLogMaxFileSizeMB, SettingKeys.MaxLogMaxFileSizeMB,
                    SettingKeys.DefaultLogMaxFileSizeMB, 120),
                "单位 MB，范围 10 ~ 500，默认 100。单个日志文件写满后自动顺延到「当天日期.1.log」继续写"
                + "（如 20261018.log → 20261018.1.log），仍按天分文件，不影响保留天数清理。");

            // 日志级别（默认 Info；关闭页签等常规操作走 Debug，默认不写文件）
            _cmbLogLevel = UiTheme.CreateComboBox(120);
            foreach (string name in LogService.LevelNames) _cmbLogLevel.Items.Add(name);
            _cmbLogLevel.SelectedIndex = LogService.IndexOfLevel(LogService.DefaultLevelName);
            AddRow(layout, 3, "日志级别：", _cmbLogLevel,
                "写入日志文件与主界面【控制台】的最低级别，默认 Info；选 Debug / Trace 会记录更多细节（日志文件增长更快）。");

            // 控制台行数
            AddRow(layout, 4, "控制台显示行数：",
                _numConsoleLines = UiTheme.CreateNumeric(1, 50000, 5000, 120),
                "主界面控制台最多保留的日志行数，范围 1 ~ 50000，默认 5000 行。");

            // 控制台配色
            _cmbConsoleTheme = UiTheme.CreateComboBox(170);
            foreach (ConsoleTheme t in ConsoleThemes.All) _cmbConsoleTheme.Items.Add(t.Name);
            _cmbConsoleTheme.SelectedIndexChanged += delegate { ApplyThemePreview(); };
            AddRow(layout, 5, "控制台配色：", _cmbConsoleTheme,
                "主界面【控制台】的显示配色。选择后在下方即时预览，点【保存日志设置】后才真正应用到主界面（放弃修改不会改变现有配色）。");

            // 配色预览（需要容纳 3 行示例日志，单独调高该行）
            layout.RowStyles[6] = new RowStyle(SizeType.Absolute, 78F);
            _pnlThemePreview = new Panel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 4, 0, 4),
                Padding = new Padding(10, 6, 10, 6)
            };
            _lblThemePreview = new Label
            {
                Dock = DockStyle.Fill,
                Font = UiTheme.FontConsole,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoSize = false
            };
            _pnlThemePreview.Controls.Add(_lblThemePreview);
            layout.Controls.Add(_pnlThemePreview, 0, 6);
            layout.SetColumnSpan(_pnlThemePreview, 3);

            // 操作按钮
            var btnPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(0, 10, 0, 0)
            };
            var btnSaveLog = UiTheme.CreateButton("保存日志设置", true, 130);
            btnSaveLog.Click += delegate { SaveLogSettings(); };
            btnPanel.Controls.Add(btnSaveLog);

            var btnOpenDir = UiTheme.CreateButton("打开日志目录", false, 130);
            btnOpenDir.Click += delegate
            {
                try { FileUtil.OpenDirectory(AppPaths.LogDir); }
                catch (Exception ex) { Dialogs.Error(this, "打开目录失败：" + ex.Message); }
            };
            btnPanel.Controls.Add(btnOpenDir);

            var btnClean = UiTheme.CreateDangerButton("立即清理", 110);
            btnClean.Click += delegate
            {
                try
                {
                    string msg = AppServices.Cleanup.Cleanup();
                    Dialogs.Info(this, msg);
                }
                catch (Exception ex)
                {
                    Dialogs.Error(this, "清理失败：" + ex.Message);
                }
            };
            btnPanel.Controls.Add(btnClean);
            _lblLogDirty = new Label
            {
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.Warning,
                AutoSize = true,
                Margin = new Padding(14, 15, 0, 0),
                Text = string.Empty
            };
            btnPanel.Controls.Add(_lblLogDirty);
            layout.Controls.Add(btnPanel, 0, 7);
            layout.SetColumnSpan(btnPanel, 3);

            // 任一项改动即标记“有未保存的修改”
            _numFileDays.ValueChanged += delegate { MarkLogDirty(); };
            _numDbDays.ValueChanged += delegate { MarkLogDirty(); };
            _numMaxFileMB.ValueChanged += delegate { MarkLogDirty(); };
            _numConsoleLines.ValueChanged += delegate { MarkLogDirty(); };
            _cmbLogLevel.SelectedIndexChanged += delegate { MarkLogDirty(); };
            _cmbConsoleTheme.SelectedIndexChanged += delegate { MarkLogDirty(); };

            page.Controls.Add(layout);
            return page;
        }

        /// <summary>
        /// 往「标签 + 控件 + 提示」三列表格里加一行，并把前两列的控件统一垂直居中，
        /// 使同一行里的说明文字与输入控件落在同一条水平线上。
        /// </summary>
        private static void AddRow(TableLayoutPanel layout, int row, string caption, Control field, string hint)
        {
            Label lb = UiTheme.CreateLabel(caption);
            lb.Anchor = AnchorStyles.Left;          // 只锚左 -> 在单元格内垂直居中
            layout.Controls.Add(lb, 0, row);

            field.Anchor = AnchorStyles.Left;
            layout.Controls.Add(field, 1, row);

            layout.Controls.Add(MakeHint(hint), 2, row);
        }

        private static Label MakeHint(string text)
        {
            return new Label
            {
                Text = text,
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.TextSecondary,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            };
        }

        /// <summary>「某某：」行首说明标签，只锚左 -> 与同行的输入控件垂直居中对齐</summary>
        private static Label MakeRowCaption(string text)
        {
            Label lb = UiTheme.CreateLabel(text);
            lb.Anchor = AnchorStyles.Left;
            return lb;
        }

        private void LoadLogSettings()
        {
            try
            {
                _numFileDays.Value = Clamp(AppServices.SettingRepository.LogFileRetentionDays, _numFileDays);
                _numDbDays.Value = Clamp(AppServices.SettingRepository.LogDbRetentionDays, _numDbDays);
                _numMaxFileMB.Value = Clamp(AppServices.SettingRepository.LogMaxFileSizeMB, _numMaxFileMB);
                _numConsoleLines.Value = Clamp(AppServices.SettingRepository.ConsoleMaxLines, _numConsoleLines);

                // 日志级别（以配置表中的值为准；非法值回退默认 Info）
                _cmbLogLevel.SelectedIndex = LogService.IndexOfLevel(AppServices.SettingRepository.LogLevel);

                // 控制台配色（以配置表中的值为准；未配置时用当前生效配色）
                string key = AppServices.SettingRepository.ConsoleThemeKey;
                if (string.IsNullOrEmpty(key)) key = ConsoleThemes.Current.Key;
                _cmbConsoleTheme.SelectedIndex = ConsoleThemes.IndexOf(key);
                ApplyThemePreview();
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "加载日志设置失败：" + ex.Message);
            }
        }

        /// <summary>标记日志设置页有未保存的修改</summary>
        private void MarkLogDirty()
        {
            if (_loading) return;
            _logDirty = true;
            if (_lblLogDirty != null) _lblLogDirty.Text = "（有未保存的修改）";
        }

        /// <summary>
        /// 控制台配色：选择后只刷新**本页的预览面板**，不立刻改动主界面控制台。
        ///
        /// v2.6.3：原实现这里直接 `ConsoleThemes.SetCurrent(theme.Key)`，会触发静态 Changed
        /// → 主界面控制台立即重绘，而配置值要等点【保存日志设置】才落库。
        /// 于是「放弃修改并关闭本页」之后主界面配色已经变了，重启又变回旧配色 ——
        /// 用户看到的是「设置自己变回去了」。现在预览与实际生效彻底分开：保存时才应用全局。
        /// </summary>
        private void ApplyThemePreview()
        {
            int idx = _cmbConsoleTheme.SelectedIndex;
            if (idx < 0 || idx >= ConsoleThemes.All.Count) return;
            if (_pnlThemePreview == null || _lblThemePreview == null) return;

            ConsoleTheme theme = ConsoleThemes.All[idx];

            _pnlThemePreview.BackColor = theme.Back;
            _lblThemePreview.BackColor = theme.Back;
            _lblThemePreview.ForeColor = theme.Fore;
            _lblThemePreview.Text =
                "2026-10-01 12:00:00.1234|INFO |复制了：D:\\src\\[yyyyMMdd].zip → D:\\dst1\\[yyyyMMdd].zip" + Environment.NewLine +
                "2026-10-01 12:00:00.4567|WARN |源文件不存在，跳过：D:\\src\\missing.dat" + Environment.NewLine +
                "2026-10-01 12:00:00.7890|ERROR|规则[示例规则]执行异常：文件被占用";
        }

        private static decimal Clamp(int value, NumericUpDown num)
        {
            if (value < num.Minimum) return num.Minimum;
            if (value > num.Maximum) return num.Maximum;
            return value;
        }

        private void SaveLogSettings()
        {
            try
            {
                AppServices.SettingRepository.LogFileRetentionDays = (int)_numFileDays.Value;
                AppServices.SettingRepository.LogDbRetentionDays = (int)_numDbDays.Value;
                // v2.6.4：按 MB 存（仓储侧会再夹一次 10~500），ApplySettings 里立刻生效并触发一次检查
                AppServices.SettingRepository.LogMaxFileSizeMB = (int)_numMaxFileMB.Value;
                AppServices.SettingRepository.ConsoleMaxLines = (int)_numConsoleLines.Value;

                int levelIndex = _cmbLogLevel.SelectedIndex < 0 ? LogService.IndexOfLevel(LogService.DefaultLevelName)
                                                                 : _cmbLogLevel.SelectedIndex;
                string levelName = LogService.LevelNames[levelIndex];
                AppServices.SettingRepository.LogLevel = levelName;

                int themeIndex = _cmbConsoleTheme.SelectedIndex < 0 ? 0 : _cmbConsoleTheme.SelectedIndex;
                ConsoleTheme theme = ConsoleThemes.All[themeIndex];
                AppServices.SettingRepository.ConsoleThemeKey = theme.Key;
                ConsoleThemes.SetCurrent(theme.Key);

                AppServices.ApplySettings();
                int fileDays = (int)_numFileDays.Value;
                int dbDays = (int)_numDbDays.Value;
                _logDirty = false;
                if (_lblLogDirty != null) _lblLogDirty.Text = string.Empty;
                LogService.Info("日志设置已更新：日志文件保留 {0}，系统日志保留 {1}，日志级别 {2}，控制台 {3} 行，配色 {4}，单文件上限 {5} MB",
                    fileDays == 0 ? "永久" : fileDays + " 天",
                    dbDays == 0 ? "永久" : dbDays + " 天",
                    levelName, (int)_numConsoleLines.Value, theme.Name, (int)_numMaxFileMB.Value);
                // 保存提示只反馈结果，不再罗列具体参数内容
                Dialogs.Info(this, "保存成功。", "提示");
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "保存失败：" + ex.Message);
            }
        }

        #endregion

        #region 安全设置（删除策略 + 防误杀）

        private TabPage BuildSecurityTab()
        {
            var page = new TabPage("安全") { BackColor = UiTheme.FormBack, Padding = new Padding(10) };

            // 本页内容较高（策略 + 指纹 + 长段处置建议），加自动滚动条，
            // 保证最下方的提示信息在任何窗口高度下都能完整看到。
            var scroll = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = UiTheme.FormBack
            };

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 4
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (int i = 0; i < 4; i++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var hint = new Label
            {
                Text = "本页用于减少安全软件（亚信、深信服、火绒、Windows Defender 等）对“删除 / 移动文件”动作的误拦截。" + Environment.NewLine +
                       "调整后请点击页面下方的【保存安全设置】，保存后立即生效。",
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.TextSecondary,
                AutoSize = false,
                Dock = DockStyle.Top,
                Height = 38
            };
            layout.Controls.Add(hint, 0, 0);

            // ---------- 分组一：文件删除与移动策略 ----------
            var grpDelete = UiTheme.CreateGroup("文件删除与移动策略");
            grpDelete.Dock = DockStyle.Top;
            grpDelete.AutoSize = true;
            grpDelete.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var dt = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 3,
                RowCount = 5
            };
            dt.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140F));
            dt.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 420F));
            dt.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (int i = 0; i < 5; i++) dt.RowStyles.Add(new RowStyle(SizeType.Absolute, 42F));
            // 「节流参数」那一行要横跨说明列，避免输入框被右侧提示文字压住
            dt.RowStyles[2] = new RowStyle(SizeType.Absolute, 48F);
            // 「当前生效策略」需要显示删除与移动两行说明
            dt.RowStyles[3] = new RowStyle(SizeType.Absolute, 60F);

            // 删除方式
            // 注意：这里必须加进 dt（本分组的表格），曾经误写成 layout，
            // 导致「删除文件方式：」这个标题跑到页面上方、与右侧下拉框差了近 100px。
            dt.Controls.Add(MakeRowCaption("删除文件方式："), 0, 0);
            _cmbDeleteMode = UiTheme.CreateComboBox(300);
            _cmbDeleteMode.Anchor = AnchorStyles.Left;      // 与左侧说明文字垂直居中对齐
            _cmbDeleteMode.Items.AddRange(new object[] { "直接删除（默认）", "移入回收站（可恢复）" });
            _cmbDeleteMode.SelectedIndexChanged += delegate { UpdateDeleteUi(); };
            dt.Controls.Add(_cmbDeleteMode, 1, 0);
            dt.Controls.Add(MakeHint("被安全软件拦截时可改为「移入回收站」。"), 2, 0);

            // 删除节流开关
            dt.Controls.Add(MakeRowCaption("删除节流："), 0, 1);
            _chkThrottle = UiTheme.CreateCheckBox("启用删除节流", true);
            _chkThrottle.Anchor = AnchorStyles.Left;
            _chkThrottle.CheckedChanged += delegate { UpdateDeleteUi(); };
            dt.Controls.Add(_chkThrottle, 1, 1);
            dt.Controls.Add(MakeHint("避免出现「一秒内删除上百个文件」的爆发式特征；参数越温和越不容易被判定为异常行为。"), 2, 1);

            // 节流参数（跨 1、2 两列，右侧不再放提示文字，杜绝遮挡）
            dt.Controls.Add(MakeRowCaption("节流参数："), 0, 2);
            // 整块「每删除 [N] 个文件后，暂停 [M] 毫秒」作为一个整体在行内垂直居中：
            // 只 Anchor 到 Left（WinForms 会把控件在单元格内垂直居中），AutoSize 取实际高度；
            // 行内各控件高度不同（标签 17 / 数字框 23），标签补 3px 上边距即可与数字框居中对齐。
            var throttlePanel = new FlowLayoutPanel
            {
                Anchor = AnchorStyles.Left,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            throttlePanel.Controls.Add(new Label
            {
                Text = "每删除",
                Font = UiTheme.FontNormal,
                ForeColor = UiTheme.TextPrimary,
                AutoSize = true,
                Margin = new Padding(0, 3, 6, 0)
            });
            _numThrottleBatch = UiTheme.CreateNumeric(1, 10000, 20, 90);
            throttlePanel.Controls.Add(_numThrottleBatch);
            throttlePanel.Controls.Add(new Label
            {
                Text = "个文件后，暂停",
                Font = UiTheme.FontNormal,
                ForeColor = UiTheme.TextPrimary,
                AutoSize = true,
                Margin = new Padding(0, 3, 6, 0)
            });
            _numThrottleDelay = UiTheme.CreateNumeric(1, 10000, 150, 90);
            throttlePanel.Controls.Add(_numThrottleDelay);
            throttlePanel.Controls.Add(new Label
            {
                Text = "毫秒",
                Font = UiTheme.FontNormal,
                ForeColor = UiTheme.TextPrimary,
                AutoSize = true,
                Margin = new Padding(0, 3, 0, 0)
            });
            dt.Controls.Add(throttlePanel, 1, 2);
            dt.SetColumnSpan(throttlePanel, 2);

            // 当前生效策略
            dt.Controls.Add(MakeRowCaption("当前生效策略："), 0, 3);
            _lblCurrentPolicy = new Label
            {
                Font = UiTheme.FontBold,
                ForeColor = UiTheme.Primary,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            };
            dt.Controls.Add(_lblCurrentPolicy, 1, 3);
            dt.SetColumnSpan(_lblCurrentPolicy, 2);

            // 保存按钮
            var savePanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0)
            };
            var btnSaveSecurity = UiTheme.CreateButton("保存安全设置", true, 130);
            btnSaveSecurity.Click += delegate { SaveSecuritySettings(); };
            savePanel.Controls.Add(btnSaveSecurity);

            _lblSecurityDirty = new Label
            {
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.Warning,
                AutoSize = true,
                Margin = new Padding(14, 15, 0, 0),
                Text = string.Empty
            };
            savePanel.Controls.Add(_lblSecurityDirty);
            dt.Controls.Add(savePanel, 0, 4);
            dt.SetColumnSpan(savePanel, 3);

            // 任一项改动即标记“有未保存的修改”
            _cmbDeleteMode.SelectedIndexChanged += delegate { MarkSecurityDirty(); };
            _chkThrottle.CheckedChanged += delegate { MarkSecurityDirty(); };
            _numThrottleBatch.ValueChanged += delegate { MarkSecurityDirty(); };
            _numThrottleDelay.ValueChanged += delegate { MarkSecurityDirty(); };

            grpDelete.Controls.Add(dt);
            layout.Controls.Add(grpDelete, 0, 1);

            // ---------- 分组二：程序指纹与加白名单 ----------
            var grpFp = UiTheme.CreateGroup("程序指纹与加白名单（提交安全软件信任时需要）");
            grpFp.Dock = DockStyle.Top;
            grpFp.AutoSize = true;
            grpFp.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var fp = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 2
            };
            fp.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            fp.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));
            fp.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var fpBtns = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(0, 8, 0, 0)
            };
            var btnFp = UiTheme.CreateButton("查看程序指纹", false, 130);
            btnFp.Click += delegate
            {
                using (var dlg = new FingerprintDialog())
                {
                    dlg.ShowDialog(this);
                }
            };
            fpBtns.Controls.Add(btnFp);

            var btnOpenExeDir = UiTheme.CreateButton("打开软件目录", false, 130);
            btnOpenExeDir.Click += delegate
            {
                try { FileUtil.OpenDirectory(AppPaths.BaseDir); }
                catch (Exception ex) { Dialogs.Error(this, "打开目录失败：" + ex.Message); }
            };
            fpBtns.Controls.Add(btnOpenExeDir);

            var lblFpHint = new Label
            {
                Text = "点击左侧按钮可查看程序指纹（只读），在弹窗中一键复制后粘贴到安全软件的信任 / 白名单配置里。",
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.TextSecondary,
                AutoSize = true,
                Margin = new Padding(14, 15, 0, 0)
            };
            fpBtns.Controls.Add(lblFpHint);
            fp.Controls.Add(fpBtns, 0, 0);

            var fpNote = new Label
            {
                Text =
                    "如果确认不是病毒但被拦截，可以按下面顺序处理（从最有效到最省事）：" + Environment.NewLine +
                    "1) 代码签名：给 exe 做数字签名（购买代码签名证书或使用企业内网 CA）。这是最彻底的办法，签名后绝大多数安全软件不再拦截。" + Environment.NewLine +
                    "2) 加信任：在安全软件控制台把上面的 SHA-256 或程序路径加入「受信任程序 / 文件白名单」；也可把软件目录加入「扫描排除目录」。" + Environment.NewLine +
                    "3) 关闭该目录的勒索防护：亚信等 EDR 的「勒索软件防护 / 文件保护」策略里，可把业务目录排除在诱饵监控之外。" + Environment.NewLine +
                    "4) 本页策略：改用「移入回收站」并开启删除/移动节流；「不保留原文件」现在是直接移动（同分区只是改名），不再有“写新文件+删旧文件”的勒索特征。" + Environment.NewLine +
                    "另请注意：不要把软件放在 C:\\Users\\...\\Downloads、%TEMP%、桌面等敏感目录下运行，这类位置更容易被启发式规则关注。",
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.TextSecondary,
                // 自动换行 + 自动高度：内容较长时整段完整显示，不再被裁掉
                AutoSize = true,
                Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top,
                TextAlign = ContentAlignment.TopLeft,
                Margin = new Padding(2, 6, 2, 8)
            };
            fp.Controls.Add(fpNote, 0, 1);

            grpFp.Controls.Add(fp);
            layout.Controls.Add(grpFp, 0, 2);

            // ---------- 分组三：数据备份与恢复（v2.7 / B1）----------
            // v2.7.1 起【暂时停用】：需求方评估后认为当前用处不大，界面入口整块注释，
            // 实现（Core/BackupService.cs）与库里的 Backup.KeepCount 参数原样保留。
            // 重新启用时把本段前后的注释标记删掉即可，其余代码无需改动。
            /*
            var grpBackup = UiTheme.CreateGroup("数据备份与恢复");
            grpBackup.Dock = DockStyle.Top;
            grpBackup.AutoSize = true;
            grpBackup.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var bk = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(0, 6, 0, 6)
            };
            bk.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            bk.RowStyles.Add(new RowStyle(SizeType.Absolute, UiTheme.RowHeight + 8));
            bk.RowStyles.Add(new RowStyle(SizeType.Absolute, UiTheme.RowHeight));
            bk.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var bkBtns = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                AutoSize = true
            };
            var btnBackupNow = UiTheme.CreateButton("立即备份", true, 110);
            btnBackupNow.Click += delegate { DoBackup(); };
            var btnRestore = UiTheme.CreateButton("恢复备份", false, 110);
            btnRestore.Click += delegate { DoRestore(); };
            var btnOpenBackupDir = UiTheme.CreateButton("打开备份目录", false, 130);
            btnOpenBackupDir.Click += delegate
            {
                try
                {
                    System.IO.Directory.CreateDirectory(AppPaths.BackupDir);
                    FileUtil.OpenDirectory(AppPaths.BackupDir);
                }
                catch (Exception ex) { Dialogs.Error(this, "打开备份目录失败：" + ex.Message); }
            };
            bkBtns.Controls.Add(btnBackupNow);
            bkBtns.Controls.Add(btnRestore);
            bkBtns.Controls.Add(btnOpenBackupDir);
            bk.Controls.Add(bkBtns, 0, 0);

            var keepRow = new FieldRow();
            _numBackupKeep = UiTheme.CreateNumeric(
                SettingKeys.MinBackupKeepCount, SettingKeys.MaxBackupKeepCount,
                SettingKeys.DefaultBackupKeepCount, 90);
            _numBackupKeep.ValueChanged += delegate { SaveBackupKeepCount(); };
            keepRow.Label("保留最新：").Field(_numBackupKeep)
                   .Label("份备份")
                   .Hint("范围 1 ~ 99，默认 7。超过份数时自动删除最旧的备份包。", 360, 0);
            bk.Controls.Add(keepRow, 0, 1);

            _lblBackupInfo = new Label
            {
                Text = string.Empty,
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.TextSecondary,
                AutoSize = true,
                Margin = new Padding(2, 4, 2, 4)
            };
            bk.Controls.Add(_lblBackupInfo, 0, 2);

            grpBackup.Controls.Add(bk);
            layout.Controls.Add(grpBackup, 0, 3);
            */

            scroll.Controls.Add(layout);
            page.Controls.Add(scroll);
            return page;
        }

        private void LoadSecuritySettings()
        {
            try
            {
                var repo = AppServices.SettingRepository;
                _cmbDeleteMode.SelectedIndex = repo.DeleteUseRecycleBin ? 1 : 0;
                _chkThrottle.Checked = repo.DeleteThrottleEnabled;
                _numThrottleBatch.Value = Clamp(repo.DeleteThrottleBatch, _numThrottleBatch);
                _numThrottleDelay.Value = Clamp(repo.DeleteThrottleDelayMs, _numThrottleDelay);
                UpdateDeleteUi();

                // v2.7：备份保留份数 + 备份目录概况
                // v2.7.1 起随「数据备份与恢复」一起停用（控件与刷新方法均已注释）
                // _numBackupKeep.Value = Clamp(repo.BackupKeepCount, _numBackupKeep);
                // RefreshBackupInfo();
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "加载安全设置失败：" + ex.Message);
            }
        }

        /// <summary>根据“删除节流”开关联动节流参数控件</summary>
        private void UpdateDeleteUi()
        {
            if (_numThrottleBatch == null || _numThrottleDelay == null || _chkThrottle == null) return;
            bool on = _chkThrottle.Checked;
            _numThrottleBatch.Enabled = on;
            _numThrottleDelay.Enabled = on;

            if (_lblCurrentPolicy != null)
            {
                string mode = (_cmbDeleteMode != null && _cmbDeleteMode.SelectedIndex == 1)
                    ? "移入回收站（可恢复）" : "直接删除";
                string throttle = on
                    ? string.Format("每删除 {0} 个文件暂停 {1} 毫秒", (int)_numThrottleBatch.Value, (int)_numThrottleDelay.Value)
                    : "未启用节流";
                string moveThrottle = on
                    ? string.Format("每移动 {0} 个文件暂停 {1} 毫秒", (int)_numThrottleBatch.Value, (int)_numThrottleDelay.Value)
                    : "未启用节流";

                _lblCurrentPolicy.Text =
                    "① 删除：" + mode + "　＋　" + throttle + Environment.NewLine +
                    "② 不保留原文件：直接移动（同分区只是一次改名，不产生全量写入）　＋　" + moveThrottle;
            }
        }

        /// <summary>标记安全设置页有未保存的修改</summary>
        private void MarkSecurityDirty()
        {
            if (_loading) return;
            _securityDirty = true;
            if (_lblSecurityDirty != null) _lblSecurityDirty.Text = "（有未保存的修改）";
        }

        private void SaveSecuritySettings()
        {
            try
            {
                var repo = AppServices.SettingRepository;
                repo.DeleteUseRecycleBin = _cmbDeleteMode.SelectedIndex == 1;
                repo.DeleteThrottleEnabled = _chkThrottle.Checked;
                repo.DeleteThrottleBatch = (int)_numThrottleBatch.Value;
                repo.DeleteThrottleDelayMs = (int)_numThrottleDelay.Value;

                AppServices.ApplyDeletePolicy();

                _securityDirty = false;
                if (_lblSecurityDirty != null) _lblSecurityDirty.Text = string.Empty;

                LogService.Info("删除策略已更新：{0}", FileDeletePolicy.Description);
                LogService.Info("移动策略已更新：{0}", FileMovePolicy.Description);
                // 保存提示只反馈结果，不再罗列具体参数内容
                Dialogs.Info(this, "保存成功。", "提示");
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "保存失败：" + ex.Message);
            }
        }

        #endregion

        // ============================================================
        // v2.7.1 起【暂时停用】：数据备份与恢复（B1）
        // 需求方评估后认为当前用处不大，先把下面这组方法整体注释掉；
        // 实现（Core/BackupService.cs）与库里的 Backup.KeepCount 参数原样保留。
        // 重新启用时删掉本段前后的注释标记即可。
        // ============================================================
        /*
        #region 数据备份与恢复（v2.7 / B1）

        /// <summary>刷新「备份目录概况」那一行文字</summary>
        private void RefreshBackupInfo()
        {
            if (_lblBackupInfo == null) return;
            try
            {
                List<BackupInfo> list = BackupService.ListBackups();
                if (list.Count == 0)
                {
                    _lblBackupInfo.Text = "备份目录：" + AppPaths.BackupDir + "（暂无备份）";
                    return;
                }
                BackupInfo newest = list[0];
                _lblBackupInfo.Text = string.Format(
                    "备份目录：{0}{1}现有 {2} 份，最新：{3}（{4}，库结构 v{5}，{6}）",
                    AppPaths.BackupDir, Environment.NewLine,
                    list.Count, newest.FileName, newest.SizeText,
                    newest.SchemaVersion, newest.CreatedAtText);
            }
            catch (Exception ex)
            {
                _lblBackupInfo.Text = "读取备份列表失败：" + ex.Message;
            }
        }

        private void SaveBackupKeepCount()
        {
            if (_loading) return;
            try
            {
                AppServices.SettingRepository.BackupKeepCount = (int)_numBackupKeep.Value;
            }
            catch (Exception ex)
            {
                LogService.Warn("保存备份保留份数失败：{0}", ex.Message);
            }
        }

        private void DoBackup()
        {
            try
            {
                string path = BackupService.CreateBackup((int)_numBackupKeep.Value);
                RefreshBackupInfo();
                Dialogs.Info(this, "备份完成：" + Environment.NewLine + path, "备份完成");
            }
            catch (Exception ex)
            {
                LogService.Error(ex, "手动备份失败");
                Dialogs.Error(this, "备份失败：" + ex.Message);
            }
        }

        private void DoRestore()
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "选择要恢复的备份包";
                dlg.Filter = "备份包 (*.zip)|*.zip|所有文件 (*.*)|*.*";
                dlg.InitialDirectory = AppPaths.BackupDir;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                if (!Dialogs.ConfirmYesNo(this,
                    "恢复会用备份包里的三个数据库**覆盖当前数据**：" + Environment.NewLine +
                    System.IO.Path.GetFileName(dlg.FileName) + Environment.NewLine + Environment.NewLine +
                    "恢复前会自动把当前数据再备份一份（文件名带 before-restore）。" + Environment.NewLine +
                    "恢复完成后需要关闭并重新启动程序才生效。" + Environment.NewLine + Environment.NewLine +
                    "确定继续吗？", "确认恢复"))
                {
                    return;
                }

                try
                {
                    // 先停监控：恢复要覆盖三个库，停掉后不会再有执行线程往里写
                    try { if (AppServices.Monitor != null) AppServices.Monitor.Stop(); } catch { }
                    string msg = BackupService.Restore(dlg.FileName, (int)_numBackupKeep.Value);
                    RefreshBackupInfo();
                    Dialogs.Info(this, msg, "恢复完成");
                }
                catch (Exception ex)
                {
                    LogService.Error(ex, "恢复备份失败");
                    Dialogs.Error(this, "恢复失败：" + ex.Message);
                }
            }
        }

        #endregion
        */
    }
}
