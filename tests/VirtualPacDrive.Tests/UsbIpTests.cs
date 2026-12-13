using VirtualPacDrive.Core.UsbIp;
using VirtualPacDrive.Tests.Support;

namespace VirtualPacDrive.Tests;

/// <summary>
/// The USB/IP server and the virtual PacDrive behind it, driven by a small USB/IP client written for the tests: what the driver of
/// usbip-win2 asks, and the report MSME writes.
/// </summary>
public class UsbIpServerTests : IDisposable
{
    private readonly VirtualPacDriveDevice _first = new(0, "3");
    private readonly VirtualPacDriveDevice _second = new(1, "4");
    private readonly UsbIpServer _server;

    public UsbIpServerTests()
    {
        _server = new UsbIpServer([_first, _second], port: 0);
        Assert.True(_server.Start(), _server.Problem);
    }

    public void Dispose() => _server.Dispose();

    [Fact]
    public void The_device_list_shows_two_ultimarc_pacdrives()
    {
        var list = UsbIpTestClient.Devlist(_server.Port);

        Assert.Equal(2, list.Count);
        Assert.All(list, d => Assert.Equal((0xD209, 0x1500), ((int)d.Vendor, (int)d.Product)));
        Assert.Equal(["1-1", "1-2"], list.Select(d => d.BusId));
    }

    [Fact]
    public void Importing_a_device_gives_the_descriptors_windows_needs()
    {
        using var usb = UsbIpTestClient.Import(_server.Port, "1-1")!;
        Assert.NotNull(usb);

        var device = usb.Descriptor(1, 0, 18);
        Assert.Equal(18, device.Length);
        Assert.Equal(0xD209, device[8] | (device[9] << 8));    // vendor id
        Assert.Equal(0x1500, device[10] | (device[11] << 8));  // product id (a PacDrive)

        var config = usb.Descriptor(2, 0, 255);
        Assert.Equal(41, config.Length);
        Assert.Equal(3, config[14]);                            // the interface is a HID interface

        var report = usb.Control(0x81, 6, 0x2200, 0, 255).Data;
        Assert.Equal(config[25] | (config[26] << 8), report.Length);   // the length the HID descriptor announces

        string Text(byte index)
        {
            var s = usb.Descriptor(3, index, 255);
            return System.Text.Encoding.Unicode.GetString(s, 2, s.Length - 2);
        }

        Assert.Equal("Ultimarc", Text(1));
        Assert.Equal("PacDrive", Text(2));
        Assert.Equal("3", Text(3));     // the serial number MSME's wiring calls the board by
    }

    [Fact]
    public void The_second_device_has_its_own_serial_number()
    {
        using var usb = UsbIpTestClient.Import(_server.Port, "1-2")!;
        var s = usb.Descriptor(3, 3, 255);
        Assert.Equal("4", System.Text.Encoding.Unicode.GetString(s, 2, s.Length - 2));
    }

    [Fact]
    public void Windows_setting_up_the_device_is_accepted_and_unknown_requests_stall()
    {
        using var usb = UsbIpTestClient.Import(_server.Port, "1-1")!;

        Assert.Equal(0, usb.Control(0x00, 9, 1, 0, 0).Status);            // SET_CONFIGURATION 1
        Assert.True(_first.Configured);
        Assert.Equal(0, usb.Control(0x21, 0x0A, 0, 0, 0).Status);         // HID SET_IDLE
        Assert.Equal(0, usb.Control(0x21, 0x0B, 0, 0, 0).Status);         // HID SET_PROTOCOL
        Assert.Equal([0, 0], usb.Control(0x80, 0, 0, 0, 2).Data);         // GET_STATUS
        Assert.Equal(-32, usb.Control(0xC0, 0xEE, 0, 0, 16).Status);      // a vendor request it does not know: STALL
        Assert.Equal(-32, usb.Control(0x80, 6, 0x0600, 0, 10).Status);    // no device qualifier (a full-speed device)
    }

    [Fact]
    public void An_output_report_over_the_interrupt_endpoint_sets_the_lamps_like_msme_writes_it()
    {
        using var usb = UsbIpTestClient.Import(_server.Port, "1-1")!;
        var seen = new List<ushort>();
        _first.LedsChanged += (_, leds) => seen.Add(leds);

        // MSME: [report id 0, 0x00, 0xDD, outputs 9-16, outputs 1-8]; the driver sends it without the id byte.
        Assert.Equal(0, usb.InterruptOut([0x00, 0xDD, 0x02, 0x81]));

        Assert.Equal(0x0281, _first.Leds);
        Assert.Equal([0x0281], seen);
        Assert.Equal(0, _second.Leds);
        Assert.Equal(1, _first.Reports);

        Assert.Equal(0, usb.InterruptOut([0x00, 0xDD, 0x00, 0x00]));
        Assert.Equal(0, _first.Leds);
    }

