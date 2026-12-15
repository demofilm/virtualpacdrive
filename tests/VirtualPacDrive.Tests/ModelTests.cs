using System.Text.Json;
using VirtualPacDrive.Core.Config;
using VirtualPacDrive.Core.Input;
using VirtualPacDrive.Core.Model;
using VirtualPacDrive.Tests.Support;

namespace VirtualPacDrive.Tests;

public class RgbTests
{
    [Theory]
    [InlineData("#FFD21F", 255, 210, 31)]
    [InlineData("ffd21f", 255, 210, 31)]
    [InlineData("#abc", 170, 187, 204)]
    [InlineData("  #000000 ", 0, 0, 0)]
    public void Parses_the_hex_forms(string text, int r, int g, int b)
    {
        Assert.True(Rgb.TryParse(text, out var color));
        Assert.Equal(new Rgb((byte)r, (byte)g, (byte)b), color);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("#12")]
    [InlineData("#GGGGGG")]
    [InlineData("#1234567")]
    [InlineData("red")]
    public void Refuses_what_is_no_colour(string? text) => Assert.False(Rgb.TryParse(text, out _));

    [Fact]
    public void Hex_roundtrip_and_maths()
    {
        var yellow = new Rgb(255, 210, 31);
        Assert.Equal("#FFD21F", yellow.ToHex());
        Assert.Equal(Rgb.Black, yellow.Scale(0));
        Assert.Equal(yellow, yellow.Scale(1));
        Assert.Equal(Rgb.White, yellow.Mix(Rgb.White, 1));
        Assert.Equal(yellow, yellow.Mix(Rgb.White, 0));
        Assert.True(Rgb.White.Luminance > 0.99 && Rgb.Black.Luminance < 0.01);
        Assert.Equal(new Rgb(1, 2, 3), Rgb.Parse("nonsense", new Rgb(1, 2, 3)));
    }
}

public class KeyTableTests
{
    [Theory]
    [InlineData("Space", 0x20)]
    [InlineData("D1", 0x31)]
    [InlineData("D0", 0x30)]
    [InlineData("H", 0x48)]
    [InlineData("h", 0x48)]
    [InlineData("NumPad3", 0x63)]
    [InlineData("F5", 0x74)]
    [InlineData("F24", 0x87)]
    [InlineData("Return", 0x0D)]
    [InlineData("Enter", 0x0D)]
    [InlineData("OemComma", 0xBC)]
    [InlineData("Oem1", 0xBA)]
    [InlineData("OemSemicolon", 0xBA)]
    [InlineData("PageUp", 0x21)]
    [InlineData("Prior", 0x21)]
    [InlineData("LeftCtrl", 0xA2)]
    [InlineData("Add", 0x6B)]
    public void Maps_the_names_msme_writes_to_virtual_keys(string name, int expected)
    {
        Assert.True(KeyTable.TryGetVirtualKey(name, out ushort vk));
        Assert.Equal(expected, vk);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("Banana")]
    [InlineData("D10")]
    [InlineData("F25")]
    public void Unknown_names_are_not_keys(string name) => Assert.False(KeyTable.IsKnown(name));

    [Fact]
    public void Every_letter_digit_and_function_key_exists()
    {
        for (char c = 'A'; c <= 'Z'; c++)
        {
            Assert.True(KeyTable.IsKnown(c.ToString()), c.ToString());
        }

        for (int i = 0; i <= 9; i++)
        {
            Assert.True(KeyTable.IsKnown($"D{i}") && KeyTable.IsKnown($"NumPad{i}"), i.ToString());
        }

        for (int i = 1; i <= 24; i++)
        {
            Assert.True(KeyTable.IsKnown($"F{i}"), $"F{i}");
        }
    }

    [Theory]
    [InlineData("D1", "1")]
    [InlineData("Space", "Space")]
    [InlineData("Return", "Enter")]
    [InlineData("NumPad7", "Num 7")]
    [InlineData("OemComma", ",")]
    [InlineData("H", "H")]
    [InlineData("", "")]
    public void Shows_names_the_way_a_player_reads_them(string name, string shown) => Assert.Equal(shown, KeyTable.DisplayName(name));

    [Fact]
    public void Describes_modifiers_in_a_fixed_order() =>
        Assert.Equal("Ctrl+Alt+Shift+1", KeyTable.Describe("D1", KeyModifiers.Shift | KeyModifiers.Ctrl | KeyModifiers.Alt));

