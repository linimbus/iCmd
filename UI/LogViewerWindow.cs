using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using iCmd.Core;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = System.Windows.Controls.TextBox;

namespace iCmd.UI;

/// <summary>日志查看窗口：深色控制台风格日志区，支持自动刷新、自动滚动、清空与定位日志文件。</summary>
public sealed class LogViewerWindow : FluentWindow
{
    private readonly TaskManager _manager;
    private readonly TaskDefinition _task;
    private readonly TextBox _logBox;
    private readonly CheckBox _autoRefresh;
    private readonly CheckBox _autoScroll;
    private readonly TextBlock _meta;
    private readonly DispatcherTimer _timer;
    private string _lastText = "";

    private static readonly Brush LogForeground = Frozen(0xD4, 0xD4, 0xD4);
    private static readonly Brush LogMuted = Frozen(0x8C, 0x8C, 0x91);
    private static readonly Brush LogBackground = Frozen(0x1E, 0x1E, 0x1E);
    private static readonly Brush LogBorder = Frozen(0x30, 0x30, 0x32);

    public LogViewerWindow(TaskManager manager, TaskDefinition task)
    {
        _manager = manager;
        _task = task;

        var title = Loc.F("日志 · {0}", task.Name);
        Ui.InitWindow(this, title, 960, 660, minWidth: 740, minHeight: 480);
        var body = Ui.CreateShell(this, title, showMinimize: true, showMaximize: true);
        body.Margin = new Thickness(20, 8, 20, 14);
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // 标题与说明 + 自动刷新/滚动开关
        var header = new Grid { Margin = new Thickness(0, 2, 0, 8) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titles = new StackPanel();
        titles.Children.Add(new TextBlock
        {
            Text = task.Name,
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Foreground = Ui.TextPrimary
        });
        titles.Children.Add(new TextBlock
        {
            Text = Loc.T("运行日志 · 仅显示最近 512 KB"),
            FontSize = 12,
            Foreground = Ui.TextSecondary,
            Margin = new Thickness(0, 2, 0, 0)
        });
        Grid.SetColumn(titles, 0);
        header.Children.Add(titles);

        _autoRefresh = new CheckBox
        {
            Content = Loc.T("自动刷新"),
            IsChecked = true,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 18, 0)
        };
        _autoScroll = new CheckBox
        {
            Content = Loc.T("滚动到底部"),
            IsChecked = true,
            VerticalAlignment = VerticalAlignment.Center
        };
        var toggles = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        toggles.Children.Add(_autoRefresh);
        toggles.Children.Add(_autoScroll);
        Grid.SetColumn(toggles, 1);
        header.Children.Add(toggles);

        Grid.SetRow(header, 0);
        body.Children.Add(header);

        var card = new Border
        {
            Background = LogBackground,
            BorderBrush = LogBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8, 6, 8),
            Margin = new Thickness(0, 0, 0, 8)
        };

