using System.Collections.Concurrent;
using System.Text.Json;
using VirtualPacDrive.Core.Link;
using VirtualPacDrive.Tests.Support;

namespace VirtualPacDrive.Tests;

/// <summary>The MSME Link client, against a scripted stand-in for MSME written from PROTOCOL.md.</summary>
public class MsmeLinkClientTests
{
    private static MsmeLinkClient NewClient() => new() { SearchIntervalMs = 100 };

    private static Func<LinkSettings> Settings(FakeMsmeLink server, string id = "client-1", string secret = "") =>
        () => new LinkSettings(server.Port, id, "Test Panel", secret);

    private sealed class Events
    {
        public readonly ConcurrentQueue<LinkStatus> Statuses = new();
        public readonly ConcurrentQueue<LinkGame> Games = new();
        public readonly ConcurrentQueue<int[]> Lamps = new();
        public readonly ConcurrentQueue<LinkMachineState> States = new();
        public readonly ConcurrentQueue<LinkButtonArt> Art = new();
        public readonly ConcurrentQueue<string> Errors = new();
        public readonly ConcurrentQueue<string> Secrets = new();

        public Events(MsmeLinkClient client)
        {
            client.StatusChanged += (s, _) => Statuses.Enqueue(s);
            client.GameChanged += g => Games.Enqueue(g);
            client.LampsChanged += l => Lamps.Enqueue([.. l.Select(x => x.Key * 1000 + x.Value)]);
            client.StateChanged += s => States.Enqueue(s);
            client.ArtArrived += a => Art.Enqueue(a);
            client.MessageRefused += e => Errors.Enqueue(e);
        }
    }

    [Fact]
    public void Says_hello_without_a_secret_the_first_time_and_keeps_the_one_it_is_given()
    {
        using var server = new FakeMsmeLink();
        using var client = NewClient();
        var events = new Events(client);
        client.Start(Settings(server), events.Secrets.Enqueue);

        Wait.For("connected", () => client.IsConnected);
        var hello = server.Hello!.Value;
        Assert.Equal(1, hello.GetProperty("protocol").GetInt32());
        Assert.Equal("client-1", hello.GetProperty("client").GetProperty("id").GetString());
        Assert.Equal("Test Panel", hello.GetProperty("client").GetProperty("name").GetString());
        Assert.False(hello.TryGetProperty("secret", out _));
        Assert.Equal("2026.12.15", client.PeerVersion);
        Assert.Equal("player", client.PeerEdition);
        Assert.Equal([server.IssuedSecret], events.Secrets.ToArray());
        Assert.Equal(0, server.Refused);                       // no Origin header: MSME would have refused it
        Assert.Equal(server.Port, client.Port);
    }

    [Fact]
    public void Subscribes_to_the_lamps_behind_the_buttons_and_the_machine_state_after_the_welcome()
    {
        using var server = new FakeMsmeLink();
        using var client = NewClient();
        client.Start(Settings(server));
        Wait.For("connected", () => client.IsConnected);
        Wait.For("subscribe", () => server.Received.Any(m => FakeMsmeLink.Type(m) == "subscribe"));
        var subscribe = server.Received.First(m => FakeMsmeLink.Type(m) == "subscribe");
        Assert.Equal("buttons", subscribe.GetProperty("lamps").GetString());
        Assert.True(subscribe.GetProperty("state").GetBoolean());
    }

    [Fact]
    public void With_the_secret_msme_does_not_ask_again()
    {
        using var server = new FakeMsmeLink();
        string secret = "";
        using (var first = NewClient())
        {
            first.Start(Settings(server), s => secret = s);
            Wait.For("paired", () => secret.Length > 0 && first.IsConnected);
        }

        server.Decision = null;                                 // a new question would stay open for ever
        using var second = NewClient();
        var events = new Events(second);
        second.Start(Settings(server, secret: secret), events.Secrets.Enqueue);
        Wait.For("connected without a question", () => second.IsConnected);
        Assert.Empty(events.Secrets);                           // nothing new handed out
        Assert.DoesNotContain(LinkStatus.WaitingForApproval, events.Statuses);
        Assert.Equal(secret, server.Received.Last(m => FakeMsmeLink.Type(m) == "hello").GetProperty("secret").GetString());
    }

