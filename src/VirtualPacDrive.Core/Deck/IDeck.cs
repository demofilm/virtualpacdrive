using VirtualPacDrive.Core.Rendering;

namespace VirtualPacDrive.Core.Deck;

/// <summary>Something with keys that can show a picture and report presses: the real Stream Deck, or a stand-in for tests.</summary>
public interface IDeck : IDisposable
{
    /// <summary>Number of keys it has (32 on a Stream Deck XL), 0 while nothing is connected.</summary>
    int KeyCount { get; }

    /// <summary>Keys per row (8 on the XL, which has 4 rows). The deck's keys are numbered row by row.</summary>
    int Columns { get; }

    /// <summary>Width and height in pixels of one key picture (96 on the XL).</summary>
    int KeySize { get; }

    bool IsConnected { get; }

    /// <summary>Human readable state: "Stream Deck XL connected", "No Stream Deck found" ...</summary>
    string Status { get; }

    string DeviceName { get; }

    /// <summary>A key went down (true) or up (false). Raised on a background thread.</summary>
    event Action<int, bool>? KeyChanged;

    /// <summary>The deck was opened or lost; read <see cref="IsConnected"/> and <see cref="Status"/>. Background thread.</summary>
    event Action? ConnectionChanged;

    /// <summary>Starts looking for the deck (and keeps looking: it may be plugged in later or after a sleep).</summary>
    void Start();

    void Stop();

    void SetKeyImage(int key, KeyImage image);

    /// <summary>Brightness of the deck's backlight, 5-100 percent.</summary>
    void SetBrightness(int percent);
}

/// <summary>What <see cref="DeckLocator.List"/> found.</summary>
public sealed record DeckInfo(string Path, string Name, int KeyCount);
