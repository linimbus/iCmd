using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using iCmd.Core;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using DataGrid = System.Windows.Controls.DataGrid;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = System.Windows.Controls.TextBox;

namespace iCmd.UI;

/// <summary>通知记录窗口：按级别筛选通知历史，查看详情，并可清空记录。</summary>
public sealed class NotificationsWindow : FluentWindow
{
    private readonly NotificationService _service;
    private readonly DataGrid _grid;
    private readonly ComboBox _filter;
    private readonly TextBox _detail;
    private readonly ObservableCollection<NotificationRow> _rows = new();
    private bool _populating;

    public NotificationsWindow(NotificationService service)
    {
        _service = service;

        var title = Loc.T("通知记录");
        Ui.InitWindow(this, title, 880, 600, minWidth: 720, minHeight: 460);
        var body = Ui.CreateShell(this, title, showMinimize: true, showMaximize: true);
        body.Margin = new Thickness(16, 8, 16, 14);
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(136) });

        // 工具栏：左侧级别筛选/刷新/清空，右侧关闭
        var toolbar = new Grid { Margin = new Thickness(0, 2, 0, 10) };
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var filters = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        filters.Children.Add(new TextBlock
        {
            Text = Loc.T("级别"),
            Foreground = Ui.TextSecondary,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        });

        var levelItems = new[]
        {
            Loc.T("全部级别"),
            NotificationLevels.DisplayName(NotificationLevel.Minor),
            NotificationLevels.DisplayName(NotificationLevel.Normal),
            NotificationLevels.DisplayName(NotificationLevel.Urgent)
        };
        _filter = Ui.Combo(levelItems, width: 150, height: 34);
        _filter.Margin = new Thickness(0, 0, 10, 0);
        filters.Children.Add(_filter);

        var refresh = Ui.Button(Loc.T("刷新"), SymbolRegular.ArrowClockwise24, ControlAppearance.Secondary, 34, 96);
        refresh.Margin = new Thickness(0, 0, 8, 0);
        refresh.Click += (_, _) => Populate();
        filters.Children.Add(refresh);

        var clear = Ui.Button(Loc.T("清空记录"), SymbolRegular.Delete24, ControlAppearance.Secondary, 34, 112);
        clear.Click += (_, _) => ClearHistory();
        filters.Children.Add(clear);

        Grid.SetColumn(filters, 0);
        toolbar.Children.Add(filters);

        var close = Ui.PrimaryButton(Loc.T("关闭"), SymbolRegular.Dismiss24, 34, 96);
        close.IsCancel = true;
        close.Click += (_, _) => Close();
        Grid.SetColumn(close, 1);
        toolbar.Children.Add(close);

        Grid.SetRow(toolbar, 0);
        body.Children.Add(toolbar);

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
            RowHeight = 40,
            ColumnHeaderHeight = 38,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            ItemsSource = _rows
        };

        _grid.Columns.Add(TextColumn(Loc.T("时间"), nameof(NotificationRow.Time), 0.20, 136));
        _grid.Columns.Add(TextColumn(Loc.T("级别"), nameof(NotificationRow.Level), 0.10, 86));
        _grid.Columns.Add(TextColumn(Loc.T("标题"), nameof(NotificationRow.Title), 0.18, 96));
        _grid.Columns.Add(TextColumn(Loc.T("内容"), nameof(NotificationRow.Message), 0.31, 140, tip: true));
        _grid.Columns.Add(TextColumn(Loc.T("来源"), nameof(NotificationRow.Source), 0.08, 56));
        _grid.Columns.Add(TextColumn(Loc.T("状态"), nameof(NotificationRow.Status), 0.14, 84));
        _grid.SelectionChanged += (_, _) => ShowSelectedDetail();
        Ui.FitHorizontalScroll(_grid);

        var listCard = Ui.Card(_grid);
        listCard.Margin = new Thickness(0, 0, 0, 8);
        Grid.SetRow(listCard, 1);
        body.Children.Add(listCard);

        _detail = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Foreground = Ui.TextPrimary,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12.5,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalContentAlignment = VerticalAlignment.Top,
            Padding = new Thickness(12, 10, 12, 10),
            Text = Loc.T("暂无通知记录。")
        };
        var detailCard = Ui.Card(_detail);
        Grid.SetRow(detailCard, 2);
        body.Children.Add(detailCard);

        _filter.SelectedIndex = 0;
        _filter.SelectionChanged += (_, _) => Populate();

        _service.HistoryChanged += OnHistoryChanged;
        Closed += (_, _) => _service.HistoryChanged -= OnHistoryChanged;

        Populate();
    }

    private static DataGridTextColumn TextColumn(
        string header,
        string path,
        double ratio,
        double minWidth,
        bool tip = false)
    {
        var style = new Style(typeof(TextBlock));
        style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
        style.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
        style.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(4, 0, 4, 0)));
        style.Setters.Add(new Setter(TextBlock.ForegroundProperty, Ui.TextPrimary));
        style.Setters.Add(new Setter(TextBlock.FontSizeProperty, 13.0));
        if (tip)
            style.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new Binding(path)));

        return new DataGridTextColumn
        {
            Header = header,
            Binding = new Binding(path),
            Width = new DataGridLength(ratio, DataGridLengthUnitType.Star),
            MinWidth = minWidth,
            ElementStyle = style
        };
    }

    private void OnHistoryChanged(object? sender, EventArgs e)
    {
        try
        {
            if (!Dispatcher.CheckAccess())
                Dispatcher.BeginInvoke(new Action(Populate));
            else
                Populate();
        }
        catch (TaskCanceledException)
        {
            // 窗口正在关闭
        }
        catch (InvalidOperationException)
        {
            // 调度器已关闭
        }
    }

    private void Populate()
    {
        if (!IsLoaded && _grid == null) return;

        var levelFilter = _filter.SelectedIndex switch
        {
            1 => NotificationLevel.Minor,
            2 => NotificationLevel.Normal,
            3 => NotificationLevel.Urgent,
            _ => (NotificationLevel?)null
        };

        var selectedRecord = (_grid.SelectedItem as NotificationRow)?.Record;

        _populating = true;
        try
        {
            _rows.Clear();
            foreach (var record in _service.GetRecords())
            {
                if (levelFilter.HasValue && record.Level != levelFilter.Value) continue;
                _rows.Add(new NotificationRow(record));
            }

            if (_rows.Count > 0)
            {
                var index = 0;
                if (selectedRecord != null)
                {
                    var match = _rows.ToList().FindIndex(r => ReferenceEquals(r.Record, selectedRecord));
                    if (match >= 0) index = match;
                }

                _grid.SelectedIndex = index;
                _grid.ScrollIntoView(_rows[index]);
            }
            else
            {
                _detail.Text = Loc.T("暂无通知记录。");
            }
        }
        finally
        {
            _populating = false;
        }

        ShowSelectedDetail();
    }

    private void ShowSelectedDetail()
    {
        if (_populating) return;

        if (_grid.SelectedItem is not NotificationRow row)
        {
            if (_rows.Count == 0) _detail.Text = Loc.T("暂无通知记录。");
            return;
        }

        var record = row.Record;
        var status = record.Shown ? Loc.T("已显示") : Loc.T("未显示");
        if (!string.IsNullOrWhiteSpace(record.Note))
            status += "（" + record.Note + "）";

        _detail.Text =
            $"{record.Time:yyyy-MM-dd HH:mm:ss}  [{NotificationLevels.DisplayName(record.Level)}]  {record.Title}\r\n" +
            Loc.F("来源：{0}    状态：{1}", record.Source, status) + "\r\n" +
            new string('-', 60) + "\r\n" +
            record.Message;
    }

    private void ClearHistory()
    {
        if (_service.Count == 0) return;

        var answer = Dialogs.Confirm(
            this,
            Loc.T("清空通知记录"),
            Loc.T("确定要清空全部通知记录吗？"),
            Loc.T("确定"),
            Loc.T("取消"),
            danger: true);
        if (!answer) return;

        _service.Clear();
        Populate();
    }

    private sealed class NotificationRow
    {
        public NotificationRow(NotificationRecord record)
        {
            Record = record;
            Time = record.Time.ToString("yyyy-MM-dd HH:mm:ss");
            Level = NotificationLevels.DisplayName(record.Level);
            Title = record.Title;
            Message = SingleLine(record.Message);
            Source = record.Source;
            Status = record.Shown ? Loc.T("已显示") : Loc.T("未显示");
        }

        public NotificationRecord Record { get; }
        public string Time { get; }
        public string Level { get; }
        public string Title { get; }
        public string Message { get; }
        public string Source { get; }
        public string Status { get; }

        private static string SingleLine(string text) =>
            text.Replace("\r", " ").Replace("\n", " ");
    }
}
