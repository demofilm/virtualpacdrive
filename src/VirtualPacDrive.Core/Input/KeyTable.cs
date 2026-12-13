namespace VirtualPacDrive.Core.Input;

/// <summary>
/// Key names as MSME and Avalonia write them ("Space", "D1" for the key 1, "H", "NumPad3", "OemComma") and the Windows
/// virtual-key codes behind them. The name is what is stored in profiles and in MSME's wiring file.
/// </summary>
public static class KeyTable
{
    private static readonly Dictionary<string, ushort> Codes = Build();

    private static readonly Dictionary<string, string> Display = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Return"] = "Enter",
        ["Enter"] = "Enter",
        ["Back"] = "Backspace",
        ["Escape"] = "Esc",
        ["CapsLock"] = "Caps Lock",
        ["Capital"] = "Caps Lock",
        ["PageUp"] = "Page Up",
        ["Prior"] = "Page Up",
        ["PageDown"] = "Page Down",
        ["Next"] = "Page Down",
        ["OemComma"] = ",",
        ["OemPeriod"] = ".",
        ["OemMinus"] = "-",
        ["OemPlus"] = "+",
        ["OemQuestion"] = "/",
        ["Oem2"] = "/",
        ["OemSemicolon"] = ";",
        ["Oem1"] = ";",
        ["OemQuotes"] = "'",
        ["Oem7"] = "'",
        ["OemOpenBrackets"] = "[",
        ["Oem4"] = "[",
        ["OemCloseBrackets"] = "]",
        ["Oem6"] = "]",
        ["OemPipe"] = "\\",
        ["Oem5"] = "\\",
        ["OemTilde"] = "`",
        ["Oem3"] = "`",
        ["Add"] = "Num +",
        ["Subtract"] = "Num -",
        ["Multiply"] = "Num *",
        ["Divide"] = "Num /",
        ["Decimal"] = "Num .",
        ["LeftShift"] = "Left Shift",
        ["RightShift"] = "Right Shift",
        ["LeftCtrl"] = "Left Ctrl",
        ["RightCtrl"] = "Right Ctrl",
        ["LeftAlt"] = "Left Alt",
        ["RightAlt"] = "Right Alt",
    };

    private static Dictionary<string, ushort> Build()
    {
        var map = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase);

        for (char c = 'A'; c <= 'Z'; c++)
        {
            map[c.ToString()] = c;
        }

        for (int i = 0; i <= 9; i++)
        {
            map[$"D{i}"] = (ushort)('0' + i);
            map[$"NumPad{i}"] = (ushort)(0x60 + i);
        }

        for (int i = 1; i <= 24; i++)
        {
            map[$"F{i}"] = (ushort)(0x70 + i - 1);
        }

        void Add(ushort code, params string[] names)
        {
            foreach (string name in names)
            {
                map[name] = code;
            }
        }

        Add(0x20, "Space");
        Add(0x0D, "Return", "Enter");
        Add(0x1B, "Escape");
        Add(0x09, "Tab");
        Add(0x08, "Back", "Backspace");
        Add(0x2E, "Delete");
        Add(0x2D, "Insert");
        Add(0x24, "Home");
        Add(0x23, "End");
        Add(0x21, "PageUp", "Prior");
        Add(0x22, "PageDown", "Next");
        Add(0x25, "Left");
        Add(0x26, "Up");
        Add(0x27, "Right");
        Add(0x28, "Down");
        Add(0x14, "CapsLock", "Capital");
        Add(0x13, "Pause");
        Add(0x2C, "PrintScreen", "Snapshot");
        Add(0x91, "Scroll");
        Add(0x90, "NumLock");
        Add(0x6A, "Multiply");
        Add(0x6B, "Add");
        Add(0x6C, "Separator");
        Add(0x6D, "Subtract");
        Add(0x6E, "Decimal");
        Add(0x6F, "Divide");
        Add(0xBA, "OemSemicolon", "Oem1");
        Add(0xBB, "OemPlus");
        Add(0xBC, "OemComma");
        Add(0xBD, "OemMinus");
        Add(0xBE, "OemPeriod");
        Add(0xBF, "OemQuestion", "Oem2");
        Add(0xC0, "OemTilde", "Oem3");
        Add(0xDB, "OemOpenBrackets", "Oem4");
        Add(0xDC, "OemPipe", "Oem5");
        Add(0xDD, "OemCloseBrackets", "Oem6");
        Add(0xDE, "OemQuotes", "Oem7");
        Add(0xDF, "Oem8");
        Add(0xE2, "OemBackslash", "Oem102");
        Add(0xA0, "LeftShift");
        Add(0xA1, "RightShift");
        Add(0xA2, "LeftCtrl");
        Add(0xA3, "RightCtrl");
        Add(0xA4, "LeftAlt");
        Add(0xA5, "RightAlt");
        Add(0x5B, "LWin");
        Add(0x5C, "RWin");
        Add(0x5D, "Apps");
        return map;
    }

    public static bool TryGetVirtualKey(string? name, out ushort virtualKey)
    {
        virtualKey = 0;
        return !string.IsNullOrWhiteSpace(name) && Codes.TryGetValue(name.Trim(), out virtualKey);
    }

    public static bool IsKnown(string? name) => TryGetVirtualKey(name, out _);

    /// <summary>Keys Windows marks "extended" (a second scan code prefix): arrows, the Insert block, right Ctrl/Alt, numpad /.</summary>
    public static bool IsExtended(ushort vk) => vk is
        0x21 or 0x22 or 0x23 or 0x24 or 0x25 or 0x26 or 0x27 or 0x28 or 0x2C or 0x2D or 0x2E
        or 0x6F or 0x90 or 0xA3 or 0xA5 or 0x5B or 0x5C or 0x5D;

    /// <summary>How a player reads the key: "1" for D1, "Enter" for Return, "Space".</summary>
    public static string DisplayName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "";
        }

        string key = name.Trim();
        if (key.Length == 2 && key[0] == 'D' && char.IsAsciiDigit(key[1]))
        {
            return key[1..];
        }

        if (key.StartsWith("NumPad", StringComparison.OrdinalIgnoreCase) && key.Length == 7 && char.IsAsciiDigit(key[6]))
        {
            return "Num " + key[6];
        }

        return Display.TryGetValue(key, out string? shown) ? shown : key;
    }

    /// <summary>The key with its modifiers: "Ctrl+Shift+1".</summary>
    public static string Describe(string? name, Model.KeyModifiers modifiers)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "";
        }

        var parts = new List<string>();
        if (modifiers.HasFlag(Model.KeyModifiers.Ctrl))
        {
            parts.Add("Ctrl");
        }

        if (modifiers.HasFlag(Model.KeyModifiers.Alt))
        {
            parts.Add("Alt");
        }

        if (modifiers.HasFlag(Model.KeyModifiers.Shift))
        {
            parts.Add("Shift");
        }

        parts.Add(DisplayName(name));
        return string.Join("+", parts);
    }
}
