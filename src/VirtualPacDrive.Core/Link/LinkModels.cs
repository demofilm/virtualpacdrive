namespace VirtualPacDrive.Core.Link;

/// <summary>One button of the loaded MSME layout (the <c>game.buttons</c> entries of MSME Link).</summary>
/// <param name="Id">What <c>press</c>, <c>release</c> and <c>pulse</c> take.</param>
/// <param name="Caption">The text on the button; may be empty (MFME layouts have pictures, not text).</param>
/// <param name="Lamp">The id of the lamp behind the button, or null.</param>
/// <param name="Keys">The keyboard keys the layout gives the button (Avalonia names: "Space", "D1").</param>
public sealed record LinkButton(
    int Id,
    string Caption,
    int? Lamp,
    IReadOnlyList<string> Keys,
    bool IsCoin,
    bool Checkbox,
    bool Visible,
    bool HasImage);

/// <summary>A door, key, tube, switch or checkbox of the layout (<c>game.switches</c>).</summary>
public sealed record LinkSwitch(int Id, string Label, string Kind);

/// <summary>The machine MSME has loaded (<c>game</c>). <see cref="Loaded"/> is false while there is none.</summary>
public sealed record LinkGame(bool Loaded, string Name, string Board, IReadOnlyList<LinkButton> Buttons, IReadOnlyList<LinkSwitch> Switches)
{
    public static readonly LinkGame None = new(false, "", "", [], []);

    /// <summary>The button with this id, or null.</summary>
    public LinkButton? ButtonById(int id) => Buttons.FirstOrDefault(b => b.Id == id);
}

/// <summary><c>state</c>: what the machine is doing.</summary>
public sealed record LinkMachineState(bool Running, bool Paused, double Speed, bool Muted)
{
    public static readonly LinkMachineState Unknown = new(false, false, 1, false);
}

/// <summary>The pictures of one button (<c>image</c>): PNG bytes as the layout stores them, unlit and lit; either may be null.</summary>
public sealed record LinkButtonArt(int Id, int Width, int Height, byte[]? Off, byte[]? On);

/// <summary>Where the connection to MSME stands.</summary>
public enum LinkStatus
{
    /// <summary>Switched off.</summary>
    Off,

    /// <summary>Looking for MSME (it is not running, or External control is off).</summary>
    Searching,

    /// <summary>MSME answered and asks the user to allow this program.</summary>
    WaitingForApproval,

    Connected,

    /// <summary>The user said Deny in MSME (or MSME speaks another protocol). Nothing more is tried until asked.</summary>
    Denied,
}

/// <summary>What the client needs to know before each attempt.</summary>
/// <param name="Port">The port to use, or 0 to look at 47840 and upward.</param>
/// <param name="ClientId">The random id of this program, kept for good.</param>
/// <param name="ClientName">What the user sees in MSME's question.</param>
/// <param name="Secret">What MSME gave at the first pairing, or "".</param>
public sealed record LinkSettings(int Port, string ClientId, string ClientName, string Secret);
