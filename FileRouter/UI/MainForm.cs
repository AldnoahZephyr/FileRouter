using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using FileRouter.Common;
using FileRouter.Core;
using FileRouter.Core.Logging;
using FileRouter.Models;
using FileRouter.UI.Widgets;

namespace FileRouter.UI
{
    /// <summary>
    /// 主界面：路由监控 + 实时控制台。
    /// 特点：
    ///   · 整窗不可关闭（右上角 × 只最小化到托盘，托盘【退出系统】才真正退出）；
    ///   · 采用「多标签页」形态：第一个标签固定为【主页】，不可关闭；
    ///     远程服务器 / 规则设置 / 任务设置 / 日志查询 / 参数设置 作为**可关闭**标签页与主页并列显示，
    ///     打开后随时可以点标签上的 × 关闭，互不阻塞；
    ///   · 软件启动后自动开启监控，退出前自动停止；
    ///   · 提供【开始监控 / 停止监控】**同一个按钮**的手动开关（点击后文字、图标与配色同步切换）；
    ///     业务日期恒为当前系统日期（只读）。
    /// </summary>
    public class MainForm : Form
    {
        private const int ConsoleFlushIntervalMs = 400;
        private const int ConsoleTrimThresholdExtra = 1000;
        /// <summary>标签页右侧下拉/关闭按钮的判定宽度</summary>
        private const int TabCloseZoneWidth = 24;

        private MenuStrip _menu;
        private TabControl _tabs;
        private TabPage _pageHome;
        /// <summary>已内嵌到标签页中的子界面（标题 -> 标签页 + 窗体）</summary>
        private readonly List<HostedPage> _hostedPages = new List<HostedPage>();
        /// <summary>鼠标当前悬停的可关闭标签页码（-1 表示无）</summary>
        private int _hoverCloseTab = -1;
        /// <summary>Alt+字母 菜单快捷键的消息过滤器（内嵌页获得焦点时原生菜单收不到该消息）</summary>
        private IMessageFilter _altFilter;

        private Panel _topPanel;
        /// <summary>顶部「当前日期 / 运行状态 / 监控开关 / 执行」那一行（按通用开关重建）</summary>
        private FieldRow _homeBar;
        private DateTimePicker _dtpBusinessDate;
        /// <summary>监控开关：同一个按钮在「开始监控 / 停止监控」两种语义间切换（文字 + 图标 + 配色同步变化）</summary>
        private AccentButton _btnMonitor;
        /// <summary>主页任务列表的手动执行按钮（仅在【参数设置 - 通用】允许时展示，始终靠最右）</summary>
        private AccentButton _btnExecute;
        /// <summary>当前生效的主页通用开关（缓存一份，避免每次重建布局都去读库）</summary>
        private bool _homeShowConsole = true;
        private bool _homeShowMonitorButton = true;
        private bool _homeAllowManualExecute;
        /// <summary>任务列表是否按分组展示（v2.6，开启后树多一层：分组 → 任务 → 规则）</summary>
        private bool _homeGroupTasks;
        /// <summary>空分组在树上的显示名（**取自模型常量**，与任务列表「分组」列同一口径）</summary>
        private const string UngroupedName = MonitorTask.UngroupedGroupName;
        private Label _lblStatus;
        private SplitContainer _split;
        private TreeView _tree;
        private Label _lblTreeCount;
        /// <summary>监控任务列表的用法提示（挂在树上，不再写进分组标题）</summary>
        private ToolTip _treeTip;
        private RichTextBox _console;
        /// <summary>
        /// 控制台是否处于「挂起渲染」状态（v2.9.14）。
        /// 窗口不可见 / 控制台被折叠 / 控件还没有真实尺寸时置位 —— 这期间**一个字都不往控件里写**。
        /// </summary>
        private bool _consoleSuspended;
        /// <summary>
        /// 挂起期间丢弃过增量，恢复时必须以内存环形缓冲为源**整屏重铺**（v2.9.14）。
        /// 置位期间控制台里的内容是不可信的（旧尺寸下排的版），不能只追加不回炉。
        /// </summary>
        private bool _consoleNeedFullRender;
        /// <summary>控制台右键菜单（清空控制台；原先的底部按钮已去掉）</summary>
        private ContextMenuStrip _consoleMenu;
        private StatusStrip _statusStrip;
        private ToolStripStatusLabel _statusLabel;
        /// <summary>状态栏最右侧的当前日期</summary>
        private ToolStripStatusLabel _dateLabel;

        /// <summary>一个已内嵌到标签页中的子界面</summary>
        private sealed class HostedPage
        {
            public string Title;
            public TabPage Page;
            public Form Content;
        }

        private NotifyIcon _trayIcon;
        private ContextMenuStrip _trayMenu;
        private ToolStripMenuItem _trayShowItem;

        private readonly ConcurrentQueue<string> _pendingLines = new ConcurrentQueue<string>();
        private readonly Timer _consoleTimer = new Timer();
        private readonly Timer _refreshTimer = new Timer();

        private int _consoleLineCount;
        /// <summary>已排队一次任务树重建（用于合并多次刷新请求）</summary>
        private bool _treeRefreshPending;
        /// <summary>正在批量同步任务树的勾选状态（用于抑制 AfterCheck 的递归回弹）</summary>
        private bool _syncingTreeCheck;
        /// <summary>
        /// 分组节点的树标记（v2.6）。用它区分「分组层」与「任务/规则层」：
        /// 分组节点没有对应的业务实体，勾选它只是「把它下面的任务全部勾上」。
        /// </summary>
        private sealed class TaskGroupTag
        {
            public string Name;
        }
        /// <summary>被用户手工收起过的分组（重建树时保留收起状态；默认是展开的，好让任务直接可见）</summary>
        private readonly HashSet<string> _collapsedGroupKeys = new HashSet<string>(StringComparer.Ordinal);
        private bool _reallyExit;
        /// <summary>
        /// 定时自动退出/重启（参数设置 - 通用）。到点后触发 <see cref="AutoExit_Triggered"/>；
        /// 轮询间隔 5 秒，时点判定用「上次巡检 &lt; 目标 ≤ 现在」，程序忙起来跳过某一秒也不会漏触发。
        /// </summary>
        private AutoExitService _autoExit;
        private bool _trayTipShown;
        private bool? _lastRunningUi;
        private string _lastStateSignature = string.Empty;
        /// <summary>最小化到托盘前的窗口状态（用于恢复时保持一致）</summary>
        private FormWindowState _lastWindowState = FormWindowState.Maximized;

        /// <summary>
        /// 定时重启后「保持重启前的界面形态」（v2.9.8）：重启前是隐藏到托盘的，
        /// 新进程启动时不能把主界面闪出来。见 <see cref="SetVisibleCore"/>。
        /// </summary>
        private bool _startHidden;

        /// <summary>主页初始化是否已跑过（v2.9.8，见 <see cref="InitializeHomeUi"/>）</summary>
        private bool _homeUiInitialized;

        public MainForm()
        {
            BuildUi();
            HookEvents();

            _consoleTimer.Interval = ConsoleFlushIntervalMs;
            _consoleTimer.Tick += ConsoleTimer_Tick;
            _consoleTimer.Start();

            _refreshTimer.Interval = 3000;
            _refreshTimer.Tick += RefreshTimer_Tick;
            _refreshTimer.Start();

            // 定时自动退出/重启：设置默认关闭，未启用时定时器只是空转（每 5 秒读一次设置，开销可忽略）
            _autoExit = new AutoExitService(AppServices.SettingRepository,
                delegate { return AppServices.TaskRepository.GetAll(); });
            _autoExit.Triggered += AutoExit_Triggered;
            _autoExit.Start();
            FormClosed += delegate { _autoExit.Dispose(); };

            // v2.9.8：只有定时重启才会带 --window=，把恢复结果记一条 —— 现场核对
            // 「重启完到底显示成什么样」不用再猜（普通双击启动不写，不刷屏）。
            if (Program.WindowArgSpecified)
            {
                LogService.Info("定时重启：已按重启前的状态恢复界面（{0}）", WindowModeText(Program.StartupWindow));
            }
        }

        #region 界面构建

        private void BuildUi()
        {
            UiTheme.ApplyForm(this, "文件路由系统", new Size(1240, 800), true);
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(1024, 680);
            Icon = AppIcon.Window;
            ShowInTaskbar = true;
            // 默认最大化打开；最小化到托盘后再恢复时也会回到最大化。
            // v2.9.8：定时重启时按**重启前**的形态恢复（由命令行 --window=... 带过来），
            // 普通启动不带该参数，仍然是最大化 —— 与历史行为完全一致。
            switch (Program.StartupWindow)
            {
                case Program.StartupWindowMode.Normal:
                    WindowState = FormWindowState.Normal;
                    break;
                case Program.StartupWindowMode.Minimized:
                    WindowState = FormWindowState.Minimized;
                    break;
                case Program.StartupWindowMode.Hidden:
                    // 隐藏到托盘：窗口本身按最大化准备 —— 用户双击托盘恢复时就是最大化，
                    // 与「在最大化界面点 × 隐藏」的现有行为一致
                    WindowState = FormWindowState.Maximized;
                    _startHidden = true;
                    break;
                default:
                    WindowState = FormWindowState.Maximized;
                    break;
            }
            _lastWindowState = WindowState == FormWindowState.Minimized
                ? FormWindowState.Maximized
                : WindowState;

            // ---- 菜单 ----
            _menu = new MenuStrip { Font = UiTheme.FontNormal, BackColor = UiTheme.PanelBack, Padding = new Padding(6, 2, 0, 2) };

            // 【系统】放在最左 —— 启停监控/退出系统是最常用的入口，按使用频率排在最前
            var sysMenu = new ToolStripMenuItem("系统(&Y)") { Font = UiTheme.FontNormal };
            // 从菜单发起监控启停时，**先切回【主页】**：监控状态与任务树都在主页上，
            // 否则用户在规则/任务/日志页点完菜单后看不到任何变化（实际已经生效了）。
            sysMenu.DropDownItems.Add(MakeMenuItem("开始监控", delegate { SelectHomePage(); StartMonitor(true); }));
            sysMenu.DropDownItems.Add(MakeMenuItem("停止监控", delegate { SelectHomePage(); StopMonitor(true); }));
            sysMenu.DropDownItems.Add(new ToolStripSeparator());
            sysMenu.DropDownItems.Add(MakeMenuItem("最小化到托盘", delegate { HideToTray(true); }));
            sysMenu.DropDownItems.Add(new ToolStripSeparator());
            sysMenu.DropDownItems.Add(MakeMenuItem("退出系统", delegate { RealExit(); }));
            _menu.Items.Add(sysMenu);

            // 这几个页面以「可关闭标签页」的形式与【主页】并列打开，不再弹出模态窗口
            _menu.Items.Add(MakeMenuItem("规则设置(&R)", delegate { OpenPage("规则设置", delegate { return new RuleListForm(); }); }));
            _menu.Items.Add(MakeMenuItem("任务设置(&T)", delegate { OpenPage("任务设置", delegate { return new TaskListForm(); }); }));
            _menu.Items.Add(MakeMenuItem("日志查询(&L)", delegate { OpenPage("日志查询", delegate { return new LogQueryForm(); }); }));

            // v2.9：【参数设置】改名【设置】并变成下拉菜单，下挂三个独立页面 ——
            //   参数设置 / 日历设置 / 远程服务器。
            //   远程服务器从顶级菜单收进来：它和日历一样，都属于「先配好基础数据、规则与任务才能用」，
            //   放在设置下面比占一个顶级菜单位置更合理（顶级菜单留给规则/任务/日志这些日常操作）。
            var settingsMenu = new ToolStripMenuItem("设置(&S)") { Font = UiTheme.FontNormal };
            settingsMenu.DropDownItems.Add(MakeMenuItem("参数设置(&P)",
                delegate { OpenPage("参数设置", delegate { return new SettingsForm(); }); }));
            settingsMenu.DropDownItems.Add(MakeMenuItem("日历设置(&D)",
                delegate { OpenPage("日历设置", delegate { return new CalendarForm(); }); }));
            settingsMenu.DropDownItems.Add(MakeMenuItem("远程服务器(&M)",
                delegate { OpenPage("远程服务器", delegate { return new RemoteServerListForm(); }); }));
            _menu.Items.Add(settingsMenu);

            // v2.9.5：去掉顶级【帮助】—— 帮助入口收进【关于】弹窗（顶栏只留日常操作，
            // 少一个「点了就跳浏览器」的菜单项；手册缺失时弹窗里也不显示帮助按钮）。
            _menu.Items.Add(MakeMenuItem("关于(&A)", delegate { ShowAbout(); }));
            MainMenuStrip = _menu;

            // ---- 顶部操作区 ----
            _topPanel = new Panel { Dock = DockStyle.Top, Height = 66, BackColor = UiTheme.PanelBack, Padding = new Padding(14, 12, 14, 10) };

            // 用 FieldRow（TableLayoutPanel + 垂直居中）保证「业务日期一行」的所有控件严格在同一水平线上
            _homeBar = new FieldRow { Dock = DockStyle.Fill, Height = 40 };

            _dtpBusinessDate = new DateTimePicker
            {
                Format = DateTimePickerFormat.Custom,
                CustomFormat = "yyyy-MM-dd",
                Width = 150,
                Font = UiTheme.FontSubTitle,
                Value = DateTime.Today,
                Enabled = false,          // 业务日期只读：固定为当前系统日期
                Margin = new Padding(0, 0, 8, 0)
            };

            _lblStatus = new Label
            {
                Text = "监控运行中",
                Font = UiTheme.FontSubTitle,
                ForeColor = UiTheme.Success,
                AutoSize = false,
                Width = 130,
                Height = 30,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0)
            };

