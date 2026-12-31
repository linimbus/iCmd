using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using iCmd.Core;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace iCmd.UI;

/// <summary>WPF-UI（Fluent Design）界面基础设施：画刷、窗口外壳、表单与按钮辅助方法。</summary>
internal static class Ui
{
    private static readonly Brush FallbackBackground = Frozen(0xFA, 0xFA, 0xFA);
    private static readonly Brush FallbackCard = Frozen(0xFF, 0xFF, 0xFF);
    private static readonly Brush FallbackStroke = Frozen(0x0F, 0x00, 0x00, 0x00);
    private static readonly Brush FallbackText = Frozen(0xE4, 0x00, 0x00, 0x00);
    private static readonly Brush FallbackSecondary = Frozen(0x9E, 0x00, 0x00, 0x00);
    private static readonly Brush FallbackTertiary = Frozen(0x72, 0x00, 0x00, 0x00);
    private static readonly Brush FallbackAccent = Frozen(0x00, 0x5F, 0xB8);

    private static readonly Brush RunningBackgroundFallback = Frozen(0xDF, 0xF6, 0xDD);
    private static readonly Brush DisabledBackgroundFallback = Frozen(0xFF, 0xF4, 0xCE);
    private static readonly Brush ErrorBackgroundFallback = Frozen(0xFD, 0xE7, 0xE9);
    private static readonly Brush StoppedBackgroundFallback = Frozen(0xF0, 0xF0, 0xF2);
    private static readonly Brush StoppedForegroundFallback = Frozen(0x60, 0x60, 0x66);

    // 暗色主题下的状态徽章底色：保持色相可辨但不刺眼。
    private static readonly Brush DarkRunningBackground = Frozen(0x1D, 0x35, 0x22);
    private static readonly Brush DarkDisabledBackground = Frozen(0x3B, 0x32, 0x17);
    private static readonly Brush DarkErrorBackground = Frozen(0x3B, 0x1D, 0x22);
    private static readonly Brush DarkStoppedBackground = Frozen(0x2D, 0x2D, 0x31);
    private static readonly Brush DarkGridLineFallback = Frozen(0x2C, 0x2C, 0x2E);
    private static readonly Brush LightGridLineFallback = Frozen(0xEE, 0xEE, 0xF0);

    private static ImageSource? _appIcon;
    private static bool _appIconLoaded;

    private static Brush Frozen(byte r, byte g, byte b) => Freeze(Color.FromRgb(r, g, b));

    private static Brush Frozen(byte a, byte r, byte g, byte b) => Freeze(Color.FromArgb(a, r, g, b));

    private static Brush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Brush Lookup(string key, Brush fallback)
    {
        try
        {
            return Application.Current?.TryFindResource(key) as Brush ?? fallback;
        }
        catch
        {
            return fallback;
        }
    }

    // 以下画刷均来自 WPF-UI 主题资源，保证与 Fluent 控件一致；主题资源缺失时回退到静态颜色。
    public static Brush Background => Lookup("ApplicationBackgroundBrush", FallbackBackground);
    public static Brush CardBackground => Lookup("CardBackgroundFillColorDefaultBrush", FallbackCard);
    public static Brush CardStroke => Lookup("CardStrokeColorDefaultBrush", FallbackStroke);
    public static Brush TextPrimary => Lookup("TextFillColorPrimaryBrush", FallbackText);
    public static Brush TextSecondary => Lookup("TextFillColorSecondaryBrush", FallbackSecondary);
    public static Brush TextTertiary => Lookup("TextFillColorTertiaryBrush", FallbackTertiary);
    public static Brush Accent => Lookup("AccentTextFillColorPrimaryBrush", FallbackAccent);
    public static Brush AccentFill => Lookup("AccentFillColorDefaultBrush", FallbackAccent);
    public static Brush SuccessText => Lookup("SystemFillColorSuccessBrush", FallbackAccent);
    public static Brush CautionText => Lookup("SystemFillColorCautionBrush", FallbackAccent);
    public static Brush CriticalText => Lookup("SystemFillColorCriticalBrush", FallbackAccent);

