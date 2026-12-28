using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using iCmd.Core;

namespace iCmd.UI;

/// <summary>主窗口表格行：封装一次刷新所需的显示文本、配色与提示，并通过属性变更通知就地更新。</summary>
internal sealed class TaskRow : INotifyPropertyChanged
{
    private string _statusText = "";
    private Brush _statusBackground = Ui.StoppedBackground;
    private Brush _statusForeground = Ui.StoppedForeground;
    private string _name = "";
    private string _command = "";
    private string _schedule = "";
    private string _hotkey = "";
    private Brush _hotkeyForeground = Ui.TextSecondary;
    private FontWeight _hotkeyFontWeight = FontWeights.Normal;
    private string _runs = "";
    private string _instances = "";
    private Brush _instancesForeground = Ui.TextSecondary;
    private FontWeight _instancesFontWeight = FontWeights.Normal;
    private string _lastRun = "";
    private string _nextRun = "";
    private Brush _nextRunForeground = Ui.TextSecondary;
    private string _exitCode = "";
    private Brush _exitForeground = Ui.TextPrimary;
    private FontWeight _exitFontWeight = FontWeights.Normal;
    private string _pid = "";
    private string _nameTip = "";
    private string _commandTip = "";
    private string _scheduleTip = "";
    private string _hotkeyTip = "";
    private string _instancesTip = "";
    private string _lastRunTip = "";
    private string _nextRunTip = "";
    private string _pidTip = "";

    public TaskRow(TaskInfo info)
    {
        Info = info;
        Id = info.Task.Id;
        Update(info);
    }

