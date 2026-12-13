using VirtualPacDrive.Core.Config;
using VirtualPacDrive.Core.Deck;
using VirtualPacDrive.Core.Engine;
using VirtualPacDrive.Core.Mfme;
using VirtualPacDrive.Core.Model;
using VirtualPacDrive.Core.UsbIp;
using VirtualPacDrive.Core.Util;
using VirtualPacDrive.UI.Localization;
using VirtualPacDrive.UI.Services;

namespace VirtualPacDrive.UI;

/// <summary>
/// Everything the window needs, wired together: settings, profiles, the engine (with the deck, MSME link and MFME shared
/// memory inside it) and the operating system services. Owns them and closes them in the right order.
/// </summary>
public sealed class AppHost : IDisposable
{
    private readonly object _saveGate = new();
    private Timer? _saveTimer;
    private bool _disposed;

    public AppHost(AppConfig config, ProfileStore store, PanelEngine engine, IPlatform platform, string? configPath = null)
    {
        Config = config;
        Store = store;
        Engine = engine;
        Platform = platform;
        ConfigPath = configPath ?? AppPaths.ConfigFile;
        engine.ConfigChanged += SaveConfigSoon;
    }

    public AppConfig Config { get; }

    public ProfileStore Store { get; }

    public PanelEngine Engine { get; }

    public IPlatform Platform { get; set; }

    public string ConfigPath { get; }

    /// <summary>The program file that is running (what Windows should start at login).</summary>
    public string ExePath { get; set; } = Environment.ProcessPath ?? "";

    /// <summary>Opens a deck by its device path ("" = the first one found). The tests hand out simulated decks.</summary>
    public Func<string, IDeck> DeckFactory { get; set; } = path => new StreamDeckDevice(path);

    /// <summary>Lists the Stream Decks that are plugged in.</summary>
    public Func<IReadOnlyList<DeckInfo>> DeckLister { get; set; } = DeckLocator.List;

    /// <summary>Is Elgato's own Stream Deck program running (it overwrites our keys)?</summary>
    public Func<bool> ElgatoRunning { get; set; } = DeckLocator.ElgatoSoftwareRunning;

    /// <summary>The registry key (under HKEY_CURRENT_USER) that "start with Windows" writes to. The tests point it somewhere harmless.</summary>
    public string AutostartKeyPath { get; set; } = Autostart.RunKeyPath;

    /// <summary>Raised once when the program is closing, before anything is disposed: the window saves what it still holds.</summary>
    public event Action? Closing;

    /// <summary>The real thing: the Stream Deck, the shared memory for MFME, the files in %AppData%.</summary>
    /// <summary>
    /// The name ("nl-msme", "fromwiring") or, with ".note" added, the description of a ready-made profile in the language of the
    /// window; null when there is none. The profiles are made in that language so a Dutch cabinet owner reads Dutch everywhere.
    /// </summary>
    internal static string? ProfileText(string what)
    {
        bool note = what.EndsWith(".note", StringComparison.Ordinal);
        string id = note ? what[..^".note".Length] : what;
        if (id == "fromwiring")
        {
            return Loc.TryT(note ? "conn.fromwiring.note" : "conn.fromwiring.name");
        }

        return Loc.TryT(note ? $"template.{id}.note" : $"template.{id}.name");
    }

    public static AppHost CreateDefault(IPlatform platform)
    {
        Log.Init(AppPaths.LogFile);
        Log.Info($"Virtual PacDrive {DiagnosticsReport.Version} starting (Windows {Environment.OSVersion.Version}, {(Environment.Is64BitProcess ? "64" : "32")}-bit)");

        var config = AppConfig.Load();
        Loc.Instance.Apply(config.Language);
        var store = new ProfileStore(AppPaths.ProfilesFolder);
        if (!config.FirstRunDone || store.LoadAll().Count == 0)
        {
            // The ready-made profiles are named in the language the window is in.
            FirstRun.Seed(config, store, ProfileText);
            config.FirstRunDone = true;
        }

        config.WriteShimIni();

        var engine = new PanelEngine(config, store, new StreamDeckDevice(config.DeckDevicePath), shared: new SharedState(), usb: new UsbPacDrives());
        var host = new AppHost(config, store, engine, platform);
        engine.Start();
        host.SaveConfigNow();
        return host;
    }

    /// <summary>Writes config.json in a moment (many changes in a row, one write).</summary>
    public void SaveConfigSoon()
    {
        lock (_saveGate)
        {
            if (_disposed)
            {
                return;
            }

            _saveTimer ??= new Timer(_ => SaveConfigNow(), null, Timeout.Infinite, Timeout.Infinite);
            _saveTimer.Change(500, Timeout.Infinite);
        }
    }

    public void SaveConfigNow()
    {
        try
        {
            lock (_saveGate)
            {
                Config.Save(ConfigPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"config.json could not be saved: {ex.Message}");
        }
    }

    public void Dispose()
    {
        lock (_saveGate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _saveTimer?.Dispose();
        }

        try
        {
            Closing?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Error("Saving on exit failed", ex);
        }

        Engine.ConfigChanged -= SaveConfigSoon;
        SaveConfigNow();
        Engine.Dispose();
        Log.Info("Virtual PacDrive closed");
    }
}
