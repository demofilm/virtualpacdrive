using Microsoft.Win32;
using VirtualPacDrive.Core.Util;

namespace VirtualPacDrive.UI.Services;

/// <summary>Starting with Windows: one value under the user's Run key (no administrator rights needed, removed by the uninstaller).</summary>
public static class Autostart
{
    public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ValueName = "VirtualPacDrive";

    public static bool IsEnabled(string keyPath = RunKeyPath)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(keyPath);
            return key?.GetValue(ValueName) is string { Length: > 0 };
        }
        catch (Exception ex)
        {
            Log.Warn($"Reading the autostart entry failed: {ex.Message}");
            return false;
        }
    }

    /// <summary>The command stored: the program with <c>--minimized</c>, so it starts in the tray and not in your face.</summary>
    public static string CommandFor(string exePath) => $"\"{exePath}\" --minimized";

    public static bool Set(bool enabled, string exePath, string keyPath = RunKeyPath)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(keyPath, writable: true);
            if (enabled)
            {
                key.SetValue(ValueName, CommandFor(exePath), RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }

            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"Changing the autostart entry failed: {ex.Message}");
            return false;
        }
    }
}
