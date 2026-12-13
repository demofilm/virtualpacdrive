using VirtualPacDrive.Core.Model;
using VirtualPacDrive.Core.Rendering;
using VirtualPacDrive.Tests.Support;
using VirtualPacDrive.UI.Localization;
using VirtualPacDrive.UI.ViewModels;
using AvKey = Avalonia.Input.Key;
using AvMods = Avalonia.Input.KeyModifiers;

namespace VirtualPacDrive.Tests.Ui;

/// <summary>The deck page and the key editor: everything a person does there, on a simulated deck.</summary>
public class DeckViewModelTests
{
    private static (int R, int G, int B) Plate(KeyImage image)
    {
        int i = (12 * image.Width + 30) * 4;
        return (image.Bgra[i + 2], image.Bgra[i + 1], image.Bgra[i]);
    }

    private static void Edit(UiHarness ui) => ui.Settle();

    [Fact]
    public void Opens_on_the_active_profile_with_all_32_keys()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness(withServer: true);
            var deck = ui.Deck;
            Assert.Equal(32, deck.Cells.Count);
            Assert.Equal(EngineHarness.MsmeProfile, deck.SelectedProfileName);
            Assert.Contains(EngineHarness.KeyboardProfile, deck.ProfileNames);
            Assert.Contains(EngineHarness.WiringProfile, deck.ProfileNames);
            Assert.Equal(3, deck.ProfileNames.Count);

            Assert.Equal(0, deck.SelectedSlot);
            Assert.True(deck.Cells[0].IsSelected);
            Assert.True(deck.Editor.HasKey);
            Assert.Equal("HOLD 1", deck.Editor.Label);
            Assert.Equal(3m, deck.Editor.Channel);
            Assert.Equal("D1", deck.Editor.KeyName);

