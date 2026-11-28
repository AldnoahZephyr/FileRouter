using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;
using FileRouter.Common;
using FileRouter.Core.Logging;
using FileRouter.Data;
using FileRouter.Models;
using FileRouter.UI.Widgets;

namespace FileRouter.UI
{
    /// <summary>
    /// 日志查询页：按日期区间、任务名称、规则名称、执行来源查询路由执行记录。
    /// v1.5：导出合并为一个可下拉的按钮（默认导出当前页，下拉可选导出全部）；
    ///       每页条数移到列表最下方并改为下拉框（100/200/500/1000，可记忆）。
    /// v1.7：查询条件（含执行来源）与【查询】【重置】合并到同一行；导出改为普通按钮，
    ///       文字「导出CSV」，一键导出当前条件下的全部记录（不再有「导出当前页」）。
    /// v2.1：支持 **F5** 刷新（与【刷新】按钮等价）；任务名称 / 规则名称输入框加长（128 → 190）。
    /// v2.9.2：查询条件最前面加「业务日期 / 执行时间」切换 ——
    ///       业务日期按天（yyyy-MM-dd）；执行时间精确到秒（yyyy-MM-dd HH:mm:ss）。
    /// </summary>
    public class LogQueryForm : HostedPageForm
    {
        /// <summary>
        /// CSV 导出用的编码：**GBK（代码页 936）**，不是 UTF-8（v2.9.5 需求：Windows 上用 GBK）。
        /// </summary>
        /// <remarks>
        /// 为什么不用 UTF-8（原来的 `new UTF8Encoding(true)`，带 BOM）：
        /// · 国内现场几乎都是 **Windows + Excel 双击打开**，这一路走的是「按本地 ANSI 猜编码」，
        ///   UTF-8 的中文会整片乱码（这就是最常见的报障）；
        /// · 带 BOM 能救 Excel，但别的一些工具（老 ERP、部分 Python 脚本）会把 BOM 当成正文，
        ///   首列表头变成「\uFEFFID」，导入时报「找不到列 ID」。
        /// 用 936 两头都不踩坑。**代价**：GBK 表达不了的字符（生僻字、emoji）会变成 '?'，
        /// 路由日志的内容是路径与提示语，实际碰不到，能接受。
        /// 曝光为 public static：E2E 场景 AC 直接读它验证「真的是 GBK」，比断言源码字符串可靠。
        /// </remarks>
        public static readonly Encoding CsvEncoding = Encoding.GetEncoding(936);

        /// <summary>
        /// 导出 CSV 的表头（v2.9.6 抽成常量，E2E 直接读它验「首字段不会触发 Excel 的 SYLK 判定」）。
        /// </summary>
        /// <remarks>
        /// ⚠ 首个字段**不能写 "ID"**：Excel 打开 .csv 时先看文件头两个字节，是 "ID" 就当成
        /// **SYLK**（Excel 自己的符号链接格式）去解析，然后弹「文件格式无效 / 无法识别文件格式」。
        /// 现在叫「日志ID」，首字节是 GBK 的「日」(C8 D5)，判定不成立。
        /// 暴露成 public static 是为了让 E2E 能直接验真值，而不是去 grep 源码字符串。
        /// </remarks>
        public static readonly string CsvHeader = "日志ID,业务日期,任务名称,规则名称,执行来源,执行内容,执行时间,耗时";

        private readonly DateTimePicker _dtpFrom;
        private readonly DateTimePicker _dtpTo;
        /// <summary>日期区间按哪个字段筛（v2.9.2）：业务日期 / 执行时间</summary>
        private readonly ComboBox _cmbDateField;
        /// <summary>查询条件那一行（按日期模式重建用，见 BuildQueryRow）</summary>
        private readonly FieldRow _queryRow;
        /// <summary>
        /// 两个日期控件的**定宽宿主面板**（v2.9.2）。
        /// 为什么不直接改 DateTimePicker.Width：它自带 AutoSize 行为，切到「yyyy-MM-dd HH:mm:ss」
        /// 这种长格式后按内容自己重算宽度，设多少都会被改回去（实测 152 → 128/136，文字被裁成
        /// 「2026-10-25 00:00:0…」）。套一层定宽 Panel + Dock=Fill，宽度就由外层说了算。
        /// </summary>
        private readonly Panel _pnlFrom;
        private readonly Panel _pnlTo;
        private readonly Button _btnQuery;
        private readonly Button _btnReset;
        private readonly ComboBox _cmbTaskName;
        private readonly ComboBox _cmbRuleName;
        private readonly ComboBox _cmbSource;
        private readonly DataGridView _grid;
        private readonly PagerBar _pager;

