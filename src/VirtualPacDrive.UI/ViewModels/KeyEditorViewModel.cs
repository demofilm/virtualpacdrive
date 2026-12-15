using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Avalonia.Media;
using VirtualPacDrive.Core.Engine;
using VirtualPacDrive.Core.Input;
using VirtualPacDrive.Core.Link;
using VirtualPacDrive.Core.Model;
using VirtualPacDrive.UI.Localization;

namespace VirtualPacDrive.UI.ViewModels;

/// <summary>
/// The panel next to the deck where one key is changed: its name, colour, key, channel and lamp. Every change goes straight to
/// the profile (and so to the deck); nothing has to be confirmed.
/// </summary>
public sealed class KeyEditorViewModel : ObservableObject
{
    /// <summary>The order of the "when pressed" list in the window (the order of <see cref="KeyActionKind"/>).</summary>
    public static readonly KeyActionKind[] Actions = Enum.GetValues<KeyActionKind>();

    private readonly DeckViewModel _deck;
    private bool _loading;
    private int _slot;
    private bool _hasKey;
    private string _label = "";
    private string _colorHex = Presets.Yellow;
    private bool _colorValid = true;
    private string _textColorHex = "";
    private bool _textColorValid = true;
    private double _dim = 20;
    private decimal? _channel = -1;
    private decimal? _linkButton = -1;
    private decimal? _linkLamp = -1;
    private int _linkActionIndex;
    private bool _showPicture;
    private string _keyName = "";
    private bool _ctrl;
    private bool _alt;
    private bool _shift;
    private int _actionIndex;
    private string _targetProfile = "";
    private int _modeIndex;
    private decimal? _pulseMs = 60;
    private int _lampIndex;
    private bool _invert;
    private string _route = "";
    private string _captureHint = "";
    private bool _picking;
    private string _pickHex = "";
    private string _lastRouteState = "";

    public KeyEditorViewModel(DeckViewModel deck)
    {
        _deck = deck;
        Swatches = [.. Presets.Colors.Select(c => new ColorSwatch(c.Name, c.Hex, new RelayCommand(() => ColorHex = c.Hex)))];
        PresetChips = [.. Presets.Buttons.Select(b => new PresetChip(b, new RelayCommand(() => ApplyPreset(b))))];
        CreateKeyCommand = new RelayCommand(CreateKey);
        ClearKeyCommand = new RelayCommand(() =>
        {
            _deck.EditProfile(p => p.Keys[_slot] = null);
            Load(_slot);
        });
        ClearKeyboardKeyCommand = new RelayCommand(() => { KeyName = ""; Ctrl = Alt = Shift = false; });
        CopyKeyCommand = new RelayCommand(() => _deck.CopyKey(_slot), () => _hasKey);
        PasteKeyCommand = new RelayCommand(() => _deck.PasteKey(_slot), () => _deck.HasCopiedKey);
        TestPressCommand = new AsyncCommand(() => _deck.TestPressAsync(_slot), () => _hasKey);
        MoveCommand = new RelayCommand(p => _deck.MoveKey(_slot, p as string ?? ""));
        PickColorCommand = new RelayCommand(StartPick);
        ApplyPickCommand = new RelayCommand(ApplyPick);
        CancelPickCommand = new RelayCommand(CancelPick);
        UseTextColorAutoCommand = new RelayCommand(() => TextColorHex = "");
    }

    // ---- lists the window shows ----------------------------------------------------------------------------------

    public IReadOnlyList<ColorSwatch> Swatches { get; }

    public IReadOnlyList<PresetChip> PresetChips { get; }

    /// <summary>Colours already on this profile's keys, so a new key can get exactly the same one.</summary>
    public ObservableCollection<ColorSwatch> UsedColors { get; } = [];

    public ObservableCollection<string> ProfileNames => _deck.ProfileNames;

    public ICommand CreateKeyCommand { get; }

    public ICommand ClearKeyCommand { get; }

