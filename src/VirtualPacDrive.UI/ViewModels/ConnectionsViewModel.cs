using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using Avalonia.Threading;
using VirtualPacDrive.Core.Config;
using VirtualPacDrive.Core.Engine;
using VirtualPacDrive.Core.Input;
using VirtualPacDrive.Core.Link;
using VirtualPacDrive.Core.Mfme;
using VirtualPacDrive.Core.Model;
using VirtualPacDrive.Core.UsbIp;
using VirtualPacDrive.Core.Util;
using VirtualPacDrive.UI.Localization;
using VirtualPacDrive.UI.Services;

namespace VirtualPacDrive.UI.ViewModels;

public enum StatusLevel
{
    /// <summary>Switched off on purpose.</summary>
    Off,
    Ok,
    Warn,
    Bad,
}

/// <summary>One line of "is it working": a name, a colour and a sentence.</summary>
public sealed class StatusItem(string titleKey) : ObservableObject
{
    private StatusLevel _level = StatusLevel.Off;
    private string _text = "";

    public string TitleKey { get; } = titleKey;

    public string Title => Loc.T(TitleKey);

    public StatusLevel Level
    {
        get => _level;
        set
        {
            if (Set(ref _level, value))
            {
                Raise(nameof(IsOk));
                Raise(nameof(IsWarn));
                Raise(nameof(IsBad));
                Raise(nameof(IsOff));
            }
        }
    }

    public bool IsOk => _level == StatusLevel.Ok;

    public bool IsWarn => _level == StatusLevel.Warn;

    public bool IsBad => _level == StatusLevel.Bad;

    public bool IsOff => _level == StatusLevel.Off;

    public string Text
    {
        get => _text;
        set => Set(ref _text, value);
    }

    public void Update(StatusLevel level, string text)
    {
        Level = level;
        Text = text;
    }

    public void LanguageChanged() => RaiseAll();
}

/// <summary>
/// The "Connections" page: how this program talks to MSME (MSME Link, or virtual USB PacDrives), MFME (replacement DLL) and the keyboard, with
/// a status for each, and the buttons that set it all up (write the key wiring into MSME, put the DLL next to MFME).
/// </summary>
public sealed class ConnectionsViewModel : ObservableObject, IDisposable
{
    private readonly AppHost _host;
    private readonly DispatcherTimer _applyTimer;
    private long _lastRefresh;
    private string _msmeInfo = "";
    private string _wiringPreview = "";
    private string _linkText = "";
    private string _mfmeLive = "";
    private string _foregroundText = "";
    private bool _foregroundElevated;
    private bool _msmeRunning;
    private string _mfmeFolderInfo = "";
    private bool _mfmeFolderOk;
    private bool _elgato;
    private bool _shimsReady;
    private string _usbText = "";
    private bool _driverMissing;
    private readonly bool _selfElevated = Win32.IsSelfElevated();

