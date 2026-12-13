using VirtualPacDrive.Core.Deck;
using VirtualPacDrive.Core.Engine;
using VirtualPacDrive.Core.Input;
using VirtualPacDrive.Core.Model;
using VirtualPacDrive.Tests.Support;

namespace VirtualPacDrive.Tests;

public class EngineDrawingTests
{
    [Fact]
    public void Start_draws_every_key_of_the_profile_on_the_deck()
    {
        using var h = new EngineHarness();
        var profile = h.Engine.ActiveProfile;
        for (int slot = 0; slot < 32; slot++)
        {
            var image = h.Deck.ImageOf(slot);
            Assert.NotNull(image);
            Assert.Equal(96, image!.Width);
            bool allBlack = image.Bgra.Where((_, i) => i % 4 != 3).All(b => b == 0);
            Assert.Equal(profile.Keys[slot] is null, allBlack);
        }
    }

    [Fact]
    public void A_key_whose_lamp_is_on_is_brighter_than_one_whose_lamp_is_off_and_only_that_key_is_rewritten()
    {
        using var h = new EngineHarness();
        int hold1 = h.SlotOf("HOLD 1");
        int dark = h.Brightness(hold1);
        int writes = h.Deck.WriteCount;

        h.Shared.WriteForTest(0, 1 << 3);                   // MFME lights PacDrive 1, output 3 = channel 3 = HOLD 1
        h.WaitLit(hold1);
        h.Engine.Flush();

        Assert.True(h.Brightness(hold1) > dark * 2, "HOLD 1 is lit on the deck");
        Assert.Equal(writes + 1, h.Deck.WriteCount);       // one key written, not all 32

        h.Engine.Flush();
        Assert.Equal(writes + 1, h.Deck.WriteCount);       // nothing changed: nothing written

        h.Shared.WriteForTest(0, 0);
        h.WaitLit(hold1, false);
        h.Engine.Flush();
        Assert.Equal(dark, h.Brightness(hold1));
        Assert.Equal(writes + 2, h.Deck.WriteCount);
    }

    [Fact]
    public void Mfme_outputs_of_both_virtual_pacdrives_reach_the_keys_with_channel_device_times_16_plus_output()
    {
        using var h = new EngineHarness();
        Assert.True(h.Engine.Activate(EngineHarness.WiringProfile));
        h.Engine.Flush();

        h.Shared.WriteForTest(0, 0x8001);                   // device 1: outputs 0 and 15
        h.Shared.WriteForTest(1, 0x8001);                   // device 2: outputs 0 and 15 = channels 16 and 31
        foreach (int slot in new[] { 0, 15, 16, 31 })
        {
            h.WaitLit(slot);
        }

        for (int slot = 0; slot < 32; slot++)
        {
            Assert.Equal(slot is 0 or 15 or 16 or 31, h.Engine.IsLit(slot));
        }

        Assert.True(h.Engine.BusLamp(16) && h.Engine.BusLamp(31) && !h.Engine.BusLamp(17));
    }

    [Fact]
    public void Lamps_from_msme_light_the_keys_and_go_out_when_msme_goes_away()
    {
        using var h = new EngineHarness(withServer: true);
        h.WaitForLink();
        int start = h.SlotOf("START");
        int hold2 = h.SlotOf("HOLD 2");

        h.Server!.SendOutput(0, true);                      // channel 0 = START
        h.WaitLit(start);
        Assert.False(h.Engine.IsLit(hold2));

        h.Server.SendOutputs(4, 5);                         // the whole picture: HOLD 2 and HOLD 3 on, START off
        h.WaitLit(hold2);
        h.WaitLit(start, false);

        h.Server.DropClient();
        Wait.For("link noticed as lost", () => !h.Engine.Link.IsConnected);
        h.WaitLit(hold2, false);                            // a panel that lost MSME shows nothing, not stale lamps
    }

    [Fact]
    public void Msme_and_mfme_lamps_are_combined()
    {
        using var h = new EngineHarness(withServer: true);
        h.WaitForLink();
        int hold1 = h.SlotOf("HOLD 1");

        h.Server!.SendOutput(3, true);
        h.Shared.WriteForTest(0, 1 << 3);
        h.WaitLit(hold1);

        h.Server.SendOutput(3, false);
        Thread.Sleep(150);
        Assert.True(h.Engine.IsLit(hold1), "MFME still has it on");

        h.Shared.WriteForTest(0, 0);
        h.WaitLit(hold1, false);
    }

