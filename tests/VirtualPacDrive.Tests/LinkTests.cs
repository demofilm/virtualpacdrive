using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Text;
using VirtualPacDrive.Core.Link;
using VirtualPacDrive.Tests.Support;

namespace VirtualPacDrive.Tests;

/// <summary>The panel side of the controller link, against a scripted stand-in for MSME.</summary>
public class LinkClientTests
{
    private static ControllerLinkClient NewClient(string id = "test-panel", string name = "Test Panel") =>
        new() { PanelId = id, PanelName = name, Outputs = 32, Buttons = 32 };

    private sealed class Events
    {
        public readonly ConcurrentQueue<(int Channel, bool On)> Outputs = new();
        public readonly ConcurrentQueue<int[]> Resets = new();
        public readonly ConcurrentQueue<(bool Connected, string Status)> Statuses = new();

        public Events(ControllerLinkClient client)
        {
            client.OutputChanged += (c, on) => Outputs.Enqueue((c, on));
            client.OutputsReset += set => Resets.Enqueue([.. set.Order()]);
            client.StatusChanged += (connected, status) => Statuses.Enqueue((connected, status));
        }
    }

    [Fact]
    public void Says_hello_with_everything_msme_needs_and_gets_connected()
    {
        using var server = new FakeLinkServer { Key = "k-1" };
        using var client = NewClient("my-panel", "My Panel");
        client.Start(server.Port, "k-1");

        Wait.For("connected", () => client.IsConnected);
        Assert.Equal("9.9.9", client.PeerVersion);
        Assert.Contains("9.9.9", client.Status);

        var hello = server.Hello!.Value;
        Assert.Equal("hello", hello.GetProperty("type").GetString());
        Assert.Equal(1, hello.GetProperty("v").GetInt32());
        Assert.Equal("my-panel", hello.GetProperty("id").GetString());
        Assert.Equal("My Panel", hello.GetProperty("name").GetString());
        Assert.Equal(32, hello.GetProperty("outputs").GetInt32());
        Assert.Equal(32, hello.GetProperty("buttons").GetInt32());
        Assert.Equal("k-1", hello.GetProperty("token").GetString());
    }

    [Fact]
    public void A_welcome_without_a_version_is_fine()
    {
        using var server = new FakeLinkServer { Version = null };
        using var client = NewClient();
        client.Start(server.Port, "secret");
        Wait.For("connected", () => client.IsConnected);
        Assert.Equal("", client.PeerVersion);
        Assert.Equal("Connected to MSME", client.Status);
    }

    [Fact]
    public void Lamps_come_in_one_at_a_time_and_as_a_whole_picture()
    {
        using var server = new FakeLinkServer();
        using var client = NewClient();
        var events = new Events(client);
        client.Start(server.Port, "secret");
        Wait.For("connected", () => client.IsConnected);

        server.SendOutput(5, true);
        server.SendOutput(5, false);
        server.SendOutputs(1, 2, 3);
        server.SendOutputs();
        Wait.For("all four messages", () => events.Outputs.Count == 2 && events.Resets.Count == 2);

        Assert.Equal([(5, true), (5, false)], events.Outputs.ToArray());
        Assert.Equal([[1, 2, 3], []], events.Resets.ToArray());
    }

    [Fact]
    public void Odd_lines_are_ignored_and_the_link_stays_up()
    {
        using var server = new FakeLinkServer();
        using var client = NewClient();
        var events = new Events(client);
        client.Start(server.Port, "secret");
        Wait.For("connected", () => client.IsConnected);

        server.SendLine("this is not json");
        server.SendLine("[1,2,3]");
        server.SendLine("\"just a string\"");
        server.SendLine("{}");
        server.SendLine("{\"type\":\"pong\"}");
        server.SendLine("{\"type\":\"future-thing\",\"x\":1}");
        server.SendLine("{\"type\":\"output\",\"channel\":\"seven\",\"on\":true}");
        server.SendLine("{\"type\":\"output\",\"channel\":7}");
        server.SendLine("{\"type\":\"outputs\",\"on\":\"all\"}");
        server.SendLine("{\"type\":\"outputs\",\"on\":[1,\"x\",null,2]}");
        server.SendOutput(9, true);

        Wait.For("the good line after the bad ones", () => events.Outputs.Count == 1);
        Assert.Equal((9, true), events.Outputs.Single());
        Assert.Equal([[1, 2]], events.Resets.ToArray());
        Assert.True(client.IsConnected);
    }

    [Fact]
    public void A_line_that_arrives_in_pieces_is_put_together_and_crlf_is_fine()
    {
        using var server = new FakeLinkServer();
        using var client = NewClient();
        var events = new Events(client);
        client.Start(server.Port, "secret");
        Wait.For("connected", () => client.IsConnected);

        server.SendRaw("{\"type\":\"out");
        Thread.Sleep(50);
        server.SendRaw("put\",\"channel\":4,");
        Thread.Sleep(50);
        server.SendRaw("\"on\":true}\r\n{\"type\":\"output\",\"channel\":5,\"on\":true}\r\n");

        Wait.For("both outputs", () => events.Outputs.Count == 2);
        Assert.Equal([(4, true), (5, true)], events.Outputs.ToArray());
    }

    [Fact]
    public void A_burst_of_five_thousand_lamp_changes_arrives_complete_and_in_order()
    {
        using var server = new FakeLinkServer();
        using var client = NewClient();
        var events = new Events(client);
        client.Start(server.Port, "secret");
        Wait.For("connected", () => client.IsConnected);

        var sb = new StringBuilder();
        for (int i = 0; i < 5000; i++)
        {
            sb.Append($"{{\"type\":\"output\",\"channel\":{i % 32},\"on\":{(i % 2 == 0 ? "true" : "false")}}}\n");
        }

        server.SendRaw(sb.ToString());
        Wait.For("5000 lines", () => events.Outputs.Count == 5000, 10000);
        var all = events.Outputs.ToArray();
        for (int i = 0; i < all.Length; i++)
        {
            Assert.Equal((i % 32, i % 2 == 0), all[i]);
        }
    }

