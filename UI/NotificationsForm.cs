using System.Drawing;
using System.Windows.Forms;
using iCmd.Core;

namespace iCmd.UI;

/// <summary>通知历史窗口：查看由 MCP、任务等来源产生的系统通知记录。</summary>
public sealed class NotificationsForm : Form
{
    private readonly NotificationService _service;
    private readonly ListView _list;
    private readonly ComboBox _filter;
    private readonly TextBox _detail;
    private readonly Button _close;

    public NotificationsForm(NotificationService service)
    {
        _service = service;

        Text = Loc.T("通知记录");
        Icon = AppIcons.Large;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(780, 500);
        MinimumSize = new Size(640, 420);
        Font = Theme.Body;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(12),
            Margin = Padding.Empty
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 132));

        var toolbar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 8)
        };
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var filters = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty
        };
        filters.Controls.Add(new Label
        {
            Text = Loc.T("级别"),
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(3, 8, 6, 0)
        });

        var levelItems = new object[]
        {
            Loc.T("全部级别"),
            NotificationLevels.DisplayName(NotificationLevel.Minor),
            NotificationLevels.DisplayName(NotificationLevel.Normal),
            NotificationLevels.DisplayName(NotificationLevel.Urgent)
        };
        var levelWidth = levelItems
            .Select(x => TextRenderer.MeasureText(x.ToString() ?? "", Theme.Body).Width)
            .DefaultIfEmpty(80)
            .Max() + 48;
        _filter = new ComboBox
        {
            Width = Math.Max(132, levelWidth),
            DropDownStyle = ComboBoxStyle.DropDownList,
            Margin = new Padding(0, 4, 10, 0)
        };
        _filter.Items.AddRange(levelItems);
        _filter.SelectedIndex = 0;
        _filter.SelectedIndexChanged += (_, _) => Populate();
        filters.Controls.Add(_filter);

        var refresh = Ui.CreateButton(Loc.T("刷新"), 88);
        refresh.Margin = new Padding(0, 4, 8, 0);
        refresh.Click += (_, _) => Populate();
        filters.Controls.Add(refresh);

        var clear = Ui.CreateButton(Loc.T("清空记录"), 96);
        clear.Margin = new Padding(0, 4, 0, 0);
        clear.Click += (_, _) => ClearHistory();
        filters.Controls.Add(clear);

        toolbar.Controls.Add(filters, 0, 0);

        _close = Ui.CreateButton(Loc.T("关闭"), 88);
        _close.Margin = new Padding(8, 4, 0, 0);
        _close.Click += (_, _) => Close();
        var closePanel = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Anchor = AnchorStyles.Right,
            Margin = Padding.Empty
        };
        closePanel.Controls.Add(_close);
        toolbar.Controls.Add(closePanel, 1, 0);

        _list = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            MultiSelect = false,
            HideSelection = false,
            GridLines = false,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 0, 0, 8)
        };
        _list.Columns.Add(Loc.T("时间"), 160);
        _list.Columns.Add(Loc.T("级别"), 60);
        _list.Columns.Add(Loc.T("标题"), 140);
        _list.Columns.Add(Loc.T("内容"), 246);
        _list.Columns.Add(Loc.T("来源"), 56);
        _list.Columns.Add(Loc.T("状态"), 104);
        _list.Resize += (_, _) => LayoutColumns();
        _list.SelectedIndexChanged += (_, _) => ShowSelectedDetail();

        _detail = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = SystemColors.Window,
            Margin = Padding.Empty
        };

        root.Controls.Add(toolbar, 0, 0);
        root.Controls.Add(_list, 0, 1);
        root.Controls.Add(_detail, 0, 2);
        Controls.Add(root);

        AcceptButton = _close;
        CancelButton = _close;

        _service.HistoryChanged += OnHistoryChanged;
        FormClosed += (_, _) => _service.HistoryChanged -= OnHistoryChanged;

        Populate();

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Shown += (_, _) => LayoutColumns();
    }

    /// <summary>按窗口宽度重新分配列宽，兼容高 DPI 与窗口缩放。</summary>
    private void LayoutColumns()
    {
        if (_list == null || _list.IsDisposed || _list.Columns.Count < 6) return;

        var available = _list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 2;
        if (available < 300) return;

        var ratios = new[] { 0.20f, 0.07f, 0.18f, 0.33f, 0.08f, 0.14f };
        var minimums = new[] { 130, 52, 90, 140, 52, 84 };

        var used = 0;
        for (var i = 0; i < ratios.Length; i++)
        {
            var width = i == ratios.Length - 1
                ? Math.Max(minimums[i], available - used)
                : Math.Max(minimums[i], (int)(available * ratios[i]));
            _list.Columns[i].Width = width;
            used += width;
        }
    }

    private void OnHistoryChanged(object? sender, EventArgs e)
    {
        if (IsDisposed) return;

        try
        {
            if (InvokeRequired)
                BeginInvoke(Populate);
            else
                Populate();
        }
        catch (ObjectDisposedException)
        {
            // 窗口正在关闭
        }
        catch (InvalidOperationException)
        {
            // 句柄已销毁
        }
    }

    private void Populate()
    {
        if (_list.IsDisposed) return;

        var levelFilter = _filter.SelectedIndex switch
        {
            1 => NotificationLevel.Minor,
            2 => NotificationLevel.Normal,
            3 => NotificationLevel.Urgent,
            _ => (NotificationLevel?)null
        };

        _list.BeginUpdate();
        try
        {
            _list.Items.Clear();
            foreach (var record in _service.GetRecords())
            {
                if (levelFilter.HasValue && record.Level != levelFilter.Value) continue;

                var item = new ListViewItem(record.Time.ToString("yyyy-MM-dd HH:mm:ss"))
                {
                    Tag = record
                };
                item.SubItems.Add(NotificationLevels.DisplayName(record.Level));
                item.SubItems.Add(record.Title);
                item.SubItems.Add(SingleLine(record.Message));
                item.SubItems.Add(record.Source);
                item.SubItems.Add(record.Shown ? Loc.T("已显示") : Loc.T("未显示"));
                _list.Items.Add(item);
            }
        }
        finally
        {
            _list.EndUpdate();
        }

        if (_list.Items.Count > 0)
            _list.Items[0].Selected = true;
        else
            _detail.Text = Loc.T("暂无通知记录。");
    }

    private void ShowSelectedDetail()
    {
        if (_list.SelectedItems.Count == 0) return;
        if (_list.SelectedItems[0].Tag is not NotificationRecord record)
        {
            _detail.Text = "";
            return;
        }

        var status = record.Shown ? Loc.T("已显示") : Loc.T("未显示");
        if (!string.IsNullOrWhiteSpace(record.Note))
            status += "（" + record.Note + "）";

        _detail.Text =
            $"{record.Time:yyyy-MM-dd HH:mm:ss}  [{NotificationLevels.DisplayName(record.Level)}]  {record.Title}\r\n" +
            Loc.F("来源：{0}    状态：{1}", record.Source, status) + "\r\n" +
            new string('-', 60) + "\r\n" +
            record.Message;
    }

    private void ClearHistory()
    {
        if (_service.Count == 0) return;

        var answer = MessageBox.Show(
            this,
            Loc.T("确定要清空全部通知记录吗？"),
            Loc.T("清空通知记录"),
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);

        if (answer != DialogResult.Yes) return;

        _service.Clear();
        Populate();
    }

    private static string SingleLine(string text) =>
        text.Replace("\r", " ").Replace("\n", " ");
}
