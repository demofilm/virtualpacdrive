using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using VirtualPacDrive.Core.Link;
using VirtualPacDrive.Tests.Support;

namespace VirtualPacDrive.Tests;

public class MsmeFilesTests
{
    // The wiring of a real cabinet, in the format MSME writes (field names and key names as in MSME's PacDriveMapping.json).
    private const string CabinetWiring = """
        [
          {"DeviceKey":"PacDrive:3","Channel":0,"KindIndex":0,"Number":0,"ShortcutKey":"Space"},
          {"DeviceKey":"PacDrive:3","Channel":3,"KindIndex":0,"Number":0,"ShortcutKey":"D1"},
          {"DeviceKey":"PacDrive:3","Channel":4,"KindIndex":0,"Number":0,"ShortcutKey":"D2"},
          {"DeviceKey":"PacDrive:3","Channel":7,"KindIndex":0,"Number":0,"ShortcutKey":"H"},
          {"DeviceKey":"PacDrive:3","Channel":14,"KindIndex":0,"Number":0,"ShortcutKey":"U"},
          {"DeviceKey":"controllerlink:old-panel","Channel":0,"KindIndex":0,"Number":0,"ShortcutKey":"Z"}
        ]
        """;

    [Fact]
    public void Reads_the_controller_panel_settings()
    {
        using var temp = new TempDir();
        File.WriteAllText(temp.Combine("settings.json"), """{"Theme":"Dark","ControllerLinkEnabled":true,"ControllerLinkPort":7455,"ControllerLinkKey":"abc123"}""");
        var found = MsmeFiles.ReadLinkSettings(temp.Path);
        Assert.True(found.SettingsFound);
        Assert.True(found.HasLinkFields);
        Assert.True(found.Enabled);
        Assert.Equal(7455, found.Port);
        Assert.Equal("abc123", found.Key);
    }

    [Fact]
    public void An_msme_without_the_controller_panel_has_no_link_fields()
    {
        using var temp = new TempDir();
        File.WriteAllText(temp.Combine("settings.json"), """{"Theme":"Dark","Volume":0.5}""");
        var found = MsmeFiles.ReadLinkSettings(temp.Path);
        Assert.True(found.SettingsFound);
        Assert.False(found.HasLinkFields);
        Assert.False(found.Enabled);
        Assert.Equal(7440, found.Port);
    }

    [Theory]
    [InlineData("""{"ControllerLinkPort":0}""", 7440)]
    [InlineData("""{"ControllerLinkPort":70000}""", 7440)]
    [InlineData("""{"ControllerLinkPort":"abc"}""", 7440)]
    [InlineData("""{"ControllerLinkPort":7500,}""", 7500)]
    public void Ports_out_of_range_fall_back_to_the_default_and_trailing_commas_are_fine(string json, int port)
    {
        using var temp = new TempDir();
        File.WriteAllText(temp.Combine("settings.json"), json);
        Assert.Equal(port, MsmeFiles.ReadLinkSettings(temp.Path).Port);
    }

