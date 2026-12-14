using System.Globalization;
using System.Text.Json.Serialization;

namespace iCmd.Core;

public enum ScheduleKind
{
    Manual = 0,
    Interval = 1,
    Daily = 2
}

public static class OutputEncodingKinds
{
    public const string Utf8 = "utf-8";
    public const string Gb18030 = "gb18030";
    public const string System = "system";
}

public sealed class TaskDefinition
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string WorkingDirectory { get; set; } = "";

    public bool Enabled { get; set; } = true;
    public bool RunOnStartup { get; set; }

    /// <summary>任务失败时是否弹出通知（仍受托盘全局开关控制）。</summary>
    public bool NotifyOnFailure { get; set; } = true;

    /// <summary>任务成功（退出码 0）时是否弹出通知。</summary>
    public bool NotifyOnSuccess { get; set; }

    /// <summary>无头模式：隐藏窗口并（可选）捕获输出到日志；有头模式：显示程序窗口。</summary>
    public bool Headless { get; set; } = true;

    /// <summary>是否允许同一任务同时运行多个实例。</summary>
    public bool AllowMultipleInstances { get; set; }

    /// <summary>多实例开启时允许同时运行的最大进程数（1–99）。</summary>
    public int MaxInstances { get; set; } = 3;

    /// <summary>全局快捷键，例如 Ctrl+Alt+1。为空表示未设置。</summary>
    public string Hotkey { get; set; } = "";

    public ScheduleKind Schedule { get; set; } = ScheduleKind.Manual;
    public int IntervalSeconds { get; set; } = 300;
    public string DailyTime { get; set; } = "09:00";

    public bool CaptureOutput { get; set; } = true;
    public string OutputEncoding { get; set; } = OutputEncodingKinds.Utf8;
    public int TimeoutSeconds { get; set; }

    /// <summary>失败后是否按间隔自动重试。</summary>
    public bool RetryOnFailure { get; set; }

    /// <summary>失败重试间隔（秒），范围 1–3600。</summary>
    public int RetryIntervalSeconds { get; set; } = 5;

    public long RunCount { get; set; }
    public DateTime? LastStartTime { get; set; }
    public DateTime? LastEndTime { get; set; }
    public int? LastExitCode { get; set; }
    public long? LastDurationMs { get; set; }
    public string LastError { get; set; } = "";
    public DateTime? NextRunTime { get; set; }

    /// <summary>任务执行前是否发送通知。</summary>
    public bool NotifyBeforeRun { get; set; }

    /// <summary>执行前通知的级别。</summary>
    public NotificationLevel BeforeRunNotifyLevel { get; set; } = NotificationLevel.Normal;

    /// <summary>执行前通知的内容；为空时使用默认文案。</summary>
    public string BeforeRunNotifyMessage { get; set; } = "";

    [JsonIgnore]
    public string DisplayCommand => string.IsNullOrWhiteSpace(Arguments)
        ? FileName
        : $"{FileName} {Arguments}";

    [JsonIgnore]
    public string ScheduleText => Schedule switch
    {
        ScheduleKind.Interval => Loc.F("每 {0}", FormatInterval(IntervalSeconds)),
        ScheduleKind.Daily => Loc.F("每天 {0}", DailyTime),
        _ => Loc.T("手动运行")
    };

    [JsonIgnore]
    public string ModeText => Headless ? Loc.T("无头") : Loc.T("有头");

    [JsonIgnore]
    public int EffectiveMaxInstances => AllowMultipleInstances ? Math.Clamp(MaxInstances, 1, 99) : 1;

    public TaskDefinition Clone() => (TaskDefinition)MemberwiseClone();

    public static string FormatInterval(int seconds)
    {
        if (seconds <= 0) seconds = 1;
        if (seconds % 3600 == 0) return Loc.F("{0} 小时", seconds / 3600);
        if (seconds % 60 == 0) return Loc.F("{0} 分钟", seconds / 60);
        return Loc.F("{0} 秒", seconds);
    }

    public static string FormatDuration(long milliseconds)
    {
        if (milliseconds < 0) milliseconds = 0;
        var span = TimeSpan.FromMilliseconds(milliseconds);
        if (span.TotalSeconds < 60) return Loc.F("{0} 秒", span.TotalSeconds.ToString("0.0"));
        if (span.TotalMinutes < 60)
            return Loc.F("{0} 分 {1} 秒", (int)span.TotalMinutes, span.Seconds);
        return Loc.F("{0} 时 {1} 分", (int)span.TotalHours, span.Minutes);
    }

    public static bool TryParseDailyTime(string? value, out TimeSpan time)
    {
        time = new TimeSpan(9, 0, 0);
        if (string.IsNullOrWhiteSpace(value)) return false;

        value = value.Trim();
        if (TimeSpan.TryParseExact(value, @"hh\:mm", CultureInfo.InvariantCulture, out var exact) &&
            exact >= TimeSpan.Zero && exact < TimeSpan.FromDays(1))
        {
            time = exact;
            return true;
        }

        if (TimeSpan.TryParse(value, CultureInfo.InvariantCulture, out var parsed) &&
            parsed >= TimeSpan.Zero && parsed < TimeSpan.FromDays(1))
        {
            time = parsed;
            return true;
        }

        return false;
    }
}
