using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using FileRouter.Common;
using FileRouter.Core.Remote;
using FileRouter.Models;
using FileRouter.UI.Widgets;

namespace FileRouter.UI
{
    /// <summary>
    /// 远程服务器设置页（v2.8）：SMB / FTP / SFTP 的地址与凭据。
    ///
    /// 与规则设置页保持同一套交互：条件查询 + 分页 + 增删改 + 右键菜单。
    /// 删除有一条硬约束：**被「启用中」的规则引用的服务器不能删**
    /// —— 那些规则一旦失去服务器就跑不起来，只会静默失败。
    /// </summary>
    public class RemoteServerListForm : HostedPageForm
    {
        private readonly TextBox _txtName;
        private readonly ComboBox _cmbType;
        private readonly DataGridView _grid;
        private readonly PagerBar _pager;
        private readonly AutoRefresh _autoRefresh;
        private GridSorter _sorter;
        private List<RemoteServer> _data = new List<RemoteServer>();

        public RemoteServerListForm()
        {
            UiTheme.ApplyForm(this, "远程服务器", new Size(1160, 680), true);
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

            _txtName = UiTheme.CreateTextBox(200);
            _cmbType = UiTheme.CreateComboBox(130);
            _cmbType.Items.Add("全部");
            foreach (RemoteServerType t in EnumText.RemoteServerTypeOptions)
            {
                _cmbType.Items.Add(EnumText.RemoteServerTypeText(t));
            }
            _cmbType.SelectedIndex = 0;

            var btnQuery = UiTheme.CreateButton("查询", true, 90);
            btnQuery.Click += delegate { ReloadFirstPage(); };

            var btnReset = UiTheme.CreateButton("重置", false, 90);
            btnReset.Click += delegate
            {
                _txtName.Text = string.Empty;
                _cmbType.SelectedIndex = 0;
                ReloadFirstPage();
            };

            queryRow.Label("名称：").Field(_txtName)
                    .Label("类型：").Field(_cmbType)
                    .Button(btnQuery).Button(btnReset);

            grpQuery.Controls.Add(queryRow);
            root.Controls.Add(grpQuery, 0, 0);

            #endregion

            #region 工具栏

            var toolbar = new FieldRow { Dock = DockStyle.Top, Height = FieldRow.DefaultRowHeight + 8 };
            toolbar.Padding = new Padding(0, 6, 0, 2);

            var btnAdd = UiTheme.CreateButton("新增服务器", true, 110);
            var btnEdit = UiTheme.CreateButton("修改", false, 84);
            var btnDelete = UiTheme.CreateDangerButton("删除", 84);
            var btnRefresh = UiTheme.CreateButton("刷新", false, 80);
            var btnTest = UiTheme.CreateAccentButton("校验连接", UiTheme.Primary, 110, 34);
            btnTest.ForeColor = Color.White;

            var tips = new ToolTip();
            tips.SetToolTip(btnTest, "用当前选中的服务器配置实际连一次，验证地址与账号密码");

            btnAdd.Click += delegate { AddServer(); };
            btnEdit.Click += delegate { EditServer(); };
            btnDelete.Click += delegate { DeleteServer(); };
            btnRefresh.Click += delegate { LoadData(); };
            btnTest.Click += delegate { TestServer(); };

            toolbar.Button(btnAdd).Button(btnEdit).Button(btnDelete).Button(btnRefresh)
                   .Spacer()
                   .Button(btnTest, 0);
            root.Controls.Add(toolbar, 0, 1);

            #endregion

            #region 列表

            var gridHost = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.PanelBack, Padding = new Padding(2) };
            _grid = new DataGridView { Dock = DockStyle.Fill, AutoGenerateColumns = false, AllowUserToAddRows = false };
            UiTheme.StyleGrid(_grid);

            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colId", HeaderText = "ID", FillWeight = 5 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colName", HeaderText = "名称", FillWeight = 16 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colType", HeaderText = "类型", FillWeight = 7 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colHost", HeaderText = "IP / 主机", FillWeight = 15 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colPort", HeaderText = "端口", FillWeight = 6 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colRoot", HeaderText = "根路径", FillWeight = 15 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colAccount", HeaderText = "账户", FillWeight = 12 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colRemark", HeaderText = "备注", FillWeight = 14 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colUpdate", HeaderText = "更新时间", FillWeight = 12 });