            ui.Settle();
            Assert.NotNull(deck.Cells[0].Image);
            Assert.Contains("HOLD 1", deck.Cells[0].ToolTipText);
            Assert.Contains("3", deck.Cells[0].Badge);
            Assert.Equal(Loc.T("deck.cell.empty"), deck.Cells[20].ToolTipText);
            Assert.True(deck.ShowWelcome);
        });
    }

    [Fact]
    public void Clicking_a_key_in_edit_mode_selects_it_and_presses_nothing()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness(withServer: true);
            ui.Engine.WaitForLink();
            var deck = ui.Deck;
            deck.PointerOnCell(5, down: true);
            deck.PointerOnCell(5, down: false);
            Assert.Equal(5, deck.SelectedSlot);
            Assert.True(deck.Cells[5].IsSelected);
            Assert.False(deck.Cells[0].IsSelected);
            Assert.Equal("START", deck.Editor.Label);
            Assert.Equal(0m, deck.Editor.Channel);
            Assert.Equal("Space", deck.Editor.KeyName);
            Wait.Never("a press in edit mode", () => ui.Engine.Server!.Buttons.Count > 0);
            Assert.Equal(0, ui.Panel.LinkPressesSent);
        });
    }

    [Fact]
    public void Editing_the_label_changes_the_profile_the_picture_and_the_file_without_touching_the_old_copy()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var deck = ui.Deck;
            deck.Select(5);
            ui.Settle();
            var before = ui.Panel.ActiveProfile;
            var pictureBefore = ui.Engine.Deck.ImageOf(5)!.Bgra.ToArray();

            ui.Editor.Label = "GO";
            ui.Settle();

            Assert.Equal("GO", ui.Panel.ActiveProfile.Keys[5]!.Label);
            Assert.Equal("START", before.Keys[5]!.Label);
            Assert.NotEqual(pictureBefore, ui.Engine.Deck.ImageOf(5)!.Bgra);
            Assert.Equal("GO", deck.Cells[5].ToolTipText.Split("  ·  ")[0]);

            deck.FlushSave();
            var onDisk = ui.Engine.Store.LoadAll().First(p => p.Name == EngineHarness.MsmeProfile);
            Assert.Equal("GO", onDisk.Keys[5]!.Label);
        });
    }

    [Fact]
    public void A_typed_colour_changes_the_lit_key_and_a_bad_colour_is_refused()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var deck = ui.Deck;
            deck.Select(0);
            deck.ShowLit = true;

            ui.Editor.ColorHex = "#12ab34";
            ui.Settle();
            Assert.True(ui.Editor.ColorValid);
            Assert.Equal("#12AB34", ui.Panel.ActiveProfile.Keys[0]!.Color);
            var (r, g, b) = Plate(ui.Engine.Deck.ImageOf(0)!);
            Assert.True(g > 140 && g > r + 60 && g > b + 40, $"plate is ({r},{g},{b}): not green");

            ui.Editor.ColorHex = "#12";
            Assert.False(ui.Editor.ColorValid);
            Assert.Equal("#12AB34", ui.Panel.ActiveProfile.Keys[0]!.Color);

            ui.Editor.ColorHex = "ff0000";
            Assert.True(ui.Editor.ColorValid);
            Assert.Equal("#FF0000", ui.Panel.ActiveProfile.Keys[0]!.Color);

            ui.Editor.ColorHex = "not a colour";
            Assert.False(ui.Editor.ColorValid);
            Assert.Equal("#FF0000", ui.Panel.ActiveProfile.Keys[0]!.Color);
        });
    }

    [Fact]
    public void The_colour_swatches_and_used_colours_set_the_colour()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            ui.Deck.Select(0);
            var swatch = ui.Editor.Swatches.First(s => s.Hex == Presets.Green);
            swatch.Apply.Execute(null);
            Assert.Equal(Presets.Green, ui.Panel.ActiveProfile.Keys[0]!.Color, ignoreCase: true);
            Assert.Equal(Presets.Green, ui.Editor.ColorHex, ignoreCase: true);

            Assert.True(ui.Editor.HasUsedColors);
            Assert.Contains(ui.Editor.UsedColors, c => string.Equals(c.Hex, Presets.Red, StringComparison.OrdinalIgnoreCase));
            ui.Editor.UsedColors.First(c => string.Equals(c.Hex, Presets.Red, StringComparison.OrdinalIgnoreCase)).Apply.Execute(null);
            Assert.Equal(Presets.Red, ui.Panel.ActiveProfile.Keys[0]!.Color, ignoreCase: true);
        });
    }

    [Fact]
    public void Ready_made_buttons_fill_name_colour_and_key_and_keep_the_channel()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            ui.Deck.Select(16);
            Assert.False(ui.Editor.HasKey);

            ui.Editor.PresetChips.First(c => c.Label == "NEEM CLUB").Apply.Execute(null);
            var key = ui.Panel.ActiveProfile.Keys[16]!;
            Assert.Contains("NEEM", key.Label);
            Assert.Contains("CLUB", key.Label);
            Assert.Equal(Presets.Purple, key.Color, ignoreCase: true);
            Assert.Equal("C", key.Key);
            Assert.Equal(-1, key.Channel);
            Assert.True(ui.Editor.HasKey);

            // The user's own list of names is all there.
            var labels = ui.Editor.PresetChips.Select(c => c.Label).ToList();
            foreach (string wanted in new[] { "HOLD 1", "HOLD 2", "HOLD 3", "HOLD 4", "HELD", "START", "INZET", "NEEM METER", "NEEM CLUB", "UITBETALEN" })
            {
                Assert.Contains(wanted, labels);
            }
        });
    }

    [Fact]
    public void Create_clear_copy_paste_and_move_a_key()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var deck = ui.Deck;
            deck.Select(20);
            Assert.False(ui.Editor.HasKey);
            ui.Editor.CreateKeyCommand.Execute(null);
            Assert.True(ui.Editor.HasKey);
            Assert.Equal(Loc.T("editor.newkey"), ui.Panel.ActiveProfile.Keys[20]!.Label);
            ui.Editor.ClearKeyCommand.Execute(null);
            Assert.Null(ui.Panel.ActiveProfile.Keys[20]);
            Assert.False(ui.Editor.HasKey);

            deck.Select(1);
            Assert.False(ui.Editor.PasteKeyCommand.CanExecute(null));
            ui.Editor.CopyKeyCommand.Execute(null);
            Assert.True(deck.HasCopiedKey);
            deck.Select(17);
            Assert.True(ui.Editor.PasteKeyCommand.CanExecute(null));
            ui.Editor.PasteKeyCommand.Execute(null);
            var pasted = ui.Panel.ActiveProfile.Keys[17]!;
            Assert.Equal("HOLD 2", pasted.Label);
            Assert.Equal(4, pasted.Channel);
            Assert.NotSame(ui.Panel.ActiveProfile.Keys[1], pasted);

            ui.Editor.MoveCommand.Execute("right");
            Assert.Null(ui.Panel.ActiveProfile.Keys[17]);
            Assert.Equal("HOLD 2", ui.Panel.ActiveProfile.Keys[18]!.Label);
            Assert.Equal(18, deck.SelectedSlot);
            ui.Editor.MoveCommand.Execute("down");
            Assert.Equal("HOLD 2", ui.Panel.ActiveProfile.Keys[26]!.Label);
            Assert.Equal(26, deck.SelectedSlot);

            // Not off the edge of the deck.
            deck.Select(31);
            var before = ui.Panel.ActiveProfile;
            ui.Editor.MoveCommand.Execute("right");
            ui.Editor.MoveCommand.Execute("down");
            Assert.Same(before, ui.Panel.ActiveProfile);
        });
    }

    [Fact]
    public void Capturing_a_keyboard_key_for_the_key()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            ui.Deck.Select(0);
            var editor = ui.Editor;

            Assert.True(editor.Capture(AvKey.D2, AvMods.None));
            Assert.Equal("D2", editor.KeyName);
            Assert.Equal("D2", ui.Panel.ActiveProfile.Keys[0]!.Key);
            Assert.Equal(KeyModifiers.None, ui.Panel.ActiveProfile.Keys[0]!.Modifiers);
            Assert.False(editor.MsmeKeyWarning);

            // A bare modifier waits for the real key.
            Assert.True(editor.Capture(AvKey.LeftShift, AvMods.Shift));
            Assert.Equal("D2", editor.KeyName);

            Assert.True(editor.Capture(AvKey.A, AvMods.Control | AvMods.Shift));
            Assert.Equal("A", ui.Panel.ActiveProfile.Keys[0]!.Key);
            Assert.Equal(KeyModifiers.Ctrl | KeyModifiers.Shift, ui.Panel.ActiveProfile.Keys[0]!.Modifiers);
            Assert.True(editor.Ctrl);
            Assert.True(editor.Shift);
            Assert.False(editor.Alt);

            // MSME has no F keys: warned about, because the wiring would be skipped.
            Assert.True(editor.Capture(AvKey.F5, AvMods.None));
            Assert.Equal("F5", editor.KeyName);
            Assert.True(editor.MsmeKeyWarning);
            Assert.True(editor.Capture(AvKey.Space, AvMods.None));
            Assert.False(editor.MsmeKeyWarning);

            // A key the table does not know is refused, with a reason, and nothing changes.
            Assert.True(editor.Capture(AvKey.BrowserBack, AvMods.None));
            Assert.Equal("Space", editor.KeyName);
            Assert.Contains("BrowserBack", editor.CaptureHint);

            editor.ClearKeyboardKeyCommand.Execute(null);
            Assert.Equal("", ui.Panel.ActiveProfile.Keys[0]!.Key);
            Assert.Equal(KeyModifiers.None, ui.Panel.ActiveProfile.Keys[0]!.Modifiers);
        });
    }

    [Fact]
    public void Undo_goes_back_one_change_at_a_time_and_typing_a_name_is_one_change()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var deck = ui.Deck;
            deck.Select(0);
            Assert.False(deck.CanUndo);

            ui.Editor.Label = "A";
            ui.Editor.Label = "AB";
            ui.Editor.Label = "ABC";
            ui.Editor.ColorHex = "#00FF00";
            Assert.True(deck.CanUndo);
            Assert.Equal("ABC", ui.Panel.ActiveProfile.Keys[0]!.Label);

            deck.Undo();
            Assert.Equal(Presets.Yellow, ui.Panel.ActiveProfile.Keys[0]!.Color, ignoreCase: true);
            Assert.Equal("ABC", ui.Panel.ActiveProfile.Keys[0]!.Label);
            Assert.Equal(Presets.Yellow, ui.Editor.ColorHex, ignoreCase: true);

            deck.Undo();
            Assert.Equal("HOLD 1", ui.Panel.ActiveProfile.Keys[0]!.Label);
            Assert.Equal("HOLD 1", ui.Editor.Label);
            Assert.False(deck.CanUndo);
            deck.Undo();    // nothing left: no harm

            // Another profile: the earlier steps do not belong to it.
            ui.Editor.Label = "X";
            Assert.True(deck.CanUndo);
            deck.SelectedProfileName = EngineHarness.KeyboardProfile;
            Assert.False(deck.CanUndo);
        });
    }

    [Fact]
    public void Every_change_reaches_the_disk_in_the_end()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            ui.Deck.Select(2);
            ui.Editor.Label = "ZZ";
            ui.Editor.Dim = 55;
            ui.Editor.Channel = 9;
            ui.Editor.ModeIndex = (int)PressMode.Toggle;
            ui.Editor.LampIndex = (int)LampMode.AlwaysOn;
            ui.Editor.Invert = true;
            ui.Host.Dispose();     // closing the program saves what is still waiting
            var onDisk = new ProfileStore(ui.Engine.Store.Folder).LoadAll().First(p => p.Name == EngineHarness.MsmeProfile).Keys[2]!;
            Assert.Equal("ZZ", onDisk.Label);
            Assert.Equal(55, onDisk.Dim);
            Assert.Equal(9, onDisk.Channel);
            Assert.Equal(PressMode.Toggle, onDisk.Mode);
            Assert.Equal(LampMode.AlwaysOn, onDisk.Lamp);
            Assert.True(onDisk.InvertLamp);
        });
    }

    [Fact]
    public void A_new_profile_can_be_made_from_every_template_and_gets_a_free_name()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var deck = ui.Deck;
            Assert.Equal(Templates.All.Count, deck.Templates.Count);
            foreach (var item in deck.Templates)
            {
                Assert.False(string.IsNullOrWhiteSpace(item.Title));
                Assert.False(string.IsNullOrWhiteSpace(item.Description));
                Assert.NotEqual($"template.{item.Id}.title", item.Title);
            }

            int before = ui.Panel.Profiles.Count;
            deck.Templates.First(t => t.Id == "empty").Create.Execute(null);
            Assert.Equal(before + 1, ui.Panel.Profiles.Count);
            Assert.Equal("New profile", ui.Panel.ActiveProfile.Name);
            Assert.All(ui.Panel.ActiveProfile.Keys, k => Assert.Null(k));
            Assert.Equal("New profile", deck.SelectedProfileName);

            deck.Templates.First(t => t.Id == "empty").Create.Execute(null);
            Assert.Equal("New profile (2)", ui.Panel.ActiveProfile.Name);

            // The Dutch cabinet already exists with this name: a free one is chosen, the old one is untouched.
            deck.Templates.First(t => t.Id == "nl-msme").Create.Execute(null);
            Assert.Equal($"{EngineHarness.MsmeProfile} (2)", ui.Panel.ActiveProfile.Name);
            Assert.Contains(ui.Engine.Store.LoadAll(), p => p.Name == EngineHarness.MsmeProfile);
            Assert.Equal("START", ui.Panel.ActiveProfile.Keys[5]!.Label);
            Assert.Equal(0, ui.Panel.ActiveProfile.Keys[5]!.Channel);

            deck.Templates.First(t => t.Id == "wiring").Create.Execute(null);
            Assert.Equal("31", ui.Panel.ActiveProfile.Keys[31]!.Label);
        });
    }

    [Fact]
    public void Duplicate_rename_and_delete_a_profile()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var deck = ui.Deck;

            deck.DuplicateCommand.Execute(null);
            string copy = $"{EngineHarness.MsmeProfile} {Loc.T("deck.copy.suffix")}";
            Assert.Equal(copy, ui.Panel.ActiveProfile.Name);
            Assert.Equal("START", ui.Panel.ActiveProfile.Keys[5]!.Label);
            Assert.Equal(4, ui.Panel.Profiles.Count);
            deck.DuplicateCommand.Execute(null);
            Assert.Equal($"{copy} (2)", ui.Panel.ActiveProfile.Name);

            ui.Platform.Prompts.Enqueue("Mijn kast");
            ((AsyncCommand)deck.RenameCommand).RunAsync().GetAwaiter().GetResult();
            Assert.Equal("Mijn kast", ui.Panel.ActiveProfile.Name);
            Assert.Equal("Mijn kast", deck.SelectedProfileName);
            Assert.Contains(ui.Engine.Store.LoadAll(), p => p.Name == "Mijn kast");
            Assert.DoesNotContain(ui.Engine.Store.LoadAll(), p => p.Name == $"{copy} (2)");

            // A name that is taken is refused, and said so.
            ui.Platform.Prompts.Enqueue(EngineHarness.KeyboardProfile);
            ((AsyncCommand)deck.RenameCommand).RunAsync().GetAwaiter().GetResult();
            Assert.Equal("Mijn kast", ui.Panel.ActiveProfile.Name);
            Assert.Equal("Mijn kast", deck.ProfileNameEdit);
            Assert.Contains(EngineHarness.KeyboardProfile, ui.Panel.LastNotice);

            // Cancelling the question changes nothing.
            ui.Platform.Prompts.Enqueue(null);
            ((AsyncCommand)deck.RenameCommand).RunAsync().GetAwaiter().GetResult();
            Assert.Equal("Mijn kast", ui.Panel.ActiveProfile.Name);

            // Delete: only after OK.
            ui.Platform.Confirm = false;
            ((AsyncCommand)deck.DeleteCommand).RunAsync().GetAwaiter().GetResult();
            Assert.Equal("Mijn kast", ui.Panel.ActiveProfile.Name);
            Assert.Contains("Mijn kast", ui.Platform.Confirmations[^1]);

            ui.Platform.Confirm = true;
            ((AsyncCommand)deck.DeleteCommand).RunAsync().GetAwaiter().GetResult();
            Assert.DoesNotContain(ui.Panel.Profiles, p => p.Name == "Mijn kast");
            Assert.DoesNotContain(ui.Engine.Store.LoadAll(), p => p.Name == "Mijn kast");
            Assert.NotEqual("Mijn kast", ui.Panel.ActiveProfile.Name);
            ui.Main.Tick();
            Assert.Equal(ui.Panel.ActiveProfile.Name, deck.SelectedProfileName);
        });
    }

    [Fact]
    public void The_last_profile_cannot_be_deleted()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var deck = ui.Deck;
            ui.Platform.Confirm = true;
            while (ui.Panel.Profiles.Count > 1)
            {
                ((AsyncCommand)deck.DeleteCommand).RunAsync().GetAwaiter().GetResult();
            }

            Assert.Single(ui.Panel.Profiles);
            ((AsyncCommand)deck.DeleteCommand).RunAsync().GetAwaiter().GetResult();
            Assert.Single(ui.Panel.Profiles);
            Assert.Equal(Loc.T("deck.delete.last"), ui.Platform.LastMessage);
        });
    }

    [Fact]
    public void Export_and_import_a_profile_through_a_file()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var deck = ui.Deck;
            deck.Select(5);
            ui.Editor.Label = "STARTEN";
            string file = ui.Engine.Temp.Combine("export", "mijn-kast.json");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);

            ui.Platform.Files.Enqueue(file);
            ((AsyncCommand)deck.ExportCommand).RunAsync().GetAwaiter().GetResult();
            Assert.True(File.Exists(file));
            Assert.Contains("STARTEN", File.ReadAllText(file));
            Assert.Contains(file, ui.Panel.LastNotice);

            // Remove the profile and bring it back from the file.
            deck.Templates.First(t => t.Id == "empty").Create.Execute(null);
            ui.Panel.Delete(EngineHarness.MsmeProfile);
            ui.Main.Tick();
            Assert.DoesNotContain(ui.Panel.Profiles, p => p.Name == EngineHarness.MsmeProfile);

            ui.Platform.Files.Enqueue(file);
            ((AsyncCommand)deck.ImportCommand).RunAsync().GetAwaiter().GetResult();
            Assert.Equal(EngineHarness.MsmeProfile, ui.Panel.ActiveProfile.Name);
            Assert.Equal("STARTEN", ui.Panel.ActiveProfile.Keys[5]!.Label);

            // Rubbish is refused with a message, and nothing is lost.
            string bad = ui.Engine.Temp.Combine("bad.json");
            File.WriteAllText(bad, "{ this is not a profile");
            int count = ui.Panel.Profiles.Count;
            ui.Platform.Files.Enqueue(bad);
            ((AsyncCommand)deck.ImportCommand).RunAsync().GetAwaiter().GetResult();
            Assert.Equal(count, ui.Panel.Profiles.Count);
            Assert.Contains(Loc.F("deck.import.failed", "").Trim(), ui.Platform.LastMessage[..Loc.F("deck.import.failed", "").Trim().Length]);

            // Cancelling the file dialog does nothing.
            ((AsyncCommand)deck.ImportCommand).RunAsync().GetAwaiter().GetResult();
            Assert.Equal(count, ui.Panel.Profiles.Count);
        });
    }

    [Fact]
    public void Choosing_another_profile_in_the_list_switches_the_deck()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var deck = ui.Deck;
            deck.SelectedProfileName = EngineHarness.KeyboardProfile;
            Assert.Equal(EngineHarness.KeyboardProfile, ui.Panel.ActiveProfile.Name);
            Assert.Equal(1, deck.TargetIndex);
            Assert.Equal("MFME", deck.MatchProcess);
            Assert.Equal("HOLD 1", ui.Editor.Label);

            // The deck key "next profile" does the same from the other side: the window follows.
            ui.Panel.Activate(EngineHarness.WiringProfile);
            ui.Main.Tick();
            Assert.Equal(EngineHarness.WiringProfile, deck.SelectedProfileName);
            Assert.Equal("0", ui.Editor.Label);
            Assert.Equal(0, deck.TargetIndex);
        });
    }

    [Fact]
    public void Profile_settings_change_the_target_the_matching_and_the_name()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var deck = ui.Deck;
            deck.TargetIndex = 1;
            Assert.Equal(InputTarget.Keyboard, ui.Panel.ActiveProfile.Target);
            deck.MatchProcess = "MFME; Fruit";
            deck.MatchTitle = "Jokers";
            deck.Description = "mijn kast";
            Assert.Equal("MFME; Fruit", ui.Panel.ActiveProfile.MatchProcess);
            Assert.Equal("Jokers", ui.Panel.ActiveProfile.MatchTitle);
            Assert.Equal("mijn kast", ui.Panel.ActiveProfile.Description);

            deck.ProfileNameEdit = "  Jokers kast  ";
            deck.CommitName();
            Assert.Equal("Jokers kast", ui.Panel.ActiveProfile.Name);
            Assert.Equal("Jokers kast", deck.SelectedProfileName);
            Assert.True(File.Exists(Path.Combine(ui.Engine.Store.Folder, ProfileStore.FileNameFor("Jokers kast") + ".json")));
            Assert.False(File.Exists(Path.Combine(ui.Engine.Store.Folder, ProfileStore.FileNameFor(EngineHarness.MsmeProfile) + ".json")));

            // An empty name is not a name.
            deck.ProfileNameEdit = "   ";
            deck.CommitName();
            Assert.Equal("Jokers kast", ui.Panel.ActiveProfile.Name);
            Assert.Equal("Jokers kast", deck.ProfileNameEdit);
        });
    }

    [Fact]
    public void Play_mode_presses_buttons_to_msme_like_the_deck_does()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness(withServer: true);
            ui.Engine.WaitForLink();
            var deck = ui.Deck;
            deck.PlayMode = true;
            Assert.False(deck.EditMode);

            deck.PointerOnCell(0, down: true);
            Wait.For("button 3 down", () => ui.Engine.Server!.Buttons.Contains((3, true)));
            Assert.Equal(0, deck.SelectedSlot);                  // a click in play mode does not select
            deck.PointerOnCell(0, down: false);
            Wait.For("button 3 up", () => ui.Engine.Server!.Buttons.Contains((3, false)));
            Assert.True(deck.Cells[0].IsDown == false);

            // Two clicks at once on the same key are one press.
            deck.PointerOnCell(5, down: true);
            deck.PointerOnCell(5, down: true);
            deck.PointerOnCell(5, down: false);
            deck.PointerOnCell(5, down: false);
            Wait.For("button 0 released", () => ui.Engine.Server!.Buttons.Count(b => b.Button == 0) == 2);
            Assert.Equal(2, ui.Engine.Server!.Buttons.Count(b => b.Button == 0));

            deck.PlayMode = false;
            Assert.True(deck.EditMode);
        });
    }

    [Fact]
    public void Play_mode_types_the_keyboard_key_into_mfme_but_not_into_other_windows()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var deck = ui.Deck;
            deck.SelectedProfileName = EngineHarness.KeyboardProfile;
            deck.PlayMode = true;

            ui.Engine.Foreground.Set("MFME", "Jokers");
            deck.PointerOnCell(0, down: true);
            deck.PointerOnCell(0, down: false);
            Wait.For("D1 typed", () => ui.Engine.Keys.Events.Contains("up:D1"));
            Assert.Equal(["down:D1", "up:D1"], ui.Engine.Keys.Events);

            // The window in front is something else (the user's browser, this program): not one key is typed.
            ui.Engine.Keys.Clear();
            ui.Engine.Foreground.Set("chrome", "Some page");
            deck.PointerOnCell(1, down: true);
            deck.PointerOnCell(1, down: false);
            Wait.Never("typing into another program", () => ui.Engine.Keys.Events.Count > 0);
            Assert.True(ui.Panel.PressesBlocked > 0);
        });
    }

    [Fact]
    public void Test_press_taps_the_key_once()
    {
        Ui.RunAsync(async () =>
        {
            using var ui = new UiHarness(withServer: true);
            ui.Engine.WaitForLink();
            ui.Deck.Select(0);
            await ((AsyncCommand)ui.Editor.TestPressCommand).RunAsync();
            Wait.For("tap", () => ui.Engine.Server!.Buttons.Count >= 2);
            Assert.Equal([(3, true), (3, false)], ui.Engine.Server!.Buttons);

            ui.Deck.Select(20);        // an empty slot: nothing to test
            Assert.False(ui.Editor.TestPressCommand.CanExecute(null));
        });
    }

    [Fact]
    public void Show_lit_lights_every_key_and_leaving_the_page_puts_it_out()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var deck = ui.Deck;
            ui.Settle();
            int dark = ui.Engine.Brightness(0);
            Assert.False(ui.Panel.PreviewLit);

            deck.ShowLit = true;
            ui.Settle();
            Assert.True(ui.Panel.PreviewLit);
            Assert.True(ui.Engine.Brightness(0) > dark + 100, $"{ui.Engine.Brightness(0)} vs {dark}");

            // Play mode shows the real state again.
            deck.PlayMode = true;
            Assert.False(deck.ShowLit);
            Assert.False(ui.Panel.PreviewLit);

            deck.PlayMode = false;
            deck.ShowLit = true;
            ui.Main.Page = MainViewModel.PageSettings;
            Assert.False(deck.ShowLit);
            Assert.False(ui.Panel.PreviewLit);
            ui.Settle();
            Assert.Equal(dark, ui.Engine.Brightness(0));
        });
    }

    [Fact]
    public void The_welcome_card_goes_away_for_good()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            Assert.True(ui.Deck.ShowWelcome);
            ui.Deck.DismissWelcomeCommand.Execute(null);
            Assert.False(ui.Deck.ShowWelcome);
            Assert.True(ui.Config.WelcomeDismissed);
            ui.Host.SaveConfigNow();
            Assert.Contains("welcomeDismissed", File.ReadAllText(ui.Host.ConfigPath), StringComparison.OrdinalIgnoreCase);
        });
    }
}