    public ICommand ClearKeyboardKeyCommand { get; }

    public ICommand CopyKeyCommand { get; }

    public ICommand PasteKeyCommand { get; }

    public ICommand TestPressCommand { get; }

    public ICommand MoveCommand { get; }

    public ICommand PickColorCommand { get; }

    public ICommand ApplyPickCommand { get; }

    public ICommand CancelPickCommand { get; }

    public ICommand UseTextColorAutoCommand { get; }

    // ---- the key being edited ----------------------------------------------------------------------------------------

    public int Slot => _slot;

    public bool HasKey
    {
        get => _hasKey;
        private set
        {
            if (Set(ref _hasKey, value))
            {
                Raise(nameof(NoKey));
                (CopyKeyCommand as RelayCommand)?.RaiseCanExecuteChanged();
            }
        }
    }

    public bool NoKey => !_hasKey;

    public string Title => Loc.F("editor.title", _slot + 1, _slot / Profile.Columns + 1, _slot % Profile.Columns + 1);

    public string Label
    {
        get => _label;
        set => Apply(ref _label, (value ?? "").Replace("\r\n", "\n").Replace('\r', '\n'), (k, v) => k.Label = v, "label");
    }

    public string ColorHex
    {
        get => _colorHex;
        set
        {
            value ??= "";
            if (_colorHex == value)
            {
                return;
            }

            _colorHex = value;
            Raise();
            bool valid = Rgb.TryParse(value, out var color);
            ColorValid = valid;
            if (valid && !_loading)
            {
                string hex = color.ToHex();
                _deck.EditKey(_slot, k => k.Color = hex, "color");
                Raise(nameof(ColorBrush));
                Raise(nameof(ColorTextBrush));
                AfterEdit();
            }
            else
            {
                Raise(nameof(ColorBrush));
            }
        }
    }

    public bool ColorValid
    {
        get => _colorValid;
        private set => Set(ref _colorValid, value);
    }

    public IBrush ColorBrush => UiColors.Brush(Rgb.TryParse(_colorHex, out var c) ? c.ToHex() : Presets.Yellow);

    public IBrush ColorTextBrush => UiColors.TextOn(Rgb.TryParse(_colorHex, out var c) ? c.ToHex() : Presets.Yellow);

    /// <summary>Empty = the program picks black or white, whichever reads better.</summary>
    public string TextColorHex
    {
        get => _textColorHex;
        set
        {
            value ??= "";
            if (_textColorHex == value)
            {
                return;
            }

            _textColorHex = value;
            Raise();
            bool valid = value.Trim().Length == 0 || Rgb.TryParse(value, out _);
            TextColorValid = valid;
            if (valid && !_loading)
            {
                string hex = value.Trim().Length == 0 ? "" : Rgb.Parse(value, Rgb.Black).ToHex();
                _deck.EditKey(_slot, k => k.TextColor = hex, "textcolor");
                AfterEdit();
            }
        }
    }

    public bool TextColorValid
    {
        get => _textColorValid;
        private set => Set(ref _textColorValid, value);
    }

    public double Dim
    {
        get => _dim;
        set => Apply(ref _dim, Math.Clamp(Math.Round(value), 0, 100), (k, v) => k.Dim = (int)v, "dim");
    }

    public string DimText => Loc.F("editor.dim.value", (int)_dim);

    public decimal? Channel
    {
        get => _channel;
        set => Apply(ref _channel, value ?? -1, (k, v) => k.Channel = (int)Math.Clamp(v ?? -1, -1, 255), "channel");
    }

    /// <summary>MSME's own number for the button (MSME Link), -1 = none.</summary>
    public decimal? LinkButton
    {
        get => _linkButton;
        set
        {
            if (Apply(ref _linkButton, value ?? -1, (k, v) => k.LinkButton = (int)Math.Clamp(v ?? -1, -1, 9999), "linkbutton"))
            {
                Raise(nameof(ShowPictureOption));
            }
        }
    }

