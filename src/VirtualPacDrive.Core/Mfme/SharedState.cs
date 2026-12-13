using System.Diagnostics;
using System.Runtime.InteropServices;
using VirtualPacDrive.Core.Util;

namespace VirtualPacDrive.Core.Mfme;

/// <summary>What the PacDrive replacement DLL has written: the state of every virtual PacDrive.</summary>
/// <param name="Active">A program has initialised the DLL (PacInitialize) and not shut it down.</param>
/// <param name="Leds">One 16-bit mask per virtual device; output n of device d is bit n of Leds[d].</param>
public sealed record SharedSnapshot(bool Active, int DeviceCount, int ClientPid, string ClientName, int Sequence, int ShimVersion, IReadOnlyList<ushort> Leds)
{
    public static SharedSnapshot Idle { get; } = new(false, 0, 0, "", 0, 0, new ushort[SharedState.MaxDevices]);

    /// <summary>Is output <paramref name="output"/> (0-15) of device <paramref name="device"/> lit?</summary>
    public bool IsLit(int device, int output) =>
        device >= 0 && device < Leds.Count && output is >= 0 and < 16 && (Leds[device] & (1 << output)) != 0;

    public bool SameLamps(SharedSnapshot other) =>
        Active == other.Active && Leds.SequenceEqual(other.Leds) && ClientPid == other.ClientPid && DeviceCount == other.DeviceCount;
}

/// <summary>
/// The reading end of the shared memory block the PacDrive replacement DLL (shim\vpd_shared.h) writes into: one small named
/// file mapping and one named event. Whichever of the DLL and this program starts first creates them. Rather than trust the DLL
/// to say goodbye (a crashed emulator never does), it also checks that the process that last called PacInitialize still lives.
/// </summary>
public sealed unsafe class SharedState : IDisposable
{
    public const string MappingName = @"Local\VirtualPacDrive.State.v1";
    public const string EventName = @"Local\VirtualPacDrive.Changed.v1";
    public const int MaxDevices = 8;
    public const int Magic = 0x43415056;
    public const int Version = 1;

    // int32 slots of the block (vpd_shared.h)
    private const int SlotMagic = 0, SlotVersion = 1, SlotDevices = 2, SlotPid = 3, SlotSequence = 4, SlotShim = 5, SlotLeds = 8;
    private const int Size = 16 * 4;

    private readonly string _mappingName;
    private readonly string _eventName;
    private readonly object _gate = new();
    private IntPtr _map;
    private IntPtr _view;
    private IntPtr _event;
    private CancellationTokenSource? _cts;
    private SharedSnapshot _last = SharedSnapshot.Idle;
    private int _pidChecked;
    private long _pidCheckedAt;

    public SharedState(string mappingName = MappingName, string eventName = EventName)
    {
        _mappingName = mappingName;
        _eventName = eventName;
    }

    public bool IsOpen => _view != IntPtr.Zero;

    public string? Problem { get; private set; }

    /// <summary>The state changed (lamps, or a program started or stopped using the DLL). Raised on a background thread.</summary>
    public event Action<SharedSnapshot>? Changed;

    /// <summary>Creates or opens the shared block. False (and <see cref="Problem"/>) when Windows refuses.</summary>
    public bool Open()
    {
        lock (_gate)
        {
            if (IsOpen)
            {
                return true;
            }

            IntPtr descriptor = IntPtr.Zero;
            try
            {
                var attributes = new SECURITY_ATTRIBUTES { nLength = (uint)sizeof(SECURITY_ATTRIBUTES) };

                // Same user, any integrity level (an emulator "run as administrator" and this program must still reach each other).
                if (ConvertStringSecurityDescriptorToSecurityDescriptorW("D:(A;;GA;;;AU)(A;;GA;;;SY)(A;;GA;;;BA)", 1, out descriptor, out _))
                {
                    attributes.lpSecurityDescriptor = descriptor;
                }

                _map = CreateFileMappingW(new IntPtr(-1), ref attributes, 0x04 /* PAGE_READWRITE */, 0, Size, _mappingName);
                if (_map == IntPtr.Zero)
                {
                    Problem = $"CreateFileMapping failed (error {Marshal.GetLastWin32Error()})";
                    return false;
                }

                _view = MapViewOfFile(_map, 0xF001F /* FILE_MAP_ALL_ACCESS */, 0, 0, (UIntPtr)Size);
                if (_view == IntPtr.Zero)
                {
                    Problem = $"MapViewOfFile failed (error {Marshal.GetLastWin32Error()})";
                    Close();
                    return false;
                }

                _event = CreateEventW(ref attributes, false, false, _eventName);

                int* p = (int*)_view;
                if (Volatile.Read(ref p[SlotMagic]) != Magic)
                {
                    Volatile.Write(ref p[SlotVersion], Version);
                    Interlocked.Exchange(ref p[SlotMagic], Magic);
                }

                Problem = null;
                return true;
            }
            finally
            {
                if (descriptor != IntPtr.Zero)
                {
                    LocalFree(descriptor);
                }
            }
        }
    }

