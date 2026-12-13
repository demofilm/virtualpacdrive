using System.ComponentModel;
using System.Globalization;
using Avalonia.Data;
using Avalonia.Markup.Xaml;
using Microsoft.Win32;

namespace VirtualPacDrive.UI.Localization;

/// <summary>
/// The program's texts in English and Dutch. XAML uses <c>{loc:T some.key}</c>, code uses <see cref="T"/> and <see cref="F"/>;
/// switching the language updates every text that is on screen.
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    public static Loc Instance { get; } = new();

    public bool Dutch { get; private set; }

    /// <summary>"en" or "nl": the language in use.</summary>
    public string Code => Dutch ? "nl" : "en";

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The text for the key in the current language (the key itself when there is none, so a gap is visible and never fatal).</summary>
    public string this[string key] => Strings.TryGet(key, out var text) ? (Dutch ? text.Nl : text.En) : key;

    public static string T(string key) => Instance[key];

    /// <summary>The text of a key in the language of the window, or null when there is no such key.</summary>
    public static string? TryT(string key) => Strings.TryGet(key, out var text) ? (Instance.Dutch ? text.Nl : text.En) : null;

    public static string F(string key, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, Instance[key], args);

    /// <summary>
    /// What "automatic" means: Dutch when Windows itself shows Dutch, or when Dutch is one of the languages the user has set up in
    /// Windows (a Dutch speaker on an English Windows is common, and the buttons of a Dutch cabinet are Dutch anyway); else English.
    /// </summary>
    public static bool ChoosesDutch(string uiCultureName, IEnumerable<string> userLanguages) =>
        IsDutch(uiCultureName) || userLanguages.Any(IsDutch);

    private static bool IsDutch(string tag) =>
        tag.StartsWith("nl", StringComparison.OrdinalIgnoreCase) && (tag.Length == 2 || tag[2] is '-' or '_');

    /// <summary>Where "automatic" reads the user's Windows languages from (replaced by tests).</summary>
    internal static Func<IReadOnlyList<string>> UserLanguages { get; set; } = WindowsLanguages;

    /// <summary>The language list of the user in Windows (Settings > Time &amp; language), most wanted first; empty when it cannot be read.</summary>
    private static IReadOnlyList<string> WindowsLanguages()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\International\User Profile");
            return key?.GetValue("Languages") is string[] list ? list : [];
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <summary>"auto" follows Windows (see <see cref="ChoosesDutch"/>), "nl" and "en" are what they say.</summary>
    public void Apply(string? setting)
    {
        string wanted = (setting ?? "auto").Trim().ToLowerInvariant();
        bool dutch = wanted switch
        {
            "nl" => true,
            "en" => false,
            _ => ChoosesDutch(CultureInfo.CurrentUICulture.Name, UserLanguages()),
        };

        if (dutch == Dutch)
        {
            return;
        }

        Dutch = dutch;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Dutch)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Code)));
    }
}

/// <summary><c>{loc:T key}</c>: a text that follows the language.</summary>
public sealed class TExtension(string key) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new ReflectionBinding($"[{key}]") { Source = Loc.Instance, Mode = BindingMode.OneWay };
}