    public static Brush RunningBackground => ThemeManager.IsDark ? DarkRunningBackground : RunningBackgroundFallback;
    public static Brush DisabledBackground => ThemeManager.IsDark ? DarkDisabledBackground : DisabledBackgroundFallback;
    public static Brush ErrorBackground => ThemeManager.IsDark ? DarkErrorBackground : ErrorBackgroundFallback;
    public static Brush StoppedBackground => ThemeManager.IsDark ? DarkStoppedBackground : StoppedBackgroundFallback;
    public static Brush StoppedForeground => Lookup("TextFillColorSecondaryBrush", StoppedForegroundFallback);

    /// <summary>DataGrid 横向网格线：优先使用 WPF-UI 分隔线资源，随主题变化。</summary>
    public static Brush GridLine =>
        Lookup("DividerStrokeColorDefaultBrush",
            ThemeManager.IsDark ? DarkGridLineFallback : LightGridLineFallback);

    public static ImageSource? AppIcon
    {
        get
        {
            if (_appIconLoaded) return _appIcon;
            _appIconLoaded = true;
            try
            {
                using var stream = Assembly.GetExecutingAssembly()
                    .GetManifestResourceStream("iCmd.Assets.iCmd.ico");
                if (stream != null)
                {
                    var decoder = BitmapDecoder.Create(
                        stream,
                        BitmapCreateOptions.PreservePixelFormat,
                        BitmapCacheOption.OnLoad);
                    _appIcon = decoder.Frames.OrderByDescending(f => f.PixelWidth).FirstOrDefault();
                }
            }
            catch
            {
                // 图标解码失败时使用系统默认窗口图标
            }

            return _appIcon;
        }
    }

    /// <summary>初始化 FluentWindow 的公共外观（字体、背景、圆角、图标、DPI 感知）。</summary>
    public static void InitWindow(
        FluentWindow win,
        string title,
        double width,
        double height,
        double minWidth = 0,
        double minHeight = 0,
        bool resizable = true)
    {
        win.Title = title;
        if (!double.IsNaN(width)) win.Width = width;
        if (!double.IsNaN(height)) win.Height = height;
        if (minWidth > 0) win.MinWidth = minWidth;
        if (minHeight > 0) win.MinHeight = minHeight;
        win.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        win.WindowBackdropType = WindowBackdropType.None;
        win.WindowCornerPreference = WindowCornerPreference.Round;
        win.ExtendsContentIntoTitleBar = true;
        win.Background = Background;
        win.Foreground = TextPrimary;
        try
        {
            win.FontFamily = new FontFamily(Loc.UiFontName);
        }
        catch
        {
            win.FontFamily = new FontFamily("Segoe UI");
        }
        win.FontSize = 14;
        win.ShowInTaskbar = false;
        win.ResizeMode = resizable ? ResizeMode.CanResize : ResizeMode.NoResize;
        win.UseLayoutRounding = true;
        var icon = AppIcon;
        if (icon != null) win.Icon = icon;
    }

    /// <summary>创建「标题栏 + 内容区」外壳，返回内容区 Grid。</summary>
    public static Grid CreateShell(
        FluentWindow win,
        string title,
        bool showMinimize,
        bool showMaximize,
        bool showClose = true)
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var bar = new TitleBar
        {
            Title = title,
            ShowMinimize = showMinimize,
            ShowMaximize = showMaximize,
            ShowClose = showClose
        };
        Grid.SetRow(bar, 0);
        root.Children.Add(bar);

        var body = new Grid();
        Grid.SetRow(body, 1);
        root.Children.Add(body);