    [Theory]
    [InlineData("Left", true)]
    [InlineData("Delete", true)]
    [InlineData("RightCtrl", true)]
    [InlineData("Space", false)]
    [InlineData("A", false)]
    public void Knows_the_extended_keys(string name, bool extended)
    {
        Assert.True(KeyTable.TryGetVirtualKey(name, out ushort vk));
        Assert.Equal(extended, KeyTable.IsExtended(vk));
    }
}

public class ProfileTests
{
    [Fact]
    public void Roundtrips_through_json_with_names_for_the_enums()
    {
        var original = Templates.Dutch(InputTarget.Keyboard, "Mine");
        original.Keys[0]!.Mode = PressMode.Pulse;
        original.Keys[0]!.Modifiers = KeyModifiers.Ctrl | KeyModifiers.Shift;
        string json = original.ToJson();

        Assert.Contains("\"Keyboard\"", json);
        Assert.Contains("\"Pulse\"", json);
        Assert.DoesNotContain("\"Target\": 1", json);

        var copy = Profile.FromJson(json);
        Assert.Equal(original.Name, copy.Name);
        Assert.Equal(InputTarget.Keyboard, copy.Target);
        Assert.Equal(Profile.SlotCount, copy.Keys.Count);
        for (int i = 0; i < Profile.SlotCount; i++)
        {
            Assert.Equal(original.Keys[i] is null, copy.Keys[i] is null);
            if (original.Keys[i] is { } a)
            {
                var b = copy.Keys[i]!;
                Assert.Equal((a.Label, a.Color, a.Channel, a.Key, a.Mode, a.Modifiers, a.Action, a.Dim, a.Lamp),
                    (b.Label, b.Color, b.Channel, b.Key, b.Mode, b.Modifiers, b.Action, b.Dim, b.Lamp));
            }
        }
    }

    [Fact]
    public void Normalize_repairs_a_hand_edited_file()
    {
        var profile = new Profile { Name = "  ", Keys = [new KeyDef { Color = "banana", Dim = 500, PulseMs = 1, Channel = 9999, TextColor = "zzz" }] };
        profile.Normalize();

        Assert.Equal("Profile", profile.Name);
        Assert.Equal(Profile.SlotCount, profile.Keys.Count);
        var key = profile.Keys[0]!;
        Assert.Equal("#FFD21F", key.Color);
        Assert.Equal("", key.TextColor);
        Assert.Equal(100, key.Dim);
        Assert.Equal(10, key.PulseMs);
        Assert.Equal(255, key.Channel);
    }

    [Fact]
    public void Too_many_slots_are_cut_off()
    {
        var profile = new Profile { Keys = [.. Enumerable.Repeat<KeyDef?>(new KeyDef(), 50)] };
        Assert.Equal(Profile.SlotCount, profile.Normalize().Keys.Count);
    }

    [Fact]
    public void Reads_json_from_other_tools_leniently()
    {
        const string json = """{ "name": "Hand made", "target": "keyboard", "keys": [ { "label": "GO", "color": "#00ff00", "key": "Space" } ] }""";
        var profile = Profile.FromJson(json);
        Assert.Equal("Hand made", profile.Name);
        Assert.Equal(InputTarget.Keyboard, profile.Target);
        Assert.Equal("GO", profile.Keys[0]!.Label);
        Assert.Equal("#00FF00", profile.Keys[0]!.Color);
        Assert.Equal(Profile.SlotCount, profile.Keys.Count);
    }

    [Fact]
    public void Garbage_is_a_json_exception() => Assert.ThrowsAny<JsonException>(() => Profile.FromJson("not json"));

    [Fact]
    public void Clone_is_deep()
    {
        var original = Templates.Dutch(InputTarget.MsmeLink, "A");
        var copy = original.Clone();
        copy.Keys[0]!.Label = "CHANGED";
        copy.Name = "B";
        Assert.Equal("HOLD 1", original.Keys[0]!.Label);
        Assert.Equal("A", original.Name);
    }

    [Theory]
    [InlineData("Jokers; MFME", "", "MFME - Jokers Wild", "other", true)]
    [InlineData("Jokers", "", "mfme - JOKERS wild", "other", true)]
    [InlineData("Jokers", "", "Notepad", "other", false)]
    [InlineData("", "mfme", "anything", "MFME64", true)]
    [InlineData("", "mfme", "anything", "notepad", false)]
    [InlineData("Jokers", "mfme", "Jokers", "notepad", false)]
    [InlineData("Jokers", "mfme", "Jokers", "MFME", true)]
    [InlineData("", "", "Jokers", "MFME", false)]
    public void Matches_windows(string title, string process, string windowTitle, string windowProcess, bool expected) =>
        Assert.Equal(expected, new Profile { MatchTitle = title, MatchProcess = process }.Matches(windowTitle, windowProcess));

