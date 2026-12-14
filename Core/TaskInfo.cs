namespace iCmd.Core;

public sealed class TaskInfo
{
    public required TaskDefinition Task { get; init; }
    public bool IsRunning { get; init; }
    public int? Pid { get; init; }
    public DateTime? StartedAt { get; init; }
    public string? LastOutput { get; init; }

    /// <summary>当前正在运行的实例数。</summary>
    public int RunningCount { get; init; }

    /// <summary>当前任务允许的最大实例数（多实例关闭时固定为 1）。</summary>
    public int MaxInstances { get; init; } = 1;

    /// <summary>当前正在运行的实例 PID 列表。</summary>
    public IReadOnlyList<int> Pids { get; init; } = Array.Empty<int>();

    /// <summary>失败后计划重试的时间；为空表示没有待执行的重试。</summary>
    public DateTime? RetryAt { get; init; }
}

public sealed class TaskFailedEventArgs : EventArgs
{
    public TaskFailedEventArgs(TaskDefinition task, int exitCode, string message)
    {
        Task = task;
        ExitCode = exitCode;
        Message = message;
    }

    public TaskDefinition Task { get; }
    public int ExitCode { get; }
    public string Message { get; }
}

public sealed class TaskSucceededEventArgs : EventArgs
{
    public TaskSucceededEventArgs(TaskDefinition task, long durationMs)
    {
        Task = task;
        DurationMs = durationMs;
    }

    public TaskDefinition Task { get; }
    public long DurationMs { get; }
}

public sealed class TaskStartingEventArgs : EventArgs
{
    public TaskStartingEventArgs(TaskDefinition task)
    {
        Task = task;
    }

    public TaskDefinition Task { get; }
}
