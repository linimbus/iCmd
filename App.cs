using System.Threading;
using System.Windows;
using iCmd.Core;
using Wpf.Ui.Appearance;
using Wpf.Ui.Markup;

namespace iCmd.UI;

/// <summary>
/// WPF 应用入口：加载 WPF-UI 主题资源，在创建任何窗口前应用界面语言，
/// 然后由 TrayAppContext 接管托盘、任务与窗口生命周期。
/// </summary>
public sealed class App : Application
{
    private readonly EventWaitHandle _activateEvent;
    private TrayAppContext? _context;

    public App(EventWaitHandle activateEvent)
    {
        _activateEvent = activateEvent;
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        Resources.MergedDictionaries.Add(new ThemesDictionary { Theme = ApplicationTheme.Light });
        Resources.MergedDictionaries.Add(new ControlsDictionary());
        ApplicationThemeManager.Apply(ApplicationTheme.Light);
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var settings = DataStore.LoadSettings();
        Loc.SetLanguage(settings.Language);
        ThemeManager.Apply(settings.Theme);
        ThemeManager.StartWatcher(Dispatcher);
        _context = new TrayAppContext(_activateEvent, settings);
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _context?.Dispose();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _context?.Dispose();
        _context = null;
        base.OnExit(e);
    }
}
