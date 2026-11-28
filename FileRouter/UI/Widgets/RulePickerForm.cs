using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using FileRouter.Common;
using FileRouter.Models;

namespace FileRouter.UI.Widgets
{
    /// <summary>
    /// 「选择规则」弹窗：给监控任务批量挑选 / 取消规则（勾选即加入本任务）。
    ///
    /// 为什么是弹窗而不是把勾选表塞进任务编辑窗：
    ///   任务编辑窗的职责是「这个任务怎么跑」，规则区只需要**展示已选规则**；
    ///   「从全部规则里挑几条」是另一件事，条目多、还要带查询条件，放进任务窗既挤又串风格。
    ///   所以维持原有交互：任务窗里一个只读的已选列表 + 一个【选择规则】按钮，挑选在弹窗里完成。
    ///
    /// 弹窗内的三条口径（少一条都会让用户丢规则）：
    ///   · 勾选状态按**规则 Id** 记在 <see cref="_checkedRuleIds"/> 里，不靠「哪一行被点了」；
    ///   · 切换查询条件时先把当前显示行的勾选**写回**集合，再按集合回填 —— 筛一下不丢；
    ///   · 候选集 = 查询命中的【启用】规则 ∪ 已勾选的规则（否则「已加但已停用 / 被条件筛掉」
    ///     的行会整行消失，用户既看不到也取消不了），配套「只看已勾选」把它们捞出来。
    ///
    /// 顺序口径与改造前完全一致（顺序 = 执行顺序）：原有引用保持相对次序，新勾选的按列表顺序追加到末尾。
    /// </summary>
    public class RulePickerForm : Form
    {
        /// <summary>打开弹窗前本任务已有的规则引用（决定「原有引用的相对次序」）</summary>
        private readonly List<long> _originalIds = new List<long>();
        /// <summary>已勾选的规则 Id（与「当前显示了哪些行」解耦）</summary>
        private readonly HashSet<long> _checkedRuleIds = new HashSet<long>();
        /// <summary>上一次查询命中的规则 Id（用来点明「有几条是按已勾选保留的」）</summary>
        private readonly HashSet<long> _lastQueryIds = new HashSet<long>();
        /// <summary>本次实际取到过的规则 Id：不在这里面的勾选（规则已被删除）保存时直接丢弃</summary>
        private readonly HashSet<long> _resolvable = new HashSet<long>();

        private readonly TextBox _txtCategory1;
        private readonly TextBox _txtCategory2;
        private readonly TextBox _txtRuleName;
        /// <summary>v2.8：查询条件「服务器」（全部 / 本地 / 远程）；实时任务时锁定为「本地」且不可改</summary>
        private readonly ComboBox _cmbSourceKind;
        /// <summary>true = 只允许选本地规则（任务类型为【实时】）</summary>
        private readonly bool _localOnly;
        /// <summary>「只看已勾选」——也是把「被筛选条件挡住的已勾选规则」捞出来的唯一入口</summary>
        private readonly CheckBox _chkOnlyChecked;
        /// <summary>计数提示：已勾选 N 条 · 显示 M 条（其中 X 条不在当前筛选结果中…）</summary>
        private readonly Label _lblCount;
        private readonly DataGridView _grid;

        private GridSorter _sorter;
        private Button _btnOk;
        private Button _btnCancel;

        /// <summary>点【确定】后的规则 Id，**有序**（= 任务保存后的执行顺序）。取消时保持进窗时的原样。</summary>
        public List<long> SelectedIds { get; private set; }

