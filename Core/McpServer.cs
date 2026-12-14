using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace iCmd.Core;

/// <summary>
/// 基于 HTTP 的 MCP（Model Context Protocol）服务，使用 JSON-RPC 2.0。
/// 只依赖框架自带的 HttpListener，不引入第三方包。
/// </summary>
public sealed class McpServer : IDisposable
{
    private const string ProtocolVersion = "2025-06-18";
    private const int MaxBodyBytes = 4 * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly TaskManager _manager;
    private readonly AppSettings _settings;
    private readonly NotificationService? _notifications;
    private readonly object _gate = new();

    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _loop;

    public McpServer(TaskManager manager, AppSettings settings, NotificationService? notifications = null)
    {
        _manager = manager;
        _settings = settings;
        _notifications = notifications;
    }

    public bool IsRunning => _listener?.IsListening == true;

    /// <summary>对外访问的 MCP 端点，例如 http://127.0.0.1:8765/mcp。</summary>
    public string Endpoint { get; private set; } = "";

    public string? LastError { get; private set; }

    public void Start()
    {
        lock (_gate)
        {
            StopCore();

            var address = string.IsNullOrWhiteSpace(_settings.McpAddress)
                ? "127.0.0.1"
                : _settings.McpAddress.Trim();
            var port = _settings.McpPort is > 0 and <= 65535 ? _settings.McpPort : 8765;

            var prefix = BuildPrefix(address, port);
            HttpListener? listener = null;
            Exception? lastError = null;

            for (var attempt = 0; attempt < 3; attempt++)
            {
                var candidate = new HttpListener();
                candidate.Prefixes.Add(prefix);
                try
                {
                    candidate.Start();
                    listener = candidate;
                    break;
                }
                catch (HttpListenerException ex) when (ex.ErrorCode == 5)
                {
                    // 拒绝访问（通常是需要管理员权限或 URL ACL），重试没有意义。
                    lastError = ex;
                    try { candidate.Close(); } catch { }
                    break;
                }
                catch (Exception ex)
                {
                    // 端口刚释放时可能短暂冲突，稍后重试。
                    lastError = ex;
                    try { candidate.Close(); } catch { }
                    if (attempt < 2) Thread.Sleep(150);
                }
            }

            if (listener == null)
            {
                LastError = lastError?.Message;
                throw new InvalidOperationException(
                    $"无法监听 {prefix}：{lastError?.Message}", lastError);
            }

            _listener = listener;
            Endpoint = $"{prefix.TrimEnd('/')}/mcp";
            LastError = null;

            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _loop = Task.Run(() => ListenLoopAsync(listener, token));
        }
    }

    public void Stop()
    {
        lock (_gate) StopCore();
    }

    public void Dispose() => Stop();

    private void StopCore()
    {
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        try { _listener?.Close(); } catch { }
        _listener = null;
        try { _cts?.Dispose(); } catch { }
        _cts = null;
        _loop = null;
    }

    private static string BuildPrefix(string address, int port)
    {
        var host = address.Trim();
        if (host is "0.0.0.0" or "*" or "+")
            host = "+";
        else if (IPAddress.TryParse(host, out var ip) && ip.AddressFamily == AddressFamily.InterNetworkV6)
            host = $"[{host}]";

        return $"http://{host}:{port}/";
    }

