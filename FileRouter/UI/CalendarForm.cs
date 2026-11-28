using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using FileRouter.Common;
using FileRouter.Data;
using FileRouter.UI.Widgets;

namespace FileRouter.UI
{
    /// <summary>
    /// 日历设置页（v2.9，从【参数设置】拆出来的独立菜单页）。
    ///
    /// 布局是「左侧日历清单 + 右侧该日历的设置」：
    ///   · 左边固定两套 —— 交易所 / 银行间。**没有「新增日历」**：以后要加第三套，
    ///     在 <see cref="CalendarKind"/> 加枚举值、在 <c>EnumText.CalendarKindOptions</c> 加一项，
    ///     这里会自动多出一行，右侧编辑逻辑不用改。
    ///   · 右侧是该日历的年度设置：年份 + 月份、批量按钮、逐日「工作日」勾选、按年保存。
    ///
    /// 两套日历的差异（主要在「调休上班的周末」）用三种方式暴露出来：
    ///   左侧条目标出「与另一套差 N 天」、右侧顶部横幅、以及网格里差异行的浅琥珀底 + 说明列文字。
    ///
    /// 每次切换日历/年份**只切视图**，改动留在内存里，点【保存日历】才按「日历 + 年份」落库；
    /// 切换前若当前视图有未保存改动会先问一句（与旧的参数设置页行为一致）。
    ///
    /// v2.9.1 三处调整：
    ///   ① 修「勾选框点了没反应」——<c>UiTheme.StyleGrid()</c> 是给只读展示表格用的，
    ///      它会把 <c>ReadOnly</c> 设成 true、<c>SelectionMode</c> 设成 FullRowSelect，
    ///      而且 DataGridView 级的 ReadOnly=true 会**压过**列级 ReadOnly=false，
    ///      必须在 StyleGrid 之后再改回来；
    ///   ② 去掉【整月设为工作日 / 整月设为节假日】——现实中不存在整月上班或整月放假；
    ///   ③ 新增【从另一套同步】——按当前范围（整月 / 全年）把另一套的设置抄过来，
    ///      调休那几天再手工改，比两套各点一遍 365 天省事（口径见 <see cref="CalendarSync"/>）。
    /// </summary>
    public class CalendarForm : HostedPageForm
    {
        private readonly Dictionary<CalendarKind, Panel> _itemPanels = new Dictionary<CalendarKind, Panel>();
        private readonly Dictionary<CalendarKind, Label> _itemNames = new Dictionary<CalendarKind, Label>();
        private readonly Dictionary<CalendarKind, Label> _itemSubs = new Dictionary<CalendarKind, Label>();
        private readonly Dictionary<CalendarKind, Label> _itemDirtyDots = new Dictionary<CalendarKind, Label>();
        /// <summary>选中态左侧的 3px 主色竖条</summary>
        private readonly Dictionary<CalendarKind, Panel> _itemBars = new Dictionary<CalendarKind, Panel>();

        private CalendarKind _kind = CalendarKind.Exchange;

        private Label _lblTitle;
        private Label _lblSubTitle;
        private TableLayoutPanel _diffBar;
        private Label _lblDiff;
        private Button _btnOnlyDiff;

        private NumericUpDown _numYear;
        private readonly List<Button> _monthButtons = new List<Button>();
        private readonly int[] _monthValues = new int[13];     // [0] = 0 表示全年
        private DataGridView _grid;
        private Label _lblSummary;
        private Label _lblDirty;
        /// <summary>【从另一套同步】按钮：文字随「另一套是谁 + 当前范围」变化</summary>
        private Button _btnSync;

        /// <summary>内存数据：key = (year &lt;&lt; 8) | (int)CalendarKind → (yyyy-MM-dd → 是否工作日)</summary>
        private readonly Dictionary<long, Dictionary<string, bool>> _maps =
            new Dictionary<long, Dictionary<string, bool>>();
        /// <summary>
        /// 从库里读出来那一刻的**快照**（key 同上）。
        ///
        /// v2.9.1 起「有没有未保存的修改」不再靠「改过哪些天」的集合去记，而是拿当前值和快照逐天比：
        /// 勾错一次再勾回来、同步覆盖到跟原来一样 —— 这些都不该继续显示「有 N 处未保存」。
        /// </summary>
        private readonly Dictionary<long, Dictionary<string, bool>> _saved =
            new Dictionary<long, Dictionary<string, bool>>();

        private bool _loading;
        /// <summary>「仅看差异」开关（v2.9）：只显示两套日历不一致的行</summary>
        private bool _onlyDiff;

