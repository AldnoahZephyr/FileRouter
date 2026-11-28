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
    /// 路由规则新增/修改窗口。
    /// </summary>
    public class RuleEditForm : Form
    {
        private readonly RouteRule _rule;
        private readonly bool _isNew;
        private readonly bool _browse;
        /// <summary>浏览（只读）模式使用的有效业务日期：已按所属任务的「业务日期偏移」换算；null 表示取当前业务日期</summary>
        private readonly DateTime? _browseDate;
        /// <summary>浏览时是否替换路径中的日期通配符（false = 原样显示 [yyyyMMdd] 等占位符）</summary>
        private readonly bool _resolveBrowseDate;
        private readonly TextBox _txtCategory1;
        private readonly TextBox _txtCategory2;
        private readonly TextBox _txtRuleName;
        private readonly ComboBox _cmbRuleType;
        private readonly TextBox _txtSourcePath;
        private readonly Button _btnBrowseSource;
        private readonly TextBox _txtRemark;
        private readonly ComboBox _cmbStatus;

        // ---- v2.8：源位置（本地 / 远程）+ 远程服务器选择 ----
        /// <summary>「源文件路径：」/「远程路径：」两个文案共用一个 Label，切换服务器时改 Text</summary>
        private readonly Label _lblSourcePath;
        private readonly ComboBox _cmbSourceKind;
        private readonly Label _lblRemoteServer;
        private readonly ComboBox _cmbRemoteServer;
        /// <summary>远程路径行下方/右侧的灰色说明（本地时为「必须绝对路径」，远程时为「相对根路径填」）</summary>
        private readonly Label _lblSourceHint;

        private readonly TableLayoutPanel _centerLayout;
        private readonly GroupBox _grpFileList;
        private readonly DataGridView _gridFiles;
        private readonly GroupBox _grpTargets;
        private readonly DataGridView _gridTargets;
        /// <summary>
        /// 浏览（只读）模式下的提示条。**只在浏览时显示** —— 编辑模式下不展示
        /// （v2.4 起「状态」右侧不再提示日期通配符）。
        /// </summary>
        private readonly Label _lblBrowseHint;

        private Button _btnOk;
        private Button _btnCancel;

        private GridSorter _fileSorter;
        private GridSorter _targetSorter;

        public RouteRule Result { get; private set; }

        public RuleEditForm(RouteRule rule, bool isNew)
            : this(rule, isNew, null)
        {
        }

        /// <param name="title">自定义窗口标题（为 null 时按新增/修改自动命名，复制规则时传入“复制规则”）</param>
        public RuleEditForm(RouteRule rule, bool isNew, string title)
            : this(rule, isNew, title, false)
        {
        }

        /// <param name="browse">
        /// 浏览模式：复用本窗口但整窗只读（主界面双击规则时使用），
        /// 并把配置里的日期通配符按当前业务日期替换后展示。
        /// </param>
        /// <param name="browseDate">
        /// 浏览模式使用的有效业务日期：主界面会先按所属任务的「业务日期偏移」换算好再传进来，
        /// 使浏览看到的路径与实际执行使用的路径一致；为 null 时取当前业务日期。
        /// </param>
        /// <param name="resolveBrowseDate">
        /// 浏览时是否把路径中的日期通配符（[yyyyMMdd] 等）替换成实际日期。
        /// true = 替换（主页双击任务/规则时使用，看到的即本次执行真正会用到的路径）；
        /// false = 保留通配符原文（任务设置的「新增规则」列表里双击浏览时使用，
        ///         此处目的只是看规则本身怎么配的，展开成具体日期反而看不清配置）。
        /// </param>
        public RuleEditForm(RouteRule rule, bool isNew, string title, bool browse,
                            DateTime? browseDate = null, bool resolveBrowseDate = true)
        {
            _isNew = isNew;
            _browse = browse;
            _browseDate = browseDate.HasValue ? browseDate.Value.Date : (DateTime?)null;
            _resolveBrowseDate = resolveBrowseDate;
            _rule = rule ?? new RouteRule();
            Result = _rule;

            string windowTitle = string.IsNullOrEmpty(title)
                ? (browse ? "浏览规则" : (isNew ? "新增规则" : "修改规则"))
                : title;
            UiTheme.ApplyForm(this, windowTitle, new Size(940, 780), true);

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
                RowCount = 7
            };
            // 标签列 108px：按最长的那条标签留出余量（v2.3 实测 90px 会把标签折成两行、
            // 连带把那一行的视觉高度撑开）。标签改短后这里仍保持 108px，与其它编辑窗一致。
            baseTable.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108F));
            baseTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            baseTable.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108F));
            baseTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            for (int i = 0; i < 7; i++)
            {
                baseTable.RowStyles.Add(new RowStyle(SizeType.Absolute, UiTheme.RowHeight));
            }
            // 第 4 行是一行灰色说明文字（不占 34px 那么高）
            baseTable.RowStyles[4] = new RowStyle(SizeType.Absolute, 20F);
            // 备注行加高到两行文本框的高度（其余行维持 34px 的单行规格）
            baseTable.RowStyles[5] = new RowStyle(SizeType.Absolute, 54F);

            // v2.3 需求 1/3：同一行的控件必须落在同一条水平线上。
            // 做法：行高统一 34px，行首标签只锚左边（单元格内垂直居中），
            // 右侧输入控件只锚左右（横向铺满、高度不变、同样垂直居中）——
            // 之前用 Dock=Fill 时，单行 TextBox / ComboBox 的实际高度小于行高，
            // 会被顶到单元格上沿，于是和标签差四五个像素、整行看着就是歪的。

            // 分类一 / 分类二
            baseTable.Controls.Add(RowLabel("分类一："), 0, 0);
            _txtCategory1 = UiTheme.CreateTextBox();
            Stretch(baseTable, _txtCategory1, 1, 0);
            _txtCategory1.Text = _rule.Category1;
            baseTable.Controls.Add(RowLabel("分类二："), 2, 0);
            _txtCategory2 = UiTheme.CreateTextBox();
            Stretch(baseTable, _txtCategory2, 3, 0);
            _txtCategory2.Text = _rule.Category2;

            // 规则名称 / 类型
            baseTable.Controls.Add(RowLabel("规则名称："), 0, 1);
            _txtRuleName = UiTheme.CreateTextBox();
            Stretch(baseTable, _txtRuleName, 1, 1);
            _txtRuleName.Text = _rule.RuleName;

            baseTable.Controls.Add(RowLabel("类型："), 2, 1);
            _cmbRuleType = UiTheme.CreateComboBox();
            _cmbRuleType.Items.AddRange(new object[] { "文件", "文件夹" });
            _cmbRuleType.SelectedIndex = _rule.RuleType == RuleType.File ? 0 : 1;
            _cmbRuleType.SelectedIndexChanged += delegate { OnRuleTypeChanged(); };
            Stretch(baseTable, _cmbRuleType, 3, 1);

            // 服务器（v2.8）：本地 / 远程 +（选远程时才出现）远程服务器下拉。
            // 「远程服务器」列整块跟着隐藏 —— 选本地时这两格完全不占视觉，行看着依旧清爽。
            baseTable.Controls.Add(RowLabel("服务器："), 0, 2);
            _cmbSourceKind = UiTheme.CreateComboBox();
            foreach (SourceLocation k in EnumText.SourceLocationOptions)
            {
                _cmbSourceKind.Items.Add(EnumText.SourceLocationText(k));
            }
            _cmbSourceKind.SelectedIndex = _rule.IsRemote ? 1 : 0;      // 默认「本地」
            _cmbSourceKind.SelectedIndexChanged += delegate { OnSourceKindChanged(); };
            Stretch(baseTable, _cmbSourceKind, 1, 2);

            _lblRemoteServer = RowLabel("远程服务器：");
            baseTable.Controls.Add(_lblRemoteServer, 2, 2);
            _cmbRemoteServer = UiTheme.CreateComboBox();
            // 换服务器时说明文字里的示例路径要跟着变（服务器没变、只是换类型时也刷新）
            _cmbRemoteServer.SelectedIndexChanged += delegate { OnSourceKindChanged(); };
            Stretch(baseTable, _cmbRemoteServer, 3, 2);

            // 源文件路径：输入框横向铺满整行（原来写死 520px，右边空一大截），
            // 【浏览...】用「列宽 = 按钮宽 + 右边距」+ 只锚右的方式贴在行最右侧，
            // 于是它的右边缘与上一行（类型 / 分类二）控件的最右侧严格对齐。
            _lblSourcePath = RowLabel("源文件路径：");
            baseTable.Controls.Add(_lblSourcePath, 0, 3);
            var sourceRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            sourceRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            sourceRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90F));
            sourceRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            _txtSourcePath = UiTheme.CreateTextBox();
            _txtSourcePath.Text = _rule.SourcePath;
            _txtSourcePath.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            sourceRow.Controls.Add(_txtSourcePath, 0, 0);
            _btnBrowseSource = UiTheme.CreateButton("浏览...", false, 80);
            _btnBrowseSource.Anchor = AnchorStyles.Right;
            _btnBrowseSource.Click += BtnBrowseSource_Click;
            sourceRow.Controls.Add(_btnBrowseSource, 1, 0);
            baseTable.Controls.Add(sourceRow, 1, 3);
            baseTable.SetColumnSpan(sourceRow, 3);

            // 路径说明：本地 / 远程两套语义差别很大，直接在行下给一行灰字，避免填错。
            _lblSourceHint = new Label
            {
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.TextSecondary,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            };
            baseTable.Controls.Add(_lblSourceHint, 0, 4);
            baseTable.SetColumnSpan(_lblSourceHint, 4);

            // 备注（可选，最长 500 字）：默认**两行高**，可回车换行写多行；保存时保留换行。
            // 标签按「顶对齐」而不是垂直居中 —— 多行框要跟第一行文字对齐才自然。
            baseTable.Controls.Add(TopLabel("备注："), 0, 5);
            _txtRemark = UiTheme.CreateTextBox();
            _txtRemark.Dock = DockStyle.Fill;
            _txtRemark.MaxLength = 500;
            _txtRemark.Multiline = true;          // 两行高
            _txtRemark.WordWrap = true;           // 超长自动折到第二行
            _txtRemark.AcceptsReturn = true;      // v2.2：允许回车，备注重可以写多行（内容原样保留）
            _txtRemark.ScrollBars = ScrollBars.Vertical;
            _txtRemark.Text = _rule.Remark ?? string.Empty;
            baseTable.Controls.Add(_txtRemark, 1, 5);
            baseTable.SetColumnSpan(_txtRemark, 3);

            // 状态 + 提示
            baseTable.Controls.Add(RowLabel("状态："), 0, 6);
            _cmbStatus = UiTheme.CreateComboBox(120);
            _cmbStatus.Items.AddRange(new object[] { "启用", "停用" });
            _cmbStatus.SelectedIndex = _rule.Status == EnableStatus.Enabled ? 0 : 1;
            _cmbStatus.Anchor = AnchorStyles.Left;      // 固定宽度 + 单元格内垂直居中
            baseTable.Controls.Add(_cmbStatus, 1, 6);

            _lblBrowseHint = new Label
            {
                Text = string.Empty,
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.TextSecondary,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Visible = false     // 编辑模式下不显示（v2.4 起状态右侧不再提示日期通配符）
            };
            baseTable.Controls.Add(_lblBrowseHint, 2, 6);
            baseTable.SetColumnSpan(_lblBrowseHint, 2);

            grpBase.Controls.Add(baseTable);
            root.Controls.Add(grpBase, 0, 0);

            #endregion

            #region 文件列表 + 路由设置

            var center = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                Margin = new Padding(0)
            };
            _centerLayout = center;
            center.RowStyles.Add(new RowStyle(SizeType.Absolute, 232F));
            center.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            // ---- 文件列表 ----
            _grpFileList = UiTheme.CreateGroup("文件列表（不填表示复制整个文件夹内容；支持 * 通配符；“保留原文件=否”的源文件会被直接剪切到目标目录）");
            _grpFileList.Dock = DockStyle.Fill;
            _gridFiles = new DataGridView { Dock = DockStyle.Fill, AutoGenerateColumns = false, AllowUserToAddRows = false };
            UiTheme.StyleGrid(_gridFiles);
            _gridFiles.Columns.Add(new DataGridViewTextBoxColumn { Name = "colName", HeaderText = "文件名", FillWeight = 70 });
            _gridFiles.Columns.Add(new DataGridViewTextBoxColumn { Name = "colKeep", HeaderText = "保留原文件", FillWeight = 30 });
            _gridFiles.CellDoubleClick += delegate { EditFile(); };
            _fileSorter = GridSort.Attach(_gridFiles);
            GridColumnMemory.Attach(_gridFiles, "RuleEditFiles");        // 列宽记忆

            var fileBtns = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 40,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(0, 6, 0, 0)
            };
            var btnAddFile = UiTheme.CreateButton("新增", true, 80);
            var btnEditFile = UiTheme.CreateButton("修改", false, 80);
            var btnDelFile = UiTheme.CreateDangerButton("删除", 80);
            btnAddFile.Click += delegate { AddFile(); };
            btnEditFile.Click += delegate { EditFile(); };
            btnDelFile.Click += delegate { DeleteFile(); };
            fileBtns.Controls.Add(btnAddFile);
            fileBtns.Controls.Add(btnEditFile);
            fileBtns.Controls.Add(btnDelFile);

            // 右键菜单：新增 / 修改 / 删除（与下方按钮一致）
            AttachDetailMenu(_gridFiles, AddFile, EditFile, DeleteFile);

            _grpFileList.Controls.Add(_gridFiles);
            _grpFileList.Controls.Add(fileBtns);
            center.Controls.Add(_grpFileList, 0, 0);

            // ---- 路由设置 ----
            _grpTargets = UiTheme.CreateGroup("路由设置（同一个规则下路由名称不可重复）");
            _grpTargets.Dock = DockStyle.Fill;
            _gridTargets = new DataGridView { Dock = DockStyle.Fill, AutoGenerateColumns = false, AllowUserToAddRows = false };
            UiTheme.StyleGrid(_gridTargets);
            _gridTargets.Columns.Add(new DataGridViewTextBoxColumn { Name = "colTN", HeaderText = "路由名称", FillWeight = 18 });
            _gridTargets.Columns.Add(new DataGridViewTextBoxColumn { Name = "colTP", HeaderText = "目标路径", FillWeight = 36 });
            _gridTargets.Columns.Add(new DataGridViewTextBoxColumn { Name = "colTE", HeaderText = "是否解压", FillWeight = 9 });
            _gridTargets.Columns.Add(new DataGridViewTextBoxColumn { Name = "colTK", HeaderText = "保留压缩包", FillWeight = 11 });
            _gridTargets.Columns.Add(new DataGridViewTextBoxColumn { Name = "colTF", HeaderText = "筛选方式", FillWeight = 10 });
            _gridTargets.Columns.Add(new DataGridViewTextBoxColumn { Name = "colTX", HeaderText = "筛选文件", FillWeight = 26 });
            _gridTargets.CellDoubleClick += delegate { EditTarget(); };
            _targetSorter = GridSort.Attach(_gridTargets);
            GridColumnMemory.Attach(_gridTargets, "RuleEditTargets");    // 列宽记忆

            var targetBtns = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 40,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(0, 6, 0, 0)
            };
            var btnAddTarget = UiTheme.CreateButton("新增", true, 80);
            var btnCopyTarget = UiTheme.CreateButton("复制", false, 80);   // v2.3 需求 2：放在【新增】与【修改】中间
            var btnEditTarget = UiTheme.CreateButton("修改", false, 80);
            var btnDelTarget = UiTheme.CreateDangerButton("删除", 80);
            btnAddTarget.Click += delegate { AddTarget(); };
            btnCopyTarget.Click += delegate { DuplicateTarget(); };
            btnEditTarget.Click += delegate { EditTarget(); };
            btnDelTarget.Click += delegate { DeleteTarget(); };
            targetBtns.Controls.Add(btnAddTarget);
            targetBtns.Controls.Add(btnCopyTarget);
            targetBtns.Controls.Add(btnEditTarget);
            targetBtns.Controls.Add(btnDelTarget);

            // 右键菜单：新增 / 复制 / 修改 / 删除（与下方按钮一致）
            AttachDetailMenu(_gridTargets, AddTarget, EditTarget, DeleteTarget, DuplicateTarget);

            _grpTargets.Controls.Add(_gridTargets);
            _grpTargets.Controls.Add(targetBtns);
            center.Controls.Add(_grpTargets, 0, 1);

            root.Controls.Add(center, 0, 1);

            #endregion

            #region 底部按钮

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
            root.Controls.Add(bottom, 0, 2);

            CancelButton = _btnCancel;

            #endregion

            Controls.Add(root);

            RefreshFileGrid();
            RefreshTargetGrid();
            LoadRemoteServers();      // 先灌远程服务器下拉，再按「服务器=本地/远程」决定显隐
            OnRuleTypeChanged();

            if (_browse) ApplyBrowseMode();
        }

        #region 布局小工具（v2.3：保证同一行的控件落在同一条水平线上）

        /// <summary>
        /// 单行字段的行首标签：只锚左边（不锚上下），TableLayoutPanel 就会把它在单元格内
        /// **垂直居中**，与右侧的输入框 / 下拉框落在同一条水平线上。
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

        #region 浏览（只读）模式

        /// <summary>
        /// 浏览模式：整窗控件只读，并把配置里的日期通配符按「有效业务日期」替换后展示。
        /// 有效业务日期由主界面按所属任务的「业务日期偏移」换算好后传入，保证与执行时一致。
        /// </summary>
        private void ApplyBrowseMode()
        {
            DateTime businessDate = _browseDate.HasValue ? _browseDate.Value : AppServices.Monitor.BusinessDate;

            _lblBrowseHint.Visible = true;     // 仅浏览模式显示（编辑模式隐藏）

            if (_resolveBrowseDate)
            {
                // 1) 日期通配符按业务日期替换
                _txtSourcePath.Text = PathResolver.ResolveText(_txtSourcePath.Text, businessDate);
                foreach (RouteTarget t in _rule.Targets)
                {
                    t.TargetPath = PathResolver.ResolveText(t.TargetPath, businessDate);
                }
                foreach (RuleFileItem f in _rule.FileItems)
                {
                    f.FileName = PathResolver.ResolveText(f.FileName, businessDate);
                }
                RefreshFileGrid();
                RefreshTargetGrid();

                _lblBrowseHint.Text = string.Format(
                    "浏览模式（只读）：路径中的日期通配符已按业务日期 {0:yyyy-MM-dd} 替换。",
                    businessDate);
            }
            else
            {
                // 不替换：原样保留 [yyyyMMdd] 之类的通配符，便于看清楚规则本身是怎么配的
                _lblBrowseHint.Text =
                    "浏览模式（只读）：按规则原文显示，路径中的日期通配符（如 [yyyyMMdd]）保持原样。";
            }

            // 2) 整窗控件只读
            BrowseMode.Apply(this);

            // 明细列表在浏览模式下彻底只读：双击 / 右键都不会再进入编辑窗口
            _grpFileList.Text = " 文件列表（只读浏览）";
            _grpTargets.Text = " 路由设置（只读浏览）";

            // 3) 底部按钮：保存 -> 关闭
            _btnOk.Text = "关闭";
            _btnOk.Enabled = true;
            _btnCancel.Visible = false;
            CancelButton = _btnOk;

            Text = "浏览规则（只读）";
        }

        #endregion

        private void OnRuleTypeChanged()
        {
            bool isFolder = _cmbRuleType.SelectedIndex == 1;
            _grpFileList.Visible = isFolder;
            _btnBrowseSource.Text = isFolder ? "浏览..." : "浏览...";

            // 文件列表区整块隐藏时，它占的那 232px 也要一起收掉 ——
            // 否则「文件」类型的规则编辑窗里会留出一大块空白，把下面的路由设置顶到底部。
            if (_centerLayout != null)
            {
                _centerLayout.RowStyles[0] =
                    new RowStyle(SizeType.Absolute, isFolder ? 232F : 0F);
            }

            // 「是否解压 / 保留压缩包」两列只对「文件」类型有意义，切类型时要重新渲染
            RefreshTargetGrid();

            // 路径说明文字里带了「文件 / 文件夹」两种示例，切类型时一起刷新
            if (_cmbSourceKind != null) OnSourceKindChanged();
        }

        #region 服务器（本地 / 远程，v2.8）

        /// <summary>远程服务器下拉项：只带 Id 与展示文案（<see cref="RemoteServerRepository.GetAllForPick"/>
        /// 返回的是不含密码的轻量对象，下拉里也不该带密码）。</summary>
        private sealed class ServerPickItem
        {
            public long Id;
            public string Text;

            public override string ToString()
            {
                return Text ?? string.Empty;
            }
        }

        /// <summary>把远程服务器灌进下拉，并尽量选中规则原本绑定的那一台。</summary>
        private void LoadRemoteServers()
        {
            _cmbRemoteServer.Items.Clear();
            List<RemoteServer> servers = null;
            try
            {
                servers = AppServices.RemoteServerRepository.GetAllForPick();
            }
            catch (Exception ex)
            {
                LogService.Error(ex, "加载远程服务器列表失败");
            }

            if (servers != null)
            {
                foreach (RemoteServer s in servers)
                {
                    _cmbRemoteServer.Items.Add(new ServerPickItem
                    {
                        Id = s.Id,
                        Text = string.Format("{0}（{1} {2}）", s.Name, s.ServerTypeText, s.EndpointText)
                    });
                }
            }

            if (_cmbRemoteServer.Items.Count == 0) return;

            // 选中原绑定；原服务器已被删除时回落到第一台（启用校验会在列表页再拦一次）
            int pick = 0;
            for (int i = 0; i < _cmbRemoteServer.Items.Count; i++)
            {
                var it = _cmbRemoteServer.Items[i] as ServerPickItem;
                if (it != null && it.Id == _rule.RemoteServerId) { pick = i; break; }
            }
            _cmbRemoteServer.SelectedIndex = pick;
        }

        /// <summary>下拉里当前选中的服务器 Id（未选 / 没有服务器时为 0）</summary>
        private long SelectedServerId
        {
            get
            {
                var it = _cmbRemoteServer.SelectedItem as ServerPickItem;
                return it == null ? 0 : it.Id;
            }
        }

        /// <summary>「服务器」是否选了「远程」</summary>
        private bool IsRemoteSource
        {
            get { return _cmbSourceKind.SelectedIndex == 1; }
        }

        /// <summary>
        /// 「服务器」切换（v2.8）：
        ///   · 远程 —— 露出远程服务器下拉，源路径改成「远程路径」语义（相对根路径），
        ///             【浏览...】**隐藏**（远程目录要用对端凭据才能列，本地文件夹对话框选不了）；
        ///   · 本地 —— 恢复原样，源路径必须是本地绝对路径。
        /// </summary>
        private void OnSourceKindChanged()
        {
            if (_lblSourceHint == null || _cmbRemoteServer == null) return;   // 构造期早于控件创建
            bool remote = IsRemoteSource;
            bool isFileRule = _cmbRuleType.SelectedIndex == 0;

            _lblRemoteServer.Visible = remote;
            _cmbRemoteServer.Visible = remote;

            _lblSourcePath.Text = remote ? "远程路径：" : "源文件路径：";
            _btnBrowseSource.Visible = !remote;

            if (!remote)
            {
                _lblSourceHint.Text = isFileRule
                    ? "必须是本地绝对路径（可含 * 与日期通配符，如 [yyyyMMdd]）；文件型规则请写到文件名。"
                    : "必须是本地绝对路径或 UNC 路径（可含日期通配符，如 D:\\来件\\[yyyyMMdd]）。";
                _lblSourceHint.ForeColor = UiTheme.TextSecondary;
                return;
            }

            var pick = _cmbRemoteServer.SelectedItem as ServerPickItem;
            if (pick == null)
            {
                _lblSourceHint.Text = "还没有配置任何远程服务器，请先到【远程服务器】里新增一台再回来选择。";
                _lblSourceHint.ForeColor = UiTheme.Danger;
                return;
            }

            _lblSourceHint.Text = string.Format(
                "填「相对」服务器根路径的部分，不用重复写服务器地址与根路径（例：{0}）。",
                isFileRule ? "2026\\03\\发票.xlsx 或 2026\\03\\*.pdf" : "2026\\03");
            _lblSourceHint.ForeColor = UiTheme.TextSecondary;
        }

        /// <summary>是否写成了盘符路径 / UNC 路径（远程时不允许这么填）</summary>
        private static bool LooksLikeLocalAbsolute(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            if (path.StartsWith("\\\\", StringComparison.Ordinal)) return true;   // UNC
            return path.Length >= 2 && path[1] == ':' &&
                   ((path[0] >= 'A' && path[0] <= 'Z') || (path[0] >= 'a' && path[0] <= 'z'));
        }

        #endregion

        /// <summary>
        /// 明细表格（文件列表 / 路由设置列表）的右键菜单：新增 / 修改 / 删除。
        /// 与表格下方那一排按钮功能一致，方便只用鼠标操作。
        /// </summary>
        /// <param name="copy">「复制」动作；为 null 时不生成该菜单项（文件列表只用新增/修改/删除）</param>
        private void AttachDetailMenu(DataGridView grid, Action add, Action edit, Action del, Action copy = null)
        {
            var menu = UiTheme.CreateMenu();

            var miAdd = new ToolStripMenuItem("新增");
            var miCopy = copy == null ? null : new ToolStripMenuItem("复制");
            var miEdit = new ToolStripMenuItem("修改");
            var miDelete = new ToolStripMenuItem("删除");

            miAdd.Click += delegate { add(); };
            if (miCopy != null) miCopy.Click += delegate { copy(); };
            miEdit.Click += delegate { edit(); };
            miDelete.Click += delegate { del(); };

            menu.Items.Add(miAdd);
            if (miCopy != null) menu.Items.Add(miCopy);
            menu.Items.Add(miEdit);
            menu.Items.Add(miDelete);

            menu.Opening += delegate
            {
                bool has = grid.CurrentRow != null;
                if (miCopy != null) miCopy.Enabled = has;
                miEdit.Enabled = has;
                miDelete.Enabled = has;
            };

            UiTheme.AttachGridMenu(grid, menu);
        }

        #region 文件列表操作

        private void RefreshFileGrid()
        {
            _gridFiles.Rows.Clear();
            foreach (RuleFileItem item in _rule.FileItems)
            {
                int idx = _gridFiles.Rows.Add(item.FileName, item.KeepSource ? "是" : "否");
                _gridFiles.Rows[idx].Tag = item;
                if (!item.KeepSource)
                {
                    _gridFiles.Rows[idx].Cells[1].Style.ForeColor = UiTheme.Danger;
                    _gridFiles.Rows[idx].Cells[1].Style.Font = UiTheme.FontBold;
                }
            }
            if (_fileSorter != null) _fileSorter.Apply();
        }

        private void AddFile()
        {
            // 浏览（只读）模式下不允许任何编辑操作（双击明细行也不会进入编辑窗口）
            if (_browse) return;

            var item = new RuleFileItem { KeepSource = true };
            while (true)
            {
                using (var dlg = new FileItemEditForm(item, true))
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                }
                if (!ExistsFile(item.FileName, null)) break;

                // 重名：提示后重新打开窗口（保留刚填的内容），不直接关掉
                Dialogs.Warn(this, "已存在相同的文件名配置【" + item.FileName + "】，请修改后重新提交。");
            }
            _rule.FileItems.Add(item);
            RefreshFileGrid();
        }

        private void EditFile()
        {
            // 浏览（只读）模式下不允许任何编辑操作（双击明细行也不会进入编辑窗口）
            if (_browse) return;

            if (_gridFiles.CurrentRow == null) return;
            var item = _gridFiles.CurrentRow.Tag as RuleFileItem;
            if (item == null) return;

            var backup = item.Clone();
            while (true)
            {
                using (var dlg = new FileItemEditForm(item, false))
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK)
                    {
                        item.FileName = backup.FileName;
                        item.KeepSource = backup.KeepSource;
                        RefreshFileGrid();
                        return;
                    }
                }
                if (!ExistsFile(item.FileName, item)) break;

                // 重名：提示后重新打开窗口，不直接关掉
                Dialogs.Warn(this, "已存在相同的文件名配置【" + item.FileName + "】，请修改后重新提交。");
            }
            RefreshFileGrid();
        }

        private bool ExistsFile(string name, RuleFileItem except)
        {
            foreach (RuleFileItem i in _rule.FileItems)
            {
                if (ReferenceEquals(i, except)) continue;
                if (string.Equals(i.FileName, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private void DeleteFile()
        {
            // 浏览（只读）模式下不允许任何编辑操作（双击明细行也不会进入编辑窗口）
            if (_browse) return;

            if (_gridFiles.CurrentRow == null) return;
            var item = _gridFiles.CurrentRow.Tag as RuleFileItem;
            if (item == null) return;
            if (!Dialogs.ConfirmYesNo(this, "确定删除文件【" + item.FileName + "】吗？")) return;
            _rule.FileItems.Remove(item);
            RefreshFileGrid();
        }

        #endregion

        #region 路由设置操作

        private void RefreshTargetGrid()
        {
            _gridTargets.Rows.Clear();
            bool isFile = _cmbRuleType.SelectedIndex == 0;
            foreach (RouteTarget t in _rule.Targets)
            {
                string filters = t.ExcludeItems.Count == 0
                    ? "无（全部保留）"
                    : string.Join("、", t.ExcludeItems.ConvertAll(delegate (TargetExcludeItem e) { return e.FileName; }).ToArray());

                int idx = _gridTargets.Rows.Add(
                    t.TargetName,
                    t.TargetPath,
                    isFile ? EnumText.ExtractText(t.IsExtract) : "-",
                    (isFile && t.IsExtract == ExtractOption.Yes) ? EnumText.YesNoText(t.KeepArchive) : "-",
                    EnumText.FilterModeText(t.FilterMode),
                    filters);
                _gridTargets.Rows[idx].Tag = t;
            }
            if (_targetSorter != null) _targetSorter.Apply();
        }

        private void AddTarget()
        {
            // 浏览（只读）模式下不允许任何编辑操作（双击明细行也不会进入编辑窗口）
            if (_browse) return;

            var target = new RouteTarget();
            ApplyExtractDefault(target);

            while (true)
            {
                using (var dlg = new RouteTargetEditForm(target, CurrentRuleType, true))
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                }
                if (!ExistsTargetName(target.TargetName, null)) break;

                // 重名：提示后**重新打开新增路由窗口**（保留刚填的内容），不直接关掉
                Dialogs.Warn(this,
                    "同一个规则下路由名称不可重复，已存在【" + target.TargetName + "】。" + Environment.NewLine +
                    "请修改路由名称后重新提交。");
            }
            _rule.Targets.Add(target);
            RefreshTargetGrid();
        }

        /// <summary>
        /// 「是否解压」的默认值（v2.3 需求 2）：
        /// 类型 = 文件，且源文件路径按后缀判断是压缩包（zip/rar/7z/tar/gz…）时默认「是」，
        /// 其他情况一律默认「否」。
        /// </summary>
        private void ApplyExtractDefault(RouteTarget target)
        {
            if (target == null) return;
            bool isArchive = CurrentRuleType == RuleType.File
                             && ArchiveExtractor.IsArchive(_txtSourcePath.Text.Trim());
            target.IsExtract = isArchive ? ExtractOption.Yes : ExtractOption.No;
        }

        /// <summary>
        /// 复制路由（v2.3 需求 2）：把当前选中路由的全部配置（目标路径、是否解压、
        /// 是否保留压缩包、筛选文件方式与筛选文件列表）带出来，只把路由名称预填成「xxx_副本」，
        /// 用户在窗口里确认或改名后保存。与【复制规则】的做法保持一致。
        /// </summary>
        private void DuplicateTarget()
        {
            // 浏览（只读）模式下不允许任何编辑操作
            if (_browse) return;

            if (_gridTargets.CurrentRow == null)
            {
                Dialogs.Info(this, "请先选择一条要复制的路由。");
                return;
            }
            var source = _gridTargets.CurrentRow.Tag as RouteTarget;
            if (source == null) return;

            RouteTarget copy = source.Clone();
            copy.Id = 0;
            copy.TargetName = SuggestCopyTargetName(source.TargetName);

            while (true)
            {
                using (var dlg = new RouteTargetEditForm(copy, CurrentRuleType, true,
                                                         "复制路由（除路由名称外，其余配置已带出）"))
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                }
                if (!ExistsTargetName(copy.TargetName, null)) break;

                // 重名：提示后重新打开窗口（保留带出的内容），不直接关掉
                Dialogs.Warn(this,
                    "同一个规则下路由名称不可重复，已存在【" + copy.TargetName + "】。" + Environment.NewLine +
                    "请修改路由名称后重新提交。");
            }
            _rule.Targets.Add(copy);
            RefreshTargetGrid();
        }

        /// <summary>生成一个不与本规则下已有路由重名的默认名称</summary>
        private string SuggestCopyTargetName(string baseName)
        {
            string name = baseName + "_副本";
            int i = 2;
            while (ExistsTargetName(name, null))
            {
                name = baseName + "_副本" + i;
                i++;
                if (i > 999) break;
            }
            return name;
        }

        private void EditTarget()
        {
            // 浏览（只读）模式下不允许任何编辑操作（双击明细行也不会进入编辑窗口）
            if (_browse) return;

            if (_gridTargets.CurrentRow == null) return;
            var target = _gridTargets.CurrentRow.Tag as RouteTarget;
            if (target == null) return;

            RouteTarget backup = target.Clone();
            while (true)
            {
                using (var dlg = new RouteTargetEditForm(target, CurrentRuleType, false))
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK)
                    {
                        CopyTarget(backup, target);
                        RefreshTargetGrid();
                        return;
                    }
                }
                if (!ExistsTargetName(target.TargetName, target)) break;

                // 重名：提示后重新打开窗口，不直接关掉
                Dialogs.Warn(this,
                    "同一个规则下路由名称不可重复，已存在【" + target.TargetName + "】。" + Environment.NewLine +
                    "请修改路由名称后重新提交。");
            }
            RefreshTargetGrid();
        }

        private static void CopyTarget(RouteTarget from, RouteTarget to)
        {
            to.TargetName = from.TargetName;
            to.TargetPath = from.TargetPath;
            to.IsExtract = from.IsExtract;
            to.KeepArchive = from.KeepArchive;
            to.FilterMode = from.FilterMode;
            to.ExcludeItems.Clear();
            foreach (TargetExcludeItem e in from.ExcludeItems)
            {
                to.ExcludeItems.Add(new TargetExcludeItem { FileName = e.FileName });
            }
        }

        private bool ExistsTargetName(string name, RouteTarget except)
        {
            foreach (RouteTarget t in _rule.Targets)
            {
                if (ReferenceEquals(t, except)) continue;
                if (string.Equals(t.TargetName, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private void DeleteTarget()
        {
            // 浏览（只读）模式下不允许任何编辑操作（双击明细行也不会进入编辑窗口）
            if (_browse) return;

            if (_gridTargets.CurrentRow == null) return;
            var target = _gridTargets.CurrentRow.Tag as RouteTarget;
            if (target == null) return;
            if (!Dialogs.ConfirmYesNo(this, "确定删除路由【" + target.TargetName + "】吗？")) return;
            _rule.Targets.Remove(target);
            RefreshTargetGrid();
        }

        private RuleType CurrentRuleType
        {
            get { return _cmbRuleType.SelectedIndex == 1 ? RuleType.Folder : RuleType.File; }
        }

        #endregion

        private void BtnBrowseSource_Click(object sender, EventArgs e)
        {
            // 远程源不由本地对话框选（按钮在远程时已隐藏，这里再兜一道）
            if (IsRemoteSource) return;

            if (CurrentRuleType == RuleType.File)
            {
                using (var dlg = new OpenFileDialog())
                {
                    dlg.Title = "请选择源文件（支持手工补充 * 与日期通配符）";
                    dlg.Filter = "所有文件(*.*)|*.*";
                    dlg.CheckFileExists = false;
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        _txtSourcePath.Text = dlg.FileName;
                    }
                }
            }
            else
            {
                using (var dlg = new FolderBrowserDialog())
                {
                    dlg.Description = "请选择源文件夹（支持手工补充 * 与日期通配符）";
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        _txtSourcePath.Text = dlg.SelectedPath;
                    }
                }
            }
        }

        /// <summary>
        /// 收集规则里所有「可能写日期占位符」的文本（源路径、文件项、路由目标、筛选列表），
        /// 供 <see cref="DatePlaceholder.DescribeInvalidCasePlaceholders"/> 检查大小写写法（v2.7）。
        /// </summary>
        private static string[] BuildPlaceholderTexts(string source, RouteRule rule)
        {
            var texts = new List<string>();
            if (!string.IsNullOrEmpty(source)) texts.Add(source);
            if (rule != null)
            {
                if (rule.FileItems != null)
                {
                    foreach (RuleFileItem item in rule.FileItems)
                    {
                        if (item != null && !string.IsNullOrEmpty(item.FileName)) texts.Add(item.FileName);
                    }
                }
                if (rule.Targets != null)
                {
                    foreach (RouteTarget t in rule.Targets)
                    {
                        if (t == null) continue;
                        if (!string.IsNullOrEmpty(t.TargetPath)) texts.Add(t.TargetPath);
                        if (t.ExcludeItems == null) continue;
                        foreach (TargetExcludeItem e in t.ExcludeItems)
                        {
                            if (e != null && !string.IsNullOrEmpty(e.FileName)) texts.Add(e.FileName);
                        }
                    }
                }
            }
            return texts.ToArray();
        }

        private void BtnOk_Click(object sender, EventArgs e)
        {
            // 浏览（只读）模式：不做任何保存，直接关闭
            if (_browse)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }

            // ---- 校验 ----
            string c1 = _txtCategory1.Text.Trim();
            string c2 = _txtCategory2.Text.Trim();
            string name = _txtRuleName.Text.Trim();
            string source = _txtSourcePath.Text.Trim();
            RuleType type = CurrentRuleType;

            if (string.IsNullOrEmpty(name))
            {
                Dialogs.Warn(this, "规则名称不能为空。");
                _txtRuleName.Focus();
                return;
            }
            if (!string.IsNullOrEmpty(c2) && string.IsNullOrEmpty(c1))
            {
                Dialogs.Warn(this, "填写了分类二时，分类一不能为空。");
                _txtCategory1.Focus();
                return;
            }
            // ---- 源位置（v2.8）：本地 / 远程 两套校验口径 ----
            bool remote = IsRemoteSource;
            long serverId = SelectedServerId;
            RemoteServer server = null;

            if (string.IsNullOrEmpty(source))
            {
                Dialogs.Warn(this, remote ? "远程路径不能为空。" : "源文件路径不能为空。");
                _txtSourcePath.Focus();
                return;
            }

            if (remote)
            {
                if (serverId <= 0)
                {
                    Dialogs.Warn(this, _cmbRemoteServer.Items.Count == 0
                        ? "还没有配置任何远程服务器。请先到【远程服务器】里新增一台，再回来选择。"
                        : "请选择这条规则要使用的远程服务器。");
                    _cmbRemoteServer.Focus();
                    return;
                }

                // 停用 → 启用 的那条校验在列表页做；这里只管「保存时服务器还在不在」，
                // 否则会存下一个指向已删除服务器的 RemoteServerId（执行期永远取不到）。
                try { server = AppServices.RemoteServerRepository.GetById(serverId); }
                catch (Exception ex) { LogService.Error(ex, "读取远程服务器失败"); }

                if (server == null)
                {
                    Dialogs.Warn(this, "所选远程服务器已被删除，请重新选择后再保存。");
                    LoadRemoteServers();
                    _cmbRemoteServer.Focus();
                    return;
                }

                if (LooksLikeLocalAbsolute(source))
                {
                    Dialogs.Warn(this,
                        "源位置为【远程】时，远程路径只填「相对服务器根路径」的那一段，" + Environment.NewLine +
                        "不要填盘符路径（如 D:/data）或 UNC 路径（如 //192.168.1.10/share）。" + Environment.NewLine + Environment.NewLine +
                        "服务器地址与根路径在【远程服务器】里配置。");
                    _txtSourcePath.Focus();
                    return;
                }
            }
            else if (!FileUtil.IsValidPath(source))
            {
                Dialogs.Warn(this, "源文件路径必须是绝对路径。");
                _txtSourcePath.Focus();
                return;
            }
            if (AppServices.RuleRepository.ExistsName(name, _rule.Id))
            {
                Dialogs.Warn(this, "规则名称【" + name + "】已存在，请更换。");
                _txtRuleName.Focus();
                return;
            }
            if (_rule.Targets.Count == 0)
            {
                Dialogs.Warn(this, "请至少配置一个路由目标。");
                return;
            }

            // v2.6.3：目标路径护栏 —— ①同一规则内不得重复；②文件夹型规则的目标不得落在源目录内部。
            // 之前全项目没有任何这类校验，而执行侧是**递归**枚举的：目标填成源目录的子目录
            //（或用【复制路由】只改名不改路径），定时扫描下会每轮把上一轮的产出当新文件再搬一层，
            // 目录树逐轮加深、文件数指数增长，磁盘很快被写满（实时模式有「自身输出目录」兜底，
            // 定时模式没有任何兜底）。执行侧另有运行期硬拦截，见 RuleExecutor.ExecuteFolderToTarget。
            //
            // v2.7（A4）：改成**整体走 RuleExecutor.Validate**（同一个口径），不再只挑目标路径那一项。
            // 前面已经拦掉的（名称空 / 源路径空 / 无路由）不会重复出现，这里补的是此前漏掉的缺口
            //（路由名为空、路由目标为空等），提示文案仍沿用 Validate 里的原文。
            var probe = new RouteRule
            {
                RuleName = name,
                RuleType = type,
                // 远程时用「拼好的完整路径」去校验目标路径，语义与执行期一致
                //（本地目标不可能落在远程源目录内部，校验天然通过）
                SourcePath = remote ? server.BuildFullPath(source) : source,
                Targets = _rule.Targets,
                FileItems = _rule.FileItems
            };
            List<string> validateErrors = RuleExecutor.Validate(probe);
            if (validateErrors.Count > 0)
            {
                Dialogs.Warn(this, string.Join(Environment.NewLine, validateErrors.ToArray()));
                return;
            }

            // v2.7（A4）：大写日期占位符（[YYYYMMDD] 这种）此前是**静默失效**的 —— 不替换、不报错、
            // 界面上也不提示。保存时统一提示一次，让用户自己决定是否继续（不硬拦，历史配置可能就想要方括号）。
            string suspicious = DatePlaceholder.DescribeInvalidCasePlaceholders(
                BuildPlaceholderTexts(source, _rule));
            if (suspicious != null &&
                !Dialogs.ConfirmYesNo(this, suspicious + Environment.NewLine + Environment.NewLine + "仍要保存吗？",
                    "日期占位符大小写"))
            {
                _txtSourcePath.Focus();
                return;
            }
            if (type == RuleType.File)
            {
                foreach (RouteTarget t in _rule.Targets)
                {
                    // 文件类型必须明确“是否解压”
                    if (t.IsExtract != ExtractOption.Yes && t.IsExtract != ExtractOption.No)
                    {
                        Dialogs.Warn(this, "路由【" + t.TargetName + "】的“是否解压”未设置。");
                        return;
                    }
                }
            }

            // ---- 保存 ----
            _rule.Category1 = c1;
            _rule.Category2 = c2;
            _rule.RuleName = name;
            _rule.RuleType = type;
            _rule.SourcePath = source;
            _rule.Remark = RemarkText.Normalize(_txtRemark.Text);
            _rule.Status = (_cmbStatus.SelectedIndex == 0) ? EnableStatus.Enabled : EnableStatus.Disabled;
            // v2.8：源位置 + 引用的远程服务器（切回本地时把 RemoteServerId 清 0，
            // 避免留下一条指向服务器的“僵尸引用”把服务器卡住不让删）
            _rule.SourceKind = remote ? SourceLocation.Remote : SourceLocation.Local;
            _rule.RemoteServerId = remote ? serverId : 0;
            _rule.RemoteServerName = remote && server != null ? server.Name : string.Empty;

            try
            {
                if (_isNew)
                {
                    AppServices.RuleRepository.Insert(_rule);
                }
                else
                {
                    AppServices.RuleRepository.Update(_rule);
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
