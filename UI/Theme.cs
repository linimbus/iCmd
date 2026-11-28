using System.Drawing;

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

    public static readonly Font Body = new("Segoe UI", 9f, FontStyle.Regular);
    public static readonly Font BodyBold = new("Segoe UI", 9f, FontStyle.Bold);
    public static readonly Font BodyLarge = new("Segoe UI", 9.5f, FontStyle.Regular);
    public static readonly Font Small = new("Segoe UI", 8.25f, FontStyle.Regular);
    public static readonly Font SmallBold = new("Segoe UI", 8.25f, FontStyle.Bold);
    public static readonly Font Section = new("Segoe UI", 10f, FontStyle.Bold);
    public static readonly Font Title = new("Segoe UI", 20f, FontStyle.Bold);
    public static readonly Font DialogTitle = new("Segoe UI", 15f, FontStyle.Bold);
    public static readonly Font Mono = new("Consolas", 9.5f, FontStyle.Regular);
}