    public ConnectionsViewModel(AppHost host)
    {
        _host = host;
        _applyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _applyTimer.Tick += (_, _) => ApplyNow();

        DeckStatus = new StatusItem("status.deck");
        MsmeStatus = new StatusItem("status.msme");
        MfmeStatus = new StatusItem("status.mfme");

        BrowseMsmeFolderCommand = new AsyncCommand(BrowseMsmeFolderAsync);
        UseDefaultMsmeFolderCommand = new RelayCommand(() => MsmeFolder = "");
        OpenMsmeFolderCommand = new RelayCommand(() => _host.Platform.Open(Config.EffectiveMsmeFolder), () => Directory.Exists(Config.EffectiveMsmeFolder));
        WriteWiringCommand = new AsyncCommand(WriteWiringAsync);
        ProfileFromWiringCommand = new AsyncCommand(ProfileFromWiringAsync);
        AttachUsbCommand = new RelayCommand(AttachUsb);
        DetachUsbCommand = new RelayCommand(() => Engine.Usb?.DetachAll());
        InstallDriverCommand = new AsyncCommand(InstallDriverAsync);
        ReconnectCommand = new RelayCommand(() =>
        {
            if (!Config.LinkEnabled)
            {
                Config.LinkEnabled = true;
                Raise(nameof(LinkEnabled));
                _host.SaveConfigSoon();
            }

            Engine.ReconnectLink();
            Refresh(force: true);
        });
        ForgetPairingCommand = new RelayCommand(() =>
        {
            Engine.ForgetPairing();
            Refresh(force: true);
        });

        BrowseMfmeFolderCommand = new AsyncCommand(BrowseMfmeFolderAsync);
        FindMfmeCommand = new AsyncCommand(FindMfmeAsync);
        InstallShimCommand = new AsyncCommand(InstallShimAsync);
        UninstallShimCommand = new AsyncCommand(UninstallShimAsync);
        OpenMfmeFolderCommand = new RelayCommand(() => _host.Platform.Open(Config.MfmeFolder), () => Directory.Exists(Config.MfmeFolder));
        RestartAdminCommand = new RelayCommand(() => _host.Platform.RestartElevated());

        Loc.Instance.PropertyChanged += OnLanguage;
        Refresh(force: true);
    }

    private AppConfig Config => _host.Config;

    private PanelEngine Engine => _host.Engine;

    public StatusItem DeckStatus { get; }

    public StatusItem MsmeStatus { get; }

    public StatusItem MfmeStatus { get; }

    // ---- MSME --------------------------------------------------------------------------------------------------------------

    public bool UsbEnabled
    {
        get => Config.UsbEnabled;
        set => Change(v => Config.UsbEnabled = v, value, Config.UsbEnabled);
    }

    public string UsbSerials
    {
        get => Config.UsbSerials;
        set => Change(v => Config.UsbSerials = (v ?? "").Trim(), value ?? "", Config.UsbSerials);
    }

    /// <summary>One line per virtual PacDrive: its serial number and whether Windows / MSME has it.</summary>
    public string UsbText
    {
        get => _usbText;
        private set => Set(ref _usbText, value);
    }

    /// <summary>The USB driver (usbip-win2) is missing: show the warning and the install button.</summary>
    public bool DriverMissing
    {
        get => _driverMissing;
        private set => Set(ref _driverMissing, value);
    }

    public ICommand AttachUsbCommand { get; }

    public ICommand DetachUsbCommand { get; }

    public ICommand InstallDriverCommand { get; }

    public bool LinkEnabled
    {
        get => Config.LinkEnabled;
        set => Change(v => Config.LinkEnabled = v, value, Config.LinkEnabled);
    }

    /// <summary>The port MSME Link listens on; 0 = look for it (47840 and up).</summary>
    public decimal? LinkPort
    {
        get => Config.LinkPort;
        set
        {
            int port = (int)Math.Clamp(value ?? 0, 0, 65535);
            Change(v => Config.LinkPort = v, port, Config.LinkPort);
        }
    }

    public bool LinkAutoProfile
    {
        get => Config.LinkAutoProfile;
        set => Change(v => Config.LinkAutoProfile = v, value, Config.LinkAutoProfile);
    }

    public bool LinkPictures
    {
        get => Config.LinkPictures;
        set
        {
            if (Change(v => Config.LinkPictures = v, value, Config.LinkPictures))
            {
                // the pictures are asked for when MSME reports its layout: connect again to get them (or drop them)
                Engine.ReconnectLink();
            }
        }
    }

    /// <summary>MSME has allowed this program (a secret is kept).</summary>
    public bool LinkPaired => Engine.Identity.IsPaired;

    public string MsmeFolder
    {
        get => Config.MsmeFolder;
        set
        {
            Change(v => Config.MsmeFolder = v.Trim(), value ?? "", Config.MsmeFolder);
            Raise(nameof(MsmeFolderHint));
        }
    }

