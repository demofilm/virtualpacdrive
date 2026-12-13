using System.Security.Cryptography;
using System.Text.Json;
using VirtualPacDrive.Core.Util;

namespace VirtualPacDrive.Core.Mfme;

public enum ShimState
{
    /// <summary>No PacDrive DLL of this name in the folder.</summary>
    Missing,

    /// <summary>Our replacement is there.</summary>
    Ours,

    /// <summary>Another PacDrive DLL (probably Ultimarc's) is there.</summary>
    Other,
}

public sealed record ShimFile(string Name, string Bits, string Path, ShimState State, bool BackupExists);

public sealed record ShimResult(bool Success, string Message, IReadOnlyList<string> Done);

/// <summary>
/// Puts the PacDrive replacement DLLs next to MFME (or any other program that loads PacDrive32.dll / PacDrive64.dll) and takes
/// them away again. An existing Ultimarc DLL is moved aside as "&lt;name&gt;.original" and put back on removal.
/// </summary>
public static class ShimInstaller
{
    public const string Marker = "VirtualPacDrive.shim.json";
    public const string ExportMarker = "VpdShimVersion";

    private static readonly (string Name, string Arch, string Bits)[] Targets =
    [
        ("PacDrive64.dll", "x64", "64-bit"),
        ("PacDrive32.dll", "x86", "32-bit"),
    ];

    /// <summary>Where the replacement DLL for <paramref name="arch"/> ("x64", "x86") is kept: next to the program, or in the build output while developing.</summary>
    public static string? SourceDll(string arch, string? root = null)
    {
        string name = arch == "x64" ? "PacDrive64.dll" : "PacDrive32.dll";
        var candidates = new List<string>();
        if (root is not null)
        {
            candidates.Add(Path.Combine(root, arch, name));
        }
        else
        {
            candidates.Add(Path.Combine(AppPaths.ShimSourceFolder, arch, name));

            // Running from the build folder: walk up to the repository's shim\out.
            for (var dir = new DirectoryInfo(AppPaths.AppFolder); dir is not null; dir = dir.Parent)
            {
                candidates.Add(Path.Combine(dir.FullName, "shim", "out", arch, name));
            }
        }

        return candidates.FirstOrDefault(File.Exists);
    }

    public static bool IsOurShim(string path) => PeInfo.TryRead(path)?.HasExport(ExportMarker) == true;

