using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using VirtualPacDrive.Core.UsbIp;

namespace VirtualPacDrive.Tests.Support;

/// <summary>A bare-bones USB/IP client (what usbip-win2's driver does), to test the server without installing a driver.</summary>
internal sealed class UsbIpTestClient : IDisposable
{
    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private uint _seq;

    private UsbIpTestClient(TcpClient client)
    {
        _client = client;
        _stream = client.GetStream();
        _stream.ReadTimeout = 5000;
    }

    public static TcpClient Connect(int port)
    {
        var client = new TcpClient { NoDelay = true };
        client.Connect(IPAddress.Loopback, port);
        return client;
    }

    private static byte[] Op(ushort code)
    {
        var header = new byte[8];
        BinaryPrimitives.WriteUInt16BigEndian(header, 0x0111);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(2), code);
        return header;
    }

    private static byte[] Read(NetworkStream stream, int count)
    {
        var buffer = new byte[count];
        int done = 0;
        while (done < count)
        {
            int n = stream.Read(buffer, done, count - done);
            if (n == 0)
            {
                throw new EndOfStreamException();
            }

            done += n;
        }

        return buffer;
    }

    /// <summary>OP_REQ_DEVLIST: bus id, vendor id and product id of every exported device.</summary>
    public static List<(string BusId, ushort Vendor, ushort Product, string Path)> Devlist(int port)
    {
        using var client = Connect(port);
        var stream = client.GetStream();
        stream.Write(Op(0x8005));
        var header = Read(stream, 8);
        Assert.Equal(0x0005, BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(2)));
        int count = (int)BinaryPrimitives.ReadUInt32BigEndian(Read(stream, 4));
        var result = new List<(string, ushort, ushort, string)>();
        for (int i = 0; i < count; i++)
        {
            var device = Read(stream, 312);
            Read(stream, 4);   // the one interface
            result.Add((Text(device, 256, 32), BinaryPrimitives.ReadUInt16BigEndian(device.AsSpan(300)),
                BinaryPrimitives.ReadUInt16BigEndian(device.AsSpan(302)), Text(device, 0, 256)));
        }

        return result;
    }

    private static string Text(byte[] data, int offset, int length) => Encoding.ASCII.GetString(data, offset, length).TrimEnd('\0');

    /// <summary>OP_REQ_IMPORT; null when the server refuses (status not 0).</summary>
    public static UsbIpTestClient? Import(int port, string busId)
    {
        var client = Connect(port);
        var stream = client.GetStream();
        var request = new byte[40];
        Op(0x8003).CopyTo(request, 0);
        Encoding.ASCII.GetBytes(busId).CopyTo(request, 8);
        stream.Write(request);
        stream.ReadTimeout = 5000;
        var header = Read(stream, 8);
        uint status = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(4));
        if (status != 0)
        {
            client.Close();
            return null;
        }

        Read(stream, 312);
        return new UsbIpTestClient(client);
    }

    private byte[] Submit(int direction, int endpoint, byte[] setup, int length, byte[]? data, out uint seq)
    {
        var message = new byte[48 + (data?.Length ?? 0)];
        BinaryPrimitives.WriteInt32BigEndian(message, 1);
        seq = ++_seq;
        BinaryPrimitives.WriteUInt32BigEndian(message.AsSpan(4), seq);
        BinaryPrimitives.WriteInt32BigEndian(message.AsSpan(12), direction);
        BinaryPrimitives.WriteInt32BigEndian(message.AsSpan(16), endpoint);
        BinaryPrimitives.WriteInt32BigEndian(message.AsSpan(24), length);
        setup.CopyTo(message, 40);
        data?.CopyTo(message, 48);
        return message;
    }

    private (int Status, byte[] Data) Reply(uint expectSeq, int expectCommand, int dataLength)
    {
        var header = Read(_stream, 48);
        Assert.Equal(expectCommand, BinaryPrimitives.ReadInt32BigEndian(header));
        Assert.Equal(expectSeq, BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(4)));
        int status = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(20));
        int actual = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(24));
        var data = status == 0 && dataLength > 0 ? Read(_stream, actual) : [];
        return (status, data);
    }

    /// <summary>A control transfer on endpoint 0. Returns the USB status (0 ok, -32 stall) and the data of an IN request.</summary>
    public (int Status, byte[] Data) Control(byte requestType, byte request, ushort value, ushort index, ushort length, byte[]? outData = null)
    {
        var setup = new byte[] { requestType, request, (byte)(value & 0xFF), (byte)(value >> 8), (byte)(index & 0xFF), (byte)(index >> 8),
            (byte)(length & 0xFF), (byte)(length >> 8) };
        bool deviceToHost = (requestType & 0x80) != 0;
        _stream.Write(Submit(deviceToHost ? 1 : 0, 0, setup, length, deviceToHost ? null : outData, out uint seq));
        return Reply(seq, 3, deviceToHost ? length : 0);
    }

    public byte[] Descriptor(byte type, byte index, ushort length) =>
        Control(0x80, 6, (ushort)((type << 8) | index), 0, length).Data;

    /// <summary>An output report over the interrupt OUT endpoint.</summary>
    public int InterruptOut(byte[] data)
    {
        _stream.Write(Submit(0, 1, new byte[8], data.Length, data, out uint seq));
        return Reply(seq, 3, 0).Status;
    }

    /// <summary>An interrupt IN request, which the device leaves pending. Returns its sequence number.</summary>
    public uint InterruptIn()
    {
        _stream.Write(Submit(1, 1, new byte[8], 8, null, out uint seq));
        return seq;
    }

    public int Unlink(uint target)
    {
        var message = new byte[48];
        BinaryPrimitives.WriteInt32BigEndian(message, 2);
        uint seq = ++_seq;
        BinaryPrimitives.WriteUInt32BigEndian(message.AsSpan(4), seq);
        BinaryPrimitives.WriteUInt32BigEndian(message.AsSpan(20), target);
        _stream.Write(message);
        return Reply(seq, 4, 0).Status;
    }

    public void Dispose() => _client.Close();
}

/// <summary>Stands in for usbip.exe: nothing is installed, nothing is attached unless a test does it.</summary>
internal sealed class FakeUsbIpTool : IUsbIpTool
{
    public bool Installed { get; set; }

    public List<UsbIpPort> PortList { get; } = [];

    public List<string> Calls { get; } = [];

    public Func<int, string, string?>? OnAttach { get; set; }

    public IReadOnlyList<UsbIpPort> Ports()
    {
        lock (Calls)
        {
            return [.. PortList];
        }
    }

    public string? Attach(int serverPort, string busId)
    {
        lock (Calls)
        {
            Calls.Add($"attach {serverPort} {busId}");
        }

        return OnAttach?.Invoke(serverPort, busId);
    }

    public string? Detach(int port)
    {
        lock (Calls)
        {
            Calls.Add($"detach {port}");
            PortList.RemoveAll(p => p.Port == port);
        }

        return null;
    }
}
