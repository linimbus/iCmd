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
/// 使用框架自带的 TcpListener 实现最小 HTTP/1.1 服务：直接占用端口，
/// 支持绑定 0.0.0.0，并让 Windows 防火墙在首次监听时弹出允许提示。
/// </summary>
public sealed class McpServer : IDisposable
{
    private const string ProtocolVersion = "2025-06-18";
    private const int MaxBodyBytes = 4 * 1024 * 1024;
    private const int MaxHeaderBytes = 64 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly TaskManager _manager;
    private readonly AppSettings _settings;
    private readonly NotificationService? _notifications;
    private readonly object _gate = new();

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _loop;

    public McpServer(TaskManager manager, AppSettings settings, NotificationService? notifications = null)
    {
        _manager = manager;
        _settings = settings;
        _notifications = notifications;
    }

    public bool IsRunning => _listener?.Server.IsBound == true;

    /// <summary>对外访问的 MCP 端点，例如 http://127.0.0.1:8765/mcp。</summary>
    public string Endpoint { get; private set; } = "";

    public string? LastError { get; private set; }

    public void Start()
    {
        lock (_gate)
        {
            StopCore();

            var address = string.IsNullOrWhiteSpace(_settings.McpAddress)
                ? "0.0.0.0"
                : _settings.McpAddress.Trim();
            var port = _settings.McpPort is > 0 and <= 65535 ? _settings.McpPort : 8765;
            var bindAddress = ResolveBindAddress(address);

            TcpListener? listener = null;
            Exception? lastError = null;

            for (var attempt = 0; attempt < 3; attempt++)
            {
                var candidate = new TcpListener(bindAddress, port);
                try
                {
                    // SO_EXCLUSIVEADDRUSE：端口独占，其他进程不能重复绑定。
                    candidate.Server.ExclusiveAddressUse = true;

                    // :: 使用双栈，同时接受 IPv4 与 IPv6 连接。
                    if (bindAddress.Equals(IPAddress.IPv6Any))
                        candidate.Server.DualMode = true;

                    candidate.Start(backlog: 128);
                    listener = candidate;
                    break;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                    try { candidate.Stop(); } catch { }

                    if (ex is SocketException socket &&
                        socket.SocketErrorCode is SocketError.AddressAlreadyInUse
                            or SocketError.AccessDenied
                            or SocketError.AddressNotAvailable)
                    {
                        break;
                    }

                    // 端口刚释放时可能短暂冲突，稍后重试。
                    if (attempt < 2) Thread.Sleep(150);
                }
            }

            if (listener == null)
            {
                LastError = lastError?.Message;
                throw new InvalidOperationException(
                    BuildStartError(bindAddress, port, lastError), lastError);
            }

            _listener = listener;
            Endpoint = BuildEndpoint(bindAddress, port);
            LastError = null;

            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _loop = Task.Run(() => AcceptLoopAsync(listener, token));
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
        _listener = null;
        try { _cts?.Dispose(); } catch { }
        _cts = null;
        _loop = null;
    }

    private static IPAddress ResolveBindAddress(string address)
    {
        var host = address.Trim();
        if (host.Length == 0 || host is "0.0.0.0" or "*" or "+")
            return IPAddress.Any;

        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
            return IPAddress.Loopback;

        if (IPAddress.TryParse(host, out var ip))
            return ip;

        throw new InvalidOperationException($"监听地址无效：{address}");
    }

    private static string BuildEndpoint(IPAddress address, int port)
    {
        var host = address.Equals(IPAddress.Any)
            ? "127.0.0.1"
            : address.Equals(IPAddress.IPv6Any)
                ? "[::1]"
                : address.AddressFamily == AddressFamily.InterNetworkV6
                    ? $"[{EncodeHost(address)}]"
                    : address.ToString();

        return $"http://{host}:{port}/mcp";
    }

    private static string EncodeHost(IPAddress address) =>
        address.ToString().Replace("%", "%25", StringComparison.Ordinal);

    private static string BuildStartError(IPAddress address, int port, Exception? error)
    {
        var target = address.Equals(IPAddress.Any)
            ? $"0.0.0.0:{port}"
            : $"{address}:{port}";

        var reason = error switch
        {
            SocketException socket when socket.SocketErrorCode == SocketError.AddressAlreadyInUse =>
                "端口已被其他程序占用（当前为独占绑定），请更换端口或关闭占用程序。",
            SocketException socket when socket.SocketErrorCode == SocketError.AccessDenied =>
                "端口被系统保留或访问被拒绝，请更换端口。",
            SocketException socket when socket.SocketErrorCode == SocketError.AddressNotAvailable =>
                "监听地址不属于本机，请重新选择。",
            _ => error?.Message ?? "未知错误。"
        };

        return $"无法在 {target} 上启动 MCP 服务：{reason}";
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                break;
            }

            _ = Task.Run(() => HandleClientAsync(client, token), CancellationToken.None);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken serverToken)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(serverToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                var token = timeout.Token;

                var stream = client.GetStream();
                var request = await ReadRequestHeadAsync(stream, token).ConfigureAwait(false);
                if (request == null) return;

                await HandleRequestAsync(stream, request, token).ConfigureAwait(false);
            }
            catch (HttpStatusException ex)
            {
                await TryWriteStatusAsync(client, ex.StatusCode).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // 客户端超时或服务已停止
            }
            catch
            {
                await TryWriteStatusAsync(client, 500).ConfigureAwait(false);
            }
        }
    }

    private static async Task<RequestHead?> ReadRequestHeadAsync(
        NetworkStream stream,
        CancellationToken token)
    {
        var buffer = new byte[8192];
        using var accumulated = new MemoryStream();

        while (true)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false);
            if (read == 0) return null;

            accumulated.Write(buffer, 0, read);
            if (accumulated.Length > MaxHeaderBytes)
                throw new HttpStatusException(431);

            var data = accumulated.GetBuffer();
            var headerEnd = FindHeaderEnd(data, (int)accumulated.Length);
            if (headerEnd < 0) continue;

            var prefixStart = headerEnd + 4;
            var prefixLength = (int)accumulated.Length - prefixStart;
            var prefix = new byte[prefixLength];
            Buffer.BlockCopy(data, prefixStart, prefix, 0, prefixLength);

            var headerText = Encoding.ASCII.GetString(data, 0, headerEnd);
            return ParseRequestHead(headerText, prefix);
        }
    }

    private static int FindHeaderEnd(byte[] data, int length)
    {
        for (var i = 3; i < length; i++)
        {
            if (data[i - 3] == '\r' && data[i - 2] == '\n' &&
                data[i - 1] == '\r' && data[i] == '\n')
            {
                return i - 3;
            }
        }

        return -1;
    }

    private static RequestHead ParseRequestHead(string text, byte[] prefix)
    {
        var lines = text.Split("\r\n", StringSplitOptions.None);
        if (lines.Length == 0)
            throw new HttpStatusException(400);

        var requestLine = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (requestLine.Length < 2)
            throw new HttpStatusException(400);

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.Length == 0) continue;

            var separator = line.IndexOf(':');
            if (separator <= 0)
                throw new HttpStatusException(400);

            var name = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim();
            if (name.Length == 0)
                throw new HttpStatusException(400);

            if (headers.TryGetValue(name, out var existing))
                headers[name] = existing + ", " + value;
            else
                headers[name] = value;
        }

        headers.TryGetValue("Host", out var host);
        return new RequestHead(requestLine[0], requestLine[1], host ?? "", headers, prefix);
    }

    private async Task HandleRequestAsync(
        NetworkStream stream,
        RequestHead request,
        CancellationToken token)
    {
        if (!string.Equals(request.Method, "POST", StringComparison.OrdinalIgnoreCase))
        {
            await WriteStatusAsync(stream, 405, new[] { "Allow: POST" }, token)
                .ConfigureAwait(false);
            return;
        }

        if (!IsMcpPath(request.Target))
        {
            await WriteStatusAsync(stream, 404, null, token).ConfigureAwait(false);
            return;
        }

        if (!IsAllowedOrigin(request))
        {
            await WriteStatusAsync(stream, 403, null, token).ConfigureAwait(false);
            return;
        }

        if (!IsAuthenticated(request.Headers))
        {
            await WriteStatusAsync(
                    stream,
                    401,
                    new[] { "WWW-Authenticate: Basic realm=\"iCmd MCP\", charset=\"UTF-8\"" },
                    token)
                .ConfigureAwait(false);
            return;
        }

        var contentLength = GetContentLength(request.Headers);
        if (contentLength > MaxBodyBytes)
            throw new HttpStatusException(413);

        var chunked = HasChunkedBody(request.Headers);
        if (HasExpectContinue(request.Headers))
            await WriteContinueAsync(stream, token).ConfigureAwait(false);

        var bodyReader = new BodyReader(stream, request.Prefix);
        var body = await ReadBodyAsync(bodyReader, contentLength, chunked, token)
            .ConfigureAwait(false);
        var bodyText = DecodeBody(body);

        JsonNode? node;
        try
        {
            node = JsonNode.Parse(bodyText);
        }
        catch (JsonException)
        {
            await WriteJsonAsync(stream, ErrorResponse(null, -32700, "JSON 解析失败"), token)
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
                await WriteStatusAsync(stream, 202, null, token).ConfigureAwait(false);
                return;
            }

            await WriteJsonAsync(stream, replies, token).ConfigureAwait(false);
            return;
        }

        var single = ProcessMessage(node);
        if (single == null)
        {
            // 通知（notifications/*）不需要响应体。
            await WriteStatusAsync(stream, 202, null, token).ConfigureAwait(false);
            return;
        }

        await WriteJsonAsync(stream, single, token).ConfigureAwait(false);
    }

    private static bool IsMcpPath(string target)
    {
        var path = target;
        var query = path.IndexOf('?');
        if (query >= 0) path = path[..query];
        var hash = path.IndexOf('#');
        if (hash >= 0) path = path[..hash];

        return path.Equals("/mcp", StringComparison.OrdinalIgnoreCase) ||
               path.Equals("/mcp/", StringComparison.OrdinalIgnoreCase);
    }

    private static long? GetContentLength(Dictionary<string, string> headers)
    {
        if (!headers.TryGetValue("Content-Length", out var value))
            return null;

        var first = value.Split(',')[0].Trim();
        if (!long.TryParse(first, NumberStyles.Integer, CultureInfo.InvariantCulture, out var length) ||
            length < 0)
        {
            throw new HttpStatusException(400);
        }

        return length;
    }

    private static bool HasChunkedBody(Dictionary<string, string> headers) =>
        headers.TryGetValue("Transfer-Encoding", out var value) &&
        value.Contains("chunked", StringComparison.OrdinalIgnoreCase);

    private static bool HasExpectContinue(Dictionary<string, string> headers) =>
        headers.TryGetValue("Expect", out var value) &&
        value.Contains("100-continue", StringComparison.OrdinalIgnoreCase);

    private static async Task<byte[]> ReadBodyAsync(
        BodyReader reader,
        long? contentLength,
        bool chunked,
        CancellationToken token)
    {
        if (chunked)
            return await ReadChunkedBodyAsync(reader, token).ConfigureAwait(false);

        if (!contentLength.HasValue || contentLength.Value == 0)
            return Array.Empty<byte>();

        if (contentLength.Value > MaxBodyBytes)
            throw new HttpStatusException(413);

        return await reader.ReadExactlyAsync((int)contentLength.Value, token)
            .ConfigureAwait(false);
    }

    private static async Task<byte[]> ReadChunkedBodyAsync(
        BodyReader reader,
        CancellationToken token)
    {
        using var output = new MemoryStream();

        while (true)
        {
            var line = await reader.ReadLineAsync(256, token).ConfigureAwait(false);
            var separator = line.IndexOf(';');
            var sizeText = (separator >= 0 ? line[..separator] : line).Trim();

            if (!int.TryParse(
                    sizeText,
                    NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture,
                    out var size) ||
                size < 0)
            {
                throw new HttpStatusException(400);
            }

            if (size == 0)
            {
                while (true)
                {
                    var trailer = await reader.ReadLineAsync(8192, token).ConfigureAwait(false);
                    if (trailer.Length == 0) break;
                }

                break;
            }

            if (output.Length + size > MaxBodyBytes)
                throw new HttpStatusException(413);

            var chunk = await reader.ReadExactlyAsync(size, token).ConfigureAwait(false);
            output.Write(chunk, 0, chunk.Length);

            var terminator = await reader.ReadLineAsync(2, token).ConfigureAwait(false);
            if (terminator.Length != 0)
                throw new HttpStatusException(400);
        }

        return output.ToArray();
    }

    private static string DecodeBody(byte[] body)
    {
        var text = Encoding.UTF8.GetString(body);
        return text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;
    }

    private static async Task WriteJsonAsync(
        NetworkStream stream,
        JsonNode node,
        CancellationToken token)
    {
        var bytes = Encoding.UTF8.GetBytes(node.ToJsonString(JsonOptions));
        await WriteResponseAsync(
                stream,
                200,
                "OK",
                "application/json; charset=utf-8",
                bytes,
                null,
                token)
            .ConfigureAwait(false);
    }

    private static async Task WriteStatusAsync(
        NetworkStream stream,
        int status,
        string[]? headers,
        CancellationToken token)
    {
        await WriteResponseAsync(
                stream,
                status,
                ReasonPhrase(status),
                null,
                Array.Empty<byte>(),
                headers,
                token)
            .ConfigureAwait(false);
    }

    private static async Task WriteResponseAsync(
        NetworkStream stream,
        int status,
        string reason,
        string? contentType,
        byte[] body,
        string[]? headers,
        CancellationToken token)
    {
        var builder = new StringBuilder();
        builder.Append("HTTP/1.1 ").Append(status).Append(' ').Append(reason).Append("\r\n");
        builder.Append("Connection: close\r\n");
        builder.Append("Content-Length: ").Append(body.Length).Append("\r\n");
        if (contentType != null)
            builder.Append("Content-Type: ").Append(contentType).Append("\r\n");
        if (headers != null)
        {
            foreach (var header in headers)
                builder.Append(header).Append("\r\n");
        }
        builder.Append("\r\n");

        var headerBytes = Encoding.ASCII.GetBytes(builder.ToString());
        await stream.WriteAsync(headerBytes, token).ConfigureAwait(false);
        if (body.Length > 0)
            await stream.WriteAsync(body, token).ConfigureAwait(false);
        await stream.FlushAsync(token).ConfigureAwait(false);
    }

    private static async Task WriteContinueAsync(NetworkStream stream, CancellationToken token)
    {
        var bytes = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");
        await stream.WriteAsync(bytes, token).ConfigureAwait(false);
        await stream.FlushAsync(token).ConfigureAwait(false);
    }

    private static async Task TryWriteStatusAsync(TcpClient client, int status)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await WriteStatusAsync(client.GetStream(), status, null, timeout.Token)
                .ConfigureAwait(false);
        }
        catch
        {
            // 连接已断开
        }
    }

    private static string ReasonPhrase(int status) => status switch
    {
        200 => "OK",
        202 => "Accepted",
        400 => "Bad Request",
        401 => "Unauthorized",
        403 => "Forbidden",
        404 => "Not Found",
        405 => "Method Not Allowed",
        413 => "Payload Too Large",
        431 => "Request Header Fields Too Large",
        _ => "Internal Server Error"
    };

    private static bool IsAllowedOrigin(RequestHead request)
    {
        if (!request.Headers.TryGetValue("Origin", out var origin) ||
            string.IsNullOrWhiteSpace(origin))
        {
            return true;
        }

        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)) return false;

        var originHost = uri.DnsSafeHost;
        if (originHost.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (IPAddress.TryParse(originHost, out var originIp) && IPAddress.IsLoopback(originIp))
            return true;

        var requestHost = GetHostName(request.Host);
        if (requestHost.Length == 0) return false;

        if (IPAddress.TryParse(requestHost, out var requestIp) &&
            IPAddress.TryParse(originHost, out var parsedOriginIp))
        {
            return requestIp.Equals(parsedOriginIp);
        }

        return string.Equals(originHost, requestHost, StringComparison.OrdinalIgnoreCase);
    }

    private static string GetHostName(string hostHeader)
    {
        var host = hostHeader.Trim();
        if (host.Length == 0) return "";

        if (host[0] == '[')
        {
            var end = host.IndexOf(']');
            return end > 1 ? host[1..end] : host;
        }

        var colon = host.LastIndexOf(':');
        return colon > 0 && host.IndexOf(':') == colon ? host[..colon] : host;
    }

    /// <summary>
    /// Basic 认证：用户名可任意，密码为访问令牌；同时兼容 Bearer 令牌。
    /// 未启用认证或令牌为空时按设置放行/拒绝。
    /// </summary>
    private bool IsAuthenticated(Dictionary<string, string> headers)
    {
        if (!_settings.McpAuthEnabled) return true;

        var token = (_settings.McpToken ?? "").Trim();
        if (token.Length == 0) return false;

        if (!headers.TryGetValue("Authorization", out var header) ||
            string.IsNullOrWhiteSpace(header))
        {
            return false;
        }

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

    private sealed record RequestHead(
        string Method,
        string Target,
        string Host,
        Dictionary<string, string> Headers,
        byte[] Prefix);

    private sealed class BodyReader
    {
        private readonly NetworkStream _stream;
        private readonly byte[] _prefix;
        private readonly byte[] _single = new byte[1];
        private int _prefixPosition;

        public BodyReader(NetworkStream stream, byte[] prefix)
        {
            _stream = stream;
            _prefix = prefix;
        }

        public async ValueTask<int> ReadAsync(Memory<byte> destination, CancellationToken token)
        {
            if (_prefixPosition < _prefix.Length)
            {
                var count = Math.Min(destination.Length, _prefix.Length - _prefixPosition);
                _prefix.AsMemory(_prefixPosition, count).CopyTo(destination);
                _prefixPosition += count;
                return count;
            }

            return await _stream.ReadAsync(destination, token).ConfigureAwait(false);
        }

        public async Task<byte[]> ReadExactlyAsync(int count, CancellationToken token)
        {
            if (count == 0) return Array.Empty<byte>();

            var buffer = new byte[count];
            var offset = 0;
            while (offset < count)
            {
                var read = await ReadAsync(buffer.AsMemory(offset, count - offset), token)
                    .ConfigureAwait(false);
                if (read == 0) throw new HttpStatusException(400);
                offset += read;
            }

            return buffer;
        }

        public async ValueTask<int> ReadByteAsync(CancellationToken token)
        {
            if (_prefixPosition < _prefix.Length)
                return _prefix[_prefixPosition++];

            var read = await _stream.ReadAsync(_single.AsMemory(), token).ConfigureAwait(false);
            return read == 0 ? -1 : _single[0];
        }

        public async Task<string> ReadLineAsync(int maxLength, CancellationToken token)
        {
            var builder = new StringBuilder(Math.Min(maxLength, 64));
            while (builder.Length <= maxLength)
            {
                var value = await ReadByteAsync(token).ConfigureAwait(false);
                if (value < 0) throw new HttpStatusException(400);
                if (value == '\n')
                {
                    var text = builder.ToString();
                    return text.EndsWith('\r') ? text[..^1] : text;
                }

                builder.Append((char)value);
            }

            throw new HttpStatusException(400);
        }
    }

    private sealed class HttpStatusException : Exception
    {
        public HttpStatusException(int statusCode) : base($"HTTP {statusCode}")
        {
            StatusCode = statusCode;
        }

        public int StatusCode { get; }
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
            ["notifyBeforeRun"] = task.NotifyBeforeRun,
            ["beforeRunNotifyLevel"] = NotificationLevels.Code(task.BeforeRunNotifyLevel),
            ["beforeRunNotifyMessage"] = task.BeforeRunNotifyMessage,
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

        var notifyBeforeRun = GetBool(arguments, "notifyBeforeRun");
        if (notifyBeforeRun.HasValue) task.NotifyBeforeRun = notifyBeforeRun.Value;

        var beforeRunLevel = GetString(arguments, "beforeRunNotifyLevel");
        if (!string.IsNullOrWhiteSpace(beforeRunLevel))
        {
            if (!NotificationLevels.TryParse(beforeRunLevel, out var parsedLevel))
                throw new McpToolException("beforeRunNotifyLevel 只能是 minor、normal 或 urgent");
            task.BeforeRunNotifyLevel = parsedLevel;
        }

        var beforeRunMessage = GetString(arguments, "beforeRunNotifyMessage");
        if (beforeRunMessage != null)
            task.BeforeRunNotifyMessage = beforeRunMessage.Trim();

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
        else if (host == "::")
            host = "[::1]";
        else if (host.Contains(':', StringComparison.Ordinal))
        {
            host = host.Replace("%", "%25", StringComparison.Ordinal);
            if (!(host.StartsWith('[') && host.EndsWith(']')))
                host = $"[{host}]";
        }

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
          "notifyBeforeRun": { "type": "boolean", "description": "任务执行前发送系统通知" },
          "beforeRunNotifyLevel": { "type": "string", "enum": ["minor", "normal", "urgent"] },
          "beforeRunNotifyMessage": { "type": "string", "description": "执行前通知内容，留空使用默认文案" },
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