        private readonly AutoRefresh _autoRefresh;
        private GridSorter _sorter;

        private List<RouteLogEntry> _data = new List<RouteLogEntry>();

        // 排序状态（交给数据库排序，保证分页顺序全局一致）
        private string _sortColumn = "Id";
        private bool _sortDescending = true;

        public LogQueryForm()
        {
            UiTheme.ApplyForm(this, "日志查询", new Size(1280, 740), true);
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(1000, 620);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(14, 12, 14, 12),
                BackColor = UiTheme.FormBack
            };
            // 查询条件只有一行：行高交给分组框**自适应**。
            // 曾经写死 72px，比分组框实际需要的高度小，导致里面的日期控件/下拉框底部被裁掉一截。
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            #region 查询条件（业务日期 / 任务名称 / 规则名称 / 执行来源 / 查询 / 重置 同一行）

            var grpQuery = UiTheme.CreateGroup("查询条件");
            grpQuery.Dock = DockStyle.Top;
            grpQuery.AutoSize = true;
            grpQuery.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            // 日期区间按哪个字段筛（v2.9.2）：下拉本身既是「标签」也是「切换」，
            // 省掉一个「业务日期：」标签的宽度（查询行已经排得很满）。
            _cmbDateField = UiTheme.CreateComboBox(104);
            _cmbDateField.DropDownStyle = ComboBoxStyle.DropDownList;
            foreach (LogDateField f in EnumText.LogDateFieldOptions)
            {
                _cmbDateField.Items.Add(EnumText.LogDateFieldText(f));
            }
            _cmbDateField.SelectedIndex = EnumText.LogDateFieldIndex(LogDateField.BusinessDate);

            _dtpFrom = new DateTimePicker
            {
                Format = DateTimePickerFormat.Custom,
                CustomFormat = "yyyy-MM-dd",
                Width = 112,
                Font = UiTheme.FontNormal,
                Value = DateTime.Today
            };
            _dtpTo = new DateTimePicker
            {
                Format = DateTimePickerFormat.Custom,
                CustomFormat = "yyyy-MM-dd",
                Width = 112,
                Font = UiTheme.FontNormal,
                Value = DateTime.Today
            };
            _pnlFrom = MakeDateHost(_dtpFrom, LogQueryForm.DatePickerWidthDate);
            _pnlTo = MakeDateHost(_dtpTo, LogQueryForm.DatePickerWidthDate);

            // 切换「业务日期 / 执行时间」：日期→到天、执行时间→到秒（ShowUpDown 才能改时分秒，
            // 带时间的自定义格式下日历面板只能选日期）。
            _cmbDateField.SelectedIndexChanged += delegate
            {
                ApplyDateFieldMode();
                _pager.ResetToFirstPage();
            };

            // 任务名称 / 规则名称：v2.1 起加长（128 → 190），名称稍长的任务不再只显示半截
            _cmbTaskName = UiTheme.CreateComboBox(190);
            _cmbTaskName.DropDownStyle = ComboBoxStyle.DropDown;   // 可选择，也可直接输入做模糊匹配
            _cmbRuleName = UiTheme.CreateComboBox(190);
            _cmbRuleName.DropDownStyle = ComboBoxStyle.DropDown;

            _cmbSource = UiTheme.CreateComboBox(92);
            _cmbSource.DropDownStyle = ComboBoxStyle.DropDownList;
            // v2.5.4：执行来源细分 —— 下拉项与 EnumText.ExecutionSourceFilterOptions 一一对应，
            // 顺序改动只需改那一处，界面与查询条件不会走偏。
            _cmbSource.Items.Add("全部");
            foreach (ExecutionSource src in EnumText.ExecutionSourceFilterOptions)
            {
                _cmbSource.Items.Add(EnumText.ExecutionSourceText(src));
            }
            _cmbSource.SelectedIndex = 0;