    [Fact]
    public void Finds_the_slot_of_a_channel()
    {
        var profile = Templates.Dutch(InputTarget.MsmeLink, "A");
        Assert.Equal(5, profile.SlotOfChannel(0));        // START is in slot 5 but is channel 0
        Assert.Equal(0, profile.SlotOfChannel(3));
        Assert.Equal(-1, profile.SlotOfChannel(31));
    }
}

public class KeyDefTests
{
    [Fact]
    public void A_fresh_key_is_blank_until_it_has_something()
    {
        Assert.True(new KeyDef().IsBlank);
        Assert.False(new KeyDef { Label = "X" }.IsBlank);
        Assert.False(new KeyDef { Channel = 0 }.IsBlank);
        Assert.False(new KeyDef { Key = "A" }.IsBlank);
        Assert.False(new KeyDef { Action = KeyActionKind.NextProfile }.IsBlank);
        Assert.False(new KeyDef { Lamp = LampMode.AlwaysOn }.IsBlank);
        Assert.True(new KeyDef { Action = KeyActionKind.None }.IsBlank);
    }
}

public class TemplateTests
{
    [Fact]
    public void Dutch_cabinet_has_all_the_named_buttons_with_the_msme_channels()
    {
        var profile = Templates.Dutch(InputTarget.MsmeLink, "x");
        KeyDef Find(string label) => profile.Keys.OfType<KeyDef>().Single(k => k.Label.Replace("\n", " ").Replace("- ", "") == label);

        Assert.Equal((3, "D1"), (Find("HOLD 1").Channel, Find("HOLD 1").Key));
        Assert.Equal((4, "D2"), (Find("HOLD 2").Channel, Find("HOLD 2").Key));
        Assert.Equal((5, "D3"), (Find("HOLD 3").Channel, Find("HOLD 3").Key));
        Assert.Equal((6, "D4"), (Find("HOLD 4").Channel, Find("HOLD 4").Key));
        Assert.Equal((7, "H"), (Find("HELD").Channel, Find("HELD").Key));
        Assert.Equal((0, "Space"), (Find("START").Channel, Find("START").Key));
        Assert.Equal((11, "I"), (Find("INZET").Channel, Find("INZET").Key));
        Assert.Equal((12, "N"), (Find("NEEM METER").Channel, Find("NEEM METER").Key));
        Assert.Equal((13, "C"), (Find("NEEM CLUB").Channel, Find("NEEM CLUB").Key));
        Assert.Equal((14, "U"), (Find("UITBETALEN").Channel, Find("UITBETALEN").Key));
    }

    [Fact]
    public void Every_template_is_valid_and_every_key_a_player_can_press_is_a_known_key()
    {
        foreach (var template in Templates.All)
        {
            var profile = template.Create();
            Assert.Equal(Profile.SlotCount, profile.Keys.Count);
            foreach (var key in profile.Keys.OfType<KeyDef>())
            {
                Assert.True(Rgb.TryParse(key.Color, out _), $"{template.Id}: colour of {key.Label}");
                if (key.Key.Length > 0)
                {
                    Assert.True(KeyTable.IsKnown(key.Key), $"{template.Id}: key {key.Key} of {key.Label}");
                    Assert.True(MsmeKeyOk(key.Key), $"{template.Id}: MSME cannot use {key.Key}");
                }
            }

            var channels = profile.Keys.OfType<KeyDef>().Where(k => k.Channel >= 0).Select(k => k.Channel).ToList();
            Assert.Equal(channels.Count, channels.Distinct().Count());
        }
    }

    private static bool MsmeKeyOk(string key) => VirtualPacDrive.Core.Link.MsmeFiles.IsKeyMsmeCanUse(key);

    [Fact]
    public void Dutch_templates_switch_by_themselves_to_the_right_program()
    {
        Assert.True(Templates.Dutch(InputTarget.MsmeLink, "a").Matches("MSME Player", "MSME.Player"));
        Assert.False(Templates.Dutch(InputTarget.MsmeLink, "a").Matches("MFME", "MFME"));
        Assert.True(Templates.Dutch(InputTarget.Keyboard, "a").Matches("Jokers Wild", "MFME"));
    }

    [Fact]
    public void Wiring_test_numbers_all_32_channels()
    {
        var profile = Templates.WiringTest();
        Assert.Equal(Enumerable.Range(0, 32), profile.Keys.Select(k => k!.Channel));
        Assert.All(profile.Keys, k => Assert.Equal(k!.Channel.ToString(), k.Label));
    }