    public string MsmeFolderHint => Config.EffectiveMsmeFolder;

    public string LinkText
    {
        get => _linkText;
        private set => Set(ref _linkText, value);
    }

    public string MsmeInfo
    {
        get => _msmeInfo;
        private set => Set(ref _msmeInfo, value);
    }

    public string WiringPreview
    {
        get => _wiringPreview;
        private set => Set(ref _wiringPreview, value);
    }

    public bool MsmeRunning
    {
        get => _msmeRunning;
        private set => Set(ref _msmeRunning, value);
    }

    public ICommand BrowseMsmeFolderCommand { get; }

    public ICommand UseDefaultMsmeFolderCommand { get; }

    public ICommand OpenMsmeFolderCommand { get; }

    public ICommand WriteWiringCommand { get; }

    public ICommand ProfileFromWiringCommand { get; }

    public ICommand ReconnectCommand { get; }

    public ICommand ForgetPairingCommand { get; }

    // ---- MFME ----------------------------------------------------------------------------------------------------------------

    public bool MfmeEnabled
    {
        get => Config.MfmeEnabled;
        set => Change(v => Config.MfmeEnabled = v, value, Config.MfmeEnabled);
    }

    public decimal? VirtualDevices
    {
        get => Config.VirtualDevices;
        set
        {
            int count = (int)Math.Clamp(value ?? 2, 1, 8);
            if (Change(v => Config.VirtualDevices = v, count, Config.VirtualDevices))
            {
                Config.WriteShimIni();
                Raise(nameof(VirtualDevicesHint));
            }
        }
    }

    public string VirtualDevicesHint => Loc.F("conn.mfme.devices.hint", Config.VirtualDevices, Config.VirtualDevices * 16);

    public string MfmeFolder
    {
        get => Config.MfmeFolder;
        set
        {
            if (Change(v => Config.MfmeFolder = v.Trim().TrimEnd('\\'), value ?? "", Config.MfmeFolder))
            {
                Refresh(force: true);
            }
        }
    }

    /// <summary>One line per MFME program and per PacDrive DLL found in the folder.</summary>
    public ObservableCollection<string> MfmeFiles { get; } = [];

    public string MfmeFolderInfo
    {
        get => _mfmeFolderInfo;
        private set
        {
            if (Set(ref _mfmeFolderInfo, value))
            {
                Raise(nameof(HasMfmeFolderInfo));
            }
        }
    }

    public bool HasMfmeFolderInfo => _mfmeFolderInfo.Length > 0;

    public bool MfmeFolderOk
    {
        get => _mfmeFolderOk;
        private set => Set(ref _mfmeFolderOk, value);
    }

    public string MfmeLive
    {
        get => _mfmeLive;
        private set => Set(ref _mfmeLive, value);
    }

    public ICommand BrowseMfmeFolderCommand { get; }

    public ICommand FindMfmeCommand { get; }

    public ICommand InstallShimCommand { get; }

    public ICommand UninstallShimCommand { get; }

    public ICommand OpenMfmeFolderCommand { get; }

    // ---- Keyboard ------------------------------------------------------------------------------------------------------------

    public bool OnlySendKeysToTargets
    {
        get => Config.OnlySendKeysToTargets;
        set => Change(v => Config.OnlySendKeysToTargets = v, value, Config.OnlySendKeysToTargets);
    }

    public string KeyTargets
    {
        get => Config.KeyTargets;
        set => Change(v => Config.KeyTargets = v, value ?? "", Config.KeyTargets);
    }

    public bool KeyboardWhenLinkDown
    {
        get => Config.KeyboardWhenLinkDown;
        set => Change(v => Config.KeyboardWhenLinkDown = v, value, Config.KeyboardWhenLinkDown);
    }

    public string ForegroundText
    {
        get => _foregroundText;
        private set => Set(ref _foregroundText, value);
    }