    /// <summary>
    /// Can the file be opened for reading, the way a program that has loaded the DLL still allows? False when another program holds it
    /// open exclusively: then nobody can tell whose file it is, which is not the same as "not ours".
    /// </summary>
    private static bool CanRead(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>What is in the program's folder under the two PacDrive DLL names.</summary>
    public static IReadOnlyList<ShimFile> Inspect(string folder) =>
    [
        .. Targets.Select(t =>
        {
            string path = Path.Combine(folder, t.Name);
            var state = !File.Exists(path) ? ShimState.Missing : IsOurShim(path) ? ShimState.Ours : ShimState.Other;
            return new ShimFile(t.Name, t.Bits, path, state, File.Exists(path + ".original"));
        }),
    ];

    /// <summary>MFME programs in the folder with their bitness: "MFME.exe (64-bit)".</summary>
    public static IReadOnlyList<(string Exe, string Bits)> FindPrograms(string folder)
    {
        var found = new List<(string, string)>();
        try
        {
            foreach (string exe in Directory.EnumerateFiles(folder, "*.exe"))
            {
                string name = Path.GetFileName(exe);
                if (name.Contains("mfme", StringComparison.OrdinalIgnoreCase) || name.Contains("fruit", StringComparison.OrdinalIgnoreCase))
                {
                    if (PeInfo.TryRead(exe) is { } pe)
                    {
                        found.Add((name, pe.Bits));
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Folder {folder} could not be searched: {ex.Message}");
        }

        return found;
    }

    /// <summary>Can this program create a file in the folder (false in Program Files without administrator rights)?</summary>
    public static bool CanWrite(string folder)
    {
        try
        {
            if (!Directory.Exists(folder))
            {
                return false;
            }

            string probe = Path.Combine(folder, $".vpd-write-test-{Environment.ProcessId}.tmp");
            using (File.Create(probe, 1, FileOptions.DeleteOnClose))
            {
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Installs both replacement DLLs (a 64-bit MFME loads PacDrive64.dll, a 32-bit one PacDrive32.dll; having both is harmless).</summary>
    public static ShimResult Install(string folder, string? sourceRoot = null)
    {
        if (!Directory.Exists(folder))
        {
            return new ShimResult(false, $"Folder not found: {folder}", []);
        }

        var done = new List<string>();
        foreach (var (name, arch, _) in Targets)
        {
            string? source = SourceDll(arch, sourceRoot);
            if (source is null)
            {
                return new ShimResult(false, $"The replacement DLL for {arch} was not found next to the program (shim\\{arch}\\{name}).", done);
            }

            string target = Path.Combine(folder, name);
            try
            {
                if (File.Exists(target) && !IsOurShim(target))
                {
                    string backup = target + ".original";
                    if (!File.Exists(backup))
                    {
                        File.Move(target, backup);
                        done.Add($"{name} saved as {name}.original");
                    }
                    else
                    {
                        // A backup of the real one is already there: the file in the way is something we put there earlier or a newer copy.
                        File.Delete(target);
                    }
                }

                File.Copy(source, target, overwrite: true);
                if (!SameContent(source, target))
                {
                    return new ShimResult(false, $"{name}: the copy does not match the source.", done);
                }

                done.Add($"{name} installed");
            }
            catch (UnauthorizedAccessException)
            {
                return new ShimResult(false, $"No permission to write {name} in {folder}. Close MFME if it is running; otherwise start Virtual PacDrive as administrator once, or move MFME out of Program Files.", done);
            }
            catch (IOException ex)
            {
                return new ShimResult(false, $"{name} is in use ({ex.Message}). Close MFME and try again.", done);
            }
        }

        try
        {
            File.WriteAllText(Path.Combine(folder, Marker),
                JsonSerializer.Serialize(new { installedAt = DateTime.Now, by = "Virtual PacDrive", files = Targets.Select(t => t.Name) }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Marker file not written: {ex.Message}");
        }

        Log.Info($"PacDrive replacement installed in {folder}");
        return new ShimResult(true, "Installed.", done);
    }

    /// <summary>Removes our DLLs and puts the originals back.</summary>
    public static ShimResult Uninstall(string folder)
    {
        var done = new List<string>();
        foreach (var (name, _, _) in Targets)
        {
            string target = Path.Combine(folder, name);
            try
            {
                if (File.Exists(target) && !CanRead(target))
                {
                    return new ShimResult(false, $"{name} is in use. Close MFME and try again.", done);
                }

                if (File.Exists(target) && IsOurShim(target))
                {
                    File.Delete(target);
                    done.Add($"{name} removed");
                }
                else if (File.Exists(target))
                {
                    done.Add($"{name} is not ours: left alone");
                    continue;
                }

                string backup = target + ".original";
                if (File.Exists(backup) && !File.Exists(target))
                {
                    File.Move(backup, target);
                    done.Add($"{name} restored");
                }
            }
            catch (UnauthorizedAccessException)
            {
                // Windows also answers "access denied" for a DLL a running program has loaded.
                return new ShimResult(false, $"{name} in {folder} cannot be changed. Close MFME if it is running; otherwise the folder is protected and needs administrator rights.", done);
            }
            catch (IOException ex)
            {
                return new ShimResult(false, $"{name} is in use ({ex.Message}). Close MFME and try again.", done);
            }
        }

        try
        {
            File.Delete(Path.Combine(folder, Marker));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The marker is only a note.
        }

        Log.Info($"PacDrive replacement removed from {folder}");
        return new ShimResult(true, "Removed.", done);
    }

    private static bool SameContent(string a, string b)
    {
        using var sha = SHA256.Create();
        using var fa = File.OpenRead(a);
        using var fb = File.OpenRead(b);
        return sha.ComputeHash(fa).AsSpan().SequenceEqual(sha.ComputeHash(fb));
    }
}
