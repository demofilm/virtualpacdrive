using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using VirtualPacDrive.Core.Model;
using VirtualPacDrive.Core.Util;
using VirtualPacDrive.UI.Views;

namespace VirtualPacDrive.UI.Services;

/// <summary>The real operating system services for the window.</summary>
public sealed class AvaloniaPlatform(Func<Window?> window, Action quit) : IPlatform
{
    public async Task<string?> PickFileAsync(string title, string filterName, string pattern, bool save, string? suggestedName = null)
    {
        if (window() is not { } top)
        {
            return null;
        }

        var type = new FilePickerFileType(filterName) { Patterns = [pattern] };
        if (save)
        {
            var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = title,
                SuggestedFileName = suggestedName,
                DefaultExtension = Path.GetExtension(pattern).TrimStart('.'),
                FileTypeChoices = [type],
            });
            return file?.TryGetLocalPath();
        }

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [type],
        });
        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }

    public async Task<string?> PickFolderAsync(string title)
    {
        if (window() is not { } top)
        {
            return null;
        }

        var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
    }

    public Task<bool> ConfirmAsync(string title, string message) =>
        window() is { } top ? Dialogs.ConfirmAsync(top, title, message) : Task.FromResult(false);

    public Task<string?> PromptAsync(string title, string message, string initial) =>
        window() is { } top ? Dialogs.PromptAsync(top, title, message, initial) : Task.FromResult<string?>(null);

    public Task MessageAsync(string title, string message) =>
        window() is { } top ? Dialogs.MessageAsync(top, title, message) : Task.CompletedTask;

    public void Open(string pathOrUrl)
    {
        try
        {
            Process.Start(new ProcessStartInfo(pathOrUrl) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            Log.Warn($"Could not open {pathOrUrl}: {ex.Message}");
        }
    }

    public async Task CopyTextAsync(string text)
    {
        if (window()?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
        }
    }

    public Rgb? ColorUnderCursor() => ScreenColor.UnderCursor();

    public async Task<int> RunElevatedAsync(string arguments)
    {
        try
        {
            var info = new ProcessStartInfo(Environment.ProcessPath ?? "", arguments) { UseShellExecute = true, Verb = "runas" };
            using var process = Process.Start(info);
            if (process is null)
            {
                return -1;
            }

            await process.WaitForExitAsync();
            return process.ExitCode;
        }
        catch (Win32Exception)
        {
            // The question "allow this program to make changes?" was answered "no".
            return -1;
        }
    }

    public void RestartElevated()
    {
        try
        {
            // The new copy waits for this one to end before it takes the "only one" lock.
            var info = new ProcessStartInfo(Environment.ProcessPath ?? "", $"--wait-pid {Environment.ProcessId}")
            {
                UseShellExecute = true,
                Verb = "runas",
            };
            Process.Start(info)?.Dispose();
            quit();
        }
        catch (Win32Exception)
        {
            Log.Info("Restart as administrator was refused");
        }
    }

    public void Quit() => quit();
}
