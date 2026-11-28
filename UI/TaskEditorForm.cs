using System.Drawing;
using System.Windows.Forms;
using iCmd.Core;

namespace iCmd.UI;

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
    private Label _notifyHint = null!;
    private TableLayoutPanel _intervalGroup = null!;
    private TableLayoutPanel _dailyGroup = null!;
    private Label _errorLabel = null!;
    private ModernButton _saveButton = null!;
    private int _contentRow;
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

        Text = _isNew ? "添加任务" : "编辑任务";
        Icon = AppIcons.Large;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimizeBox = false;
        MaximizeBox = false;
        ClientSize = new Size(640, 660);
        MinimumSize = new Size(560, 540);
        BackColor = Theme.Background;
        Font = Theme.Body;
        Padding = new Padding(20, 16, 20, 14);
        DoubleBuffered = true;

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
            RowCount = 3,
            BackColor = Theme.Background,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));

        root.Controls.Add(BuildHeader(), 0, 0);
        root.Controls.Add(BuildContent(), 0, 1);
        root.Controls.Add(BuildFooter(), 0, 2);
        Controls.Add(root);
    }

    private Control BuildHeader()
    {
        var header = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            BackColor = Theme.Background,
            Margin = Padding.Empty
        };

        header.Controls.Add(new Label
        {
            Text = _isNew ? "添加任务" : "编辑任务",
            AutoSize = true,
            Font = Theme.DialogTitle,
            ForeColor = Theme.Text,
            Margin = Padding.Empty
        });
        header.Controls.Add(new Label
        {
            Text = "配置命令、执行计划、失败重试、多实例和通知",
            AutoSize = true,
            Font = Theme.Small,
            ForeColor = Theme.Muted,
            Margin = new Padding(1, 4, 0, 0)
        });

        return header;
    }

    private Control BuildContent()
    {
        var card = new CardPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            Padding = new Padding(18, 12, 18, 12),
            Margin = new Padding(0, 2, 0, 6),
            BackColor = Theme.Surface
        };

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 0,
            BackColor = Theme.Surface,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _contentRow = 0;

        _nameBox = CreateTextBox();
        _fileBox = CreateTextBox();
        _argsBox = CreateTextBox();
        _dirBox = CreateTextBox();

        AddField(content, "任务名称", _nameBox);

        var commandRow = CreateBrowseRow(_fileBox, "浏览…", BrowseFile);
        AddField(content, "命令 / 可执行文件", commandRow);

        AddField(content, "命令参数", _argsBox);

        var directoryRow = CreateBrowseRow(_dirBox, "选择…", BrowseDirectory);
        AddField(content, "工作目录", directoryRow);

        AddContent(content, new Panel
        {
            Height = 1,
            Dock = DockStyle.Fill,
            BackColor = Theme.Border,
            Margin = new Padding(0, 12, 0, 10)
        });

        AddContent(content, new Label
        {
            Text = "执行计划",
            AutoSize = true,
            Font = Theme.Section,
            ForeColor = Theme.Text,
            Margin = new Padding(0, 0, 0, 2)
        });

        _scheduleCombo = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Standard,
            Font = Theme.BodyLarge,
            Margin = new Padding(0, 0, 0, 2)
        };
        _scheduleCombo.Items.AddRange(new object[] { "手动运行", "固定间隔", "每天定时" });
        _scheduleCombo.SelectedIndexChanged += (_, _) => UpdateScheduleVisibility();
        AddField(content, "计划方式", _scheduleCombo);

        _intervalValue = new NumericUpDown
        {
            Width = 110,
            Minimum = 1,
            Maximum = 100000,
            Value = 5,
            Font = Theme.BodyLarge,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 0, 8, 0)
        };

        _unitCombo = new ComboBox
        {
            Width = 90,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Standard,
            Font = Theme.Body,
            Margin = new Padding(0, 1, 8, 0)
        };
        _unitCombo.Items.AddRange(new object[] { "秒", "分钟", "小时" });
        _unitCombo.SelectedIndex = 1;

        var intervalPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 3,
            RowCount = 1,
            BackColor = Theme.Surface,
            Margin = Padding.Empty
        };
        intervalPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        intervalPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        intervalPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        intervalPanel.Controls.Add(_intervalValue, 0, 0);
        intervalPanel.Controls.Add(_unitCombo, 1, 0);
        intervalPanel.Controls.Add(new Label
        {
            Text = "执行一次",
            AutoSize = true,
            Font = Theme.Small,
            ForeColor = Theme.Muted,
            Margin = new Padding(0, 8, 0, 0)
        }, 2, 0);
        _intervalGroup = CreateFieldGroup("执行间隔", intervalPanel);
        AddContent(content, _intervalGroup);

        _dailyPicker = new DateTimePicker
        {
            Width = 110,
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "HH:mm",
            ShowUpDown = true,
            Font = Theme.BodyLarge,
            Margin = new Padding(0, 0, 8, 0)
        };

        var dailyPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Theme.Surface,
            Margin = Padding.Empty
        };
        dailyPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        dailyPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        dailyPanel.Controls.Add(_dailyPicker, 0, 0);
        dailyPanel.Controls.Add(new Label
        {
            Text = "每天在此时执行",
            AutoSize = true,
            Font = Theme.Small,
            ForeColor = Theme.Muted,
            Margin = new Padding(0, 8, 0, 0)
        }, 1, 0);
        _dailyGroup = CreateFieldGroup("执行时间", dailyPanel);
        AddContent(content, _dailyGroup);

        _retryCheck = new CheckBox
        {
            Text = "失败后自动重试",
            AutoSize = true,
            Font = Theme.Body,
            ForeColor = Theme.Text,
            Margin = new Padding(0, 4, 24, 4)
        };
        _retryCheck.CheckedChanged += (_, _) => UpdateRetryEnabled();

        _retryIntervalValue = new NumericUpDown
        {
            Width = 90,
            Minimum = 1,
            Maximum = 3600,
            Value = 5,
            Font = Theme.BodyLarge,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 4, 8, 0)
        };

        var retryRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            BackColor = Theme.Surface,
            Margin = Padding.Empty
        };
        retryRow.Controls.Add(_retryCheck);
        retryRow.Controls.Add(new Label
        {
            Text = "重试间隔",
            AutoSize = true,
            Font = Theme.SmallBold,
            ForeColor = Theme.Muted,
            Margin = new Padding(0, 9, 8, 0)
        });
        retryRow.Controls.Add(_retryIntervalValue);
        retryRow.Controls.Add(new Label
        {
            Text = "秒（1–3600）",
            AutoSize = true,
            Font = Theme.Small,
            ForeColor = Theme.Muted,
            Margin = new Padding(0, 9, 0, 0)
        });

        _retryHint = new Label
        {
            Text = "进程异常退出、超时或启动失败后，按此间隔自动重试；手动停止会取消待执行的重试。",
            AutoSize = true,
            Font = Theme.Small,
            ForeColor = Theme.Muted,
            Margin = new Padding(0, 2, 0, 0)
        };

        var retryPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Theme.Surface,
            Margin = Padding.Empty
        };
        retryPanel.Controls.Add(retryRow, 0, 0);
        retryPanel.Controls.Add(_retryHint, 0, 1);
        AddContent(content, CreateFieldGroup("失败重试", retryPanel));

        _startupCheck = new CheckBox
        {
            Text = "iCmd 启动时立即运行一次",
            AutoSize = true,
            Font = Theme.Body,
            ForeColor = Theme.Text,
            Margin = new Padding(0, 6, 0, 4)
        };
        AddContent(content, _startupCheck);

        _hotkeyBox = new TextBox
        {
            Width = 210,
            ReadOnly = true,
            ShortcutsEnabled = false,
            TextAlign = HorizontalAlignment.Center,
            Font = Theme.BodyLarge,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.Surface,
            ForeColor = Theme.Text,
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 4, 8, 0)
        };
        _hotkeyBox.KeyDown += HotkeyBox_KeyDown;
        Ui.SetCueBanner(_hotkeyBox, "未设置");

        var clearHotkey = new ModernButton
        {
            Text = "清除",
            Width = 64,
            Height = 30,
            Margin = new Padding(0, 5, 12, 0)
        };
        clearHotkey.Click += (_, _) =>
        {
            _hotkeyBox.Text = "";
            SetHotkeyHint("点击输入框后按下组合键，例如 Ctrl+Alt+1", Theme.Muted);
        };

        _hotkeyHint = new Label
        {
            Text = "点击输入框后按下组合键，例如 Ctrl+Alt+1",
            AutoSize = true,
            Font = Theme.Small,
            ForeColor = Theme.Muted,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 10, 0, 0)
        };

        var hotkeyPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 3,
            RowCount = 1,
            BackColor = Theme.Surface,
            Margin = Padding.Empty
        };
        hotkeyPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        hotkeyPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        hotkeyPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        hotkeyPanel.Controls.Add(_hotkeyBox, 0, 0);
        hotkeyPanel.Controls.Add(clearHotkey, 1, 0);
        hotkeyPanel.Controls.Add(_hotkeyHint, 2, 0);
        AddContent(content, CreateFieldGroup("全局快捷键（可选）", hotkeyPanel));

        AddContent(content, new Panel
        {
            Height = 1,
            Dock = DockStyle.Fill,
            BackColor = Theme.Border,
            Margin = new Padding(0, 12, 0, 10)
        });

        AddContent(content, new Label
        {
            Text = "运行选项",
            AutoSize = true,
            Font = Theme.Section,
            ForeColor = Theme.Text,
            Margin = new Padding(0, 0, 0, 2)
        });

        _headlessRadio = new RadioButton
        {
            Text = "无头（隐藏窗口）",
            AutoSize = true,
            Checked = true,
            Font = Theme.Body,
            ForeColor = Theme.Text,
            Margin = new Padding(0, 4, 20, 4)
        };
        _headedRadio = new RadioButton
        {
            Text = "有头（显示程序窗口）",
            AutoSize = true,
            Font = Theme.Body,
            ForeColor = Theme.Text,
            Margin = new Padding(0, 4, 0, 4)
        };
        _headlessRadio.CheckedChanged += (_, _) => UpdateRunMode();
        _headedRadio.CheckedChanged += (_, _) => UpdateRunMode();

        var modeFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            BackColor = Theme.Surface,
            Margin = Padding.Empty
        };
        modeFlow.Controls.Add(_headlessRadio);
        modeFlow.Controls.Add(_headedRadio);

        _modeHint = new Label
        {
            Text = "无头：不显示窗口，可把输出写入日志；有头：显示程序窗口，不捕获输出。",
            AutoSize = true,
            Font = Theme.Small,
            ForeColor = Theme.Muted,
            Margin = new Padding(0, 2, 0, 0)
        };

        var modePanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Theme.Surface,
            Margin = Padding.Empty
        };
        modePanel.Controls.Add(modeFlow, 0, 0);
        modePanel.Controls.Add(_modeHint, 0, 1);
        AddContent(content, CreateFieldGroup("运行方式", modePanel));

        var checks = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            FlowDirection = FlowDirection.LeftToRight,
            BackColor = Theme.Surface,
            Margin = new Padding(0, 0, 0, 4)
        };

        _enabledCheck = new CheckBox
        {
            Text = "启用任务",
            AutoSize = true,
            Font = Theme.Body,
            ForeColor = Theme.Text,
            Margin = new Padding(0, 4, 24, 4)
        };
        _captureCheck = new CheckBox
        {
            Text = "记录输出日志",
            AutoSize = true,
            Font = Theme.Body,
            ForeColor = Theme.Text,
            Margin = new Padding(0, 4, 0, 4)
        };
        _captureCheck.CheckedChanged += (_, _) => UpdateEncodingEnabled();
        checks.Controls.Add(_enabledCheck);
        checks.Controls.Add(_captureCheck);
        AddContent(content, checks);

        var multiRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            BackColor = Theme.Surface,
            Margin = Padding.Empty
        };

        _multiInstanceCheck = new CheckBox
        {
            Text = "允许多实例同时运行",
            AutoSize = true,
            Font = Theme.Body,
            ForeColor = Theme.Text,
            Margin = new Padding(0, 4, 24, 4)
        };
        _multiInstanceCheck.CheckedChanged += (_, _) => UpdateMultiInstanceEnabled();

        _maxInstancesValue = new NumericUpDown
        {
            Width = 80,
            Minimum = 1,
            Maximum = 99,
            Value = 3,
            Font = Theme.BodyLarge,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 4, 8, 0)
        };

        multiRow.Controls.Add(_multiInstanceCheck);
        multiRow.Controls.Add(new Label
        {
            Text = "最大实例数",
            AutoSize = true,
            Font = Theme.SmallBold,
            ForeColor = Theme.Muted,
            Margin = new Padding(0, 9, 8, 0)
        });
        multiRow.Controls.Add(_maxInstancesValue);
        multiRow.Controls.Add(new Label
        {
            Text = "（1–99）",
            AutoSize = true,
            Font = Theme.Small,
            ForeColor = Theme.Muted,
            Margin = new Padding(0, 9, 0, 0)
        });

        _multiInstanceHint = new Label
        {
            Text = "启用后，手动启动、快捷键或计划触发可同时运行多个进程，达到上限后不再启动。",
            AutoSize = true,
            Font = Theme.Small,
            ForeColor = Theme.Muted,
            Margin = new Padding(0, 2, 0, 0)
        };

        var multiPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Theme.Surface,
            Margin = Padding.Empty
        };
        multiPanel.Controls.Add(multiRow, 0, 0);
        multiPanel.Controls.Add(_multiInstanceHint, 0, 1);
        AddContent(content, CreateFieldGroup("多实例", multiPanel));

        _notifyCheck = new CheckBox
        {
            Text = "任务失败时通知",
            AutoSize = true,
            Font = Theme.Body,
            ForeColor = Theme.Text,
            Margin = new Padding(0, 4, 0, 4)
        };
        _notifyCheck.CheckedChanged += (_, _) => UpdateNotifyHint();

        _notifyHint = new Label
        {
            Text = "关闭后仅此任务不弹出失败通知；托盘全局开关关闭时所有任务都不通知。",
            AutoSize = true,
            Font = Theme.Small,
            ForeColor = Theme.Muted,
            Margin = new Padding(0, 2, 0, 0)
        };

        var notifyPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Theme.Surface,
            Margin = Padding.Empty
        };
        notifyPanel.Controls.Add(_notifyCheck, 0, 0);
        notifyPanel.Controls.Add(_notifyHint, 0, 1);
        AddContent(content, CreateFieldGroup("通知", notifyPanel));

        var optionsRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 7,
            RowCount = 1,
            BackColor = Theme.Surface,
            Margin = new Padding(0, 2, 0, 0)
        };
        optionsRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        optionsRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        optionsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        optionsRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        optionsRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        optionsRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        optionsRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        optionsRow.Controls.Add(new Label
        {
            Text = "日志编码",
            AutoSize = true,
            Font = Theme.SmallBold,
            ForeColor = Theme.Muted,
            Margin = new Padding(0, 8, 8, 0)
        }, 0, 0);

        _encodingCombo = new ComboBox
        {
            Width = 170,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Standard,
            Font = Theme.Body,
            Margin = new Padding(0, 4, 0, 0)
        };
        _encodingCombo.Items.AddRange(new object[]
        {
            new EncodingChoice("UTF-8", OutputEncodingKinds.Utf8),
            new EncodingChoice("GB18030 / GBK（中文控制台）", OutputEncodingKinds.Gb18030),
            new EncodingChoice("系统 ANSI", OutputEncodingKinds.System)
        });
        optionsRow.Controls.Add(_encodingCombo, 1, 0);

        optionsRow.Controls.Add(new Label
        {
            Text = "超时停止",
            AutoSize = true,
            Font = Theme.SmallBold,
            ForeColor = Theme.Muted,
            Margin = new Padding(0, 8, 8, 0)
        }, 3, 0);

        _timeoutValue = new NumericUpDown
        {
            Width = 80,
            Minimum = 0,
            Maximum = 10080,
            Value = 0,
            Font = Theme.BodyLarge,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 4, 6, 0)
        };
        optionsRow.Controls.Add(_timeoutValue, 4, 0);

        optionsRow.Controls.Add(new Label
        {
            Text = "分钟（0 = 不限制）",
            AutoSize = true,
            Font = Theme.Small,
            ForeColor = Theme.Muted,
            Margin = new Padding(0, 8, 0, 0)
        }, 5, 0);

        AddContent(content, optionsRow);

        _errorLabel = new Label
        {
            AutoSize = true,
            Visible = false,
            Font = Theme.Small,
            ForeColor = Theme.Danger,
            Margin = new Padding(0, 8, 0, 0)
        };
        AddContent(content, _errorLabel);

        card.Controls.Add(content);
        return card;
    }

    private Control BuildFooter()
    {
        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Theme.Background,
            Margin = Padding.Empty,
            Padding = new Padding(0, 8, 0, 0)
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var buttons = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Anchor = AnchorStyles.Right,
            BackColor = Theme.Background,
            Margin = Padding.Empty
        };

        var cancel = new ModernButton
        {
            Text = "取消",
            Width = 84,
            Height = 36,
            Margin = new Padding(0, 0, 8, 0)
        };
        cancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        _saveButton = new ModernButton
        {
            Text = "保存",
            Primary = true,
            Width = 96,
            Height = 36,
            Margin = Padding.Empty
        };
        _saveButton.Click += (_, _) => SaveTask();

        buttons.Controls.Add(cancel);
        buttons.Controls.Add(_saveButton);
        footer.Controls.Add(buttons, 1, 0);

        AcceptButton = _saveButton;
        CancelButton = cancel;
        return footer;
    }

    private static TextBox CreateTextBox()
    {
        return new TextBox
        {
            Dock = DockStyle.Fill,
            Font = Theme.BodyLarge,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.Surface,
            ForeColor = Theme.Text,
            Margin = new Padding(0, 0, 0, 2)
        };
    }

    private Control CreateBrowseRow(TextBox textBox, string buttonText, EventHandler onClick)
    {
        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Theme.Surface,
            Margin = Padding.Empty
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.Controls.Add(textBox, 0, 0);

        var button = new ModernButton
        {
            Text = buttonText,
            Width = 76,
            Height = 30,
            Margin = new Padding(8, 1, 0, 0)
        };
        button.Click += onClick;
        row.Controls.Add(button, 1, 0);

        return row;
    }

    private void AddField(TableLayoutPanel table, string label, Control control)
    {
        AddContent(table, CreateFieldGroup(label, control));
    }

    private void AddContent(TableLayoutPanel table, Control control)
    {
        table.RowCount = _contentRow + 1;
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.Controls.Add(control, 0, _contentRow);
        _contentRow++;
    }

    private TableLayoutPanel CreateFieldGroup(string label, Control control)
    {
        var group = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Theme.Surface,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        group.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        group.Controls.Add(new Label
        {
            Text = label,
            AutoSize = true,
            Font = Theme.SmallBold,
            ForeColor = Theme.Muted,
            Margin = new Padding(0, 7, 0, 3)
        }, 0, 0);

        control.Dock = DockStyle.Fill;
        control.Margin = new Padding(0, 0, 0, 2);
        group.Controls.Add(control, 0, 1);
        return group;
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

        _hotkeyBox.Text = string.IsNullOrWhiteSpace(_source.Hotkey)
            ? ""
            : Hotkeys.Normalize(_source.Hotkey);
        if (_hotkeyBox.Text.Length > 0)
            SetHotkeyHint("按 Backspace 或点击“清除”可移除", Theme.Muted);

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

        UpdateRunMode();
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
                ? Theme.Success
                : Theme.Muted;
        }
    }

    private void UpdateRetryEnabled()
    {
        if (_retryIntervalValue == null) return;

        _retryIntervalValue.Enabled = _retryCheck.Checked;
        if (_retryHint != null)
        {
            _retryHint.ForeColor = _retryCheck.Checked ? Theme.Success : Theme.Muted;
        }
    }

    private void UpdateNotifyHint()
    {
        if (_notifyHint == null) return;

        _notifyHint.ForeColor = _notifyCheck.Checked ? Theme.Muted : Theme.Warning;
    }

    private void HotkeyBox_KeyDown(object? sender, KeyEventArgs e)
    {
        e.Handled = true;
        e.SuppressKeyPress = true;

        if (e.KeyCode is Keys.Back or Keys.Delete)
        {
            _hotkeyBox.Text = "";
            SetHotkeyHint("点击输入框后按下组合键，例如 Ctrl+Alt+1", Theme.Muted);
            return;
        }

        if (e.KeyCode == Keys.Escape) return;

        if (!Hotkeys.TryCapture(e.KeyData, out var hotkey, out var error))
        {
            SetHotkeyHint(error, Theme.Danger);
            return;
        }

        _hotkeyBox.Text = hotkey;
        if (_usedHotkeys.Contains(hotkey))
            SetHotkeyHint($"快捷键 {hotkey} 已被其他任务使用", Theme.Danger);
        else
            SetHotkeyHint("按 Backspace 或点击“清除”可移除", Theme.Success);
    }

    private void SetHotkeyHint(string text, Color color)
    {
        _hotkeyHint.Text = text;
        _hotkeyHint.ForeColor = color;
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
            Title = "选择要执行的程序或脚本",
            Filter = "程序与脚本|*.exe;*.cmd;*.bat;*.ps1;*.com|所有文件|*.*",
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
            Description = "选择任务的工作目录",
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
            ShowError("请填写要执行的命令或可执行文件。");
            _fileBox.Focus();
            return;
        }

        var directory = _dirBox.Text.Trim();
        if (directory.Length > 0 && !Directory.Exists(directory))
        {
            var answer = MessageBox.Show(
                this,
                "工作目录不存在，仍要保存吗？",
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

            if (string.IsNullOrWhiteSpace(name)) name = "未命名任务";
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
                ShowError($"快捷键 {hotkey} 已被其他任务使用，请更换。");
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