    [Fact]
    public void An_output_report_over_the_control_endpoint_works_too_with_or_without_report_id()
    {
        using var usb = UsbIpTestClient.Import(_server.Port, "1-1")!;

        Assert.Equal(0, usb.Control(0x21, 0x09, 0x0200, 0, 5, [0, 0x00, 0xDD, 0x00, 0x05]).Status);
        Assert.Equal(0x0005, _first.Leds);
        Assert.Equal(0, usb.Control(0x21, 0x09, 0x0200, 0, 4, [0x00, 0xDD, 0x80, 0x01]).Status);
        Assert.Equal(0x8001, _first.Leds);
        Assert.Equal([0x00, 0xDD, 0x80, 0x01], usb.Control(0xA1, 0x01, 0x0100, 0, 4).Data);   // GET_REPORT gives it back
    }

    [Fact]
    public void A_pending_interrupt_read_is_cancelled_when_the_driver_unlinks_it()
    {
        using var usb = UsbIpTestClient.Import(_server.Port, "1-1")!;
        uint read = usb.InterruptIn();

        Assert.Equal(-104, usb.Unlink(read));        // -ECONNRESET: it was still pending
        Assert.Equal(0, usb.Unlink(999));            // nothing like that pending: fine
    }

    [Fact]
    public void A_device_can_be_attached_once_and_attaching_is_reported()
    {
        var events = new List<(string Serial, bool Attached)>();
        _server.AttachedChanged += (d, on) => events.Add((d.Serial, on));

        var first = UsbIpTestClient.Import(_server.Port, "1-1");
        Assert.NotNull(first);
        Assert.True(Wait.Until(() => _server.IsAttached(_first)));

        Assert.Null(UsbIpTestClient.Import(_server.Port, "1-1"));    // already in use
        Assert.Null(UsbIpTestClient.Import(_server.Port, "9-9"));    // no such device
        Assert.False(_server.IsAttached(_second));

        first!.Dispose();                                             // unplugged
        Assert.True(Wait.Until(() => !_server.IsAttached(_first)));
        Assert.Equal([("3", true), ("3", false)], events);
        Assert.NotNull(UsbIpTestClient.Import(_server.Port, "1-1")); // and can be plugged in again
    }

    [Fact]
    public void A_replugged_device_starts_dark()
    {
        using (var usb = UsbIpTestClient.Import(_server.Port, "1-1")!)
        {
            usb.InterruptOut([0x00, 0xDD, 0xFF, 0xFF]);
            Assert.Equal(0xFFFF, _first.Leds);
        }

        Assert.True(Wait.Until(() => !_server.IsAttached(_first)));
        using var again = UsbIpTestClient.Import(_server.Port, "1-1")!;
        Assert.Equal(0, _first.Leds);
    }

    [Fact]
    public void Only_the_loopback_address_is_listened_on()
    {
        var listeners = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
            .Where(l => l.Port == _server.Port).ToList();
        Assert.NotEmpty(listeners);
        Assert.All(listeners, l => Assert.True(System.Net.IPAddress.IsLoopback(l.Address), $"listening on {l.Address}"));
    }
}

public class UsbPacDrivesTests
{
    [Fact]
    public void Serial_numbers_come_from_the_setting_and_count_on()
    {
        Assert.Equal(["3", "4"], UsbPacDrives.ParseSerials("3,4", 2));
        Assert.Equal(["3", "4", "5"], UsbPacDrives.ParseSerials("", 3));
        Assert.Equal(["7", "8"], UsbPacDrives.ParseSerials("7", 2));
        Assert.Equal(["1", "2"], UsbPacDrives.ParseSerials(" 1 ; 2 ", 2));
        Assert.Equal(["A", "B"], UsbPacDrives.ParseSerials("A,B", 2));
        Assert.Equal(["cab", "4"], UsbPacDrives.ParseSerials("cab", 2));
    }

    [Fact]
    public void Output_lines_of_usbip_exe_port_are_understood()
    {
        const string text = """
            Imported USB devices
            ====================
            Port 01: device in use at Full Speed(12Mbps)
                     Ultimarc : unknown product (d209:1500)
                       -> usbip://127.0.0.1:3240/1-1
                       -> remote bus/dev: 001/001
                       -> serial:

            Port 02: device in use at Full Speed(12Mbps)
                     Some Other : thing (1234:5678)
                       -> usbip://192.168.1.5:3240/2-3
            """;

        var ports = UsbIpTool.ParsePorts(text);
        Assert.Equal([new UsbIpPort(1, "usbip://127.0.0.1:3240/1-1"), new UsbIpPort(2, "usbip://192.168.1.5:3240/2-3")], ports);
        Assert.Empty(UsbIpTool.ParsePorts("Imported USB devices\n====================\n"));
    }

