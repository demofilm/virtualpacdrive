using VirtualPacDrive.Core.Rendering;

namespace VirtualPacDrive.Core.Deck;

/// <summary>
/// A deck without hardware: keeps the last picture of every key and lets a test (or the "no deck" mode of the window) press keys.
/// </summary>
public sealed class SimulatedDeck(int keyCount = 32, int keySize = 96, int columns = 8, string name = "Simulated deck") : IDeck
{
    private readonly object _gate = new();
    private readonly KeyImage?[] _images = new KeyImage?[keyCount];
    private bool _connected;

    public int KeyCount => _connected ? keyCount : 0;

    public int Columns => columns;

    public int KeySize => keySize;

    public bool IsConnected => _connected;

    public string Status => _connected ? $"{name} ({keyCount} keys)" : $"{name} not started";

    public string DeviceName => name;

    public int Brightness { get; private set; } = 100;

    /// <summary>How many pictures were written to the deck (all keys together).</summary>
    public int WriteCount { get; private set; }

    public event Action<int, bool>? KeyChanged;

    public event Action? ConnectionChanged;

    public KeyImage? ImageOf(int key)
    {
        lock (_gate)
        {
            return key >= 0 && key < _images.Length ? _images[key] : null;
        }
    }

    public void Start() => SetConnected(true);

    public void Stop() => SetConnected(false);

    public void SetConnected(bool connected)
    {
        if (_connected == connected)
        {
            return;
        }

        _connected = connected;
        ConnectionChanged?.Invoke();
    }

    public void SetKeyImage(int key, KeyImage image)
    {
        lock (_gate)
        {
            if (!_connected || key < 0 || key >= _images.Length)
            {
                return;
            }

            _images[key] = image;
            WriteCount++;
        }
    }

    public void SetBrightness(int percent) => Brightness = percent;

    /// <summary>Press or release a key as the real deck would.</summary>
    public void Press(int key, bool down) => KeyChanged?.Invoke(key, down);

    public void Dispose() => Stop();
}