            var btnQuery = UiTheme.CreateButton("查询", true, 84);
            btnQuery.Click += delegate { _pager.ResetToFirstPage(); LoadData(); };

            var btnReset = UiTheme.CreateButton("重置", false, 84);
            btnReset.Click += delegate
            {
                _autoRefresh.Suspended = true;
                try
                {
                    _cmbDateField.SelectedIndex = EnumText.LogDateFieldIndex(LogDateField.BusinessDate);
                }
                finally
                {
                    _autoRefresh.Suspended = false;
                }
                ApplyDateFieldMode();                 // 先回到「业务日期」形态，再填默认值
                _dtpFrom.Value = DateTime.Today;
                _dtpTo.Value = DateTime.Today;
                _cmbTaskName.Text = string.Empty;
                _cmbRuleName.Text = string.Empty;
                _cmbSource.SelectedIndex = 0;
                _pager.ResetToFirstPage();
                _autoRefresh.Trigger();
            };

            _btnQuery = btnQuery;
            _btnReset = btnReset;

            // 执行来源与两个操作按钮和其它条件排在同一行（不再单独占一行、右侧留空）
            // Dock=Top（而不是 Fill）：配合上面分组框的 AutoSize，让高度由内容决定，避免底部被裁切。
            //
            // ⚠ 这一行是**按日期模式重建**的（FieldRow.Clear() 再重排），不是在原控件上改 Width：
            //   FieldRow 的列宽是「加控件那一刻」按 control.Width 定死的 Absolute 值，
            //   事后改 Width 只会让控件挤出自己的格子、和右边的标签重叠。
            _queryRow = new FieldRow(36) { Dock = DockStyle.Top };
            BuildQueryRow();

            grpQuery.Controls.Add(_queryRow);
            root.Controls.Add(grpQuery, 0, 0);

            #endregion

            #region 工具栏（导出：普通按钮，一键导出全部）

            var toolbar = new FieldRow { Dock = DockStyle.Top, Height = FieldRow.DefaultRowHeight + 8 };
            toolbar.Padding = new Padding(0, 6, 0, 2);

            var btnRefresh = UiTheme.CreateButton("刷新", false, 80);
            btnRefresh.Click += delegate { LoadData(); };
            // 刷新也支持 F5 —— 顺手把快捷键写进悬停提示，避免只能靠猜
            var tips = new ToolTip();
            tips.SetToolTip(btnRefresh, "重新查询当前条件下的日志（快捷键 F5）");

            // 「导出CSV」：普通按钮，直接导出当前查询条件下的全部记录
            var btnExport = UiTheme.CreateButton("导出CSV", false, 100);
            btnExport.Click += delegate { ExportCsv(); };

            // v2.7（B2）：按任务汇总（时间范围与当前查询条件一致）
            var btnSummary = UiTheme.CreateButton("按任务汇总", false, 110);
            btnSummary.Click += delegate { ShowTaskSummary(); };
            tips.SetToolTip(btnSummary, "按任务统计当前条件下的执行次数、处理文件数、失败次数与最近一次时间");

            toolbar.Button(btnRefresh).Button(btnExport).Button(btnSummary, 0);
            root.Controls.Add(toolbar, 0, 1);

            #endregion

            #region 列表

            var host = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.PanelBack };
            _grid = new DataGridView { Dock = DockStyle.Fill, AutoGenerateColumns = false, AllowUserToAddRows = false };
            UiTheme.StyleGrid(_grid);
            UiTheme.AttachGridMenu(_grid);

            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colId", HeaderText = "日志ID", FillWeight = 8 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colBd", HeaderText = "业务日期", FillWeight = 10 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colTask", HeaderText = "任务名称", FillWeight = 14 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colRule", HeaderText = "规则名称", FillWeight = 14 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colSrc", HeaderText = "执行来源", FillWeight = 8 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colContent", HeaderText = "执行内容", FillWeight = 34 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colTime", HeaderText = "执行时间", FillWeight = 14 });
            // 耗时（v2.9.7）：本次规则执行花了多久；老记录没有该数据，显示「-」
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colElapsed", HeaderText = "耗时", FillWeight = 7 });