    [Fact]
    public void The_devices_are_attached_through_the_tool_and_attached_again_after_they_vanish()
    {
        var tool = new FakeUsbIpTool { Installed = true };
        UsbPacDrives? usb = null;
        var clients = new List<UsbIpTestClient>();
        tool.OnAttach = (port, busId) =>
        {
            clients.Add(UsbIpTestClient.Import(port, busId)!);   // what the driver does
            return null;
        };

        usb = new UsbPacDrives(tool, retryMs: 50, honourOffSwitch: false);
        try
        {
            usb.Apply(true, 2, "3,4", 0);
            Assert.True(usb.Listening, usb.Problem);
            Wait.For("both attached", () => usb.IsAttached(0) && usb.IsAttached(1));

            clients[0].InterruptOut([0x00, 0xDD, 0x00, 0x09]);
            Assert.Equal(9, usb.LedsOf(0));
            Assert.Equal(0, usb.LedsOf(1));
            Assert.Equal(1, usb.Reports);

            clients[0].Dispose();                                    // MSME-side: the board is unplugged
            Wait.For("attached again", () => clients.Count == 3 && usb.IsAttached(0));
            Assert.Equal(3, tool.Calls.Count(c => c.StartsWith("attach")));
        }
        finally
        {
            usb.Dispose();
            clients.ForEach(c => c.Dispose());
        }
    }

    [Fact]
    public void Without_the_driver_the_server_still_runs_and_nothing_is_attached()
    {
        var tool = new FakeUsbIpTool { Installed = false };
        using var usb = new UsbPacDrives(tool, retryMs: 30, honourOffSwitch: false);
        usb.Apply(true, 2, "3,4", 0);

        Assert.True(usb.Listening);
        Assert.False(usb.DriverInstalled);
        Wait.Never("an attach without a driver", () => tool.Calls.Count > 0);
        Assert.False(usb.IsAttached(0));
    }

    [Fact]
    public void A_leftover_import_of_ours_is_detached_before_attaching_again()
    {
        var tool = new FakeUsbIpTool { Installed = true };
        using var usb = new UsbPacDrives(tool, retryMs: 0, honourOffSwitch: false);   // attaches only when asked
        usb.Apply(true, 1, "3", 0);
        tool.PortList.Add(new UsbIpPort(4, $"usbip://127.0.0.1:{usb.Port}/1-1"));
        tool.PortList.Add(new UsbIpPort(5, "usbip://127.0.0.1:1/1-1"));      // someone else's: left alone

        usb.AttachNow();

        Assert.Contains("detach 4", tool.Calls);
        Assert.DoesNotContain("detach 5", tool.Calls);
        Assert.Contains($"attach {usb.Port} 1-1", tool.Calls);
    }

    [Fact]
    public void Switching_it_off_stops_the_server_and_unplugs_the_devices()
    {
        var tool = new FakeUsbIpTool { Installed = true };
        using var usb = new UsbPacDrives(tool, retryMs: 5000, honourOffSwitch: false);
        usb.Apply(true, 1, "3", 0);
        int port = usb.Port;
        tool.PortList.Add(new UsbIpPort(2, $"usbip://127.0.0.1:{port}/1-1"));

        usb.Apply(false, 1, "3", 0);

        Assert.False(usb.Listening);
        Assert.Empty(usb.Devices);
        Assert.Contains("detach 2", tool.Calls);
        Assert.Throws<System.Net.Sockets.SocketException>(() => UsbIpTestClient.Connect(port).Dispose());
    }

    [Fact]
    public void The_off_switch_in_the_environment_keeps_everything_off()
    {
        // (the test runs set it, so that no test plugs anything into the PC)
        Assert.Equal("off", Environment.GetEnvironmentVariable(UsbPacDrives.OffSwitch));
        var tool = new FakeUsbIpTool { Installed = true };
        using var usb = new UsbPacDrives(tool, retryMs: 20);
        usb.Apply(true, 2, "3,4", 0);

        Assert.False(usb.Listening);
        Wait.Never("an attach", () => tool.Calls.Count > 0);
    }
}

public class UsbLampsInTheEngineTests
{
    [Fact]
    public void A_lamp_msme_writes_to_the_virtual_pacdrive_lights_that_key_on_the_deck()
    {
        using var h = new EngineHarness(withUsb: true);
        var usb = h.Usb!;
        Assert.True(usb.Listening, usb.Problem);
        int start = h.SlotOf("START");           // channel 0
        int inzet = h.SlotOf("INZET");           // channel 11
        h.WaitLit(start, false);

        using var board = UsbIpTestClient.Import(usb.Port, "1-1")!;
        board.InterruptOut([0x00, 0xDD, 0x00, 0x01]);     // output 1 (channel 0)
        h.WaitLit(start);
        h.WaitLit(inzet, false);
        Assert.True(h.Engine.BusLamp(0));

        board.InterruptOut([0x00, 0xDD, 0x08, 0x01]);     // output 12 (channel 11) as well
        h.WaitLit(inzet);

        board.InterruptOut([0x00, 0xDD, 0x00, 0x00]);
        h.WaitLit(start, false);
        h.WaitLit(inzet, false);
    }

