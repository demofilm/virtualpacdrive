using System.Runtime.CompilerServices;
using VirtualPacDrive.Core.Util;

namespace VirtualPacDrive.Tests.Support;

/// <summary>
/// Before any test runs, the program's data folder (config, profiles, logs, shim.ini) is moved to a throw-away folder, so
/// no test can ever write into the real %AppData%\VirtualPacDrive of whoever runs the suite.
/// </summary>
internal static class TestHome
{
    public static string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"vpd-test-home-{Environment.ProcessId}");

    [ModuleInitializer]
    public static void Init()
    {
        Environment.SetEnvironmentVariable("VIRTUAL_PACDRIVE_HOME", Path);

        // No test may plug a virtual PacDrive into the PC it runs on (the tests of the USB code use a fake tool and say so).
        Environment.SetEnvironmentVariable(VirtualPacDrive.Core.UsbIp.UsbPacDrives.OffSwitch, "off");

        // One folder per test run: take it away again when the run ends (best effort: a log file may still be open).
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                if (Directory.Exists(Path))
                {
                    Directory.Delete(Path, recursive: true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        };
    }
}

public class TestHomeTests
{
    [Fact]
    public void Tests_never_use_the_real_app_data_folder()
    {
        string real = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VirtualPacDrive");
        Assert.False(string.Equals(real, AppPaths.Root, StringComparison.OrdinalIgnoreCase), "the tests must not use the real data folder");
        Assert.StartsWith(System.IO.Path.GetTempPath(), AppPaths.Root, StringComparison.OrdinalIgnoreCase);
    }
}
