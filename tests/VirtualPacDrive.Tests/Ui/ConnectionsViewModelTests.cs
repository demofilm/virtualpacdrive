using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json.Nodes;
using VirtualPacDrive.Core.Input;
using VirtualPacDrive.Core.Link;
using VirtualPacDrive.Core.Mfme;
using VirtualPacDrive.Core.Model;
using VirtualPacDrive.Tests.Support;
using VirtualPacDrive.UI.Localization;
using VirtualPacDrive.UI.ViewModels;

namespace VirtualPacDrive.Tests.Ui;

/// <summary>The Connections page: MSME's wiring and settings, the MFME folder with its replacement DLL, the keyboard rules.</summary>
public class ConnectionsViewModelTests
{
    // The wiring of the user's own cabinet as MSME stores it (PacDrive:3), plus an entry of another device.
    private const string CabinetWiring = """
        [
          {"DeviceKey":"PacDrive:3","Channel":0,"KindIndex":0,"Number":0,"ShortcutKey":"Space"},
          {"DeviceKey":"PacDrive:3","Channel":3,"KindIndex":0,"Number":0,"ShortcutKey":"D1"},
          {"DeviceKey":"PacDrive:3","Channel":4,"KindIndex":0,"Number":0,"ShortcutKey":"D2"},
          {"DeviceKey":"PacDrive:3","Channel":5,"KindIndex":0,"Number":0,"ShortcutKey":"D3"},
          {"DeviceKey":"PacDrive:3","Channel":6,"KindIndex":0,"Number":0,"ShortcutKey":"D4"},
          {"DeviceKey":"PacDrive:3","Channel":7,"KindIndex":0,"Number":0,"ShortcutKey":"H"},
          {"DeviceKey":"PacDrive:3","Channel":8,"KindIndex":0,"Number":0,"ShortcutKey":"W"},
          {"DeviceKey":"PacDrive:3","Channel":9,"KindIndex":0,"Number":0,"ShortcutKey":"R"},
          {"DeviceKey":"PacDrive:3","Channel":10,"KindIndex":0,"Number":0,"ShortcutKey":"S"},
          {"DeviceKey":"PacDrive:3","Channel":11,"KindIndex":0,"Number":0,"ShortcutKey":"I"},
          {"DeviceKey":"PacDrive:3","Channel":12,"KindIndex":0,"Number":0,"ShortcutKey":"N"},
          {"DeviceKey":"PacDrive:3","Channel":13,"KindIndex":0,"Number":0,"ShortcutKey":"C"},
          {"DeviceKey":"PacDrive:3","Channel":14,"KindIndex":0,"Number":0,"ShortcutKey":"U"},
          {"DeviceKey":"controllerlink:old-panel","Channel":1,"KindIndex":0,"Number":0,"ShortcutKey":"Q"}
        ]
        """;

    private static string MsmeFolder(UiHarness ui)
    {
        Directory.CreateDirectory(ui.Config.MsmeFolder);
        return ui.Config.MsmeFolder;
    }

    [Fact]
    public void The_wiring_of_a_profile_is_channel_and_key_without_modifiers_and_without_doubles()
    {
        var profile = Templates.Dutch(InputTarget.MsmeLink, "x");
        var wiring = ConnectionsViewModel.WiringOf(profile);
        Assert.Equal(
            [(0, "Space"), (3, "D1"), (4, "D2"), (5, "D3"), (6, "D4"), (7, "H"), (11, "I"), (12, "N"), (13, "C"), (14, "U")],
            wiring);

        profile.Keys[16] = new KeyDef { Label = "CTRL", Channel = 20, Key = "A", Modifiers = KeyModifiers.Ctrl };          // MSME has no modifiers
        profile.Keys[17] = new KeyDef { Label = "KEYB", Channel = 21, Key = "B", Action = KeyActionKind.Keyboard };       // never a panel button
        profile.Keys[18] = new KeyDef { Label = "BTN", Channel = 22, Key = "E", Action = KeyActionKind.PanelButton };
        profile.Keys[19] = new KeyDef { Label = "DOUBLE", Channel = 3, Key = "Z" };                                      // channel 3 is HOLD 1's
        profile.Keys[20] = new KeyDef { Label = "NOCH", Channel = -1, Key = "Y" };
        profile.Keys[21] = new KeyDef { Label = "NOKEY", Channel = 23 };
        wiring = ConnectionsViewModel.WiringOf(profile);
        Assert.DoesNotContain(wiring, w => w.Channel is 20 or 21 or 23);
        Assert.Contains((22, "E"), wiring);
        Assert.Contains((3, "D1"), wiring);
        Assert.DoesNotContain((3, "Z"), wiring);
        Assert.Equal(wiring.OrderBy(w => w.Channel).ToList(), wiring);
    }

