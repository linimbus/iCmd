using System.Windows.Forms;

namespace iCmd.Core;

public static class Hotkeys
{
    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;
    public const uint ModWin = 0x0008;
    public const uint ModNoRepeat = 0x4000;

    public static bool TryParse(string? text, out uint modifiers, out uint virtualKey, out string error)
    {
        modifiers = 0;
        virtualKey = 0;
        error = "";

        if (string.IsNullOrWhiteSpace(text))
        {
            error = Loc.T("快捷键为空");
            return false;
        }

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            error = Loc.T("快捷键格式无效");
            return false;
        }

        for (var i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    modifiers |= ModControl;
                    break;
                case "alt":
                    modifiers |= ModAlt;
                    break;
                case "shift":
                    modifiers |= ModShift;
                    break;
                case "win":
                case "windows":
                    modifiers |= ModWin;
                    break;
                default:
                    error = Loc.F("未知的修饰键：{0}", parts[i]);
                    return false;
            }
        }

        if (!TryParseKey(parts[^1], out var key) || key == Keys.None)
        {
            error = Loc.F("无法识别的按键：{0}", parts[^1]);
            return false;
        }

        if (IsModifierKey(key))
        {
            error = Loc.T("快捷键需要包含一个普通按键");
            return false;
        }

        if ((modifiers & (ModControl | ModAlt | ModShift | ModWin)) == 0 && !IsFunctionKey(key))
        {
            error = Loc.T("快捷键至少需要一个修饰键（Ctrl/Alt/Shift/Win），或使用 F1–F24");
            return false;
        }

        virtualKey = (uint)key;
        return true;
    }

    public static bool TryCapture(Keys keyData, out string hotkey, out string error)
    {
        hotkey = "";
        error = "";

        var key = keyData & Keys.KeyCode;
        if (key == Keys.None)
        {
            error = Loc.T("请按下组合键");
            return false;
        }

        if (IsModifierKey(key))
        {
            error = Loc.T("请按下包含修饰键的组合");
            return false;
        }

        if (key is Keys.Escape or Keys.Tab or Keys.Back)
        {
            error = Loc.T("该按键不能用作快捷键");
            return false;
        }

        uint modifiers = 0;
        if ((keyData & Keys.Control) == Keys.Control) modifiers |= ModControl;
        if ((keyData & Keys.Alt) == Keys.Alt) modifiers |= ModAlt;
        if ((keyData & Keys.Shift) == Keys.Shift) modifiers |= ModShift;

        if (modifiers == 0 && !IsFunctionKey(key))
        {
            error = Loc.T("快捷键至少需要一个修饰键（Ctrl/Alt/Shift），或使用 F1–F24");
            return false;
        }

        hotkey = Format(modifiers, (uint)key);
        return true;
    }

    public static string Format(uint modifiers, uint virtualKey)
    {
        var parts = new List<string>(5);
        if ((modifiers & ModControl) != 0) parts.Add("Ctrl");
        if ((modifiers & ModAlt) != 0) parts.Add("Alt");
        if ((modifiers & ModShift) != 0) parts.Add("Shift");
        if ((modifiers & ModWin) != 0) parts.Add("Win");
        parts.Add(KeyName((Keys)virtualKey));
        return string.Join("+", parts);
    }

    public static string Normalize(string? text)
    {
        return TryParse(text, out var modifiers, out var virtualKey, out _)
            ? Format(modifiers, virtualKey)
            : (text ?? "").Trim();
    }

    public static bool IsFunctionKey(Keys key) => key >= Keys.F1 && key <= Keys.F24;

    public static bool IsModifierKey(Keys key) => key is
        Keys.ControlKey or Keys.LControlKey or Keys.RControlKey or
        Keys.Menu or Keys.LMenu or Keys.RMenu or
        Keys.ShiftKey or Keys.LShiftKey or Keys.RShiftKey or
        Keys.LWin or Keys.RWin;

    public static string KeyName(Keys key)
    {
        if (key >= Keys.D0 && key <= Keys.D9)
            return ((int)(key - Keys.D0)).ToString();

        if (key >= Keys.NumPad0 && key <= Keys.NumPad9)
            return "Num" + (int)(key - Keys.NumPad0);

        return key switch
        {
            Keys.Oemtilde => "`",
            Keys.OemMinus => "-",
            Keys.Oemplus => "=",
            Keys.OemOpenBrackets => "[",
            Keys.Oem6 => "]",
            Keys.Oem5 => "\\",
            Keys.Oem1 => ";",
            Keys.Oem7 => "'",
            Keys.Oemcomma => ",",
            Keys.OemPeriod => ".",
            Keys.OemQuestion => "/",
            Keys.Space => "Space",
            _ => key.ToString()
        };
    }

    private static bool TryParseKey(string token, out Keys key)
    {
        key = Keys.None;
        if (string.IsNullOrWhiteSpace(token)) return false;

        token = token.Trim();

        if (token.Length == 1)
        {
            var c = char.ToUpperInvariant(token[0]);
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                key = (Keys)c;
                return true;
            }
        }

        if (token.Length is >= 2 and <= 3 &&
            (token[0] == 'F' || token[0] == 'f') &&
            int.TryParse(token[1..], out var function) &&
            function is >= 1 and <= 24)
        {
            key = Keys.F1 + (function - 1);
            return true;
        }

        if (token.Equals("Space", StringComparison.OrdinalIgnoreCase))
        {
            key = Keys.Space;
            return true;
        }

        return Enum.TryParse(token, true, out key) && key != Keys.None;
    }
}
