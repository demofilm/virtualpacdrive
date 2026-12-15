using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using VirtualPacDrive.Core.Util;

namespace VirtualPacDrive.Core.Link;

/// <summary>
/// The client of MSME Link (protocol 1): a WebSocket on 127.0.0.1 through which this program follows a running MSME (the buttons of the
/// loaded layout, their lamps, their pictures) and presses its buttons. The first time MSME asks the user to allow this program and hands
/// out a secret (see <see cref="Start"/>); later connections need no question.
/// Keeps looking for MSME (ports 47840 and up) and reconnects by itself, so it does not matter which program is started first.
/// </summary>
public sealed class MsmeLinkClient : IDisposable
{
    public const int ProtocolVersion = 1;
    public const int FirstPort = 47840;
    public const int LastPort = 47889;

    private const int MaxMessageBytes = 64 * 1024 * 1024;       // an `image` reply can be megabytes
    private const int ConnectTimeoutMs = 1500;

    private readonly object _gate = new();
    private readonly ConcurrentDictionary<int, int> _lamps = new();
    private readonly ConcurrentDictionary<int, LinkButtonArt> _art = new();
    private readonly HashSet<int> _artAsked = [];
    private CancellationTokenSource? _cts;
    private Channel<string>? _outbox;
    private readonly SemaphoreSlim _retry = new(0, 1);
    private volatile LinkGame _game = LinkGame.None;
    private volatile LinkMachineState _state = LinkMachineState.Unknown;

    /// <summary>The ports looked at (in this order) when the settings give no port. Changed by tests only.</summary>
    public IReadOnlyList<int> ScanPorts { get; set; } = [.. Enumerable.Range(FirstPort, LastPort - FirstPort + 1)];

    /// <summary>How long to wait between two searches for MSME.</summary>
    public int SearchIntervalMs { get; set; } = 2000;

    public LinkStatus Status { get; private set; } = LinkStatus.Off;

    /// <summary>A short explanation next to <see cref="Status"/> (the reason MSME gave, what went wrong), or "".</summary>
    public string Detail { get; private set; } = "";

    public bool IsConnected => Status == LinkStatus.Connected;

    /// <summary>The MSME version from its welcome ("2026.12.15"), or "".</summary>
    public string PeerVersion { get; private set; } = "";

    /// <summary>"studio" or "player", or "".</summary>
    public string PeerEdition { get; private set; } = "";

    /// <summary>The port of the MSME we are connected to (or last tried), 0 when none.</summary>
    public int Port { get; private set; }

    public LinkGame Game => _game;

    public LinkMachineState MachineState => _state;

    /// <summary>The status (or its detail) changed.</summary>
    public event Action<LinkStatus, string>? StatusChanged;

    /// <summary>Another layout was loaded (or the layout was edited); <see cref="LinkGame.None"/> when the connection ended.</summary>
    public event Action<LinkGame>? GameChanged;

    /// <summary>Lamps changed: (lamp id, brightness 0-255). After a new game or a lost connection every lamp counts as 0 again (a call with no items).</summary>
    public event Action<IReadOnlyList<KeyValuePair<int, int>>>? LampsChanged;

    public event Action<LinkMachineState>? StateChanged;

    /// <summary>The pictures of a button arrived (see <see cref="RequestArt"/>).</summary>
    public event Action<LinkButtonArt>? ArtArrived;

    /// <summary>MSME refused a message (a button that is not there, an action it cannot do).</summary>
    public event Action<string>? MessageRefused;

    /// <summary>The current brightness of a lamp, 0 when it is off or unknown.</summary>
    public int LampValue(int id) => _lamps.TryGetValue(id, out int value) ? value : 0;

    /// <summary>Every lamp MSME has reported that is not 0, as (id, brightness), by id.</summary>
    public IReadOnlyList<KeyValuePair<int, int>> LitLamps() => [.. _lamps.Where(l => l.Value > 0).OrderBy(l => l.Key)];

    /// <summary>The pictures of a button, once they have arrived.</summary>
    public LinkButtonArt? ArtOf(int id) => _art.TryGetValue(id, out var art) ? art : null;

    /// <summary>Starts looking for MSME. <paramref name="secretIssued"/> gets the secret MSME hands out at the first pairing: keep it.</summary>
    /// <param name="settings">Asked before every attempt, so a changed port or a stored secret is picked up without a restart.</param>
    public void Start(Func<LinkSettings> settings, Action<string>? secretIssued = null)
    {
        Stop();
        var cts = _cts = new CancellationTokenSource();
        SetStatus(LinkStatus.Searching, "");
        _ = Task.Run(() => RunAsync(settings, secretIssued, cts.Token));
    }

