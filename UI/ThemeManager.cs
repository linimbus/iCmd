using System.Windows.Threading;
using Microsoft.Win32;
using Wpf.Ui.Appearance;

namespace iCmd.UI;

/// <summary>
/// 主题管理：在 WPF-UI 的亮色/暗色主题之间切换，支持跟随 Windows 深浅色模式。
/// 通过轮询系统个性化注册表项检测系统主题变化（托盘应用没有始终存在的窗口可用于监听系统广播）。
/// </summary>
public static class ThemeManager
{
    /// <summary>跟随系统主题的设置值。</summary>
    public const string SystemTheme = "";

    public const string LightTheme = "light";
    public const string DarkTheme = "dark";

    private const string PersonalizeKeyPath =
        @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private const string AppsUseLightThemeValue = "AppsUseLightTheme";

    /// <summary>当前实际生效的 WPF-UI 主题。</summary>
    public static ApplicationTheme Current { get; private set; } = ApplicationTheme.Light;

    /// <summary>当前是否为暗色主题。</summary>
    public static bool IsDark => Current == ApplicationTheme.Dark;

    /// <summary>主题实际发生变化后触发；订阅方应重建已打开的窗口以更新静态画刷。</summary>
    public static event Action? Applied;

    private static DispatcherTimer? _watcher;
    private static bool _systemThemeDark;
    private static string _setting = SystemTheme;

    /// <summary>把设置值规范化为受支持的值；无法识别时跟随系统。</summary>
    public static string Normalize(string? setting)
    {
        return (setting ?? "").Trim().ToLowerInvariant() switch
        {
            LightTheme => LightTheme,
            DarkTheme => DarkTheme,
            _ => SystemTheme
        };
    }

    /// <summary>按设置应用主题；空字符串表示跟随系统。返回主题是否发生了变化。</summary>
    public static bool Apply(string? setting)
    {
        _setting = Normalize(setting);
        _systemThemeDark = IsSystemThemeDark();
        var target = ResolveTheme();
        if (target == Current) return false;

        try
        {
            ApplicationThemeManager.Apply(target);
            Current = target;
        }
        catch
        {
            // 主题应用失败时保持当前主题
            return false;
        }

        Applied?.Invoke();
        return true;
    }

    /// <summary>启动系统主题监视：仅在“跟随系统”时响应 Windows 深浅色切换。</summary>
    public static void StartWatcher(Dispatcher dispatcher)
    {
        if (_watcher != null) return;

        _systemThemeDark = IsSystemThemeDark();
        var timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromSeconds(3)
        };
        timer.Tick += (_, _) => PollSystemTheme();
        timer.Start();
        _watcher = timer;
    }

    public static void StopWatcher()
    {
        _watcher?.Stop();
        _watcher = null;
    }

    private static void PollSystemTheme()
    {
        var dark = IsSystemThemeDark();
        if (dark == _systemThemeDark) return;

        _systemThemeDark = dark;
        if (!string.Equals(_setting, SystemTheme, StringComparison.Ordinal)) return;

        Apply(_setting);
    }

    private static ApplicationTheme ResolveTheme() => _setting switch
    {
        LightTheme => ApplicationTheme.Light,
        DarkTheme => ApplicationTheme.Dark,
        _ => IsSystemThemeDark() ? ApplicationTheme.Dark : ApplicationTheme.Light
    };

    /// <summary>读取 Windows 的“应用模式”深浅色设置；读取失败时按浅色处理。</summary>
    public static bool IsSystemThemeDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath);
            return key?.GetValue(AppsUseLightThemeValue) is int value && value == 0;
        }
        catch
        {
            return false;
        }
    }
}
