using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace iCmd.Core;

/// <summary>
/// 开机自启动管理：优先写入当前用户注册表 Run 项；
/// 若注册表被策略或权限限制，则回退到“启动”文件夹快捷方式。
/// </summary>
public static class StartupManager
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "iCmd";
    private const string ShortcutName = "iCmd.lnk";

    /// <summary>最近一次失败原因，供设置界面提示。</summary>
    public static string? LastError { get; private set; }

    public static bool IsEnabled()
    {
        if (HasRegistryValue()) return true;
        return File.Exists(GetShortcutPath());
    }

    public static bool SetEnabled(bool enabled)
    {
        LastError = null;

        var launch = GetLaunchCommand();
        if (launch == null)
        {
            LastError = Loc.T("无法确定当前程序路径。");
            return false;
        }

        if (enabled)
        {
            if (TrySetRegistry(true, launch.Value.Command, out var registryError))
            {
                TryDeleteShortcut(out _);
                return true;
            }

            if (TryCreateShortcut(launch.Value, out var shortcutError))
            {
                // 避免注册表里残留旧的启动项。
                TrySetRegistry(false, null, out _);
                return true;
            }

            LastError = Combine(registryError, shortcutError);
            return false;
        }

        var registryOk = TrySetRegistry(false, null, out var removeRegistryError);
        var shortcutOk = TryDeleteShortcut(out var removeShortcutError);
        if (!registryOk && !shortcutOk)
        {
            LastError = Combine(removeRegistryError, removeShortcutError);
            return false;
        }

        return true;
    }

    private static bool HasRegistryValue()
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, view);
                using var key = baseKey.OpenSubKey(RunKey);
                if (key?.GetValue(ValueName) is string value && !string.IsNullOrWhiteSpace(value))
                    return true;
            }
            catch
            {
                // 读取失败时尝试另一个视图
            }
        }

        return false;
    }

    private static bool TrySetRegistry(bool enabled, string? command, out string? error)
    {
        error = null;
        Exception? last = null;
        var removed = false;

        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, view);
                using var key = baseKey.CreateSubKey(RunKey, writable: true);
                if (key == null) continue;

                if (enabled)
                {
                    key.SetValue(ValueName, command ?? "", RegistryValueKind.String);
                    return true;
                }

                key.DeleteValue(ValueName, throwOnMissingValue: false);
                removed = true;
            }
            catch (Exception ex)
            {
                last = ex;
            }
        }

        if (enabled)
        {
            error = last?.Message ?? Loc.T("无法打开注册表启动项。");
            return false;
        }

        if (!removed)
        {
            error = last?.Message ?? Loc.T("无法打开注册表启动项。");
            return false;
        }

        return true;
    }

    private static bool TryCreateShortcut(LaunchCommand launch, out string? error)
    {
        error = null;
        object? shell = null;
        object? shortcut = null;

        try
        {
            var path = GetShortcutPath();
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type == null)
                throw new InvalidOperationException(Loc.T("系统未提供 WScript.Shell 组件。"));

            shell = Activator.CreateInstance(type);
            if (shell == null)
                throw new InvalidOperationException(Loc.T("无法创建快捷方式组件。"));

            dynamic shellApi = shell;
            shortcut = shellApi.CreateShortcut(path);
            dynamic link = shortcut;
            link.TargetPath = launch.Executable;
            if (!string.IsNullOrWhiteSpace(launch.Arguments))
                link.Arguments = launch.Arguments;
            link.WorkingDirectory = Path.GetDirectoryName(launch.Executable) ?? "";
            link.IconLocation = launch.Executable;
            link.Description = Loc.T("iCmd 后台任务管理");
            link.Save();

            if (!File.Exists(path))
                throw new InvalidOperationException(Loc.T("快捷方式创建后未找到目标文件。"));

            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            TryDeleteShortcut(out _);
            return false;
        }
        finally
        {
            ReleaseCom(shortcut);
            ReleaseCom(shell);
        }
    }

    private static bool TryDeleteShortcut(out string? error)
    {
        error = null;
        try
        {
            var path = GetShortcutPath();
            if (File.Exists(path))
                File.Delete(path);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static LaunchCommand? GetLaunchCommand()
    {
        var executable = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executable)) return null;

        executable = Path.GetFullPath(executable);
        if (!File.Exists(executable)) return null;

        if (string.Equals(Path.GetFileNameWithoutExtension(executable), "dotnet",
                StringComparison.OrdinalIgnoreCase))
        {
            // 单文件发布时宿主是 iCmd.exe，不会走到这里；只有 dotnet 宿主才需要程序集路径。
#pragma warning disable IL3000
            var assembly = Assembly.GetEntryAssembly()?.Location;
#pragma warning restore IL3000
            if (string.IsNullOrWhiteSpace(assembly)) return null;
            return new LaunchCommand(executable, $"\"{Path.GetFullPath(assembly)}\"");
        }

        return new LaunchCommand(executable, "");
    }

    private static string GetShortcutPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Startup),
        ShortcutName);

    private static void ReleaseCom(object? value)
    {
        try
        {
            if (value != null && Marshal.IsComObject(value))
                Marshal.FinalReleaseComObject(value);
        }
        catch
        {
            // 忽略 COM 释放失败
        }
    }

    private static string Combine(string? first, string? second)
    {
        var parts = new[] { first, second }
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return parts.Count == 0 ? Loc.T("未知原因。") : string.Join(Loc.T("；"), parts);
    }

    private readonly record struct LaunchCommand(string Executable, string Arguments)
    {
        public string Command => string.IsNullOrWhiteSpace(Arguments)
            ? $"\"{Executable}\""
            : $"\"{Executable}\" {Arguments}";
    }
}