    [Fact]
    public void The_second_virtual_pacdrive_carries_channels_16_to_31()
    {
        using var h = new EngineHarness(withUsb: true);
        using var second = UsbIpTestClient.Import(h.Usb!.Port, "1-2")!;

        second.InterruptOut([0x00, 0xDD, 0x00, 0x01]);
        Wait.For("channel 16 lit", () => h.Engine.BusLamp(16));
        Assert.False(h.Engine.BusLamp(0));
    }

    [Fact]
    public void Lamps_are_ignored_while_the_virtual_usb_pacdrives_are_switched_off()
    {
        using var h = new EngineHarness();     // no USB
        Assert.Null(h.Usb);
        Assert.False(h.Engine.BusLamp(0));
    }
}

/// <summary>
/// The real thing, the way MSME does it: the usbip-win2 driver attaches the virtual PacDrives, Windows makes HID devices of them, and
/// HidSharp (what MSME uses) finds them by vendor id and writes MSME's 5-byte report. Plugs devices into this PC for a moment, so it
/// is opt-in: VPD_TEST_USBIP=1, with the driver installed.
/// </summary>
public class RealUsbPacDriveTests
{
    private const string OptIn = "VPD_TEST_USBIP";

    [SkippableFact]
    public void Msme_finds_the_virtual_pacdrives_with_hidsharp_and_its_report_lights_the_lamps()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable(OptIn) == "1", $"set {OptIn}=1 to plug virtual PacDrives into this PC");
        Skip.IfNot(new UsbIpTool().Installed, "the usbip-win2 driver is not installed");
        Skip.If(UsbIpTool.FindExe() is null, "usbip.exe not found");

        using var usb = new UsbPacDrives(honourOffSwitch: false, retryMs: 500);
        usb.Apply(true, 2, "91,92", 3299);          // serials and port that cannot be a real setup's
        Assert.True(usb.Listening, usb.Problem);
        Wait.For("both virtual PacDrives attached by the driver", () => usb.IsAttached(0) && usb.IsAttached(1), 30000);

        // Like MSME's PacDriveService.Scan: every HID device of vendor 0xD209, opened, product name and serial read.
        HidSharp.HidDevice? board = null;
        Wait.For("Windows shows the board as a HID device", () =>
        {
            board = HidSharp.DeviceList.Local.GetHidDevices(vendorID: VirtualPacDriveDevice.VendorId).FirstOrDefault(d =>
            {
                try
                {
                    return d.GetSerialNumber() == "91";
                }
                catch (Exception)
                {
                    return false;
                }
            });
            return board is not null;
        }, 20000);

        Assert.Equal(0x1500, board!.ProductID);
        Assert.Equal("PacDrive", board.GetProductName());
        Assert.Equal("Ultimarc", board.GetManufacturer());
        Assert.Equal(5, board.GetMaxOutputReportLength());           // what MSME pads its report to

        Assert.True(board.TryOpen(out var stream), "the board could not be opened");
        using (stream)
        {
            // MSME's PacDriveProtocol.BuildStateReport(PacDrive, state): [0, 0x00, 0xDD, high byte, low byte]
            stream.Write([0x00, 0x00, 0xDD, 0x04, 0x81]);
            Wait.For("the lamps arrive in this program", () => usb.LedsOf(0) == 0x0481);
            Assert.Equal(0, usb.LedsOf(1));
            stream.Write([0x00, 0x00, 0xDD, 0x00, 0x00]);
            Wait.For("lamps out", () => usb.LedsOf(0) == 0);
        }

        // The second board is the second device.
        var other = HidSharp.DeviceList.Local.GetHidDevices(vendorID: VirtualPacDriveDevice.VendorId).First(d => d.GetSerialNumber() == "92");
        Assert.True(other.TryOpen(out var stream2));
        using (stream2)
        {
            stream2.Write([0x00, 0x00, 0xDD, 0x00, 0x10]);
            Wait.For("lamps of the second board", () => usb.LedsOf(1) == 0x0010);
        }

        usb.Dispose();
        Wait.For("the boards disappear again", () => !HidSharp.DeviceList.Local.GetHidDevices(vendorID: VirtualPacDriveDevice.VendorId)
            .Any(d =>
            {
                try
                {
                    return d.GetSerialNumber() is "91" or "92";
                }
                catch (Exception)
                {
                    return false;
                }
            }), 20000);
    }
}
