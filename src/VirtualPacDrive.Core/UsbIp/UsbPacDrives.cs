using VirtualPacDrive.Core.Util;

namespace VirtualPacDrive.Core.UsbIp;

/// <summary>
/// The virtual PacDrives MSME sees as real USB boards: the USB/IP server, the devices behind it, and the attaching of those devices
/// through the usbip-win2 driver (retried in the background, so starting this program before or after MSME makes no difference).
/// Lamps MSME writes arrive as <see cref="Changed"/>; output n of device d is bit n of <see cref="LedsOf"/>(d).
/// </summary>
public sealed class UsbPacDrives : IDisposable
{
    private readonly IUsbIpTool _tool;
    private readonly object _gate = new();
    private readonly Timer _timer;
    private readonly int _retryMs;
    private List<VirtualPacDriveDevice> _devices = [];
    private UsbIpServer? _server;
    private bool _enabled;
    private int _port = UsbIpServer.DefaultPort;
    private int _busy;
    private bool _disposed;
    private string _lastAttachError = "";
    private string _configKey = "";

    /// <summary>Set to "off" in the environment: no virtual USB devices at all (the test runs set it, so they never plug anything into the PC).</summary>
    public const string OffSwitch = "VIRTUAL_PACDRIVE_USBIP";

    private readonly bool _honourOffSwitch;

    public UsbPacDrives(IUsbIpTool? tool = null, int retryMs = 3000, bool honourOffSwitch = true)
    {
        _tool = tool ?? new UsbIpTool();
        _retryMs = retryMs;
        _honourOffSwitch = honourOffSwitch;
        _timer = new Timer(_ => AttachMissing(), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>Something visible changed: a lamp, an attachment, the server.</summary>
    public event Action? Changed;

    public IReadOnlyList<VirtualPacDriveDevice> Devices
    {
        get
        {
            lock (_gate)
            {
                return _devices;
            }
        }
    }

    public bool Enabled => _enabled;

    public bool DriverInstalled => _tool.Installed;

    public bool Listening => _server?.Listening == true;

    public int Port => _server?.Port ?? _port;

    /// <summary>Why the server is not running, or the last attach error; empty when all is well.</summary>
    public string Problem => _server?.Problem ?? _lastAttachError;

    public ushort LedsOf(int device)
    {
        lock (_gate)
        {
            return device >= 0 && device < _devices.Count ? _devices[device].Leds : (ushort)0;
        }
    }

    public bool IsAttached(int device)
    {
        lock (_gate)
        {
            return device >= 0 && device < _devices.Count && _server?.IsAttached(_devices[device]) == true;
        }
    }

    /// <summary>Output reports received from programs (MSME) since the devices were created.</summary>
    public long Reports
    {
        get
        {
            lock (_gate)
            {
                return _devices.Sum(d => d.Reports);
            }
        }
    }

    /// <summary>Takes over the settings: on or off, how many PacDrives, which serial numbers, which port. Cheap when nothing changed.</summary>
    public void Apply(bool enabled, int count, string serials, int port)
    {
        count = Math.Clamp(count, 1, 8);
        if (_honourOffSwitch && string.Equals(Environment.GetEnvironmentVariable(OffSwitch), "off", StringComparison.OrdinalIgnoreCase))
        {
            enabled = false;
        }

        string key = $"{enabled}|{count}|{serials}|{port}";
        lock (_gate)
        {
            if (_disposed || key == _configKey)
            {
                return;
            }

            _configKey = key;
        }

        Shutdown();
        _enabled = enabled;
        _port = port;
        if (!enabled)
        {
            Changed?.Invoke();
            return;
        }

        var names = ParseSerials(serials, count);
        var devices = Enumerable.Range(0, count).Select(i => new VirtualPacDriveDevice(i, names[i])).ToList();
        foreach (var device in devices)
        {
            device.LedsChanged += (_, _) => Changed?.Invoke();
        }

        var server = new UsbIpServer(devices, port);
        server.AttachedChanged += (_, _) => Changed?.Invoke();
        lock (_gate)
        {
            _devices = devices;
            _server = server;
        }

        server.Start();
        if (_retryMs > 0)
        {
            _timer.Change(0, _retryMs);   // (0 or less: only attach when asked, see AttachNow)
        }

        Changed?.Invoke();
    }

    /// <summary>"3,4" (or "3;4", or empty) -> one serial number per device; missing ones count on from the last number.</summary>
    public static IReadOnlyList<string> ParseSerials(string text, int count)
    {
        var given = (text ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        var result = new List<string>();
        int next = 3;
        for (int i = 0; i < count; i++)
        {
            string serial = i < given.Count ? given[i] : next.ToString();
            result.Add(serial.Length > 31 ? serial[..31] : serial);
            next = int.TryParse(serial, out int n) ? n + 1 : next + 1;
        }

        return result;
    }

    /// <summary>Attaches whatever is not attached yet, now (the "connect" button); returns what went wrong, or null.</summary>
    public string? AttachNow()
    {
        if (_retryMs > 0 && _server is not null)
        {
            _timer.Change(_retryMs, _retryMs);   // (after "detach": keep it attached again from now on)
        }

        AttachMissing();
        return string.IsNullOrEmpty(_lastAttachError) ? null : _lastAttachError;
    }

    /// <summary>Unplugs the virtual PacDrives (MSME sees the boards disappear). They are attached again by the background retry.</summary>
    public void DetachAll()
    {
        _timer.Change(Timeout.Infinite, Timeout.Infinite);
        DetachOurs();
    }

    private void AttachMissing()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1)
        {
            return;
        }

        try
        {
            UsbIpServer? server;
            List<VirtualPacDriveDevice> devices;
            lock (_gate)
            {
                server = _server;
                devices = _devices;
            }

            if (_disposed || server is null || !server.Listening || !_tool.Installed)
            {
                return;
            }

            var missing = devices.Where(d => !server.IsAttached(d)).ToList();
            if (missing.Count == 0)
            {
                _lastAttachError = "";
                return;
            }

            // A leftover import of ours (the driver still lists it, the server has lost the connection) would block a new attach.
            var ports = _tool.Ports();
            foreach (var device in missing)
            {
                string url = $"usbip://{UsbIpTool.Host}:{server.Port}/{device.BusId}";
                foreach (var stale in ports.Where(p => string.Equals(p.Url, url, StringComparison.OrdinalIgnoreCase)))
                {
                    _tool.Detach(stale.Port);
                }
            }

            string? error = null;
            foreach (var device in missing)
            {
                error = _tool.Attach(server.Port, device.BusId) ?? error;
            }

            if (error is not null && error != _lastAttachError)
            {
                Log.Warn($"USB/IP attach: {error}");
            }

            _lastAttachError = error ?? "";
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Error("Attaching the virtual PacDrives failed", ex);
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    private void DetachOurs()
    {
        UsbIpServer? server;
        lock (_gate)
        {
            server = _server;
        }

        if (server is null || !_tool.Installed)
        {
            return;
        }

        try
        {
            string prefix = $"usbip://{UsbIpTool.Host}:{server.Port}/";
            foreach (var port in _tool.Ports().Where(p => p.Url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            {
                _tool.Detach(port.Port);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Detaching the virtual PacDrives failed: {ex.Message}");
        }
    }

    private void Shutdown()
    {
        _timer.Change(Timeout.Infinite, Timeout.Infinite);
        DetachOurs();
        UsbIpServer? server;
        lock (_gate)
        {
            server = _server;
            _server = null;
            _devices = [];
        }

        server?.Dispose();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        Shutdown();
        _timer.Dispose();
    }
}