    [Fact]
    public void While_the_user_is_asked_the_client_waits_and_says_so()
    {
        using var server = new FakeMsmeLink { Decision = null };
        using var client = NewClient();
        client.Start(Settings(server));
        Wait.For("waiting for approval", () => client.Status == LinkStatus.WaitingForApproval, 6000);
        Assert.False(client.IsConnected);
        Assert.False(client.Press(1), "nothing is sent before MSME has welcomed us");

        server.Decision = true;                                  // the user clicks Allow, a while later
        Wait.For("connected", () => client.IsConnected);
        Assert.Equal(1, server.Connections);                    // the same connection, no second try
    }

    [Fact]
    public void Deny_stops_the_trying_until_asked_again()
    {
        using var server = new FakeMsmeLink { Decision = false };
        using var client = NewClient();
        client.Start(Settings(server));
        Wait.For("denied", () => client.Status == LinkStatus.Denied);
        Assert.Contains("denied", client.Detail);
        Thread.Sleep(600);
        Assert.Equal(1, server.Connections);                    // it does not keep asking the user

        server.Decision = true;
        client.RetryNow();
        Wait.For("connected after asking again", () => client.IsConnected);
    }

    [Fact]
    public void Switched_off_in_msme_is_waited_out_not_given_up()
    {
        using var server = new FakeMsmeLink { RefuseWith = "switched off" };
        using var client = NewClient();
        client.Start(Settings(server));
        Wait.For("a second try", () => server.Connections >= 2, 6000);
        Assert.NotEqual(LinkStatus.Denied, client.Status);

        server.RefuseWith = null;                               // the user switched External control on
        Wait.For("connected", () => client.IsConnected, 6000);
    }

    [Fact]
    public void The_layout_arrives_with_its_buttons_and_switches()
    {
        using var server = new FakeMsmeLink
        {
            GameJson = """
            {"type":"game","loaded":true,"name":"Jokers Wild","board":"MPU4","buttons":[
              {"id":3,"caption":"HOLD 1","lamp":12,"keys":["D1"],"isCoin":false,"checkbox":false,"visible":true,"image":true},
              {"id":9,"caption":"","lamp":null,"keys":[],"isCoin":true,"checkbox":false,"visible":true,"image":false},
              {"id":11,"caption":"Sound","lamp":null,"keys":[],"isCoin":false,"checkbox":true,"visible":false,"image":false}],
             "switches":[{"id":2,"label":"Door","kind":"door"}],"lamps":16,"future":{"x":1}}
            """,
        };
        using var client = NewClient();
        var events = new Events(client);
        client.Start(Settings(server));
        Wait.For("game", () => client.Game.Loaded);

        var game = client.Game;
        Assert.Equal("Jokers Wild", game.Name);
        Assert.Equal("MPU4", game.Board);
        Assert.Equal(3, game.Buttons.Count);
        var hold = game.ButtonById(3)!;
        Assert.Equal("HOLD 1", hold.Caption);
        Assert.Equal(12, hold.Lamp);
        Assert.Equal(["D1"], hold.Keys);
        Assert.True(hold.HasImage);
        Assert.True(game.ButtonById(9)!.IsCoin);
        Assert.Null(game.ButtonById(9)!.Lamp);
        Assert.True(game.ButtonById(11)!.Checkbox);
        Assert.False(game.ButtonById(11)!.Visible);
        Assert.Equal("Door", game.Switches.Single().Label);
        Assert.Equal(game, events.Games.Last());
    }

