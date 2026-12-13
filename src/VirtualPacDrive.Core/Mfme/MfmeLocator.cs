using System.Diagnostics;
using VirtualPacDrive.Core.Util;

namespace VirtualPacDrive.Core.Mfme;

/// <summary>Finds where MFME is installed, so nobody has to browse for it.</summary>
public static class MfmeLocator
{
    /// <summary>
    /// Folders that contain an MFME program: first where a running MFME lives, then the usual places.
    /// <paramref name="roots"/> replaces the usual places (the tests use that).
    /// </summary>
    public static IReadOnlyList<string> Find(IEnumerable<string>? roots = null, bool includeRunning = true)
    {
        var found = new List<string>();

        if (includeRunning)
        {
            foreach (string folder in RunningFolders())
            {
                Add(found, folder);
            }
        }

        foreach (string root in roots ?? UsualRoots())
        {
            try
            {
                if (!Directory.Exists(root))
                {
                    continue;
                }

                if (HasProgram(root))
                {
                    Add(found, root);
                }

                foreach (string dir in Directory.EnumerateDirectories(root))
                {
                    string name = Path.GetFileName(dir);
                    if (name.Contains("mfme", StringComparison.OrdinalIgnoreCase)
                        || name.Contains("fruit", StringComparison.OrdinalIgnoreCase))
                    {
                        if (HasProgram(dir))
                        {
                            Add(found, dir);
                        }
                        else
                        {
                            // "C:\MFME\MFME v20\MFME.exe": one level deeper.
                            foreach (string inner in SafeDirectories(dir).Where(HasProgram))
                            {
                                Add(found, inner);
                            }
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Debug($"MFME search in {root} skipped: {ex.Message}");
            }
        }

        return found;
    }

    public static bool HasProgram(string folder)
    {
        try
        {
            return Directory.Exists(folder) && ShimInstaller.FindPrograms(folder).Count > 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static IEnumerable<string> UsualRoots()
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var roots = new List<string>
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            profile,
            Path.Combine(profile, "Downloads"),
        };

        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady))
        {
            roots.Add(drive.RootDirectory.FullName);
        }

        return roots.Where(r => !string.IsNullOrEmpty(r)).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> RunningFolders()
    {
        var folders = new List<string>();
        try
        {
            foreach (var process in Process.GetProcesses())
            {
                try
                {
                    if (process.ProcessName.Contains("mfme", StringComparison.OrdinalIgnoreCase)
                        && process.MainModule?.FileName is { } file
                        && Path.GetDirectoryName(file) is { } folder)
                    {
                        folders.Add(folder);
                    }
                }
                catch (Exception)
                {
                    // A 32-bit program or one we may not look into: no path.
                }
                finally
                {
                    process.Dispose();
                }
            }
        }
        catch (Exception)
        {
            // No process list: no running MFME to find.
        }

        return folders;
    }

    private static IEnumerable<string> SafeDirectories(string folder)
    {
        try
        {
            return Directory.EnumerateDirectories(folder).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static void Add(List<string> list, string folder)
    {
        string full = Path.GetFullPath(folder).TrimEnd('\\');
        if (!list.Contains(full, StringComparer.OrdinalIgnoreCase))
        {
            list.Add(full);
        }
    }
}
