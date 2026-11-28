using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using FileRouter.Common;
using FileRouter.Core;
using FileRouter.Models;
using FileRouter.UI.Widgets;

namespace FileRouter.UI
{
    /// <summary>
    /// 监控任务新增/修改窗口。
    /// </summary>
    public class TaskEditForm : Form
    {
        /// <summary>
        /// 「时间间隔」输入控件的形式上限（= 24 小时的秒数）。
        ///
        /// 这里刻意**不再按「结束时间 - 开始时间」或按 600 秒去卡控件的 Maximum**：
        /// 控件上限一旦低于库里已存的值，重新打开编辑窗给 Value 赋值就会抛
        /// ArgumentOutOfRangeException（生产环境报过“666 的值对于 Value 无效”）。
        /// 取值范围改为在保存时做**逻辑校验**：定时方式下不得超过「结束时间 - 开始时间」。
        /// </summary>
        private const int IntervalHardMax = 86400;

        /// <summary>
        /// 业务日期偏移的上下限（v2.9.4）。控件范围与「保存时的逻辑校验」用同一对常量，
        /// 载入已有配置时按它夹取 —— 否则越界值会让编辑窗抛异常打不开（与 IntervalHardMax 同一个坑）。
        /// </summary>
        private const int BusinessDateOffsetMin = -7;
        private const int BusinessDateOffsetMax = 7;

        /// <summary>
        /// 「时段明细」里星期 / 月份多选列表的**列宽**（v2.6.2）。
        ///
        /// 按最长的一项取：月份里最长是「最后一个工作日」（7 个汉字 ≈ 90px + 勾选框 ≈ 20px），
        /// 取 118 才不会被裁成「最后一个工作…」；3 列 × 118 = 354 ≤ 右半区可用宽度（约 364），
        /// 星期 9 项正好排满 3 列 × 4 行，月份 4 项一列 4 行。
        /// </summary>
        private const int PeriodListColumnWidth = 118;

        private readonly MonitorTask _task;
        private readonly bool _isNew;
        private readonly bool _browse;
        /// <summary>是否沿用任务里已带的「时间间隔」（复制任务时 true，见构造函数说明）</summary>
        private readonly bool _keepInterval;
        /// <summary>浏览（只读）模式使用的有效业务日期：已按任务的「业务日期偏移」换算；null 表示取当前业务日期</summary>
        private readonly DateTime? _browseDate;

        private readonly TextBox _txtTaskName;
        /// <summary>分组输入框（可空，v2.6）</summary>
        private readonly TextBox _txtGroup;
        private readonly ComboBox _cmbPeriod;
        private readonly ComboBox _cmbDayMode;
        private readonly CheckedListBox _clbWeek;
        private readonly CheckedListBox _clbMonth;
        private readonly DateTimePicker _dtpStart;
        private readonly DateTimePicker _dtpEnd;
        private readonly ComboBox _cmbMonitorMode;
        private readonly NumericUpDown _numInterval;
        private readonly Label _lblIntervalCaption;
        private readonly Label _lblEndCaption;
        private readonly Label _lblIntervalHint;
        private readonly ComboBox _cmbStatus;
        /// <summary>已选规则列表（只读展示本任务引用了哪些规则）</summary>
        private readonly DataGridView _gridRules;
        /// <summary>「选择规则」按钮（打开弹窗批量挑选；浏览模式下随其它按钮一起置灰）</summary>
        private readonly Button _btnPickRules;
        /// <summary>已选规则条数提示</summary>
        private readonly Label _lblRuleCount;
        /// <summary>
        /// 本窗口内的规则引用（点【选择规则】确定后立即生效；**取消整个任务窗口时不会污染传进来的任务对象**）。
        /// 挑选与排序都在弹窗里完成，这里只负责「按这个顺序展示 + 保存」。
        /// </summary>
        private readonly List<long> _ruleIds = new List<long>();
        /// <summary>
        /// 底部按钮左侧的提示条。**只在浏览（只读）模式下显示**，用来告知「路径已按业务日期替换」；
        /// 编辑模式下隐藏（v2.4 起底部不再显示时段摘要）。
        /// </summary>
        private readonly Label _lblBrowseHint;
        private readonly CheckBox _chkAutoRunStart;
        private readonly CheckBox _chkAutoRunEnd;
        private readonly NumericUpDown _numBizOffset;
        private readonly ComboBox _cmbOffsetMode;
        /// <summary>该任务按哪套日历判断工作日（v2.9，必填，默认交易所）</summary>
        private readonly ComboBox _cmbCalendar;
        /// <summary>「日历」下拉的悬停提示（v2.9.2：说明文字不再单独占一行，与「分组」同一做法）</summary>
        private readonly ToolTip _calendarTip;
        private readonly TextBox _txtRemark;
        /// <summary>「开始时间 / 结束时间 / 时间间隔」所在的行容器，按监控方式重建</summary>
        private readonly FieldRow _timeRow;
        /// <summary>「分组」输入框的悬停提示（v2.6.2：说明文字不再单独占一行）</summary>
        private readonly ToolTip _groupTip;
        /// <summary>时间间隔相关控件的悬停提示（实时模式给「合并处理间隔」的说明；定时模式清空）</summary>
        private readonly ToolTip _intervalTip;
        /// <summary>上一次的监控方式下标：用于「切换方式时把间隔重置为该方式的默认值」</summary>
        private int _lastModeIndex;

        private Button _btnOk;
        private Button _btnCancel;

        private readonly List<RouteRule> _selectedRules = new List<RouteRule>();

        public MonitorTask Result { get; private set; }

        public TaskEditForm(MonitorTask task, bool isNew)
            : this(task, isNew, false, null, null, false)
        {
        }

        /// <param name="title">自定义窗口标题（为 null 时按新增/修改自动命名，复制任务时传入“复制任务”）</param>
        /// <param name="keepInterval">
        /// 是否沿用 <paramref name="task"/> 里已带的「时间间隔」（复制任务时必须为 true）：
        /// 复制出来的任务本身就是「新增」，若不显式说明，会被「新建任务给默认间隔」的逻辑
        /// 覆盖成 5 / 60 秒，源任务配的间隔就丢了（v2.6.2 修复）。
        /// </param>
        public TaskEditForm(MonitorTask task, bool isNew, string title, bool keepInterval = false)
            : this(task, isNew, false, null, title, keepInterval)
        {
        }

        /// <param name="browse">
        /// 浏览模式：复用本窗口但整窗只读（主界面双击任务时使用），
        /// 规则列表里的源路径会按当前业务日期替换日期通配符后展示。
        /// </param>
        public TaskEditForm(MonitorTask task, bool isNew, bool browse)
            : this(task, isNew, browse, null, null, false)
        {
        }