    [Fact]
    public void Wiring_from_the_msme_files_names_the_buttons_like_a_cabinet()
    {
        // The wiring of a real Dutch cabinet as MSME stores it.
        (int, string)[] wiring = [(0, "Space"), (3, "D1"), (4, "D2"), (5, "D3"), (6, "D4"), (7, "H"), (8, "W"), (9, "R"), (10, "S"), (11, "I"), (12, "N"), (13, "C"), (14, "U")];
        var profile = Templates.FromWiring(wiring, "mine");

        var labels = profile.Keys.OfType<KeyDef>().Select(k => k.Label).ToList();
        Assert.Equal(["START", "HOLD 1", "HOLD 2", "HOLD 3", "HOLD 4", "HELD", "W", "R", "S", "INZET", "NEEM METER", "NEEM CLUB", "UITBETALEN"], labels);
        Assert.Equal(Presets.Green, profile.Keys[0]!.Color);            // START is green
        Assert.Equal(Presets.Red, profile.Keys[12]!.Color);             // UITBETALEN is red
        Assert.Equal(wiring.Select(w => w.Item1), profile.Keys.OfType<KeyDef>().Select(k => k.Channel));
        Assert.Equal(wiring.Select(w => w.Item2), profile.Keys.OfType<KeyDef>().Select(k => k.Key));
    }

    [Fact]
    public void Presets_have_the_names_a_fruit_machine_player_expects()
    {
        string[] needed = ["START", "HOLD 1", "HOLD 2", "HOLD 3", "HOLD 4", "HELD", "NEEM CLUB", "NEEM METER", "UITBETALEN", "INZET"];
        foreach (string label in needed)
        {
            Assert.Contains(Presets.Buttons, b => b.Label == label);
        }

        Assert.All(Presets.Buttons, b => Assert.True(Rgb.TryParse(b.Color, out _), b.Label));
        Assert.All(Presets.Buttons.Where(b => b.Key.Length > 0), b => Assert.True(KeyTable.IsKnown(b.Key), b.Label));
        Assert.Equal(Presets.Red, Presets.ColorForLabel("uitbetalen", "#000000"));
        Assert.Equal("#123456", Presets.ColorForLabel("UNKNOWN", "#123456"));
    }
}

public class ProfileStoreTests
{
    [Fact]
    public void Saves_loads_renames_and_deletes()
    {
        using var temp = new TempDir();
        var store = new ProfileStore(temp.Combine("profiles"));
        Assert.Empty(store.LoadAll());

        var a = Templates.Dutch(InputTarget.MsmeLink, "Cabinet A");
        store.Save(a);
        store.Save(Templates.WiringTest());
        Assert.Equal(["Cabinet A", "Wiring test (32 channels)"], store.Names());
        Assert.Equal("HOLD 1", store.Load("cabinet a")!.Keys[0]!.Label);   // names are not case sensitive

        store.Rename("Cabinet A", "Cabinet B");
        Assert.Null(store.Load("Cabinet A"));
        Assert.NotNull(store.Load("Cabinet B"));
        Assert.Equal(2, Directory.GetFiles(store.Folder, "*.json").Length);

        Assert.True(store.Delete("Cabinet B"));
        Assert.False(store.Delete("Cabinet B"));
        Assert.Single(store.LoadAll());
    }

    [Fact]
    public void Rename_to_a_taken_name_is_refused_and_changes_nothing()
    {
        using var temp = new TempDir();
        var store = new ProfileStore(temp.Path);
        store.Save(new Profile { Name = "One" });
        store.Save(new Profile { Name = "Two" });
        Assert.Throws<InvalidOperationException>(() => store.Rename("One", "two"));
        Assert.Equal(["One", "Two"], store.Names());
    }

    [Fact]
    public void Unique_names_count_up()
    {
        using var temp = new TempDir();
        var store = new ProfileStore(temp.Path);
        Assert.Equal("Jokers", store.UniqueName("Jokers"));
        store.Save(new Profile { Name = "Jokers" });
        Assert.Equal("Jokers (2)", store.UniqueName("Jokers"));
        store.Save(new Profile { Name = "Jokers (2)" });
        Assert.Equal("jokers (3)", store.UniqueName("jokers"));   // taken whatever the case, shown as typed
    }

