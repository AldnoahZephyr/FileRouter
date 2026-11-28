using System;
using System.Collections.Generic;
using System.Windows.Forms;
using FileRouter.Common;

namespace FileRouter.UI.Widgets
{
    /// <summary>
    /// 列表选择列助手：为 DataGridView 增加一列复选框，并支持「点击表头全选 / 取消全选当前页」。
    /// 表头点击的语义固定为**全选 ↔ 取消全选**两个状态，不做「反选」：
    /// 有任意一行未勾选就全选，已经全勾选就全部取消。
    ///
    /// 用法：
    ///   1) <c>grid.Columns.Add(SelectColumn.Create());</c>
    ///   2) 其它列添加完成后调用 <c>SelectColumn.Prepare(grid);</c>
    ///      （内部会把网格设为非只读、仅选择列可编辑，并挂上表头与提交事件）
    ///   3) 通过 <c>SelectColumn.CheckedTags&lt;RouteRule&gt;(grid)</c> 取勾选行携带的业务对象
    /// </summary>
    public static class SelectColumn
    {
        /// <summary>选择列列名（GridSort 会自动跳过该列，不参与排序）</summary>
        public const string Name = "colSelect";

        /// <summary>
        /// 选择列的固定宽度。
        /// 刻意**不参与 Fill 分配**：复选框只需要一个很窄的格子，让它跟着窗口伸缩既浪费横向空间，
        /// 又会让「勾选框在列内的水平位置」随窗口宽度/其它列权重漂移
        /// （v2.0 加「备注」列后就踩过一次：选择列被挤窄，自动化按旧坐标点不中复选框）。
        /// </summary>
        public const int ColumnWidth = 64;

        /// <summary>复选框在列内的水平中心（列宽的一半）</summary>
        public const int CheckCenterX = ColumnWidth / 2;

        private static readonly HashSet<DataGridView> _prepared = new HashSet<DataGridView>();

        /// <summary>
        /// 「某一行允许被勾选吗」的过滤钩子（v2.6.3）。
        /// 用于「有任意一行不能勾选」的场景（例如选择规则弹窗里，已停用的规则只允许取消勾选、不允许重新勾上），
        /// 让**表头全选**与工具栏全选遵循同一套语义。
        /// </summary>
        private static readonly Dictionary<DataGridView, Predicate<DataGridViewRow>> _checkableFilters =
            new Dictionary<DataGridView, Predicate<DataGridViewRow>>();

        /// <summary>
        /// 注册「该行是否允许勾选」的判定。只在 **value = true** 时生效（取消勾选永远允许，
        /// 否则已勾上的停用行就再也去不掉了）。
        /// </summary>
        public static void SetCheckableFilter(DataGridView grid, Predicate<DataGridViewRow> filter)
        {
            if (grid == null) return;
            if (filter == null) _checkableFilters.Remove(grid);
            else _checkableFilters[grid] = filter;
        }

        private static bool CanCheck(DataGridView grid, DataGridViewRow row)
        {
            Predicate<DataGridViewRow> filter;
            if (!_checkableFilters.TryGetValue(grid, out filter) || filter == null) return true;
            try { return filter(row); }
            catch { return true; }      // 判定本身出错时宁松勿紧，不能让「全选」整体失效
        }

        /// <summary>创建选择列（固定宽度，复选框在列内水平居中）</summary>
        public static DataGridViewCheckBoxColumn Create(int width = ColumnWidth)
        {
            var col = new DataGridViewCheckBoxColumn
            {
                Name = Name,
                HeaderText = "选择",
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
                Width = width,
                ReadOnly = false,
                SortMode = DataGridViewColumnSortMode.NotSortable,
                ThreeState = false,
                FlatStyle = FlatStyle.Standard
            };
            col.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            col.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            col.HeaderCell.ToolTipText = "点击表头：全选 / 取消全选当前页";
            return col;
        }

        /// <summary>完成选择列的挂载：仅选择列可编辑，其余列只读，并挂上表头与提交事件</summary>
        public static void Prepare(DataGridView grid)
        {
            if (grid == null) return;

            grid.ReadOnly = false;
            grid.EditMode = DataGridViewEditMode.EditOnEnter;
            foreach (DataGridViewColumn col in grid.Columns)
            {
                col.ReadOnly = col.Name != Name;

                // 整表是 Fill 模式，这里再钉一次选择列的固定宽度，
                // 避免「整表 AutoSizeColumnsMode 变化时把选择列也拉成 Fill」。
                if (col.Name == Name && col.AutoSizeMode != DataGridViewAutoSizeColumnMode.None)
                {
                    col.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
                    col.Width = ColumnWidth;
                }
            }

            if (_prepared.Contains(grid)) return;
            _prepared.Add(grid);

            grid.ColumnHeaderMouseClick += Grid_ColumnHeaderMouseClick;
            grid.CurrentCellDirtyStateChanged += Grid_CurrentCellDirtyStateChanged;
            grid.CellContentClick += Grid_CellContentClick;

            // v2.6.3：`_prepared` 是静态集合，原来只 Add 从不 Remove ——
            // 本程序 7×24 常驻，反复开关【任务设置】【规则设置】【选择规则】页时，
            // 每张表（连同行 Tag 里的 MonitorTask / RouteRule）都会被永久 root，内存持续上涨。
            grid.Disposed += delegate
            {
                _prepared.Remove(grid);
                _checkableFilters.Remove(grid);
            };
        }

