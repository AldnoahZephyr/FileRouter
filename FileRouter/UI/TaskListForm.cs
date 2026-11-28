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
    /// 监控任务设置页。
    /// v1.5：列表分页（每页条数可下拉并记忆）、选择列（点表头全选/取消全选当前页）、
    ///       批量启用/停用/删除（任一行不满足条件则整批中止）、右侧常驻「执行」按钮（选定业务日期执行该任务下全部规则）。
    /// v1.6：改为内嵌到主界面标签页中的可关闭页面（不再弹出模态窗口）。
    /// v1.7：「当前运行状态」列在未监控时写明**具体原因**（不再用「时段不含今日或已停用」这种「或」）。
    /// </summary>
    public class TaskListForm : HostedPageForm
    {
        private readonly TextBox _txtTaskName;
        /// <summary>分组筛选（v2.7，放在任务名称之前）：全部 / 未分组 / 具体分组</summary>
        private readonly ComboBox _cmbGroup;
        private readonly ComboBox _cmbStatus;
        private readonly DataGridView _grid;
        private readonly PagerBar _pager;

        private readonly AutoRefresh _autoRefresh;
        private GridSorter _sorter;
        private List<MonitorTask> _data = new List<MonitorTask>();

        /// <summary>「当前运行状态」列的定时刷新器（配置改动后无需重开窗口即可看到状态变化）</summary>
        private Timer _runtimeTimer;

        public TaskListForm()
        {
            UiTheme.ApplyForm(this, "监控任务设置", new Size(1240, 720), true);
            StartPosition = FormStartPosition.CenterScreen;

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(14, 12, 14, 12),
                BackColor = UiTheme.FormBack
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            #region 查询条件

            var grpQuery = UiTheme.CreateGroup("查询条件");
            grpQuery.Dock = DockStyle.Top;
            grpQuery.AutoSize = true;
            grpQuery.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var queryRow = new FieldRow { Dock = DockStyle.Top, Height = FieldRow.DefaultRowHeight };

            _txtTaskName = UiTheme.CreateTextBox(200);
            _cmbGroup = UiTheme.CreateComboBox(140);
            _cmbGroup.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbGroup.Items.Add(GroupFilterAll);
            _cmbGroup.SelectedIndex = 0;
            _cmbStatus = UiTheme.CreateComboBox(110);
            _cmbStatus.Items.AddRange(new object[] { "全部", "启用", "停用" });
            _cmbStatus.SelectedIndex = 0;

            var btnQuery = UiTheme.CreateButton("查询", true, 90);
            btnQuery.Click += delegate { ReloadFirstPage(); };

            var btnReset = UiTheme.CreateButton("重置", false, 90);
            btnReset.Click += delegate
            {
                _cmbGroup.SelectedIndex = 0;
                _txtTaskName.Text = string.Empty;
                _cmbStatus.SelectedIndex = 0;
                ReloadFirstPage();
            };

            // 标签、输入框、下拉框与按钮统一垂直居中 -> 落在同一条水平线上
            // v2.7：分组放在**任务名称之前**（先按分组缩小范围、再按名称找，符合「分组 → 名称」的层级直觉）
            queryRow.Label("分组：").Field(_cmbGroup)
                    .Label("任务名称：").Field(_txtTaskName)
                    .Label("状态：").Field(_cmbStatus)
                    .Button(btnQuery).Button(btnReset);

            grpQuery.Controls.Add(queryRow);
            root.Controls.Add(grpQuery, 0, 0);

            #endregion

            #region 工具栏（执行按钮始终靠最右）

            var toolbar = new FieldRow { Dock = DockStyle.Top, Height = FieldRow.DefaultRowHeight + 8 };
            toolbar.Padding = new Padding(0, 6, 0, 2);

            var btnAdd = UiTheme.CreateButton("新增任务", true, 100);
            // 【复制任务】固定放在【新增任务】与【修改任务】之间：三个「增/改」动作连在一起，符合操作直觉
            var btnCopy = UiTheme.CreateButton("复制任务", false, 100);
            var btnEdit = UiTheme.CreateButton("修改任务", false, 100);
            // 「批量」二字已去掉（按钮名即操作名，更简洁）；对勾选行生效、未勾选时对当前行生效，
            // 这一点改用浮动提示说明，不占用按钮宽度。
            var btnEnable = UiTheme.CreateButton("启用", false, 84);
            var btnDisable = UiTheme.CreateButton("停用", false, 84);
            var btnDelete = UiTheme.CreateDangerButton("删除", 84);
            var btnRefresh = UiTheme.CreateButton("刷新", false, 80);
            var btnExecute = UiTheme.CreateAccentButton("执行", UiTheme.Primary, 104, 34);
            btnExecute.ForeColor = Color.White;

            var tips = new ToolTip();
            tips.SetToolTip(btnCopy, "复制任务：除任务名称外，其余配置（时段、方式、偏移、日历、规则）全部带出，确认后另存为新任务");
            tips.SetToolTip(btnEnable, "启用任务：对勾选的多行生效；未勾选时对当前行生效");
            tips.SetToolTip(btnDisable, "停用任务：对勾选的多行生效；未勾选时对当前行生效");
            tips.SetToolTip(btnDelete, "删除任务：对勾选的多行生效；未勾选时对当前行生效");
            tips.SetToolTip(btnRefresh, "刷新列表，并让监控服务按当前配置重算「当前运行状态」的原因");

            btnAdd.Click += delegate { AddTask(); };
            btnCopy.Click += delegate { CopyTask(); };
            btnEdit.Click += delegate { EditTask(); };
            btnEnable.Click += delegate { BatchChangeStatus(true); };
            btnDisable.Click += delegate { BatchChangeStatus(false); };
            btnDelete.Click += delegate { BatchDelete(); };
            btnRefresh.Click += delegate { RefreshListAndReasons(); };
            btnExecute.Click += delegate { ExecuteSelected(); };

            toolbar.Button(btnAdd).Button(btnCopy).Button(btnEdit)
                   .Button(btnEnable).Button(btnDisable).Button(btnDelete).Button(btnRefresh)
                   .Spacer()                       // 撑开空白，让「执行」始终贴在最右侧
                   .Button(btnExecute, 0);
            root.Controls.Add(toolbar, 0, 1);

            #endregion

            #region 列表

            var host = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.PanelBack };
            _grid = new DataGridView { Dock = DockStyle.Fill, AutoGenerateColumns = false, AllowUserToAddRows = false };
            UiTheme.StyleGrid(_grid);

            _grid.Columns.Add(SelectColumn.Create());
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colId", HeaderText = "ID", FillWeight = 6 });
            // v2.7：分组列移到**任务名称之前** —— 与查询条件的「分组 → 任务名称」顺序一致；
            // 分组为空时显示「未分组」（与主页分组视图同一口径，取自 MonitorTask.UngroupedGroupName）。
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colGroup", HeaderText = "分组", FillWeight = 8 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colName", HeaderText = "任务名称", FillWeight = 13 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colRemark", HeaderText = "备注", FillWeight = 12 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colPeriod", HeaderText = "监控时段", FillWeight = 16 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colTime", HeaderText = "时间范围", FillWeight = 12 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colMode", HeaderText = "监控方式", FillWeight = 10 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colOffset", HeaderText = "业务日期偏移", FillWeight = 11 });
            // v2.9：任务按哪套日历判断工作日（交易所 / 银行间）
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colCalendar", HeaderText = "日历", FillWeight = 8 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colRuleCount", HeaderText = "规则数", FillWeight = 6 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colStatus", HeaderText = "状态", FillWeight = 6 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colRuntime", HeaderText = "当前运行状态", FillWeight = 15 });

            _grid.CellDoubleClick += delegate(object s, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
                if (_grid.Columns[e.ColumnIndex].Name == SelectColumn.Name) return;  // 勾选列不触发编辑
                EditTask();
            };

            _sorter = GridSort.Attach(_grid, delegate { ReloadFirstPage(); });
            // 「当前运行状态」是运行时状态，数据库无对应列 -> 明确不参与排序（否则只会按 Id 重排）
            _sorter.IgnoreColumns("colRuntime");
            GridColumnMemory.Attach(_grid, "TaskList");              // 列宽记忆
            AttachRowMenu();
            SelectColumn.Prepare(_grid);

            host.Controls.Add(_grid);
            root.Controls.Add(host, 0, 2);

            #endregion

            #region 分页条

            _pager = new PagerBar(AppServices.SettingRepository.TaskListPageSize);
            _pager.PageChanged += delegate { LoadData(); };
            _pager.PageSizeChanged += delegate(int size)
            {
                try { AppServices.SettingRepository.TaskListPageSize = size; }
                catch { }
            };
            root.Controls.Add(_pager, 0, 3);

            #endregion

            Controls.Add(root);

            // 查询条件变化后自动刷新列表（带 300ms 防抖），并回到第一页
            _autoRefresh = new AutoRefresh(ReloadFirstPage);
            _autoRefresh.Bind(_cmbGroup, _txtTaskName, _cmbStatus);

            // 「当前运行状态」实时刷新：启用/停用、监控启停后 1.5 秒内即可反映到列表上
            _runtimeTimer = new Timer { Interval = 1500 };
            _runtimeTimer.Tick += delegate { RefreshRuntimeCells(); };

            Load += delegate
            {
                LoadData();
                _runtimeTimer.Start();
            };
            Disposed += delegate
            {
                _autoRefresh.Dispose();
                if (_runtimeTimer != null) { _runtimeTimer.Stop(); _runtimeTimer.Dispose(); }
            };
        }

        /// <summary>
        /// 【刷新】= 让监控服务按当前配置重算一次（顺带刷新「未在监控」的具体原因），再重查列表。
        ///
        /// 为什么刷新要顺手重算：列里给的指引就是「未在监控（原因未知，请点击【刷新】）」，
        /// 如果刷新只是重查一遍数据库，用户点了也拿不到原因 —— 那就等于给了一条假指引。
        /// （根因已在 MonitorService.Reload 修掉，这里再兜一层，保证按钮承诺一定兑现。）
        /// </summary>
        private void RefreshListAndReasons()
        {
            try
            {
                if (AppServices.Monitor != null && AppServices.Monitor.IsRunning)
                {
                    AppServices.Monitor.Reload();
                }
            }
            catch (Exception ex)
            {
                LogService.Debug("刷新时重算监控任务失败：{0}", ex.Message);
            }
            LoadData();
        }

        /// <summary>回到第一页并刷新（查询条件或排序变化时使用）</summary>
        private void ReloadFirstPage()
        {
            _pager.ResetToFirstPage();
            LoadData();
        }

        /// <summary>网格列名 -> 数据库排序字段（v2.6.3：补齐 ID / 备注 / 业务日期偏移 / 规则数）</summary>
        private static string MapSortColumn(string gridColumn)
        {
            switch (gridColumn)
            {
                case "colId": return "Id";
                case "colName": return "TaskName";
                case "colGroup": return "GroupName";
                case "colRemark": return "Remark";
                case "colPeriod": return "PeriodType";
                case "colTime": return "StartTime";
                case "colMode": return "MonitorMode";
                case "colOffset": return "BusinessDateOffset";
                case "colCalendar": return "CalendarKind";
                case "colRuleCount": return "RuleCount";
                case "colStatus": return "Status";
                // 「当前运行状态」是运行时算出来的（内存里的 TaskRunState），数据库没有对应列，
                // 因此**不响应**排序（挂载时已通过 IgnoreColumns 关掉表头点击，见下方 Attach）
                default: return null;
            }
        }

        /// <summary>分组筛选里表示「全部」的固定项（v2.7）。用「全部分组」而不是「全部」，避免与真实分组名撞车。</summary>
        private const string GroupFilterAll = "全部分组";

        private int StatusFilter
        {
            get { return _cmbStatus.SelectedIndex == 0 ? -1 : (_cmbStatus.SelectedIndex == 1 ? 1 : 0); }
        }

        /// <summary>当前分组筛选值（v2.7）：null = 不筛选；「未分组」= 分组为空的任务；其余按分组名等值匹配</summary>
        private string GroupFilter
        {
            get
            {
                if (_cmbGroup.SelectedIndex <= 0) return null;
                string s = (_cmbGroup.SelectedItem as string) ?? string.Empty;
                return s == GroupFilterAll ? null : s;
            }
        }

        /// <summary>
        /// 按当前数据重建分组下拉项（全部 / 未分组 / 各分组），并尽量保留用户已选的分组。
        /// 刷新期间置 <see cref="AutoRefresh.Suspended"/>，避免「改 Items 触发查询」形成递归。
        /// </summary>
        private void RefreshGroupFilter()
        {
            if (_cmbGroup == null) return;
            if (_autoRefresh != null) _autoRefresh.Suspended = true;
            try
            {
                string selected = _cmbGroup.SelectedIndex > 0 ? _cmbGroup.SelectedItem as string : null;

                _cmbGroup.Items.Clear();
                _cmbGroup.Items.Add(GroupFilterAll);
                _cmbGroup.Items.Add(MonitorTask.UngroupedGroupName);
                try
                {
                    foreach (string g in AppServices.TaskRepository.GetDistinctGroupNames())
                    {
                        if (string.Equals(g, GroupFilterAll, StringComparison.OrdinalIgnoreCase)) continue;
                        if (string.Equals(g, MonitorTask.UngroupedGroupName, StringComparison.OrdinalIgnoreCase)) continue;
                        _cmbGroup.Items.Add(g);
                    }
                }
                catch (Exception ex)
                {
                    LogService.Debug("读取任务分组列表失败：{0}", ex.Message);
                }

                int index = 0;
                if (!string.IsNullOrEmpty(selected))
                {
                    for (int i = 0; i < _cmbGroup.Items.Count; i++)
                    {
                        if (string.Equals(_cmbGroup.Items[i] as string, selected, StringComparison.OrdinalIgnoreCase))
                        {
                            index = i;
                            break;
                        }
                    }
                }
                _cmbGroup.SelectedIndex = index;
            }
            finally
            {
                if (_autoRefresh != null) _autoRefresh.Suspended = false;
            }
        }

        private void LoadData()
        {
            // v2.7：列表每次重载都顺手刷新分组下拉（新增/修改/删除任务后分组会变），
            // 期间自动查询被挂起，不会因为「改 Items」把自己再触发一次。
            RefreshGroupFilter();

            try
            {
                string sortColumn = _sorter != null && _sorter.HasSort ? MapSortColumn(_sorter.SortColumn) : null;
                int total = AppServices.TaskRepository.Count(GroupFilter, _txtTaskName.Text, StatusFilter);

                _pager.SetTotal(total);

                _data = AppServices.TaskRepository.Query(
                    GroupFilter, _txtTaskName.Text, StatusFilter,
                    sortColumn, _sorter != null && _sorter.Descending,
                    _pager.PageSize, _pager.Offset);
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "查询失败：" + ex.Message);
                return;
            }

            // 运行状态映射
            var runtimeMap = BuildRuntimeMap();

            _grid.Rows.Clear();
            foreach (MonitorTask t in _data)
            {
                string runtime = RuntimeText(t, runtimeMap);

                int idx = _grid.Rows.Add(
                    false,
                    t.Id, t.GroupDisplayName, t.TaskName, RemarkText.ToDisplay(t.Remark),
                    t.PeriodDescription, t.TimeRangeDescription,
                    t.MonitorModeDescription, t.BusinessDateOffsetDescription, t.CalendarText, t.RuleIds.Count,
                    EnumText.StatusText(t.Status), runtime);
                _grid.Rows[idx].Tag = t;
                // 备注允许换行（v2.2）：表格里折成一行显示以保证行高固定，
                // 完整的多行原文放进单元格 Tooltip，鼠标悬停即可看到。
                _grid.Rows[idx].Cells["colRemark"].ToolTipText = t.Remark ?? string.Empty;

                // 已停用的任务：整行置灰，便于一眼区分
                bool disabled = t.Status == EnableStatus.Disabled;
                UiTheme.StyleGridRow(_grid.Rows[idx], disabled);
                UiTheme.StyleGridCell(_grid.Rows[idx], "colStatus",
                    disabled ? UiTheme.TextDisabled : UiTheme.Success, !disabled);

                // v2.7（B2）：该任务当前处于「连续失败」状态时，状态列标红 + 悬停说明，
                // 把「事后翻日志」变成「当场看见」。
                TaskFailureInfo failure = ExecutionMonitor.Get(t.TaskName);
                if (failure != null)
                {
                    UiTheme.StyleGridCell(_grid.Rows[idx], "colStatus", UiTheme.Danger, true);
                    _grid.Rows[idx].Cells["colStatus"].ToolTipText = ExecutionMonitor.Describe(failure);
                }
            }
        }

        /// <summary>
        /// 「当前运行状态」列的文案。
        ///
        /// 已进入监控清单的任务显示运行时状态（等待开始 / 监控中 / 已结束 / 已跳过）；
        /// 未进入监控清单的任务必须写出**唯一且具体**的原因（v1.7 之前是
        /// 「未在监控（时段不含今日或已停用）」这种「或」的写法，看不出到底为什么）。
        /// </summary>
        private static string RuntimeText(MonitorTask t, Dictionary<long, string> runtimeMap)
        {
            if (t.Status == EnableStatus.Disabled) return "未在监控（任务已停用）";

            bool running = false;
            try { running = AppServices.Monitor.IsRunning; }
            catch { }
            if (!running) return "未在监控（监控已停止）";

            string state;
            if (runtimeMap.TryGetValue(t.Id, out state)) return state;

            string reason = null;
            try { reason = AppServices.Monitor.GetInactiveReason(t.Id); }
            catch { }
            return string.IsNullOrEmpty(reason)
                ? "未在监控（原因未知，请点击【刷新】）"
                : "未在监控（" + reason + "）";
        }

        /// <summary>任务 Id -> 当前运行状态文本</summary>
        private static Dictionary<long, string> BuildRuntimeMap()
        {
            var map = new Dictionary<long, string>();
            foreach (Core.TaskRuntime rt in AppServices.Monitor.GetRuntimes())
            {
                map[rt.Task.Id] = MergeStateText(rt.StateText, rt.LastMessage);
            }
            return map;
        }

        /// <summary>
        /// 把「主状态」与「运行时说明」合成一列文字，并**去掉重复**。
        ///
        /// 已跳过时主状态是「已跳过」、运行时说明是「已跳过（已超过结束时间）」，
        /// 直接拼起来会变成「已跳过 · 已跳过（已超过结束时间）」—— 同一个词连着出现两次，
        /// 看着像 bug 也占列宽（v2.1 需求 2）。规则是：
        ///   · 说明为空，或说明与主状态完全相同 → 只显示主状态；
        ///   · 说明以主状态开头（如「已跳过（…）」）→ 说明本身已经包含主状态，直接用说明；
        ///   · 其余情况 → 「主状态 · 说明」。
        /// </summary>
        internal static string MergeStateText(string stateText, string lastMessage)
        {
            if (string.IsNullOrEmpty(lastMessage)) return stateText;
            if (string.Equals(lastMessage, stateText, StringComparison.Ordinal)) return stateText;
            if (!string.IsNullOrEmpty(stateText) &&
                lastMessage.StartsWith(stateText, StringComparison.Ordinal))
            {
                return lastMessage;
            }
            return stateText + " · " + lastMessage;
        }

        /// <summary>
        /// 只刷新「当前运行状态」列（不改动行对象与选中状态），
        /// 让启用/停用、开始/停止监控后的状态变化能实时反映出来。
        /// </summary>
        private void RefreshRuntimeCells()
        {
            if (_grid == null || _grid.IsDisposed) return;
            if (_grid.Rows.Count == 0) return;

            Dictionary<long, string> map;
            try { map = BuildRuntimeMap(); }
            catch { return; }

            foreach (DataGridViewRow row in _grid.Rows)
            {
                var t = row.Tag as MonitorTask;
                if (t == null) continue;
                string text = RuntimeText(t, map);
                DataGridViewCell cell = row.Cells["colRuntime"];
                if (cell != null && !string.Equals(Convert.ToString(cell.Value), text, StringComparison.Ordinal))
                {
                    cell.Value = text;
                }

                // v2.7（B2）：状态列的颜色跟着「连续失败」走 —— 失败发生在两次列表重载之间时，
                // 这里也能在 1.5 秒内把状态标红（不必等用户手动刷新）。
                TaskFailureInfo failure = ExecutionMonitor.Get(t.TaskName);
                bool disabled = t.Status == EnableStatus.Disabled;
                UiTheme.StyleGridCell(row, "colStatus",
                    disabled ? UiTheme.TextDisabled : (failure != null ? UiTheme.Danger : UiTheme.Success), !disabled);
                DataGridViewCell statusCell = row.Cells["colStatus"];
                if (statusCell != null)
                {
                    statusCell.ToolTipText = failure != null ? ExecutionMonitor.Describe(failure) : string.Empty;
                }
            }
        }

        /// <summary>
        /// 列表右键菜单（3 项）：修改任务 / 启用（当前为停用时）或停用（当前为启用时） / 删除。
        /// 删除仅在该行【停用】时可点，【启用】时置灰不可点击。
        /// </summary>
        private void AttachRowMenu()
        {
            var menu = UiTheme.CreateMenu();

            var miEdit = new ToolStripMenuItem("修改任务");
            var miToggle = new ToolStripMenuItem("停用");
            var miDelete = new ToolStripMenuItem("删除");

            miEdit.Click += delegate { EditTask(); };
            miToggle.Click += delegate
            {
                MonitorTask t = Current;
                if (t == null) return;
                ChangeStatusSingle(t, t.Status == EnableStatus.Disabled);
            };
            miDelete.Click += delegate { DeleteSingle(); };

            menu.Items.Add(miEdit);
            menu.Items.Add(miToggle);
            menu.Items.Add(miDelete);

            menu.Opening += delegate
            {
                MonitorTask t = Current;
                bool has = t != null;
                bool isEnabled = has && t.Status == EnableStatus.Enabled;

                miEdit.Enabled = has;
                miToggle.Enabled = has;
                miToggle.Text = isEnabled ? "停用" : "启用";
                miDelete.Enabled = has && !isEnabled;   // 启用时置灰不可点击
            };

            UiTheme.AttachGridMenu(_grid, menu);
        }

        private MonitorTask Current
        {
            get
            {
                if (_grid.CurrentRow == null) return null;
                return _grid.CurrentRow.Tag as MonitorTask;
            }
        }

        /// <summary>批量操作的目标：优先取勾选行，未勾选时回退到当前行</summary>
        private List<MonitorTask> TargetTasks()
        {
            List<MonitorTask> checkedTasks = SelectColumn.CheckedTags<MonitorTask>(_grid);
            if (checkedTasks.Count > 0) return checkedTasks;

            MonitorTask cur = Current;
            if (cur != null) return new List<MonitorTask> { cur };
            return new List<MonitorTask>();
        }

        #region 新增 / 修改

        private void AddTask()
        {
            var task = new MonitorTask();
            using (var dlg = new TaskEditForm(task, true))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK) LoadData();
            }
        }

        /// <summary>
        /// 复制任务：把选中任务的全部配置带出来（时段、监控方式、时间范围、间隔、自动执行开关、
        /// 业务日期偏移、分组、引用的规则），只把任务名称预填为“xxx_副本”；
        /// 用户在弹出的窗口里确认或修改后保存为新任务，原任务不受影响。
        /// </summary>
        private void CopyTask()
        {
            MonitorTask current = Current;
            if (current == null)
            {
                Dialogs.Info(this, "请先选择一个要复制的任务。");
                return;
            }

            MonitorTask source = AppServices.TaskRepository.GetById(current.Id);
            if (source == null)
            {
                Dialogs.Warn(this, "该任务已被删除，请刷新列表。");
                LoadData();
                return;
            }

            MonitorTask copy = BuildCopy(source);
            // keepInterval: true —— 复制场景必须**沿用源任务的时间间隔**（实时＝合并处理间隔 /
            // 定时＝扫描间隔）。否则会被「新建任务」的默认值（5 / 60 秒）覆盖掉（v2.6.2 修复）。
            using (var dlg = new TaskEditForm(copy, true, "复制任务（除任务名称外，其余配置已带出）", keepInterval: true))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    LogService.Info("已由任务[{0}]复制生成新任务[{1}]", source.TaskName, copy.TaskName);
                    LoadData();
                }
            }
        }

        /// <summary>按源任务生成一份用于「新增」的副本（Id 归零、名称加 _副本 后缀）</summary>
        private static MonitorTask BuildCopy(MonitorTask source)
        {
            var copy = new MonitorTask
            {
                Id = 0,
                TaskName = SuggestCopyName(source.TaskName)
            };
            CopyTaskFields(source, copy);
            return copy;
        }

        /// <summary>
        /// 把源任务的**业务字段**逐项搬进 <paramref name="target"/>（不含 Id / TaskName ——
        /// 副本的 Id 归零、名称要另取，这两项由 <see cref="BuildCopy"/> 决定）。
        /// </summary>
        /// <remarks>
        /// ⚠ **这里是逐字段列出来的，<c>MonitorTask</c> 新增字段时必须同步加进来。**
        /// v2.9.2 的教训：v2.9 给任务加了「日历」，这里没跟着加，复制出来的任务永远变回「交易所」，
        /// 而且不报错、不崩，只能靠人眼看出来。
        ///
        /// 现在有一条反射护栏盯着它：E2E 场景 AA1 会遍历 <c>MonitorTask</c> 的全部可写属性，
        /// 给源任务逐项塞哨兵值再比对副本，**漏一个就失败**（白名单只有 Id / TaskName）。
        /// 之所以拆成独立方法，就是为了让这条护栏能在没有数据库的环境里直接命中这段逻辑。
        /// </remarks>
        private static void CopyTaskFields(MonitorTask source, MonitorTask target)
        {
            target.Remark = source.Remark;
            target.GroupName = source.GroupName;
            target.PeriodType = source.PeriodType;
            target.DayMode = source.DayMode;
            target.WeekOptionCodes = new List<int>(source.WeekOptionCodes);
            target.MonthOptionCodes = new List<int>(source.MonthOptionCodes);
            target.StartTime = source.StartTime;
            target.EndTime = source.EndTime;
            target.MonitorMode = source.MonitorMode;
            target.IntervalSeconds = source.IntervalSeconds;
            target.Status = source.Status;
            target.AutoRunOnStart = source.AutoRunOnStart;
            target.AutoRunOnEnd = source.AutoRunOnEnd;
            target.BusinessDateOffset = source.BusinessDateOffset;
            target.BusinessDateOffsetMode = source.BusinessDateOffsetMode;
            target.CalendarKind = source.CalendarKind;         // v2.9.2 补：以前漏了这一行
            target.RuleIds = new List<long>(source.RuleIds);
        }

        /// <summary>生成一个不与现有任务重名的默认名称</summary>
        private static string SuggestCopyName(string baseName)
        {
            string name = baseName + "_副本";
            int i = 2;
            while (AppServices.TaskRepository.ExistsName(name, 0))
            {
                name = baseName + "_副本" + i;
                i++;
                if (i > 999) break;
            }
            return name;
        }

        private void EditTask()
        {
            MonitorTask current = Current;
            if (current == null)
            {
                Dialogs.Info(this, "请先选择一个任务。");
                return;
            }
            MonitorTask full = AppServices.TaskRepository.GetById(current.Id);
            if (full == null)
            {
                Dialogs.Warn(this, "该任务已被删除，请刷新列表。");
                LoadData();
                return;
            }
            using (var dlg = new TaskEditForm(full, false))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK) LoadData();
            }
        }

        #endregion

        #region 批量启用 / 停用 / 删除

        /// <summary>
        /// 批量启用 / 停用。
        /// 启用时：任一所选任务未关联规则、或引用了停用规则，则整批中止。
        /// </summary>
        private void BatchChangeStatus(bool enable)
        {
            List<MonitorTask> targets = TargetTasks();
            if (targets.Count == 0)
            {
                Dialogs.Info(this, "请先勾选（或选中）要操作的任务。");
                return;
            }

            if (!enable)
            {
                var ids = new List<long>();
                foreach (MonitorTask t in targets)
                {
                    if (t.Status == EnableStatus.Enabled) ids.Add(t.Id);
                }
                if (ids.Count == 0)
                {
                    Dialogs.Info(this, "所选任务均已是停用状态。");
                    return;
                }
                if (!Dialogs.ConfirmYesNo(this, string.Format("确定停用选中的 {0} 个任务吗？", ids.Count))) return;

                try
                {
                    AppServices.TaskRepository.UpdateStatusMany(ids, EnableStatus.Disabled);
                    LogService.Info("批量停用了 {0} 个任务", ids.Count);
                }
                catch (Exception ex)
                {
                    Dialogs.Error(this, "停用失败：" + ex.Message);
                    return;
                }

                // 先让监控服务按新配置重算，再刷新列表
                AppServices.Monitor.Reload();
                LoadData();
                return;
            }

            // ---- 启用：先整体校验 ----
            var blockers = new List<string>();
            var enableIds = new List<long>();
            foreach (MonitorTask t in targets)
            {
                if (t.Status == EnableStatus.Enabled) continue;

                List<RouteRule> rules = AppServices.TaskRepository.GetRulesOfTask(t.Id);
                if (rules.Count == 0)
                {
                    blockers.Add(string.Format("  · {0}：未关联任何规则", t.TaskName));
                    continue;
                }

                var disabledRules = new List<string>();
                foreach (RouteRule r in rules)
                {
                    if (r.Status == EnableStatus.Disabled) disabledRules.Add(r.RuleName);
                }
                if (disabledRules.Count > 0)
                {
                    blockers.Add(string.Format("  · {0}：引用了已停用的规则（{1}）",
                        t.TaskName, string.Join("、", disabledRules.ToArray())));
                    continue;
                }

                enableIds.Add(t.Id);
            }

            if (blockers.Count > 0)
            {
                Dialogs.Warn(this,
                    "以下任务不满足启用条件，本次操作已全部取消：" + Environment.NewLine +
                    string.Join(Environment.NewLine, blockers.ToArray()) + Environment.NewLine + Environment.NewLine +
                    "请先处理后再批量启用。",
                    "无法启用");
                return;
            }

            if (enableIds.Count == 0)
            {
                Dialogs.Info(this, "所选任务均已是启用状态。");
                return;
            }

            if (!Dialogs.ConfirmYesNo(this, string.Format("确定启用选中的 {0} 个任务吗？", enableIds.Count))) return;

            try
            {
                AppServices.TaskRepository.UpdateStatusMany(enableIds, EnableStatus.Enabled);
                LogService.Info("批量启用了 {0} 个任务", enableIds.Count);
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "启用失败：" + ex.Message);
                return;
            }

            AppServices.Monitor.Reload();
            LoadData();
        }

        /// <summary>批量删除。任一任务为启用状态则整批中止。</summary>
        private void BatchDelete()
        {
            List<MonitorTask> targets = TargetTasks();
            if (targets.Count == 0)
            {
                Dialogs.Info(this, "请先勾选（或选中）要删除的任务。");
                return;
            }

            var enabled = new List<string>();
            var ids = new List<long>();
            foreach (MonitorTask t in targets)
            {
                if (t.Status == EnableStatus.Enabled) enabled.Add("  · " + t.TaskName);
                else ids.Add(t.Id);
            }

            if (enabled.Count > 0)
            {
                Dialogs.Warn(this,
                    "以下任务为【启用】状态，不能直接删除，本次操作已全部取消：" + Environment.NewLine +
                    string.Join(Environment.NewLine, enabled.ToArray()) + Environment.NewLine + Environment.NewLine +
                    "请先停用后再删除。",
                    "无法删除");
                return;
            }

            if (!Dialogs.ConfirmYesNo(this,
                string.Format("确定删除选中的 {0} 个任务吗？", ids.Count) + Environment.NewLine + Environment.NewLine +
                "删除后这些任务的配置将不可恢复。", "删除确认")) return;

            try
            {
                AppServices.TaskRepository.DeleteMany(ids);
                LogService.Info("批量删除了 {0} 个任务", ids.Count);
                AppServices.Monitor.Reload();
                LoadData();
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "删除失败：" + ex.Message);
            }
        }

        /// <summary>右键菜单：单条启用 / 停用</summary>
        private void ChangeStatusSingle(MonitorTask task, bool enable)
        {
            if (task == null) return;

            if (!enable)
            {
                if (task.Status == EnableStatus.Disabled)
                {
                    Dialogs.Info(this, "该任务已是停用状态。");
                    return;
                }
                if (!Dialogs.ConfirmYesNo(this, "确定停用任务【" + task.TaskName + "】吗？")) return;
                try
                {
                    AppServices.TaskRepository.UpdateStatus(task.Id, EnableStatus.Disabled);
                    LogService.Info("任务[{0}]已停用", task.TaskName);
                    // 先让监控服务按新配置重算，再刷新列表，
                    // 否则「当前运行状态」列拿到的还是旧快照，看起来像没刷新
                    AppServices.Monitor.Reload();
                    LoadData();
                }
                catch (Exception ex)
                {
                    Dialogs.Error(this, "停用失败：" + ex.Message);
                }
                return;
            }

            if (task.Status == EnableStatus.Enabled)
            {
                Dialogs.Info(this, "该任务已是启用状态。");
                return;
            }

            List<RouteRule> rules = AppServices.TaskRepository.GetRulesOfTask(task.Id);
            var disabledRules = new List<string>();
            foreach (RouteRule r in rules)
            {
                if (r.Status == EnableStatus.Disabled) disabledRules.Add("  · " + r.RuleName);
            }
            if (disabledRules.Count > 0)
            {
                Dialogs.Warn(this,
                    "任务【" + task.TaskName + "】引用了以下【已停用】的规则，无法启用：" + Environment.NewLine +
                    string.Join(Environment.NewLine, disabledRules.ToArray()) + Environment.NewLine + Environment.NewLine +
                    "请先移除这些停用的规则，或先启用对应规则。",
                    "无法启用");
                return;
            }
            if (rules.Count == 0)
            {
                Dialogs.Warn(this, "该任务未关联任何规则，无法启用。请先编辑任务添加规则。");
                return;
            }

            try
            {
                AppServices.TaskRepository.UpdateStatus(task.Id, EnableStatus.Enabled);
                LogService.Info("任务[{0}]已启用", task.TaskName);
                AppServices.Monitor.Reload();
                LoadData();
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "启用失败：" + ex.Message);
            }
        }

        /// <summary>右键菜单：单条删除</summary>
        private void DeleteSingle()
        {
            MonitorTask task = Current;
            if (task == null)
            {
                Dialogs.Info(this, "请先选择一个任务。");
                return;
            }

            if (task.Status == EnableStatus.Enabled)
            {
                Dialogs.Warn(this,
                    "任务【" + task.TaskName + "】当前为【启用】状态，不能直接删除。" + Environment.NewLine +
                    "请先停用后再删除。",
                    "无法删除");
                return;
            }

            if (!Dialogs.ConfirmYesNo(this,
                "确定删除任务【" + task.TaskName + "】吗？" + Environment.NewLine + Environment.NewLine +
                "删除后该任务的配置将不可恢复。", "删除确认")) return;

            try
            {
                AppServices.TaskRepository.Delete(task.Id);
                LogService.Info("任务[{0}]已删除", task.TaskName);
                AppServices.Monitor.Reload();
                LoadData();
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "删除失败：" + ex.Message);
            }
        }

        #endregion

        #region 执行

        /// <summary>执行勾选的（启用状态）任务：先选业务日期，再执行该任务下的全部规则</summary>
        private void ExecuteSelected()
        {
            List<MonitorTask> checkedTasks = SelectColumn.CheckedTags<MonitorTask>(_grid);
            if (checkedTasks.Count == 0)
            {
                Dialogs.Info(this, "请先勾选要执行的任务。");
                return;
            }

            var enabledTasks = new List<MonitorTask>();
            var disabledNames = new List<string>();
            foreach (MonitorTask t in checkedTasks)
            {
                if (t.Status == EnableStatus.Enabled) enabledTasks.Add(t);
                else disabledNames.Add("  · " + t.TaskName);
            }

            if (enabledTasks.Count == 0)
            {
                Dialogs.Warn(this, "勾选的任务均为【停用】状态，无法执行。" + Environment.NewLine +
                    "请先启用后再执行。", "无法执行");
                return;
            }

            if (disabledNames.Count > 0)
            {
                Dialogs.Warn(this,
                    "以下勾选的任务为【停用】状态，本次将被跳过：" + Environment.NewLine +
                    string.Join(Environment.NewLine, disabledNames.ToArray()),
                    "部分任务不可执行");
            }

            // 汇总所选任务下的全部规则。注意**保留每条规则属于哪个任务**：
            // 手动执行同样要叠加各任务的「业务日期偏移」，同一批里不同任务的执行日期可能不同。
            var selections = new List<ManualSelection>();
            var ownerOfRule = new Dictionary<long, MonitorTask>();
            var seen = new HashSet<long>();
            foreach (MonitorTask t in enabledTasks)
            {
                List<RouteRule> rules = AppServices.TaskRepository.GetRulesOfTask(t.Id);
                foreach (RouteRule r in rules)
                {
                    if (r.Status != EnableStatus.Enabled) continue;
                    if (!seen.Add(r.Id)) continue;
                    selections.Add(new ManualSelection { RuleId = r.Id, RuleName = r.RuleName, TaskName = t.TaskName });
                    ownerOfRule[r.Id] = t;
                }
            }

            if (selections.Count == 0)
            {
                Dialogs.Warn(this, "所选任务下没有处于【启用】状态的规则，无法执行。", "无法执行");
                return;
            }

            // 所选日期是**业务日期基准**：实际执行时会先叠加各任务自己的「业务日期偏移」，
            // 再拿换算后的日期去替换规则路径中的日期通配符（与自动执行完全同一套口径）。
            string offsetSubject = null;
            var offsetNotes = new List<string>();
            foreach (MonitorTask t in enabledTasks)
            {
                if (t.BusinessDateOffset != 0) offsetNotes.Add("  · " + t.TaskName + "：" + t.BusinessDateOffsetDescription);
            }
            if (offsetNotes.Count > 0)
            {
                offsetSubject = "以下任务配置了「业务日期偏移」，执行时会先在所选日期上叠加偏移：" +
                                Environment.NewLine + string.Join(Environment.NewLine, offsetNotes.ToArray()) +
                                Environment.NewLine + Environment.NewLine;
            }

            string subject = enabledTasks.Count == 1
                ? string.Format("将执行任务【{0}】下的 {1} 条规则", enabledTasks[0].TaskName, selections.Count)
                : string.Format("将执行勾选的 {0} 个任务，共 {1} 条规则", enabledTasks.Count, selections.Count);

            DateTime? date = BusinessDateDialog.Pick(this, "选择业务日期", subject, DateTime.Today,
                (offsetSubject ?? string.Empty) +
                "所选日期为业务日期基准，执行时会按各任务配置的「业务日期偏移」换算后再替换规则路径中的日期通配符。");
            if (!date.HasValue) return;
            DateTime baseDate = date.Value.Date;

            // 逐条把业务日期偏移算进去
            foreach (ManualSelection sel in selections)
            {
                MonitorTask owner;
                if (!ownerOfRule.TryGetValue(sel.RuleId, out owner) || owner.BusinessDateOffset == 0)
                {
                    sel.EffectiveDate = baseDate;
                    continue;
                }
                try
                {
                    sel.EffectiveDate = AppServices.Workday.OffsetBusinessDate(
                        baseDate, owner.BusinessDateOffset, owner.BusinessDateOffsetMode, owner.CalendarKind);
                }
                catch
                {
                    sel.EffectiveDate = baseDate;
                }
            }

            try
            {
                int count = AppServices.Monitor.ExecuteManual(selections, baseDate);
                LogService.Info("手动执行 {0} 个任务下的 {1} 条规则，业务日期基准 {2}",
                    enabledTasks.Count, count, baseDate.ToString("yyyy-MM-dd"));
                Dialogs.Info(this, string.Format("已提交执行 {0} 条规则，业务日期基准 {1}。" + Environment.NewLine +
                    "（已按各任务的「业务日期偏移」换算执行日期，执行结果请到【日志查询】中查看。）",
                    count, baseDate.ToString("yyyy-MM-dd")));
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "执行失败：" + ex.Message);
            }
        }

        #endregion
    }
}
