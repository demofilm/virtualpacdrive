using VirtualPacDrive.Core.Config;
using VirtualPacDrive.Core.Deck;
using VirtualPacDrive.Core.Input;
using VirtualPacDrive.Core.UsbIp;
using VirtualPacDrive.Core.Link;
using VirtualPacDrive.Core.Mfme;
using VirtualPacDrive.Core.Model;
using VirtualPacDrive.Core.Rendering;
using VirtualPacDrive.Core.Util;

namespace VirtualPacDrive.Core.Engine;

/// <summary>Where the press of a deck key goes.</summary>
public enum PressRoute
{
    None,

    /// <summary>"press button n" over MSME Link.</summary>
    Link,

    /// <summary>A key typed on the keyboard.</summary>
    Keyboard,
}

/// <summary>
/// The heart of the program: connects the deck, MSME (MSME Link, or its virtual USB PacDrives), MFME (PacDrive replacement DLL)
/// and the keyboard. Lamps from MSME Link are looked up by lamp id; lamps from the PacDrives (MSME over USB, MFME) are put on one
/// "bus" (device d output b = bus d*16+b). Every deck key shows its lamp in its own colour, and pressing a key presses an MSME
/// button over MSME Link or types a keyboard key.
/// The engine owns the deck, the link and the shared memory it is given, and disposes them.
/// </summary>
public sealed class PanelEngine : IDisposable
{
    public const int Slots = Profile.SlotCount;

    private readonly object _gate = new();
    private readonly object _renderGate = new();
    private readonly AppConfig _config;
    private readonly ProfileStore _store;
    private readonly IKeySender _keys;
    private readonly Func<ForegroundInfo?> _foregroundSource;
    private readonly ForegroundWatcher _watcher;
    private readonly SemaphoreSlim _wake = new(0, 1);

    private readonly bool[] _pressedVisual = new bool[Slots];
    private readonly HeldInput?[] _held = new HeldInput?[Slots];
    private readonly KeyImage?[] _images = new KeyImage?[Slots];
    private readonly (bool Lit, bool Pressed)[] _drawn = new (bool, bool)[Slots];

    private IDeck _deck;
    private Profile _active = new() { Name = "" };
    private IReadOnlyList<Profile> _profiles = [];
    private SharedSnapshot _mfme = SharedSnapshot.Idle;
    private bool[]? _testMask;
    private bool _previewLit;
    private bool _invalidateAll = true;
    private bool _deckNeedsAll = true;
    private int _lastSize;
    private bool _lastShowChannel;
    private CancellationTokenSource? _cts;
    private string? _appliedLinkKey;
    private readonly LinkIdentity _identity;
    private readonly Dictionary<int, KeyArt> _art = [];
    private bool _started;
    private bool _stopped;
    private int _redrawPending;
    private int _testing;
    private long _version;
    private long _linkPresses;
    private long _keysTyped;
    private long _blocked;
    private string _lastNoticeLogged = "";
    private long _lastNoticeLoggedAt;

    private sealed record HeldInput(PressRoute Route, int Button, string Key, KeyModifiers Modifiers, bool Latched);

    public PanelEngine(
        AppConfig config,
        ProfileStore store,
        IDeck deck,
        MsmeLinkClient? link = null,
        SharedState? shared = null,
        IKeySender? sender = null,
        Func<ForegroundInfo?>? foreground = null,
        int foregroundPollMs = 400,
        UsbPacDrives? usb = null,
        LinkIdentity? identity = null)
    {
        _config = config;
        _store = store;
        _deck = deck;
        Link = link ?? new MsmeLinkClient();
        _identity = identity ?? new LinkIdentity();
        Shared = shared;
        Usb = usb;
        _keys = sender ?? new Win32KeySender();
        _foregroundSource = foreground ?? Win32.GetForeground;
        _watcher = new ForegroundWatcher(_foregroundSource, foregroundPollMs);
    }

    // ---- what the window shows ----------------------------------------------------------------------------------------

    public AppConfig Config => _config;

    public ProfileStore Store => _store;

    public IDeck Deck => _deck;

    public MsmeLinkClient Link { get; }

    /// <summary>The id and secret this program pairs with MSME under (kept in its own file).</summary>
    public LinkIdentity Identity => _identity;

    public SharedState? Shared { get; }

    /// <summary>The virtual PacDrives MSME sees as USB boards (lamps arrive here).</summary>
    public UsbPacDrives? Usb { get; }