        win.Content = root;
        return body;
    }

    public static Button Button(
        string text,
        SymbolRegular? icon = null,
        ControlAppearance appearance = ControlAppearance.Secondary,
        double height = 36,
        double minWidth = 0,
        Brush? foreground = null)
    {
        var button = new Button
        {
            Content = text,
            Appearance = appearance,
            Height = height,
            MinWidth = minWidth,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (icon is SymbolRegular symbol)
            button.Icon = new SymbolIcon(symbol);
        if (foreground != null)
            button.Foreground = foreground;
        return button;
    }

    public static Button PrimaryButton(string text, SymbolRegular? icon = null, double height = 36, double minWidth = 0)
        => Button(text, icon, ControlAppearance.Primary, height, minWidth);

    public static TextBox Input(string? placeholder = null, double height = 34)
    {
        var box = new TextBox
        {
            Height = height,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        if (!string.IsNullOrEmpty(placeholder))
            box.PlaceholderText = placeholder;
        return box;
    }

    public static ComboBox Combo(IEnumerable<string> items, double? width = null, double height = 34)
    {
        var combo = new ComboBox
        {
            Height = height,
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        if (width is double w) combo.Width = w;
        foreach (var item in items) combo.Items.Add(item);
        return combo;
    }

    public static ComboBox Combo(IEnumerable<object> items, double? width = null, double height = 34)
    {
        var combo = new ComboBox
        {
            Height = height,
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        if (width is double w) combo.Width = w;
        foreach (var item in items) combo.Items.Add(item);
        return combo;
    }

    public static CheckBox CheckBox(string? text = null)
    {
        return new CheckBox
        {
            Content = text,
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    public static NumberBox NumberBox(double minimum, double maximum, double value, double width = 110, double height = 34)
    {
        return new NumberBox
        {
            Minimum = minimum,
            Maximum = maximum,
            Value = value,
            Width = width,
            Height = height,
            VerticalAlignment = VerticalAlignment.Center,
            SmallChange = 1,
            LargeChange = Math.Max(1, Math.Min(10, maximum - minimum)),
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact
        };
    }

    public static double NumberValue(NumberBox box, double fallback)
    {
        return box.Value is double v && !double.IsNaN(v) && !double.IsInfinity(v) ? v : fallback;
    }

    public static TextBlock Hint(string text)
    {
        return new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            Foreground = TextSecondary,
            FontSize = 12,
            LineHeight = 18,
            Margin = new Thickness(0, 2, 0, 2)
        };
    }

    public static TextBlock Text(string text, double fontSize = 14, FontWeight? weight = null, Brush? foreground = null)
    {
        return new TextBlock
        {
            Text = text,
            FontSize = fontSize,
            FontWeight = weight ?? FontWeights.Normal,
            Foreground = foreground ?? TextPrimary,
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    /// <summary>水平排列一组控件，自动在相邻控件之间留出间距。</summary>
    public static StackPanel Inline(params UIElement[] children)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        for (var i = 0; i < children.Length; i++)
        {
            if (children[i] is FrameworkElement element)
            {
                element.VerticalAlignment = VerticalAlignment.Center;
                if (i < children.Length - 1)
                {
                    var m = element.Margin;
                    element.Margin = new Thickness(m.Left, m.Top, Math.Max(m.Right, 8), m.Bottom);
                }
            }
            panel.Children.Add(children[i]);
        }
        return panel;
    }

    /// <summary>文本框 + 浏览按钮的组合行（文本框占据剩余宽度）。</summary>
    public static Grid BrowseRow(TextBox box, string buttonText, RoutedEventHandler click)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        box.Margin = new Thickness(0, 0, 8, 0);
        Grid.SetColumn(box, 0);
        grid.Children.Add(box);

        var button = Button(buttonText, null, ControlAppearance.Secondary, box.Height, 78);
        button.Click += click;
        Grid.SetColumn(button, 1);
        grid.Children.Add(button);
        return grid;
    }

    public static Border GroupCard(string title, UIElement content)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimary,
            Margin = new Thickness(0, 0, 0, 10)
        });
        stack.Children.Add(content);
        return new Border
        {
            Background = CardBackground,
            BorderBrush = CardStroke,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16, 12, 16, 14),
            Margin = new Thickness(0, 0, 0, 12),
            Child = stack
        };
    }

    public static Border Card(UIElement child, Thickness? padding = null)
    {
        return new Border
        {
            Background = CardBackground,
            BorderBrush = CardStroke,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = padding ?? new Thickness(0),
            Child = child
        };
    }

    /// <summary>对话框底部按钮行：右对齐，前一个按钮在左，最后一个在最右。</summary>
    public static StackPanel Footer(params Button[] buttons)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        for (var i = 0; i < buttons.Length; i++)
        {
            buttons[i].Height = 36;
            buttons[i].MinWidth = Math.Max(buttons[i].MinWidth, 96);
            if (i < buttons.Length - 1)
                buttons[i].Margin = new Thickness(0, 0, 10, 0);
            panel.Children.Add(buttons[i]);
        }
        return panel;
    }

    /// <summary>以模态方式显示窗口；主窗口可见时以其为 Owner 居中，否则屏幕居中。</summary>
    public static bool? ShowModal(Window win, Window? owner)
    {
        if (owner != null && owner.IsVisible && !ReferenceEquals(owner, win))
        {
            win.Owner = owner;
            win.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        return win.ShowDialog();
    }

    /// <summary>关闭对话框并传递结果；兼容非模态显示（截图/测试）。</summary>
    public static void CloseDialog(Window win, bool? result)
    {
        try
        {
            win.DialogResult = result;
        }
        catch (InvalidOperationException)
        {
            win.Close();
        }
    }

    public static bool IsTextInputFocused()
    {
        return Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase;
    }

    /// <summary>
    /// 让 DataGrid 的横向滚动条只在列最小宽度总和超过可视宽度时出现：
    /// WPF DataGrid 的星号列在 Auto 模式下会因 2~3px 的测量误差始终显示滚动条。
    /// </summary>
    public static void FitHorizontalScroll(System.Windows.Controls.DataGrid grid)
    {
        var minTotal = grid.Columns.Sum(c => double.IsNaN(c.MinWidth) ? 0 : c.MinWidth);
        void Update()
        {
            var needed = minTotal + 28;
            var mode = grid.ActualWidth < needed
                ? ScrollBarVisibility.Auto
                : ScrollBarVisibility.Disabled;
            if (grid.HorizontalScrollBarVisibility != mode)
                grid.HorizontalScrollBarVisibility = mode;
        }

        grid.Loaded += (_, _) => Update();
        grid.SizeChanged += (_, _) => Update();
    }
}

