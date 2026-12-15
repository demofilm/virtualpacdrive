using VirtualPacDrive.Core.Config;
using VirtualPacDrive.Core.Deck;
using VirtualPacDrive.Core.Engine;
using VirtualPacDrive.Core.Link;
using VirtualPacDrive.Core.Mfme;
using VirtualPacDrive.Core.Model;
using VirtualPacDrive.Core.UsbIp;

namespace VirtualPacDrive.Tests.Support;

/// <summary>
/// A complete engine on a simulated deck: temporary profile folder, a stand-in MSME on a free port (optional), its own shared memory
/// (so a real MFME on the machine is never touched), a recording keyboard and a window in front that the test controls.
/// </summary>
internal sealed class EngineHarness : IDisposable
{
    public const string MsmeProfile = "Dutch cabinet (MSME)";
    public const string KeyboardProfile = "Dutch cabinet (MFME keyboard)";
    public const string WiringProfile = "Wiring test (32 channels)";

    public EngineHarness(bool withServer = false, Action<AppConfig>? configure = null, SimulatedDeck? deck = null, bool start = true, int pollMs = 30,
        int serverPort = 0, string? serverVersion = null, bool withUsb = false, Action<FakeMsmeLink>? configureServer = null)
    {
        Store = new ProfileStore(Temp.Combine("profiles"));
        var msme = Templates.Dutch(InputTarget.MsmeLink, MsmeProfile);
        foreach (var key in msme.Keys.OfType<KeyDef>().Where(k => k.Channel >= 0))
        {
            key.LinkButton = key.Channel;            // the fake MSME numbers its buttons and lamps like the channels
            key.LinkLamp = key.Channel;
        }

        Store.Save(msme);
        Store.Save(Templates.Dutch(InputTarget.Keyboard, KeyboardProfile));
        Store.Save(Templates.WiringTest());

        Server = withServer ? new FakeMsmeLink(serverPort) : null;
        if (Server is not null && serverVersion is not null)
        {
            Server.Version = serverVersion;
        }

        if (Server is not null)
        {
            configureServer?.Invoke(Server);
        }

        Link.SearchIntervalMs = 150;

        Config = new AppConfig
        {
            LinkEnabled = withServer,
            LinkPort = Server?.Port ?? 0,
            LinkAutoProfile = false,
            MsmeFolder = Temp.Combine("msme"),
            MfmeEnabled = true,
            UsbEnabled = withUsb,
            UsbPort = 0,                 // any free port: tests never fight over 3240
            ActiveProfile = MsmeProfile,
            AutoSwitchProfiles = false,
            Brightness = 80,
        };
        configure?.Invoke(Config);

        string unique = Guid.NewGuid().ToString("N")[..8];
        Shared = new SharedState($@"Local\VPD.Engine.{unique}", $@"Local\VPD.Engine.Ev.{unique}");
        Shared.Open();
        Deck = deck ?? new SimulatedDeck();
        if (withUsb)
        {
            UsbTool = new FakeUsbIpTool();
            Usb = new UsbPacDrives(UsbTool, honourOffSwitch: false);
        }

        Identity = new LinkIdentity(Temp.Combine("msme-link.json"));
        Engine = new PanelEngine(Config, Store, Deck, Link, Shared, Keys, Foreground.Source, pollMs, Usb, Identity);
        if (start)
        {
            Engine.Start();
            Engine.Flush();
        }
    }

    public TempDir Temp { get; } = new();

    public AppConfig Config { get; }

    public ProfileStore Store { get; }

    public SimulatedDeck Deck { get; }

    public MsmeLinkClient Link { get; } = new();

    public LinkIdentity Identity { get; private set; }

    public SharedState Shared { get; }

    public UsbPacDrives? Usb { get; }

    public FakeUsbIpTool? UsbTool { get; }

    public FakeMsmeLink? Server { get; }

    public FakeKeySender Keys { get; } = new();

    public FakeForeground Foreground { get; } = new();

    public PanelEngine Engine { get; }

    /// <summary>Slot of a button by its name in the Dutch template.</summary>
    public int SlotOf(string label)
    {
        var keys = Engine.ActiveProfile.Keys;
        for (int i = 0; i < keys.Count; i++)
        {
            if (keys[i] is { } key && key.Label.Replace("\n", " ").Replace("- ", "") == label)
            {
                return i;
            }
        }

        throw new InvalidOperationException($"No key '{label}' in profile {Engine.ActiveProfile.Name}");
    }

    public void WaitForLink() => Wait.For("link connected", () => Engine.Link.IsConnected);

    public void WaitLit(int slot, bool lit = true) =>
        Wait.For($"slot {slot} {(lit ? "lit" : "dark")}", () => Engine.IsLit(slot) == lit);

    /// <summary>Sum of R+G+B in the middle top of a key's picture on the deck: a cheap measure of "bright".</summary>
    public int Brightness(int slot)
    {
        var image = Deck.ImageOf(slot)!;
        int i = (12 * image.Width + image.Width * 30 / 96) * 4;
        return image.Bgra[i] + image.Bgra[i + 1] + image.Bgra[i + 2];
    }

    public void Dispose()
    {
        Engine.Dispose();
        Server?.Dispose();
        Temp.Dispose();
    }
}
