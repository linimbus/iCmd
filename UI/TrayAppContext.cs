using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using iCmd.Core;

namespace iCmd.UI;

public sealed class TrayAppContext : ApplicationContext
{
    private readonly TaskManager _manager;
    private readonly MainForm _main;
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _menu;
    private readonly Control _dispatcher;
    private readonly EventWaitHandle _activateEvent;
    private readonly Thread _activateThread;
    private readonly System.Windows.Forms.Timer _statusTimer;
    private readonly AppSettings _settings;
    private readonly HotkeyManager _hotkeys;

    private ToolStripMenuItem _startupItem = null!;
    private ToolStripMenuItem _notifyItem = null!;
    private ToolStripMenuItem _hotkeyMenu = null!;
    private string _lastHotkeyFailures = "";
    private volatile bool _exiting;
    private bool _cleaned;
    private bool _hiddenHintShown;

    public TrayAppContext(EventWaitHandle activateEvent)
    {
        _activateEvent = activateEvent;

        _dispatcher = new Control();
        _dispatcher.CreateControl();

        _settings = DataStore.LoadSettings();

        _manager = new TaskManager();
        _manager.TaskFailed += OnTaskFailed;
        _manager.Changed += (_, _) => Post(ApplyHotkeys);

        _hotkeys = new HotkeyManager();
        _hotkeys.Pressed += OnHotkeyPressed;

        _main = new MainForm(_manager);
        _main.HiddenToTray += (_, _) =>
        {
            if (_hiddenHintShown) return;
            _hiddenHintShown = true;
            ShowBalloon("iCmd 仍在后台运行", "双击右下角托盘图标可重新打开任务列表。", ToolTipIcon.Info);
        };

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

        _statusTimer = new System.Windows.Forms.Timer { Interval = 1500 };
        _statusTimer.Tick += (_, _) => UpdateTrayText();
        _statusTimer.Start();

        _activateThread = new Thread(ActivationLoop)
        {
            IsBackground = true,
            Name = "iCmd.Activation"
        };
        _activateThread.Start();

        _manager.Start();
        ApplyHotkeys();
        UpdateTrayText();

        if (!string.IsNullOrWhiteSpace(_manager.LoadWarning))
        {
            ShowBalloon("任务配置读取失败", _manager.LoadWarning, ToolTipIcon.Warning);
        }
        else if (_settings.ShowStartupHint)
        {
            ShowBalloon("iCmd 正在后台运行", "双击托盘图标打开任务列表，右键可添加命令。", ToolTipIcon.Info);
            _settings.ShowStartupHint = false;
            DataStore.SaveSettings(_settings);
        }
    }

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            ShowCheckMargin = true,
            Font = Theme.Body
        };

        var open = new ToolStripMenuItem("打开任务列表") { Font = Theme.BodyBold };
        open.Click += (_, _) => ShowMain();

        var add = new ToolStripMenuItem("添加任务…");
        add.Click += (_, _) => AddTaskFromTray();

        var startAll = new ToolStripMenuItem("全部启动");
        startAll.Click += (_, _) => _manager.StartAll();

        var stopAll = new ToolStripMenuItem("全部停止");
        stopAll.Click += (_, _) => StopAll();

        _hotkeyMenu = new ToolStripMenuItem("快捷键");
        _hotkeyMenu.DropDownOpening += (_, _) => RebuildHotkeyMenu();

        _startupItem = new ToolStripMenuItem("开机自启动")
        {
            CheckOnClick = true,
            Checked = StartupManager.IsEnabled()
        };
        _startupItem.Click += (_, _) =>
        {
            var desired = _startupItem.Checked;
            if (StartupManager.SetEnabled(desired)) return;

            _startupItem.Checked = !desired;
            MessageBox.Show(
                OwnerWindow,
                "无法修改开机启动项。\n\n请确认当前用户有写入注册表 HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run 的权限。",
                "iCmd",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        };

        _notifyItem = new ToolStripMenuItem("任务失败时通知")
        {
            CheckOnClick = true,
            Checked = _settings.NotifyOnFailure
        };
        _notifyItem.Click += (_, _) =>
        {
            _settings.NotifyOnFailure = _notifyItem.Checked;
            DataStore.SaveSettings(_settings);
        };

        var openData = new ToolStripMenuItem("打开数据目录");
        openData.Click += (_, _) => OpenDataDirectory();

        var about = new ToolStripMenuItem("关于 iCmd");
        about.Click += (_, _) => ShowAbout();

        var exit = new ToolStripMenuItem("退出");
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
            _startupItem,
            _notifyItem,
            new ToolStripSeparator(),
            openData,
            about,
            new ToolStripSeparator(),
            exit
        });

        menu.Opening += (_, _) =>
        {
            _startupItem.Checked = StartupManager.IsEnabled();
            _notifyItem.Checked = _settings.NotifyOnFailure;
        };

        return menu;
    }

    private IWin32Window? OwnerWindow => _main.Visible ? _main : null;

    private void ShowMain()
    {
        if (_exiting) return;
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
            _hotkeyMenu.DropDownItems.Add(new ToolStripMenuItem("暂无快捷键") { Enabled = false });
            _hotkeyMenu.DropDownItems.Add(new ToolStripSeparator());
            var hint = new ToolStripMenuItem("在任务编辑中设置…");
            hint.Click += (_, _) => ShowMain();
            _hotkeyMenu.DropDownItems.Add(hint);
            return;
        }

        foreach (var info in tasks)
        {
            var label = info.RunningCount > 0
                ? $"{info.Task.Hotkey}    {info.Task.Name}（运行中 {info.RunningCount}/{info.MaxInstances}）"
                : $"{info.Task.Hotkey}    {info.Task.Name}";
            var item = new ToolStripMenuItem(label)
            {
                Enabled = info.RunningCount < info.MaxInstances
            };
            var taskId = info.Task.Id;
            var hotkey = info.Task.Hotkey;
            item.Click += (_, _) => _manager.StartTask(taskId, $"快捷键 {hotkey}");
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
            ShowBalloon("部分快捷键未生效", detail, ToolTipIcon.Warning);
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
            _manager.StartTask(e.TaskId, $"快捷键 {e.Hotkey}");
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
            "确定要停止所有正在运行的任务吗？",
            "全部停止",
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
            MessageBox.Show(OwnerWindow, "无法打开数据目录：\n" + ex.Message, "iCmd",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ShowAbout()
    {
        var version = typeof(TrayAppContext).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        var text =
            $"iCmd {version}\n\n" +
            "轻量、无任务栏的 Windows 后台命令与计划任务管理器。\n\n" +
            $"数据目录：{DataStore.Root}\n\n" +
            "双击托盘图标可打开任务列表。";

        MessageBox.Show(OwnerWindow, text, "关于 iCmd",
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
                $"当前有 {running} 个任务正在运行。\n退出 iCmd 将终止这些任务。\n\n确定要退出吗？",
                "退出 iCmd",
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

        ShowBalloon($"任务失败 · {e.Task.Name}", e.Message, ToolTipIcon.Warning);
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
            var tasks = _manager.GetTasks();
            var running = tasks.Sum(t => t.RunningCount);
            _tray.Text = $"iCmd · {running} 个实例运行中 / {tasks.Count} 个任务";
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
        try { _hotkeys.Dispose(); } catch { }
        try { _activateEvent.Set(); } catch { }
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
