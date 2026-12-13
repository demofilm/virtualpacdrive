using SkiaSharp;
using VirtualPacDrive.Core.Model;
using VirtualPacDrive.Core.Rendering;

namespace VirtualPacDrive.Tests;

public class RendererTests
{
    private static (int R, int G, int B) Pixel(KeyImage image, int x, int y)
    {
        int i = (y * image.Width + x) * 4;
        return (image.Bgra[i + 2], image.Bgra[i + 1], image.Bgra[i]);
    }

    private static int Sum((int R, int G, int B) c) => c.R + c.G + c.B;

    private static readonly KeyDef Hold1 = new() { Label = "HOLD 1", Color = Presets.Yellow, Channel = 3, Key = "D1" };

    [Fact]
    public void A_lit_key_is_bright_in_its_colour_and_an_unlit_key_is_the_same_colour_dark()
    {
        var lit = KeyRenderer.Render(Hold1, lit: true, pressed: false);
        var unlit = KeyRenderer.Render(Hold1, lit: false, pressed: false);

        var litPixel = Pixel(lit, 30, 12);
        var unlitPixel = Pixel(unlit, 30, 12);

        Assert.True(litPixel.R >= 240 && litPixel.G > 190 && litPixel.B < 140, $"lit {litPixel}");   // yellow
        Assert.True(Sum(litPixel) > 2 * Sum(unlitPixel), $"lit {litPixel} unlit {unlitPixel}");
        Assert.True(Math.Max(unlitPixel.R, Math.Max(unlitPixel.G, unlitPixel.B)) < 120, $"unlit {unlitPixel}");
        Assert.True(unlitPixel.R > unlitPixel.B && unlitPixel.G > unlitPixel.B, "an unlit yellow key is still yellowish, not grey");
    }

    [Fact]
    public void Dim_decides_how_dark_the_unlit_key_is()
    {
        var dark = KeyRenderer.Render(new KeyDef { Label = "X", Color = Presets.Red, Dim = 5 }, false, false);
        var medium = KeyRenderer.Render(new KeyDef { Label = "X", Color = Presets.Red, Dim = 50 }, false, false);
        Assert.True(Sum(Pixel(medium, 30, 12)) > Sum(Pixel(dark, 30, 12)) + 60);
    }

    [Fact]
    public void A_blank_key_is_plain_black()
    {
        foreach (var key in new KeyDef?[] { null, new KeyDef() })
        {
            var image = KeyRenderer.Render(key, true, true);
            for (int i = 0; i < image.Bgra.Length; i += 4)
            {
                Assert.True(image.Bgra[i] == 0 && image.Bgra[i + 1] == 0 && image.Bgra[i + 2] == 0 && image.Bgra[i + 3] == 255);
            }
        }
    }

    [Fact]
    public void A_pressed_key_has_a_white_border_and_an_unpressed_one_does_not()
    {
        var pressed = KeyRenderer.Render(Hold1, false, true);
        var normal = KeyRenderer.Render(Hold1, false, false);
        var edge = Pixel(pressed, 5, 48);
        Assert.True(edge.R > 240 && edge.G > 240 && edge.B > 240, $"edge {edge}");
        Assert.True(Sum(Pixel(normal, 5, 48)) < 400);
        Assert.False(pressed.SamePixels(normal));
    }

    [Theory]
    [InlineData("UITBETALEN")]
    [InlineData("UIT-\nBETALEN")]
    [InlineData("NEEM\nMETER")]
    [InlineData("NEEM CLUB")]
    [InlineData("HOLD 1")]
    [InlineData("A VERY LONG LABEL THAT CANNOT POSSIBLY FIT ON ONE KEY")]
    [InlineData("WWWWWWWWWWWWWWWWWWWW")]
    public void Labels_always_fit_on_the_key_and_never_spill_over_the_edge(string label)
    {
        var key = new KeyDef { Label = label, Color = Presets.Cyan, Dim = 30 };
        var image = KeyRenderer.Render(key, false, false);
        var bare = KeyRenderer.Render(new KeyDef { Label = "", Color = Presets.Cyan, Dim = 30, Channel = 0 }, false, false);

        // Text exists: the middle differs from the same key without text.
        int different = 0;
        for (int y = 20; y < 76; y++)
        {
            for (int x = 14; x < 82; x++)
            {
                if (Pixel(image, x, y) != Pixel(bare, x, y))
                {
                    different++;
                }
            }
        }

        Assert.True(different > 40, $"{label}: only {different} pixels of text");

        // Nothing outside the button: the outer 4 pixels stay black.
        for (int i = 0; i < 96; i++)
        {
            foreach (var (x, y) in new[] { (i, 0), (i, 1), (i, 94), (i, 95), (0, i), (1, i), (94, i), (95, i) })
            {
                Assert.Equal((0, 0, 0), Pixel(image, x, y));
            }
        }

        // The text stays inside the margins: left/right of the label area (x < 11 or x > 84) only has the key itself.
        for (int y = 30; y < 66; y++)
        {
            foreach (int x in new[] { 8, 9, 10, 85, 86, 87 })
            {
                Assert.Equal(Pixel(bare, x, y), Pixel(image, x, y));
            }
        }
    }

