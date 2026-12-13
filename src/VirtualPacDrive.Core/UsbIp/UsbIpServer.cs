using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using VirtualPacDrive.Core.Util;

namespace VirtualPacDrive.Core.UsbIp;

/// <summary>
/// A USB/IP server (protocol 1.1.1) that exports virtual PacDrives. A USB/IP client driver on the same PC (usbip-win2) attaches them,
/// after which Windows sees ordinary USB HID devices. Only 127.0.0.1 is ever listened on.
/// Wire format (all numbers big-endian): operations are an 8-byte header (version, code, status) plus a body; once a device is
/// imported the connection carries URBs: 48-byte headers (command, seqnum, devid, direction, endpoint + 28 bytes of command data).
/// </summary>
public sealed class UsbIpServer : IDisposable
{
    public const int DefaultPort = 3240;

    private const ushort Version = 0x0111;
    private const ushort OpReqDevlist = 0x8005, OpRepDevlist = 0x0005, OpReqImport = 0x8003, OpRepImport = 0x0003;
    private const int CmdSubmit = 1, CmdUnlink = 2, RetSubmit = 3, RetUnlink = 4;
    private const int StatusStall = -32, StatusReset = -104;   // -EPIPE, -ECONNRESET

    private readonly IReadOnlyList<VirtualPacDriveDevice> _devices;
    private readonly object _gate = new();
    private readonly HashSet<VirtualPacDriveDevice> _attached = [];
    private readonly List<TcpClient> _clients = [];
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;

    public UsbIpServer(IReadOnlyList<VirtualPacDriveDevice> devices, int port = DefaultPort)
    {
        _devices = devices;
        Port = port;
    }

    public int Port { get; private set; }

    public bool Listening => _listener is not null;

    /// <summary>Why the server could not start (the port is taken, ...), or null.</summary>
    public string? Problem { get; private set; }

    /// <summary>A device was attached by a client (true) or detached (false).</summary>
    public event Action<VirtualPacDriveDevice, bool>? AttachedChanged;

    public bool IsAttached(VirtualPacDriveDevice device)
    {
        lock (_gate)
        {
            return _attached.Contains(device);
        }
    }

    public bool Start()
    {
        lock (_gate)
        {
            if (_listener is not null)
            {
                return true;
            }

            try
            {
                var listener = new TcpListener(IPAddress.Loopback, Port);
                listener.Start();
                Port = ((IPEndPoint)listener.LocalEndpoint).Port;
                _listener = listener;
                var cts = _cts = new CancellationTokenSource();
                _ = Task.Run(() => AcceptLoop(listener, cts.Token));
                Problem = null;
                Log.Info($"USB/IP server listening on 127.0.0.1:{Port} ({_devices.Count} virtual PacDrive(s))");
                return true;
            }
            catch (SocketException ex)
            {
                Problem = ex.Message;
                Log.Warn($"USB/IP server could not listen on port {Port}: {ex.Message}");
                return false;
            }
        }
    }

