using System.Text;

namespace VirtualPacDrive.Core.UsbIp;

/// <summary>
/// A USB HID device that looks like an Ultimarc PacDrive (vendor 0xD209, product 0x1500, 16 outputs). The USB/IP server hands it to
/// Windows, which treats it as a real HID device: MSME finds it with hid.dll like any real board and writes its 5-byte output reports
/// (report id, 0x00, 0xDD, outputs 9-16, outputs 1-8) to it. This class is only the device's side of USB: its descriptors, the few
/// control requests Windows' HID driver makes, and the lamp state the reports carry.
/// </summary>
public sealed class VirtualPacDriveDevice
{
    public const ushort VendorId = 0xD209;
    public const ushort ProductId = 0x1500;

    // HID report descriptor: one vendor-defined application collection with a 4-byte output report (what MSME and the PacDrive SDK
    // write; with the report id byte in front that is the 5 bytes they send) and a 4-byte input report (never sent).
    private static readonly byte[] ReportDescriptor =
    [
        0x06, 0x00, 0xFF,       // Usage Page (vendor defined 0xFF00)
        0x09, 0x01,             // Usage (1)
        0xA1, 0x01,             // Collection (Application)
        0x09, 0x02,             //   Usage (2)
        0x15, 0x00,             //   Logical Minimum (0)
        0x26, 0xFF, 0x00,       //   Logical Maximum (255)
        0x75, 0x08,             //   Report Size (8)
        0x95, 0x04,             //   Report Count (4)
        0x91, 0x02,             //   Output (Data, Variable, Absolute)
        0x09, 0x03,             //   Usage (3)
        0x95, 0x04,             //   Report Count (4)
        0x81, 0x02,             //   Input (Data, Variable, Absolute)
        0xC0,                   // End Collection
    ];

    private readonly byte[] _deviceDescriptor;
    private readonly byte[] _configDescriptor;
    private readonly byte[][] _strings;
    private readonly object _gate = new();
    private ushort _leds;
    private byte _configuration;

    /// <param name="index">0-based; the first virtual PacDrive is device 0 (channels 0-15), the second device 1 (channels 16-31).</param>
    /// <param name="serial">The serial number MSME uses to tell boards apart: its wiring names a board "PacDrive:&lt;serial&gt;".</param>
    public VirtualPacDriveDevice(int index, string serial)
    {
        Index = index;
        Serial = serial;
        BusId = $"1-{index + 1}";
        Path = $"/sys/devices/virtual-pacdrive/usb1/{BusId}";

        _deviceDescriptor =
        [
            18, 1,                  // bLength, bDescriptorType (device)
            0x00, 0x02,             // bcdUSB 2.00
            0, 0, 0,                // class, subclass, protocol: defined by the interface
            8,                      // bMaxPacketSize0
            (byte)(VendorId & 0xFF), (byte)(VendorId >> 8),
            (byte)(ProductId & 0xFF), (byte)(ProductId >> 8),
            0x01, 0x00,             // bcdDevice
            1, 2, 3,                // manufacturer, product, serial string indexes
            1,                      // bNumConfigurations
        ];

        int reportLength = ReportDescriptor.Length;
        _configDescriptor =
        [
            9, 2, 41, 0, 1, 1, 0, 0x80, 50,                                   // configuration: 41 bytes, 1 interface, bus powered, 100 mA
            9, 4, 0, 0, 2, 3, 0, 0, 0,                                        // interface 0: 2 endpoints, class HID
            9, 0x21, 0x11, 0x01, 0, 1, 0x22, (byte)(reportLength & 0xFF), (byte)(reportLength >> 8),   // HID 1.11, one report descriptor
            7, 5, 0x81, 3, 8, 0, 10,                                          // endpoint 1 IN, interrupt, 8 bytes, 10 ms
            7, 5, 0x01, 3, 8, 0, 10,                                          // endpoint 1 OUT, interrupt, 8 bytes, 10 ms
        ];

        _strings =
        [
            [4, 3, 0x09, 0x04],                                               // language: English (US)
            StringDescriptor("Ultimarc"),
            StringDescriptor("PacDrive"),
            StringDescriptor(serial),
        ];
    }

    public int Index { get; }

    public string Serial { get; }

