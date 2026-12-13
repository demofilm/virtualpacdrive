using VirtualPacDrive.Core.Model;

namespace VirtualPacDrive.UI.Services;

/// <summary>
/// Everything the window asks of the operating system: file dialogs, messages, the clipboard, starting programs. The window
/// uses the real thing, the tests use a stand-in that answers by itself.
/// </summary>
public interface IPlatform
{
    /// <summary>Asks for a file to open (<paramref name="save"/> false) or to write. Null when cancelled.</summary>
    Task<string?> PickFileAsync(string title, string filterName, string pattern, bool save, string? suggestedName = null);

    Task<string?> PickFolderAsync(string title);

    /// <summary>OK / cancel question. True = OK.</summary>
    Task<bool> ConfirmAsync(string title, string message);

    /// <summary>Asks for a line of text. Null when cancelled.</summary>
    Task<string?> PromptAsync(string title, string message, string initial);

    Task MessageAsync(string title, string message);

    /// <summary>Opens a file, folder or web address in the program Windows has for it.</summary>
    void Open(string pathOrUrl);

    Task CopyTextAsync(string text);

    /// <summary>The colour of the pixel under the mouse pointer, anywhere on the screen.</summary>
    Rgb? ColorUnderCursor();

    /// <summary>
    /// Runs this program again with administrator rights (Windows asks permission) and waits for it. The exit code,
    /// or -1 when it was not started (the question was answered "no").
    /// </summary>
    Task<int> RunElevatedAsync(string arguments);

    /// <summary>Starts this program again as administrator and closes this one.</summary>
    void RestartElevated();

    /// <summary>Closes the program (not just the window).</summary>
    void Quit();
}