    [Fact]
    public void A_lamp_can_be_forced_on_or_off_or_turned_round()
    {
        using var h = new EngineHarness();
        var profile = h.Engine.ActiveProfile.Clone();
        profile.Keys[0] = new KeyDef { Label = "ON", Channel = 3, Lamp = LampMode.AlwaysOn };
        profile.Keys[1] = new KeyDef { Label = "OFF", Channel = 4, Lamp = LampMode.AlwaysOff };
        profile.Keys[2] = new KeyDef { Label = "INV", Channel = 5, InvertLamp = true };
        profile.Keys[3] = new KeyDef { Label = "FOL", Channel = 6 };
        h.Engine.Update(profile);

        Assert.Equal([true, false, true, false], Enumerable.Range(0, 4).Select(h.Engine.IsLit));

        h.Shared.WriteForTest(0, 0b1111 << 3);              // channels 3..6 on
        Wait.For("follow lamp on", () => h.Engine.IsLit(3));
        Assert.Equal([true, false, false, true], Enumerable.Range(0, 4).Select(h.Engine.IsLit));
    }

    [Fact]
    public void Reconnecting_the_deck_writes_all_keys_again()
    {
        using var h = new EngineHarness();
        int before = h.Deck.WriteCount;
        h.Deck.SetConnected(false);
        h.Deck.SetConnected(true);
        Wait.For("redraw after reconnect", () =>
        {
            h.Engine.Flush();
            return h.Deck.WriteCount >= before + 32;
        });
    }

    [Fact]
    public void A_smaller_deck_shows_the_top_left_corner_at_its_own_picture_size_and_keys_map_back()
    {
        var small = new SimulatedDeck(keyCount: 15, keySize: 72, columns: 5);
        using var h = new EngineHarness(deck: small, configure: c => c.KeyboardWhenLinkDown = true);
        h.Engine.Flush();

        for (int deckKey = 0; deckKey < 15; deckKey++)
        {
            Assert.Equal(72, small.ImageOf(deckKey)!.Width);
        }

        // Deck key 5 is row 2, column 1 of the deck = slot 8 (INZET).
        Assert.Equal("INZET", h.Engine.ActiveProfile.Keys[8]!.Label);
        small.Press(5, true);
        small.Press(5, false);
        Assert.Equal(["down:I", "up:I"], h.Keys.Events);   // no link, so the keyboard fallback types the key
    }

    [Fact]
    public void Channel_numbers_can_be_shown_on_the_keys()
    {
        using var h = new EngineHarness();
        var plain = h.Deck.ImageOf(0)!;
        h.Config.ShowChannelNumbers = true;
        h.Engine.ApplyConfig();
        h.Engine.Flush();
        Assert.False(h.Deck.ImageOf(0)!.SamePixels(plain));
    }

    [Fact]
    public async Task The_lamp_test_lights_everything_and_leaves_the_deck_as_it_was()
    {
        using var h = new EngineHarness();
        int hold1 = h.SlotOf("HOLD 1");
        Assert.False(h.Engine.IsLit(hold1));

        var task = h.Engine.LampTestAsync();
        h.WaitLit(hold1);
        Assert.True(h.Engine.IsLit(h.SlotOf("START")));
        await task.WaitAsync(TimeSpan.FromSeconds(8));
        h.Engine.Flush();

        Assert.False(h.Engine.IsLit(hold1));
        Assert.All(Enumerable.Range(0, 32), slot => Assert.False(h.Engine.IsLit(slot)));
    }

    [Fact]
    public void The_version_goes_up_when_something_visible_changes()
    {
        using var h = new EngineHarness();
        long before = h.Engine.Version;
        h.Shared.WriteForTest(0, 1);
        Wait.For("version changed", () => h.Engine.Version > before);
    }
}

public class EnginePressTests
{
    [Fact]
    public void On_an_msme_profile_a_key_is_a_panel_button_over_the_link()
    {
        using var h = new EngineHarness(withServer: true);
        h.WaitForLink();
        int start = h.SlotOf("START");

        h.Deck.Press(start, true);
        h.Deck.Press(start, false);
        h.Deck.Press(h.SlotOf("HOLD 3"), true);
        h.Deck.Press(h.SlotOf("HOLD 3"), false);

        Wait.For("four lines at MSME", () => h.Server!.Buttons.Count == 4);
        Assert.Equal([(0, true), (0, false), (5, true), (5, false)], h.Server!.Buttons);
        Assert.Empty(h.Keys.Events);
        Assert.Equal(2, h.Engine.LinkPressesSent);
    }

