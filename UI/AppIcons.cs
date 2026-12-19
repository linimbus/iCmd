using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using iCmd.Core;

namespace iCmd.UI;

internal static class AppIcons
{
    private static readonly Lazy<Icon> LargeIcon = new(() => Load(32));
    private static readonly Lazy<Icon> SmallIcon = new(() => Load(16));
    private static readonly Lazy<Icon> BlankIcon = new(CreateBlankIcon);
    private static readonly Dictionary<NotificationLevel, Icon> LevelIcons = new();
    private static readonly object LevelIconGate = new();

    public static Icon Large => LargeIcon.Value;
    public static Icon Small => SmallIcon.Value;

    /// <summary>透明图标，用于通知到达时让托盘图标闪烁。</summary>
    public static Icon Blank => BlankIcon.Value;

    /// <summary>通知级别对应的托盘图标（蓝/灰/红）。</summary>
    public static Icon ForLevel(NotificationLevel level)
    {
        lock (LevelIconGate)
        {
            if (LevelIcons.TryGetValue(level, out var icon)) return icon;

            icon = CreateLevelIcon(level);
            LevelIcons[level] = icon;
            return icon;
        }
    }

    private static Icon Load(int size)
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly()
                .GetManifestResourceStream("iCmd.Assets.iCmd.ico");
            if (stream != null)
                return new Icon(stream, new Size(size, size));
        }
        catch
        {
            // 回退到系统图标
        }

        return (Icon)SystemIcons.Application.Clone();
    }

    private static Icon CreateBlankIcon()
    {
        using var bitmap = new Bitmap(32, 32);
        var handle = bitmap.GetHicon();
        try
        {
            using var temporary = Icon.FromHandle(handle);
            return (Icon)temporary.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    private static Icon CreateLevelIcon(NotificationLevel level)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.Clear(Color.Transparent);

            var color = level switch
            {
                NotificationLevel.Urgent => Color.FromArgb(229, 72, 77),
                NotificationLevel.Minor => Color.FromArgb(138, 143, 152),
                _ => Color.FromArgb(47, 111, 235)
            };

            using (var brush = new SolidBrush(color))
                graphics.FillEllipse(brush, 1, 1, 30, 30);

            using var font = new Font("Segoe UI", 17f, FontStyle.Bold, GraphicsUnit.Pixel);
            using var textBrush = new SolidBrush(Color.White);
            using var format = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center
            };
            var glyph = level == NotificationLevel.Urgent ? "!" : "i";
            graphics.DrawString(glyph, font, textBrush, new RectangleF(0, 0, 32, 32), format);
        }

        var handle = bitmap.GetHicon();
        try
        {
            using var temporary = Icon.FromHandle(handle);
            return (Icon)temporary.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);
}
