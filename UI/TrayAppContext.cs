using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using iCmd.Core;
using Wpf.Ui.Controls;
using Application = System.Windows.Application;
using ContextMenu = System.Windows.Controls.ContextMenu;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Hyperlink = System.Windows.Documents.Hyperlink;
using Key = System.Windows.Input.Key;
using MenuItem = System.Windows.Controls.MenuItem;
using Orientation = System.Windows.Controls.Orientation;
using Run = System.Windows.Documents.Run;
using Separator = System.Windows.Controls.Separator;
using TextBlock = System.Windows.Controls.TextBlock;

namespace iCmd.UI;

/// <summary>托盘应用上下文：托管托盘图标、通知、全局快捷键、MCP 服务与所有 WPF 窗口。</summary>
public sealed class TrayAppContext : IDisposable
{
    /// <summary>项目官网地址。</summary>
    private const string WebsiteUrl = "https://linimbus.github.io/iCmd";

    private readonly TaskManager _manager;
    private readonly NotifyIcon _tray;
    private readonly Dispatcher _ui;
    private readonly EventWaitHandle _activateEvent;
    private readonly Thread _activateThread;
    private readonly DispatcherTimer _statusTimer;
    private readonly AppSettings _settings;
    private readonly HotkeyManager _hotkeys;
    private readonly NotificationService _notifications;
    private readonly DispatcherTimer _notificationIconTimer;
    private readonly DispatcherTimer _blinkTimer;

    private MainWindow _main;
    private ContextMenu _menu;
    private Window? _menuHost;
    private McpServer? _mcp;

    private MenuItem _hotkeyMenu = null!;
    private MenuItem _clearNotificationItem = null!;
    private NotificationLevel? _persistentLevel;
    private NotificationLevel _blinkLevel = NotificationLevel.Normal;
    private bool _blinkIconVisible = true;
    private int _blinkRemaining;
    private string _lastHotkeyFailures = "";
    private volatile bool _exiting;
    private bool _cleaned;

    public TrayAppContext(EventWaitHandle activateEvent, AppSettings settings)
    {
        _activateEvent = activateEvent;
        _ui = Dispatcher.CurrentDispatcher;
        _settings = settings;

        _notifications = new NotificationService(_settings);
        _notifications.DisplayRequested += OnNotificationRequested;

        ThemeManager.Applied += OnThemeApplied;

        _manager = new TaskManager();
        _manager.TaskFailed += OnTaskFailed;
        _manager.TaskSucceeded += OnTaskSucceeded;
        _manager.TaskStarting += OnTaskStarting;
        _manager.Changed += (_, _) => Post(ApplyHotkeys);

        _hotkeys = new HotkeyManager();
        _hotkeys.Pressed += OnHotkeyPressed;

        _main = new MainWindow(_manager);

        _menu = BuildMenu();
        _tray = new NotifyIcon
        {
            Icon = AppIcons.Small,
            Text = "iCmd",
            Visible = true
        };
        _tray.DoubleClick += (_, _) => ShowMain();
        _tray.MouseUp += TrayMouseUp;
        _tray.BalloonTipClicked += (_, _) => ShowMain();

        // 最小化/关闭到托盘时不弹出提示通知。
        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _statusTimer.Tick += (_, _) => UpdateTrayText();
        _statusTimer.Start();

        _notificationIconTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(7000) };
        _notificationIconTimer.Tick += (_, _) => RestoreTrayIcon();

        _blinkTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _blinkTimer.Tick += (_, _) => BlinkTick();

        _activateThread = new Thread(ActivationLoop)
        {
            IsBackground = true,
            Name = "iCmd.Activation"
        };
        _activateThread.Start();

        _manager.Start();
        ApplyHotkeys();
        UpdateTrayText();
        StartMcp(notify: false);

