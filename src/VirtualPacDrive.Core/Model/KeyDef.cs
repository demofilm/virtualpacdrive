namespace VirtualPacDrive.Core.Model;

/// <summary>What pressing a key on the deck does.</summary>
public enum KeyActionKind
{
    /// <summary>Follows the profile: its panel button (MSME link) or its keyboard key, whichever the profile is set to.</summary>
    Default,

    /// <summary>Nothing (a lamp only).</summary>
    None,

    /// <summary>Always press the keyboard key.</summary>
    Keyboard,

    /// <summary>Always press MSME's button <see cref="KeyDef.LinkButton"/> over MSME Link.</summary>
    PanelButton,

    NextProfile,
    PreviousProfile,
    SwitchProfile,
    BrightnessUp,
    BrightnessDown,

    /// <summary>Runs a short lamp test over all keys.</summary>
    LampTest,

    /// <summary>Asks MSME (over MSME Link) to do something: <see cref="KeyDef.LinkAction"/> (pause, mute, quickSave ...).</summary>
    MsmeAction,
}

/// <summary>How long the key / button is held down for one press of the deck key.</summary>
public enum PressMode
{
    /// <summary>Exactly as long as the deck key is held.</summary>
    Hold,

    /// <summary>A short tap of <see cref="KeyDef.PulseMs"/> whatever the deck key does.</summary>
    Pulse,

    /// <summary>First press holds it down, next press lets go.</summary>
    Toggle,
}

public enum LampMode
{
    /// <summary>The lamp of the machine (MSME channel / PacDrive output) decides.</summary>
    Follow,

    AlwaysOn,
    AlwaysOff,
}

[Flags]
public enum KeyModifiers
{
    None = 0,
    Shift = 1,
    Ctrl = 2,
    Alt = 4,
}

/// <summary>
/// One key of the deck: how it looks, which lamp lights it and what it presses. Position on the deck is the index in
/// <see cref="Profile.Keys"/>; <see cref="Channel"/> is the number MSME and MFME know the key by.
/// </summary>
public sealed class KeyDef
{
    /// <summary>The name on the key ("HOLD 1", "NEEM METER"). A line break (\n) starts a new line.</summary>
    public string Label { get; set; } = "";

    /// <summary>Colour when the lamp is on, "#RRGGBB".</summary>
    public string Color { get; set; } = "#FFD21F";

    /// <summary>Brightness of the unlit button in percent of the lit colour (a lamp that is off is not black).</summary>
    public int Dim { get; set; } = 20;

    /// <summary>Text colour; empty = black or white, whichever reads better.</summary>
    public string TextColor { get; set; } = "";

    /// <summary>
    /// The channel of this button: MSME's panel channel (lamp and button number) and, for MFME, the PacDrive output
    /// (device 1 = 0..15, device 2 = 16..31). -1 = no lamp and no button.
    /// </summary>
    public int Channel { get; set; } = -1;

    /// <summary>The keyboard key this button stands for, as Avalonia names it ("Space", "D1" for 1, "H"). Empty = none.</summary>
    public string Key { get; set; } = "";

    public KeyModifiers Modifiers { get; set; }

    public KeyActionKind Action { get; set; } = KeyActionKind.Default;

    /// <summary>
    /// The id MSME Link gives a button of the loaded layout (what "press" takes), -1 = none. Ids belong to a layout, so a profile that
    /// uses them also names its machine in <see cref="Profile.LinkGame"/>.
    /// </summary>
    public int LinkButton { get; set; } = -1;

    /// <summary>The id of the lamp (MSME Link) that lights this key, -1 = none. Not the same number as <see cref="LinkButton"/>.</summary>
    public int LinkLamp { get; set; } = -1;

    /// <summary>For <see cref="KeyActionKind.MsmeAction"/>: pause, resume, togglePause, mute, unmute, toggleMute, quickSave, quickLoad.</summary>
    public string LinkAction { get; set; } = "";

    /// <summary>Draw the button picture of MSME's layout on the key (when MSME has one) instead of plain colour and text.</summary>
    public bool ShowPicture { get; set; }

    public PressMode Mode { get; set; } = PressMode.Hold;

    public int PulseMs { get; set; } = 60;

    /// <summary>For <see cref="KeyActionKind.SwitchProfile"/>.</summary>
    public string TargetProfile { get; set; } = "";

    public LampMode Lamp { get; set; } = LampMode.Follow;

    public bool InvertLamp { get; set; }

    public KeyDef Clone() => (KeyDef)MemberwiseClone();

    /// <summary>True when the key shows nothing and does nothing (drawn black).</summary>
    public bool IsBlank =>
        Label.Length == 0 && Channel < 0 && LinkButton < 0 && LinkLamp < 0 && Key.Length == 0
        && Action is KeyActionKind.Default or KeyActionKind.None && Lamp == LampMode.Follow;
}