            // 监控开关是主页上最关键的控件，做成「一个按钮 + 图标 + 加粗文字」：
            //   · 未监控时 = 【▶ 开始监控】（实心主题蓝 + 白字白图标）
            //   · 运行中   = 【■ 停止监控】（浅琥珀底 + 深琥珀字与图标，刻意不用刺眼的大红）
            // 点击后按钮的文字、图标、配色同步切换，状态一眼可见。
            _btnMonitor = UiTheme.CreateAccentButton(
                "开始监控", UiTheme.Primary, 132, 34, IconAssets.MonitorStart(18), 18);
            _btnMonitor.Click += delegate
            {
                if (AppServices.Monitor.IsRunning) StopMonitor(true);
                else StartMonitor(true);
            };

            // 主页任务列表的手动执行（【参数设置 - 通用】里勾选「主页任务列表可手动执行」后才出现）：
            // 勾选任务树里的任务 / 规则节点后点它，按「主页当前日期 + 各任务的业务日期偏移」执行一次。
            _btnExecute = UiTheme.CreateAccentButton(
                "执行", UiTheme.Primary, 104, 34, IconAssets.MonitorStart(16), 16);
            _btnExecute.Click += delegate { ExecuteCheckedFromTree(); };

            // 顶部一行：当前日期 + 监控运行状态 +（可选）监控开关 + 撑开的空白 +（可选）执行按钮
            // 是否展示后两者由【参数设置 - 通用】决定，勾选变化时整行重建（见 LayoutHomeBar）。
            LayoutHomeBar();

            _topPanel.Controls.Add(_homeBar);

            // ---- 主区域 ----
            // 注意：SplitterDistance 与 PanelMinSize 的赋值顺序必须在控件完成布局后进行，
            // 否则会抛出 “SplitterDistance 必须在 Panel1MinSize 和 Width - Panel2MinSize 之间”。
            _split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                SplitterWidth = 6,
                BackColor = UiTheme.FormBack
            };

            // 监控任务
            // 分组标题保持简短；「双击可只读浏览」这类用法说明改挂在树控件的浮动提示上，
            // 既保留可发现性，又不会让标题栏拖一长串括号说明。
            var grpTasks = UiTheme.CreateGroup("监控任务列表");
            grpTasks.Dock = DockStyle.Fill;
            grpTasks.Margin = new Padding(12, 10, 12, 0);