    /// <summary>The number of the lamp (MSME Link) that lights the key, -1 = none.</summary>
    public decimal? LinkLamp
    {
        get => _linkLamp;
        set => Apply(ref _linkLamp, value ?? -1, (k, v) => k.LinkLamp = (int)Math.Clamp(v ?? -1, -1, 9999), "linklamp");
    }

    /// <summary>The names MSME Link knows for "do this" keys, in the order of the list in the window.</summary>
    public static readonly string[] LinkActions = ["togglePause", "pause", "resume", "toggleMute", "mute", "unmute", "quickSave", "quickLoad"];

    public int LinkActionIndex
    {
        get => _linkActionIndex;
        set => Apply(ref _linkActionIndex, Math.Clamp(value, 0, LinkActions.Length - 1), (k, v) => k.LinkAction = LinkActions[v], "linkaction");
    }

    public bool ShowPicture
    {
        get => _showPicture;
        set => Apply(ref _showPicture, value, (k, v) => k.ShowPicture = v, "picture");
    }

    /// <summary>Only a key that presses an MSME button can show that button's picture.</summary>
    public bool ShowPictureOption => (int)(_linkButton ?? -1) >= 0;

    public bool ShowLinkButton => Action is KeyActionKind.Default or KeyActionKind.PanelButton;

    public bool ShowLinkAction => Action == KeyActionKind.MsmeAction;

    public string ChannelHint
    {
        get
        {
            int channel = (int)(_channel ?? -1);
            return channel < 0
                ? Loc.T("editor.channel.none")
                : Loc.F("editor.channel.hint", channel, channel / 16 + 1, channel % 16);
        }
    }

    public string KeyName
    {
        get => _keyName;
        set
        {
            if (Apply(ref _keyName, value ?? "", (k, v) => k.Key = v, "key"))
            {
                Raise(nameof(KeyDisplay));
            }
        }
    }

    public string KeyDisplay => _keyName.Length == 0 ? "" : KeyTable.DisplayName(_keyName);

    public bool Ctrl
    {
        get => _ctrl;
        set => Apply(ref _ctrl, value, (k, v) => k.Modifiers = With(k.Modifiers, KeyModifiers.Ctrl, v), "ctrl");
    }

    public bool Alt
    {
        get => _alt;
        set => Apply(ref _alt, value, (k, v) => k.Modifiers = With(k.Modifiers, KeyModifiers.Alt, v), "alt");
    }

    public bool Shift
    {
        get => _shift;
        set => Apply(ref _shift, value, (k, v) => k.Modifiers = With(k.Modifiers, KeyModifiers.Shift, v), "shift");
    }

    /// <summary>What the capture box says while it waits for a key, or why the last key was refused.</summary>
    public string CaptureHint
    {
        get => _captureHint;
        private set => Set(ref _captureHint, value);
    }

    public bool MsmeKeyWarning =>
        _hasKey && _keyName.Length > 0 && _deck.Engine.ActiveProfile.Target == InputTarget.MsmeLink
        && (int)(_channel ?? -1) >= 0 && !MsmeFiles.IsKeyMsmeCanUse(_keyName);

    public int ActionIndex
    {
        get => _actionIndex;
        set
        {
            if (Apply(ref _actionIndex, Math.Clamp(value, 0, Actions.Length - 1), (k, v) => k.Action = Actions[v], "action"))
            {
                Raise(nameof(ShowPressSettings));
                Raise(nameof(ShowTargetProfile));
                Raise(nameof(ShowKeyboardKey));
                Raise(nameof(ShowChannel));
                Raise(nameof(ShowLinkButton));
                Raise(nameof(ShowLinkAction));
                Raise(nameof(ActionHelp));
            }
        }
    }

    public KeyActionKind Action => Actions[Math.Clamp(_actionIndex, 0, Actions.Length - 1)];

