using System.Text.Json;
using SkiaSharp;
using VirtualPacDrive.Core.Link;
using VirtualPacDrive.Core.Model;
using VirtualPacDrive.Tests.Support;

namespace VirtualPacDrive.Tests;

/// <summary>The engine following MSME over MSME Link: the profile of the loaded machine, lamps by lamp id, presses, pictures.</summary>
public class LinkEngineTests
{
    private static string Game(string name, params (int Id, string Caption, int? Lamp, bool Coin, bool Checkbox, bool Image, string[]? Keys)[] buttons) =>
        JsonSerializer.Serialize(new
        {
            type = "game",
            loaded = true,
            name,
            board = "MPU4",
            buttons = buttons.Select(b => new { id = b.Id, caption = b.Caption, lamp = b.Lamp, keys = b.Keys ?? [], isCoin = b.Coin, checkbox = b.Checkbox, visible = true, image = b.Image }),
            switches = Array.Empty<object>(),
        });

    private static readonly string Jokers = Game("Jokers Wild",
        (10, "HOLD 1", 21, false, false, false, ["D1"]),
        (11, "HOLD 2", 22, false, false, false, ["D2"]),
        (12, "START", 20, false, false, false, ["Space"]),
        (13, "", 23, true, false, false, ["F5"]),
        (14, "Sound", null, false, true, false, null),
        (15, "SPECIAL", 24, false, false, false, null));

    private static EngineHarness Harness(string gameJson, Action<VirtualPacDrive.Core.Config.AppConfig>? configure = null, Action<FakeMsmeLink>? server = null) =>
        new(withServer: true, configure: c =>
        {
            c.LinkAutoProfile = true;
            configure?.Invoke(c);
        }, configureServer: s =>
        {
            s.GameJson = gameJson;
            server?.Invoke(s);
        });

    [Fact]
    public void When_msme_loads_a_machine_a_profile_is_made_and_switched_to()
    {
        using var h = Harness(Jokers);
        Wait.For("the profile of the machine", () => h.Engine.ActiveProfile.LinkGame == "Jokers Wild");

        var profile = h.Engine.ActiveProfile;
        Assert.Equal("Jokers Wild", profile.Name);
        Assert.Equal(InputTarget.MsmeLink, profile.Target);
        Assert.Contains(h.Engine.Profiles, p => p.Name == "Jokers Wild");
        Assert.True(File.Exists(Path.Combine(h.Store.Folder, "Jokers Wild.json")) || Directory.GetFiles(h.Store.Folder).Any(f => Path.GetFileName(f).StartsWith("Jokers", StringComparison.OrdinalIgnoreCase)));

        var keys = profile.Keys.Take(5).OfType<KeyDef>().ToList();                 // the check box "Sound" is a setting, not a button
        Assert.Equal(5, keys.Count);
        Assert.Equal(["HOLD 1", "HOLD 2", "START", "COIN", "SPECIAL"], keys.Select(k => k.Label));
        Assert.Equal([10, 11, 12, 13, 15], keys.Select(k => k.LinkButton));
        Assert.Equal([21, 22, 20, 23, 24], keys.Select(k => k.LinkLamp));
        Assert.Equal(Presets.Yellow, keys[0].Color);
        Assert.Equal(Presets.Green, keys[2].Color);
        Assert.Equal("D1", keys[0].Key);                                           // kept for the keyboard fallback
        Assert.Equal("Space", keys[2].Key);
        Assert.Equal("F5", keys[3].Key);
        Assert.All(keys, k => Assert.Equal(KeyActionKind.Default, k.Action));
        Assert.Null(profile.Keys[5]);                                              // free keys stay empty
    }

