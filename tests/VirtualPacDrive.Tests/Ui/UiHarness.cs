using Microsoft.Win32;
using VirtualPacDrive.Core.Deck;
using VirtualPacDrive.Tests.Support;
using VirtualPacDrive.UI;
using VirtualPacDrive.UI.Localization;
using VirtualPacDrive.UI.Services;
using VirtualPacDrive.UI.ViewModels;

namespace VirtualPacDrive.Tests.Ui;

/// <summary>
/// The whole program minus Windows: an engine on a simulated deck (<see cref="EngineHarness"/>), the program's own host around
/// it, a stand-in for the operating system, and temporary places for everything it would write.
/// Create and use it inside <see cref="Ui.Run(Action)"/>.
/// </summary>
internal sealed class UiHarness : IDisposable
{
    private readonly string _autostartKey = @"Software\VirtualPacDriveTests\" + Guid.NewGuid().ToString("N")[..8];

    public UiHarness(bool withServer = false, Action<VirtualPacDrive.Core.Config.AppConfig>? configure = null, string language = "en",
        int serverPort = 0, string? serverVersion = null, VirtualPacDrive.Core.Deck.SimulatedDeck? deck = null, bool withUsb = false,
        Action<VirtualPacDrive.Tests.Support.FakeMsmeLink>? configureServer = null)
    {
        Loc.Instance.Apply(language);
        Engine = new EngineHarness(withServer, configure, deck, serverPort: serverPort, serverVersion: serverVersion, withUsb: withUsb, configureServer: configureServer);
        Platform = new FakePlatform();
        Host = new AppHost(Engine.Config, Engine.Store, Engine.Engine, Platform, Engine.Temp.Combine("config.json"))
        {
            ExePath = @"C:\Program Files\VirtualPacDrive\VirtualPacDrive.exe",
            AutostartKeyPath = _autostartKey,
            DeckLister = () => [new DeckInfo(@"\\?\hid#test-deck-1", "Stream Deck XL", 32), new DeckInfo(@"\\?\hid#test-deck-2", "Stream Deck Mini", 6)],
            DeckFactory = _ => new SimulatedDeck(),
            ElgatoRunning = () => false,
        };
    }

    public EngineHarness Engine { get; }

    public FakePlatform Platform { get; }

    public AppHost Host { get; }

    public VirtualPacDrive.Core.Engine.PanelEngine Panel => Engine.Engine;

    public VirtualPacDrive.Core.Config.AppConfig Config => Engine.Config;

    public string AutostartKey => _autostartKey;

    private MainViewModel? _main;

    /// <summary>The window's view model (made on first use, ticked once so everything is filled in).</summary>
    public MainViewModel Main => _main ??= new MainViewModel(Host);

    public DeckViewModel Deck => Main.Deck;

    public KeyEditorViewModel Editor => Main.Deck.Editor;

    /// <summary>Lets the engine finish what it was doing and the window catch up.</summary>
    public void Settle()
    {
        Engine.Engine.Flush();
        Main.Tick();
    }

    public void Dispose()
    {
        _main?.Dispose();
        Host.Dispose();
        Engine.Dispose();
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(_autostartKey, throwOnMissingSubKey: false);
        }
        catch (Exception)
        {
            // A leftover test key under HKCU\Software\VirtualPacDriveTests is harmless.
        }

        Loc.Instance.Apply("en");
    }
}
