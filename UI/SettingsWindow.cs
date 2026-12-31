using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using iCmd.Core;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace iCmd.UI;

/// <summary>设置窗口：常规、通知与 MCP 服务三页，使用 Fluent 卡片与选项卡布局。</summary>
public sealed class SettingsWindow : FluentWindow
{
    private static readonly NotificationLevel[] Levels =
    {
        NotificationLevel.Minor,
        NotificationLevel.Normal,
        NotificationLevel.Urgent
    };

    private readonly AppSettings _settings;
    private readonly NotificationService? _notifications;

    private ComboBox _languageCombo = null!;
    private ComboBox _themeCombo = null!;
    private CheckBox _startupCheck = null!;
    private CheckBox _notifyCheck = null!;
    private CheckBox _startupHintCheck = null!;

    private CheckBox _notificationsEnabledCheck = null!;
    private CheckBox _notificationBlinkCheck = null!;
    private readonly CheckBox[] _levelEnabled = new CheckBox[Levels.Length];
    private readonly CheckBox[] _levelPersistent = new CheckBox[Levels.Length];
    private readonly ComboBox[] _levelMode = new ComboBox[Levels.Length];
    private readonly TimeField[] _levelStart = new TimeField[Levels.Length];
    private readonly TimeField[] _levelEnd = new TimeField[Levels.Length];
    private TextBlock _historyCount = null!;

    private CheckBox _mcpEnabledCheck = null!;
    private CheckBox _mcpListCheck = null!;
    private CheckBox _mcpLogsCheck = null!;
    private CheckBox _mcpControlCheck = null!;
    private CheckBox _mcpNotifyCheck = null!;
    private CheckBox _mcpAddCheck = null!;
    private CheckBox _mcpUpdateCheck = null!;
    private CheckBox _mcpDeleteCheck = null!;
    private CheckBox _mcpAuthCheck = null!;
    private TextBox _tokenBox = null!;
    private ComboBox _addressCombo = null!;
    private NumberBox _portValue = null!;

    public SettingsWindow(AppSettings settings, NotificationService? notifications = null)
    {
        _settings = settings;
        _notifications = notifications;

        var title = Loc.T("设置");
        Ui.InitWindow(this, title, 900, 700, minWidth: 780, minHeight: 520);
        BuildUi(title);
        LoadValues();
    }

    private void BuildUi(string title)
    {
        var body = Ui.CreateShell(this, title, showMinimize: false, showMaximize: false);
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var tabs = new TabControl
        {
            Margin = new Thickness(16, 8, 16, 0)
        };
        BuildCommonPage(AddTab(tabs, Loc.T("常规")));
        BuildNotificationPage(AddTab(tabs, Loc.T("通知")));
        BuildMcpPage(AddTab(tabs, "MCP"));
        Grid.SetRow(tabs, 0);
        body.Children.Add(tabs);

        var footerHost = new Border { Padding = new Thickness(16, 10, 16, 14) };
        var ok = Ui.PrimaryButton(Loc.T("确定"), SymbolRegular.Checkmark24, 36, 96);
        ok.IsDefault = true;
        ok.Click += (_, _) => Apply();
        var cancel = Ui.Button(Loc.T("取消"), null, ControlAppearance.Secondary, 36, 96);
        cancel.IsCancel = true;
        cancel.Click += (_, _) => Ui.CloseDialog(this, false);
        footerHost.Child = Ui.Footer(ok, cancel);
        Grid.SetRow(footerHost, 1);
        body.Children.Add(footerHost);
    }

    private static StackPanel AddTab(TabControl tabs, string header)
    {
        var stack = new StackPanel { Margin = new Thickness(14, 12, 14, 4) };
        var scroll = new ScrollViewer
        {
            Content = stack,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false
        };
        tabs.Items.Add(new TabItem { Header = header, Content = scroll });
        return stack;
    }

