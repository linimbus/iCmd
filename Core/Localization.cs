using System.Globalization;

namespace iCmd.Core;

/// <summary>
/// 轻量多语言支持：源代码中的中文文案作为键，运行时按当前语言查表翻译。
/// 未提供翻译的文案自动回退到中文，便于逐步补充。
/// </summary>
public static partial class Loc
{
    /// <summary>跟随系统语言的设置值。</summary>
    public const string AutoCode = "";

    public const string SimplifiedChinese = "zh-CN";
    public const string TraditionalChinese = "zh-TW";
    public const string English = "en";
    public const string Japanese = "ja";
    public const string Korean = "ko";
    public const string German = "de";
    public const string French = "fr";

    /// <summary>语言选项：代码与母语名称。顺序即设置窗口中的显示顺序。</summary>
    public static readonly (string Code, string NativeName)[] Options =
    {
        (AutoCode, "跟随系统"),
        (SimplifiedChinese, "简体中文"),
        (TraditionalChinese, "繁體中文"),
        (English, "English"),
        (Japanese, "日本語"),
        (Korean, "한국어"),
        (German, "Deutsch"),
        (French, "Français")
    };

    private static readonly string[] SupportedCodes =
    {
        SimplifiedChinese, TraditionalChinese, English, Japanese, Korean, German, French
    };

    private static string _code = SimplifiedChinese;

    /// <summary>当前生效的语言代码，例如 zh-CN、en、de。</summary>
    public static string CurrentCode => _code;

    /// <summary>当前语言是否从右向左排版（本项目支持的语言均为从左到右）。</summary>
    public static bool IsRightToLeft => false;

    /// <summary>根据设置值解析实际语言代码；空值表示跟随系统。</summary>
    public static string Resolve(string? setting)
    {
        var value = (setting ?? "").Trim();
        if (value.Length == 0)
            return ResolveSystemLanguage();

        return Normalize(value) ?? SimplifiedChinese;
    }

    /// <summary>把语言代码规范化为受支持的代码；无法识别时返回 null。</summary>
    public static string? Normalize(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var value = code.Trim().Replace('_', '-');

        foreach (var supported in SupportedCodes)
        {
            if (string.Equals(value, supported, StringComparison.OrdinalIgnoreCase))
                return supported;
        }

        if (value.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
        {
            var lower = value.ToLowerInvariant();
            if (lower.Contains("hant") || lower.Contains("-tw") || lower.Contains("-hk") ||
                lower.Contains("-mo"))
            {
                return TraditionalChinese;
            }

            return SimplifiedChinese;
        }

        if (value.StartsWith("ja", StringComparison.OrdinalIgnoreCase)) return Japanese;
        if (value.StartsWith("ko", StringComparison.OrdinalIgnoreCase)) return Korean;
        if (value.StartsWith("de", StringComparison.OrdinalIgnoreCase)) return German;
        if (value.StartsWith("fr", StringComparison.OrdinalIgnoreCase)) return French;
        if (value.StartsWith("en", StringComparison.OrdinalIgnoreCase)) return English;
        return null;
    }

    /// <summary>设置当前语言。传入空字符串表示跟随系统。</summary>
    public static void SetLanguage(string? setting)
    {
        _code = Resolve(setting);
        ApplyCulture();
    }

    /// <summary>用于界面显示的语言名称（母语写法）。</summary>
    public static string NativeName(string code)
    {
        foreach (var option in Options)
        {
            if (string.Equals(option.Code, code, StringComparison.OrdinalIgnoreCase))
                return option.NativeName;
        }

        return SimplifiedChinese;
    }

    /// <summary>翻译一段静态文案。</summary>
    public static string T(string text)
    {
        if (_code == SimplifiedChinese || string.IsNullOrEmpty(text)) return text;
        return TableFor(_code).TryGetValue(text, out var value) ? value : text;
    }

    /// <summary>翻译带占位符的格式文案并填充参数，例如 F("共 {0} 条", count)。</summary>
    public static string F(string format, params object?[] args)
    {
        var template = T(format);
        try
        {
            return string.Format(CultureInfo.CurrentCulture, template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    /// <summary>创建当前语言对应的 CultureInfo，用于日期/数字格式。</summary>
    public static CultureInfo Culture => _code switch
    {
        TraditionalChinese => CultureInfo.GetCultureInfo("zh-TW"),
        English => CultureInfo.GetCultureInfo("en-US"),
        Japanese => CultureInfo.GetCultureInfo("ja-JP"),
        Korean => CultureInfo.GetCultureInfo("ko-KR"),
        German => CultureInfo.GetCultureInfo("de-DE"),
        French => CultureInfo.GetCultureInfo("fr-FR"),
        _ => CultureInfo.GetCultureInfo("zh-CN")
    };

    /// <summary>界面字体：为中日韩语言选择系统自带字体，改善字形显示。</summary>
    public static string UiFontName => _code switch
    {
        TraditionalChinese => "Microsoft JhengHei UI",
        Japanese => "Yu Gothic UI",
        Korean => "Malgun Gothic",
        SimplifiedChinese => "Microsoft YaHei UI",
        _ => "Segoe UI"
    };

    private static void ApplyCulture()
    {
        try
        {
            var culture = Culture;
            CultureInfo.DefaultThreadCurrentCulture = culture;
            CultureInfo.DefaultThreadCurrentUICulture = culture;
        }
        catch
        {
            // 区域设置不可用时保持系统默认
        }
    }

    private static string ResolveSystemLanguage()
    {
        try
        {
            var name = CultureInfo.CurrentUICulture.Name;
            return Normalize(name) ?? English;
        }
        catch
        {
            return SimplifiedChinese;
        }
    }

    private static Dictionary<string, string> TableFor(string code) => code switch
    {
        TraditionalChinese => TraditionalChineseTable,
        English => EnglishTable,
        Japanese => JapaneseTable,
        Korean => KoreanTable,
        German => GermanTable,
        French => FrenchTable,
        _ => EmptyTable
    };

    private static readonly Dictionary<string, string> EmptyTable = new(StringComparer.Ordinal);
}
