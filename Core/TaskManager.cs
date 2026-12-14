using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace iCmd.Core;

public sealed class TaskManager : IDisposable
{
    private readonly object _gate = new();
    private readonly List<TaskDefinition> _tasks;
    private readonly Dictionary<string, TaskRuntime> _runtimes = new(StringComparer.Ordinal);
    private readonly System.Threading.Timer _timer;
    private bool _started;
    private bool _disposed;

    public event EventHandler? Changed;
    public event EventHandler<TaskFailedEventArgs>? TaskFailed;
    public event EventHandler<TaskSucceededEventArgs>? TaskSucceeded;

    /// <summary>任务即将开始执行（在进程启动之前触发），用于发送执行前通知。</summary>
    public event EventHandler<TaskStartingEventArgs>? TaskStarting;

    public string? LoadWarning { get; }

    public TaskManager()
    {
        DataStore.EnsureCreated();
        _tasks = DataStore.LoadTasks(out var warning);
        LoadWarning = warning;

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var task in _tasks)
        {
            if (string.IsNullOrWhiteSpace(task.Id) || !ids.Add(task.Id))
                task.Id = Guid.NewGuid().ToString("N");

            task.Hotkey = Hotkeys.Normalize(task.Hotkey);
            task.MaxInstances = Math.Clamp(task.MaxInstances, 1, 99);
            task.RetryIntervalSeconds = Math.Clamp(task.RetryIntervalSeconds, 1, 3600);
            _runtimes[task.Id] = new TaskRuntime();
        }

