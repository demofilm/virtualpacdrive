using System.Net;
using System.Net.Sockets;
using VirtualPacDrive.Core.Input;
using VirtualPacDrive.Core.Model;

namespace VirtualPacDrive.Tests.Support;

/// <summary>A folder under %TEMP% that disappears with the test.</summary>
internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "vpd-test-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (Exception)
        {
            // A virus scanner may still hold a file; the OS cleans %TEMP% eventually.
        }
    }
}

internal static class Wait
{
    /// <summary>Polls until the condition holds; false after the timeout.</summary>
    public static bool Until(Func<bool> condition, int timeoutMs = 4000)
    {
        var until = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < until)
        {
            if (condition())
            {
                return true;
            }

            Thread.Sleep(10);
        }

        return condition();
    }

    /// <summary>Asserts the condition becomes true; the message names what was waited for.</summary>
    public static void For(string what, Func<bool> condition, int timeoutMs = 4000) =>
        Assert.True(Until(condition, timeoutMs), $"Timed out after {timeoutMs} ms waiting for: {what}");

    /// <summary>Asserts the condition stays false for a while (something that must NOT happen).</summary>
    public static void Never(string what, Func<bool> condition, int forMs = 300)
    {
        Assert.False(Until(condition, forMs), $"This happened but must not: {what}");
    }
}

internal static class Net
{
    /// <summary>A TCP port nobody listens on right now.</summary>
    public static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}

/// <summary>Records the keys the engine would type.</summary>
internal sealed class FakeKeySender : IKeySender
{
    private readonly object _gate = new();
    private readonly List<string> _events = [];

    public bool Succeed { get; set; } = true;

    public IReadOnlyList<string> Events
    {
        get
        {
            lock (_gate)
            {
                return [.. _events];
            }
        }
    }

    public bool KeyDown(string key, KeyModifiers modifiers) => Record("down", key, modifiers);

    public bool KeyUp(string key, KeyModifiers modifiers) => Record("up", key, modifiers);

    public void Clear()
    {
        lock (_gate)
        {
            _events.Clear();
        }
    }

    private bool Record(string what, string key, KeyModifiers modifiers)
    {
        lock (_gate)
        {
            _events.Add(modifiers == KeyModifiers.None ? $"{what}:{key}" : $"{what}:{modifiers}+{key}");
        }

        return Succeed;
    }
}

/// <summary>The window in front, settable from a test.</summary>
internal sealed class FakeForeground
{
    private ForegroundInfo? _current = Make("MFME", "Fruit Machine Emulator");

    public ForegroundInfo? Current
    {
        get => Volatile.Read(ref _current);
        set => Volatile.Write(ref _current, value);
    }

    public Func<ForegroundInfo?> Source => () => Current;

    private static int _handles = 100;

    public static ForegroundInfo Make(string process, string title, bool elevated = false, int pid = 4242) =>
        new(new IntPtr(Interlocked.Increment(ref _handles)), title, process, pid, elevated);

    public void Set(string process, string title, bool elevated = false) => Current = Make(process, title, elevated);
}
