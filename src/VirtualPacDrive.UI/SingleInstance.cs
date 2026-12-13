namespace VirtualPacDrive.UI;

/// <summary>
/// Only one Virtual PacDrive may run (two would fight over the deck and the MSME link). A second start asks the first to show its
/// window and ends.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _show;
    private RegisteredWaitHandle? _registration;

    private SingleInstance(Mutex mutex, EventWaitHandle show, bool isFirst)
    {
        _mutex = mutex;
        _show = show;
        IsFirst = isFirst;
    }

    /// <summary>This process is the first one: it keeps running.</summary>
    public bool IsFirst { get; }

    public static SingleInstance Acquire(string name = "VirtualPacDrive.App")
    {
        var mutex = new Mutex(true, $@"Local\{name}.Mutex", out bool created);
        var show = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\{name}.Show");
        return new SingleInstance(mutex, show, created);
    }

    /// <summary>The first instance: call <paramref name="onShow"/> whenever a later start asks for the window.</summary>
    public void Listen(Action onShow) =>
        _registration = ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => onShow(), null, Timeout.Infinite, executeOnlyOnce: false);

    /// <summary>A later instance: tell the first one to come to the front.</summary>
    public void AskFirstToShow() => _show.Set();

    public void Dispose()
    {
        _registration?.Unregister(null);
        _show.Dispose();
        if (IsFirst)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Released on another thread: Windows frees it when the process ends.
            }
        }

        _mutex.Dispose();
    }
}
