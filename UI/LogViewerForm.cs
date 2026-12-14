using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using iCmd.Core;

namespace iCmd.UI;

public sealed class LogViewerForm : Form
{
    private readonly TaskManager _manager;
    private readonly TaskDefinition _task;
    private readonly TextBox _logBox;
    private readonly CheckBox _autoRefresh;
    private readonly CheckBox _autoScroll;
    private readonly Label _meta;
    private readonly System.Windows.Forms.Timer _timer;
    private string _lastText = "";

    public LogViewerForm(TaskManager manager, TaskDefinition task)
    {
        _manager = manager;
        _task = task;

        Text = Loc.F("日志 · {0}", task.Name);
        Icon = AppIcons.Large;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(920, 580);
        MinimumSize = new Size(700, 420);
        BackColor = Theme.Background;
        Font = Theme.Body;
        Padding = new Padding(20, 16, 20, 14);
        DoubleBuffered = true;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Theme.Background,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));

        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Theme.Background,
            Margin = Padding.Empty
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var titles = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            BackColor = Theme.Background,
            Margin = Padding.Empty
        };
        titles.Controls.Add(new Label
        {
            Text = task.Name,
            AutoSize = true,
            Font = Theme.DialogTitle,
            ForeColor = Theme.Text,
            Margin = Padding.Empty
        });
        titles.Controls.Add(new Label
        {
            Text = Loc.T("运行日志 · 仅显示最近 512 KB"),
            AutoSize = true,
            Font = Theme.Small,
            ForeColor = Theme.Muted,
            Margin = new Padding(1, 4, 0, 0)
        });
        header.Controls.Add(titles, 0, 0);

        var toggles = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Anchor = AnchorStyles.Right,
            BackColor = Theme.Background,
            Margin = new Padding(0, 8, 0, 0)
        };
        _autoRefresh = new CheckBox
        {
            Text = Loc.T("自动刷新"),
            Checked = true,
            AutoSize = true,
            Font = Theme.Small,
            ForeColor = Theme.Text,
            Margin = new Padding(0, 2, 18, 0)
        };
        _autoScroll = new CheckBox
        {
            Text = Loc.T("滚动到底部"),
            Checked = true,
            AutoSize = true,
            Font = Theme.Small,
            ForeColor = Theme.Text,
            Margin = new Padding(0, 2, 0, 0)
        };
        toggles.Controls.Add(_autoRefresh);
        toggles.Controls.Add(_autoScroll);
        header.Controls.Add(toggles, 1, 0);

        var card = new CardPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(30, 30, 30),
            BorderColor = Color.FromArgb(48, 48, 50),
            Padding = new Padding(14, 12, 8, 12),
            Margin = new Padding(0, 2, 0, 6),
            Radius = 8
        };

        _logBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            WordWrap = false,
            ScrollBars = ScrollBars.Both,
            BorderStyle = BorderStyle.None,
            BackColor = Color.FromArgb(30, 30, 30),
            ForeColor = Color.FromArgb(212, 212, 212),
            Font = Theme.Mono,
            HideSelection = false,
            Margin = Padding.Empty
        };
        card.Controls.Add(_logBox);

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

        _meta = new Label
        {
            AutoSize = true,
            Font = Theme.Small,
            ForeColor = Theme.Muted,
            Anchor = AnchorStyles.Left,
            Margin = Padding.Empty
        };
        footer.Controls.Add(_meta, 0, 0);

        var buttons = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Anchor = AnchorStyles.Right,
            BackColor = Theme.Background,
            Margin = Padding.Empty
        };

        var refreshText = Loc.T("刷新");
        var refresh = CreateButton(refreshText);
        refresh.Click += (_, _) => RefreshLog(force: true);

        var openFolderText = Loc.T("打开日志目录");
        var openFolder = CreateButton(openFolderText);
        openFolder.Click += (_, _) => OpenLogFolder();

        var clearText = Loc.T("清空");
        var clear = CreateButton(clearText, danger: true);
        clear.Click += (_, _) => ClearLog();

        var closeText = Loc.T("关闭");
        var close = CreateButton(closeText, primary: true);
        close.Margin = Padding.Empty;
        close.Click += (_, _) => Close();

        buttons.Controls.Add(refresh);
        buttons.Controls.Add(openFolder);
        buttons.Controls.Add(clear);
        buttons.Controls.Add(close);
        footer.Controls.Add(buttons, 1, 0);

        root.Controls.Add(header, 0, 0);
        root.Controls.Add(card, 0, 1);
        root.Controls.Add(footer, 0, 2);
        Controls.Add(root);

        AcceptButton = close;
        CancelButton = close;

        _timer = new System.Windows.Forms.Timer { Interval = 1500 };
        _timer.Tick += (_, _) =>
        {
            if (_autoRefresh.Checked) RefreshLog();
        };
        _timer.Start();

        Shown += (_, _) => RefreshLog(force: true);

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
    }

    private static ModernButton CreateButton(string text, bool danger = false, bool primary = false)
    {
        var width = Math.Max(108, TextRenderer.MeasureText(text, Theme.Body).Width + 34);
        return new ModernButton
        {
            Text = text,
            Width = width,
            Height = 36,
            DangerStyle = danger,
            Primary = primary,
            Margin = new Padding(0, 0, 8, 0)
        };
    }

    private void RefreshLog(bool force = false)
    {
        var text = LogStore.ReadTail(_task.Id);
        if (!force && string.Equals(text, _lastText, StringComparison.Ordinal))
        {
            UpdateMeta();
            return;
        }

        _lastText = text;
        if (string.IsNullOrEmpty(text))
        {
            _logBox.ForeColor = Color.FromArgb(140, 140, 145);
            _logBox.Text = _task.Headless
                ? Loc.T("尚无日志。\r\n\r\n任务运行后，标准输出和错误输出会记录在这里。")
                : Loc.T("有头模式不捕获输出日志。\r\n\r\n如需记录输出，请在任务编辑中改为“无头”模式。");
        }
        else
        {
            _logBox.ForeColor = Color.FromArgb(212, 212, 212);
            _logBox.Text = text;
            if (_autoScroll.Checked)
            {
                _logBox.SelectionStart = _logBox.TextLength;
                _logBox.SelectionLength = 0;
                _logBox.ScrollToCaret();
            }
        }

        UpdateMeta();
    }

    private void UpdateMeta()
    {
        var length = LogStore.GetLength(_task.Id);
        if (length <= 0)
        {
            _meta.Text = Loc.T("暂无日志");
            return;
        }

        try
        {
            var info = new FileInfo(LogStore.GetPath(_task.Id));
            _meta.Text = Loc.F("{0} · 更新于 {1}",
                FormatBytes(length), info.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss"));
        }
        catch
        {
            _meta.Text = FormatBytes(length);
        }
    }

    private void OpenLogFolder()
    {
        try
        {
            DataStore.EnsureCreated();
            var path = LogStore.GetPath(_task.Id);
            var argument = File.Exists(path)
                ? $"/select,\"{path}\""
                : $"\"{DataStore.LogsDir}\"";

            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = argument,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.T("无法打开日志目录：\n") + ex.Message, "iCmd",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ClearLog()
    {
        if (_manager.IsRunning(_task.Id))
        {
            MessageBox.Show(this, Loc.T("任务正在运行，无法清空日志。\n请先停止任务后再试。"), "iCmd",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var answer = MessageBox.Show(this, Loc.T("确定要清空该任务的日志吗？"), Loc.T("清空日志"),
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes) return;

        if (!LogStore.Clear(_task.Id))
        {
            MessageBox.Show(this, Loc.T("日志清空失败，文件可能正被其他程序占用。"), "iCmd",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _lastText = "";
        RefreshLog(force: true);
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.0} KB";
        return $"{bytes / (1024.0 * 1024.0):0.0} MB";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer?.Stop();
            _timer?.Dispose();
        }

        base.Dispose(disposing);
    }
}
