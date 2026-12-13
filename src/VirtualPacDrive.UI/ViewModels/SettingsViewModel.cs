using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using VirtualPacDrive.Core.Config;
using VirtualPacDrive.Core.Deck;
using VirtualPacDrive.Core.Engine;
using VirtualPacDrive.Core.Input;
using VirtualPacDrive.Core.Util;
using VirtualPacDrive.UI.Localization;
using VirtualPacDrive.UI.Services;

namespace VirtualPacDrive.UI.ViewModels;

/// <summary>A Stream Deck in the list of the settings page ("" = whichever is found first).</summary>
public sealed record DeckChoice(string Path, string Name)
{
    public override string ToString() => Name;
}

/// <summary>The "Settings" page: language, which deck, brightness, start with Windows, tray.</summary>
public sealed class SettingsViewModel : ObservableObject, IDisposable
{
    private static readonly string[] Languages = ["auto", "en", "nl"];

    private readonly AppHost _host;
    private DeckChoice? _selectedDeck;
    private bool _refreshing;
    private double _brightness;
    private int _decksFound;

    public SettingsViewModel(AppHost host)
    {
        _host = host;
        _brightness = host.Config.Brightness;
        RefreshDecksCommand = new RelayCommand(RefreshDecks);
        RestartAdminCommand = new RelayCommand(() => _host.Platform.RestartElevated(), () => !IsAdministrator);
        OpenDataFolderCommand = new RelayCommand(() => _host.Platform.Open(AppPaths.Root));
        OpenProfilesFolderCommand = new RelayCommand(() => _host.Platform.Open(AppPaths.ProfilesFolder));
        Loc.Instance.PropertyChanged += OnLanguage;
        RefreshDecks();
    }

    private AppConfig Config => _host.Config;

    public ObservableCollection<DeckChoice> Decks { get; } = [];

    public ICommand RefreshDecksCommand { get; }

    public ICommand RestartAdminCommand { get; }

    public ICommand OpenDataFolderCommand { get; }

    public ICommand OpenProfilesFolderCommand { get; }

    public bool IsAdministrator { get; } = Win32.IsSelfElevated();

    public string AdminText => Loc.T(IsAdministrator ? "settings.admin.yes" : "settings.admin.no");

    public int LanguageIndex
    {
        get => Math.Max(0, Array.IndexOf(Languages, Config.Language));
        set
        {
            string code = Languages[Math.Clamp(value, 0, Languages.Length - 1)];
            if (Config.Language == code)
            {
                return;
            }

            Config.Language = code;
            Loc.Instance.Apply(code);
            _host.SaveConfigSoon();
            Raise();
        }
    }

    public DeckChoice? SelectedDeck
    {
        get => _selectedDeck;
        set
        {
            if (value is null || _refreshing)
            {
                Set(ref _selectedDeck, value);
                return;
            }

            if (Set(ref _selectedDeck, value) && !string.Equals(Config.DeckDevicePath, value.Path, StringComparison.OrdinalIgnoreCase))
            {
                Config.DeckDevicePath = value.Path;
                _host.SaveConfigSoon();
                _host.Engine.ReplaceDeck(_host.DeckFactory(value.Path));
            }
        }
    }

    public void RefreshDecks()
    {
        _refreshing = true;
        try
        {
            var found = _host.DeckLister();
            _decksFound = found.Count;
            Decks.Clear();
            Decks.Add(new DeckChoice("", Loc.T("settings.deck.auto")));
            foreach (var deck in found)
            {
                Decks.Add(new DeckChoice(deck.Path, $"{deck.Name} ({deck.KeyCount})"));
            }

            // A deck that is chosen but not plugged in stays in the list, so the choice does not silently change.
            if (Config.DeckDevicePath.Length > 0 && Decks.All(d => !string.Equals(d.Path, Config.DeckDevicePath, StringComparison.OrdinalIgnoreCase)))
            {
                Decks.Add(new DeckChoice(Config.DeckDevicePath, Loc.F("settings.deck.missing", Config.DeckDevicePath)));
            }

            SelectedDeck = Decks.FirstOrDefault(d => string.Equals(d.Path, Config.DeckDevicePath, StringComparison.OrdinalIgnoreCase)) ?? Decks[0];
        }
        finally
        {
            _refreshing = false;
        }

        Raise(nameof(DeckCountText));
    }

    public string DeckCountText => Loc.F("settings.deck.found", _decksFound);

    public double Brightness
    {
        get => _brightness;
        set
        {
            double clamped = Math.Clamp(Math.Round(value), 5, 100);
            if (Set(ref _brightness, clamped))
            {
                _host.Engine.SetBrightness((int)clamped);
                Raise(nameof(BrightnessText));
            }
        }
    }

    public string BrightnessText => $"{(int)_brightness}%";

    /// <summary>The engine changed the brightness itself (a deck key): follow it.</summary>
    public void Tick()
    {
        if ((int)_brightness != Config.Brightness)
        {
            _brightness = Config.Brightness;
            Raise(nameof(Brightness));
            Raise(nameof(BrightnessText));
        }
    }

    public bool ShowChannelNumbers
    {
        get => Config.ShowChannelNumbers;
        set
        {
            if (Config.ShowChannelNumbers != value)
            {
                Config.ShowChannelNumbers = value;
                _host.SaveConfigSoon();
                _host.Engine.Invalidate();
                Raise();
            }
        }
    }

    public bool AutoSwitchProfiles
    {
        get => Config.AutoSwitchProfiles;
        set
        {
            if (Config.AutoSwitchProfiles != value)
            {
                Config.AutoSwitchProfiles = value;
                _host.SaveConfigSoon();
                Raise();
            }
        }
    }

    public bool StartWithWindows
    {
        get => Config.StartWithWindows;
        set
        {
            if (Config.StartWithWindows == value)
            {
                return;
            }

            Config.StartWithWindows = value;
            if (!Autostart.Set(value, _host.ExePath, _host.AutostartKeyPath))
            {
                Config.StartWithWindows = !value;
                _host.Engine.Notice(Loc.T("settings.autostart.failed"));
            }

            _host.SaveConfigSoon();
            Raise();
        }
    }

    public bool StartMinimized
    {
        get => Config.StartMinimized;
        set
        {
            if (Config.StartMinimized != value)
            {
                Config.StartMinimized = value;
                _host.SaveConfigSoon();
                Raise();
            }
        }
    }

    public bool CloseToTray
    {
        get => Config.CloseToTray;
        set
        {
            if (Config.CloseToTray != value)
            {
                Config.CloseToTray = value;
                _host.SaveConfigSoon();
                Raise();
            }
        }
    }

    public string DataFolder => AppPaths.Root;

    private void OnLanguage(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == "Item[]")
        {
            RaiseAll();
            if (Decks.Count > 0)
            {
                _refreshing = true;
                var selected = _selectedDeck;
                Decks[0] = new DeckChoice("", Loc.T("settings.deck.auto"));
                _selectedDeck = null;
                SelectedDeck = Decks.FirstOrDefault(d => d.Path == (selected?.Path ?? "")) ?? Decks[0];
                _refreshing = false;
            }
        }
    }

    public void Dispose() => Loc.Instance.PropertyChanged -= OnLanguage;
}
