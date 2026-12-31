using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace iCmd.Core;

public sealed class AppSettings
{
    /// <summary>设置结构版本，用于一次性迁移旧配置。</summary>
    public int SettingsVersion { get; set; }

    /// <summary>界面语言代码；空字符串表示跟随系统。</summary>
    public string Language { get; set; } = Loc.AutoCode;

    /// <summary>界面主题：空字符串跟随系统，light 为浅色，dark 为暗色。</summary>
    public string Theme { get; set; } = "";

    public bool NotifyOnFailure { get; set; } = true;
    public bool ShowStartupHint { get; set; } = true;

    /// <summary>系统通知总开关。</summary>
    public bool NotificationsEnabled { get; set; } = true;

    /// <summary>收到通知时是否让托盘图标闪烁。</summary>
    public bool NotificationIconBlink { get; set; } = true;

    /// <summary>次要通知规则。</summary>
    public NotificationLevelRule NotifyMinor { get; set; } = new();

    /// <summary>普通通知规则。</summary>
    public NotificationLevelRule NotifyNormal { get; set; } = new();

    /// <summary>紧急通知规则。</summary>
    public NotificationLevelRule NotifyUrgent { get; set; } = new();

    /// <summary>是否启用 MCP 服务。</summary>
    public bool McpEnabled { get; set; } = true;

    /// <summary>MCP 监听地址，默认监听所有 IPv4 网卡。</summary>
    public string McpAddress { get; set; } = "0.0.0.0";

    /// <summary>MCP 监听端口。</summary>
    public int McpPort { get; set; } = 8765;

    /// <summary>是否允许通过 MCP 查询任务列表与状态。</summary>
    public bool McpAllowList { get; set; } = true;

    /// <summary>是否允许通过 MCP 查看任务日志。</summary>
    public bool McpAllowLogs { get; set; } = true;

    /// <summary>是否允许通过 MCP 启动、停止或重启任务。</summary>
    public bool McpAllowControl { get; set; }

    /// <summary>是否允许通过 MCP 发送系统通知。</summary>
    public bool McpAllowNotify { get; set; } = true;

    /// <summary>是否允许通过 MCP 新增任务。</summary>
    public bool McpAllowAdd { get; set; }

    /// <summary>是否允许通过 MCP 修改任务。</summary>
    public bool McpAllowUpdate { get; set; }

    /// <summary>是否允许通过 MCP 删除任务。</summary>
    public bool McpAllowDelete { get; set; }

    /// <summary>是否要求 MCP 请求携带 Basic 认证。</summary>
    public bool McpAuthEnabled { get; set; }

    /// <summary>Basic 认证的访问令牌（作为密码），用户名可任意。</summary>
    public string McpToken { get; set; } = "";

    public NotificationLevelRule GetRule(NotificationLevel level) => level switch
    {
        NotificationLevel.Minor => NotifyMinor,
        NotificationLevel.Urgent => NotifyUrgent,
        _ => NotifyNormal
    };
}

