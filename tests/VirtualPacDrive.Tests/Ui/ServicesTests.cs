using Microsoft.Win32;
using VirtualPacDrive.Core.Config;
using VirtualPacDrive.Core.Deck;
using VirtualPacDrive.Core.Link;
using VirtualPacDrive.Core.Model;
using VirtualPacDrive.Core.Mfme;
using VirtualPacDrive.Core.Util;
using VirtualPacDrive.Tests.Support;
using VirtualPacDrive.UI;
using VirtualPacDrive.UI.Localization;
using VirtualPacDrive.UI.Services;

namespace VirtualPacDrive.Tests.Ui;

/// <summary>The small parts around the window: start with Windows, the command line, one-instance, finding MFME.</summary>
public class ServicesTests
{
    private static string TestKey() => @"Software\VirtualPacDriveTests\" + Guid.NewGuid().ToString("N")[..8];

    private static void Cleanup(string key) => Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false);

    [Fact]
    public void Autostart_is_one_run_value_that_starts_the_program_in_the_tray()
    {
        string key = TestKey();
        try
        {
            Assert.False(Autostart.IsEnabled(key));
            Assert.True(Autostart.Set(true, @"C:\Apps\Virtual PacDrive\VirtualPacDrive.exe", key));
            Assert.True(Autostart.IsEnabled(key));
            using (var k = Registry.CurrentUser.OpenSubKey(key))
            {
                Assert.Equal("\"C:\\Apps\\Virtual PacDrive\\VirtualPacDrive.exe\" --minimized", k!.GetValue(Autostart.ValueName));
                Assert.Equal(RegistryValueKind.String, k.GetValueKind(Autostart.ValueName));
            }

            Assert.True(Autostart.Set(true, @"D:\Other\VirtualPacDrive.exe", key));       // a new place replaces the old
            using (var k = Registry.CurrentUser.OpenSubKey(key))
            {
                Assert.Equal("\"D:\\Other\\VirtualPacDrive.exe\" --minimized", k!.GetValue(Autostart.ValueName));
                Assert.Single(k.GetValueNames());
            }

            Assert.True(Autostart.Set(false, "", key));
            Assert.False(Autostart.IsEnabled(key));
            Assert.True(Autostart.Set(false, "", key));                                  // removing what is not there is fine
        }
        finally
        {
            Cleanup(key);
        }
    }

    [Fact]
    public void The_command_line_is_read_without_surprises()
    {
        string[] args = ["--Install-Shim", @"C:\MFME v20", "--minimized"];
        Assert.True(CommandLine.HasFlag(args, CommandLine.Minimized));
        Assert.True(CommandLine.HasFlag(["--MINIMIZED"], CommandLine.Minimized));
        Assert.False(CommandLine.HasFlag([], CommandLine.Minimized));
        Assert.Equal(@"C:\MFME v20", CommandLine.ValueOf(args, CommandLine.InstallShim));
        Assert.Null(CommandLine.ValueOf(["--install-shim"], CommandLine.InstallShim));      // no folder after it
        Assert.Null(CommandLine.ValueOf([], CommandLine.InstallShim));

        // Normal start: nothing to do headless.
        Assert.Null(CommandLine.TryRunHeadless([]));
        Assert.Null(CommandLine.TryRunHeadless(["--minimized"]));
    }

    [SkippableFact]
    public void The_installer_commands_put_the_dll_in_and_take_it_out()
    {
        Skip.If(RepoPaths.Dll64 is null || RepoPaths.Dll32 is null, "the shim has not been built");
        using var temp = new TempDir();
        string mfme = temp.Combine("MFME");
        Directory.CreateDirectory(mfme);

        Assert.Equal(0, CommandLine.TryRunHeadless([CommandLine.InstallShim, mfme]));
        Assert.All(ShimInstaller.Inspect(mfme), f => Assert.Equal(ShimState.Ours, f.State));
        Assert.Equal(0, CommandLine.TryRunHeadless([CommandLine.UninstallShim, mfme]));
        Assert.All(ShimInstaller.Inspect(mfme), f => Assert.Equal(ShimState.Missing, f.State));

        // A folder that does not exist is an error the installer can see (exit code 1), not a crash.
        Assert.Equal(1, CommandLine.TryRunHeadless([CommandLine.InstallShim, temp.Combine("not-there")]));
    }

    [SkippableFact]
    public void Uninstalling_cleans_the_mfme_folder_the_program_was_told_about()
    {
        Skip.If(RepoPaths.Dll64 is null || RepoPaths.Dll32 is null, "the shim has not been built");
        using var temp = new TempDir();
        string mfme = temp.Combine("MFME");
        Directory.CreateDirectory(mfme);
        string configFile = AppPaths.ConfigFile;
        string? previous = File.Exists(configFile) ? File.ReadAllText(configFile) : null;
        try
        {
            // No config and no folder: nothing to clean, and that is a success.
            if (File.Exists(configFile))
            {
                File.Delete(configFile);
            }

            Assert.Equal(0, CommandLine.TryRunHeadless([CommandLine.UninstallConfiguredShim]));

            Assert.True(ShimInstaller.Install(mfme).Success);
            new AppConfig { MfmeFolder = mfme }.Save(configFile);
            Assert.Equal(0, CommandLine.TryRunHeadless([CommandLine.UninstallConfiguredShim]));
            Assert.All(ShimInstaller.Inspect(mfme), f => Assert.Equal(ShimState.Missing, f.State));

            // A folder that has gone away is not an error either.
            new AppConfig { MfmeFolder = temp.Combine("gone") }.Save(configFile);
            Assert.Equal(0, CommandLine.TryRunHeadless([CommandLine.UninstallConfiguredShim]));
        }
        finally
        {
            if (previous is null)
            {
                File.Delete(configFile);
            }
            else
            {
                File.WriteAllText(configFile, previous);
            }
        }
    }

    [Fact]
    public void A_second_start_asks_the_first_to_show_its_window()
    {
        string name = "VirtualPacDriveTest." + Guid.NewGuid().ToString("N")[..8];
        using var first = SingleInstance.Acquire(name);
        Assert.True(first.IsFirst);
        using var second = SingleInstance.Acquire(name);
        Assert.False(second.IsFirst);

        using var shown = new ManualResetEventSlim();
        first.Listen(shown.Set);
        second.AskFirstToShow();
        Assert.True(shown.Wait(3000), "the first instance was not told to show its window");

        // And again: every later start is heard.
        shown.Reset();
        second.AskFirstToShow();
        Assert.True(shown.Wait(3000));
    }

    [Fact]
    public void A_name_that_is_free_again_makes_the_next_start_the_first_one()
    {
        string name = "VirtualPacDriveTest." + Guid.NewGuid().ToString("N")[..8];
        var first = SingleInstance.Acquire(name);
        Assert.True(first.IsFirst);
        first.Dispose();
        using var again = SingleInstance.Acquire(name);
        Assert.True(again.IsFirst);
    }

    // ---- finding MFME ------------------------------------------------------------------------------------------------

    private static void FakeProgram(string folder, string name = "MFME.exe")
    {
        Directory.CreateDirectory(folder);
        File.Copy(RepoPaths.NativeTest64!, Path.Combine(folder, name));
    }

    [SkippableFact]
    public void Mfme_is_found_in_the_usual_places_and_one_level_deeper()
    {
        Skip.If(RepoPaths.NativeTest64 is null, "the shim tests have not been built");
        using var temp = new TempDir();
        string root = temp.Combine("Games");
        FakeProgram(Path.Combine(root, "MFME v20"));                                     // folder named after the program
        FakeProgram(Path.Combine(root, "Fruit Machines", "Emulator", "v20"), "MFME64.exe");   // two levels down: not looked for
        FakeProgram(Path.Combine(root, "MFME Collection", "MFME v19"));                  // one level down in a matching folder
        FakeProgram(Path.Combine(root, "Photoshop"), "Photoshop.exe");                   // some other program
        FakeProgram(Path.Combine(root, "Backups", "old"), "MFME.exe");                   // not a matching folder name

        var found = MfmeLocator.Find([root], includeRunning: false);
        Assert.Contains(Path.Combine(root, "MFME v20"), found);
        Assert.Contains(Path.Combine(root, "MFME Collection", "MFME v19"), found);
        Assert.DoesNotContain(Path.Combine(root, "Photoshop"), found);
        Assert.DoesNotContain(Path.Combine(root, "Backups", "old"), found);

        // The folder itself holds the program.
        string direct = temp.Combine("direct");
        FakeProgram(direct);
        Assert.Equal([direct], MfmeLocator.Find([direct], includeRunning: false));

        Assert.Empty(MfmeLocator.Find([temp.Combine("nothing-here")], includeRunning: false));
        Assert.Empty(MfmeLocator.Find([], includeRunning: false));
        Assert.True(MfmeLocator.HasProgram(direct));
        Assert.False(MfmeLocator.HasProgram(temp.Combine("nothing-here")));
        Assert.False(MfmeLocator.HasProgram(temp.Combine("Games", "Photoshop")));
    }

    [Fact]
    public void Writing_is_tested_by_trying_to_write()
    {
        using var temp = new TempDir();
        Assert.True(ShimInstaller.CanWrite(temp.Path));
        Assert.False(ShimInstaller.CanWrite(temp.Combine("not-there")));
        Assert.Empty(Directory.GetFileSystemEntries(temp.Path));             // and it leaves nothing behind
    }

    // ---- the real start-up, as Program.cs does it ----------------------------------------------------------------------

    [SkippableFact]
    public void The_program_starts_with_defaults_seeds_the_cabinet_and_closes_cleanly()
    {
        Skip.If(DeckLocator.List().Count > 0, "a real Stream Deck is plugged in: this test would take it over");
        Ui.Run(() =>
        {
            // A start with a data folder of its own that has never been used, and with nothing it could connect to.
            string home = AppPaths.Root;
            try
            {
                Directory.CreateDirectory(home);
                new AppConfig { LinkEnabled = false, AutoDetectMsme = false, MfmeEnabled = false }.Save(AppPaths.ConfigFile);
                var host = AppHost.CreateDefault(new FakePlatform());
                try
                {
                    Assert.True(host.Config.FirstRunDone);
                    Assert.NotEmpty(host.Engine.Profiles);
                    Assert.True(File.Exists(AppPaths.ConfigFile));
                    Assert.True(File.Exists(AppPaths.ShimIni));
                    Assert.True(Directory.GetFiles(AppPaths.ProfilesFolder, "*.json").Length >= 3, "the ready-made profiles are written on the first start");
                    Assert.Contains(host.Engine.Profiles, p => p.Name.Contains("MSME", StringComparison.OrdinalIgnoreCase));
                    Assert.False(host.Engine.Deck.IsConnected);        // no deck: the program still runs, and says so in the status bar
                    using var vm = new VirtualPacDrive.UI.ViewModels.MainViewModel(host);
                    vm.Tick();
                    Assert.Equal(VirtualPacDrive.UI.ViewModels.StatusLevel.Warn, vm.DeckStatus.Level);
                }
                finally
                {
                    host.Dispose();
                }

                // A second start finds its settings and profiles again.
                var again = AppHost.CreateDefault(new FakePlatform());
                try
                {
                    Assert.True(again.Config.FirstRunDone);
                    Assert.True(again.Engine.Profiles.Count >= 3);
                }
                finally
                {
                    again.Dispose();
                }
            }
            finally
            {
                try
                {
                    Directory.Delete(home, recursive: true);
                }
                catch (IOException)
                {
                    // The log file may still be open; the temp folder is cleaned later.
                }
            }
        });
    }

    [SkippableFact]
    public void The_first_start_on_a_cabinet_msme_already_knows_makes_the_deck_match_it_in_dutch()
    {
        Skip.If(DeckLocator.List().Count > 0, "a real Stream Deck is plugged in: this test would take it over");
        Ui.Run(() =>
        {
            using var temp = new TempDir();
            string msme = temp.Combine("MSME");
            Directory.CreateDirectory(msme);
            // The wiring of the real cabinet: Space = start, 1-4 = hold, H = held, W R S = (the gamble / risk keys), I N C U = inzet, meter, club, uitbetalen.
            File.WriteAllText(MsmeFiles.MappingPath(msme), """
                [
                  {"DeviceKey":"PacDrive:3","Channel":0,"KindIndex":0,"Number":0,"ShortcutKey":"Space"},
                  {"DeviceKey":"PacDrive:3","Channel":3,"KindIndex":0,"Number":0,"ShortcutKey":"D1"},
                  {"DeviceKey":"PacDrive:3","Channel":4,"KindIndex":0,"Number":0,"ShortcutKey":"D2"},
                  {"DeviceKey":"PacDrive:3","Channel":5,"KindIndex":0,"Number":0,"ShortcutKey":"D3"},
                  {"DeviceKey":"PacDrive:3","Channel":6,"KindIndex":0,"Number":0,"ShortcutKey":"D4"},
                  {"DeviceKey":"PacDrive:3","Channel":7,"KindIndex":0,"Number":0,"ShortcutKey":"H"},
                  {"DeviceKey":"PacDrive:3","Channel":11,"KindIndex":0,"Number":0,"ShortcutKey":"I"},
                  {"DeviceKey":"PacDrive:3","Channel":12,"KindIndex":0,"Number":0,"ShortcutKey":"N"},
                  {"DeviceKey":"PacDrive:3","Channel":13,"KindIndex":0,"Number":0,"ShortcutKey":"C"},
                  {"DeviceKey":"PacDrive:3","Channel":14,"KindIndex":0,"Number":0,"ShortcutKey":"U"}
                ]
                """);

            string home = AppPaths.Root;
            try
            {
                Directory.CreateDirectory(home);
                new AppConfig { LinkEnabled = false, AutoDetectMsme = false, MfmeEnabled = false, Language = "nl", MsmeFolder = msme }.Save(AppPaths.ConfigFile);
                var host = AppHost.CreateDefault(new FakePlatform());
                try
                {
                    Assert.True(Loc.Instance.Dutch);
                    Assert.Equal("Mijn kast (uit MSME-bedrading)", host.Engine.ActiveProfile.Name);
                    Assert.Equal("Mijn kast (uit MSME-bedrading)", host.Config.ActiveProfile);
                    var names = host.Engine.Profiles.Select(p => p.Name).ToList();
                    Assert.Contains("Nederlandse kast (MSME)", names);
                    Assert.Contains("Nederlandse kast (MFME toetsenbord)", names);
                    Assert.Contains("Bedradingstest (32 kanalen)", names);

                    var keys = host.Engine.ActiveProfile.Keys.OfType<KeyDef>().ToList();
                    Assert.Equal(10, keys.Count);
                    Assert.Equal("START", keys.Single(k => k.Channel == 0).Label);
                    Assert.Equal("HOLD 1", keys.Single(k => k.Channel == 3).Label);
                    Assert.Equal("HELD", keys.Single(k => k.Channel == 7).Label);
                    Assert.All(keys, k => Assert.True(k.Key.Length > 0));
                    Assert.Equal("MSME", host.Engine.ActiveProfile.MatchProcess);
                }
                finally
                {
                    host.Dispose();
                    Loc.Instance.Apply("en");
                }
            }
            finally
            {
                try
                {
                    Directory.Delete(home, recursive: true);
                }
                catch (IOException)
                {
                    // The log file may still be open; the temp folder is cleaned later.
                }
            }
        });
    }
}
