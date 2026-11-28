using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using FileRouter.Common;

namespace FileRouter.UI.Widgets
{
    /// <summary>
    /// 需要由外部（例如数据库）完成排序时的回调：columnName 为列名，descending 表示是否降序。
    /// </summary>
    public delegate void GridSortRequested(string columnName, bool descending);

    /// <summary>
    /// 网格「点击表头排序」辅助类。
    ///
    /// 背景：WinForms DataGridView 自带的排序三角颜色很淡、尺寸又小，在浅色表头上几乎看不见。
    /// 这里的做法是：
    ///   1) 把所有列的 SortMode 设为 Programmatic，关掉系统自带的那个淡三角；
    ///   2) 改为在表头文字后面追加醒目的 ▲ / ▼，并把排序中的那一列标题高亮成主题色；
    ///   3) 比较规则：数值按数值大小、状态列「启用」排在「停用」之前、其余按不区分大小写的文本。
    ///
    /// 用法：
    ///   <c>GridSort.Attach(grid);</c>                         // 直接对当前行排序
    ///   <c>GridSort.Attach(grid, OnSortRequested);</c>        // 交给外部（数据库）排序
    /// 数据重新加载后，调用返回值的 <see cref="GridSorter.Apply"/> 可恢复当前排序状态。
    /// </summary>
    public static class GridSort
    {
        /// <summary>给网格挂上表头排序能力</summary>
        /// <param name="grid">目标网格</param>
        /// <param name="onSortRequested">非 null 时不再自行排序，而是回调给外部（如数据库分页查询）</param>
        public static GridSorter Attach(DataGridView grid, GridSortRequested onSortRequested = null)
        {
            return new GridSorter(grid, onSortRequested);
        }

        // ---------------- 排序比较 ----------------

        /// <summary>比较两个单元格值</summary>
        internal static int Compare(object a, object b)
        {
            if (ReferenceEquals(a, b)) return 0;

            bool ea = IsEmpty(a);
            bool eb = IsEmpty(b);
            if (ea && eb) return 0;
            if (ea) return -1;
            if (eb) return 1;

            string sa = a.ToString();
            string sb = b.ToString();

            // 状态列：启用 排在 停用 之前
            int ra = StatusRank(sa);
            int rb = StatusRank(sb);
            if (ra >= 0 && rb >= 0) return ra.CompareTo(rb);

            if (a is string && b is string)
            {
                decimal na, nb;
                if (TryNumber(sa, out na) && TryNumber(sb, out nb)) return na.CompareTo(nb);
                return string.Compare(sa, sb, StringComparison.CurrentCultureIgnoreCase);
            }

            // 同类型且可比较：交给类型自身的比较（int / long / DateTime 等都正确）
            var ca = a as IComparable;
            if (ca != null && a.GetType() == b.GetType())
            {
                try { return ca.CompareTo(b); }
                catch { /* 落到后面的兜底比较 */ }
            }

            // 类型不同（如 int 与 long）或字符串数字：按数值比较
            decimal da, db;
            if (TryNumber(a, out da) && TryNumber(b, out db)) return da.CompareTo(db);

            return string.Compare(sa, sb, StringComparison.CurrentCultureIgnoreCase);
        }

        /// <summary>按指定列重排当前显示的行（行对象连同样式与 Tag 一起移动）</summary>
        internal static void SortRows(DataGridView grid, int columnIndex, bool descending)
        {
            if (grid == null || grid.IsDisposed) return;
            if (columnIndex < 0 || columnIndex >= grid.Columns.Count) return;

            var rows = new List<DataGridViewRow>();
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (!row.IsNewRow) rows.Add(row);
            }
            if (rows.Count < 2) return;

            rows.Sort(delegate (DataGridViewRow x, DataGridViewRow y)
            {
                int c = Compare(x.Cells[columnIndex].Value, y.Cells[columnIndex].Value);
                return descending ? -c : c;
            });

            try
            {
                if (grid.IsCurrentCellInEditMode) grid.EndEdit();
            }
            catch { }

            grid.SuspendLayout();
            try
            {
                // 先摘除再按新顺序放回：DataGridViewRow 对象可以重复挂载，
                // 因此单元格样式、Tag、复选框状态都会原样保留。
                grid.Rows.Clear();
                grid.Rows.AddRange(rows.ToArray());
            }
            finally
            {
                grid.ResumeLayout();
            }
        }

        private static bool IsEmpty(object value)
        {
            if (value == null) return true;
            if (value == DBNull.Value) return true;
            string s = value as string;
            return s != null && s.Length == 0;
        }

        private static int StatusRank(string s)
        {
            if (s == "启用") return 0;
            if (s == "停用") return 1;
            return -1;
        }