    public void Stop()
    {
        TcpListener? listener;
        List<TcpClient> clients;
        lock (_gate)
        {
            listener = _listener;
            _listener = null;
            _cts?.Cancel();
            clients = [.. _clients];
        }

        listener?.Stop();
        foreach (var client in clients)
        {
            try
            {
                client.Close();
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
            {
            }
        }
    }

    public void Dispose() => Stop();

    private async Task AcceptLoop(TcpListener listener, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException or InvalidOperationException)
            {
                return;
            }

            client.NoDelay = true;
            lock (_gate)
            {
                _clients.Add(client);
            }

            _ = Task.Run(() => Serve(client, token), token);
        }
    }

    private async Task Serve(TcpClient client, CancellationToken token)
    {
        VirtualPacDriveDevice? attached = null;
        try
        {
            using var stream = client.GetStream();
            var header = new byte[8];
            await ReadExactly(stream, header, token).ConfigureAwait(false);
            ushort code = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(2));

            if (code == OpReqDevlist)
            {
                await SendDevlist(stream, token).ConfigureAwait(false);
            }
            else if (code == OpReqImport)
            {
                var busId = new byte[32];
                await ReadExactly(stream, busId, token).ConfigureAwait(false);
                string wanted = Encoding.ASCII.GetString(busId).TrimEnd('\0');
                var device = _devices.FirstOrDefault(d => d.BusId == wanted);
                if (device is null || !TryAttach(device))
                {
                    Log.Warn($"USB/IP: import of '{wanted}' refused ({(device is null ? "no such device" : "already attached")})");
                    await Send(stream, OpHeader(OpRepImport, 1), token).ConfigureAwait(false);
                    return;
                }

                attached = device;
                device.Reset();
                await Send(stream, [.. OpHeader(OpRepImport, 0), .. DeviceStruct(device)], token).ConfigureAwait(false);
                Log.Info($"USB/IP: virtual PacDrive {device.BusId} (serial {device.Serial}) attached");
                AttachedChanged?.Invoke(device, true);
                await Urbs(stream, device, token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or OperationCanceledException or EndOfStreamException)
        {
            // The client went away (detached, or Windows shut down): the normal way for an attachment to end.
        }
        catch (Exception ex)
        {
            Log.Error("USB/IP connection failed", ex);
        }
        finally
        {
            lock (_gate)
            {
                _clients.Remove(client);
            }

            client.Close();
            if (attached is not null)
            {
                lock (_gate)
                {
                    _attached.Remove(attached);
                }

                Log.Info($"USB/IP: virtual PacDrive {attached.BusId} detached");
                AttachedChanged?.Invoke(attached, false);
            }
        }
    }

    private bool TryAttach(VirtualPacDriveDevice device)
    {
        lock (_gate)
        {
            return _attached.Add(device);
        }
    }

    // ---- operations -----------------------------------------------------------------------------------------------------

    private static byte[] OpHeader(ushort code, uint status)
    {
        var header = new byte[8];
        BinaryPrimitives.WriteUInt16BigEndian(header, Version);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(2), code);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), status);
        return header;
    }

    /// <summary>struct usbip_usb_device: 312 bytes.</summary>
    private static byte[] DeviceStruct(VirtualPacDriveDevice device)
    {
        var data = new byte[312];
        Encoding.ASCII.GetBytes(device.Path).CopyTo(data, 0);
        Encoding.ASCII.GetBytes(device.BusId).CopyTo(data, 256);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(288), 1);                          // busnum
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(292), (uint)device.Index + 1);     // devnum
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(296), 2);                          // speed: full
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(300), VirtualPacDriveDevice.VendorId);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(302), VirtualPacDriveDevice.ProductId);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(304), 0x0001);                     // bcdDevice
        data[306] = 0;                                                                       // class: per interface
        data[307] = 0;
        data[308] = 0;
        data[309] = 1;                                                                       // bConfigurationValue
        data[310] = 1;                                                                       // bNumConfigurations
        data[311] = 1;                                                                       // bNumInterfaces
        return data;
    }

    private async Task SendDevlist(NetworkStream stream, CancellationToken token)
    {
        var reply = new List<byte>(OpHeader(OpRepDevlist, 0));
        var count = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(count, (uint)_devices.Count);
        reply.AddRange(count);
        foreach (var device in _devices)
        {
            reply.AddRange(DeviceStruct(device));
            reply.AddRange([(byte)3, (byte)0, (byte)0, (byte)0]);   // the one interface: class HID, no subclass, no protocol, padding
        }

        await Send(stream, [.. reply], token).ConfigureAwait(false);
    }

    // ---- URBs -----------------------------------------------------------------------------------------------------------

    private static async Task Urbs(NetworkStream stream, VirtualPacDriveDevice device, CancellationToken token)
    {
        var writeLock = new SemaphoreSlim(1, 1);
        var pendingIn = new HashSet<uint>();   // interrupt IN requests with nothing to say: kept until the client unlinks them
        var header = new byte[48];

        while (!token.IsCancellationRequested)
        {
            await ReadExactly(stream, header, token).ConfigureAwait(false);
            int command = BinaryPrimitives.ReadInt32BigEndian(header);
            uint seq = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(4));
            int direction = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(12));
            int endpoint = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(16));

            if (command == CmdUnlink)
            {
                uint target = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(20));
                bool wasPending = pendingIn.Remove(target);
                await Reply(RetUnlink, seq, wasPending ? StatusReset : 0, [], writeLock, stream, token).ConfigureAwait(false);
                continue;
            }

            if (command != CmdSubmit)
            {
                throw new InvalidDataException($"unexpected USB/IP command {command}");
            }

            int length = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(24));
            var data = Array.Empty<byte>();
            if (direction == 0 && length > 0)
            {
                data = new byte[length];
                await ReadExactly(stream, data, token).ConfigureAwait(false);
            }

            if (endpoint == 0)
            {
                byte requestType = header[40];
                byte request = header[41];
                ushort value = (ushort)(header[42] | (header[43] << 8));
                ushort index = (ushort)(header[44] | (header[45] << 8));
                var answer = device.Control(requestType, request, value, index, data);
                if (answer is null)
                {
                    await Reply(RetSubmit, seq, StatusStall, [], writeLock, stream, token).ConfigureAwait(false);
                }
                else
                {
                    bool deviceToHost = (requestType & 0x80) != 0;
                    var send = deviceToHost && answer.Length > length ? answer[..length] : answer;
                    await Reply(RetSubmit, seq, 0, deviceToHost ? send : [], writeLock, stream, token, actual: deviceToHost ? send.Length : length)
                        .ConfigureAwait(false);
                }
            }
            else if (direction == 0)
            {
                device.OutputReport(data);   // interrupt OUT: an output report
                await Reply(RetSubmit, seq, 0, [], writeLock, stream, token, actual: length).ConfigureAwait(false);
            }
            else
            {
                pendingIn.Add(seq);          // interrupt IN: the device never has input to report
            }
        }
    }

    private static async Task Reply(int command, uint seq, int status, byte[] data, SemaphoreSlim writeLock, NetworkStream stream,
        CancellationToken token, int? actual = null)
    {
        var message = new byte[48 + data.Length];
        BinaryPrimitives.WriteInt32BigEndian(message, command);
        BinaryPrimitives.WriteUInt32BigEndian(message.AsSpan(4), seq);
        BinaryPrimitives.WriteInt32BigEndian(message.AsSpan(20), status);
        if (command == RetSubmit)
        {
            BinaryPrimitives.WriteInt32BigEndian(message.AsSpan(24), actual ?? data.Length);
            BinaryPrimitives.WriteInt32BigEndian(message.AsSpan(32), 0);
        }

        data.CopyTo(message, 48);
        await writeLock.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await stream.WriteAsync(message, token).ConfigureAwait(false);
        }
        finally
        {
            writeLock.Release();
        }
    }

    private static async Task Send(NetworkStream stream, byte[] data, CancellationToken token) =>
        await stream.WriteAsync(data, token).ConfigureAwait(false);

    private static async Task ReadExactly(NetworkStream stream, byte[] buffer, CancellationToken token)
    {
        int done = 0;
        while (done < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(done), token).ConfigureAwait(false);
            if (read == 0)
            {
                throw new EndOfStreamException();
            }

            done += read;
        }
    }
}
