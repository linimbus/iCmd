using System.Drawing;
using System.Windows.Forms;
using iCmd.Core;

namespace iCmd.UI;

/// <summary>任务编辑窗口：仅使用标准 WinForms 控件和表格布局，不包含自绘或美化元素。</summary>
public sealed class TaskEditorForm : Form
{
    private readonly TaskDefinition _source;
    private readonly bool _isNew;

    private TextBox _nameBox = null!;
    private TextBox _fileBox = null!;
    private TextBox _argsBox = null!;
    private TextBox _dirBox = null!;
    private ComboBox _scheduleCombo = null!;
    private ComboBox _unitCombo = null!;
    private ComboBox _encodingCombo = null!;
    private NumericUpDown _intervalValue = null!;
    private NumericUpDown _timeoutValue = null!;
    private DateTimePicker _dailyPicker = null!;
    private CheckBox _enabledCheck = null!;
    private CheckBox _startupCheck = null!;
    private CheckBox _captureCheck = null!;
    private CheckBox _multiInstanceCheck = null!;
    private NumericUpDown _maxInstancesValue = null!;
    private Label _multiInstanceHint = null!;
    private CheckBox _retryCheck = null!;
    private NumericUpDown _retryIntervalValue = null!;
    private Label _retryHint = null!;
    private CheckBox _notifyCheck = null!;
    private CheckBox _successNotifyCheck = null!;
    private Label _notifyHint = null!;
    private CheckBox _beforeNotifyCheck = null!;
    private ComboBox _beforeNotifyLevel = null!;
    private TextBox _beforeNotifyMessage = null!;
    private Label _beforeNotifyHint = null!;
    private TableLayoutPanel _intervalGroup = null!;
    private TableLayoutPanel _dailyGroup = null!;
    private Label _errorLabel = null!;
    private Button _saveButton = null!;
    private RadioButton _headlessRadio = null!;
    private RadioButton _headedRadio = null!;
    private Label _modeHint = null!;
    private TextBox _hotkeyBox = null!;
    private Label _hotkeyHint = null!;
    private readonly HashSet<string> _usedHotkeys;

    public TaskDefinition? Result { get; private set; }

