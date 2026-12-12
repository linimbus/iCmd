using System.Drawing;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows.Forms;
using iCmd.Core;

namespace iCmd.UI;

/// <summary>设置窗口：标准 WinForms 控件与表单布局，不使用表格控件。</summary>
public sealed class SettingsForm : Form
{
    private readonly AppSettings _settings;

    private CheckBox _startupCheck = null!;
    private CheckBox _notifyCheck = null!;
    private CheckBox _startupHintCheck = null!;
    private CheckBox _mcpEnabledCheck = null!;
    private CheckBox _mcpListCheck = null!;
    private CheckBox _mcpLogsCheck = null!;
    private CheckBox _mcpControlCheck = null!;
    private CheckBox _mcpAddCheck = null!;
    private CheckBox _mcpUpdateCheck = null!;
    private CheckBox _mcpDeleteCheck = null!;
    private ComboBox _addressCombo = null!;
    private NumericUpDown _portValue = null!;

    public SettingsForm(AppSettings settings)
    {
        _settings = settings;

        Text = "设置";
        Icon = AppIcons.Large;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowIcon = true;
        ClientSize = new Size(470, 510);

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

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var row = 0;

        void AddContent(Control control)
        {
            content.RowCount = row + 1;
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            content.Controls.Add(control, 0, row);
            row++;
        }

        AddContent(BuildCommonGroup());
        AddContent(BuildMcpGroup());

        var scroll = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            Margin = Padding.Empty
        };
        scroll.Controls.Add(content);

