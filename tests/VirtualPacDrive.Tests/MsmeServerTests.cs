#if MSME_SERVER
using System.Collections.Concurrent;
using MSME.UI.PacDrive;
using VirtualPacDrive.Core.Link;
using VirtualPacDrive.Tests.Support;

namespace VirtualPacDrive.Tests;

/// <summary>
/// The panel side against MSME's REAL server code (MSME.UI\PacDrive\ControllerLinkServer.cs, compiled into this test project from the
/// MSME source). This is what proves that the two programs understand each other, apart from what the protocol document says.
/// </summary>
public class MsmeServerTests : IDisposable
{
    private readonly ControllerLinkServer _server = new();
    private readonly ConcurrentQueue<(int Session, ControllerLinkPanel Panel)> _connected = new();
    private readonly ConcurrentQueue<int> _disconnected = new();
    private readonly ConcurrentQueue<(int Session, int Button, bool Down)> _buttons = new();
    private readonly int _port = Net.FreePort();
    private const string Key = "unit-test-key-0123456789";

    public MsmeServerTests()
    {
        _server.PanelConnected += (s, p) => _connected.Enqueue((s, p));
        _server.PanelDisconnected += s => _disconnected.Enqueue(s);
        _server.ButtonChanged += (s, b, d) => _buttons.Enqueue((s, b, d));
        Assert.True(_server.Start(_port, Key), _server.Error);
    }

    public void Dispose() => _server.Dispose();

    private static ControllerLinkClient NewClient() =>
        new() { PanelId = "virtual-pacdrive-streamdeck-xl", PanelName = "Stream Deck XL", Outputs = 32, Buttons = 32 };

    [Fact]
    public void Msme_accepts_the_panel_and_knows_what_it_is()
    {
        using var client = NewClient();
        client.Start(_port, Key);
        Wait.For("connected", () => client.IsConnected);
        Wait.For("msme noticed the panel", () => !_connected.IsEmpty);

        _connected.TryPeek(out var connected);
        Assert.Equal(new ControllerLinkPanel("virtual-pacdrive-streamdeck-xl", "Stream Deck XL", 32, 32), connected.Panel);
        Assert.Equal(connected.Session, _server.CurrentSessionId);
        Assert.False(string.IsNullOrEmpty(client.Status));
    }

    [Fact]
    public void Lamps_from_msme_reach_the_panel()
    {
        using var client = NewClient();
        var seen = new ConcurrentQueue<(int, bool)>();
        var sets = new ConcurrentQueue<int[]>();
        client.OutputChanged += (c, on) => seen.Enqueue((c, on));
        client.OutputsReset += set => sets.Enqueue([.. set.Order()]);
        client.Start(_port, Key);
        Wait.For("connected", () => client.IsConnected);
        Wait.For("msme side", () => _server.Panel is not null);

        _server.SendOutput(3, true);
        _server.SendOutput(3, false);
        _server.SendOutputs([0, 7, 31]);
        _server.SendOutputs([]);

        Wait.For("all messages", () => seen.Count == 2 && sets.Count == 2);
        Assert.Equal([(3, true), (3, false)], seen.ToArray());
        Assert.Equal([[0, 7, 31], []], sets.ToArray());
    }

    [Fact]
    public void Buttons_from_the_panel_reach_msme_within_the_range_the_panel_announced()
    {
        using var client = NewClient();
        client.Start(_port, Key);
        Wait.For("connected", () => client.IsConnected);

        Assert.True(client.SendButton(7, true));
        Assert.True(client.SendButton(7, false));
        Assert.True(client.SendButton(0, true));
        Assert.True(client.SendButton(31, true));
        Assert.True(client.SendButton(32, true), "the panel does not check; MSME does");
        Assert.True(client.SendButton(-1, true));
        Wait.For("four valid buttons", () => _buttons.Count >= 4);
        Thread.Sleep(300);

        Assert.Equal([(7, true), (7, false), (0, true), (31, true)], _buttons.Select(b => (b.Button, b.Down)).ToArray());
        Assert.True(client.IsConnected, "an out-of-range button is ignored, the link stays up");
    }

    [Fact]
    public void A_wrong_key_is_refused_with_msmes_own_message_and_a_new_key_is_picked_up()
    {
        using var client = NewClient();
        string key = "not-the-key";
        client.Start(() => (_port, key));

        Wait.For("refusal", () => client.Status.Contains("wrong key", StringComparison.OrdinalIgnoreCase));
        Assert.False(client.IsConnected);
        Assert.True(_connected.IsEmpty);

        key = Key;
        Wait.For("connected with the right key", () => client.IsConnected, 10000);
    }

    [Fact]
    public void A_second_panel_is_turned_away_and_the_first_keeps_working()
    {
        using var first = NewClient();
        first.Start(_port, Key);
        Wait.For("first connected", () => first.IsConnected);

        using var second = NewClient();
        second.PanelId = "another-panel";
        second.Start(_port, Key);
        Wait.For("second told why", () => second.Status.Contains("already connected", StringComparison.OrdinalIgnoreCase));
        Assert.False(second.IsConnected);
        Assert.True(first.IsConnected);
        Assert.True(first.SendButton(1, true));
        Wait.For("first's button arrives", () => _buttons.Count == 1);
    }

    [Fact]
    public void Msme_restarting_is_survived_and_the_panel_comes_back()
    {
        using var client = NewClient();
        client.Start(_port, Key);
        Wait.For("connected", () => client.IsConnected);

        _server.Stop();
        Wait.For("link lost", () => !client.IsConnected);
        Wait.For("msme saw the disconnect", () => !_disconnected.IsEmpty);

        Assert.True(_server.Start(_port, Key), _server.Error);
        Wait.For("reconnected", () => client.IsConnected, 12000);
        _server.SendOutput(5, true);
        Assert.True(client.SendButton(5, true));
        Wait.For("button on the new session", () => _buttons.Count == 1);
    }

    [Fact]
    public void The_panel_leaving_is_reported_to_msme()
    {
        using var client = NewClient();
        client.Start(_port, Key);
        Wait.For("connected", () => client.IsConnected);
        Wait.For("msme saw it", () => !_connected.IsEmpty);

        client.Stop();
        Wait.For("msme saw it leave", () => !_disconnected.IsEmpty);
        Assert.Equal(0, _server.CurrentSessionId);
    }

    [Fact]
    public void No_server_at_all_is_a_friendly_message()
    {
        int free = Net.FreePort();
        using var client = NewClient();
        client.Start(free, Key);
        Wait.For("message", () => client.Status.Contains("not listening", StringComparison.OrdinalIgnoreCase));
    }
}
#endif