    private void BuildCommonPage(StackPanel content)
    {
        _languageCombo = Ui.Combo(Array.Empty<string>());
        foreach (var option in Loc.Options)
        {
            var label = option.Code.Length == 0
                ? Loc.T(option.NativeName)
                : option.NativeName;
            _languageCombo.Items.Add(new LanguageChoice(option.Code, label));
        }

        _themeCombo = Ui.Combo(new[]
        {
            Loc.T("跟随系统"),
            Loc.T("浅色"),
            Loc.T("深色")
        });

        _startupCheck = Ui.CheckBox(Loc.T("开机自启动"));
        _notifyCheck = Ui.CheckBox(Loc.T("任务失败时通知（全局）"));
        _startupHintCheck = Ui.CheckBox(Loc.T("显示启动提示"));

        var form = new FormGrid();
        form.Row(Loc.T("界面语言"), _languageCombo);
        form.Wide(Ui.Hint(Loc.T("保存设置后界面会立即更新；选择“跟随系统”时使用 Windows 显示语言。")));
        form.Row(Loc.T("界面主题"), _themeCombo);
        form.Wide(Ui.Hint(Loc.T("保存设置后主题会立即生效；选择“跟随系统”时自动匹配 Windows 的深浅色模式。")));
        form.Wide(_startupCheck);
        form.Wide(_notifyCheck);
        form.Wide(_startupHintCheck);
        form.Wide(Ui.Hint(Loc.T(
            "开机自启动优先写入当前用户注册表；若注册表被限制，会自动改用“启动”文件夹快捷方式。")));
        content.Children.Add(Ui.GroupCard(Loc.T("常规"), form.Root));
    }

    private void BuildNotificationPage(StackPanel content)
    {
        _notificationsEnabledCheck = Ui.CheckBox(Loc.T("启用系统通知"));
        _notificationBlinkCheck = Ui.CheckBox(Loc.T("通知时闪烁托盘图标"));
        _historyCount = new TextBlock
        {
            Foreground = Ui.TextSecondary,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0)
        };

        var title = Loc.T("通知服务");
        var serviceStack = new StackPanel();
        serviceStack.Children.Add(_notificationsEnabledCheck);
        serviceStack.Children.Add(Ui.Hint(Loc.T(
            "关闭后不再弹出系统通知，但来自 MCP 和任务的通知仍会记录到历史。")));
        serviceStack.Children.Add(_notificationBlinkCheck);
        serviceStack.Children.Add(Ui.Hint(Loc.T(
            "关闭后通知到达时托盘图标保持常亮，不再闪烁。")));

