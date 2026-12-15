using System.Text;
using System.Text.Json;
using VirtualPacDrive.Core.Util;

namespace VirtualPacDrive.Core.Config;

/// <summary>Program settings, stored in %AppData%\VirtualPacDrive\config.json.</summary>
public sealed class AppConfig
{
    public int Version { get; set; } = 1;

    /// <summary>"auto" (from the user's Windows languages), "en" or "nl".</summary>
    public string Language { get; set; } = "auto";

    // ---- MSME as a USB device -------------------------------------------------------------------------------

    /// <summary>
    /// Show the virtual PacDrives to Windows as USB devices (through the usbip-win2 driver), so MSME finds them like real boards.
    /// This is how MSME gets its lamps: MSME needs no change at all.
    /// </summary>
    public bool UsbEnabled { get; set; }

    /// <summary>
    /// Serial numbers of the virtual PacDrives, comma separated. MSME's wiring names a board "PacDrive:&lt;serial&gt;", so a wiring made
    /// for a real board with serial 3 keeps working when the first virtual PacDrive has serial 3.
    /// </summary>
    public string UsbSerials { get; set; } = "3,4";

    /// <summary>TCP port of the local USB/IP server (127.0.0.1 only).</summary>
    public int UsbPort { get; set; } = 3240;

    // ---- MSME Link (the connection of newer MSME versions; Settings > External control in MSME) -------------

    /// <summary>Follow MSME over MSME Link: its buttons, their lamps and pictures, and press its buttons directly.</summary>
    public bool LinkEnabled { get; set; } = true;

    /// <summary>The port MSME Link listens on; 0 = look at 47840 and upward (MSME takes the first free one).</summary>
    public int LinkPort { get; set; }

    /// <summary>When MSME loads a machine, switch to the profile made for it, and make one when there is none yet.</summary>
    public bool LinkAutoProfile { get; set; } = true;

    /// <summary>Draw MSME's own button pictures on the keys of profiles that were made from MSME Link.</summary>
    public bool LinkPictures { get; set; } = true;

    /// <summary>Where MSME keeps its files (empty = %LocalAppData%\MSME): only needed for the older USB way.</summary>
    public string MsmeFolder { get; set; } = "";

    // ---- MFME / the PacDrive replacement DLL ----------------------------------------------------------------

    public bool MfmeEnabled { get; set; } = true;

    /// <summary>How many virtual PacDrives (16 outputs each) the DLL announces: 1-8. Two = 32 outputs = a Stream Deck XL.</summary>
    public int VirtualDevices { get; set; } = 2;

    /// <summary>The MFME folder the replacement DLLs were installed in (for removing them again).</summary>
    public string MfmeFolder { get; set; } = "";

    // ---- Deck -----------------------------------------------------------------------------------------------

    /// <summary>Empty = the first Stream Deck found.</summary>
    public string DeckDevicePath { get; set; } = "";

    public int Brightness { get; set; } = 80;

    /// <summary>Small channel number in the corner of every key (helps while wiring).</summary>
    public bool ShowChannelNumbers { get; set; }

    // ---- Keyboard presses -----------------------------------------------------------------------------------

    /// <summary>Only type keys while one of <see cref="KeyTargets"/> is the active window (never into other programs by accident).</summary>
    public bool OnlySendKeysToTargets { get; set; } = true;

    /// <summary>Program or window names, separated by ';'.</summary>
    public string KeyTargets { get; set; } = "mfme;msme";

    /// <summary>
    /// A button that normally goes over MSME Link is typed on the keyboard instead while the link is down (and the key is known).
    /// The keys still work with an MSME that has External control switched off; only the lamps and pictures do not follow.
    /// </summary>
    public bool KeyboardWhenLinkDown { get; set; } = true;

    // ---- Profiles -------------------------------------------------------------------------------------------

    public string ActiveProfile { get; set; } = "";

    /// <summary>Switch profiles by the active window (see each profile's "switch automatically" texts).</summary>
    public bool AutoSwitchProfiles { get; set; } = true;

    // ---- Program --------------------------------------------------------------------------------------------

    public bool StartWithWindows { get; set; }

    public bool StartMinimized { get; set; }

    public bool CloseToTray { get; set; } = true;

    public bool FirstRunDone { get; set; }

    /// <summary>The "getting started" card on the deck page was closed.</summary>
    public bool WelcomeDismissed { get; set; }

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public static AppConfig Load(string? path = null)
    {
        path ??= AppPaths.ConfigFile;
        try
        {
            if (File.Exists(path))
            {
                return (JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path, Encoding.UTF8), Options) ?? new()).Normalize();
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Warn($"config.json could not be read, starting with defaults: {ex.Message}");
        }

        return new AppConfig();
    }

    public void Save(string? path = null)
    {
        path ??= AppPaths.ConfigFile;
        Normalize();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, Options), new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Also writes the number of virtual devices where the DLL reads it.</summary>
    public void WriteShimIni()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Root);
            File.WriteAllText(AppPaths.ShimIni, $"[shim]{Environment.NewLine}devices={VirtualDevices}{Environment.NewLine}", Encoding.ASCII);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"shim.ini could not be written: {ex.Message}");
        }
    }

    public AppConfig Normalize()
    {
        Language = string.IsNullOrWhiteSpace(Language) ? "auto" : Language.Trim().ToLowerInvariant();
        MsmeFolder ??= "";
        MfmeFolder ??= "";
        DeckDevicePath ??= "";
        KeyTargets ??= "";
        ActiveProfile ??= "";
        LinkPort = LinkPort is >= 1 and <= 65535 ? LinkPort : 0;
        UsbPort = UsbPort is >= 1024 and <= 65535 ? UsbPort : 3240;
        UsbSerials = string.IsNullOrWhiteSpace(UsbSerials) ? "3,4" : UsbSerials.Trim();
        VirtualDevices = Math.Clamp(VirtualDevices, 1, 8);
        Brightness = Math.Clamp(Brightness, 5, 100);
        return this;
    }

    /// <summary>Folder MSME keeps its files in.</summary>
    public string EffectiveMsmeFolder => string.IsNullOrWhiteSpace(MsmeFolder) ? AppPaths.DefaultMsmeFolder : MsmeFolder;
}
