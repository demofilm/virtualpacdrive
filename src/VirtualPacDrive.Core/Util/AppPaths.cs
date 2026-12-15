namespace VirtualPacDrive.Core.Util;

/// <summary>Where the program keeps its files. <c>VIRTUAL_PACDRIVE_HOME</c> moves all of it (the tests use that).</summary>
public static class AppPaths
{
    public static string Root
    {
        get
        {
            string? overridden = Environment.GetEnvironmentVariable("VIRTUAL_PACDRIVE_HOME");
            return !string.IsNullOrWhiteSpace(overridden)
                ? overridden
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VirtualPacDrive");
        }
    }

    public static string ConfigFile => Path.Combine(Root, "config.json");

    /// <summary>The id and secret this program pairs with MSME under (MSME Link). A secret: not for diagnostics, not for sharing.</summary>
    public static string LinkFile => Path.Combine(Root, "msme-link.json");

    public static string ProfilesFolder => Path.Combine(Root, "profiles");

    public static string LogFile => Path.Combine(Root, "logs", "virtualpacdrive.log");

    /// <summary>Read by the PacDrive replacement DLL: how many virtual PacDrives to announce.</summary>
    public static string ShimIni => Path.Combine(Root, "shim.ini");

    /// <summary>MSME's own data folder (settings.json, PacDriveMapping.json).</summary>
    public static string DefaultMsmeFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MSME");

    /// <summary>The folder the program is installed in.</summary>
    public static string AppFolder => AppContext.BaseDirectory;

    /// <summary>Where the installer puts the two replacement DLLs (x64\PacDrive64.dll, x86\PacDrive32.dll).</summary>
    public static string ShimSourceFolder => Path.Combine(AppFolder, "shim");
}
