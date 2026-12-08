using System.Windows.Input;

namespace WfToolbox.App.Services;

/// <summary>
/// 全局快捷键文本解析与按键录制格式化工具（兼容 Win32 RegisterHotKey）
/// </summary>
public static class HotkeyHelper
{
    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_WIN = 0x0008;

    public static bool TryParse(string? text, out uint modifiers, out uint virtualKey, out string normalized)
    {
        modifiers = 0;
        virtualKey = 0;
        normalized = "";

        if (string.IsNullOrWhiteSpace(text))
            return false;

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Key mainKey = Key.None;

        foreach (var raw in parts)
        {
            var token = raw.Trim();
            if (token.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Control", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= MOD_CONTROL;
            }
            else if (token.Equals("Alt", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= MOD_ALT;
            }
            else if (token.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= MOD_SHIFT;
            }
            else if (token.Equals("Win", StringComparison.OrdinalIgnoreCase) ||
                     token.Equals("Windows", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= MOD_WIN;
            }
            else
            {
                if (token.Length == 1 && char.IsAsciiLetter(token[0]))
                {
                    mainKey = (Key)Enum.Parse(typeof(Key), token.ToUpperInvariant());
                }
                else if (token.Length == 1 && char.IsAsciiDigit(token[0]))
                {
                    mainKey = (Key)Enum.Parse(typeof(Key), "D" + token);
                }
                else if (Enum.TryParse<Key>(token, ignoreCase: true, out var parsedKey))
                {
                    mainKey = parsedKey;
                }
                else
                {
                    return false;
                }
            }
        }

        if (mainKey == Key.None)
            return false;

        // 单字母或数字要求至少带一个修饰键，避免吞掉正常打字输入；功能键 F1~F12 允许单键或组合键
        bool isFuncKey = mainKey >= Key.F1 && mainKey <= Key.F24;
        if (!isFuncKey && modifiers == 0)
            return false;

        int vk = KeyInterop.VirtualKeyFromKey(mainKey);
        if (vk <= 0)
            return false;

        virtualKey = (uint)vk;
        normalized = Format(modifiers, mainKey);
        return true;
    }

    public static bool TryFormatFromKeyEvent(System.Windows.Input.KeyEventArgs e, out string formatted)
    {
        formatted = "";
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        // 忽略纯修饰键按下阶段
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            return false;
        }

        // Backspace / Delete / Escape 用于一键清空禁用快捷键
        if (Keyboard.Modifiers == ModifierKeys.None && key is Key.Back or Key.Delete or Key.Escape)
        {
            formatted = "";
            return true;
        }

        uint mods = 0;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mods |= MOD_CONTROL;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= MOD_ALT;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= MOD_SHIFT;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= MOD_WIN;

        bool isFuncKey = key >= Key.F1 && key <= Key.F24;
        if (!isFuncKey && mods == 0)
            return false;

        formatted = Format(mods, key);
        return TryParse(formatted, out _, out _, out formatted);
    }

    private static string Format(uint mods, Key key)
    {
        var list = new List<string>(4);
        if ((mods & MOD_CONTROL) != 0) list.Add("Ctrl");
        if ((mods & MOD_ALT) != 0) list.Add("Alt");
        if ((mods & MOD_SHIFT) != 0) list.Add("Shift");
        if ((mods & MOD_WIN) != 0) list.Add("Win");

        string keyName = key >= Key.D0 && key <= Key.D9
            ? ((int)(key - Key.D0)).ToString()
            : key.ToString();
        list.Add(keyName);
        return string.Join("+", list);
    }
}