    [Fact]
    public void Lamps_arrive_as_brightness_and_start_again_from_off_with_a_new_game()
    {
        using var server = new FakeMsmeLink();
        using var client = NewClient();
        var events = new Events(client);
        client.Start(Settings(server));
        Wait.For("connected", () => client.Game.Loaded);

        server.SendLamps((4, 255), (5, 80));
        Wait.For("lamps", () => client.LampValue(4) == 255 && client.LampValue(5) == 80);
        Assert.Equal(0, client.LampValue(6));
        Wait.For("lamp event", () => events.Lamps.ToArray().SelectMany(x => x).Contains(4255));

        server.SendLamps((4, 0));
        Wait.For("lamp off", () => client.LampValue(4) == 0);
        Assert.Equal(80, client.LampValue(5));

        server.SendLamps((5, 999), (6, -5));                    // out of range values are clamped, not trusted
        Wait.For("clamped", () => client.LampValue(5) == 255);
        Assert.Equal(0, client.LampValue(6));

        server.SendGame();                                       // another layout: all lamps are 0 until MSME says otherwise
        Wait.For("lamps reset", () => client.LampValue(5) == 0);
    }

    [Fact]
    public void The_machine_state_is_followed()
    {
        using var server = new FakeMsmeLink();
        using var client = NewClient();
        client.Start(Settings(server));
        Wait.For("connected", () => client.IsConnected);

        server.SendState(running: true, paused: true, speed: 2, muted: true);
        Wait.For("state", () => client.MachineState.Paused);
        Assert.Equal(new LinkMachineState(true, true, 2, true), client.MachineState);
    }

    [Fact]
    public void Presses_releases_pulses_and_actions_go_out_as_the_protocol_says()
    {
        using var server = new FakeMsmeLink();
        using var client = NewClient();
        Assert.False(client.Press(1), "not connected yet: the press is lost, not queued");
        client.Start(Settings(server));
        Wait.For("connected", () => client.IsConnected);

        Assert.True(client.Press(7));
        Assert.True(client.Release(7));
        Assert.True(client.Pulse(8, 100));
        Assert.True(client.Pulse(9, 1));                           // below MSME's 10 ms minimum: raised
        Assert.True(client.Pulse(9, 99999));                       // above 5000: lowered
        Assert.True(client.SetSwitch(2, true));
        Assert.True(client.DoAction("togglePause"));
        Assert.True(client.DoAction("speed", 2));
        Wait.For("all messages", () => server.Received.Count(m => FakeMsmeLink.Type(m) is not ("hello" or "subscribe")) == 8);

        var sent = server.Received.Where(m => FakeMsmeLink.Type(m) is not ("hello" or "subscribe")).Select(m => m.GetRawText()).ToArray();
        Assert.Equal("""{"type":"press","id":7}""", sent[0]);
        Assert.Equal("""{"type":"release","id":7}""", sent[1]);
        Assert.Equal("""{"type":"pulse","id":8,"ms":100}""", sent[2]);
        Assert.Equal("""{"type":"pulse","id":9,"ms":10}""", sent[3]);
        Assert.Equal("""{"type":"pulse","id":9,"ms":5000}""", sent[4]);
        Assert.Equal("""{"type":"switch","id":2,"on":true}""", sent[5]);
        Assert.Equal("""{"type":"action","name":"togglePause"}""", sent[6]);
        Assert.Equal("""{"type":"action","name":"speed","value":2}""", sent[7]);
    }

    [Fact]
    public void Concurrent_senders_never_mix_up_messages()
    {
        using var server = new FakeMsmeLink();
        using var client = NewClient();
        client.Start(Settings(server));
        Wait.For("connected", () => client.IsConnected);

        Parallel.For(0, 4, t =>
        {
            for (int i = 0; i < 250; i++)
            {
                client.Press((t * 8 + i) % 32);
            }
        });

        Wait.For("1000 presses", () => server.Received.Count(m => FakeMsmeLink.Type(m) == "press") == 1000, 8000);
    }