        /// <param name="selectedIds">本任务当前引用的规则 Id（按现有顺序）</param>
        /// <param name="localOnly">
        /// true = 只能选【本地】规则（任务类型为【实时】时传 true）：
        /// 「服务器」筛选锁在「本地」不可改，远程规则的勾选框一律不可点。
        /// 实时监控靠 FileSystemWatcher，只能盯本地卷 / UNC，远程源（SMB 之外的 FTP/SFTP）挂不上监听。
        /// </param>
        public RulePickerForm(IEnumerable<long> selectedIds, bool localOnly = false)
        {
            _localOnly = localOnly;
            if (selectedIds != null)
            {
                foreach (long id in selectedIds)
                {
                    if (_originalIds.Contains(id)) continue;
                    _originalIds.Add(id);
                    _checkedRuleIds.Add(id);
                }
            }
            SelectedIds = new List<long>(_originalIds);

            UiTheme.ApplyForm(this, "选择规则", new Size(1080, 720), true);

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

            #region 筛选条件

            var grpQuery = UiTheme.CreateGroup("筛选条件（只决定「看得见哪些」；勾选状态不受筛选影响）");
            grpQuery.Dock = DockStyle.Top;
            grpQuery.AutoSize = true;
            grpQuery.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var queryRow = new FieldRow { Dock = DockStyle.Top, Height = FieldRow.DefaultRowHeight };

            _txtCategory1 = UiTheme.CreateTextBox(150);
            _txtCategory2 = UiTheme.CreateTextBox(150);
            _txtRuleName = UiTheme.CreateTextBox(180);
            _cmbSourceKind = UiTheme.CreateComboBox(100);
            _cmbSourceKind.Items.AddRange(new object[] { "全部", "本地", "远程" });
            _cmbSourceKind.SelectedIndex = _localOnly ? 1 : 0;      // 实时任务锁定「本地」
            _cmbSourceKind.Enabled = !_localOnly;

            var btnQuery = UiTheme.CreateButton("查询", true, 76);
            var btnReset = UiTheme.CreateButton("重置", false, 76);
            btnQuery.Click += delegate { LoadGrid(); };
            btnReset.Click += delegate
            {
                _txtCategory1.Text = string.Empty;
                _txtCategory2.Text = string.Empty;
                _txtRuleName.Text = string.Empty;
                _cmbSourceKind.SelectedIndex = _localOnly ? 1 : 0;
                LoadGrid();
            };

            queryRow.Label("分类一：").Field(_txtCategory1, 10)
                    .Label("分类二：").Field(_txtCategory2, 10)
                    .Label("规则名称：").Field(_txtRuleName, 10)
                    .Label("服务器：").Field(_cmbSourceKind, 8)
                    .Button(btnQuery, 8)
                    .Button(btnReset, 0);
            grpQuery.Controls.Add(queryRow);
            root.Controls.Add(grpQuery, 0, 0);

            #endregion

            #region 规则列表

            var main = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2
            };
            main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            main.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            main.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var toolRow = new FieldRow { Dock = DockStyle.Top, Height = FieldRow.DefaultRowHeight };
            _chkOnlyChecked = UiTheme.CreateCheckBox("只看已勾选");
            _chkOnlyChecked.CheckedChanged += delegate { LoadGrid(); };

            var btnAll = UiTheme.CreateButton("全选当前结果", false, 110);
            var btnNone = UiTheme.CreateButton("全不选当前结果", false, 120);
            btnAll.Click += delegate { SetAllVisibleChecked(true); };
            btnNone.Click += delegate { SetAllVisibleChecked(false); };

            _lblCount = UiTheme.CreateLabel(string.Empty);
            _lblCount.Font = UiTheme.FontBold;

            toolRow.Auto(_chkOnlyChecked, 16)
                   .Button(btnAll, 8)
                   .Button(btnNone, 16)
                   .Auto(_lblCount, 0);
            main.Controls.Add(toolRow, 0, 0);

            var gridHost = new Panel { Dock = DockStyle.Fill };
            _grid = new DataGridView { Dock = DockStyle.Fill, AutoGenerateColumns = false, AllowUserToAddRows = false };
            UiTheme.StyleGrid(_grid);
            _grid.Columns.Add(SelectColumn.Create());
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colName", HeaderText = "规则名称", FillWeight = 22 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colC1", HeaderText = "分类一", FillWeight = 12 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colC2", HeaderText = "分类二", FillWeight = 12 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colType", HeaderText = "类型", FillWeight = 10 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colSourceKind", HeaderText = "服务器", FillWeight = 12 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colSource", HeaderText = "源路径", FillWeight = 32 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colStatus", HeaderText = "规则状态", FillWeight = 12 });
            _sorter = GridSort.Attach(_grid);                              // 表头排序照旧（勾选列自动跳过）
            GridColumnMemory.Attach(_grid, "RulePickerRules");             // 列宽记忆
            SelectColumn.Prepare(_grid);                                   // 仅勾选列可编辑；表头点击 = 全选/取消全选