    /// <summary>Goes up with every visible change (lamp, key press, profile, status): a window polls this instead of subscribing.</summary>
    public long Version => Interlocked.Read(ref _version);

    public Profile ActiveProfile => _active;

    public IReadOnlyList<Profile> Profiles => _profiles;

    public SharedSnapshot Mfme => _mfme;

    public ForegroundInfo? Foreground => _watcher.Current;

    /// <summary>The last thing worth telling the user (a key that was not sent and why).</summary>
    public string LastNotice { get; private set; } = "";

    public long LinkPressesSent => Interlocked.Read(ref _linkPresses);

    public long KeysTyped => Interlocked.Read(ref _keysTyped);

    public long PressesBlocked => Interlocked.Read(ref _blocked);

    /// <summary>
    /// Shows every key lit, whatever the machine does: for judging colours while editing. Also lights the real deck, so the window
    /// switches it off again when editing stops.
    /// </summary>
    public bool PreviewLit
    {
        get
        {
            lock (_gate)
            {
                return _previewLit;
            }
        }
        set
        {
            lock (_gate)
            {
                if (_previewLit == value)
                {
                    return;
                }

                _previewLit = value;
            }

            Bump();
            RequestRedraw();
        }
    }

    /// <summary>The active profile or the list of profiles changed.</summary>
    public event Action? ProfileChanged;

    /// <summary>The engine changed a setting itself (brightness, the active profile): save the configuration.</summary>
    public event Action? ConfigChanged;

    public KeyImage? ImageOf(int slot) => slot is >= 0 and < Slots ? _images[slot] : null;

    /// <summary>Is the lamp on the bus lit? PacDrive device (n / 16) output (n % 16): MSME over USB, or MFME.</summary>
    public bool BusLamp(int channel)
    {
        if (channel is < 0 or >= 256)
        {
            return false;
        }

        lock (_gate)
        {
            return _mfme.IsLit(channel / 16, channel % 16) || UsbLit(channel);
        }
    }

    /// <summary>A lamp from MSME Link counts as lit from this brightness (0-255) on.</summary>
    public const int LinkLitThreshold = 100;

    // Lamps MSME wrote to a virtual USB PacDrive: channel n = device n / 16, output n % 16.
    private bool UsbLit(int channel) => Usb is { } usb && (usb.LedsOf(channel / 16) & (1 << (channel % 16))) != 0;

    /// <summary>Is this slot drawn lit right now?</summary>
    public bool IsLit(int slot)
    {
        lock (_gate)
        {
            return slot is >= 0 and < Slots && ComputeLit(slot);
        }
    }

    // ---- life cycle -------------------------------------------------------------------------------------------------

    public void Start()
    {
        if (_started || _stopped)
        {
            return;
        }

        _started = true;
        ReloadProfiles();

        _deck.KeyChanged += OnDeckKey;
        _deck.ConnectionChanged += OnDeckConnection;
        Link.StatusChanged += OnLinkStatus;
        Link.LampsChanged += OnLinkLamps;
        Link.StateChanged += OnLinkState;
        Link.GameChanged += OnLinkGame;
        Link.ArtArrived += OnLinkArt;
        if (Shared is not null)
        {
            Shared.Changed += OnShared;
        }

        if (Usb is not null)
        {
            Usb.Changed += OnUsb;
        }

        _watcher.Changed += OnForeground;

        var cts = _cts = new CancellationTokenSource();
        _ = Task.Run(() => RenderLoop(cts.Token));

        ApplyConfig();
        _watcher.Start();
        _deck.Start();
        Invalidate();
    }

    /// <summary>Takes over the settings in <see cref="Config"/> that were changed (link on/off, port, key, MFME on/off, brightness, ...).</summary>
    public void ApplyConfig()
    {
        _deck.SetBrightness(_config.Brightness);

        string linkKey = $"{_config.LinkEnabled}|{_config.LinkPort}";
        if (linkKey != _appliedLinkKey)
        {
            _appliedLinkKey = linkKey;
            if (_config.LinkEnabled)
            {
                Link.Start(
                    () => new LinkSettings(_config.LinkPort, _identity.ClientId, LinkIdentity.ClientName, _identity.Secret),
                    _identity.SetSecret);
            }
            else
            {
                Link.Stop();
            }
        }

        if (Shared is not null)
        {
            if (_config.MfmeEnabled)
            {
                Shared.Start();
            }
            else
            {
                Shared.Stop();
                _mfme = SharedSnapshot.Idle;
            }
        }

        Usb?.Apply(_config.UsbEnabled, _config.VirtualDevices, _config.UsbSerials, _config.UsbPort);

        Invalidate();
    }

