using System.Drawing;
using System.Reflection;

namespace iCmd.UI;

internal static class AppIcons
{
    private static readonly Lazy<Icon> LargeIcon = new(() => Load(32));
    private static readonly Lazy<Icon> SmallIcon = new(() => Load(16));

    public static Icon Large => LargeIcon.Value;
    public static Icon Small => SmallIcon.Value;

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
}
