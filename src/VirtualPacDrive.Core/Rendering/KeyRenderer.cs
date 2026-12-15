using System.Runtime.InteropServices;
using SkiaSharp;
using VirtualPacDrive.Core.Model;

namespace VirtualPacDrive.Core.Rendering;

public sealed record RenderOptions(int Size = 96, bool ShowChannel = false, string FontFamily = "Segoe UI");

/// <summary>
/// Draws one deck key like a fruit machine button: a coloured lens that glows in its colour when the lamp is on and
/// shows the same colour dark when it is off, with the button's name on it. Used for the Stream Deck and for the
/// on-screen copy of it, so what you see in the window is what the deck shows.
/// </summary>
public static class KeyRenderer
{
    private static readonly object FontGate = new();
    private static readonly Dictionary<string, SKTypeface> Typefaces = new(StringComparer.OrdinalIgnoreCase);

    public static KeyImage Render(KeyDef? key, bool lit, bool pressed, RenderOptions? options = null, KeyArt? art = null)
    {
        options ??= new RenderOptions();
        int size = options.Size;

        using var bitmap = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Black);

        if (key is not null && !key.IsBlank)
        {
            Draw(canvas, size, key, lit, pressed, options, art);
        }

        var pixels = new byte[size * size * 4];
        Marshal.Copy(bitmap.GetPixels(), pixels, 0, pixels.Length);
        return new KeyImage(size, size, pixels);
    }

    /// <summary>The colour a key is drawn with when its lamp is on / off (used by the editor's swatches).</summary>
    public static Rgb FillColor(KeyDef key, bool lit)
    {
        var baseColor = Rgb.Parse(key.Color, new Rgb(255, 210, 31));
        return lit ? baseColor : baseColor.Scale(Math.Clamp(key.Dim, 0, 100) / 100.0);
    }

    private static void Draw(SKCanvas canvas, int size, KeyDef key, bool lit, bool pressed, RenderOptions options, KeyArt? art)
    {
        float s = size / 96f;                       // every number below is for a 96 pixel key
        var baseColor = Rgb.Parse(key.Color, new Rgb(255, 210, 31));
        Rgb fill = FillColor(key, lit);
        if (pressed)
        {
            fill = fill.Mix(Rgb.White, 0.22);
        }

        var rect = new SKRect(5 * s, 5 * s, size - 5 * s, size - 5 * s);
        float radius = 15 * s;

        if (lit)
        {
            using var glow = new SKPaint
            {
                IsAntialias = true,
                Color = Sk(baseColor, 150),
                MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 4.5f * s),
            };
            canvas.DrawRoundRect(rect, radius, radius, glow);
        }

        if (key.ShowPicture && art is { IsEmpty: false })
        {
            DrawPicture(canvas, rect, radius, art, lit, pressed, baseColor, s);
            return;
        }

        using (var body = new SKPaint { IsAntialias = true })
        {
            Rgb top = lit ? fill.Mix(Rgb.White, 0.30) : fill.Mix(Rgb.White, 0.07);
            Rgb bottom = lit ? fill.Scale(0.86) : fill.Scale(0.92);
            body.Shader = SKShader.CreateLinearGradient(
                new SKPoint(0, rect.Top), new SKPoint(0, rect.Bottom),
                [Sk(top), Sk(bottom)], SKShaderTileMode.Clamp);
            canvas.DrawRoundRect(rect, radius, radius, body);
        }

        using (var border = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = (pressed ? 4 : 2) * s,
            Color = pressed ? SKColors.White : Sk(lit ? fill.Mix(Rgb.White, 0.45) : baseColor.Scale(0.45)),
        })
        {
            canvas.DrawRoundRect(rect, radius, radius, border);
        }

        Rgb text = TextColor(key, baseColor, fill, lit);
        DrawLabel(canvas, size, key.Label, text, options.FontFamily, s);

        if (options.ShowChannel && key.Channel >= 0)
        {
            using var font = new SKFont(Typeface(options.FontFamily), 11 * s);
            using var paint = new SKPaint { IsAntialias = true, Color = Sk(text, 190) };
            canvas.DrawText(key.Channel.ToString(), 11 * s, 20 * s, SKTextAlign.Left, font, paint);
        }
    }

    // MSME's own picture of the button: the lit one while the lamp is on, the unlit one otherwise (one picture only: darkened when unlit).
    private static void DrawPicture(SKCanvas canvas, SKRect rect, float radius, KeyArt art, bool lit, bool pressed, Rgb baseColor, float s)
    {
        var bitmap = lit ? art.On ?? art.Off : art.Off ?? art.On;
        bool darken = !lit && art.Off is null;
        using (var clip = new SKPath())
        {
            clip.AddRoundRect(rect, radius, radius);
            canvas.Save();
            canvas.ClipPath(clip, antialias: true);
            canvas.Clear(SKColors.Black);
            if (bitmap is not null)
            {
                using var paint = new SKPaint { IsAntialias = true };
                if (darken)
                {
                    paint.ColorFilter = SKColorFilter.CreateColorMatrix(
                        [0.35f, 0, 0, 0, 0, 0, 0.35f, 0, 0, 0, 0, 0, 0.35f, 0, 0, 0, 0, 0, 1, 0]);
                }

                using var image = SKImage.FromBitmap(bitmap);
                // the picture fills the key (a button picture is nearly square; the rest is cut off at the rounded corners)
                canvas.DrawImage(image, rect, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
            }

            if (pressed)
            {
                using var veil = new SKPaint { Color = new SKColor(255, 255, 255, 60) };
                canvas.DrawRect(rect, veil);
            }

            canvas.Restore();
        }

        using var border = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = (pressed ? 4 : 2) * s,
            Color = pressed ? SKColors.White : Sk(lit ? baseColor.Mix(Rgb.White, 0.45) : baseColor.Scale(0.45)),
        };
        canvas.DrawRoundRect(rect, radius, radius, border);
    }

    private static Rgb TextColor(KeyDef key, Rgb baseColor, Rgb fill, bool lit)
    {
        if (Rgb.TryParse(key.TextColor, out var chosen))
        {
            return chosen;
        }

        if (lit)
        {
            return fill.Luminance > 0.55 ? new Rgb(16, 16, 16) : Rgb.White;
        }

        return fill.Luminance > 0.45 ? new Rgb(16, 16, 16) : baseColor.Mix(Rgb.White, 0.5);
    }

    private static void DrawLabel(SKCanvas canvas, int size, string label, Rgb color, string family, float s)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return;
        }

        float maxWidth = size - 2 * 13 * s;
        float maxHeight = size - 2 * 16 * s;
        var typeface = Typeface(family);

        // The biggest letters that still fit: names like UITBETALEN must shrink, HOLD 1 may be large.
        // The last size tried is the smallest one (8 px); if even that is too wide the letters are squeezed, and in the worst
        // case (a very long text) the drawing is clipped, so a label can never run over the edge of the key.
        for (float px = 30 * s; px >= 8 * s - 0.01f; px -= 1 * s)
        {
            bool smallest = px < 9 * s;
            using var font = new SKFont(typeface, px) { Subpixel = true };
            var lines = Wrap(label, font, maxWidth);
            float lineHeight = px * 1.14f;
            if (!smallest && (lines.Count * lineHeight > maxHeight || lines.Any(l => font.MeasureText(l) > maxWidth)))
            {
                continue;
            }

            float widest = lines.Max(l => font.MeasureText(l));
            if (widest > maxWidth)
            {
                font.ScaleX = Math.Max(0.4f, maxWidth / widest);
            }

            using var paint = new SKPaint { IsAntialias = true, Color = Sk(color) };
            canvas.Save();
            canvas.ClipRect(new SKRect(9 * s, 9 * s, size - 9 * s, size - 9 * s));
            float startY = (size - lines.Count * lineHeight) / 2f;
            for (int i = 0; i < lines.Count; i++)
            {
                float baseline = startY + (i + 1) * lineHeight - lineHeight * 0.24f;
                canvas.DrawText(lines[i], size / 2f, baseline, SKTextAlign.Center, font, paint);
            }

            canvas.Restore();
            return;
        }
    }

    /// <summary>Explicit line breaks first, then words greedily onto lines that fit.</summary>
    internal static List<string> Wrap(string label, SKFont font, float maxWidth)
    {
        var lines = new List<string>();
        foreach (string part in label.Replace("\r", "").Split('\n'))
        {
            var words = part.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0)
            {
                lines.Add("");
                continue;
            }

            string current = words[0];
            for (int i = 1; i < words.Length; i++)
            {
                string candidate = current + " " + words[i];
                if (font.MeasureText(candidate) <= maxWidth)
                {
                    current = candidate;
                }
                else
                {
                    lines.Add(current);
                    current = words[i];
                }
            }

            lines.Add(current);
        }

        return lines;
    }

    private static SKTypeface Typeface(string family)
    {
        lock (FontGate)
        {
            if (!Typefaces.TryGetValue(family, out var typeface))
            {
                typeface = SKTypeface.FromFamilyName(family, SKFontStyle.Bold) ?? SKTypeface.Default;
                Typefaces[family] = typeface;
            }

            return typeface;
        }
    }

    private static SKColor Sk(Rgb c, byte alpha = 255) => new(c.R, c.G, c.B, alpha);
}