    [Fact]
    public void When_the_connection_ends_msme_lets_go_of_what_was_held_and_the_client_comes_back()
    {
        using var server = new FakeMsmeLink();
        using var client = NewClient();
        var events = new Events(client);
        client.Start(Settings(server));
        Wait.For("connected", () => client.IsConnected);
        client.Press(5);
        Wait.For("held at MSME", () => server.Held.SequenceEqual([5]));

        server.DropClient();
        Wait.For("noticed the loss", () => !client.IsConnected);
        Assert.False(client.Game.Loaded);                       // nothing of the old session is kept
        Assert.Empty(server.Held);
        Assert.False(client.Press(5));

        Wait.For("reconnected by itself", () => client.IsConnected, 8000);
        Wait.For("the layout again", () => client.Game.Loaded);
        Assert.Equal(0, client.LampValue(4));
    }

    [Fact]
    public void Nobody_there_means_searching_and_it_connects_by_itself_when_msme_starts()
    {
        int port = Net.FreePort();
        using var client = NewClient();
        client.Start(() => new LinkSettings(port, "c", "Test", ""));
        Wait.For("searching", () => client.Status == LinkStatus.Searching);
        Thread.Sleep(300);
        Assert.False(client.IsConnected);

        using var server = new FakeMsmeLink(port);
        Wait.For("connected after MSME started", () => client.IsConnected, 8000);
    }

    [Fact]
    public void Without_a_port_setting_the_search_goes_over_the_known_ports()
    {
        using var server = new FakeMsmeLink();
        using var client = NewClient();
        client.ScanPorts = [Net.FreePort(), Net.FreePort(), server.Port];
        client.Start(() => new LinkSettings(0, "c", "Test", ""));
        Wait.For("connected on the third port", () => client.IsConnected);
        Assert.Equal(server.Port, client.Port);
    }

    [Fact]
    public void Odd_messages_are_ignored_and_the_link_stays_up()
    {
        using var server = new FakeMsmeLink();
        using var client = NewClient();
        var events = new Events(client);
        client.Start(Settings(server));
        Wait.For("connected", () => client.Game.Loaded);

        server.SendRaw("this is not json");
        server.SendRaw("[1,2,3]");
        server.SendRaw("\"just a string\"");
        server.SendRaw("{}");
        server.SendRaw("""{"type":"future-thing","x":1}""");
        server.SendRaw("""{"type":"displays","values":{"0":"1234"}}""");
        server.SendRaw("""{"type":"game","buttons":[{"nope":1},"text",{"id":"a"}],"switches":5}""");
        server.SendRaw("""{"type":"lamps","values":"nope"}""");
        server.SendRaw("""{"type":"lamps","values":{"x":1,"7":"bright","8":10}}""");
        server.SendLamps((9, 255));

        Wait.For("the good message after the bad ones", () => client.LampValue(9) == 255);
        Assert.Equal(10, client.LampValue(8));
        Assert.Equal(0, client.LampValue(7));
        Assert.True(client.IsConnected);
        Assert.False(client.Game.Loaded);                       // the odd "game" had loaded = absent
        Assert.Empty(client.Game.Buttons);
    }

    [Fact]
    public void An_error_from_msme_is_reported_and_does_not_close_the_connection()
    {
        using var server = new FakeMsmeLink();
        using var client = NewClient();
        var events = new Events(client);
        client.Start(Settings(server));
        Wait.For("connected", () => client.IsConnected);

        Assert.True(client.RequestArt(99));                      // unknown button: MSME answers with an error
        Wait.For("the error", () => !events.Errors.IsEmpty);
        Assert.Contains("unknown button", events.Errors.First());
        Assert.True(client.IsConnected);
    }