    /// <summary>Panel button / keyboard key / press mode make sense (not for "next profile" and the like).</summary>
    public bool ShowPressSettings => Action is KeyActionKind.Default or KeyActionKind.Keyboard or KeyActionKind.PanelButton;

    public bool ShowKeyboardKey => Action is KeyActionKind.Default or KeyActionKind.Keyboard;

    public bool ShowChannel => Action is not (KeyActionKind.Keyboard or KeyActionKind.NextProfile or KeyActionKind.PreviousProfile
        or KeyActionKind.SwitchProfile or KeyActionKind.BrightnessUp or KeyActionKind.BrightnessDown or KeyActionKind.LampTest
        or KeyActionKind.MsmeAction);

    public bool ShowTargetProfile => Action == KeyActionKind.SwitchProfile;

    public string ActionHelp => Loc.T($"editor.action.help.{(int)Action}");

    public string TargetProfile
    {
        get => _targetProfile;
        set => Apply(ref _targetProfile, value ?? "", (k, v) => k.TargetProfile = v, "target");
    }

    public int ModeIndex
    {
        get => _modeIndex;
        set
        {
            if (Apply(ref _modeIndex, Math.Clamp(value, 0, 2), (k, v) => k.Mode = (PressMode)v, "mode"))
            {
                Raise(nameof(ShowPulse));
                Raise(nameof(ModeHelp));
            }
        }
    }

    public bool ShowPulse => _modeIndex == (int)PressMode.Pulse;

    public string ModeHelp => Loc.T($"editor.mode.help.{_modeIndex}");

    public decimal? PulseMs
    {
        get => _pulseMs;
        set => Apply(ref _pulseMs, value ?? 60, (k, v) => k.PulseMs = (int)Math.Clamp(v ?? 60, 10, 5000), "pulse");
    }

    public int LampIndex
    {
        get => _lampIndex;
        set
        {
            if (Apply(ref _lampIndex, Math.Clamp(value, 0, 2), (k, v) => k.Lamp = (LampMode)v, "lamp"))
            {
                Raise(nameof(ShowInvert));
            }
        }
    }

    public bool ShowInvert => _lampIndex == (int)LampMode.Follow;

    public bool Invert
    {
        get => _invert;
        set => Apply(ref _invert, value, (k, v) => k.InvertLamp = v, "invert");
    }

    /// <summary>"Pressing this key sends button 12 to MSME" - what will really happen, in words.</summary>
    public string RouteText
    {
        get => _route;
        private set => Set(ref _route, value);
    }

    // ---- eyedropper ----------------------------------------------------------------------------------------------------

    public bool Picking
    {
        get => _picking;
        private set => Set(ref _picking, value);
    }

    public string PickHex
    {
        get => _pickHex;
        private set
        {
            if (Set(ref _pickHex, value))
            {
                Raise(nameof(PickBrush));
            }
        }
    }

    public IBrush PickBrush => UiColors.Brush(_pickHex.Length > 0 ? _pickHex : "#000000");

    // ---- loading and writing back ------------------------------------------------------------------------------------

    /// <summary>Shows the key in this slot of the active profile.</summary>
    public void Load(int slot)
    {
        _slot = Math.Clamp(slot, 0, Profile.SlotCount - 1);
        var key = _deck.Engine.ActiveProfile.Keys[_slot];
        _loading = true;
        try
        {
            var k = key ?? new KeyDef();
            HasKey = key is not null;
            Label = k.Label;
            ColorHex = Rgb.TryParse(k.Color, out var c) ? c.ToHex() : Presets.Yellow;
            TextColorHex = k.TextColor;
            Dim = k.Dim;
            Channel = k.Channel;
            LinkButton = k.LinkButton;
            LinkLamp = k.LinkLamp;
            LinkActionIndex = Math.Max(0, Array.IndexOf(LinkActions, k.LinkAction));
            ShowPicture = k.ShowPicture;
            KeyName = k.Key;
            Ctrl = k.Modifiers.HasFlag(KeyModifiers.Ctrl);
            Alt = k.Modifiers.HasFlag(KeyModifiers.Alt);
            Shift = k.Modifiers.HasFlag(KeyModifiers.Shift);
            ActionIndex = Array.IndexOf(Actions, k.Action);
            TargetProfile = k.TargetProfile;
            ModeIndex = (int)k.Mode;
            PulseMs = k.PulseMs;
            LampIndex = (int)k.Lamp;
            Invert = k.InvertLamp;
        }
        finally
        {
            _loading = false;
        }

        CaptureHint = "";
        RaiseAll();
        AfterEdit();
    }