    public TaskInfo Info { get; private set; }
    public string Id { get; }

    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public Brush StatusBackground { get => _statusBackground; private set => Set(ref _statusBackground, value); }
    public Brush StatusForeground { get => _statusForeground; private set => Set(ref _statusForeground, value); }
    public string Name { get => _name; private set => Set(ref _name, value); }
    public string Command { get => _command; private set => Set(ref _command, value); }
    public string Schedule { get => _schedule; private set => Set(ref _schedule, value); }
    public string Hotkey { get => _hotkey; private set => Set(ref _hotkey, value); }
    public Brush HotkeyForeground { get => _hotkeyForeground; private set => Set(ref _hotkeyForeground, value); }
    public FontWeight HotkeyFontWeight { get => _hotkeyFontWeight; private set => Set(ref _hotkeyFontWeight, value); }
    public string Runs { get => _runs; private set => Set(ref _runs, value); }
    public string Instances { get => _instances; private set => Set(ref _instances, value); }
    public Brush InstancesForeground { get => _instancesForeground; private set => Set(ref _instancesForeground, value); }
    public FontWeight InstancesFontWeight { get => _instancesFontWeight; private set => Set(ref _instancesFontWeight, value); }
    public string LastRun { get => _lastRun; private set => Set(ref _lastRun, value); }
    public string NextRun { get => _nextRun; private set => Set(ref _nextRun, value); }
    public Brush NextRunForeground { get => _nextRunForeground; private set => Set(ref _nextRunForeground, value); }
    public string ExitCode { get => _exitCode; private set => Set(ref _exitCode, value); }
    public Brush ExitForeground { get => _exitForeground; private set => Set(ref _exitForeground, value); }
    public FontWeight ExitFontWeight { get => _exitFontWeight; private set => Set(ref _exitFontWeight, value); }
    public string Pid { get => _pid; private set => Set(ref _pid, value); }
    public string NameTip { get => _nameTip; private set => Set(ref _nameTip, value); }
    public string CommandTip { get => _commandTip; private set => Set(ref _commandTip, value); }
    public string ScheduleTip { get => _scheduleTip; private set => Set(ref _scheduleTip, value); }
    public string HotkeyTip { get => _hotkeyTip; private set => Set(ref _hotkeyTip, value); }
    public string InstancesTip { get => _instancesTip; private set => Set(ref _instancesTip, value); }
    public string LastRunTip { get => _lastRunTip; private set => Set(ref _lastRunTip, value); }
    public string NextRunTip { get => _nextRunTip; private set => Set(ref _nextRunTip, value); }
    public string PidTip { get => _pidTip; private set => Set(ref _pidTip, value); }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Update(TaskInfo info)
    {
        Info = info;
        var task = info.Task;

        if (info.IsRunning)
        {
            StatusText = Loc.T("运行中");
            StatusBackground = Ui.RunningBackground;
            StatusForeground = Ui.SuccessText;
        }
        else if (!task.Enabled)
        {
            StatusText = Loc.T("已禁用");
            StatusBackground = Ui.DisabledBackground;
            StatusForeground = Ui.CautionText;
        }
        else if (task.LastExitCode is int code && code != 0)
        {
            StatusText = Loc.T("异常");
            StatusBackground = Ui.ErrorBackground;
            StatusForeground = Ui.CriticalText;
        }
        else
        {
            StatusText = Loc.T("已停止");
            StatusBackground = Ui.StoppedBackground;
            StatusForeground = Ui.StoppedForeground;
        }

        Name = task.Name;
        Command = task.DisplayCommand;
        Schedule = task.ScheduleText;

        var hasHotkey = !string.IsNullOrWhiteSpace(task.Hotkey);
        Hotkey = hasHotkey ? task.Hotkey : "—";
        HotkeyForeground = hasHotkey ? Ui.Accent : Ui.TextSecondary;
        HotkeyFontWeight = hasHotkey ? FontWeights.SemiBold : FontWeights.Normal;
        HotkeyTip = hasHotkey
            ? Loc.F("全局快捷键：{0}", task.Hotkey)
            : Loc.T("未设置全局快捷键");

        Runs = task.RunCount.ToString("N0");

        Instances = info.RunningCount > 0 ? $"{info.RunningCount}/{info.MaxInstances}" : "—";
        InstancesForeground = info.RunningCount > 1 ? Ui.Accent : Ui.TextSecondary;
        InstancesFontWeight = info.RunningCount > 1 ? FontWeights.SemiBold : FontWeights.Normal;
        InstancesTip = info.RunningCount > 0
            ? Loc.F("运行中 {0} 个 / 上限 {1} 个", info.RunningCount, info.MaxInstances)
            : task.AllowMultipleInstances
                ? Loc.F("未运行 · 多实例上限 {0} 个", info.MaxInstances)
                : Loc.T("未运行 · 单实例");

        LastRun = task.LastStartTime?.ToString("MM-dd HH:mm:ss") ?? "—";
        var lastTip = task.LastStartTime.HasValue
            ? Loc.F("开始：{0}", task.LastStartTime.Value.ToString("yyyy-MM-dd HH:mm:ss"))
            : Loc.T("尚未运行");
        if (task.LastEndTime.HasValue)
            lastTip += Loc.F("\n结束：{0}", task.LastEndTime.Value.ToString("yyyy-MM-dd HH:mm:ss"));
        if (task.LastDurationMs.HasValue)
            lastTip += Loc.F("\n耗时：{0}", TaskDefinition.FormatDuration(task.LastDurationMs.Value));
        if (!string.IsNullOrWhiteSpace(task.LastError))
            lastTip += Loc.F("\n错误：{0}", task.LastError);
        LastRunTip = lastTip;

        if (info.IsRunning)
        {
            NextRun = Loc.T("运行中");
            NextRunForeground = Ui.SuccessText;
            NextRunTip = Loc.T("正在运行");
        }
        else if (info.RetryAt is DateTime retryAt)
        {
            NextRun = Loc.F("重试 {0}", retryAt.ToString("HH:mm:ss"));
            NextRunForeground = Ui.CautionText;
            NextRunTip = Loc.F("失败后将在 {0} 重试", retryAt.ToString("yyyy-MM-dd HH:mm:ss"));
        }
        else
        {
            NextRun = task.NextRunTime?.ToString("MM-dd HH:mm:ss") ?? "—";
            NextRunForeground = Ui.TextSecondary;
            NextRunTip = task.NextRunTime is DateTime next
                ? Loc.F("下次运行：{0}", next.ToString("yyyy-MM-dd HH:mm:ss"))
                : Loc.T("没有计划的下次运行");
        }

        ExitCode = task.LastExitCode?.ToString() ?? "—";
        ExitForeground = task.LastExitCode is int exit && exit != 0 ? Ui.CriticalText : Ui.TextPrimary;
        ExitFontWeight = task.LastExitCode is int ? FontWeights.SemiBold : FontWeights.Normal;

        Pid = info.Pid?.ToString() ?? "—";
        PidTip = info.Pids.Count > 0
            ? Loc.F("PID：{0}", string.Join(", ", info.Pids))
            : Loc.T("未运行");

        CommandTip = task.DisplayCommand;
        ScheduleTip = task.RetryOnFailure
            ? Loc.F("{0}\n失败重试：每 {1} 秒",
                task.ScheduleText, Math.Clamp(task.RetryIntervalSeconds, 1, 3600))
            : task.ScheduleText;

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

        NameTip = nameTip;
    }

    private void Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
