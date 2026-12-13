namespace VirtualPacDrive.Tests.Support;

/// <summary>Finds the things the build made (the two replacement DLLs, the native test programs) from the test output folder.</summary>
internal static class RepoPaths
{
    public static string Root { get; } = FindRoot();

    public static string ShimOut => Path.Combine(Root, "shim", "out");

    public static string? Dll64 => Existing(Path.Combine(ShimOut, "x64", "PacDrive64.dll"));

    public static string? Dll32 => Existing(Path.Combine(ShimOut, "x86", "PacDrive32.dll"));

    public static string? NativeTest32 => Existing(Path.Combine(ShimOut, "x86", "shim_test.exe"));

    public static string? NativeTest64 => Existing(Path.Combine(ShimOut, "x64", "shim_test.exe"));

    private static string? Existing(string path) => File.Exists(path) ? path : null;

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "VirtualPacDrive.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("The repository root (VirtualPacDrive.slnx) was not found above the test folder.");
    }
}