    [Fact]
    public void On_a_keyboard_profile_a_key_is_typed_into_mfme()
    {
        using var h = new EngineHarness();
        Assert.True(h.Engine.Activate(EngineHarness.KeyboardProfile));
        h.Foreground.Set("MFME", "MFME - Jokers Wild");

        h.Deck.Press(h.SlotOf("HOLD 1"), true);
        Assert.Equal(["down:D1"], h.Keys.Events);
        h.Deck.Press(h.SlotOf("HOLD 1"), false);
        Assert.Equal(["down:D1", "up:D1"], h.Keys.Events);
        Assert.Equal(1, h.Engine.KeysTyped);
    }

    [Theory]
    [InlineData("MFME", "anything", true)]
    [InlineData("MFME64", "Fruit machine", true)]
    [InlineData("MSME.Player", "MSME", true)]
    [InlineData("javaw", "Playing in MFME 2.0", true)]
    [InlineData("notepad", "Untitled - Notepad", false)]
    [InlineData("chrome", "My mail", false)]
    [InlineData("explorer", "", false)]
    public void Keys_are_only_typed_into_the_programs_on_the_list(string process, string title, bool typed)
    {
        using var h = new EngineHarness();
        h.Engine.Activate(EngineHarness.KeyboardProfile);
        h.Foreground.Set(process, title);

        h.Deck.Press(h.SlotOf("START"), true);
        h.Deck.Press(h.SlotOf("START"), false);

        Assert.Equal(typed ? ["down:Space", "up:Space"] : [], h.Keys.Events);
        Assert.Equal(typed ? 0 : 1, h.Engine.PressesBlocked);
        if (!typed)
        {
            Assert.Contains(process, h.Engine.LastNotice);
            Assert.Contains("not one of", h.Engine.LastNotice);
        }
    }

    [Fact]
    public void The_list_of_programs_can_be_changed_and_the_whole_check_switched_off()
    {
        using var h = new EngineHarness(configure: c => c.KeyTargets = "fruitemu");
        h.Engine.Activate(EngineHarness.KeyboardProfile);
        int start = h.SlotOf("START");

        h.Foreground.Set("MFME", "MFME");
        h.Deck.Press(start, true);
        h.Deck.Press(start, false);
        Assert.Empty(h.Keys.Events);                         // MFME is not on this list any more

        h.Foreground.Set("FruitEmu", "x");
        h.Deck.Press(start, true);
        h.Deck.Press(start, false);
        Assert.Equal(["down:Space", "up:Space"], h.Keys.Events);

        h.Keys.Clear();
        h.Config.OnlySendKeysToTargets = false;
        h.Foreground.Set("notepad", "Untitled");
        h.Deck.Press(start, true);
        h.Deck.Press(start, false);
        Assert.Equal(["down:Space", "up:Space"], h.Keys.Events);
    }

    [Fact]
    public void It_never_types_into_its_own_window_and_not_when_no_window_is_active()
    {
        using var h = new EngineHarness();
        h.Engine.Activate(EngineHarness.KeyboardProfile);
        int start = h.SlotOf("START");

        h.Foreground.Current = FakeForeground.Make("MFME", "MFME", pid: Environment.ProcessId);
        h.Deck.Press(start, true);
        Assert.Empty(h.Keys.Events);
        Assert.Contains("itself", h.Engine.LastNotice);

        h.Foreground.Current = null;
        h.Deck.Press(start, true);
        Assert.Empty(h.Keys.Events);
        Assert.Contains("no active window", h.Engine.LastNotice);
    }

    [SkippableFact]
    public void An_administrator_window_gets_an_explanation_instead_of_a_silent_failure()
    {
        Skip.If(Win32.IsSelfElevated(), "the test run itself is elevated");
        using var h = new EngineHarness();
        h.Engine.Activate(EngineHarness.KeyboardProfile);
        h.Foreground.Set("MFME", "MFME", elevated: true);

        h.Deck.Press(h.SlotOf("START"), true);
        Assert.Empty(h.Keys.Events);
        Assert.Contains("administrator", h.Engine.LastNotice);
    }

    [Fact]
    public void Modifiers_travel_with_the_key()
    {
        using var h = new EngineHarness();
        var profile = h.Engine.ActiveProfile.Clone();
        profile.Target = InputTarget.Keyboard;
        profile.Keys[0] = new KeyDef { Label = "CS1", Key = "D1", Modifiers = KeyModifiers.Ctrl | KeyModifiers.Shift };
        h.Engine.Update(profile);

        h.Deck.Press(0, true);
        h.Deck.Press(0, false);
        Assert.Equal(["down:Shift, Ctrl+D1", "up:Shift, Ctrl+D1"], h.Keys.Events);
    }

