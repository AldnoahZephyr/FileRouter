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
    /// 路由规则设置页。
    /// v1.5：列表分页（每页条数可下拉并记忆）、选择列（点表头全选/取消全选当前页）、
    ///       批量启用/停用/删除（任一行不满足条件则整批中止）、右侧常驻「执行」按钮（选定业务日期执行一次）。
    /// v1.6：改为内嵌到主界面标签页中的可关闭页面（不再弹出模态窗口）。
    /// </summary>
    public class RuleListForm : HostedPageForm
    {
        private readonly TextBox _txtCategory1;
        private readonly TextBox _txtCategory2;
        private readonly TextBox _txtRuleName;
        private readonly ComboBox _cmbStatus;
        /// <summary>v2.8：查询条件「服务器」（全部 / 本地 / 远程）</summary>
        private readonly ComboBox _cmbSourceKind;
        private readonly DataGridView _grid;
        private readonly PagerBar _pager;

        private readonly AutoRefresh _autoRefresh;
        private GridSorter _sorter;
        private List<RouteRule> _data = new List<RouteRule>();

        public RuleListForm()
        {
            UiTheme.ApplyForm(this, "路由规则设置", new Size(1240, 720), true);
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

            _txtCategory1 = UiTheme.CreateTextBox(150);
            _txtCategory2 = UiTheme.CreateTextBox(150);
            _txtRuleName = UiTheme.CreateTextBox(180);
            _cmbSourceKind = UiTheme.CreateComboBox(110);
            _cmbSourceKind.Items.AddRange(new object[] { "全部", "本地", "远程" });
            _cmbSourceKind.SelectedIndex = 0;

            _cmbStatus = UiTheme.CreateComboBox(110);
            _cmbStatus.Items.AddRange(new object[] { "全部", "启用", "停用" });
            _cmbStatus.SelectedIndex = 0;

            var btnQuery = UiTheme.CreateButton("查询", true, 90);
            btnQuery.Click += delegate { ReloadFirstPage(); };

            var btnReset = UiTheme.CreateButton("重置", false, 90);
            btnReset.Click += delegate
            {
                _txtCategory1.Text = string.Empty;
                _txtCategory2.Text = string.Empty;
                _txtRuleName.Text = string.Empty;
                _cmbSourceKind.SelectedIndex = 0;
                _cmbStatus.SelectedIndex = 0;
                ReloadFirstPage();
            };

            // 标签、输入框、下拉框与按钮统一垂直居中 -> 落在同一条水平线上
            queryRow.Label("分类一：").Field(_txtCategory1)
                    .Label("分类二：").Field(_txtCategory2)
                    .Label("规则名称：").Field(_txtRuleName)
                    .Label("服务器：").Field(_cmbSourceKind)
                    .Label("状态：").Field(_cmbStatus)
                    .Button(btnQuery).Button(btnReset);

            grpQuery.Controls.Add(queryRow);
            root.Controls.Add(grpQuery, 0, 0);

            #endregion

            #region 工具栏（执行按钮始终靠最右）

            var toolbar = new FieldRow { Dock = DockStyle.Top, Height = FieldRow.DefaultRowHeight + 8 };
            toolbar.Padding = new Padding(0, 6, 0, 2);

            var btnAdd = UiTheme.CreateButton("新增规则", true, 100);
            var btnCopy = UiTheme.CreateButton("复制规则", false, 100);
            var btnEdit = UiTheme.CreateButton("修改规则", false, 100);
            // 「批量」二字已去掉（按钮名即操作名，更简洁）；对勾选行生效、未勾选时对当前行生效，
            // 这一点改用浮动提示说明，不占用按钮宽度。
            var btnEnable = UiTheme.CreateButton("启用", false, 84);
            var btnDisable = UiTheme.CreateButton("停用", false, 84);
            var btnDelete = UiTheme.CreateDangerButton("删除", 84);
            var btnRefresh = UiTheme.CreateButton("刷新", false, 80);
            var btnExecute = UiTheme.CreateAccentButton("执行", UiTheme.Primary, 104, 34);
            btnExecute.ForeColor = Color.White;

            var tips = new ToolTip();
            tips.SetToolTip(btnEnable, "启用规则：对勾选的多行生效；未勾选时对当前行生效");
            tips.SetToolTip(btnDisable, "停用规则：对勾选的多行生效；未勾选时对当前行生效");
            tips.SetToolTip(btnDelete, "删除规则：对勾选的多行生效；未勾选时对当前行生效");

            btnAdd.Click += delegate { AddRule(); };
            btnCopy.Click += delegate { CopyRule(); };
            btnEdit.Click += delegate { EditRule(); };
            btnEnable.Click += delegate { BatchChangeStatus(true); };
            btnDisable.Click += delegate { BatchChangeStatus(false); };
            btnDelete.Click += delegate { BatchDelete(); };
            btnRefresh.Click += delegate { LoadData(); };
            btnExecute.Click += delegate { ExecuteSelected(); };

            toolbar.Button(btnAdd).Button(btnCopy).Button(btnEdit)
                   .Button(btnEnable).Button(btnDisable).Button(btnDelete).Button(btnRefresh)
                   .Spacer()                       // 撑开空白，让「执行」始终贴在最右侧
                   .Button(btnExecute, 0);
            root.Controls.Add(toolbar, 0, 1);

            #endregion

            #region 列表

            var gridHost = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.PanelBack, Padding = new Padding(2) };
            _grid = new DataGridView { Dock = DockStyle.Fill, AutoGenerateColumns = false, AllowUserToAddRows = false };
            UiTheme.StyleGrid(_grid);

            _grid.Columns.Add(SelectColumn.Create());
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colId", HeaderText = "ID", FillWeight = 6 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colC1", HeaderText = "分类一", FillWeight = 10 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colC2", HeaderText = "分类二", FillWeight = 10 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colName", HeaderText = "规则名称", FillWeight = 14 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colRemark", HeaderText = "备注", FillWeight = 13 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colType", HeaderText = "类型", FillWeight = 7 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colSourceKind", HeaderText = "服务器", FillWeight = 12 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colSource", HeaderText = "源文件路径", FillWeight = 20 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colTargets", HeaderText = "路由数", FillWeight = 6 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colStatus", HeaderText = "状态", FillWeight = 6 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colUpdate", HeaderText = "更新时间", FillWeight = 10 });

            _grid.CellDoubleClick += delegate(object s, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
                if (_grid.Columns[e.ColumnIndex].Name == SelectColumn.Name) return;  // 勾选列不触发编辑
                EditRule();
            };

            _sorter = GridSort.Attach(_grid, delegate { ReloadFirstPage(); });
            GridColumnMemory.Attach(_grid, "RuleList");              // 列宽记忆
            AttachRowMenu();
            SelectColumn.Prepare(_grid);

            gridHost.Controls.Add(_grid);
            root.Controls.Add(gridHost, 0, 2);

            #endregion

            #region 分页条

            _pager = new PagerBar(AppServices.SettingRepository.RuleListPageSize);
            _pager.PageChanged += delegate { LoadData(); };
            _pager.PageSizeChanged += delegate(int size)
            {
                try { AppServices.SettingRepository.RuleListPageSize = size; }
                catch { }
            };
            root.Controls.Add(_pager, 0, 3);

            #endregion

            Controls.Add(root);

            // 查询条件变化后自动刷新列表（带 300ms 防抖），并回到第一页
            _autoRefresh = new AutoRefresh(ReloadFirstPage);
            _autoRefresh.Bind(_txtCategory1, _txtCategory2, _txtRuleName, _cmbSourceKind, _cmbStatus);

            Load += delegate { LoadData(); };
            // 用 Disposed 而不是 FormClosed：作为内嵌页面时由宿主统一 Dispose，FormClosed 不一定会触发
            Disposed += delegate { _autoRefresh.Dispose(); };
        }

        /// <summary>回到第一页并刷新（查询条件或排序变化时使用）</summary>
        private void ReloadFirstPage()
        {
            _pager.ResetToFirstPage();
            LoadData();
        }

        /// <summary>网格列名 -> 数据库排序字段（v2.6.3：补齐 ID / 备注 / 路由数）</summary>
        private static string MapSortColumn(string gridColumn)
        {
            switch (gridColumn)
            {
                case "colId": return "Id";
                case "colC1": return "Category1";
                case "colC2": return "Category2";
                case "colName": return "RuleName";
                case "colRemark": return "Remark";
                case "colType": return "RuleType";
                case "colSourceKind": return "SourceKind";
                case "colSource": return "SourcePath";
                case "colTargets": return "TargetCount";
                case "colStatus": return "Status";
                case "colUpdate": return "UpdateTime";
                default: return null;
            }
        }

        /// <summary>「服务器」筛选值：-1 = 全部，0 = 本地，1 = 远程</summary>
        private int SourceKindFilter
        {
            get { return _cmbSourceKind.SelectedIndex <= 0 ? -1 : _cmbSourceKind.SelectedIndex - 1; }
        }

        private int StatusFilter
        {
            get { return _cmbStatus.SelectedIndex == 0 ? -1 : (_cmbStatus.SelectedIndex == 1 ? 1 : 0); }
        }

        private void LoadData()
        {
            try
            {
                string sortColumn = _sorter != null && _sorter.HasSort ? MapSortColumn(_sorter.SortColumn) : null;
                int total = AppServices.RuleRepository.Count(
                    _txtCategory1.Text, _txtCategory2.Text, _txtRuleName.Text, StatusFilter, SourceKindFilter);

                _pager.SetTotal(total);

                _data = AppServices.RuleRepository.Query(
                    _txtCategory1.Text, _txtCategory2.Text, _txtRuleName.Text, StatusFilter, SourceKindFilter,
                    sortColumn, _sorter != null && _sorter.Descending,
                    _pager.PageSize, _pager.Offset);
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "查询失败：" + ex.Message);
                return;
            }

            _grid.Rows.Clear();
            foreach (RouteRule r in _data)
            {
                int idx = _grid.Rows.Add(
                    false,
                    r.Id,
                    r.Category1,
                    r.Category2,
                    r.RuleName,
                    RemarkText.ToDisplay(r.Remark),
                    EnumText.RuleTypeText(r.RuleType),
                    r.SourceLocationText,
                    r.SourcePath,
                    r.Targets.Count,
                    EnumText.StatusText(r.Status),
                    r.UpdateTime == DateTime.MinValue ? string.Empty : r.UpdateTime.ToString("yyyy-MM-dd HH:mm:ss"));
                _grid.Rows[idx].Tag = r;
                // 备注允许换行（v2.2）：表格里折成一行显示以保证行高固定，
                // 完整的多行原文放进单元格 Tooltip，鼠标悬停即可看到。
                _grid.Rows[idx].Cells["colRemark"].ToolTipText = r.Remark ?? string.Empty;

                // 已停用的规则：整行置灰，便于一眼区分
                bool disabled = r.Status == EnableStatus.Disabled;
                UiTheme.StyleGridRow(_grid.Rows[idx], disabled);
                UiTheme.StyleGridCell(_grid.Rows[idx], "colStatus",
                    disabled ? UiTheme.TextDisabled : UiTheme.Success, !disabled);
            }
        }

        /// <summary>
        /// 列表右键菜单（3 项）：修改规则 / 启用（当前为停用时）或停用（当前为启用时） / 删除。
        /// 删除仅在该行【停用】时可点，【启用】时置灰不可点击。
        /// </summary>
        private void AttachRowMenu()
        {
            var menu = UiTheme.CreateMenu();

            var miEdit = new ToolStripMenuItem("修改规则");
            var miToggle = new ToolStripMenuItem("停用");
            var miDelete = new ToolStripMenuItem("删除");

            miEdit.Click += delegate { EditRule(); };
            miToggle.Click += delegate
            {
                RouteRule r = Current;
                if (r == null) return;
                ChangeStatusSingle(r, r.Status == EnableStatus.Disabled);
            };
            miDelete.Click += delegate { DeleteSingle(); };

            menu.Items.Add(miEdit);
            menu.Items.Add(miToggle);
            menu.Items.Add(miDelete);

            menu.Opening += delegate
            {
                RouteRule r = Current;
                bool has = r != null;
                bool isEnabled = has && r.Status == EnableStatus.Enabled;

                miEdit.Enabled = has;
                miToggle.Enabled = has;
                miToggle.Text = isEnabled ? "停用" : "启用";
                miDelete.Enabled = has && !isEnabled;   // 启用时置灰不可点击
            };

            UiTheme.AttachGridMenu(_grid, menu);
        }

        private RouteRule Current
        {
            get
            {
                if (_grid.CurrentRow == null) return null;
                return _grid.CurrentRow.Tag as RouteRule;
            }
        }

        /// <summary>批量操作的目标：优先取勾选行，未勾选时回退到当前行</summary>
        private List<RouteRule> TargetRules()
        {
            List<RouteRule> checkedRules = SelectColumn.CheckedTags<RouteRule>(_grid);
            if (checkedRules.Count > 0) return checkedRules;

            RouteRule cur = Current;
            if (cur != null) return new List<RouteRule> { cur };
            return new List<RouteRule>();
        }

        #region 新增 / 复制 / 修改

        private void AddRule()
        {
            var rule = new RouteRule();
            using (var dlg = new RuleEditForm(rule, true))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK) LoadData();
            }
        }

        private void EditRule()
        {
            RouteRule current = Current;
            if (current == null)
            {
                Dialogs.Info(this, "请先选择一条规则。");
                return;
            }

            RouteRule full = AppServices.RuleRepository.GetById(current.Id);
            if (full == null)
            {
                Dialogs.Warn(this, "该规则已被删除，请刷新列表。");
                LoadData();
                return;
            }

            using (var dlg = new RuleEditForm(full, false))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK) LoadData();
            }
        }

        /// <summary>
        /// 复制规则：把选中规则的全部配置带出来（分类、类型、源文件路径、文件列表、路由设置、状态），
        /// 只把规则名称预填为“xxx_副本”，用户可在弹出的窗口中确认或修改后保存。
        /// </summary>
        private void CopyRule()
        {
            RouteRule current = Current;
            if (current == null)
            {
                Dialogs.Info(this, "请先选择一条要复制的规则。");
                return;
            }

            RouteRule source = AppServices.RuleRepository.GetById(current.Id);
            if (source == null)
            {
                Dialogs.Warn(this, "该规则已被删除，请刷新列表。");
                LoadData();
                return;
            }

            RouteRule copy = BuildCopy(source);
            using (var dlg = new RuleEditForm(copy, true, "复制规则（除规则名称外，其余配置已带出）"))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    LogService_Info("已由规则[" + source.RuleName + "]复制生成新规则[" + copy.RuleName + "]");
                    LoadData();
                }
            }
        }

        /// <summary>按源规则生成一份用于「新增」的副本（Id 归零、名称换成不重名的 _副本）</summary>
        /// <remarks>
        /// ⚠ **业务字段一律走 <see cref="CopyRuleFields"/>，不要在这里手写赋值**（v2.9.4 重整）。
        /// 拆开的原因和任务侧完全一样：`SuggestCopyName` 要查库，测试环境起不来；
        /// 拆成纯内存函数后，E2E 才能用反射遍历 `RouteRule` 的全部可写属性逐个比对
        /// （场景 AB，漏一个字段立刻红）。
        /// </remarks>
        private static RouteRule BuildCopy(RouteRule source)
        {
            var copy = new RouteRule { Id = 0, RuleName = SuggestCopyName(source.RuleName) };
            CopyRuleFields(source, copy);
            return copy;
        }

        /// <summary>
        /// 把源规则的业务字段（含文件项、路由目标、目标的筛选列表）搬到副本上。
        /// </summary>
        /// <remarks>
        /// ⚠ **纯内存函数：不许查库、不许读配置**，否则反射护栏跑不起来。
        /// ⚠ `RouteRule` / `RouteTarget` / `RuleFileItem` 新增字段时必须同步这里 ——
        ///   漏了不会报错、不会崩，只是复制出来的规则悄悄少一项配置。
        ///   白名单只允许 Id / RuleName / CreateTime / UpdateTime（后两个由仓储在插入时重写）。
        /// </remarks>
        private static void CopyRuleFields(RouteRule source, RouteRule target)
        {
            target.Category1 = source.Category1;
            target.Category2 = source.Category2;
            target.RuleType = source.RuleType;
            target.SourcePath = source.SourcePath;
            target.Status = source.Status;
            // v2.8：源位置与「哪台远程服务器」也要带出来，否则复制出来的远程规则会变成本地规则
            target.SourceKind = source.SourceKind;
            target.RemoteServerId = source.RemoteServerId;
            target.RemoteServerName = source.RemoteServerName;
            // v2.5.4：备注也要带出来 —— 复制规则的目的就是「拿一条现成的改改」，
            // 漏了备注会让新规则失去原有的说明（例如「这条是给 XX 券商临时加的」）。
            target.Remark = source.Remark ?? string.Empty;

            target.FileItems.Clear();
            foreach (RuleFileItem f in source.FileItems)
            {
                target.FileItems.Add(new RuleFileItem { FileName = f.FileName, KeepSource = f.KeepSource });
            }

            target.Targets.Clear();
            foreach (RouteTarget t in source.Targets)
            {
                var nt = new RouteTarget
                {
                    TargetName = t.TargetName,
                    TargetPath = t.TargetPath,
                    IsExtract = t.IsExtract,
                    KeepArchive = t.KeepArchive,
                    FilterMode = t.FilterMode,
                    SortIndex = t.SortIndex
                };
                foreach (TargetExcludeItem e in t.ExcludeItems)
                {
                    nt.ExcludeItems.Add(new TargetExcludeItem { FileName = e.FileName });
                }
                target.Targets.Add(nt);
            }
        }

        /// <summary>生成一个不与现有规则重名的默认名称</summary>
        private static string SuggestCopyName(string baseName)
        {
            string name = baseName + "_副本";
            int i = 2;
            while (AppServices.RuleRepository.ExistsName(name, 0))
            {
                name = baseName + "_副本" + i;
                i++;
                if (i > 999) break;
            }
            return name;
        }

        #endregion

        #region 批量启用 / 停用 / 删除

        /// <summary>批量启用 / 停用。停用时若任一所选规则被「启用中的任务」引用，则整批中止。</summary>
        private void BatchChangeStatus(bool enable)
        {
            List<RouteRule> targets = TargetRules();
            if (targets.Count == 0)
            {
                Dialogs.Info(this, "请先勾选（或选中）要操作的规则。");
                return;
            }

            if (!enable)
            {
                // ---- 先整体校验：任一条被启用中任务引用就整批中止 ----
                var blocked = new List<string>();
                var ids = new List<long>();
                foreach (RouteRule r in targets)
                {
                    ids.Add(r.Id);
                    if (r.Status == EnableStatus.Disabled) continue;   // 已是停用，无需校验
                    List<MonitorTask> tasks = AppServices.TaskRepository.GetEnabledTasksByRule(r.Id);
                    if (tasks.Count == 0) continue;

                    var names = new List<string>();
                    foreach (MonitorTask t in tasks) names.Add(t.TaskName);
                    blocked.Add(string.Format("  · {0}（被启用中的任务引用：{1}）",
                        r.RuleName, string.Join("、", names.ToArray())));
                }

                if (blocked.Count > 0)
                {
                    Dialogs.Warn(this,
                        "以下规则正在被【启用中】的任务引用，无法停用，本次操作已全部取消：" + Environment.NewLine +
                        string.Join(Environment.NewLine, blocked.ToArray()) + Environment.NewLine + Environment.NewLine +
                        "请先停用或修改这些任务后再操作。",
                        "无法停用");
                    return;
                }

                if (!Dialogs.ConfirmYesNo(this, string.Format("确定停用选中的 {0} 条规则吗？", targets.Count))) return;

                try
                {
                    AppServices.RuleRepository.UpdateStatusMany(ids, EnableStatus.Disabled);
                    LogService_Info(string.Format("批量停用了 {0} 条规则", targets.Count));
                }
                catch (Exception ex)
                {
                    Dialogs.Error(this, "停用失败：" + ex.Message);
                    return;
                }
            }
            else
            {
                var ids = new List<long>();
                foreach (RouteRule r in targets)
                {
                    if (r.Status == EnableStatus.Disabled) ids.Add(r.Id);
                }
                if (ids.Count == 0)
                {
                    Dialogs.Info(this, "所选规则均已是启用状态。");
                    return;
                }

                // v2.8：远程规则的「服务器还在不在」必须在这里拦 —— 停用状态下服务器被删是常态，
                // 放过去就会每轮扫描都报「找不到远程服务器」，日志里刷一片红。
                var missing = new List<string>();
                foreach (RouteRule r in targets)
                {
                    if (r.Status != EnableStatus.Disabled) continue;
                    string why = RemoteServerProblem(r);
                    if (why != null) missing.Add(string.Format("  · {0}（{1}）", r.RuleName, why));
                }
                if (missing.Count > 0)
                {
                    Dialogs.Warn(this,
                        "以下规则的源位置为【远程】，但引用的远程服务器已不存在，无法启用，本次操作已全部取消：" +
                        Environment.NewLine +
                        string.Join(Environment.NewLine, missing.ToArray()) + Environment.NewLine + Environment.NewLine +
                        "请先修改这些规则、重新选择服务器；或到【远程服务器】里把对应服务器补回来。",
                        "无法启用");
                    return;
                }

                if (!Dialogs.ConfirmYesNo(this, string.Format("确定启用选中的 {0} 条规则吗？", ids.Count))) return;

                try
                {
                    AppServices.RuleRepository.UpdateStatusMany(ids, EnableStatus.Enabled);
                    LogService_Info(string.Format("批量启用了 {0} 条规则", ids.Count));
                }
                catch (Exception ex)
                {
                    Dialogs.Error(this, "启用失败：" + ex.Message);
                    return;
                }
            }

            LoadData();
            AppServices.Monitor.Reload();
        }

        /// <summary>批量删除。任一所选规则为启用状态或被任务引用，则整批中止。</summary>
        private void BatchDelete()
        {
            List<RouteRule> targets = TargetRules();
            if (targets.Count == 0)
            {
                Dialogs.Info(this, "请先勾选（或选中）要删除的规则。");
                return;
            }

            // ---- 1) 先整体校验：启用中的 / 被任务引用的，都不能删 ----
            var enabled = new List<string>();
            var referenced = new List<string>();
            var ids = new List<long>();

            foreach (RouteRule r in targets)
            {
                if (r.Status == EnableStatus.Enabled)
                {
                    enabled.Add("  · " + r.RuleName);
                    continue;
                }

                List<string> taskNames = AppServices.RuleRepository.GetAllTaskNamesUsingRule(r.Id);
                if (taskNames.Count > 0)
                {
                    referenced.Add(string.Format("  · {0}（被任务引用：{1}）", r.RuleName, string.Join("、", taskNames.ToArray())));
                    continue;
                }

                ids.Add(r.Id);
            }

            if (enabled.Count > 0 || referenced.Count > 0)
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("以下规则不满足删除条件，本次操作已全部取消：");
                if (enabled.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine("【启用中，请先停用】");
                    foreach (string s in enabled) sb.AppendLine(s);
                }
                if (referenced.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine("【已被任务引用，请先在监控任务设置中移除】");
                    foreach (string s in referenced) sb.AppendLine(s);
                }
                Dialogs.Warn(this, sb.ToString(), "无法删除");
                return;
            }

            if (!Dialogs.ConfirmYesNo(this,
                string.Format("确定删除选中的 {0} 条规则吗？", ids.Count) + Environment.NewLine + Environment.NewLine +
                "删除后这些规则及其全部路由配置将不可恢复。", "删除确认")) return;

            try
            {
                AppServices.RuleRepository.DeleteMany(ids);
                LogService_Info(string.Format("批量删除了 {0} 条规则", ids.Count));
                LoadData();
                AppServices.Monitor.Reload();
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "删除失败：" + ex.Message);
            }
        }

        /// <summary>
        /// v2.8：远程规则「引用的服务器还在不在」检查。
        /// 返回 null 表示没问题；否则返回一句中文原因（供拼提示文案）。
        /// </summary>
        private static string RemoteServerProblem(RouteRule rule)
        {
            if (rule == null || !rule.IsRemote) return null;
            if (rule.RemoteServerId <= 0) return "没有选择远程服务器";

            RemoteServer server = null;
            try
            {
                server = AppServices.RemoteServerRepository.GetById(rule.RemoteServerId);
            }
            catch (Exception ex)
            {
                Core.Logging.LogService.Error(ex, "读取远程服务器配置失败");
                return "读取远程服务器配置失败";
            }
            return server == null ? "引用的远程服务器已被删除" : null;
        }

        /// <summary>右键菜单：单条启用 / 停用</summary>
        private void ChangeStatusSingle(RouteRule rule, bool enable)
        {
            if (rule == null) return;

            if (enable)
            {
                if (rule.Status == EnableStatus.Enabled)
                {
                    Dialogs.Info(this, "该规则已是启用状态。");
                    return;
                }

                // v2.8：远程规则启用前先确认引用的远程服务器还在
                string why = RemoteServerProblem(rule);
                if (why != null)
                {
                    Dialogs.Warn(this,
                        "规则【" + rule.RuleName + "】的源位置为【远程】，但" + why + "，无法启用。" + Environment.NewLine + Environment.NewLine +
                        "请修改该规则重新选择服务器；或到【远程服务器】里把对应服务器补回来。",
                        "无法启用");
                    return;
                }

                try
                {
                    AppServices.RuleRepository.UpdateStatus(rule.Id, EnableStatus.Enabled);
                    LogService_Info("规则[" + rule.RuleName + "]已启用");
                    LoadData();
                    AppServices.Monitor.Reload();
                }
                catch (Exception ex)
                {
                    Dialogs.Error(this, "启用失败：" + ex.Message);
                }
                return;
            }

            if (rule.Status == EnableStatus.Disabled)
            {
                Dialogs.Info(this, "该规则已是停用状态。");
                return;
            }

            List<MonitorTask> enabledTasks = AppServices.TaskRepository.GetEnabledTasksByRule(rule.Id);
            if (enabledTasks.Count > 0)
            {
                var names = new List<string>();
                foreach (MonitorTask t in enabledTasks) names.Add("  · " + t.TaskName);
                Dialogs.Warn(this,
                    "该规则正在被以下【启用中】的任务引用，无法停用：" + Environment.NewLine +
                    string.Join(Environment.NewLine, names.ToArray()) + Environment.NewLine + Environment.NewLine +
                    "请先停用或修改这些任务后再操作。",
                    "无法停用");
                return;
            }

            if (!Dialogs.ConfirmYesNo(this, "确定停用规则【" + rule.RuleName + "】吗？")) return;

            try
            {
                AppServices.RuleRepository.UpdateStatus(rule.Id, EnableStatus.Disabled);
                LogService_Info("规则[" + rule.RuleName + "]已停用");
                LoadData();
                AppServices.Monitor.Reload();
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "停用失败：" + ex.Message);
            }
        }

        /// <summary>右键菜单：单条删除</summary>
        private void DeleteSingle()
        {
            RouteRule rule = Current;
            if (rule == null)
            {
                Dialogs.Info(this, "请先选择一条规则。");
                return;
            }

            if (rule.Status == EnableStatus.Enabled)
            {
                Dialogs.Warn(this,
                    "规则【" + rule.RuleName + "】当前为【启用】状态，不能直接删除。" + Environment.NewLine +
                    "请先将其停用后再删除。",
                    "无法删除");
                return;
            }

            List<string> taskNames = AppServices.RuleRepository.GetAllTaskNamesUsingRule(rule.Id);
            if (taskNames.Count > 0)
            {
                var lines = new List<string>();
                foreach (string n in taskNames) lines.Add("  · " + n);
                Dialogs.Warn(this,
                    "规则【" + rule.RuleName + "】已被以下任务引用，无法删除：" + Environment.NewLine +
                    string.Join(Environment.NewLine, lines.ToArray()) + Environment.NewLine + Environment.NewLine +
                    "请先在【监控任务设置】中移除该规则后再删除。",
                    "无法删除");
                return;
            }

            if (!Dialogs.ConfirmYesNo(this,
                "确定删除规则【" + rule.RuleName + "】吗？" + Environment.NewLine + Environment.NewLine +
                "删除后该规则及其全部路由配置将不可恢复。", "删除确认")) return;

            try
            {
                AppServices.RuleRepository.Delete(rule.Id);
                LogService_Info("规则[" + rule.RuleName + "]已删除");
                LoadData();
                AppServices.Monitor.Reload();
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "删除失败：" + ex.Message);
            }
        }

        #endregion

        #region 执行

        /// <summary>执行勾选的（启用状态）规则：先选业务日期，再执行一次</summary>
        private void ExecuteSelected()
        {
            List<RouteRule> checkedRules = SelectColumn.CheckedTags<RouteRule>(_grid);
            if (checkedRules.Count == 0)
            {
                Dialogs.Info(this, "请先勾选要执行的规则。");
                return;
            }

            var enabledRules = new List<RouteRule>();
            var disabledNames = new List<string>();
            foreach (RouteRule r in checkedRules)
            {
                if (r.Status == EnableStatus.Enabled) enabledRules.Add(r);
                else disabledNames.Add("  · " + r.RuleName);
            }

            if (enabledRules.Count == 0)
            {
                Dialogs.Warn(this, "勾选的规则均为【停用】状态，无法执行。" + Environment.NewLine +
                    "请先启用后再执行。", "无法执行");
                return;
            }

            if (disabledNames.Count > 0)
            {
                Dialogs.Warn(this,
                    "以下勾选的规则为【停用】状态，本次将被跳过：" + Environment.NewLine +
                    string.Join(Environment.NewLine, disabledNames.ToArray()),
                    "部分规则不可执行");
            }

            string subject = enabledRules.Count == 1
                ? "将执行规则【" + enabledRules[0].RuleName + "】"
                : string.Format("将执行勾选的 {0} 条启用规则", enabledRules.Count);

            DateTime? date = BusinessDateDialog.Pick(this, "选择业务日期", subject, DateTime.Today,
                "本次执行将使用所选业务日期替换规则路径中的日期通配符。");
            if (!date.HasValue) return;

            var selections = new List<ManualSelection>();
            foreach (RouteRule r in enabledRules)
            {
                // 本页是「规则设置」的直接执行入口，规则与任务是多对多关系，
                // 从这里点执行关联不到任何具体任务 —— 任务名称记 "-"（日志里体现为无来源任务）。
                selections.Add(new ManualSelection { RuleId = r.Id, RuleName = r.RuleName, TaskName = "-" });
            }

            try
            {
                int count = AppServices.Monitor.ExecuteManual(selections, date.Value);
                LogService_Info(string.Format("手动执行 {0} 条规则，业务日期 {1}", count, date.Value.ToString("yyyy-MM-dd")));
                Dialogs.Info(this, string.Format("已提交执行 {0} 条规则，业务日期 {1}。" + Environment.NewLine +
                    "执行结果请到【日志查询】中查看。", count, date.Value.ToString("yyyy-MM-dd")));
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "执行失败：" + ex.Message);
            }
        }

        #endregion

        private static void LogService_Info(string message)
        {
            Core.Logging.LogService.Info(message);
        }
    }
}
