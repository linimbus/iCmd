using System.Drawing;
using iCmd.Core;

namespace iCmd.UI;

internal static class Theme
{
    public static readonly Color Background = Color.FromArgb(243, 243, 243);
    public static readonly Color Surface = Color.White;
    public static readonly Color SurfaceAlt = Color.FromArgb(250, 250, 250);
    public static readonly Color Border = Color.FromArgb(224, 224, 228);
    public static readonly Color BorderStrong = Color.FromArgb(206, 206, 212);
    public static readonly Color Text = Color.FromArgb(28, 28, 30);
    public static readonly Color Muted = Color.FromArgb(96, 96, 102);
    public static readonly Color Accent = Color.FromArgb(0, 95, 184);
    public static readonly Color AccentHover = Color.FromArgb(0, 82, 160);
    public static readonly Color AccentPressed = Color.FromArgb(0, 70, 138);
    public static readonly Color AccentSoft = Color.FromArgb(229, 241, 251);
    public static readonly Color Danger = Color.FromArgb(196, 43, 28);
    public static readonly Color Success = Color.FromArgb(15, 123, 15);
    public static readonly Color Warning = Color.FromArgb(138, 109, 0);
    public static readonly Color Selection = Color.FromArgb(229, 241, 251);

    public static Font Body { get; private set; } = Create(9f, FontStyle.Regular);
    public static Font BodyBold { get; private set; } = Create(9f, FontStyle.Bold);
    public static Font BodyLarge { get; private set; } = Create(9.5f, FontStyle.Regular);
    public static Font Small { get; private set; } = Create(8.25f, FontStyle.Regular);
    public static Font SmallBold { get; private set; } = Create(8.25f, FontStyle.Bold);
    public static Font Section { get; private set; } = Create(10f, FontStyle.Bold);
    public static Font Title { get; private set; } = Create(20f, FontStyle.Bold);
    public static Font DialogTitle { get; private set; } = Create(15f, FontStyle.Bold);
    public static readonly Font Mono = new("Consolas", 9.5f, FontStyle.Regular);

    /// <summary>切换界面语言后重建字体，确保中日韩字形正确显示。</summary>
    public static void ApplyLanguage()
    {
        Body = Create(9f, FontStyle.Regular);
        BodyBold = Create(9f, FontStyle.Bold);
        BodyLarge = Create(9.5f, FontStyle.Regular);
        Small = Create(8.25f, FontStyle.Regular);
        SmallBold = Create(8.25f, FontStyle.Bold);
        Section = Create(10f, FontStyle.Bold);
        Title = Create(20f, FontStyle.Bold);
        DialogTitle = Create(15f, FontStyle.Bold);
    }

    private static Font Create(float size, FontStyle style)
    {
        try
        {
            return new Font(Loc.UiFontName, size, style);
        }
        catch
        {
            return new Font(FontFamily.GenericSansSerif, size, style);
        }
    }
}