        _logBox = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            AcceptsTab = true,
            TextWrapping = TextWrapping.NoWrap,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Foreground = LogForeground,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 13,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalContentAlignment = VerticalAlignment.Top,
            Padding = new Thickness(4, 2, 4, 2),
            SelectionBrush = new SolidColorBrush(Color.FromArgb(110, 0x90, 0x98, 0xA8))
        };
        card.Child = _logBox;
        Grid.SetRow(card, 1);
        body.Children.Add(card);

        var footer = new Grid();
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _meta = new TextBlock
        {
            FontSize = 12,
            Foreground = Ui.TextSecondary,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetColumn(_meta, 0);
        footer.Children.Add(_meta);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };

        var refresh = FooterButton(Loc.T("刷新"), SymbolRegular.ArrowClockwise24, danger: false);
        refresh.Click += (_, _) => RefreshLog(force: true);
        buttons.Children.Add(refresh);

        var openFolder = FooterButton(Loc.T("打开日志目录"), SymbolRegular.FolderOpen24, danger: false);
        openFolder.Click += (_, _) => OpenLogFolder();
        buttons.Children.Add(openFolder);

        var clear = FooterButton(Loc.T("清空"), SymbolRegular.Delete24, danger: true);
        clear.Click += (_, _) => ClearLog();
        buttons.Children.Add(clear);

        var close = FooterButton(Loc.T("关闭"), null, danger: false, primary: true);
        close.IsCancel = true;
        close.Margin = new Thickness(0);
        close.Click += (_, _) => Close();
        buttons.Children.Add(close);

        Grid.SetColumn(buttons, 1);
        footer.Children.Add(buttons);

        Grid.SetRow(footer, 2);
        body.Children.Add(footer);

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _timer.Tick += (_, _) =>
        {
            if (_autoRefresh.IsChecked == true) RefreshLog();
        };

        Loaded += (_, _) =>
        {
            RefreshLog(force: true);
            _timer.Start();
        };
        Closed += (_, _) => _timer.Stop();
    }

    private static Button FooterButton(string text, SymbolRegular? icon, bool danger, bool primary = false)
    {
        var appearance = primary
            ? ControlAppearance.Primary
            : danger ? ControlAppearance.Danger : ControlAppearance.Secondary;
        var button = Ui.Button(text, icon, appearance, 36, 108);
        button.Margin = new Thickness(0, 0, 8, 0);
        return button;
    }

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private void RefreshLog(bool force = false)
    {
        var text = LogStore.ReadTail(_task.Id);
        if (!force && string.Equals(text, _lastText, StringComparison.Ordinal))
        {
            UpdateMeta();
            return;
        }

        _lastText = text;
        if (string.IsNullOrEmpty(text))
        {
            _logBox.Foreground = LogMuted;
            _logBox.Text = _task.Headless
                ? Loc.T("尚无日志。\r\n\r\n任务运行后，标准输出和错误输出会记录在这里。")
                : Loc.T("有头模式不捕获输出日志。\r\n\r\n如需记录输出，请在任务编辑中改为“无头”模式。");
        }
        else
        {
            _logBox.Foreground = LogForeground;
            _logBox.Text = text;
            if (_autoScroll.IsChecked == true)
                _logBox.ScrollToEnd();
        }

        UpdateMeta();
    }

    private void UpdateMeta()
    {
        var length = LogStore.GetLength(_task.Id);
        if (length <= 0)
        {
            _meta.Text = Loc.T("暂无日志");
            return;
        }

        try
        {
            var info = new FileInfo(LogStore.GetPath(_task.Id));
            _meta.Text = Loc.F("{0} · 更新于 {1}",
                FormatBytes(length), info.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss"));
        }
        catch
        {
            _meta.Text = FormatBytes(length);
        }
    }

    private void OpenLogFolder()
    {
        try
        {
            DataStore.EnsureCreated();
            var path = LogStore.GetPath(_task.Id);
            var argument = File.Exists(path)
                ? $"/select,\"{path}\""
                : $"\"{DataStore.LogsDir}\"";

            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = argument,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Dialogs.Alert(this, "iCmd", Loc.T("无法打开日志目录：\n") + ex.Message, Loc.T("确定"));
        }
    }

    private void ClearLog()
    {
        if (_manager.IsRunning(_task.Id))
        {
            Dialogs.Alert(this, "iCmd", Loc.T("任务正在运行，无法清空日志。\n请先停止任务后再试。"), Loc.T("确定"));
            return;
        }

        var answer = Dialogs.Confirm(
            this,
            Loc.T("清空日志"),
            Loc.T("确定要清空该任务的日志吗？"),
            Loc.T("确定"),
            Loc.T("取消"),
            danger: true);
        if (!answer) return;

        if (!LogStore.Clear(_task.Id))
        {
            Dialogs.Alert(this, "iCmd", Loc.T("日志清空失败，文件可能正被其他程序占用。"), Loc.T("确定"));
            return;
        }

        _lastText = "";
        RefreshLog(force: true);
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.0} KB";
        return $"{bytes / (1024.0 * 1024.0):0.0} MB";
    }
}