    private async Task ListenLoopAsync(HttpListener listener, CancellationToken token)
    {
        while (!token.IsCancellationRequested && listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (HttpListenerException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (InvalidOperationException)
            {
                break;
            }

            _ = Task.Run(() => HandleRequestAsync(context), CancellationToken.None);
        }
    }

    private async Task HandleRequestAsync(HttpListenerContext context)
    {
        var request = context.Request;
        var response = context.Response;

        try
        {
            if (!string.Equals(request.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase))
            {
                response.StatusCode = 405;
                response.AddHeader("Allow", "POST");
                response.Close();
                return;
            }

            if (!IsAllowedOrigin(request))
            {
                response.StatusCode = 403;
                response.Close();
                return;
            }

            if (!IsAuthenticated(request))
            {
                response.StatusCode = 401;
                response.AddHeader("WWW-Authenticate", "Basic realm=\"iCmd MCP\", charset=\"UTF-8\"");
                response.Close();
                return;
            }

            if (request.ContentLength64 > MaxBodyBytes)
            {
                response.StatusCode = 413;
                response.Close();
                return;
            }

            string body;
            using (var reader = new StreamReader(
                       request.InputStream,
                       request.ContentEncoding ?? Encoding.UTF8,
                       detectEncodingFromByteOrderMarks: true))
            {
                body = await reader.ReadToEndAsync().ConfigureAwait(false);
            }

            JsonNode? node;
            try
            {
                node = JsonNode.Parse(body);
            }
            catch (JsonException)
            {
                await WriteJsonAsync(response, ErrorResponse(null, -32700, "JSON 解析失败"))
                    .ConfigureAwait(false);
                return;
            }

            if (node is JsonArray batch)
            {
                var replies = new JsonArray();
                foreach (var item in batch)
                {
                    var reply = ProcessMessage(item);
                    if (reply != null) replies.Add(reply);
                }

                if (replies.Count == 0)
                {
                    response.StatusCode = 202;
                    response.Close();
                    return;
                }

                await WriteJsonAsync(response, replies).ConfigureAwait(false);
                return;
            }

            var single = ProcessMessage(node);
            if (single == null)
            {
                // 通知（notifications/*）不需要响应体。
                response.StatusCode = 202;
                response.Close();
                return;
            }

            await WriteJsonAsync(response, single).ConfigureAwait(false);
        }
        catch
        {
            try
            {
                response.StatusCode = 500;
                response.Close();
            }
            catch
            {
                // 连接已断开
            }
        }
    }

    private static async Task WriteJsonAsync(HttpListenerResponse response, JsonNode node)
    {
        var bytes = Encoding.UTF8.GetBytes(node.ToJsonString(JsonOptions));
        response.StatusCode = 200;
        response.ContentType = "application/json; charset=utf-8";
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
        response.Close();
    }

    private static bool IsAllowedOrigin(HttpListenerRequest request)
    {
        var origin = request.Headers["Origin"];
        if (string.IsNullOrWhiteSpace(origin)) return true;

        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)) return false;
        if (uri.Host is "localhost" or "127.0.0.1" or "::1") return true;
        return string.Equals(uri.Host, request.Url?.Host, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Basic 认证：用户名可任意，密码为访问令牌；同时兼容 Bearer 令牌。
    /// 未启用认证或令牌为空时按设置放行/拒绝。
    /// </summary>
    private bool IsAuthenticated(HttpListenerRequest request)
    {
        if (!_settings.McpAuthEnabled) return true;

        var token = (_settings.McpToken ?? "").Trim();
        if (token.Length == 0) return false;

        var header = request.Headers["Authorization"];
        if (string.IsNullOrWhiteSpace(header)) return false;

        const string basic = "Basic ";
        const string bearer = "Bearer ";

        if (header.StartsWith(basic, StringComparison.OrdinalIgnoreCase))
        {
            var encoded = header[basic.Length..].Trim();
            try
            {
                var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
                var separator = decoded.IndexOf(':');
                var password = separator >= 0 ? decoded[(separator + 1)..] : decoded;
                return FixedTimeEquals(password, token);
            }
            catch (FormatException)
            {
                return false;
            }
        }

        if (header.StartsWith(bearer, StringComparison.OrdinalIgnoreCase))
            return FixedTimeEquals(header[bearer.Length..].Trim(), token);

        return false;
    }

    private static bool FixedTimeEquals(string actual, string expected)
    {
        var actualBytes = Encoding.UTF8.GetBytes(actual);
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        return actualBytes.Length == expectedBytes.Length &&
               CryptographicOperations.FixedTimeEquals(actualBytes, expectedBytes);
    }

    private JsonObject? ProcessMessage(JsonNode? node)
    {
        if (node is not JsonObject message)
            return ErrorResponse(null, -32600, "无效的 JSON-RPC 请求");

        var id = message["id"];
        var isNotification = id is null;

        string? method;
        try
        {
            method = message["method"]?.GetValue<string>();
        }
        catch
        {
            method = null;
        }

        if (string.IsNullOrWhiteSpace(method))
            return isNotification ? null : ErrorResponse(id, -32600, "缺少 method");

        JsonNode? result = method switch
        {
            "initialize" => HandleInitialize(message["params"] as JsonObject),
            "ping" => new JsonObject(),
            "tools/list" => HandleToolsList(),
            "tools/call" => HandleToolsCall(message["params"] as JsonObject),
            _ => null
        };

        if (isNotification) return null;

        if (result is null)
            return ErrorResponse(id, -32601, $"未知方法：{method}");

        return new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id!.DeepClone(),
            ["result"] = result
        };
    }

