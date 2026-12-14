namespace iCmd.Core;

/// <summary>
/// 独立于任务管理的系统通知服务：负责级别/时间段过滤、历史记录持久化，
/// 并把实际弹出交给界面层（托盘）处理。
/// </summary>
public sealed class NotificationService : IDisposable
{
    public const int MaxHistory = 200;

    private readonly AppSettings _settings;
    private readonly object _gate = new();
    private readonly List<NotificationRecord> _records;
    private bool _disposed;

    /// <summary>请求界面层弹出通知；订阅者应在 UI 线程执行。</summary>
    public event Action<NotificationRecord>? DisplayRequested;

    /// <summary>通知历史发生变化。</summary>
    public event EventHandler? HistoryChanged;

    public NotificationService(AppSettings settings)
    {
        _settings = settings;
        _records = DataStore.LoadNotifications(MaxHistory);
    }

    public int Count
    {
        get
        {
            lock (_gate) return _records.Count;
        }
    }

    /// <summary>发送一条系统通知，返回包含是否实际显示的历史记录。</summary>
    public NotificationRecord Send(
        NotificationLevel level,
        string? title,
        string? message,
        string source = "MCP")
    {
        var record = new NotificationRecord
        {
            Time = DateTime.Now,
            Level = level,
            Title = Normalize(title, 128, Loc.T("iCmd 通知")),
            Message = Normalize(message, 4096, ""),
            Source = Normalize(source, 32, "iCmd")
        };

        if (!_settings.NotificationsEnabled)
        {
            record.Note = Loc.T("系统通知总开关已关闭");
        }
        else
        {
            var rule = _settings.GetRule(level);
            if (!rule.Enabled)
            {
                record.Note = Loc.F("{0}通知已关闭", NotificationLevels.DisplayName(level));
            }
            else if (!rule.IsAllowed(record.Time))
            {
                record.Note = rule.WindowMode == NotificationWindowMode.AllowWithin
                    ? Loc.T("不在允许的时间段内")
                    : Loc.T("处于屏蔽时间段");
            }
            else
            {
                record.Shown = true;
            }
        }

        if (record.Shown)
        {
            var handler = DisplayRequested;
            if (handler == null)
            {
                record.Shown = false;
                record.Note = Loc.T("通知显示通道不可用");
            }
            else
            {
                try
                {
                    handler(record);
                }
                catch (Exception ex)
                {
                    record.Shown = false;
                    record.Note = Loc.T("系统通知不可用：") + ex.Message;
                }
            }
        }

        lock (_gate)
        {
            if (_disposed) return record;

            _records.Insert(0, record);
            if (_records.Count > MaxHistory)
                _records.RemoveRange(MaxHistory, _records.Count - MaxHistory);
            DataStore.SaveNotifications(_records, MaxHistory);
        }

        HistoryChanged?.Invoke(this, EventArgs.Empty);
        return record;
    }

    /// <summary>按时间倒序返回所有历史记录副本。</summary>
    public IReadOnlyList<NotificationRecord> GetRecords()
    {
        lock (_gate) return _records.ToList();
    }

    /// <summary>清空历史记录，返回清除的条数。</summary>
    public int Clear()
    {
        int count;
        lock (_gate)
        {
            count = _records.Count;
            _records.Clear();
            DataStore.SaveNotifications(_records, MaxHistory);
        }

        HistoryChanged?.Invoke(this, EventArgs.Empty);
        return count;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            DisplayRequested = null;
        }
    }

    private static string Normalize(string? value, int maxLength, string fallback)
    {
        var text = (value ?? "").Trim();
        if (text.Length == 0) text = fallback;
        return text.Length <= maxLength ? text : text[..maxLength];
    }
}