        _timer = new System.Threading.Timer(OnTimer, null, Timeout.Infinite, Timeout.Infinite);
    }

    public int RunningCount
    {
        get
        {
            lock (_gate)
            {
                var count = 0;
                foreach (var task in _tasks)
                {
                    if (_runtimes.TryGetValue(task.Id, out var runtime))
                        count += CountRunning(runtime);
                }

                return count;
            }
        }
    }

    public void Start()
    {
        var failures = new List<TaskFailedEventArgs>();

        lock (_gate)
        {
            if (_started || _disposed) return;
            _started = true;

            var now = DateTime.Now;
            foreach (var task in _tasks)
            {
                if (!task.Enabled)
                {
                    task.NextRunTime = null;
                    continue;
                }

                if (task.RunOnStartup)
                {
                    var failure = StartCore(task, Loc.T("启动时运行"), now);
                    if (failure != null) failures.Add(failure);
                }
                else
                {
                    task.NextRunTime = ComputeNextRun(task, now);
                }
            }

            Save();
        }

        _timer.Change(1000, 1000);
        foreach (var failure in failures) RaiseFailed(failure);
        RaiseChanged();
    }

    public List<TaskInfo> GetTasks()
    {
        lock (_gate)
        {
            var result = new List<TaskInfo>(_tasks.Count);
            foreach (var task in _tasks)
            {
                var runtime = _runtimes.TryGetValue(task.Id, out var existing)
                    ? existing
                    : new TaskRuntime();

                var active = GetRunningInstances(runtime);
                var pids = active
                    .Select(x => x.Process == null ? null : SafePid(x.Process))
                    .Where(x => x.HasValue)
                    .Select(x => x!.Value)
                    .ToList();

                result.Add(new TaskInfo
                {
                    Task = task.Clone(),
                    IsRunning = active.Count > 0,
                    Pid = pids.Count > 0 ? pids[0] : null,
                    StartedAt = active.Count > 0 ? active[0].StartedAt : null,
                    LastOutput = runtime.LastOutput,
                    RunningCount = active.Count,
                    MaxInstances = GetInstanceLimit(task),
                    Pids = pids,
                    RetryAt = runtime.RetryAt
                });
            }

            return result;
        }
    }

    public TaskDefinition? GetTask(string id)
    {
        lock (_gate)
        {
            return _tasks.FirstOrDefault(t => t.Id == id)?.Clone();
        }
    }

    public bool IsRunning(string id)
    {
        lock (_gate)
        {
            return _runtimes.TryGetValue(id, out var runtime) &&
                   CountRunning(runtime) > 0;
        }
    }

    public string Add(TaskDefinition task)
    {
        lock (_gate)
        {
            if (string.IsNullOrWhiteSpace(task.Id) ||
                _tasks.Any(t => string.Equals(t.Id, task.Id, StringComparison.Ordinal)) ||
                _runtimes.ContainsKey(task.Id))
            {
                task.Id = Guid.NewGuid().ToString("N");
            }

            task.Name = string.IsNullOrWhiteSpace(task.Name) ? Loc.T("未命名任务") : task.Name.Trim();
            task.Hotkey = Hotkeys.Normalize(task.Hotkey);
            task.BeforeRunNotifyMessage = task.BeforeRunNotifyMessage?.Trim() ?? "";
            if (!Enum.IsDefined(task.BeforeRunNotifyLevel))
                task.BeforeRunNotifyLevel = NotificationLevel.Normal;
            task.MaxInstances = Math.Clamp(task.MaxInstances, 1, 99);
            task.RetryIntervalSeconds = Math.Clamp(task.RetryIntervalSeconds, 1, 3600);
            task.RunCount = 0;
            task.LastStartTime = null;
            task.LastEndTime = null;
            task.LastExitCode = null;
            task.LastDurationMs = null;
            task.LastError = "";
            task.NextRunTime = task.Enabled ? ComputeNextRun(task, DateTime.Now) : null;

            _tasks.Add(task);
            _runtimes[task.Id] = new TaskRuntime();
            Save();

            RaiseChanged();
            return task.Id;
        }
    }

    public void Update(TaskDefinition edited)
    {
        lock (_gate)
        {
            var task = _tasks.FirstOrDefault(t => t.Id == edited.Id);
            if (task == null) return;

            var runtime = _runtimes[task.Id];
            var wasRunning = CountRunning(runtime) > 0;

            var oldSchedule = task.Schedule;
            var oldInterval = task.IntervalSeconds;
            var oldDaily = task.DailyTime;

            task.Name = string.IsNullOrWhiteSpace(edited.Name) ? Loc.T("未命名任务") : edited.Name.Trim();
            task.FileName = edited.FileName?.Trim() ?? "";
            task.Arguments = edited.Arguments ?? "";
            task.WorkingDirectory = edited.WorkingDirectory?.Trim() ?? "";
            task.Enabled = edited.Enabled;
            task.RunOnStartup = edited.RunOnStartup;
            task.NotifyOnFailure = edited.NotifyOnFailure;
            task.NotifyOnSuccess = edited.NotifyOnSuccess;
            task.NotifyBeforeRun = edited.NotifyBeforeRun;
            task.BeforeRunNotifyLevel = Enum.IsDefined(edited.BeforeRunNotifyLevel)
                ? edited.BeforeRunNotifyLevel
                : NotificationLevel.Normal;
            task.BeforeRunNotifyMessage = edited.BeforeRunNotifyMessage?.Trim() ?? "";
            task.Headless = edited.Headless;
            task.AllowMultipleInstances = edited.AllowMultipleInstances;
            task.MaxInstances = Math.Clamp(edited.MaxInstances, 1, 99);
            task.RetryOnFailure = edited.RetryOnFailure;
            task.RetryIntervalSeconds = Math.Clamp(edited.RetryIntervalSeconds, 1, 3600);
            task.Hotkey = Hotkeys.Normalize(edited.Hotkey);
            task.Schedule = edited.Schedule;
            task.IntervalSeconds = Math.Max(1, edited.IntervalSeconds);
            task.DailyTime = string.IsNullOrWhiteSpace(edited.DailyTime) ? "09:00" : edited.DailyTime;
            task.CaptureOutput = edited.CaptureOutput;
            task.OutputEncoding = string.IsNullOrWhiteSpace(edited.OutputEncoding)
                ? OutputEncodingKinds.Utf8
                : edited.OutputEncoding;
            task.TimeoutSeconds = Math.Max(0, edited.TimeoutSeconds);

            var scheduleChanged = oldSchedule != task.Schedule ||
                                  oldInterval != task.IntervalSeconds ||
                                  oldDaily != task.DailyTime;

            if (!task.RetryOnFailure || !task.Enabled)
                runtime.RetryAt = null;

            if (!task.Enabled)
            {
                task.NextRunTime = null;
                StopAllInstances(task, runtime);
            }
            else
            {
                if (!wasRunning || scheduleChanged)
                    task.NextRunTime = ComputeNextRun(task, DateTime.Now);

                TrimInstancesToLimit(task, runtime);
            }

            Save();
            RaiseChanged();
        }
    }

    public void RemoveTask(string id)
    {
        var deleteLog = false;

        lock (_gate)
        {
            var task = _tasks.FirstOrDefault(t => t.Id == id);
            if (task == null) return;

            var runtime = _runtimes[task.Id];

            if (runtime.Instances.Count == 0)
            {
                CloseLogWriter(runtime);
                _runtimes.Remove(id);
                deleteLog = true;
            }
            else
            {
                runtime.RemoveLogOnEmpty = true;
                foreach (var instance in runtime.Instances.ToList())
                {
                    if (instance.Process != null && !SafeHasExited(instance.Process))
                        RequestStop(task, instance, restartAfterExit: false);
                }
            }

            _tasks.Remove(task);
            Save();
        }

        if (deleteLog) LogStore.Delete(id);
        RaiseChanged();
    }

    public void SetEnabled(string id, bool enabled)
    {
        lock (_gate)
        {
            var task = _tasks.FirstOrDefault(t => t.Id == id);
            if (task == null) return;

            var runtime = _runtimes[task.Id];
            task.Enabled = enabled;
            runtime.RetryAt = null;

            if (!enabled)
            {
                task.NextRunTime = null;
                StopAllInstances(task, runtime);
            }
            else if (task.NextRunTime == null || CountRunning(runtime) == 0)
            {
                task.NextRunTime = ComputeNextRun(task, DateTime.Now);
            }

            Save();
            RaiseChanged();
        }
    }

    public bool StartTask(string id) => StartTask(id, Loc.T("手动启动"));

    public bool StartTask(string id, string reason)
    {
        TaskFailedEventArgs? failure = null;
        var started = false;

        lock (_gate)
        {
            var task = _tasks.FirstOrDefault(t => t.Id == id);
            if (task == null || !task.Enabled) return false;

            var runtime = _runtimes[task.Id];
            if (!CanStartInstance(task, runtime)) return false;

            failure = StartCore(task, reason, DateTime.Now);
            started = failure == null;
            Save();
        }

        if (failure != null) RaiseFailed(failure);
        RaiseChanged();
        return started;
    }

    public int StartAll()
    {
        var failures = new List<TaskFailedEventArgs>();
        var count = 0;

        lock (_gate)
        {
            var now = DateTime.Now;
            foreach (var task in _tasks)
            {
                if (!task.Enabled) continue;

                var runtime = _runtimes[task.Id];
                if (CountRunning(runtime) > 0) continue;

                var failure = StartCore(task, Loc.T("全部启动"), now);
                if (failure == null) count++;
                else failures.Add(failure);
            }

            Save();
        }

        foreach (var failure in failures) RaiseFailed(failure);
        RaiseChanged();
        return count;
    }

    public void StopTask(string id)
    {
        lock (_gate)
        {
            var task = _tasks.FirstOrDefault(t => t.Id == id);
            if (task == null) return;

            var runtime = _runtimes[task.Id];
            if (CountRunning(runtime) == 0) return;

            // 手动停止后按当前时间重新计算下一次计划，避免刚停止就被计划再次拉起。
            runtime.RetryAt = null;
            task.NextRunTime = ComputeNextRun(task, DateTime.Now);
            StopAllInstances(task, runtime);
            Save();
            RaiseChanged();
        }
    }

    public void StopAll()
    {
        lock (_gate)
        {
            foreach (var task in _tasks)
            {
                var runtime = _runtimes[task.Id];
                if (CountRunning(runtime) == 0) continue;

                runtime.RetryAt = null;
                task.NextRunTime = ComputeNextRun(task, DateTime.Now);
                StopAllInstances(task, runtime);
            }

            Save();
            RaiseChanged();
        }
    }

    public void RestartTask(string id)
    {
        TaskFailedEventArgs? failure = null;

        lock (_gate)
        {
            var task = _tasks.FirstOrDefault(t => t.Id == id);
            if (task == null || !task.Enabled) return;

            var runtime = _runtimes[task.Id];
            var active = GetRunningInstances(runtime);
            runtime.RetryAt = null;

            if (active.Count == 0)
            {
                failure = StartCore(task, Loc.T("重新启动"), DateTime.Now);
            }
            else
            {
                foreach (var instance in active)
                {
                    instance.RestartAfterExit = true;
                    RequestStop(task, instance, restartAfterExit: true);
                }
            }

            Save();
        }

        if (failure != null) RaiseFailed(failure);
        RaiseChanged();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _timer.Dispose();

            foreach (var runtime in _runtimes.Values)
            {
                foreach (var instance in GetRunningInstances(runtime))
                {
                    instance.StopRequested = true;
                    instance.RestartAfterExit = false;
                    instance.Terminating = true;
                    LogLine(runtime, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] " + Loc.T("iCmd 退出，正在终止进程..."));
                    KillProcess(instance.Process, runtime);
                }
            }

            Save();
        }
    }

    private void OnTimer(object? state)
    {
        var failures = new List<TaskFailedEventArgs>();
        var changed = false;

        lock (_gate)
        {
            if (_disposed || !_started) return;

            var now = DateTime.Now;
            foreach (var task in _tasks)
            {
                var runtime = _runtimes[task.Id];

                foreach (var instance in runtime.Instances.ToArray())
                {
                    if (instance.Process == null) continue;

                    if (!instance.Terminating &&
                        task.TimeoutSeconds > 0 &&
                        instance.StartedAt.HasValue &&
                        (now - instance.StartedAt.Value).TotalSeconds >= task.TimeoutSeconds)
                    {
                        instance.Terminating = true;
                        instance.TimedOut = true;
                        instance.StopRequested = false;
                        LogLine(runtime,
                            $"[{now:yyyy-MM-dd HH:mm:ss}] " +
                            Loc.F("运行超过 {0} 秒，正在终止进程...", task.TimeoutSeconds));
                        KillProcess(instance.Process, runtime);
                        changed = true;
                    }
                }

                if (!task.Enabled)
                {
                    runtime.RetryAt = null;
                    continue;
                }

                if (runtime.RetryAt is DateTime retryAt &&
                    retryAt <= now &&
                    CanStartInstance(task, runtime))
                {
                    var failure = StartCore(task, Loc.T("失败重试"), now);
                    if (failure != null) failures.Add(failure);
                    changed = true;
                }

                if (task.NextRunTime is not DateTime due || due > now) continue;

                if (CanStartInstance(task, runtime))
                {
                    var failure = StartCore(task, Loc.T("计划任务"), now);
                    if (failure != null) failures.Add(failure);
                }
                else
                {
                    // 已达到实例上限：跳过本次触发，避免恢复运行后集中补跑。
                    task.NextRunTime = ComputeNextRun(task, now);
                }

                changed = true;
            }

            if (changed) Save();
        }

        foreach (var failure in failures) RaiseFailed(failure);
        if (changed) RaiseChanged();
    }

    private TaskFailedEventArgs? StartCore(TaskDefinition task, string reason, DateTime now)
    {
        if (_disposed || !task.Enabled) return null;

        var runtime = _runtimes[task.Id];
        if (!CanStartInstance(task, runtime)) return null;

        runtime.RetryAt = null;

        var exe = Environment.ExpandEnvironmentVariables((task.FileName ?? "").Trim().Trim('"'));
        var args = Environment.ExpandEnvironmentVariables(task.Arguments ?? "");
        var workingDirectory = Environment.ExpandEnvironmentVariables((task.WorkingDirectory ?? "").Trim().Trim('"'));

        if (string.IsNullOrWhiteSpace(exe))
            return FailStart(task, Loc.T("未配置要执行的命令"), now);

        if (!string.IsNullOrWhiteSpace(workingDirectory) && !Directory.Exists(workingDirectory))
            return FailStart(task, Loc.F("工作目录不存在：{0}", workingDirectory), now);

        var effectiveWorkingDirectory = string.IsNullOrWhiteSpace(workingDirectory)
            ? AppContext.BaseDirectory
            : workingDirectory;

        var startInfo = new ProcessStartInfo
        {
            FileName = exe,
            Arguments = args,
            WorkingDirectory = effectiveWorkingDirectory,
            UseShellExecute = !task.Headless,
            CreateNoWindow = task.Headless,
            WindowStyle = task.Headless ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal
        };

        var captureOutput = task.Headless && task.CaptureOutput;
        if (captureOutput)
        {
            startInfo.RedirectStandardOutput = true;
            startInfo.RedirectStandardError = true;
        }

        var process = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = false
        };

        var instance = new InstanceRuntime
        {
            Process = process,
            StartedAt = now
        };

        // 先加入列表，确保进程瞬间退出时 Exited 回调仍能找到对应实例。
        runtime.Instances.Add(instance);

        if (captureOutput)
        {
            AcquireLogWriter(runtime, task, reason, now, effectiveWorkingDirectory);
            instance.HasLogWriter = true;
        }

        if (task.NotifyBeforeRun)
        {
            try
            {
                TaskStarting?.Invoke(this, new TaskStartingEventArgs(task.Clone()));
            }
            catch
            {
                // 通知失败不影响任务启动
            }
        }

        try
        {
            process.Start();

            task.RunCount++;
            task.LastStartTime = now;
            task.LastEndTime = null;
            task.LastExitCode = null;
            task.LastDurationMs = null;
            task.LastError = "";
            task.NextRunTime = ComputeNextRun(task, now);

            if (captureOutput)
            {
                var codePage = GetCodePage(task.OutputEncoding);
                instance.PumpTasks = new[]
                {
                    PumpAsync(process.StandardOutput.BaseStream,
                        line => OnOutputLine(runtime, line), codePage),
                    PumpAsync(process.StandardError.BaseStream,
                        line => OnOutputLine(runtime, "[stderr] " + line), codePage)
                };
            }

            LogLine(runtime,
                ($"[{now:yyyy-MM-dd HH:mm:ss}] " +
                 Loc.F("启动（{0}）：{1} {2}", reason, exe, args)).TrimEnd());
            LogLine(runtime, Loc.F("工作目录：{0}", effectiveWorkingDirectory));
            LogLine(runtime, Loc.F("实例：{0} / {1}", CountRunning(runtime), GetInstanceLimit(task)));
            LogLine(runtime, new string('-', 60));

            process.Exited += (_, _) => HandleExited(task.Id, process);
            process.EnableRaisingEvents = true;

            if (process.HasExited) HandleExited(task.Id, process);

            Save();
            return null;
        }
        catch (Exception ex)
        {
            instance.ExitHandled = 1;
            instance.Process = null;
            instance.StartedAt = null;
            instance.PumpTasks = Array.Empty<Task>();
            runtime.Instances.Remove(instance);

            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch
            {
                // 进程可能已经退出
            }

            task.LastStartTime = now;
            task.LastEndTime = DateTime.Now;
            task.LastExitCode = -1;
            task.LastDurationMs = 0;
            task.LastError = ex.Message;
            task.NextRunTime = ComputeNextRun(task, DateTime.Now);
            ScheduleRetry(task, runtime, DateTime.Now);

            if (instance.HasLogWriter)
            {
                LogLine(runtime, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] " +
                                 Loc.F("启动失败：{0}", ex.Message));
                ReleaseLogWriter(runtime, DateTime.Now, -1, 0, Loc.T("启动失败"));
                instance.HasLogWriter = false;
            }

            Save();
            process.Dispose();

            return new TaskFailedEventArgs(task.Clone(), -1, Loc.F("启动失败：{0}", ex.Message));
        }
    }

    private TaskFailedEventArgs FailStart(TaskDefinition task, string message, DateTime now)
    {
        task.LastStartTime = now;
        task.LastEndTime = now;
        task.LastExitCode = -1;
        task.LastDurationMs = 0;
        task.LastError = message;
        task.NextRunTime = ComputeNextRun(task, now);

        var runtime = _runtimes[task.Id];
        ScheduleRetry(task, runtime, now);

        if (task.Headless && task.CaptureOutput)
        {
            AcquireLogWriter(runtime, task, Loc.T("启动失败"), now, task.WorkingDirectory);
            LogLine(runtime, $"[{now:yyyy-MM-dd HH:mm:ss}] " + Loc.F("启动失败：{0}", message));
            ReleaseLogWriter(runtime, now, -1, 0, Loc.T("启动失败"));
        }

        Save();

        return new TaskFailedEventArgs(task.Clone(), -1, message);
    }

    private void HandleExited(string taskId, Process process)
    {
        InstanceRuntime? instance;
        lock (_gate)
        {
            if (!_runtimes.TryGetValue(taskId, out var runtime))
            {
                process.Dispose();
                return;
            }

            instance = runtime.Instances.FirstOrDefault(x => ReferenceEquals(x.Process, process));
            if (instance == null)
            {
                process.Dispose();
                return;
            }
        }

        if (Interlocked.Exchange(ref instance.ExitHandled, 1) != 0) return;
        _ = Task.Run(() => FinalizeProcessAsync(taskId, instance, process));
    }

    private async Task FinalizeProcessAsync(string taskId, InstanceRuntime instance, Process process)
    {
        try
        {
            var exitCode = -1;
            try
            {
                exitCode = process.ExitCode;
            }
            catch
            {
                // 进程信息可能已不可用
            }

            Task[] pumps;
            lock (_gate)
            {
                if (!_runtimes.TryGetValue(taskId, out var runtime) ||
                    !runtime.Instances.Contains(instance) ||
                    !ReferenceEquals(instance.Process, process))
                {
                    process.Dispose();
                    return;
                }

                pumps = instance.PumpTasks;
            }

            if (pumps.Length > 0)
            {
                try
                {
                    await Task.WhenAll(pumps).WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
                }
                catch
                {
                    // 输出读取超时不阻塞退出处理
                }
            }

            TaskFailedEventArgs? failure = null;
            TaskSucceededEventArgs? success = null;
            var changed = false;

            lock (_gate)
            {
                if (!_runtimes.TryGetValue(taskId, out var runtime) ||
                    !runtime.Instances.Contains(instance) ||
                    !ReferenceEquals(instance.Process, process))
                {
                    process.Dispose();
                    return;
                }

                var task = _tasks.FirstOrDefault(t => t.Id == taskId);
                var now = DateTime.Now;
                var startedAt = instance.StartedAt ?? now;
                var durationMs = Math.Max(0, (long)(now - startedAt).TotalMilliseconds);

                var timedOut = instance.TimedOut;
                var stopped = instance.StopRequested;
                var restart = instance.RestartAfterExit;

                instance.Process = null;
                instance.StartedAt = null;
                instance.PumpTasks = Array.Empty<Task>();
                instance.Terminating = false;
                instance.StopRequested = false;
                instance.TimedOut = false;
                instance.RestartAfterExit = false;

                runtime.Instances.Remove(instance);

                if (instance.HasLogWriter)
                {
                    ReleaseLogWriter(runtime, now, exitCode, durationMs,
                        timedOut ? Loc.T("超时终止") : stopped ? Loc.T("手动停止") : Loc.T("进程结束"));
                    instance.HasLogWriter = false;
                }

                if (task != null)
                {
                    task.LastEndTime = now;
                    task.LastExitCode = exitCode;
                    task.LastDurationMs = durationMs;

                    if (timedOut)
                        task.LastError = Loc.F("运行超过 {0} 秒，已自动终止", task.TimeoutSeconds);
                    else if (!stopped && exitCode != 0)
                        task.LastError = Loc.F("进程退出码 {0}", exitCode);
                    else
                        task.LastError = "";

                    if (restart && task.Enabled)
                        failure = StartCore(task, Loc.T("重新启动"), now);
                    else if (task.Enabled && task.NextRunTime == null && CountRunning(runtime) == 0)
                        task.NextRunTime = ComputeNextRun(task, now);

                    if (timedOut || (!stopped && exitCode != 0))
                    {
                        ScheduleRetry(task, runtime, now);

                        var message = timedOut
                            ? Loc.F("运行超过 {0} 秒，已自动终止", task.TimeoutSeconds)
                            : Loc.F("进程退出码 {0}", exitCode);
                        failure ??= new TaskFailedEventArgs(task.Clone(), exitCode, message);
                    }
                    else if (!stopped && !restart && exitCode == 0)
                    {
                        success = new TaskSucceededEventArgs(task.Clone(), durationMs);
                    }
                }

                if (runtime.Instances.Count == 0)
                {
                    if (runtime.RemoveLogOnEmpty || task == null)
                    {
                        CloseLogWriter(runtime);
                        _runtimes.Remove(taskId);
                        LogStore.Delete(taskId);
                    }
                }

                Save();
                changed = true;
            }

            process.Dispose();

            if (failure != null) RaiseFailed(failure);
            if (success != null) RaiseSucceeded(success);
            if (changed) RaiseChanged();
        }
        catch
        {
            // 后台收尾异常不应终止应用
            try
            {
                process.Dispose();
            }
            catch
            {
                // ignore
            }
        }
    }

    private void StopAllInstances(TaskDefinition task, TaskRuntime runtime)
    {
        foreach (var instance in GetRunningInstances(runtime))
            RequestStop(task, instance, restartAfterExit: false);
    }

    private void TrimInstancesToLimit(TaskDefinition task, TaskRuntime runtime)
    {
        var limit = GetInstanceLimit(task);
        var active = GetRunningInstances(runtime);
        if (active.Count <= limit) return;

        foreach (var instance in active.Skip(limit).Reverse().ToList())
            RequestStop(task, instance, restartAfterExit: false);
    }

    private void RequestStop(TaskDefinition task, InstanceRuntime instance, bool restartAfterExit)
    {
        if (instance.Process == null) return;

        instance.Terminating = true;
        instance.StopRequested = true;
        instance.RestartAfterExit = restartAfterExit;

        var runtime = _runtimes[task.Id];
        LogLine(runtime,
            $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] " +
            (restartAfterExit ? Loc.T("正在停止进程（准备重启）...") : Loc.T("正在停止进程...")));
        KillProcess(instance.Process, runtime);
    }

    private static void KillProcess(Process? process, TaskRuntime runtime)
    {
        if (process == null) return;

        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (Exception ex)
        {
            LogLine(runtime, Loc.F("终止进程失败：{0}", ex.Message));
        }
    }

    private static void ScheduleRetry(TaskDefinition task, TaskRuntime runtime, DateTime now)
    {
        if (!task.Enabled || !task.RetryOnFailure) return;

        var retryAt = now.AddSeconds(Math.Clamp(task.RetryIntervalSeconds, 1, 3600));
        if (runtime.RetryAt == null || runtime.RetryAt > retryAt)
            runtime.RetryAt = retryAt;
    }

    private static DateTime? ComputeNextRun(TaskDefinition task, DateTime now)
    {
        if (!task.Enabled) return null;

        return task.Schedule switch
        {
            ScheduleKind.Interval => now.AddSeconds(Math.Max(1, task.IntervalSeconds)),
            ScheduleKind.Daily => NextDaily(task.DailyTime, now),
            _ => null
        };
    }

    private static DateTime NextDaily(string? dailyTime, DateTime now)
    {
        if (!TaskDefinition.TryParseDailyTime(dailyTime, out var time))
            time = new TimeSpan(9, 0, 0);

        var next = now.Date.Add(time);
        if (next <= now) next = next.AddDays(1);
        return next;
    }

    private static StreamWriter? OpenLogWriter(TaskDefinition task)
    {
        try
        {
            Directory.CreateDirectory(DataStore.LogsDir);
            var stream = new FileStream(
                LogStore.GetPath(task.Id),
                FileMode.Append,
                FileAccess.Write,
                FileShare.ReadWrite | FileShare.Delete);
            return new StreamWriter(stream, new UTF8Encoding(false))
            {
                AutoFlush = true
            };
        }
        catch
        {
            return null;
        }
    }

    /// <summary>多个实例共享同一个日志写入器，避免并发写同一文件导致内容互相覆盖。</summary>
    private static void AcquireLogWriter(
        TaskRuntime runtime, TaskDefinition task, string reason, DateTime now, string workingDirectory)
    {
        lock (runtime.LogLock)
        {
            runtime.LogRefCount++;

            try
            {
                runtime.LogWriter ??= OpenLogWriter(task);
                var writer = runtime.LogWriter;
                if (writer == null) return;

                writer.WriteLine();
                writer.WriteLine($"===== {now:yyyy-MM-dd HH:mm:ss} · {task.Name} =====");
                writer.WriteLine(Loc.F("命令：{0}", task.DisplayCommand));
                writer.WriteLine(Loc.F("触发：{0}", reason));
                writer.WriteLine(Loc.F("模式：{0}", task.Headless
                    ? Loc.T("无头（隐藏窗口）")
                    : Loc.T("有头（显示窗口）")));
                if (task.AllowMultipleInstances)
                    writer.WriteLine(Loc.F("多实例：最多 {0} 个", Math.Clamp(task.MaxInstances, 1, 99)));
                if (!string.IsNullOrWhiteSpace(task.Hotkey))
                    writer.WriteLine(Loc.F("快捷键：{0}", task.Hotkey));
                writer.WriteLine(Loc.F("目录：{0}", workingDirectory));
            }
            catch
            {
                // 忽略日志写入失败
            }
        }
    }

    private static void ReleaseLogWriter(
        TaskRuntime runtime, DateTime now, int exitCode, long durationMs, string note)
    {
        lock (runtime.LogLock)
        {
            var writer = runtime.LogWriter;
            if (writer != null)
            {
                try
                {
                    writer.WriteLine(new string('-', 60));
                    writer.WriteLine(
                        $"[{now:yyyy-MM-dd HH:mm:ss}] " +
                        Loc.F("{0}，退出码 {1}，耗时 {2}",
                            note, exitCode, TaskDefinition.FormatDuration(durationMs)));
                }
                catch
                {
                    // 忽略日志写入失败
                }
            }

            if (runtime.LogRefCount > 0)
                runtime.LogRefCount--;

            if (runtime.LogRefCount > 0) return;

            runtime.LogRefCount = 0;
            try
            {
                writer?.Flush();
                writer?.Dispose();
            }
            catch
            {
                // 忽略日志关闭失败
            }

            runtime.LogWriter = null;
        }
    }

    private static void CloseLogWriter(TaskRuntime runtime)
    {
        lock (runtime.LogLock)
        {
            try
            {
                runtime.LogWriter?.Dispose();
            }
            catch
            {
                // 忽略日志关闭失败
            }

            runtime.LogWriter = null;
            runtime.LogRefCount = 0;
        }
    }

    private static void LogLine(TaskRuntime runtime, string line)
    {
        lock (runtime.LogLock)
        {
            try
            {
                runtime.LogWriter?.WriteLine(line);
            }
            catch
            {
                // 忽略日志写入失败
            }
        }
    }

    private static void OnOutputLine(TaskRuntime runtime, string line)
    {
        runtime.LastOutput = line;
        lock (runtime.LogLock)
        {
            try
            {
                runtime.LogWriter?.WriteLine(line);
            }
            catch
            {
                // 忽略日志写入失败
            }
        }
    }

    private static async Task PumpAsync(Stream stream, Action<string> onLine, int codePage)
    {
        var buffer = new byte[8192];
        var pending = new List<byte>(4096);

        try
        {
            while (true)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length)).ConfigureAwait(false);
                if (read <= 0) break;

                for (var i = 0; i < read; i++)
                {
                    var value = buffer[i];
                    if (value == (byte)'\n')
                    {
                        var count = pending.Count;
                        if (count > 0 && pending[count - 1] == (byte)'\r') count--;
                        onLine(DecodeLine(pending, count, codePage));
                        pending.Clear();
                    }
                    else
                    {
                        pending.Add(value);
                        if (pending.Count >= 256 * 1024)
                        {
                            onLine(DecodeLine(pending, pending.Count, codePage));
                            pending.Clear();
                        }
                    }
                }
            }
        }
        catch
        {
            // 进程退出或流关闭
        }

        if (pending.Count > 0)
            onLine(DecodeLine(pending, pending.Count, codePage));
    }

    private static string DecodeLine(List<byte> bytes, int count, int codePage)
    {
        if (count <= 0) return "";

        var data = new byte[count];
        bytes.CopyTo(0, data, 0, count);

        if (codePage == 65001)
            return Encoding.UTF8.GetString(data);

        try
        {
            var needed = MultiByteToWideChar((uint)codePage, 0, data, data.Length, null, 0);
            if (needed > 0)
            {
                var chars = new char[needed];
                var written = MultiByteToWideChar((uint)codePage, 0, data, data.Length, chars, chars.Length);
                if (written > 0) return new string(chars, 0, written);
            }
        }
        catch
        {
            // 回退到 UTF-8
        }

        return Encoding.UTF8.GetString(data);
    }

    private static int GetCodePage(string? encoding)
    {
        return (encoding ?? "").ToLowerInvariant() switch
        {
            OutputEncodingKinds.Gb18030 or "gbk" => 54936,
            OutputEncodingKinds.System => GetACP(),
            _ => 65001
        };
    }

    private static int GetInstanceLimit(TaskDefinition task) => task.EffectiveMaxInstances;

    private static bool CanStartInstance(TaskDefinition task, TaskRuntime runtime) =>
        CountRunning(runtime) < GetInstanceLimit(task);

    private static int CountRunning(TaskRuntime runtime) =>
        runtime.Instances.Count(x => x.Process != null && !SafeHasExited(x.Process));

    private static List<InstanceRuntime> GetRunningInstances(TaskRuntime runtime) =>
        runtime.Instances
            .Where(x => x.Process != null && !SafeHasExited(x.Process))
            .ToList();

    private static bool SafeHasExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch
        {
            return true;
        }
    }

    private static int? SafePid(Process process)
    {
        try
        {
            return process.Id;
        }
        catch
        {
            return null;
        }
    }

    private void Save()
    {
        try
        {
            DataStore.SaveTasks(_tasks);
        }
        catch
        {
            // 磁盘写入失败时保持内存状态可用
        }
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    private void RaiseFailed(TaskFailedEventArgs args)
    {
        try
        {
            TaskFailed?.Invoke(this, args);
        }
        catch
        {
            // 通知失败不影响任务
        }
    }

    private void RaiseSucceeded(TaskSucceededEventArgs args)
    {
        try
        {
            TaskSucceeded?.Invoke(this, args);
        }
        catch
        {
            // 通知失败不影响任务
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int MultiByteToWideChar(
        uint codePage,
        uint flags,
        byte[] multiByteStr,
        int multiByteCount,
        [Out] char[]? wideCharStr,
        int wideCharCount);

    [DllImport("kernel32.dll")]
    private static extern int GetACP();

    private sealed class TaskRuntime
    {
        public readonly List<InstanceRuntime> Instances = new();
        public readonly object LogLock = new();
        public StreamWriter? LogWriter;
        public int LogRefCount;
        public bool RemoveLogOnEmpty;
        public DateTime? RetryAt;
        public volatile string? LastOutput;
    }

    private sealed class InstanceRuntime
    {
        public Process? Process;
        public DateTime? StartedAt;
        public bool Terminating;
        public bool StopRequested;
        public bool RestartAfterExit;
        public bool TimedOut;
        public bool HasLogWriter;
        public int ExitHandled;
        public Task[] PumpTasks = Array.Empty<Task>();
    }
}
