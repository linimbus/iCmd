using System.Drawing;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Windows.Forms;
using iCmd.Core;

namespace iCmd.UI;

/// <summary>
/// 设置窗口：使用标准 WinForms 控件与选项卡分组。
/// 包含常规、系统通知、MCP 服务三页。
/// </summary>
public sealed class SettingsForm : Form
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
    private CheckBox _startupCheck = null!;
    private CheckBox _notifyCheck = null!;
    private CheckBox _startupHintCheck = null!;

    private CheckBox _notificationsEnabledCheck = null!;
    private CheckBox _notificationBlinkCheck = null!;
    private readonly CheckBox[] _levelEnabled = new CheckBox[Levels.Length];
    private readonly CheckBox[] _levelPersistent = new CheckBox[Levels.Length];
    private readonly ComboBox[] _levelMode = new ComboBox[Levels.Length];
    private readonly DateTimePicker[] _levelStart = new DateTimePicker[Levels.Length];
    private readonly DateTimePicker[] _levelEnd = new DateTimePicker[Levels.Length];
    private Label _historyCount = null!;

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
    private NumericUpDown _portValue = null!;

    public SettingsForm(AppSettings settings, NotificationService? notifications = null)
    {
        _settings = settings;
        _notifications = notifications;

        Text = Loc.T("设置");
        Icon = AppIcons.Large;
        Font = Theme.Body;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowIcon = true;
        ClientSize = new Size(700, 680);

        BuildUi();
        LoadValues();

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(12, 12, 12, 0)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var tabs = new TabControl
        {
            Dock = DockStyle.Fill,
            Margin = Padding.Empty
        };

        BuildCommonPage(AddPage(tabs, Loc.T("常规")));
        BuildNotificationPage(AddPage(tabs, Loc.T("通知")));
        BuildMcpPage(AddPage(tabs, "MCP"));

        root.Controls.Add(tabs, 0, 0);
        root.Controls.Add(BuildFooter(), 0, 1);
        Controls.Add(root);
    }

    private static TableLayoutPanel AddPage(TabControl tabs, string title)
    {
        var page = new TabPage(title)
        {
            AutoScroll = true,
            Padding = new Padding(10),
            UseVisualStyleBackColor = true
        };

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        page.Controls.Add(content);
        tabs.TabPages.Add(page);
        return content;
    }

    private void BuildCommonPage(TableLayoutPanel content)
    {
        _languageCombo = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        foreach (var option in Loc.Options)
        {
            var label = option.Code.Length == 0
                ? Loc.T(option.NativeName)
                : option.NativeName;
            _languageCombo.Items.Add(new LanguageChoice(option.Code, label));
        }

        _startupCheck = CreateCheckBox(Loc.T("开机自启动"));
        _notifyCheck = CreateCheckBox(Loc.T("任务失败时通知（全局）"));
        _startupHintCheck = CreateCheckBox(Loc.T("显示启动提示"));

        var group = CreateGroup(Loc.T("常规"), out var table);
        AddRow(table, Loc.T("界面语言"), _languageCombo);
        AddWide(table, CreateHintLabel(Loc.T("保存设置后界面会立即更新；选择“跟随系统”时使用 Windows 显示语言。")));
        AddWide(table, _startupCheck);
        AddWide(table, _notifyCheck);
        AddWide(table, _startupHintCheck);
        AddWide(table, CreateHintLabel(Loc.T(
            "开机自启动优先写入当前用户注册表；若注册表被限制，会自动改用“启动”文件夹快捷方式。")));

        AddSection(content, group);
    }

    private void BuildNotificationPage(TableLayoutPanel content)
    {
        _notificationsEnabledCheck = CreateCheckBox(Loc.T("启用系统通知"));
        _historyCount = new Label
        {
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(10, 8, 0, 0)
        };

        _notificationBlinkCheck = CreateCheckBox(Loc.T("通知时闪烁托盘图标"));

        var serviceGroup = CreateGroup(Loc.T("通知服务"), out var serviceTable);
        AddWide(serviceTable, _notificationsEnabledCheck);
        AddWide(serviceTable, CreateHintLabel(Loc.T(
            "关闭后不再弹出系统通知，但来自 MCP 和任务的通知仍会记录到历史。")));
        AddWide(serviceTable, _notificationBlinkCheck);
        AddWide(serviceTable, CreateHintLabel(Loc.T(
            "关闭后通知到达时托盘图标保持常亮，不再闪烁。")));

        var historyRow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 4, 0, 0)
        };

        var viewHistory = Ui.CreateButton(Loc.T("查看通知记录…"), 120);
        viewHistory.Margin = new Padding(0, 0, 8, 0);
        viewHistory.Click += (_, _) => ShowNotificationHistory();
        historyRow.Controls.Add(viewHistory);

        var clearHistory = Ui.CreateButton(Loc.T("清空记录"), 96);
        clearHistory.Click += (_, _) => ClearNotificationHistory();
        historyRow.Controls.Add(clearHistory);
        historyRow.Controls.Add(_historyCount);
        AddWide(serviceTable, historyRow);
        AddSection(content, serviceGroup);

        var rulesGroup = CreateGroup(Loc.T("级别与时间段"), out var rulesTable);
        AddWide(rulesTable, CreateHintLabel(Loc.T(
            "每个级别可单独启用，并按时间段屏蔽或仅在指定时段显示；勾选“常驻”时，通知图标会一直保留在系统托盘，直到打开主窗口或手动清除。时间段支持跨午夜（例如 22:00–08:00）。")));

        var rules = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 6,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        rules.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        rules.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        rules.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        rules.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        rules.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        rules.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        rules.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var headers = new[]
        {
            Loc.T("级别"), Loc.T("启用"), Loc.T("时间段"), Loc.T("开始"), Loc.T("结束"), Loc.T("常驻")
        };
        for (var column = 0; column < headers.Length; column++)
        {
            rules.Controls.Add(new Label
            {
                Text = headers[column],
                AutoSize = true,
                ForeColor = SystemColors.GrayText,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(3, 2, 6, 4)
            }, column, 0);
        }

        for (var i = 0; i < Levels.Length; i++)
        {
            var row = i + 1;
            rules.RowCount = row + 1;
            rules.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            BuildLevelRow(rules, row, i);
        }

        AddWide(rulesTable, rules);
        AddSection(content, rulesGroup);
    }

    private void BuildLevelRow(TableLayoutPanel rules, int row, int index)
    {
        var level = Levels[index];

        rules.Controls.Add(new Label
        {
            Text = NotificationLevels.DisplayName(level),
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(3, 8, 12, 6)
        }, 0, row);

        _levelEnabled[index] = new CheckBox
        {
            Text = Loc.T("启用"),
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(3, 6, 12, 6)
        };
        rules.Controls.Add(_levelEnabled[index], 1, row);

        _levelMode[index] = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            MinimumSize = new Size(190, 0),
            Margin = new Padding(0, 4, 10, 4)
        };
        _levelMode[index].Items.AddRange(new object[]
        {
            Loc.T("始终显示"),
            Loc.T("屏蔽时间段"),
            Loc.T("仅在该时段显示")
        });
        var captured = index;
        _levelMode[index].SelectedIndexChanged += (_, _) => UpdateLevelInputs(captured);
        rules.Controls.Add(_levelMode[index], 2, row);

        _levelStart[index] = CreateTimePicker();
        _levelEnd[index] = CreateTimePicker();
        rules.Controls.Add(_levelStart[index], 3, row);
        rules.Controls.Add(_levelEnd[index], 4, row);

        _levelPersistent[index] = new CheckBox
        {
            Text = "",
            AccessibleName = Loc.T("常驻通知栏"),
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(6, 6, 3, 6)
        };
        rules.Controls.Add(_levelPersistent[index], 5, row);
    }

    private void BuildMcpPage(TableLayoutPanel content)
    {
        _mcpEnabledCheck = CreateCheckBox(Loc.T("启用 MCP 服务"));
        _mcpListCheck = CreateCheckBox(Loc.T("允许查询任务"));
        _mcpLogsCheck = CreateCheckBox(Loc.T("允许查看任务日志"));
        _mcpControlCheck = CreateCheckBox(Loc.T("允许控制任务（启动/停止/重启）"));
        _mcpNotifyCheck = CreateCheckBox(Loc.T("允许发送系统通知"));
        _mcpAddCheck = CreateCheckBox(Loc.T("允许添加任务"));
        _mcpUpdateCheck = CreateCheckBox(Loc.T("允许修改任务"));
        _mcpDeleteCheck = CreateCheckBox(Loc.T("允许删除任务"));

        var permissions = CreateGroup(Loc.T("访问权限"), out var permissionTable);
        AddWide(permissionTable, _mcpEnabledCheck);
        AddWide(permissionTable, _mcpListCheck);
        AddWide(permissionTable, _mcpLogsCheck);
        AddWide(permissionTable, _mcpControlCheck);
        AddWide(permissionTable, _mcpNotifyCheck);
        AddWide(permissionTable, _mcpAddCheck);
        AddWide(permissionTable, _mcpUpdateCheck);
        AddWide(permissionTable, _mcpDeleteCheck);
        AddWide(permissionTable, CreateHintLabel(Loc.T(
            "关闭的工具不会出现在 tools/list 中，直接调用也会被拒绝。")));
        AddSection(content, permissions);

        _addressCombo = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList
        };

        _portValue = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 65535,
            Width = 110,
            Margin = new Padding(0, 0, 6, 0)
        };

        var portRow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty
        };
        portRow.Controls.Add(_portValue);
        portRow.Controls.Add(new Label
        {
            Text = Loc.T("（1–65535）"),
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(0, 6, 0, 0)
        });

        var listen = CreateGroup(Loc.T("监听地址"), out var listenTable);
        AddRow(listenTable, Loc.T("监听地址"), _addressCombo);
        AddRow(listenTable, Loc.T("监听端口"), portRow);
        AddWide(listenTable, CreateHintLabel(Loc.T(
            "地址列表会自动列出本机 IPv4/IPv6。默认 0.0.0.0 监听所有 IPv4 网卡；:: 为 IPv6 双栈（同时接受 IPv4）。首次监听时 Windows 防火墙可能弹出允许提示；端口为独占绑定。仅本机使用可改为 127.0.0.1 或 ::1。")));
        AddSection(content, listen);

        _mcpAuthCheck = CreateCheckBox(Loc.T("启用 Basic 认证"));
        _tokenBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 4, 6, 4)
        };

        var generateToken = Ui.CreateButton(Loc.T("随机生成"), 96);
        generateToken.Click += (_, _) =>
        {
            _tokenBox.Text = GenerateToken();
            _tokenBox.Focus();
        };

        var tokenRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty
        };
        tokenRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        tokenRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        tokenRow.Controls.Add(_tokenBox, 0, 0);
        tokenRow.Controls.Add(generateToken, 1, 0);

        var copyConfig = Ui.CreateButton(Loc.T("复制 MCP 配置"), 132);
        copyConfig.Click += (_, _) => CopyMcpConfig();
        var copyRow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 4, 0, 0)
        };
        copyRow.Controls.Add(copyConfig);
        copyRow.Controls.Add(new Label
        {
            Text = Loc.T("复制端点与认证头，可直接粘贴到 MCP 客户端配置。"),
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(10, 8, 0, 0)
        });

        var auth = CreateGroup(Loc.T("认证与客户端配置"), out var authTable);
        AddWide(authTable, _mcpAuthCheck);
        AddRow(authTable, Loc.T("访问令牌"), tokenRow);
        AddWide(authTable, CreateHintLabel(Loc.T(
            "Basic 认证用户名可任意，密码为访问令牌；同时兼容 Authorization: Bearer <令牌>。")));
        AddWide(authTable, copyRow);
        AddSection(content, auth);
    }

    private Control BuildFooter()
    {
        // 单独一排放到最右侧；从右到左布局，先加入“取消”使其位于最右，视觉顺序为“确定、取消”。
        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = Padding.Empty,
            Padding = new Padding(0, 10, 0, 12)
        };

        var cancel = Ui.CreateDialogButton(Loc.T("取消"), this);
        cancel.Margin = Padding.Empty;
        cancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        var ok = Ui.CreateDialogButton(Loc.T("确定"), this);
        ok.Margin = new Padding(0, 0, 10, 0);
        ok.Click += (_, _) => Apply();

        footer.Controls.Add(cancel);
        footer.Controls.Add(ok);

        AcceptButton = ok;
        CancelButton = cancel;
        return footer;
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

        _startupCheck.Checked = StartupManager.IsEnabled();
        _notifyCheck.Checked = _settings.NotifyOnFailure;
        _startupHintCheck.Checked = _settings.ShowStartupHint;

        _notificationsEnabledCheck.Checked = _settings.NotificationsEnabled;
        for (var i = 0; i < Levels.Length; i++)
        {
            var rule = _settings.GetRule(Levels[i]);
            _levelEnabled[i].Checked = rule.Enabled;
            _levelPersistent[i].Checked = rule.Persistent;
            _levelMode[i].SelectedIndex = Math.Clamp((int)rule.WindowMode, 0, 2);
            _levelStart[i].Value = DateTime.Today.Add(
                ParseTime(rule.Start, hour: 22));
            _levelEnd[i].Value = DateTime.Today.Add(
                ParseTime(rule.End, hour: 8));
            UpdateLevelInputs(i);
        }

        UpdateHistoryCount();

        _notificationBlinkCheck.Checked = _settings.NotificationIconBlink;

        _mcpEnabledCheck.Checked = _settings.McpEnabled;
        _mcpListCheck.Checked = _settings.McpAllowList;
        _mcpLogsCheck.Checked = _settings.McpAllowLogs;
        _mcpControlCheck.Checked = _settings.McpAllowControl;
        _mcpNotifyCheck.Checked = _settings.McpAllowNotify;
        _mcpAddCheck.Checked = _settings.McpAllowAdd;
        _mcpUpdateCheck.Checked = _settings.McpAllowUpdate;
        _mcpDeleteCheck.Checked = _settings.McpAllowDelete;

        _mcpAuthCheck.Checked = _settings.McpAuthEnabled;
        _tokenBox.Text = _settings.McpToken;

        var addresses = GetLocalAddresses();
        var current = string.IsNullOrWhiteSpace(_settings.McpAddress)
            ? "0.0.0.0"
            : _settings.McpAddress.Trim();

        if (!addresses.Contains(current, StringComparer.OrdinalIgnoreCase))
            addresses.Insert(0, current);

        _addressCombo.Items.Clear();
        _addressCombo.Items.AddRange(addresses.Cast<object>().ToArray());
        _addressCombo.SelectedItem = addresses.FirstOrDefault(
            a => string.Equals(a, current, StringComparison.OrdinalIgnoreCase)) ?? "0.0.0.0";

        _portValue.Value = Math.Clamp(
            (decimal)(_settings.McpPort is > 0 and <= 65535 ? _settings.McpPort : 8765),
            _portValue.Minimum,
            _portValue.Maximum);
    }

    private void UpdateLevelInputs(int index)
    {
        if (_levelStart[index] == null || _levelEnd[index] == null) return;

        var limited = _levelMode[index].SelectedIndex is 1 or 2;
        _levelStart[index].Enabled = limited;
        _levelEnd[index].Enabled = limited;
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
            MessageBox.Show(this, Loc.T("通知服务尚未初始化。"), Loc.T("通知记录"),
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var form = new NotificationsForm(_notifications);
        form.ShowDialog(this);
        UpdateHistoryCount();
    }

    private void ClearNotificationHistory()
    {
        if (_notifications == null || _notifications.Count == 0) return;

        var answer = MessageBox.Show(
            this,
            Loc.F("确定要清空全部 {0} 条通知记录吗？", _notifications.Count),
            Loc.T("清空通知记录"),
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);

        if (answer != DialogResult.Yes) return;

        _notifications.Clear();
        UpdateHistoryCount();
    }

    private void CopyMcpConfig()
    {
        var authEnabled = _mcpAuthCheck.Checked;
        var token = _tokenBox.Text.Trim();
        if (authEnabled && token.Length == 0)
        {
            token = GenerateToken();
            _tokenBox.Text = token;
        }

        var address = _addressCombo.SelectedItem?.ToString() ?? "0.0.0.0";
        var port = (int)_portValue.Value;

        try
        {
            var json = McpServer.BuildClientConfig(address, port, authEnabled, token);
            Clipboard.SetText(json);
            MessageBox.Show(
                this,
                Loc.T("MCP 配置已复制到剪贴板。\n\n") +
                (authEnabled
                    ? Loc.T("配置中已包含 Authorization: Basic 认证头。")
                    : Loc.T("当前未启用 Basic 认证，配置中不包含认证头。")),
                Loc.T("MCP 配置"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                Loc.T("复制 MCP 配置失败：\n") + ex.Message,
                Loc.T("MCP 配置"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
    }

    private void Apply()
    {
        var address = _addressCombo.SelectedItem?.ToString()?.Trim() ?? "0.0.0.0";
        if (!IsValidAddress(address))
        {
            MessageBox.Show(
                this,
                Loc.T("监听地址无效，请从下拉列表中选择。"),
                Loc.T("设置"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        var startup = _startupCheck.Checked;
        var startupOk = startup
            ? StartupManager.SetEnabled(true)
            : !StartupManager.IsEnabled() || StartupManager.SetEnabled(false);
        if (!startupOk)
        {
            var reason = StartupManager.LastError;
            MessageBox.Show(
                this,
                Loc.T("开机自启动未能修改，已继续保存其他设置。\n\n") +
                (string.IsNullOrWhiteSpace(reason) ? "" : reason + "\n\n") +
                Loc.T("请确认当前用户有写入注册表或“启动”文件夹的权限。"),
                Loc.T("设置"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        if (_languageCombo.SelectedItem is LanguageChoice language)
            _settings.Language = language.Code;

        _settings.NotifyOnFailure = _notifyCheck.Checked;
        _settings.ShowStartupHint = _startupHintCheck.Checked;
        _settings.NotificationsEnabled = _notificationsEnabledCheck.Checked;
        _settings.NotificationIconBlink = _notificationBlinkCheck.Checked;

        for (var i = 0; i < Levels.Length; i++)
        {
            var rule = _settings.GetRule(Levels[i]);
            rule.Enabled = _levelEnabled[i].Checked;
            rule.Persistent = _levelPersistent[i].Checked;
            rule.WindowMode = (NotificationWindowMode)Math.Clamp(
                _levelMode[i].SelectedIndex, 0, 2);
            rule.Start = _levelStart[i].Value.ToString("HH:mm");
            rule.End = _levelEnd[i].Value.ToString("HH:mm");
        }

        _settings.McpEnabled = _mcpEnabledCheck.Checked;
        _settings.McpAllowList = _mcpListCheck.Checked;
        _settings.McpAllowLogs = _mcpLogsCheck.Checked;
        _settings.McpAllowControl = _mcpControlCheck.Checked;
        _settings.McpAllowNotify = _mcpNotifyCheck.Checked;
        _settings.McpAllowAdd = _mcpAddCheck.Checked;
        _settings.McpAllowUpdate = _mcpUpdateCheck.Checked;
        _settings.McpAllowDelete = _mcpDeleteCheck.Checked;
        _settings.McpAuthEnabled = _mcpAuthCheck.Checked;
        _settings.McpToken = _tokenBox.Text.Trim();
        if (_settings.McpAuthEnabled && _settings.McpToken.Length == 0)
            _settings.McpToken = GenerateToken();
        _settings.McpAddress = address;
        _settings.McpPort = (int)_portValue.Value;

        DataStore.SaveSettings(_settings);

        DialogResult = DialogResult.OK;
        Close();
    }

    private static CheckBox CreateCheckBox(string text)
    {
        return new CheckBox
        {
            Text = text,
            AutoSize = true,
            Margin = new Padding(3, 4, 3, 4)
        };
    }

    private static Label CreateHintLabel(string text)
    {
        return new Label
        {
            Text = text,
            AutoSize = true,
            MaximumSize = new Size(625, 0),
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(3, 4, 3, 2)
        };
    }

    private static GroupBox CreateGroup(string title, out TableLayoutPanel table)
    {
        var group = new GroupBox
        {
            Text = title,
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(10, 8, 10, 10),
            Margin = new Padding(0, 0, 0, 10)
        };

        table = CreateTable();
        group.Controls.Add(table);
        return group;
    }

    private static TableLayoutPanel CreateTable()
    {
        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return table;
    }

    private static DateTimePicker CreateTimePicker()
    {
        return new DateTimePicker
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "HH:mm",
            ShowUpDown = true,
            Width = 88,
            Margin = new Padding(0, 4, 8, 4)
        };
    }

    private static void AddSection(TableLayoutPanel content, Control section)
    {
        var row = content.Controls.Count;
        if (content.RowCount <= row)
        {
            content.RowCount = row + 1;
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        section.Dock = DockStyle.Top;
        section.Margin = new Padding(0, 0, 0, 10);
        content.Controls.Add(section, 0, row);
    }

    private static void AddRow(TableLayoutPanel table, string label, Control control)
    {
        var row = table.RowCount;
        table.RowCount = row + 1;
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.Controls.Add(new Label
        {
            Text = label,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(3, 6, 10, 6)
        }, 0, row);
        control.Dock = DockStyle.Fill;
        control.Margin = new Padding(3, 4, 3, 4);
        table.Controls.Add(control, 1, row);
    }

    private static void AddWide(TableLayoutPanel table, Control control)
    {
        var row = table.RowCount;
        table.RowCount = row + 1;
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        control.Margin = new Padding(3, 3, 3, 3);
        control.Dock = control is Label ? DockStyle.Top : DockStyle.Fill;
        table.Controls.Add(control, 0, row);
        table.SetColumnSpan(control, 2);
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
