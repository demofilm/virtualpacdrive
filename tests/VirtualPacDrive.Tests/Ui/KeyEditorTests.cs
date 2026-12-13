using VirtualPacDrive.Core.Model;
using VirtualPacDrive.Tests.Support;
using VirtualPacDrive.UI.Localization;
using VirtualPacDrive.UI.ViewModels;

namespace VirtualPacDrive.Tests.Ui;

/// <summary>The key editor's smaller parts: what it shows for each action, the hints, the route text, the eyedropper.</summary>
public class KeyEditorTests
{
    [Fact]
    public void The_channel_hint_names_the_pacdrive_and_the_output()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            ui.Deck.Select(0);
            ui.Editor.Channel = 17;
            Assert.Equal(17, ui.Panel.ActiveProfile.Keys[0]!.Channel);
            Assert.Equal(Loc.F("editor.channel.hint", 17, 2, 1), ui.Editor.ChannelHint);
            Assert.Contains("PacDrive 2", ui.Editor.ChannelHint);
            Assert.Contains("output 1", ui.Editor.ChannelHint);

            ui.Editor.Channel = 3;
            Assert.Contains("PacDrive 1", ui.Editor.ChannelHint);
            Assert.Contains("output 3", ui.Editor.ChannelHint);

            ui.Editor.Channel = -1;
            Assert.Equal(Loc.T("editor.channel.none"), ui.Editor.ChannelHint);
            ui.Editor.Channel = null;       // an empty number box
            Assert.Equal(-1, ui.Panel.ActiveProfile.Keys[0]!.Channel);
            ui.Editor.Channel = 999;        // far too big: the nearest the engine knows
            Assert.Equal(255, ui.Panel.ActiveProfile.Keys[0]!.Channel);
        });
    }

    [Theory]
    [InlineData(KeyActionKind.Default, true, true, true, false)]
    [InlineData(KeyActionKind.None, false, false, true, false)]
    [InlineData(KeyActionKind.Keyboard, true, true, false, false)]
    [InlineData(KeyActionKind.PanelButton, true, false, true, false)]
    [InlineData(KeyActionKind.NextProfile, false, false, false, false)]
    [InlineData(KeyActionKind.PreviousProfile, false, false, false, false)]
    [InlineData(KeyActionKind.SwitchProfile, false, false, false, true)]
    [InlineData(KeyActionKind.BrightnessUp, false, false, false, false)]
    [InlineData(KeyActionKind.BrightnessDown, false, false, false, false)]
    [InlineData(KeyActionKind.LampTest, false, false, false, false)]
    public void The_editor_shows_only_what_applies_to_the_chosen_action(KeyActionKind action, bool press, bool keyboard, bool channel, bool target)
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            ui.Deck.Select(0);
            ui.Editor.ActionIndex = Array.IndexOf(KeyEditorViewModel.Actions, action);
            Assert.Equal(action, ui.Panel.ActiveProfile.Keys[0]!.Action);
            Assert.Equal(action, ui.Editor.Action);
            Assert.Equal(press, ui.Editor.ShowPressSettings);
            Assert.Equal(keyboard, ui.Editor.ShowKeyboardKey);
            Assert.Equal(channel, ui.Editor.ShowChannel);
            Assert.Equal(target, ui.Editor.ShowTargetProfile);
            Assert.Equal(Loc.T($"editor.action.help.{(int)action}"), ui.Editor.ActionHelp);

            // Going to another key and back shows the same action again.
            ui.Deck.Select(1);
            ui.Deck.Select(0);
            Assert.Equal(action, ui.Editor.Action);
        });
    }

    [Fact]
    public void The_tap_length_is_only_asked_for_a_tap_and_stays_within_reason()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            ui.Deck.Select(0);
            Assert.False(ui.Editor.ShowPulse);
            ui.Editor.ModeIndex = (int)PressMode.Pulse;
            Assert.True(ui.Editor.ShowPulse);
            Assert.Equal(PressMode.Pulse, ui.Panel.ActiveProfile.Keys[0]!.Mode);
            Assert.Equal(Loc.T("editor.mode.help.1"), ui.Editor.ModeHelp);

            ui.Editor.PulseMs = 120;
            Assert.Equal(120, ui.Panel.ActiveProfile.Keys[0]!.PulseMs);
            ui.Editor.PulseMs = 1;
            Assert.Equal(10, ui.Panel.ActiveProfile.Keys[0]!.PulseMs);
            ui.Editor.PulseMs = 99999;
            Assert.Equal(5000, ui.Panel.ActiveProfile.Keys[0]!.PulseMs);

            ui.Editor.ModeIndex = (int)PressMode.Toggle;
            Assert.False(ui.Editor.ShowPulse);
            Assert.Equal(PressMode.Toggle, ui.Panel.ActiveProfile.Keys[0]!.Mode);
            Assert.Equal(Loc.T("editor.mode.help.2"), ui.Editor.ModeHelp);
        });
    }

    [Fact]
    public void The_lamp_mode_and_brightness_reach_the_key()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            ui.Deck.Select(0);
            Assert.True(ui.Editor.ShowInvert);
            ui.Editor.LampIndex = (int)LampMode.AlwaysOn;
            Assert.False(ui.Editor.ShowInvert);
            Assert.Equal(LampMode.AlwaysOn, ui.Panel.ActiveProfile.Keys[0]!.Lamp);
            ui.Settle();
            Assert.True(ui.Panel.IsLit(0), "an always-lit key is lit without any machine");

            ui.Editor.LampIndex = (int)LampMode.Follow;
            ui.Editor.Invert = true;
            ui.Settle();
            Assert.True(ui.Panel.IsLit(0), "reversed: lit while the machine's lamp is off");

            ui.Editor.Dim = 40.4;
            Assert.Equal(40, ui.Panel.ActiveProfile.Keys[0]!.Dim);
            Assert.Equal(Loc.F("editor.dim.value", 40), ui.Editor.DimText);
            ui.Editor.Dim = 500;
            Assert.Equal(100, ui.Panel.ActiveProfile.Keys[0]!.Dim);
            ui.Editor.Dim = -5;
            Assert.Equal(0, ui.Panel.ActiveProfile.Keys[0]!.Dim);
        });
    }

    [Fact]
    public void The_text_colour_can_be_set_and_put_back_to_automatic()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            ui.Deck.Select(0);
            Assert.Equal("", ui.Editor.TextColorHex);
            ui.Editor.TextColorHex = "#ffffff";
            Assert.True(ui.Editor.TextColorValid);
            Assert.Equal("#FFFFFF", ui.Panel.ActiveProfile.Keys[0]!.TextColor);

            ui.Editor.TextColorHex = "zz";
            Assert.False(ui.Editor.TextColorValid);
            Assert.Equal("#FFFFFF", ui.Panel.ActiveProfile.Keys[0]!.TextColor);

            ui.Editor.UseTextColorAutoCommand.Execute(null);
            Assert.True(ui.Editor.TextColorValid);
            Assert.Equal("", ui.Panel.ActiveProfile.Keys[0]!.TextColor);
        });
    }

    [Fact]
    public void The_route_text_says_what_pressing_the_key_really_does()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness(withServer: true);
            ui.Engine.WaitForLink();
            ui.Deck.Select(0);
            ui.Main.Tick();
            Assert.Equal(Loc.F("editor.route.link", 3), ui.Editor.RouteText);

            ui.Editor.ActionIndex = Array.IndexOf(KeyEditorViewModel.Actions, KeyActionKind.None);
            Assert.Equal(Loc.T("editor.route.nothing"), ui.Editor.RouteText);
            ui.Editor.ActionIndex = Array.IndexOf(KeyEditorViewModel.Actions, KeyActionKind.NextProfile);
            Assert.Equal(Loc.T("editor.route.utility"), ui.Editor.RouteText);
            ui.Editor.ActionIndex = Array.IndexOf(KeyEditorViewModel.Actions, KeyActionKind.Keyboard);
            Assert.Equal(Loc.F("editor.route.keyboard", "1"), ui.Editor.RouteText);
            ui.Editor.ActionIndex = 0;

            // MSME goes away: the key is typed instead (when the profile allows), and the text follows by itself.
            ui.Engine.Server!.DropClient();
            Wait.For("link lost", () => !ui.Panel.Link.IsConnected);
            ui.Main.Tick();
            Assert.Equal(Loc.F("editor.route.keyboardfallback", "1"), ui.Editor.RouteText);

            // A keyboard profile never uses the link.
            ui.Deck.SelectedProfileName = EngineHarness.KeyboardProfile;
            Assert.Equal(Loc.F("editor.route.keyboard", "1"), ui.Editor.RouteText);

            // A key without channel and without keyboard key does nothing: the text says so.
            ui.Deck.Select(20);
            ui.Editor.CreateKeyCommand.Execute(null);
            Assert.Equal(Loc.T("editor.route.none"), ui.Editor.RouteText);
        });
    }

    [Fact]
    public void The_eyedropper_takes_the_colour_under_the_pointer_when_enter_is_pressed()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            ui.Deck.Select(0);
            ui.Platform.Cursor = new Rgb(10, 200, 30);
            ui.Editor.PickColorCommand.Execute(null);
            Assert.True(ui.Editor.Picking);
            Assert.Equal("#0AC81E", ui.Editor.PickHex);

            ui.Platform.Cursor = new Rgb(255, 0, 128);     // the mouse moved
            ui.Main.Tick();
            Assert.Equal("#FF0080", ui.Editor.PickHex);
            Assert.Equal(Presets.Yellow, ui.Panel.ActiveProfile.Keys[0]!.Color, ignoreCase: true);   // nothing taken yet

            ui.Editor.ApplyPick();
            Assert.False(ui.Editor.Picking);
            Assert.Equal("#FF0080", ui.Panel.ActiveProfile.Keys[0]!.Color);
            Assert.Equal("#FF0080", ui.Editor.ColorHex);

            // Escape: nothing changes.
            ui.Editor.PickColorCommand.Execute(null);
            ui.Platform.Cursor = new Rgb(1, 2, 3);
            ui.Editor.CancelPick();
            ui.Editor.ApplyPick();
            Assert.False(ui.Editor.Picking);
            Assert.Equal("#FF0080", ui.Panel.ActiveProfile.Keys[0]!.Color);

            // A screen that cannot be read (no colour) leaves the key alone.
            ui.Platform.Cursor = null;
            ui.Editor.PickColorCommand.Execute(null);
            ui.Editor.ApplyPick();
            Assert.Equal("#FF0080", ui.Panel.ActiveProfile.Keys[0]!.Color);
        });
    }

    [Fact]
    public void A_key_that_switches_profile_does_so()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            ui.Deck.Select(20);
            ui.Editor.CreateKeyCommand.Execute(null);
            ui.Editor.ActionIndex = Array.IndexOf(KeyEditorViewModel.Actions, KeyActionKind.SwitchProfile);
            Assert.Contains(EngineHarness.WiringProfile, ui.Editor.ProfileNames);
            ui.Editor.TargetProfile = EngineHarness.WiringProfile;
            Assert.Equal(EngineHarness.WiringProfile, ui.Panel.ActiveProfile.Keys[20]!.TargetProfile);

            ui.Deck.PlayMode = true;
            ui.Deck.PointerOnCell(20, down: true);
            ui.Deck.PointerOnCell(20, down: false);
            Wait.For("profile switched", () => ui.Panel.ActiveProfile.Name == EngineHarness.WiringProfile);
            ui.Main.Tick();
            Assert.Equal(EngineHarness.WiringProfile, ui.Deck.SelectedProfileName);
        });
    }

    [Fact]
    public void The_keys_that_run_the_deck_itself_work_from_the_window()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            ui.Deck.PlayMode = true;
            int slotNext = ui.Panel.ActiveProfile.Keys.ToList().FindIndex(k => k?.Action == KeyActionKind.NextProfile);
            int slotDown = ui.Panel.ActiveProfile.Keys.ToList().FindIndex(k => k?.Action == KeyActionKind.BrightnessDown);
            int slotUp = ui.Panel.ActiveProfile.Keys.ToList().FindIndex(k => k?.Action == KeyActionKind.BrightnessUp);
            Assert.True(slotNext >= 0 && slotDown >= 0 && slotUp >= 0);

            int brightness = ui.Config.Brightness;
            ui.Deck.PointerOnCell(slotDown, true);
            ui.Deck.PointerOnCell(slotDown, false);
            Wait.For("dimmer", () => ui.Config.Brightness < brightness);
            ui.Main.Tick();
            Assert.Equal(ui.Config.Brightness, (int)ui.Main.Settings.Brightness);

            int dimmed = ui.Config.Brightness;
            ui.Deck.PointerOnCell(slotUp, true);
            ui.Deck.PointerOnCell(slotUp, false);
            Wait.For("brighter", () => ui.Config.Brightness > dimmed);

            string before = ui.Panel.ActiveProfile.Name;
            ui.Deck.PointerOnCell(slotNext, true);
            ui.Deck.PointerOnCell(slotNext, false);
            Wait.For("next profile", () => ui.Panel.ActiveProfile.Name != before);
            ui.Main.Tick();
            Assert.Equal(ui.Panel.ActiveProfile.Name, ui.Deck.SelectedProfileName);
        });
    }

    [Fact]
    public void Switching_language_rewrites_the_editor_texts()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness(language: "en");
            ui.Deck.Select(0);
            string english = ui.Editor.Title;
            string englishHint = ui.Editor.ChannelHint;
            Loc.Instance.Apply("nl");
            Assert.NotEqual(english, ui.Editor.Title);
            Assert.StartsWith("Toets 1", ui.Editor.Title);
            Assert.NotEqual(englishHint, ui.Editor.ChannelHint);
            Assert.Contains("uitgang", ui.Editor.ChannelHint);
            Assert.Equal(Loc.T("editor.action.help.0"), ui.Editor.ActionHelp);

            string tip = ui.Deck.Cells[0].ToolTipText;
            Assert.Contains("kanaal 3", tip);
            Assert.Equal(Loc.T("deck.hint.edit"), ui.Deck.ModeHint);
        });
    }
}