            _grid.CellDoubleClick += delegate
            {
                if (_grid.CurrentRow == null) return;
                var entry = _grid.CurrentRow.Tag as RouteLogEntry;
                if (entry == null) return;
                ShowDetail(entry);
            };

            // 点击表头 -> 交给数据库重新排序（保证分页后整体顺序一致）
            _sorter = GridSort.Attach(_grid, OnSortRequested);
            GridColumnMemory.Attach(_grid, "LogQuery");              // 列宽记忆

            host.Controls.Add(_grid);
            root.Controls.Add(host, 0, 2);

            #endregion

            #region 分页条（每页条数下拉在最下方）

            _pager = new PagerBar(AppServices.SettingRepository.LogQueryPageSize);
            _pager.PageChanged += delegate { LoadData(); };
            _pager.PageSizeChanged += delegate(int size)
            {
                try { AppServices.SettingRepository.LogQueryPageSize = size; }
                catch { }
            };
            root.Controls.Add(_pager, 0, 3);

            #endregion

            Controls.Add(root);

            // 查询条件变化后自动刷新查询结果（带 300ms 防抖），并回到第 1 页
            _autoRefresh = new AutoRefresh(delegate { _pager.ResetToFirstPage(); LoadData(); });
            _autoRefresh.Bind(_cmbDateField, _dtpFrom, _dtpTo, _cmbTaskName, _cmbRuleName, _cmbSource);

