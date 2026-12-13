using System.Diagnostics;
using Avalonia;
using VirtualPacDrive.Core.Util;
using VirtualPacDrive.UI;
using VirtualPacDrive.UI.Localization;
using VirtualPacDrive.UI.Services;
using UiApp = VirtualPacDrive.UI.App;

namespace VirtualPacDrive.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Jobs without a window (the installer, "install into MFME" with administrator rights).
        Log.Init(AppPaths.LogFile);
        if (CommandLine.TryRunHeadless(args) is { } exitCode)
        {
            return exitCode;
        }

        // "Restart as administrator": the new copy waits until the old one has gone, so the "only one" lock is free.
        if (CommandLine.ValueOf(args, "--wait-pid") is { } pidText && int.TryParse(pidText, out int pid))
        {
            WaitForExit(pid);
        }

        // A copy that has its own data folder (VIRTUAL_PACDRIVE_HOME: tests, a second set-up) is its own "only one".
        string? home = Environment.GetEnvironmentVariable("VIRTUAL_PACDRIVE_HOME");
        using var instance = string.IsNullOrEmpty(home)
            ? SingleInstance.Acquire()
            : SingleInstance.Acquire("VirtualPacDrive.App." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(home.ToLowerInvariant())))[..8]);
        if (!instance.IsFirst)
        {
            instance.AskFirstToShow();
            return 0;
        }

        try
        {
            var host = AppHost.CreateDefault(new NoPlatform());
            UiApp.Host = host;
            UiApp.Instance = instance;
            UiApp.StartHidden = CommandLine.HasFlag(args, CommandLine.Minimized) || host.Config.StartMinimized;
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            Log.Error("The program stopped unexpectedly", ex);
            NativeMessage.Show("Virtual PacDrive", Loc.F("fatal.text", ex.Message, AppPaths.LogFile));
            return 1;
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<UiApp>().UsePlatformDetect().LogToTrace();

    private static void WaitForExit(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            process.WaitForExit(15000);
        }
        catch (ArgumentException)
        {
            // Already gone.
        }
    }
}