        public CalendarForm()
        {
            UiTheme.ApplyForm(this, "日历设置", new Size(1000, 720), true);
            StartPosition = FormStartPosition.CenterScreen;

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Padding = new Padding(10),
                BackColor = UiTheme.FormBack
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200F));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            root.Controls.Add(BuildLeftPane(), 0, 0);
            root.Controls.Add(BuildRightPane(), 1, 0);
            Controls.Add(root);

            Load += delegate
            {
                // 打开页面时兜一次「当年两套日历是否存在」，正常情况下启动阶段已经建好了
                try { AppServices.Workday.EnsureYear(DateTime.Today.Year); }
                catch { }

                SelectKind(CalendarKind.Exchange, false);
            };
        }

        #region 左侧日历清单

        private Control BuildLeftPane()
        {
            var host = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.FormBack,
                Padding = new Padding(0, 0, 10, 0)
            };

            var box = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.FormBack };
            host.Controls.Add(box);

            var titleRow = new Label
            {
                Text = "交易日历",
                Dock = DockStyle.Top,
                Height = 24,
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.TextSecondary,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(4, 0, 0, 0)
            };
            box.Controls.Add(titleRow);

            // 倒序添加：Dock=Top 后加的先显示在上方，所以要反着加两个条目
            var list = new Panel { Dock = DockStyle.Top, Height = 116 };
            box.Controls.Add(list);

            for (int i = EnumText.CalendarKindOptions.Length - 1; i >= 0; i--)
            {
                CalendarKind kind = EnumText.CalendarKindOptions[i];
                list.Controls.Add(BuildCalendarItem(kind));
            }

            var hint = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 62,
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.TextDisabled,
                TextAlign = ContentAlignment.TopLeft,
                Padding = new Padding(4, 8, 0, 0),
                Text = "两套日历互不影响：\r\n任务里选哪套，就按哪套判断工作日。"
            };
            box.Controls.Add(hint);

            return host;
        }

        private Control BuildCalendarItem(CalendarKind kind)
        {
            var panel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 54,
                Margin = new Padding(0),
                Padding = new Padding(12, 6, 6, 6),
                BackColor = UiTheme.FormBack,
                Cursor = Cursors.Hand,
                Tag = kind
            };

            // 选中竖条：贴在最左侧、上下留 8px，选中时显示（比整块反色更轻）
            var bar = new Panel
            {
                Width = 3,
                Dock = DockStyle.Left,
                BackColor = UiTheme.Primary,
                Visible = false
            };
            panel.Controls.Add(bar);

            var name = new Label
            {
                Text = EnumText.CalendarKindFullText(kind),
                AutoSize = false,
                Dock = DockStyle.Top,
                Height = 20,
                Font = UiTheme.FontNormal,
                ForeColor = UiTheme.TextPrimary,
                TextAlign = ContentAlignment.MiddleLeft
            };

            var sub = new Label
            {
                Text = string.Empty,
                AutoSize = false,
                Dock = DockStyle.Top,
                Height = 18,
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.TextSecondary,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(0, 0, 0, 0)
            };

            // 未保存小圆点（右上角）——只在有改动时显示
            var dot = new Label
            {
                Text = "●",
                AutoSize = false,
                Size = new Size(12, 12),
                Location = new Point(162, 8),
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.Warning,
                Visible = false
            };

            panel.Controls.Add(sub);
            panel.Controls.Add(name);
            panel.Controls.Add(dot);

            EventHandler onClick = delegate { SelectKind(kind, true); };
            panel.Click += onClick;
            name.Click += onClick;
            sub.Click += onClick;

            _itemPanels[kind] = panel;
            _itemNames[kind] = name;
            _itemSubs[kind] = sub;
            _itemDirtyDots[kind] = dot;
            _itemBars[kind] = bar;
            return panel;
        }

        /// <summary>切换左侧选中的日历（有未保存改动时先确认）</summary>
        private void SelectKind(CalendarKind kind, bool confirm)
        {
            if (kind != _kind && confirm && HasDirty(_kind))
            {
                if (!Dialogs.ConfirmYesNo(this,
                    string.Format("「{0}」还有未保存的修改，切换后这些修改会丢。确定切换吗？",
                        EnumText.CalendarKindFullText(_kind)),
                    "有未保存的修改"))
                {
                    return;
                }
                DropDirty(_kind);
            }

            _kind = kind;
            ApplyItemSelection();
            RenderCalendar();
        }

        private void ApplyItemSelection()
        {
            foreach (CalendarKind kind in EnumText.CalendarKindOptions)
            {
                bool selected = kind == _kind;
                Panel panel = _itemPanels[kind];
                panel.BackColor = selected ? UiTheme.PanelBack : UiTheme.FormBack;
                _itemBars[kind].Visible = selected;

                Label name = _itemNames[kind];
                name.Font = selected ? UiTheme.FontBold : UiTheme.FontNormal;
                name.ForeColor = selected ? UiTheme.PrimaryDark : UiTheme.TextPrimary;
            }
        }

        private void UpdateItemSummaries()
        {
            int year = (int)_numYear.Value;
            DateTime from, to;
            CalendarSync.ScopeRange(year, 0, out from, out to);

            foreach (CalendarKind kind in EnumText.CalendarKindOptions)
            {
                var map = GetMap(year, kind);

                // 一律走 Lookup（缺这天时按周末口径兜底），与本页横幅/差异计数、网格完全同一个口径。
                // 不能直接数 map 里 true 的条数：万一某年少了几个日期键（老库只存过零星几天），
                // 数出来会比实际少，而差异天数却是 0 —— 同一个页面上两处数字对不上。
                int workdays = 0;
                for (DateTime d = from; d <= to; d = d.AddDays(1))
                {
                    if (CalendarSync.Lookup(map, d)) workdays++;
                }

                _itemSubs[kind].Text = string.Format("{0} · 工作日 {1} 天", year, workdays);
                _itemDirtyDots[kind].Visible = HasDirty(kind);
            }
        }

        #endregion

        #region 右侧设置区

        private Control BuildRightPane()
        {
            var card = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.PanelBack,
                Padding = new Padding(14, 12, 14, 10)
            };

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 6
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // 标题
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // 差异横幅
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // 年份 + 月份
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // 批量按钮
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F)); // 网格
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // 底部

            // ---- 标题 ----
            var head = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 2,
                Margin = new Padding(0, 0, 0, 6)
            };
            _lblTitle = new Label
            {
                Text = string.Empty,
                AutoSize = true,
                Font = UiTheme.FontSubTitle,
                ForeColor = UiTheme.TextPrimary
            };
            _lblSubTitle = new Label
            {
                Text = string.Empty,
                AutoSize = true,
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.TextSecondary,
                Margin = new Padding(0, 2, 0, 0)
            };
            head.Controls.Add(_lblTitle, 0, 0);
            head.Controls.Add(_lblSubTitle, 0, 1);
            layout.Controls.Add(head, 0, 0);

            // ---- 差异横幅：左文字 + 右按钮（用 TableLayoutPanel 排，避免 Dock 顺序打架）----
            _diffBar = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 30,
                BackColor = UiTheme.WarningLight,
                Padding = new Padding(10, 3, 6, 3),
                Margin = new Padding(0, 0, 0, 8),
                ColumnCount = 2,
                RowCount = 1,
                Visible = false
            };
            _diffBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            _diffBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _lblDiff = new Label
            {
                Text = string.Empty,
                Dock = DockStyle.Fill,
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.Warning,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoSize = false,
                Margin = new Padding(0)
            };
            _btnOnlyDiff = UiTheme.CreateButton("仅看差异", false, 88);
            _btnOnlyDiff.Height = 24;
            _btnOnlyDiff.Margin = new Padding(6, 0, 0, 0);
            _btnOnlyDiff.Click += delegate { ToggleOnlyDiff(); };

            _diffBar.Controls.Add(_lblDiff, 0, 0);
            _diffBar.Controls.Add(_btnOnlyDiff, 1, 0);
            layout.Controls.Add(_diffBar, 0, 1);

            // ---- 年份 + 月份 ----
            var yearRow = new FieldRow { Dock = DockStyle.Top, Height = FieldRow.DefaultRowHeight };
            _numYear = UiTheme.CreateNumeric(2000, 2100, DateTime.Today.Year, 84);
            _numYear.ValueChanged += delegate
            {
                if (_loading) return;
                RenderCalendar();
            };
            yearRow.Label("年份：").Field(_numYear, 12);

            BuildMonthButtons(yearRow);
            layout.Controls.Add(yearRow, 0, 2);

            // ---- 操作按钮 ----
            // v2.9.1：去掉【整月设为工作日 / 整月设为节假日】——现实中不存在整月上班或整月放假，
            // 留着只会误点；换成【从另一套同步】（按 整月 / 全年 抄另一套的设置）。
            var toolRow = new FieldRow { Dock = DockStyle.Top, Height = FieldRow.DefaultRowHeight };
            var btnDefault = UiTheme.CreateButton("恢复默认（周末休息）", false, 170);
            btnDefault.Click += delegate { BatchRestoreDefault(); };
            _btnSync = UiTheme.CreateButton("从另一套同步", false, 200);
            _btnSync.Click += delegate { SyncFromOther(); };
            var btnRefresh = UiTheme.CreateButton("刷新", false, 80);
            btnRefresh.Click += delegate { ReloadCurrent(); };

            toolRow.Button(btnDefault).Button(_btnSync)
                    .Spacer().Button(btnRefresh, 0);
            layout.Controls.Add(toolRow, 0, 3);

            // ---- 网格 ----
            var gridHost = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.PanelBack,
                Padding = new Padding(0, 6, 0, 0)
            };
            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoGenerateColumns = false,
                AllowUserToAddRows = false
            };
            UiTheme.StyleGrid(_grid);

            // ⚠⚠ 顺序不能反（v2.9.1 修的 bug 就出在这里）：
            // StyleGrid 是为「只读展示表格」做的统一皮肤，它把 ReadOnly 设成 true、
            // SelectionMode 设成 FullRowSelect。而 **DataGridView.ReadOnly = true 会压过
            // 列级 / 单元格级 ReadOnly = false**（有效只读 = 三者相与），于是
            // 「工作日」列怎么设都点不动、勾选框一片灰色 —— 表现就是「点了没反应」。
            // 所以在 StyleGrid **之后**再按本页需要改回来，列级只读在下面逐列设。
            _grid.ReadOnly = false;
            _grid.SelectionMode = DataGridViewSelectionMode.CellSelect;
            _grid.MultiSelect = false;
            // EditOnEnter：点一下单元格就进入编辑态，配合下面的 CommitEdit 实现「单击即勾上」
            _grid.EditMode = DataGridViewEditMode.EditOnEnter;

            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "colDate",
                HeaderText = "日期",
                FillWeight = 26,
                ReadOnly = true
            });
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "colWeek",
                HeaderText = "星期",
                FillWeight = 12,
                ReadOnly = true
            });
            _grid.Columns.Add(new DataGridViewCheckBoxColumn
            {
                Name = "colWork",
                HeaderText = "工作日",
                FillWeight = 12,
                ReadOnly = false,
                DefaultCellStyle = new DataGridViewCellStyle
                {
                    Alignment = DataGridViewContentAlignment.MiddleCenter,
                    NullValue = false
                }
            });
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "colDesc",
                HeaderText = "说明",
                FillWeight = 50,
                ReadOnly = true
            });

            _grid.CurrentCellDirtyStateChanged += delegate
            {
                if (_grid.IsCurrentCellDirty)
                {
                    _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
                }
            };
            _grid.CellValueChanged += delegate(object s, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex < 0 || e.ColumnIndex != 2) return;
                OnCellEdited(e.RowIndex);
            };

            gridHost.Controls.Add(_grid);
            layout.Controls.Add(gridHost, 0, 4);

            // ---- 底部 ----
            var footer = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 3,
                RowCount = 1,
                Margin = new Padding(0, 8, 0, 0)
            };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            var btnSave = UiTheme.CreateButton("保存日历", true, 110);
            btnSave.Click += delegate { SaveCurrent(); };
            btnSave.Margin = new Padding(0, 0, 12, 0);

            _lblDirty = new Label
            {
                Text = string.Empty,
                AutoSize = true,
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.Warning,
                Margin = new Padding(0, 8, 12, 0)
            };
            _lblSummary = new Label
            {
                Text = string.Empty,
                AutoSize = true,
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.TextSecondary,
                Margin = new Padding(0, 8, 0, 0)
            };

            footer.Controls.Add(btnSave, 0, 0);
            footer.Controls.Add(_lblDirty, 1, 0);
            footer.Controls.Add(_lblSummary, 2, 0);
            layout.Controls.Add(footer, 0, 5);

            card.Controls.Add(layout);
            return card;
        }

        private void BuildMonthButtons(FieldRow row)
        {
            row.Label("月份：");
            for (int i = 0; i <= 12; i++)
            {
                int month = i;
                _monthValues[i] = month;
                var btn = UiTheme.CreateButton(month == 0 ? "全年" : month.ToString(), false, 36);
                btn.Height = 26;
                btn.Margin = new Padding(0, 0, 2, 0);
                btn.Click += delegate
                {
                    if (_loading) return;
                    _monthValue = month;
                    ApplyMonthButtonState();
                    RenderCalendar();
                };
                _monthButtons.Add(btn);
                row.Button(btn, 0);
            }
        }

        private int _monthValue;

        private void ApplyMonthButtonState()
        {
            for (int i = 0; i < _monthButtons.Count; i++)
            {
                UiTheme.ApplyButtonState(_monthButtons[i], _monthValues[i] == _monthValue);
            }
        }

        /// <summary>当前视图的范围（month = 0 表示全年），含端点</summary>
        private void ScopeRange(int year, out DateTime from, out DateTime to)
        {
            CalendarSync.ScopeRange(year, _monthValue, out from, out to);
        }

        private string ScopeText()
        {
            return _monthValue == 0 ? "全年" : (_monthValue + " 月");
        }

        /// <summary>同步按钮的文字随「另一套是谁 + 当前范围」变，避免用户猜范围</summary>
        private void UpdateSyncButtonText()
        {
            if (_btnSync == null) return;
            _btnSync.Text = string.Format("从{0}同步（{1}）",
                EnumText.CalendarKindText(OtherKind(_kind)), ScopeText());
        }

        #endregion

        #region 数据读写

        private static long MapKey(int year, CalendarKind kind)
        {
            return ((long)year << 8) | (uint)(int)kind;
        }

        /// <summary>取某年某套日历的内存数据（未命中则从库里读一次并缓存）</summary>
        private Dictionary<string, bool> GetMap(int year, CalendarKind kind)
        {
            long key = MapKey(year, kind);
            Dictionary<string, bool> map;
            if (_maps.TryGetValue(key, out map)) return map;

            map = AppServices.CalendarRepository.GetYear(year, kind);
            if (map.Count == 0)
            {
                // 理论上启动时已经初始化过；这里再兜一层，避免界面出现「一年全是空白」
                map = CalendarRepository.BuildDefaultYear(year);
            }
            else
            {
                // 补齐缺失的日期（老库升级后某些年份可能只存了被改过的那几天）
                DateTime d = new DateTime(year, 1, 1);
                while (d.Year == year)
                {
                    string k = d.ToString("yyyy-MM-dd");
                    if (!map.ContainsKey(k)) map[k] = IsWeekday(d);
                    d = d.AddDays(1);
                }
            }
            _maps[key] = map;
            // 快照必须是**副本**：map 之后会被界面改动，快照要保持「库里原来是什么」
            _saved[key] = new Dictionary<string, bool>(map, StringComparer.OrdinalIgnoreCase);
            return map;
        }

        /// <summary>默认口径：周一~周五上班、周六周日休息（口径只在 CalendarSync 里定义一份）</summary>
        private static bool IsWeekday(DateTime d)
        {
            return CalendarSync.IsWeekday(d);
        }

        /// <summary>取某年某套日历的「库里原样」快照（顺带保证它已加载）</summary>
        private Dictionary<string, bool> GetSaved(int year, CalendarKind kind)
        {
            long key = MapKey(year, kind);
            Dictionary<string, bool> snap;
            if (_saved.TryGetValue(key, out snap)) return snap;
            GetMap(year, kind);
            _saved.TryGetValue(key, out snap);
            return snap;
        }

        /// <summary>某年某套日历里「和库里不一样」的天数</summary>
        private int DirtyCount(int year, CalendarKind kind)
        {
            var map = GetMap(year, kind);
            var saved = GetSaved(year, kind);
            if (saved == null) return 0;

            DateTime from, to;
            CalendarSync.ScopeRange(year, 0, out from, out to);
            int n = 0;
            for (DateTime d = from; d <= to; d = d.AddDays(1))
            {
                if (CalendarSync.Lookup(map, d) != CalendarSync.Lookup(saved, d)) n++;
            }
            return n;
        }

        private bool HasDirty(CalendarKind kind)
        {
            foreach (var kv in _maps)
            {
                if ((CalendarKind)(int)(kv.Key & 0xFF) != kind) continue;
                int year = (int)(kv.Key >> 8);
                if (DirtyCount(year, kind) > 0) return true;
            }
            return false;
        }

        private void DropDirty(CalendarKind kind)
        {
            // 内存数据回滚：清掉缓存（连同快照），下次渲染重新从库里读
            var dead = new List<long>();
            foreach (var kv in _maps) if ((CalendarKind)(int)(kv.Key & 0xFF) == kind) dead.Add(kv.Key);
            foreach (long k in dead)
            {
                _maps.Remove(k);
                _saved.Remove(k);
            }

            UpdateItemSummaries();
        }

        private void ReloadCurrent()
        {
            int year = (int)_numYear.Value;
            long key = MapKey(year, _kind);
            _maps.Remove(key);
            _saved.Remove(key);
            RenderCalendar();
        }

        #endregion

        #region 渲染

        private void RenderCalendar()
        {
            if (_grid == null || _numYear == null) return;

            int year = (int)_numYear.Value;
            CalendarKind other = OtherKind(_kind);

            var map = GetMap(year, _kind);
            var otherMap = GetMap(year, other);

            _lblTitle.Text = EnumText.CalendarKindFullText(_kind);
            _lblSubTitle.Text = EnumText.CalendarKindRemark(_kind);

            ApplyMonthButtonState();
            UpdateSyncButtonText();

            _loading = true;
            _grid.SuspendLayout();
            try
            {
                _grid.Rows.Clear();

                DateTime cursor, end;
                ScopeRange(year, out cursor, out end);

                while (cursor <= end)
                {
                    bool isWork = Lookup(map, cursor);
                    int idx = _grid.Rows.Add(
                        cursor.ToString("yyyy-MM-dd"),
                        WeekText(cursor.DayOfWeek),
                        isWork,
                        string.Empty);
                    _grid.Rows[idx].Tag = cursor;
                    StyleRow(idx, cursor, isWork, otherMap);
                    cursor = cursor.AddDays(1);
                }
            }
            finally
            {
                _grid.ResumeLayout();
                _loading = false;
            }

            ApplyOnlyDiffFilter();

            UpdateSummary();
            UpdateDiffBar();
            UpdateItemSummaries();
        }

        /// <summary>取某天是否工作日（未配置时按周末规则）</summary>
        private static bool Lookup(Dictionary<string, bool> map, DateTime date)
        {
            bool v;
            if (map.TryGetValue(date.ToString("yyyy-MM-dd"), out v)) return v;
            return IsWeekday(date);
        }

        private void StyleRow(int rowIndex, DateTime date, bool isWorkday, Dictionary<string, bool> otherMap)
        {
            DataGridViewRow row = _grid.Rows[rowIndex];
            bool otherWork;
            if (!otherMap.TryGetValue(date.ToString("yyyy-MM-dd"), out otherWork)) otherWork = IsWeekday(date);

            bool differs = otherWork != isWorkday;
            CalendarKind other = OtherKind(_kind);

            row.Cells[3].Value = DescribeDay(date, isWorkday, differs, other, otherWork);

            if (differs)
            {
                row.DefaultCellStyle.BackColor = UiTheme.WarningLight;
                UiTheme.StyleGridCell(row, "colDesc", UiTheme.Warning);
            }
            else if (!isWorkday)
            {
                UiTheme.StyleGridCell(row, "colDate", UiTheme.TextDisabled);
                UiTheme.StyleGridCell(row, "colWeek", UiTheme.TextDisabled);
                UiTheme.StyleGridCell(row, "colDesc", UiTheme.TextDisabled);
            }
        }

        private static string WeekText(DayOfWeek d)
        {
            switch (d)
            {
                case DayOfWeek.Monday: return "周一";
                case DayOfWeek.Tuesday: return "周二";
                case DayOfWeek.Wednesday: return "周三";
                case DayOfWeek.Thursday: return "周四";
                case DayOfWeek.Friday: return "周五";
                case DayOfWeek.Saturday: return "周六";
                default: return "周日";
            }
        }

        /// <summary>
        /// 生成「说明」列文案：先按自身状态（调休上班 / 节假日 / 周末），
        /// 不一致时再补一句另一套是什么状态 —— 这是两套日历唯一需要人盯的地方。
        /// </summary>
        private static string DescribeDay(DateTime date, bool isWorkday, bool differs,
            CalendarKind other, bool otherWorkday)
        {
            string text;
            bool weekend = !IsWeekday(date);

            if (isWorkday && weekend) text = "调休上班";
            else if (!isWorkday && !weekend) text = "节假日";
            else if (!isWorkday) text = "周末";
            else text = "工作日";

            if (differs)
            {
                text += string.Format("（{0}{1}）", EnumText.CalendarKindText(other),
                    otherWorkday ? (other == CalendarKind.Exchange ? "开市" : "上班")
                                 : (other == CalendarKind.Exchange ? "休市" : "休息"));
            }
            return text;
        }

        private void UpdateSummary()
        {
            int total = _grid.Rows.Count;
            int work = 0;
            foreach (DataGridViewRow row in _grid.Rows)
            {
                if (row.Cells[2].Value != null && Convert.ToBoolean(row.Cells[2].Value)) work++;
            }

            int diff = CountDiff();
            _lblSummary.Text = string.Format("共 {0} 天 · 工作日 {1} 天 · 节假日 {2} 天 · 与另一套差 {3} 天",
                total, work, total - work, diff);

            int dirty = DirtyCount((int)_numYear.Value, _kind);
            _lblDirty.Text = dirty > 0 ? string.Format("有 {0} 处未保存", dirty) : string.Empty;
        }

        /// <summary>当前视图范围内，两套日历不一致的天数（口径在 CalendarSync 里）</summary>
        private int CountDiff()
        {
            int year = (int)_numYear.Value;
            var map = GetMap(year, _kind);
            var otherMap = GetMap(year, OtherKind(_kind));

            DateTime from, to;
            ScopeRange(year, out from, out to);
            return CalendarSync.CountDiff(map, otherMap, from, to);
        }

        private void UpdateDiffBar()
        {
            int diff = CountDiff();
            CalendarKind other = OtherKind(_kind);
            int year = (int)_numYear.Value;

            if (diff > 0)
            {
                _diffBar.Visible = true;
                _diffBar.BackColor = UiTheme.WarningLight;
                _lblDiff.ForeColor = UiTheme.Warning;
                _lblDiff.Text = string.Format("{0} 年与{1}日历有 {2} 天不一致（浅黄底的行）",
                    year, EnumText.CalendarKindText(other), diff);
                _btnOnlyDiff.Visible = true;
                _btnOnlyDiff.Text = _onlyDiff ? "显示全部" : "仅看差异";
            }
            else
            {
                _diffBar.Visible = true;
                _diffBar.BackColor = UiTheme.PrimaryLight;
                _lblDiff.ForeColor = UiTheme.PrimaryDark;
                _lblDiff.Text = string.Format("{0} 年与{1}日历完全一致", year, EnumText.CalendarKindText(other));
                _btnOnlyDiff.Visible = false;
                _onlyDiff = false;
            }
        }

        private void ToggleOnlyDiff()
        {
            _onlyDiff = !_onlyDiff;
            RenderCalendar();

            if (_onlyDiff && _grid.Rows.Count > 0)
            {
                int visible = 0;
                foreach (DataGridViewRow row in _grid.Rows) if (row.Visible) visible++;
                if (visible == 0)
                {
                    Dialogs.Info(this, "当前范围内两套日历没有差异。");
                }
            }
        }

        /// <summary>按「仅看差异」开关过滤行（在 RenderCalendar 末尾统一调用）</summary>
        private void ApplyOnlyDiffFilter()
        {
            if (!_onlyDiff) return;

            int year = (int)_numYear.Value;
            var map = GetMap(year, _kind);
            var otherMap = GetMap(year, OtherKind(_kind));
            foreach (DataGridViewRow row in _grid.Rows)
            {
                DateTime d = (DateTime)row.Tag;
                row.Visible = Lookup(map, d) != Lookup(otherMap, d);
            }
        }

        private static CalendarKind OtherKind(CalendarKind kind)
        {
            return kind == CalendarKind.Exchange ? CalendarKind.Interbank : CalendarKind.Exchange;
        }

        #endregion

        #region 编辑与保存

        private void OnCellEdited(int rowIndex)
        {
            if (_loading) return;
            if (rowIndex < 0 || rowIndex >= _grid.Rows.Count) return;

            DateTime date = (DateTime)_grid.Rows[rowIndex].Tag;
            bool value = _grid.Rows[rowIndex].Cells[2].Value != null
                && Convert.ToBoolean(_grid.Rows[rowIndex].Cells[2].Value);

            var map = GetMap(date.Year, _kind);
            map[date.ToString("yyyy-MM-dd")] = value;

            var otherMap = GetMap(date.Year, OtherKind(_kind));
            StyleRow(rowIndex, date, value, otherMap);

            UpdateSummary();
            UpdateDiffBar();
            UpdateItemSummaries();
        }

        /// <summary>
        /// 从另一套日历同步（v2.9.1）：按当前范围（整月 / 全年）把「另一套」的设置抄过来。
        ///
        /// 只覆盖**当前范围**，只改真正不一致的天（一致的天不计入「未保存」）。
        /// 同步只改内存，仍要点【保存日历】才落库 —— 与本页其它改动保持一致。
        /// </summary>
        private void SyncFromOther()
        {
            if (_grid == null || _btnSync == null) return;

            int year = (int)_numYear.Value;
            CalendarKind other = OtherKind(_kind);

            DateTime from, to;
            ScopeRange(year, out from, out to);

            var srcMap = GetMap(year, other);
            var dstMap = GetMap(year, _kind);

            int diff = CalendarSync.CountDiff(srcMap, dstMap, from, to);
            string scope = ScopeText();

            if (diff == 0)
            {
                Dialogs.Info(this, string.Format(
                    "「{0}」{1}的设置与「{2}」已经完全一致，不需要同步。",
                    EnumText.CalendarKindFullText(_kind), scope,
                    EnumText.CalendarKindFullText(other)));
                return;
            }

            int total = CalendarSync.CountDays(from, to);
            if (!Dialogs.ConfirmYesNo(this, string.Format(
                "用「{1}」{2}的设置覆盖「{0}」？\r\n\r\n"
                    + "范围内共 {3} 天，其中 {4} 天会发生变化。\r\n"
                    + "同步后还要点【保存日历】才会落库。",
                EnumText.CalendarKindFullText(_kind),
                EnumText.CalendarKindFullText(other), scope, total, diff),
                "同步日历"))
            {
                return;
            }

            int changedCount = CalendarSync.ApplyDays(srcMap, dstMap, from, to, null);

            RenderCalendar();

            if (changedCount > 0)
            {
                FileRouter.Core.Logging.LogService.Info(
                    "已从{0}同步「{1}」{2}日历：{3} 天有变化（尚未保存）",
                    EnumText.CalendarKindFullText(other),
                    EnumText.CalendarKindFullText(_kind), scope, changedCount);
            }
        }

        /// <summary>恢复默认：周一~周五上班、周六周日休息（只作用于当前视图范围）</summary>
        private void BatchRestoreDefault()
        {
            if (_grid == null) return;

            int year = (int)_numYear.Value;
            if (!Dialogs.ConfirmYesNo(this,
                string.Format("把「{0}」{1}恢复为「周一至周五上班、周六周日休息」？",
                    EnumText.CalendarKindFullText(_kind), ScopeText()),
                "恢复默认"))
            {
                return;
            }

            DateTime from, to;
            ScopeRange(year, out from, out to);

            CalendarSync.ApplyDays(CalendarRepository.BuildDefaultYear(year),
                GetMap(year, _kind), from, to, null);

            RenderCalendar();
        }

        private void SaveCurrent()
        {
            int year = (int)_numYear.Value;
            var map = GetMap(year, _kind);

            try
            {
                AppServices.CalendarRepository.SaveYear(year, _kind, map);
                // 存完就把快照对齐，未保存提示随之归零
                _saved[MapKey(year, _kind)] =
                    new Dictionary<string, bool>(map, StringComparer.OrdinalIgnoreCase);
                AppServices.Workday.Invalidate(year, _kind);

                // 日历变了，正在监控的任务要按新日历重算「今天是否在监控时段内」
                if (AppServices.Monitor != null && AppServices.Monitor.IsRunning)
                {
                    AppServices.Monitor.Reload();
                }

                FileRouter.Core.Logging.LogService.Info(
                    "已保存{0} {1} 年日历（工作日 {2} 天）",
                    EnumText.CalendarKindFullText(_kind), year, CountWorkdays(map));

                UpdateSummary();
                UpdateItemSummaries();
                Dialogs.Info(this, string.Format("{0} {1} 年日历已保存。",
                    EnumText.CalendarKindFullText(_kind), year));
            }
            catch (Exception ex)
            {
                Dialogs.Error(this, "保存日历失败：" + ex.Message);
            }
        }

        private static int CountWorkdays(Dictionary<string, bool> map)
        {
            int n = 0;
            foreach (var kv in map) if (kv.Value) n++;
            return n;
        }

        #endregion

        /// <summary>宿主关闭页面前的未保存校验</summary>
        public override bool CanClose()
        {
            foreach (CalendarKind kind in EnumText.CalendarKindOptions)
            {
                if (!HasDirty(kind)) continue;
                return Dialogs.ConfirmYesNo(this,
                    string.Format("「{0}」还有未保存的修改，确定放弃并关闭本页吗？",
                        EnumText.CalendarKindFullText(kind)),
                    "有未保存的修改");
            }
            return true;
        }
    }
}
