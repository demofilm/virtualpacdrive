using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using VirtualPacDrive.Core.Util;
using VirtualPacDrive.UI.Localization;
using VirtualPacDrive.UI.Services;
using VirtualPacDrive.UI.Views;

namespace VirtualPacDrive.UI;

/// <summary>
/// The application: owns the window and the tray icon. The program (VirtualPacDrive.App) puts the <see cref="Host"/> here before
/// it starts; without one (designer, tests) nothing is created and a test builds its own window.
/// </summary>
public sealed class App : Application
{
    private MainWindow? _window;
    private TrayIcon? _tray;
    private NativeMenuItem? _showItem;
    private NativeMenuItem? _quitItem;
    private bool _quitting;

    /// <summary>Set by Program before the application starts.</summary>
    public static AppHost? Host { get; set; }

    /// <summary>Start in the tray, without showing the window.</summary>
    public static bool StartHidden { get; set; }

    /// <summary>Asks the first instance to show its window (a second start).</summary>
    public static SingleInstance? Instance { get; set; }

    public static bool IsQuitting { get; private set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && Host is { } host)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _window = new MainWindow();
            _window.Attach(host);
            host.Platform = new AvaloniaPlatform(() => _window, Quit);
            _window.Closing += OnWindowClosing;

            if (!StartHidden)
            {
                desktop.MainWindow = _window;
                _window.Show();
            }

            BuildTray(host);
            Instance?.Listen(() => Dispatcher.UIThread.Post(ShowWindow));
            desktop.Exit += (_, _) => Cleanup();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void BuildTray(AppHost host)
    {
        try
        {
            var icon = new WindowIcon(AssetLoader.Open(new Uri("avares://VirtualPacDrive.UI/Assets/app.ico")));
            _showItem = new NativeMenuItem(Loc.T("tray.show"));
            _showItem.Click += (_, _) => ShowWindow();
            _quitItem = new NativeMenuItem(Loc.T("tray.quit"));
            _quitItem.Click += (_, _) => Quit();
            var menu = new NativeMenu { _showItem, new NativeMenuItemSeparator(), _quitItem };

            _tray = new TrayIcon { Icon = icon, ToolTipText = "Virtual PacDrive", Menu = menu, IsVisible = true };
            _tray.Clicked += (_, _) => ShowWindow();
            TrayIcon.SetIcons(this, [_tray]);

            Loc.Instance.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == "Item[]")
                {
                    if (_showItem is not null)
                    {
                        _showItem.Header = Loc.T("tray.show");
                    }

                    if (_quitItem is not null)
                    {
                        _quitItem.Header = Loc.T("tray.quit");
                    }
                }
            };
        }
        catch (Exception ex)
        {
            // No tray (a locked-down desktop): the window still works; closing it then ends the program.
            Log.Warn($"Tray icon not available: {ex.Message}");
            host.Config.CloseToTray = false;
        }
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_quitting || Host is null)
        {
            return;
        }

        if (Host.Config.CloseToTray && _tray is not null)
        {
            e.Cancel = true;
            _window?.Hide();
            Log.Info("Window hidden to the tray");
            return;
        }

        Quit();
    }

    public void ShowWindow()
    {
        if (_window is null)
        {
            return;
        }

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: null } desktop)
        {
            desktop.MainWindow = _window;
        }

        if (!_window.IsVisible)
        {
            _window.Show();
        }

        if (_window.WindowState == WindowState.Minimized)
        {
            _window.WindowState = WindowState.Normal;
        }

        _window.Activate();
    }

    public void Quit()
    {
        if (_quitting)
        {
            return;
        }

        _quitting = true;
        IsQuitting = true;
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
    }

    private void Cleanup()
    {
        try
        {
            _window?.Detach();
            _tray?.Dispose();
            Host?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Error("Closing down failed", ex);
        }
    }
}