public static class DataStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string Root { get; } = ResolveRoot();

    public static string TasksFile => Path.Combine(Root, "tasks.json");
    public static string SettingsFile => Path.Combine(Root, "settings.json");
    public static string NotificationsFile => Path.Combine(Root, "notifications.json");
    public static string LogsDir => Path.Combine(Root, "logs");

    public static void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(LogsDir);
    }

    public static List<TaskDefinition> LoadTasks(out string? warning)
    {
        warning = null;
        EnsureCreated();

        if (!File.Exists(TasksFile))
            return new List<TaskDefinition>();

        try
        {
            var json = File.ReadAllText(TasksFile, Encoding.UTF8);
            var tasks = JsonSerializer.Deserialize<List<TaskDefinition>>(json, JsonOptions)
                        ?? new List<TaskDefinition>();

            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var task in tasks)
            {
                if (string.IsNullOrWhiteSpace(task.Id) || !ids.Add(task.Id))
                    task.Id = Guid.NewGuid().ToString("N");

                task.Name = (task.Name ?? "").Trim();
                task.FileName = task.FileName ?? "";
                task.Arguments = task.Arguments ?? "";
                task.WorkingDirectory = task.WorkingDirectory ?? "";
                task.DailyTime = string.IsNullOrWhiteSpace(task.DailyTime) ? "09:00" : task.DailyTime;
                task.OutputEncoding = string.IsNullOrWhiteSpace(task.OutputEncoding)
                    ? OutputEncodingKinds.Utf8
                    : task.OutputEncoding;
                task.LastError = task.LastError ?? "";
                task.BeforeRunNotifyMessage = task.BeforeRunNotifyMessage ?? "";
                if (!Enum.IsDefined(task.BeforeRunNotifyLevel))
                    task.BeforeRunNotifyLevel = NotificationLevel.Normal;
                if (task.IntervalSeconds < 1) task.IntervalSeconds = 300;
                if (task.TimeoutSeconds < 0) task.TimeoutSeconds = 0;
                if (task.MaxInstances < 1) task.MaxInstances = 1;
                if (task.MaxInstances > 99) task.MaxInstances = 99;
                if (task.RetryIntervalSeconds < 1) task.RetryIntervalSeconds = 5;
                if (task.RetryIntervalSeconds > 3600) task.RetryIntervalSeconds = 3600;
            }

            return tasks;
        }
        catch (Exception ex)
        {
            warning = Loc.T("任务配置读取失败，原文件已备份，当前以空列表启动。\n") + ex.Message;
            try
            {
                File.Copy(TasksFile,
                    Path.Combine(Root, $"tasks.bad-{DateTime.Now:yyyyMMdd-HHmmss}.json"),
                    overwrite: true);
            }
            catch
            {
                // 忽略备份失败
            }

            return new List<TaskDefinition>();
        }
    }

    public static void SaveTasks(IEnumerable<TaskDefinition> tasks)
    {
        EnsureCreated();
        WriteJson(TasksFile, tasks.ToList());
    }

    public static AppSettings LoadSettings()
    {
        try
        {
            EnsureCreated();
            if (!File.Exists(SettingsFile))
                return new AppSettings();

            var json = File.ReadAllText(SettingsFile, Encoding.UTF8);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();

            settings.McpAddress = string.IsNullOrWhiteSpace(settings.McpAddress)
                ? "0.0.0.0"
                : settings.McpAddress.Trim();
            settings.McpToken ??= "";
            settings.Language = Loc.Normalize(settings.Language) ?? Loc.AutoCode;
            settings.Theme = (settings.Theme ?? "").Trim().ToLowerInvariant() switch
            {
                "light" => "light",
                "dark" => "dark",
                _ => ""
            };
            settings.NotifyMinor ??= new NotificationLevelRule();
            settings.NotifyNormal ??= new NotificationLevelRule();
            settings.NotifyUrgent ??= new NotificationLevelRule();

            // 旧版本默认只监听 127.0.0.1；升级后一次性迁移到 0.0.0.0，便于局域网访问。
            var migrated = false;
            if (settings.SettingsVersion < 1)
            {
                if (string.Equals(settings.McpAddress, "127.0.0.1", StringComparison.OrdinalIgnoreCase))
                    settings.McpAddress = "0.0.0.0";
                settings.SettingsVersion = 1;
                migrated = true;
            }
            if (migrated) SaveSettings(settings);
            return settings;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public static void SaveSettings(AppSettings settings)
    {
        try
        {
            EnsureCreated();
            if (settings.SettingsVersion < 1) settings.SettingsVersion = 1;
            WriteJson(SettingsFile, settings);
        }
        catch
        {
            // 设置写入失败不影响主流程
        }
    }

    public static List<NotificationRecord> LoadNotifications(int limit = 200)
    {
        try
        {
            EnsureCreated();
            if (!File.Exists(NotificationsFile))
                return new List<NotificationRecord>();

            var json = File.ReadAllText(NotificationsFile, Encoding.UTF8);
            var records = JsonSerializer.Deserialize<List<NotificationRecord>>(json, JsonOptions)
                          ?? new List<NotificationRecord>();

            records.RemoveAll(r => r == null);
            if (records.Count > limit)
                records.RemoveRange(limit, records.Count - limit);
            return records;
        }
        catch
        {
            return new List<NotificationRecord>();
        }
    }

    public static void SaveNotifications(IEnumerable<NotificationRecord> records, int limit = 200)
    {
        try
        {
            EnsureCreated();
            var list = records.Where(r => r != null).Take(limit).ToList();
            WriteJson(NotificationsFile, list);
        }
        catch
        {
            // 通知历史写入失败不影响通知显示
        }
    }

    private static string ResolveRoot()
    {
        var custom = Environment.GetEnvironmentVariable("ICMD_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(custom))
            return Path.GetFullPath(custom.Trim());

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "iCmd");
    }

    private static void WriteJson<T>(string path, T value)
    {
        var temp = path + ".tmp";
        var json = JsonSerializer.Serialize(value, JsonOptions);
        File.WriteAllText(temp, json, new UTF8Encoding(false));
        File.Move(temp, path, true);
    }
}
