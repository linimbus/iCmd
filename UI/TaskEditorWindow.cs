using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using iCmd.Core;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using RadioButton = System.Windows.Controls.RadioButton;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;
using WinForms = System.Windows.Forms;

namespace iCmd.UI;

/// <summary>任务编辑窗口：Fluent 卡片分组的表单，支持计划、运行方式、重试、多实例、通知与快捷键捕获。</summary>
public sealed class TaskEditorWindow : FluentWindow
{
    private readonly TaskDefinition _source;
    private readonly bool _isNew;
    private readonly HashSet<string> _usedHotkeys;

    private TextBox _nameBox = null!;
    private TextBox _fileBox = null!;
    private TextBox _argsBox = null!;
    private TextBox _dirBox = null!;
    private ComboBox _scheduleCombo = null!;
    private ComboBox _unitCombo = null!;
    private ComboBox _encodingCombo = null!;
    private NumberBox _intervalValue = null!;
    private NumberBox _timeoutValue = null!;
    private TimeField _dailyPicker = null!;
    private CheckBox _enabledCheck = null!;
    private CheckBox _startupCheck = null!;
    private CheckBox _captureCheck = null!;
    private CheckBox _multiInstanceCheck = null!;
    private NumberBox _maxInstancesValue = null!;
    private TextBlock _multiInstanceHint = null!;
    private CheckBox _retryCheck = null!;
    private NumberBox _retryIntervalValue = null!;
    private TextBlock _retryHint = null!;
    private CheckBox _notifyCheck = null!;
    private CheckBox _successNotifyCheck = null!;
    private TextBlock _notifyHint = null!;
    private CheckBox _beforeNotifyCheck = null!;
    private ComboBox _beforeNotifyLevel = null!;
    private TextBox _beforeNotifyMessage = null!;
    private TextBlock _beforeNotifyHint = null!;
    private FrameworkElement _intervalGroup = null!;
    private FrameworkElement _dailyGroup = null!;
    private TextBlock _errorLabel = null!;
    private Button _saveButton = null!;
    private RadioButton _headlessRadio = null!;
    private RadioButton _headedRadio = null!;
    private TextBlock _modeHint = null!;
    private TextBox _hotkeyBox = null!;
    private TextBlock _hotkeyHint = null!;
    private ScrollViewer _scroll = null!;

    public TaskDefinition? Result { get; private set; }

    public TaskEditorWindow(TaskDefinition? existing, IEnumerable<string>? usedHotkeys = null)
    {
        _source = existing?.Clone() ?? new TaskDefinition();
        _isNew = existing == null;
        _usedHotkeys = BuildUsedHotkeys(usedHotkeys);

        var title = Loc.T(_isNew ? "添加任务" : "编辑任务");
        Ui.InitWindow(this, title, 760, 700, minWidth: 620, minHeight: 540);
        BuildUi(title);
        LoadValues();
        UpdateScheduleVisibility();
        UpdateEncodingEnabled();
        UpdateMultiInstanceEnabled();
        UpdateRetryEnabled();
        UpdateNotifyHint();
    }

    private void BuildUi(string title)
    {
        var body = Ui.CreateShell(this, title, showMinimize: false, showMaximize: false);
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var stack = new StackPanel { Margin = new Thickness(20, 6, 20, 6) };
        stack.Children.Add(BuildBasicGroup());
        stack.Children.Add(BuildScheduleGroup());
        stack.Children.Add(BuildRunOptionsGroup());
        stack.Children.Add(BuildRetryGroup());
        stack.Children.Add(BuildMultiInstanceGroup());
        stack.Children.Add(BuildNotifyGroup());
        stack.Children.Add(BuildBeforeNotifyGroup());

        _errorLabel = new TextBlock
        {
            Text = "",
            Foreground = Ui.CriticalText,
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(4, 0, 4, 10),
            Visibility = Visibility.Collapsed
        };
        stack.Children.Add(_errorLabel);

        _scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = stack,
            Focusable = false
        };
        Grid.SetRow(_scroll, 0);
        body.Children.Add(_scroll);