    [Fact]
    public void A_broken_file_is_skipped_not_fatal()
    {
        using var temp = new TempDir();
        var store = new ProfileStore(temp.Path);
        store.Save(new Profile { Name = "Good" });
        File.WriteAllText(temp.Combine("bad.json"), "{ this is not json");
        File.WriteAllText(temp.Combine("empty.json"), "");
        Assert.Equal(["Good"], store.Names());
    }

    [Fact]
    public void Names_that_are_not_file_names_are_made_safe()
    {
        using var temp = new TempDir();
        var store = new ProfileStore(temp.Path);
        store.Save(new Profile { Name = "A/B: C?" });
        Assert.Equal("A/B: C?", store.Load("A/B: C?")!.Name);
        Assert.Single(Directory.GetFiles(temp.Path, "*.json"));
        Assert.Equal("profile", ProfileStore.FileNameFor("..."));
    }

    [Fact]
    public void Import_and_export_keep_the_content_and_never_overwrite()
    {
        using var temp = new TempDir();
        var store = new ProfileStore(temp.Combine("p"));
        var original = Templates.Dutch(InputTarget.Keyboard, "Shared");
        store.Save(original);

        string file = temp.Combine("shared.json");
        store.Export(original, file);
        var imported = store.Import(file);

        Assert.Equal("Shared (2)", imported.Name);
        Assert.Equal(2, store.LoadAll().Count);
        Assert.Equal(original.Keys[8]!.Label, imported.Keys[8]!.Label);
    }

    [Fact]
    public void Defaults_are_only_made_in_an_empty_folder()
    {
        using var temp = new TempDir();
        var store = new ProfileStore(temp.Path);
        store.EnsureDefaults();
        int first = store.LoadAll().Count;
        Assert.True(first >= 3);
        Assert.DoesNotContain("New profile", store.Names());

        store.Delete(store.Names()[0]);
        store.EnsureDefaults();
        Assert.Equal(first - 1, store.LoadAll().Count);   // not refilled: the user removed one on purpose
    }
}

public class AppConfigTests
{
    [Fact]
    public void Roundtrips_and_normalizes()
    {
        using var temp = new TempDir();
        string path = temp.Combine("config.json");
        var config = new AppConfig { LinkPort = 99999, Brightness = 1000, VirtualDevices = 0, Language = " NL " };
        config.Save(path);

        var loaded = AppConfig.Load(path);
        Assert.Equal(0, loaded.LinkPort);                // out of range: automatic
        Assert.Equal(100, loaded.Brightness);
        Assert.Equal(1, loaded.VirtualDevices);
        Assert.Equal("nl", loaded.Language);
    }

    [Fact]
    public void A_missing_or_broken_file_gives_defaults()
    {
        using var temp = new TempDir();
        Assert.Equal(0, AppConfig.Load(temp.Combine("nothing.json")).LinkPort);

        string broken = temp.Combine("broken.json");
        File.WriteAllText(broken, "{{{{");
        var config = AppConfig.Load(broken);
        Assert.True(config.LinkEnabled);         // MSME Link is the way; the USB route is the alternative for older MSME
        Assert.False(config.UsbEnabled);
        Assert.True(config.LinkAutoProfile);
        Assert.Equal("3,4", config.UsbSerials);
        Assert.Equal(3240, config.UsbPort);
        Assert.True(config.OnlySendKeysToTargets);
    }

    [Fact]
    public void Safe_defaults_for_a_first_start()
    {
        var config = new AppConfig();
        Assert.True(config.OnlySendKeysToTargets);       // never type into other programs by accident
        Assert.Equal("mfme;msme", config.KeyTargets);
        Assert.Equal(2, config.VirtualDevices);          // two PacDrives of 16 = 32 keys
        Assert.True(config.KeyboardWhenLinkDown);
        Assert.False(config.StartWithWindows);
    }

    [Fact]
    public void Writes_the_shim_ini_where_the_dll_reads_it()
    {
        using var temp = new TempDir();
        string old = Environment.GetEnvironmentVariable("VIRTUAL_PACDRIVE_HOME") ?? "";
        Environment.SetEnvironmentVariable("VIRTUAL_PACDRIVE_HOME", temp.Path);
        try
        {
            new AppConfig { VirtualDevices = 3 }.WriteShimIni();
            string ini = File.ReadAllText(Path.Combine(temp.Path, "shim.ini"));
            Assert.Contains("[shim]", ini);
            Assert.Contains("devices=3", ini);
        }
        finally
        {
            Environment.SetEnvironmentVariable("VIRTUAL_PACDRIVE_HOME", old.Length == 0 ? null : old);
        }
    }
}