        /// <param name="browseDate">
        /// 浏览模式使用的有效业务日期：主界面会先按任务的「业务日期偏移」换算好再传进来，
        /// 使浏览看到的路径与实际执行使用的路径一致；为 null 时取当前业务日期。
        /// </param>
        /// <param name="title">自定义窗口标题（为 null 时按新增/修改自动命名，复制任务时传入“复制任务”）</param>
        /// <param name="keepInterval">是否沿用任务里已带的时间间隔（复制任务传 true，见上方重载说明）</param>
        public TaskEditForm(MonitorTask task, bool isNew, bool browse, DateTime? browseDate,
                            string title = null, bool keepInterval = false)
        {
            _isNew = isNew;
            _browse = browse;
            _browseDate = browseDate.HasValue ? browseDate.Value.Date : (DateTime?)null;
            _keepInterval = keepInterval;
            _task = task ?? new MonitorTask();
            Result = _task;
            if (_task.RuleIds != null) _ruleIds.AddRange(_task.RuleIds);

            string windowTitle = string.IsNullOrEmpty(title)
                ? (browse ? "浏览监控任务（只读）" : (isNew ? "新增监控任务" : "修改监控任务"))
                : title;
            // 基础信息区由 8 行压回 7 行（v2.6.2 两列并排），窗口高度同步收回 34px，
            // 让「已选规则列表」的可视高度与 v2.5.4 完全一致。
            UiTheme.ApplyForm(this, windowTitle, new Size(980, 840), true);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(16, 12, 16, 12),
                BackColor = UiTheme.FormBack
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            #region 基础信息

            var grpBase = UiTheme.CreateGroup("基础信息");
            grpBase.Dock = DockStyle.Top;
            grpBase.AutoSize = true;
            grpBase.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var baseTable = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 4,
                RowCount = 8
            };
            baseTable.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100F));
            baseTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            baseTable.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100F));
            baseTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            // 行序（v2.6.2 重排，尽量两列并排、少占纵向空间）：
            //   0 任务名称 | 分组        1 监控方式 | 日历（v2.9.2 起在这里）     2 监控时段 | 时段明细
            //   3 开始/结束时间 + 时间间隔（跨列）  4 自动执行  5 业务日期偏移
            //   6 启动状态（v2.9.2 起在这里）  7 备注（两行高）
            for (int i = 0; i < 8; i++) baseTable.RowStyles.Add(new RowStyle(SizeType.Absolute, UiTheme.RowHeight));
            // 时段明细行（星期 / 月份多选）加高；备注行加高到两行文本框的高度
            baseTable.RowStyles[2] = new RowStyle(SizeType.Absolute, 84F);
            baseTable.RowStyles[7] = new RowStyle(SizeType.Absolute, 54F);

            // ---- 第 1 行：任务名称 | 分组 ----
            baseTable.Controls.Add(RowLabel("任务名称："), 0, 0);
            _txtTaskName = UiTheme.CreateTextBox();
            _txtTaskName.Text = _task.TaskName;
            Stretch(baseTable, _txtTaskName, 1, 0);

            // 分组（v2.6，可空）：只用于主页「任务列表按分组展示」时归类，不参与任何执行逻辑。
            // 说明文字改走**悬停提示**（v2.6.2）：原先单独占一行会把整个基础信息区撑高一整行，
            // 而它只是个补充说明；这样第 1 行就是干净的「任务名称 + 分组」两列。
            baseTable.Controls.Add(RowLabel("分组："), 2, 0);
            _txtGroup = UiTheme.CreateTextBox();
            _txtGroup.MaxLength = 50;
            _txtGroup.Text = _task.GroupName;
            Stretch(baseTable, _txtGroup, 3, 0);
            _groupTip = new ToolTip();
            string groupTip = "可空；主页开启「任务列表按分组展示」时用于归类，为空归入「未分组」。";
            _groupTip.SetToolTip(_txtGroup, groupTip);

            // ---- 第 2 行：监控方式 | 日历 ----
            baseTable.Controls.Add(RowLabel("监控方式："), 0, 1);
            _cmbMonitorMode = UiTheme.CreateComboBox();
            _cmbMonitorMode.Items.AddRange(new object[] { "实时", "定时" });
            _cmbMonitorMode.SelectedIndex = (int)_task.MonitorMode;
            _cmbMonitorMode.SelectedIndexChanged += delegate
            {
                OnMonitorModeChanged();
                OnMonitorModeRulesChanged();     // v2.8：切【实时】时剔掉远程规则
            };
            Stretch(baseTable, _cmbMonitorMode, 1, 1);

            // 日历（v2.9，必填，默认交易所）：
            // 每天/每周/每月的「工作日」判断、以及业务日期偏移里的「工作日」，全部按这套日历算。
            // 交易所与银行间只在「调休上班的周末」不同，选错了任务就会在那些天多跑/漏跑。
            //
            // v2.9.2：本字段与原来放在第 7 行的「启动状态」**互换位置** ——
            //   日历影响的是「什么时候跑」，属于执行语义，应该和「监控方式」挨着看；
            //   启动状态是一个开关，沉到下面单独一行也不影响理解。
            //   原来的说明文字（「本任务的工作日按这套日历判断…」）改成**悬停提示**，
            //   否则挤在右半列会把「银行间」三个字裁掉（与「分组」的处理方式一致）。
            baseTable.Controls.Add(RowLabel("日历："), 2, 1);
            _cmbCalendar = UiTheme.CreateComboBox(120);
            foreach (CalendarKind k in EnumText.CalendarKindOptions)
            {
                _cmbCalendar.Items.Add(EnumText.CalendarKindText(k));
            }
            _cmbCalendar.SelectedIndex = EnumText.CalendarKindIndex(_task.CalendarKind);
            Stretch(baseTable, _cmbCalendar, 3, 1);
            _calendarTip = new ToolTip();
            _calendarTip.SetToolTip(_cmbCalendar,
                "本任务的「工作日」按这套日历判断（每天/每周/每月的首个工作日、业务日期偏移的工作日都算），\n可到【设置 → 日历设置】维护。交易所与银行间只在「调休上班的周末」不同。");

            // ---- 第 3 行：监控时段 | 时段明细 ----
            baseTable.Controls.Add(RowLabel("监控时段："), 0, 2);
            _cmbPeriod = UiTheme.CreateComboBox();
            _cmbPeriod.Items.AddRange(new object[] { "每天", "每周", "每月" });
            _cmbPeriod.SelectedIndex = (int)_task.PeriodType;
            _cmbPeriod.SelectedIndexChanged += delegate { OnPeriodChanged(); };
            Stretch(baseTable, _cmbPeriod, 1, 2);

            baseTable.Controls.Add(RowLabel("时段明细："), 2, 2);
            var periodPanel = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0) };

            // 三种形态（每天的自然日/工作日下拉、每周的星期多选、每月的月份多选）**同一时刻只显示一个**，
            // 所以都按 84px 的行高手工垂直居中摆放，而不是 Dock（Dock 会把它们顶到行的上沿）。
            //
            // ⚠ v2.6.2：时段明细挪到第 3 行右半区后，可用宽度从「跨 3 列」缩到一个输入列（约 360~400px），
            //   所以多选列表的宽度必须**跟着单元格走**（原来写死 620 会被裁掉），并同步缩小 ColumnWidth：
            //   月份 12 项按 4 行排 = 3 列 ≈ 300px，星期 7 项按 4 行排 = 2 列 ≈ 200px，都放得下。
            const int periodRowH = 84;
            const int weekListH = 78;

            _cmbDayMode = UiTheme.CreateComboBox(160);
            _cmbDayMode.Items.AddRange(new object[] { "自然日", "工作日" });
            _cmbDayMode.SelectedIndex = (int)_task.DayMode;
            _cmbDayMode.Width = 160;
            _cmbDayMode.Left = 0;
            _cmbDayMode.Top = (periodRowH - UiTheme.ControlHeight) / 2;

            _clbWeek = new CheckedListBox
            {
                Width = PeriodListColumnWidth * 2,
                Height = weekListH,
                Left = 0,
                Top = (periodRowH - weekListH) / 2,
                Font = UiTheme.FontNormal,
                CheckOnClick = true,
                MultiColumn = true,
                ColumnWidth = PeriodListColumnWidth,
                BorderStyle = BorderStyle.FixedSingle
            };
            foreach (int code in WeekOptions.AllCodes) _clbWeek.Items.Add(WeekOptions.GetText(code));
            for (int i = 0; i < _clbWeek.Items.Count; i++)
            {
                int code = WeekOptions.AllCodes[i];
                _clbWeek.SetItemChecked(i, _task.WeekOptionCodes.Contains(code));
            }

            _clbMonth = new CheckedListBox
            {
                Width = PeriodListColumnWidth * 3,
                Height = weekListH,
                Left = 0,
                Top = (periodRowH - weekListH) / 2,
                Font = UiTheme.FontNormal,
                CheckOnClick = true,
                MultiColumn = true,
                ColumnWidth = PeriodListColumnWidth,
                BorderStyle = BorderStyle.FixedSingle
            };
            foreach (int code in MonthOptions.AllCodes) _clbMonth.Items.Add(MonthOptions.GetText(code));
            for (int i = 0; i < _clbMonth.Items.Count; i++)
            {
                int code = MonthOptions.AllCodes[i];
                _clbMonth.SetItemChecked(i, _task.MonthOptionCodes.Contains(code));
            }

            periodPanel.Controls.Add(_clbMonth);
            periodPanel.Controls.Add(_clbWeek);
            periodPanel.Controls.Add(_cmbDayMode);
            // 宽度跟着单元格实时对齐（窗体缩放、字体变化都不会再被裁切）
            periodPanel.SizeChanged += delegate { FitPeriodLists(periodPanel); };
            baseTable.Controls.Add(periodPanel, 3, 2);

            // ---- 第 4 行：开始时间 / 结束时间 / 时间间隔（同一行，控件严格同一水平线）----
            // 两种监控方式都要展示「时间间隔」，只是语义与文案不同：
            //   实时 -> 「合并处理间隔」：该时间窗内的多次变动视为一次（悬停有说明）；
            //   定时 -> 「定时扫描间隔」：每隔多久扫一次（悬停无提示）。
            baseTable.Controls.Add(RowLabel("开始时间："), 0, 3);

            _dtpStart = CreateTimePicker(_task.StartTime);
            _dtpStart.ValueChanged += delegate { UpdateIntervalState(); };
            _dtpEnd = CreateTimePicker(_task.EndTime);
            _dtpEnd.ValueChanged += delegate { UpdateIntervalState(); };

            // 新建任务时：实时给「合并处理间隔」的默认值、定时给「定时扫描间隔」的默认值。
            // ⚠ 复制任务也走「新增」这条路（isNew=true），但它属于**带出源任务全部配置**，
            //   必须沿用源任务已经配好的间隔（_keepInterval），否则会被默认值覆盖（v2.6.2 修复）。
            int initInterval = _task.IntervalSeconds;
            if (isNew && !_keepInterval)
            {
                initInterval = _task.MonitorMode == MonitorMode.Realtime
                    ? MonitorTask.RealtimeMergeSecondsDefault
                    : MonitorTask.IntervalScanSecondsDefault;
            }
            if (initInterval <= 0) initInterval = MonitorTask.RealtimeMergeSecondsDefault;
            // 载入已有配置时**必须先把值夹到控件允许范围内**，否则给 Value 赋一个超出 Maximum 的值
            // 会直接抛 ArgumentOutOfRangeException（v2.0 的「666 秒」异常就是这么来的：控件上限写死 600，
            // 而库里存着 666，一打开编辑窗就崩）。
            if (initInterval > TaskEditForm.IntervalHardMax) initInterval = TaskEditForm.IntervalHardMax;

            _numInterval = UiTheme.CreateNumeric(1, TaskEditForm.IntervalHardMax, initInterval, 90);
            _lblIntervalCaption = UiTheme.CreateLabel("时间间隔：");
            _lblEndCaption = UiTheme.CreateLabel("结束时间：");
            _lblIntervalHint = new Label
            {
                Text = "秒",
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.TextSecondary,
                AutoSize = false,
                Width = 120,
                Height = UiTheme.ControlHeight,
                TextAlign = ContentAlignment.MiddleLeft
            };
            _intervalTip = new ToolTip();
            _lastModeIndex = _cmbMonitorMode.SelectedIndex;

            var timeRow = new FieldRow(UiTheme.RowHeight);
            _timeRow = timeRow;
            baseTable.Controls.Add(timeRow, 1, 3);
            baseTable.SetColumnSpan(timeRow, 3);

            // 自动执行开关（默认勾选）：两个勾选框同行垂直居中
            baseTable.Controls.Add(RowLabel("自动执行："), 0, 4);
            _chkAutoRunStart = UiTheme.CreateCheckBox("监控开启时自动执行", _task.AutoRunOnStart);
            _chkAutoRunEnd = UiTheme.CreateCheckBox("监控结束时自动执行", _task.AutoRunOnEnd);
            var autoRow = new FieldRow(UiTheme.RowHeight);
            autoRow.Auto(_chkAutoRunStart, 24).Auto(_chkAutoRunEnd, 0);
            baseTable.Controls.Add(autoRow, 1, 4);
            baseTable.SetColumnSpan(autoRow, 3);

            // 业务日期偏移（必填，默认 0 个自然日）
            baseTable.Controls.Add(RowLabel("业务日期偏移："), 0, 5);
            // ⚠ 与上面的「时间间隔」完全同一个坑（v2.9.4 补）：给 NumericUpDown.Value 赋一个超出
            //   [Minimum, Maximum] 的值会抛 ArgumentOutOfRangeException，编辑窗直接打不开。
            //   载入已有配置时必须先夹取。触发路径：手改库、或将来导入一份手改过的配置
            //   （正常界面输入只能到 -7~7，所以这条缺陷是「潜伏」而不是「必现」）。
            int initOffset = _task.BusinessDateOffset;
            if (initOffset < BusinessDateOffsetMin) initOffset = BusinessDateOffsetMin;
            if (initOffset > BusinessDateOffsetMax) initOffset = BusinessDateOffsetMax;

            _numBizOffset = UiTheme.CreateNumeric(BusinessDateOffsetMin, BusinessDateOffsetMax, initOffset, 90);
            _cmbOffsetMode = UiTheme.CreateComboBox(120);
            _cmbOffsetMode.Items.AddRange(new object[] { "自然日", "工作日" });
            _cmbOffsetMode.SelectedIndex = _task.BusinessDateOffsetMode == BusinessDateOffsetMode.TradingDay ? 1 : 0;
            var lblOffsetHint = new Label
            {
                Text = "个（执行时按该偏移处理业务日期，再用处理后的日期替换规则路径中的日期通配符）",
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.TextSecondary,
                AutoSize = true
            };
            var offsetRow = new FieldRow(UiTheme.RowHeight);
            offsetRow.Field(_numBizOffset, 8).Field(_cmbOffsetMode, 10).Auto(lblOffsetHint, 0);
            baseTable.Controls.Add(offsetRow, 1, 5);
            baseTable.SetColumnSpan(offsetRow, 3);

            // 启动状态（v2.9.2：与「日历」互换，从第 2 行右半区挪到这里单独一行）
            baseTable.Controls.Add(RowLabel("启动状态："), 0, 6);
            _cmbStatus = UiTheme.CreateComboBox(120);
            _cmbStatus.Items.AddRange(new object[] { "启用", "停用" });
            _cmbStatus.SelectedIndex = _task.Status == EnableStatus.Enabled ? 0 : 1;
            Stretch(baseTable, _cmbStatus, 1, 6);

            // 备注：多行框，纵向要**撑满**这一行（所以用 Dock=Fill，而不是只锚左右）。
            baseTable.Controls.Add(TopLabel("备注："), 0, 7);
            _txtRemark = UiTheme.CreateTextBox();
            _txtRemark.Dock = DockStyle.Fill;
            _txtRemark.MaxLength = 500;
            _txtRemark.Multiline = true;          // 两行高
            _txtRemark.WordWrap = true;           // 超长自动折到第二行
            _txtRemark.AcceptsReturn = true;      // v2.2：允许回车，备注重可以写多行（内容原样保留）
            _txtRemark.ScrollBars = ScrollBars.Vertical;
            _txtRemark.Text = _task.Remark;
            baseTable.Controls.Add(_txtRemark, 1, 7);
            baseTable.SetColumnSpan(_txtRemark, 3);

            grpBase.Controls.Add(baseTable);
            root.Controls.Add(grpBase, 0, 0);

            #endregion

            #region 规则设置

            var grpRules = UiTheme.CreateGroup("规则设置（点【选择规则】可批量增删）");
            grpRules.Dock = DockStyle.Fill;

            var ruleHost = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2
            };
            ruleHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            ruleHost.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // 工具行
            ruleHost.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));  // 已选规则列表

            // ---- 工具行：【选择规则】+ 已选条数 ----
            var ruleBar = new FieldRow { Dock = DockStyle.Top, Height = FieldRow.DefaultRowHeight };
            _btnPickRules = UiTheme.CreateButton("选择规则", true, 110);
            _btnPickRules.Click += delegate { PickRules(); };

            _lblRuleCount = UiTheme.CreateLabel(string.Empty);
            _lblRuleCount.Font = UiTheme.FontBold;

            ruleBar.Button(_btnPickRules, 16)
                   .Auto(_lblRuleCount, 0);
            ruleHost.Controls.Add(ruleBar, 0, 0);

            // ---- 已选规则列表（只读；挑选与勾选在【选择规则】弹窗里做）----
            var ruleGridHost = new Panel { Dock = DockStyle.Fill };
            _gridRules = new DataGridView { Dock = DockStyle.Fill, AutoGenerateColumns = false, AllowUserToAddRows = false };
            UiTheme.StyleGrid(_gridRules);
            _gridRules.Columns.Add(new DataGridViewTextBoxColumn { Name = "colName", HeaderText = "规则名称", FillWeight = 22 });
            _gridRules.Columns.Add(new DataGridViewTextBoxColumn { Name = "colC1", HeaderText = "分类一", FillWeight = 12 });
            _gridRules.Columns.Add(new DataGridViewTextBoxColumn { Name = "colC2", HeaderText = "分类二", FillWeight = 12 });
            _gridRules.Columns.Add(new DataGridViewTextBoxColumn { Name = "colType", HeaderText = "类型", FillWeight = 10 });
            _gridRules.Columns.Add(new DataGridViewTextBoxColumn { Name = "colSourceKind", HeaderText = "服务器", FillWeight = 12 });
            _gridRules.Columns.Add(new DataGridViewTextBoxColumn { Name = "colSource", HeaderText = "源路径", FillWeight = 32 });
            _gridRules.Columns.Add(new DataGridViewTextBoxColumn { Name = "colStatus", HeaderText = "规则状态", FillWeight = 12 });
            // ⚠ 这个列表**刻意不挂表头排序**（v2.6.3）：它的行顺序就是执行顺序，
            //   挂上客户端排序后只是行位置变了、_selectedRules 顺序不变 ——
            //   用户点了「规则名称」表头后会以为第 1 行最先执行，实际按另一套顺序跑，
            //   而界面上再也没有任何地方能看出真实顺序。要看执行顺序，就看这个列表的默认顺序。
            GridColumnMemory.Attach(_gridRules, "TaskEditRules");        // 列宽记忆

            // 双击某行 = 只读浏览该规则的完整配置
            _gridRules.CellDoubleClick += delegate (object s, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
                BrowseRule();
            };

            ruleGridHost.Controls.Add(_gridRules);
            ruleHost.Controls.Add(ruleGridHost, 0, 1);

            // 右键菜单（1 项）：浏览规则配置（只读）
            AttachRuleMenu();

            grpRules.Controls.Add(ruleHost);
            root.Controls.Add(grpRules, 0, 1);

            #endregion

            #region 底部

            var bottom = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                Padding = new Padding(0, 10, 0, 0)
            };
            _btnCancel = UiTheme.CreateButton("取消", false, 90);
            _btnCancel.DialogResult = DialogResult.Cancel;
            _btnOk = UiTheme.CreateButton("保存", true, 90);
            _btnOk.Click += BtnOk_Click;
            bottom.Controls.Add(_btnCancel);
            bottom.Controls.Add(_btnOk);

            _lblBrowseHint = new Label
            {
                Text = string.Empty,
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.Primary,
                AutoSize = true,
                Visible = false,                       // 只在浏览模式下才显示
                Margin = new Padding(0, 12, 12, 0)
            };
            bottom.Controls.Add(_lblBrowseHint);

            root.Controls.Add(bottom, 0, 2);

            CancelButton = _btnCancel;

            #endregion

            Controls.Add(root);

            LoadSelectedRules();
            OnPeriodChanged();
            OnMonitorModeChanged();

            if (_browse) ApplyBrowseMode();
        }

        #region 浏览（只读）模式

        /// <summary>
        /// 浏览模式：整窗控件只读；规则列表里的源路径按「有效业务日期」替换日期通配符后展示。
        /// 有效业务日期由主界面按任务的「业务日期偏移」换算好后传入，保证与执行时一致。
        /// </summary>
        private void ApplyBrowseMode()
        {
            DateTime businessDate = _browseDate.HasValue ? _browseDate.Value : AppServices.Monitor.BusinessDate;

            // 浏览模式只关心「这个任务引用了哪些规则」，列表本身就是已选规则，
            // 【选择规则】按钮会被 BrowseMode.Apply 置灰，不会误改配置。
            //
            // ⚠ 顺序（v2.6.3）：**必须先 LoadSelectedRules 再替换**。
            //   原实现先是遍历 _selectedRules 把 SourcePath 换成实际日期，紧接着调用
            //   LoadSelectedRules —— 而它的第一句就是 _selectedRules.Clear() 并重新从库里取一份
            //   未替换的规则，刚替换好的对象被整体丢弃：底部提示写着「已按业务日期替换」，
            //   列表里显示的却还是 [yyyyMMdd] 原文，排查问题时会被误导。
            LoadSelectedRules();
            foreach (RouteRule r in _selectedRules)
            {
                r.SourcePath = PathResolver.ResolveText(r.SourcePath, businessDate);
            }
            RenderSelectedRules();

            string offsetNote = _task.BusinessDateOffset == 0
                ? string.Empty
                : string.Format("（已叠加任务偏移 {0}）", _task.BusinessDateOffsetDescription);
            _lblBrowseHint.Visible = true;             // 编辑模式下隐藏（不再显示时段预览），浏览时才出现
            _lblBrowseHint.Text = string.Format(
                "浏览模式（只读）：路径中的日期通配符已按业务日期 {0:yyyy-MM-dd}{1} 替换。",
                businessDate, offsetNote);
            _lblBrowseHint.ForeColor = UiTheme.TextSecondary;

            BrowseMode.Apply(this);

            _btnOk.Text = "关闭";
            _btnOk.Enabled = true;
            _btnCancel.Visible = false;
            CancelButton = _btnOk;
        }

        #endregion

        /// <summary>已选规则列表的右键菜单（1 项）：浏览规则配置（只读）</summary>
        private void AttachRuleMenu()
        {
            var menu = UiTheme.CreateMenu();

            var miBrowse = new ToolStripMenuItem("浏览规则配置（只读）");
            miBrowse.Click += delegate { BrowseRule(); };
            menu.Items.Add(miBrowse);

            menu.Opening += delegate
            {
                miBrowse.Enabled = _gridRules.CurrentRow != null;
            };

            UiTheme.AttachGridMenu(_gridRules, menu);
        }

        /// <summary>
        /// 让「时段明细」的多选列表宽度跟着所在单元格走（v2.6.2）。
        ///
        /// 这一行改到右半区后可用宽度只剩一个输入列，写死宽度会被裁掉；
        /// 三个控件都左对齐、纵向居中，与行内其它控件保持同一水平线。
        /// </summary>
        private void FitPeriodLists(Panel host)
        {
            if (host == null || _clbWeek == null || _clbMonth == null) return;
            int w = host.ClientSize.Width;
            if (w <= 120) return;   // 布局还没算出来，等下一次 SizeChanged
            // ⚠ 顺序：先改宽度、**最后**重新下发列宽。多列 CheckedListBox 的列宽只在
            //   句柄已创建时才真正发 LB_SETCOLUMNWIDTH，所以每次尺寸变化都补发一次最稳。
            _clbWeek.Width = w;
            _clbMonth.Width = w;
            _clbWeek.ColumnWidth = PeriodListColumnWidth;
            _clbMonth.ColumnWidth = PeriodListColumnWidth;
        }

        private DateTimePicker CreateTimePicker(TimeSpan value)
        {
            var dtp = new DateTimePicker
            {
                Format = DateTimePickerFormat.Custom,
                CustomFormat = "HH:mm:ss",
                ShowUpDown = true,
                Width = 140,
                Font = UiTheme.FontNormal,
                Value = DateTime.Today.Add(value),
                Margin = new Padding(0, 2, 10, 0)
            };
            return dtp;
        }

        #region 动态联动

        private void OnPeriodChanged()
        {
            int index = _cmbPeriod.SelectedIndex;
            _cmbDayMode.Visible = index == 0;
            _clbWeek.Visible = index == 1;
            _clbMonth.Visible = index == 2;
        }

        /// <summary>
        /// v2.8：切任务类型时的规则联动 —— 「实时」只支持本地规则，选中远程规则时提示并让用户决定。
        /// 用户反悔就把下拉退回【定时】（此时按钮上的间隔语义等由 OnMonitorModeChanged 再刷一遍）。
        /// </summary>
        private void OnMonitorModeRulesChanged()
        {
            if (_browse) return;
            if (_cmbMonitorMode.SelectedIndex != 0) return;      // 定时不限制

            var remoteRules = new List<RouteRule>();
            foreach (RouteRule r in _selectedRules)
            {
                if (r.IsRemote) remoteRules.Add(r);
            }
            if (remoteRules.Count == 0) return;

            var names = new List<string>();
            foreach (RouteRule r in remoteRules) names.Add(string.Format("  · {0}（{1}）", r.RuleName, r.SourceLocationText));

            if (!Dialogs.ConfirmYesNo(this,
                "任务类型为【实时】时，只能用【本地】规则（实时监控依赖本地文件系统通知，远程源只能定时扫描）。" +
                Environment.NewLine + Environment.NewLine +
                "切换到【实时】会把这些【远程】规则从本任务中移除：" + Environment.NewLine +
                string.Join(Environment.NewLine, names.ToArray()) + Environment.NewLine + Environment.NewLine +
                "确定切换吗？",
                "实时任务不支持远程规则"))
            {
                _cmbMonitorMode.SelectedIndex = 1;               // 退回【定时】
                return;
            }

            foreach (RouteRule r in remoteRules) _ruleIds.Remove(r.Id);
            LoadSelectedRules();
        }

        private void OnMonitorModeChanged()
        {
            // 切换监控方式时，把「间隔」重置为该方式的默认值 —— 但只在用户没手工改过时才重置
            // （实时默认 5 秒 / 定时默认 60 秒；两者量级差得远，沿用旧值会明显不对劲）。
            if (_lastModeIndex != _cmbMonitorMode.SelectedIndex)
            {
                int prevDefault = _lastModeIndex == 0
                    ? MonitorTask.RealtimeMergeSecondsDefault
                    : MonitorTask.IntervalScanSecondsDefault;
                if ((int)_numInterval.Value == prevDefault)
                {
                    _numInterval.Value = _cmbMonitorMode.SelectedIndex == 0
                        ? MonitorTask.RealtimeMergeSecondsDefault
                        : MonitorTask.IntervalScanSecondsDefault;
                }
                _lastModeIndex = _cmbMonitorMode.SelectedIndex;
            }

            LayoutTimeRow();
        }

        #region 布局小工具（v2.3：保证同一行的控件落在同一条水平线上）

        /// <summary>
        /// 单行字段的行首标签：只锚左边（不锚上下），TableLayoutPanel 就会把它在单元格内
        /// **垂直居中**，与右侧的输入框 / 下拉框 / 勾选框落在同一条水平线上。
        ///
        /// 这里刻意不再用「给标签加一个手工 topMargin 去凑」的老办法：那种做法一旦
        /// 行高或字体变了就会再次错位，而且每个中文字符的基线还不一样，凑不准。
        /// </summary>
        private static Label RowLabel(string text)
        {
            Label lb = UiTheme.CreateLabel(text);
            lb.Anchor = AnchorStyles.Left;
            return lb;
        }

        /// <summary>多行字段（备注框）的行首标签：顶对齐到文本框的第一行，而不是整块居中。</summary>
        private static Label TopLabel(string text)
        {
            Label lb = UiTheme.CreateLabel(text);
            lb.Anchor = AnchorStyles.Left | AnchorStyles.Top;
            return lb;
        }

        /// <summary>
        /// 把控件放进单元格并「只锚左右」：横向铺满整列、高度保持控件自身大小、
        /// 垂直方向仍居中。单行 TextBox / ComboBox 用 Dock=Fill 会被顶到单元格上沿
        /// （它们的高度由字体决定，撑不到行高），所以这里一律用锚定而不是 Dock。
        /// </summary>
        private static void Stretch(TableLayoutPanel host, Control c, int col, int row)
        {
            c.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            host.Controls.Add(c, col, row);
        }

        #endregion

        /// <summary>
        /// 重建「开始时间 / 结束时间 / 时间间隔」这一行。
        /// 两种监控方式**都**展示时间间隔（只是文案与悬停提示不同）：
        ///   实时 → 「合并处理间隔：」+ 秒 + 悬停「该时间范围的所有变动视为同一次变动」；
        ///   定时 → 「定时扫描间隔：」+ 秒 + 无悬停提示。
        /// </summary>
        private void LayoutTimeRow()
        {
            if (_timeRow == null) return;
            bool isInterval = _cmbMonitorMode.SelectedIndex == 1;

            // 文案必须在 Field() 之前设置：FieldRow 用绝对列宽，取的是控件当时的实际宽度
            _lblIntervalCaption.Text = isInterval ? "定时扫描间隔：" : "合并处理间隔：";

            _timeRow.SuspendLayout();
            try
            {
                _timeRow.Clear();
                _timeRow.Field(_dtpStart, 18).Field(_lblEndCaption, 0)
                        .Field(_dtpEnd, 18)
                        .Field(_lblIntervalCaption, 8)
                        .Field(_numInterval, 6)
                        .Field(_lblIntervalHint, 0);
            }
            finally
            {
                _timeRow.ResumeLayout(true);
            }

            _numInterval.Visible = true;
            _lblIntervalCaption.Visible = true;
            _lblIntervalHint.Visible = true;

            // 悬停提示：定时方式下**不给提示**（看着字面就懂），实时方式下解释「为什么间隔能大于 1 秒」
            string tip = isInterval ? string.Empty : "该时间范围的所有变动视为同一次变动";
            _intervalTip.SetToolTip(_lblIntervalCaption, tip);
            _intervalTip.SetToolTip(_numInterval, tip);

            UpdateIntervalState();
        }

        private void UpdateIntervalState()
        {
            bool realtime = _cmbMonitorMode.SelectedIndex == 0;
            TimeSpan start = _dtpStart.Value.TimeOfDay;
            TimeSpan end = _dtpEnd.Value.TimeOfDay;
            double diff = (end - start).TotalSeconds;

            // 定时 + 结束时间 == 开始时间：本次只执行一次，间隔没有意义 —— 置灰并固定为 1
            if (!realtime && diff <= 0)
            {
                _numInterval.Maximum = 1;
                _numInterval.Value = 1;
                _numInterval.Enabled = false;
                _lblIntervalHint.Text = "秒（单次执行）";
                _lblIntervalHint.ForeColor = UiTheme.Warning;
                return;
            }

            _numInterval.Enabled = true;

            // 这里**只把控件上限放到足够宽的值（24 小时），不再按「结束时间 - 开始时间」或 600 秒收窄**。
            // 原因：控件上限一旦低于库里已存的值，重新打开编辑窗给 Value 赋值就会抛
            // System.ArgumentOutOfRangeException（生产环境报过“666 的值对于 Value 无效”）。
            // 「定时方式的间隔不得超过监控时长」改为**保存时**的逻辑校验（见 BtnOk_Click）。
            if (_numInterval.Maximum != IntervalHardMax) _numInterval.Maximum = IntervalHardMax;
            if (_numInterval.Value > _numInterval.Maximum) _numInterval.Value = _numInterval.Maximum;
            if (_numInterval.Value < 1) _numInterval.Value = 1;

            _lblIntervalHint.Text = "秒";
            _lblIntervalHint.ForeColor = UiTheme.TextSecondary;
        }

        #endregion

        #region 已选规则列表

        /// <summary>
        /// 装载本窗口当前的规则引用（顺序 = 执行顺序），刷到只读列表里。
        /// 批量取规则：一个任务下挂 12 条规则时，原来是 12 次 GetById
        ///（每次 3 + N 条 SQL），打开这个窗口就要开四五十次连接 —— 现在是固定的几条。
        /// </summary>
        private void LoadSelectedRules()
        {
            _selectedRules.Clear();

            if (_ruleIds.Count > 0)
            {
                var map = new Dictionary<long, RouteRule>();
                foreach (RouteRule r in AppServices.RuleRepository.GetByIds(_ruleIds)) map[r.Id] = r;

                // 按任务里配置的引用顺序展示（批量查询返回的是 Id 升序）
                foreach (long id in _ruleIds)
                {
                    RouteRule rule;
                    if (map.TryGetValue(id, out rule)) _selectedRules.Add(rule);
                }
            }

            RenderSelectedRules();
        }

        /// <summary>
        /// 只把当前 <see cref="_selectedRules"/>（按引用顺序）刷到网格上，不再重新查库。
        /// 供浏览模式「先装载、再把源路径替换成实际日期、最后重画一次」使用（v2.6.3）。
        /// </summary>
        private void RenderSelectedRules()
        {
            _gridRules.Rows.Clear();
            foreach (RouteRule r in _selectedRules)
            {
                int idx = _gridRules.Rows.Add(r.RuleName, r.Category1, r.Category2,
                    EnumText.RuleTypeText(r.RuleType), r.SourceLocationText,
                    r.SourcePath, EnumText.StatusText(r.Status));
                _gridRules.Rows[idx].Tag = r;
                UiTheme.StyleGridCell(_gridRules.Rows[idx], "colStatus",
                    r.Status == EnableStatus.Disabled ? UiTheme.Danger : UiTheme.Success,
                    r.Status == EnableStatus.Disabled);
            }

            _lblRuleCount.Text = string.Format("已选 {0} 条规则", _selectedRules.Count);
            _lblRuleCount.ForeColor = _selectedRules.Count > 0 ? UiTheme.TextPrimary : UiTheme.TextSecondary;
        }

        /// <summary>
        /// 点【选择规则】→ 弹窗批量挑选（勾选即加入本任务，取消勾选即移除）。
        /// 弹窗里已经把顺序算好（原有引用保持相对次序、新勾选的按列表顺序追加到末尾），这里直接采用。
        /// ⚠ 只改本窗口的 <see cref="_ruleIds"/>：用户取消整个任务窗口时，传进来的任务对象不会被污染。
        /// </summary>
        private void PickRules()
        {
            // 实时任务只允许本地规则，弹窗里直接把「远程」锁死（v2.8）
            using (var dlg = new RulePickerForm(_ruleIds, _cmbMonitorMode.SelectedIndex == 0))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                _ruleIds.Clear();
                _ruleIds.AddRange(dlg.SelectedIds);
                LoadSelectedRules();
            }
        }

        /// <summary>
        /// 双击某行 → 以**只读浏览**方式打开该规则的完整配置。
        /// 这里是「给任务挑规则」的地方，因此**不做日期通配符替换**（保留 [yyyyMMdd] 原文），
        /// 方便看清规则本身是怎么配的；想看实际执行路径请到主页双击规则。
        /// </summary>
        private void BrowseRule()
        {
            if (_gridRules.CurrentRow == null) return;
            var row = _gridRules.CurrentRow.Tag as RouteRule;
            if (row == null) return;

            RouteRule full = AppServices.RuleRepository.GetById(row.Id);
            if (full == null)
            {
                Dialogs.Warn(this, "该规则已被删除，列表将重新加载。");
                LoadSelectedRules();
                return;
            }

            // 最后一个参数 false = 保留通配符原文（见 RuleEditForm 的参数说明）
            using (var dlg = new RuleEditForm(full, false, null, true, null, false))
            {
                dlg.ShowDialog(this);
            }
        }

        #endregion
        private void BtnOk_Click(object sender, EventArgs e)
        {
            // 浏览（只读）模式：不做任何保存，直接关闭
            if (_browse)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }

            string name = _txtTaskName.Text.Trim();
            if (string.IsNullOrEmpty(name))
            {
                Dialogs.Warn(this, "任务名称不能为空。");
                _txtTaskName.Focus();
                return;
            }
            if (AppServices.TaskRepository.ExistsName(name, _task.Id))
            {
                Dialogs.Warn(this, "任务名称【" + name + "】已存在，请更换。");
                _txtTaskName.Focus();
                return;
            }

            int periodIndex = _cmbPeriod.SelectedIndex;
            var weekCodes = new List<int>();
            var monthCodes = new List<int>();

            if (periodIndex == 1)
            {
                foreach (int idx in _clbWeek.CheckedIndices) weekCodes.Add(WeekOptions.AllCodes[idx]);
                if (weekCodes.Count == 0)
                {
                    Dialogs.Warn(this, "监控时段为“每周”时，请至少选择一个选项。");
                    return;
                }
            }
            else if (periodIndex == 2)
            {
                foreach (int idx in _clbMonth.CheckedIndices) monthCodes.Add(MonthOptions.AllCodes[idx]);
                if (monthCodes.Count == 0)
                {
                    Dialogs.Warn(this, "监控时段为“每月”时，请至少选择一个选项。");
                    return;
                }
            }

            TimeSpan start = _dtpStart.Value.TimeOfDay;
            TimeSpan end = _dtpEnd.Value.TimeOfDay;
            if (end < start)
            {
                Dialogs.Warn(this, "结束时间不能早于开始时间。");
                _dtpEnd.Focus();
                return;
            }

            bool isInterval = _cmbMonitorMode.SelectedIndex == 1;
            int interval;
            if (!isInterval)
            {
                // 实时：「合并处理间隔」，该时间窗内的多次变动只触发一次
                interval = (int)_numInterval.Value;
                if (interval <= 0)
                {
                    Dialogs.Warn(this, "合并处理间隔必须为正整数。");
                    _numInterval.Focus();
                    return;
                }
            }
            else if (end > start)
            {
                // 定时：扫描间隔必填，且不超过 结束时间 - 开始时间
                double diff = (end - start).TotalSeconds;
                interval = (int)_numInterval.Value;
                if (interval <= 0)
                {
                    Dialogs.Warn(this, "定时扫描间隔必须为正整数。");
                    _numInterval.Focus();
                    return;
                }
                if (interval > diff)
                {
                    Dialogs.Warn(this, string.Format("定时扫描间隔不能超过 结束时间 - 开始时间（{0} 秒）。", (long)diff));
                    _numInterval.Focus();
                    return;
                }
            }
            else
            {
                // 定时 + 结束时间等于开始时间：本次只执行一次，间隔没有意义。
                // 存 0 而不是 60 —— 否则任务列表会显示「定时/60秒」，与「只执行一次」自相矛盾。
                interval = 0;
            }

            // 与「定时自动退出/重启」（参数设置 - 通用）互斥校验：
            // 任务运行区间（含两端）若压住设定的退出/重启时点，到点动作会打断正在跑的任务
            //（或与任务的开始/结束触发抢窗口），所以保存时就拦下，口径与设置侧共用
            // AutoExitService.IsTimeInTaskRange（E2E 也测它，两处不可能各写一套各偏各的）。
            var settings = AppServices.SettingRepository;
            if (settings.AutoExitEnabled &&
                AutoExitService.IsTimeInTaskRange(settings.AutoExitTime, start, end))
            {
                Dialogs.Warn(this,
                    string.Format("参数设置已启用定时{0}（每日 {1:hh\\:mm\\:ss}），该时点落在本任务的运行区间（{2:hh\\:mm\\:ss} ~ {3:hh\\:mm\\:ss}）内，无法保存。" + Environment.NewLine +
                                  Environment.NewLine +
                                  "请调整任务运行区间避开该时点，或在【参数设置 - 通用】里关闭/调整自动退出/重启。",
                                  EnumText.AutoExitActionText(settings.AutoExitAction),
                                  settings.AutoExitTime, start, end),
                    "与定时退出/重启时点冲突");
                return;
            }

            // 规则引用已在【选择规则】弹窗里定稿（顺序 = 弹窗给的顺序 = 执行顺序），
            // 这里只做校验与落库，不再二次整理。
            if (_selectedRules.Count == 0)
            {
                Dialogs.Warn(this, "请至少为该任务选择一条规则。");
                return;
            }

            // v2.8：实时任务只能用本地规则。弹窗里已经拦过一次，
            // 但「先选好远程规则、再把任务改成实时」绕得过去，所以保存时再拦一道。
            if (!isInterval)
            {
                var remoteRules = new List<string>();
                foreach (RouteRule r in _selectedRules)
                {
                    if (r.IsRemote) remoteRules.Add(string.Format("  · {0}（{1}）", r.RuleName, r.SourceLocationText));
                }
                if (remoteRules.Count > 0)
                {
                    Dialogs.Warn(this,
                        "任务类型为【实时】时，只能用【本地】规则（实时监控依赖本地文件系统通知，远程源只能定时扫描）。" +
                        Environment.NewLine + Environment.NewLine +
                        "以下已选规则是【远程】的，请取消选择，或把任务类型改成【定时】：" + Environment.NewLine +
                        string.Join(Environment.NewLine, remoteRules.ToArray()),
                        "实时任务不支持远程规则");
                    return;
                }
            }

            EnableStatus status = _cmbStatus.SelectedIndex == 0 ? EnableStatus.Enabled : EnableStatus.Disabled;

            // 停用中的任务重新启用前，检查是否引用了停用的规则
            if (status == EnableStatus.Enabled && _task.Status == EnableStatus.Disabled)
            {
                var disabled = new List<string>();
                foreach (RouteRule r in _selectedRules)
                {
                    if (r.Status == EnableStatus.Disabled) disabled.Add("  · " + r.RuleName);
                }
                if (disabled.Count > 0)
                {
                    Dialogs.Warn(this,
                        "该任务引用了以下【已停用】的规则，无法启用：" + Environment.NewLine +
                        string.Join(Environment.NewLine, disabled.ToArray()) + Environment.NewLine + Environment.NewLine +
                        "请先在【选择规则】里取消选择这些规则，或先启用对应规则。",
                        "无法启用");
                    return;
                }
            }

            // ---- 赋值与保存 ----
            _task.TaskName = name;
            _task.Remark = RemarkText.Normalize(_txtRemark.Text);
            _task.GroupName = _txtGroup.Text.Trim();
            _task.PeriodType = (PeriodType)periodIndex;
            _task.DayMode = _cmbDayMode.SelectedIndex == 0 ? DayMode.Natural : DayMode.Workday;
            _task.WeekOptionCodes = weekCodes;
            _task.MonthOptionCodes = monthCodes;
            _task.StartTime = start;
            _task.EndTime = end;
            _task.MonitorMode = isInterval ? MonitorMode.Interval : MonitorMode.Realtime;
            // 不再把 0「补」成 60：0 有明确含义（单次执行 / 未配置），
            // 展示与执行时都会各自回退到该方式的默认值。
            _task.IntervalSeconds = interval;
            _task.Status = status;
            _task.AutoRunOnStart = _chkAutoRunStart.Checked;
            _task.AutoRunOnEnd = _chkAutoRunEnd.Checked;
            _task.BusinessDateOffset = (int)_numBizOffset.Value;
            _task.BusinessDateOffsetMode = _cmbOffsetMode.SelectedIndex == 1
                ? BusinessDateOffsetMode.TradingDay
                : BusinessDateOffsetMode.NaturalDay;
            // 日历必填：下拉里没有空项，取不到时回落到交易所（默认值）
            _task.CalendarKind = EnumText.CalendarKindAt(_cmbCalendar.SelectedIndex);
            _task.RuleIds = new List<long>();
            foreach (RouteRule r in _selectedRules) _task.RuleIds.Add(r.Id);

            try
            {
                if (_isNew)
                {
                    AppServices.TaskRepository.Insert(_task);
                }
                else
                {
                    AppServices.TaskRepository.Update(_task);
                }
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "保存失败：" + ex.Message);
                return;
            }

            AppServices.Monitor.Reload();
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