    [Fact]
    public void The_page_says_how_msme_link_stands()
    {
        Ui.Run(() =>
        {
            // MSME is not there: the page says what to look at in MSME.
            using var ui = new UiHarness(configure: c => { c.LinkEnabled = true; c.LinkPort = Net.FreePort(); });
            var conn = ui.Main.Connections;
            Wait.For("searching", () => ui.Panel.Link.Status == LinkStatus.Searching);
            conn.Refresh(force: true);
            Assert.Contains(conn.LinkText, new[] { Loc.T("conn.link.searching"), Loc.T("conn.link.searching.running") });
            Assert.Equal(Loc.T("conn.link.notpaired"), conn.MsmeInfo);
            Assert.False(conn.LinkPaired);

            conn.LinkEnabled = false;
            conn.ApplyNow();
            conn.Refresh(force: true);
            Assert.Equal(Loc.T("conn.link.off"), conn.LinkText);
        });
    }

    [Fact]
    public void The_msme_status_follows_the_virtual_usb_pacdrives()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness(withUsb: true);
            var conn = ui.Main.Connections;

            // Driver not installed: the page says so and offers the install button.
            conn.Refresh(force: true);
            Assert.True(conn.DriverMissing);
            Assert.True(conn.MsmeStatus.IsBad);
            Assert.Equal(Loc.T("status.msme.usb.nodriver"), conn.MsmeStatus.Text);

            // Driver there, nothing plugged in yet.
            ui.Engine.UsbTool!.Installed = true;
            conn.Refresh(force: true);
            Assert.False(conn.DriverMissing);
            Assert.True(conn.MsmeStatus.IsWarn);
            Assert.Contains("PacDrive:3", conn.UsbText);
            Assert.Contains("PacDrive:4", conn.UsbText);
            Assert.Contains(Loc.T("conn.usb.state.unplugged"), conn.UsbText);

