using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using VirtualPacDrive.Core.Util;

namespace VirtualPacDrive.Core.Link;

/// <summary>
/// The panel side of MSME's "controller link" (MSME docs/controller-link.md, protocol v1): plain TCP to 127.0.0.1, one JSON
/// object per line. Says hello, then reports button presses and receives lamp changes. Keeps trying to (re)connect, so it
/// does not matter which of the two programs is started first, and a restart of MSME is picked up by itself.
/// </summary>
public sealed class ControllerLinkClient : IDisposable
{
    public const int ProtocolVersion = 1;

    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private StreamWriter? _writer;
    private string _lastStatus = "";

    public string PanelId { get; set; } = "virtual-pacdrive-streamdeck-xl";

    public string PanelName { get; set; } = "Stream Deck XL";

    /// <summary>How many lamps (channels 0..Outputs-1) this panel announces.</summary>
    public int Outputs { get; set; } = 32;

    /// <summary>How many buttons this panel announces.</summary>
    public int Buttons { get; set; } = 32;

    /// <summary>Where MSME listens. Always this PC; the field exists for the tests.</summary>
    public string Host { get; set; } = "127.0.0.1";

    public bool IsConnected { get; private set; }

    public string Status { get; private set; } = "Link off";

    /// <summary>Name and version MSME reported in its welcome, or "".</summary>
    public string PeerVersion { get; private set; } = "";

    /// <summary>The state of the link changed (connected, status text).</summary>
    public event Action<bool, string>? StatusChanged;

    /// <summary>One lamp changed: (channel, on).</summary>
    public event Action<int, bool>? OutputChanged;

    /// <summary>The whole picture: every channel that is on (empty = all off). Sent after welcome and when MSME switches everything off.</summary>
    public event Action<IReadOnlyCollection<int>>? OutputsReset;

    public void Start(int port, string token) => Start(() => (port, token));

    /// <summary>
    /// Starts connecting. <paramref name="settings"/> is asked before every attempt, so a port or key that MSME changed
    /// meanwhile (the user switched the controller panel on, or made a new key) is picked up without restarting anything.
    /// </summary>
    public void Start(Func<(int Port, string Token)> settings)
    {
        Stop();
        var cts = _cts = new CancellationTokenSource();
        _ = Task.Run(() => RunAsync(settings, cts.Token));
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
            _writer = null;
        }

        if (IsConnected || Status != "Link off")
        {
            SetStatus(false, "Link off");
        }
    }

    /// <summary>Sends "button n went down / up". False when there is no connection (the press is lost, as with a pulled cable).</summary>
    public bool SendButton(int button, bool down)
    {
        lock (_gate)
        {
            if (_writer is null)
            {
                return false;
            }

            try
            {
                _writer.WriteLine($"{{\"type\":\"button\",\"button\":{button},\"down\":{(down ? "true" : "false")}}}");
                return true;
            }
            catch (IOException)
            {
                return false;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
        }
    }

    private async Task RunAsync(Func<(int Port, string Token)> settings, CancellationToken ct)
    {
        int failures = 0;
        while (!ct.IsCancellationRequested)
        {
            string? problem = null;
            int port = 7440;
            try
            {
                string token;
                (port, token) = settings();
                SetStatus(false, $"Connecting to MSME on {Host}:{port} ...");
                using var client = new TcpClient { NoDelay = true };
                await client.ConnectAsync(Host, port, ct).ConfigureAwait(false);
                await using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.UTF8);
                var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };

                await writer.WriteLineAsync(JsonSerializer.Serialize(new
                {
                    type = "hello",
                    v = ProtocolVersion,
                    name = PanelName,
                    id = PanelId,
                    outputs = Outputs,
                    buttons = Buttons,
                    token,
                })).ConfigureAwait(false);

                while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
                {
                    if (!Handle(line, writer, out problem))
                    {
                        break;
                    }

                    failures = 0;
                }

                problem ??= "MSME closed the connection.";
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or SocketException or InvalidOperationException)
            {
                problem = ex is SocketException { SocketErrorCode: SocketError.ConnectionRefused }
                    ? $"MSME is not listening on port {port}. Start MSME and switch on Settings > Controller panel."
                    : $"MSME not reachable: {ex.Message}";
            }

            lock (_gate)
            {
                _writer = null;
            }

            PeerVersion = "";
            SetStatus(false, problem ?? "Disconnected");
            failures++;

            try
            {
                // 1 s at first so a restart of MSME is noticed quickly, then at most every 5 s.
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(5, 1 + failures)), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    // False = drop the connection (MSME said "error"); problem says why.
    private bool Handle(string line, StreamWriter writer, out string? problem)
    {
        problem = null;
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Text(root, "type") is not { } type)
            {
                return true;
            }

            switch (type)
            {
                case "welcome":
                    PeerVersion = Text(root, "version") ?? "";
                    lock (_gate)
                    {
                        _writer = writer;
                    }

                    SetStatus(true, PeerVersion.Length > 0 ? $"Connected to MSME {PeerVersion}" : "Connected to MSME");
                    break;

                case "error":
                    problem = Text(root, "message") is { } message ? $"MSME refused the link: {message}" : "MSME refused the link.";
                    return false;

                case "outputs" when root.TryGetProperty("on", out var on) && on.ValueKind == JsonValueKind.Array:
                    OutputsReset?.Invoke([.. on.EnumerateArray()
                        .Where(e => e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out _))
                        .Select(e => e.GetInt32())]);
                    break;

                case "output" when Number(root, "channel") is { } channel
                                   && root.TryGetProperty("on", out var lit) && lit.ValueKind is JsonValueKind.True or JsonValueKind.False:
                    OutputChanged?.Invoke(channel, lit.GetBoolean());
                    break;

                // "pong" and every type this version does not know are ignored, as the protocol asks.
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or OverflowException)
        {
            // A line that is not what the protocol says is ignored: a strange line must never cost the connection.
        }

        return true;
    }

    // The text of a property, or null when it is missing or not a string (GetString throws on numbers).
    private static string? Text(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    // The whole number in a property, or null when it is missing, not a number or not a whole number (TryGetInt32 throws on text).
    private static int? Number(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) ? number : null;

    private void SetStatus(bool connected, string status)
    {
        IsConnected = connected;
        Status = status;
        if (status != _lastStatus)
        {
            _lastStatus = status;
            Log.Info($"MSME link: {status}");
        }

        StatusChanged?.Invoke(connected, status);
    }

    public void Dispose() => Stop();
}
