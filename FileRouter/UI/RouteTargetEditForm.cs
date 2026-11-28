using System;
using System.Drawing;
using System.Windows.Forms;
using FileRouter.Common;
using FileRouter.Models;
using FileRouter.UI.Widgets;

namespace FileRouter.UI
{
    /// <summary>
    /// 路由目标编辑窗口：路由名称、目标路径、是否解压 / 是否保留压缩包、筛选文件方式 + 筛选文件列表。
    ///
    /// 布局约定（v2.3 需求 3）：**同一行的控件必须落在同一条水平线上**。
    /// 做法：
    ///   · 外层 TableLayoutPanel 固定行高 34px（<see cref="UiTheme.RowHeight"/>），列 0 放标签；
    ///   · 标签 / 下拉框 / 按钮都用「只锚左边（Anchor = Left）」——不锚上下，
    ///     TableLayoutPanel 就会把它们在单元格内**垂直居中**，于是文字、输入框、按钮自然对齐；
    ///   · 需要横向拉伸的控件用「只锚左右（Left | Right）」——高度保持控件自身大小、
    ///     垂直仍然居中，横向铺满整列；
    ///   · 一行里有多个控件时统一用 <see cref="FieldRow"/>（它内部就是这么做的）。
    /// 以前用 FlowLayoutPanel + 「Margin 上边距 2px」硬凑，控件高度不同就永远对不齐。
    /// </summary>
    public class RouteTargetEditForm : Form
    {
        private readonly RouteTarget _target;
        private readonly RuleType _ruleType;

        private readonly TextBox _txtName;
        private readonly TextBox _txtPath;
        private readonly ComboBox _cmbExtract;
        private readonly Label _lblKeepArchive;
        private readonly ComboBox _cmbKeepArchive;
        private readonly ComboBox _cmbFilterMode;
        private readonly GroupBox _grpFilter;
        private readonly DataGridView _gridFilter;
        private readonly DataGridViewTextBoxColumn _colFilterName;

        public RouteTarget Result { get; private set; }

