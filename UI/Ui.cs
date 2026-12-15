using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using iCmd.Core;

namespace iCmd.UI;

internal static class Ui
{
    public static GraphicsPath RoundedRect(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return path;
        if (radius <= 0)
        {
            path.AddRectangle(bounds);
            return path;
        }

        var diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void SetCueBanner(TextBox textBox, string text)
    {
        void Apply()
        {
            if (textBox.IsHandleCreated)
                SendMessage(textBox.Handle, 0x1501, (IntPtr)1, text);
        }

        if (textBox.IsHandleCreated) Apply();
        else textBox.HandleCreated += (_, _) => Apply();
    }

    /// <summary>创建统一尺寸的普通按钮，供各对话框保持一致的高度与最小宽度。</summary>
    public static Button CreateButton(string text, int minimumWidth = 84)
    {
        return new Button
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(minimumWidth, 0),
            Margin = Padding.Empty
        };
    }

    /// <summary>创建页脚保存/取消按钮：高度为普通按钮的两倍，宽度随文案自适应。</summary>
    public static Button CreateDialogButton(string text, Control owner, int minimumWidth = 96)
    {
        var button = CreateButton(text, minimumWidth);
        button.Font = Theme.Body;
        button.AutoSize = false;

        var preferred = button.GetPreferredSize(Size.Empty);
        var dpi = owner.DeviceDpi > 0 ? owner.DeviceDpi : 96;
        var logicalHeight = (int)Math.Ceiling(preferred.Height * 96.0 / dpi);
        var logicalWidth = MeasureTextWidth(text, Theme.Body, owner) + 28;

        button.Size = new Size(
            Math.Max(minimumWidth, logicalWidth),
            Math.Max(28, logicalHeight) * 2);
        return button;
    }

    /// <summary>
    /// 按 96 DPI 逻辑单位测量文本宽度，避免高 DPI 下与窗体自动缩放叠加造成控件过宽。
    /// </summary>
    public static int MeasureTextWidth(string text, Font font, Control control)
    {
        var rawWidth = TextRenderer.MeasureText(text, font).Width;
        var dpi = control.DeviceDpi > 0 ? control.DeviceDpi : 96;
        return (int)Math.Ceiling(rawWidth * 96.0 / dpi);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);
}

internal sealed class ModernButton : Button
{
    private bool _hover;
    private bool _pressed;

    public ModernButton()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.SupportsTransparentBackColor,
            true);

        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        BackColor = Color.Transparent;
        Font = Theme.Body;
        Cursor = Cursors.Hand;
        Height = 34;
        TabStop = true;
        UseVisualStyleBackColor = false;
    }

    [DefaultValue(false)]
    public bool Primary { get; set; }

    [DefaultValue(false)]
    public bool DangerStyle { get; set; }

    [DefaultValue(6)]
    public int CornerRadius { get; set; } = 6;

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        _pressed = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            _pressed = true;
            Invalidate();
        }

        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        _pressed = false;
        Invalidate();
        base.OnMouseUp(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var graphics = e.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;

        using (var parentBrush = new SolidBrush(Parent?.BackColor ?? Theme.Background))
            graphics.FillRectangle(parentBrush, ClientRectangle);

        var rect = ClientRectangle;
        rect.Inflate(-1, -1);
        if (rect.Width <= 0 || rect.Height <= 0) return;

        Color fill;
        Color fore;
        Color border;

        if (!Enabled)
        {
            fill = Primary ? Color.FromArgb(186, 207, 229) : Color.FromArgb(246, 246, 247);
            fore = Color.FromArgb(150, 150, 156);
            border = Primary ? fill : Theme.Border;
        }
        else if (Primary)
        {
            fill = _pressed ? Theme.AccentPressed : _hover ? Theme.AccentHover : Theme.Accent;
            fore = Color.White;
            border = fill;
        }
        else if (DangerStyle)
        {
            fill = _pressed ? Color.FromArgb(251, 232, 232) : _hover ? Color.FromArgb(253, 242, 242) : Theme.Surface;
            fore = Theme.Danger;
            border = _pressed || _hover ? Color.FromArgb(230, 185, 185) : Theme.Border;
        }
        else
        {
            fill = _pressed ? Color.FromArgb(239, 239, 240) : _hover ? Color.FromArgb(248, 248, 249) : Theme.Surface;
            fore = Theme.Text;
            border = _hover ? Theme.BorderStrong : Theme.Border;
        }

        using (var path = Ui.RoundedRect(rect, CornerRadius))
        using (var brush = new SolidBrush(fill))
        {
            graphics.FillPath(brush, path);
            using var pen = new Pen(border);
            graphics.DrawPath(pen, path);
        }

        var textRect = rect;
        textRect.Inflate(-8, 0);
        TextRenderer.DrawText(
            graphics,
            Text,
            Font,
            textRect,
            fore,
            TextFormatFlags.HorizontalCenter |
            TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine |
            TextFormatFlags.EndEllipsis);

        if (Focused && ShowFocusCues)
        {
            var focusRect = rect;
            focusRect.Inflate(-3, -3);
            ControlPaint.DrawFocusRectangle(graphics, focusRect, fore, fill);
        }
    }
}

