using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace VirtualPacDrive.Tests.Support;

/// <summary>
/// A minimal stand-in for MSME's controller link server (docs/controller-link.md): one client at a time, hello with a key, then
/// lines both ways. Small and scriptable, so the client can be tested against odd behaviour a real MSME never shows (broken lines,
/// lines in pieces, silence). The real server code is tested separately (MsmeServerTests).
/// </summary>
internal sealed class FakeLinkServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _gate = new();
    private TcpClient? _client;
    private int _connections;

    public FakeLinkServer(int port = 0)
    {
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = Task.Run(AcceptLoop);
    }

    public int Port { get; }

    public string Key { get; set; } = "secret";

    /// <summary>What the welcome says (null = no version field).</summary>
    public string? Version { get; set; } = "9.9.9";

    /// <summary>Answer a correct hello with this instead of a welcome (an "error" line, for instance).</summary>
    public string? ReplyInsteadOfWelcome { get; set; }

    /// <summary>Every line a client sent, hello included.</summary>
    public ConcurrentQueue<string> Received { get; } = new();

    public int Connections => Volatile.Read(ref _connections);

    public bool HasClient
    {
        get
        {
            lock (_gate)
            {
                return _client is { Connected: true };
            }
        }
    }

    /// <summary>The buttons the client reported, as (button, down).</summary>
    public IReadOnlyList<(int Button, bool Down)> Buttons
    {
        get
        {
            var list = new List<(int, bool)>();
            foreach (string line in Received.ToArray())
            {
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;
                    if (root.TryGetProperty("type", out var t) && t.GetString() == "button")
                    {
                        list.Add((root.GetProperty("button").GetInt32(), root.GetProperty("down").GetBoolean()));
                    }
                }
                catch (JsonException)
                {
                }
            }

            return list;
        }
    }

    public JsonElement? Hello
    {
        get
        {
            string? line = Received.FirstOrDefault(l => l.Contains("\"hello\""));
            return line is null ? null : JsonDocument.Parse(line).RootElement.Clone();
        }
    }

    public void SendLine(string line) => SendRaw(line + "\n");

    public void SendRaw(string text)
    {
        TcpClient? client;
        lock (_gate)
        {
            client = _client;
        }

        if (client is null)
        {
            return;
        }

        try
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            client.GetStream().Write(bytes, 0, bytes.Length);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
        }
    }

    public void SendOutput(int channel, bool on) => SendLine($"{{\"type\":\"output\",\"channel\":{channel},\"on\":{(on ? "true" : "false")}}}");

    public void SendOutputs(params int[] on) => SendLine($"{{\"type\":\"outputs\",\"on\":[{string.Join(',', on)}]}}");

    /// <summary>Closes the connection from this side (MSME quit).</summary>
    public void DropClient()
    {
        TcpClient? client;
        lock (_gate)
        {
            client = _client;
            _client = null;
        }

        client?.Close();
    }

    private async Task AcceptLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }

            Interlocked.Increment(ref _connections);
            _ = Task.Run(() => Serve(client));
        }
    }

    private async Task Serve(TcpClient client)
    {
        try
        {
            var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8);
            string? hello = await reader.ReadLineAsync(_cts.Token).ConfigureAwait(false);
            if (hello is null)
            {
                return;
            }

            Received.Enqueue(hello);
            string? token = null;
            try
            {
                using var doc = JsonDocument.Parse(hello);
                token = doc.RootElement.TryGetProperty("token", out var t) ? t.GetString() : null;
            }
            catch (JsonException)
            {
            }

            if (token != Key)
            {
                await WriteAsync(stream, "{\"type\":\"error\",\"message\":\"wrong key\"}\n");
                return;
            }

            if (ReplyInsteadOfWelcome is { } reply)
            {
                await WriteAsync(stream, reply + "\n");
                return;
            }

            string version = Version is null ? "" : $",\"version\":\"{Version}\"";
            await WriteAsync(stream, $"{{\"type\":\"welcome\",\"v\":1,\"app\":\"MSME\"{version}}}\n");
            lock (_gate)
            {
                _client = client;
            }

            while (await reader.ReadLineAsync(_cts.Token).ConfigureAwait(false) is { } line)
            {
                Received.Enqueue(line);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
        {
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_client, client))
                {
                    _client = null;
                }
            }

            client.Close();
        }
    }

    private static async Task WriteAsync(NetworkStream stream, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        await stream.WriteAsync(bytes).ConfigureAwait(false);
    }

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Stop();
        DropClient();
    }
}
