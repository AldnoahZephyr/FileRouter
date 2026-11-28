using System;
using System.Drawing;
using System.Windows.Forms;
using FileRouter.Common;

namespace FileRouter.UI.Widgets
{
    /// <summary>
    /// 列表分页条：左侧显示总条数，右侧为「首页 / 上一页 / 第 x / y 页 / 下一页 / 末页」与「每页条数」下拉。
    /// 每页条数固定可选 100 / 200 / 500 / 1000，由调用方负责持久化（记忆上次选择）。
    ///
    /// v1.6 调整：
    ///   · 左侧统计只显示「共 N 条」，不再显示「当前显示第 a - b 条」；
    ///   · 整行改用 <see cref="FieldRow"/>（单元格内垂直居中），保证页尾所有控件严格落在同一条水平线上。
    /// </summary>
    public sealed class PagerBar : Panel
    {
        /// <summary>可选的每页条数</summary>
        public static readonly int[] PageSizeOptions = { 100, 200, 500, 1000 };

        /// <summary>页尾行高（与窗体留白一起构成 42px 的分页条）</summary>
        private const int RowHeight = 38;

        private readonly Label _lblSummary;
        private readonly Button _btnFirst;
        private readonly Button _btnPrev;
        private readonly Label _lblPage;
        private readonly Button _btnNext;
        private readonly Button _btnLast;
        private readonly NumericUpDown _numJump;
        private readonly ComboBox _cmbPageSize;

        private bool _suspendEvents;
        private bool _syncingJump;

        /// <summary>当前页码（从 0 开始）</summary>
        public int PageIndex { get; private set; }

        /// <summary>每页条数</summary>
        public int PageSize { get; private set; }

        /// <summary>记录总数</summary>
        public int TotalCount { get; private set; }

        /// <summary>总页数（至少 1）</summary>
        public int TotalPages
        {
            get
            {
                if (TotalCount <= 0) return 1;
                return (TotalCount + PageSize - 1) / PageSize;
            }
        }

        /// <summary>当前页对应的 SQL OFFSET</summary>
        public int Offset
        {
            get { return PageIndex * PageSize; }
        }

        /// <summary>页码或每页条数发生变化（需要重新加载数据）</summary>
        public event Action PageChanged;

        /// <summary>用户主动切换了每页条数（用于持久化）</summary>
        public event Action<int> PageSizeChanged;

        public PagerBar(int pageSize)
        {
            PageSize = Normalize(pageSize);
            PageIndex = 0;

            Dock = DockStyle.Fill;
            Height = 42;
            BackColor = Color.Transparent;
            Margin = new Padding(0);
            Padding = new Padding(0, 4, 0, 0);

            _lblSummary = new Label
            {
                Text = "共 0 条",
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.TextSecondary,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoSize = false,
                Width = 150,
                Height = UiTheme.ControlHeight
            };

            _btnFirst = MakePageButton("首页");
            _btnPrev = MakePageButton("上一页");
            _lblPage = new Label
            {
                Text = "1 / 1",
                Font = UiTheme.FontNormal,
                ForeColor = UiTheme.TextPrimary,
                TextAlign = ContentAlignment.MiddleCenter,
                AutoSize = false,
                Width = 86,
                Height = UiTheme.ControlHeight
            };
            _btnNext = MakePageButton("下一页");
            _btnLast = MakePageButton("末页");

            _numJump = UiTheme.CreateNumeric(1, 1, 1, 70);
            _numJump.ValueChanged += NumJump_ValueChanged;

            var btnGo = UiTheme.CreateButton("跳转", false, 62);
            btnGo.Height = UiTheme.ControlHeight;
            btnGo.Click += delegate { GoTo((int)_numJump.Value - 1); };

            _cmbPageSize = UiTheme.CreateComboBox(78);
            _cmbPageSize.DropDownStyle = ComboBoxStyle.DropDownList;
            foreach (int v in PageSizeOptions) _cmbPageSize.Items.Add(v.ToString());
            _cmbPageSize.SelectedItem = PageSize.ToString();
            _cmbPageSize.SelectedIndexChanged += CmbPageSize_SelectedIndexChanged;

            _btnFirst.Click += delegate { GoTo(0); };
            _btnPrev.Click += delegate { GoTo(PageIndex - 1); };
            _btnNext.Click += delegate { GoTo(PageIndex + 1); };
            _btnLast.Click += delegate { GoTo(TotalPages - 1); };

            // 用 FieldRow 排布：每个单元格内的控件只锚左 -> 垂直居中 -> 整行严格同一水平线
            var row = new FieldRow(RowHeight);
            row.Field(_lblSummary, 0)              // 左侧：共 N 条
               .Spacer()                            // 撑开空白，右侧分页控件靠右
               .Button(_btnFirst, 4)
               .Button(_btnPrev, 4)
               .Field(_lblPage, 10)
               .Button(_btnNext, 4)
               .Button(_btnLast, 0)
               .Label("跳至", 8)
               .Field(_numJump, 4)
               .Label("页", 18)
               .Label("每页", 8)
               .Field(_cmbPageSize, 4)
               .Label("条", 0);
            Controls.Add(row);

            RefreshState();
        }

