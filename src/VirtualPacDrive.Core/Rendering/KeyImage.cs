namespace VirtualPacDrive.Core.Rendering;

/// <summary>A finished picture of one key: top-down BGRA, 4 bytes per pixel, fully opaque.</summary>
public sealed class KeyImage(int width, int height, byte[] bgra)
{
    public int Width { get; } = width;

    public int Height { get; } = height;

    public byte[] Bgra { get; } = bgra;

    /// <summary>What the Stream Deck wants: B, G, R per pixel, no alpha.</summary>
    public byte[] ToBgr24()
    {
        var bgr = new byte[Width * Height * 3];
        for (int i = 0, o = 0; i < Bgra.Length; i += 4, o += 3)
        {
            bgr[o] = Bgra[i];
            bgr[o + 1] = Bgra[i + 1];
            bgr[o + 2] = Bgra[i + 2];
        }

        return bgr;
    }

    /// <summary>A PNG file image (for the manual, tests and the diagnostics).</summary>
    public byte[] ToPng()
    {
        using var bitmap = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(Width, Height, SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Premul));
        System.Runtime.InteropServices.Marshal.Copy(Bgra, 0, bitmap.GetPixels(), Bgra.Length);
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    public bool SamePixels(KeyImage? other) =>
        other is not null && other.Width == Width && other.Height == Height && other.Bgra.AsSpan().SequenceEqual(Bgra);
}