    public void Stop()
    {
        var cts = _cts;
        _cts = null;
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }

        lock (_gate)
        {
            _outbox = null;
        }

        if (Status != LinkStatus.Off)
        {
            ClearGame();
            SetStatus(LinkStatus.Off, "");
        }
    }

    /// <summary>After "denied": try again (the user changed their mind, or switched External control back on).</summary>
    public void RetryNow()
    {
        try
        {
            _retry.Release();
        }
        catch (SemaphoreFullException)
        {
            // already asked
        }
    }

    // ---- commands -------------------------------------------------------------------------------------------------------------

    /// <summary>Presses a button of the layout and keeps it down until <see cref="Release"/>. False when there is no connection.</summary>
    public bool Press(int id) => Send(new { type = "press", id });

    public bool Release(int id) => Send(new { type = "release", id });

    /// <summary>Press, wait <paramref name="ms"/> (MSME takes 10-5000) and release: for a coin or a START that should not stay down.</summary>
    public bool Pulse(int id, int ms = 100) => Send(new { type = "pulse", id, ms = Math.Clamp(ms, 10, 5000) });

    public bool SetSwitch(int id, bool on) => Send(new { type = "switch", id, on });

    /// <summary>pause, resume, togglePause, mute, unmute, toggleMute, quickSave, quickLoad, speed (with a value).</summary>
    public bool DoAction(string name, double? value = null) =>
        value is { } v ? Send(new { type = "action", name, value = v }) : Send(new { type = "action", name });

    /// <summary>Asks for the pictures of a button; they arrive as <see cref="ArtArrived"/>. Asks once per layout.</summary>
    public bool RequestArt(int id)
    {
        lock (_artAsked)
        {
            if (!_artAsked.Add(id))
            {
                return false;
            }
        }

        return Send(new { type = "image", id });
    }

    private bool Send(object message)
    {
        Channel<string>? outbox;
        lock (_gate)
        {
            outbox = _outbox;
        }

        return outbox is not null && Status == LinkStatus.Connected && outbox.Writer.TryWrite(JsonSerializer.Serialize(message));
    }

    // ---- the connection ---------------------------------------------------------------------------------------------------------

    private enum Outcome
    {
        NoAnswer,
        Ended,
        Denied,
    }

    private async Task RunAsync(Func<LinkSettings> settings, Action<string>? secretIssued, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var s = settings();
                int[] ports = s.Port is >= 1 and <= 65535 ? [s.Port] : [.. ScanPorts];
                var outcome = Outcome.NoAnswer;
                foreach (int port in ports)
                {
                    outcome = await TryPortAsync(port, s, secretIssued, ct).ConfigureAwait(false);
                    if (outcome != Outcome.NoAnswer)
                    {
                        break;
                    }
                }

                if (ct.IsCancellationRequested)
                {
                    return;
                }

                if (outcome == Outcome.Denied)
                {
                    // Asking again and again would show the user the same question again and again.
                    await _retry.WaitAsync(ct).ConfigureAwait(false);
                    SetStatus(LinkStatus.Searching, "");
                    continue;
                }

                if (Status != LinkStatus.Searching)
                {
                    SetStatus(LinkStatus.Searching, "");
                }

                await Task.WhenAny(Task.Delay(SearchIntervalMs, ct), _retry.WaitAsync(ct)).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                Log.Error("MSME Link: unexpected problem", ex);
                try
                {
                    await Task.Delay(SearchIntervalMs, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    private async Task<Outcome> TryPortAsync(int port, LinkSettings s, Action<string>? secretIssued, CancellationToken ct)
    {
        using var ws = new ClientWebSocket();
        using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            connectCts.CancelAfter(ConnectTimeoutMs);
            try
            {
                // No Origin header is sent: MSME refuses a request that has one.
                await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), connectCts.Token).ConfigureAwait(false);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                return Outcome.NoAnswer;
            }
        }

        Port = port;
        var outbox = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
        using var session = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var writer = Task.Run(() => WriteLoopAsync(ws, outbox.Reader, session.Token));
        var outcome = Outcome.NoAnswer;
        try
        {
            object hello = string.IsNullOrEmpty(s.Secret)
                ? new { type = "hello", protocol = ProtocolVersion, client = new { id = s.ClientId, name = s.ClientName } }
                : new { type = "hello", protocol = ProtocolVersion, client = new { id = s.ClientId, name = s.ClientName }, secret = s.Secret };
            outbox.Writer.TryWrite(JsonSerializer.Serialize(hello));

            // MSME answers at once when it knows this program; when it takes longer it is asking the user.
            _ = Task.Run(async () =>
            {
                await Task.Delay(1200, session.Token).ConfigureAwait(false);
                if (Status == LinkStatus.Searching)
                {
                    SetStatus(LinkStatus.WaitingForApproval, "");
                }
            }, session.Token).ContinueWith(_ => { }, TaskScheduler.Default);

            outcome = await ReadLoopAsync(ws, outbox, secretIssued, session.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // stopping
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or InvalidOperationException)
        {
            Log.Info($"MSME Link: connection lost ({ex.Message})");
            outcome = Outcome.Ended;
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_outbox, outbox))
                {
                    _outbox = null;
                }
            }

            outbox.Writer.TryComplete();
            session.Cancel();
            try
            {
                await writer.ConfigureAwait(false);
            }
            catch (Exception)
            {
                // the socket is gone anyway
            }

            if (Status is LinkStatus.Connected or LinkStatus.WaitingForApproval)
            {
                ClearGame();
                if (outcome != Outcome.Denied)
                {
                    SetStatus(LinkStatus.Searching, "");
                }
            }
        }

        return outcome;
    }

    private static async Task WriteLoopAsync(ClientWebSocket ws, ChannelReader<string> reader, CancellationToken ct)
    {
        await foreach (string text in reader.ReadAllAsync(ct).ConfigureAwait(false))
        {
            if (ws.State != WebSocketState.Open)
            {
                return;
            }

            await ws.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
        }
    }

    private async Task<Outcome> ReadLoopAsync(ClientWebSocket ws, Channel<string> outbox, Action<string>? secretIssued, CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        using var message = new MemoryStream();
        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            message.SetLength(0);
            WebSocketReceiveResult result;
            do
            {
                result = await ws.ReceiveAsync(buffer, ct).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return Status == LinkStatus.Denied ? Outcome.Denied : Outcome.Ended;
                }

                message.Write(buffer, 0, result.Count);
                if (message.Length > MaxMessageBytes)
                {
                    Log.Warn("MSME Link: a message was larger than 64 MB; the connection is dropped");
                    return Outcome.Ended;
                }
            }
            while (!result.EndOfMessage);

            if (result.MessageType != WebSocketMessageType.Text)
            {
                continue;
            }

            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(message.ToArray());
            }
            catch (JsonException)
            {
                continue;
            }

            using (doc)
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    continue;           // protocol 1 only has objects; anything else is noise
                }

                Outcome? outcome = null;
                try
                {
                    outcome = Handle(doc.RootElement, outbox, secretIssued);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // A message (or whoever listens to it) went wrong: that must not cost the connection.
                    Log.Error("MSME Link: a message could not be handled", ex);
                }

                if (outcome is { } done)
                {
                    return done;
                }
            }
        }

        return Status == LinkStatus.Denied ? Outcome.Denied : Outcome.Ended;
    }

    // Null = carry on.
    private Outcome? Handle(JsonElement m, Channel<string> outbox, Action<string>? secretIssued)
    {
        string type = m.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : "";
        switch (type)
        {
            case "welcome":
            {
                PeerVersion = Text(m, "msme");
                PeerEdition = Text(m, "edition");
                string secret = Text(m, "secret");
                if (secret.Length > 0)
                {
                    secretIssued?.Invoke(secret);
                }

                lock (_gate)
                {
                    _outbox = outbox;
                }

                SetStatus(LinkStatus.Connected, PeerVersion.Length > 0 ? $"MSME {PeerVersion}" : "MSME");
                Log.Info($"MSME Link: connected to MSME {PeerVersion} ({PeerEdition}) on port {Port}{(secret.Length > 0 ? ", paired" : "")}");

                // The lamps behind the layout's buttons and the machine's state: that is all a panel needs. (`game` comes by itself.)
                outbox.Writer.TryWrite("""{"type":"subscribe","lamps":"buttons","state":true}""");
                return null;
            }

            case "denied":
            {
                string reason = Text(m, "reason");
                Log.Info($"MSME Link: refused ({reason})");
                if (reason.Equals("switched off", StringComparison.OrdinalIgnoreCase))
                {
                    ClearGame();
                    SetStatus(LinkStatus.Searching, reason);
                    return Outcome.Ended;
                }

                SetStatus(LinkStatus.Denied, reason);
                return Outcome.Denied;
            }

            case "game":
                OnGame(m);
                return null;

            case "state":
            {
                var state = new LinkMachineState(Bool(m, "running"), Bool(m, "paused"),
                    m.TryGetProperty("speed", out var sp) && sp.ValueKind == JsonValueKind.Number ? sp.GetDouble() : 1, Bool(m, "muted"));
                _state = state;
                StateChanged?.Invoke(state);
                return null;
            }

            case "lamps":
                if (m.TryGetProperty("values", out var values) && values.ValueKind == JsonValueKind.Object)
                {
                    var changed = new List<KeyValuePair<int, int>>();
                    foreach (var property in values.EnumerateObject())
                    {
                        if (int.TryParse(property.Name, out int id) && property.Value.ValueKind == JsonValueKind.Number)
                        {
                            int brightness = Math.Clamp(property.Value.GetInt32(), 0, 255);
                            _lamps[id] = brightness;
                            changed.Add(new(id, brightness));
                        }
                    }

                    if (changed.Count > 0)
                    {
                        LampsChanged?.Invoke(changed);
                    }
                }

                return null;

            case "image":
                OnImage(m);
                return null;

            case "error":
            {
                string text = $"{Text(m, "of")}: {Text(m, "reason")}";
                Log.Warn($"MSME Link: MSME refused a message ({text})");
                MessageRefused?.Invoke(text);
                return null;
            }

            default:
                return null;        // displays, digits and whatever protocol 1 grows: ignored on purpose
        }
    }

    private void OnGame(JsonElement m)
    {
        var buttons = new List<LinkButton>();
        if (m.TryGetProperty("buttons", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var b in list.EnumerateArray())
            {
                if (b.ValueKind != JsonValueKind.Object || !b.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number)
                {
                    continue;
                }

                var keys = new List<string>();
                if (b.TryGetProperty("keys", out var k) && k.ValueKind == JsonValueKind.Array)
                {
                    keys.AddRange(k.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString() ?? ""));
                }

                int? lamp = b.TryGetProperty("lamp", out var l) && l.ValueKind == JsonValueKind.Number ? l.GetInt32() : null;
                buttons.Add(new LinkButton(id.GetInt32(), Text(b, "caption"), lamp, keys, Bool(b, "isCoin"), Bool(b, "checkbox"),
                    !b.TryGetProperty("visible", out _) || Bool(b, "visible"), Bool(b, "image")));
            }
        }

        var switches = new List<LinkSwitch>();
        if (m.TryGetProperty("switches", out var sw) && sw.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in sw.EnumerateArray())
            {
                if (s.ValueKind == JsonValueKind.Object && s.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number)
                {
                    switches.Add(new LinkSwitch(id.GetInt32(), Text(s, "label"), Text(s, "kind")));
                }
            }
        }

        _lamps.Clear();
        _art.Clear();
        lock (_artAsked)
        {
            _artAsked.Clear();
        }

        var game = new LinkGame(Bool(m, "loaded"), Text(m, "name"), Text(m, "board"), buttons, switches);
        _game = game;
        Log.Info(game.Loaded ? $"MSME Link: game '{game.Name}' ({game.Board}), {buttons.Count} buttons" : "MSME Link: no game loaded");
        LampsChanged?.Invoke([]);
        GameChanged?.Invoke(game);
    }

    private void OnImage(JsonElement m)
    {
        if (!m.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number)
        {
            return;
        }

        byte[]? Decode(string name)
        {
            if (m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String)
            {
                try
                {
                    return Convert.FromBase64String(v.GetString() ?? "");
                }
                catch (FormatException)
                {
                    return null;
                }
            }

            return null;
        }

        int Number(string name) => m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
        var art = new LinkButtonArt(id.GetInt32(), Number("width"), Number("height"), Decode("off"), Decode("on"));
        _art[art.Id] = art;
        ArtArrived?.Invoke(art);
    }

    private void ClearGame()
    {
        bool had = _game.Loaded || !_lamps.IsEmpty;
        _game = LinkGame.None;
        _state = LinkMachineState.Unknown;
        PeerVersion = "";
        PeerEdition = "";
        _lamps.Clear();
        _art.Clear();
        lock (_artAsked)
        {
            _artAsked.Clear();
        }

        if (had)
        {
            LampsChanged?.Invoke([]);
            GameChanged?.Invoke(LinkGame.None);
        }
    }

    private void SetStatus(LinkStatus status, string detail)
    {
        if (Status == status && Detail == detail)
        {
            return;
        }

        Status = status;
        Detail = detail;
        StatusChanged?.Invoke(status, detail);
    }

    private static string Text(JsonElement m, string name) =>
        m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static bool Bool(JsonElement m, string name) => m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    public void Dispose() => Stop();
}