    private static JsonObject ErrorResponse(JsonNode? id, int code, string message)
    {
        return new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id?.DeepClone(),
            ["error"] = new JsonObject
            {
                ["code"] = code,
                ["message"] = message
            }
        };
    }

    private static JsonObject HandleInitialize(JsonObject? parameters)
    {
        var requested = parameters?["protocolVersion"]?.GetValue<string>();
        var version = requested is "2024-11-05" or "2025-03-26" or "2025-06-18"
            ? requested
            : ProtocolVersion;

        return new JsonObject
        {
            ["protocolVersion"] = version,
            ["capabilities"] = new JsonObject
            {
                ["tools"] = new JsonObject()
            },
            ["serverInfo"] = new JsonObject
            {
                ["name"] = "iCmd",
                ["version"] = AppInfo.Version.TrimStart('v')
            },
            ["instructions"] =
                "iCmd 后台任务管理器。使用 list_tasks 查看任务和状态，get_task_logs 读取日志；start_task/stop_task/restart_task 控制运行；send_notification 发送 Windows 系统通知；add_task/update_task/delete_task 管理任务。以上操作均受设置中的权限开关控制。"
        };
    }

    private JsonObject HandleToolsList()
    {
        var tools = new JsonArray();
        if (_settings.McpAllowList) tools.Add(ListTasksTool());
        if (_settings.McpAllowLogs) tools.Add(TaskLogsTool());
        if (_settings.McpAllowControl)
        {
            tools.Add(StartTaskTool());
            tools.Add(StopTaskTool());
            tools.Add(RestartTaskTool());
        }
        if (_settings.McpAllowNotify) tools.Add(SendNotificationTool());
        if (_settings.McpAllowAdd) tools.Add(AddTaskTool());
        if (_settings.McpAllowUpdate) tools.Add(UpdateTaskTool());
        if (_settings.McpAllowDelete) tools.Add(DeleteTaskTool());

        return new JsonObject { ["tools"] = tools };
    }

    private JsonObject HandleToolsCall(JsonObject? parameters)
    {
        string? name = null;
        JsonObject arguments;
        try
        {
            name = parameters?["name"]?.GetValue<string>();
            arguments = parameters?["arguments"] as JsonObject ?? new JsonObject();
        }
        catch
        {
            arguments = new JsonObject();
        }

        if (string.IsNullOrWhiteSpace(name))
            return ContentResult("缺少工具名称", isError: true);

        try
        {
            var text = name switch
            {
                "list_tasks" when _settings.McpAllowList => CallListTasks(arguments),
                "get_task_logs" when _settings.McpAllowLogs => CallGetTaskLogs(arguments),
                "start_task" when _settings.McpAllowControl => CallStartTask(arguments),
                "stop_task" when _settings.McpAllowControl => CallStopTask(arguments),
                "restart_task" when _settings.McpAllowControl => CallRestartTask(arguments),
                "send_notification" when _settings.McpAllowNotify => CallSendNotification(arguments),
                "add_task" when _settings.McpAllowAdd => CallAddTask(arguments),
                "update_task" when _settings.McpAllowUpdate => CallUpdateTask(arguments),
                "delete_task" when _settings.McpAllowDelete => CallDeleteTask(arguments),
                _ => throw new McpToolException($"工具不可用或已在设置中关闭：{name}")
            };

            return ContentResult(text, isError: false);
        }
        catch (McpToolException ex)
        {
            return ContentResult(ex.Message, isError: true);
        }
        catch (Exception ex)
        {
            return ContentResult("执行失败：" + ex.Message, isError: true);
        }
    }

    private static JsonObject ContentResult(string text, bool isError)
    {
        return new JsonObject
        {
            ["content"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = text
                }
            },
            ["isError"] = isError
        };
    }

    private string CallListTasks(JsonObject arguments)
    {
        var id = GetString(arguments, "id");
        var includeOutput = GetBool(arguments, "includeOutput") == true;

        var infos = _manager.GetTasks();
        if (!string.IsNullOrWhiteSpace(id))
        {
            infos = infos
                .Where(t => string.Equals(t.Task.Id, id, StringComparison.Ordinal))
                .ToList();
        }

        var rows = new JsonArray();
        foreach (var info in infos)
            rows.Add(TaskToJson(info, includeOutput));

        return new JsonObject
        {
            ["count"] = rows.Count,
            ["tasks"] = rows
        }.ToJsonString(JsonOptions);
    }

    private string CallGetTaskLogs(JsonObject arguments)
    {
        var (task, id) = RequireTask(arguments);
        var maxBytes = GetInt(arguments, "maxBytes");
        var limit = Math.Clamp(maxBytes ?? 512 * 1024, 1024, 2 * 1024 * 1024);

        return new JsonObject
        {
            ["id"] = id,
            ["name"] = task.Name,
            ["length"] = LogStore.GetLength(id),
            ["text"] = LogStore.ReadTail(id, limit)
        }.ToJsonString(JsonOptions);
    }

    private string CallStartTask(JsonObject arguments)
    {
        var (task, id) = RequireTask(arguments);
        if (!task.Enabled)
            throw new McpToolException($"任务已禁用：{task.Name}");

        var info = GetInfo(id);
        if (info != null && info.RunningCount >= info.MaxInstances)
            throw new McpToolException($"已达到实例上限（{info.MaxInstances}）");

        if (!_manager.StartTask(id, "MCP"))
            throw new McpToolException($"启动失败：{task.Name}");

        return OkMessage("已启动任务", task);
    }

    private string CallStopTask(JsonObject arguments)
    {
        var (task, id) = RequireTask(arguments);
        var info = GetInfo(id);
        if (info == null || !info.IsRunning)
            throw new McpToolException($"任务未在运行：{task.Name}");

        _manager.StopTask(id);
        return OkMessage("已停止任务", task);
    }

    private string CallRestartTask(JsonObject arguments)
    {
        var (task, id) = RequireTask(arguments);
        if (!task.Enabled)
            throw new McpToolException($"任务已禁用：{task.Name}");

        _manager.RestartTask(id);
        return OkMessage("已重启任务", task);
    }

    private string CallSendNotification(JsonObject arguments)
    {
        var service = _notifications
                      ?? throw new McpToolException("通知服务未初始化");

        var message = GetString(arguments, "message")
                      ?? GetString(arguments, "body")
                      ?? GetString(arguments, "text");
        if (string.IsNullOrWhiteSpace(message))
            throw new McpToolException("缺少必填参数：message");

        var title = GetString(arguments, "title");
        var levelText = GetString(arguments, "level");
        var level = NotificationLevel.Normal;
        if (!string.IsNullOrWhiteSpace(levelText) &&
            !NotificationLevels.TryParse(levelText, out level))
        {
            throw new McpToolException("level 只能是 minor、normal 或 urgent");
        }

        var record = service.Send(level, title, message, "MCP");

        var result = new JsonObject
        {
            ["ok"] = true,
            ["id"] = record.Id,
            ["level"] = NotificationLevels.Code(record.Level),
            ["levelName"] = NotificationLevels.DisplayName(record.Level),
            ["title"] = record.Title,
            ["shown"] = record.Shown,
            ["time"] = record.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
        };
        if (!record.Shown && record.Note.Length > 0)
            result["note"] = record.Note;

        return result.ToJsonString(JsonOptions);
    }

    private (TaskDefinition Task, string Id) RequireTask(JsonObject arguments)
    {
        var id = GetString(arguments, "id");
        if (string.IsNullOrWhiteSpace(id))
            throw new McpToolException("缺少必填参数：id");

        var task = _manager.GetTask(id)
                   ?? throw new McpToolException($"任务不存在：{id}");
        return (task, id);
    }

    private TaskInfo? GetInfo(string id) => _manager.GetTasks()
        .FirstOrDefault(t => string.Equals(t.Task.Id, id, StringComparison.Ordinal));

    private static string OkMessage(string action, TaskDefinition task)
    {
        return new JsonObject
        {
            ["ok"] = true,
            ["id"] = task.Id,
            ["name"] = task.Name,
            ["message"] = $"{action}：{task.Name}"
        }.ToJsonString(JsonOptions);
    }

    private string CallAddTask(JsonObject arguments)
    {
        var task = new TaskDefinition();
        ApplyTaskFields(task, arguments);

        if (string.IsNullOrWhiteSpace(task.FileName))
            throw new McpToolException("缺少必填参数：fileName");

        var id = _manager.Add(task);
        var created = _manager.GetTask(id);

        return new JsonObject
        {
            ["ok"] = true,
            ["id"] = id,
            ["name"] = created?.Name ?? task.Name,
            ["message"] = $"已添加任务：{created?.Name ?? task.Name}"
        }.ToJsonString(JsonOptions);
    }

    private string CallUpdateTask(JsonObject arguments)
    {
        var id = GetString(arguments, "id");
        if (string.IsNullOrWhiteSpace(id))
            throw new McpToolException("缺少必填参数：id");

        var task = _manager.GetTask(id);
        if (task == null)
            throw new McpToolException($"任务不存在：{id}");

        ApplyTaskFields(task, arguments);
        _manager.Update(task);

        var updated = _manager.GetTask(id);
        return new JsonObject
        {
            ["ok"] = true,
            ["id"] = id,
            ["name"] = updated?.Name ?? task.Name,
            ["message"] = $"已更新任务：{updated?.Name ?? task.Name}"
        }.ToJsonString(JsonOptions);
    }

    private string CallDeleteTask(JsonObject arguments)
    {
        var id = GetString(arguments, "id");
        if (string.IsNullOrWhiteSpace(id))
            throw new McpToolException("缺少必填参数：id");

        var task = _manager.GetTask(id);
        if (task == null)
            throw new McpToolException($"任务不存在：{id}");

        _manager.RemoveTask(id);

        return new JsonObject
        {
            ["ok"] = true,
            ["id"] = id,
            ["name"] = task.Name,
            ["message"] = $"已删除任务：{task.Name}"
        }.ToJsonString(JsonOptions);
    }

    private static JsonObject TaskToJson(TaskInfo info, bool includeOutput)
    {
        var task = info.Task;
        var status = !task.Enabled
            ? "disabled"
            : info.IsRunning
                ? "running"
                : task.LastExitCode is int code && code != 0
                    ? "failed"
                    : "stopped";

        var json = new JsonObject
        {
            ["id"] = task.Id,
            ["name"] = task.Name,
            ["fileName"] = task.FileName,
            ["arguments"] = task.Arguments,
            ["command"] = task.DisplayCommand,
            ["workingDirectory"] = task.WorkingDirectory,
            ["enabled"] = task.Enabled,
            ["status"] = status,
            ["running"] = info.IsRunning,
            ["runningCount"] = info.RunningCount,
            ["maxInstances"] = info.MaxInstances,
            ["pids"] = new JsonArray(info.Pids.Select(p => (JsonNode)JsonValue.Create(p)!).ToArray()),
            ["schedule"] = task.Schedule switch
            {
                ScheduleKind.Interval => "interval",
                ScheduleKind.Daily => "daily",
                _ => "manual"
            },
            ["scheduleText"] = task.ScheduleText,
            ["intervalSeconds"] = task.IntervalSeconds,
            ["dailyTime"] = task.DailyTime,
            ["headless"] = task.Headless,
            ["captureOutput"] = task.CaptureOutput,
            ["outputEncoding"] = task.OutputEncoding,
            ["timeoutSeconds"] = task.TimeoutSeconds,
            ["retryOnFailure"] = task.RetryOnFailure,
            ["retryIntervalSeconds"] = task.RetryIntervalSeconds,
            ["allowMultipleInstances"] = task.AllowMultipleInstances,
            ["notifyOnFailure"] = task.NotifyOnFailure,
            ["notifyOnSuccess"] = task.NotifyOnSuccess,
            ["hotkey"] = task.Hotkey,
            ["runCount"] = task.RunCount,
            ["lastStartTime"] = FormatTime(task.LastStartTime),
            ["lastEndTime"] = FormatTime(task.LastEndTime),
            ["lastExitCode"] = ToJsonNumber(task.LastExitCode),
            ["lastDurationMs"] = ToJsonNumber(task.LastDurationMs),
            ["lastError"] = task.LastError,
            ["nextRunTime"] = FormatTime(task.NextRunTime),
            ["retryAt"] = FormatTime(info.RetryAt)
        };

        if (includeOutput)
            json["lastOutput"] = info.LastOutput;

        return json;
    }

    private static JsonNode? ToJsonNumber(long? value) =>
        value.HasValue ? JsonValue.Create(value.Value) : null;

    private static string? FormatTime(DateTime? value) =>
        value?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static void ApplyTaskFields(TaskDefinition task, JsonObject arguments)
    {
        var name = GetString(arguments, "name");
        if (name != null) task.Name = name.Trim();

        var fileName = GetString(arguments, "fileName");
        if (fileName != null) task.FileName = fileName.Trim();

        var commandArguments = GetString(arguments, "arguments");
        if (commandArguments != null) task.Arguments = commandArguments;

        var workingDirectory = GetString(arguments, "workingDirectory");
        if (workingDirectory != null) task.WorkingDirectory = workingDirectory.Trim();

        var schedule = GetString(arguments, "schedule");
        if (!string.IsNullOrWhiteSpace(schedule))
        {
            task.Schedule = schedule.Trim().ToLowerInvariant() switch
            {
                "manual" => ScheduleKind.Manual,
                "interval" => ScheduleKind.Interval,
                "daily" => ScheduleKind.Daily,
                _ => throw new McpToolException("schedule 只能是 manual、interval 或 daily")
            };
        }

        var interval = GetInt(arguments, "intervalSeconds");
        if (interval.HasValue) task.IntervalSeconds = Math.Max(1, interval.Value);

        var dailyTime = GetString(arguments, "dailyTime");
        if (dailyTime != null)
        {
            if (!TaskDefinition.TryParseDailyTime(dailyTime, out var time))
                throw new McpToolException("dailyTime 格式应为 HH:mm");
            task.DailyTime = $"{time.Hours:00}:{time.Minutes:00}";
        }

        var enabled = GetBool(arguments, "enabled");
        if (enabled.HasValue) task.Enabled = enabled.Value;

        var runOnStartup = GetBool(arguments, "runOnStartup");
        if (runOnStartup.HasValue) task.RunOnStartup = runOnStartup.Value;

        var headless = GetBool(arguments, "headless");
        if (headless.HasValue) task.Headless = headless.Value;

        var captureOutput = GetBool(arguments, "captureOutput");
        if (captureOutput.HasValue) task.CaptureOutput = captureOutput.Value;

        var encoding = GetString(arguments, "outputEncoding");
        if (!string.IsNullOrWhiteSpace(encoding))
        {
            task.OutputEncoding = encoding.Trim().ToLowerInvariant() switch
            {
                OutputEncodingKinds.Utf8 or "utf8" => OutputEncodingKinds.Utf8,
                OutputEncodingKinds.Gb18030 or "gbk" => OutputEncodingKinds.Gb18030,
                OutputEncodingKinds.System or "ansi" => OutputEncodingKinds.System,
                _ => throw new McpToolException("outputEncoding 只能是 utf-8、gb18030 或 system")
            };
        }

        var timeout = GetInt(arguments, "timeoutSeconds");
        if (timeout.HasValue) task.TimeoutSeconds = Math.Max(0, timeout.Value);

        var retryOnFailure = GetBool(arguments, "retryOnFailure");
        if (retryOnFailure.HasValue) task.RetryOnFailure = retryOnFailure.Value;

        var retryInterval = GetInt(arguments, "retryIntervalSeconds");
        if (retryInterval.HasValue) task.RetryIntervalSeconds = Math.Clamp(retryInterval.Value, 1, 3600);

        var allowMultiple = GetBool(arguments, "allowMultipleInstances");
        if (allowMultiple.HasValue) task.AllowMultipleInstances = allowMultiple.Value;

        var maxInstances = GetInt(arguments, "maxInstances");
        if (maxInstances.HasValue) task.MaxInstances = Math.Clamp(maxInstances.Value, 1, 99);

        var notifyOnFailure = GetBool(arguments, "notifyOnFailure");
        if (notifyOnFailure.HasValue) task.NotifyOnFailure = notifyOnFailure.Value;

        var notifyOnSuccess = GetBool(arguments, "notifyOnSuccess");
        if (notifyOnSuccess.HasValue) task.NotifyOnSuccess = notifyOnSuccess.Value;

        var hotkey = GetString(arguments, "hotkey");
        if (hotkey != null)
        {
            var value = hotkey.Trim();
            if (value.Length > 0 && !Hotkeys.TryParse(value, out _, out _, out var error))
                throw new McpToolException(error);
            task.Hotkey = Hotkeys.Normalize(value);
        }
    }

    private static string? GetString(JsonObject arguments, string name)
    {
        if (!arguments.TryGetPropertyValue(name, out var node) || node is null) return null;
        try
        {
            return node.GetValue<string>();
        }
        catch
        {
            return node.ToJsonString().Trim('"');
        }
    }

    private static int? GetInt(JsonObject arguments, string name)
    {
        if (!arguments.TryGetPropertyValue(name, out var node) || node is null) return null;
        try
        {
            return node.GetValue<int>();
        }
        catch
        {
            return double.TryParse(
                node.ToJsonString(),
                NumberStyles.Any,
                CultureInfo.InvariantCulture,
                out var value)
                ? (int)Math.Round(value)
                : null;
        }
    }

    private static bool? GetBool(JsonObject arguments, string name)
    {
        if (!arguments.TryGetPropertyValue(name, out var node) || node is null) return null;
        try
        {
            return node.GetValue<bool>();
        }
        catch
        {
            var text = node.ToJsonString().Trim('"').ToLowerInvariant();
            return text switch
            {
                "true" or "1" or "yes" or "on" => true,
                "false" or "0" or "no" or "off" => false,
                _ => null
            };
        }
    }

    private static JsonObject ToolFromJson(string json) => (JsonObject)JsonNode.Parse(json)!;

    private static JsonObject ListTasksTool() => ToolFromJson("""
        {
          "name": "list_tasks",
          "description": "查看 iCmd 的任务列表和运行状态（运行中、退出码、下次运行时间等）。",
          "inputSchema": {
            "type": "object",
            "properties": {
              "id": { "type": "string", "description": "可选：只查询指定任务 ID" },
              "includeOutput": { "type": "boolean", "description": "可选：是否返回最近一次输出" }
            },
            "additionalProperties": false
          }
        }
        """);

    private static JsonObject TaskLogsTool()
    {
        return new JsonObject
        {
            ["name"] = "get_task_logs",
            ["description"] = "读取任务的运行日志（默认最近 512 KB）。",
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["id"] = new JsonObject { ["type"] = "string", ["description"] = "任务 ID" },
                    ["maxBytes"] = new JsonObject
                    {
                        ["type"] = "integer",
                        ["minimum"] = 1024,
                        ["maximum"] = 2097152,
                        ["description"] = "最多读取的字节数，默认 524288"
                    }
                },
                ["required"] = new JsonArray("id"),
                ["additionalProperties"] = false
            }
        };
    }

    private static JsonObject StartTaskTool() => TaskIdTool("start_task", "启动指定任务。");

    private static JsonObject StopTaskTool() => TaskIdTool("stop_task", "停止指定任务的全部运行实例。");

    private static JsonObject RestartTaskTool() => TaskIdTool("restart_task", "重启指定任务。");

    private static JsonObject TaskIdTool(string name, string description)
    {
        return new JsonObject
        {
            ["name"] = name,
            ["description"] = description,
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["id"] = new JsonObject { ["type"] = "string", ["description"] = "任务 ID" }
                },
                ["required"] = new JsonArray("id"),
                ["additionalProperties"] = false
            }
        };
    }

    private static JsonObject SendNotificationTool() => ToolFromJson("""
        {
          "name": "send_notification",
          "description": "通过 Windows 系统通知弹出消息。级别：minor（次要）、normal（普通）、urgent（紧急）。",
          "inputSchema": {
            "type": "object",
            "properties": {
              "message": { "type": "string", "description": "通知正文" },
              "title": { "type": "string", "description": "通知标题，默认 iCmd 通知" },
              "level": {
                "type": "string",
                "enum": ["minor", "normal", "urgent"],
                "description": "通知级别，默认 normal"
              }
            },
            "required": ["message"],
            "additionalProperties": false
          }
        }
        """);

    /// <summary>生成可直接粘贴到 MCP 客户端的 JSON 配置（含端点与认证头）。</summary>
    public static string BuildClientConfig(string address, int port, bool authEnabled, string token)
    {
        var host = (address ?? "").Trim();
        if (host.Length == 0 || host is "0.0.0.0" or "*" or "+")
            host = "127.0.0.1";
        else if (host.Contains(':', StringComparison.Ordinal) &&
                 !(host.StartsWith('[') && host.EndsWith(']')))
            host = $"[{host}]";

        var server = new JsonObject
        {
            ["type"] = "http",
            ["url"] = $"http://{host}:{port}/mcp"
        };

        if (authEnabled && !string.IsNullOrWhiteSpace(token))
        {
            var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes("icmd:" + token.Trim()));
            server["headers"] = new JsonObject
            {
                ["Authorization"] = "Basic " + basic
            };
        }

        return new JsonObject
        {
            ["mcpServers"] = new JsonObject
            {
                ["icmd"] = server
            }
        }.ToJsonString(JsonOptions);
    }

    private static JsonObject TaskProperties() => ToolFromJson("""
        {
          "name": { "type": "string", "description": "任务名称，留空则取可执行文件名" },
          "fileName": { "type": "string", "description": "可执行文件或命令" },
          "arguments": { "type": "string", "description": "命令参数" },
          "workingDirectory": { "type": "string", "description": "工作目录" },
          "schedule": { "type": "string", "enum": ["manual", "interval", "daily"] },
          "intervalSeconds": { "type": "integer", "minimum": 1 },
          "dailyTime": { "type": "string", "description": "每天执行时间，格式 HH:mm" },
          "enabled": { "type": "boolean" },
          "runOnStartup": { "type": "boolean" },
          "headless": { "type": "boolean", "description": "true 为无头（隐藏窗口）" },
          "captureOutput": { "type": "boolean" },
          "outputEncoding": { "type": "string", "enum": ["utf-8", "gb18030", "system"] },
          "timeoutSeconds": { "type": "integer", "minimum": 0 },
          "retryOnFailure": { "type": "boolean" },
          "retryIntervalSeconds": { "type": "integer", "minimum": 1, "maximum": 3600 },
          "allowMultipleInstances": { "type": "boolean" },
          "maxInstances": { "type": "integer", "minimum": 1, "maximum": 99 },
          "notifyOnFailure": { "type": "boolean" },
          "notifyOnSuccess": { "type": "boolean" },
          "hotkey": { "type": "string", "description": "全局快捷键，例如 Ctrl+Alt+1" }
        }
        """);

    private static JsonObject AddTaskTool()
    {
        return new JsonObject
        {
            ["name"] = "add_task",
            ["description"] = "新增一个后台任务，至少需要提供 fileName。",
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = TaskProperties(),
                ["required"] = new JsonArray("fileName"),
                ["additionalProperties"] = false
            }
        };
    }

    private static JsonObject UpdateTaskTool()
    {
        var properties = new JsonObject
        {
            ["id"] = new JsonObject
            {
                ["type"] = "string",
                ["description"] = "要修改的任务 ID"
            }
        };

        foreach (var property in TaskProperties())
            properties[property.Key] = property.Value?.DeepClone();

        return new JsonObject
        {
            ["name"] = "update_task",
            ["description"] = "修改已有任务，只需提供要调整的字段。",
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = properties,
                ["required"] = new JsonArray("id"),
                ["additionalProperties"] = false
            }
        };
    }

    private static JsonObject DeleteTaskTool()
    {
        return new JsonObject
        {
            ["name"] = "delete_task",
            ["description"] = "删除指定任务及其日志文件。",
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["id"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["description"] = "要删除的任务 ID"
                    }
                },
                ["required"] = new JsonArray("id"),
                ["additionalProperties"] = false
            }
        };
    }

    private sealed class McpToolException : Exception
    {
        public McpToolException(string message) : base(message)
        {
        }
    }
}