    [Fact]
    public void A_key_windows_refuses_is_reported_and_does_not_stay_held()
    {
        using var h = new EngineHarness();
        h.Engine.Activate(EngineHarness.KeyboardProfile);
        h.Keys.Succeed = false;

        h.Deck.Press(h.SlotOf("START"), true);
        h.Deck.Press(h.SlotOf("START"), false);
        Assert.Equal(["down:Space"], h.Keys.Events);          // the release of a press that never happened is not sent
        Assert.Equal(1, h.Engine.PressesBlocked);
        Assert.Contains("refused", h.Engine.LastNotice);
    }

    [Fact]
    public void Without_the_link_an_msme_key_is_typed_instead_and_with_it_never_both()
    {
        using var h = new EngineHarness(withServer: true);
        h.Foreground.Set("MSME.Player", "MSME");
        int hold4 = h.SlotOf("HOLD 4");

        // Link not up yet (the engine has just started): the keyboard fallback.
        h.Server!.Dispose();
        Wait.For("link down", () => !h.Engine.Link.IsConnected);
        h.Deck.Press(hold4, true);
        h.Deck.Press(hold4, false);
        Assert.Equal(["down:D4", "up:D4"], h.Keys.Events);
    }

    [Fact]
    public void With_the_link_switched_off_an_msme_key_is_typed_whatever_the_fallback_says()
    {
        // The normal set-up: MSME reads its buttons from the keyboard, the lamps come over the virtual USB PacDrives.
        using var h = new EngineHarness(configure: c => c.KeyboardWhenLinkDown = false);
        h.Foreground.Set("MSME.Player", "MSME");
        h.Deck.Press(h.SlotOf("HOLD 4"), true);
        h.Deck.Press(h.SlotOf("HOLD 4"), false);
        Assert.Equal(["down:D4", "up:D4"], h.Keys.Events);
        Assert.Equal(0, h.Engine.PressesBlocked);
    }

    [Fact]
    public void With_the_link_up_no_key_is_typed()
    {
        using var h = new EngineHarness(withServer: true);
        h.WaitForLink();
        h.Foreground.Set("MSME.Player", "MSME");
        h.Deck.Press(h.SlotOf("HOLD 4"), true);
        h.Deck.Press(h.SlotOf("HOLD 4"), false);
        Wait.For("buttons arrived", () => h.Server!.Buttons.Count == 2);
        Assert.Empty(h.Keys.Events);
    }

    [Fact]
    public void The_fallback_can_be_switched_off_and_the_press_is_then_reported_lost()
    {
        using var h = new EngineHarness(withServer: true, configure: c => c.KeyboardWhenLinkDown = false);
        h.Foreground.Set("MSME.Player", "MSME");
        h.Server!.Dispose();
        Wait.For("link down", () => !h.Engine.Link.IsConnected);
        h.Deck.Press(h.SlotOf("HOLD 4"), true);
        h.Deck.Press(h.SlotOf("HOLD 4"), false);
        Assert.Empty(h.Keys.Events);
        Assert.Equal(1, h.Engine.PressesBlocked);
        Assert.Contains("not connected to MSME", h.Engine.LastNotice);
    }

    [Fact]
    public void Hold_follows_the_finger_pulse_taps_and_toggle_latches()
    {
        using var h = new EngineHarness();
        var profile = h.Engine.ActiveProfile.Clone();
        profile.Target = InputTarget.Keyboard;
        profile.Keys[0] = new KeyDef { Label = "H", Key = "A", Mode = PressMode.Hold };
        profile.Keys[1] = new KeyDef { Label = "P", Key = "B", Mode = PressMode.Pulse, PulseMs = 80 };
        profile.Keys[2] = new KeyDef { Label = "T", Key = "C", Mode = PressMode.Toggle };
        h.Engine.Update(profile);

        h.Deck.Press(0, true);
        Assert.Equal(["down:A"], h.Keys.Events);
        h.Deck.Press(0, true);                                // a repeated "down" does not press twice
        Assert.Equal(["down:A"], h.Keys.Events);
        h.Deck.Press(0, false);
        Assert.Equal(["down:A", "up:A"], h.Keys.Events);

        h.Keys.Clear();
        h.Deck.Press(1, true);
        h.Deck.Press(1, false);                               // letting go early does not shorten the tap
        Assert.Equal(["down:B"], h.Keys.Events);
        Wait.For("pulse released", () => h.Keys.Events.Count == 2);
        Assert.Equal(["down:B", "up:B"], h.Keys.Events);

        h.Keys.Clear();
        h.Deck.Press(2, true);
        h.Deck.Press(2, false);
        Assert.Equal(["down:C"], h.Keys.Events);              // still down
        h.Engine.Flush();
        h.Deck.Press(2, true);
        h.Deck.Press(2, false);
        Assert.Equal(["down:C", "up:C"], h.Keys.Events);
    }