    [Fact]
    public void Button_pictures_arrive_once_per_layout_even_when_they_are_big()
    {
        using var server = new FakeMsmeLink();
        string big = Convert.ToBase64String(new byte[3 * 1024 * 1024]);         // three MB of "PNG"
        server.Images[1] = (big, Convert.ToBase64String([1, 2, 3]));
        using var client = NewClient();
        var events = new Events(client);
        client.Start(Settings(server));
        Wait.For("connected", () => client.Game.Loaded);

        Assert.True(client.RequestArt(1));
        Assert.False(client.RequestArt(1), "asked already: MSME keeps them, so it is not asked twice");
        Wait.For("the pictures", () => client.ArtOf(1) is not null, 8000);
        var art = client.ArtOf(1)!;
        Assert.Equal(3 * 1024 * 1024, art.Off!.Length);
        Assert.Equal([1, 2, 3], art.On);
        Assert.Equal(8, art.Width);
        Assert.Single(events.Art);

        server.SendGame();                                       // a new layout: the old pictures are gone and may be asked for again
        Wait.For("pictures dropped", () => client.ArtOf(1) is null);
        Assert.True(client.RequestArt(1));
    }

    [Fact]
    public void Stop_closes_the_connection_and_start_opens_it_again()
    {
        using var server = new FakeMsmeLink();
        using var client = NewClient();
        client.Start(Settings(server));
        Wait.For("connected", () => client.IsConnected);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        client.Stop();
        Assert.True(watch.ElapsedMilliseconds < 1500);
        Assert.Equal(LinkStatus.Off, client.Status);
        Assert.False(client.IsConnected);
        Wait.For("server saw the disconnect", () => !server.HasClient);
        int connections = server.Connections;
        Thread.Sleep(500);
        Assert.Equal(connections, server.Connections);          // it does not come back by itself

        client.Start(Settings(server));
        Wait.For("connected again", () => client.IsConnected);
    }

    [Fact]
    public void Starting_twice_leaves_one_connection()
    {
        using var server = new FakeMsmeLink();
        using var client = NewClient();
        client.Start(Settings(server));
        client.Start(Settings(server));
        client.Start(Settings(server));
        Wait.For("connected", () => client.IsConnected);
        Thread.Sleep(500);
        Assert.True(client.IsConnected);
        Assert.True(server.HasClient);
    }

    [Fact]
    public void A_server_that_never_answers_the_upgrade_does_not_hang_stop()
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        try
        {
            using var client = NewClient();
            client.Start(() => new LinkSettings(port, "c", "Test", ""));
            using var accepted = listener.AcceptTcpClient();      // never answers

            var watch = System.Diagnostics.Stopwatch.StartNew();
            client.Stop();
            Assert.True(watch.ElapsedMilliseconds < 1500, "Stop must not wait for a silent server");
            Assert.False(client.IsConnected);
        }
        finally
        {
            listener.Stop();
        }
    }
}

public class LinkIdentityTests
{
    [Fact]
    public void Makes_an_id_once_and_keeps_the_secret_in_its_own_file()
    {
        using var temp = new TempDir();
        string path = temp.Combine("msme-link.json");
        var first = new LinkIdentity(path);
        Assert.StartsWith("vpd-", first.ClientId);
        Assert.False(first.IsPaired);

        first.SetSecret("top-secret");
        var again = new LinkIdentity(path);
        Assert.Equal(first.ClientId, again.ClientId);
        Assert.Equal("top-secret", again.Secret);
        Assert.True(again.IsPaired);
    }

    [Fact]
    public void Forgetting_drops_the_secret_and_takes_a_new_id()
    {
        using var temp = new TempDir();
        var identity = new LinkIdentity(temp.Combine("msme-link.json"));
        string id = identity.ClientId;
        identity.SetSecret("abc");
        identity.Forget();
        Assert.False(identity.IsPaired);
        Assert.NotEqual(id, identity.ClientId);
        Assert.Equal(identity.ClientId, new LinkIdentity(temp.Combine("msme-link.json")).ClientId);
    }

    [Fact]
    public void A_damaged_file_is_not_a_problem()
    {
        using var temp = new TempDir();
        string path = temp.Combine("msme-link.json");
        File.WriteAllText(path, "{{{ not json");
        var identity = new LinkIdentity(path);
        Assert.StartsWith("vpd-", identity.ClientId);
        Assert.False(identity.IsPaired);
    }
}
