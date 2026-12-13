using System.Diagnostics;
using OpenMacroBoard.SDK;
using StreamDeckSharp;
using VirtualPacDrive.Core.Rendering;
using VirtualPacDrive.Core.Util;

namespace VirtualPacDrive.Core.Deck;

/// <summary>Finds the Stream Decks that are plugged in.</summary>
public static class DeckLocator
{
    public static IReadOnlyList<DeckInfo> List()
    {
        try
        {
            return [.. StreamDeck.EnumerateDevices().Select(r => new DeckInfo(r.DevicePath, r.DeviceName, r.Keys.Count))];
        }
        catch (Exception ex)
        {
            Log.Warn($"Listing Stream Decks failed: {ex.Message}");
            return [];
        }
    }

    /// <summary>Elgato's own program also writes to the keys; while it runs, our pictures are overwritten.</summary>
    public static bool ElgatoSoftwareRunning()
    {
        try
        {
            return Process.GetProcessesByName("StreamDeck").Length > 0;
        }
        catch (Exception)
        {
            return false;
        }
    }
}

/// <summary>
/// The real Stream Deck, over USB HID with StreamDeckSharp (Elgato's software is not used and has to be closed).
/// It keeps looking for the deck every two seconds, so starting this program first, unplugging the deck or
/// waking the PC from sleep all end with the keys coming back by themselves.
/// </summary>
public sealed class StreamDeckDevice(string devicePath = "") : IDeck
{
    private readonly object _gate = new();
    private IMacroBoard? _board;
    private CancellationTokenSource? _cts;
    private int _brightness = 80;
    private string _status = "Stream Deck: not started";
    private bool _disposed;

    public int KeyCount { get; private set; }

    public int Columns { get; private set; } = 8;

    public int KeySize { get; private set; } = 96;

    public string DeviceName { get; private set; } = "";

    public bool IsConnected => _board is { IsConnected: true };

    public string Status => _status;

    public event Action<int, bool>? KeyChanged;

    public event Action? ConnectionChanged;

    public void Start()
    {
        lock (_gate)
        {
            if (_cts is not null || _disposed)
            {
                return;
            }

            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _ = Task.Run(() => OpenLoop(token));
        }
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        lock (_gate)
        {
            cts = _cts;
            _cts = null;
        }

        cts?.Cancel();
        cts?.Dispose();
        CloseBoard(showLogo: true);
    }

    public void SetBrightness(int percent)
    {
        _brightness = Math.Clamp(percent, 5, 100);
        var board = _board;
        if (board is { IsConnected: true })
        {
            try
            {
                board.SetBrightness((byte)_brightness);
            }
            catch (Exception ex)
            {
                Log.Warn($"Setting the brightness failed: {ex.Message}");
            }
        }
    }

    public void SetKeyImage(int key, KeyImage image)
    {
        var board = _board;
        if (board is not { IsConnected: true } || key < 0 || key >= KeyCount)
        {
            return;
        }

        try
        {
            board.SetKeyBitmap(key, KeyBitmap.Create.FromBgr24Array(image.Width, image.Height, image.ToBgr24()));
        }
        catch (Exception ex)
        {
            Log.Warn($"Writing key {key} failed: {ex.Message}");
        }
    }

    private async Task OpenLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                if (!IsConnected)
                {
                    TryOpen();
                }
            }
            catch (Exception ex)
            {
                Log.Error("Looking for the Stream Deck failed", ex);
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2), token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private void TryOpen()
    {
        CloseBoard(showLogo: false);

        IMacroBoard? board = null;
        try
        {
            var found = StreamDeck.EnumerateDevices().ToList();
            var chosen = Choose(found);
            if (chosen is null)
            {
                SetStatus(found.Count == 0
                    ? "No Stream Deck found. Plug it in and close the Elgato Stream Deck program."
                    : $"The Stream Deck {devicePath} is not plugged in.");
                return;
            }

            board = chosen.Open(false);
            board.SetBrightness((byte)_brightness);
            board.KeyStateChanged += OnKeyStateChanged;
            board.ConnectionStateChanged += OnConnectionStateChanged;

            lock (_gate)
            {
                _board = board;
                KeyCount = board.Keys.Count;
                Columns = Math.Max(1, board.Keys.CountX);
                KeySize = board.Keys.KeySize;
                DeviceName = chosen.DeviceName;
            }

            string warning = DeckLocator.ElgatoSoftwareRunning()
                ? " - the Elgato Stream Deck program is running: close it, or it will overwrite the keys"
                : "";
            SetStatus($"{DeviceName} connected ({KeyCount} keys){warning}");
            Log.Info($"Stream Deck opened: {DeviceName}, {KeyCount} keys of {KeySize}px, path {chosen.DevicePath}");
            board = null;
        }
        catch (Exception ex)
        {
            SetStatus(ex is StreamDeckSharp.Exceptions.StreamDeckNotFoundException
                ? "No Stream Deck found. Plug it in and close the Elgato Stream Deck program."
                : $"Stream Deck could not be opened: {ex.Message}");
        }
        finally
        {
            board?.Dispose();
        }
    }

    private StreamDeckDeviceReference? Choose(List<StreamDeckDeviceReference> found)
    {
        if (found.Count == 0)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(devicePath))
        {
            return found.FirstOrDefault(d => string.Equals(d.DevicePath, devicePath, StringComparison.OrdinalIgnoreCase));
        }

        // The biggest deck first: with an XL and a Mini plugged in, the XL is the one with room for the buttons.
        return found.OrderByDescending(d => d.Keys.Count).First();
    }

    private void OnKeyStateChanged(object? sender, KeyEventArgs e)
    {
        try
        {
            KeyChanged?.Invoke(e.Key, e.IsDown);
        }
        catch (Exception ex)
        {
            Log.Error("A key handler failed", ex);
        }
    }

    private void OnConnectionStateChanged(object? sender, ConnectionEventArgs e)
    {
        if (_board is { IsConnected: false })
        {
            Log.Warn("Stream Deck connection lost");
            SetStatus("Stream Deck unplugged - looking for it again ...");
        }
    }

    private void CloseBoard(bool showLogo)
    {
        IMacroBoard? board;
        lock (_gate)
        {
            board = _board;
            _board = null;
            if (board is not null)
            {
                KeyCount = 0;
            }
        }

        if (board is null)
        {
            return;
        }

        try
        {
            board.KeyStateChanged -= OnKeyStateChanged;
            board.ConnectionStateChanged -= OnConnectionStateChanged;
            if (showLogo && board.IsConnected)
            {
                board.ShowLogo();
            }

            board.Dispose();
        }
        catch (Exception)
        {
            // Already gone.
        }

        SetStatus("Stream Deck closed");
    }

    private void SetStatus(string status)
    {
        bool changed = status != _status;
        _status = status;
        if (changed)
        {
            ConnectionChanged?.Invoke();
        }
    }

    public void Dispose()
    {
        _disposed = true;
        Stop();
    }
}
