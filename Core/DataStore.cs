using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace iCmd.Core;

public sealed class AppSettings
{
    public bool NotifyOnFailure { get; set; } = true;
    public bool ShowStartupHint { get; set; } = true;

    /// <summary>是否启用 MCP 服务。</summary>
    public bool McpEnabled { get; set; } = true;

    /// <summary>MCP 监听地址，默认仅本机回环。</summary>
    public string McpAddress { get; set; } = "127.0.0.1";

    /// <summary>MCP 监听端口。</summary>
    public int McpPort { get; set; } = 8765;

    /// <summary>是否允许通过 MCP 查询任务列表与状态。</summary>
    public bool McpAllowList { get; set; } = true;

    /// <summary>是否允许通过 MCP 查看任务日志。</summary>
    public bool McpAllowLogs { get; set; } = true;

    /// <summary>是否允许通过 MCP 启动、停止或重启任务。</summary>
    public bool McpAllowControl { get; set; }

    /// <summary>是否允许通过 MCP 新增任务。</summary>
    public bool McpAllowAdd { get; set; }

    /// <summary>是否允许通过 MCP 修改任务。</summary>
    public bool McpAllowUpdate { get; set; }

    /// <summary>是否允许通过 MCP 删除任务。</summary>
    public bool McpAllowDelete { get; set; }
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
            warning = "任务配置读取失败，原文件已备份，当前以空列表启动。\n" + ex.Message;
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
            return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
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
            WriteJson(SettingsFile, settings);
        }
        catch
        {
            // 设置写入失败不影响主流程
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
