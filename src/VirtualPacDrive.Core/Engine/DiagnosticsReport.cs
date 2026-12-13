using System.Reflection;
using System.Text;
using VirtualPacDrive.Core.Input;
using VirtualPacDrive.Core.Link;
using VirtualPacDrive.Core.Mfme;
using VirtualPacDrive.Core.Util;

namespace VirtualPacDrive.Core.Engine;

/// <summary>
/// One block of text with everything that matters when something does not work: what is connected, what the settings are, what the
/// last log lines say. Meant to be pasted into an e-mail. It never contains the MSME key.
/// </summary>
public static class DiagnosticsReport
{
    public static string Version =>
        typeof(DiagnosticsReport).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? "1.0.0";

    public static string Build(PanelEngine engine, int logLines = 80)
    {
        var config = engine.Config;
        var sb = new StringBuilder();
        void Line(string text = "") => sb.AppendLine(text);

        Line($"Virtual PacDrive {Version} - diagnostics");
        Line($"Time        : {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        Line($"Windows     : {Environment.OSVersion.VersionString} ({(Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit")})");
        Line($"Run as admin: {(Win32.IsSelfElevated() ? "yes" : "no")}");
        Line($"Program     : {AppPaths.AppFolder}");
        Line($"Data folder : {AppPaths.Root}");
        Line();

        Line("[Stream Deck]");
        Line($"  {engine.Deck.Status}");
        Line($"  keys: {engine.Deck.KeyCount} ({engine.Deck.Columns} per row), picture size {engine.Deck.KeySize}px");
        Line($"  Elgato Stream Deck program running: {(Deck.DeckLocator.ElgatoSoftwareRunning() ? "YES - close it" : "no")}");
        Line();

        Line("[MSME virtual USB PacDrives]");
        var usb = engine.Usb;
        Line($"  enabled: {config.UsbEnabled}   boards: {config.VirtualDevices}   serials: {config.UsbSerials}   port: {config.UsbPort}");
        Line($"  USB/IP driver (usbip-win2) installed: {(usb?.DriverInstalled == true ? "yes" : "NO - install it from the Connections page")}");
        if (usb is { Enabled: true })
        {
            Line($"  virtual USB port listening: {usb.Listening} ({usb.Port}){(usb.Problem.Length > 0 ? "   problem: " + usb.Problem : "")}");
            foreach (var device in usb.Devices)
            {
                Line($"  PacDrive:{device.Serial} ({device.BusId}): plugged in: {usb.IsAttached(device.Index)}   configured by Windows: {device.Configured}   lamp messages: {device.Reports}   outputs: {Convert.ToString(device.Leds, 2).PadLeft(16, '0')}");
            }
        }

        var usbWires = MsmeFiles.PacDriveKeys(config.EffectiveMsmeFolder, UsbIp.UsbPacDrives.ParseSerials(config.UsbSerials, config.VirtualDevices));
        Line($"  keys wired in MSME for these boards: {usbWires.Count}");
        Line();

        Line("[MSME controller link (optional)]");
        Line($"  enabled: {config.LinkEnabled}   connected: {engine.Link.IsConnected}   {engine.Link.Status}");
        var (port, token) = engine.ResolveLink();
        Line($"  port used: {port}   key: {(token.Length > 0 ? "set" : "EMPTY")}   auto-detect: {config.AutoDetectMsme}");
        var found = MsmeFiles.ReadLinkSettings(config.EffectiveMsmeFolder);
        Line($"  MSME settings file: {(found.SettingsFound ? found.Path : "not found")}");
        if (found.SettingsFound)
        {
            Line(found.HasLinkFields
                ? $"  MSME says: controller panel {(found.Enabled ? "ON" : "OFF")}, port {found.Port}"
                : "  MSME has no controller-panel settings: this MSME build has no controller link (use a build that has Settings > Controller panel)");
        }

        var wiring = MsmeFiles.PanelKeys(config.EffectiveMsmeFolder, config.PanelId);
        Line($"  keys wired in MSME for this panel: {wiring.Count}");
        Line($"  MSME running: {MsmeFiles.IsMsmeRunning()}");
        Line($"  presses sent over the link: {engine.LinkPressesSent}");
        Line();

        Line("[MFME / PacDrive replacement DLL]");
        var mfme = engine.Mfme;
        Line($"  enabled: {config.MfmeEnabled}   virtual PacDrives announced: {config.VirtualDevices}");
        Line($"  a program is using the DLL: {(mfme.Active ? $"yes ({mfme.ClientName}, pid {mfme.ClientPid}), {mfme.DeviceCount} device(s)" : "no")}");
        if (mfme.Active)
        {
            for (int d = 0; d < Math.Max(1, mfme.DeviceCount); d++)
            {
                Line($"  device {d + 1} outputs: {Convert.ToString(mfme.Leds[d], 2).PadLeft(16, '0')}");
            }
        }

        if (config.MfmeFolder.Length > 0)
        {
            Line($"  MFME folder: {config.MfmeFolder}");
            foreach (var file in ShimInstaller.Inspect(config.MfmeFolder))
            {
                Line($"    {file.Name} ({file.Bits}): {file.State}{(file.BackupExists ? ", original kept as .original" : "")}");
            }
        }
        else
        {
            Line("  MFME folder: not set");
        }

        Line($"  keys typed: {engine.KeysTyped}   presses not sent: {engine.PressesBlocked}   last notice: {engine.LastNotice}");
        Line();

        var profile = engine.ActiveProfile;
        Line("[Profile]");
        Line($"  active: {profile.Name} ({profile.Target}), {profile.Keys.Count(k => k is not null)} keys   auto-switch: {config.AutoSwitchProfiles}");
        Line($"  profiles: {string.Join(", ", engine.Profiles.Select(p => p.Name))}");
        Line($"  keys are only typed in: {(config.OnlySendKeysToTargets ? config.KeyTargets : "any window")}");
        var fg = engine.Foreground;
        Line($"  active window: {(fg is null ? "-" : $"{fg.ProcessName}: \"{fg.Title}\"{(fg.IsElevated ? " (administrator)" : "")}")}");
        Line();

        Line($"[Log - last {logLines} lines]");
        foreach (string line in Log.Snapshot().TakeLast(logLines))
        {
            Line("  " + line);
        }

        return sb.ToString();
    }
}
