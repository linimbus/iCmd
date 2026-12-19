using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using iCmd.Core;

namespace iCmd.UI;

public sealed class TrayAppContext : ApplicationContext
{
    private readonly TaskManager _manager;
    private readonly NotifyIcon _tray;
    private readonly Control _dispatcher;
    private readonly EventWaitHandle _activateEvent;
    private readonly Thread _activateThread;
    private readonly System.Windows.Forms.Timer _statusTimer;
    private readonly AppSettings _settings;
    private readonly HotkeyManager _hotkeys;
    private readonly NotificationService _notifications;
    private readonly System.Windows.Forms.Timer _notificationIconTimer;
    private readonly System.Windows.Forms.Timer _blinkTimer;

    private MainForm _main;
    private ContextMenuStrip _menu;
    private McpServer? _mcp;

    private ToolStripMenuItem _hotkeyMenu = null!;
    private ToolStripMenuItem _clearNotificationItem = null!;
    private NotificationLevel? _persistentLevel;
    private NotificationLevel _blinkLevel = NotificationLevel.Normal;
    private bool _blinkIconVisible = true;
    private int _blinkRemaining;
    private string _lastHotkeyFailures = "";
    private volatile bool _exiting;
    private bool _cleaned;

    public TrayAppContext(EventWaitHandle activateEvent)
    {
        _activateEvent = activateEvent;

        _dispatcher = new Control();
        _dispatcher.CreateControl();

        _settings = DataStore.LoadSettings();

        _notifications = new NotificationService(_settings);
        _notifications.DisplayRequested += OnNotificationRequested;

        _manager = new TaskManager();
        _manager.TaskFailed += OnTaskFailed;
        _manager.TaskSucceeded += OnTaskSucceeded;
        _manager.TaskStarting += OnTaskStarting;
        _manager.Changed += (_, _) => Post(ApplyHotkeys);

        _hotkeys = new HotkeyManager();
        _hotkeys.Pressed += OnHotkeyPressed;

        _main = new MainForm(_manager);

        _menu = BuildMenu();
        _tray = new NotifyIcon
        {
            Icon = AppIcons.Small,
            Text = "iCmd",
            Visible = true,
            ContextMenuStrip = _menu
        };
        _tray.DoubleClick += (_, _) => ShowMain();
        _tray.BalloonTipClicked += (_, _) => ShowMain();

        // 最小化/关闭到托盘时不弹出提示通知。

        _statusTimer = new System.Windows.Forms.Timer { Interval = 1500 };
        _statusTimer.Tick += (_, _) => UpdateTrayText();
        _statusTimer.Start();

        _notificationIconTimer = new System.Windows.Forms.Timer { Interval = 7000 };
        _notificationIconTimer.Tick += (_, _) => RestoreTrayIcon();

        _blinkTimer = new System.Windows.Forms.Timer { Interval = 450 };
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

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            ShowCheckMargin = false,
            Font = Theme.Body
        };

        var open = new ToolStripMenuItem(Loc.T("打开任务列表")) { Font = Theme.BodyBold };
        open.Click += (_, _) => ShowMain();

        var add = new ToolStripMenuItem(Loc.T("添加任务…"));
        add.Click += (_, _) => AddTaskFromTray();

        var startAll = new ToolStripMenuItem(Loc.T("全部启动"));
        startAll.Click += (_, _) => _manager.StartAll();

        var stopAll = new ToolStripMenuItem(Loc.T("全部停止"));
        stopAll.Click += (_, _) => StopAll();

        _hotkeyMenu = new ToolStripMenuItem(Loc.T("快捷键"));
        _hotkeyMenu.DropDownOpening += (_, _) => RebuildHotkeyMenu();

        var settings = new ToolStripMenuItem(Loc.T("设置…"));
        settings.Click += (_, _) => ShowSettings();

        var notifications = new ToolStripMenuItem(Loc.T("通知记录…"));
        notifications.Click += (_, _) => ShowNotifications();

        _clearNotificationItem = new ToolStripMenuItem(Loc.T("清除常驻通知"))
        {
            Enabled = _persistentLevel != null
        };
        _clearNotificationItem.Click += (_, _) => ClearPersistentNotification();

        var openData = new ToolStripMenuItem(Loc.T("打开数据目录"));
        openData.Click += (_, _) => OpenDataDirectory();

        var about = new ToolStripMenuItem(Loc.T("关于 iCmd"));
        about.Click += (_, _) => ShowAbout();

        var exit = new ToolStripMenuItem(Loc.T("退出"));
        exit.Click += (_, _) => ExitApp();

        menu.Items.AddRange(new ToolStripItem[]
        {
            open,
            add,
            new ToolStripSeparator(),
            startAll,
            stopAll,
            _hotkeyMenu,
            new ToolStripSeparator(),
            settings,
            notifications,
            _clearNotificationItem,
            openData,
            about,
            new ToolStripSeparator(),
            exit
        });

        menu.Opening += (_, _) =>
        {
            _clearNotificationItem.Enabled = _persistentLevel != null;
        };