    [Fact]
    public void A_pressed_key_is_drawn_with_a_white_border_while_it_is_down()
    {
        using var h = new EngineHarness(withServer: true);
        h.WaitForLink();
        int slot = h.SlotOf("HELD");
        var normal = h.Deck.ImageOf(slot)!;

        h.Deck.Press(slot, true);
        h.Engine.Flush();
        Assert.False(h.Deck.ImageOf(slot)!.SamePixels(normal));
        h.Deck.Press(slot, false);
        h.Engine.Flush();
        Assert.True(h.Deck.ImageOf(slot)!.SamePixels(normal));
    }

    [Fact]
    public void Several_keys_can_be_held_at_once_in_any_order()
    {
        using var h = new EngineHarness();
        h.Engine.Activate(EngineHarness.KeyboardProfile);
        int hold1 = h.SlotOf("HOLD 1"), hold3 = h.SlotOf("HOLD 3"), start = h.SlotOf("START");

        h.Deck.Press(hold1, true);
        h.Deck.Press(hold3, true);
        h.Deck.Press(start, true);
        h.Deck.Press(hold1, false);
        h.Deck.Press(start, false);
        h.Deck.Press(hold3, false);

        Assert.Equal(["down:D1", "down:D3", "down:Space", "up:D1", "up:Space", "up:D3"], h.Keys.Events);
    }

    [Fact]
    public void Blank_keys_and_keys_without_a_job_are_harmless()
    {
        using var h = new EngineHarness();
        h.Engine.Activate(EngineHarness.KeyboardProfile);
        h.Deck.Press(20, true);                               // blank slot
        h.Deck.Press(20, false);
        h.Deck.Press(31, true);                               // beyond ... still a slot: LICHT +, a utility key
        h.Deck.Press(31, false);
        h.Engine.PressSlot(-1, true);
        h.Engine.PressSlot(99, true);
        Assert.Empty(h.Keys.Events);

        var profile = h.Engine.ActiveProfile.Clone();
        profile.Keys[0] = new KeyDef { Label = "LOOK" };      // a label, no channel, no key
        profile.Keys[1] = new KeyDef { Label = "NOTHING", Action = KeyActionKind.None };
        h.Engine.Update(profile);
        h.Deck.Press(0, true);
        Assert.Contains("nothing to press", h.Engine.LastNotice);
        h.Engine.GetType();
        string notice = h.Engine.LastNotice;
        h.Deck.Press(1, true);
        Assert.Equal(notice, h.Engine.LastNotice);            // an explicit "None" key says nothing
        Assert.Empty(h.Keys.Events);
    }

    [Fact]
    public void An_unknown_key_name_does_nothing_and_says_so()
    {
        using var h = new EngineHarness();
        var profile = h.Engine.ActiveProfile.Clone();
        profile.Target = InputTarget.Keyboard;
        profile.Keys[0] = new KeyDef { Label = "BAD", Key = "Banana" };
        h.Engine.Update(profile);
        h.Deck.Press(0, true);
        Assert.Empty(h.Keys.Events);
        Assert.Contains("nothing to press", h.Engine.LastNotice);
    }
}

public class EngineReleaseTests
{
    private static void HoldHold1(EngineHarness h)
    {
        h.Engine.Activate(EngineHarness.KeyboardProfile);
        h.Deck.Press(h.SlotOf("HOLD 1"), true);
        Assert.Equal(["down:D1"], h.Keys.Events);
    }

    [Fact]
    public void Switching_profile_lets_go_of_held_keys()
    {
        using var h = new EngineHarness();
        HoldHold1(h);
        h.Engine.Activate(EngineHarness.WiringProfile);
        Assert.Equal(["down:D1", "up:D1"], h.Keys.Events);
        h.Deck.Press(0, false);                               // the finger comes up later: nothing more happens
        Assert.Equal(["down:D1", "up:D1"], h.Keys.Events);
    }