    /// <summary>Reads the block now.</summary>
    public SharedSnapshot Read()
    {
        if (!IsOpen)
        {
            return SharedSnapshot.Idle;
        }

        int* p = (int*)_view;
        int pid = Volatile.Read(ref p[SlotPid]);
        var leds = new ushort[MaxDevices];
        for (int i = 0; i < MaxDevices; i++)
        {
            leds[i] = (ushort)(Volatile.Read(ref p[SlotLeds + i]) & 0xFFFF);
        }

        return new SharedSnapshot(
            pid != 0,
            Volatile.Read(ref p[SlotDevices]),
            pid,
            pid != 0 ? ProcessName(pid) : "",
            Volatile.Read(ref p[SlotSequence]),
            Volatile.Read(ref p[SlotShim]),
            leds);
    }

    /// <summary>Starts watching: raises <see cref="Changed"/> whenever the DLL writes something.</summary>
    public void Start()
    {
        if (!Open() || _cts is not null)
        {
            return;
        }

        var cts = _cts = new CancellationTokenSource();
        _ = Task.Factory.StartNew(() => Watch(cts.Token), cts.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts = null;
    }

    private void Watch(CancellationToken token)
    {
        var first = Read();
        _last = first;
        if (first.Active)
        {
            Raise(first);
        }

        while (!token.IsCancellationRequested)
        {
            // The DLL signals on every change; the timeout is the safety net (and the heartbeat for a client that died).
            if (_event != IntPtr.Zero)
            {
                WaitForSingleObject(_event, 250);
            }
            else
            {
                Thread.Sleep(20);
            }

            if (token.IsCancellationRequested)
            {
                break;
            }

            try
            {
                CheckClientAlive();
                var now = Read();
                if (!now.SameLamps(_last))
                {
                    _last = now;
                    Raise(now);
                }
            }
            catch (Exception ex)
            {
                Log.Error("Reading the PacDrive shared memory failed", ex);
                Thread.Sleep(200);
            }
        }
    }

    private void Raise(SharedSnapshot snapshot)
    {
        try
        {
            Changed?.Invoke(snapshot);
        }
        catch (Exception ex)
        {
            Log.Error("A shared-memory listener failed", ex);
        }
    }

    // A program that was killed never calls PacShutdown: its lamps would stay lit for ever.
    private void CheckClientAlive()
    {
        long now = Environment.TickCount64;
        if (now - _pidCheckedAt < 1000)
        {
            return;
        }

        _pidCheckedAt = now;
        int* p = (int*)_view;
        int pid = Volatile.Read(ref p[SlotPid]);
        if (pid == 0)
        {
            _pidChecked = 0;
            return;
        }

        if (!ProcessIsAlive(pid))
        {
            Log.Info($"PacDrive client {pid} is gone without saying goodbye: lamps cleared");
            ClearBlock();
        }

        _pidChecked = pid;
    }

    /// <summary>Everything off, no client (also used by "all lamps off" and by tests).</summary>
    public void ClearBlock()
    {
        if (!IsOpen)
        {
            return;
        }

        int* p = (int*)_view;
        for (int i = 0; i < MaxDevices; i++)
        {
            Interlocked.Exchange(ref p[SlotLeds + i], 0);
        }

        Interlocked.Exchange(ref p[SlotDevices], 0);
        Interlocked.Exchange(ref p[SlotPid], 0);
        Interlocked.Increment(ref p[SlotSequence]);
    }

    /// <summary>Writes lamps as the DLL would (used by tests and by the "test the MFME path" button).</summary>
    public void WriteForTest(int device, ushort mask, int devices = 2, int pid = 0)
    {
        if (!IsOpen)
        {
            return;
        }

        int* p = (int*)_view;
        Interlocked.Exchange(ref p[SlotLeds + device], mask);
        Interlocked.Exchange(ref p[SlotDevices], devices);
        Interlocked.Exchange(ref p[SlotPid], pid == 0 ? Environment.ProcessId : pid);
        Interlocked.Increment(ref p[SlotSequence]);
        if (_event != IntPtr.Zero)
        {
            SetEvent(_event);
        }
    }

    private static bool ProcessIsAlive(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (Exception)
        {
            return true;    // access problems: assume it lives rather than clear lamps by mistake
        }
    }

    private static string ProcessName(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.ProcessName;
        }
        catch (Exception)
        {
            return "";
        }
    }

    private void Close()
    {
        if (_view != IntPtr.Zero)
        {
            UnmapViewOfFile(_view);
            _view = IntPtr.Zero;
        }

        if (_map != IntPtr.Zero)
        {
            CloseHandle(_map);
            _map = IntPtr.Zero;
        }

        if (_event != IntPtr.Zero)
        {
            CloseHandle(_event);
            _event = IntPtr.Zero;
        }
    }

    public void Dispose()
    {
        Stop();
        lock (_gate)
        {
            Close();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_ATTRIBUTES
    {
        public uint nLength;
        public IntPtr lpSecurityDescriptor;
        public int bInheritHandle;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileMappingW(IntPtr file, ref SECURITY_ATTRIBUTES attributes, uint protect, uint high, uint low, string name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr MapViewOfFile(IntPtr map, uint access, uint high, uint low, UIntPtr bytes);

    [DllImport("kernel32.dll")]
    private static extern bool UnmapViewOfFile(IntPtr view);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateEventW(ref SECURITY_ATTRIBUTES attributes, bool manualReset, bool initialState, string name);

    [DllImport("kernel32.dll")]
    private static extern bool SetEvent(IntPtr handle);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string sddl, uint revision, out IntPtr descriptor, out uint size);
}
