using VirtualPacDrive.Core.Config;
using VirtualPacDrive.Core.Link;
using VirtualPacDrive.Core.Model;
using VirtualPacDrive.Core.Util;

namespace VirtualPacDrive.Core.Engine;

/// <summary>What is on the deck the very first time the program starts.</summary>
public static class FirstRun
{
    /// <summary>
    /// Puts the ready-made profiles in an empty profile folder. When MSME already has a key wiring for a real PacDrive, a profile
    /// made from that wiring comes first and becomes the active one (the deck then matches the cabinet the machines were set up for).
    /// Does nothing when there are profiles already. Returns the names of the profiles it made.
    /// <paramref name="textOf"/> gives the profiles their names and descriptions in the language of the window: "fromwiring" or a
    /// template id in, the name out; the same with ".note" added, the description out.
    /// </summary>
    public static IReadOnlyList<string> Seed(AppConfig config, ProfileStore store, Func<string, string?>? textOf = null)
    {
        if (store.LoadAll().Count > 0)
        {
            return [];
        }

        var extra = new List<Profile>();
        try
        {
            var wiring = MsmeFiles.PacDriveKeys(config.EffectiveMsmeFolder);
            if (wiring.Count > 0)
            {
                var fromWiring = Templates.FromWiring(wiring, textOf?.Invoke("fromwiring") is { Length: > 0 } wired ? wired : "My cabinet (from MSME wiring)");
                if (textOf?.Invoke("fromwiring.note") is { Length: > 0 } note)
                {
                    fromWiring.Description = note;
                }

                fromWiring.MatchProcess = "MSME";
                extra.Add(fromWiring);
                Log.Info($"First start: found a key wiring of {wiring.Count} channels in MSME's own files, made a profile from it");
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"MSME's wiring could not be used for the first profile: {ex.Message}");
        }

        store.EnsureDefaults(extra, textOf);
        var names = store.LoadAll().Select(p => p.Name).ToList();
        if (config.ActiveProfile.Length == 0 || !names.Contains(config.ActiveProfile, StringComparer.OrdinalIgnoreCase))
        {
            config.ActiveProfile = extra.FirstOrDefault()?.Name
                                   ?? (textOf?.Invoke("nl-msme") is { Length: > 0 } dutch ? dutch : "Dutch cabinet (MSME)");
        }

        config.FirstRunDone = true;
        return names;
    }
}