    [Fact]
    public void The_free_keys_at_the_bottom_right_get_helpers()
    {
        using var h = Harness(Jokers);
        Wait.For("the profile", () => h.Engine.ActiveProfile.LinkGame == "Jokers Wild");
        var keys = h.Engine.ActiveProfile.Keys;
        Assert.Equal(KeyActionKind.NextProfile, keys[31]!.Action);
        Assert.Equal(KeyActionKind.PreviousProfile, keys[30]!.Action);
        Assert.Equal("quickLoad", keys[29]!.LinkAction);
        Assert.Equal("quickSave", keys[28]!.LinkAction);
        Assert.Equal("toggleMute", keys[27]!.LinkAction);
        Assert.Equal("togglePause", keys[26]!.LinkAction);
        Assert.All(new[] { 26, 27, 28, 29 }, i => Assert.Equal(KeyActionKind.MsmeAction, keys[i]!.Action));
    }

    [Fact]
    public void A_machine_with_many_buttons_keeps_its_buttons_and_loses_helpers_not_buttons()
    {
        var buttons = Enumerable.Range(0, 40).Select(i => (i, $"B{i}", (int?)i, false, false, false, (string[]?)null)).ToArray();
        using var h = Harness(Game("Big", buttons));
        Wait.For("the profile", () => h.Engine.ActiveProfile.LinkGame == "Big");
        var keys = h.Engine.ActiveProfile.Keys;
        Assert.All(keys, k => Assert.NotNull(k));
        Assert.Equal(32, keys.Count(k => k!.LinkButton >= 0));                      // the first 32; MSME's own keyboard has the rest
        Assert.Equal(0, keys[0]!.LinkButton);
        Assert.Equal(31, keys[31]!.LinkButton);
    }

    [Fact]
    public void The_same_machine_again_uses_its_profile_and_keeps_the_users_changes()
    {
        using var h = Harness(Jokers);
        Wait.For("the profile", () => h.Engine.ActiveProfile.LinkGame == "Jokers Wild");
        int count = h.Engine.Profiles.Count;

        var edited = h.Engine.ActiveProfile.Clone();
        edited.Keys[0]!.Label = "MY HOLD";
        edited.Keys[0]!.Color = Presets.Red;
        h.Engine.Save(edited);

        h.Engine.Activate(EngineHarness.MsmeProfile);                               // somewhere else on the deck
        h.Server!.SendGame();                                                       // MSME loads the same machine again
        Wait.For("back on the machine's profile", () => h.Engine.ActiveProfile.LinkGame == "Jokers Wild");
        Assert.Equal(count, h.Engine.Profiles.Count);
        Assert.Equal("MY HOLD", h.Engine.ActiveProfile.Keys[0]!.Label);
    }

    [Fact]
    public void Another_machine_gets_its_own_profile_and_a_name_that_is_taken_gets_a_number()
    {
        using var h = Harness(Jokers);
        Wait.For("first", () => h.Engine.ActiveProfile.LinkGame == "Jokers Wild");

        h.Server!.GameJson = Game("Other", (1, "START", 1, false, false, false, null));
        h.Server.SendGame();
        Wait.For("second", () => h.Engine.ActiveProfile.LinkGame == "Other");
        Assert.Contains(h.Engine.Profiles, p => p.LinkGame == "Jokers Wild");

        // a profile of the user's that is called like a machine is not overwritten
        var mine = Templates.Empty("Third", InputTarget.MsmeLink);
        h.Engine.Save(mine);
        h.Server.GameJson = Game("Third", (1, "START", 1, false, false, false, null));
        h.Server.SendGame();
        Wait.For("third", () => h.Engine.ActiveProfile.LinkGame == "Third");
        Assert.Equal("Third (2)", h.Engine.ActiveProfile.Name);
        Assert.Contains(h.Engine.Profiles, p => p.Name == "Third" && p.LinkGame == "");
    }

    [Fact]
    public void Switched_off_it_makes_nothing_and_changes_nothing()
    {
        using var h = Harness(Jokers, c => c.LinkAutoProfile = false);
        h.WaitForLink();
        Wait.For("the layout", () => h.Engine.Link.Game.Loaded);
        Thread.Sleep(200);
        Assert.Equal(EngineHarness.MsmeProfile, h.Engine.ActiveProfile.Name);
        Assert.DoesNotContain(h.Engine.Profiles, p => p.LinkGame.Length > 0);
    }