    [Fact]
    public void An_unplugged_deck_cannot_leave_a_key_stuck()
    {
        using var h = new EngineHarness();
        HoldHold1(h);
        h.Deck.SetConnected(false);
        Assert.Equal(["down:D1", "up:D1"], h.Keys.Events);
    }

    [Fact]
    public void Closing_the_program_lets_go_too()
    {
        var h = new EngineHarness();
        try
        {
            HoldHold1(h);
            h.Engine.Dispose();
            Assert.Equal(["down:D1", "up:D1"], h.Keys.Events);
            h.Engine.PressSlot(0, true);                      // presses after closing are ignored
            Assert.Equal(2, h.Keys.Events.Count);
            h.Engine.Dispose();                               // twice is fine
        }
        finally
        {
            h.Dispose();
        }
    }

    [Fact]
    public void A_held_panel_button_is_released_over_the_link_when_the_profile_changes()
    {
        using var h = new EngineHarness(withServer: true);
        h.WaitForLink();
        h.Deck.Press(h.SlotOf("START"), true);
        h.Engine.Activate(EngineHarness.WiringProfile);
        Wait.For("down and up at MSME", () => h.Server!.Buttons.Count == 2);
        Assert.Equal([(0, true), (0, false)], h.Server!.Buttons);
    }
}

public class EngineProfileTests
{
    [Fact]
    public void Utility_keys_cycle_through_the_profiles_and_wrap_round()
    {
        using var h = new EngineHarness();
        // The wiring profile has no utility keys (every key of it is a numbered button): cycle through three Dutch profiles.
        Assert.True(h.Engine.Delete(EngineHarness.WiringProfile));
        h.Engine.Save(Templates.Dutch(InputTarget.MsmeLink, "Zeta"));
        Assert.Equal([EngineHarness.KeyboardProfile, EngineHarness.MsmeProfile, "Zeta"], h.Engine.Profiles.Select(p => p.Name));
        Assert.Equal(EngineHarness.MsmeProfile, h.Engine.ActiveProfile.Name);

        void Press(int slot)
        {
            h.Deck.Press(slot, true);
            h.Deck.Press(slot, false);
        }

        Press(29);                                            // VOLGEND PROFIEL
        Assert.Equal("Zeta", h.Engine.ActiveProfile.Name);
        Assert.Equal("Zeta", h.Config.ActiveProfile);
        Press(29);                                            // ... and round to the first
        Assert.Equal(EngineHarness.KeyboardProfile, h.Engine.ActiveProfile.Name);
        Press(29);
        Assert.Equal(EngineHarness.MsmeProfile, h.Engine.ActiveProfile.Name);
        Press(28);                                            // VORIG PROFIEL
        Assert.Equal(EngineHarness.KeyboardProfile, h.Engine.ActiveProfile.Name);
        Press(28);                                            // ... and backwards round to the last
        Assert.Equal("Zeta", h.Engine.ActiveProfile.Name);
    }

    [Fact]
    public void A_key_can_jump_to_a_named_profile()
    {
        using var h = new EngineHarness();
        var profile = h.Engine.ActiveProfile.Clone();
        profile.Keys[20] = new KeyDef { Label = "WIRING", Action = KeyActionKind.SwitchProfile, TargetProfile = EngineHarness.WiringProfile };
        profile.Keys[21] = new KeyDef { Label = "GONE", Action = KeyActionKind.SwitchProfile, TargetProfile = "no such profile" };
        h.Engine.Update(profile);

        h.Deck.Press(21, true);
        Assert.Equal(EngineHarness.MsmeProfile, h.Engine.ActiveProfile.Name);
        Assert.Contains("does not exist", h.Engine.LastNotice);
        h.Deck.Press(20, true);
        Assert.Equal(EngineHarness.WiringProfile, h.Engine.ActiveProfile.Name);
    }

    [Fact]
    public void Brightness_keys_step_by_ten_and_stay_between_5_and_100()
    {
        using var h = new EngineHarness();
        int changes = 0;
        h.Engine.ConfigChanged += () => changes++;

        h.Deck.Press(31, true);                               // LICHT +
        Assert.Equal(90, h.Deck.Brightness);
        h.Deck.Press(31, true);
        h.Deck.Press(31, true);
        Assert.Equal(100, h.Deck.Brightness);
        Assert.Equal(100, h.Config.Brightness);

        for (int i = 0; i < 12; i++)
        {
            h.Deck.Press(30, true);                           // LICHT -
        }

        Assert.Equal(5, h.Deck.Brightness);
        Assert.True(changes >= 14);
    }

