using System.Runtime.InteropServices;
using VirtualPacDrive.Core.Model;

namespace VirtualPacDrive.UI.Services;

/// <summary>Stands in until the window exists (and in places where nothing can be asked): every question is answered "no".</summary>
public sealed class NoPlatform : IPlatform
{
    public Task<string?> PickFileAsync(string title, string filterName, string pattern, bool save, string? suggestedName = null) =>
        Task.FromResult<string?>(null);

    public Task<string?> PickFolderAsync(string title) => Task.FromResult<string?>(null);

    public Task<bool> ConfirmAsync(string title, string message) => Task.FromResult(false);

    public Task<string?> PromptAsync(string title, string message, string initial) => Task.FromResult<string?>(null);

    public Task MessageAsync(string title, string message) => Task.CompletedTask;

    public void Open(string pathOrUrl)
    {
    }

    public Task CopyTextAsync(string text) => Task.CompletedTask;

    public Rgb? ColorUnderCursor() => null;

    public Task<int> RunElevatedAsync(string arguments) => Task.FromResult(-1);

    public void RestartElevated()
    {
    }

    public void Quit()
    {
    }
}

/// <summary>A plain Windows message box, for the one case where the window cannot be built: the program could not even start.</summary>
public static class NativeMessage
{
    public static void Show(string title, string text)
    {
        try
        {
            MessageBoxW(IntPtr.Zero, text, title, 0x10 /* MB_ICONERROR */);
        }
        catch (Exception)
        {
            // Nothing left to tell anyone with.
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr window, string text, string caption, uint type);
}
