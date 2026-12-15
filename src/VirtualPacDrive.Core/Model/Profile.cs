using System.Text.Json;
using System.Text.Json.Serialization;

namespace VirtualPacDrive.Core.Model;

/// <summary>What a deck key press is sent to by default.</summary>
public enum InputTarget
{
    /// <summary>MSME: a key press is sent over MSME Link as "press button n" (or typed, for a key without a link button).</summary>
    MsmeLink,

    /// <summary>Anything else (MFME, ...): the key press is typed on the keyboard.</summary>
    Keyboard,
}

/// <summary>
/// A complete deck layout for one machine (or one program): 32 key slots plus when to switch to it.
/// Stored one file per profile in %AppData%\VirtualPacDrive\profiles.
/// </summary>
public sealed class Profile
{
    public const int SlotCount = 32;
    public const int Columns = 8;
    public const int Rows = 4;

    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Converters = { new JsonStringEnumConverter() },
    };

    public int Version { get; set; } = 1;

    public string Name { get; set; } = "Profile";

    public string Description { get; set; } = "";

    public InputTarget Target { get; set; } = InputTarget.MsmeLink;

    /// <summary>
    /// Switch to this profile automatically when the active window's title contains one of these texts (separated by ';',
    /// not case sensitive), e.g. "Jokers; MFME". Empty = never switch automatically.
    /// </summary>
    public string MatchTitle { get; set; } = "";

    /// <summary>Same, for the program's file name ("MFME"; "MSME Player").</summary>
    public string MatchProcess { get; set; } = "";

    /// <summary>
    /// The machine (layout name as MSME Link reports it) this profile was made for: when MSME loads it, this profile is switched to
    /// (and when there is none, one is made). Empty = not tied to a machine.
    /// </summary>
    public string LinkGame { get; set; } = "";

    /// <summary>Always exactly <see cref="SlotCount"/> entries, null = an empty (black) key.</summary>
    public List<KeyDef?> Keys { get; set; } = EmptySlots();

    public static List<KeyDef?> EmptySlots() => [.. Enumerable.Repeat<KeyDef?>(null, SlotCount)];

    /// <summary>Makes a freshly loaded profile safe to use: right number of slots, sane values.</summary>
    public Profile Normalize()
    {
        Name = string.IsNullOrWhiteSpace(Name) ? "Profile" : Name.Trim();
        Description ??= "";
        MatchTitle ??= "";
        MatchProcess ??= "";
        LinkGame ??= "";
        Keys ??= EmptySlots();
        while (Keys.Count < SlotCount)
        {
            Keys.Add(null);
        }

        if (Keys.Count > SlotCount)
        {
            Keys.RemoveRange(SlotCount, Keys.Count - SlotCount);
        }

        foreach (var key in Keys.OfType<KeyDef>())
        {
            key.Label ??= "";
            key.Key ??= "";
            key.Color = Rgb.TryParse(key.Color, out var c) ? c.ToHex() : "#FFD21F";
            key.TextColor = Rgb.TryParse(key.TextColor, out var t) ? t.ToHex() : "";
            key.TargetProfile ??= "";
            key.LinkAction ??= "";
            key.LinkButton = Math.Max(-1, key.LinkButton);
            key.LinkLamp = Math.Max(-1, key.LinkLamp);
            key.Dim = Math.Clamp(key.Dim, 0, 100);
            key.PulseMs = Math.Clamp(key.PulseMs, 10, 5000);
            key.Channel = Math.Clamp(key.Channel, -1, 255);
        }

        return this;
    }

    public Profile Clone()
    {
        var copy = (Profile)MemberwiseClone();
        copy.Keys = [.. Keys.Select(k => k?.Clone())];
        return copy;
    }

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static Profile FromJson(string json) =>
        (JsonSerializer.Deserialize<Profile>(json, Json) ?? throw new JsonException("empty profile")).Normalize();

    /// <summary>The slot (position) of the key that uses <paramref name="channel"/>, or -1.</summary>
    public int SlotOfChannel(int channel)
    {
        for (int i = 0; i < Keys.Count; i++)
        {
            if (Keys[i] is { } k && k.Channel == channel)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Does this profile ask to be switched to for this window?</summary>
    public bool Matches(string? windowTitle, string? processName)
    {
        bool byTitle = Split(MatchTitle).Any(t => windowTitle?.Contains(t, StringComparison.OrdinalIgnoreCase) == true);
        bool byProcess = Split(MatchProcess).Any(p => processName?.Contains(p, StringComparison.OrdinalIgnoreCase) == true);
        bool hasTitle = Split(MatchTitle).Any();
        bool hasProcess = Split(MatchProcess).Any();
        if (!hasTitle && !hasProcess)
        {
            return false;
        }

        // Both given: both must fit. One given: that one.
        return (!hasTitle || byTitle) && (!hasProcess || byProcess);
    }

    private static IEnumerable<string> Split(string? text) =>
        (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