            var treeBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 40,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = Color.Transparent,
                Padding = new Padding(0, 4, 0, 0)
            };
            var btnExpandAll = UiTheme.CreateButton("全部展开", false, 86);
            btnExpandAll.Click += delegate { ExpandAllNodes(true); };
            var btnCollapseAll = UiTheme.CreateButton("全部收缩", false, 86);
            btnCollapseAll.Click += delegate { ExpandAllNodes(false); };
            var lblTreeCount = UiTheme.CreateHint("共 0 个任务 / 0 条规则");
            lblTreeCount.Margin = new Padding(10, 8, 0, 0);
            _lblTreeCount = lblTreeCount;

            treeBar.Controls.Add(btnExpandAll);
            treeBar.Controls.Add(btnCollapseAll);
            treeBar.Controls.Add(lblTreeCount);

            _tree = new TreeView
            {
                Dock = DockStyle.Fill,
                CheckBoxes = false,
                Font = UiTheme.FontNormal,
                BorderStyle = BorderStyle.None,
                BackColor = UiTheme.PanelBack,
                ItemHeight = 24,
                ShowLines = true,
                ShowPlusMinus = true,
                ShowRootLines = true,
                HideSelection = false,
                FullRowSelect = true
            };
            _tree.NodeMouseDoubleClick += Tree_NodeMouseDoubleClick;
            // 勾选状态变化：先做「分组/任务/规则」的级联同步，再刷新【执行】按钮的可用性
            _tree.AfterCheck += Tree_AfterCheck;
            // 记录分组的展开/收起：分组默认展开（展开到任务层），用户手工收起的要记住
            _tree.AfterExpand += delegate (object s, TreeViewEventArgs e) { RememberGroupExpanded(e.Node, true); };
            _tree.AfterCollapse += delegate (object s, TreeViewEventArgs e) { RememberGroupExpanded(e.Node, false); };

            // 用法提示（替代原先写在分组标题括号里的说明）
            _treeTip = new ToolTip();
            _treeTip.SetToolTip(_tree, "双击任务 / 规则可只读浏览其完整配置，日期通配符按业务日期替换");

            grpTasks.Controls.Add(_tree);
            grpTasks.Controls.Add(treeBar);
            _split.Panel1.Controls.Add(grpTasks);

            // 控制台
            // 分组标题同样只保留名称，说明文字移到树上/由界面自解释。
            var grpConsole = UiTheme.CreateGroup("控制台");
            grpConsole.Dock = DockStyle.Fill;
            grpConsole.Margin = new Padding(12, 6, 12, 12);

            var consoleHost = new Panel { Dock = DockStyle.Fill };
            _console = new RichTextBox
            {
                Dock = DockStyle.Fill,
                Font = UiTheme.FontConsole,
                BorderStyle = BorderStyle.None,
                ReadOnly = true,
                WordWrap = false,
                ScrollBars = RichTextBoxScrollBars.Both,
                HideSelection = false,
                DetectUrls = false
            };

            // 「自动滚动到最新」原先是可勾选项，现改为**固定行为**：
            // 控制台永远跟随最新日志，避免用户误取消后以为程序“卡住了”。
            // 底部不再保留【清空控制台】按钮（占一行高度）：改为**右键菜单**，
            // 右键控制台任意位置即可【全选】【复制】【清空控制台】，与常见日志窗口的习惯一致。
            // （打开日志目录按钮一并去掉：日志目录固定为 软件目录\Logs，无需入口。）
            // 另（v2.0 需求1）：控制台**不再挂悬停提示** —— 右键菜单本身一眼可见，
            // 悬停气泡反而会挡住日志正文。
            _consoleMenu = UiTheme.CreateMenu();
            var miConsoleSelectAll = new ToolStripMenuItem("全选");
            miConsoleSelectAll.Click += delegate { SelectConsoleAll(); };
            var miConsoleCopy = new ToolStripMenuItem("复制");
            miConsoleCopy.Click += delegate { CopyConsoleSelection(); };
            var miClearConsole = new ToolStripMenuItem("清空控制台");
            miClearConsole.Click += delegate { ClearConsole(); };
            _consoleMenu.Items.Add(miConsoleSelectAll);
            _consoleMenu.Items.Add(miConsoleCopy);
            _consoleMenu.Items.Add(new ToolStripSeparator());
            _consoleMenu.Items.Add(miClearConsole);
            _console.ContextMenuStrip = _consoleMenu;

            consoleHost.Controls.Add(_console);
            grpConsole.Controls.Add(consoleHost);
            _split.Panel2.Controls.Add(grpConsole);

            // ---- 状态栏（运行概况在左，当前日期固定在最右）----
            _statusStrip = new StatusStrip { Font = UiTheme.FontSmall, BackColor = UiTheme.PanelBack };
            _statusLabel = new ToolStripStatusLabel("就绪")
            {
                Spring = true,
                TextAlign = ContentAlignment.MiddleLeft
            };
            // Spring = true 的标签会占满剩余宽度，之后添加的标签自然被推到最右侧
            _dateLabel = new ToolStripStatusLabel(string.Empty)
            {
                Spring = false,
                TextAlign = ContentAlignment.MiddleRight
            };
            _statusStrip.Items.Add(_statusLabel);
            _statusStrip.Items.Add(_dateLabel);

            // ---- 多标签容器：主页固定不可关闭，其余页面以可关闭标签页并列打开 ----
            BuildTabs();

            // ---- 按停靠优先级添加（后添加的先停靠，因此 Fill 放最前、顶部菜单放最后）----
            Controls.Add(_tabs);
            Controls.Add(_statusStrip);
            Controls.Add(_menu);

            // 内嵌子窗体获得焦点后，顶层 MainMenuStrip 收不到助记符消息，
            // 这里挂一个线程级消息过滤器把 Alt+字母 截回来（详见 AltMenuFilter）。
            _altFilter = new AltMenuFilter(this, _menu);
            Application.AddMessageFilter(_altFilter);

            BuildTray();
            ApplyConsoleTheme();
        }

        /// <summary>
        /// 主窗体的全局按键过滤器：Alt+字母 菜单快捷键 + Ctrl+W 关闭当前标签页。
        /// 背景：四个设置页以「内嵌子窗体」（TopLevel=false）形式挂在标签页里，
        /// 焦点落在子窗体内部的控件上时，WM_SYSKEYDOWN / WM_SYSCHAR 由子窗体自己的
        /// 控件链消费，顶层的 MainMenuStrip 拿不到助记符，Alt+R/T/L/S/A/Y 会失效。
        /// 这里在线程消息层直接拦截 Alt+字母，按菜单文本里的 &amp; 助记符匹配后代为点击。
        /// </summary>
        private sealed class AltMenuFilter : IMessageFilter
        {
            private const int WM_KEYDOWN = 0x0100;
            private const int WM_SYSKEYDOWN = 0x0104;

            private readonly MainForm _owner;
            private readonly MenuStrip _menu;

            public AltMenuFilter(MainForm owner, MenuStrip menu)
            {
                _owner = owner;
                _menu = menu;
            }

            public bool PreFilterMessage(ref Message m)
            {
                if (m.Msg != WM_SYSKEYDOWN && m.Msg != WM_KEYDOWN) return false;
                if (_owner == null || _menu == null) return false;

                // 只在本窗体处于显示状态、且当前没有别的活动窗体（模态弹窗）时处理。
                // 注意：不能用 ContainsFocus —— 内嵌子窗体（TopLevel=false）里的控件获得
                // 焦点时它返回 false；Form.ActiveForm 在内嵌子窗体场景下也可能拿不到主窗体，
                // 所以这里只在「确实存在另一个活动窗体」时才放行给弹窗自己处理。
                if (!_owner.Visible) return false;
                Form active = Form.ActiveForm;
                if (active != null && active != _owner) return false;

                int vk = m.WParam.ToInt32() & 0xFFFF;
                Keys mods = Control.ModifierKeys;

                // Ctrl+W：关闭当前标签页（主页固定不可关闭）
                if ((mods & Keys.Control) == Keys.Control && (mods & Keys.Alt) == Keys.None && vk == 'W')
                {
                    _owner.RequestCloseCurrentPage();
                    return true;
                }

                // ⚠ v2.9.6 起**不再拦 F1**：打开操作手册只保留【关于】弹窗里的【帮助】按钮这一条径。
                //   理由（用户要求）：F1 是个隐形入口 —— 界面上没有任何提示，用户不会去按，
                //   却会和「F1 是系统帮助键」的默认认知打架（焦点在内嵌页的表格 / 编辑框时，
                //   按 F1 到底该给谁的帮助也说不清）。少一个入口，少一类「按了没反应」的报障。
                //   下面这句仍然保留：F1 是 WM_KEYDOWN，不进这句之后的分支，自然就没人管它了。
                if (m.Msg != WM_SYSKEYDOWN) return false;

                // 只处理 Alt + A~Z（Alt 组合键才会产生 WM_SYSKEYDOWN）
                if (vk < 'A' || vk > 'Z') return false;

                // 菜单已展开时交给菜单自己处理，避免一次按键触发两次
                for (int i = 0; i < _menu.Items.Count; i++)
                {
                    var opened = _menu.Items[i] as ToolStripMenuItem;
                    if (opened == null || !opened.DropDown.IsHandleCreated) continue;
                    if (opened.DropDown.Visible) return false;
                }

                char key = (char)vk;

                // 第一轮：顶级菜单。带下拉的只负责把菜单展开（PerformClick 不会展开下拉），
                // 例：v2.9 起 Alt+S 打开【设置】下拉。
                for (int i = 0; i < _menu.Items.Count; i++)
                {
                    var item = _menu.Items[i] as ToolStripMenuItem;
                    if (item == null) continue;
                    if (ExtractMnemonic(item.Text) == key)
                    {
                        if (item.HasDropDownItems) item.ShowDropDown();
                        else item.PerformClick();
                        return true;
                    }
                }

                // 第二轮：一级下拉项（v2.9 新增）。【设置】下面挂的子页也要能用 Alt+字母直达，
                // 否则「远程服务器」从顶级菜单收进下拉之后，原来熟悉的 Alt+M 就失效了。
                for (int i = 0; i < _menu.Items.Count; i++)
                {
                    var parent = _menu.Items[i] as ToolStripMenuItem;
                    if (parent == null || !parent.HasDropDownItems) continue;
                    foreach (ToolStripItem raw in parent.DropDownItems)
                    {
                        var sub = raw as ToolStripMenuItem;
                        if (sub == null) continue;
                        if (ExtractMnemonic(sub.Text) != key) continue;
                        sub.PerformClick();
                        return true;
                    }
                }
                return false;
            }

            /// <summary>从「规则设置(&amp;R)」这样的文本里取出助记符字符</summary>
            private static char ExtractMnemonic(string text)
            {
                if (string.IsNullOrEmpty(text)) return '\0';
                int idx = text.IndexOf('&');
                if (idx < 0 || idx + 1 >= text.Length) return '\0';
                return char.ToUpperInvariant(text[idx + 1]);
            }
        }

        private static ToolStripMenuItem MakeMenuItem(string text, EventHandler handler)
        {
            var item = new ToolStripMenuItem(text) { Font = UiTheme.FontNormal };
            item.Click += handler;
            return item;
        }

        private void BuildTray()
        {
            _trayMenu = new ContextMenuStrip { Font = UiTheme.FontNormal };

            // 托盘菜单只保留「显示/隐藏主界面」与「退出系统」：
            // 最小化到托盘后监控本来就在自动运行，放开始/停止监控反而容易误操作。
            _trayShowItem = new ToolStripMenuItem("显示主界面") { Font = UiTheme.FontBold };
            _trayShowItem.Click += delegate { ToggleMainWindow(); };

            var exitItem = new ToolStripMenuItem("退出系统") { Font = UiTheme.FontNormal };
            exitItem.Click += delegate { RealExit(); };

            _trayMenu.Items.Add(_trayShowItem);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add(exitItem);
            // 每次弹出菜单时按当前窗口可见性刷新文案
            _trayMenu.Opening += delegate { UpdateTrayMenuText(); };

            _trayIcon = new NotifyIcon
            {
                Icon = AppIcon.Tray,
                Text = "文件路由系统",
                Visible = true,
                ContextMenuStrip = _trayMenu
            };
            // 双击托盘图标：主界面可见时最小化到托盘，不可见时恢复显示
            _trayIcon.DoubleClick += delegate { ToggleMainWindow(); };
        }

        /// <summary>主界面当前是否处于「已显示」状态（未隐藏、未最小化）</summary>
        private bool IsMainWindowShown()
        {
            return Visible && WindowState != FormWindowState.Minimized;
        }

        /// <summary>托盘菜单文案随主界面可见性变化</summary>
        private void UpdateTrayMenuText()
        {
            if (_trayShowItem == null) return;
            _trayShowItem.Text = IsMainWindowShown() ? "最小化到托盘" : "显示主界面";
        }

        /// <summary>显示 / 隐藏主界面（托盘双击与托盘菜单共用）</summary>
        private void ToggleMainWindow()
        {
            if (IsMainWindowShown()) HideToTray(false);
            else RestoreFromTray();
        }

        #endregion

        #region 事件挂接

        private void HookEvents()
        {
            // 业务日期只读：不再监听 ValueChanged，仅由监控服务反向同步显示
            AppServices.Monitor.RuntimesChanged += delegate { SafeInvoke(RefreshTree); };
            AppServices.Monitor.BusinessDateChanged += delegate (DateTime date)
            {
                SafeInvoke(delegate { SyncBusinessDate(date); RefreshTree(); UpdateStatusBar(); });
            };
            AppServices.Monitor.RuleExecuted += delegate (RouteLogEntry entry) { SafeInvoke(UpdateStatusBar); };
            AppServices.Monitor.RunningChanged += delegate { SafeInvoke(delegate { SyncMonitorStateUi(); RefreshTree(); UpdateStatusBar(); }); };

            // v2.7（B2）：执行失败当场提示（托盘气泡），不再只能事后翻日志。
            // 限频在 NotifyTaskFailure 里做，避免上游连续失败时把气泡刷屏。
            ExecutionMonitor.Failed += delegate (string task, TaskFailureInfo info)
            {
                SafeInvoke(delegate { NotifyTaskFailure(info); });
            };

            // 【参数设置 - 通用】保存后立即生效，不需要重启或重开页面
            AppServices.HomeSettingsChanged += delegate { SafeInvoke(ApplyHomeSettings); };

            ConsoleThemes.Changed += delegate { SafeInvoke(ApplyConsoleTheme); };

            // ⚠ 控制台日志的订阅**不在这里**，见 InitializeHomeUi()：
            //   订阅早于「首次渲染历史」会让启动阶段那几行显示两遍（v2.9.9 修复）。

            Load += delegate { InitializeHomeUi(false); };
        }

        /// <summary>
        /// 主页的一次性初始化（v2.9.8 从 Load 里抽出来）。
        ///
        /// 为什么不能只挂在 Load 上：定时重启时如果重启前是「隐藏到托盘」，新进程启动从不显示窗口，
        /// <see cref="Form.Load"/> 也就**不会触发** —— 用户随后双击托盘恢复，看到的是控制台空白、
        /// 分隔条位置不对、任务树要等下一次定时刷新（3 秒）才慢慢出来。
        /// 用 <c>_homeUiInitialized</c> 保证只跑一次：Load 与隐藏启动两条路都调它。
        ///
        /// 参数 <paramref name="startHidden"/>：本次是「启动即隐藏到托盘」的那条路（v2.9.14）。
        /// 控制台要不要立刻铺历史取决于它 —— 详见 <see cref="InitializeConsole"/>。
        /// </summary>
        private void InitializeHomeUi(bool startHidden)
        {
            if (_homeUiInitialized) return;
            _homeUiInitialized = true;

            // 先按通用开关决定「控制台 / 监控按钮 / 勾选列」的可见性，再做布局，
            // 否则会先按默认布局算一次分隔条位置，再折叠控制台时出现跳动。
            ApplyHomeSettings();
            InitSplitter();
            InitializeConsole(startHidden);   // 铺历史 + 订阅增量（顺序与时机见该方法注释）
            SyncMonitorStateUi();
            RefreshTree();
            UpdateStatusBar();
            LogService.Info("主界面已就绪，关闭窗口不会退出程序，程序将继续在托盘中运行");
        }

        /// <summary>
        /// 控制台初始化（v2.9.14）：先铺历史、再订阅增量（顺序见 <see cref="HookConsoleLines"/>）。
        ///
        /// 关键变化：**只有控制台此刻真能渲染，才铺历史**。
        ///
        /// 生产反馈（2026-11-12）：凌晨 2 点定时重启，夜里一直待在托盘，早上 8 点双击恢复，
        /// 主页控制台一片空白，鼠标点进去等两秒才刷出来。原因就是隐藏启动这条路上
        /// <see cref="InitializeHomeUi"/> 直接往 RichTextBox 里灌内容，而那一刻窗口从没显示过：
        ///   · 控件没有真实尺寸，排出来的行位置没有任何意义；
        ///   · <see cref="TrimConsole"/> 靠行号定位裁剪，控件量不准时直接失效 ⇒ 整夜的日志一行都不删；
        ///   · 于是攒成一个几十万字符的富文本缓冲，恢复时 RichTextBox 自己刷不出来，
        ///     必须用户点一下触发重排/重绘才画 —— 那「两秒」就是在画这个巨型缓冲。
        /// 现在改成：不可渲染时**不写**，等窗口显示后按内存环形缓冲整屏重铺一次。
        /// </summary>
        private void InitializeConsole(bool startHidden)
        {
            if (LogService.Memory == null) return;

            if (!startHidden && CanRenderConsole())
            {
                LoadConsoleHistory();
            }
            else
            {
                // 不写控件：内容本来就在内存环形缓冲里（≤ MaxLines 行），等显示时重铺即可
                _consoleSuspended = true;
                _consoleNeedFullRender = true;
            }

            HookConsoleLines();
        }

        /// <summary>
        /// 控制台是否具备「写进去就能正确显示」的条件（v2.9.14）。
        ///
        /// 三个条件缺一不可，少判任何一条都会复现「空白/需点击才刷」：
        ///   · 主窗口可见 —— 隐藏到托盘期间写进去的行不会画出来，只会白占内存；
        ///   · 控制台面板没被折叠 —— 【参数设置】关掉控制台时 Panel2 高度为 0；
        ///   · 控件有真实尺寸 —— 启动即隐藏时控件还是 0×0（这条最容易被漏掉）。
        /// </summary>
        private bool CanRenderConsole()
        {
            if (_console == null || _console.IsDisposed) return false;
            if (!Visible) return false;
            if (_split != null && _split.Panel2Collapsed) return false;

            Size size = _console.ClientSize;
            return size.Width > 0 && size.Height > 0;
        }

        /// <summary>窗体完成布局后再设置分隔条，避免最小尺寸校验异常</summary>
        private void InitSplitter()
        {
            try
            {
                if (_split == null || _split.Panel2Collapsed) return;
                int total = _split.Height;
                if (total <= 0) return;

                int top = Math.Max(200, (int)(total * 0.42));
                if (top > total - 220) top = Math.Max(120, total - 220);

                _split.Panel1MinSize = 120;
                _split.Panel2MinSize = 140;
                _split.SplitterDistance = top;
            }
            catch (Exception ex)
            {
                // 纯布局问题，压到 Debug：窗口偏小时会反复触发，不该刷屏
                LogService.Debug("初始化分隔条失败（不影响使用）：" + ex.Message);
            }
        }

        private void SafeInvoke(Action action)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                if (InvokeRequired) BeginInvoke(action);
                else action();
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        /// <summary>
        /// 以模态方式展示子界面，并捕获界面内部异常，避免影响主界面稳定性。
        /// </summary>
        private void ShowDialogSafe(Form dialog)
        {
            if (dialog == null) return;
            try
            {
                dialog.ShowDialog(this);
            }
            catch (Exception ex)
            {
                LogService.Error(ex, "打开窗口[{0}]失败", dialog.Text);
                Dialogs.Error(this, "打开窗口失败：" + ex.Message);
            }
            finally
            {
                try { dialog.Dispose(); } catch { }
                RefreshTree();
                UpdateStatusBar();
            }
        }

        #endregion

        #region 多标签页宿主

        /// <summary>创建标签容器与固定的【主页】标签</summary>
        private void BuildTabs()
        {
            _tabs = new TabControl
            {
                Dock = DockStyle.Fill,
                Font = UiTheme.FontNormal,
                DrawMode = TabDrawMode.OwnerDrawFixed,
                SizeMode = TabSizeMode.Fixed,
                ItemSize = new Size(132, 32),
                Padding = new Point(0, 0),
                // 不在标签上挂任何悬停提示：鼠标停在标签上时不再弹出「可关闭 / 不可关闭」字样
                ShowToolTips = false
            };
            _tabs.DrawItem += Tabs_DrawItem;
            _tabs.MouseDown += Tabs_MouseDown;
            _tabs.MouseMove += Tabs_MouseMove;
            _tabs.MouseLeave += delegate { SetHoverCloseTab(-1); };

            _pageHome = new TabPage("主页")
            {
                BackColor = UiTheme.FormBack,
                UseVisualStyleBackColor = false,
                Padding = new Padding(0)
            };
            // 停靠顺序：先加 Fill（主区域），再加 Top（顶部操作区）
            _pageHome.Controls.Add(_split);
            _pageHome.Controls.Add(_topPanel);

            _tabs.TabPages.Add(_pageHome);
        }

        /// <summary>
        /// 打开一个页面标签：已打开则直接切换到该标签；否则把页面窗体内嵌进新的可关闭标签页。
        /// </summary>
        private void OpenPage(string title, Func<Form> factory)
        {
            foreach (HostedPage hp in _hostedPages)
            {
                if (hp.Title == title && !hp.Page.IsDisposed)
                {
                    _tabs.SelectedTab = hp.Page;
                    return;
                }
            }

            Form content = null;
            try
            {
                content = factory();
            }
            catch (Exception ex)
            {
                LogService.Error(ex, "打开页面[{0}]失败", title);
                Dialogs.Error(this, "打开页面失败：" + ex.Message);
                return;
            }
            if (content == null) return;

            var page = new TabPage(title)
            {
                BackColor = UiTheme.FormBack,
                UseVisualStyleBackColor = false,
                Padding = new Padding(0)
            };

            // 内嵌：不再是独立顶层窗口，而是标签页内的子窗体
            content.TopLevel = false;
            content.FormBorderStyle = FormBorderStyle.None;
            content.Dock = DockStyle.Fill;
            content.ShowInTaskbar = false;
            content.MinimizeBox = false;
            content.MaximizeBox = false;
            content.AcceptButton = null;   // 避免内嵌后回车误触发默认按钮
            page.Controls.Add(content);
            content.Show();

            var hosted = new HostedPage { Title = title, Page = page, Content = content };
            _hostedPages.Add(hosted);

            var hostedPage = content as HostedPageForm;
            if (hostedPage != null)
            {
                hostedPage.CloseRequested += delegate { RequestClosePage(hosted); };
            }

            _tabs.TabPages.Add(page);
            _tabs.SelectedTab = page;

            // 页面可能希望被内嵌后调整自身（例如只读浏览态），这里给一个挂点
            try { content.PerformLayout(); } catch { }
        }

        /// <summary>请求关闭某个页面标签（会先询问页面自身是否允许关闭）</summary>
        private void RequestClosePage(HostedPage hosted)
        {
            if (hosted == null) return;

            var page = hosted.Content as HostedPageForm;
            if (page != null && !page.CanClose()) return;

            ClosePage(hosted);
        }

        /// <summary>关闭并销毁标签页</summary>
        private void ClosePage(HostedPage hosted)
        {
            if (hosted == null) return;
            _hostedPages.Remove(hosted);

            try
            {
                if (_tabs.TabPages.Contains(hosted.Page)) _tabs.TabPages.Remove(hosted.Page);
            }
            catch { }

            try { hosted.Content.Dispose(); } catch { }
            try { hosted.Page.Dispose(); } catch { }

            if (_tabs.TabPages.Count > 0) _tabs.SelectedTab = _tabs.TabPages[_tabs.TabPages.Count - 1];
            SelectHomePage();
            // 关页签属于常规操作，降为 Debug 级别：默认日志级别（Info）下不再刷屏
            LogService.Debug("已关闭页面[{0}]", hosted.Title);
        }

        /// <summary>关闭当前选中的标签页（主页不可关闭）。供 Ctrl+W 快捷键使用。</summary>
        private void RequestCloseCurrentPage()
        {
            if (_tabs == null) return;
            TabPage cur = _tabs.SelectedTab;
            if (cur == null || IsHomePage(cur)) return;

            for (int i = 0; i < _hostedPages.Count; i++)
            {
                if (_hostedPages[i].Page == cur)
                {
                    RequestClosePage(_hostedPages[i]);
                    return;
                }
            }
        }

        /// <summary>切回【主页】标签</summary>
        private void SelectHomePage()
        {
            if (_tabs == null || _pageHome == null) return;
            if (_tabs.TabPages.Contains(_pageHome)) _tabs.SelectedTab = _pageHome;
        }

        /// <summary>关闭全部已打开页面（供退出前的未保存校验使用）</summary>
        private bool RequestCloseAllPages()
        {
            foreach (HostedPage hp in _hostedPages.ToArray())
            {
                var page = hp.Content as HostedPageForm;
                if (page != null && !page.CanClose()) return false;
            }
            return true;
        }

        private bool IsHomePage(TabPage page)
        {
            return page != null && page == _pageHome;
        }

        private static Rectangle TabCloseRect(Rectangle tabRect)
        {
            const int size = 16;
            int x = tabRect.Right - size - 6;
            int y = tabRect.Top + (tabRect.Height - size) / 2;
            return new Rectangle(x, y, size, size);
        }

        private void SetHoverCloseTab(int index)
        {
            if (_hoverCloseTab == index) return;
            _hoverCloseTab = index;
            if (_tabs != null) _tabs.Invalidate();
        }

        /// <summary>标签页自绘：文字居中 + 选中项底部主色下划线 + 非主页标签右侧的关闭 ×</summary>
        private void Tabs_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (_tabs == null || e.Index < 0 || e.Index >= _tabs.TabPages.Count) return;

            TabPage page = _tabs.TabPages[e.Index];
            Rectangle bounds = _tabs.GetTabRect(e.Index);
            bool selected = _tabs.SelectedIndex == e.Index;

            // 未选中 = 与标签条同色的浅灰；选中 = 白色卡片，和下方页面内容连成一片
            using (var brush = new SolidBrush(selected ? UiTheme.PanelBack : UiTheme.FormBack))
                e.Graphics.FillRectangle(brush, bounds);

            // 页签之间的细分隔线（选中页签不画，避免与底部指示线打架）
            if (!selected && e.Index > 0)
            {
                using (var pen = new Pen(UiTheme.Border))
                    e.Graphics.DrawLine(pen, bounds.Left, bounds.Top + 6, bounds.Left, bounds.Bottom - 7);
            }

            bool closable = !IsHomePage(page);
            Rectangle closeRect = TabCloseRect(bounds);
            Rectangle textRect = new Rectangle(bounds.Left + 4, bounds.Top,
                Math.Max(10, bounds.Width - (closable ? closeRect.Width + 12 : 8)), bounds.Height);

            TextRenderer.DrawText(e.Graphics, page.Text, selected ? UiTheme.FontBold : UiTheme.FontNormal,
                textRect, selected ? UiTheme.Primary : UiTheme.TextSecondary,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            if (selected)
            {
                // 选中标记：与页签**等宽**、紧贴底边的一条**浅色**细线。
                // 起初用的是饱和主色 3px，用户反馈「太丑、有点别扭」；现在改成
                // 更柔和的浅蓝（UiTheme.TabAccent）并把厚度降到 2px——
                // 既不会抢视线，又能明确标出当前页。
                using (var accent = new SolidBrush(UiTheme.TabAccent))
                    e.Graphics.FillRectangle(accent, bounds.Left, bounds.Bottom - 2, bounds.Width, 2);
            }

            if (!closable) return;

            bool hot = _hoverCloseTab == e.Index;
            if (hot)
            {
                using (var brush = new SolidBrush(UiTheme.DangerLight))
                    e.Graphics.FillRectangle(brush, closeRect);
            }
            Color glyph = hot ? UiTheme.Danger : UiTheme.TextSecondary;
            using (var pen = new Pen(glyph, 1.6f))
            {
                int pad = 4;
                e.Graphics.DrawLine(pen, closeRect.Left + pad, closeRect.Top + pad,
                    closeRect.Right - pad, closeRect.Bottom - pad);
                e.Graphics.DrawLine(pen, closeRect.Right - pad, closeRect.Top + pad,
                    closeRect.Left + pad, closeRect.Bottom - pad);
            }
        }

        private void Tabs_MouseMove(object sender, MouseEventArgs e)
        {
            int hover = -1;
            for (int i = 0; i < _tabs.TabPages.Count; i++)
            {
                if (IsHomePage(_tabs.TabPages[i])) continue;
                Rectangle rect = _tabs.GetTabRect(i);
                if (rect.Contains(e.Location) && TabCloseRect(rect).Contains(e.Location))
                {
                    hover = i;
                    break;
                }
            }
            SetHoverCloseTab(hover);
            _tabs.Cursor = hover >= 0 ? Cursors.Hand : Cursors.Default;
        }

        private void Tabs_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;

            for (int i = 0; i < _tabs.TabPages.Count; i++)
            {
                TabPage page = _tabs.TabPages[i];
                if (IsHomePage(page)) continue;

                Rectangle rect = _tabs.GetTabRect(i);
                if (!rect.Contains(e.Location) || !TabCloseRect(rect).Contains(e.Location)) continue;

                foreach (HostedPage hp in _hostedPages)
                {
                    if (hp.Page == page)
                    {
                        RequestClosePage(hp);
                        return;
                    }
                }
            }
        }

        #endregion

        #region 控制台

        private void LoadConsoleHistory()
        {
            if (LogService.Memory == null) return;
            RenderLines(LogService.Memory.Snapshot(), true);
            ScrollToEnd();
        }

        /// <summary>
        /// 订阅「新日志行」→ 待刷新队列（由 400ms 定时器批量刷到控制台）。
        ///
        /// v2.9.9 修复「启动阶段的日志在控制台显示两遍」：
        /// 原来这行订阅写在 <see cref="HookEvents"/>（构造函数里），而启动日志（例如定时重启那句
        /// 「已按重启前的状态恢复界面」）在那之后才写 —— 于是同一行**同时**走了两条路：
        ///   ① 进了 MemoryLogTarget 的环形队列，<see cref="LoadConsoleHistory"/> 取快照铺一遍；
        ///   ② 经 LineWritten 进了 _pendingLines，400ms 后定时器又追加一遍。
        /// 文件日志只有一条（NLog 那边只写一次），所以现象是「控制台两遍、日志文件一遍」。
        /// 现在改成「先铺历史、再订阅增量」：订阅之前的行只从快照来，订阅之后的行只从队列来，
        /// 两条路没有交集，也就不可能重复。（唯一代价：正好卡在这两步之间写入的行，
        /// 控制台可能漏一行 —— 文件日志里仍有完整记录，比重复显示安全。）
        /// </summary>
        private void HookConsoleLines()
        {
            if (LogService.Memory == null) return;
            LogService.Memory.LineWritten += delegate (string line) { _pendingLines.Enqueue(line); };
        }

        /// <summary>
        /// 清空控制台（右键菜单【清空控制台】）：同时清掉内存日志缓冲与**待刷新队列**，
        /// 避免历史行被重新灌回来。
        /// </summary>
        private void ClearConsole()
        {
            _console.Clear();
            _consoleLineCount = 0;

            // v2.6.3：还要清 _pendingLines —— 日志密集时后台线程已经入队了一批行，
            // 只是等 400ms 定时器批量刷新；不清它的话，点【清空控制台】后这批旧行会立刻
            // 重新刷上来，看起来就像「清空失败」。
            DrainPendingLines();

            if (LogService.Memory != null) LogService.Memory.Clear();
        }

        /// <summary>控制台右键菜单【全选】：全选控制台全部文本（复制出去交给别人排查时用）</summary>
        private void SelectConsoleAll()
        {
            if (_console == null) return;
            _console.Focus();
            _console.SelectAll();
        }

        /// <summary>
        /// 控制台右键菜单【复制】：复制当前选中的文本；没有选中时复制全部
        /// （与常见日志窗口一致 —— 用户右键后直接点【复制】通常就是想拿走整段日志）。
        /// </summary>
        private void CopyConsoleSelection()
        {
            if (_console == null) return;
            _console.Focus();
            if (_console.SelectionLength == 0)
            {
                _console.SelectAll();
                if (_console.SelectionLength == 0) return;   // 控制台为空
            }
            try { _console.Copy(); } catch { }
        }

        /// <summary>按配色方案刷新控制台背景与文字颜色，并重新着色已有内容</summary>
        private void ApplyConsoleTheme()
        {
            ConsoleTheme theme = ConsoleThemes.Current;
            _console.BackColor = theme.Back;
            _console.ForeColor = theme.Fore;

            if (!CanRenderConsole())
            {
                // 不可渲染时**不要**回炉现有内容：控件里的行是旧尺寸下排的版，
                // 重排一遍也没人看得见，还会白花一次 O(n) 的裁剪。
                // 只置脏标记，等窗口显示时那一次整屏重铺自然会带上新配色（v2.9.14）。
                if (_console.TextLength > 0) _consoleNeedFullRender = true;
                return;
            }

            var lines = new List<string>(_console.Lines);
            if (lines.Count > 0)
            {
                RenderLines(lines, true);
                ScrollToEnd();
            }
        }

        /// <summary>批量渲染日志行，并按级别着色（ERROR 红 / WARN 橙 / 其余常规色）</summary>
        private void RenderLines(List<string> lines, bool reset)
        {
            if (reset)
            {
                _console.Clear();
                _consoleLineCount = 0;
            }
            if (lines == null || lines.Count == 0) return;

            ConsoleTheme theme = ConsoleThemes.Current;
            var chunk = new StringBuilder();
            Color chunkColor = theme.Fore;

            foreach (string line in lines)
            {
                if (line == null) continue;
                Color color = ClassifyColor(line, theme);
                if (chunk.Length == 0) chunkColor = color;
                else if (color != chunkColor)
                {
                    FlushChunk(chunk, chunkColor);
                    chunkColor = color;
                }
                chunk.Append(line).Append('\n');
            }
            if (chunk.Length > 0) FlushChunk(chunk, chunkColor);
        }

        private void FlushChunk(StringBuilder chunk, Color color)
        {
            _console.SelectionStart = _console.TextLength;
            _console.SelectionLength = 0;
            _console.SelectionColor = color;
            _console.AppendText(chunk.ToString());
            _consoleLineCount += CountLines(chunk.ToString());
            chunk.Length = 0;
        }

        private static int CountLines(string text)
        {
            int n = 0;
            foreach (char c in text)
            {
                if (c == '\n') n++;
            }
            return n;
        }

        /// <summary>日志行级别 -> 颜色（格式：时间|级别|内容）</summary>
        private static Color ClassifyColor(string line, ConsoleTheme theme)
        {
            int p1 = line.IndexOf('|');
            if (p1 < 0) return theme.Fore;
            int p2 = line.IndexOf('|', p1 + 1);
            if (p2 < 0) return theme.Fore;

            string level = line.Substring(p1 + 1, p2 - p1 - 1).Trim();
            if (level.StartsWith("ERROR", StringComparison.OrdinalIgnoreCase) ||
                level.StartsWith("FATAL", StringComparison.OrdinalIgnoreCase)) return theme.Error;
            if (level.StartsWith("WARN", StringComparison.OrdinalIgnoreCase)) return theme.Warn;
            return theme.Fore;
        }

        private void ConsoleTimer_Tick(object sender, EventArgs e)
        {
            // ⚠ 先判「能不能渲染」，再看有没有新行。顺序反了会漏掉一种恢复：
            //   【参数设置】里把控制台折叠 → 期间日志全被丢弃 → 再展开时**窗口可见性没变**，
            //   OnVisibleChanged 不会触发；此时若因「队列为空」提前 return，控制台就永远停在旧内容上。
            if (!CanRenderConsole())
            {
                // 隐藏到托盘 / 控制台被折叠 / 控件还没尺寸：增量**直接丢弃**，靠内存环形缓冲兜底。
                // 队列必须清空 —— 藏一整夜能攒出几万行，那本身也是一次泄漏（v2.9.14）。
                _consoleSuspended = true;
                if (!_pendingLines.IsEmpty)
                {
                    DrainPendingLines();
                    _consoleNeedFullRender = true;
                }
                return;
            }

            if (_consoleSuspended || _consoleNeedFullRender)
            {
                // 刚从「不可渲染」恢复：控件里可能有旧尺寸下排的一批行，只追加不回炉会错位，
                // 所以整屏重铺一次（挂起期间丢弃的行都在内存快照里，一行不少）
                ResumeConsoleIfNeeded();
                return;
            }

            if (_pendingLines.IsEmpty) return;

            var batch = new List<string>();
            string line;
            while (batch.Count < 2000 && _pendingLines.TryDequeue(out line))
            {
                batch.Add(line);
            }
            if (batch.Count == 0) return;

            RenderLines(batch, false);
            TrimConsole();
            // 固定自动滚动到最新（不再提供开关）
            ScrollToEnd();
        }

        /// <summary>清空待刷新队列（丢弃增量，不渲染）</summary>
        private void DrainPendingLines()
        {
            string ignored;
            while (_pendingLines.TryDequeue(out ignored)) { }
        }

        /// <summary>
        /// 控制台恢复渲染（v2.9.14）：以**内存环形缓冲**为源整屏重铺。
        ///
        /// 为什么不用「把挂起期间的行补上」：这些行根本没进控件（挂起态一律不写），
        /// 而且补进去也只是接在旧尺寸下排的那一批后面，位置照样不准。
        /// 直接按快照重铺最干净，代价只有一次 ≤ MaxLines 行的渲染。
        /// </summary>
        private void ResumeConsoleIfNeeded()
        {
            if (!CanRenderConsole()) return;

            // 先解除挂起：可能出现「挂起了但没丢过行」的状态（藏起来的时间段内没有日志），
            // 那时不需要重铺，但挂起标记必须清掉，否则定时器每次都进这个分支、永远不追加新行。
            _consoleSuspended = false;

            if (!_consoleNeedFullRender) return;
            _consoleNeedFullRender = false;

            LoadConsoleHistory();   // 快照 → 整屏重铺 → 滚到末尾

            // 这行是 Debug：低于控制台最低级别（默认 Info），不会反过来再触发一次渲染
            LogService.Debug("控制台已按当前窗口尺寸重铺 {0} 行", _consoleLineCount);
        }

        private void TrimConsole()
        {
            int max = 5000;
            try { max = AppServices.SettingRepository.ConsoleMaxLines; }
            catch { }
            if (max <= 0) max = 5000;

            if (_consoleLineCount <= max + ConsoleTrimThresholdExtra) return;

            int removeLines = _consoleLineCount - max;
            int charIndex = _console.GetFirstCharIndexFromLine(removeLines);
            if (charIndex <= 0)
            {
                _consoleLineCount = _console.Lines.Length;
                return;
            }
            _console.Select(0, charIndex);
            _console.SelectedText = string.Empty;
            _console.SelectionColor = ConsoleThemes.Current.Fore;
            _console.SelectionLength = 0;
            _consoleLineCount = _console.Lines.Length;
        }

        private void ScrollToEnd()
        {
            _console.SelectionStart = _console.TextLength;
            _console.SelectionLength = 0;
            _console.ScrollToCaret();
        }

        #endregion

        #region 监控任务树

        /// <summary>
        /// 请求刷新任务树。
        ///
        /// 真正的重建（<see cref="RebuildTree"/> 内部会执行 Nodes.Clear()）必须延后到消息队列
        /// 空闲时再执行：若在 TreeView 正处理鼠标消息（单击/双击/勾选）的过程中直接清空重建节点，
        /// TreeView 内部仍持有被删掉节点的引用，会在 TreeView.WndProc 中抛
        /// NullReferenceException（界面弹出「运行异常」提示框）。
        /// 刷新来源很多（_refreshTimer、RuntimesChanged、RunningChanged 等），故统一在此做「合并 + 延后」。
        /// </summary>
        private void RefreshTree()
        {
            if (IsDisposed) return;

            if (!IsHandleCreated)
            {
                RebuildTree();
                return;
            }

            if (_treeRefreshPending) return;          // 已有一次待执行的重建，合并掉
            _treeRefreshPending = true;
            try
            {
                BeginInvoke(new Action(delegate
                {
                    _treeRefreshPending = false;
                    RebuildTree();
                }));
            }
            catch
            {
                // 句柄正在销毁等特殊情况：退回同步执行，至少保证界面会刷新
                _treeRefreshPending = false;
                RebuildTree();
            }
        }

        private void RebuildTree()
        {
            if (IsDisposed) return;

            // 记录展开状态与勾选状态（树每 3 秒可能重建一次，不保留的话用户的勾选会莫名丢失）
            var expanded = new HashSet<string>();
            CollectTreeState(_tree.Nodes, expanded);
            var checkedKeys = new HashSet<string>();
            CollectCheckedKeys(_tree.Nodes, checkedKeys);

            _tree.BeginUpdate();
            _tree.Nodes.Clear();

            bool running = AppServices.Monitor.IsRunning;
            List<TaskRuntime> runtimes = AppServices.Monitor.GetRuntimes();
            // 本次重建统一的「当前时刻」：同一批排序里跨过整点时不会前后判定不一致
            TimeSpan nowTod = DateTime.Now.TimeOfDay;

            if (_homeGroupTasks)
            {
                // 分组视图：多一层「分组 → 任务 → 规则」。
                // 分组之间（v2.9.2）：**组内任务全都过了结束时间的整组沉底** → 同段内按名字排、
                //   「未分组」固定排最后；
                // 组内按 TaskDisplayOrder（v2.7.3）：已过结束时间的沉底，其余按开始时间、再按结束时间。
                var order = new List<string>();
                var buckets = new Dictionary<string, List<TaskRuntime>>(StringComparer.CurrentCultureIgnoreCase);
                foreach (TaskRuntime rt in runtimes)
                {
                    string g = GroupNameOf(rt.Task);
                    List<TaskRuntime> bucket;
                    if (!buckets.TryGetValue(g, out bucket))
                    {
                        bucket = new List<TaskRuntime>();
                        buckets[g] = bucket;
                        order.Add(g);
                    }
                    bucket.Add(rt);
                }

                // 整组是否「全都走完」：用同一个 nowTod 判定，避免排序过程中跨过整点导致前后不一致
                var groupExpired = new Dictionary<string, bool>(StringComparer.CurrentCultureIgnoreCase);
                foreach (KeyValuePair<string, List<TaskRuntime>> kv in buckets)
                {
                    var tasks = new List<MonitorTask>(kv.Value.Count);
                    foreach (TaskRuntime rt in kv.Value) tasks.Add(rt.Task);
                    groupExpired[kv.Key] = TaskDisplayOrder.IsAllExpired(tasks, nowTod);
                }

                order.Sort(delegate (string x, string y)
                {
                    return CompareGroupName(x, y, groupExpired);
                });

                foreach (string g in order)
                {
                    // 组内按时间排（v2.7.3）：已过结束时间的沉底 → 开始时间 → 结束时间 → 名称/Id 兜底
                    buckets[g].Sort(delegate (TaskRuntime x, TaskRuntime y)
                    {
                        return TaskDisplayOrder.Compare(x.Task, y.Task, nowTod);
                    });

                    string groupText = string.Format("{0}　共 {1} 个任务", g, buckets[g].Count);
                    var groupNode = new TreeNode(groupText)
                    {
                        Tag = new TaskGroupTag { Name = g },
                        ToolTipText = groupText,
                        NodeFont = UiTheme.FontBold
                    };
                    groupNode.ForeColor = running ? UiTheme.TextPrimary : UiTheme.TextDisabled;

                    foreach (TaskRuntime rt in buckets[g])
                    {
                        groupNode.Nodes.Add(BuildTaskNode(rt, running, expanded, checkedKeys));
                    }

                    // 分组节点的勾选状态**按子节点回推**（v2.6.3）。
                    // 原实现只按「上次是否勾过」（checkedKeys 里的 G组名）恢复：
                    // 分组节点是新建的（首次开启分组视图、或给任务改了新分组名），checkedKeys 里
                    // 不可能有它 ⇒ 组内任务/规则全勾选、组本身却是空的，状态自相矛盾；
                    // 用户点一下组只是「补勾」（看起来没反应），点第二下整组取消，容易误操作。
                    bool allChildrenChecked = groupNode.Nodes.Count > 0;
                    foreach (TreeNode child in groupNode.Nodes)
                    {
                        if (!child.Checked) { allChildrenChecked = false; break; }
                    }
                    SetNodeCheckedSilently(groupNode, allChildrenChecked);
                    _tree.Nodes.Add(groupNode);
                    // 分组**默认展开**（一眼就能看到任务 = 「默认展开到任务层」）；
                    // 只有用户手工收起过的分组才保持收起。
                    string groupKey = NodeKey(groupNode);
                    if (!_collapsedGroupKeys.Contains(groupKey)) groupNode.Expand();
                }
            }
            else
            {
                // 平铺视图：与分组视图的「组内」同一套顺序（v2.7.3），
                // 免得同一批任务在两种视图下看起来是两套逻辑。
                var flat = new List<TaskRuntime>(runtimes);
                flat.Sort(delegate (TaskRuntime x, TaskRuntime y)
                {
                    return TaskDisplayOrder.Compare(x.Task, y.Task, nowTod);
                });

                foreach (TaskRuntime rt in flat)
                {
                    _tree.Nodes.Add(BuildTaskNode(rt, running, expanded, checkedKeys));
                }
            }

            _tree.EndUpdate();
            UpdateTreeCount();
            // 树重建后原来的勾选全部丢失 -> 同步【执行】按钮的可用性
            UpdateExecuteButtonState();

            if (_tree.Nodes.Count == 0)
            {
                _statusLabel.Text = running
                    ? "当前业务日期下没有需要监控的任务。请检查【任务设置】中的监控时段与状态。"
                    : "监控已停止。可先修改业务日期（或保持当前日期），再点击【开始监控】。";
            }
            else
            {
                UpdateStatusBar();
            }
        }

        /// <summary>按任务的「分组」取分组名（空白一律归入「未分组」）</summary>
        private static string GroupNameOf(MonitorTask task)
        {
            string g = (task == null ? null : task.GroupName) ?? string.Empty;
            g = g.Trim();
            return g.Length == 0 ? UngroupedName : g;
        }

        /// <summary>
        /// 分组排序（v2.9.2）：三级键
        ///   ① **组内任务全都过了结束时间的整组沉底**（现场：上午的组全跑完了还占着最上面，
        ///      得往下滚才能找到下午要跑的组）；
        ///   ② 同段内「未分组」固定排最后（沿用 v2.6 口径）；
        ///   ③ 其余按分组名称（不区分大小写）。
        /// </summary>
        private static int CompareGroupName(string a, string b, Dictionary<string, bool> groupExpired)
        {
            bool ea, eb;
            if (groupExpired == null)
            {
                ea = false;
                eb = false;
            }
            else
            {
                if (!groupExpired.TryGetValue(a, out ea)) ea = false;
                if (!groupExpired.TryGetValue(b, out eb)) eb = false;
            }
            if (ea != eb) return ea ? 1 : -1;

            bool ua = a == UngroupedName;
            bool ub = b == UngroupedName;
            if (ua != ub) return ua ? 1 : -1;

            int cmp = string.Compare(a, b, StringComparison.CurrentCultureIgnoreCase);
            if (cmp != 0) return cmp;

            // 第四级兜底（v2.9.4）：上面那步只差大小写时返回 0（「A组」vs「a组」），
            // 而 List.Sort 是**不稳定**排序 ⇒ 同一份配置每次刷新出来的分组顺序可能不一样，
            // 看着像「分组自己会乱跳」。用序号比较把它们定死。
            // 与 TaskDisplayOrder.Compare 的 Id 兜底同一个道理（那边的注释写了「兜底不是可有可无」）。
            return string.CompareOrdinal(a, b);
        }

        /// <summary>
        /// 按一个任务建节点（含它下面的规则节点）。分组视图与平铺视图共用同一份逻辑，
        /// 保证两种视图下任务的文字、配色、勾选恢复、展开恢复完全一致。
        /// </summary>
        private TreeNode BuildTaskNode(TaskRuntime rt, bool running,
            HashSet<string> expanded, HashSet<string> checkedKeys)
        {
            MonitorTask task = rt.Task;
            // 节点文字（v2.9.2 起中括号第一段带**日历**）：
            //   任务名　【交易所/每天/工作日｜09:00:00 - 18:00:00｜实时】　当前状态
            // 日历必须放在最前面：「每天/工作日」「业务日期偏移=工作日」「每周/每月首个工作日」
            // 到底按哪套算，是交易所还是银行间，光看后面那几段看不出来，选错了会在调休日多跑/漏跑。
            string taskText = string.Format("{0}　【{1}/{2}｜{3}｜{4}】　{5}",
                task.TaskName, task.CalendarText, task.PeriodDescription,
                task.TimeRangeDescription, task.MonitorModeDescription,
                running ? rt.LastMessage : "监控已停止");

            var taskNode = new TreeNode(taskText) { Tag = rt, ToolTipText = taskText };
            if (!running) taskNode.ForeColor = UiTheme.TextDisabled;
            else if (rt.State == TaskRunState.Running) taskNode.ForeColor = UiTheme.Success;
            else if (rt.State == TaskRunState.Finished) taskNode.ForeColor = UiTheme.TextSecondary;
            else taskNode.ForeColor = UiTheme.TextPrimary;

            DateTime effectiveDate = EffectiveBusinessDate(task);

            foreach (RouteRule rule in rt.Rules)
            {
                // 规则节点里的源路径同样按**该任务偏移后的业务日期**替换日期通配符，
                // 这样主页看到的路径和双击浏览、实际执行时用的路径三者一致。
                string sourcePath = PathResolver.ResolveText(rule.SourcePath, effectiveDate);
                string ruleText = string.Format("{0}　[{1}]　{2}",
                    rule.DisplayName, EnumText.RuleTypeText(rule.RuleType), sourcePath);
                var ruleNode = new TreeNode(ruleText) { Tag = rule, ToolTipText = ruleText };
                ruleNode.ForeColor = running ? UiTheme.TextPrimary : UiTheme.TextDisabled;
                if (checkedKeys.Contains(NodeKey(ruleNode))) SetNodeCheckedSilently(ruleNode, true);
                taskNode.Nodes.Add(ruleNode);
            }

            if (checkedKeys.Contains(NodeKey(taskNode))) SetNodeCheckedSilently(taskNode, true);
            // 默认全部收缩：只有此前被用户展开过的任务才恢复展开状态
            if (expanded.Contains(NodeKey(taskNode))) taskNode.Expand();
            return taskNode;
        }

        /// <summary>记住分组的展开 / 收起状态（只有分组节点参与记忆）</summary>
        private void RememberGroupExpanded(TreeNode node, bool expanded)
        {
            if (node == null || !(node.Tag is TaskGroupTag)) return;
            string key = NodeKey(node);
            if (expanded) _collapsedGroupKeys.Remove(key);
            else _collapsedGroupKeys.Add(key);
        }

        private static string NodeKey(TreeNode node)
        {
            object tag = node.Tag;
            var rt = tag as TaskRuntime;
            if (rt != null) return "T" + rt.Task.Id;
            var rule = tag as RouteRule;
            if (rule != null) return "R" + rule.Id;
            var group = tag as TaskGroupTag;
            if (group != null) return "G" + group.Name;
            return node.Text;
        }

        private void CollectTreeState(TreeNodeCollection nodes, HashSet<string> expanded)
        {
            foreach (TreeNode node in nodes)
            {
                if (node.IsExpanded) expanded.Add(NodeKey(node));
                if (node.Nodes.Count > 0) CollectTreeState(node.Nodes, expanded);
            }
        }

        /// <summary>收集当前被勾选的节点标识（树重建后用于恢复勾选）</summary>
        private void CollectCheckedKeys(TreeNodeCollection nodes, HashSet<string> keys)
        {
            foreach (TreeNode node in nodes)
            {
                if (node.Checked) keys.Add(NodeKey(node));
                if (node.Nodes.Count > 0) CollectCheckedKeys(node.Nodes, keys);
            }
        }

        #region 任务树工具栏

        /// <summary>全部展开 / 全部收缩</summary>
        private void ExpandAllNodes(bool expand)
        {
            if (_tree == null || _tree.Nodes.Count == 0) return;

            // 不要用 TreeView.ExpandAll()/CollapseAll()，更不要用 BeginUpdate/EndUpdate 包住它们：
            // 实测在 BeginUpdate 期间调用 ExpandAll 并不会真正展开节点（界面上毫无变化，
            // 甚至会因为重建时收集不到展开状态而把树恢复成全收缩）。
            // 改为逐个节点显式 Expand/Collapse，行为稳定可预期。
            SetNodesExpanded(_tree.Nodes, expand);
            UpdateTreeCount();
        }

        /// <summary>递归展开/收缩所有带子节点的节点</summary>
        private static void SetNodesExpanded(TreeNodeCollection nodes, bool expand)
        {
            foreach (TreeNode node in nodes)
            {
                if (node.Nodes.Count == 0) continue;
                if (expand) node.Expand();
                else node.Collapse();
                SetNodesExpanded(node.Nodes, expand);
            }
        }

        /// <summary>刷新工具栏上的任务/规则计数（按节点 Tag 分类数，分组层不计入）</summary>
        private void UpdateTreeCount()
        {
            if (_lblTreeCount == null) return;
            int tasks = 0;
            int rules = 0;
            CountTreeNodes(_tree.Nodes, ref tasks, ref rules);
            _lblTreeCount.Text = string.Format("共 {0} 个任务 / {1} 条规则", tasks, rules);
        }

        private static void CountTreeNodes(TreeNodeCollection nodes, ref int tasks, ref int rules)
        {
            foreach (TreeNode n in nodes)
            {
                if (n.Tag is TaskRuntime) tasks++;
                else if (n.Tag is RouteRule) rules++;
                if (n.Nodes.Count > 0) CountTreeNodes(n.Nodes, ref tasks, ref rules);
            }
        }

        /// <summary>
        /// 双击任务 / 规则节点：复用原来的「任务编辑 / 规则编辑」窗口，但以**只读浏览**方式打开
        /// （整窗控件只读、路径中的日期通配符按当前业务日期替换），不会误改配置。
        ///
        /// 若所属任务配置了「业务日期偏移」，浏览时同样先按偏移量换算，再用换算结果替换日期通配符，
        /// 保证浏览到的路径与实际执行时使用的路径一致。
        /// </summary>
        private void Tree_NodeMouseDoubleClick(object sender, TreeNodeMouseClickEventArgs e)
        {
            if (e.Node == null) return;

            var rt = e.Node.Tag as TaskRuntime;
            if (rt != null)
            {
                MonitorTask full = AppServices.TaskRepository.GetById(rt.Task.Id);
                if (full == null)
                {
                    Dialogs.Warn(this, "该任务已被删除，请到【任务设置】中刷新列表。");
                    RefreshTree();
                    return;
                }
                ShowDialogSafe(new TaskEditForm(full, false, true, EffectiveBusinessDate(full)));
                return;
            }

            var rule = e.Node.Tag as RouteRule;
            if (rule != null)
            {
                RouteRule full = AppServices.RuleRepository.GetById(rule.Id);
                if (full == null)
                {
                    Dialogs.Warn(this, "该规则已被删除，请到【规则设置】中刷新列表。");
                    RefreshTree();
                    return;
                }

                // 规则节点挂在任务节点下 —— 按所属任务的业务日期偏移换算后再替换日期通配符
                MonitorTask owner = null;
                if (e.Node.Parent != null)
                {
                    var parentRt = e.Node.Parent.Tag as TaskRuntime;
                    if (parentRt != null) owner = parentRt.Task;
                }
                ShowDialogSafe(new RuleEditForm(full, false, null, true, EffectiveBusinessDate(owner)));
            }
        }

        /// <summary>按任务的「业务日期偏移」换算后的有效业务日期（浏览只读时用于替换日期通配符）</summary>
        private static DateTime EffectiveBusinessDate(MonitorTask task)
        {
            DateTime baseDate = AppServices.Monitor.BusinessDate;
            if (task == null || task.BusinessDateOffset == 0) return baseDate;

            try
            {
                return AppServices.Workday.OffsetBusinessDate(baseDate, task.BusinessDateOffset,
                    task.BusinessDateOffsetMode, task.CalendarKind);
            }
            catch
            {
                return baseDate;
            }
        }

        #endregion

        #endregion

        #region 主页通用开关（【参数设置 - 通用】）

        /// <summary>
        /// 重建顶部那一行。是否展示「监控开关」「执行」按钮由通用开关决定，
        /// 用整行重建而不是单纯 Visible=false —— 后者会留下一个空的绝对宽列，右侧留白很难看。
        /// </summary>
        private void LayoutHomeBar()
        {
            if (_homeBar == null) return;

            bool showMonitor = _homeShowMonitorButton;
            bool showExecute = _homeAllowManualExecute;

            _homeBar.SuspendLayout();
            try
            {
                _homeBar.Clear();
                _homeBar.Label("当前日期：", 8)
                        .Field(_dtpBusinessDate, 16)
                        .Button(_lblStatus, showMonitor ? 16 : 0);
                if (showMonitor) _homeBar.Button(_btnMonitor, 0);
                // 撑开的空白列：把【执行】始终顶到最右侧
                _homeBar.Spacer();
                if (showExecute) _homeBar.Button(_btnExecute, 0);
            }
            finally
            {
                _homeBar.ResumeLayout(true);
            }

            if (_btnMonitor != null) _btnMonitor.Visible = showMonitor;
            if (_btnExecute != null) _btnExecute.Visible = showExecute;
        }

        /// <summary>
        /// 应用【参数设置 - 通用】里的四个开关：
        ///   · 主页展示控制台        → 折叠 / 展开主区域下半部分（顺带把纵向空间让给任务列表）；
        ///   · 主页展示开始/停止监控按钮 → 是否出现监控开关；
        ///   · 主页任务列表可手动执行  → 任务树勾选列 + 右侧【执行】按钮；
        ///   · 任务列表按分组展示     → 任务树多一层「分组 → 任务 → 规则」（默认不分组）。
        /// </summary>
        private void ApplyHomeSettings()
        {
            if (IsDisposed || !AppServices.Initialized) return;

            bool groupChanged = false;
            try
            {
                var repo = AppServices.SettingRepository;
                _homeShowConsole = repo.HomeShowConsole;
                _homeShowMonitorButton = repo.HomeShowMonitorButton;
                _homeAllowManualExecute = repo.HomeAllowManualExecute;
                bool group = repo.HomeGroupTasks;
                groupChanged = group != _homeGroupTasks;
                _homeGroupTasks = group;
            }
            catch (Exception ex)
            {
                LogService.Debug("读取主页通用设置失败，按默认值展示：{0}", ex.Message);
            }

            // 控制台：整块折叠（不是隐藏内部控件），折叠后任务列表自动占满
            if (_split != null)
            {
                try
                {
                    _split.Panel2Collapsed = !_homeShowConsole;
                    if (_homeShowConsole)
                    {
                        _split.Panel2MinSize = 140;
                        InitSplitter();
                    }
                }
                catch (Exception ex)
                {
                    LogService.Debug("切换控制台显示状态失败：{0}", ex.Message);
                }
            }

            // 任务树勾选列
            if (_tree != null)
            {
                try
                {
                    if (_tree.CheckBoxes != _homeAllowManualExecute)
                    {
                        _tree.CheckBoxes = _homeAllowManualExecute;
                    }
                    if (!_homeAllowManualExecute) UncheckAllTreeNodes();
                }
                catch (Exception ex)
                {
                    LogService.Debug("切换任务树勾选列失败：{0}", ex.Message);
                }
            }

            LayoutHomeBar();
            UpdateExecuteButtonState();

            // 分组开关变了 → 树的结构变了（多/少一层），必须重建；
            // 其它开关只影响布局，不动树，免得把用户的展开状态打乱。
            if (groupChanged) RefreshTree();

            LogService.Debug("主页通用设置已应用：控制台={0}，监控按钮={1}，任务列表可手动执行={2}，分组展示={3}",
                _homeShowConsole, _homeShowMonitorButton, _homeAllowManualExecute, _homeGroupTasks);
        }

        /// <summary>勾选列不可用时清掉残留的勾选（否则重新开启后会“凭空”多出一堆勾选）</summary>
        private void UncheckAllTreeNodes()
        {
            // 批量清空时抑制 AfterCheck 的级联回调：否则每个节点都会回调一次，
            // 既白跑几十次按钮状态重算，也没有任何语义（这里就是要全部清空）。
            _syncingTreeCheck = true;
            try
            {
                SetAllNodesChecked(_tree.Nodes, false);
            }
            finally
            {
                _syncingTreeCheck = false;
            }
        }

        private static void SetAllNodesChecked(TreeNodeCollection nodes, bool value)
        {
            foreach (TreeNode node in nodes)
            {
                node.Checked = value;
                if (node.Nodes.Count > 0) SetAllNodesChecked(node.Nodes, value);
            }
        }

        /// <summary>
        /// 设置单个节点的勾选状态，**不触发级联**（v2.6.3）。
        ///
        /// TreeView 的 afterCheck 在**程序化赋值**时也会触发（不只是用户点击），
        /// 所以「按上次状态恢复勾选」时若直接赋值，会把状态级联推给子节点：
        /// 例如重建树时把一个「组内只有部分勾选」的分组设为未勾选，
        /// 就会连带把组内已勾选的孩子全部取消 —— 用户的勾选凭空丢失。
        /// </summary>
        private void SetNodeCheckedSilently(TreeNode node, bool value)
        {
            if (node == null || node.Checked == value) return;
            bool prev = _syncingTreeCheck;
            _syncingTreeCheck = true;
            try { node.Checked = value; }
            finally { _syncingTreeCheck = prev; }
        }

        /// <summary>【执行】按钮：没勾任何节点时置灰</summary>
        private void UpdateExecuteButtonState()
        {
            if (_btnExecute == null) return;
            _btnExecute.Enabled = _homeAllowManualExecute && CountCheckedNodes(_tree.Nodes) > 0;
        }

        /// <summary>
        /// 任务树勾选状态的联动（v2.1 需求 4；v2.6 增加分组层）：
        ///   · **向下**：勾选 / 取消勾选一个节点 → 连带勾选 / 取消它下面的**全部后代**
        ///     （分组 → 它下面的所有任务与规则；任务 → 它下面的所有规则）。
        ///     勾选任务本来就是「执行这个任务下的全部规则」，把子规则一起勾上是把这个语义显式画出来，
        ///     用户一眼就能确认这次会跑哪些规则，也便于再手工去掉其中一两条；
        ///   · **向上**：某节点被勾上后，若它的父节点下的所有兄弟都勾上了，则父节点也勾上；
        ///     某个被取消时，父节点一并取消 —— 于是「分组勾上 = 组内任务全勾」「任务勾上 = 全部规则勾上」，
        ///     反之亦然，三级之间不会自相矛盾。
        ///
        /// 注意：本方法内部还会改动 Checked（会再次触发 AfterCheck），所以必须用
        /// <see cref="_syncingTreeCheck"/> 抑制递归，否则上下层之间会来回反弹；
        /// 也正因为被抑制，向上修正必须自己**逐层走完**（<see cref="SyncAncestorsFromNode"/>），
        /// 不能只处理一层。
        /// </summary>
        private void Tree_AfterCheck(object sender, TreeViewEventArgs e)
        {
            if (_syncingTreeCheck || e.Node == null) return;

            _syncingTreeCheck = true;
            try
            {
                // 向下：分组 / 任务都有"后代"，规则节点没有子节点（这行对它是空操作）
                if (e.Node.Nodes.Count > 0) SetAllNodesChecked(e.Node.Nodes, e.Node.Checked);
                // 向上：逐层修正祖先，直到根
                SyncAncestorsFromNode(e.Node);
            }
            finally
            {
                _syncingTreeCheck = false;
            }

            UpdateExecuteButtonState();
        }

        /// <summary>
        /// 从 node 开始向上逐层修正祖先的勾选状态（v2.6 起树可能有三层：分组/任务/规则）。
        /// 只改祖先**自己的** Checked，从不连累兄弟节点；本方法只在 AfterCheck 内部调用，
        /// 此时 <see cref="_syncingTreeCheck"/> 已置位，所以对祖先的赋值不会再触发级联。
        /// </summary>
        private static void SyncAncestorsFromNode(TreeNode node)
        {
            TreeNode cur = node;
            while (cur != null && cur.Parent != null)
            {
                TreeNode parent = cur.Parent;
                bool all = true;
                foreach (TreeNode sibling in parent.Nodes)
                {
                    if (!sibling.Checked) { all = false; break; }
                }

                if (cur.Checked)
                {
                    if (parent.Checked != all) parent.Checked = all;
                }
                else if (parent.Checked)
                {
                    parent.Checked = false;
                }

                cur = parent;
            }
        }

        private static int CountCheckedNodes(TreeNodeCollection nodes)
        {
            int n = 0;
            foreach (TreeNode node in nodes)
            {
                if (node.Checked) n++;
                if (node.Nodes.Count > 0) n += CountCheckedNodes(node.Nodes);
            }
            return n;
        }

        /// <summary>
        /// 主页任务列表的手动执行：把勾选的任务 / 规则汇总成待执行清单。
        ///   · 勾选任务节点 = 执行该任务下的全部规则（v2.1 起勾选任务会**连带勾上它下面的规则**，
        ///     既把这个语义画出来，也方便只想去掉其中一两条规则）；
        ///   · 勾选规则节点 = 只执行这一条规则；
        ///   · 同一条规则被“任务勾选 + 规则勾选”重复选中时只执行一次。
        ///
        /// 执行日期 = **主页当前日期**再叠加各任务自己的「业务日期偏移」
        /// （与自动执行完全同一套口径，避免同一规则手动跑一次、自动跑一次结果不一样）。
        /// 确认弹窗里的清单按**任务**汇总（v2.1 需求 4），不再逐条列出任务下的全部规则。
        /// </summary>
        private void ExecuteCheckedFromTree()
        {
            if (!_homeAllowManualExecute)
            {
                Dialogs.Info(this, "主页任务列表的手动执行未开启。请在【参数设置 - 通用】中勾选「主页任务列表可手动执行」。");
                return;
            }

            DateTime baseDate = AppServices.Monitor.BusinessDate;
            var selections = new List<ManualSelection>();
            var summary = new List<string>();
            var seen = new HashSet<long>();
            CollectCheckedNodes(_tree.Nodes, selections, summary, seen);

            if (selections.Count == 0)
            {
                Dialogs.Info(this, "请先勾选要执行的任务或规则。");
                return;
            }

            var lines = new List<string>();
            const int maxLines = 8;
            for (int i = 0; i < summary.Count && i < maxLines; i++) lines.Add(summary[i]);
            if (summary.Count > maxLines) lines.Add("  … 其余 " + (summary.Count - maxLines) + " 条略");

            string message =
                "即将手动执行 " + selections.Count + " 条规则，执行日期为当前业务日期 " +
                baseDate.ToString("yyyy-MM-dd") + "。" + Environment.NewLine +
                "清单按任务汇总；任务若配置了「业务日期偏移」，会先按自己的偏移换算后再替换规则路径中的日期通配符：" +
                Environment.NewLine + Environment.NewLine +
                string.Join(Environment.NewLine, lines.ToArray()) + Environment.NewLine + Environment.NewLine +
                "确定执行吗？";

            if (!Dialogs.ConfirmYesNo(this, message, "手动执行确认")) return;

            try
            {
                int count = AppServices.Monitor.ExecuteManual(selections, baseDate);
                LogService.Info("主页手动执行 {0} 条规则，当前业务日期 {1}", count, baseDate.ToString("yyyy-MM-dd"));
                Dialogs.Info(this, string.Format("已提交执行 {0} 条规则。" + Environment.NewLine +
                    "执行结果请到【日志查询】中查看。", count));
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "执行失败：" + ex.Message);
            }
        }

        /// <summary>
        /// 递归收集勾选的任务 / 规则节点（自动去重，并生成可读的确认清单）。
        ///
        /// 执行清单以**规则**为单位（同一条规则被「任务勾选 + 规则勾选」重复选中时只执行一次），
        /// 但确认弹窗里的清单**按任务汇总**（v2.1 需求 4）：
        /// 一个任务下挂了十几条规则时，逐条列出来会把弹窗撑爆，而且每条都写着同样的业务日期，
        /// 没有信息量 —— 汇总成「任务名：N 条规则，业务日期 xxxx-xx-xx」既短又看得清。
        /// </summary>
        private void CollectCheckedNodes(TreeNodeCollection nodes, List<ManualSelection> selections,
            List<string> summary, HashSet<long> seen)
        {
            foreach (TreeNode node in nodes)
            {
                // 分组节点本身不是执行项：把它的任务子树直接交给下面的逻辑处理。
                // ⚠ 这里必须**无条件递归**：分组被勾选时它下面的任务节点确实都勾上了，
                //   但只有递归下去才会被收集进执行清单（若照规则节点那样"没勾选就 continue"，
                //   整个分组都会漏掉）。
                if (node.Tag is TaskGroupTag)
                {
                    CollectCheckedNodes(node.Nodes, selections, summary, seen);
                    continue;
                }

                var rt = node.Tag as TaskRuntime;
                if (rt != null)
                {
                    int before = selections.Count;
                    DateTime eff = EffectiveBusinessDate(rt.Task);

                    if (node.Checked)
                    {
                        foreach (RouteRule rule in rt.Rules)
                        {
                            if (!seen.Add(rule.Id)) continue;
                            selections.Add(new ManualSelection
                            {
                                RuleId = rule.Id,
                                RuleName = rule.RuleName,
                                TaskName = rt.Task.TaskName,
                                EffectiveDate = eff
                            });
                        }
                    }

                    if (node.Nodes.Count > 0) CollectCheckedNodes(node.Nodes, selections, summary, seen);

                    // 递归回来后再统计：这样「任务勾选」与「规则单独勾选」两种来源会合并成一行
                    int added = selections.Count - before;
                    if (added > 0)
                    {
                        summary.Add(string.Format("  · {0}：{1} 条规则，业务日期 {2}",
                            rt.Task.TaskName, added, eff.ToString("yyyy-MM-dd")));
                    }
                    continue;
                }

                if (!node.Checked) continue;
                var rule2 = node.Tag as RouteRule;
                if (rule2 == null) continue;
                var owner = node.Parent == null ? null : node.Parent.Tag as TaskRuntime;
                if (owner == null) continue;
                if (!seen.Add(rule2.Id)) continue;

                DateTime effOwner = EffectiveBusinessDate(owner.Task);
                selections.Add(new ManualSelection
                {
                    RuleId = rule2.Id,
                    RuleName = rule2.RuleName,
                    TaskName = owner.Task.TaskName,
                    EffectiveDate = effOwner
                });
                // 单独勾选的规则同样只记入 selections：
                // 它的汇总行由所属任务那一层统一输出，这里不再逐条追加，避免清单又变长。
            }
        }

        #endregion

        #region 监控启停

        /// <summary>开始监控（软件启动后自动调用）</summary>
        private void StartMonitor(bool fromUser)
        {
            if (AppServices.Monitor.IsRunning)
            {
                if (fromUser) Dialogs.Info(this, "监控已经在运行中。");
                return;
            }

            AppServices.Monitor.Start();
            SyncMonitorStateUi();
            RefreshTree();
            UpdateStatusBar();
        }

        /// <summary>停止监控</summary>
        private void StopMonitor(bool fromUser)
        {
            if (!AppServices.Monitor.IsRunning) return;

            if (fromUser &&
                !Dialogs.ConfirmYesNo(this,
                    "确定要停止监控吗？" + Environment.NewLine + Environment.NewLine +
                    "停止后所有任务的实时监听/定时扫描都会暂停，正在排队的文件路由会继续执行完。" + Environment.NewLine +
                    "停止后可修改业务日期，需要重新点击【开始监控】才会继续监控。",
                    "停止监控确认")) return;

            AppServices.Monitor.Stop();
            SyncMonitorStateUi();
            RefreshTree();
            UpdateStatusBar();
        }

        /// <summary>同步“启停状态”相关的界面元素</summary>
        private void SyncMonitorStateUi()
        {
            if (IsDisposed) return;
            bool running = AppServices.Monitor.IsRunning;

            // 状态未变化时直接返回，避免定时刷新里反复设置托盘提示（会触发系统调用）
            if (_lastRunningUi.HasValue && _lastRunningUi.Value == running) return;
            _lastRunningUi = running;

            // 监控开关：一个按钮承载两种语义，文字 / 图标 / 配色随当前状态切换
            //   运行中 -> 「停止监控」+ 圆角方块图标 + **浅琥珀底 + 深琥珀字**（与白色页面反差小）
            //   已停止 -> 「开始监控」+ 播放三角图标 + 实心主题蓝 + 白字
            // 按钮始终可用（它本身就是开关），不使用 Enabled 互斥的做法。
            // 注意：浅底状态下图标必须用深色（白色图标在浅琥珀底上看不见）；
            //      但图标是整块实心图形，用文字那个深度会显得很重，所以单独走 MonitorStopIcon。
            if (_btnMonitor != null)
            {
                if (running)
                {
                    _btnMonitor.SetState(
                        "停止监控",
                        IconAssets.MonitorStop(_btnMonitor.IconSize, UiTheme.MonitorStopIcon),
                        UiTheme.MonitorStop,
                        UiTheme.MonitorStopFore,
                        UiTheme.MonitorStopBorder);
                }
                else
                {
                    _btnMonitor.SetState(
                        "开始监控",
                        IconAssets.MonitorStart(_btnMonitor.IconSize),
                        UiTheme.Primary);
                }
            }

            _lblStatus.Text = running ? "监控运行中" : "监控已停止";
            _lblStatus.ForeColor = running ? UiTheme.Success : UiTheme.Danger;

            if (_trayIcon != null)
            {
                _trayIcon.Text = running ? "文件路由系统（监控运行中）" : "文件路由系统（监控已停止）";
            }
        }

        #endregion

        #region 业务日期与状态

        /// <summary>
        /// 业务日期只读（固定为当前系统日期）：这里仅把监控服务的当前业务日期同步显示到控件上，不接受用户修改。
        /// 手动执行业务日期改由【规则设置】/【任务设置】界面的「执行」按钮选择。
        /// </summary>
        private void SyncBusinessDate(DateTime date)
        {
            _dtpBusinessDate.Value = date.Date;
        }

        private void RefreshTimer_Tick(object sender, EventArgs e)
        {
            UpdateStatusBar();
            SyncMonitorStateUi();

            // 任务运行状态发生变化时刷新树
            List<TaskRuntime> runtimes = AppServices.Monitor.GetRuntimes();
            var sb = new StringBuilder();
            foreach (TaskRuntime rt in runtimes)
            {
                sb.Append(rt.Task.Id).Append(':').Append((int)rt.State).Append(';');
            }
            string signature = sb.ToString() + "|" + AppServices.Monitor.IsRunning;
            if (signature != _lastStateSignature)
            {
                _lastStateSignature = signature;
                RefreshTree();
            }
        }

        private void UpdateStatusBar()
        {
            List<TaskRuntime> runtimes = AppServices.Monitor.GetRuntimes();
            int running = 0;
            foreach (TaskRuntime rt in runtimes)
            {
                if (rt.State == TaskRunState.Running) running++;
            }

            bool isRunning = AppServices.Monitor.IsRunning;

            _lblStatus.Text = isRunning ? "监控运行中" : "监控已停止";
            _lblStatus.ForeColor = isRunning ? UiTheme.Success : UiTheme.Danger;

            _statusLabel.Text = string.Format(
                "监控状态：{0}　｜　监控任务 {1} 个（执行中 {2} 个）　｜　待处理任务 {3} 个{4}　｜　待扫描 {5} 个",
                isRunning ? "运行中" : "已停止",
                runtimes.Count, running, AppServices.Monitor.PendingTaskCount,
                // v2.7（A1）：积压不再「悄悄丢批次」，而是明明白白写在状态栏上
                AppServices.Monitor.IsBacklogged
                    ? string.Format("（积压 {0} 项，历史峰值 {1}，仍按顺序执行）",
                        AppServices.Monitor.PendingTaskCount, AppServices.Monitor.PeakBacklog)
                    : string.Empty,
                AppServices.Monitor.PendingScanCount);

            // 状态栏最右侧常驻当前日期（跨零点时随定时刷新自动更新）
            if (_dateLabel != null) _dateLabel.Text = "当前日期：" + DateTime.Today.ToString("yyyy-MM-dd");
        }

        #endregion

        #region 托盘与退出

        /// <summary>上次「任务执行失败」气泡的时间与任务（v2.7，用于限频）</summary>
        private DateTime _lastFailureTipAt = DateTime.MinValue;
        private string _lastFailureTipTask = string.Empty;

        /// <summary>
        /// 任务执行失败提示（v2.7 / B2）。
        ///
        /// 限频口径：全局 20 秒内最多一条；同一任务 60 秒内最多一条。
        /// 失败本身**不会被吞掉** —— 日志、任务列表标红、日志查询页的「按任务汇总」都照常记录，
        /// 这里只是控制「弹窗频率」。
        /// </summary>
        private void NotifyTaskFailure(TaskFailureInfo info)
        {
            if (info == null) return;

            DateTime now = DateTime.Now;
            double sinceLast = (now - _lastFailureTipAt).TotalSeconds;
            if (sinceLast < 20) return;
            if (string.Equals(_lastFailureTipTask, info.TaskName, StringComparison.OrdinalIgnoreCase) && sinceLast < 60) return;

            _lastFailureTipAt = now;
            _lastFailureTipTask = info.TaskName;

            string text = ExecutionMonitor.Describe(info) + "。详见【日志查询】。";
            LogService.Warn("{0}", text);

            if (_trayIcon == null) return;
            try
            {
                _trayIcon.BalloonTipTitle = "文件路由系统 - 任务执行失败";
                _trayIcon.BalloonTipText = text;
                _trayIcon.BalloonTipIcon = ToolTipIcon.Warning;
                _trayIcon.ShowBalloonTip(6000);
            }
            catch { }
        }

        private void HideToTray(bool showTip)
        {
            // 记住当前窗口状态（最大化/常规），恢复时保持一致
            if (WindowState != FormWindowState.Minimized) _lastWindowState = WindowState;

            // ⚠ 这里**只做 Hide()**，绝不能再碰 ShowInTaskbar（v2.9.6 生产问题修正）。
            //   旧版在隐藏/恢复时来回切 ShowInTaskbar，每切一次 WinForms 就要销毁并重建主窗口
            //   句柄（整棵控件树跟着重建）。生产（Windows 2016，连续运行 24h+）上出现了三种异常：
            //   ① 重建与 Hide/Show 的时序交错后，窗口落在「可见 + 无任务栏按钮」的中间态，
            //      此时点「–」最小化，Windows 只能把它收成任务栏上方的小标题条（没有任务栏身份
            //      的最小化窗口就是这个长相），而不是缩进任务栏；
            //   ② 恢复时又一次整树重建句柄，主界面白屏好一会儿才画出来；
            //   ③ 重建期间消息排队，托盘/任务栏右键菜单没反应。
            //   而且这个切换本来就是多余的：窗口 Hide() 之后任务栏按钮**自然就没了**，
            //   Show() 回来自然就有 —— 标准托盘程序都只 Hide/Show，不动 ShowInTaskbar。
            Hide();

            if (showTip && !_trayTipShown)
            {
                _trayTipShown = true;
                try
                {
                    _trayIcon.BalloonTipTitle = "文件路由系统";
                    _trayIcon.BalloonTipText = "程序已最小化到托盘继续运行。双击托盘图标可恢复主界面，右键托盘图标选择【退出系统】才会真正退出。";
                    _trayIcon.ShowBalloonTip(4000);
                }
                catch { }
            }
            // 纯界面动作，对业务没有任何影响：压到 Debug，避免刷屏干扰运行日志
            LogService.Debug("主界面已最小化到托盘，监控继续运行");
        }

        private void RestoreFromTray()
        {
            // 与 HideToTray 对称：只 Show()，不碰 ShowInTaskbar（理由见 HideToTray 的注释）。
            // 任务栏按钮随窗口显示自然恢复，不再触发整树句柄重建，也就不会有「恢复后白屏一会儿」。
            Show();
            WindowState = (_lastWindowState == FormWindowState.Minimized)
                ? FormWindowState.Normal
                : _lastWindowState;
            Activate();
            BringToFront();
            // 与 HideToTray 对称：纯界面动作，同样压到 Debug
            LogService.Debug("主界面已恢复显示");
        }

        private void RealExit()
        {
            // 已打开的页面若存在未保存的修改，先让页面自己弹提示确认
            if (!RequestCloseAllPages()) return;

            if (!Dialogs.ConfirmYesNo(this,
                "确定要退出文件路由系统吗？" + Environment.NewLine + Environment.NewLine +
                "退出前会自动停止监控，正在进行的文件路由会被中断。", "退出确认")) return;

            _reallyExit = true;
            LogService.Info("用户确认退出系统");
            Close();
        }

        /// <summary>
        /// 重启前主界面是什么形态（v2.9.8），作为 <c>--window=</c> 的参数值带给新进程。
        ///
        /// ⚠ 必须先判 <see cref="Control.Visible"/>：隐藏到托盘时窗口 Visible = false，
        ///    但 WindowState 仍是最小化/最大化 —— 只看 WindowState 会把「藏在托盘」
        ///    误判成「显示中」，重启后主界面就自己弹出来了。
        /// </summary>
        private Program.StartupWindowMode CurrentWindowMode()
        {
            if (!Visible) return Program.StartupWindowMode.Hidden;
            if (WindowState == FormWindowState.Minimized) return Program.StartupWindowMode.Minimized;
            if (WindowState == FormWindowState.Maximized) return Program.StartupWindowMode.Maximized;
            return Program.StartupWindowMode.Normal;
        }

        /// <summary>界面形态 → 命令行参数值（<see cref="Program.ArgWindowPrefix"/> 后面那一段）</summary>
        private static string WindowModeArgValue(Program.StartupWindowMode mode)
        {
            switch (mode)
            {
                case Program.StartupWindowMode.Hidden: return "hidden";
                case Program.StartupWindowMode.Minimized: return "minimized";
                case Program.StartupWindowMode.Normal: return "normal";
                default: return "maximized";
            }
        }

        /// <summary>界面形态 → 面向使用者的说法（只用于日志）</summary>
        private static string WindowModeText(Program.StartupWindowMode mode)
        {
            switch (mode)
            {
                case Program.StartupWindowMode.Hidden: return "隐藏到托盘";
                case Program.StartupWindowMode.Minimized: return "最小化";
                case Program.StartupWindowMode.Normal: return "常规窗口";
                default: return "最大化";
            }
        }

        /// <summary>
        /// 定时自动退出/重启触发（参数设置 - 通用）。
        ///
        /// 与 <see cref="RealExit"/> 有两处刻意不同：
        /// ① **不弹确认、不检查未保存的页面** —— 定时动作通常发生在凌晨无人的时候，
        ///    弹一个确认框只会让程序停在原地、既不退出也不重启，违背设置本意；
        ///    页面里未保存的修改会随退出丢弃，这是启用本功能时就要接受的约定。
        /// ② 重启走「先拉起新进程（带 --auto-restart 参数）、再关闭自己」：
        ///    新进程会等旧进程释放单实例互斥锁与数据库连接（见 <see cref="Program.Main"/>），
        ///    不能用 <see cref="Application.Restart"/> —— 它不等旧进程完全退出，
        ///    会在互斥锁上撞车，表现为「重启失败，提示已在运行中」。
        /// </summary>
        private void AutoExit_Triggered(AutoExitAction action)
        {
            bool restart = action == AutoExitAction.Restart;
            _reallyExit = true;
            LogService.Info("定时{0}触发：停止监控并{1}",
                EnumText.AutoExitActionText(action), restart ? "重启程序" : "退出程序");

            try { AppServices.Monitor.Stop(); }
            catch (Exception ex) { LogService.Warn("定时退出前停止监控失败（继续退出）：{0}", ex.Message); }

            if (restart)
            {
                // v2.9.8：把「重启前是什么界面形态」带给新进程 —— 原来新进程一律最大化弹出来，
                // 凌晨自动重启时会把现场的界面状态（最小化 / 藏在托盘）全打回原形。
                Program.StartupWindowMode windowMode = CurrentWindowMode();
                try
                {
                    // ⚠ 这里可能**阻塞几十秒**：实测开着实时防护的机器上，CreateProcess 会被
                    //   扫描/签名校验拖住（期间没有日志、界面也不响应），返回后还可能抛「拒绝访问」
                    //   而新进程其实已经起来了。所以 Program 那边等锁的时长放宽到了 60 秒，
                    //   并且 catch 里不能断言「没重启成功」，只记 Warn 并继续退出。
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = Application.ExecutablePath,
                        Arguments = Program.ArgAutoRestart + " " + Program.ArgWindowPrefix + WindowModeArgValue(windowMode),
                        UseShellExecute = false
                    });
                    LogService.Info("定时重启：重启前的界面形态为「{0}」，新进程将保持一致", WindowModeText(windowMode));
                }
                catch (Exception ex)
                {
                    // ⚠ 这里不能断言「没重启成功」：杀软拦截时 CreateProcess 会抛「拒绝访问」，
                    //   但新进程往往**已经起来了**（只是旧进程直到这一步才走到 Close）。
                    //   所以记 Warn 而不是 Error，措辞也留有余地；真没起来时用户手点一下即可。
                    LogService.Warn("定时重启：拉起新进程时报错（新进程可能已启动，若托盘里没有请手动打开）：{0}",
                        ex.Message);
                }
            }

            Close();
        }

        /// <summary>
        /// 定时重启后「重启前隐藏到托盘」的情形（v2.9.8）：新进程启动时**不能把主界面闪出来**。
        ///
        /// <see cref="Application.Run(Form)"/> 会让窗体 Visible = true，这里拦掉第一次显示：
        /// 句柄照样建出来（托盘菜单、BeginInvoke、HideToTray 都要用），只是不让窗口真正出现。
        /// 托盘图标在 BuildUi 里就已经 Visible = true，所以隐藏状态下双击托盘恢复完全正常。
        /// </summary>
        protected override void SetVisibleCore(bool value)
        {
            if (value && _startHidden)
            {
                _startHidden = false;                  // 只拦启动这一次
                if (!IsHandleCreated) CreateHandle();  // 句柄要建（托盘菜单/BeginInvoke 都用）
                // 窗口不显示 ⇒ Load 不会触发，这里补一次主页初始化（见 InitializeHomeUi 的说明）。
                // 传 true：这是「启动即隐藏」那条路，控制台此刻没有真实尺寸，不能往里写（v2.9.14）
                InitializeHomeUi(true);
                base.SetVisibleCore(false);
                return;
            }
            base.SetVisibleCore(value);
        }

        /// <summary>
        /// 窗口由隐藏变为可见时补渲染控制台（v2.9.14）。
        ///
        /// 定时重启到托盘 → 用户早上双击恢复，走的就是这条：隐藏期间控制台一行没写，
        /// 这里把内存缓冲整屏铺出来。必须 <c>BeginInvoke</c> 推到消息队列末尾 ——
        /// <see cref="Show"/> 返回时布局和首帧可能都还没走完，此刻读到的控件尺寸仍不可靠。
        /// </summary>
        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible || !_consoleNeedFullRender) return;

            if (IsHandleCreated) BeginInvoke(new Action(ResumeConsoleIfNeeded));
            else ResumeConsoleIfNeeded();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_reallyExit && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;

                // 注意：不能在 FormClosing 里直接 Hide()。
                // WinForms 在「取消关闭」之后会把窗口重新显示出来，表现就是「点了 × 只弹出
                //『已最小化到托盘』的提示，但主界面还在，必须再点一次」。
                // 因此把隐藏动作延后到本次关闭流程结束、消息队列空闲时执行。
                if (IsHandleCreated)
                {
                    BeginInvoke(new Action(delegate { HideToTray(true); }));
                }
                else
                {
                    HideToTray(true);
                }
                return;
            }

            if (_reallyExit)
            {
                _consoleTimer.Stop();
                _refreshTimer.Stop();

                if (_altFilter != null)
                {
                    Application.RemoveMessageFilter(_altFilter);
                    _altFilter = null;
                }

                // 退出前自动停止监控
                if (AppServices.Initialized && AppServices.Monitor != null && AppServices.Monitor.IsRunning)
                {
                    LogService.Info("程序退出，自动停止监控");
                    AppServices.Monitor.Stop();
                }
            }
            base.OnFormClosing(e);
        }

        /// <summary>供 Program 在退出时强制清理托盘图标</summary>
        public void DisposeTray()
        {
            try
            {
                if (_trayIcon != null)
                {
                    _trayIcon.Visible = false;
                    _trayIcon.Dispose();
                    _trayIcon = null;
                }
            }
            catch { }
        }

        /// <summary>
        /// 打开随包分发的离线操作手册（v2.9.4）。
        /// </summary>
        /// <remarks>
        /// · 路径统一走 <see cref="AppPaths.ManualFile"/>（exe 所在目录），**不能用当前工作目录** ——
        ///   从快捷方式 / 计划任务启动时工作目录常常不是 exe 目录，会「点了没反应」；
        /// · `Process.Start(路径)` 必须 `UseShellExecute = true` 才会交给系统默认浏览器打开；
        ///   设为 false 会当成可执行文件去跑，直接报错；
        /// · 手册缺失时**明确提示路径**，不要静默失败 —— 现场最常见的问题就是「我点了没反应」。
        /// </remarks>
        private void OpenManual()
        {
            string path = AppPaths.ManualFile;
            if (!System.IO.File.Exists(path))
            {
                // 缺失时**先记一条 WARN 再弹窗**：现场说「点帮助没反应」时，看日志就知道是文件不在，
                // 不用再远程猜是按钮没绑上还是浏览器没起来。
                LogService.Warn("操作手册文件缺失：" + path);
                Dialogs.Warn(this,
                    "操作手册文件缺失，无法打开。" + Environment.NewLine + Environment.NewLine +
                    "请重新解压完整部署包，或把【" + AppPaths.ManualFileName + "】放回软件目录：" + Environment.NewLine +
                    path,
                    "帮助");
                return;
            }

            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path)
                {
                    UseShellExecute = true
                });
                // 成功打开不再写 INFO 日志：打开手册是正常操作，天天写只会把日志垫高；
                // 失败路径仍保留 Error 日志（上面），排查「打不开」时照样有据可查。
            }
            catch (Exception ex)
            {
                LogService.Error(ex, "打开操作手册失败");
                Dialogs.Error(this, "打开操作手册失败：" + ex.Message + Environment.NewLine + Environment.NewLine +
                                    "文件路径：" + path);
            }
        }

        /// <summary>
        /// 【关于】弹窗（v2.9.5）：换成专用窗体，帮助入口挂在里面。
        /// </summary>
        /// <remarks>
        /// 帮助按钮显不显示，**每次弹窗时现查** <see cref="AppPaths.ManualExists"/> ——
        /// 用户可能中途把手册补进目录，不该要求重启程序才认。
        /// </remarks>
        private void ShowAbout()
        {
            using (var dlg = new AboutForm(AppPaths.ManualExists))
            {
                // 先关窗再开手册：模态窗留着会挡住浏览器，而且【关于】本身也没什么要继续看的
                dlg.ManualOpenRequested += delegate
                {
                    dlg.Close();
                    OpenManual();
                };
                dlg.ShowDialog(this);
            }
        }

        #endregion
    }
}