    [Fact]
    public void Profiles_switch_by_themselves_when_the_window_in_front_changes()
    {
        using var h = new EngineHarness(configure: c => c.AutoSwitchProfiles = true);
        h.Foreground.Set("MFME64", "MFME - Jokers Wild");
        Wait.For("keyboard profile for MFME", () => h.Engine.ActiveProfile.Name == EngineHarness.KeyboardProfile);

        h.Foreground.Set("MSME.Player", "MSME");
        Wait.For("link profile for MSME", () => h.Engine.ActiveProfile.Name == EngineHarness.MsmeProfile);

        h.Foreground.Set("notepad", "Untitled");              // a window nobody asked for: stay
        Thread.Sleep(200);
        Assert.Equal(EngineHarness.MsmeProfile, h.Engine.ActiveProfile.Name);

        h.Foreground.Current = FakeForeground.Make("MFME", "MFME", pid: Environment.ProcessId);   // our own window: ignored
        Thread.Sleep(200);
        Assert.Equal(EngineHarness.MsmeProfile, h.Engine.ActiveProfile.Name);

        h.Foreground.Current = null;
        Thread.Sleep(150);
        Assert.Equal(EngineHarness.MsmeProfile, h.Engine.ActiveProfile.Name);
    }

    [Fact]
    public void The_most_specific_profile_wins_and_a_manual_choice_stays_until_the_window_changes()
    {
        using var h = new EngineHarness(configure: c => c.AutoSwitchProfiles = true);
        var jokers = Templates.Dutch(InputTarget.Keyboard, "Jokers Wild");
        jokers.MatchProcess = "MFME";
        jokers.MatchTitle = "Jokers";
        h.Engine.Save(jokers);

        h.Foreground.Set("MFME", "MFME - Other machine");
        Wait.For("general MFME profile", () => h.Engine.ActiveProfile.Name == EngineHarness.KeyboardProfile);

        h.Foreground.Set("MFME", "MFME - Jokers Wild");
        Wait.For("the machine's own profile", () => h.Engine.ActiveProfile.Name == "Jokers Wild");

        h.Engine.Activate(EngineHarness.WiringProfile);       // the player picks something else by hand
        Thread.Sleep(250);
        Assert.Equal(EngineHarness.WiringProfile, h.Engine.ActiveProfile.Name);

        h.Foreground.Set("MFME", "MFME - Jokers Wild (running)");    // the title changes: matching starts again
        Wait.For("back to the machine's profile", () => h.Engine.ActiveProfile.Name == "Jokers Wild");
    }

    [Fact]
    public void With_auto_switch_off_nothing_changes_by_itself()
    {
        using var h = new EngineHarness(configure: c => c.AutoSwitchProfiles = false);
        h.Foreground.Set("MFME", "MFME");
        Thread.Sleep(250);
        Assert.Equal(EngineHarness.MsmeProfile, h.Engine.ActiveProfile.Name);
    }

    [Fact]
    public void Saving_renaming_and_deleting_profiles_keeps_disk_and_deck_in_step()
    {
        using var h = new EngineHarness();
        var edited = h.Engine.ActiveProfile.Clone();
        edited.Keys[0]!.Label = "EEN";
        h.Engine.Save(edited);
        Assert.Equal("EEN", h.Store.Load(EngineHarness.MsmeProfile)!.Keys[0]!.Label);
        h.Engine.Flush();
        Assert.Equal("EEN", h.Engine.ActiveProfile.Keys[0]!.Label);

        var renamed = edited.Clone();
        renamed.Name = "My renamed";
        h.Engine.Save(renamed, replacing: EngineHarness.MsmeProfile);
        Assert.Null(h.Store.Load(EngineHarness.MsmeProfile));
        Assert.NotNull(h.Store.Load("My renamed"));
        Assert.Equal("My renamed", h.Engine.ActiveProfile.Name);
        Assert.Equal("My renamed", h.Config.ActiveProfile);

        Assert.True(h.Engine.Delete("My renamed"));
        Assert.NotEqual("My renamed", h.Engine.ActiveProfile.Name);
        Assert.Equal(2, h.Engine.Profiles.Count);

        Assert.True(h.Engine.Delete(h.Engine.Profiles[0].Name));
        Assert.False(h.Engine.Delete(h.Engine.Profiles[0].Name), "the last profile cannot be deleted");
        Assert.Single(h.Engine.Profiles);
        Assert.False(h.Engine.Delete("does not exist"));
    }