        /// <param name="title">自定义窗口标题（为 null 时按新增/修改自动命名，复制路由时传入“复制路由”）</param>
        public RouteTargetEditForm(RouteTarget target, RuleType ruleType, bool isNew, string title = null)
        {
            _target = target ?? new RouteTarget();
            _ruleType = ruleType;
            Result = _target;

            UiTheme.ApplyForm(this, string.IsNullOrEmpty(title)
                ? (isNew ? "新增路由" : "编辑路由") : title, new Size(760, 620), true);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 5,
                Padding = new Padding(16, 14, 16, 12),
                BackColor = UiTheme.FormBack
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100F));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            // 字段行统一 34px 固定行高：控件高度各不相同，靠「垂直居中」对齐，
            // 只要行高一致，相邻两行的控件中线就落在同一条水平线上。
            for (int i = 0; i < 3; i++)
            {
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, UiTheme.RowHeight));
            }
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));   // 筛选文件列表
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // 底部按钮

            // ---- 路由名称 ----
            var lblName = RowLabel("路由名称：");
            root.Controls.Add(lblName, 0, 0);
            _txtName = UiTheme.CreateTextBox();
            _txtName.Text = _target.TargetName;
            Stretch(root, _txtName, 1, 0);

            // ---- 目标路径：输入框拉伸铺满，【浏览...】贴住最右侧 ----
            var lblPath = RowLabel("目标路径：");
            root.Controls.Add(lblPath, 0, 1);

            var pathRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            // 列宽 = 按钮宽 80 + 右侧留白，按钮用 Anchor=Right 贴右（右边距与上面几行的
            // 输入框保持一致，都是各控件自带的 Margin 右间距），于是「浏览...」的右边缘
            // 与上一行最右侧控件严格对齐。
            pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90F));
            pathRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            _txtPath = UiTheme.CreateTextBox();
            _txtPath.Text = _target.TargetPath;
            Stretch(pathRow, _txtPath, 0, 0);
            var btnBrowse = UiTheme.CreateButton("浏览...", false, 80);
            btnBrowse.Anchor = AnchorStyles.Right;      // 只锚右：垂直居中 + 贴右
            btnBrowse.Click += BtnBrowse_Click;
            pathRow.Controls.Add(btnBrowse, 1, 0);
            root.Controls.Add(pathRow, 1, 1);

            // ---- 筛选文件方式 + 是否解压（仅「文件」类型可编辑） + 是否保留压缩包（解压=是 时才展示）----
            // v2.5.4：三项合并到**同一行**，且「筛选文件方式」排在最前（原来它自己占一行）。
            // 本行不再占用行首标签列 —— 三个标签都随控件内联，否则 100px 的标签列会把三项挤出行宽。
            _cmbFilterMode = UiTheme.CreateComboBox(120);
            _cmbFilterMode.Items.AddRange(new object[] { "排除文件", "保留文件" });
            _cmbFilterMode.SelectedIndex = _target.FilterMode == TargetFilterMode.Include ? 1 : 0;

            _cmbExtract = UiTheme.CreateComboBox(90);
            _cmbExtract.Items.AddRange(new object[] { "是", "否" });
            _cmbExtract.SelectedIndex = _target.IsExtract == ExtractOption.Yes ? 0 : 1;

            _cmbKeepArchive = UiTheme.CreateComboBox(90);
            _cmbKeepArchive.Items.AddRange(new object[] { "是", "否" });
            _cmbKeepArchive.SelectedIndex = _target.KeepArchive ? 0 : 1;

            var extractRow = new FieldRow();
            extractRow.Label("筛选文件方式：").Field(_cmbFilterMode, 12)
                      .Label("是否解压：").Field(_cmbExtract, 12);
            _lblKeepArchive = extractRow.LabelRef("是否保留压缩包：");
            extractRow.Field(_cmbKeepArchive, 0);
            root.Controls.Add(extractRow, 1, 2);

            // ---- 筛选文件列表（分组标题 / 列头随「筛选文件方式」动态切换）----
            _grpFilter = UiTheme.CreateGroup("排除文件");
            _grpFilter.Dock = DockStyle.Fill;

            var gridHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 4, 0, 0) };
            _gridFilter = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoGenerateColumns = false,
                AllowUserToAddRows = false
            };
            UiTheme.StyleGrid(_gridFilter);
            UiTheme.AttachGridMenu(_gridFilter);
            _colFilterName = new DataGridViewTextBoxColumn
            {
                Name = "colName",
                HeaderText = "文件名（支持 * 通配符）",
                FillWeight = 100
            };
            _gridFilter.Columns.Add(_colFilterName);
            GridColumnMemory.Attach(_gridFilter, "RouteTargetFilter");   // 列宽记忆
            _gridFilter.CellDoubleClick += delegate { EditFilterItem(); };

            var btnHost = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 40,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(0, 6, 0, 0)
            };
            var btnAdd = UiTheme.CreateButton("新增", true, 80);
            var btnEdit = UiTheme.CreateButton("编辑", false, 80);
            var btnDel = UiTheme.CreateDangerButton("删除", 80);
            btnAdd.Click += delegate { AddFilterItem(); };
            btnEdit.Click += delegate { EditFilterItem(); };
            btnDel.Click += delegate { DeleteFilterItem(); };
            btnHost.Controls.Add(btnAdd);
            btnHost.Controls.Add(btnEdit);
            btnHost.Controls.Add(btnDel);

            gridHost.Controls.Add(_gridFilter);
            gridHost.Controls.Add(btnHost);
            _grpFilter.Controls.Add(gridHost);
            root.Controls.Add(_grpFilter, 0, 3);
            root.SetColumnSpan(_grpFilter, 2);

            // ---- 底部按钮 ----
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
            root.SetColumnSpan(buttons, 2);

            CancelButton = btnCancel;
            Controls.Add(root);

            // 「是否解压」变化 → 联动「是否保留压缩包」的展示与整行可用性
            _cmbExtract.SelectedIndexChanged += delegate { SyncExtractDependentUi(); };
            // 「筛选文件方式」变化 → 联动分组标题、列头与提示文案
            _cmbFilterMode.SelectedIndexChanged += delegate { SyncFilterModeUi(); };

            RefreshGrid();
            SyncExtractDependentUi();
            SyncFilterModeUi();

            Shown += delegate { _txtName.Focus(); _txtName.SelectAll(); };
        }

        #region 布局小工具

        /// <summary>行首标签：只锚左边 → 在固定行高里垂直居中，与右侧输入控件同一条水平线</summary>
        private static Label RowLabel(string text)
        {
            Label lb = UiTheme.CreateLabel(text);
            lb.Font = UiTheme.FontBold;
            lb.Anchor = AnchorStyles.Left;
            return lb;
        }

        /// <summary>把控件放进单元格并「只锚左右」：横向铺满，高度不变且垂直居中</summary>
        private static void Stretch(TableLayoutPanel host, Control c, int col, int row)
        {
            c.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            host.Controls.Add(c, col, row);
        }

        #endregion

        #region 选项联动

        /// <summary>
        /// 「是否解压」的可用性 / 依赖项：
        ///   · 规则类型 = 文件夹 → 解压对文件夹没有意义，下拉框**只读**（置灰）并固定显示「否」；
        ///   · 规则类型 = 文件   → 可编辑；
        ///   · 「是否保留压缩包」只在「是否解压 = 是」且类型为文件时展示，其余情况隐藏。
        /// </summary>
        private void SyncExtractDependentUi()
        {
            bool isFile = _ruleType == RuleType.File;

            if (!isFile && _cmbExtract.SelectedIndex != 1)
            {
                _cmbExtract.SelectedIndex = 1;   // 文件夹没有「解压」的概念，固定为否
            }
            _cmbExtract.Enabled = isFile;

            bool showKeepArchive = isFile && _cmbExtract.SelectedIndex == 0;
            _lblKeepArchive.Visible = showKeepArchive;
            _cmbKeepArchive.Visible = showKeepArchive;
        }

        /// <summary>「筛选文件方式」联动：分组标题、列表列头、增删改的提示文案都跟着切</summary>
        private void SyncFilterModeUi()
        {
            bool keepMode = _cmbFilterMode.SelectedIndex == 1;

            // 口径（v2.3 定案）：筛选**决定本次路由进来的文件里哪些写进目标目录**，
            // 判定发生在写入之前 —— 被筛掉的文件压根不会落进目标目录，目标路径原有的文件更不受影响。
            // 文案要把这个范围写清楚，避免误解成「清空目标目录」。
            _grpFilter.Text = keepMode
                ? "  保留文件（本次路由进来的文件里，只把匹配列表的写进目标目录；目标路径原有文件不受影响）"
                : "  排除文件（本次路由进来的文件里，匹配列表的不写进目标目录；目标路径原有文件不受影响）";

            if (_colFilterName != null)
            {
                _colFilterName.HeaderText = (keepMode ? "保留的文件名" : "排除的文件名") + "（支持 * 通配符）";
            }
        }

        /// <summary>当前模式的用词（用于对话框标题与提示）</summary>
        private string FilterWord
        {
            get { return _cmbFilterMode.SelectedIndex == 1 ? "保留文件" : "排除文件"; }
        }

        #endregion

        #region 列表操作

        private void RefreshGrid()
        {
            _gridFilter.Rows.Clear();
            foreach (TargetExcludeItem item in _target.ExcludeItems)
            {
                int idx = _gridFilter.Rows.Add(item.FileName);
                _gridFilter.Rows[idx].Tag = item;
            }
        }

        private void AddFilterItem()
        {
            string name = TextInputDialog.Prompt(this, "新增" + FilterWord, "文件名：", string.Empty,
                "支持通配符 * ，例如：*.tmp、*.log。\n也支持日期通配符，例如：[yyyyMMdd]_temp.txt" +
                "\n[Add]：3 位月日码（1-9 月一位数，10/11/12 月 a/b/c，日为两位），例如 [Add]_temp.txt");
            if (string.IsNullOrEmpty(name)) return;

            if (ExistsFilterItem(name))
            {
                Dialogs.Warn(this, "已存在相同的文件名配置。");
                return;
            }
            _target.ExcludeItems.Add(new TargetExcludeItem { FileName = name });
            RefreshGrid();
        }

        private void EditFilterItem()
        {
            if (_gridFilter.CurrentRow == null) return;
            var item = _gridFilter.CurrentRow.Tag as TargetExcludeItem;
            if (item == null) return;

            string name = TextInputDialog.Prompt(this, "编辑" + FilterWord, "文件名：", item.FileName,
                "支持通配符 * ，例如：*.tmp、*.log。\n也支持日期通配符，例如：[yyyyMMdd]_temp.txt" +
                "\n[Add]：3 位月日码（1-9 月一位数，10/11/12 月 a/b/c，日为两位），例如 [Add]_temp.txt");
            if (string.IsNullOrEmpty(name)) return;

            if (ExistsFilterItem(name, item))
            {
                Dialogs.Warn(this, "已存在相同的文件名配置。");
                return;
            }
            item.FileName = name;
            RefreshGrid();
        }

        private bool ExistsFilterItem(string name, TargetExcludeItem except = null)
        {
            foreach (TargetExcludeItem i in _target.ExcludeItems)
            {
                if (ReferenceEquals(i, except)) continue;
                if (string.Equals(i.FileName, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private void DeleteFilterItem()
        {
            if (_gridFilter.CurrentRow == null) return;
            var item = _gridFilter.CurrentRow.Tag as TargetExcludeItem;
            if (item == null) return;
            if (!Dialogs.ConfirmYesNo(this, "确定删除" + FilterWord + "【" + item.FileName + "】吗？")) return;
            _target.ExcludeItems.Remove(item);
            RefreshGrid();
        }

        #endregion

        private void BtnBrowse_Click(object sender, EventArgs e)
        {
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "请选择目标文件夹（支持日期通配符，可手工修改）";
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _txtPath.Text = dlg.SelectedPath;
                }
            }
        }

        private void BtnOk_Click(object sender, EventArgs e)
        {
            string name = _txtName.Text.Trim();
            if (string.IsNullOrEmpty(name))
            {
                Dialogs.Warn(this, "路由名称不能为空。");
                _txtName.Focus();
                return;
            }

            string path = _txtPath.Text.Trim();
            if (string.IsNullOrEmpty(path))
            {
                Dialogs.Warn(this, "目标路径不能为空。");
                _txtPath.Focus();
                return;
            }
            if (!FileUtil.IsValidPath(path))
            {
                Dialogs.Warn(this, "目标路径必须是绝对路径，例如：D:\\DownStream\\SystemA\\[yyyyMMdd]");
                _txtPath.Focus();
                return;
            }

            _target.TargetName = name;
            _target.TargetPath = path;
            _target.IsExtract = (_cmbExtract.SelectedIndex == 0) ? ExtractOption.Yes : ExtractOption.No;
            _target.KeepArchive = _cmbKeepArchive.SelectedIndex == 0;
            _target.FilterMode = _cmbFilterMode.SelectedIndex == 1
                ? TargetFilterMode.Include : TargetFilterMode.Exclude;

            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
