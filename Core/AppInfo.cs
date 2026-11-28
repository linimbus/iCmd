namespace iCmd.Core;

/// <summary>应用自身的元信息。</summary>
public static class AppInfo
{
    /// <summary>带 v 前缀的版本号，用于界面显示，例如 v1.0.0（来源于 iCmd.csproj 的 Version）。</summary>
    public static string Version { get; } = ResolveVersion();

    private static string ResolveVersion()
    {
        var version = typeof(AppInfo).Assembly.GetName().Version;
        return version == null ? "v1.0.0" : $"v{version.ToString(3)}";
    }
}
