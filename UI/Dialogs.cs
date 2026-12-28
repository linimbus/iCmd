using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace iCmd.UI;

/// <summary>Fluent 风格的确认/提示对话框，替代系统 MessageBox，保证按钮顺序与默认按钮可控。</summary>
internal static class Dialogs
{
    public static bool Confirm(
        Window? owner,
        string title,
        string message,
        string confirmText,
        string cancelText,
        bool danger = false)
    {
        var win = BuildDialog(title, message, out var footer);

        var ok = Ui.Button(
            confirmText,
            null,
            danger ? ControlAppearance.Danger : ControlAppearance.Primary,
            36,
            96);
        ok.Margin = new Thickness(0, 0, 10, 0);
        ok.Click += (_, _) => Ui.CloseDialog(win, true);

        var cancel = Ui.Button(cancelText, null, ControlAppearance.Secondary, 36, 96);
        cancel.Click += (_, _) => Ui.CloseDialog(win, false);

        footer.Children.Add(ok);
        footer.Children.Add(cancel);

        // 破坏性操作默认聚焦“取消”，避免误按回车确认。
        var defaultButton = danger ? cancel : ok;
        defaultButton.IsDefault = true;

        win.Loaded += (_, _) => defaultButton.Focus();
        win.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Ui.CloseDialog(win, false);
        };

        return Ui.ShowModal(win, owner) == true;
    }

    public static void Alert(Window? owner, string title, string message, string buttonText)
    {
        var win = BuildDialog(title, message, out var footer);

        var ok = Ui.Button(buttonText, null, ControlAppearance.Primary, 36, 96);
        ok.IsDefault = true;
        ok.Click += (_, _) => Ui.CloseDialog(win, true);
        footer.Children.Add(ok);

        win.Loaded += (_, _) => ok.Focus();
        win.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Ui.CloseDialog(win, true);
        };

        Ui.ShowModal(win, owner);
    }

    private static FluentWindow BuildDialog(string title, string message, out StackPanel footer)
    {
        var win = new FluentWindow();
        Ui.InitWindow(win, title, 460, double.NaN, resizable: false);
        win.SizeToContent = SizeToContent.Height;
        win.Width = 460;

        var body = Ui.CreateShell(win, title, showMinimize: false, showMaximize: false, showClose: true);
        var panel = new StackPanel { Margin = new Thickness(24, 6, 24, 20) };

        panel.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 14,
            LineHeight = 22,
            Foreground = Ui.TextPrimary
        });

        footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 22, 0, 0)
        };
        panel.Children.Add(footer);

        body.Children.Add(panel);
        return win;
    }
}