    [Fact]
    public void A_file_with_a_byte_order_mark_is_read()
    {
        using var temp = new TempDir();
        File.WriteAllText(temp.Combine("settings.json"), """{"ControllerLinkKey":"bom-key"}""", new UTF8Encoding(true));
        Assert.Equal("bom-key", MsmeFiles.ReadLinkSettings(temp.Path).Key);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{ not json")]
    [InlineData("[1,2,3]")]
    [InlineData("null")]
    public void Missing_or_unreadable_settings_are_not_found_and_never_throw(string? content)
    {
        using var temp = new TempDir();
        if (content is not null)
        {
            File.WriteAllText(temp.Combine("settings.json"), content);
        }

        var found = MsmeFiles.ReadLinkSettings(temp.Path);
        Assert.False(found.SettingsFound);
        Assert.False(found.HasLinkFields);
    }

    [Fact]
    public void A_folder_that_does_not_exist_is_just_not_found()
    {
        using var temp = new TempDir();
        Assert.False(MsmeFiles.ReadLinkSettings(temp.Combine("nope")).SettingsFound);
        Assert.Empty(MsmeFiles.ReadWiring(temp.Combine("nope")));
    }

    [Fact]
    public void Reads_the_wiring_of_the_real_pacdrive_and_of_the_panel_separately()
    {
        using var temp = new TempDir();
        File.WriteAllText(temp.Combine("PacDriveMapping.json"), CabinetWiring);

        Assert.Equal(6, MsmeFiles.ReadWiring(temp.Path).Count);
        Assert.Equal([(0, "Space"), (3, "D1"), (4, "D2"), (7, "H"), (14, "U")], MsmeFiles.PacDriveKeys(temp.Path));
        Assert.Equal([(0, "Z")], MsmeFiles.PanelKeys(temp.Path, "old-panel"));
        Assert.Empty(MsmeFiles.PanelKeys(temp.Path, "other-panel"));
        Assert.Equal("controllerlink:abc", MsmeFiles.DeviceKeyFor("abc"));
    }

    [Fact]
    public void Entries_without_a_key_or_with_wrong_types_are_skipped()
    {
        using var temp = new TempDir();
        File.WriteAllText(temp.Combine("PacDriveMapping.json"), """
            [ {"DeviceKey":"PacDrive:1","Channel":1,"ShortcutKey":""},
              {"DeviceKey":"PacDrive:1","Channel":"x","ShortcutKey":"A"},
              {"DeviceKey":5,"Channel":2,"ShortcutKey":"B"},
              "text",
              {"DeviceKey":"PacDrive:1","Channel":3,"ShortcutKey":"C"} ]
            """);
        Assert.Equal([(3, "C")], MsmeFiles.PacDriveKeys(temp.Path));
    }

    [Fact]
    public void Writing_the_wiring_keeps_other_devices_and_replaces_only_our_panel()
    {
        using var temp = new TempDir();
        string path = temp.Combine("PacDriveMapping.json");
        File.WriteAllText(path, CabinetWiring);

        var result = MsmeFiles.WritePanelWiring(temp.Path, "old-panel", [(5, "D3"), (3, "D1"), (0, "Space")]);

        Assert.True(result.Written);
        Assert.Equal(3, result.Count);
        Assert.Empty(result.Skipped);
        Assert.Equal([(0, "Space"), (3, "D1"), (4, "D2"), (7, "H"), (14, "U")], MsmeFiles.PacDriveKeys(temp.Path));   // the real PacDrive: untouched
        Assert.Equal([(0, "Space"), (3, "D1"), (5, "D3")], MsmeFiles.PanelKeys(temp.Path, "old-panel"));            // ours: replaced, in channel order
        Assert.Equal(8, MsmeFiles.ReadWiring(temp.Path).Count);

        // The file keeps MSME's exact field names.
        var first = JsonNode.Parse(File.ReadAllText(path))!.AsArray().Last()!.AsObject();
        Assert.Equal(["DeviceKey", "Channel", "KindIndex", "Number", "ShortcutKey"], first.Select(p => p.Key).ToArray());
        Assert.Equal("controllerlink:old-panel", first["DeviceKey"]!.GetValue<string>());
    }

    [Fact]
    public void The_original_file_is_saved_once_and_a_backup_every_time()
    {
        using var temp = new TempDir();
        string path = temp.Combine("PacDriveMapping.json");
        File.WriteAllText(path, CabinetWiring);

        var first = MsmeFiles.WritePanelWiring(temp.Path, "p", [(0, "Space")]);
        Assert.Equal(path + ".vpd-backup", first.BackupPath);
        Assert.Equal(CabinetWiring, File.ReadAllText(path + ".vpd-original"));
        Assert.Equal(CabinetWiring, File.ReadAllText(path + ".vpd-backup"));

        string afterFirst = File.ReadAllText(path);
        MsmeFiles.WritePanelWiring(temp.Path, "p", [(1, "D1")]);
        Assert.Equal(CabinetWiring, File.ReadAllText(path + ".vpd-original"));       // still the very first state
        Assert.Equal(afterFirst, File.ReadAllText(path + ".vpd-backup"));            // the state before the second write
    }

    [Fact]
    public void Keys_msme_does_not_allow_are_reported_and_not_written()
    {
        using var temp = new TempDir();
        var result = MsmeFiles.WritePanelWiring(temp.Path, "p", [(0, "Space"), (1, "F5"), (2, "Escape"), (3, "Return"), (4, "Enter"), (5, "F12"), (6, "")]);
        Assert.Equal(1, result.Count);
        Assert.Equal(["channel 1: F5", "channel 2: Escape", "channel 3: Return", "channel 4: Enter", "channel 5: F12", "channel 6: "], result.Skipped);
        Assert.Equal([(0, "Space")], MsmeFiles.PanelKeys(temp.Path, "p"));
    }

    [Fact]
    public void Writing_without_an_existing_file_makes_one_and_no_backup()
    {
        using var temp = new TempDir();
        string folder = temp.Combine("msme-not-yet");
        var result = MsmeFiles.WritePanelWiring(folder, "p", [(0, "Space")]);
        Assert.True(File.Exists(Path.Combine(folder, "PacDriveMapping.json")));
        Assert.Null(result.BackupPath);
        Assert.False(File.Exists(Path.Combine(folder, "PacDriveMapping.json.vpd-original")));
    }

    [Fact]
    public void A_broken_file_is_backed_up_and_replaced()
    {
        using var temp = new TempDir();
        string path = temp.Combine("PacDriveMapping.json");
        File.WriteAllText(path, "{{ broken");
        MsmeFiles.WritePanelWiring(temp.Path, "p", [(0, "Space")]);
        Assert.Equal("{{ broken", File.ReadAllText(path + ".vpd-original"));
        Assert.Equal([(0, "Space")], MsmeFiles.PanelKeys(temp.Path, "p"));
    }

    [Theory]
    [InlineData("Space", true)]
    [InlineData("D1", true)]
    [InlineData("H", true)]
    [InlineData("NumPad1", true)]
    [InlineData("OemComma", true)]
    [InlineData("F1", false)]
    [InlineData("F24", false)]
    [InlineData("Escape", false)]
    [InlineData("escape", false)]
    [InlineData("Return", false)]
    [InlineData("Enter", false)]
    [InlineData("", false)]
    [InlineData("Fn", true)]
    public void Which_keys_msme_accepts_as_a_cabinet_key(string key, bool ok) => Assert.Equal(ok, MsmeFiles.IsKeyMsmeCanUse(key));

    [Fact]
    public void Writing_twice_in_a_row_gives_the_same_result()
    {
        using var temp = new TempDir();
        File.WriteAllText(temp.Combine("PacDriveMapping.json"), CabinetWiring);
        MsmeFiles.WritePanelWiring(temp.Path, "p", [(0, "Space"), (3, "D1")]);
        string once = File.ReadAllText(temp.Combine("PacDriveMapping.json"));
        MsmeFiles.WritePanelWiring(temp.Path, "p", [(0, "Space"), (3, "D1")]);
        Assert.Equal(once, File.ReadAllText(temp.Combine("PacDriveMapping.json")));
        _ = JsonDocument.Parse(once);
    }
}