            _grid.CellDoubleClick += delegate(object s, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
                EditServer();
            };

            _sorter = GridSort.Attach(_grid, delegate { ReloadFirstPage(); });
            GridColumnMemory.Attach(_grid, "RemoteServerList");
            AttachRowMenu();

            gridHost.Controls.Add(_grid);
            root.Controls.Add(gridHost, 0, 2);

            #endregion

            #region 分页条

            _pager = new PagerBar(AppServices.SettingRepository.RemoteServerListPageSize);
            _pager.PageChanged += delegate { LoadData(); };
            _pager.PageSizeChanged += delegate(int size)
            {
                try { AppServices.SettingRepository.RemoteServerListPageSize = size; }
                catch { }
            };
            root.Controls.Add(_pager, 0, 3);

            #endregion

            Controls.Add(root);

            _autoRefresh = new AutoRefresh(ReloadFirstPage);
            _autoRefresh.Bind(_txtName, _cmbType);

            Load += delegate { LoadData(); };
            Disposed += delegate { _autoRefresh.Dispose(); };
        }

        private void ReloadFirstPage()
        {
            _pager.ResetToFirstPage();
            LoadData();
        }

        private static string MapSortColumn(string gridColumn)
        {
            switch (gridColumn)
            {
                case "colId": return "Id";
                case "colName": return "Name";
                case "colType": return "ServerType";
                case "colHost": return "Host";
                case "colPort": return "Port";
                case "colAccount": return "Account";
                case "colUpdate": return "UpdateTime";
                default: return null;
            }
        }

        /// <summary>
        /// 类型过滤：下拉第 1 项是「全部」。
        /// ⚠ 必须**反查**选项数组：下拉顺序（SMB/FTP/FTPS/SFTP）与枚举值（…Sftp=2、Ftps=3）
        /// 从 v2.8.2 起不再一致，用「下标减一」会把 FTPS 筛成 SFTP。
        /// </summary>
        private int TypeFilter
        {
            get
            {
                int i = _cmbType.SelectedIndex - 1;
                if (i < 0 || i >= EnumText.RemoteServerTypeOptions.Length) return -1;
                return (int)EnumText.RemoteServerTypeOptions[i];
            }
        }

        private void LoadData()
        {
            try
            {
                string sortColumn = _sorter != null && _sorter.HasSort ? MapSortColumn(_sorter.SortColumn) : null;
                int total = AppServices.RemoteServerRepository.Count(_txtName.Text, TypeFilter);
                _pager.SetTotal(total);

                _data = AppServices.RemoteServerRepository.Query(
                    _txtName.Text, TypeFilter,
                    sortColumn, _sorter != null && _sorter.Descending,
                    _pager.PageSize, _pager.Offset);
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "查询失败：" + ex.Message);
                return;
            }

