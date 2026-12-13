using VirtualPacDrive.Core.Model;
using VirtualPacDrive.UI.Services;

namespace VirtualPacDrive.Tests.Ui;

/// <summary>Stands in for Windows: answers every question from a script and remembers what it was asked.</summary>
internal sealed class FakePlatform : IPlatform
{
    public List<string> Messages { get; } = [];

    public List<string> Confirmations { get; } = [];

    public List<string> Opened { get; } = [];

    public List<string> Elevated { get; } = [];

    public string? Clipboard { get; private set; }

    public int Restarts { get; private set; }

    public int Quits { get; private set; }

    /// <summary>The answer to "OK / cancel".</summary>
    public bool Confirm { get; set; } = true;

    /// <summary>The next answers of "open a file" / "save a file"; null = cancelled.</summary>
    public Queue<string?> Files { get; } = new();

    public Queue<string?> Folders { get; } = new();

    public Queue<string?> Prompts { get; } = new();

    public Rgb? Cursor { get; set; }

    /// <summary>What the administrator step returns (-1 = the question was answered "no").</summary>
    public int ElevatedResult { get; set; } = -1;

    public string LastMessage => Messages.Count > 0 ? Messages[^1] : "";

    public Task<string?> PickFileAsync(string title, string filterName, string pattern, bool save, string? suggestedName = null) =>
        Task.FromResult(Files.Count > 0 ? Files.Dequeue() : null);

    public Task<string?> PickFolderAsync(string title) =>
        Task.FromResult(Folders.Count > 0 ? Folders.Dequeue() : null);

    public Task<bool> ConfirmAsync(string title, string message)
    {
        Confirmations.Add(message);
        return Task.FromResult(Confirm);
    }

    public Task<string?> PromptAsync(string title, string message, string initial) =>
        Task.FromResult(Prompts.Count > 0 ? Prompts.Dequeue() : null);

    public Task MessageAsync(string title, string message)
    {
        Messages.Add(message);
        return Task.CompletedTask;
    }

    public void Open(string pathOrUrl) => Opened.Add(pathOrUrl);

    public Task CopyTextAsync(string text)
    {
        Clipboard = text;
        return Task.CompletedTask;
    }

    public Rgb? ColorUnderCursor() => Cursor;

    public Task<int> RunElevatedAsync(string arguments)
    {
        Elevated.Add(arguments);
        return Task.FromResult(ElevatedResult);
    }

    public void RestartElevated() => Restarts++;

    public void Quit() => Quits++;
}
