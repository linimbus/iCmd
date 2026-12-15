using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using iCmd.Core;

namespace iCmd.UI;

public sealed class MainForm : Form
{
    private readonly TaskManager _manager;

    private BufferedDataGridView _grid = null!;
    private Label _subtitle = null!;
    private Label _status = null!;
    private SearchBox _search = null!;
    private ComboBox _filter = null!;
    private ModernButton _addButton = null!;
    private ModernButton _startButton = null!;
    private ModernButton _stopButton = null!;
    private ModernButton _restartButton = null!;
    private ModernButton _editButton = null!;
    private ModernButton _logsButton = null!;
    private ModernButton _deleteButton = null!;
    private TableLayoutPanel _root = null!;
    private FlowLayoutPanel _toolbar = null!;
    private FlowLayoutPanel _actionBar = null!;

    private DataGridViewTextBoxColumn _statusColumn = null!;
    private DataGridViewTextBoxColumn _nameColumn = null!;
    private DataGridViewTextBoxColumn _commandColumn = null!;
    private DataGridViewTextBoxColumn _scheduleColumn = null!;
    private DataGridViewTextBoxColumn _runsColumn = null!;
    private DataGridViewTextBoxColumn _instancesColumn = null!;
    private DataGridViewTextBoxColumn _lastRunColumn = null!;
    private DataGridViewTextBoxColumn _nextRunColumn = null!;
    private DataGridViewTextBoxColumn _exitColumn = null!;
    private DataGridViewTextBoxColumn _pidColumn = null!;
    private DataGridViewTextBoxColumn _hotkeyColumn = null!;

    private ContextMenuStrip _rowMenu = null!;
    private ToolStripMenuItem _menuStart = null!;
    private ToolStripMenuItem _menuStop = null!;
    private ToolStripMenuItem _menuRestart = null!;
    private ToolStripMenuItem _menuEdit = null!;
    private ToolStripMenuItem _menuLogs = null!;
    private ToolStripMenuItem _menuCopy = null!;
    private ToolStripMenuItem _menuToggle = null!;
    private ToolStripMenuItem _menuDelete = null!;

    private readonly Dictionary<string, DataGridViewRow> _rows = new(StringComparer.Ordinal);
    private System.Windows.Forms.Timer _refreshTimer = null!;
    private bool _refreshing;
    private bool _hasAnyTasks;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ReallyClose { get; set; }

    public event EventHandler? HiddenToTray;

    public MainForm(TaskManager manager)
    {
        _manager = manager;

        Text = Loc.F("iCmd {0} · 后台任务管理", AppInfo.Version);
        Icon = AppIcons.Large;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1200, 700);
        MinimumSize = new Size(960, 560);
        BackColor = Theme.Background;
        Font = Theme.Body;
        KeyPreview = true;
        DoubleBuffered = true;

        BuildUi();
        BuildRowMenu();

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;

        _refreshTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _refreshTimer.Tick += (_, _) => RefreshTasks();
        _refreshTimer.Start();