            _grid.Rows.Clear();
            foreach (RemoteServer s in _data)
            {
                int idx = _grid.Rows.Add(
                    s.Id,
                    s.Name,
                    s.ServerTypeText,
                    s.Host,
                    s.EffectivePort,
                    s.RootPath,
                    s.Account,
                    RemarkText.ToDisplay(s.Remark),
                    s.UpdateTime == DateTime.MinValue ? string.Empty : s.UpdateTime.ToString("yyyy-MM-dd HH:mm:ss"));
                _grid.Rows[idx].Tag = s;
                _grid.Rows[idx].Cells["colRemark"].ToolTipText = s.Remark ?? string.Empty;
                _grid.Rows[idx].Cells["colPort"].ToolTipText = s.Port > 0 ? "已显式配置" : "未配置，按类型默认端口";

                // 处于认证暂停期时标红，提示需要去改密码
                if (RemoteFailureGuard.IsBlocked(s.Id))
                {
                    _grid.Rows[idx].Cells["colName"].ToolTipText =
                        string.Format("认证连续失败，已暂停重试（剩余 {0} 秒）", RemoteFailureGuard.RemainingSeconds(s.Id));
                    UiTheme.StyleGridCell(_grid.Rows[idx], "colName", UiTheme.Danger, true);
                }
            }
        }

        private void AttachRowMenu()
        {
            var menu = UiTheme.CreateMenu();

            var miEdit = new ToolStripMenuItem("修改");
            var miTest = new ToolStripMenuItem("校验连接");
            var miDelete = new ToolStripMenuItem("删除");

            miEdit.Click += delegate { EditServer(); };
            miTest.Click += delegate { TestServer(); };
            miDelete.Click += delegate { DeleteServer(); };

            menu.Items.Add(miEdit);
            menu.Items.Add(miTest);
            menu.Items.Add(miDelete);

            _grid.CellMouseDown += delegate(object s, DataGridViewCellMouseEventArgs e)
            {
                if (e.Button == MouseButtons.Right && e.RowIndex >= 0 && e.RowIndex < _grid.Rows.Count)
                {
                    _grid.ClearSelection();
                    _grid.Rows[e.RowIndex].Selected = true;
                    _grid.CurrentCell = _grid.Rows[e.RowIndex].Cells[0];
                }
            };
            _grid.ContextMenuStrip = menu;
        }

        private RemoteServer Current
        {
            get
            {
                if (_grid.CurrentRow == null) return null;
                return _grid.CurrentRow.Tag as RemoteServer;
            }
        }

        private void AddServer()
        {
            using (var form = new RemoteServerEditForm(new RemoteServer(), true))
            {
                if (form.ShowDialog(this) == DialogResult.OK)
                {
                    LoadData();
                }
            }
        }

        private void EditServer()
        {
            RemoteServer current = Current;
            if (current == null)
            {
                Dialogs.Warn(this, "请先选中一行");
                return;
            }

            // 用完整对象（含密码明文）打开编辑窗：列表里拿到的是轻量对象，密码为空
            RemoteServer full = AppServices.RemoteServerRepository.GetById(current.Id);
            if (full == null)
            {
                Dialogs.Warn(this, "该服务器已不存在，请刷新列表");
                LoadData();
                return;
            }

            using (var form = new RemoteServerEditForm(full, false))
            {
                if (form.ShowDialog(this) == DialogResult.OK)
                {
                    // 改过配置后，之前的认证失败计数不再有意义
                    RemoteFailureGuard.Reset(full.Id);
                    LoadData();
                }
            }
        }

        private void DeleteServer()
        {
            RemoteServer current = Current;
            if (current == null)
            {
                Dialogs.Warn(this, "请先选中一行");
                return;
            }

            int enabledRefs;
            int allRefs;
            try
            {
                enabledRefs = AppServices.RemoteServerRepository.CountEnabledRuleRefs(current.Id);
                allRefs = AppServices.RemoteServerRepository.CountAllRuleRefs(current.Id);
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "检查引用关系失败：" + ex.Message);
                return;
            }

            if (enabledRefs > 0)
            {
                Dialogs.Warn(this, string.Format(
                    "该服务器正被 {0} 条**启用中**的规则引用，不能删除。\r\n" +
                    "请先在【规则设置】里把这些规则改成别的服务器（或停用/删除它们）后再试。", enabledRefs));
                return;
            }

            string message = allRefs > 0
                ? string.Format("服务器「{0}」被 {1} 条停用中的规则引用，删除后这些规则将无法执行。\r\n确定删除吗？", current.Name, allRefs)
                : string.Format("确定删除服务器「{0}」吗？", current.Name);

            if (!Dialogs.Confirm(this, message)) return;

            try
            {
                AppServices.RemoteServerRepository.Delete(current.Id);
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "删除失败：" + ex.Message);
                return;
            }

            RemoteFailureGuard.Reset(current.Id);
            LoadData();
        }

        private void TestServer()
        {
            RemoteServer current = Current;
            if (current == null)
            {
                Dialogs.Warn(this, "请先选中一行");
                return;
            }

            RemoteServer full = AppServices.RemoteServerRepository.GetById(current.Id);
            if (full == null)
            {
                Dialogs.Warn(this, "该服务器已不存在，请刷新列表");
                LoadData();
                return;
            }

            Cursor = Cursors.WaitCursor;
            string error;
            try
            {
                error = RemoteProviderFactory.TryTest(full);
            }
            finally
            {
                Cursor = Cursors.Default;
            }

            if (error == null)
            {
                Dialogs.Info(this, string.Format("连接成功：{0} {1}", full.ServerTypeText, full.EndpointText));
                LoadData();
            }
            else
            {
                // 标题点明是「校验连接」而不是笼统的「错误」——现场可能有别的报错同时在弹
                Dialogs.Error(this, "连接失败：" + error, "校验连接失败");
            }
        }
    }
}