    /// <summary>Drops the MSME connection and connects again at once, instead of waiting for the next attempt.</summary>
    public void ReconnectLink()
    {
        _appliedLinkKey = null;
        ApplyConfig();
        Link.RetryNow();
    }

    /// <summary>Forgets the pairing: MSME asks again (Allow / Deny) at the next connection.</summary>
    public void ForgetPairing()
    {
        _identity.Forget();
        ReconnectLink();
    }

    /// <summary>Uses another deck (the user picked another Stream Deck); the old one is closed.</summary>
    public void ReplaceDeck(IDeck deck)
    {
        ReleaseAll();
        var old = _deck;
        old.KeyChanged -= OnDeckKey;
        old.ConnectionChanged -= OnDeckConnection;
        old.Dispose();

        _deck = deck;
        deck.KeyChanged += OnDeckKey;
        deck.ConnectionChanged += OnDeckConnection;
        lock (_gate)
        {
            _deckNeedsAll = true;
            _invalidateAll = true;
        }

        if (_started)
        {
            deck.SetBrightness(_config.Brightness);
            deck.Start();
        }

        Bump();
        RequestRedraw();
    }

    // ---- profiles ---------------------------------------------------------------------------------------------------

    /// <summary>Reads the profiles from disk again and keeps (or picks) the active one.</summary>
    public void ReloadProfiles()
    {
        var loaded = _store.LoadAll().ToList();
        if (loaded.Count == 0)
        {
            loaded.Add(Templates.Dutch(InputTarget.MsmeLink, "Dutch cabinet (MSME)"));
        }

        Profile keep;
        bool switched;
        lock (_gate)
        {
            _profiles = loaded;
            keep = loaded.FirstOrDefault(p => SameName(p.Name, _config.ActiveProfile)) ?? loaded[0];
            switched = !SameName(_active.Name, keep.Name);
            if (!switched)
            {
                _active = keep;
                _invalidateAll = true;
            }
        }

        if (switched)
        {
            SetActive(keep);
        }
        else
        {
            Bump();
            RequestRedraw();
            ProfileChanged?.Invoke();
        }
    }

    /// <summary>Makes this profile the one on the deck. False when there is no profile of that name.</summary>
    public bool Activate(string name)
    {
        Profile? target;
        lock (_gate)
        {
            target = _profiles.FirstOrDefault(p => SameName(p.Name, name));
        }

        if (target is null)
        {
            Notice($"Profile '{name}' does not exist.");
            return false;
        }

        SetActive(target);
        return true;
    }

    /// <summary>
    /// Hands the engine an edited profile (the engine keeps it, so edit a copy and give that). <paramref name="replacing"/> is the
    /// old name when the profile was renamed. Does not touch the disk: see <see cref="Save"/>.
    /// </summary>
    public void Update(Profile edited, string? replacing = null)
    {
        edited.Normalize();
        string old = replacing ?? edited.Name;
        bool wasActive;
        lock (_gate)
        {
            var list = _profiles.ToList();
            int index = list.FindIndex(p => SameName(p.Name, old));
            if (index >= 0)
            {
                list[index] = edited;
            }
            else
            {
                list.Add(edited);
            }

            _profiles = [.. list.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];
            wasActive = SameName(_active.Name, old);
            if (wasActive)
            {
                _active = edited;
                _invalidateAll = true;
            }
        }

        if (wasActive)
        {
            _config.ActiveProfile = edited.Name;
            ConfigChanged?.Invoke();
        }

        Bump();
        RequestRedraw();
        ProfileChanged?.Invoke();
    }

    /// <summary>Saves the profile on disk (removing the old file when it was renamed) and gives it to the engine.</summary>
    public void Save(Profile edited, string? replacing = null)
    {
        edited.Normalize();
        _store.Save(edited);
        if (replacing is not null && !SameName(replacing, edited.Name))
        {
            _store.Delete(replacing);
        }

        Update(edited, replacing);
    }

    /// <summary>Removes a profile (never the last one); the deck moves to the next one when it was the active one.</summary>
    public bool Delete(string name)
    {
        Profile? next = null;
        bool wasActive;
        lock (_gate)
        {
            if (_profiles.Count <= 1 || _profiles.All(p => !SameName(p.Name, name)))
            {
                return false;
            }

            var list = _profiles.Where(p => !SameName(p.Name, name)).ToList();
            _profiles = list;
            wasActive = SameName(_active.Name, name);
            if (wasActive)
            {
                next = list[0];
            }
        }

        _store.Delete(name);
        if (next is not null)
        {
            SetActive(next);
        }
        else
        {
            Bump();
            ProfileChanged?.Invoke();
        }

        return true;
    }