        Load += (_, _) => RefreshTasks();
        Shown += (_, _) =>
        {
            _refreshTimer.Start();
            RefreshTasks();
        };
        VisibleChanged += (_, _) =>
        {
            if (Visible)
            {
                _refreshTimer.Start();
                RefreshTasks();
            }
            else
            {
                _refreshTimer.Stop();
            }
        };
    }

    public void ShowMainWindow()
    {
        if (IsDisposed) return;

        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;

        ShowInTaskbar = false;
        RefreshTasks();
        Activate();
        BringToFront();
    }

    public void SelectTask(string id)
    {
        if (!_rows.TryGetValue(id, out var row)) return;

        _grid.CurrentCell = row.Cells[_nameColumn.Index];
        row.Selected = true;
        if (row.Index >= 0)
        {
            try
            {
                _grid.FirstDisplayedScrollingRowIndex = row.Index;
            }
            catch
            {
                // 忽略滚动位置异常
            }
        }
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Background,
            Padding = new Padding(24, 18, 24, 10),
            ColumnCount = 1,
            RowCount = 5,
            Margin = Padding.Empty
        };
        _root = root;
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));

        root.Controls.Add(BuildHeader(), 0, 0);
        root.Controls.Add(BuildToolbar(), 0, 1);
        root.Controls.Add(BuildGridCard(), 0, 2);
        root.Controls.Add(BuildActionBar(), 0, 3);
        root.Controls.Add(BuildStatusBar(), 0, 4);
        Controls.Add(root);

        root.Layout += (_, _) => UpdateToolbarLayout();
        Load += (_, _) => UpdateToolbarLayout();

        _filter.SelectedIndex = 0;
        _filter.SelectedIndexChanged += (_, _) => RefreshTasks();
        _search.Input.TextChanged += (_, _) => RefreshTasks();
    }

    /// <summary>约束筛选栏与操作栏宽度，使按钮在窗口缩放或 DPI 放大时自动换行而不是被遮挡。</summary>
    private void UpdateToolbarLayout()
    {
        if (_root == null || _toolbar == null || _actionBar == null) return;

        var width = Math.Max(
            160,
            _root.ClientSize.Width - _root.Padding.Left - _root.Padding.Right);
        var maxSize = new Size(width, 0);
        var changed = false;

        void FitRow(FlowLayoutPanel panel, int rowIndex, int minHeight)
        {
            if (panel.MaximumSize != maxSize)
            {
                panel.MaximumSize = maxSize;
                panel.PerformLayout();
                changed = true;
            }

            var height = Math.Max(minHeight, panel.GetPreferredSize(new Size(width, 0)).Height);
            if (_root.RowStyles.Count > rowIndex &&
                Math.Abs(_root.RowStyles[rowIndex].Height - height) > 0.5f)
            {
                _root.RowStyles[rowIndex].Height = height;
                changed = true;
            }
        }

        FitRow(_toolbar, 1, 46);
        FitRow(_actionBar, 3, 44);
        SyncFilterHeight();

        if (changed) _root.PerformLayout();
    }

    private Control BuildHeader()
    {
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Background,
            ColumnCount = 1,
            RowCount = 1,
            Margin = Padding.Empty
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var titles = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            BackColor = Theme.Background,
            Margin = new Padding(0, 4, 0, 0)
        };

        titles.Controls.Add(new Label
        {
            Text = Loc.T("后台任务"),
            AutoSize = true,
            Font = Theme.Title,
            ForeColor = Theme.Text,
            Margin = Padding.Empty
        });
        _subtitle = new Label
        {
            Text = Loc.T("正在加载…"),
            AutoSize = true,
            Font = Theme.Small,
            ForeColor = Theme.Muted,
            Margin = new Padding(3, 3, 0, 0)
        };
        titles.Controls.Add(_subtitle);
        header.Controls.Add(titles, 0, 0);

        return header;
    }

    private Control BuildToolbar()
    {
        // 使用可自动换行的流式布局：窗口变窄或 DPI 放大时控件自动换行，避免被遮挡。
        var toolbar = new FlowLayoutPanel
        {
            Name = "toolbar",
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            BackColor = Theme.Background,
            Margin = Padding.Empty,
            Padding = new Padding(0, 4, 0, 2)
        };
        _toolbar = toolbar;

        var searchText = Loc.T("搜索任务或命令");
        _search = new SearchBox
        {
            Width = Math.Max(280, Ui.MeasureTextWidth(searchText, Theme.Body, this) + 96),
            Height = 36,
            Margin = new Padding(0, 2, 12, 8)
        };
        toolbar.Controls.Add(_search);

        var filterItems = new[]
        {
            Loc.T("全部任务"), Loc.T("运行中"), Loc.T("已停止"), Loc.T("已禁用")
        };
        var filterWidth = filterItems
            .Select(x => Ui.MeasureTextWidth(x, Theme.Body, this))
            .DefaultIfEmpty(80)
            .Max() + 48;

        _filter = new ComboBox
        {
            Width = Math.Max(136, filterWidth),
            DropDownStyle = ComboBoxStyle.DropDownList,
            DrawMode = DrawMode.OwnerDrawFixed,
            FlatStyle = FlatStyle.Standard,
            Font = Theme.Body,
            IntegralHeight = false,
            Margin = new Padding(0, 2, 12, 8)
        };
        _filter.Items.AddRange(filterItems.Cast<object>().ToArray());
        _filter.DrawItem += Filter_DrawItem;
        toolbar.Controls.Add(_filter);

        return toolbar;
    }

    /// <summary>使筛选下拉框与搜索框高度一致（ComboBox 高度由 ItemHeight 与边框共同决定）。</summary>
    private void SyncFilterHeight()
    {
        if (_filter == null || _search == null || !_filter.IsHandleCreated) return;

        var chrome = _filter.Height - _filter.ItemHeight;
        var targetItemHeight = Math.Max(12, _search.Height - chrome);
        if (_filter.ItemHeight != targetItemHeight)
            _filter.ItemHeight = targetItemHeight;
    }

    private void Filter_DrawItem(object? sender, DrawItemEventArgs e)
    {
        e.DrawBackground();

        if (e.Index >= 0 && _filter != null)
        {
            var text = _filter.Items[e.Index]?.ToString() ?? "";
            var foreColor = (e.State & DrawItemState.Selected) == DrawItemState.Selected &&
                            (e.State & DrawItemState.ComboBoxEdit) == 0
                ? SystemColors.HighlightText
                : _filter.ForeColor;
            var bounds = new Rectangle(e.Bounds.X + 4, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 8), e.Bounds.Height);
            TextRenderer.DrawText(
                e.Graphics,
                text,
                _filter.Font,
                bounds,
                foreColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        e.DrawFocusRectangle();
    }

    private Control BuildActionBar()
    {
        var actionBar = new FlowLayoutPanel
        {
            Name = "actionBar",
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            BackColor = Theme.Background,
            Margin = Padding.Empty,
            Padding = new Padding(0, 6, 0, 4)
        };
        _actionBar = actionBar;

        _addButton = new ModernButton
        {
            Text = Loc.T("添加"),
            Primary = true,
            Width = ButtonWidth(Loc.T("添加"), 72),
            Height = 34,
            Margin = new Padding(0, 0, 6, 6)
        };
        _addButton.Click += (_, _) => AddTask();

        _startButton = CreateActionButton(Loc.T("启动"));
        _stopButton = CreateActionButton(Loc.T("停止"));
        _restartButton = CreateActionButton(Loc.T("重启"));
        _editButton = CreateActionButton(Loc.T("编辑"));
        _logsButton = CreateActionButton(Loc.T("日志"));
        _deleteButton = CreateActionButton(Loc.T("删除"), danger: true);

        _startButton.Click += (_, _) => WithSelected(id => _manager.StartTask(id));
        _stopButton.Click += (_, _) => WithSelected(_manager.StopTask);
        _restartButton.Click += (_, _) => WithSelected(_manager.RestartTask);
        _editButton.Click += (_, _) => EditTask();
        _logsButton.Click += (_, _) => ShowLogs();
        _deleteButton.Click += (_, _) => DeleteTask();

        actionBar.Controls.AddRange(new Control[]
        {
            _addButton, _startButton, _stopButton, _restartButton, _editButton, _logsButton, _deleteButton
        });

        return actionBar;
    }

    private Control BuildGridCard()
    {
        var card = new CardPanel
        {
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            Padding = new Padding(1)
        };

        _grid = new BufferedDataGridView
        {
            Dock = DockStyle.Fill,
            BackgroundColor = Theme.Surface,
            BorderStyle = BorderStyle.None,
            CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
            GridColor = Color.FromArgb(238, 238, 240),
            RowHeadersVisible = false,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            AllowUserToOrderColumns = false,
            ReadOnly = true,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            EnableHeadersVisualStyles = false,
            ColumnHeadersHeight = 38,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
            ScrollBars = ScrollBars.Both,
            ShowCellToolTips = true,
            Margin = Padding.Empty
        };

        _grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Color.FromArgb(250, 250, 251),
            ForeColor = Theme.Muted,
            Font = Theme.SmallBold,
            Padding = new Padding(10, 0, 10, 0),
            SelectionBackColor = Color.FromArgb(250, 250, 251),
            SelectionForeColor = Theme.Muted,
            WrapMode = DataGridViewTriState.False
        };
        _grid.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.Surface,
            ForeColor = Theme.Text,
            Font = Theme.Body,
            SelectionBackColor = Theme.Selection,
            SelectionForeColor = Theme.Text,
            Padding = new Padding(10, 0, 10, 0),
            WrapMode = DataGridViewTriState.False
        };
        _grid.RowTemplate.Height = 44;
        _grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(252, 252, 253);

        var statusWidth = new[] { "运行中", "已禁用", "异常", "已停止" }
            .Select(x => Loc.T(x))
            .Select(x => Ui.MeasureTextWidth(x, Theme.SmallBold, this))
            .DefaultIfEmpty(50)
            .Max() + 52;
        _statusColumn = AddColumn("status", Loc.T("状态"), 8, Math.Max(82, statusWidth));
        _nameColumn = AddColumn("name", Loc.T("任务名称"), 14, 110);
        _commandColumn = AddColumn("command", Loc.T("命令"), 21, 170);
        _scheduleColumn = AddColumn("schedule", Loc.T("执行计划"), 11, 96);
        _hotkeyColumn = AddColumn("hotkey", Loc.T("快捷键"), 10, 92, DataGridViewContentAlignment.MiddleCenter, true);
        _runsColumn = AddColumn("runs", Loc.T("运行次数"), 9, 76, DataGridViewContentAlignment.MiddleCenter, true);
        _instancesColumn = AddColumn("instances", Loc.T("实例"), 7, 58, DataGridViewContentAlignment.MiddleCenter, true);
        _lastRunColumn = AddColumn("lastRun", Loc.T("上次运行"), 12, 112);
        _nextRunColumn = AddColumn("nextRun", Loc.T("下次运行"), 12, 112);
        _exitColumn = AddColumn("exit", Loc.T("退出码"), 8, 62, DataGridViewContentAlignment.MiddleCenter, true);
        _pidColumn = AddColumn("pid", "PID", 7, 60, DataGridViewContentAlignment.MiddleCenter, true);

        _statusColumn.DefaultCellStyle.Padding = Padding.Empty;
        _statusColumn.DefaultCellStyle.SelectionBackColor = Theme.Selection;

        _grid.CellPainting += Grid_CellPainting;
        _grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0) EditTask();
        };
        _grid.SelectionChanged += (_, _) => UpdateButtons();
        _grid.CellMouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Right && e.RowIndex >= 0)
                _grid.CurrentCell = _grid.Rows[e.RowIndex].Cells[_nameColumn.Index];
        };
        _grid.Paint += Grid_Paint;

        card.Controls.Add(_grid);
        return card;
    }

    private Control BuildStatusBar()
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Background,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = new Padding(2, 7, 2, 0)
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _status = new Label
        {
            Text = Loc.T("正在加载…"),
            AutoSize = true,
            Font = Theme.Small,
            ForeColor = Theme.Muted,
            Anchor = AnchorStyles.Left,
            Margin = Padding.Empty
        };
        panel.Controls.Add(_status, 0, 0);

        var link = new LinkLabel
        {
            Text = Loc.T("打开数据目录"),
            AutoSize = true,
            Font = Theme.Small,
            LinkColor = Theme.Accent,
            ActiveLinkColor = Theme.AccentPressed,
            VisitedLinkColor = Theme.Accent,
            LinkBehavior = LinkBehavior.HoverUnderline,
            Anchor = AnchorStyles.Right,
            Margin = Padding.Empty
        };
        link.LinkClicked += (_, _) => OpenDataDirectory();
        panel.Controls.Add(link, 1, 0);

        return panel;
    }

    private DataGridViewTextBoxColumn AddColumn(
        string name,
        string header,
        int weight,
        int minWidth,
        DataGridViewContentAlignment alignment = DataGridViewContentAlignment.MiddleLeft,
        bool centerHeader = false)
    {
        var column = new DataGridViewTextBoxColumn
        {
            Name = name,
            HeaderText = header,
            FillWeight = weight,
            MinimumWidth = Math.Max(minWidth, Ui.MeasureTextWidth(header, Theme.SmallBold, this) + 30),
            SortMode = DataGridViewColumnSortMode.NotSortable,
            DefaultCellStyle = new DataGridViewCellStyle
            {
                Alignment = alignment,
                Padding = new Padding(10, 0, 10, 0)
            }
        };
        if (centerHeader)
            column.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;

        _grid.Columns.Add(column);
        return column;
    }

    private int ButtonWidth(string text, int minimum)
    {
        return Math.Max(minimum, Ui.MeasureTextWidth(text, Theme.Body, this) + 26);
    }

    private ModernButton CreateActionButton(string text, bool danger = false)
    {
        return new ModernButton
        {
            Text = text,
            Width = ButtonWidth(text, 62),
            Height = 34,
            Margin = new Padding(0, 0, 6, 6),
            DangerStyle = danger
        };
    }

    private void BuildRowMenu()
    {
        _rowMenu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            Font = Theme.Body
        };

        _menuStart = new ToolStripMenuItem(Loc.T("启动任务"));
        _menuStop = new ToolStripMenuItem(Loc.T("停止任务"));
        _menuRestart = new ToolStripMenuItem(Loc.T("重启任务"));
        _menuEdit = new ToolStripMenuItem(Loc.T("编辑任务…"));
        _menuLogs = new ToolStripMenuItem(Loc.T("查看日志…"));
        _menuCopy = new ToolStripMenuItem(Loc.T("复制命令行"));
        _menuToggle = new ToolStripMenuItem(Loc.T("禁用任务"));
        _menuDelete = new ToolStripMenuItem(Loc.T("删除任务"));

        _menuStart.Click += (_, _) => WithSelected(id => _manager.StartTask(id));
        _menuStop.Click += (_, _) => WithSelected(_manager.StopTask);
        _menuRestart.Click += (_, _) => WithSelected(_manager.RestartTask);
        _menuEdit.Click += (_, _) => EditTask();
        _menuLogs.Click += (_, _) => ShowLogs();
        _menuCopy.Click += (_, _) => CopyCommand();
        _menuToggle.Click += (_, _) => ToggleEnabled();
        _menuDelete.Click += (_, _) => DeleteTask();

        _rowMenu.Items.AddRange(new ToolStripItem[]
        {
            _menuStart,
            _menuStop,
            _menuRestart,
            new ToolStripSeparator(),
            _menuEdit,
            _menuLogs,
            _menuCopy,
            _menuToggle,
            new ToolStripSeparator(),
            _menuDelete
        });
        _rowMenu.Opening += (_, _) => UpdateRowMenu();

        _grid.ContextMenuStrip = _rowMenu;
    }

    private void UpdateRowMenu()
    {
        var info = SelectedInfo();
        var has = info != null;
        var running = info?.RunningCount > 0;
        var enabled = info?.Task.Enabled == true;
        var canStart = has && enabled && info!.RunningCount < info.MaxInstances;

        _menuStart.Enabled = canStart;
        _menuStart.Text = has && info!.Task.AllowMultipleInstances && info.RunningCount > 0
            ? Loc.T("启动新实例")
            : Loc.T("启动任务");
        _menuStop.Enabled = running;
        _menuStop.Text = info != null && info.RunningCount > 1
            ? Loc.T("停止全部实例")
            : Loc.T("停止任务");
        _menuRestart.Enabled = has && enabled;
        _menuEdit.Enabled = has;
        _menuLogs.Enabled = has;
        _menuCopy.Enabled = has;
        _menuToggle.Enabled = has;
        _menuToggle.Text = enabled ? Loc.T("禁用任务") : Loc.T("启用任务");
        _menuDelete.Enabled = has;
    }

    private void RefreshTasks()
    {
        if (_refreshing || IsDisposed) return;
        _refreshing = true;

        try
        {
            var selectedId = SelectedTaskId();
            var all = _manager.GetTasks();
            var filtered = all.Where(MatchesFilter).ToList();
            var visibleIds = filtered.Select(x => x.Task.Id).ToHashSet(StringComparer.Ordinal);

            foreach (var id in _rows.Keys.ToList())
            {
                if (visibleIds.Contains(id)) continue;
                _grid.Rows.Remove(_rows[id]);
                _rows.Remove(id);
            }

            foreach (var info in filtered)
            {
                if (!_rows.TryGetValue(info.Task.Id, out var row))
                {
                    var index = _grid.Rows.Add();
                    row = _grid.Rows[index];
                    row.Height = 44;
                    _rows[info.Task.Id] = row;
                }

                row.Tag = info;
                UpdateRow(row, info);
            }

            if (selectedId != null && _rows.TryGetValue(selectedId, out var selectedRow))
            {
                if (!ReferenceEquals(_grid.CurrentRow, selectedRow))
                    _grid.CurrentCell = selectedRow.Cells[_nameColumn.Index];
            }
            else if (_grid.CurrentRow == null && _grid.Rows.Count > 0)
            {
                _grid.CurrentCell = _grid.Rows[0].Cells[_nameColumn.Index];
            }

            UpdateSummary(all, filtered);
            UpdateButtons();
            _grid.Invalidate();
        }
        finally
        {
            _refreshing = false;
        }
    }

    private bool MatchesFilter(TaskInfo info)
    {
        var query = _search.Input.Text.Trim();
        if (query.Length > 0)
        {
            var haystack = info.Task.Name + "\n" + info.Task.DisplayCommand + "\n" + info.Task.WorkingDirectory;
            if (!haystack.Contains(query, StringComparison.CurrentCultureIgnoreCase))
                return false;
        }

        return _filter.SelectedIndex switch
        {
            1 => info.IsRunning,
            2 => !info.IsRunning && info.Task.Enabled,
            3 => !info.Task.Enabled,
            _ => true
        };
    }

    private void UpdateRow(DataGridViewRow row, TaskInfo info)
    {
        var task = info.Task;

        row.Cells[_statusColumn.Index].Value = "";
        row.Cells[_nameColumn.Index].Value = task.Name;
        row.Cells[_commandColumn.Index].Value = task.DisplayCommand;
        row.Cells[_scheduleColumn.Index].Value = task.ScheduleText;
        row.Cells[_hotkeyColumn.Index].Value = string.IsNullOrWhiteSpace(task.Hotkey) ? "—" : task.Hotkey;
        row.Cells[_runsColumn.Index].Value = task.RunCount.ToString("N0");
        row.Cells[_instancesColumn.Index].Value = info.RunningCount > 0
            ? $"{info.RunningCount}/{info.MaxInstances}"
            : "—";
        row.Cells[_lastRunColumn.Index].Value = task.LastStartTime?.ToString("MM-dd HH:mm:ss") ?? "—";
        row.Cells[_nextRunColumn.Index].Value = info.IsRunning
            ? Loc.T("运行中")
            : info.RetryAt is DateTime retryAt
                ? Loc.F("重试 {0}", retryAt.ToString("HH:mm:ss"))
                : task.NextRunTime?.ToString("MM-dd HH:mm:ss") ?? "—";
        row.Cells[_exitColumn.Index].Value = task.LastExitCode?.ToString() ?? "—";
        row.Cells[_pidColumn.Index].Value = info.Pid?.ToString() ?? "—";

        row.Cells[_commandColumn.Index].ToolTipText = task.DisplayCommand;
        row.Cells[_instancesColumn.Index].Style.ForeColor =
            info.RunningCount > 1 ? Theme.Accent : Theme.Muted;
        row.Cells[_instancesColumn.Index].Style.Font =
            info.RunningCount > 1 ? Theme.BodyBold : Theme.Body;
        row.Cells[_instancesColumn.Index].ToolTipText = info.RunningCount > 0
            ? Loc.F("运行中 {0} 个 / 上限 {1} 个", info.RunningCount, info.MaxInstances)
            : task.AllowMultipleInstances
                ? Loc.F("未运行 · 多实例上限 {0} 个", info.MaxInstances)
                : Loc.T("未运行 · 单实例");
        row.Cells[_pidColumn.Index].ToolTipText = info.Pids.Count > 0
            ? Loc.F("PID：{0}", string.Join(", ", info.Pids))
            : Loc.T("未运行");
        row.Cells[_exitColumn.Index].Style.ForeColor =
            task.LastExitCode is int code && code != 0 ? Theme.Danger : Theme.Text;
        row.Cells[_exitColumn.Index].Style.Font =
            task.LastExitCode is int ? Theme.BodyBold : Theme.Body;
        row.Cells[_nextRunColumn.Index].Style.ForeColor =
            info.IsRunning ? Theme.Success : info.RetryAt != null ? Theme.Warning : Theme.Muted;
        row.Cells[_nextRunColumn.Index].ToolTipText = info.RetryAt is DateTime retry
            ? Loc.F("失败后将在 {0} 重试", retry.ToString("yyyy-MM-dd HH:mm:ss"))
            : info.IsRunning
                ? Loc.T("正在运行")
                : task.NextRunTime is DateTime next
                    ? Loc.F("下次运行：{0}", next.ToString("yyyy-MM-dd HH:mm:ss"))
                    : Loc.T("没有计划的下次运行");
        row.Cells[_lastRunColumn.Index].Style.ForeColor = Theme.Muted;
        row.Cells[_runsColumn.Index].Style.ForeColor = Theme.Muted;
        row.Cells[_pidColumn.Index].Style.ForeColor = Theme.Muted;
        row.Cells[_hotkeyColumn.Index].Style.ForeColor =
            string.IsNullOrWhiteSpace(task.Hotkey) ? Theme.Muted : Theme.Accent;
        row.Cells[_hotkeyColumn.Index].Style.Font =
            string.IsNullOrWhiteSpace(task.Hotkey) ? Theme.Body : Theme.BodyBold;
        row.Cells[_hotkeyColumn.Index].ToolTipText = string.IsNullOrWhiteSpace(task.Hotkey)
            ? Loc.T("未设置全局快捷键")
            : Loc.F("全局快捷键：{0}", task.Hotkey);

        var lastTip = task.LastStartTime.HasValue
            ? Loc.F("开始：{0}", task.LastStartTime.Value.ToString("yyyy-MM-dd HH:mm:ss"))
            : Loc.T("尚未运行");
        if (task.LastEndTime.HasValue)
            lastTip += Loc.F("\n结束：{0}", task.LastEndTime.Value.ToString("yyyy-MM-dd HH:mm:ss"));
        if (task.LastDurationMs.HasValue)
            lastTip += Loc.F("\n耗时：{0}", TaskDefinition.FormatDuration(task.LastDurationMs.Value));
        if (!string.IsNullOrWhiteSpace(task.LastError))
            lastTip += Loc.F("\n错误：{0}", task.LastError);
        row.Cells[_lastRunColumn.Index].ToolTipText = lastTip;

        var nameTip = Loc.F("任务：{0}\nID：{1}", task.Name, task.Id);
        nameTip += Loc.F("\n运行方式：{0}",
            task.Headless ? Loc.T("无头（隐藏窗口）") : Loc.T("有头（显示窗口）"));
        nameTip += task.AllowMultipleInstances
            ? Loc.F("\n多实例：最多 {0} 个", Math.Clamp(task.MaxInstances, 1, 99))
            : Loc.T("\n多实例：未启用");
        if (task.RetryOnFailure)
            nameTip += Loc.F("\n失败重试：每 {0} 秒", Math.Clamp(task.RetryIntervalSeconds, 1, 3600));
        if (!task.NotifyOnFailure)
            nameTip += Loc.T("\n失败通知：已关闭");
        if (!string.IsNullOrWhiteSpace(task.Hotkey))
            nameTip += Loc.F("\n快捷键：{0}", task.Hotkey);
        if (!string.IsNullOrWhiteSpace(task.WorkingDirectory))
            nameTip += Loc.F("\n目录：{0}", task.WorkingDirectory);
        if (!string.IsNullOrWhiteSpace(task.LastError))
            nameTip += Loc.F("\n最近错误：{0}", task.LastError);
        if (!string.IsNullOrWhiteSpace(info.LastOutput))
        {
            var output = info.LastOutput.Length > 500
                ? info.LastOutput[..500] + "…"
                : info.LastOutput;
            nameTip += Loc.F("\n最近输出：{0}", output);
        }

        row.Cells[_nameColumn.Index].ToolTipText = nameTip;
        row.Cells[_scheduleColumn.Index].ToolTipText = task.RetryOnFailure
            ? Loc.F("{0}\n失败重试：每 {1} 秒",
                task.ScheduleText, Math.Clamp(task.RetryIntervalSeconds, 1, 3600))
            : task.ScheduleText;
    }

    private void UpdateSummary(List<TaskInfo> all, List<TaskInfo> filtered)
    {
        _hasAnyTasks = all.Count > 0;
        var runningTasks = all.Count(x => x.IsRunning);
        var runningInstances = all.Sum(x => x.RunningCount);
        var disabled = all.Count(x => !x.Task.Enabled);

        _subtitle.Text = Loc.F(
            "{0} 个任务 · {1} 个运行中（{2} 个实例） · {3} 个已禁用",
            all.Count, runningTasks, runningInstances, disabled);
        _status.Text = filtered.Count == all.Count
            ? Loc.F("共 {0} 个任务 · 最后刷新 {1}", all.Count, DateTime.Now.ToString("HH:mm:ss"))
            : Loc.F("显示 {0} / {1} 个任务 · 最后刷新 {2}",
                filtered.Count, all.Count, DateTime.Now.ToString("HH:mm:ss"));
    }

    private void UpdateButtons()
    {
        var info = SelectedInfo();
        var has = info != null;
        var running = info?.RunningCount > 0;
        var enabled = info?.Task.Enabled == true;
        var canStart = has && enabled && info!.RunningCount < info.MaxInstances;

        _startButton.Enabled = canStart;
        _stopButton.Enabled = running;
        _restartButton.Enabled = has && enabled;
        _editButton.Enabled = has;
        _logsButton.Enabled = has;
        _deleteButton.Enabled = has;
    }

    private string? SelectedTaskId() => (SelectedInfo())?.Task.Id;

    private TaskInfo? SelectedInfo() => _grid.CurrentRow?.Tag as TaskInfo;

    private void WithSelected(Action<string> action)
    {
        var id = SelectedTaskId();
        if (id == null) return;
        action(id);
        RefreshTasks();
    }

    private void AddTask()
    {
        using var editor = new TaskEditorForm(null, UsedHotkeys());
        if (editor.ShowDialog(this) != DialogResult.OK || editor.Result == null) return;

        var id = _manager.Add(editor.Result);
        RefreshTasks();
        SelectTask(id);
    }

    private void EditTask()
    {
        var info = SelectedInfo();
        if (info == null) return;

        using var editor = new TaskEditorForm(info.Task, UsedHotkeys(info.Task.Id));
        if (editor.ShowDialog(this) != DialogResult.OK || editor.Result == null) return;

        _manager.Update(editor.Result);
        RefreshTasks();
        SelectTask(info.Task.Id);
    }

    private IEnumerable<string> UsedHotkeys(string? excludeTaskId = null)
    {
        return _manager.GetTasks()
            .Where(t => !string.Equals(t.Task.Id, excludeTaskId, StringComparison.Ordinal))
            .Select(t => t.Task.Hotkey)
            .Where(h => !string.IsNullOrWhiteSpace(h));
    }

    private void DeleteTask()
    {
        var info = SelectedInfo();
        if (info == null) return;

        var runningHint = info.IsRunning ? Loc.T("\n\n该任务正在运行，删除前会先停止它。") : "";
        var result = MessageBox.Show(
            this,
            Loc.F("确定要删除任务“{0}”吗？{1}\n\n对应的日志文件也会一并删除。",
                info.Task.Name, runningHint),
            Loc.T("删除任务"),
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);

        if (result != DialogResult.Yes) return;

        _manager.RemoveTask(info.Task.Id);
        RefreshTasks();
    }

    private void ToggleEnabled()
    {
        var info = SelectedInfo();
        if (info == null) return;

        _manager.SetEnabled(info.Task.Id, !info.Task.Enabled);
        RefreshTasks();
    }

    private void ShowLogs()
    {
        var info = SelectedInfo();
        if (info == null) return;

        using var viewer = new LogViewerForm(_manager, info.Task);
        viewer.ShowDialog(this);
    }

    private void CopyCommand()
    {
        var info = SelectedInfo();
        if (info == null) return;

        try
        {
            Clipboard.SetText(info.Task.DisplayCommand);
        }
        catch
        {
            // 剪贴板被其他程序占用时忽略
        }
    }

    private void OpenDataDirectory()
    {
        try
        {
            DataStore.EnsureCreated();
            Process.Start(new ProcessStartInfo
            {
                FileName = DataStore.Root,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.T("无法打开数据目录：\n") + ex.Message, "iCmd",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void Grid_CellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex != _statusColumn.Index) return;
        if (_grid.Rows[e.RowIndex].Tag is not TaskInfo info) return;

        e.PaintBackground(e.ClipBounds, true);

        var graphics = e.Graphics;
        if (graphics == null) return;

        var (text, backColor, foreColor) = GetStatus(info);
        var cell = e.CellBounds;
        var textSize = TextRenderer.MeasureText(text, Theme.SmallBold);
        var width = Math.Min(cell.Width - 20, textSize.Width + 34);
        if (width <= 20) width = Math.Min(cell.Width, textSize.Width + 34);
        if (width < 12 || cell.Height < 12)
        {
            e.Handled = true;
            return;
        }

        var height = 24;
        var x = cell.X + 12;
        var y = cell.Y + (cell.Height - height) / 2;

        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Ui.RoundedRect(new Rectangle(x, y, width, height), 12))
        using (var brush = new SolidBrush(backColor))
        {
            graphics.FillPath(brush, path);
        }

        using (var dot = new SolidBrush(foreColor))
        {
            graphics.FillEllipse(dot, x + 10, y + height / 2 - 3, 6, 6);
        }

        TextRenderer.DrawText(
            graphics,
            text,
            Theme.SmallBold,
            new Rectangle(x + 20, y, width - 24, height),
            foreColor,
            TextFormatFlags.Left |
            TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine |
            TextFormatFlags.EndEllipsis);

        e.Handled = true;
    }

    private void Grid_Paint(object? sender, PaintEventArgs e)
    {
        if (_grid.Rows.Count > 0) return;

        var message = _hasAnyTasks
            ? Loc.T("没有匹配的任务\n试试调整搜索或筛选条件")
            : Loc.T("暂无任务\n点击“添加”创建第一个后台命令");

        var rect = _grid.ClientRectangle;
        rect = new Rectangle(rect.X, rect.Y + _grid.ColumnHeadersHeight, rect.Width,
            Math.Max(0, rect.Height - _grid.ColumnHeadersHeight));

        TextRenderer.DrawText(
            e.Graphics,
            message,
            Theme.Body,
            rect,
            Theme.Muted,
            TextFormatFlags.HorizontalCenter |
            TextFormatFlags.VerticalCenter |
            TextFormatFlags.WordBreak);
    }

    private static (string Text, Color Back, Color Fore) GetStatus(TaskInfo info)
    {
        if (info.IsRunning)
            return (Loc.T("运行中"), Color.FromArgb(223, 246, 221), Theme.Success);
        if (!info.Task.Enabled)
            return (Loc.T("已禁用"), Color.FromArgb(255, 244, 206), Theme.Warning);
        if (info.Task.LastExitCode is int code && code != 0)
            return (Loc.T("异常"), Color.FromArgb(253, 231, 233), Theme.Danger);
        return (Loc.T("已停止"), Color.FromArgb(240, 240, 242), Theme.Muted);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);

        // 最小化与关闭窗口效果一致：隐藏到托盘，不保留任务栏按钮。
        if (WindowState == FormWindowState.Minimized && !ReallyClose && Visible)
        {
            WindowState = FormWindowState.Normal;
            Hide();
            HiddenToTray?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!ReallyClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            HiddenToTray?.Invoke(this, EventArgs.Empty);
            return;
        }

        _refreshTimer.Stop();
        base.OnFormClosing(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.F5)
        {
            RefreshTasks();
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode == Keys.N)
        {
            AddTask();
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Delete && !_search.Input.Focused)
        {
            DeleteTask();
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Enter && _grid.Focused)
        {
            EditTask();
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _refreshTimer?.Stop();
            _refreshTimer?.Dispose();
        }

        base.Dispose(disposing);
    }
}
