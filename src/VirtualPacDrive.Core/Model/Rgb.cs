using System.Globalization;

namespace VirtualPacDrive.Core.Model;

/// <summary>An opaque colour with the few operations the key pictures need.</summary>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    public static Rgb Black => new(0, 0, 0);

    public static Rgb White => new(255, 255, 255);

    /// <summary>Reads "#RGB", "#RRGGBB" or "RRGGBB" (any case).</summary>
    public static bool TryParse(string? text, out Rgb color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string hex = text.Trim().TrimStart('#');
        if (hex.Length == 3)
        {
            hex = string.Concat(hex.Select(c => new string(c, 2)));
        }

        if (hex.Length != 6
            || !int.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int value))
        {
            return false;
        }

        color = new Rgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
        return true;
    }

    public static Rgb Parse(string? text, Rgb fallback) => TryParse(text, out var c) ? c : fallback;

    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";

    /// <summary>Moves towards <paramref name="other"/>: 0 = this colour, 1 = the other.</summary>
    public Rgb Mix(Rgb other, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return new Rgb(
            (byte)Math.Round(R + (other.R - R) * t),
            (byte)Math.Round(G + (other.G - G) * t),
            (byte)Math.Round(B + (other.B - B) * t));
    }

    /// <summary>Brightness times <paramref name="factor"/> (0 = black, 1 = unchanged).</summary>
    public Rgb Scale(double factor)
    {
        factor = Math.Clamp(factor, 0, 4);
        return new Rgb(Clamp(R * factor), Clamp(G * factor), Clamp(B * factor));
    }

    /// <summary>Perceived brightness 0..1 (Rec. 709 weights on the gamma-encoded values: good enough to pick black or white text).</summary>
    public double Luminance => (0.2126 * R + 0.7152 * G + 0.0722 * B) / 255.0;

    private static byte Clamp(double value) => (byte)Math.Clamp((int)Math.Round(value), 0, 255);
}
