using VirtualPacDrive.Core.Deck;
using VirtualPacDrive.Core.Model;
using VirtualPacDrive.Core.Util;
using VirtualPacDrive.Tests.Support;
using VirtualPacDrive.UI.Localization;
using VirtualPacDrive.UI.Services;
using VirtualPacDrive.UI.ViewModels;

namespace VirtualPacDrive.Tests.Ui;

/// <summary>The Settings page and the Diagnostics page.</summary>
public class SettingsAndDiagnosticsTests
{
    [Fact]
    public void The_language_can_be_changed_and_everything_follows()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness(language: "en");
            var settings = ui.Main.Settings;
            Assert.Equal(0, settings.LanguageIndex);
            Assert.Contains("normal user", settings.AdminText);

            settings.LanguageIndex = 2;
            Assert.Equal("nl", ui.Config.Language);
            Assert.True(Loc.Instance.Dutch);
            Assert.Equal(2, settings.LanguageIndex);
            Assert.Contains("gewone gebruiker", settings.AdminText);
            Assert.Equal(Loc.F("settings.deck.found", 2), settings.DeckCountText);
            Assert.Equal(Loc.T("settings.deck.auto"), settings.Decks[0].Name);

            settings.LanguageIndex = 1;
            Assert.Equal("en", ui.Config.Language);
            Assert.False(Loc.Instance.Dutch);
            settings.LanguageIndex = 0;
            Assert.Equal("auto", ui.Config.Language);
            settings.LanguageIndex = 99;      // clamped
            Assert.Equal("nl", ui.Config.Language);

