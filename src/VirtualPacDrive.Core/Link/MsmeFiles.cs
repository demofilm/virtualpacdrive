using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using VirtualPacDrive.Core.Util;

namespace VirtualPacDrive.Core.Link;

/// <summary>One row of MSME's PacDriveMapping.json.</summary>
public sealed record MsmeWire(string DeviceKey, int Channel, string ShortcutKey);

public sealed record WireWriteResult(bool Written, int Count, string Path, string? BackupPath, IReadOnlyList<string> Skipped);

/// <summary>
/// Reads and writes the MSME file this program cares about, in MSME's data folder (%LocalAppData%\MSME):
/// <c>PacDriveMapping.json</c>
/// (which keyboard key each PacDrive channel is wired to). Everything is tolerant: a missing or odd file is "not found",
/// never an exception, and writing keeps every entry that is not ours.
/// </summary>
public static class MsmeFiles
{
    public static string SettingsPath(string folder) => Path.Combine(folder, "settings.json");

    public static string MappingPath(string folder) => Path.Combine(folder, "PacDriveMapping.json");

    public static IReadOnlyList<MsmeWire> ReadWiring(string folder)
    {
        string path = MappingPath(folder);
        var result = new List<MsmeWire>();
        try
        {
            if (!File.Exists(path) || JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8)) is not JsonArray array)
            {
                return result;
            }

            // One odd entry (a wrong type, a missing field) is skipped on its own; it never hides the entries after it.
            foreach (var node in array)
            {
                if (node is JsonObject o
                    && StringOf(o["DeviceKey"]) is { } device
                    && o["Channel"] is JsonValue channelValue && channelValue.TryGetValue(out int channel)
                    && StringOf(o["ShortcutKey"]) is { Length: > 0 } key)
                {
                    result.Add(new MsmeWire(device, channel, key));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or FormatException or UnauthorizedAccessException)
        {
            Log.Warn($"MSME PacDriveMapping.json could not be read: {ex.Message}");
        }

        return result;
    }

    /// <summary>The channel/key pairs of the wiring MSME has for a real PacDrive (the first device that is not a panel), or empty.</summary>
    public static IReadOnlyList<(int Channel, string Key)> PacDriveKeys(string folder)
    {
        var wires = ReadWiring(folder).Where(w => !w.DeviceKey.StartsWith("controllerlink:", StringComparison.OrdinalIgnoreCase)).ToList();
        string? device = wires.Select(w => w.DeviceKey).FirstOrDefault();
        return [.. wires.Where(w => w.DeviceKey == device).Select(w => (w.Channel, w.ShortcutKey))];
    }

    /// <summary>
    /// The wiring MSME has for our virtual PacDrives, by serial number: board i's output n becomes channel 16·i + n. Empty when MSME has
    /// nothing wired for any of them (see <see cref="PacDriveKeys(string)"/> for "whatever PacDrive it knows").
    /// </summary>
    public static IReadOnlyList<(int Channel, string Key)> PacDriveKeys(string folder, IReadOnlyList<string> serials)
    {
        var wires = ReadWiring(folder);
        var result = new List<(int Channel, string Key)>();
        for (int i = 0; i < serials.Count; i++)
        {
            string device = DeviceKeyForPacDrive(serials[i]);
            result.AddRange(wires.Where(w => string.Equals(w.DeviceKey, device, StringComparison.OrdinalIgnoreCase) && w.Channel is >= 0 and < 16)
                .Select(w => (i * 16 + w.Channel, w.ShortcutKey)));
        }

        return result;
    }

    /// <summary>The device key MSME files a PacDrive under: its type and serial number.</summary>
    public static string DeviceKeyForPacDrive(string serial) => $"PacDrive:{serial}";

    /// <summary>
    /// Replaces the wiring of each listed device (for a virtual PacDrive: <see cref="DeviceKeyForPacDrive"/>) by its (channel, key)
    /// pairs, keeping every entry of any other device. The file as it was is kept as PacDriveMapping.json.vpd-original (the first time) and .vpd-backup (every time).
    /// </summary>
    public static WireWriteResult WriteWiring(string folder, IEnumerable<(string Device, IEnumerable<(int Channel, string Key)> Keys)> devices)
    {
        string path = MappingPath(folder);
        var list = devices.ToList();
        var replaced = list.Select(d => d.Device).ToHashSet(StringComparer.Ordinal);
        var skipped = new List<string>();

        var existing = new JsonArray();
        if (File.Exists(path))
        {
            try
            {
                if (JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8)) is JsonArray array)
                {
                    existing = array;
                }
            }
            catch (JsonException)
            {
                // A broken file is backed up below and replaced.
            }
        }

        var kept = new JsonArray();
        foreach (var node in existing)
        {
            if (node is JsonObject o && StringOf(o["DeviceKey"]) is { } key && replaced.Contains(key))
            {
                continue;
            }

            kept.Add(node?.DeepClone());
        }

        int count = 0;
        foreach (var (device, keys) in list)
        {
            foreach (var (channel, key) in keys.OrderBy(k => k.Channel))
            {
                if (!IsKeyMsmeCanUse(key))
                {
                    skipped.Add($"channel {channel}: {key}");
                    continue;
                }

                kept.Add(new JsonObject
                {
                    ["DeviceKey"] = device,
                    ["Channel"] = channel,
                    ["KindIndex"] = 0,
                    ["Number"] = 0,
                    ["ShortcutKey"] = key,
                });
                count++;
            }
        }

        string? backup = null;
        Directory.CreateDirectory(folder);
        if (File.Exists(path))
        {
            string original = path + ".vpd-original";
            if (!File.Exists(original))
            {
                File.Copy(path, original);
            }

            backup = path + ".vpd-backup";
            File.Copy(path, backup, overwrite: true);
        }

        string temp = path + ".tmp";
        File.WriteAllText(temp, kept.ToJsonString(), new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
        Log.Info($"MSME wiring written: {count} channels for {string.Join(", ", replaced)} in {path}");
        return new WireWriteResult(true, count, path, backup, skipped);
    }

    // The string in a JSON node, or null when the node is absent or holds something else (GetValue would throw on a number).
    private static string? StringOf(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    /// <summary>MSME does not allow F keys, Esc and Enter as a cabinet key (they are its own shortcuts).</summary>
    public static bool IsKeyMsmeCanUse(string key) =>
        key.Length > 0
        && !(key.Length >= 2 && key[0] == 'F' && key.Skip(1).All(char.IsAsciiDigit))
        && !key.Equals("Escape", StringComparison.OrdinalIgnoreCase)
        && !key.Equals("Return", StringComparison.OrdinalIgnoreCase)
        && !key.Equals("Enter", StringComparison.OrdinalIgnoreCase);

    /// <summary>Is any MSME program running (the wiring file may then be rewritten by MSME itself)?</summary>
    public static bool IsMsmeRunning()
    {
        try
        {
            return Process.GetProcesses().Any(p =>
            {
                try
                {
                    return p.ProcessName.StartsWith("MSME", StringComparison.OrdinalIgnoreCase);
                }
                finally
                {
                    p.Dispose();
                }
            });
        }
        catch (Exception)
        {
            return false;
        }
    }
}