        root.Controls.Add(scroll, 0, 0);
        root.Controls.Add(BuildFooter(), 0, 1);
        Controls.Add(root);
    }

    private Control BuildCommonGroup()
    {
        _startupCheck = CreateCheckBox("开机自启动");
        _notifyCheck = CreateCheckBox("任务失败时通知");
        _startupHintCheck = CreateCheckBox("显示启动提示");

        var table = CreateTable();
        AddWide(table, _startupCheck);
        AddWide(table, _notifyCheck);
        AddWide(table, _startupHintCheck);

        var group = CreateGroup("常规");
        group.Controls.Add(table);
        return group;
    }

    private Control BuildMcpGroup()
    {
        _mcpEnabledCheck = CreateCheckBox("启用 MCP 服务");
        _mcpListCheck = CreateCheckBox("允许查询任务");
        _mcpLogsCheck = CreateCheckBox("允许查看任务日志");
        _mcpControlCheck = CreateCheckBox("允许控制任务（启动/停止/重启）");
        _mcpAddCheck = CreateCheckBox("允许添加任务");
        _mcpUpdateCheck = CreateCheckBox("允许修改任务");
        _mcpDeleteCheck = CreateCheckBox("允许删除任务");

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
            Text = "（1–65535）",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(0, 6, 0, 0)
        });

        var hint = new Label
        {
            Text = "监听地址会自动列出本机 IP。默认 127.0.0.1 仅本机可访问；0.0.0.0 表示所有网卡，可能需要管理员权限。",
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(3, 2, 3, 4)
        };

        var table = CreateTable();
        AddWide(table, _mcpEnabledCheck);
        AddWide(table, _mcpListCheck);
        AddWide(table, _mcpLogsCheck);
        AddWide(table, _mcpControlCheck);
        AddWide(table, _mcpAddCheck);
        AddWide(table, _mcpUpdateCheck);
        AddWide(table, _mcpDeleteCheck);
        AddRow(table, "监听地址", _addressCombo);
        AddRow(table, "监听端口", portRow);
        AddWide(table, hint);

        var group = CreateGroup("MCP 服务");
        group.Controls.Add(table);
        return group;
    }

    private Control BuildFooter()
    {
        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = Padding.Empty,
            Padding = new Padding(0, 8, 0, 10)
        };

        var ok = Ui.CreateButton("确定");
        ok.Margin = new Padding(8, 0, 0, 0);
        ok.Click += (_, _) => Apply();

        var cancel = Ui.CreateButton("取消");
        cancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        footer.Controls.Add(ok);
        footer.Controls.Add(cancel);

        AcceptButton = ok;
        CancelButton = cancel;
        return footer;
    }

    private void LoadValues()
    {
        _startupCheck.Checked = StartupManager.IsEnabled();
        _notifyCheck.Checked = _settings.NotifyOnFailure;
        _startupHintCheck.Checked = _settings.ShowStartupHint;

        _mcpEnabledCheck.Checked = _settings.McpEnabled;
        _mcpListCheck.Checked = _settings.McpAllowList;
        _mcpLogsCheck.Checked = _settings.McpAllowLogs;
        _mcpControlCheck.Checked = _settings.McpAllowControl;
        _mcpAddCheck.Checked = _settings.McpAllowAdd;
        _mcpUpdateCheck.Checked = _settings.McpAllowUpdate;
        _mcpDeleteCheck.Checked = _settings.McpAllowDelete;

        var addresses = GetLocalAddresses();
        var current = string.IsNullOrWhiteSpace(_settings.McpAddress)
            ? "127.0.0.1"
            : _settings.McpAddress.Trim();

        if (!addresses.Contains(current, StringComparer.OrdinalIgnoreCase))
            addresses.Insert(0, current);

        _addressCombo.Items.Clear();
        _addressCombo.Items.AddRange(addresses.Cast<object>().ToArray());
        _addressCombo.SelectedItem = addresses.FirstOrDefault(
            a => string.Equals(a, current, StringComparison.OrdinalIgnoreCase)) ?? "127.0.0.1";

        _portValue.Value = Math.Clamp(
            (decimal)(_settings.McpPort is > 0 and <= 65535 ? _settings.McpPort : 8765),
            _portValue.Minimum,
            _portValue.Maximum);
    }

    private void Apply()
    {
        var address = _addressCombo.SelectedItem?.ToString()?.Trim() ?? "127.0.0.1";
        if (!IsValidAddress(address))
        {
            MessageBox.Show(
                this,
                "监听地址无效，请从下拉列表中选择。",
                "设置",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        var startup = _startupCheck.Checked;
        if (startup != StartupManager.IsEnabled() && !StartupManager.SetEnabled(startup))
        {
            MessageBox.Show(
                this,
                "无法修改开机启动项。\n\n请确认当前用户有写入注册表 HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run 的权限。",
                "设置",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        _settings.NotifyOnFailure = _notifyCheck.Checked;
        _settings.ShowStartupHint = _startupHintCheck.Checked;
        _settings.McpEnabled = _mcpEnabledCheck.Checked;
        _settings.McpAllowList = _mcpListCheck.Checked;
        _settings.McpAllowLogs = _mcpLogsCheck.Checked;
        _settings.McpAllowControl = _mcpControlCheck.Checked;
        _settings.McpAllowAdd = _mcpAddCheck.Checked;
        _settings.McpAllowUpdate = _mcpUpdateCheck.Checked;
        _settings.McpAllowDelete = _mcpDeleteCheck.Checked;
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

    private static GroupBox CreateGroup(string title)
    {
        return new GroupBox
        {
            Text = title,
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(8, 6, 8, 10),
            Margin = new Padding(0, 0, 0, 10)
        };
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

    private static bool IsValidAddress(string address)
    {
        if (address.Length == 0) return false;
        if (address.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (address is "*" or "+" or "0.0.0.0") return true;
        return IPAddress.TryParse(address, out _);
    }

    private static List<string> GetLocalAddresses()
    {
        var result = new List<string> { "127.0.0.1", "0.0.0.0" };

        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                foreach (var info in nic.GetIPProperties().UnicastAddresses)
                {
                    if (info.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var text = info.Address.ToString();
                    if (text == "127.0.0.1") continue;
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
}