    [Fact]
    public void The_same_input_always_gives_the_same_picture_and_other_input_a_different_one()
    {
        var a = KeyRenderer.Render(Hold1, true, false);
        var b = KeyRenderer.Render(Hold1.Clone(), true, false);
        Assert.True(a.SamePixels(b));

        var other = Hold1.Clone();
        other.Label = "HOLD 2";
        Assert.False(a.SamePixels(KeyRenderer.Render(other, true, false)));
        Assert.False(a.SamePixels(KeyRenderer.Render(Hold1, false, false)));
    }

    [Theory]
    [InlineData(72)]
    [InlineData(80)]
    [InlineData(96)]
    [InlineData(120)]
    public void Draws_at_the_size_of_the_deck(int size)
    {
        var image = KeyRenderer.Render(Hold1, true, false, new RenderOptions(size));
        Assert.Equal((size, size, size * size * 4), (image.Width, image.Height, image.Bgra.Length));
        Assert.Equal(size * size * 3, image.ToBgr24().Length);
    }

    [Fact]
    public void Shows_the_channel_number_when_asked()
    {
        var without = KeyRenderer.Render(Hold1, false, false);
        var with = KeyRenderer.Render(Hold1, false, false, new RenderOptions(96, ShowChannel: true));
        Assert.False(without.SamePixels(with));
        Assert.True(KeyRenderer.Render(new KeyDef { Label = "X" }, false, false, new RenderOptions(96, true))
            .SamePixels(KeyRenderer.Render(new KeyDef { Label = "X" }, false, false)), "no channel, no number");
    }

    [Fact]
    public void Text_colour_follows_the_choice_or_contrast()
    {
        static IEnumerable<(int R, int G, int B)> LabelArea(KeyImage image) =>
            Enumerable.Range(30, 36).SelectMany(y => Enumerable.Range(20, 56).Select(x => Pixel(image, x, y)));

        // A bright lamp gets dark letters, a dark one white letters.
        var onYellow = KeyRenderer.Render(new KeyDef { Label = "ABC", Color = "#FFFF00" }, true, false);
        Assert.Contains(LabelArea(onYellow), p => Sum(p) <= 60);
        Assert.DoesNotContain(LabelArea(onYellow), p => p is { R: > 250, G: > 250, B: > 250 });

        var onBlue = KeyRenderer.Render(new KeyDef { Label = "ABC", Color = "#101040", Dim = 100 }, true, false);
        Assert.Contains(LabelArea(onBlue), p => p is { R: > 250, G: > 250, B: > 250 });

        // A chosen text colour wins.
        var forced = KeyRenderer.Render(new KeyDef { Label = "ABC", Color = "#FFFF00", TextColor = "#FF0000" }, true, false);
        Assert.Contains(LabelArea(forced), p => p.R > 240 && p.G < 30 && p.B < 30);
    }

    [Fact]
    public void Png_and_bgr24_conversions_are_right()
    {
        var image = KeyRenderer.Render(Hold1, true, false);
        byte[] png = image.ToPng();
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png[..4]);

        using var decoded = SKBitmap.Decode(png);
        Assert.Equal((96, 96), (decoded.Width, decoded.Height));

        byte[] bgr = image.ToBgr24();
        int i = (12 * 96 + 30);
        Assert.Equal(new[] { image.Bgra[i * 4], image.Bgra[i * 4 + 1], image.Bgra[i * 4 + 2] }, new[] { bgr[i * 3], bgr[i * 3 + 1], bgr[i * 3 + 2] });
    }

    [Fact]
    public void Writes_contact_sheets_for_looking_at()
    {
        // Not an assertion test: the pictures end up in the test output folder and in the manual.
        string folder = Path.Combine(AppContext.BaseDirectory, "out");
        Directory.CreateDirectory(folder);
        var profile = Templates.Dutch(InputTarget.MsmeLink, "x");
        foreach (var (name, litKeys) in new[] { ("all-unlit", Array.Empty<int>()), ("some-lit", new[] { 0, 1, 4, 5, 8, 11 }), ("all-lit", Enumerable.Range(0, 32).ToArray()) })
        {
            using var sheet = new SKBitmap(8 * 96, 4 * 96, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var canvas = new SKCanvas(sheet);
            for (int slot = 0; slot < 32; slot++)
            {
                var image = KeyRenderer.Render(profile.Keys[slot], litKeys.Contains(slot), slot == 4 && name == "some-lit");
                using var tile = new SKBitmap(new SKImageInfo(96, 96, SKColorType.Bgra8888, SKAlphaType.Premul));
                System.Runtime.InteropServices.Marshal.Copy(image.Bgra, 0, tile.GetPixels(), image.Bgra.Length);
                canvas.DrawBitmap(tile, (slot % 8) * 96, (slot / 8) * 96);
            }

            using var data = SKImage.FromBitmap(sheet).Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(Path.Combine(folder, $"deck-{name}.png"), data.ToArray());
        }

        Assert.True(File.Exists(Path.Combine(folder, "deck-all-lit.png")));
    }
}