    [Fact]
    public void No_machine_loaded_makes_no_profile()
    {
        using var h = Harness("""{"type":"game","loaded":false,"name":"","board":"","buttons":[],"switches":[]}""");
        h.WaitForLink();
        Thread.Sleep(200);
        Assert.Equal(EngineHarness.MsmeProfile, h.Engine.ActiveProfile.Name);
    }

    [Fact]
    public void Keys_of_the_machine_press_msmes_own_buttons_and_light_with_msmes_lamps()
    {
        using var h = Harness(Jokers);
        Wait.For("the profile", () => h.Engine.ActiveProfile.LinkGame == "Jokers Wild");
        h.Foreground.Set("MSME.Player", "MSME");

        h.Deck.Press(2, true);                                                      // START is button 12
        h.Deck.Press(2, false);
        Wait.For("press and release at MSME", () => h.Server!.Buttons.Count == 2);
        Assert.Equal([(12, true), (12, false)], h.Server!.Buttons);
        Assert.Empty(h.Keys.Events);                                                // nothing was typed

        Assert.False(h.Engine.IsLit(2));
        h.Server.SendLamps((20, 255));                                              // START's lamp is 20, not 12
        h.WaitLit(2);
        Assert.False(h.Engine.IsLit(0));
        h.Server.SendLamps((20, 40));                                               // a dim lamp is not "lit"
        h.WaitLit(2, false);
        h.Server.SendLamps((21, 200));
        h.WaitLit(0);
    }

    [Fact]
    public void A_key_held_when_the_link_drops_is_not_released_into_the_next_session()
    {
        using var h = Harness(Jokers);
        Wait.For("the profile", () => h.Engine.ActiveProfile.LinkGame == "Jokers Wild");
        h.Deck.Press(0, true);
        Wait.For("held", () => h.Server!.Held.SequenceEqual([10]));

        h.Server!.DropClient();
        Wait.For("link lost", () => !h.Engine.Link.IsConnected);
        Wait.For("reconnected", () => h.Engine.Link.IsConnected, 8000);
        int before = h.Server.Received.Count;
        h.Deck.Press(0, false);                                                     // the finger comes up in the new session
        Thread.Sleep(200);
        Assert.DoesNotContain(h.Server.Received.Skip(before), m => FakeMsmeLink.Type(m) == "release");
        Assert.Empty(h.Server.Held);
    }

    [Fact]
    public void Action_keys_ask_msme_to_do_it()
    {
        using var h = Harness(Jokers);
        Wait.For("the profile", () => h.Engine.ActiveProfile.LinkGame == "Jokers Wild");
        h.Deck.Press(28, true);                                                     // QUICK SAVE
        h.Deck.Press(28, false);
        h.Deck.Press(26, true);                                                     // PAUSE
        Wait.For("two actions", () => h.Server!.Actions.Count == 2);
        Assert.Equal(["quickSave", "togglePause"], h.Server!.Actions);
        Assert.Empty(h.Server.Held);
    }

    [Fact]
    public void An_action_key_says_so_when_msme_is_not_there()
    {
        using var h = Harness(Jokers);
        Wait.For("the profile", () => h.Engine.ActiveProfile.LinkGame == "Jokers Wild");
        h.Server!.Dispose();
        Wait.For("link down", () => !h.Engine.Link.IsConnected);
        h.Deck.Press(28, true);
        Assert.Contains("not connected to MSME", h.Engine.LastNotice);
    }

    [Fact]
    public void While_msme_is_in_front_the_old_msme_profiles_do_not_take_the_deck_back()
    {
        using var h = Harness(Jokers, c => c.AutoSwitchProfiles = true);
        Wait.For("the profile", () => h.Engine.ActiveProfile.LinkGame == "Jokers Wild");
        h.Foreground.Set("MSME.Player", "MSME - Jokers Wild");                      // "Dutch cabinet (MSME)" matches this window
        Thread.Sleep(400);
        Assert.Equal("Jokers Wild", h.Engine.ActiveProfile.Name);

        h.Foreground.Set("MFME", "MFME");                                           // another program: the normal rules apply
        Wait.For("MFME profile", () => h.Engine.ActiveProfile.Name == EngineHarness.KeyboardProfile);
    }