            // v2.6.3：表头全选必须与工具栏【全选当前结果】同一语义 ——
            // 「停用」的规则只允许取消勾选，不允许重新勾上（执行时 PickRules 会静默跳过它，
            // 勾上了用户会以为已经生效）。原实现里表头走 SelectColumn 的无条件全选，
            // 绕过了这条限制，两条「全选」入口行为不一致。
            SelectColumn.SetCheckableFilter(_grid, delegate (DataGridViewRow row)
            {
                var r = row == null ? null : row.Tag as RouteRule;
                if (r == null) return true;
                if (r.Status == EnableStatus.Disabled) return false;
                // v2.8：实时任务只能选本地规则 —— 远程行的勾选框直接不给点
                if (_localOnly && r.IsRemote) return false;
                return true;
            });

            // 勾选一变就写回 Id 集合（不依赖重新查询），计数立即跟着变
            _grid.CellValueChanged += delegate (object s, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
                if (_grid.Columns[e.ColumnIndex].Name != SelectColumn.Name) return;
                SyncCheckedFromGrid();
                UpdateCount();
            };
            // 双击某行 = 只读浏览该规则的完整配置（勾选列双击仍是切换勾选）
            _grid.CellDoubleClick += delegate (object s, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
                if (_grid.Columns[e.ColumnIndex].Name == SelectColumn.Name) return;
                BrowseRule();
            };

            AttachMenu();
            gridHost.Controls.Add(_grid);
            main.Controls.Add(gridHost, 0, 1);
            root.Controls.Add(main, 0, 1);

            #endregion

            #region 底部

            var bottom = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(0, 12, 0, 0)
            };
            _btnCancel = UiTheme.CreateButton("取消", false, 90);
            _btnCancel.DialogResult = DialogResult.Cancel;
            _btnOk = UiTheme.CreateButton("确定", true, 90);
            _btnOk.Click += BtnOk_Click;
            bottom.Controls.Add(_btnCancel);
            bottom.Controls.Add(_btnOk);

            var hint = new Label
            {
                Text = "勾选即加入本任务；只能勾选【启用】状态的规则，同一规则只能加入一次。"
                     + "被筛选条件挡住的已勾选规则仍会保留，可用【只看已勾选】查看。"
                     + (_localOnly ? "（本任务为【实时】，只能选择【本地】规则）" : string.Empty),
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.TextSecondary,
                AutoSize = true,
                Margin = new Padding(0, 16, 12, 0)
            };
            bottom.Controls.Add(hint);
            root.Controls.Add(bottom, 0, 2);

            CancelButton = _btnCancel;

            #endregion

            Controls.Add(root);

