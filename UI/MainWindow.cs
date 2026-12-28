using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using iCmd.Core;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using ContextMenu = System.Windows.Controls.ContextMenu;
using DataGrid = System.Windows.Controls.DataGrid;
using DataGridRow = System.Windows.Controls.DataGridRow;
using DataGridTemplateColumn = System.Windows.Controls.DataGridTemplateColumn;
using HyperlinkButton = Wpf.Ui.Controls.HyperlinkButton;
using MenuItem = System.Windows.Controls.MenuItem;
using Separator = System.Windows.Controls.Separator;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace iCmd.UI;

/// <summary>主窗口：Fluent 风格的后台任务列表，支持搜索、筛选、行内状态徽标、右键菜单与自动刷新。</summary>
public sealed class MainWindow : FluentWindow
{
    private readonly TaskManager _manager;

    private DataGrid _grid = null!;
    private TextBlock _subtitle = null!;
    private TextBlock _status = null!;
    private TextBlock _emptyText = null!;
    private TextBox _search = null!;
    private ComboBox _filter = null!;
    private Button _startButton = null!;
    private Button _stopButton = null!;
    private Button _restartButton = null!;
    private Button _editButton = null!;
    private Button _logsButton = null!;
    private Button _deleteButton = null!;

    private MenuItem _menuStart = null!;
    private MenuItem _menuStop = null!;
    private MenuItem _menuRestart = null!;
    private MenuItem _menuEdit = null!;
    private MenuItem _menuLogs = null!;
    private MenuItem _menuCopy = null!;
    private MenuItem _menuToggle = null!;
    private MenuItem _menuDelete = null!;

    private readonly ObservableCollection<TaskRow> _rows = new();
    private readonly Dictionary<string, TaskRow> _rowById = new(StringComparer.Ordinal);
    private readonly DispatcherTimer _refreshTimer;
    private bool _hasAnyTasks;
    private bool _loaded;

    /// <summary>为 true 时真正关闭窗口（退出应用或切换语言重建窗口）。</summary>
    public bool ReallyClose { get; set; }

    public event EventHandler? HiddenToTray;

    public MainWindow(TaskManager manager)
    {
        _manager = manager;

        Ui.InitWindow(
            this,
            Loc.F("iCmd {0} · 后台任务管理", AppInfo.Version),
            1200,
            700,
            minWidth: 960,
            minHeight: 560);
        BuildUi();
        BuildRowMenu();

        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _refreshTimer.Tick += (_, _) =>
        {
            if (IsVisible) RefreshTasks();
        };

        _loaded = true;
        RefreshTasks();
        UpdateToolbarState();
    }

    public void ShowMainWindow()
    {
        if (!IsLoaded && !_loaded) return;

        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;

        RefreshTasks();
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
        _refreshTimer.Start();
    }

    public void SelectTask(string id)
    {
        if (!_rowById.TryGetValue(id, out var row)) return;

        _grid.SelectedItem = row;
        _grid.ScrollIntoView(row);
        UpdateButtons();
    }

    private void BuildUi()
    {
        var body = Ui.CreateShell(this, Loc.F("iCmd {0} · 后台任务管理", AppInfo.Version), true, true);
        body.Margin = new Thickness(24, 6, 24, 10);
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = BuildHeader();
        Grid.SetRow(header, 0);
        body.Children.Add(header);

        var toolbar = BuildToolbar();
        Grid.SetRow(toolbar, 1);
        body.Children.Add(toolbar);

        var card = BuildGridCard();
        Grid.SetRow(card, 2);
        body.Children.Add(card);

        var actions = BuildActionBar();
        Grid.SetRow(actions, 3);
        body.Children.Add(actions);

        var status = BuildStatusBar();
        Grid.SetRow(status, 4);
        body.Children.Add(status);
    }