    /// <summary>The bus id a USB/IP client asks for ("1-1", "1-2", ...).</summary>
    public string BusId { get; }

    public string Path { get; }

    /// <summary>Output n (0-15) is lit when bit n is set.</summary>
    public ushort Leds
    {
        get
        {
            lock (_gate)
            {
                return _leds;
            }
        }
    }

    /// <summary>Windows has configured the device (the driver is talking to it).</summary>
    public bool Configured => _configuration != 0;

    /// <summary>Reports received since the device was created.</summary>
    public long Reports { get; private set; }

    /// <summary>The lamp state changed. Raised on the connection's thread.</summary>
    public event Action<VirtualPacDriveDevice, ushort>? LedsChanged;

    internal byte[] DeviceDescriptor => _deviceDescriptor;

    internal byte[] ConfigDescriptor => _configDescriptor;

    private static byte[] StringDescriptor(string text)
    {
        byte[] chars = Encoding.Unicode.GetBytes(text);
        var result = new byte[2 + chars.Length];
        result[0] = (byte)result.Length;
        result[1] = 3;
        chars.CopyTo(result, 2);
        return result;
    }

    /// <summary>The device is plugged in (again): it starts unconfigured and dark.</summary>
    internal void Reset()
    {
        _configuration = 0;
        Apply(0, count: false);
    }

    /// <summary>
    /// Answers a control request on endpoint 0. Returns the data to send back (empty for requests without one), or null to stall,
    /// which is how a USB device says "I do not know this request".
    /// </summary>
    internal byte[]? Control(byte requestType, byte request, ushort value, ushort index, byte[] data)
    {
        switch (requestType, request)
        {
            case (0x80, 6): // GET_DESCRIPTOR
                return (value >> 8) switch
                {
                    1 => _deviceDescriptor,
                    2 => _configDescriptor,
                    3 when (value & 0xFF) < _strings.Length => _strings[value & 0xFF],
                    _ => null,
                };
            case (0x80, 0): // GET_STATUS (device)
            case (0x81, 0): // GET_STATUS (interface)
            case (0x82, 0): // GET_STATUS (endpoint)
                return [0, 0];
            case (0x80, 8): // GET_CONFIGURATION
                return [_configuration];
            case (0x00, 9): // SET_CONFIGURATION
                _configuration = (byte)(value & 0xFF);
                return [];
            case (0x00, 1 or 3): // CLEAR_FEATURE / SET_FEATURE (device)
            case (0x02, 1 or 3): // (endpoint, e.g. clearing a halt)
            case (0x01, 11): // SET_INTERFACE
                return [];
            case (0x81, 6): // GET_DESCRIPTOR (interface): the HID descriptors
                return (value >> 8) switch
                {
                    0x22 => ReportDescriptor,
                    0x21 => _configDescriptor[18..27],
                    _ => null,
                };
            case (0x21, 0x0A): // HID SET_IDLE
            case (0x21, 0x0B): // HID SET_PROTOCOL
                return [];
            case (0x21, 0x09): // HID SET_REPORT: an output report sent over the control pipe
                OutputReport(data);
                return [];
            case (0xA1, 0x01): // HID GET_REPORT: the last state, in the layout of the output report
                {
                    ushort leds = Leds;
                    return [0x00, 0xDD, (byte)(leds >> 8), (byte)(leds & 0xFF)];
                }
            case (0xA1, 0x02): // HID GET_IDLE
                return [0];
            case (0xA1, 0x03): // HID GET_PROTOCOL (report protocol)
                return [1];
            default:
                return null;
        }
    }

    /// <summary>An output report: [report id,] 0x00, 0xDD, outputs 9-16, outputs 1-8.</summary>
    internal void OutputReport(byte[] data)
    {
        // With or without the leading report id byte (id 0 is not sent by every host), the last two bytes are the 16 outputs.
        if (data.Length < 4)
        {
            return;
        }

        Apply((ushort)((data[^2] << 8) | data[^1]), count: true);
    }

    private void Apply(ushort leds, bool count)
    {
        bool changed;
        lock (_gate)
        {
            if (count)
            {
                Reports++;
            }

            changed = _leds != leds;
            _leds = leds;
        }

        if (changed)
        {
            LedsChanged?.Invoke(this, leds);
        }
    }
}