    private bool Apply<T>(ref T field, T value, Action<KeyDef, T> write, string coalesce, [CallerMemberName] string? name = null)
    {
        if (!Set(ref field, value, name))
        {
            return false;
        }

        if (!_loading)
        {
            _deck.EditKey(_slot, k => write(k, value), coalesce);
            if (name == nameof(Dim))
            {
                Raise(nameof(DimText));
            }

            AfterEdit();
        }

        return true;
    }

    private void AfterEdit()
    {
        Raise(nameof(ChannelHint));
        Raise(nameof(MsmeKeyWarning));
        Raise(nameof(DimText));
        RefreshRoute(force: true);
        RebuildUsedColors();
        (PasteKeyCommand as RelayCommand)?.RaiseCanExecuteChanged();
    }

    private void RebuildUsedColors()
    {
        var wanted = _deck.Engine.ActiveProfile.Keys.OfType<KeyDef>()
            .Where(k => !k.IsBlank)
            .GroupBy(k => k.Color, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .Take(14)
            .ToList();

        if (UsedColors.Select(s => s.Hex).SequenceEqual(wanted, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        UsedColors.Clear();
        foreach (string hex in wanted)
        {
            string chosen = hex;
            UsedColors.Add(new ColorSwatch(Loc.T("editor.color.used"), hex, new RelayCommand(() => ColorHex = chosen)));
        }

        Raise(nameof(HasUsedColors));
    }

    public bool HasUsedColors => UsedColors.Count > 0;

    private void RefreshRoute(bool force = false)
    {
        var engine = _deck.Engine;
        var profile = engine.ActiveProfile;
        var key = _slot < profile.Keys.Count ? profile.Keys[_slot] : null;

        // The way a press goes depends on whether MSME is connected: look again when that changes.
        string state = $"{engine.Link.IsConnected}|{_slot}";
        if (!force && state == _lastRouteState)
        {
            return;
        }

        _lastRouteState = state;
        if (key is null)
        {
            RouteText = "";
            return;
        }

        RouteText = key.Action switch
        {
            KeyActionKind.None => Loc.T("editor.route.nothing"),
            KeyActionKind.NextProfile or KeyActionKind.PreviousProfile or KeyActionKind.SwitchProfile
                or KeyActionKind.BrightnessUp or KeyActionKind.BrightnessDown or KeyActionKind.LampTest => Loc.T("editor.route.utility"),
            KeyActionKind.MsmeAction => Loc.F("editor.route.msmeaction", key.LinkAction),
            _ => engine.Resolve(key, profile) switch
            {
                PressRoute.Link => Loc.F("editor.route.link", key.LinkButton),
                PressRoute.Keyboard when profile.Target == InputTarget.MsmeLink && key.LinkButton >= 0 && key.Action == KeyActionKind.Default
                    => Loc.F("editor.route.keyboardfallback", KeyTable.Describe(key.Key, key.Modifiers)),
                PressRoute.Keyboard => Loc.F("editor.route.keyboard", KeyTable.Describe(key.Key, key.Modifiers)),
                _ => Loc.T("editor.route.none"),
            },
        };
    }

    /// <summary>Called by the window's timer.</summary>
    public void Tick()
    {
        RefreshRoute();
        if (_picking)
        {
            var color = _deck.Platform.ColorUnderCursor();
            if (color is { } c)
            {
                PickHex = c.ToHex();
            }
        }
    }

    /// <summary>The language or the profile's target changed: every text may read differently.</summary>
    public void RefreshTexts()
    {
        RaiseAll();
        _lastRouteState = "";
        RefreshRoute(force: true);
        RebuildUsedColors();
    }

    // ---- actions ----------------------------------------------------------------------------------------------------------

    private void CreateKey()
    {
        _deck.EditKey(_slot, k =>
        {
            k.Label = Loc.T("editor.newkey");
            k.Color = Presets.Yellow;
        });
        Load(_slot);
    }

    private void ApplyPreset(ButtonPreset preset)
    {
        _deck.EditKey(_slot, k =>
        {
            k.Label = preset.Label;
            k.Color = preset.Color;
            if (preset.Key.Length > 0)
            {
                k.Key = preset.Key;
                k.Modifiers = KeyModifiers.None;
            }
        });
        Load(_slot);
    }

    /// <summary>
    /// A key was pressed in the capture box. True when it was taken (so the window must not use it for anything else).
    /// <paramref name="key"/> is the Avalonia key, <paramref name="modifiers"/> what was held with it.
    /// </summary>
    public bool Capture(Avalonia.Input.Key key, Avalonia.Input.KeyModifiers modifiers)
    {
        if (key is Avalonia.Input.Key.LeftShift or Avalonia.Input.Key.RightShift or Avalonia.Input.Key.LeftCtrl or Avalonia.Input.Key.RightCtrl
            or Avalonia.Input.Key.LeftAlt or Avalonia.Input.Key.RightAlt or Avalonia.Input.Key.LWin or Avalonia.Input.Key.RWin
            or Avalonia.Input.Key.None)
        {
            return true;    // wait for the real key
        }

        string name = key.ToString();
        if (!KeyTable.IsKnown(name))
        {
            CaptureHint = Loc.F("editor.key.unknown", name);
            return true;
        }

        CaptureHint = "";
        _loading = true;
        try
        {
            Ctrl = modifiers.HasFlag(Avalonia.Input.KeyModifiers.Control);
            Alt = modifiers.HasFlag(Avalonia.Input.KeyModifiers.Alt);
            Shift = modifiers.HasFlag(Avalonia.Input.KeyModifiers.Shift);
        }
        finally
        {
            _loading = false;
        }

        // One edit for the whole combination.
        string captured = name;
        var combo = (modifiers.HasFlag(Avalonia.Input.KeyModifiers.Control) ? KeyModifiers.Ctrl : KeyModifiers.None)
                    | (modifiers.HasFlag(Avalonia.Input.KeyModifiers.Alt) ? KeyModifiers.Alt : KeyModifiers.None)
                    | (modifiers.HasFlag(Avalonia.Input.KeyModifiers.Shift) ? KeyModifiers.Shift : KeyModifiers.None);
        _keyName = captured;
        Raise(nameof(KeyName));
        Raise(nameof(KeyDisplay));
        _deck.EditKey(_slot, k =>
        {
            k.Key = captured;
            k.Modifiers = combo;
        }, "key");
        AfterEdit();
        return true;
    }

    public void BeginCapture() => CaptureHint = Loc.T("editor.key.waiting");

    public void EndCapture() => CaptureHint = "";

    private void StartPick()
    {
        Picking = true;
        PickHex = _deck.Platform.ColorUnderCursor()?.ToHex() ?? "";
    }

    /// <summary>Takes the colour under the mouse pointer as the key's colour.</summary>
    public void ApplyPick()
    {
        if (!_picking)
        {
            return;
        }

        var color = _deck.Platform.ColorUnderCursor();
        Picking = false;
        if (color is { } c)
        {
            ColorHex = c.ToHex();
        }

        PickHex = "";
    }

    public void CancelPick()
    {
        Picking = false;
        PickHex = "";
    }

    private static KeyModifiers With(KeyModifiers all, KeyModifiers flag, bool on) => on ? all | flag : all & ~flag;
}