            // Switched off.
            ui.Config.UsbEnabled = false;
            ui.Panel.ApplyConfig();
            conn.Refresh(force: true);
            Assert.True(conn.MsmeStatus.IsOff);
            Assert.Equal(Loc.T("conn.usb.off"), conn.UsbText);
        });
    }

    [Fact]
    public void Plug_in_now_attaches_both_boards()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness(withUsb: true);
            ui.Engine.UsbTool!.Installed = true;
            var conn = ui.Main.Connections;

            conn.AttachUsbCommand.Execute(null);
            Wait.For("attach calls", () => ui.Engine.UsbTool.Calls.Count(c => c.StartsWith("attach")) >= 2);
            Assert.Contains(ui.Engine.UsbTool.Calls, c => c.EndsWith("1-1"));
            Assert.Contains(ui.Engine.UsbTool.Calls, c => c.EndsWith("1-2"));
        });
    }

    [Fact]
    public void Write_wiring_files_the_keys_under_the_virtual_pacdrives_serial_numbers()
    {
        Ui.RunAsync(async () =>
        {
            using var ui = new UiHarness(withUsb: true);
            ui.Config.UsbSerials = "3,4";
            ui.Panel.ApplyConfig();
            string folder = MsmeFolder(ui);
            string mapping = MsmeFiles.MappingPath(folder);
            File.WriteAllText(mapping, CabinetWiring);

            var profile = ui.Panel.ActiveProfile.Clone();
            profile.Keys[16] = new KeyDef { Label = "X", Channel = 17, Key = "X" };      // second board, output 1
            ui.Panel.Update(profile);

            ui.Platform.Confirm = true;
            await ((AsyncCommand)ui.Main.Connections.WriteWiringCommand).RunAsync();
            Assert.Contains("PacDrive:3", ui.Platform.Confirmations[^1]);
            Assert.Contains("PacDrive:4", ui.Platform.Confirmations[^1]);

            var wires = MsmeFiles.ReadWiring(folder);
            Assert.Contains(wires, w => w.DeviceKey == "PacDrive:3" && w.Channel == 0 && w.ShortcutKey == "Space");
            Assert.Contains(wires, w => w.DeviceKey == "PacDrive:4" && w.Channel == 1 && w.ShortcutKey == "X");
            Assert.DoesNotContain(wires, w => w.DeviceKey == "PacDrive:3" && w.Channel > 15);
            Assert.Contains(wires, w => w.DeviceKey.StartsWith("controllerlink:"));    // other devices stay
            Assert.True(File.Exists(mapping + ".vpd-backup"));
        });
    }

    [Fact]
    public void A_profile_can_be_made_from_the_wiring_of_the_boards_with_our_serial_numbers()
    {
        Ui.RunAsync(async () =>
        {
            using var ui = new UiHarness(withUsb: true);
            string folder = MsmeFolder(ui);
            File.WriteAllText(MsmeFiles.MappingPath(folder), """
                [
                  {"DeviceKey":"PacDrive:9","Channel":2,"KindIndex":0,"Number":0,"ShortcutKey":"Q"},
                  {"DeviceKey":"PacDrive:3","Channel":0,"KindIndex":0,"Number":0,"ShortcutKey":"Space"},
                  {"DeviceKey":"PacDrive:4","Channel":1,"KindIndex":0,"Number":0,"ShortcutKey":"B"}
                ]
                """);
            await ((AsyncCommand)ui.Main.Connections.ProfileFromWiringCommand).RunAsync();
            var keys = ui.Panel.ActiveProfile.Keys.OfType<KeyDef>().ToList();
            Assert.Contains(keys, k => k.Channel == 0 && k.Key == "Space");
            Assert.Contains(keys, k => k.Channel == 17 && k.Key == "B");      // board 2, output 1
            Assert.DoesNotContain(keys, k => k.Key == "Q");                   // some other board
        });
    }

    [Fact]
    public void The_driver_install_button_asks_first_and_runs_the_installer_elevated()
    {
        Ui.RunAsync(async () =>
        {
            string drivers = Path.Combine(Path.GetTempPath(), "vpd-drivers-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(drivers);
            try
            {
                using var ui = new UiHarness(withUsb: true);
                var conn = ui.Main.Connections;

                // No installer in this copy of the program: it says where to get the driver.
                VirtualPacDrive.Core.UsbIp.UsbIpTool.DriversFolder = drivers;
                await ((AsyncCommand)conn.InstallDriverCommand).RunAsync();
                Assert.Equal(Loc.T("conn.usb.install.missing"), ui.Platform.LastMessage);
                Assert.Empty(ui.Platform.Elevated);

                File.WriteAllBytes(Path.Combine(drivers, "USBip-0.9.8.1-x64.exe"), [0]);

                ui.Platform.Confirm = false;
                await ((AsyncCommand)conn.InstallDriverCommand).RunAsync();
                Assert.Empty(ui.Platform.Elevated);

                ui.Platform.Confirm = true;
                ui.Platform.ElevatedResult = -1;
                await ((AsyncCommand)conn.InstallDriverCommand).RunAsync();
                Assert.Equal(["--install-usbip-driver"], ui.Platform.Elevated);
                Assert.Equal(Loc.T("conn.usb.install.refused"), ui.Platform.LastMessage);

                ui.Platform.ElevatedResult = 1;
                await ((AsyncCommand)conn.InstallDriverCommand).RunAsync();
                Assert.Equal(Loc.F("conn.usb.install.failed", 1), ui.Platform.LastMessage);

                ui.Platform.ElevatedResult = 0;
                await ((AsyncCommand)conn.InstallDriverCommand).RunAsync();
                Assert.Equal(Loc.T("conn.usb.install.done"), ui.Platform.LastMessage);
            }
            finally
            {
                VirtualPacDrive.Core.UsbIp.UsbIpTool.DriversFolder = null;
                Directory.Delete(drivers, recursive: true);
            }
        });
    }

    [Fact]
    public void The_wiring_preview_follows_the_active_profile()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var conn = ui.Main.Connections;
            Assert.Contains("0→Space", conn.WiringPreview);
            Assert.Contains("14→U", conn.WiringPreview);

            ui.Deck.Templates.First(t => t.Id == "empty").Create.Execute(null);
            conn.Refresh(force: true);
            Assert.Equal(Loc.T("conn.wiring.none"), conn.WiringPreview);
        });
    }

    [Fact]
    public void Write_wiring_puts_this_panels_keys_in_msmes_file_and_leaves_the_rest_alone()
    {
        Ui.RunAsync(async () =>
        {
            using var ui = new UiHarness(configure: c => c.UsbSerials = "7,8");
            string folder = MsmeFolder(ui);
            string mapping = MsmeFiles.MappingPath(folder);
            File.WriteAllText(mapping, CabinetWiring);

            // "No" to the question: the file stays exactly as it was.
            ui.Platform.Confirm = false;
            await ((AsyncCommand)ui.Main.Connections.WriteWiringCommand).RunAsync();
            Assert.Equal(CabinetWiring, File.ReadAllText(mapping));
            Assert.Contains("10", ui.Platform.Confirmations[^1]);
            Assert.Contains(mapping, ui.Platform.Confirmations[^1]);
            Assert.Contains("PacDrive:7", ui.Platform.Confirmations[^1]);

            ui.Platform.Confirm = true;
            await ((AsyncCommand)ui.Main.Connections.WriteWiringCommand).RunAsync();
            Assert.Contains(Loc.F("conn.wiring.done", 10), ui.Platform.LastMessage);
            Assert.Contains(".vpd-backup", ui.Platform.LastMessage);

            var entries = JsonNode.Parse(File.ReadAllText(mapping))!.AsArray().Select(n => n!.AsObject()).ToList();
            string panelKey = "PacDrive:7";
            var panel = entries.Where(e => (string)e["DeviceKey"]! == panelKey).ToList();
            Assert.Equal(10, panel.Count);
            Assert.Contains(panel, e => (int)e["Channel"]! == 3 && (string)e["ShortcutKey"]! == "D1");
            Assert.Contains(panel, e => (int)e["Channel"]! == 0 && (string)e["ShortcutKey"]! == "Space");
            Assert.Contains(entries, e => (string)e["DeviceKey"]! == "controllerlink:old-panel");     // other devices stay

            var cabinet = entries.Where(e => (string)e["DeviceKey"]! == "PacDrive:3").ToList();    // the real cabinet's wiring is untouched
            Assert.Equal(13, cabinet.Count);
            Assert.Contains(cabinet, e => (int)e["Channel"]! == 8 && (string)e["ShortcutKey"]! == "W");

            // MSME's file as it was is kept twice: once for good (the very first time), once as the latest backup.
            Assert.Equal(CabinetWiring, File.ReadAllText(mapping + ".vpd-original"));
            Assert.Equal(CabinetWiring, File.ReadAllText(mapping + ".vpd-backup"));
        });
    }

    [Fact]
    public void Write_wiring_says_which_keys_msme_cannot_use()
    {
        Ui.RunAsync(async () =>
        {
            using var ui = new UiHarness();
            MsmeFolder(ui);
            ui.Deck.Select(0);
            ui.Editor.Capture(Avalonia.Input.Key.F5, Avalonia.Input.KeyModifiers.None);   // MSME has no F keys
            await ((AsyncCommand)ui.Main.Connections.WriteWiringCommand).RunAsync();
            Assert.Contains(Loc.F("conn.wiring.done", 9), ui.Platform.LastMessage);
            Assert.Contains("F5", ui.Platform.LastMessage);
            Assert.Contains(Loc.F("conn.wiring.skipped", "").Trim(), ui.Platform.LastMessage);
        });
    }

    [Fact]
    public void Write_wiring_with_nothing_to_write_writes_nothing()
    {
        Ui.RunAsync(async () =>
        {
            using var ui = new UiHarness();
            string folder = MsmeFolder(ui);
            ui.Deck.Templates.First(t => t.Id == "empty").Create.Execute(null);
            await ((AsyncCommand)ui.Main.Connections.WriteWiringCommand).RunAsync();
            Assert.Equal(Loc.T("conn.wiring.empty"), ui.Platform.LastMessage);
            Assert.False(File.Exists(MsmeFiles.MappingPath(folder)));
            Assert.Empty(ui.Platform.Confirmations);
        });
    }

    [Fact]
    public void A_profile_can_be_made_from_the_wiring_msme_already_has()
    {
        Ui.RunAsync(async () =>
        {
            using var ui = new UiHarness();
            string folder = MsmeFolder(ui);

            await ((AsyncCommand)ui.Main.Connections.ProfileFromWiringCommand).RunAsync();
            Assert.Contains(MsmeFiles.MappingPath(folder), ui.Platform.LastMessage);          // nothing there yet: says where it looked
            int before = ui.Panel.Profiles.Count;

            File.WriteAllText(MsmeFiles.MappingPath(folder), CabinetWiring);
            await ((AsyncCommand)ui.Main.Connections.ProfileFromWiringCommand).RunAsync();
            Assert.Equal(before + 1, ui.Panel.Profiles.Count);
            var profile = ui.Panel.ActiveProfile;
            Assert.Equal(Loc.T("conn.fromwiring.name"), profile.Name);
            Assert.Equal(InputTarget.MsmeLink, profile.Target);
            Assert.Equal("MSME", profile.MatchProcess);

            var keys = profile.Keys.OfType<KeyDef>().ToList();
            Assert.Equal(13, keys.Count);                                    // the 13 PacDrive:3 channels; the entry of the other device is not a cabinet key
            Assert.Equal([0, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14], keys.Select(k => k.Channel).Order().ToList());
            Assert.Equal("START", keys.First(k => k.Channel == 0).Label);
            Assert.Equal("Space", keys.First(k => k.Channel == 0).Key);
            Assert.Equal("HOLD 1", keys.First(k => k.Channel == 3).Label);
            Assert.Equal("D1", keys.First(k => k.Channel == 3).Key);
            Assert.Contains(profile.Name, ui.Platform.LastMessage);
            Assert.Contains("13", ui.Platform.LastMessage);

            // A second time: a free name, nothing overwritten.
            await ((AsyncCommand)ui.Main.Connections.ProfileFromWiringCommand).RunAsync();
            Assert.Equal($"{Loc.T("conn.fromwiring.name")} (2)", ui.Panel.ActiveProfile.Name);
            Assert.Contains(ui.Panel.Profiles, p => p.Name == Loc.T("conn.fromwiring.name"));
        });
    }

    [Fact]
    public void Settings_are_kept_trimmed_and_saved()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var conn = ui.Main.Connections;
            conn.LinkPort = 47845;
            conn.LinkAutoProfile = false;
            conn.MsmeFolder = @"  D:\somewhere\MSME  ";
            conn.OnlySendKeysToTargets = false;
            conn.KeyTargets = "mfme;jokers";
            conn.KeyboardWhenLinkDown = false;
            conn.MfmeEnabled = false;
            Assert.Equal(47845, ui.Config.LinkPort);
            Assert.False(ui.Config.LinkAutoProfile);
            Assert.Equal(@"D:\somewhere\MSME", ui.Config.MsmeFolder);
            Assert.False(ui.Config.OnlySendKeysToTargets);
            Assert.Equal("mfme;jokers", ui.Config.KeyTargets);
            Assert.False(ui.Config.KeyboardWhenLinkDown);
            Assert.False(ui.Config.MfmeEnabled);

            conn.LinkPort = 99999;
            Assert.Equal(65535, ui.Config.LinkPort);
            conn.LinkPort = 0;
            Assert.Equal(0, ui.Config.LinkPort);
            conn.LinkPort = null;
            Assert.Equal(0, ui.Config.LinkPort);

            conn.ApplyNow();
            ui.Host.SaveConfigNow();
            var saved = File.ReadAllText(ui.Host.ConfigPath);
            Assert.Contains("mfme;jokers", saved);
            Assert.Contains("\"LinkAutoProfile\": false", saved);
        });
    }

    [Fact]
    public void Switching_the_link_off_and_on_again_follows_in_the_status()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness(withServer: true);
            ui.Engine.WaitForLink();
            var conn = ui.Main.Connections;
            conn.Refresh(force: true);
            Assert.Equal(StatusLevel.Ok, conn.MsmeStatus.Level);
            Assert.Contains("2026.12.15", conn.LinkText);

            conn.LinkEnabled = false;
            conn.ApplyNow();
            Wait.For("link closed", () => !ui.Panel.Link.IsConnected);
            conn.Refresh(force: true);
            Assert.Equal(StatusLevel.Off, conn.MsmeStatus.Level);
            Assert.Equal(Loc.T("status.msme.off"), conn.MsmeStatus.Text);

            conn.ReconnectCommand.Execute(null);
            Assert.True(ui.Config.LinkEnabled);
            ui.Engine.WaitForLink();
            conn.Refresh(force: true);
            Assert.Equal(StatusLevel.Ok, conn.MsmeStatus.Level);
        });
    }

    [Fact]
    public void When_the_user_denies_in_msme_the_page_says_so_and_asking_again_works()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness(withServer: true, configureServer: s => s.Decision = false);
            Wait.For("denied", () => ui.Panel.Link.Status == LinkStatus.Denied);
            var conn = ui.Main.Connections;
            conn.Refresh(force: true);
            Assert.Equal(StatusLevel.Bad, conn.MsmeStatus.Level);
            Assert.Equal(Loc.T("status.msme.link.denied"), conn.MsmeStatus.Text);
            Assert.Contains("denied by the user", conn.LinkText);
            Assert.False(conn.LinkPaired);

            ui.Engine.Server!.Decision = true;                       // the user changed their mind
            conn.ReconnectCommand.Execute(null);
            ui.Engine.WaitForLink();
            conn.Refresh(force: true);
            Assert.Equal(StatusLevel.Ok, conn.MsmeStatus.Level);
            Assert.True(conn.LinkPaired);
        });
    }

    [Fact]
    public void While_msme_asks_the_user_the_page_says_to_click_allow()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness(withServer: true, configureServer: s => s.Decision = null);
            Wait.For("waiting", () => ui.Panel.Link.Status == LinkStatus.WaitingForApproval);
            var conn = ui.Main.Connections;
            conn.Refresh(force: true);
            Assert.Equal(StatusLevel.Warn, conn.MsmeStatus.Level);
            Assert.Equal(Loc.T("status.msme.link.allow"), conn.MsmeStatus.Text);
            Assert.Equal(Loc.T("conn.link.waiting"), conn.LinkText);

            ui.Engine.Server!.Decision = true;
            ui.Engine.WaitForLink();
        });
    }

    [Fact]
    public void Removing_the_permission_makes_msme_ask_again()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness(withServer: true);
            ui.Engine.WaitForLink();
            var conn = ui.Main.Connections;
            Assert.True(conn.LinkPaired);
            string oldId = ui.Engine.Engine.Identity.ClientId;

            ui.Engine.Server!.Decision = null;                        // the next question stays open
            conn.ForgetPairingCommand.Execute(null);
            Assert.False(conn.LinkPaired);
            Assert.NotEqual(oldId, ui.Engine.Engine.Identity.ClientId);
            Wait.For("asked again", () => ui.Panel.Link.Status == LinkStatus.WaitingForApproval);
            ui.Engine.Server.Decision = true;
            ui.Engine.WaitForLink();
            Assert.True(conn.LinkPaired);
        });
    }

    [Fact]
    public void The_keyboard_page_shows_the_window_in_front_and_warns_about_an_elevated_one()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var conn = ui.Main.Connections;
            ui.Engine.Foreground.Set("MFME", "Jokers Wild");
            Wait.For("window seen", () => ui.Panel.Foreground?.Title == "Jokers Wild");
            conn.Refresh();
            Assert.Equal(Loc.F("conn.keyboard.window", "MFME", "Jokers Wild"), conn.ForegroundText);
            Assert.False(conn.ForegroundElevated);

            ui.Engine.Foreground.Set("MFME", "Admin window", elevated: true);
            Wait.For("elevated window seen", () => ui.Panel.Foreground?.Title == "Admin window");
            conn.Refresh();
            Assert.Equal(!VirtualPacDrive.Core.Input.Win32.IsSelfElevated(), conn.ForegroundElevated);

            ui.Engine.Foreground.Current = null;
            Wait.For("no window", () => ui.Panel.Foreground is null);
            conn.Refresh();
            Assert.Equal(Loc.T("conn.keyboard.nowindow"), conn.ForegroundText);
        });
    }

    [Fact]
    public void The_mfme_status_follows_the_lamps_the_dll_reports()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var conn = ui.Main.Connections;
            conn.Refresh(force: true);
            Assert.Equal(StatusLevel.Warn, conn.MfmeStatus.Level);             // no DLL next to any MFME yet
            Assert.Equal(Loc.T("conn.mfme.live.idle"), conn.MfmeLive);

            ui.Engine.Shared.WriteForTest(0, 1 << 3);
            Wait.For("lamp seen", () => ui.Panel.Mfme.Active);
            conn.Refresh();
            Assert.Equal(StatusLevel.Ok, conn.MfmeStatus.Level);
            Assert.Contains("2", conn.MfmeLive);                               // 2 PacDrives announced
            Assert.Contains(Environment.ProcessId.ToString(), conn.MfmeLive);

            conn.MfmeEnabled = false;
            conn.ApplyNow();
            Assert.Equal(StatusLevel.Off, conn.MfmeStatus.Level);
        });
    }

    [Fact]
    public void The_number_of_virtual_pacdrives_is_kept_in_range_and_written_for_the_dll()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var conn = ui.Main.Connections;
            conn.VirtualDevices = 3;
            Assert.Equal(3, ui.Config.VirtualDevices);
            Assert.Contains("devices=3", File.ReadAllText(VirtualPacDrive.Core.Util.AppPaths.ShimIni));
            Assert.Equal(Loc.F("conn.mfme.devices.hint", 3, 48), conn.VirtualDevicesHint);
            conn.VirtualDevices = 0;
            Assert.Equal(1, ui.Config.VirtualDevices);
            conn.VirtualDevices = 50;
            Assert.Equal(8, ui.Config.VirtualDevices);
            conn.VirtualDevices = null;
            Assert.Equal(2, ui.Config.VirtualDevices);
            Assert.StartsWith(Path.GetTempPath(), VirtualPacDrive.Core.Util.AppPaths.ShimIni, StringComparison.OrdinalIgnoreCase);
        });
    }

    // ---- MFME: the replacement DLL next to the program ------------------------------------------------------------------

    private static string FakeMfme(UiHarness ui)
    {
        string folder = ui.Engine.Temp.Combine("MFME v20");
        Directory.CreateDirectory(folder);
        File.Copy(RepoPaths.NativeTest64!, Path.Combine(folder, "MFME64.exe"));
        return folder;
    }

    [SkippableFact]
    public void The_replacement_dll_goes_next_to_mfme_and_comes_out_again()
    {
        Skip.If(RepoPaths.NativeTest64 is null || RepoPaths.Dll64 is null || RepoPaths.Dll32 is null, "the shim has not been built");
        Ui.RunAsync(async () =>
        {
            using var ui = new UiHarness();
            var conn = ui.Main.Connections;
            string folder = FakeMfme(ui);

            conn.MfmeFolder = folder + @"\";                      // a trailing slash is tidied up
            Assert.Equal(folder, ui.Config.MfmeFolder);
            Assert.True(conn.MfmeFolderOk);
            Assert.Contains(conn.MfmeFiles, f => f.StartsWith("MFME64.exe") && f.Contains("64-bit"));
            Assert.Contains(conn.MfmeFiles, f => f.StartsWith("PacDrive64.dll") && f.Contains(Loc.T("conn.mfme.dll.missing")));
            Assert.Equal(StatusLevel.Warn, conn.MfmeStatus.Level);

            await ((AsyncCommand)conn.InstallShimCommand).RunAsync();
            Assert.Equal(Loc.T("conn.mfme.install.done"), ui.Platform.LastMessage);
            Assert.Empty(ui.Platform.Elevated);
            Assert.All(ShimInstaller.Inspect(folder), f => Assert.Equal(ShimState.Ours, f.State));
            Assert.Contains(conn.MfmeFiles, f => f.StartsWith("PacDrive64.dll") && f.Contains(Loc.T("conn.mfme.dll.ours")));
            Assert.Equal(StatusLevel.Ok, conn.MfmeStatus.Level);
            Assert.Equal(Loc.T("status.mfme.ready"), conn.MfmeStatus.Text);
            Assert.Contains("devices=2", File.ReadAllText(VirtualPacDrive.Core.Util.AppPaths.ShimIni));

            await ((AsyncCommand)conn.UninstallShimCommand).RunAsync();
            Assert.Equal(Loc.T("conn.mfme.uninstall.done"), ui.Platform.LastMessage);
            Assert.All(ShimInstaller.Inspect(folder), f => Assert.Equal(ShimState.Missing, f.State));
            Assert.Equal(StatusLevel.Warn, conn.MfmeStatus.Level);
        });
    }

    [SkippableFact]
    public void An_original_pacdrive_dll_is_kept_and_put_back()
    {
        Skip.If(RepoPaths.NativeTest64 is null || RepoPaths.Dll64 is null || RepoPaths.Dll32 is null, "the shim has not been built");
        Ui.RunAsync(async () =>
        {
            using var ui = new UiHarness();
            var conn = ui.Main.Connections;
            string folder = FakeMfme(ui);
            byte[] original = [1, 2, 3, 4, 5];
            File.WriteAllBytes(Path.Combine(folder, "PacDrive64.dll"), original);
            conn.MfmeFolder = folder;
            Assert.Contains(conn.MfmeFiles, f => f.StartsWith("PacDrive64.dll") && f.Contains(Loc.T("conn.mfme.dll.other")));

            await ((AsyncCommand)conn.InstallShimCommand).RunAsync();
            Assert.Equal(original, File.ReadAllBytes(Path.Combine(folder, "PacDrive64.dll.original")));
            Assert.Contains(conn.MfmeFiles, f => f.StartsWith("PacDrive64.dll") && f.Contains(Loc.T("conn.mfme.dll.backup")));

            await ((AsyncCommand)conn.UninstallShimCommand).RunAsync();
            Assert.Equal(original, File.ReadAllBytes(Path.Combine(folder, "PacDrive64.dll")));
            Assert.False(File.Exists(Path.Combine(folder, "PacDrive64.dll.original")));
        });
    }

    [Fact]
    public void Installing_without_a_folder_asks_for_one_and_changes_nothing()
    {
        Ui.RunAsync(async () =>
        {
            using var ui = new UiHarness();
            var conn = ui.Main.Connections;
            await ((AsyncCommand)conn.InstallShimCommand).RunAsync();
            Assert.Equal(Loc.T("conn.mfme.folder.empty"), ui.Platform.LastMessage);

            conn.MfmeFolder = ui.Engine.Temp.Combine("does-not-exist");
            Assert.False(conn.MfmeFolderOk);
            Assert.Equal(Loc.F("conn.mfme.folder.missing", ui.Config.MfmeFolder), conn.MfmeFolderInfo);
            await ((AsyncCommand)conn.InstallShimCommand).RunAsync();
            Assert.Equal(Loc.T("conn.mfme.folder.empty"), ui.Platform.LastMessage);
            await ((AsyncCommand)conn.UninstallShimCommand).RunAsync();
            Assert.Equal(Loc.T("conn.mfme.folder.empty"), ui.Platform.LastMessage);

            Directory.CreateDirectory(ui.Config.MfmeFolder);
            conn.Refresh(force: true);                           // (the page looks at the disk again every second or so by itself)
            Assert.Equal(Loc.T("conn.mfme.folder.noprogram"), conn.MfmeFolderInfo);
        });
    }

    [SkippableFact]
    public void A_protected_folder_asks_windows_for_administrator_rights()
    {
        Skip.If(RepoPaths.NativeTest64 is null, "the shim has not been built");
        Ui.RunAsync(async () =>
        {
            using var ui = new UiHarness();
            var conn = ui.Main.Connections;
            string folder = FakeMfme(ui);
            conn.MfmeFolder = folder;

            // Take away the right to create files here, as in C:\Program Files.
            var me = WindowsIdentity.GetCurrent().User!;
            var rule = new FileSystemAccessRule(me, FileSystemRights.CreateFiles | FileSystemRights.WriteData, AccessControlType.Deny);
            var info = new DirectoryInfo(folder);
            var security = info.GetAccessControl();
            security.AddAccessRule(rule);
            info.SetAccessControl(security);
            try
            {
                Skip.If(ShimInstaller.CanWrite(folder), "this account can write here whatever the rules say");

                // Answer "no" to Windows' question: nothing changes, and the message says so.
                ui.Platform.ElevatedResult = -1;
                await ((AsyncCommand)conn.InstallShimCommand).RunAsync();
                Assert.Contains(folder, ui.Platform.Confirmations[^1]);
                Assert.Equal([$"--install-shim \"{folder}\""], ui.Platform.Elevated);
                Assert.Equal(Loc.T("conn.mfme.admin.refused"), ui.Platform.LastMessage);

                // The elevated copy of this program failed.
                ui.Platform.ElevatedResult = 5;
                await ((AsyncCommand)conn.InstallShimCommand).RunAsync();
                Assert.Equal(Loc.F("conn.mfme.admin.failed", 5), ui.Platform.LastMessage);

                // "No" to our own question: nothing is run at all.
                ui.Platform.Elevated.Clear();
                ui.Platform.Confirm = false;
                await ((AsyncCommand)conn.InstallShimCommand).RunAsync();
                Assert.Empty(ui.Platform.Elevated);

                // Success.
                ui.Platform.Confirm = true;
                ui.Platform.ElevatedResult = 0;
                await ((AsyncCommand)conn.InstallShimCommand).RunAsync();
                Assert.Equal(Loc.T("conn.mfme.install.done"), ui.Platform.LastMessage);

                ui.Platform.Elevated.Clear();
                await ((AsyncCommand)conn.UninstallShimCommand).RunAsync();
                Assert.Equal([$"--uninstall-shim \"{folder}\""], ui.Platform.Elevated);
                Assert.Equal(Loc.T("conn.mfme.uninstall.done"), ui.Platform.LastMessage);
            }
            finally
            {
                security.RemoveAccessRule(rule);
                info.SetAccessControl(security);
            }
        });
    }

    [Fact]
    public void Browsing_for_the_folders_sets_them()
    {
        Ui.RunAsync(async () =>
        {
            using var ui = new UiHarness();
            var conn = ui.Main.Connections;
            string msme = ui.Engine.Temp.Combine("my msme");
            string mfme = ui.Engine.Temp.Combine("my mfme");
            ui.Platform.Folders.Enqueue(msme);
            await ((AsyncCommand)conn.BrowseMsmeFolderCommand).RunAsync();
            Assert.Equal(msme, ui.Config.MsmeFolder);
            Assert.Equal(msme, conn.MsmeFolderHint);

            ui.Platform.Folders.Enqueue(mfme);
            await ((AsyncCommand)conn.BrowseMfmeFolderCommand).RunAsync();
            Assert.Equal(mfme, ui.Config.MfmeFolder);

            ui.Platform.Folders.Enqueue(null);                   // cancelled
            await ((AsyncCommand)conn.BrowseMfmeFolderCommand).RunAsync();
            Assert.Equal(mfme, ui.Config.MfmeFolder);

            conn.UseDefaultMsmeFolderCommand.Execute(null);
            Assert.Equal("", ui.Config.MsmeFolder);
            Assert.Equal(VirtualPacDrive.Core.Util.AppPaths.DefaultMsmeFolder, conn.MsmeFolderHint);

            Directory.CreateDirectory(mfme);
            Assert.True(conn.OpenMfmeFolderCommand.CanExecute(null));
            conn.OpenMfmeFolderCommand.Execute(null);
            Assert.Equal([mfme], ui.Platform.Opened);
        });
    }

    [Fact]
    public void Finding_mfme_never_leaves_the_page_without_an_answer()
    {
        Ui.RunAsync(async () =>
        {
            using var ui = new UiHarness();
            await ((AsyncCommand)ui.Main.Connections.FindMfmeCommand).RunAsync();
            // On a machine with MFME it fills the folder in; on one without it says so. Either way the user hears something or sees it.
            Assert.True(ui.Config.MfmeFolder.Length > 0 || ui.Platform.Messages.Contains(Loc.T("conn.mfme.find.none")));
        });
    }
}