/// <summary>两列表单：左侧标签、右侧控件，支持整行控件与提示文本。</summary>
internal sealed class FormGrid
{
    public Grid Root { get; } = new();
    public double LabelMinWidth { get; }

    public FormGrid(double labelMinWidth = 132)
    {
        LabelMinWidth = labelMinWidth;
        Root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
    }

    public (TextBlock Label, FrameworkElement Control) Row(string label, FrameworkElement control)
    {
        var row = Root.RowDefinitions.Count;
        Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var lbl = new TextBlock
        {
            Text = label,
            Foreground = Ui.TextSecondary,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 6, 14, 6),
            MinWidth = LabelMinWidth
        };
        Grid.SetRow(lbl, row);
        Grid.SetColumn(lbl, 0);
        Root.Children.Add(lbl);

        var m = control.Margin;
        control.Margin = new Thickness(m.Left, m.Top + 5, m.Right, m.Bottom + 5);
        Grid.SetRow(control, row);
        Grid.SetColumn(control, 1);
        Root.Children.Add(control);
        return (lbl, control);
    }

    public FrameworkElement Wide(FrameworkElement control)
    {
        var row = Root.RowDefinitions.Count;
        Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var m = control.Margin;
        control.Margin = new Thickness(m.Left, m.Top + 4, m.Right, m.Bottom + 4);
        Grid.SetRow(control, row);
        Grid.SetColumn(control, 0);
        Grid.SetColumnSpan(control, 2);
        Root.Children.Add(control);
        return control;
    }

    public static void SetRowVisible((TextBlock Label, FrameworkElement Control) row, bool visible)
    {
        var visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        row.Label.Visibility = visibility;
        row.Control.Visibility = visibility;
    }
}

/// <summary>
/// 轻量时间输入控件：小时与分钟两个下拉框，输出 HH:mm，避免依赖系统时间选择器且始终有效。
/// </summary>
internal sealed class TimeField : Grid
{
    private readonly ComboBox _hour;
    private readonly ComboBox _minute;

    public TimeField(TimeSpan value, double comboWidth = 72, double height = 34)
    {
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        VerticalAlignment = VerticalAlignment.Center;

        _hour = Ui.Combo(Enumerable.Range(0, 24).Select(i => i.ToString("00")), comboWidth, height);
        _minute = Ui.Combo(Enumerable.Range(0, 60).Select(i => i.ToString("00")), comboWidth, height);
        var colon = new TextBlock
        {
            Text = ":",
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(3, 0, 3, 0),
            Foreground = Ui.TextSecondary
        };

        SetColumn(_hour, 0);
        SetColumn(colon, 1);
        SetColumn(_minute, 2);
        Children.Add(_hour);
        Children.Add(colon);
        Children.Add(_minute);

        Value = value;
    }

    public TimeSpan Value
    {
        get => new(Math.Max(0, _hour.SelectedIndex), Math.Max(0, _minute.SelectedIndex), 0);
        set
        {
            _hour.SelectedIndex = Math.Clamp(value.Hours, 0, 23);
            _minute.SelectedIndex = Math.Clamp(value.Minutes, 0, 59);
        }
    }
}
