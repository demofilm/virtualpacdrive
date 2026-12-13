using System.Text;
using VirtualPacDrive.Core.Util;

namespace VirtualPacDrive.Core.Model;

/// <summary>Profiles on disk: one JSON file per profile, so they can be copied, e-mailed and backed up as they are.</summary>
public sealed class ProfileStore(string folder)
{
    public string Folder { get; } = folder;

    /// <summary>The names of all stored profiles, sorted.</summary>
    public IReadOnlyList<string> Names() => [.. LoadAll().Select(p => p.Name).Order(StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>All stored profiles; a file that cannot be read is skipped (and logged), never fatal.</summary>
    public IReadOnlyList<Profile> LoadAll()
    {
        var result = new List<Profile>();
        if (!Directory.Exists(Folder))
        {
            return result;
        }

        foreach (string file in Directory.EnumerateFiles(Folder, "*.json").Order(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var profile = Profile.FromJson(File.ReadAllText(file, Encoding.UTF8));
                if (result.All(p => !string.Equals(p.Name, profile.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    result.Add(profile);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                Log.Warn($"Profile {Path.GetFileName(file)} skipped: {ex.Message}");
            }
        }

        // One order everywhere (this list, the deck's "next profile" key, the window): by name.
        return [.. result.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    public Profile? Load(string name) =>
        LoadAll().FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Writes the profile; a profile of the same name is replaced. Written to a temp file first, so a crash cannot leave half a profile.</summary>
    public void Save(Profile profile)
    {
        profile.Normalize();
        Directory.CreateDirectory(Folder);
        string path = PathFor(profile.Name);
        string temp = path + ".tmp";
        File.WriteAllText(temp, profile.ToJson(), new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }

    public bool Delete(string name)
    {
        string path = PathFor(name);
        if (!File.Exists(path))
        {
            return false;
        }

        File.Delete(path);
        return true;
    }

    /// <summary>Renames by writing the new file first and then removing the old one.</summary>
    public void Rename(string oldName, string newName)
    {
        var profile = Load(oldName) ?? throw new FileNotFoundException($"Profile '{oldName}' not found.");
        if (Load(newName) is not null && !string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"A profile called '{newName}' already exists.");
        }

        profile.Name = newName;
        Save(profile);
        if (!string.Equals(PathFor(oldName), PathFor(newName), StringComparison.OrdinalIgnoreCase))
        {
            Delete(oldName);
        }
    }

    /// <summary>A name that is not taken yet: "X", "X (2)", "X (3)" ...</summary>
    public string UniqueName(string wanted)
    {
        var names = Names();
        if (names.All(n => !string.Equals(n, wanted, StringComparison.OrdinalIgnoreCase)))
        {
            return wanted;
        }

        for (int i = 2; ; i++)
        {
            string candidate = $"{wanted} ({i})";
            if (names.All(n => !string.Equals(n, candidate, StringComparison.OrdinalIgnoreCase)))
            {
                return candidate;
            }
        }
    }

    public Profile Import(string path)
    {
        var profile = Profile.FromJson(File.ReadAllText(path, Encoding.UTF8));
        profile.Name = UniqueName(profile.Name);
        Save(profile);
        return profile;
    }

    public void Export(Profile profile, string path) =>
        File.WriteAllText(path, profile.Clone().Normalize().ToJson(), new UTF8Encoding(false));

    /// <summary>
    /// Puts the ready-made profiles in an empty folder (only when there is no profile at all). <paramref name="textOf"/> may give a
    /// ready-made profile another name (in the language of the window) from its template id, and another description from the id
    /// with ".note" added; null keeps the built-in (English) texts.
    /// </summary>
    public void EnsureDefaults(IEnumerable<Profile>? extra = null, Func<string, string?>? textOf = null)
    {
        if (LoadAll().Count > 0)
        {
            return;
        }

        foreach (var profile in extra ?? [])
        {
            Save(profile);
        }

        foreach (var template in Templates.All.Where(t => t.Id != "empty"))
        {
            var profile = template.Create();
            if (textOf?.Invoke(template.Id) is { Length: > 0 } name)
            {
                profile.Name = name;
            }

            if (textOf?.Invoke(template.Id + ".note") is { Length: > 0 } note)
            {
                profile.Description = note;
            }

            Save(profile);
        }
    }

    private string PathFor(string name) => Path.Combine(Folder, FileNameFor(name) + ".json");

    /// <summary>The profile name made safe as a file name.</summary>
    public static string FileNameFor(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string([.. name.Trim().Select(c => invalid.Contains(c) ? '_' : c)]).TrimEnd('.', ' ');
        return cleaned.Length == 0 ? "profile" : cleaned;
    }
}