    [Fact]
    public void An_empty_profile_folder_still_gives_a_working_deck()
    {
        using var temp = new TempDir();
        var store = new ProfileStore(temp.Path);
        var config = new VirtualPacDrive.Core.Config.AppConfig { LinkEnabled = false, AutoDetectMsme = false, MsmeFolder = temp.Combine("m") };
        var deck = new SimulatedDeck();
        using var engine = new PanelEngine(config, store, deck, shared: null, sender: new FakeKeySender(), foreground: () => null);
        engine.Start();
        engine.Flush();
        Assert.Single(engine.Profiles);
        Assert.NotNull(deck.ImageOf(0));
    }

    [Fact]
    public void Reloading_profiles_picks_up_files_changed_on_disk()
    {
        using var h = new EngineHarness();
        h.Store.Save(new Profile { Name = "Added by hand", Keys = [new KeyDef { Label = "X", Color = "#00FF00" }] });
        h.Engine.ReloadProfiles();
        Assert.Contains(h.Engine.Profiles, p => p.Name == "Added by hand");
        Assert.Equal(EngineHarness.MsmeProfile, h.Engine.ActiveProfile.Name);
    }

    [Fact]
    public void Replacing_the_deck_moves_everything_to_the_new_one()
    {
        using var h = new EngineHarness();
        var other = new SimulatedDeck();
        h.Engine.ReplaceDeck(other);
        Wait.For("new deck connected and drawn", () =>
        {
            h.Engine.Flush();
            return other.ImageOf(0) is not null;
        });
        Assert.False(h.Deck.IsConnected);

        h.Engine.Activate(EngineHarness.KeyboardProfile);
        h.Foreground.Set("MFME", "MFME");
        other.Press(h.SlotOf("START"), true);
        other.Press(h.SlotOf("START"), false);
        Assert.Equal(["down:Space", "up:Space"], h.Keys.Events);
        h.Deck.Press(h.SlotOf("START"), true);                // the old one is disconnected from the engine
        Assert.Equal(2, h.Keys.Events.Count);
    }
}

public class ForegroundWatcherTests
{
    [Fact]
    public void Reports_a_change_of_window_or_title_once_and_a_still_window_not_at_all()
    {
        var fg = new FakeForeground();
        var seen = new List<string>();
        using var watcher = new ForegroundWatcher(fg.Source, 20);
        watcher.Changed += info => seen.Add(info?.Title ?? "(none)");

        Assert.True(watcher.Poll());
        Assert.False(watcher.Poll());
        Assert.False(watcher.Poll());
        fg.Set("MFME", "Other title");
        Assert.True(watcher.Poll());
        fg.Current = null;
        Assert.True(watcher.Poll());
        Assert.False(watcher.Poll());

        Assert.Equal(["Fruit Machine Emulator", "Other title", "(none)"], seen);
    }

    [Fact]
    public void A_source_that_throws_does_not_stop_the_watching()
    {
        int calls = 0;
        using var watcher = new ForegroundWatcher(() => ++calls == 1 ? throw new InvalidOperationException("boom") : FakeForeground.Make("x", "y"), 20);
        Assert.False(watcher.Poll());
        Assert.True(watcher.Poll());
    }

    [Fact]
    public void Polls_by_itself_once_started_and_stops_when_told()
    {
        var fg = new FakeForeground();
        var seen = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var watcher = new ForegroundWatcher(fg.Source, 20);
        watcher.Changed += info => seen.Enqueue(info?.Title ?? "");
        watcher.Start();
        watcher.Start();
        Wait.For("first window", () => seen.Count == 1);
        fg.Set("MSME", "second");
        Wait.For("second window", () => seen.Count == 2);

        watcher.Stop();
        fg.Set("MSME", "third");
        Wait.Never("a change after stop", () => seen.Count > 2, 200);
    }

    [Fact]
    public void Matching_by_program_or_title_with_several_alternatives()
    {
        var info = FakeForeground.Make("MFME64", "MFME - Jokers Wild");
        Assert.True(info.MatchesAny("mfme"));
        Assert.True(info.MatchesAny("notepad; jokers"));
        Assert.True(info.MatchesAny("  ;mfme"));
        Assert.False(info.MatchesAny("notepad;chrome"));
        Assert.False(info.MatchesAny(""));
        Assert.False(info.MatchesAny(null));
    }
}
