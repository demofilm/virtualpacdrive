using Avalonia;
using Avalonia.Headless;

namespace VirtualPacDrive.Tests.Ui;

/// <summary>Builds the Avalonia application for the tests: the real <see cref="VirtualPacDrive.UI.App"/> (styles and all), drawn with Skia into memory.</summary>
public static class UiTestEntry
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<VirtualPacDrive.UI.App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>
/// Avalonia allows one application per process, so every UI test shares one headless session and runs on its UI thread
/// (view models use timers and the dispatcher, so they cannot be created anywhere else).
/// </summary>
internal static class Ui
{
    private static readonly object Gate = new();
    private static HeadlessUnitTestSession? _session;

    private static HeadlessUnitTestSession Session
    {
        get
        {
            lock (Gate)
            {
                return _session ??= HeadlessUnitTestSession.StartNew(typeof(UiTestEntry));
            }
        }
    }

    public static void Run(Action action) =>
        Session.Dispatch(action, CancellationToken.None).GetAwaiter().GetResult();

    public static T Run<T>(Func<T> func) =>
        Session.Dispatch(func, CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>
    /// Runs an async test body on the UI thread and waits until it has really finished. (A plain <c>Dispatch(Func&lt;Task&gt;)</c>
    /// picks the overload for "a function that returns something", hands back the unfinished task and so lets the test pass
    /// before anything after its first <c>await</c> has run: the body is wrapped so that the right overload is used.)
    /// </summary>
    public static void RunAsync(Func<Task> action) =>
        Session.Dispatch(async () =>
        {
            await action();
            return 0;
        }, CancellationToken.None).GetAwaiter().GetResult();
}