    public TaskEditorForm(TaskDefinition? existing, IEnumerable<string>? usedHotkeys = null)
    {
        _source = existing?.Clone() ?? new TaskDefinition();
        _isNew = existing == null;
        _usedHotkeys = BuildUsedHotkeys(usedHotkeys);

        Text = Loc.T(_isNew ? "添加任务" : "编辑任务");
        Icon = AppIcons.Large;
        Font = Theme.Body;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimizeBox = false;
        MaximizeBox = false;
        ClientSize = new Size(680, 680);
        MinimumSize = new Size(580, 540);

        BuildUi();
        LoadValues();
        UpdateScheduleVisibility();
        UpdateEncodingEnabled();
        UpdateMultiInstanceEnabled();
        UpdateRetryEnabled();
        UpdateNotifyHint();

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

        AddContent(BuildBasicGroup());
        AddContent(BuildScheduleGroup());
        AddContent(BuildRunOptionsGroup());
        AddContent(BuildRetryGroup());
        AddContent(BuildMultiInstanceGroup());
        AddContent(BuildNotifyGroup());
        AddContent(BuildBeforeNotifyGroup());

        _errorLabel = new Label
        {
            AutoSize = true,
            Visible = false,
            ForeColor = Color.Red,
            Margin = new Padding(3, 6, 3, 0)
        };
        AddContent(_errorLabel);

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

    private Control BuildBasicGroup()
    {
        _nameBox = CreateTextBox();
        _fileBox = CreateTextBox();
        _argsBox = CreateTextBox();
        _dirBox = CreateTextBox();

        var table = CreateTable();
        AddRow(table, Loc.T("任务名称"), _nameBox);
        AddRow(table, Loc.T("命令 / 可执行文件"),
            CreateBrowseRow(_fileBox, Loc.T("浏览…"), BrowseFile));
        AddRow(table, Loc.T("命令参数"), _argsBox);
        AddRow(table, Loc.T("工作目录"),
            CreateBrowseRow(_dirBox, Loc.T("选择…"), BrowseDirectory));

        var group = CreateGroup(Loc.T("基本"));
        group.Controls.Add(table);
        return group;
    }

    private Control BuildScheduleGroup()
    {
        _scheduleCombo = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        _scheduleCombo.Items.AddRange(new object[]
        {
            Loc.T("手动运行"), Loc.T("固定间隔"), Loc.T("每天定时")
        });
        _scheduleCombo.SelectedIndexChanged += (_, _) => UpdateScheduleVisibility();

        _intervalValue = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 100000,
            Value = 5,
            Width = 110,
            Margin = new Padding(0, 0, 6, 0)
        };

        _unitCombo = new ComboBox
        {
            Width = 90,
            DropDownStyle = ComboBoxStyle.DropDownList,
            Margin = new Padding(0, 0, 6, 0)
        };
        _unitCombo.Items.AddRange(new object[]
        {
            Loc.T("秒"), Loc.T("分钟"), Loc.T("小时")
        });
        _unitCombo.SelectedIndex = 1;

        var intervalRow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty
        };
        intervalRow.Controls.Add(_intervalValue);
        intervalRow.Controls.Add(_unitCombo);
        intervalRow.Controls.Add(new Label
        {
            Text = Loc.T("执行一次"),
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 6, 0, 0)
        });

        _intervalGroup = CreateInlineGroup(Loc.T("执行间隔"), intervalRow);

        _dailyPicker = new DateTimePicker
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "HH:mm",
            ShowUpDown = true,
            Width = 110,
            Margin = new Padding(0, 0, 6, 0)
        };

        var dailyRow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty
        };
        dailyRow.Controls.Add(_dailyPicker);
        dailyRow.Controls.Add(new Label
        {
            Text = Loc.T("每天在此时执行"),
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 6, 0, 0)
        });

        _dailyGroup = CreateInlineGroup(Loc.T("执行时间"), dailyRow);

        _startupCheck = new CheckBox
        {
            Text = Loc.T("iCmd 启动时立即运行一次"),
            AutoSize = true,
            Margin = new Padding(3, 4, 3, 4)
        };

        _hotkeyBox = new TextBox
        {
            Width = 180,
            ReadOnly = true,
            ShortcutsEnabled = false,
            TextAlign = HorizontalAlignment.Center,
            Margin = new Padding(0, 0, 6, 0)
        };
        _hotkeyBox.KeyDown += HotkeyBox_KeyDown;
        Ui.SetCueBanner(_hotkeyBox, Loc.T("未设置"));

        var clearHotkey = Ui.CreateButton(Loc.T("清除"));
        clearHotkey.Click += (_, _) =>
        {
            _hotkeyBox.Text = "";
            SetHotkeyHint(Loc.T("点击输入框后按下组合键，例如 Ctrl+Alt+1"));
        };

        _hotkeyHint = new Label
        {
            Text = Loc.T("点击输入框后按下组合键，例如 Ctrl+Alt+1"),
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Dock = DockStyle.Top,
            Margin = new Padding(0, 4, 0, 0)
        };

        var hotkeyRow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty
        };
        hotkeyRow.Controls.Add(_hotkeyBox);
        hotkeyRow.Controls.Add(clearHotkey);

        var hotkeyPanel = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty
        };
        hotkeyPanel.Controls.Add(hotkeyRow, 0, 0);
        hotkeyPanel.Controls.Add(_hotkeyHint, 0, 1);

        var table = CreateTable();
        AddRow(table, Loc.T("计划方式"), _scheduleCombo);
        AddWide(table, _intervalGroup);
        AddWide(table, _dailyGroup);
        AddWide(table, _startupCheck);
        AddRow(table, Loc.T("全局快捷键（可选）"), hotkeyPanel);

        var group = CreateGroup(Loc.T("执行计划"));
        group.Controls.Add(table);
        return group;
    }

    private Control BuildRunOptionsGroup()
    {
        _headlessRadio = new RadioButton
        {
            Text = Loc.T("无头（隐藏窗口）"),
            AutoSize = true,
            Checked = true,
            Margin = new Padding(3, 4, 18, 4)
        };
        _headedRadio = new RadioButton
        {
            Text = Loc.T("有头（显示程序窗口）"),
            AutoSize = true,
            Margin = new Padding(3, 4, 3, 4)
        };
        _headlessRadio.CheckedChanged += (_, _) => UpdateRunMode();
        _headedRadio.CheckedChanged += (_, _) => UpdateRunMode();

        var modeRow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty
        };
        modeRow.Controls.Add(_headlessRadio);
        modeRow.Controls.Add(_headedRadio);

        _modeHint = new Label
        {
            Text = Loc.T("无头：不显示窗口，可把输出写入日志；有头：显示程序窗口，不捕获输出。"),
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(3, 2, 3, 4)
        };

        _enabledCheck = new CheckBox
        {
            Text = Loc.T("启用任务"),
            AutoSize = true,
            Margin = new Padding(3, 4, 24, 4)
        };
        _captureCheck = new CheckBox
        {
            Text = Loc.T("记录输出日志"),
            AutoSize = true,
            Margin = new Padding(3, 4, 3, 4)
        };
        _captureCheck.CheckedChanged += (_, _) => UpdateEncodingEnabled();

        var checksRow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty
        };
        checksRow.Controls.Add(_enabledCheck);
        checksRow.Controls.Add(_captureCheck);

        _encodingCombo = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        _encodingCombo.Items.AddRange(new object[]
        {
            new EncodingChoice("UTF-8", OutputEncodingKinds.Utf8),
            new EncodingChoice(Loc.T("GB18030 / GBK（中文控制台）"), OutputEncodingKinds.Gb18030),
            new EncodingChoice(Loc.T("系统 ANSI"), OutputEncodingKinds.System)
        });

        _timeoutValue = new NumericUpDown
        {
            Minimum = 0,
            Maximum = 10080,
            Value = 0,
            Width = 90,
            Margin = new Padding(0, 0, 6, 0)
        };

        var timeoutRow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty
        };
        timeoutRow.Controls.Add(_timeoutValue);
        timeoutRow.Controls.Add(new Label
        {
            Text = Loc.T("分钟（0 = 不限制）"),
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 6, 0, 0)
        });

        var table = CreateTable();
        AddRow(table, Loc.T("运行方式"), modeRow);
        AddWide(table, _modeHint);
        AddWide(table, checksRow);
        AddRow(table, Loc.T("日志编码"), _encodingCombo);
        AddRow(table, Loc.T("超时停止"), timeoutRow);

        var group = CreateGroup(Loc.T("运行选项"));
        group.Controls.Add(table);
        return group;
    }

    private Control BuildRetryGroup()
    {
        _retryCheck = new CheckBox
        {
            Text = Loc.T("失败后自动重试"),
            AutoSize = true,
            Margin = new Padding(3, 4, 24, 4)
        };
        _retryCheck.CheckedChanged += (_, _) => UpdateRetryEnabled();

        _retryIntervalValue = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 3600,
            Value = 5,
            Width = 90,
            Margin = new Padding(0, 4, 6, 4)
        };

        var retryRow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty
        };
        retryRow.Controls.Add(_retryCheck);
        retryRow.Controls.Add(new Label
        {
            Text = Loc.T("重试间隔"),
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 8, 6, 0)
        });
        retryRow.Controls.Add(_retryIntervalValue);
        retryRow.Controls.Add(new Label
        {
            Text = Loc.T("秒（1–3600）"),
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 8, 0, 0)
        });

        _retryHint = new Label
        {
            Text = Loc.T("进程异常退出、超时或启动失败后，按此间隔自动重试；手动停止会取消待执行的重试。"),
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(3, 2, 3, 4)
        };

        var table = CreateTable();
        AddWide(table, retryRow);
        AddWide(table, _retryHint);

        var group = CreateGroup(Loc.T("失败重试"));
        group.Controls.Add(table);
        return group;
    }

    private Control BuildMultiInstanceGroup()
    {
        _multiInstanceCheck = new CheckBox
        {
            Text = Loc.T("允许多实例同时运行"),
            AutoSize = true,
            Margin = new Padding(3, 4, 24, 4)
        };
        _multiInstanceCheck.CheckedChanged += (_, _) => UpdateMultiInstanceEnabled();

        _maxInstancesValue = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 99,
            Value = 3,
            Width = 80,
            Margin = new Padding(0, 4, 6, 4)
        };

        var multiRow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty
        };
        multiRow.Controls.Add(_multiInstanceCheck);
        multiRow.Controls.Add(new Label
        {
            Text = Loc.T("最大实例数"),
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 8, 6, 0)
        });
        multiRow.Controls.Add(_maxInstancesValue);
        multiRow.Controls.Add(new Label
        {
            Text = Loc.T("（1–99）"),
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 8, 0, 0)
        });

        _multiInstanceHint = new Label
        {
            Text = Loc.T("启用后，手动启动、快捷键或计划触发可同时运行多个进程，达到上限后不再启动。"),
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(3, 2, 3, 4)
        };

        var table = CreateTable();
        AddWide(table, multiRow);
        AddWide(table, _multiInstanceHint);

        var group = CreateGroup(Loc.T("多实例"));
        group.Controls.Add(table);
        return group;
    }

    private Control BuildNotifyGroup()
    {
        _notifyCheck = new CheckBox
        {
            Text = Loc.T("任务失败时通知"),
            AutoSize = true,
            Margin = new Padding(3, 4, 3, 4)
        };
        _notifyCheck.CheckedChanged += (_, _) => UpdateNotifyHint();

        _successNotifyCheck = new CheckBox
        {
            Text = Loc.T("任务成功时通知"),
            AutoSize = true,
            Margin = new Padding(3, 4, 3, 4)
        };

        _notifyHint = new Label
        {
            Text = Loc.T("失败通知受托盘全局开关控制；成功通知仅在退出码为 0 时弹出，可在设置中按级别屏蔽或限制时间段。"),
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(3, 2, 3, 4)
        };

        var table = CreateTable();
        AddWide(table, _notifyCheck);
        AddWide(table, _successNotifyCheck);
        AddWide(table, _notifyHint);

        var group = CreateGroup(Loc.T("通知"));
        group.Controls.Add(table);
        return group;
    }

    private Control BuildBeforeNotifyGroup()
    {
        _beforeNotifyCheck = new CheckBox
        {
            Text = Loc.T("任务执行前发送通知"),
            AutoSize = true,
            Margin = new Padding(3, 4, 3, 4)
        };
        _beforeNotifyCheck.CheckedChanged += (_, _) => UpdateBeforeNotifyEnabled();

        _beforeNotifyLevel = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        _beforeNotifyLevel.Items.AddRange(new object[]
        {
            NotificationLevels.DisplayName(NotificationLevel.Minor),
            NotificationLevels.DisplayName(NotificationLevel.Normal),
            NotificationLevels.DisplayName(NotificationLevel.Urgent)
        });
        _beforeNotifyLevel.SelectedIndex = 1;

        _beforeNotifyMessage = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            Height = 60,
            MinimumSize = new Size(0, 60),
            ScrollBars = ScrollBars.Vertical,
            Margin = new Padding(3, 4, 3, 4)
        };

        _beforeNotifyHint = new Label
        {
            Text = Loc.T("在进程启动前发送系统通知，通知标题包含任务名称；内容留空时使用默认文案。通知级别同样受设置中的级别与时间段规则控制。"),
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(3, 2, 3, 4)
        };

        var table = CreateTable();
        AddWide(table, _beforeNotifyCheck);
        AddRow(table, Loc.T("通知级别"), _beforeNotifyLevel);
        AddRow(table, Loc.T("通知内容"), _beforeNotifyMessage);
        AddWide(table, _beforeNotifyHint);

        var group = CreateGroup(Loc.T("执行前通知"));
        group.Controls.Add(table);
        return group;
    }

    private Control BuildFooter()
    {
        // 单独一排放到最右侧；从右到左布局，先加入“取消”使其位于最右，视觉顺序为“保存、取消”。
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

        _saveButton = Ui.CreateDialogButton(Loc.T("保存"), this);
        _saveButton.Margin = new Padding(0, 0, 10, 0);
        _saveButton.Click += (_, _) => SaveTask();

        footer.Controls.Add(cancel);
        footer.Controls.Add(_saveButton);

        AcceptButton = _saveButton;
        CancelButton = cancel;
        return footer;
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

    private static TableLayoutPanel CreateInlineGroup(string label, Control control)
    {
        var group = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        group.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        group.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        group.Controls.Add(new Label
        {
            Text = label,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(3, 6, 10, 6)
        }, 0, 0);
        group.Controls.Add(control, 1, 0);
        return group;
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

    private static Control CreateBrowseRow(TextBox textBox, string buttonText, EventHandler onClick)
    {
        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            Margin = Padding.Empty
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        textBox.Dock = DockStyle.Fill;
        textBox.Margin = new Padding(0, 0, 6, 0);
        row.Controls.Add(textBox, 0, 0);

        var button = Ui.CreateButton(buttonText);
        button.Click += onClick;
        row.Controls.Add(button, 1, 0);
        return row;
    }

    private static TextBox CreateTextBox()
    {
        return new TextBox
        {
            Dock = DockStyle.Fill,
            Margin = Padding.Empty
        };
    }

    private void LoadValues()
    {
        _nameBox.Text = _source.Name;
        _fileBox.Text = _source.FileName;
        _argsBox.Text = _source.Arguments;
        _dirBox.Text = _source.WorkingDirectory;

        _enabledCheck.Checked = _source.Enabled;
        _startupCheck.Checked = _source.RunOnStartup;
        _headlessRadio.Checked = _source.Headless;
        _headedRadio.Checked = !_source.Headless;
        _captureCheck.Checked = _source.CaptureOutput;
        _multiInstanceCheck.Checked = _source.AllowMultipleInstances;
        _maxInstancesValue.Value = Math.Clamp(
            _source.MaxInstances < 1 ? 3 : _source.MaxInstances,
            _maxInstancesValue.Minimum,
            _maxInstancesValue.Maximum);

        _retryCheck.Checked = _source.RetryOnFailure;
        _retryIntervalValue.Value = Math.Clamp(
            _source.RetryIntervalSeconds < 1 ? 5 : _source.RetryIntervalSeconds,
            _retryIntervalValue.Minimum,
            _retryIntervalValue.Maximum);
        _notifyCheck.Checked = _source.NotifyOnFailure;
        _successNotifyCheck.Checked = _source.NotifyOnSuccess;

        _hotkeyBox.Text = string.IsNullOrWhiteSpace(_source.Hotkey)
            ? ""
            : Hotkeys.Normalize(_source.Hotkey);
        if (_hotkeyBox.Text.Length > 0)
            SetHotkeyHint(Loc.T("按 Backspace 或点击“清除”可移除"));

        _scheduleCombo.SelectedIndex = (int)_source.Schedule;

        var seconds = Math.Max(1, _source.IntervalSeconds);
        var unit = 0;
        decimal display = seconds;
        if (seconds >= 3600 && seconds % 3600 == 0)
        {
            unit = 2;
            display = seconds / 3600m;
        }
        else if (seconds >= 60 && seconds % 60 == 0)
        {
            unit = 1;
            display = seconds / 60m;
        }

        if (display > _intervalValue.Maximum)
        {
            unit = 0;
            display = Math.Min(seconds, _intervalValue.Maximum);
        }

        _unitCombo.SelectedIndex = unit;
        _intervalValue.Value = Math.Clamp(display, _intervalValue.Minimum, _intervalValue.Maximum);

        var daily = TaskDefinition.TryParseDailyTime(_source.DailyTime, out var time)
            ? time
            : new TimeSpan(9, 0, 0);
        _dailyPicker.Value = DateTime.Today.Add(daily);

        _timeoutValue.Value = Math.Clamp(
            (decimal)Math.Ceiling(_source.TimeoutSeconds / 60.0),
            _timeoutValue.Minimum,
            _timeoutValue.Maximum);

        var encodingIndex = 0;
        for (var i = 0; i < _encodingCombo.Items.Count; i++)
        {
            if (_encodingCombo.Items[i] is EncodingChoice choice &&
                string.Equals(choice.Value, _source.OutputEncoding, StringComparison.OrdinalIgnoreCase))
            {
                encodingIndex = i;
                break;
            }
        }

        _encodingCombo.SelectedIndex = encodingIndex;

        _beforeNotifyCheck.Checked = _source.NotifyBeforeRun;
        _beforeNotifyLevel.SelectedIndex = Math.Clamp((int)_source.BeforeRunNotifyLevel, 0, 2);
        _beforeNotifyMessage.Text = _source.BeforeRunNotifyMessage;
        UpdateBeforeNotifyEnabled();

        UpdateRunMode();
    }

    private void UpdateBeforeNotifyEnabled()
    {
        if (_beforeNotifyLevel == null || _beforeNotifyMessage == null) return;

        var enabled = _beforeNotifyCheck.Checked;
        _beforeNotifyLevel.Enabled = enabled;
        _beforeNotifyMessage.Enabled = enabled;
    }

    private void UpdateScheduleVisibility()
    {
        var schedule = (ScheduleKind)Math.Max(0, _scheduleCombo.SelectedIndex);
        _intervalGroup.Visible = schedule == ScheduleKind.Interval;
        _dailyGroup.Visible = schedule == ScheduleKind.Daily;
    }

    private void UpdateRunMode()
    {
        if (_headlessRadio == null || _captureCheck == null) return;

        var headless = _headlessRadio.Checked;
        _captureCheck.Enabled = headless;
        if (!headless && _captureCheck.Checked)
            _captureCheck.Checked = false;

        UpdateEncodingEnabled();
    }

    private void UpdateEncodingEnabled()
    {
        if (_encodingCombo == null) return;
        _encodingCombo.Enabled = _headlessRadio.Checked && _captureCheck.Checked;
    }

    private void UpdateMultiInstanceEnabled()
    {
        if (_maxInstancesValue == null) return;

        _maxInstancesValue.Enabled = _multiInstanceCheck.Checked;
        if (_multiInstanceHint != null)
        {
            _multiInstanceHint.ForeColor = _multiInstanceCheck.Checked
                ? SystemColors.ControlText
                : SystemColors.GrayText;
        }
    }

    private void UpdateRetryEnabled()
    {
        if (_retryIntervalValue == null) return;

        _retryIntervalValue.Enabled = _retryCheck.Checked;
        if (_retryHint != null)
        {
            _retryHint.ForeColor = _retryCheck.Checked
                ? SystemColors.ControlText
                : SystemColors.GrayText;
        }
    }

    private void UpdateNotifyHint()
    {
        if (_notifyHint == null) return;

        _notifyHint.ForeColor = _notifyCheck.Checked
            ? SystemColors.GrayText
            : SystemColors.ControlText;
    }

    private void HotkeyBox_KeyDown(object? sender, KeyEventArgs e)
    {
        e.Handled = true;
        e.SuppressKeyPress = true;

        if (e.KeyCode is Keys.Back or Keys.Delete)
        {
            _hotkeyBox.Text = "";
            SetHotkeyHint(Loc.T("点击输入框后按下组合键，例如 Ctrl+Alt+1"));
            return;
        }

        if (e.KeyCode == Keys.Escape) return;

        if (!Hotkeys.TryCapture(e.KeyData, out var hotkey, out var error))
        {
            SetHotkeyHint(error, error: true);
            return;
        }

        _hotkeyBox.Text = hotkey;
        if (_usedHotkeys.Contains(hotkey))
            SetHotkeyHint(Loc.F("快捷键 {0} 已被其他任务使用", hotkey), error: true);
        else
            SetHotkeyHint(Loc.T("按 Backspace 或点击“清除”可移除"));
    }

    private void SetHotkeyHint(string text, bool error = false)
    {
        _hotkeyHint.Text = text;
        _hotkeyHint.ForeColor = error ? Color.Red : SystemColors.GrayText;
    }

    private static HashSet<string> BuildUsedHotkeys(IEnumerable<string>? values)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (values == null) return set;

        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value)) continue;
            set.Add(Hotkeys.Normalize(value));
        }

        return set;
    }

    private void BrowseFile(object? sender, EventArgs e)
    {
        using var dialog = new OpenFileDialog
        {
            Title = Loc.T("选择要执行的程序或脚本"),
            Filter = Loc.T("程序与脚本|*.exe;*.cmd;*.bat;*.ps1;*.com|所有文件|*.*"),
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        var path = dialog.FileName;
        var extension = Path.GetExtension(path).ToLowerInvariant();

        if (extension == ".ps1")
        {
            _fileBox.Text = "powershell.exe";
            _argsBox.Text = $"-NoProfile -ExecutionPolicy Bypass -File \"{path}\"";
        }
        else if (extension is ".bat" or ".cmd")
        {
            _fileBox.Text = "cmd.exe";
            _argsBox.Text = $"/c \"{path}\"";
        }
        else
        {
            _fileBox.Text = path;
        }

        if (string.IsNullOrWhiteSpace(_nameBox.Text))
            _nameBox.Text = Path.GetFileNameWithoutExtension(path);

        if (string.IsNullOrWhiteSpace(_dirBox.Text))
            _dirBox.Text = Path.GetDirectoryName(path) ?? "";
    }

    private void BrowseDirectory(object? sender, EventArgs e)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = Loc.T("选择任务的工作目录"),
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true
        };

        if (dialog.ShowDialog(this) == DialogResult.OK)
            _dirBox.Text = dialog.SelectedPath;
    }

    private void SaveTask()
    {
        var fileName = _fileBox.Text.Trim();
        if (fileName.Length == 0)
        {
            ShowError(Loc.T("请填写要执行的命令或可执行文件。"));
            _fileBox.Focus();
            return;
        }

        var directory = _dirBox.Text.Trim();
        if (directory.Length > 0 && !Directory.Exists(directory))
        {
            var answer = MessageBox.Show(
                this,
                Loc.T("工作目录不存在，仍要保存吗？"),
                "iCmd",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;
        }

        var name = _nameBox.Text.Trim();
        if (name.Length == 0)
        {
            try
            {
                name = Path.GetFileNameWithoutExtension(fileName.Trim('"'));
            }
            catch
            {
                name = "";
            }

            if (string.IsNullOrWhiteSpace(name)) name = Loc.T("未命名任务");
        }

        var schedule = (ScheduleKind)Math.Max(0, _scheduleCombo.SelectedIndex);
        var factor = _unitCombo.SelectedIndex switch
        {
            1 => 60L,
            2 => 3600L,
            _ => 1L
        };
        var intervalSeconds = (int)Math.Clamp((long)_intervalValue.Value * factor, 1L, int.MaxValue);

        var hotkey = _hotkeyBox.Text.Trim();
        if (hotkey.Length > 0)
        {
            if (!Hotkeys.TryParse(hotkey, out var hotkeyModifiers, out var hotkeyKey, out var hotkeyError))
            {
                ShowError(hotkeyError);
                return;
            }

            hotkey = Hotkeys.Format(hotkeyModifiers, hotkeyKey);
            if (_usedHotkeys.Contains(hotkey))
            {
                ShowError(Loc.F("快捷键 {0} 已被其他任务使用，请更换。", hotkey));
                return;
            }
        }

        var result = _source.Clone();
        result.Name = name;
        result.FileName = fileName;
        result.Arguments = _argsBox.Text.Trim();
        result.WorkingDirectory = directory;
        result.Enabled = _enabledCheck.Checked;
        result.RunOnStartup = _startupCheck.Checked;
        result.NotifyOnFailure = _notifyCheck.Checked;
        result.NotifyOnSuccess = _successNotifyCheck.Checked;
        result.NotifyBeforeRun = _beforeNotifyCheck.Checked;
        result.BeforeRunNotifyLevel = (NotificationLevel)Math.Clamp(
            _beforeNotifyLevel.SelectedIndex, 0, 2);
        result.BeforeRunNotifyMessage = _beforeNotifyMessage.Text.Trim();
        result.Headless = _headlessRadio.Checked;
        result.RetryOnFailure = _retryCheck.Checked;
        result.RetryIntervalSeconds = (int)_retryIntervalValue.Value;
        result.AllowMultipleInstances = _multiInstanceCheck.Checked;
        result.MaxInstances = (int)_maxInstancesValue.Value;
        result.Hotkey = hotkey;
        result.Schedule = schedule;
        result.IntervalSeconds = intervalSeconds;
        result.DailyTime = _dailyPicker.Value.ToString("HH:mm");
        result.CaptureOutput = _headlessRadio.Checked && _captureCheck.Checked;
        result.OutputEncoding = (_encodingCombo.SelectedItem as EncodingChoice)?.Value
                                ?? OutputEncodingKinds.Utf8;
        result.TimeoutSeconds = (int)_timeoutValue.Value * 60;

        Result = result;
        DialogResult = DialogResult.OK;
        Close();
    }

    private void ShowError(string message)
    {
        _errorLabel.Text = message;
        _errorLabel.Visible = true;
        if (_errorLabel.Parent?.Parent is ScrollableControl scroll)
            scroll.ScrollControlIntoView(_errorLabel);
    }

    private sealed class EncodingChoice
    {
        public EncodingChoice(string label, string value)
        {
            Label = label;
            Value = value;
        }

        public string Label { get; }
        public string Value { get; }

        public override string ToString() => Label;
    }
}
