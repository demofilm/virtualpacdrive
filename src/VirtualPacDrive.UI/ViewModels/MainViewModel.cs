using System.ComponentModel;
using System.Windows.Input;
using Avalonia.Threading;
using VirtualPacDrive.Core.Util;
using VirtualPacDrive.UI.Localization;

namespace VirtualPacDrive.UI.ViewModels;

/// <summary>The window: five pages, a status bar, and one timer that keeps everything in step with the engine.</summary>
public sealed class MainViewModel : ObservableObject, IDisposable
{
    public const int PageDeck = 0;
    public const int PageConnections = 1;
    public const int PageSettings = 2;
    public const int PageDiagnostics = 3;
    public const int PageHelp = 4;

    private readonly AppHost _host;
    private DispatcherTimer? _timer;
    private int _page;
    private string _notice = "";
    private string _lastEngineNotice = "";
    private long _noticeSince;
    private long _lastVersion = -1;

    public MainViewModel(AppHost host)
    {
        _host = host;
        Deck = new DeckViewModel(host);
        Connections = new ConnectionsViewModel(host);
        Settings = new SettingsViewModel(host);
        Diagnostics = new DiagnosticsViewModel(host);
        Help = new HelpViewModel(host);

        GoCommand = new RelayCommand(p => Page = p is int i ? i : int.TryParse(p as string, out int n) ? n : 0);
        HelpCommand = new AsyncCommand(() => Help.OpenManualAsync());
        Failure.Reported += OnFailure;
        Loc.Instance.PropertyChanged += OnLanguage;
        Tick();
    }

    public AppHost Host => _host;

    public DeckViewModel Deck { get; }

    public ConnectionsViewModel Connections { get; }

    public SettingsViewModel Settings { get; }

    public DiagnosticsViewModel Diagnostics { get; }

    public HelpViewModel Help { get; }

    public ICommand GoCommand { get; }

    public ICommand HelpCommand { get; }

    public StatusItem DeckStatus => Connections.DeckStatus;

    public StatusItem MsmeStatus => Connections.MsmeStatus;

    public StatusItem MfmeStatus => Connections.MfmeStatus;

    public string Title => "Virtual PacDrive";

    public int Page
    {
        get => _page;
        set
        {
            value = Math.Clamp(value, PageDeck, PageHelp);
            if (!Set(ref _page, value))
            {
                return;
            }

            Raise(nameof(IsDeckPage));
            Raise(nameof(IsConnectionsPage));
            Raise(nameof(IsSettingsPage));
            Raise(nameof(IsDiagnosticsPage));
            Raise(nameof(IsHelpPage));
            Diagnostics.IsVisible = value == PageDiagnostics;
            if (value != PageDeck)
            {
                // "Show lit" lights the real deck too: never leave it on behind another page.
                Deck.ShowLit = false;
            }

            if (value == PageConnections)
            {
                Connections.Refresh(force: true);
            }

            if (value == PageSettings)
            {
                Settings.RefreshDecks();
            }

            Tick();
        }
    }

    public bool IsDeckPage => _page == PageDeck;

    public bool IsConnectionsPage => _page == PageConnections;

    public bool IsSettingsPage => _page == PageSettings;

    public bool IsDiagnosticsPage => _page == PageDiagnostics;

    public bool IsHelpPage => _page == PageHelp;

    public string ProfileName => _host.Engine.ActiveProfile.Name;

    /// <summary>The last thing worth telling: a key that was not typed, a setting that failed ... fades after a while.</summary>
    public string Notice
    {
        get => _notice;
        private set
        {
            if (Set(ref _notice, value))
            {
                Raise(nameof(HasNotice));
            }
        }
    }

    public bool HasNotice => _notice.Length > 0;

    /// <summary>Starts the timer (the window does this when it opens).</summary>
    public void StartTimer()
    {
        if (_timer is not null)
        {
            return;
        }

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    public void StopTimer()
    {
        _timer?.Stop();
        _timer = null;
    }

    /// <summary>One round of "look at the engine and update what is on screen". Tests call this directly.</summary>
    public void Tick()
    {
        var engine = _host.Engine;
        long version = engine.Version;
        bool changed = version != _lastVersion;
        _lastVersion = version;

        Deck.Tick();
        Connections.Refresh();
        Settings.Tick();
        if (_page == PageDiagnostics)
        {
            Diagnostics.Refresh();
        }

        if (changed)
        {
            Raise(nameof(ProfileName));
        }

        // The engine keeps its last notice for ever; the status bar shows it for a while.
        string text = engine.LastNotice;
        long now = Environment.TickCount64;
        if (text != _lastEngineNotice)
        {
            _lastEngineNotice = text;
            _noticeSince = now;
            Notice = text;
        }
        else if (_notice.Length > 0 && now - _noticeSince > 12000)
        {
            Notice = "";
        }
    }

    private void OnFailure(Exception ex)
    {
        _host.Engine.Notice(Loc.F("main.error", ex.Message));
    }

    private void OnLanguage(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == "Item[]")
        {
            RaiseAll();
        }
    }

    public void Dispose()
    {
        StopTimer();
        Failure.Reported -= OnFailure;
        Loc.Instance.PropertyChanged -= OnLanguage;
        Deck.Dispose();
        Connections.Dispose();
        Settings.Dispose();
        Diagnostics.Dispose();
    }
}