            Load += delegate
            {
                LoadComboData();
                LoadData();
            };
            FormClosed += delegate { _autoRefresh.Dispose(); };
            Disposed += delegate { _autoRefresh.Dispose(); };
        }

        private void LoadComboData()
        {
            _autoRefresh.Suspended = true;
            try
            {
                _cmbTaskName.Items.Clear();
                foreach (string s in AppServices.LogRepository.GetDistinctTaskNames()) _cmbTaskName.Items.Add(s);
                _cmbRuleName.Items.Clear();
                foreach (string s in AppServices.LogRepository.GetDistinctRuleNames()) _cmbRuleName.Items.Add(s);
            }
            catch { }
            finally
            {
                _autoRefresh.Suspended = false;
            }
        }

        /// <summary>点击表头：记录排序字段并重新查询（保持当前页码）</summary>
        private void OnSortRequested(string columnName, bool descending)
        {
            _sortColumn = MapSortColumn(columnName);
            _sortDescending = descending;
            LoadData();
        }

        /// <summary>
        /// 网格列名 -> 数据库排序字段（v2.6.3 补齐）。
        ///
        /// ⚠ 少了这一层转换时，GridSort 回调传来的是**网格列名**（colBd / colTask / …），
        ///   而 <see cref="RouteLogRepository.QueryCondition.SortColumn"/> 的白名单只认**数据库列名**，
        ///   两套命名零交集 —— 除初始值 "Id" 外全部落 default，即「点任何表头都按 Id 排」：
        ///   箭头亮了、列表也重新查了，顺序却与所点列无关（导出的 CSV 也复用这个错误排序）。
        /// </summary>
        private static string MapSortColumn(string gridColumn)
        {
            switch (gridColumn)
            {
                case "colId": return "Id";
                case "colBd": return "BusinessDate";
                case "colTask": return "TaskName";
                case "colRule": return "RuleName";
                case "colSrc": return "ExecutionSource";
                case "colContent": return "Content";
                case "colTime": return "ExecTime";
                case "colElapsed": return "ElapsedMs";
                default: return null;
            }
        }

        /// <summary>
        /// F5 = 刷新（与【刷新】按钮等价）。
        ///
        /// 为什么用 ProcessCmdKey 而不是 KeyPreview + KeyDown：本页面是内嵌标签页
        /// （TopLevel=false），焦点可能落在下拉框 / 日期控件 / 表格上，
        /// KeyPreview 对这些控件不总能拿到按键；ProcessCmdKey 是命令键的统一入口，
        /// 无论焦点在哪个子控件上都能先截到 F5。
        /// </summary>
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.F5)
            {
                LoadData();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        /// <summary>
        /// 按当前选中的「业务日期 / 执行时间」切换两个日期控件的形态（v2.9.2）。
        ///
        /// · 业务日期：`yyyy-MM-dd`（日历面板可点选），宽 112；
        /// · 执行时间：`yyyy-MM-dd HH:mm:ss` + `ShowUpDown`（带时间的自定义格式下
        ///   日历面板只能选日期、没法改时分秒，所以换成上下箭头逐段调），宽 152。
        ///
        /// 从「业务日期」切到「执行时间」时顺手把区间补成 `当天 00:00:00 ~ 23:59:59`：
        /// 否则两端都停在 00:00:00，一查就是空表，看起来像是「查不到数据」的故障。
        /// </summary>
        /// <summary>「业务日期」模式下日期控件宽度（够放 yyyy-MM-dd）</summary>
        private const int DatePickerWidthDate = 112;

        /// <summary>「执行时间」模式下日期控件宽度（够放 yyyy-MM-dd HH:mm:ss）</summary>
        private const int DatePickerWidthTime = 180;

        /// <summary>把日期控件塞进一个定宽面板里（宽度由面板说了算，见 <see cref="_pnlFrom"/> 的说明）</summary>
        private static Panel MakeDateHost(DateTimePicker picker, int width)
        {
            var host = new Panel
            {
                Width = width,
                Height = picker.Height,
                Margin = new Padding(0)
            };
            picker.Dock = DockStyle.Fill;          // 宽度/高度都跟着面板走
            picker.Width = width;
            host.Controls.Add(picker);
            return host;
        }

        private void ApplyDateFieldMode()
        {
            bool byExec = EnumText.LogDateFieldAt(_cmbDateField.SelectedIndex) == LogDateField.ExecTime;
            bool wasExec = _dtpFrom.ShowUpDown;

            bool oldSuspend = _autoRefresh != null && _autoRefresh.Suspended;
            if (_autoRefresh != null) _autoRefresh.Suspended = true;                 // 改格式/改值不逐次触发查询，切完由调用方刷一次
            try
            {
                if (byExec)
                {
                    if (!wasExec)
                    {
                        DateTime day = _dtpFrom.Value.Date;
                        _dtpTo.Value = day.AddDays(1).AddSeconds(-1);
                        _dtpFrom.Value = day;
                    }
                    foreach (DateTimePicker d in new DateTimePicker[] { _dtpFrom, _dtpTo })
                    {
                        d.Format = DateTimePickerFormat.Custom;
                        d.CustomFormat = "yyyy-MM-dd HH:mm:ss";
                        d.ShowUpDown = true;
                    }

                }
                else
                {
                    foreach (DateTimePicker d in new DateTimePicker[] { _dtpFrom, _dtpTo })
                    {
                        d.ShowUpDown = false;
                        d.CustomFormat = "yyyy-MM-dd";
                    }

                    _dtpFrom.Value = _dtpFrom.Value.Date;   // 截掉时分秒，免得留下「带时间的业务日期」
                    _dtpTo.Value = _dtpTo.Value.Date;
                }
            }
            finally
            {
                if (_autoRefresh != null) _autoRefresh.Suspended = oldSuspend;
            }

            // 日期控件宽度变了 → 这一行必须按新宽度重排（列宽是加控件时定死的 Absolute 值）
            BuildQueryRow();
        }

        /// <summary>
        /// 按当前日期模式重建「查询条件」那一行（v2.9.2）。
        /// 只在「业务日期 / 执行时间」切换时调用；其余条件控件是同一批对象，重建不丢值。
        /// </summary>
        private void BuildQueryRow()
        {
            if (_queryRow == null) return;

            bool byExec = EnumText.LogDateFieldAt(_cmbDateField.SelectedIndex) == LogDateField.ExecTime;
            int width = byExec ? LogQueryForm.DatePickerWidthTime : LogQueryForm.DatePickerWidthDate;

            _queryRow.SuspendLayout();
            try
            {
                // ⚠ 顺序不能反：**先 Clear 把控件从单元格里摘下来，再改 Width**。
                //   控件还挂在旧单元格里时，TableLayoutPanel 的布局会把它拽回旧列宽
                //   （FieldRow 的列 = 加控件那一刻的 control.Width，事后改 Width 会被布局覆盖），
                //   表现就是「切到执行时间后日期框还是 112 宽、秒数被裁掉」。
                _queryRow.Clear();
                _pnlFrom.Width = width;
                _pnlTo.Width = width;

                _queryRow.Field(_cmbDateField, 8).Field(_pnlFrom, 8).Label("至").Field(_pnlTo, 12)
                         .Label("任务名称：").Field(_cmbTaskName, 12)
                         .Label("规则名称：").Field(_cmbRuleName, 12)
                         .Label("执行来源：").Field(_cmbSource, 12)
                         .Button(_btnQuery, 10)
                         .Button(_btnReset, 0);
            }
            finally
            {
                _queryRow.ResumeLayout(true);
            }
        }

        private RouteLogRepository.QueryCondition BuildCondition()
        {
            var condition = new RouteLogRepository.QueryCondition
            {
                DateField = EnumText.LogDateFieldAt(_cmbDateField.SelectedIndex),
                TaskName = _cmbTaskName.Text,
                RuleName = _cmbRuleName.Text,
                SortColumn = _sortColumn,
                SortDescending = _sortDescending
            };

            if (condition.DateField == LogDateField.ExecTime)
            {
                // 执行时间：两端都用控件里的完整值（精确到秒），仓库侧上界补 .999 保证「含这一秒」
                condition.ExecTimeFrom = _dtpFrom.Value;
                condition.ExecTimeTo = _dtpTo.Value;
            }
            else
            {
                // 业务日期：只到天，两端都含
                condition.BusinessDateFrom = _dtpFrom.Value.Date;
                condition.BusinessDateTo = _dtpTo.Value.Date;
            }

            // 第 0 项是「全部」（不筛选），其余按下标映射回 ExecutionSource
            int sourceIndex = _cmbSource.SelectedIndex - 1;
            if (sourceIndex >= 0 && sourceIndex < EnumText.ExecutionSourceFilterOptions.Length)
            {
                condition.ExecutionSource = EnumText.ExecutionSourceFilterOptions[sourceIndex];
            }

            // v2.7（A2）：值来自下拉列表时按**等值**匹配 —— 走 (BusinessDate, TaskName/ RuleName) 组合索引；
            // 手工输入的仍按「包含」模糊匹配。判定只看「文本是否恰好是下拉里的某一项」。
            condition.TaskNameExact = IsKnownComboValue(_cmbTaskName);
            condition.RuleNameExact = IsKnownComboValue(_cmbRuleName);

            return condition;
        }

        /// <summary>文本框里的值是否正好是下拉项之一（v2.7，用于决定等值还是模糊）</summary>
        private static bool IsKnownComboValue(ComboBox combo)
        {
            if (combo == null) return false;
            string text = (combo.Text ?? string.Empty).Trim();
            if (text.Length == 0) return false;
            foreach (object item in combo.Items)
            {
                if (string.Equals(Convert.ToString(item), text, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>按任务汇总（v2.7 / B2）：用当前查询条件打开汇总窗</summary>
        private void ShowTaskSummary()
        {
            try
            {
                using (var dlg = new LogSummaryForm(BuildCondition()))
                {
                    dlg.ShowDialog(this);
                }
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "按任务汇总失败：" + ex.Message);
            }
        }

        private void LoadData()
        {
            RouteLogRepository.QueryCondition condition = BuildCondition();

            try
            {
                int total = AppServices.LogRepository.Count(condition);
                _pager.SetTotal(total);

                condition.PageSize = _pager.PageSize;
                condition.Offset = _pager.Offset;
                _data = AppServices.LogRepository.Query(condition);
            }
            catch (Exception ex)
            {
                // v2.9.9：以前这里只弹窗、**不写日志** —— 生产上出现「查询失败：unable to open
                // database file」时，日志文件里一个字都没有，只能靠用户复述。现在把异常连同
                // 库文件路径一起落盘（数据库层另有更详细的现场记录）。
                LogService.Error(ex, "查询执行日志失败（库文件：{0}）", SqliteHelper.GetPath(DbKind.Record));
                Dialogs.Error(this, "查询失败：" + ex.Message);
                return;
            }

            _grid.SuspendLayout();
            _grid.Rows.Clear();
            foreach (RouteLogEntry e in _data)
            {
                string content = e.Content == null ? string.Empty : e.Content.Replace("\r\n", " ； ").Replace("\n", " ； ");
                int idx = _grid.Rows.Add(e.Id, e.BusinessDate, e.TaskName, e.RuleName,
                    e.ExecutionSourceText, content, e.ExecTimeText, e.ElapsedText);
                _grid.Rows[idx].Tag = e;
                // 「执行来源」列不再按手动/自动区别着色，统一使用常规文字色
            }
            _grid.ResumeLayout();
        }

        private void ShowDetail(RouteLogEntry entry)
        {
            var dlg = new Form();
            UiTheme.ApplyForm(dlg, "执行内容明细", new Size(820, 520), true);
            dlg.ShowInTaskbar = false;
            dlg.MinimizeBox = false;
            dlg.MaximizeBox = true;

            var text = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                Font = UiTheme.FontConsole,
                Text = string.Format(
                    "业务日期：{0}\r\n任务名称：{1}\r\n规则名称：{2}\r\n执行来源：{3}\r\n执行时间：{4}\r\n耗时：{5}\r\n\r\n---------- 执行内容 ----------\r\n{6}",
                    entry.BusinessDate, entry.TaskName, entry.RuleName, entry.ExecutionSourceText,
                    entry.ExecTimeText, entry.ElapsedText, entry.Content)
            };
            dlg.Controls.Add(text);
            dlg.ShowDialog(this);
            dlg.Dispose();
        }

        /// <summary>
        /// 导出 CSV：导出**全部符合条件的记录**（不受分页限制，按当前排序字段全量查询）。
        /// v1.7 起不再提供「导出当前页」，按钮就是普通按钮。
        /// </summary>
        private void ExportCsv()
        {
            List<RouteLogEntry> rows;
            try
            {
                // 全量：交给数据库按当前排序一次取全（PageSize = 0 表示不分页）
                RouteLogRepository.QueryCondition condition = BuildCondition();
                condition.PageSize = 0;
                rows = AppServices.LogRepository.Query(condition);
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "导出失败：" + ex.Message);
                return;
            }

            if (rows.Count == 0)
            {
                Dialogs.Info(this, "当前查询条件下没有记录，未生成文件。");
                return;
            }

            using (var dlg = new SaveFileDialog())
            {
                dlg.Title = "导出日志";
                dlg.Filter = "CSV 文件(*.csv)|*.csv";
                dlg.FileName = string.Format("路由日志_{0:yyyyMMddHHmmss}.csv", DateTime.Now);
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                try
                {
                    Cursor oldCursor = Cursor;
                    Cursor = Cursors.WaitCursor;
                    try
                    {
                        var sb = new StringBuilder();
                        sb.AppendLine(CsvHeader);
                        foreach (RouteLogEntry e in rows)
                        {
                            sb.AppendLine(string.Join(",", new string[]
                            {
                                Csv(e.Id.ToString()), Csv(e.BusinessDate), Csv(e.TaskName),
                                Csv(e.RuleName), Csv(e.ExecutionSourceText),
                                Csv(Flatten(e.Content)), Csv(e.ExecTimeText), Csv(e.ElapsedText)
                            }));
                        }

                        File.WriteAllText(dlg.FileName, sb.ToString(), CsvEncoding);
                        Dialogs.Info(this, string.Format("已导出全部 {0} 条记录：{1}", rows.Count, dlg.FileName));
                    }
                    finally
                    {
                        Cursor = oldCursor;
                    }
                }
                catch (Exception ex)
                {
                    Dialogs.Error(this, "导出失败：" + ex.Message);
                }
            }
        }

        private static string Flatten(string content)
        {
            if (string.IsNullOrEmpty(content)) return string.Empty;
            return content.Replace("\r\n", " ； ").Replace("\n", " ； ");
        }

        private static string Csv(string value)
        {
            if (string.IsNullOrEmpty(value)) return "\"\"";
            return "\"" + value.Replace("\"", "\"\"").Replace("\r", " ").Replace("\n", " ") + "\"";
        }
    }
}