    private FrameworkElement BuildHeader()
    {
        var stack = new StackPanel { Margin = new Thickness(0, 4, 0, 8) };
        stack.Children.Add(new TextBlock
        {
            Text = Loc.T("后台任务"),
            FontSize = 26,
            FontWeight = FontWeights.SemiBold,
            Foreground = Ui.TextPrimary
        });
        _subtitle = new TextBlock
        {
            Text = Loc.T("正在加载…"),
            FontSize = 12,
            Foreground = Ui.TextSecondary,
            Margin = new Thickness(1, 3, 0, 0)
        };
        stack.Children.Add(_subtitle);
        return stack;
    }

    private FrameworkElement BuildToolbar()
    {
        var toolbar = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, 6)
        };

        _search = new TextBox
        {
            Width = 320,
            Height = 36,
            VerticalContentAlignment = VerticalAlignment.Center,
            PlaceholderText = Loc.T("搜索任务或命令"),
            Icon = new SymbolIcon(SymbolRegular.Search24),
            ClearButtonEnabled = true,
            Margin = new Thickness(0, 0, 10, 6)
        };
        _search.TextChanged += (_, _) => RefreshTasks();
        toolbar.Children.Add(_search);

        _filter = Ui.Combo(
            new[]
            {
                Loc.T("全部任务"), Loc.T("运行中"), Loc.T("已停止"), Loc.T("已禁用")
            },
            width: 150,
            height: 36);
        _filter.Margin = new Thickness(0, 0, 0, 6);
        toolbar.Children.Add(_filter);
        _filter.SelectedIndex = 0;
        _filter.SelectionChanged += (_, _) => RefreshTasks();

        return toolbar;
    }

    private FrameworkElement BuildActionBar()
    {
        var bar = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 8, 0, 2)
        };

        var add = Ui.PrimaryButton(Loc.T("添加"), SymbolRegular.Add24);
        add.Margin = new Thickness(0, 0, 8, 6);
        add.Click += (_, _) => AddTask();

        _startButton = ActionButton(Loc.T("启动"), SymbolRegular.Play24);
        _startButton.Click += (_, _) => WithSelected(id => _manager.StartTask(id));

        _stopButton = ActionButton(Loc.T("停止"), SymbolRegular.Stop24);
        _stopButton.Click += (_, _) => WithSelected(_manager.StopTask);

        _restartButton = ActionButton(Loc.T("重启"), SymbolRegular.ArrowClockwise24);
        _restartButton.Click += (_, _) => WithSelected(_manager.RestartTask);

        _editButton = ActionButton(Loc.T("编辑"), SymbolRegular.Edit24);
        _editButton.Click += (_, _) => EditTask();

        _logsButton = ActionButton(Loc.T("日志"), SymbolRegular.Document24);
        _logsButton.Click += (_, _) => ShowLogs();

        _deleteButton = Ui.Button(Loc.T("删除"), SymbolRegular.Delete24, ControlAppearance.Danger);
        _deleteButton.Margin = new Thickness(0, 0, 8, 6);
        _deleteButton.Click += (_, _) => DeleteTask();

        bar.Children.Add(add);
        bar.Children.Add(_startButton);
        bar.Children.Add(_stopButton);
        bar.Children.Add(_restartButton);
        bar.Children.Add(_editButton);
        bar.Children.Add(_logsButton);
        bar.Children.Add(_deleteButton);
        return bar;
    }

    private static Button ActionButton(string text, SymbolRegular icon)
    {
        var button = Ui.Button(text, icon, ControlAppearance.Secondary);
        button.Margin = new Thickness(0, 0, 8, 6);
        return button;
    }

    private FrameworkElement BuildGridCard()
    {
        var host = new Grid();

        var card = Ui.Card(host);
        card.Margin = new Thickness(0, 0, 0, 4);

        _grid = new DataGrid
        {
            AutoGenerateColumns = false,
            IsReadOnly = true,
            CanUserAddRows = false,
            CanUserDeleteRows = false,
            CanUserReorderColumns = false,
            CanUserResizeRows = false,
            CanUserSortColumns = false,
            SelectionMode = DataGridSelectionMode.Single,
            SelectionUnit = DataGridSelectionUnit.FullRow,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            HorizontalGridLinesBrush = new SolidColorBrush(Color.FromRgb(0xEE, 0xEE, 0xF0)),
            RowHeaderWidth = 0,
            RowHeight = 44,
            ColumnHeaderHeight = 40,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            ItemsSource = _rows
        };

        _grid.Columns.Add(BuildStatusColumn());
        _grid.Columns.Add(TextColumn(Loc.T("任务名称"), nameof(TaskRow.Name), 13, 110, tipPath: nameof(TaskRow.NameTip)));
        _grid.Columns.Add(TextColumn(Loc.T("命令"), nameof(TaskRow.Command), 13, 150, tipPath: nameof(TaskRow.CommandTip)));
        _grid.Columns.Add(TextColumn(Loc.T("执行计划"), nameof(TaskRow.Schedule), 10, 100, tipPath: nameof(TaskRow.ScheduleTip)));
        _grid.Columns.Add(TextColumn(Loc.T("快捷键"), nameof(TaskRow.Hotkey), 8, 80, center: true,
            tipPath: nameof(TaskRow.HotkeyTip), foregroundPath: nameof(TaskRow.HotkeyForeground), weightPath: nameof(TaskRow.HotkeyFontWeight)));
        _grid.Columns.Add(TextColumn(Loc.T("运行次数"), nameof(TaskRow.Runs), 6, 62, center: true, foregroundPath: null));
        _grid.Columns.Add(TextColumn(Loc.T("实例"), nameof(TaskRow.Instances), 6, 68, center: true,
            tipPath: nameof(TaskRow.InstancesTip), foregroundPath: nameof(TaskRow.InstancesForeground), weightPath: nameof(TaskRow.InstancesFontWeight)));
        _grid.Columns.Add(TextColumn(Loc.T("上次运行"), nameof(TaskRow.LastRun), 11, 108, tipPath: nameof(TaskRow.LastRunTip)));
        _grid.Columns.Add(TextColumn(Loc.T("下次运行"), nameof(TaskRow.NextRun), 11, 108, tipPath: nameof(TaskRow.NextRunTip), foregroundPath: nameof(TaskRow.NextRunForeground)));
        _grid.Columns.Add(TextColumn(Loc.T("退出码"), nameof(TaskRow.ExitCode), 7, 76, center: true,
            foregroundPath: nameof(TaskRow.ExitForeground), weightPath: nameof(TaskRow.ExitFontWeight)));
        _grid.Columns.Add(TextColumn("PID", nameof(TaskRow.Pid), 5, 56, center: true,
            tipPath: nameof(TaskRow.PidTip), foregroundPath: null));
        Ui.FitHorizontalScroll(_grid);

        _grid.SelectionChanged += (_, _) => UpdateButtons();
        _grid.MouseDoubleClick += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Left) return;
            if (FindAncestor<DataGridRow>(e.OriginalSource as DependencyObject) != null)
            {
                EditTask();
                e.Handled = true;
            }
        };
        _grid.PreviewMouseRightButtonDown += (_, e) =>
        {
            var row = FindAncestor<DataGridRow>(e.OriginalSource as DependencyObject);
            if (row != null)
            {
                _grid.SelectedItem = row.Item;
                UpdateButtons();
            }
        };
        _grid.ContextMenuOpening += (_, _) => UpdateRowMenu();

        host.Children.Add(_grid);

        _emptyText = new TextBlock
        {
            Text = Loc.T("暂无任务\n点击“添加”创建第一个后台命令"),
            FontSize = 14,
            Foreground = Ui.TextSecondary,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 40, 0, 0),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };
        host.Children.Add(_emptyText);

        return card;
    }

    private DataGridTemplateColumn BuildStatusColumn()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
        border.SetValue(Border.PaddingProperty, new Thickness(10, 3, 10, 3));
        border.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        border.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.SetBinding(Border.BackgroundProperty, new Binding(nameof(TaskRow.StatusBackground)));

        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);

        var dot = new FrameworkElementFactory(typeof(System.Windows.Shapes.Ellipse));
        dot.SetValue(FrameworkElement.WidthProperty, 6.0);
        dot.SetValue(FrameworkElement.HeightProperty, 6.0);
        dot.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        dot.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 6, 0));
        dot.SetBinding(System.Windows.Shapes.Shape.FillProperty, new Binding(nameof(TaskRow.StatusForeground)));

        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(TaskRow.StatusText)));
        text.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(TaskRow.StatusForeground)));
        text.SetValue(TextBlock.FontSizeProperty, 12.0);
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        text.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

        panel.AppendChild(dot);
        panel.AppendChild(text);
        border.AppendChild(panel);

        return new DataGridTemplateColumn
        {
            Header = Loc.T("状态"),
            Width = new DataGridLength(9, DataGridLengthUnitType.Star),
            MinWidth = 104,
            CellTemplate = new DataTemplate { VisualTree = border }
        };
    }

    private static DataGridTemplateColumn TextColumn(
        string header,
        string path,
        double weight,
        double minWidth,
        bool center = false,
        string? tipPath = null,
        string? foregroundPath = null,
        string? weightPath = null)
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(path));
        text.SetValue(TextBlock.FontSizeProperty, 13.0);
        text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        text.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        text.SetValue(FrameworkElement.MarginProperty, center ? new Thickness(2, 0, 2, 0) : new Thickness(8, 0, 8, 0));
        text.SetValue(FrameworkElement.HorizontalAlignmentProperty, center ? HorizontalAlignment.Center : HorizontalAlignment.Stretch);

        if (center)
            text.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Center);

        if (foregroundPath != null)
            text.SetBinding(TextBlock.ForegroundProperty, new Binding(foregroundPath));
        else
            text.SetValue(TextBlock.ForegroundProperty, Ui.TextPrimary);

        if (weightPath != null)
            text.SetBinding(TextBlock.FontWeightProperty, new Binding(weightPath));

        if (tipPath != null)
            text.SetBinding(FrameworkElement.ToolTipProperty, new Binding(tipPath));

        return new DataGridTemplateColumn
        {
            Header = header,
            Width = new DataGridLength(weight, DataGridLengthUnitType.Star),
            MinWidth = minWidth,
            CellTemplate = new DataTemplate { VisualTree = text }
        };
    }

    private FrameworkElement BuildStatusBar()
    {
        var bar = new Grid { Margin = new Thickness(2, 4, 2, 0) };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _status = new TextBlock
        {
            Text = Loc.T("正在加载…"),
            FontSize = 12,
            Foreground = Ui.TextSecondary,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(_status, 0);
        bar.Children.Add(_status);

        var link = new HyperlinkButton
        {
            Content = Loc.T("打开数据目录"),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center
        };
        link.Click += (_, _) => OpenDataDirectory();
        Grid.SetColumn(link, 1);
        bar.Children.Add(link);

        return bar;
    }

    private void BuildRowMenu()
    {
        var menu = new ContextMenu();

        _menuStart = new MenuItem { Header = Loc.T("启动任务"), Icon = new SymbolIcon(SymbolRegular.Play24) { FontSize = 14 } };
        _menuStop = new MenuItem { Header = Loc.T("停止任务"), Icon = new SymbolIcon(SymbolRegular.Stop24) { FontSize = 14 } };
        _menuRestart = new MenuItem { Header = Loc.T("重启任务"), Icon = new SymbolIcon(SymbolRegular.ArrowClockwise24) { FontSize = 14 } };
        _menuEdit = new MenuItem { Header = Loc.T("编辑任务…"), Icon = new SymbolIcon(SymbolRegular.Edit24) { FontSize = 14 } };
        _menuLogs = new MenuItem { Header = Loc.T("查看日志…"), Icon = new SymbolIcon(SymbolRegular.Document24) { FontSize = 14 } };
        _menuCopy = new MenuItem { Header = Loc.T("复制命令行") };
        _menuToggle = new MenuItem { Header = Loc.T("禁用任务") };
        _menuDelete = new MenuItem { Header = Loc.T("删除任务"), Icon = new SymbolIcon(SymbolRegular.Delete24) { FontSize = 14 } };

        _menuStart.Click += (_, _) => WithSelected(id => _manager.StartTask(id));
        _menuStop.Click += (_, _) => WithSelected(_manager.StopTask);
        _menuRestart.Click += (_, _) => WithSelected(_manager.RestartTask);
        _menuEdit.Click += (_, _) => EditTask();
        _menuLogs.Click += (_, _) => ShowLogs();
        _menuCopy.Click += (_, _) => CopyCommand();
        _menuToggle.Click += (_, _) => ToggleEnabled();
        _menuDelete.Click += (_, _) => DeleteTask();

        menu.Items.Add(_menuStart);
        menu.Items.Add(_menuStop);
        menu.Items.Add(_menuRestart);
        menu.Items.Add(new Separator());
        menu.Items.Add(_menuEdit);
        menu.Items.Add(_menuLogs);
        menu.Items.Add(_menuCopy);
        menu.Items.Add(_menuToggle);
        menu.Items.Add(new Separator());
        menu.Items.Add(_menuDelete);

        _grid.ContextMenu = menu;
    }

    private void UpdateRowMenu()
    {
        var info = SelectedInfo();
        var has = info != null;
        var running = info?.RunningCount > 0;
        var enabled = info?.Task.Enabled == true;
        var canStart = has && enabled && info!.RunningCount < info.MaxInstances;

        _menuStart.IsEnabled = canStart;
        _menuStart.Header = has && info!.Task.AllowMultipleInstances && info.RunningCount > 0
            ? Loc.T("启动新实例")
            : Loc.T("启动任务");
        _menuStop.IsEnabled = running;
        _menuStop.Header = info != null && info.RunningCount > 1
            ? Loc.T("停止全部实例")
            : Loc.T("停止任务");
        _menuRestart.IsEnabled = has && enabled;
        _menuEdit.IsEnabled = has;
        _menuLogs.IsEnabled = has;
        _menuCopy.IsEnabled = has;
        _menuToggle.IsEnabled = has;
        _menuToggle.Header = enabled ? Loc.T("禁用任务") : Loc.T("启用任务");
        _menuDelete.IsEnabled = has;
    }

    private void RefreshTasks()
    {
        if (_grid == null) return;

        var selectedId = SelectedTaskId();
        var all = _manager.GetTasks();
        var filtered = all.Where(MatchesFilter).ToList();
        var wantedIds = filtered.Select(x => x.Task.Id).ToHashSet(StringComparer.Ordinal);

        for (var i = _rows.Count - 1; i >= 0; i--)
        {
            if (wantedIds.Contains(_rows[i].Id)) continue;
            _rowById.Remove(_rows[i].Id);
            _rows.RemoveAt(i);
        }

        for (var i = 0; i < filtered.Count; i++)
        {
            var info = filtered[i];
            if (_rowById.TryGetValue(info.Task.Id, out var row))
            {
                row.Update(info);
                var current = _rows.IndexOf(row);
                if (current != i && current >= 0) _rows.Move(current, i);
            }
            else
            {
                row = new TaskRow(info);
                _rowById[info.Task.Id] = row;
                _rows.Insert(Math.Min(i, _rows.Count), row);
            }
        }

        if (!string.IsNullOrEmpty(selectedId) && _rowById.TryGetValue(selectedId, out var restored))
        {
            if (!ReferenceEquals(_grid.SelectedItem, restored))
                _grid.SelectedItem = restored;
        }
        else if (_grid.SelectedItem == null && _rows.Count > 0)
        {
            _grid.SelectedItem = _rows[0];
        }

        UpdateSummary(all, filtered);
        UpdateButtons();
    }

    private bool MatchesFilter(TaskInfo info)
    {
        var query = _search.Text.Trim();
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

        _emptyText.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_rows.Count == 0)
        {
            _emptyText.Text = _hasAnyTasks
                ? Loc.T("没有匹配的任务\n试试调整搜索或筛选条件")
                : Loc.T("暂无任务\n点击“添加”创建第一个后台命令");
        }
    }

    private void UpdateToolbarState()
    {
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        if (_startButton == null) return;

        var info = SelectedInfo();
        var has = info != null;
        var running = info?.RunningCount > 0;
        var enabled = info?.Task.Enabled == true;
        var canStart = has && enabled && info!.RunningCount < info.MaxInstances;

        _startButton.IsEnabled = canStart;
        _stopButton.IsEnabled = running;
        _restartButton.IsEnabled = has && enabled;
        _editButton.IsEnabled = has;
        _logsButton.IsEnabled = has;
        _deleteButton.IsEnabled = has;
    }

    private string? SelectedTaskId() => SelectedInfo()?.Task.Id;

    private TaskInfo? SelectedInfo() => (_grid?.SelectedItem as TaskRow)?.Info;

    private void WithSelected(Action<string> action)
    {
        var id = SelectedTaskId();
        if (id == null) return;
        action(id);
        RefreshTasks();
    }

    private void AddTask()
    {
        var editor = new TaskEditorWindow(null, UsedHotkeys());
        if (Ui.ShowModal(editor, this) != true || editor.Result == null) return;

        var id = _manager.Add(editor.Result);
        RefreshTasks();
        SelectTask(id);
    }

    private void EditTask()
    {
        var info = SelectedInfo();
        if (info == null) return;

        var editor = new TaskEditorWindow(info.Task, UsedHotkeys(info.Task.Id));
        if (Ui.ShowModal(editor, this) != true || editor.Result == null) return;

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
        var confirmed = Dialogs.Confirm(
            this,
            Loc.T("删除任务"),
            Loc.F("确定要删除任务“{0}”吗？{1}\n\n对应的日志文件也会一并删除。",
                info.Task.Name, runningHint),
            Loc.T("确定"),
            Loc.T("取消"),
            danger: true);
        if (!confirmed) return;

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

        var viewer = new LogViewerWindow(_manager, info.Task);
        Ui.ShowModal(viewer, this);
        RefreshTasks();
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
            Dialogs.Alert(this, "iCmd", Loc.T("无法打开数据目录：\n") + ex.Message, Loc.T("确定"));
        }
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current != null)
        {
            if (current is T match) return match;
            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return null;
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);

        // 最小化与关闭窗口效果一致：隐藏到托盘。
        if (WindowState == WindowState.Minimized && !ReallyClose && IsVisible)
        {
            WindowState = WindowState.Normal;
            Hide();
            _refreshTimer.Stop();
            HiddenToTray?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!ReallyClose)
        {
            e.Cancel = true;
            Hide();
            _refreshTimer.Stop();
            HiddenToTray?.Invoke(this, EventArgs.Empty);
            return;
        }

        _refreshTimer.Stop();
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _refreshTimer.Stop();
        base.OnClosed(e);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.F5)
        {
            RefreshTasks();
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.N)
        {
            AddTask();
            e.Handled = true;
        }
        else if (e.Key == Key.Delete &&
                 Keyboard.FocusedElement is not System.Windows.Controls.Primitives.TextBoxBase &&
                 Keyboard.FocusedElement is not ComboBox)
        {
            DeleteTask();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && _grid.IsKeyboardFocusWithin)
        {
            EditTask();
            e.Handled = true;
        }

        base.OnPreviewKeyDown(e);
    }
}