            ui.Host.SaveConfigNow();
            Assert.Contains("\"nl\"", File.ReadAllText(ui.Host.ConfigPath));
        });
    }

    [Fact]
    public void The_deck_to_use_can_be_chosen_and_a_missing_one_stays_in_the_list()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var settings = ui.Main.Settings;
            Assert.Equal(3, settings.Decks.Count);
            Assert.Equal(Loc.T("settings.deck.auto"), settings.Decks[0].Name);
            Assert.Equal("Stream Deck XL (32)", settings.Decks[1].Name);
            Assert.Equal("Stream Deck Mini (6)", settings.Decks[2].Name);
            Assert.Equal("", settings.SelectedDeck!.Path);

            var first = ui.Panel.Deck;
            settings.SelectedDeck = settings.Decks[1];
            Assert.Equal(@"\\?\hid#test-deck-1", ui.Config.DeckDevicePath);
            Assert.NotSame(first, ui.Panel.Deck);                 // the engine works on the other deck now

            // That deck is unplugged: the choice stays visible instead of silently becoming "automatic".
            ui.Host.DeckLister = () => [];
            settings.RefreshDecks();
            Assert.Equal(2, settings.Decks.Count);
            Assert.Equal(Loc.F("settings.deck.missing", @"\\?\hid#test-deck-1"), settings.Decks[1].Name);
            Assert.Equal(@"\\?\hid#test-deck-1", settings.SelectedDeck!.Path);
            Assert.Equal(Loc.F("settings.deck.found", 0), settings.DeckCountText);

            settings.SelectedDeck = settings.Decks[0];
            Assert.Equal("", ui.Config.DeckDevicePath);
        });
    }

    [Fact]
    public void Brightness_is_set_from_the_page_and_follows_the_deck_keys()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var settings = ui.Main.Settings;
            Assert.Equal(80, settings.Brightness);
            settings.Brightness = 40;
            Assert.Equal(40, ui.Config.Brightness);
            Assert.Equal("40%", settings.BrightnessText);
            Wait.For("deck dimmed", () => ui.Engine.Deck.Brightness == 40);

            settings.Brightness = 1;
            Assert.Equal(5, ui.Config.Brightness);      // never fully dark: the keys would look broken

            ui.Panel.SetBrightness(65);
            settings.Tick();
            Assert.Equal(65, settings.Brightness);
        });
    }

    [Fact]
    public void The_switches_are_kept_and_saved()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var settings = ui.Main.Settings;
            ui.Settle();
            var before = ui.Engine.Deck.ImageOf(0)!.Bgra.ToArray();

            settings.ShowChannelNumbers = true;
            ui.Settle();
            Assert.NotEqual(before, ui.Engine.Deck.ImageOf(0)!.Bgra);       // the channel number is drawn on the key
            settings.ShowChannelNumbers = false;
            ui.Settle();
            Assert.Equal(before, ui.Engine.Deck.ImageOf(0)!.Bgra);

            settings.AutoSwitchProfiles = true;
            settings.StartMinimized = true;
            settings.CloseToTray = false;
            Assert.True(ui.Config.AutoSwitchProfiles);
            Assert.True(ui.Config.StartMinimized);
            Assert.False(ui.Config.CloseToTray);
            ui.Host.SaveConfigNow();
            var loaded = VirtualPacDrive.Core.Config.AppConfig.Load(ui.Host.ConfigPath);
            Assert.True(loaded.AutoSwitchProfiles);
            Assert.True(loaded.StartMinimized);
            Assert.False(loaded.CloseToTray);
        });
    }

    [Fact]
    public void Starting_with_windows_writes_and_removes_one_run_value_and_nothing_else()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var settings = ui.Main.Settings;
            Assert.False(Autostart.IsEnabled(ui.AutostartKey));
            settings.StartWithWindows = true;
            Assert.True(ui.Config.StartWithWindows);
            Assert.True(Autostart.IsEnabled(ui.AutostartKey));
            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ui.AutostartKey))
            {
                Assert.Equal("\"C:\\Program Files\\VirtualPacDrive\\VirtualPacDrive.exe\" --minimized", key!.GetValue(Autostart.ValueName));
                Assert.Single(key.GetValueNames());
            }

            settings.StartWithWindows = false;
            Assert.False(ui.Config.StartWithWindows);
            Assert.False(Autostart.IsEnabled(ui.AutostartKey));

            // The real Run key was never touched by this test.
            Assert.NotEqual(Autostart.RunKeyPath, ui.AutostartKey);
        });
    }

    [Fact]
    public void Restart_as_administrator_and_the_folder_buttons_ask_windows()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var settings = ui.Main.Settings;
            Assert.Equal(!settings.IsAdministrator, settings.RestartAdminCommand.CanExecute(null));
            if (!settings.IsAdministrator)
            {
                settings.RestartAdminCommand.Execute(null);
                Assert.Equal(1, ui.Platform.Restarts);
            }

            settings.OpenDataFolderCommand.Execute(null);
            settings.OpenProfilesFolderCommand.Execute(null);
            Assert.Equal([AppPaths.Root, AppPaths.ProfilesFolder], ui.Platform.Opened);
            Assert.Equal(AppPaths.Root, settings.DataFolder);
        });
    }

    // ---- diagnostics ----------------------------------------------------------------------------------------------------

    [Fact]
    public void The_lamps_show_what_msme_and_mfme_switch_on_with_a_colour_per_pacdrive()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness(withServer: true);
            ui.Engine.WaitForLink();
            var diag = ui.Main.Diagnostics;
            diag.Refresh();
            Assert.Equal(32, diag.Lamps.Count);
            Assert.All(diag.Lamps, l => Assert.False(l.IsLit));
            Assert.Equal(Loc.T("diag.linklamps.none"), diag.LinkLamps);

            ui.Engine.Server!.SendLamps((3, 255), (20, 128));              // MSME Link: lamp numbers are MSME's own
            Wait.For("MSME lamps", () => ui.Panel.Link.LitLamps().Count == 2);
            diag.Refresh();
            Assert.Equal(Loc.F("diag.linklamps", "3, 20 (50%)"), diag.LinkLamps);

            ui.Engine.Server.SendOutputs();
            ui.Engine.Shared.WriteForTest(0, 1 << 5);                      // MFME: PacDrive 1, output 5
            ui.Engine.Shared.WriteForTest(1, 1);                           // MFME: PacDrive 2, output 0 = channel 16
            Wait.For("MFME lamps", () => ui.Panel.BusLamp(5) && ui.Panel.BusLamp(16));
            diag.Refresh();
            Assert.True(diag.Lamps[5].IsLit);
            Assert.True(diag.Lamps[16].IsLit);
            Assert.False(diag.Lamps[4].IsLit);
            Assert.NotEqual(diag.Lamps[5].Fill, diag.Lamps[4].Fill);
            Assert.NotEqual(diag.Lamps[5].Fill, diag.Lamps[16].Fill);       // amber for PacDrive 1, cyan for PacDrive 2
        });
    }

    [Fact]
    public void The_counters_count_what_was_sent_and_never_show_the_key()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness(withServer: true);
            ui.Engine.WaitForLink();
            ui.Deck.PlayMode = true;
            ui.Deck.PointerOnCell(0, true);
            ui.Deck.PointerOnCell(0, false);
            Wait.For("press sent", () => ui.Panel.LinkPressesSent >= 1);
            var diag = ui.Main.Diagnostics;
            diag.Refresh();
            Assert.StartsWith(Loc.T("diag.counters").Split(':')[0], diag.Counters);
            Assert.Contains(": 1", diag.Counters);
            Assert.DoesNotContain("secret", diag.Counters);
        });
    }

    [Fact]
    public void Copy_diagnostics_puts_the_report_on_the_clipboard_without_the_msme_secret()
    {
        Ui.RunAsync(async () =>
        {
            using var ui = new UiHarness(withServer: true);
            ui.Engine.WaitForLink();
            string secret = ui.Engine.Engine.Identity.Secret;        // what the stand-in MSME handed out
            Assert.NotEmpty(secret);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            await ((AsyncCommand)ui.Main.Diagnostics.CopyCommand).RunAsync();
            Assert.True(watch.ElapsedMilliseconds < 3000, $"building the report took {watch.ElapsedMilliseconds} ms: it runs on the window's thread");
            Assert.NotNull(ui.Platform.Clipboard);
            Assert.Contains("Virtual PacDrive", ui.Platform.Clipboard);
            Assert.Contains(EngineHarness.MsmeProfile, ui.Platform.Clipboard);
            Assert.Contains("status: Connected", ui.Platform.Clipboard);
            Assert.Contains("paired with MSME (secret kept): True", ui.Platform.Clipboard);
            Assert.DoesNotContain(secret, ui.Platform.Clipboard);
            Assert.Equal(Loc.T("diag.copied"), ui.Panel.LastNotice);
        });
    }

    [Fact]
    public void The_lamp_test_runs_to_the_end_and_leaves_the_keys_as_they_were()
    {
        Ui.RunAsync(async () =>
        {
            using var ui = new UiHarness();
            ui.Settle();
            int before = ui.Engine.Brightness(0);
            await ((AsyncCommand)ui.Main.Diagnostics.LampTestCommand).RunAsync();
            ui.Settle();
            Assert.Equal(before, ui.Engine.Brightness(0));
        });
    }

    [Fact]
    public void The_pretend_mfme_runs_a_light_along_all_32_outputs_through_the_dll_path()
    {
        Ui.RunAsync(async () =>
        {
            using var ui = new UiHarness();
            var diag = ui.Main.Diagnostics;
            Assert.True(diag.DemoCommand.CanExecute(null));
            var seen = new HashSet<int>();
            using var stop = new CancellationTokenSource();
            var watcher = Task.Run(() =>
            {
                while (!stop.IsCancellationRequested)
                {
                    for (int ch = 0; ch < 32; ch++)
                    {
                        if (ui.Panel.BusLamp(ch))
                        {
                            lock (seen)
                            {
                                seen.Add(ch);
                            }
                        }
                    }

                    Thread.Sleep(4);
                }
            });

            await ((AsyncCommand)diag.DemoCommand).RunAsync();
            stop.Cancel();
            await watcher;
            Assert.Equal(Loc.T("diag.demo.done"), diag.DemoText);
            lock (seen)
            {
                Assert.True(seen.Count >= 28, $"the light was seen on {seen.Count} of 32 outputs");
            }

            Wait.For("all dark again", () => Enumerable.Range(0, 32).All(ch => !ui.Panel.BusLamp(ch)));
        });
    }

    [Fact]
    public void The_pretend_mfme_does_not_disturb_a_real_one()
    {
        Ui.RunAsync(async () =>
        {
            using var ui = new UiHarness();
            ui.Engine.Shared.WriteForTest(0, 1);                              // a program is using the DLL right now
            Wait.For("client seen", () => ui.Panel.Mfme.Active);
            await ((AsyncCommand)ui.Main.Diagnostics.DemoCommand).RunAsync();
            Assert.Equal(Loc.T("diag.demo.busy"), ui.Main.Diagnostics.DemoText);
            Assert.True(ui.Panel.BusLamp(0), "the real program's lamp was left alone");
        });
    }

    [Fact]
    public void The_log_is_shown_while_the_page_is_open_and_can_be_cleared()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var diag = ui.Main.Diagnostics;
            Log.Info("diagnostics-test-line-1");
            diag.Refresh();
            Assert.DoesNotContain("diagnostics-test-line-1", diag.LogText);       // the page is not on screen: not worth the work

            ui.Main.Page = MainViewModel.PageDiagnostics;
            Assert.True(diag.IsVisible);
            Log.Info("diagnostics-test-line-2");
            diag.Refresh();
            Assert.Contains("diagnostics-test-line-2", diag.LogText);

            diag.ClearLogCommand.Execute(null);
            Assert.DoesNotContain("diagnostics-test-line-2", diag.LogText);
            ui.Main.Page = MainViewModel.PageDeck;
            Assert.False(diag.IsVisible);
        });
    }

    [Fact]
    public void A_failing_button_is_reported_in_the_status_bar_not_swallowed()
    {
        Ui.RunAsync(async () =>
        {
            using var ui = new UiHarness();
            _ = ui.Main;                                   // the window's view model listens for failures
            var broken = new AsyncCommand(() => throw new InvalidOperationException("kapot-test"));
            await broken.RunAsync();
            Assert.Contains("kapot-test", ui.Panel.LastNotice);
            ui.Main.Tick();
            Assert.Contains("kapot-test", ui.Main.Notice);
            Assert.True(ui.Main.HasNotice);

            var brokenSync = new RelayCommand(() => throw new InvalidOperationException("kapot-sync"));
            brokenSync.Execute(null);
            Assert.Contains("kapot-sync", ui.Panel.LastNotice);
        });
    }

    [Fact]
    public void The_help_page_knows_where_the_manual_is()
    {
        Ui.RunAsync(async () =>
        {
            using var ui = new UiHarness();
            var help = ui.Main.Help;
            Assert.EndsWith(Path.Combine("docs", "manual-en.html"), HelpViewModel.ManualPath("en"));
            Assert.EndsWith(Path.Combine("docs", "manual-nl.html"), HelpViewModel.ManualPath("nl"));
            Assert.EndsWith("manual-en.html", HelpViewModel.ManualPath());
            Loc.Instance.Apply("nl");
            Assert.EndsWith("manual-nl.html", HelpViewModel.ManualPath());
            Assert.Equal(Loc.F("help.version", help.Version), help.VersionText);
            Assert.Matches(@"^\d+\.\d+\.\d+", help.Version);

            // The manual is part of the program: it must be in the repository, in both languages.
            foreach (string language in new[] { "nl", "en" })
            {
                string path = HelpViewModel.ManualPath(language);
                Assert.True(File.Exists(path), $"the manual is missing: {path}");
                await help.OpenManualAsync(language);
                Assert.Contains(path, ui.Platform.Opened);
            }
        });
    }
}