        var historyRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0)
        };
        var viewHistory = Ui.Button(Loc.T("查看通知记录…"), SymbolRegular.History24, ControlAppearance.Secondary, 34, 136);
        viewHistory.Margin = new Thickness(0, 0, 8, 0);
        viewHistory.Click += (_, _) => ShowNotificationHistory();
        var clearHistory = Ui.Button(Loc.T("清空记录"), SymbolRegular.Delete24, ControlAppearance.Secondary, 34, 108);
        clearHistory.Click += (_, _) => ClearNotificationHistory();
        historyRow.Children.Add(viewHistory);
        historyRow.Children.Add(clearHistory);
        historyRow.Children.Add(_historyCount);
        serviceStack.Children.Add(historyRow);
        content.Children.Add(Ui.GroupCard(title, serviceStack));

        var rulesStack = new StackPanel();
        rulesStack.Children.Add(Ui.Hint(Loc.T(
            "每个级别可单独启用，并按时间段屏蔽或仅在指定时段显示；勾选“常驻”时，通知图标会一直保留在系统托盘，直到打开主窗口或手动清除。时间段支持跨午夜（例如 22:00–08:00）。")));

        var rules = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        rules.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rules.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rules.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rules.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rules.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rules.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rules.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var headers = new[]
        {
            Loc.T("级别"), Loc.T("启用"), Loc.T("时间段"), Loc.T("开始"), Loc.T("结束"), Loc.T("常驻")
        };
        for (var column = 0; column < headers.Length; column++)
        {
            var header = new TextBlock
            {
                Text = headers[column],
                Foreground = Ui.TextSecondary,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(3, 2, 8, 6)
            };
            Grid.SetRow(header, 0);
            Grid.SetColumn(header, column);
            rules.Children.Add(header);
        }

        for (var i = 0; i < Levels.Length; i++)
        {
            rules.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            BuildLevelRow(rules, i + 1, i);
        }

        rulesStack.Children.Add(rules);
        content.Children.Add(Ui.GroupCard(Loc.T("级别与时间段"), rulesStack));
    }

    private void BuildLevelRow(Grid rules, int row, int index)
    {
        var level = Levels[index];

        var name = new TextBlock
        {
            Text = NotificationLevels.DisplayName(level),
            Foreground = Ui.TextPrimary,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(3, 8, 12, 4)
        };
        Grid.SetRow(name, row);
        Grid.SetColumn(name, 0);
        rules.Children.Add(name);

        _levelEnabled[index] = new CheckBox
        {
            Content = Loc.T("启用"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(3, 6, 12, 4)
        };
        Grid.SetRow(_levelEnabled[index], row);
        Grid.SetColumn(_levelEnabled[index], 1);
        rules.Children.Add(_levelEnabled[index]);

        _levelMode[index] = Ui.Combo(new[]
        {
            Loc.T("始终显示"),
            Loc.T("屏蔽时间段"),
            Loc.T("仅在该时段显示")
        });
        _levelMode[index].MinWidth = 190;
        _levelMode[index].Margin = new Thickness(0, 4, 10, 4);
        var captured = index;
        _levelMode[index].SelectionChanged += (_, _) =>
        {
            UpdateLevelInputs(captured);
            _levelMode[captured].ToolTip = _levelMode[captured].SelectedItem?.ToString();
        };
        Grid.SetRow(_levelMode[index], row);
        Grid.SetColumn(_levelMode[index], 2);
        rules.Children.Add(_levelMode[index]);

        _levelStart[index] = new TimeField(new TimeSpan(22, 0, 0));
        _levelStart[index].Margin = new Thickness(0, 4, 8, 4);
        Grid.SetRow(_levelStart[index], row);
        Grid.SetColumn(_levelStart[index], 3);
        rules.Children.Add(_levelStart[index]);

        _levelEnd[index] = new TimeField(new TimeSpan(8, 0, 0));
        _levelEnd[index].Margin = new Thickness(0, 4, 4, 4);
        Grid.SetRow(_levelEnd[index], row);
        Grid.SetColumn(_levelEnd[index], 4);
        rules.Children.Add(_levelEnd[index]);

        _levelPersistent[index] = new CheckBox
        {
            Content = "",
            ToolTip = Loc.T("常驻通知栏"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 6, 3, 4)
        };
        Grid.SetRow(_levelPersistent[index], row);
        Grid.SetColumn(_levelPersistent[index], 5);
        rules.Children.Add(_levelPersistent[index]);
    }

    private void BuildMcpPage(StackPanel content)
    {
        _mcpEnabledCheck = Ui.CheckBox(Loc.T("启用 MCP 服务"));
        _mcpListCheck = Ui.CheckBox(Loc.T("允许查询任务"));
        _mcpLogsCheck = Ui.CheckBox(Loc.T("允许查看任务日志"));
        _mcpControlCheck = Ui.CheckBox(Loc.T("允许控制任务（启动/停止/重启）"));
        _mcpNotifyCheck = Ui.CheckBox(Loc.T("允许发送系统通知"));
        _mcpAddCheck = Ui.CheckBox(Loc.T("允许添加任务"));
        _mcpUpdateCheck = Ui.CheckBox(Loc.T("允许修改任务"));
        _mcpDeleteCheck = Ui.CheckBox(Loc.T("允许删除任务"));

        var permissions = new StackPanel();
        permissions.Children.Add(_mcpEnabledCheck);
        var permGrid = new Grid { Margin = new Thickness(0, 4, 0, 6) };
        permGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        permGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var r = 0; r < 4; r++)
            permGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        void Place(CheckBox box, int row, int column)
        {
            box.Margin = new Thickness(0, 5, 12, 5);
            Grid.SetRow(box, row);
            Grid.SetColumn(box, column);
            permGrid.Children.Add(box);
        }

        Place(_mcpListCheck, 0, 0);
        Place(_mcpLogsCheck, 0, 1);
        Place(_mcpControlCheck, 1, 0);
        Place(_mcpNotifyCheck, 1, 1);
        Place(_mcpAddCheck, 2, 0);
        Place(_mcpUpdateCheck, 2, 1);
        _mcpDeleteCheck.Margin = new Thickness(0, 5, 12, 5);
        Grid.SetRow(_mcpDeleteCheck, 3);
        Grid.SetColumn(_mcpDeleteCheck, 0);
        permGrid.Children.Add(_mcpDeleteCheck);

        permissions.Children.Add(permGrid);
        permissions.Children.Add(Ui.Hint(Loc.T(
            "关闭的工具不会出现在 tools/list 中，直接调用也会被拒绝。")));
        content.Children.Add(Ui.GroupCard(Loc.T("访问权限"), permissions));

        _addressCombo = Ui.Combo(Array.Empty<string>());
        _portValue = Ui.NumberBox(1, 65535, 8765, width: 120);

        var portRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        _portValue.Margin = new Thickness(0, 0, 8, 0);
        portRow.Children.Add(_portValue);
        portRow.Children.Add(new TextBlock
        {
            Text = Loc.T("（1–65535）"),
            Foreground = Ui.TextSecondary,
            VerticalAlignment = VerticalAlignment.Center
        });

        var listen = new FormGrid();
        listen.Row(Loc.T("监听地址"), _addressCombo);
        listen.Row(Loc.T("监听端口"), portRow);
        listen.Wide(Ui.Hint(Loc.T(
            "地址列表会自动列出本机 IPv4/IPv6。默认 0.0.0.0 监听所有 IPv4 网卡；:: 为 IPv6 双栈（同时接受 IPv4）。首次监听时 Windows 防火墙可能弹出允许提示；端口为独占绑定。仅本机使用可改为 127.0.0.1 或 ::1。")));
        content.Children.Add(Ui.GroupCard(Loc.T("监听地址"), listen.Root));

        _mcpAuthCheck = Ui.CheckBox(Loc.T("启用 Basic 认证"));
        _tokenBox = Ui.Input();
        _tokenBox.Margin = new Thickness(0, 0, 8, 0);

        var tokenGrid = new Grid();
        tokenGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tokenGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_tokenBox, 0);
        tokenGrid.Children.Add(_tokenBox);
        var generateToken = Ui.Button(Loc.T("随机生成"), null, ControlAppearance.Secondary, 34, 96);
        generateToken.Click += (_, _) =>
        {
            _tokenBox.Text = GenerateToken();
            _tokenBox.Focus();
        };
        Grid.SetColumn(generateToken, 1);
        tokenGrid.Children.Add(generateToken);

        var copyConfig = Ui.Button(Loc.T("复制 MCP 配置"), SymbolRegular.Copy24, ControlAppearance.Secondary, 36, 150);
        copyConfig.Click += (_, _) => CopyMcpConfig();
        var copyRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        copyConfig.Margin = new Thickness(0, 0, 10, 0);
        copyRow.Children.Add(copyConfig);
        copyRow.Children.Add(new TextBlock
        {
            Text = Loc.T("复制端点与认证头，可直接粘贴到 MCP 客户端配置。"),
            Foreground = Ui.TextSecondary,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        });

        var auth = new FormGrid();
        auth.Wide(_mcpAuthCheck);
        auth.Row(Loc.T("访问令牌"), tokenGrid);
        auth.Wide(Ui.Hint(Loc.T(
            "Basic 认证用户名可任意，密码为访问令牌；同时兼容 Authorization: Bearer <令牌>。")));
        auth.Wide(copyRow);
        content.Children.Add(Ui.GroupCard(Loc.T("认证与客户端配置"), auth.Root));
    }

    private void LoadValues()
    {
        var language = Loc.Normalize(_settings.Language) ?? Loc.AutoCode;
        for (var i = 0; i < _languageCombo.Items.Count; i++)
        {
            if (_languageCombo.Items[i] is LanguageChoice choice &&
                string.Equals(choice.Code, language, StringComparison.OrdinalIgnoreCase))
            {
                _languageCombo.SelectedIndex = i;
                break;
            }
        }

        if (_languageCombo.SelectedIndex < 0) _languageCombo.SelectedIndex = 0;

        _themeCombo.SelectedIndex = _settings.Theme switch
        {
            ThemeManager.LightTheme => 1,
            ThemeManager.DarkTheme => 2,
            _ => 0
        };

        _startupCheck.IsChecked = StartupManager.IsEnabled();
        _notifyCheck.IsChecked = _settings.NotifyOnFailure;
        _startupHintCheck.IsChecked = _settings.ShowStartupHint;

        _notificationsEnabledCheck.IsChecked = _settings.NotificationsEnabled;
        for (var i = 0; i < Levels.Length; i++)
        {
            var rule = _settings.GetRule(Levels[i]);
            _levelEnabled[i].IsChecked = rule.Enabled;
            _levelPersistent[i].IsChecked = rule.Persistent;
            _levelMode[i].SelectedIndex = Math.Clamp((int)rule.WindowMode, 0, 2);
            _levelStart[i].Value = ParseTime(rule.Start, hour: 22);
            _levelEnd[i].Value = ParseTime(rule.End, hour: 8);
            UpdateLevelInputs(i);
        }

        UpdateHistoryCount();

        _notificationBlinkCheck.IsChecked = _settings.NotificationIconBlink;

        _mcpEnabledCheck.IsChecked = _settings.McpEnabled;
        _mcpListCheck.IsChecked = _settings.McpAllowList;
        _mcpLogsCheck.IsChecked = _settings.McpAllowLogs;
        _mcpControlCheck.IsChecked = _settings.McpAllowControl;
        _mcpNotifyCheck.IsChecked = _settings.McpAllowNotify;
        _mcpAddCheck.IsChecked = _settings.McpAllowAdd;
        _mcpUpdateCheck.IsChecked = _settings.McpAllowUpdate;
        _mcpDeleteCheck.IsChecked = _settings.McpAllowDelete;

        _mcpAuthCheck.IsChecked = _settings.McpAuthEnabled;
        _tokenBox.Text = _settings.McpToken;

        var addresses = GetLocalAddresses();
        var current = string.IsNullOrWhiteSpace(_settings.McpAddress)
            ? "0.0.0.0"
            : _settings.McpAddress.Trim();

        if (!addresses.Contains(current, StringComparer.OrdinalIgnoreCase))
            addresses.Insert(0, current);

        _addressCombo.Items.Clear();
        foreach (var address in addresses)
            _addressCombo.Items.Add(address);
        _addressCombo.SelectedItem = addresses.FirstOrDefault(
            a => string.Equals(a, current, StringComparison.OrdinalIgnoreCase)) ?? "0.0.0.0";

        _portValue.Value = Math.Clamp(
            _settings.McpPort is > 0 and <= 65535 ? _settings.McpPort : 8765,
            _portValue.Minimum,
            _portValue.Maximum);
    }

    private void UpdateLevelInputs(int index)
    {
        if (_levelStart[index] == null || _levelEnd[index] == null) return;

        var limited = _levelMode[index].SelectedIndex is 1 or 2;
        _levelStart[index].IsEnabled = limited;
        _levelEnd[index].IsEnabled = limited;
    }

    private void UpdateHistoryCount()
    {
        if (_historyCount == null) return;

        _historyCount.Text = _notifications == null
            ? ""
            : Loc.F("共 {0} 条，最多保留 {1} 条",
                _notifications.Count, NotificationService.MaxHistory);
    }

    private void ShowNotificationHistory()
    {
        if (_notifications == null)
        {
            Dialogs.Alert(this, Loc.T("通知记录"), Loc.T("通知服务尚未初始化。"), Loc.T("确定"));
            return;
        }

        var window = new NotificationsWindow(_notifications);
        Ui.ShowModal(window, this);
        UpdateHistoryCount();
    }

    private void ClearNotificationHistory()
    {
        if (_notifications == null || _notifications.Count == 0) return;

        var answer = Dialogs.Confirm(
            this,
            Loc.T("清空通知记录"),
            Loc.F("确定要清空全部 {0} 条通知记录吗？", _notifications.Count),
            Loc.T("确定"),
            Loc.T("取消"),
            danger: true);

        if (!answer) return;

        _notifications.Clear();
        UpdateHistoryCount();
    }

    private void CopyMcpConfig()
    {
        var authEnabled = _mcpAuthCheck.IsChecked == true;
        var token = _tokenBox.Text.Trim();
        if (authEnabled && token.Length == 0)
        {
            token = GenerateToken();
            _tokenBox.Text = token;
        }

        var address = _addressCombo.SelectedItem?.ToString() ?? "0.0.0.0";
        var port = (int)Math.Round(Ui.NumberValue(_portValue, 8765));

        try
        {
            var json = McpServer.BuildClientConfig(address, port, authEnabled, token);
            Clipboard.SetText(json);
            Dialogs.Alert(
                this,
                Loc.T("MCP 配置"),
                Loc.T("MCP 配置已复制到剪贴板。\n\n") +
                (authEnabled
                    ? Loc.T("配置中已包含 Authorization: Basic 认证头。")
                    : Loc.T("当前未启用 Basic 认证，配置中不包含认证头。")),
                Loc.T("确定"));
        }
        catch (Exception ex)
        {
            Dialogs.Alert(
                this,
                Loc.T("MCP 配置"),
                Loc.T("复制 MCP 配置失败：\n") + ex.Message,
                Loc.T("确定"));
        }
    }

    private void Apply()
    {
        var address = _addressCombo.SelectedItem?.ToString()?.Trim() ?? "0.0.0.0";
        if (!IsValidAddress(address))
        {
            Dialogs.Alert(this, Loc.T("设置"), Loc.T("监听地址无效，请从下拉列表中选择。"), Loc.T("确定"));
            return;
        }

        var startup = _startupCheck.IsChecked == true;
        var startupOk = startup
            ? StartupManager.SetEnabled(true)
            : !StartupManager.IsEnabled() || StartupManager.SetEnabled(false);
        if (!startupOk)
        {
            var reason = StartupManager.LastError;
            Dialogs.Alert(
                this,
                Loc.T("设置"),
                Loc.T("开机自启动未能修改，已继续保存其他设置。\n\n") +
                (string.IsNullOrWhiteSpace(reason) ? "" : reason + "\n\n") +
                Loc.T("请确认当前用户有写入注册表或“启动”文件夹的权限。"),
                Loc.T("确定"));
        }

        if (_languageCombo.SelectedItem is LanguageChoice language)
            _settings.Language = language.Code;

        _settings.Theme = _themeCombo.SelectedIndex switch
        {
            1 => ThemeManager.LightTheme,
            2 => ThemeManager.DarkTheme,
            _ => ThemeManager.SystemTheme
        };
        // 立即应用主题；ThemeManager.Applied 事件会让托盘上下文重建已打开的窗口。
        ThemeManager.Apply(_settings.Theme);

        _settings.NotifyOnFailure = _notifyCheck.IsChecked == true;
        _settings.ShowStartupHint = _startupHintCheck.IsChecked == true;
        _settings.NotificationsEnabled = _notificationsEnabledCheck.IsChecked == true;
        _settings.NotificationIconBlink = _notificationBlinkCheck.IsChecked == true;

        for (var i = 0; i < Levels.Length; i++)
        {
            var rule = _settings.GetRule(Levels[i]);
            rule.Enabled = _levelEnabled[i].IsChecked == true;
            rule.Persistent = _levelPersistent[i].IsChecked == true;
            rule.WindowMode = (NotificationWindowMode)Math.Clamp(
                _levelMode[i].SelectedIndex, 0, 2);
            var start = _levelStart[i].Value;
            var end = _levelEnd[i].Value;
            rule.Start = $"{start.Hours:00}:{start.Minutes:00}";
            rule.End = $"{end.Hours:00}:{end.Minutes:00}";
        }

        _settings.McpEnabled = _mcpEnabledCheck.IsChecked == true;
        _settings.McpAllowList = _mcpListCheck.IsChecked == true;
        _settings.McpAllowLogs = _mcpLogsCheck.IsChecked == true;
        _settings.McpAllowControl = _mcpControlCheck.IsChecked == true;
        _settings.McpAllowNotify = _mcpNotifyCheck.IsChecked == true;
        _settings.McpAllowAdd = _mcpAddCheck.IsChecked == true;
        _settings.McpAllowUpdate = _mcpUpdateCheck.IsChecked == true;
        _settings.McpAllowDelete = _mcpDeleteCheck.IsChecked == true;
        _settings.McpAuthEnabled = _mcpAuthCheck.IsChecked == true;
        _settings.McpToken = _tokenBox.Text.Trim();
        if (_settings.McpAuthEnabled && _settings.McpToken.Length == 0)
            _settings.McpToken = GenerateToken();
        _settings.McpAddress = address;
        _settings.McpPort = (int)Math.Round(Ui.NumberValue(_portValue, 8765));

        DataStore.SaveSettings(_settings);

        Ui.CloseDialog(this, true);
    }

    private static TimeSpan ParseTime(string? value, int hour)
    {
        return TaskDefinition.TryParseDailyTime(value, out var time)
            ? time
            : new TimeSpan(hour, 0, 0);
    }

    private static string GenerateToken()
    {
        return Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
    }

    private static bool IsValidAddress(string address)
    {
        if (address.Length == 0) return false;
        if (address.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (address is "*" or "+" or "0.0.0.0") return true;
        return IPAddress.TryParse(address, out _);
    }

    private static List<string> GetLocalAddresses()
    {
        var result = new List<string> { "0.0.0.0", "::", "127.0.0.1", "::1" };

        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                foreach (var info in nic.GetIPProperties().UnicastAddresses)
                {
                    if (info.Address.AddressFamily is not
                        (AddressFamily.InterNetwork or AddressFamily.InterNetworkV6))
                    {
                        continue;
                    }

                    if (info.Address.AddressFamily == AddressFamily.InterNetworkV6 &&
                        info.Address.IsIPv6Multicast)
                    {
                        continue;
                    }

                    var text = info.Address.ToString();
                    if (text is "127.0.0.1" or "::1") continue;
                    if (!result.Contains(text, StringComparer.OrdinalIgnoreCase))
                        result.Add(text);
                }
            }
        }
        catch
        {
            // 网卡信息读取失败时只保留回环与所有网卡
        }

        return result;
    }

    private sealed class LanguageChoice
    {
        public LanguageChoice(string code, string label)
        {
            Code = code;
            Label = label;
        }

        public string Code { get; }
        public string Label { get; }

        public override string ToString() => Label;
    }
}
