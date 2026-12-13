using System.Windows.Input;
using VirtualPacDrive.Core.Engine;
using VirtualPacDrive.Core.Util;
using VirtualPacDrive.UI.Localization;

namespace VirtualPacDrive.UI.ViewModels;

/// <summary>The "Help" page: the manual, the version and what the program is built from.</summary>
public sealed class HelpViewModel : ObservableObject
{
    private readonly AppHost _host;

    public HelpViewModel(AppHost host)
    {
        _host = host;
        OpenManualCommand = new AsyncCommand(p => OpenManualAsync(p as string));
    }

    public ICommand OpenManualCommand { get; }

    public string Version => DiagnosticsReport.Version;

    public string VersionText => Loc.F("help.version", Version);

    /// <summary>The manual file for a language ("nl" or "en"), or the one for the language in use.</summary>
    public static string ManualPath(string? language = null)
    {
        string name = $"manual-{language ?? Loc.Instance.Code}.html";
        string installed = Path.Combine(AppPaths.AppFolder, "docs", name);
        if (File.Exists(installed))
        {
            return installed;
        }

        // Running from the build folder while developing: the manual is in the repository's docs folder.
        for (var dir = new DirectoryInfo(AppPaths.AppFolder); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "docs", name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return installed;
    }

    /// <summary>Opens the manual in the browser. Says so when the file is not there.</summary>
    public async Task OpenManualAsync(string? language = null)
    {
        string path = ManualPath(language);
        if (!File.Exists(path))
        {
            await _host.Platform.MessageAsync(Loc.T("help.manual"), Loc.F("help.manual.missing", path));
            return;
        }

        _host.Platform.Open(path);
    }
}