    private void SetActive(Profile profile)
    {
        ReleaseAll();
        lock (_gate)
        {
            _active = profile;
            _invalidateAll = true;
        }

        _config.ActiveProfile = profile.Name;
        Log.Info($"Profile: {profile.Name}");
        Bump();
        RequestRedraw();
        ProfileChanged?.Invoke();
        ConfigChanged?.Invoke();
    }

    private void Cycle(int step)
    {
        var list = _profiles;
        if (list.Count < 2)
        {
            return;
        }

        int index = 0;
        for (int i = 0; i < list.Count; i++)
        {
            if (SameName(list[i].Name, _active.Name))
            {
                index = i;
                break;
            }
        }

        SetActive(list[(index + step + list.Count) % list.Count]);
    }

    private static bool SameName(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // ---- key presses ----------------------------------------------------------------------------------------------

    /// <summary>A deck key (or a click on the key in the window) went down or up.</summary>
    public void PressSlot(int slot, bool down)
    {
        if (slot is < 0 or >= Slots || _stopped)
        {
            return;
        }

        HeldInput? press = null;
        HeldInput? release = null;
        int pulseMs = 0;
        KeyActionKind utility = KeyActionKind.Default;
        string utilityTarget = "";

        lock (_gate)
        {
            var key = _active.Keys[slot];
            if (key is null || key.IsBlank)
            {
                _pressedVisual[slot] = false;
                return;
            }

            _pressedVisual[slot] = down;

            if (IsUtility(key.Action))
            {
                if (down)
                {
                    utility = key.Action;
                    utilityTarget = key.Action == KeyActionKind.MsmeAction ? key.LinkAction : key.TargetProfile;
                }
            }
            else
            {
                var held = _held[slot];
                var route = Resolve(key, _active);
                var input = new HeldInput(route, key.LinkButton, key.Key, key.Modifiers, key.Mode == PressMode.Toggle);
                switch (key.Mode)
                {
                    case PressMode.Hold:
                        if (down && held is null && route != PressRoute.None)
                        {
                            _held[slot] = press = input;
                        }
                        else if (!down && held is not null)
                        {
                            _held[slot] = null;
                            release = held;
                        }

                        break;

                    case PressMode.Pulse:
                        if (down && held is null && route != PressRoute.None)
                        {
                            _held[slot] = press = input;
                            pulseMs = key.PulseMs;
                        }

                        break;

                    case PressMode.Toggle:
                        if (down)
                        {
                            if (held is null && route != PressRoute.None)
                            {
                                _held[slot] = press = input;
                            }
                            else if (held is not null)
                            {
                                _held[slot] = null;
                                release = held;
                            }
                        }

                        break;
                }

                if (down && route == PressRoute.None && key.Action != KeyActionKind.None)
                {
                    Notice($"Key '{key.Label.Replace('\n', ' ')}' has nothing to press: give it an MSME button or a keyboard key.");
                }
            }
        }

        if (utility != KeyActionKind.Default)
        {
            RunUtility(utility, utilityTarget);
        }

        if (press is not null)
        {
            if (!SendDown(press))
            {
                lock (_gate)
                {
                    if (ReferenceEquals(_held[slot], press))
                    {
                        _held[slot] = null;
                    }
                }
            }
            else if (pulseMs > 0)
            {
                _ = Task.Run(async () =>
                {
                    await Task.Delay(pulseMs).ConfigureAwait(false);
                    ReleaseHeld(slot, press);
                });
            }
        }

        if (release is not null)
        {
            SendUp(release);
        }

        Bump();
        RequestRedraw();
    }

    private static bool IsUtility(KeyActionKind action) =>
        action is KeyActionKind.NextProfile or KeyActionKind.PreviousProfile or KeyActionKind.SwitchProfile
            or KeyActionKind.BrightnessUp or KeyActionKind.BrightnessDown or KeyActionKind.LampTest or KeyActionKind.MsmeAction;

    private void RunUtility(KeyActionKind action, string target)
    {
        switch (action)
        {
            case KeyActionKind.NextProfile:
                Cycle(+1);
                break;
            case KeyActionKind.PreviousProfile:
                Cycle(-1);
                break;
            case KeyActionKind.SwitchProfile:
                Activate(target);
                break;
            case KeyActionKind.BrightnessUp:
                SetBrightness(_config.Brightness + 10);
                break;
            case KeyActionKind.BrightnessDown:
                SetBrightness(_config.Brightness - 10);
                break;
            case KeyActionKind.LampTest:
                _ = LampTestAsync();
                break;
            case KeyActionKind.MsmeAction:
                if (!Link.DoAction(target))
                {
                    Notice($"'{target}' not sent: not connected to MSME ({Link.Status}).");
                }

                break;
        }
    }

    /// <summary>What a key press does for this key in this profile.</summary>
    public PressRoute Resolve(KeyDef key, Profile profile)
    {
        bool hasKey = key.Key.Length > 0 && KeyTable.IsKnown(key.Key);
        bool hasButton = key.LinkButton >= 0;

        switch (key.Action)
        {
            case KeyActionKind.None:
                return PressRoute.None;
            case KeyActionKind.Keyboard:
                return hasKey ? PressRoute.Keyboard : PressRoute.None;
            case KeyActionKind.PanelButton:
                return hasButton ? PressRoute.Link : PressRoute.None;
        }

        if (profile.Target == InputTarget.MsmeLink)
        {
            if (hasButton)
            {
                // No MSME Link (switched off, or down with the fallback on) and a key to type instead: MSME reads its buttons from
                // the keyboard; the lamps then come over the virtual USB PacDrives (if those are on).
                bool linkUnused = !_config.LinkEnabled || (!Link.IsConnected && _config.KeyboardWhenLinkDown);
                return linkUnused && hasKey ? PressRoute.Keyboard : PressRoute.Link;
            }

            return hasKey ? PressRoute.Keyboard : PressRoute.None;
        }

        return hasKey ? PressRoute.Keyboard : hasButton ? PressRoute.Link : PressRoute.None;
    }

    private bool SendDown(HeldInput input)
    {
        switch (input.Route)
        {
            case PressRoute.Link:
                if (!Link.Press(input.Button))
                {
                    Interlocked.Increment(ref _blocked);
                    Notice($"Button {input.Button} not sent: not connected to MSME ({Link.Status}).");
                    return false;
                }

                Interlocked.Increment(ref _linkPresses);
                return true;

            case PressRoute.Keyboard:
                if (!AllowKeyboard(out string reason))
                {
                    Interlocked.Increment(ref _blocked);
                    Notice($"Key {KeyTable.Describe(input.Key, input.Modifiers)} not typed: {reason}.");
                    return false;
                }

                if (!_keys.KeyDown(input.Key, input.Modifiers))
                {
                    Interlocked.Increment(ref _blocked);
                    Notice($"Key {KeyTable.Describe(input.Key, input.Modifiers)} could not be typed (Windows refused it).");
                    return false;
                }

                Interlocked.Increment(ref _keysTyped);
                return true;
        }

        return false;
    }

    private void SendUp(HeldInput input)
    {
        try
        {
            if (input.Route == PressRoute.Link)
            {
                Link.Release(input.Button);
            }
            else if (input.Route == PressRoute.Keyboard)
            {
                _keys.KeyUp(input.Key, input.Modifiers);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Releasing a key failed", ex);
        }
    }

    private void ReleaseHeld(int slot, HeldInput input)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_held[slot], input))
            {
                return;
            }

