namespace iCmd.Core;

/// <summary>系统通知级别，对应不同的托盘图标与显示样式。</summary>
public enum NotificationLevel
{
    Minor = 0,
    Normal = 1,
    Urgent = 2
}

/// <summary>通知级别的时间段策略。</summary>
public enum NotificationWindowMode
{
    /// <summary>不受时间段限制。</summary>
    Always = 0,

    /// <summary>在指定时间段内屏蔽（不弹出）。</summary>
    BlockWithin = 1,

    /// <summary>仅在指定时间段内显示。</summary>
    AllowWithin = 2
}

/// <summary>单个通知级别的启用状态与时间段规则。</summary>
public sealed class NotificationLevelRule
{
    public bool Enabled { get; set; } = true;
    public NotificationWindowMode WindowMode { get; set; } = NotificationWindowMode.Always;

    /// <summary>时间段开始，HH:mm。</summary>
    public string Start { get; set; } = "22:00";

    /// <summary>时间段结束，HH:mm。</summary>
    public string End { get; set; } = "08:00";

    /// <summary>通知是否常驻系统托盘/通知栏（不自动恢复默认图标）。</summary>
    public bool Persistent { get; set; }

    public NotificationLevelRule Clone() => (NotificationLevelRule)MemberwiseClone();

    /// <summary>判断当前时间是否允许显示该级别的通知。支持跨午夜的时间段。</summary>
    public bool IsAllowed(DateTime now)
    {
        if (!Enabled) return false;
        if (WindowMode == NotificationWindowMode.Always) return true;

        if (!TaskDefinition.TryParseDailyTime(Start, out var start))
            start = new TimeSpan(22, 0, 0);
        if (!TaskDefinition.TryParseDailyTime(End, out var end))
            end = new TimeSpan(8, 0, 0);

        var minute = now.Hour * 60 + now.Minute;
        var startMinute = start.Hours * 60 + start.Minutes;
        var endMinute = end.Hours * 60 + end.Minutes;

        bool inWindow;
        if (startMinute == endMinute)
            inWindow = true; // 起止相同视为一整天
        else if (startMinute < endMinute)
            inWindow = minute >= startMinute && minute < endMinute;
        else
            inWindow = minute >= startMinute || minute < endMinute;

        return WindowMode == NotificationWindowMode.AllowWithin ? inWindow : !inWindow;
    }
}

public static class NotificationLevels
{
    public static string DisplayName(NotificationLevel level) => level switch
    {
        NotificationLevel.Minor => Loc.T("次要"),
        NotificationLevel.Urgent => Loc.T("紧急"),
        _ => Loc.T("普通")
    };

    /// <summary>MCP / JSON 中使用的级别名称。</summary>
    public static string Code(NotificationLevel level) => level switch
    {
        NotificationLevel.Minor => "minor",
        NotificationLevel.Urgent => "urgent",
        _ => "normal"
    };

    public static bool TryParse(string? value, out NotificationLevel level)
    {
        level = NotificationLevel.Normal;
        if (string.IsNullOrWhiteSpace(value)) return false;

        switch (value.Trim().ToLowerInvariant())
        {
            case "minor":
            case "low":
            case "次要":
                level = NotificationLevel.Minor;
                return true;
            case "normal":
            case "info":
            case "普通":
                level = NotificationLevel.Normal;
                return true;
            case "urgent":
            case "high":
            case "critical":
            case "紧急":
                level = NotificationLevel.Urgent;
                return true;
            default:
                return false;
        }
    }
}

/// <summary>一条通知历史记录。</summary>
public sealed class NotificationRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime Time { get; set; } = DateTime.Now;
    public NotificationLevel Level { get; set; } = NotificationLevel.Normal;
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";

    /// <summary>来源，例如 MCP、任务、系统。</summary>
    public string Source { get; set; } = "";

    /// <summary>是否实际弹出。</summary>
    public bool Shown { get; set; }

    /// <summary>未弹出时的原因，或补充说明。</summary>
    public string Note { get; set; } = "";
}