        if (!string.IsNullOrWhiteSpace(_manager.LoadWarning))
        {
            ShowBalloon(Loc.T("任务配置读取失败"), _manager.LoadWarning, ToolTipIcon.Warning);
        }
        else if (_settings.ShowStartupHint)
        {
            ShowBalloon(Loc.T("iCmd 正在后台运行"),
                Loc.T("双击托盘图标打开任务列表，右键可添加命令。"), ToolTipIcon.Info);
            _settings.ShowStartupHint = false;
            DataStore.SaveSettings(_settings);
        }
    }

    private ContextMenu BuildMenu()
    {
        var menu = new ContextMenu();
        try
        {
            menu.FontFamily = new FontFamily(Loc.UiFontName);
        }
        catch
        {
            // 字体不可用时沿用系统默认菜单字体
        }

        MenuItem Item(string header, SymbolRegular icon, RoutedEventHandler click)
        {
            var item = new MenuItem
            {
                Header = header,
                Icon = new SymbolIcon(icon) { FontSize = 15 }
            };
            item.Click += click;
            return item;
        }

        var open = Item(Loc.T("打开任务列表"), SymbolRegular.Open24, (_, _) => ShowMain());
        open.FontWeight = FontWeights.SemiBold;

        var add = Item(Loc.T("添加任务…"), SymbolRegular.Add24, (_, _) => AddTaskFromTray());
        var startAll = Item(Loc.T("全部启动"), SymbolRegular.Play24, (_, _) => _manager.StartAll());
        var stopAll = Item(Loc.T("全部停止"), SymbolRegular.Stop24, (_, _) => StopAll());

        _hotkeyMenu = Item(Loc.T("快捷键"), SymbolRegular.PanelLeftKey24, (_, _) => { });
        _hotkeyMenu.SubmenuOpened += (_, _) => RebuildHotkeyMenu();

        var settings = Item(Loc.T("设置…"), SymbolRegular.Settings24, (_, _) => ShowSettings());
        var notifications = Item(Loc.T("通知记录…"), SymbolRegular.History24, (_, _) => ShowNotifications());

        _clearNotificationItem = Item(
            Loc.T("清除常驻通知"),
            SymbolRegular.Broom24,
            (_, _) => ClearPersistentNotification());
        _clearNotificationItem.IsEnabled = _persistentLevel != null;

        var openData = Item(Loc.T("打开数据目录"), SymbolRegular.FolderOpen24, (_, _) => OpenDataDirectory());
        var about = Item(Loc.T("关于 iCmd"), SymbolRegular.Info24, (_, _) => ShowAbout());
        var exit = Item(Loc.T("退出"), SymbolRegular.Power24, (_, _) => ExitApp());

        menu.Items.Add(open);
        menu.Items.Add(add);
        menu.Items.Add(new Separator());
        menu.Items.Add(startAll);
        menu.Items.Add(stopAll);
        menu.Items.Add(_hotkeyMenu);
        menu.Items.Add(new Separator());
        menu.Items.Add(settings);
        menu.Items.Add(notifications);
        menu.Items.Add(_clearNotificationItem);
        menu.Items.Add(openData);
        menu.Items.Add(about);
        menu.Items.Add(new Separator());
        menu.Items.Add(exit);

        menu.Opened += (_, _) =>
        {
            _clearNotificationItem.IsEnabled = _persistentLevel != null;
        };

        return menu;
    }

    private void TrayMouseUp(object? sender, System.Windows.Forms.MouseEventArgs e)
    {
        if (_exiting || e.Button != MouseButtons.Right) return;
        ShowTrayMenu();
    }

    /// <summary>在鼠标位置打开 Fluent 风格的托盘菜单；使用一个隐藏宿主窗口保证点击菜单外部时能正常关闭。</summary>
    private void ShowTrayMenu()
    {
        if (_exiting) return;

        if (_menu.IsOpen)
        {
            _menu.IsOpen = false;
            return;
        }

        EnsureMenuHost();
        try
        {
            _menuHost!.Activate();
            var hwnd = new WindowInteropHelper(_menuHost).Handle;
            if (hwnd != IntPtr.Zero) SetForegroundWindow(hwnd);
        }
        catch
        {
            // 激活失败时仍尝试显示菜单
        }

        _menu.Placement = PlacementMode.MousePoint;
        _menu.HorizontalOffset = 0;
        _menu.VerticalOffset = 0;
        _menu.IsOpen = true;
    }

    private void EnsureMenuHost()
    {
        if (_menuHost != null) return;

        _menuHost = new Window
        {
            Width = 1,
            Height = 1,
            Left = -32000,
            Top = -32000,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = true,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Focusable = false,
            Title = "iCmd.MenuHost"
        };
        _menuHost.Show();
    }

    private void RebuildMenu()
    {
        if (_menu.IsOpen) _menu.IsOpen = false;
        _menu = BuildMenu();
    }

    private Window? OwnerWindow => _main.IsVisible ? _main : null;

    private void ShowMain()
    {
        if (_exiting) return;
        ClearPersistentNotification();
        _main.ShowMainWindow();
    }

    private void AddTaskFromTray()
    {
        if (_exiting) return;

        var editor = new TaskEditorWindow(null, UsedHotkeys());
        if (Ui.ShowModal(editor, OwnerWindow) != true || editor.Result == null) return;

        var id = _manager.Add(editor.Result);
        ShowMain();
        _main.SelectTask(id);
    }

    private IEnumerable<string> UsedHotkeys()
    {
        return _manager.GetTasks()
            .Select(t => t.Task.Hotkey)
            .Where(h => !string.IsNullOrWhiteSpace(h));
    }

    private void RebuildHotkeyMenu()
    {
        _hotkeyMenu.Items.Clear();

        var tasks = _manager.GetTasks()
            .Where(t => t.Task.Enabled && !string.IsNullOrWhiteSpace(t.Task.Hotkey))
            .ToList();

        if (tasks.Count == 0)
        {
            _hotkeyMenu.Items.Add(new MenuItem { Header = Loc.T("暂无快捷键"), IsEnabled = false });
            _hotkeyMenu.Items.Add(new Separator());
            var hint = new MenuItem { Header = Loc.T("在任务编辑中设置…") };
            hint.Click += (_, _) => ShowMain();
            _hotkeyMenu.Items.Add(hint);
            return;
        }

        foreach (var info in tasks)
        {
            var label = info.RunningCount > 0
                ? $"{info.Task.Hotkey}    {info.Task.Name}" +
                  Loc.F("（运行中 {0}/{1}）", info.RunningCount, info.MaxInstances)
                : $"{info.Task.Hotkey}    {info.Task.Name}";
            var item = new MenuItem
            {
                Header = label,
                IsEnabled = info.RunningCount < info.MaxInstances
            };
            var taskId = info.Task.Id;
            var hotkey = info.Task.Hotkey;
            item.Click += (_, _) => _manager.StartTask(taskId, Loc.F("快捷键 {0}", hotkey));
            _hotkeyMenu.Items.Add(item);
        }
    }

    private void ApplyHotkeys()
    {
        if (_exiting || _cleaned) return;

        try
        {
            var tasks = _manager.GetTasks().Select(t => t.Task).ToList();
            var failures = _hotkeys.Apply(tasks);
            if (failures.Count == 0)
            {
                _lastHotkeyFailures = "";
                return;
            }

            var signature = string.Join("\n", failures);
            if (string.Equals(signature, _lastHotkeyFailures, StringComparison.Ordinal)) return;

            _lastHotkeyFailures = signature;
            var detail = string.Join("\n", failures.Take(4));
            if (failures.Count > 4) detail += "\n…";
            ShowBalloon(Loc.T("部分快捷键未生效"), detail, ToolTipIcon.Warning);
        }
        catch
        {
            // 快捷键注册失败不影响任务运行
        }
    }

    private void OnHotkeyPressed(object? sender, HotkeyPressedEventArgs e)
    {
        if (_exiting) return;

        try
        {
            _manager.StartTask(e.TaskId, Loc.F("快捷键 {0}", e.Hotkey));
        }
        catch
        {
            // 忽略单次触发异常
        }
    }

    private void StopAll()
    {
        if (_manager.RunningCount == 0) return;

        var confirmed = Dialogs.Confirm(
            OwnerWindow,
            Loc.T("全部停止"),
            Loc.T("确定要停止所有正在运行的任务吗？"),
            Loc.T("确定"),
            Loc.T("取消"),
            danger: true);

        if (confirmed)
            _manager.StopAll();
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
            Dialogs.Alert(OwnerWindow, "iCmd", Loc.T("无法打开数据目录：\n") + ex.Message, Loc.T("确定"));
        }
    }

    private void ShowSettings()
    {
        if (_exiting) return;

        var window = new SettingsWindow(_settings, _notifications);
        if (Ui.ShowModal(window, OwnerWindow) != true) return;

        ApplyLanguageChange();
        StartMcp(notify: true);
    }

    /// <summary>设置中切换语言后，重建托盘菜单与主窗口，使所有文案立即生效。</summary>
    private void ApplyLanguageChange()
    {
        var target = Loc.Resolve(_settings.Language);
        if (string.Equals(target, Loc.CurrentCode, StringComparison.OrdinalIgnoreCase)) return;

        Loc.SetLanguage(_settings.Language);
        RebuildUi();
    }

    /// <summary>
    /// 主题切换（设置保存或系统深浅色变化）后重建托盘菜单与主窗口，
    /// 使以静态画刷构建的界面立即采用新主题配色。
    /// </summary>
    private void OnThemeApplied()
    {
        Post(RebuildUi);
    }

    private void RebuildUi()
    {
        if (_exiting || _cleaned) return;

        var wasVisible = _main.IsVisible;
        _main.ReallyClose = true;
        _main.Close();
        _main = new MainWindow(_manager);

        RebuildMenu();
        UpdateTrayText();
        if (wasVisible) _main.ShowMainWindow();
    }

    private void ShowNotifications()
    {
        if (_exiting) return;

        var window = new NotificationsWindow(_notifications);
        Ui.ShowModal(window, OwnerWindow);
    }

    private void StartMcp(bool notify)
    {
        try { _mcp?.Dispose(); } catch { }
        _mcp = null;

        if (!_settings.McpEnabled) return;

        var server = new McpServer(_manager, _settings, _notifications);
        try
        {
            server.Start();
            _mcp = server;
        }
        catch (Exception ex)
        {
            server.Dispose();

            if (notify)
            {
                Dialogs.Alert(
                    OwnerWindow,
                    Loc.T("MCP 服务"),
                    Loc.F("MCP 服务启动失败（{0}:{1}）：\n{2}",
                        _settings.McpAddress, _settings.McpPort, ex.Message),
                    Loc.T("确定"));
            }
            else
            {
                ShowBalloon(Loc.T("MCP 服务启动失败"), ex.Message, ToolTipIcon.Warning);
            }
        }
    }

    private void ShowAbout()
    {
        var title = Loc.T("关于 iCmd");
        var win = new FluentWindow();
        Ui.InitWindow(win, title, 460, double.NaN, resizable: false);
        win.SizeToContent = SizeToContent.Height;
        win.Width = 460;

        var body = Ui.CreateShell(win, title, showMinimize: false, showMaximize: false);

        var panel = new StackPanel { Margin = new Thickness(24, 6, 24, 20) };

        panel.Children.Add(new TextBlock
        {
            Text = $"iCmd {AppInfo.Version}",
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Foreground = Ui.TextPrimary
        });

        panel.Children.Add(new TextBlock
        {
            Text = Loc.T("常驻系统托盘的 Windows 后台命令与计划任务管理器。"),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 14,
            LineHeight = 22,
            Margin = new Thickness(0, 8, 0, 10),
            Foreground = Ui.TextPrimary
        });

        foreach (var feature in new[]
        {
            Loc.T("手动运行、固定间隔与每天定时执行"),
            Loc.T("任务可绑定全局快捷键"),
            Loc.T("支持多实例与失败自动重试"),
            Loc.T("无头模式可记录输出日志"),
            Loc.T("内置 MCP 服务，可让 AI 客户端查询与控制任务")
        })
        {
            panel.Children.Add(new TextBlock
            {
                Text = "·  " + feature,
                FontSize = 13,
                LineHeight = 20,
                Foreground = Ui.TextSecondary
            });
        }

        var link = new Hyperlink(new Run(WebsiteUrl)) { Foreground = Ui.Accent };
        link.Click += (_, _) => OpenWebsite(win);
        var linkText = new TextBlock { FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        linkText.Inlines.Add(link);

        var siteRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 14, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        siteRow.Children.Add(new TextBlock
        {
            Text = Loc.T("官网"),
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Ui.TextSecondary,
            Margin = new Thickness(0, 0, 6, 0)
        });
        siteRow.Children.Add(linkText);
        panel.Children.Add(siteRow);

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 22, 0, 0)
        };
        var websiteButton = Ui.Button(Loc.T("打开官网"), SymbolRegular.Globe24, ControlAppearance.Secondary, 36, 110);
        websiteButton.Margin = new Thickness(0, 0, 16, 0);
        websiteButton.Click += (_, _) => OpenWebsite(win);
        var ok = Ui.PrimaryButton(Loc.T("确定"), SymbolRegular.Checkmark24, 36, 96);
        ok.IsDefault = true;
        ok.Click += (_, _) => win.Close();
        footer.Children.Add(websiteButton);
        footer.Children.Add(ok);
        panel.Children.Add(footer);

        body.Children.Add(panel);

        win.Loaded += (_, _) => ok.Focus();
        win.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            win.Close();
        };

        Ui.ShowModal(win, OwnerWindow);
    }

    /// <summary>用系统默认浏览器打开官网；失败时提示原因。</summary>
    private void OpenWebsite(Window owner)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = WebsiteUrl,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Dialogs.Alert(owner, Loc.T("关于 iCmd"), Loc.T("无法打开链接：\n") + ex.Message, Loc.T("确定"));
        }
    }

    private void ExitApp()
    {
        if (_exiting) return;

        var running = _manager.RunningCount;
        if (running > 0)
        {
            var confirmed = Dialogs.Confirm(
                OwnerWindow,
                Loc.T("退出 iCmd"),
                Loc.F("当前有 {0} 个任务正在运行。\n退出 iCmd 将终止这些任务。\n\n确定要退出吗？", running),
                Loc.T("确定"),
                Loc.T("取消"),
                danger: true);

            if (!confirmed) return;
        }

        _exiting = true;
        _statusTimer.Stop();
        _notificationIconTimer.Stop();
        _blinkTimer.Stop();
        _tray.Visible = false;
        _main.ReallyClose = true;
        _main.Close();
        Application.Current.Shutdown();
    }

    private void OnTaskFailed(object? sender, TaskFailedEventArgs e)
    {
        if (!_settings.NotifyOnFailure || !e.Task.NotifyOnFailure) return;

        _notifications.Send(
            NotificationLevel.Normal,
            Loc.F("任务失败 · {0}", e.Task.Name),
            e.Message,
            Loc.T("任务"));
    }

    private void OnTaskSucceeded(object? sender, TaskSucceededEventArgs e)
    {
        if (_exiting || !e.Task.NotifyOnSuccess) return;

        _notifications.Send(
            NotificationLevel.Minor,
            Loc.F("任务完成 · {0}", e.Task.Name),
            Loc.F("命令执行成功，耗时 {0}。", TaskDefinition.FormatDuration(e.DurationMs)),
            Loc.T("任务"));
    }

    private void OnTaskStarting(object? sender, TaskStartingEventArgs e)
    {
        if (_exiting || !e.Task.NotifyBeforeRun) return;

        var message = string.IsNullOrWhiteSpace(e.Task.BeforeRunNotifyMessage)
            ? Loc.T("任务即将开始执行。")
            : e.Task.BeforeRunNotifyMessage;

        _notifications.Send(
            e.Task.BeforeRunNotifyLevel,
            Loc.F("任务即将执行 · {0}", e.Task.Name),
            message,
            Loc.T("任务"));
    }

    private void OnNotificationRequested(NotificationRecord record)
    {
        Post(() => ShowNotificationBalloon(record));
    }

    private void ShowNotificationBalloon(NotificationRecord record)
    {
        if (_exiting) return;

        try
        {
            var persistent = _settings.GetRule(record.Level).Persistent;
            if (persistent)
            {
                _persistentLevel = record.Level;
                _tray.Icon = AppIcons.ForLevel(record.Level);
                UpdateTrayText();
            }
            else if (_persistentLevel == null)
            {
                _tray.Icon = AppIcons.ForLevel(record.Level);
                _tray.Text = Loc.F("iCmd · {0}通知", NotificationLevels.DisplayName(record.Level));
            }

            _tray.ShowBalloonTip(
                6000,
                Truncate(record.Title, 63),
                Truncate(record.Message, 255),
                MapLevelIcon(record.Level));

            _notificationIconTimer.Stop();
            if (!persistent)
                _notificationIconTimer.Start();

            StartTrayBlink(record.Level);
        }
        catch
        {
            // 系统通知不可用时忽略
        }
    }

    /// <summary>通知到达时让托盘图标闪烁；设置中关闭后保持常亮。</summary>
    private void StartTrayBlink(NotificationLevel level)
    {
        if (!_settings.NotificationIconBlink || _exiting) return;

        _blinkLevel = level;
        _blinkRemaining = 10;
        _blinkIconVisible = true;

        try
        {
            _tray.Icon = AppIcons.ForLevel(level);
        }
        catch
        {
            // 托盘图标切换失败不影响通知显示
        }

        _blinkTimer.Stop();
        _blinkTimer.Start();
    }

    private void BlinkTick()
    {
        if (_exiting)
        {
            _blinkTimer.Stop();
            return;
        }

        _blinkIconVisible = !_blinkIconVisible;
        try
        {
            _tray.Icon = _blinkIconVisible
                ? AppIcons.ForLevel(_blinkLevel)
                : AppIcons.Blank;
        }
        catch
        {
            // 托盘图标切换失败时继续计时
        }

        if (--_blinkRemaining > 0) return;

        _blinkTimer.Stop();
        if (_exiting) return;

        try
        {
            _tray.Icon = _persistentLevel is NotificationLevel persistent
                ? AppIcons.ForLevel(persistent)
                : AppIcons.Small;
        }
        catch
        {
            // 托盘图标恢复失败不影响运行
        }
    }

    private void StopTrayBlink()
    {
        _blinkTimer.Stop();
        _blinkRemaining = 0;
    }

    /// <summary>清除常驻在系统托盘的通知标记（图标与提示文字）。</summary>
    private void ClearPersistentNotification()
    {
        StopTrayBlink();
        if (_persistentLevel == null) return;

        _persistentLevel = null;
        _notificationIconTimer.Stop();
        if (_exiting) return;

        try
        {
            _tray.Icon = AppIcons.Small;
        }
        catch
        {
            // 托盘图标恢复失败不影响运行
        }

        UpdateTrayText();
    }

    private void RestoreTrayIcon()
    {
        _notificationIconTimer.Stop();
        StopTrayBlink();
        if (_exiting) return;

        try
        {
            _tray.Icon = _persistentLevel is NotificationLevel persistent
                ? AppIcons.ForLevel(persistent)
                : AppIcons.Small;
        }
        catch
        {
            // 托盘图标恢复失败不影响运行
        }

        UpdateTrayText();
    }

    private static ToolTipIcon MapLevelIcon(NotificationLevel level) => level switch
    {
        NotificationLevel.Urgent => ToolTipIcon.Error,
        NotificationLevel.Normal => ToolTipIcon.Info,
        _ => ToolTipIcon.None
    };

    private static string Truncate(string? value, int maxLength)
    {
        var text = (value ?? "").Trim();
        return text.Length <= maxLength ? text : text[..(maxLength - 1)] + "…";
    }

    private void ShowBalloon(string title, string text, ToolTipIcon icon)
    {
        if (_exiting) return;

        if (!_ui.CheckAccess())
        {
            Post(() => ShowBalloon(title, text, icon));
            return;
        }

        try
        {
            _tray.ShowBalloonTip(5000, title, text, icon);
        }
        catch
        {
            // 系统通知不可用时忽略
        }
    }

    private void UpdateTrayText()
    {
        if (_exiting) return;

        try
        {
            if (_persistentLevel is NotificationLevel persistent)
            {
                _tray.Text = Loc.F("iCmd · {0}通知", NotificationLevels.DisplayName(persistent));
                return;
            }

            var tasks = _manager.GetTasks();
            var running = tasks.Sum(t => t.RunningCount);
            _tray.Text = Loc.F("iCmd · {0} 个实例运行中 / {1} 个任务", running, tasks.Count);
        }
        catch
        {
            // 托盘提示更新失败不影响运行
        }
    }

    private void Post(Action action)
    {
        if (_exiting || _ui.HasShutdownStarted || _ui.HasShutdownFinished) return;

        try
        {
            if (_ui.CheckAccess())
                action();
            else
                _ui.BeginInvoke(action);
        }
        catch (TaskCanceledException)
        {
            // 应用正在退出
        }
        catch (ObjectDisposedException)
        {
            // 应用正在退出
        }
        catch (InvalidOperationException)
        {
            // 调度器已关闭
        }
    }

    private void ActivationLoop()
    {
        while (!_exiting)
        {
            bool signaled;
            try
            {
                signaled = _activateEvent.WaitOne(500);
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            if (!signaled) continue;
            if (_exiting) break;

            Post(ShowMain);
        }
    }

    private void Cleanup()
    {
        if (_cleaned) return;
        _cleaned = true;
        _exiting = true;

        ThemeManager.Applied -= OnThemeApplied;
        ThemeManager.StopWatcher();

        try { _statusTimer.Stop(); } catch { }
        try { _notificationIconTimer.Stop(); } catch { }
        try { _blinkTimer.Stop(); } catch { }
        try { _hotkeys.Dispose(); } catch { }
        try { _activateEvent.Set(); } catch { }
        try { _mcp?.Dispose(); } catch { }
        try { _notifications.Dispose(); } catch { }
        try { _manager.Dispose(); } catch { }
        try
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        catch { }
        try { _menu.IsOpen = false; } catch { }
        try { _menuHost?.Close(); } catch { }
        try
        {
            _main.ReallyClose = true;
            _main.Close();
        }
        catch { }
    }

    public void Dispose()
    {
        Cleanup();
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
