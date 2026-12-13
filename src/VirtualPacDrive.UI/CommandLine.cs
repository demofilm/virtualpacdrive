using VirtualPacDrive.Core.Config;
using VirtualPacDrive.Core.Mfme;
using VirtualPacDrive.Core.UsbIp;
using VirtualPacDrive.Core.Util;

namespace VirtualPacDrive.UI;

/// <summary>
/// The few things the program does from the command line, without a window: the installer and the "install into MFME" button
/// (which asks Windows for administrator rights) run these. The exit code is 0 for success.
/// </summary>
public static class CommandLine
{
    public const string InstallShim = "--install-shim";
    public const string UninstallShim = "--uninstall-shim";
    public const string UninstallConfiguredShim = "--uninstall-configured-shim";
    public const string InstallUsbDriver = "--install-usbip-driver";
    public const string Minimized = "--minimized";

    public static bool HasFlag(string[] args, string flag) =>
        args.Any(a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));

    /// <summary>The argument after <paramref name="flag"/>, or null.</summary>
    public static string? ValueOf(string[] args, string flag)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals(flag, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    /// <summary>Runs a command that needs no window. Null when the arguments are for the normal program.</summary>
    public static int? TryRunHeadless(string[] args)
    {
        if (ValueOf(args, InstallShim) is { } installDir)
        {
            return Report(ShimInstaller.Install(installDir));
        }

        if (ValueOf(args, UninstallShim) is { } removeDir)
        {
            return Report(ShimInstaller.Uninstall(removeDir));
        }

        if (HasFlag(args, InstallUsbDriver))
        {
            // 0 = installed (or was); anything else = the installer's own code, or -1 when it was not there.
            int code = UsbIpTool.InstallDriver();
            return code == 0 ? 0 : code < 0 ? 2 : 1;
        }

        if (HasFlag(args, UninstallConfiguredShim))
        {
            // The uninstaller: take the replacement DLLs out of the MFME folder this program put them in, if any.
            string folder = AppConfig.Load().MfmeFolder;
            if (folder.Length == 0 || !Directory.Exists(folder))
            {
                Log.Info("Uninstall: no MFME folder to clean");
                return 0;
            }

            return Report(ShimInstaller.Uninstall(folder));
        }

        return null;
    }

    private static int Report(ShimResult result)
    {
        foreach (string line in result.Done)
        {
            Log.Info($"shim: {line}");
        }

        if (result.Success)
        {
            Log.Info($"shim: {result.Message}");
        }
        else
        {
            Log.Error($"shim: {result.Message}");
        }

        return result.Success ? 0 : 1;
    }
}
