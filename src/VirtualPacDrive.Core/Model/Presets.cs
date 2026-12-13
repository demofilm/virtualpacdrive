namespace VirtualPacDrive.Core.Model;

/// <summary>A ready-made button: name, lit colour and the key it usually has.</summary>
public sealed record ButtonPreset(string Label, string Color, string Key, string Group);

/// <summary>The colours and button names the key editor offers.</summary>
public static class Presets
{
    /// <summary>The colours of real fruit machine buttons, brightest first.</summary>
    public static readonly IReadOnlyList<(string Name, string Hex)> Colors =
    [
        ("Green", "#2ECC40"),
        ("Yellow", "#FFD21F"),
        ("Amber", "#FFB000"),
        ("Orange", "#FF7A1A"),
        ("Red", "#FF3B30"),
        ("Pink", "#FF5CA8"),
        ("Purple", "#B15CFF"),
        ("Blue", "#2D8CFF"),
        ("Cyan", "#22D3EE"),
        ("Lime", "#A3E635"),
        ("White", "#F2F2F2"),
    ];

    public const string Green = "#2ECC40";
    public const string Yellow = "#FFD21F";
    public const string Orange = "#FF7A1A";
    public const string Red = "#FF3B30";
    public const string Blue = "#2D8CFF";
    public const string Cyan = "#22D3EE";
    public const string Purple = "#B15CFF";
    public const string Pink = "#FF5CA8";
    public const string White = "#F2F2F2";
    public const string Amber = "#FFB000";
    public const string Lime = "#A3E635";

    public static readonly IReadOnlyList<ButtonPreset> Buttons =
    [
        // Dutch machines
        new("START", Green, "Space", "NL"),
        new("HOLD 1", Yellow, "D1", "NL"),
        new("HOLD 2", Yellow, "D2", "NL"),
        new("HOLD 3", Yellow, "D3", "NL"),
        new("HOLD 4", Yellow, "D4", "NL"),
        new("HOLD", Yellow, "", "NL"),
        new("HELD", Orange, "H", "NL"),
        new("NEEM METER", Cyan, "N", "NL"),
        new("NEEM CLUB", Purple, "C", "NL"),
        new("UITBETALEN", Red, "U", "NL"),
        new("INZET", Blue, "I", "NL"),
        new("RISICO", Pink, "", "NL"),
        new("WISSEL", Lime, "", "NL"),
        new("STOP", Red, "", "NL"),

        // English / UK machines
        new("COLLECT", Cyan, "", "EN"),
        new("TAKE WIN", Cyan, "", "EN"),
        new("GAMBLE", Pink, "", "EN"),
        new("CANCEL", Red, "", "EN"),
        new("REPEAT", Blue, "", "EN"),
        new("NUDGE 1", Orange, "", "EN"),
        new("NUDGE 2", Orange, "", "EN"),
        new("NUDGE 3", Orange, "", "EN"),
        new("NUDGE 4", Orange, "", "EN"),
        new("HOLD / NUDGE", Yellow, "", "EN"),
        new("SKILL STOP", Lime, "", "EN"),
        new("SERVICE", White, "", "EN"),
    ];

    /// <summary>
    /// What the cabinet buttons are usually called by the key they have (the MSME convention: Start = Space,
    /// Hold 1 = 1 ...), for naming keys from MSME's own wiring file.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> DefaultLabelByKey = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Space"] = "START",
        ["D1"] = "HOLD 1",
        ["D2"] = "HOLD 2",
        ["D3"] = "HOLD 3",
        ["D4"] = "HOLD 4",
        ["H"] = "HELD",
        ["N"] = "NEEM METER",
        ["C"] = "NEEM CLUB",
        ["U"] = "UITBETALEN",
        ["I"] = "INZET",
    };

    public static string ColorForLabel(string label, string fallback)
    {
        var preset = Buttons.FirstOrDefault(b => string.Equals(b.Label, label, StringComparison.OrdinalIgnoreCase));
        return preset?.Color ?? fallback;
    }
}
