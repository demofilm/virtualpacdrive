using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text;
using System.Windows.Input;
using Avalonia.Media;
using VirtualPacDrive.Core.Engine;
using VirtualPacDrive.Core.Model;
using VirtualPacDrive.Core.Util;
using VirtualPacDrive.UI.Localization;

namespace VirtualPacDrive.UI.ViewModels;

/// <summary>One lamp of the live view (channel 0-31).</summary>
public sealed class LampViewModel(int channel) : ObservableObject
{
    private bool _lit;

    public int Channel { get; } = channel;

    /// <summary>Lamps 0-15 are the first virtual PacDrive, 16-31 the second.</summary>
    public bool SecondDevice => Channel >= 16;

    public bool IsLit
    {
        get => _lit;
        set
        {
            if (Set(ref _lit, value))
            {
                Raise(nameof(Fill));
            }
        }
    }

    private static readonly IBrush Dark = UiColors.Brush("#252A31");
    private static readonly IBrush Amber = UiColors.Brush(Presets.Amber);
    private static readonly IBrush Cyan = UiColors.Brush(Presets.Cyan);

    /// <summary>Dark when off; amber (first PacDrive) or cyan (second) when on.</summary>
    public IBrush Fill => !_lit ? Dark : SecondDevice ? Cyan : Amber;
}

/// <summary>
/// The "Diagnostics" page: what the machines are doing right now (the 32 lamps), counters, the log, and the buttons that
/// help when something does not work (lamp test, a pretend MFME, copy everything for an e-mail).
/// </summary>
public sealed class DiagnosticsViewModel : ObservableObject, IDisposable
{
    private readonly AppHost _host;
    private string _counters = "";
    private string _linkLamps = "";
    private string _log = "";
    private int _logLines;
    private bool _demoRunning;
    private string _demoText = "";

    public DiagnosticsViewModel(AppHost host)
    {
        _host = host;
        Lamps = [.. Enumerable.Range(0, 32).Select(i => new LampViewModel(i))];
        CopyCommand = new AsyncCommand(CopyAsync);
        LampTestCommand = new AsyncCommand(() => _host.Engine.LampTestAsync());
        DemoCommand = new AsyncCommand(DemoAsync, () => _host.Engine.Shared is not null && !_demoRunning);
        OpenLogFolderCommand = new RelayCommand(() => _host.Platform.Open(Path.GetDirectoryName(AppPaths.LogFile) ?? AppPaths.Root));
        ClearLogCommand = new RelayCommand(() => { Log.Clear(); _logLines = -1; Refresh(); });
        Loc.Instance.PropertyChanged += OnLanguage;
    }

    public ObservableCollection<LampViewModel> Lamps { get; }

    public ICommand CopyCommand { get; }

    public ICommand LampTestCommand { get; }

    public ICommand DemoCommand { get; }

    public ICommand OpenLogFolderCommand { get; }

    public ICommand ClearLogCommand { get; }

    /// <summary>The page is on screen (the log is only refreshed then).</summary>
    public bool IsVisible { get; set; }

    public string Counters
    {
        get => _counters;
        private set => Set(ref _counters, value);
    }

    /// <summary>The lamps MSME Link reports as lit, by MSME's own lamp numbers (not the PacDrive channels above).</summary>
    public string LinkLamps
    {
        get => _linkLamps;
        private set => Set(ref _linkLamps, value);
    }

    public string LogText
    {
        get => _log;
        private set => Set(ref _log, value);
    }

    public string DemoText
    {
        get => _demoText;
        private set => Set(ref _demoText, value);
    }

    /// <summary>Called by the window's timer.</summary>
    public void Refresh()
    {
        var engine = _host.Engine;
        foreach (var lamp in Lamps)
        {
            lamp.IsLit = engine.BusLamp(lamp.Channel);
        }

        var lit = engine.Link.IsConnected ? engine.Link.LitLamps() : [];
        LinkLamps = !engine.Link.IsConnected
            ? Loc.T("diag.linklamps.off")
            : lit.Count == 0
                ? Loc.T("diag.linklamps.none")
                : Loc.F("diag.linklamps", string.Join(", ", lit.Select(l => l.Value >= 250 ? l.Key.ToString() : $"{l.Key} ({l.Value * 100 / 255}%)")));

        Counters = Loc.F("diag.counters", engine.LinkPressesSent, engine.KeysTyped, engine.PressesBlocked,
            engine.LastNotice.Length > 0 ? engine.LastNotice : "-");

        if (IsVisible)
        {
            var lines = Log.Snapshot();
            if (lines.Count != _logLines)
            {
                _logLines = lines.Count;
                var sb = new StringBuilder();
                foreach (string line in lines.TakeLast(200))
                {
                    sb.AppendLine(line);
                }

                LogText = sb.ToString();
            }
        }
    }

    private async Task CopyAsync()
    {
        await _host.Platform.CopyTextAsync(DiagnosticsReport.Build(_host.Engine));
        _host.Engine.Notice(Loc.T("diag.copied"));
    }

    // Lights the lamps of both virtual PacDrives one after the other, through the same shared memory the DLL uses:
    // proves "MFME lamp -> deck key" without MFME. Only when no real program is using the DLL.
    private async Task DemoAsync()
    {
        var shared = _host.Engine.Shared;
        if (shared is null)
        {
            return;
        }

        if (_host.Engine.Mfme.Active)
        {
            DemoText = Loc.T("diag.demo.busy");
            return;
        }

        if (!shared.IsOpen)
        {
            shared.Open();
        }

        _demoRunning = true;
        DemoText = Loc.T("diag.demo.running");
        try
        {
            for (int bit = 0; bit < 32; bit++)
            {
                shared.WriteForTest(bit / 16, (ushort)(1 << (bit % 16)), devices: 2);
                if (bit == 16)
                {
                    shared.WriteForTest(0, 0, devices: 2);
                }

                await Task.Delay(90);
            }

            shared.WriteForTest(1, 0, devices: 2);
            await Task.Delay(150);
        }
        finally
        {
            shared.ClearBlock();
            _demoRunning = false;
            DemoText = Loc.T("diag.demo.done");
        }
    }

    private void OnLanguage(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == "Item[]")
        {
            RaiseAll();
        }
    }

    public void Dispose() => Loc.Instance.PropertyChanged -= OnLanguage;
}