        private static bool TryNumber(object o, out decimal value)
        {
            value = 0;
            if (o == null) return false;
            if (o is decimal) { value = (decimal)o; return true; }
            if (o is int) { value = (int)o; return true; }
            if (o is long) { value = (long)o; return true; }
            if (o is short) { value = (short)o; return true; }
            if (o is byte) { value = (byte)o; return true; }
            if (o is double) { value = (decimal)(double)o; return true; }
            if (o is float) { value = (decimal)(float)o; return true; }
            return TryNumber(o.ToString(), out value);
        }

        private static bool TryNumber(string s, out decimal value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(s)) return false;
            return decimal.TryParse(s.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out value);
        }
    }

    /// <summary>
    /// 单个网格的排序状态。由 <see cref="GridSort.Attach"/> 返回，
    /// 数据重新加载（Rows.Clear 后重新填充）之后调用 <see cref="Apply"/> 即可保持原有排序。
    /// </summary>
    public sealed class GridSorter
    {
        private readonly DataGridView _grid;
        private readonly Dictionary<string, string> _baseText = new Dictionary<string, string>();
        private readonly GridSortRequested _external;
        /// <summary>不参与排序的列（例如「当前运行状态」这种数据库里没有对应字段的列）</summary>
        private readonly HashSet<string> _ignored = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>当前排序列名（未排序时为 null）</summary>
        public string SortColumn { get; private set; }

        /// <summary>是否降序</summary>
        public bool Descending { get; private set; }

        /// <summary>是否已经点了过表头</summary>
        public bool HasSort { get { return !string.IsNullOrEmpty(SortColumn); } }

        internal GridSorter(DataGridView grid, GridSortRequested external)
        {
            if (grid == null) return;

            _grid = grid;
            _external = external;

            foreach (DataGridViewColumn col in grid.Columns)
            {
                // 关掉系统自带的淡色排序三角，改用下面自绘的表头文字标记
                col.SortMode = DataGridViewColumnSortMode.Programmatic;
                _baseText[col.Name] = col.HeaderText;
                col.HeaderCell.Style.ForeColor = UiTheme.TextPrimary;
                col.HeaderCell.Style.SelectionForeColor = UiTheme.TextPrimary;
            }

            grid.ColumnHeaderMouseClick += Grid_ColumnHeaderMouseClick;
        }

        /// <summary>
        /// 标记**不参与排序**的列（v2.6.3）。
        ///
        /// 用于「数据库里没有对应字段」的列（如任务列表的「当前运行状态」，是内存里的运行时状态）。
        /// 此前这些列点下去会亮起排序箭头、重新加载列表，但顺序其实没变 —— 与其假装排了序，
        /// 不如让它彻底不响应，用户不会误以为「这个列表能按运行状态排」。
        /// </summary>
        public GridSorter IgnoreColumns(params string[] columnNames)
        {
            if (columnNames != null)
            {
                foreach (string name in columnNames)
                {
                    if (!string.IsNullOrEmpty(name)) _ignored.Add(name);
                }
            }
            return this;
        }

        private void Grid_ColumnHeaderMouseClick(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (_grid == null || _grid.IsDisposed) return;
            if (e.ColumnIndex < 0 || e.ColumnIndex >= _grid.Columns.Count) return;

            DataGridViewColumn col = _grid.Columns[e.ColumnIndex];
            if (col == null) return;

            // 选择列（复选框）不参与排序：点击它的表头由 SelectColumn 处理为「全选 / 取消全选」
            if (col is DataGridViewCheckBoxColumn) return;
            if (col.Name == SelectColumn.Name) return;
            // 显式声明不排序的列：连箭头都不变，避免「点了没反应但是箭头亮了」的假象
            if (_ignored.Contains(col.Name)) return;

            if (col.Name == SortColumn) Descending = !Descending;   // 同一列再点一次：正序 <-> 倒序
            else { SortColumn = col.Name; Descending = false; }     // 换列：从正序开始

            RefreshHeaders();

            if (_external != null)
            {
                try { _external(SortColumn, Descending); }
                catch { }
                return;
            }

            Apply();
        }

        /// <summary>数据重新加载后恢复排序（外部排序模式下为空操作）</summary>
        public void Apply()
        {
            if (_grid == null || _grid.IsDisposed || !HasSort) return;
            if (_external != null) return;

            DataGridViewColumn col = _grid.Columns[SortColumn];
            if (col == null) return;

            GridSort.SortRows(_grid, col.Index, Descending);
        }

        /// <summary>刷新表头上的 ▲ / ▼ 与高亮</summary>
        private void RefreshHeaders()
        {
            if (_grid == null || _grid.IsDisposed) return;

            foreach (DataGridViewColumn col in _grid.Columns)
            {
                string text;
                if (!_baseText.TryGetValue(col.Name, out text)) text = col.HeaderText;

                bool active = HasSort && col.Name == SortColumn;
                col.HeaderText = active ? text + (Descending ? "  ▼" : "  ▲") : text;
                Color fore = active ? UiTheme.Primary : UiTheme.TextPrimary;
                col.HeaderCell.Style.ForeColor = fore;
                col.HeaderCell.Style.SelectionForeColor = fore;
            }
        }
    }
}
