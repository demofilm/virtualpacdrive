namespace VirtualPacDrive.Core.Model;

/// <summary>Ready-made profiles, offered on first start and under "New profile".</summary>
public static class Templates
{
    public sealed record Template(string Id, string Title, string Description, Func<Profile> Create);

    public static IReadOnlyList<Template> All { get; } =
    [
        new("nl-msme", "Dutch cabinet - MSME", "HOLD 1-4, HELD, START, INZET, NEEM METER, NEEM CLUB, UITBETALEN. Buttons go to MSME over the controller link.", () => Dutch(InputTarget.MsmeLink, "Dutch cabinet (MSME)")),
        new("nl-keyboard", "Dutch cabinet - keyboard (MFME)", "Same buttons, but pressing a key types the machine's keyboard key (for MFME and other programs).", () => Dutch(InputTarget.Keyboard, "Dutch cabinet (MFME keyboard)")),
        new("wiring", "Wiring test - 32 channels", "All 32 channels numbered 0-31, amber = PacDrive 1, cyan = PacDrive 2. For checking lamps and wiring.", WiringTest),
        new("empty", "Empty", "Nothing on the keys: build your own.", () => Empty("New profile", InputTarget.MsmeLink)),
    ];

    public static Profile Empty(string name, InputTarget target) => new() { Name = name, Target = target };

    /// <summary>
    /// The standard Dutch button panel. The channel numbers are the ones a real PacDrive cabinet has in MSME
    /// (Start 0, Hold 1-4 = 3-6, Held 7, Inzet 11, Neem meter 12, Neem club 13, Uitbetalen 14), so a machine already wired
    /// that way keeps working.
    /// </summary>
    public static Profile Dutch(InputTarget target, string name)
    {
        var profile = new Profile
        {
            Name = name,
            Target = target,
            MatchProcess = target == InputTarget.MsmeLink ? "MSME" : "MFME",
            Description = target == InputTarget.MsmeLink
                ? "In MSME: Configuration > PacDrive Outputs > the panel; give each channel the key shown here (or use 'Write wiring to MSME')."
                : "Keyboard keys are typed into the active program (MFME). Change the keys to the ones your layout uses.",
        };

        void Put(int slot, string label, string color, int channel, string key) =>
            profile.Keys[slot] = new KeyDef { Label = label, Color = color, Channel = channel, Key = key };

        Put(0, "HOLD 1", Presets.Yellow, 3, "D1");
        Put(1, "HOLD 2", Presets.Yellow, 4, "D2");
        Put(2, "HOLD 3", Presets.Yellow, 5, "D3");
        Put(3, "HOLD 4", Presets.Yellow, 6, "D4");
        Put(4, "HELD", Presets.Orange, 7, "H");
        Put(5, "START", Presets.Green, 0, "Space");
        Put(8, "INZET", Presets.Blue, 11, "I");
        Put(9, "NEEM\nMETER", Presets.Cyan, 12, "N");
        Put(10, "NEEM\nCLUB", Presets.Purple, 13, "C");
        Put(11, "UIT-\nBETALEN", Presets.Red, 14, "U");

        profile.Keys[28] = new KeyDef { Label = "VORIG\nPROFIEL", Color = Presets.White, Dim = 12, Action = KeyActionKind.PreviousProfile, Lamp = LampMode.AlwaysOff };
        profile.Keys[29] = new KeyDef { Label = "VOLGEND\nPROFIEL", Color = Presets.White, Dim = 12, Action = KeyActionKind.NextProfile, Lamp = LampMode.AlwaysOff };
        profile.Keys[30] = new KeyDef { Label = "LICHT -", Color = Presets.White, Dim = 12, Action = KeyActionKind.BrightnessDown, Lamp = LampMode.AlwaysOff };
        profile.Keys[31] = new KeyDef { Label = "LICHT +", Color = Presets.White, Dim = 12, Action = KeyActionKind.BrightnessUp, Lamp = LampMode.AlwaysOff };
        return profile.Normalize();
    }

    public static Profile WiringTest()
    {
        var profile = new Profile
        {
            Name = "Wiring test (32 channels)",
            Target = InputTarget.MsmeLink,
            Description = "Key n = channel n. Press a key to send button n to MSME; the key lights when MSME (or MFME) lights that channel.",
        };

        for (int i = 0; i < Profile.SlotCount; i++)
        {
            profile.Keys[i] = new KeyDef
            {
                Label = i.ToString(),
                Color = i < 16 ? Presets.Amber : Presets.Cyan,
                Channel = i,
            };
        }

        return profile.Normalize();
    }

    /// <summary>
    /// Builds a profile from a wiring found in MSME (channel -> key): every wired channel becomes a key, named after the
    /// key it has (Space = START, 1 = HOLD 1 ...), in the order of the channels.
    /// </summary>
    public static Profile FromWiring(IEnumerable<(int Channel, string Key)> wiring, string name, InputTarget target = InputTarget.MsmeLink)
    {
        var profile = new Profile
        {
            Name = name,
            Target = target,
            Description = "Made from the key wiring found in MSME.",
        };

        string[] spare = [Presets.Lime, Presets.Pink, Presets.White, Presets.Amber, Presets.Purple, Presets.Cyan];
        int slot = 0;
        int spareIndex = 0;
        foreach (var (channel, key) in wiring.OrderBy(w => w.Channel).Where(w => w.Channel is >= 0 and < Profile.SlotCount && w.Key.Length > 0))
        {
            if (slot >= Profile.SlotCount)
            {
                break;
            }

            string label = Presets.DefaultLabelByKey.TryGetValue(key, out var known) ? known : DisplayKey(key);
            string color = Presets.ColorForLabel(label, spare[spareIndex++ % spare.Length]);
            profile.Keys[slot++] = new KeyDef { Label = label, Color = color, Channel = channel, Key = key };
        }

        return profile.Normalize();
    }

    /// <summary>"D1" is the key 1; everything else is shown as it is named.</summary>
    public static string DisplayKey(string key) =>
        key.Length == 2 && key[0] == 'D' && char.IsAsciiDigit(key[1]) ? key[1..] : key;
}