        private static void Grid_ColumnHeaderMouseClick(object sender, DataGridViewCellMouseEventArgs e)
        {
            var grid = sender as DataGridView;
            if (grid == null || e.ColumnIndex < 0 || e.ColumnIndex >= grid.Columns.Count) return;
            if (grid.Columns[e.ColumnIndex].Name != Name) return;

            // 表头点击只有两种结果 —— **全选 / 取消全选**（不是「反选」）：
            //   · 只要还有未勾选的行 -> 全部勾选（全选）
            //   · 已经全部勾选       -> 全部取消（取消全选）
            //
            // 动手前先结束当前单元格的编辑：网格用的是 EditOnEnter，用户刚点过的那个
            // 复选框单元格可能仍处于编辑态，此时批量赋值后一旦提交，会把该行的**旧值**
            // 写回去，表现为「点了表头只勾上一部分」，看起来就像在反选。
            try { if (grid.IsCurrentCellInEditMode) grid.EndEdit(); } catch { }

            // v2.6.3：判断「是否已全选」时只统计**允许勾选**的行。
            // 原实现用 CheckedCount >= RowCount 判定，一旦有不能被勾选的行（停用规则），
            // 这个条件永远不成立 → 表头永远只会「全选」，再也取消不掉。
            int total = 0;
            int checkedCount = 0;
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row.IsNewRow) continue;
                if (!CanCheck(grid, row)) continue;
                total++;
                if (IsChecked(row)) checkedCount++;
            }
            if (total == 0) return;

            SetAllChecked(grid, checkedCount < total);
        }

        private static void Grid_CurrentCellDirtyStateChanged(object sender, EventArgs e)
        {
            var grid = sender as DataGridView;
            if (grid == null || !grid.IsCurrentCellDirty) return;
            if (grid.CurrentCell is DataGridViewCheckBoxCell)
            {
                grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            }
        }

        /// <summary>点击复选框所在单元格时立即切换并提交，避免需要“点两下”</summary>
        private static void Grid_CellContentClick(object sender, DataGridViewCellEventArgs e)
        {
            var grid = sender as DataGridView;
            if (grid == null || e.RowIndex < 0 || e.ColumnIndex < 0) return;
            if (grid.Columns[e.ColumnIndex].Name != Name) return;
            grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        }

        /// <summary>数据行数（不含“新增行”）</summary>
        public static int RowCount(DataGridView grid)
        {
            int n = 0;
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (!row.IsNewRow) n++;
            }
            return n;
        }

        /// <summary>是否勾选</summary>
        public static bool IsChecked(DataGridViewRow row)
        {
            if (row == null) return false;
            object v = row.Cells[Name].Value;
            if (v == null || v == DBNull.Value) return false;
            if (v is bool) return (bool)v;
            return Convert.ToBoolean(v);
        }

        /// <summary>设置某一行的勾选状态</summary>
        public static void SetChecked(DataGridViewRow row, bool value)
        {
            if (row == null) return;
            row.Cells[Name].Value = value;
        }

        /// <summary>已勾选行数</summary>
        public static int CheckedCount(DataGridView grid)
        {
            int n = 0;
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row.IsNewRow) continue;
                if (IsChecked(row)) n++;
            }
            return n;
        }

        /// <summary>
        /// 全选 / 取消全选。
        /// value = true 时跳过 <see cref="SetCheckableFilter"/> 判定为「不允许勾选」的行；
        /// value = false 时一律清掉（取消勾选永远允许）。
        /// </summary>
        public static void SetAllChecked(DataGridView grid, bool value)
        {
            grid.SuspendLayout();
            try
            {
                foreach (DataGridViewRow row in grid.Rows)
                {
                    if (row.IsNewRow) continue;
                    if (value && !CanCheck(grid, row)) continue;
                    row.Cells[Name].Value = value;
                }
            }
            finally
            {
                grid.ResumeLayout();
            }
            grid.Invalidate();
        }

        /// <summary>取所有勾选行携带的业务对象</summary>
        public static List<T> CheckedTags<T>(DataGridView grid) where T : class
        {
            var list = new List<T>();
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row.IsNewRow) continue;
                if (!IsChecked(row)) continue;
                var tag = row.Tag as T;
                if (tag != null) list.Add(tag);
            }
            return list;
        }

        /// <summary>取所有勾选行</summary>
        public static List<DataGridViewRow> CheckedRows(DataGridView grid)
        {
            var list = new List<DataGridViewRow>();
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row.IsNewRow) continue;
                if (IsChecked(row)) list.Add(row);
            }
            return list;
        }
    }
}
