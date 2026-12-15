using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace VirtualPacDrive.Tests.Support;

/// <summary>
/// A stand-in for MSME's Link server, written from PROTOCOL.md (not from MSME's code): a loopback TCP listener, the minimal HTTP
/// upgrade (a request with an Origin header is refused with 403), then JSON text frames. Scriptable: the test decides when the user
/// "allows", what the layout looks like and which lamps burn, and can see what the client sent.
/// </summary>
internal sealed class FakeMsmeLink : IDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _gate = new();
    private readonly List<Conn> _conns = [];
    private int _connections;
    private readonly ConcurrentDictionary<string, string> _secrets = new();     // client id -> secret

    public FakeMsmeLink(int port = 0)
    {
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = Task.Run(AcceptLoop);
    }

    public int Port { get; }

    public string Version { get; set; } = "2026.12.15";

    public string Edition { get; set; } = "player";

    /// <summary>The user's answer to "allow this program?": true = Allow, false = Deny, null = no answer yet (the question stays open).</summary>
    public bool? Decision { get; set; } = true;

    /// <summary>Refuse every hello with this reason (a denied message), e.g. "switched off".</summary>
    public string? RefuseWith { get; set; }

    /// <summary>The secret handed out at pairing.</summary>
    public string IssuedSecret { get; set; } = "s3cret-from-msme";

    public int Connections => Volatile.Read(ref _connections);

    /// <summary>Every JSON message a client sent (hello included).</summary>
    public ConcurrentQueue<JsonElement> Received { get; } = new();

    public int Refused { get; private set; }

    public bool HasClient
    {
        get
        {
            lock (_gate)
            {
                return _conns.Any(c => c.Ready);
            }
        }
    }

    /// <summary>The layout MSME has loaded, sent after the welcome and with <see cref="SendGame"/>.</summary>
    public string GameJson { get; set; } = DefaultGame(32);

    public ConcurrentDictionary<int, (string Off, string On)> Images { get; } = new();

    public JsonElement? Hello => Received.FirstOrDefault(m => Type(m) == "hello") is { ValueKind: JsonValueKind.Object } h ? h : null;

    /// <summary>Held button ids right now (press without release), per what the clients sent; cleared when a client disconnects.</summary>
    public IReadOnlyList<int> Held
    {
        get
        {
            lock (_gate)
            {
                return [.. _held.Order()];
            }
        }
    }

    private readonly HashSet<int> _held = [];

    /// <summary>The press / release messages the client sent, as (button id, down). A pulse counts as down, up.</summary>
    public IReadOnlyList<(int Button, bool Down)> Buttons
    {
        get
        {
            var list = new List<(int, bool)>();
            foreach (var m in Received.ToArray())
            {
                string type = Type(m);
                if (type is "press" or "release" or "pulse")
                {
                    int id = m.GetProperty("id").GetInt32();
                    list.Add((id, type != "release"));
                    if (type == "pulse")
                    {
                        list.Add((id, false));
                    }
                }
            }

            return list;
        }
    }

    public IReadOnlyList<string> Actions =>
        [.. Received.ToArray().Where(m => Type(m) == "action").Select(m => m.GetProperty("name").GetString() ?? "")];

    /// <summary>A layout of <paramref name="buttons"/> buttons: id n, caption "B n", lamp n, key none.</summary>
    public static string DefaultGame(int buttons, string name = "Test Machine")
    {
        var items = Enumerable.Range(0, buttons)
            .Select(i => new { id = i, caption = $"B{i}", lamp = (int?)i, keys = Array.Empty<string>(), isCoin = false, checkbox = false, visible = true, image = false });
        return JsonSerializer.Serialize(new { type = "game", loaded = true, name, board = "Test board", buttons = items, lamps = buttons, displays = 0, digits = 0, switches = Array.Empty<object>() });
    }

    public static string Type(JsonElement m) =>
        m.ValueKind == JsonValueKind.Object && m.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";

    // ---- scripting ------------------------------------------------------------------------------------------------

    public void SendGame() => Broadcast(GameJson);

    public void SendLamps(params (int Id, int Value)[] values) =>
        Broadcast(JsonSerializer.Serialize(new { type = "lamps", values = values.ToDictionary(v => v.Id.ToString(), v => v.Value) }));

    /// <summary>One lamp on (255) or off (0).</summary>
    public void SendOutput(int channel, bool on) => SendLamps((channel, on ? 255 : 0));

    /// <summary>These lamps burn and every other lamp 0..31 is off.</summary>
    public void SendOutputs(params int[] on) =>
        SendLamps([.. Enumerable.Range(0, 32).Select(i => (i, on.Contains(i) ? 255 : 0))]);

    public void SendState(bool running, bool paused, double speed = 1, bool muted = false) =>
        Broadcast(JsonSerializer.Serialize(new { type = "state", running, paused, speed, muted }));

    public void SendRaw(string json) => Broadcast(json);

    public void DropClient()
    {
        Conn[] conns;
        lock (_gate)
        {
            conns = [.. _conns];
        }

        foreach (var c in conns)
        {
            c.Kill();
        }
    }

    private void Broadcast(string json)
    {
        Conn[] conns;
        lock (_gate)
        {
            conns = [.. _conns.Where(c => c.Ready)];
        }

        foreach (var c in conns)
        {
            c.Send(json);
        }
    }

    // ---- server ---------------------------------------------------------------------------------------------------

    private async Task AcceptLoop()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var tcp = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);
                _ = Task.Run(() => Serve(tcp));
            }
        }
        catch (Exception)
        {
            // stopped
        }
    }

    private async Task Serve(TcpClient tcp)
    {
        var conn = new Conn(tcp);
        try
        {
            var stream = tcp.GetStream();
            string head = await ReadHead(stream).ConfigureAwait(false);
            var lines = head.Split("\r\n");
            var headers = lines.Skip(1).Where(l => l.Contains(':')).ToDictionary(l => l[..l.IndexOf(':')].Trim().ToLowerInvariant(), l => l[(l.IndexOf(':') + 1)..].Trim());
            if (headers.ContainsKey("origin") || !headers.TryGetValue("sec-websocket-key", out string? key))
            {
                Refused++;
                await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 403 Forbidden\r\nContent-Length: 0\r\nConnection: close\r\n\r\n")).ConfigureAwait(false);
                return;
            }

            string accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n")).ConfigureAwait(false);
            Interlocked.Increment(ref _connections);
            conn.Ws = WebSocket.CreateFromStream(stream, isServer: true, subProtocol: null, keepAliveInterval: TimeSpan.FromSeconds(30));
            lock (_gate)
            {
                _conns.Add(conn);
            }

            await Talk(conn).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // the client went away
        }
        finally
        {
            lock (_gate)
            {
                _conns.Remove(conn);
                if (conn.WasReady)
                {
                    _held.Clear();         // MSME lets go of what a client held when it disconnects
                }
            }

            conn.Kill();
        }
    }

    private async Task Talk(Conn conn)
    {
        var ws = conn.Ws!;
        var buffer = new byte[64 * 1024];
        string clientId = "";
        while (ws.State == WebSocketState.Open && !_cts.IsCancellationRequested)
        {
            using var ms = new MemoryStream();
            WebSocketReceiveResult r;
            do
            {
                r = await ws.ReceiveAsync(buffer, _cts.Token).ConfigureAwait(false);
                if (r.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }

                ms.Write(buffer, 0, r.Count);
            }
            while (!r.EndOfMessage);

            JsonElement m;
            try
            {
                m = JsonDocument.Parse(ms.ToArray()).RootElement.Clone();
            }
            catch (JsonException)
            {
                continue;
            }

            Received.Enqueue(m);
            string type = Type(m);
            if (!conn.Ready)
            {
                if (type != "hello")
                {
                    continue;
                }

                if (RefuseWith is { } reason)
                {
                    conn.Send(JsonSerializer.Serialize(new { type = "denied", reason }));
                    await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "denied", CancellationToken.None).ConfigureAwait(false);
                    return;
                }

                var client = m.GetProperty("client");
                clientId = client.GetProperty("id").GetString() ?? "";
                string given = m.TryGetProperty("secret", out var sec) ? sec.GetString() ?? "" : "";
                string? issued = null;
                if (!(given.Length > 0 && _secrets.TryGetValue(clientId, out string? known) && known == given))
                {
                    // The user is asked. The question stays open until the test says Allow or Deny.
                    while (Decision is null && ws.State == WebSocketState.Open && !_cts.IsCancellationRequested)
                    {
                        await Task.Delay(20).ConfigureAwait(false);
                    }

                    if (Decision != true)
                    {
                        conn.Send(JsonSerializer.Serialize(new { type = "denied", reason = "denied by the user" }));
                        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "denied", CancellationToken.None).ConfigureAwait(false);
                        return;
                    }

                    issued = IssuedSecret;
                    _secrets[clientId] = issued;
                }

                conn.Send(issued is null
                    ? JsonSerializer.Serialize(new { type = "welcome", msme = Version, edition = Edition })
                    : JsonSerializer.Serialize(new { type = "welcome", msme = Version, edition = Edition, secret = issued }));
                conn.Send(GameJson);
                conn.Ready = true;
                conn.WasReady = true;
                continue;
            }

            lock (_gate)
            {
                switch (type)
                {
                    case "press":
                        _held.Add(m.GetProperty("id").GetInt32());
                        break;
                    case "release":
                        _held.Remove(m.GetProperty("id").GetInt32());
                        break;
                }
            }

            if (type == "image" && m.TryGetProperty("id", out var idElement))
            {
                int id = idElement.GetInt32();
                if (Images.TryGetValue(id, out var png))
                {
                    conn.Send(JsonSerializer.Serialize(new { type = "image", id, width = 8, height = 8, off = png.Off, on = png.On }));
                }
                else
                {
                    conn.Send(JsonSerializer.Serialize(new { type = "error", of = "image", reason = "unknown button" }));
                }
            }
        }
    }

    private static async Task<string> ReadHead(NetworkStream stream)
    {
        var sb = new StringBuilder();
        var one = new byte[1];
        while (!sb.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            if (await stream.ReadAsync(one).ConfigureAwait(false) == 0)
            {
                throw new IOException("closed");
            }

            sb.Append((char)one[0]);
        }

        return sb.ToString();
    }

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Stop();
        DropClient();
    }

    private sealed class Conn(TcpClient tcp)
    {
        private readonly SemaphoreSlim _send = new(1, 1);

        public WebSocket? Ws { get; set; }

        public volatile bool Ready;

        public volatile bool WasReady;

        public void Send(string json)
        {
            var ws = Ws;
            if (ws is not { State: WebSocketState.Open })
            {
                return;
            }

            _send.Wait();
            try
            {
                ws.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None).GetAwaiter().GetResult();
            }
            catch (Exception)
            {
                // the client is gone
            }
            finally
            {
                _send.Release();
            }
        }

        public void Kill()
        {
            Ready = false;
            try
            {
                tcp.Client.Close();
                tcp.Close();
            }
            catch (Exception)
            {
                // already closed
            }
        }
    }
}