    [Fact]
    public void Buttons_go_to_msme_as_one_json_line_each()
    {
        using var server = new FakeLinkServer();
        using var client = NewClient();
        Assert.False(client.SendButton(1, true), "not connected yet: the press is lost, not queued");

        client.Start(server.Port, "secret");
        Wait.For("connected", () => client.IsConnected);

        Assert.True(client.SendButton(7, true));
        Assert.True(client.SendButton(7, false));
        Assert.True(client.SendButton(31, true));
        Wait.For("three button lines", () => server.Buttons.Count == 3);
        Assert.Equal([(7, true), (7, false), (31, true)], server.Buttons);
        Assert.Contains("{\"type\":\"button\",\"button\":7,\"down\":true}", server.Received);
    }

    [Fact]
    public void Concurrent_senders_never_mix_up_lines()
    {
        using var server = new FakeLinkServer();
        using var client = NewClient();
        client.Start(server.Port, "secret");
        Wait.For("connected", () => client.IsConnected);

        Parallel.For(0, 4, t =>
        {
            for (int i = 0; i < 250; i++)
            {
                client.SendButton((t * 8 + i) % 32, i % 2 == 0);
            }
        });

        Wait.For("1000 lines", () => server.Buttons.Count == 1000, 8000);
    }

    [Fact]
    public void A_wrong_key_says_so_and_does_not_look_connected()
    {
        using var server = new FakeLinkServer { Key = "right" };
        using var client = NewClient();
        client.Start(server.Port, "wrong");

        Wait.For("an error message", () => client.Status.Contains("wrong key"));
        Assert.False(client.IsConnected);
        Assert.False(client.SendButton(1, true));
    }

    [Fact]
    public void Port_and_key_are_asked_again_before_every_attempt_so_a_new_key_in_msme_is_picked_up()
    {
        using var server = new FakeLinkServer { Key = "new-key" };
        using var client = NewClient();
        string key = "old-key";
        client.Start(() => (server.Port, key));

        Wait.For("first refusal", () => client.Status.Contains("wrong key"));
        key = "new-key";                                   // MSME's user made a new key
        Wait.For("connected with the new key", () => client.IsConnected, 8000);
    }

    [Fact]
    public void Nobody_listening_gives_a_clear_message_and_it_connects_by_itself_when_msme_starts()
    {
        int port = Net.FreePort();
        using var client = NewClient();
        client.Start(port, "secret");

        Wait.For("a 'not listening' message", () => client.Status.Contains("not listening") && client.Status.Contains(port.ToString()));
        Assert.False(client.IsConnected);

        using var server = new FakeLinkServer(port);
        Wait.For("connected after MSME started", () => client.IsConnected, 10000);
    }

    [Fact]
    public void When_msme_quits_it_reconnects_after_a_restart_and_lamps_are_reported_off()
    {
        int port;
        using var client = NewClient();
        var events = new Events(client);
        using (var first = new FakeLinkServer())
        {
            port = first.Port;
            client.Start(port, "secret");
            Wait.For("connected", () => client.IsConnected);
        }

        Wait.For("noticed the loss", () => !client.IsConnected);
        Assert.False(client.SendButton(1, true));

        using var second = new FakeLinkServer(port);
        Wait.For("reconnected", () => client.IsConnected, 12000);
        Assert.True(client.SendButton(1, true));
        Wait.For("button arrives at the new server", () => second.Buttons.Count == 1);
    }

    [Fact]
    public void Stop_closes_the_link_and_start_opens_it_again()
    {
        using var server = new FakeLinkServer();
        using var client = NewClient();
        client.Start(server.Port, "secret");
        Wait.For("connected", () => client.IsConnected);

        client.Stop();
        Assert.False(client.IsConnected);
        Assert.Equal("Link off", client.Status);
        Wait.For("server saw the disconnect", () => !server.HasClient);
        int connections = server.Connections;
        Thread.Sleep(1500);
        Assert.Equal(connections, server.Connections);          // it does not come back by itself

        client.Start(server.Port, "secret");
        Wait.For("connected again", () => client.IsConnected);
    }

    [Fact]
    public void Starting_twice_leaves_one_connection_not_two()
    {
        using var server = new FakeLinkServer();
        using var client = NewClient();
        client.Start(server.Port, "secret");
        client.Start(server.Port, "secret");
        client.Start(server.Port, "secret");
        Wait.For("connected", () => client.IsConnected);
        Thread.Sleep(500);
        Assert.True(client.IsConnected);
        Assert.True(server.HasClient);
    }

    [Fact]
    public void An_error_from_msme_is_shown_and_retried()
    {
        using var server = new FakeLinkServer { ReplyInsteadOfWelcome = "{\"type\":\"error\",\"message\":\"another panel is already connected\"}" };
        using var client = NewClient();
        client.Start(server.Port, "secret");

        Wait.For("the message", () => client.Status.Contains("another panel is already connected"));
        Assert.False(client.IsConnected);
        Wait.For("a second attempt", () => server.Connections >= 2, 8000);

        server.ReplyInsteadOfWelcome = null;
        Wait.For("connected", () => client.IsConnected, 8000);
    }

    [Fact]
    public void A_server_that_is_silent_after_connecting_does_not_hang_stop()
    {
        var listener = new TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        try
        {
            using var client = NewClient();
            client.Start(port, "secret");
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