        return menu;
    }

    private IWin32Window? OwnerWindow => _main.Visible ? _main : null;

    private void ShowMain()
    {
        if (_exiting) return;
        ClearPersistentNotification();
        _main.ShowMainWindow();
    }

    private void AddTaskFromTray()
    {
        using var editor = new TaskEditorForm(null, UsedHotkeys());
        var owner = OwnerWindow;
        var result = owner == null ? editor.ShowDialog() : editor.ShowDialog(owner);
        if (result != DialogResult.OK || editor.Result == null) return;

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
        _hotkeyMenu.DropDownItems.Clear();

        var tasks = _manager.GetTasks()
            .Where(t => t.Task.Enabled && !string.IsNullOrWhiteSpace(t.Task.Hotkey))
            .ToList();

        if (tasks.Count == 0)
        {
            _hotkeyMenu.DropDownItems.Add(new ToolStripMenuItem(Loc.T("暂无快捷键")) { Enabled = false });
            _hotkeyMenu.DropDownItems.Add(new ToolStripSeparator());
            var hint = new ToolStripMenuItem(Loc.T("在任务编辑中设置…"));
            hint.Click += (_, _) => ShowMain();
            _hotkeyMenu.DropDownItems.Add(hint);
            return;
        }

        foreach (var info in tasks)
        {
            var label = info.RunningCount > 0
                ? $"{info.Task.Hotkey}    {info.Task.Name}" +
                  Loc.F("（运行中 {0}/{1}）", info.RunningCount, info.MaxInstances)
                : $"{info.Task.Hotkey}    {info.Task.Name}";
            var item = new ToolStripMenuItem(label)
            {
                Enabled = info.RunningCount < info.MaxInstances
            };
            var taskId = info.Task.Id;
            var hotkey = info.Task.Hotkey;
            item.Click += (_, _) => _manager.StartTask(taskId, Loc.F("快捷键 {0}", hotkey));
            _hotkeyMenu.DropDownItems.Add(item);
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

        var result = MessageBox.Show(
            OwnerWindow,
            Loc.T("确定要停止所有正在运行的任务吗？"),
            Loc.T("全部停止"),
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2);

        if (result == DialogResult.Yes)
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
            MessageBox.Show(OwnerWindow, Loc.T("无法打开数据目录：\n") + ex.Message, "iCmd",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ShowSettings()
    {
        using var form = new SettingsForm(_settings, _notifications);
        var owner = OwnerWindow;
        var result = owner == null ? form.ShowDialog() : form.ShowDialog(owner);
        if (result != DialogResult.OK) return;

        ApplyLanguageChange();
        StartMcp(notify: true);
    }

    /// <summary>设置中切换语言后，重建托盘菜单与主窗口，使所有文案立即生效。</summary>
    private void ApplyLanguageChange()
    {
        var target = Loc.Resolve(_settings.Language);
        if (string.Equals(target, Loc.CurrentCode, StringComparison.OrdinalIgnoreCase)) return;

        Loc.SetLanguage(_settings.Language);
        Theme.ApplyLanguage();

        var wasVisible = _main.Visible;
        _main.ReallyClose = true;
        _main.Hide();
        _main.Dispose();
        _main = new MainForm(_manager);

        var oldMenu = _menu;
        _menu = BuildMenu();
        _tray.ContextMenuStrip = _menu;
        oldMenu.Dispose();

        UpdateTrayText();
        if (wasVisible) _main.ShowMainWindow();
    }

    private void ShowNotifications()
    {
        if (_exiting) return;

        using var form = new NotificationsForm(_notifications);
        var owner = OwnerWindow;
        if (owner == null) form.ShowDialog();
        else form.ShowDialog(owner);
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
                MessageBox.Show(
                    OwnerWindow,
                    Loc.F("MCP 服务启动失败（{0}:{1}）：\n{2}",
                        _settings.McpAddress, _settings.McpPort, ex.Message),
                    Loc.T("MCP 服务"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
            else
            {
                ShowBalloon(Loc.T("MCP 服务启动失败"), ex.Message, ToolTipIcon.Warning);
            }
        }
    }

    private void ShowAbout()
    {
        var text =
            $"iCmd {AppInfo.Version}\n\n" +
            Loc.T("轻量、无任务栏的 Windows 后台命令与计划任务管理器。") + "\n\n" +
            Loc.F("数据目录：{0}", DataStore.Root) + "\n\n" +
            Loc.T("双击托盘图标可打开任务列表。");

        MessageBox.Show(OwnerWindow, text, Loc.T("关于 iCmd"),
            MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void ExitApp()
    {
        if (_exiting) return;

        var running = _manager.RunningCount;
        if (running > 0)
        {
            var result = MessageBox.Show(
                OwnerWindow,
                Loc.F("当前有 {0} 个任务正在运行。\n退出 iCmd 将终止这些任务。\n\n确定要退出吗？", running),
                Loc.T("退出 iCmd"),
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);

            if (result != DialogResult.Yes) return;
        }

        _exiting = true;
        _statusTimer.Stop();
        _tray.Visible = false;
        _main.ReallyClose = true;
        _main.Close();
        ExitThread();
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

        if (_dispatcher.InvokeRequired)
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
        if (_exiting || _dispatcher.IsDisposed) return;

        try
        {
            if (_dispatcher.InvokeRequired)
                _dispatcher.BeginInvoke(action);
            else
                action();
        }
        catch (ObjectDisposedException)
        {
            // 应用正在退出
        }
        catch (InvalidOperationException)
        {
            // 窗口句柄已销毁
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

        try { _statusTimer.Stop(); } catch { }
        try { _notificationIconTimer.Stop(); _notificationIconTimer.Dispose(); } catch { }
        try { _blinkTimer.Stop(); _blinkTimer.Dispose(); } catch { }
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
        try { _menu.Dispose(); } catch { }
        try { _main.Dispose(); } catch { }
        try { _dispatcher.Dispose(); } catch { }
    }

    protected override void ExitThreadCore()
    {
        Cleanup();
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Cleanup();
        base.Dispose(disposing);
    }
}
