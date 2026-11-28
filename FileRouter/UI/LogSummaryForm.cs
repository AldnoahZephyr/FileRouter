using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using FileRouter.Common;
using FileRouter.Data;
using FileRouter.Models;
using FileRouter.UI.Widgets;

namespace FileRouter.UI
{
    /// <summary>
    /// 「按任务汇总」窗（v2.7 / B2）。
    ///
    /// 数据来源：日志库按 TaskName 聚合（执行次数 / 处理文件数 / 失败次数 / 最近一次时间）。
    /// 条件完全沿用日志查询页当前的条件（业务日期区间、任务/规则名称、执行来源），
    /// 只是把「逐条日志」换成「每个任务一行」。
    /// </summary>
    public class LogSummaryForm : Form
    {
        private readonly RouteLogRepository.QueryCondition _condition;
        private readonly DataGridView _grid;
        private readonly Label _lblTotal;

        public LogSummaryForm(RouteLogRepository.QueryCondition condition)
        {
            _condition = condition ?? new RouteLogRepository.QueryCondition();

            UiTheme.ApplyForm(this, "按任务汇总", new Size(1000, 560), true);
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = false;

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(14, 12, 14, 12),
                BackColor = UiTheme.FormBack
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // 统计范围文案跟日志查询页的「业务日期 / 执行时间」切换走（v2.9.2）：
            // 按执行时间筛的时候，这里还写「业务日期 x ~ y」会让人以为统计口径变了。
            bool byExec = _condition.DateField == LogDateField.ExecTime;
            string rangeFrom = byExec
                ? (_condition.ExecTimeFrom.HasValue ? _condition.ExecTimeFrom.Value.ToString("yyyy-MM-dd HH:mm:ss") : "不限")
                : (_condition.BusinessDateFrom.HasValue ? _condition.BusinessDateFrom.Value.ToString("yyyy-MM-dd") : "不限");
            string rangeTo = byExec
                ? (_condition.ExecTimeTo.HasValue ? _condition.ExecTimeTo.Value.ToString("yyyy-MM-dd HH:mm:ss") : "不限")
                : (_condition.BusinessDateTo.HasValue ? _condition.BusinessDateTo.Value.ToString("yyyy-MM-dd") : "不限");

            var hint = new Label
            {
                Text = string.Format("统计范围（按{0}）：{1} ~ {2}。执行次数 = 日志条数（一条日志 = 一次规则执行）；" +
                                     "处理文件数 / 失败次数来自每次执行的计数。",
                    EnumText.LogDateFieldText(_condition.DateField), rangeFrom, rangeTo),
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.TextSecondary,
                AutoSize = true,
                Margin = new Padding(2, 2, 2, 8)
            };
            root.Controls.Add(hint, 0, 0);

            _grid = new DataGridView { Dock = DockStyle.Fill, AutoGenerateColumns = false, AllowUserToAddRows = false };
            UiTheme.StyleGrid(_grid);
            UiTheme.AttachGridMenu(_grid);
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colTask", HeaderText = "任务名称", FillWeight = 34 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colExec", HeaderText = "执行次数", FillWeight = 14 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colFile", HeaderText = "处理文件数", FillWeight = 16 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colFail", HeaderText = "失败次数", FillWeight = 14 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colLast", HeaderText = "最近一次时间", FillWeight = 24 });

            var host = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.PanelBack };
            host.Controls.Add(_grid);
            root.Controls.Add(host, 0, 1);

            var footer = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                AutoSize = true,
                Padding = new Padding(0, 8, 0, 0)
            };
            var btnRefresh = UiTheme.CreateButton("刷新", false, 90);
            btnRefresh.Click += delegate { LoadData(); };
            var btnClose = UiTheme.CreateButton("关闭", true, 90);
            btnClose.Click += delegate { Close(); };

            _lblTotal = new Label
            {
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.TextSecondary,
                AutoSize = true,
                Margin = new Padding(14, 10, 0, 0),
                Text = string.Empty
            };

            footer.Controls.Add(btnRefresh);
            footer.Controls.Add(btnClose);
            footer.Controls.Add(_lblTotal);
            root.Controls.Add(footer, 0, 2);

            Controls.Add(root);
            Load += delegate { LoadData(); };
        }

        private void LoadData()
        {
            try
            {
                // 汇总不受分页影响：把分页参数清零（仓储本来也不用，这里显式表达意图）
                _condition.PageSize = 0;
                _condition.Offset = 0;

                List<TaskLogSummary> list = AppServices.LogRepository.GetTaskSummary(_condition);

                _grid.Rows.Clear();
                long totalExec = 0, totalFiles = 0, totalFail = 0;
                foreach (TaskLogSummary s in list)
                {
                    string taskName = string.IsNullOrWhiteSpace(s.TaskName) ? "-" : s.TaskName;
                    int idx = _grid.Rows.Add(taskName, s.ExecCount, s.FileCount, s.FailCount, s.LastExecTimeText);
                    _grid.Rows[idx].Tag = s;
                    if (s.FailCount > 0)
                    {
                        UiTheme.StyleGridCell(_grid.Rows[idx], "colFail", UiTheme.Danger, true);
                    }
                    totalExec += s.ExecCount;
                    totalFiles += s.FileCount;
                    totalFail += s.FailCount;
                }

                var sb = new StringBuilder();
                sb.AppendFormat("共 {0} 个任务：执行 {1} 次，处理文件 {2} 个，失败 {3} 次", list.Count, totalExec, totalFiles, totalFail);
                _lblTotal.Text = sb.ToString();
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "查询汇总失败：" + ex.Message);
            }
        }
    }
}