internal sealed class SearchBox : Panel
{
    private readonly TextBox _input;
    private bool _focused;

    public SearchBox()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw,
            true);

        Height = 36;
        BackColor = Theme.Surface;
        Padding = new Padding(32, 8, 10, 8);

        _input = new TextBox
        {
            BorderStyle = BorderStyle.None,
            Dock = DockStyle.Fill,
            BackColor = Theme.Surface,
            ForeColor = Theme.Text,
            Font = Theme.Body,
            Margin = Padding.Empty
        };
        _input.GotFocus += (_, _) =>
        {
            _focused = true;
            Invalidate();
        };
        _input.LostFocus += (_, _) =>
        {
            _focused = false;
            Invalidate();
        };

        Controls.Add(_input);
        Ui.SetCueBanner(_input, Loc.T("搜索任务或命令"));
        UpdateRegion();
    }

    public TextBox Input => _input;

    protected override void OnResize(EventArgs eventargs)
    {
        base.OnResize(eventargs);
        UpdateRegion();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var graphics = e.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;

        using (var background = new SolidBrush(Parent?.BackColor ?? Theme.Background))
            graphics.FillRectangle(background, ClientRectangle);

        var rect = ClientRectangle;
        rect.Inflate(-1, -1);
        using (var path = Ui.RoundedRect(rect, 6))
        using (var brush = new SolidBrush(Theme.Surface))
        {
            graphics.FillPath(brush, path);
            using var pen = new Pen(_focused ? Theme.Accent : Theme.Border);
            graphics.DrawPath(pen, path);
        }

        using var iconFont = new Font("Segoe MDL2 Assets", 9f);
        TextRenderer.DrawText(
            graphics,
            "\uE721",
            iconFont,
            new Rectangle(10, 0, 18, Height),
            _focused ? Theme.Accent : Theme.Muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    private void UpdateRegion()
    {
        if (Width <= 0 || Height <= 0) return;
        var old = Region;
        Region = new Region(Ui.RoundedRect(new Rectangle(0, 0, Width, Height), 6));
        old?.Dispose();
    }
}

internal sealed class CardPanel : Panel
{
    public CardPanel()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw,
            true);

        BackColor = Theme.Surface;
        Padding = new Padding(1);
        Radius = 8;
        BorderColor = Theme.Border;
    }

    [DefaultValue(8)]
    public int Radius { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color BorderColor { get; set; }

    protected override void OnResize(EventArgs eventargs)
    {
        base.OnResize(eventargs);
        UpdateRegion();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var graphics = e.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;

        using (var background = new SolidBrush(Parent?.BackColor ?? Theme.Background))
            graphics.FillRectangle(background, ClientRectangle);

        var rect = ClientRectangle;
        rect.Inflate(-1, -1);
        using (var path = Ui.RoundedRect(rect, Radius))
        using (var brush = new SolidBrush(BackColor))
        {
            graphics.FillPath(brush, path);
            using var pen = new Pen(BorderColor);
            graphics.DrawPath(pen, path);
        }
    }

    private void UpdateRegion()
    {
        if (Width <= 0 || Height <= 0) return;
        var old = Region;
        Region = new Region(Ui.RoundedRect(new Rectangle(0, 0, Width, Height), Radius));
        old?.Dispose();
    }
}

internal sealed class BufferedDataGridView : DataGridView
{
    public BufferedDataGridView()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
    }
}