        private static Button MakePageButton(string text)
        {
            var btn = UiTheme.CreateButton(text, false, 62);
            btn.Height = UiTheme.ControlHeight;
            return btn;
        }

        private static int Normalize(int value)
        {
            foreach (int v in PageSizeOptions)
            {
                if (v == value) return v;
            }
            return PageSizeOptions[0];
        }

        /// <summary>设置总记录数并刷新按钮状态（页码越界时会自动回到最后一页）</summary>
        public void SetTotal(int total)
        {
            TotalCount = total < 0 ? 0 : total;
            if (PageIndex > TotalPages - 1) PageIndex = TotalPages - 1;
            if (PageIndex < 0) PageIndex = 0;
            RefreshState();
        }

        /// <summary>回到第一页（新的查询条件生效时调用）</summary>
        public void ResetToFirstPage()
        {
            PageIndex = 0;
            RefreshState();
        }

        /// <summary>外部修改了每页条数（例如读取持久化配置失败时回退）</summary>
        public void SetPageSizeSilently(int pageSize)
        {
            int v = Normalize(pageSize);
            if (v == PageSize) return;
            PageSize = v;
            _suspendEvents = true;
            try { _cmbPageSize.SelectedItem = v.ToString(); }
            finally { _suspendEvents = false; }
            PageIndex = 0;
            RefreshState();
        }

        private void GoTo(int index)
        {
            int target = index;
            if (target < 0) target = 0;
            if (target > TotalPages - 1) target = TotalPages - 1;
            if (target == PageIndex) return;
            PageIndex = target;
            RefreshState();
            RaisePageChanged();
        }

        private void CmbPageSize_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_suspendEvents) return;
            int v;
            if (!int.TryParse(Convert.ToString(_cmbPageSize.SelectedItem), out v)) return;
            v = Normalize(v);
            if (v == PageSize) return;

            PageSize = v;
            PageIndex = 0;
            RefreshState();

            var h = PageSizeChanged;
            if (h != null)
            {
                try { h(v); } catch { }
            }
            RaisePageChanged();
        }

        private void NumJump_ValueChanged(object sender, EventArgs e)
        {
            if (_syncingJump) return;
            GoTo((int)_numJump.Value - 1);
        }

        private void RaisePageChanged()
        {
            var h = PageChanged;
            if (h != null)
            {
                try { h(); } catch { }
            }
        }

        private void RefreshState()
        {
            int totalPages = TotalPages;
            _lblPage.Text = string.Format("{0} / {1}", PageIndex + 1, totalPages);

            // 只显示总条数（不再显示「当前显示第 a - b 条」）
            _lblSummary.Text = string.Format("共 {0} 条", TotalCount);

            _btnFirst.Enabled = PageIndex > 0;
            _btnPrev.Enabled = PageIndex > 0;
            _btnNext.Enabled = PageIndex < totalPages - 1;
            _btnLast.Enabled = PageIndex < totalPages - 1;

            _syncingJump = true;
            try
            {
                _numJump.Maximum = Math.Max(1, totalPages);
                _numJump.Value = Math.Min(Math.Max(1, PageIndex + 1), _numJump.Maximum);
            }
            finally
            {
                _syncingJump = false;
            }
        }
    }
}