    [Fact]
    public void Without_the_link_a_key_of_the_machine_is_typed_when_it_has_a_keyboard_key()
    {
        using var h = Harness(Jokers);
        Wait.For("the profile", () => h.Engine.ActiveProfile.LinkGame == "Jokers Wild");
        h.Foreground.Set("MSME.Player", "MSME");
        h.Server!.Dispose();
        Wait.For("link down", () => !h.Engine.Link.IsConnected);

        h.Deck.Press(0, true);                                                      // HOLD 1 has D1
        h.Deck.Press(0, false);
        Assert.Equal(["down:D1", "up:D1"], h.Keys.Events);

        h.Deck.Press(4, true);                                                      // SPECIAL has no key: lost, and said so
        Assert.Contains("not connected to MSME", h.Engine.LastNotice);
    }

    // ---- pictures -------------------------------------------------------------------------------------------------

    private static string Png(SKColor color)
    {
        using var bitmap = new SKBitmap(16, 16);
        bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return Convert.ToBase64String(data.ToArray());
    }

    private static (int R, int G, int B) Middle(EngineHarness h, int slot)
    {
        var image = h.Deck.ImageOf(slot)!;
        int i = ((image.Height / 2) * image.Width + image.Width / 2) * 4;
        return (image.Bgra[i + 2], image.Bgra[i + 1], image.Bgra[i]);
    }

    [Fact]
    public void A_key_can_show_msmes_own_picture_lit_and_unlit()
    {
        var game = Game("Pictured", (1, "GO", 5, false, false, true, null));
        using var h = Harness(game, server: s => s.Images[1] = (Png(new SKColor(0, 0, 200)), Png(new SKColor(255, 0, 0))));
        Wait.For("the profile", () => h.Engine.ActiveProfile.LinkGame == "Pictured");
        Assert.True(h.Engine.ActiveProfile.Keys[0]!.ShowPicture);
        Wait.For("the pictures", () => h.Engine.Link.ArtOf(1) is not null);
        h.Engine.Flush();

        var off = Middle(h, 0);
        Assert.True(off.B > 150 && off.R < 60, $"unlit picture is blue, got {off}");

        h.Server!.SendLamps((5, 255));
        h.WaitLit(0);
        h.Engine.Flush();
        var on = Middle(h, 0);
        Assert.True(on.R > 200 && on.B < 80, $"lit picture is red, got {on}");

        h.Engine.Flush();
        var plain = h.Engine.ActiveProfile.Clone();
        plain.Keys[0]!.ShowPicture = false;                                         // the key can go back to colour and text
        h.Engine.Update(plain);
        h.Engine.Flush();
        Assert.NotEqual(on, Middle(h, 0));
    }

    [Fact]
    public void Pictures_are_not_asked_for_when_the_user_does_not_want_them()
    {
        var game = Game("Pictured", (1, "GO", 5, false, false, true, null));
        using var h = Harness(game, c => c.LinkPictures = false, s => s.Images[1] = (Png(SKColors.Blue), Png(SKColors.Red)));
        Wait.For("the profile", () => h.Engine.ActiveProfile.LinkGame == "Pictured");
        Thread.Sleep(300);
        Assert.DoesNotContain(h.Server!.Received, m => FakeMsmeLink.Type(m) == "image");
        Assert.Null(h.Engine.Link.ArtOf(1));
    }

    [Fact]
    public void A_picture_that_cannot_be_read_leaves_the_key_plain()
    {
        var game = Game("Broken", (1, "GO", 5, false, false, true, null));
        using var h = Harness(game, server: s => s.Images[1] = (Convert.ToBase64String([1, 2, 3, 4]), Convert.ToBase64String([9, 9])));
        Wait.For("the profile", () => h.Engine.ActiveProfile.LinkGame == "Broken");
        Wait.For("the pictures", () => h.Engine.Link.ArtOf(1) is not null);
        h.Engine.Flush();
        Assert.NotNull(h.Deck.ImageOf(0));                                          // drawn the normal way, nothing thrown
    }
}