            _held[slot] = null;
        }

        SendUp(input);
        Bump();
        RequestRedraw();
    }

    /// <summary>Lets go of everything that is held down (profile switch, deck unplugged, program closing): no key may stay pressed.</summary>
    public void ReleaseAll()
    {
        var release = new List<HeldInput>();
        lock (_gate)
        {
            for (int i = 0; i < Slots; i++)
            {
                if (_held[i] is { } held)
                {
                    release.Add(held);
                    _held[i] = null;
                }

                _pressedVisual[i] = false;
            }
        }

        foreach (var input in release)
        {
            SendUp(input);
        }

        if (release.Count > 0)
        {
            Log.Info($"Released {release.Count} held key(s)");
        }
    }

    /// <summary>
    /// Keys are only typed while MFME or MSME (or what <see cref="AppConfig.KeyTargets"/> says) is the active window, so a stray
    /// press can never type into a mail or a document.
    /// </summary>
    private bool AllowKeyboard(out string reason)
    {
        reason = "";
        if (!_config.OnlySendKeysToTargets)
        {
            return true;
        }

        var foreground = _foregroundSource();
        if (foreground is null)
        {
            reason = "there is no active window";
            return false;
        }

        if (foreground.ProcessId == Environment.ProcessId)
        {
            reason = "Virtual PacDrive itself is the active window - click the emulator first";
            return false;
        }

        if (!foreground.MatchesAny(_config.KeyTargets))
        {
            reason = $"the active window ({foreground.ProcessName}: \"{foreground.Title}\") is not one of: {_config.KeyTargets}";
            return false;
        }

        if (foreground.IsElevated && !Win32.IsSelfElevated())
        {
            reason = $"{foreground.ProcessName} runs as administrator; start Virtual PacDrive as administrator too";
            return false;
        }

        return true;
    }

    /// <summary>Says something to the user (shown in the window's status bar and written to the log).</summary>
    public void Notice(string text)
    {
        LastNotice = text;
        long now = Environment.TickCount64;
        if (text != _lastNoticeLogged || now - _lastNoticeLoggedAt > 5000)
        {
            _lastNoticeLogged = text;
            _lastNoticeLoggedAt = now;
            Log.Warn(text);
        }

        Bump();
    }

    // ---- brightness and lamp test -------------------------------------------------------------------------------

    public void SetBrightness(int percent)
    {
        int value = Math.Clamp(percent, 5, 100);
        _config.Brightness = value;
        _deck.SetBrightness(value);
        LastNotice = $"Brightness {value}%";
        Bump();
        ConfigChanged?.Invoke();
    }

    /// <summary>Lights all keys, then runs a light along them: shows at a glance that the deck and the drawing work.</summary>
    public async Task LampTestAsync()
    {
        if (Interlocked.Exchange(ref _testing, 1) == 1)
        {
            return;
        }

        try
        {
            var all = Enumerable.Repeat(true, Slots).ToArray();
            await SetTest(all, 500).ConfigureAwait(false);
            await SetTest(new bool[Slots], 200).ConfigureAwait(false);
            for (int i = 0; i < Slots && !_stopped; i++)
            {
                var mask = new bool[Slots];
                mask[i] = true;
                await SetTest(mask, 40).ConfigureAwait(false);
            }

            await SetTest(all, 300).ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
            {
                _testMask = null;
            }

            Interlocked.Exchange(ref _testing, 0);
            Bump();
            RequestRedraw();
        }
    }

    private async Task SetTest(bool[] mask, int milliseconds)
    {
        lock (_gate)
        {
            _testMask = mask;
        }

        Bump();
        RequestRedraw();
        await Task.Delay(milliseconds).ConfigureAwait(false);
    }

    // ---- events from the outside ----------------------------------------------------------------------------------

    private void OnDeckKey(int deckKey, bool down)
    {
        int slot = SlotOfDeckKey(deckKey);
        if (slot >= 0)
        {
            try
            {
                PressSlot(slot, down);
            }
            catch (Exception ex)
            {
                Log.Error("Handling a key press failed", ex);
            }
        }
    }

    private void OnDeckConnection()
    {
        if (_deck.IsConnected)
        {
            _deck.SetBrightness(_config.Brightness);
            lock (_gate)
            {
                _deckNeedsAll = true;
            }

            RequestRedraw();
        }
        else
        {
            // The deck cannot say "key released" any more.
            ReleaseAll();
        }

        Bump();
    }

    private void OnLinkStatus(LinkStatus status, string detail)
    {
        if (status != LinkStatus.Connected)
        {
            // MSME lets go of what this program held when the connection ends; the deck must not think it still holds it.
            ReleaseAll();
        }

        Bump();
        RequestRedraw();
    }

    private void OnLinkLamps(IReadOnlyList<KeyValuePair<int, int>> changed)
    {
        Bump();
        RequestRedraw();
    }

    private void OnLinkState(LinkMachineState state)
    {
        Bump();
    }

    // MSME loaded another machine (or edited the layout): ask for the pictures, and follow it with the right profile.
    private void OnLinkGame(LinkGame game)
    {
        lock (_gate)
        {
            _art.Clear();
            _invalidateAll = true;
        }

        if (game.Loaded)
        {
            if (_config.LinkPictures)
            {
                foreach (var button in game.Buttons.Where(b => b.HasImage && b.Visible && !b.Checkbox))
                {
                    Link.RequestArt(button.Id);
                }
            }

            if (_config.LinkAutoProfile)
            {
                try
                {
                    FollowGame(game);
                }
                catch (Exception ex)
                {
                    Log.Error("Making a profile for the MSME machine failed", ex);
                }
            }
        }

        Bump();
        RequestRedraw();
    }

    private void OnLinkArt(LinkButtonArt art)
    {
        var decoded = KeyArt.From(art);       // decoding takes a moment: not under the lock
        lock (_gate)
        {
            if (decoded is null)
            {
                _art.Remove(art.Id);
            }
            else
            {
                _art[art.Id] = decoded;
            }

            _invalidateAll = true;
        }

        Bump();
        RequestRedraw();
    }

    /// <summary>Switches to the profile made for this machine; makes (and saves) one when there is none yet.</summary>
    private void FollowGame(LinkGame game)
    {
        Profile? profile;
        lock (_gate)
        {
            profile = _profiles.FirstOrDefault(p => SameName(p.LinkGame, game.Name));
        }

        if (profile is null)
        {
            profile = LinkProfiles.FromGame(game, Link);
            string name = profile.Name;
            lock (_gate)
            {
                for (int i = 2; _profiles.Any(p => SameName(p.Name, profile.Name)); i++)
                {
                    profile.Name = $"{name} ({i})";
                }
            }

            Save(profile);
            Log.Info($"Made profile '{profile.Name}' for MSME machine '{game.Name}'");
        }

        if (!SameName(_active.Name, profile.Name))
        {
            Activate(profile.Name);
        }
    }

    private void OnUsb()
    {
        Bump();
        RequestRedraw();
    }

    private void OnShared(SharedSnapshot snapshot)
    {
        _mfme = snapshot;
        Bump();
        RequestRedraw();
    }

    private void OnForeground(ForegroundInfo? foreground)
    {
        Bump();
        if (!_config.AutoSwitchProfiles || foreground is null || foreground.ProcessId == Environment.ProcessId)
        {
            return;
        }

        // MSME is in front and the deck already shows the machine it has loaded: the old "MSME" profiles must not take over.
        if (Link.IsConnected && _active.LinkGame.Length > 0 && SameName(_active.LinkGame, Link.Game.Name)
            && foreground.ProcessName.Contains("msme", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        Profile? match;
        lock (_gate)
        {
            var matches = _profiles.Where(p => p.Matches(foreground.Title, foreground.ProcessName)).ToList();
            if (matches.Count == 0)
            {
                return;
            }

            // The most specific profile wins: "MFME + a machine's name" over "MFME".
            int best = matches.Max(Specificity);
            if (_active.Matches(foreground.Title, foreground.ProcessName) && Specificity(_active) >= best)
            {
                return;
            }

            match = matches.First(p => Specificity(p) == best);
        }

        Log.Info($"Window \"{foreground.Title}\" ({foreground.ProcessName}) -> profile {match.Name}");
        SetActive(match);
    }

    private static int Specificity(Profile p) =>
        (p.MatchTitle.Trim().Length > 0 ? 1 : 0) + (p.MatchProcess.Trim().Length > 0 ? 1 : 0);

    // ---- drawing ----------------------------------------------------------------------------------------------------

    private void Bump() => Interlocked.Increment(ref _version);

    /// <summary>Draw everything again (and write it to the deck).</summary>
    public void Invalidate()
    {
        lock (_gate)
        {
            _invalidateAll = true;
        }

        RequestRedraw();
    }

    private void RequestRedraw()
    {
        if (Interlocked.Exchange(ref _redrawPending, 1) == 0)
        {
            try
            {
                _wake.Release();
            }
            catch (SemaphoreFullException)
            {
                // Already woken.
            }
            catch (ObjectDisposedException)
            {
                // Closing down.
            }
        }
    }

    private async Task RenderLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await _wake.WaitAsync(token).ConfigureAwait(false);

                // Several changes arrive together (a whole MFME lamp row): draw them in one go.
                await Task.Delay(8, token).ConfigureAwait(false);
                Interlocked.Exchange(ref _redrawPending, 0);
                Flush();
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                Log.Error("Drawing the keys failed", ex);
                try
                {
                    await Task.Delay(250, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    /// <summary>Draws what changed since the last time and sends it to the deck. Called by the engine's own loop; tests call it directly.</summary>
    public void Flush()
    {
        lock (_renderGate)
        {
            bool all;
            bool writeAll;
            Profile profile;
            var lit = new bool[Slots];
            var pressed = new bool[Slots];
            var arts = new KeyArt?[Slots];
            lock (_gate)
            {
                all = _invalidateAll;
                _invalidateAll = false;
                writeAll = _deckNeedsAll && _deck.IsConnected;
                if (writeAll)
                {
                    _deckNeedsAll = false;
                }

                profile = _active;
                for (int i = 0; i < Slots; i++)
                {
                    lit[i] = ComputeLit(i);
                    pressed[i] = _pressedVisual[i] || _held[i] is { Latched: true };
                    if (profile.Keys[i] is { ShowPicture: true, LinkButton: >= 0 } pictured && _art.TryGetValue(pictured.LinkButton, out var art))
                    {
                        arts[i] = art;
                    }
                }
            }

            int size = _deck.IsConnected && _deck.KeySize > 0 ? _deck.KeySize : 96;
            var options = new RenderOptions(size, _config.ShowChannelNumbers);
            if (size != _lastSize || options.ShowChannel != _lastShowChannel)
            {
                all = true;
                _lastSize = size;
                _lastShowChannel = options.ShowChannel;
            }

            for (int slot = 0; slot < Slots; slot++)
            {
                var state = (lit[slot], pressed[slot]);
                var existing = _images[slot];
                if (!all && existing is not null && _drawn[slot] == state)
                {
                    if (writeAll)
                    {
                        WriteToDeck(slot, existing);
                    }

                    continue;
                }

                var image = KeyRenderer.Render(profile.Keys[slot], lit[slot], pressed[slot], options, arts[slot]);
                bool changed = !image.SamePixels(existing);
                _images[slot] = image;
                _drawn[slot] = state;
                if (changed || writeAll)
                {
                    WriteToDeck(slot, image);
                }
            }

            Bump();
        }
    }

    private void WriteToDeck(int slot, KeyImage image)
    {
        int deckKey = DeckKeyOfSlot(slot);
        if (deckKey >= 0)
        {
            _deck.SetKeyImage(deckKey, image);
        }
    }

    // Must be called with _gate held.
    private bool ComputeLit(int slot)
    {
        if (_testMask is { } test)
        {
            return test[slot];
        }

        if (_previewLit)
        {
            return true;
        }

        var key = _active.Keys[slot];
        if (key is null)
        {
            return false;
        }

        switch (key.Lamp)
        {
            case LampMode.AlwaysOn:
                return true;
            case LampMode.AlwaysOff:
                return false;
        }

        bool lit = (key.LinkLamp >= 0 && Link.LampValue(key.LinkLamp) >= LinkLitThreshold)
                   || (key.Channel is >= 0 and < 256 && (_mfme.IsLit(key.Channel / 16, key.Channel % 16) || UsbLit(key.Channel)));
        return key.InvertLamp ? !lit : lit;
    }

    // ---- slot <-> deck key (the profile is 8 x 4; a smaller deck shows its top left corner) -------------------------

    private int SlotOfDeckKey(int deckKey)
    {
        int columns = Math.Max(1, _deck.Columns);
        if (deckKey < 0)
        {
            return -1;
        }

        int column = deckKey % columns;
        int row = deckKey / columns;
        return column >= Profile.Columns || row >= Profile.Rows ? -1 : row * Profile.Columns + column;
    }

    private int DeckKeyOfSlot(int slot)
    {
        int columns = Math.Max(1, _deck.Columns);
        int column = slot % Profile.Columns;
        int row = slot / Profile.Columns;
        if (column >= columns)
        {
            return -1;
        }

        int deckKey = row * columns + column;
        return deckKey < _deck.KeyCount ? deckKey : -1;
    }

    // ---- shutdown ---------------------------------------------------------------------------------------------------

    public void Dispose()
    {
        if (_stopped)
        {
            return;
        }

        ReleaseAll();
        _stopped = true;
        _cts?.Cancel();

        _deck.KeyChanged -= OnDeckKey;
        _deck.ConnectionChanged -= OnDeckConnection;
        Link.StatusChanged -= OnLinkStatus;
        Link.LampsChanged -= OnLinkLamps;
        Link.StateChanged -= OnLinkState;
        Link.GameChanged -= OnLinkGame;
        Link.ArtArrived -= OnLinkArt;
        if (Shared is not null)
        {
            Shared.Changed -= OnShared;
        }

        if (Usb is not null)
        {
            Usb.Changed -= OnUsb;
        }

        _watcher.Changed -= OnForeground;
        _watcher.Dispose();
        Link.Dispose();
        Shared?.Dispose();
        Usb?.Dispose();
        _deck.Dispose();
        _cts?.Dispose();
    }
}
