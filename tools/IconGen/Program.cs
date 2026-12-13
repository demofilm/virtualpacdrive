// Draws the program icon (four lit fruit-machine buttons on a dark key) and writes it as app.ico (PNG frames) and app-256.png.
// Usage: dotnet run --project tools/IconGen -- <output folder>
using SkiaSharp;

string outDir = args.Length > 0 ? args[0] : ".";
Directory.CreateDirectory(outDir);

int[] sizes = [16, 24, 32, 48, 64, 128, 256];
var frames = new List<(int Size, byte[] Png)>();
foreach (int size in sizes)
{
    frames.Add((size, Draw(size)));
}

File.WriteAllBytes(Path.Combine(outDir, "app-256.png"), frames.Last().Png);
File.WriteAllBytes(Path.Combine(outDir, "app.ico"), BuildIco(frames));
Console.WriteLine($"Wrote {Path.Combine(outDir, "app.ico")} ({frames.Count} sizes)");

static byte[] Draw(int size)
{
    using var bitmap = new SKBitmap(size, size, SKColorType.Bgra8888, SKAlphaType.Premul);
    using var canvas = new SKCanvas(bitmap);
    canvas.Clear(SKColors.Transparent);

    float s = size;
    float radius = s * 0.20f;

    // the dark key
    using (var bg = new SKPaint { IsAntialias = true, Color = new SKColor(0x1B, 0x1E, 0x24) })
    {
        canvas.DrawRoundRect(new SKRect(s * 0.02f, s * 0.02f, s * 0.98f, s * 0.98f), radius, radius, bg);
    }

    using (var edge = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1f, s * 0.025f), Color = new SKColor(0x3A, 0x40, 0x4A) })
    {
        canvas.DrawRoundRect(new SKRect(s * 0.02f, s * 0.02f, s * 0.98f, s * 0.98f), radius, radius, edge);
    }

    // four lit buttons
    SKColor[] colors = [new(0x2E, 0xCC, 0x40), new(0xFF, 0xD2, 0x1F), new(0x2D, 0x8C, 0xFF), new(0xFF, 0x3B, 0x30)];
    float pad = s * 0.13f;
    float gap = s * 0.07f;
    float cell = (s - 2 * pad - gap) / 2f;
    for (int i = 0; i < 4; i++)
    {
        float x = pad + (i % 2) * (cell + gap);
        float y = pad + (i / 2) * (cell + gap);
        var rect = new SKRect(x, y, x + cell, y + cell);
        float r = cell * 0.24f;

        using (var glow = new SKPaint { IsAntialias = true, Color = colors[i].WithAlpha(70), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, Math.Max(0.5f, s * 0.03f)) })
        {
            canvas.DrawRoundRect(rect, r, r, glow);
        }

        using var fill = new SKPaint { IsAntialias = true, Color = colors[i] };
        canvas.DrawRoundRect(rect, r, r, fill);

        // a soft highlight on the top half
        using var shine = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(
                new SKPoint(x, y), new SKPoint(x, y + cell),
                [SKColors.White.WithAlpha(90), SKColors.White.WithAlpha(0)], SKShaderTileMode.Clamp),
        };
        canvas.DrawRoundRect(rect, r, r, shine);
    }

    using var image = SKImage.FromBitmap(bitmap);
    using var data = image.Encode(SKEncodedImageFormat.Png, 100);
    return data.ToArray();
}

static byte[] BuildIco(List<(int Size, byte[] Png)> frames)
{
    using var ms = new MemoryStream();
    using var w = new BinaryWriter(ms);
    w.Write((ushort)0);              // reserved
    w.Write((ushort)1);              // type: icon
    w.Write((ushort)frames.Count);
    int offset = 6 + 16 * frames.Count;
    foreach (var (size, png) in frames)
    {
        w.Write((byte)(size >= 256 ? 0 : size));
        w.Write((byte)(size >= 256 ? 0 : size));
        w.Write((byte)0);            // palette
        w.Write((byte)0);            // reserved
        w.Write((ushort)1);          // planes
        w.Write((ushort)32);         // bits per pixel
        w.Write(png.Length);
        w.Write(offset);
        offset += png.Length;
    }

    foreach (var (_, png) in frames)
    {
        w.Write(png);
    }

    return ms.ToArray();
}
