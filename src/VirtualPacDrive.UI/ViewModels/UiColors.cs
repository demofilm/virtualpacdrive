using System.Windows.Input;
using Avalonia.Media;
using VirtualPacDrive.Core.Model;

namespace VirtualPacDrive.UI.ViewModels;

/// <summary>Brushes for colours written as "#RRGGBB".</summary>
public static class UiColors
{
    public static IBrush Brush(string? hex, string fallback = "#444444") =>
        new SolidColorBrush(ToColor(hex, fallback));

    public static IBrush Brush(Rgb color) => new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));

    public static Color ToColor(string? hex, string fallback = "#444444")
    {
        var rgb = Rgb.Parse(hex, Rgb.Parse(fallback, Rgb.Black));
        return Color.FromRgb(rgb.R, rgb.G, rgb.B);
    }

    /// <summary>Black or white, whichever reads better on the colour.</summary>
    public static IBrush TextOn(string? hex) =>
        Rgb.Parse(hex, Rgb.Black).Luminance > 0.6 ? Brushes.Black : Brushes.White;
}

/// <summary>Something in the editor that does its thing when it is clicked (a colour, a ready-made button).</summary>
public interface IApplyItem
{
    ICommand Apply { get; }
}

/// <summary>A colour button in the editor (one of the real button colours, or one already used in the profile).</summary>
public sealed class ColorSwatch(string name, string hex, ICommand apply) : IApplyItem
{
    public string Name { get; } = name;

    public string Hex { get; } = hex;

    public IBrush Brush { get; } = UiColors.Brush(hex);

    public ICommand Apply { get; } = apply;

    public string ToolTipText => $"{Name} {Hex}";
}

/// <summary>A ready-made button in the editor: "START", "HOLD 1", "NEEM METER" ... in its own colour.</summary>
public sealed class PresetChip(ButtonPreset preset, ICommand apply) : IApplyItem
{
    public string Label { get; } = preset.Label;

    public string Group { get; } = preset.Group;

    public string Hex { get; } = preset.Color;

    public IBrush Background { get; } = UiColors.Brush(preset.Color);

    public IBrush Foreground { get; } = UiColors.TextOn(preset.Color);

    public ICommand Apply { get; } = apply;

    public string ToolTipText { get; } = preset.Key.Length > 0 ? $"{preset.Label}  [{Core.Input.KeyTable.DisplayName(preset.Key)}]" : preset.Label;
}