        var footerHost = new Border
        {
            Padding = new Thickness(20, 10, 20, 14)
        };
        var footer = BuildFooter();
        footer.HorizontalAlignment = HorizontalAlignment.Right;
        footerHost.Child = footer;
        Grid.SetRow(footerHost, 1);
        body.Children.Add(footerHost);
    }

    private static FrameworkElement Inline(string? label, params FrameworkElement[] controls)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };

        if (!string.IsNullOrEmpty(label))
        {
            panel.Children.Add(new TextBlock
            {
                Text = label,
                Width = 146,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Ui.TextSecondary
            });
        }

        for (var i = 0; i < controls.Length; i++)
        {
            var control = controls[i];
            control.VerticalAlignment = VerticalAlignment.Center;
            if (i < controls.Length - 1)
                control.Margin = new Thickness(0, 0, 8, 0);
            panel.Children.Add(control);
        }

        return panel;
    }

    private static TextBlock UnitLabel(string text) => new()
    {
        Text = text,
        Foreground = Ui.TextSecondary,
        VerticalAlignment = VerticalAlignment.Center
    };

    private FrameworkElement BuildBasicGroup()
    {
        _nameBox = Ui.Input();
        _fileBox = Ui.Input();
        _argsBox = Ui.Input();
        _dirBox = Ui.Input();

        var form = new FormGrid();
        form.Row(Loc.T("任务名称"), _nameBox);
        form.Row(Loc.T("命令 / 可执行文件"),
            Ui.BrowseRow(_fileBox, Loc.T("浏览…"), BrowseFile));
        form.Row(Loc.T("命令参数"), _argsBox);
        form.Row(Loc.T("工作目录"),
            Ui.BrowseRow(_dirBox, Loc.T("选择…"), BrowseDirectory));
        return Ui.GroupCard(Loc.T("基本"), form.Root);
    }

    private FrameworkElement BuildScheduleGroup()
    {
        _scheduleCombo = Ui.Combo(new[]
        {
            Loc.T("手动运行"), Loc.T("固定间隔"), Loc.T("每天定时")
        });
        _scheduleCombo.SelectedIndex = 0;
        _scheduleCombo.SelectionChanged += (_, _) => UpdateScheduleVisibility();

        _intervalValue = Ui.NumberBox(1, 100000, 5, width: 120);
        _unitCombo = Ui.Combo(new[] { Loc.T("秒"), Loc.T("分钟"), Loc.T("小时") }, width: 96);
        _unitCombo.SelectedIndex = 1;

        var intervalRow = Inline(
            Loc.T("执行间隔"),
            _intervalValue,
            _unitCombo,
            UnitLabel(Loc.T("执行一次")));
        _intervalGroup = intervalRow;

        _dailyPicker = new TimeField(new TimeSpan(9, 0, 0));
        var dailyRow = Inline(
            Loc.T("执行时间"),
            _dailyPicker,
            UnitLabel(Loc.T("每天在此时执行")));
        _dailyGroup = dailyRow;

        _startupCheck = Ui.CheckBox(Loc.T("iCmd 启动时立即运行一次"));

        _hotkeyBox = new TextBox
        {
            Width = 220,
            Height = 34,
            IsReadOnly = true,
            TextAlignment = TextAlignment.Center,
            PlaceholderText = Loc.T("未设置"),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        _hotkeyBox.PreviewKeyDown += HotkeyBox_PreviewKeyDown;

        var clearHotkey = Ui.Button(Loc.T("清除"), null, ControlAppearance.Secondary, 34, 72);
        clearHotkey.Margin = new Thickness(8, 0, 0, 0);
        clearHotkey.Click += (_, _) =>
        {
            _hotkeyBox.Text = "";
            SetHotkeyHint(Loc.T("点击输入框后按下组合键，例如 Ctrl+Alt+1"));
        };

        var hotkeyRow = new StackPanel { Orientation = Orientation.Horizontal };
        hotkeyRow.Children.Add(_hotkeyBox);
        hotkeyRow.Children.Add(clearHotkey);

        _hotkeyHint = new TextBlock
        {
            Text = Loc.T("点击输入框后按下组合键，例如 Ctrl+Alt+1"),
            Foreground = Ui.TextSecondary,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0)
        };

        var hotkeyPanel = new StackPanel();
        hotkeyPanel.Children.Add(hotkeyRow);
        hotkeyPanel.Children.Add(_hotkeyHint);

        var form = new FormGrid();
        form.Row(Loc.T("计划方式"), _scheduleCombo);
        form.Wide(_intervalGroup);
        form.Wide(_dailyGroup);
        form.Wide(_startupCheck);
        form.Row(Loc.T("全局快捷键（可选）"), hotkeyPanel);
        return Ui.GroupCard(Loc.T("执行计划"), form.Root);
    }

    private FrameworkElement BuildRunOptionsGroup()
    {
        _headlessRadio = new RadioButton
        {
            Content = Loc.T("无头（隐藏窗口）"),
            GroupName = "RunMode",
            IsChecked = true,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 20, 0)
        };
        _headedRadio = new RadioButton
        {
            Content = Loc.T("有头（显示程序窗口）"),
            GroupName = "RunMode",
            VerticalAlignment = VerticalAlignment.Center
        };
        _headlessRadio.Checked += (_, _) => UpdateRunMode();
        _headedRadio.Checked += (_, _) => UpdateRunMode();

        var modeRow = new StackPanel { Orientation = Orientation.Horizontal };
        modeRow.Children.Add(_headlessRadio);
        modeRow.Children.Add(_headedRadio);

        _modeHint = Ui.Hint(Loc.T("无头：不显示窗口，可把输出写入日志；有头：显示程序窗口，不捕获输出。"));

        _enabledCheck = Ui.CheckBox(Loc.T("启用任务"));
        _enabledCheck.Margin = new Thickness(0, 0, 22, 0);
        _captureCheck = Ui.CheckBox(Loc.T("记录输出日志"));
        _captureCheck.Checked += (_, _) => UpdateEncodingEnabled();
        _captureCheck.Unchecked += (_, _) => UpdateEncodingEnabled();

        var checksRow = new StackPanel { Orientation = Orientation.Horizontal };
        checksRow.Children.Add(_enabledCheck);
        checksRow.Children.Add(_captureCheck);

        _encodingCombo = Ui.Combo(new object[]
        {
            new EncodingChoice("UTF-8", OutputEncodingKinds.Utf8),
            new EncodingChoice(Loc.T("GB18030 / GBK（中文控制台）"), OutputEncodingKinds.Gb18030),
            new EncodingChoice(Loc.T("系统 ANSI"), OutputEncodingKinds.System)
        });

        _timeoutValue = Ui.NumberBox(0, 10080, 0, width: 110);
        var timeoutRow = Inline(Loc.T("超时停止"), _timeoutValue, UnitLabel(Loc.T("分钟（0 = 不限制）")));

        var form = new FormGrid();
        form.Row(Loc.T("运行方式"), modeRow);
        form.Wide(_modeHint);
        form.Wide(checksRow);
        form.Row(Loc.T("日志编码"), _encodingCombo);
        form.Wide(timeoutRow);
        return Ui.GroupCard(Loc.T("运行选项"), form.Root);
    }

    private FrameworkElement BuildRetryGroup()
    {
        _retryCheck = Ui.CheckBox(Loc.T("失败后自动重试"));
        _retryCheck.Margin = new Thickness(0, 0, 20, 0);
        _retryCheck.Checked += (_, _) => UpdateRetryEnabled();
        _retryCheck.Unchecked += (_, _) => UpdateRetryEnabled();

        _retryIntervalValue = Ui.NumberBox(1, 3600, 5, width: 110);

        var retryRow = Inline(
            null,
            _retryCheck,
            UnitLabel(Loc.T("重试间隔")),
            _retryIntervalValue,
            UnitLabel(Loc.T("秒（1–3600）")));
        retryRow.Margin = new Thickness(0);

        _retryHint = Ui.Hint(Loc.T("进程异常退出、超时或启动失败后，按此间隔自动重试；手动停止会取消待执行的重试。"));

        var form = new FormGrid();
        form.Wide(retryRow);
        form.Wide(_retryHint);
        return Ui.GroupCard(Loc.T("失败重试"), form.Root);
    }

    private FrameworkElement BuildMultiInstanceGroup()
    {
        _multiInstanceCheck = Ui.CheckBox(Loc.T("允许多实例同时运行"));
        _multiInstanceCheck.Margin = new Thickness(0, 0, 20, 0);
        _multiInstanceCheck.Checked += (_, _) => UpdateMultiInstanceEnabled();
        _multiInstanceCheck.Unchecked += (_, _) => UpdateMultiInstanceEnabled();

        _maxInstancesValue = Ui.NumberBox(1, 99, 3, width: 96);

        var multiRow = Inline(
            null,
            _multiInstanceCheck,
            UnitLabel(Loc.T("最大实例数")),
            _maxInstancesValue,
            UnitLabel(Loc.T("（1–99）")));

        _multiInstanceHint = Ui.Hint(Loc.T("启用后，手动启动、快捷键或计划触发可同时运行多个进程，达到上限后不再启动。"));

        var form = new FormGrid();
        form.Wide(multiRow);
        form.Wide(_multiInstanceHint);
        return Ui.GroupCard(Loc.T("多实例"), form.Root);
    }

    private FrameworkElement BuildNotifyGroup()
    {
        _notifyCheck = Ui.CheckBox(Loc.T("任务失败时通知"));
        _notifyCheck.Checked += (_, _) => UpdateNotifyHint();
        _notifyCheck.Unchecked += (_, _) => UpdateNotifyHint();
        _successNotifyCheck = Ui.CheckBox(Loc.T("任务成功时通知"));
        _notifyHint = Ui.Hint(Loc.T("失败通知受托盘全局开关控制；成功通知仅在退出码为 0 时弹出，可在设置中按级别屏蔽或限制时间段。"));

        var form = new FormGrid();
        form.Wide(_notifyCheck);
        form.Wide(_successNotifyCheck);
        form.Wide(_notifyHint);
        return Ui.GroupCard(Loc.T("通知"), form.Root);
    }

    private FrameworkElement BuildBeforeNotifyGroup()
    {
        _beforeNotifyCheck = Ui.CheckBox(Loc.T("任务执行前发送通知"));
        _beforeNotifyCheck.Checked += (_, _) => UpdateBeforeNotifyEnabled();
        _beforeNotifyCheck.Unchecked += (_, _) => UpdateBeforeNotifyEnabled();

        _beforeNotifyLevel = Ui.Combo(new[]
        {
            NotificationLevels.DisplayName(NotificationLevel.Minor),
            NotificationLevels.DisplayName(NotificationLevel.Normal),
            NotificationLevels.DisplayName(NotificationLevel.Urgent)
        });
        _beforeNotifyLevel.SelectedIndex = 1;

        _beforeNotifyMessage = new TextBox
        {
            Height = 68,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalContentAlignment = VerticalAlignment.Top,
            Padding = new Thickness(8, 6, 8, 6)
        };

        _beforeNotifyHint = Ui.Hint(Loc.T("在进程启动前发送系统通知，通知标题包含任务名称；内容留空时使用默认文案。通知级别同样受设置中的级别与时间段规则控制。"));

        var form = new FormGrid();
        form.Wide(_beforeNotifyCheck);
        form.Row(Loc.T("通知级别"), _beforeNotifyLevel);
        form.Row(Loc.T("通知内容"), _beforeNotifyMessage);
        form.Wide(_beforeNotifyHint);
        return Ui.GroupCard(Loc.T("执行前通知"), form.Root);
    }

    private StackPanel BuildFooter()
    {
        _saveButton = Ui.PrimaryButton(Loc.T("保存"), SymbolRegular.Save24, 36, 96);
        _saveButton.IsDefault = true;
        _saveButton.Click += (_, _) => SaveTask();

        var cancel = Ui.Button(Loc.T("取消"), null, ControlAppearance.Secondary, 36, 96);
        cancel.IsCancel = true;
        cancel.Click += (_, _) => Ui.CloseDialog(this, false);

        return Ui.Footer(_saveButton, cancel);
    }

    private void LoadValues()
    {
        _nameBox.Text = _source.Name;
        _fileBox.Text = _source.FileName;
        _argsBox.Text = _source.Arguments;
        _dirBox.Text = _source.WorkingDirectory;

        _enabledCheck.IsChecked = _source.Enabled;
        _startupCheck.IsChecked = _source.RunOnStartup;
        _headlessRadio.IsChecked = _source.Headless;
        _headedRadio.IsChecked = !_source.Headless;
        _captureCheck.IsChecked = _source.CaptureOutput;
        _multiInstanceCheck.IsChecked = _source.AllowMultipleInstances;
        _maxInstancesValue.Value = Math.Clamp(
            _source.MaxInstances < 1 ? 3 : _source.MaxInstances,
            _maxInstancesValue.Minimum,
            _maxInstancesValue.Maximum);

        _retryCheck.IsChecked = _source.RetryOnFailure;
        _retryIntervalValue.Value = Math.Clamp(
            _source.RetryIntervalSeconds < 1 ? 5 : _source.RetryIntervalSeconds,
            _retryIntervalValue.Minimum,
            _retryIntervalValue.Maximum);
        _notifyCheck.IsChecked = _source.NotifyOnFailure;
        _successNotifyCheck.IsChecked = _source.NotifyOnSuccess;

        _hotkeyBox.Text = string.IsNullOrWhiteSpace(_source.Hotkey)
            ? ""
            : Hotkeys.Normalize(_source.Hotkey);
        if (_hotkeyBox.Text.Length > 0)
            SetHotkeyHint(Loc.T("按 Backspace 或点击“清除”可移除"));

        _scheduleCombo.SelectedIndex = (int)_source.Schedule;

        var seconds = Math.Max(1, _source.IntervalSeconds);
        var unit = 0;
        double display = seconds;
        if (seconds >= 3600 && seconds % 3600 == 0)
        {
            unit = 2;
            display = seconds / 3600.0;
        }
        else if (seconds >= 60 && seconds % 60 == 0)
        {
            unit = 1;
            display = seconds / 60.0;
        }

        if (display > _intervalValue.Maximum)
        {
            unit = 0;
            display = Math.Min(seconds, _intervalValue.Maximum);
        }

        _unitCombo.SelectedIndex = unit;
        _intervalValue.Value = Math.Clamp(display, _intervalValue.Minimum, _intervalValue.Maximum);

        _dailyPicker.Value = TaskDefinition.TryParseDailyTime(_source.DailyTime, out var time)
            ? time
            : new TimeSpan(9, 0, 0);

        _timeoutValue.Value = Math.Clamp(
            Math.Ceiling(_source.TimeoutSeconds / 60.0),
            _timeoutValue.Minimum,
            _timeoutValue.Maximum);

        var encodingIndex = 0;
        for (var i = 0; i < _encodingCombo.Items.Count; i++)
        {
            if (_encodingCombo.Items[i] is EncodingChoice choice &&
                string.Equals(choice.Value, _source.OutputEncoding, StringComparison.OrdinalIgnoreCase))
            {
                encodingIndex = i;
                break;
            }
        }

        _encodingCombo.SelectedIndex = encodingIndex;

        _beforeNotifyCheck.IsChecked = _source.NotifyBeforeRun;
        _beforeNotifyLevel.SelectedIndex = Math.Clamp((int)_source.BeforeRunNotifyLevel, 0, 2);
        _beforeNotifyMessage.Text = _source.BeforeRunNotifyMessage;
        UpdateBeforeNotifyEnabled();

        UpdateRunMode();
        UpdateMultiInstanceEnabled();
        UpdateRetryEnabled();
        UpdateNotifyHint();
    }

    private void UpdateBeforeNotifyEnabled()
    {
        if (_beforeNotifyLevel == null || _beforeNotifyMessage == null) return;

        var enabled = _beforeNotifyCheck.IsChecked == true;
        _beforeNotifyLevel.IsEnabled = enabled;
        _beforeNotifyMessage.IsEnabled = enabled;
    }

    private void UpdateScheduleVisibility()
    {
        if (_intervalGroup == null || _dailyGroup == null) return;

        var schedule = (ScheduleKind)Math.Max(0, _scheduleCombo.SelectedIndex);
        _intervalGroup.Visibility = schedule == ScheduleKind.Interval ? Visibility.Visible : Visibility.Collapsed;
        _dailyGroup.Visibility = schedule == ScheduleKind.Daily ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateRunMode()
    {
        if (_headlessRadio == null || _captureCheck == null) return;

        var headless = _headlessRadio.IsChecked == true;
        _captureCheck.IsEnabled = headless;
        if (!headless && _captureCheck.IsChecked == true)
            _captureCheck.IsChecked = false;

        UpdateEncodingEnabled();
    }

    private void UpdateEncodingEnabled()
    {
        if (_encodingCombo == null) return;
        _encodingCombo.IsEnabled = _headlessRadio.IsChecked == true && _captureCheck.IsChecked == true;
    }

    private void UpdateMultiInstanceEnabled()
    {
        if (_maxInstancesValue == null) return;

        var enabled = _multiInstanceCheck.IsChecked == true;
        _maxInstancesValue.IsEnabled = enabled;
        if (_multiInstanceHint != null)
            _multiInstanceHint.Foreground = enabled ? Ui.TextSecondary : Ui.TextTertiary;
    }

    private void UpdateRetryEnabled()
    {
        if (_retryIntervalValue == null) return;

        var enabled = _retryCheck.IsChecked == true;
        _retryIntervalValue.IsEnabled = enabled;
        if (_retryHint != null)
            _retryHint.Foreground = enabled ? Ui.TextSecondary : Ui.TextTertiary;
    }

    private void UpdateNotifyHint()
    {
        if (_notifyHint == null) return;
        _notifyHint.Foreground = _notifyCheck.IsChecked == true ? Ui.TextSecondary : Ui.TextPrimary;
    }

    private void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key is Key.Back or Key.Delete)
        {
            _hotkeyBox.Text = "";
            SetHotkeyHint(Loc.T("点击输入框后按下组合键，例如 Ctrl+Alt+1"));
            return;
        }

        if (key == Key.Escape) return;

        var modifiers = Keyboard.Modifiers;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
            Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            SetHotkeyHint(Loc.T("请按下包含修饰键的组合"), error: true);
            return;
        }

        var virtualKey = KeyInterop.VirtualKeyFromKey(key);
        var keys = (WinForms.Keys)virtualKey;
        if ((modifiers & ModifierKeys.Control) != 0) keys |= WinForms.Keys.Control;
        if ((modifiers & ModifierKeys.Alt) != 0) keys |= WinForms.Keys.Alt;
        if ((modifiers & ModifierKeys.Shift) != 0) keys |= WinForms.Keys.Shift;

        if (!Hotkeys.TryCapture(keys, out var hotkey, out var error))
        {
            SetHotkeyHint(error, error: true);
            return;
        }

        _hotkeyBox.Text = hotkey;
        if (_usedHotkeys.Contains(hotkey))
            SetHotkeyHint(Loc.F("快捷键 {0} 已被其他任务使用", hotkey), error: true);
        else
            SetHotkeyHint(Loc.T("按 Backspace 或点击“清除”可移除"));
    }

    private void SetHotkeyHint(string text, bool error = false)
    {
        _hotkeyHint.Text = text;
        _hotkeyHint.Foreground = error ? Ui.CriticalText : Ui.TextSecondary;
    }

    private static HashSet<string> BuildUsedHotkeys(IEnumerable<string>? values)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (values == null) return set;

        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value)) continue;
            set.Add(Hotkeys.Normalize(value));
        }

        return set;
    }

    private void BrowseFile(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.T("选择要执行的程序或脚本"),
            Filter = Loc.T("程序与脚本|*.exe;*.cmd;*.bat;*.ps1;*.com|所有文件|*.*"),
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) != true) return;

        var path = dialog.FileName;
        var extension = Path.GetExtension(path).ToLowerInvariant();

        if (extension == ".ps1")
        {
            _fileBox.Text = "powershell.exe";
            _argsBox.Text = $"-NoProfile -ExecutionPolicy Bypass -File \"{path}\"";
        }
        else if (extension is ".bat" or ".cmd")
        {
            _fileBox.Text = "cmd.exe";
            _argsBox.Text = $"/c \"{path}\"";
        }
        else
        {
            _fileBox.Text = path;
        }

        if (string.IsNullOrWhiteSpace(_nameBox.Text))
            _nameBox.Text = Path.GetFileNameWithoutExtension(path);

        if (string.IsNullOrWhiteSpace(_dirBox.Text))
            _dirBox.Text = Path.GetDirectoryName(path) ?? "";
    }

    private void BrowseDirectory(object sender, RoutedEventArgs e)
    {
        using var dialog = new WinForms.FolderBrowserDialog
        {
            Description = Loc.T("选择任务的工作目录"),
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true
        };

        if (dialog.ShowDialog() == WinForms.DialogResult.OK)
            _dirBox.Text = dialog.SelectedPath;
    }

    private void SaveTask()
    {
        var fileName = _fileBox.Text.Trim();
        if (fileName.Length == 0)
        {
            ShowError(Loc.T("请填写要执行的命令或可执行文件。"));
            _fileBox.Focus();
            return;
        }

        var directory = _dirBox.Text.Trim();
        if (directory.Length > 0 && !Directory.Exists(directory))
        {
            var answer = Dialogs.Confirm(
                this,
                "iCmd",
                Loc.T("工作目录不存在，仍要保存吗？"),
                Loc.T("确定"),
                Loc.T("取消"));
            if (!answer) return;
        }

        var name = _nameBox.Text.Trim();
        if (name.Length == 0)
        {
            try
            {
                name = Path.GetFileNameWithoutExtension(fileName.Trim('"'));
            }
            catch
            {
                name = "";
            }

            if (string.IsNullOrWhiteSpace(name)) name = Loc.T("未命名任务");
        }

        var schedule = (ScheduleKind)Math.Max(0, _scheduleCombo.SelectedIndex);
        var factor = _unitCombo.SelectedIndex switch
        {
            1 => 60L,
            2 => 3600L,
            _ => 1L
        };
        var intervalSeconds = (int)Math.Clamp((long)Ui.NumberValue(_intervalValue, 5) * factor, 1L, int.MaxValue);

        var hotkey = _hotkeyBox.Text.Trim();
        if (hotkey.Length > 0)
        {
            if (!Hotkeys.TryParse(hotkey, out var hotkeyModifiers, out var hotkeyKey, out var hotkeyError))
            {
                ShowError(hotkeyError);
                return;
            }

            hotkey = Hotkeys.Format(hotkeyModifiers, hotkeyKey);
            if (_usedHotkeys.Contains(hotkey))
            {
                ShowError(Loc.F("快捷键 {0} 已被其他任务使用，请更换。", hotkey));
                return;
            }
        }

        var daily = _dailyPicker.Value;
        var result = _source.Clone();
        result.Name = name;
        result.FileName = fileName;
        result.Arguments = _argsBox.Text.Trim();
        result.WorkingDirectory = directory;
        result.Enabled = _enabledCheck.IsChecked == true;
        result.RunOnStartup = _startupCheck.IsChecked == true;
        result.NotifyOnFailure = _notifyCheck.IsChecked == true;
        result.NotifyOnSuccess = _successNotifyCheck.IsChecked == true;
        result.NotifyBeforeRun = _beforeNotifyCheck.IsChecked == true;
        result.BeforeRunNotifyLevel = (NotificationLevel)Math.Clamp(
            _beforeNotifyLevel.SelectedIndex, 0, 2);
        result.BeforeRunNotifyMessage = _beforeNotifyMessage.Text.Trim();
        result.Headless = _headlessRadio.IsChecked == true;
        result.RetryOnFailure = _retryCheck.IsChecked == true;
        result.RetryIntervalSeconds = (int)Math.Round(Ui.NumberValue(_retryIntervalValue, 5));
        result.AllowMultipleInstances = _multiInstanceCheck.IsChecked == true;
        result.MaxInstances = (int)Math.Round(Ui.NumberValue(_maxInstancesValue, 3));
        result.Hotkey = hotkey;
        result.Schedule = schedule;
        result.IntervalSeconds = intervalSeconds;
        result.DailyTime = $"{daily.Hours:00}:{daily.Minutes:00}";
        result.CaptureOutput = _headlessRadio.IsChecked == true && _captureCheck.IsChecked == true;
        result.OutputEncoding = (_encodingCombo.SelectedItem as EncodingChoice)?.Value
                                ?? OutputEncodingKinds.Utf8;
        result.TimeoutSeconds = (int)Math.Round(Ui.NumberValue(_timeoutValue, 0)) * 60;

        Result = result;
        Ui.CloseDialog(this, true);
    }

    private void ShowError(string message)
    {
        _errorLabel.Text = message;
        _errorLabel.Visibility = Visibility.Visible;
        _errorLabel.BringIntoView();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !_hotkeyBox.IsKeyboardFocused &&
            Keyboard.FocusedElement is not ComboBox { IsDropDownOpen: true })
        {
            e.Handled = true;
            Ui.CloseDialog(this, false);
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    private sealed class EncodingChoice
    {
        public EncodingChoice(string label, string value)
        {
            Label = label;
            Value = value;
        }

        public string Label { get; }
        public string Value { get; }

        public override string ToString() => Label;
    }
}