            LoadGrid();
        }

        /// <summary>「服务器」筛选值：-1 = 全部，0 = 本地，1 = 远程（实时任务恒为 0）</summary>
        private int SourceKindFilter
        {
            get
            {
                if (_localOnly) return 0;
                return _cmbSourceKind.SelectedIndex <= 0 ? -1 : _cmbSourceKind.SelectedIndex - 1;
            }
        }

        /// <summary>规则表右键菜单（4 项）：只看已勾选 / 全选当前结果 / 全不选当前结果 / 浏览规则配置（只读）</summary>
        private void AttachMenu()
        {
            var menu = UiTheme.CreateMenu();

            var miOnly = new ToolStripMenuItem("只看已勾选");
            var miAll = new ToolStripMenuItem("全选当前结果");
            var miNone = new ToolStripMenuItem("全不选当前结果");
            var miBrowse = new ToolStripMenuItem("浏览规则配置（只读）");

            miOnly.Click += delegate { _chkOnlyChecked.Checked = !_chkOnlyChecked.Checked; };
            miAll.Click += delegate { SetAllVisibleChecked(true); };
            miNone.Click += delegate { SetAllVisibleChecked(false); };
            miBrowse.Click += delegate { BrowseRule(); };

            menu.Items.Add(miOnly);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miAll);
            menu.Items.Add(miNone);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miBrowse);

            menu.Opening += delegate
            {
                miOnly.Checked = _chkOnlyChecked.Checked;
                miBrowse.Enabled = _grid.CurrentRow != null;
            };

            UiTheme.AttachGridMenu(_grid, menu);
        }

        /// <summary>
        /// 重新加载候选规则表。
        ///
        /// 候选集 = ① 当前筛选条件命中的【启用】规则 ∪ ② 已勾选的规则（无论启用停用、也无论是否被条件挡住）。
        /// ② 是必需的：否则「已加但已停用」或「被条件筛掉」的规则会整行从界面上消失，
        /// 用户既看不到它、也无法取消勾选。
        /// </summary>
        private void LoadGrid()
        {
            SyncCheckedFromGrid();                              // 先把显示行的勾选写回集合（跨条件保留的关键一步）

            _grid.Rows.Clear();
            _lastQueryIds.Clear();
            _resolvable.Clear();

            var display = new List<RouteRule>();
            var seen = new HashSet<long>();

            // ① 查询命中（「只看已勾选」时跳过这一步，只列已勾选的）
            if (_chkOnlyChecked == null || !_chkOnlyChecked.Checked)
            {
                foreach (RouteRule r in AppServices.RuleRepository.Query(_txtCategory1.Text, _txtCategory2.Text,
                                                                        _txtRuleName.Text, (int)EnableStatus.Enabled,
                                                                        SourceKindFilter, null, false, 0, 0))
                {
                    _lastQueryIds.Add(r.Id);
                    _resolvable.Add(r.Id);
                    if (seen.Add(r.Id)) display.Add(r);
                }
            }

            // ② 已勾选的一律补进来（规则已被删除的取不到，直接丢弃）
            var missing = new List<long>();
            foreach (long id in _checkedRuleIds)
            {
                if (!seen.Contains(id)) missing.Add(id);
            }
            var extra = new Dictionary<long, RouteRule>();
            if (missing.Count > 0)
            {
                foreach (RouteRule r in AppServices.RuleRepository.GetByIds(missing))
                {
                    extra[r.Id] = r;
                    _resolvable.Add(r.Id);
                }
            }
            foreach (long id in missing)
            {
                RouteRule r;
                if (!extra.TryGetValue(id, out r) || r == null) continue;
                seen.Add(id);
                display.Add(r);
            }

            foreach (RouteRule r in display)
            {
                int idx = _grid.Rows.Add(_checkedRuleIds.Contains(r.Id), r.RuleName, r.Category1, r.Category2,
                    EnumText.RuleTypeText(r.RuleType), r.SourceLocationText, r.SourcePath, EnumText.StatusText(r.Status));
                _grid.Rows[idx].Tag = r;
                UiTheme.StyleGridCell(_grid.Rows[idx], "colStatus",
                    r.Status == EnableStatus.Disabled ? UiTheme.Danger : UiTheme.Success,
                    r.Status == EnableStatus.Disabled);
            }

            if (_sorter != null) _sorter.Apply();
            UpdateCount();
        }

        /// <summary>
        /// 把「当前显示行的勾选状态」写回 Id 集合。
        /// ⚠ 只处理**显示中的行**：被筛选条件挡住的规则不在显示行里，其勾选状态原样保留（要的就是这个语义）。
        /// </summary>
        private void SyncCheckedFromGrid()
        {
            foreach (DataGridViewRow row in _grid.Rows)
            {
                if (row.IsNewRow) continue;
                var rule = row.Tag as RouteRule;
                if (rule == null) continue;
                if (SelectColumn.IsChecked(row)) _checkedRuleIds.Add(rule.Id);
                else _checkedRuleIds.Remove(rule.Id);
            }
        }

        /// <summary>
        /// 计数提示。两种口径：
        ///   · 普通模式：`已勾选 N 条 · 显示 M 条（其中 X 条不在当前筛选结果中，为已勾选而保留）`
        ///     —— 后半句是刻意加的：用户必须看得出「有勾选行是按已勾选保留的、不是查询命中的」，
        ///        否则会以为筛选条件失灵；
        ///   · 只看已勾选：直接报「显示几条」，避免出现一堆 0。
        /// </summary>
        private void UpdateCount()
        {
            if (_lblCount == null) return;

            int shown = 0;
            int supplemented = 0;
            bool onlyChecked = _chkOnlyChecked != null && _chkOnlyChecked.Checked;

            foreach (DataGridViewRow row in _grid.Rows)
            {
                if (row.IsNewRow) continue;
                var r = row.Tag as RouteRule;
                if (r == null) continue;
                shown++;
                if (!onlyChecked && _checkedRuleIds.Contains(r.Id) && !_lastQueryIds.Contains(r.Id)) supplemented++;
            }

            string text;
            if (onlyChecked)
            {
                text = string.Format("只看已勾选：显示 {0} 条", shown);
            }
            else
            {
                text = string.Format("已勾选 {0} 条 · 显示 {1} 条", _checkedRuleIds.Count, shown);
                if (supplemented > 0)
                {
                    text += string.Format("（其中 {0} 条不在当前筛选结果中，为已勾选而保留）", supplemented);
                }
            }
            _lblCount.Text = text;
            _lblCount.ForeColor = _checkedRuleIds.Count > 0 ? UiTheme.TextPrimary : UiTheme.TextSecondary;
        }

        /// <summary>
        /// 勾选 / 取消勾选**当前显示的全部行**（表头点击与两个按钮共用）。
        /// 「停用」的行只允许取消勾选 —— 界面上出现的停用行必然是已勾选的，取消勾选即移除。
        /// </summary>
        private void SetAllVisibleChecked(bool value)
        {
            try { if (_grid.IsCurrentCellInEditMode) _grid.EndEdit(); } catch { }

            // 统一走 SelectColumn：它已经带上了上面注册的「停用行不可勾选」过滤，
            // 与表头点击共用同一套实现（v2.6.3，避免两条全选入口再次分叉）。
            SelectColumn.SetAllChecked(_grid, value);

            SyncCheckedFromGrid();
            UpdateCount();
        }

        /// <summary>
        /// 双击某行 → 以**只读浏览**方式打开该规则的完整配置。
        /// 这里是「给任务挑规则」的地方，因此**不做日期通配符替换**（保留 [yyyyMMdd] 原文），
        /// 方便看清规则本身是怎么配的；想看实际执行路径请到主页双击规则。
        /// </summary>
        private void BrowseRule()
        {
            if (_grid.CurrentRow == null) return;
            var row = _grid.CurrentRow.Tag as RouteRule;
            if (row == null) return;

            RouteRule full = AppServices.RuleRepository.GetById(row.Id);
            if (full == null)
            {
                Dialogs.Warn(this, "该规则已被删除，列表将重新加载。");
                LoadGrid();
                return;
            }

            using (var dlg = new RuleEditForm(full, false, null, true, null, false))
            {
                dlg.ShowDialog(this);
            }
        }

        /// <summary>
        /// 勾选结果整理成**有序**的 Id 列表：
        /// 先按任务原有引用顺序（保持相对次序），再按当前列表顺序追加新勾选的。
        /// 规则已被删除的勾选（取不到实例）直接丢弃，避免把失效引用写回任务。
        /// </summary>
        private List<long> OrderedCheckedIds()
        {
            var ordered = new List<long>();
            foreach (long id in _originalIds)
            {
                if (_checkedRuleIds.Contains(id) && _resolvable.Contains(id) && !ordered.Contains(id)) ordered.Add(id);
            }
            foreach (DataGridViewRow row in _grid.Rows)
            {
                if (row.IsNewRow) continue;
                var r = row.Tag as RouteRule;
                if (r != null && _checkedRuleIds.Contains(r.Id) && !ordered.Contains(r.Id)) ordered.Add(r.Id);
            }
            return ordered;
        }

        private void BtnOk_Click(object sender, EventArgs e)
        {
            SyncCheckedFromGrid();
            SelectedIds = OrderedCheckedIds();
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