    /// <summary>The window in front runs as administrator and this program does not: Windows would drop every key.</summary>
    public bool ForegroundElevated
    {
        get => _foregroundElevated;
        private set => Set(ref _foregroundElevated, value);
    }

    public ICommand RestartAdminCommand { get; }

    // ---- changing settings -------------------------------------------------------------------------------------------------------

    // Stores a setting, asks for it to be applied (a moment later: typing a port is one restart, not four) and saved.
    private bool Change<T>(Action<T> write, T value, T current, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(value, current))
        {
            return false;
        }

        write(value);
        _host.SaveConfigSoon();
        _applyTimer.Stop();
        _applyTimer.Start();
        Raise(name);
        return true;
    }

    /// <summary>Applies the settings now (link on/off, port, MFME on/off ...).</summary>
    public void ApplyNow()
    {
        _applyTimer.Stop();
        Engine.ApplyConfig();
        Refresh(force: true);
    }

    // ---- status ----------------------------------------------------------------------------------------------------------------------

    /// <summary>Called by the window's timer; reads files only now and then.</summary>
    public void Refresh(bool force = false)
    {
        long now = Environment.TickCount64;
        bool slow = force || now - _lastRefresh > 1500;
        if (slow)
        {
            _lastRefresh = now;
            RefreshFiles();
        }

        RefreshLive();
        UpdateStatus();
    }

    private void RefreshFiles()
    {
        // MSME
        MsmeRunning = MsmeFiles.IsMsmeRunning();

        var wiring = WiringOf(Engine.ActiveProfile);
        WiringPreview = wiring.Count == 0
            ? Loc.T("conn.wiring.none")
            : string.Join("   ", wiring.Select(w => $"{w.Channel}→{KeyTable.DisplayName(w.Key)}"));

        // MFME
        MfmeFiles.Clear();
        string folder = Config.MfmeFolder;
        if (folder.Length == 0)
        {
            MfmeFolderOk = false;
            MfmeFolderInfo = Loc.T("conn.mfme.folder.empty");
        }
        else if (!Directory.Exists(folder))
        {
            MfmeFolderOk = false;
            MfmeFolderInfo = Loc.F("conn.mfme.folder.missing", folder);
        }
        else
        {
            var programs = ShimInstaller.FindPrograms(folder);
            MfmeFolderOk = true;
            MfmeFolderInfo = programs.Count == 0 ? Loc.T("conn.mfme.folder.noprogram") : "";
            foreach (var (exe, bits) in programs)
            {
                MfmeFiles.Add($"{exe}  ({bits})");
            }

            foreach (var file in ShimInstaller.Inspect(folder))
            {
                string state = file.State switch
                {
                    ShimState.Ours => Loc.T("conn.mfme.dll.ours"),
                    ShimState.Other => Loc.T("conn.mfme.dll.other"),
                    _ => Loc.T("conn.mfme.dll.missing"),
                };
                MfmeFiles.Add($"{file.Name}  ({file.Bits}):  {state}{(file.BackupExists ? "  " + Loc.T("conn.mfme.dll.backup") : "")}");
            }
        }

        // Looked at here (every second or so) and not on every tick: both walk the disk or the process list.
        _elgato = _host.ElgatoRunning();
        _shimsReady = folder.Length > 0 && Directory.Exists(folder)
                      && ShimInstaller.Inspect(folder).All(f => f.State == ShimState.Ours);
    }

    private void RefreshLive()
    {
        var link = Engine.Link;
        LinkText = link.Status switch
        {
            LinkStatus.Connected => link.Game.Loaded
                ? Loc.F("conn.link.connected.game", link.PeerVersion.Length > 0 ? $"MSME {link.PeerVersion}" : "MSME", link.Game.Name, link.Game.Buttons.Count)
                : Loc.F("conn.link.connected", link.PeerVersion.Length > 0 ? $"MSME {link.PeerVersion}" : "MSME"),
            LinkStatus.WaitingForApproval => Loc.T("conn.link.waiting"),
            LinkStatus.Denied => Loc.F("conn.link.denied", link.Detail.Length > 0 ? link.Detail : "?"),
            LinkStatus.Searching => Loc.T(MsmeRunning ? "conn.link.searching.running" : "conn.link.searching"),
            _ => Loc.T("conn.link.off"),
        };
        MsmeInfo = Engine.Identity.IsPaired ? Loc.T("conn.link.paired") : Loc.T("conn.link.notpaired");
        Raise(nameof(LinkPaired));

        var usb = Engine.Usb;
        DriverMissing = Config.UsbEnabled && usb is not null && !usb.DriverInstalled;
        UsbText = UsbStatusText(usb);

        var mfme = Engine.Mfme;
        MfmeLive = mfme.Active
            ? Loc.F("conn.mfme.live.active", mfme.ClientName.Length > 0 ? mfme.ClientName : "?", mfme.ClientPid, mfme.DeviceCount)
            : Loc.T("conn.mfme.live.idle");

        var foreground = Engine.Foreground;
        ForegroundText = foreground is null
            ? Loc.T("conn.keyboard.nowindow")
            : Loc.F("conn.keyboard.window", foreground.ProcessName, foreground.Title);
        ForegroundElevated = foreground is { IsElevated: true } && !_selfElevated;
    }

    private void UpdateStatus()
    {
        // Deck
        var deck = Engine.Deck;
        if (deck.IsConnected)
        {
            DeckStatus.Update(
                _elgato ? StatusLevel.Warn : StatusLevel.Ok,
                _elgato ? Loc.T("status.deck.elgato") : Loc.F("status.deck.ok", deck.DeviceName, deck.KeyCount));
        }
        else
        {
            DeckStatus.Update(StatusLevel.Warn, _elgato ? Loc.T("status.deck.elgato") : Loc.T("status.deck.none"));
        }

        // MSME: MSME Link first, the virtual USB PacDrives next to it
        var usb = Engine.Usb;
        if (Config.LinkEnabled && Engine.Link.IsConnected)
        {
            MsmeStatus.Update(StatusLevel.Ok, Engine.Link.Game.Loaded
                ? Loc.F("status.msme.link.game", Engine.Link.Game.Name)
                : Loc.T("status.msme.ok"));
        }
        else if (Config.LinkEnabled && Engine.Link.Status == LinkStatus.WaitingForApproval)
        {
            MsmeStatus.Update(StatusLevel.Warn, Loc.T("status.msme.link.allow"));
        }
        else if (Config.LinkEnabled && Engine.Link.Status == LinkStatus.Denied)
        {
            MsmeStatus.Update(StatusLevel.Bad, Loc.T("status.msme.link.denied"));
        }
        else if (Config.UsbEnabled && usb is { Enabled: true })
        {
            if (!usb.DriverInstalled)
            {
                MsmeStatus.Update(StatusLevel.Bad, Loc.T("status.msme.usb.nodriver"));
            }
            else if (!usb.Listening)
            {
                MsmeStatus.Update(StatusLevel.Bad, Loc.T("status.msme.usb.noserver"));
            }
            else if (usb.Reports > 0)
            {
                MsmeStatus.Update(StatusLevel.Ok, Loc.T("status.msme.usb.ok"));
            }
            else if (Enumerable.Range(0, usb.Devices.Count).Any(usb.IsAttached))
            {
                MsmeStatus.Update(StatusLevel.Ok, Loc.T("status.msme.usb.ready"));
            }
            else
            {
                MsmeStatus.Update(StatusLevel.Warn, Loc.T("status.msme.usb.attaching"));
            }
        }
        else if (Config.LinkEnabled)
        {
            MsmeStatus.Update(StatusLevel.Warn, Loc.T("status.msme.waiting"));
        }
        else
        {
            MsmeStatus.Update(StatusLevel.Off, Loc.T("status.msme.off"));
        }

        // MFME
        if (!Config.MfmeEnabled)
        {
            MfmeStatus.Update(StatusLevel.Off, Loc.T("status.mfme.off"));
        }
        else if (Engine.Mfme.Active)
        {
            MfmeStatus.Update(StatusLevel.Ok, Loc.F("status.mfme.ok", Engine.Mfme.ClientName.Length > 0 ? Engine.Mfme.ClientName : "MFME"));
        }
        else if (_shimsReady)
        {
            MfmeStatus.Update(StatusLevel.Ok, Loc.T("status.mfme.ready"));
        }
        else
        {
            MfmeStatus.Update(StatusLevel.Warn, Loc.T("status.mfme.notinstalled"));
        }
    }

    private static string UsbStatusText(UsbPacDrives? usb)
    {
        if (usb is not { Enabled: true })
        {
            return Loc.T("conn.usb.off");
        }

        var lines = new List<string>
        {
            usb.Listening ? Loc.F("conn.usb.server.ok", usb.Port) : Loc.F("conn.usb.server.off", usb.Problem.Length > 0 ? usb.Problem : "?"),
        };
        for (int i = 0; i < usb.Devices.Count; i++)
        {
            var device = usb.Devices[i];
            string state = !usb.IsAttached(i)
                ? Loc.T("conn.usb.state.unplugged")
                : device.Reports > 0
                    ? Loc.F("conn.usb.state.used", device.Reports)
                    : Loc.T("conn.usb.state.plugged");
            lines.Add(Loc.F("conn.usb.device", device.Serial, state));
        }

        if (usb.Listening && usb.Problem.Length > 0)
        {
            lines.Add(Loc.F("conn.usb.problem", usb.Problem));
        }

        return string.Join("\n", lines);
    }

    private void AttachUsb()
    {
        if (!Config.UsbEnabled)
        {
            Config.UsbEnabled = true;
            Raise(nameof(UsbEnabled));
            _host.SaveConfigSoon();
            Engine.ApplyConfig();
        }

        // Plugging in runs usbip.exe (a second or two): not on the screen's thread.
        _ = Task.Run(() => Engine.Usb?.AttachNow());
    }

    private async Task InstallDriverAsync()
    {
        string title = Loc.T("conn.usb.install.title");
        if (UsbIpTool.BundledInstaller() is null)
        {
            await _host.Platform.MessageAsync(title, Loc.T("conn.usb.install.missing"));
            return;
        }

        if (!await _host.Platform.ConfirmAsync(title, Loc.T("conn.usb.install.ask")))
        {
            return;
        }

        int code = await _host.Platform.RunElevatedAsync(CommandLine.InstallUsbDriver);
        if (code == 0)
        {
            await _host.Platform.MessageAsync(title, Loc.T("conn.usb.install.done"));
            _ = Task.Run(() => Engine.Usb?.AttachNow());
        }
        else
        {
            await _host.Platform.MessageAsync(title, code < 0 ? Loc.T("conn.usb.install.refused") : Loc.F("conn.usb.install.failed", code));
        }

        Refresh(force: true);
    }

    // ---- MSME actions ---------------------------------------------------------------------------------------------------------------

    /// <summary>The key wiring this profile needs in MSME: channel → key, for every key that has both (and no modifier keys, MSME has none).</summary>
    public static IReadOnlyList<(int Channel, string Key)> WiringOf(Profile profile) =>
        [.. profile.Keys.OfType<KeyDef>()
            .Where(k => k.Channel >= 0 && k.Key.Length > 0 && k.Modifiers == KeyModifiers.None
                        && k.Action is KeyActionKind.Default or KeyActionKind.PanelButton)
            .GroupBy(k => k.Channel)
            .Select(g => (Channel: g.Key, Key: g.First().Key))
            .OrderBy(w => w.Channel)];

    private async Task BrowseMsmeFolderAsync()
    {
        string? folder = await _host.Platform.PickFolderAsync(Loc.T("conn.msme.folder.pick"));
        if (folder is not null)
        {
            MsmeFolder = folder;
            ApplyNow();
        }
    }

    private async Task WriteWiringAsync()
    {
        var wiring = WiringOf(Engine.ActiveProfile);
        string title = Loc.T("conn.wiring.title");
        if (wiring.Count == 0)
        {
            await _host.Platform.MessageAsync(title, Loc.T("conn.wiring.empty"));
            return;
        }

        string folder = Config.EffectiveMsmeFolder;
        var usbSets = UsbWiring(wiring);
        string message = Loc.F("conn.wiring.confirm.usb", wiring.Count, string.Join(", ", usbSets.Select(d => d.Device)), MsmeFiles.MappingPath(folder));
        if (MsmeFiles.IsMsmeRunning())
        {
            message += "\n\n" + Loc.T("conn.wiring.running");
        }

        if (!await _host.Platform.ConfirmAsync(title, message))
        {
            return;
        }

        try
        {
            var result = MsmeFiles.WriteWiring(folder, usbSets.Select(d => (d.Device, (IEnumerable<(int, string)>)d.Keys)));
            string done = Loc.F("conn.wiring.done", result.Count);
            if (result.Skipped.Count > 0)
            {
                done += "\n\n" + Loc.F("conn.wiring.skipped", string.Join(", ", result.Skipped));
            }

            if (result.BackupPath is not null)
            {
                done += "\n\n" + Loc.F("conn.wiring.backup", result.BackupPath);
            }

            await _host.Platform.MessageAsync(title, done);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await _host.Platform.MessageAsync(title, Loc.F("conn.wiring.failed", ex.Message));
        }

        Refresh(force: true);
    }

    /// <summary>
    /// The wiring split over the virtual PacDrives (channel 0-15 = the first board, 16-31 = the second ...), each under the
    /// device key MSME uses for it ("PacDrive:3").
    /// </summary>
    private List<(string Device, List<(int Channel, string Key)> Keys)> UsbWiring(IReadOnlyList<(int Channel, string Key)> wiring)
    {
        var serials = UsbPacDrives.ParseSerials(Config.UsbSerials, Config.VirtualDevices);
        var sets = new List<(string Device, List<(int Channel, string Key)> Keys)>();
        for (int i = 0; i < serials.Count; i++)
        {
            var keys = wiring.Where(w => w.Channel / 16 == i).Select(w => (w.Channel % 16, w.Key)).ToList();
            if (keys.Count > 0)
            {
                sets.Add((MsmeFiles.DeviceKeyForPacDrive(serials[i]), keys));
            }
        }

        return sets;
    }

    private async Task ProfileFromWiringAsync()
    {
        string title = Loc.T("conn.fromwiring.title");
        var serials = UsbPacDrives.ParseSerials(Config.UsbSerials, Config.VirtualDevices);
        var wiring = MsmeFiles.PacDriveKeys(Config.EffectiveMsmeFolder, serials);
        if (wiring.Count == 0)
        {
            wiring = MsmeFiles.PacDriveKeys(Config.EffectiveMsmeFolder);
        }

        if (wiring.Count == 0)
        {
            await _host.Platform.MessageAsync(title, Loc.F("conn.fromwiring.none", MsmeFiles.MappingPath(Config.EffectiveMsmeFolder)));
            return;
        }

        var profile = Templates.FromWiring(wiring, Loc.T("conn.fromwiring.name"));
        profile.Description = Loc.T("conn.fromwiring.note");
        profile.MatchProcess = "MSME";
        string name = profile.Name;
        for (int i = 2; Engine.Profiles.Any(p => string.Equals(p.Name, profile.Name, StringComparison.OrdinalIgnoreCase)); i++)
        {
            profile.Name = $"{name} ({i})";
        }

        Engine.Save(profile);
        Engine.Activate(profile.Name);
        await _host.Platform.MessageAsync(title, Loc.F("conn.fromwiring.done", profile.Name, profile.Keys.Count(k => k is not null)));
    }

    // ---- MFME actions ------------------------------------------------------------------------------------------------------------------

    private async Task BrowseMfmeFolderAsync()
    {
        string? folder = await _host.Platform.PickFolderAsync(Loc.T("conn.mfme.folder.pick"));
        if (folder is not null)
        {
            MfmeFolder = folder;
        }
    }

    private async Task FindMfmeAsync()
    {
        var found = await Task.Run(() => MfmeLocator.Find());
        string title = Loc.T("conn.mfme.find.title");
        if (found.Count == 0)
        {
            await _host.Platform.MessageAsync(title, Loc.T("conn.mfme.find.none"));
            return;
        }

        MfmeFolder = found[0];
        if (found.Count > 1)
        {
            await _host.Platform.MessageAsync(title, Loc.F("conn.mfme.find.several", found[0], string.Join("\n", found.Skip(1))));
        }
    }

    private async Task InstallShimAsync()
    {
        string title = Loc.T("conn.mfme.install.title");
        string folder = Config.MfmeFolder;
        if (folder.Length == 0 || !Directory.Exists(folder))
        {
            await _host.Platform.MessageAsync(title, Loc.T("conn.mfme.folder.empty"));
            return;
        }

        _host.SaveConfigNow();
        Config.WriteShimIni();
        ShimResult result;
        if (ShimInstaller.CanWrite(folder))
        {
            result = ShimInstaller.Install(folder);
        }
        else
        {
            if (!await _host.Platform.ConfirmAsync(title, Loc.F("conn.mfme.admin.ask", folder)))
            {
                return;
            }

            int code = await _host.Platform.RunElevatedAsync($"{CommandLine.InstallShim} \"{folder.TrimEnd('\\')}\"");
            result = code == 0
                ? new ShimResult(true, "Installed.", [])
                : new ShimResult(false, code < 0 ? Loc.T("conn.mfme.admin.refused") : Loc.F("conn.mfme.admin.failed", code), []);
        }

        await _host.Platform.MessageAsync(title, result.Success ? Loc.T("conn.mfme.install.done") : result.Message);
        Refresh(force: true);
    }

    private async Task UninstallShimAsync()
    {
        string title = Loc.T("conn.mfme.uninstall.title");
        string folder = Config.MfmeFolder;
        if (folder.Length == 0 || !Directory.Exists(folder))
        {
            await _host.Platform.MessageAsync(title, Loc.T("conn.mfme.folder.empty"));
            return;
        }

        ShimResult result;
        if (ShimInstaller.CanWrite(folder))
        {
            result = ShimInstaller.Uninstall(folder);
        }
        else
        {
            int code = await _host.Platform.RunElevatedAsync($"{CommandLine.UninstallShim} \"{folder.TrimEnd('\\')}\"");
            result = code == 0
                ? new ShimResult(true, "Removed.", [])
                : new ShimResult(false, code < 0 ? Loc.T("conn.mfme.admin.refused") : Loc.F("conn.mfme.admin.failed", code), []);
        }

        await _host.Platform.MessageAsync(title, result.Success ? Loc.T("conn.mfme.uninstall.done") : result.Message);
        Refresh(force: true);
    }

    private void OnLanguage(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == "Item[]")
        {
            RaiseAll();
            DeckStatus.LanguageChanged();
            MsmeStatus.LanguageChanged();
            MfmeStatus.LanguageChanged();
            Refresh(force: true);
        }
    }

    public void Dispose()
    {
        _applyTimer.Stop();
        Loc.Instance.PropertyChanged -= OnLanguage;
    }
}
