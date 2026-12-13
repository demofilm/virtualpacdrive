using VirtualPacDrive.Core.Util;

namespace VirtualPacDrive.Core.Input;

/// <summary>
/// Notices which window the user is working in (the title of an MFME window shows the machine that is loaded), so the deck can
/// switch to the profile of that machine by itself. Polls a few times a second: cheap, and no hooks in other programs.
/// </summary>
public sealed class ForegroundWatcher : IDisposable
{
    private readonly Func<ForegroundInfo?> _source;
    private readonly int _intervalMs;
    private CancellationTokenSource? _cts;
    private ForegroundInfo? _last;

    public ForegroundWatcher(Func<ForegroundInfo?>? source = null, int intervalMs = 400)
    {
        _source = source ?? Win32.GetForeground;
        _intervalMs = Math.Max(20, intervalMs);
    }

    public ForegroundInfo? Current => _last;

    /// <summary>The active window changed (another window, or the same window with another title). Background thread.</summary>
    public event Action<ForegroundInfo?>? Changed;

    public void Start()
    {
        if (_cts is not null)
        {
            return;
        }

        var cts = _cts = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(_intervalMs));
            try
            {
                Poll();
                while (await timer.WaitForNextTickAsync(cts.Token).ConfigureAwait(false))
                {
                    Poll();
                }
            }
            catch (OperationCanceledException)
            {
                // Stopped.
            }
        });
    }

    public void Stop()
    {
        var cts = _cts;
        _cts = null;
        cts?.Cancel();
        cts?.Dispose();
    }

    /// <summary>Looks once. True when the active window is not the one seen last time.</summary>
    public bool Poll()
    {
        ForegroundInfo? now;
        try
        {
            now = _source();
        }
        catch (Exception ex)
        {
            Log.Warn($"Looking at the active window failed: {ex.Message}");
            return false;
        }

        var before = _last;
        bool same = (before is null && now is null)
                    || (before is not null && now is not null
                        && before.Handle == now.Handle && before.Title == now.Title && before.ProcessName == now.ProcessName);
        if (same)
        {
            return false;
        }

        _last = now;
        try
        {
            Changed?.Invoke(now);
        }
        catch (Exception ex)
        {
            Log.Error("A window-change handler failed", ex);
        }

        return true;
    }

    public void Dispose() => Stop();
}
