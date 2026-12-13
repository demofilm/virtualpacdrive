using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using VirtualPacDrive.Core.Engine;
using VirtualPacDrive.Core.Rendering;

namespace VirtualPacDrive.UI.ViewModels;

/// <summary>One key of the deck as the window shows it: the very picture the Stream Deck gets.</summary>
public sealed class KeyCellViewModel(int slot) : ObservableObject
{
    private KeyImage? _source;
    private Bitmap? _image;
    private bool _selected;
    private string _tip = "";
    private string _badge = "";

    public int Slot { get; } = slot;

    public Bitmap? Image
    {
        get => _image;
        private set => Set(ref _image, value);
    }

    public bool IsSelected
    {
        get => _selected;
        set => Set(ref _selected, value);
    }

    /// <summary>Hover text: what the key is and what it does.</summary>
    public string ToolTipText
    {
        get => _tip;
        set => Set(ref _tip, value);
    }

    /// <summary>Small text in the corner while editing: the channel the key is wired to.</summary>
    public string Badge
    {
        get => _badge;
        set => Set(ref _badge, value);
    }

    /// <summary>The key went down from a click in the window (so the matching "up" is sent exactly once).</summary>
    public bool IsDown { get; set; }

    /// <summary>Takes the engine's current picture of this key. True when it was a new one.</summary>
    public bool Refresh(PanelEngine engine)
    {
        var image = engine.ImageOf(Slot);
        if (ReferenceEquals(image, _source))
        {
            return false;
        }

        _source = image;
        Image = image is null ? null : ToBitmap(image);
        return true;
    }

    /// <summary>A picture the window can show.</summary>
    public static WriteableBitmap ToBitmap(KeyImage image)
    {
        var bitmap = new WriteableBitmap(
            new PixelSize(image.Width, image.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using var frame = bitmap.Lock();
        int rowBytes = image.Width * 4;
        if (frame.RowBytes == rowBytes)
        {
            Marshal.Copy(image.Bgra, 0, frame.Address, image.Bgra.Length);
        }
        else
        {
            for (int y = 0; y < image.Height; y++)
            {
                Marshal.Copy(image.Bgra, y * rowBytes, frame.Address + y * frame.RowBytes, rowBytes);
            }
        }

        return bitmap;
    }
}
