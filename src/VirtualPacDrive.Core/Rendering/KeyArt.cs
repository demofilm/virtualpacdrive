using SkiaSharp;
using VirtualPacDrive.Core.Link;

namespace VirtualPacDrive.Core.Rendering;

/// <summary>The two pictures MSME's layout has for a button (unlit and lit), decoded and ready to draw on a deck key.</summary>
public sealed class KeyArt
{
    private KeyArt(SKBitmap? off, SKBitmap? on)
    {
        Off = off;
        On = on;
    }

    public SKBitmap? Off { get; }

    public SKBitmap? On { get; }

    public bool IsEmpty => Off is null && On is null;

    /// <summary>The average colour of the lit picture (what the button looks like when it glows), or null when there is none.</summary>
    public Model.Rgb? LitColor => AverageColor(On ?? Off);

    /// <summary>Decodes what MSME sent; null when neither picture could be read (a damaged PNG is not an error, the key just stays plain).</summary>
    public static KeyArt? From(LinkButtonArt art)
    {
        var off = Decode(art.Off);
        var on = Decode(art.On);
        return off is null && on is null ? null : new KeyArt(off, on);
    }

    private static SKBitmap? Decode(byte[]? png)
    {
        if (png is not { Length: > 0 })
        {
            return null;
        }

        try
        {
            return SKBitmap.Decode(png);
        }
        catch (Exception)
        {
            return null;
        }
    }

    // The mean of the pixels that are not (nearly) transparent, white or black: those are the picture's frame and background.
    private static Model.Rgb? AverageColor(SKBitmap? bitmap)
    {
        if (bitmap is null || bitmap.Width == 0 || bitmap.Height == 0)
        {
            return null;
        }

        long r = 0, g = 0, b = 0, n = 0;
        int stepX = Math.Max(1, bitmap.Width / 24);
        int stepY = Math.Max(1, bitmap.Height / 24);
        for (int y = 0; y < bitmap.Height; y += stepY)
        {
            for (int x = 0; x < bitmap.Width; x += stepX)
            {
                var c = bitmap.GetPixel(x, y);
                int max = Math.Max(c.Red, Math.Max(c.Green, c.Blue));
                int min = Math.Min(c.Red, Math.Min(c.Green, c.Blue));
                if (c.Alpha < 128 || max < 40 || (min > 225))
                {
                    continue;
                }

                // saturated pixels tell the button colour; grey ones tell nothing
                if (max - min < 40)
                {
                    continue;
                }

                r += c.Red;
                g += c.Green;
                b += c.Blue;
                n++;
            }
        }

        return n < 3 ? null : new Model.Rgb((byte)(r / n), (byte)(g / n), (byte)(b / n));
    }
}
