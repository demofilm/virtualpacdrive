using System.Globalization;
using System.Text.RegularExpressions;
using VirtualPacDrive.Core.Model;
using VirtualPacDrive.Tests.Support;
using VirtualPacDrive.UI.Localization;
using VirtualPacDrive.UI.ViewModels;

namespace VirtualPacDrive.Tests.Ui;

/// <summary>Every text the program shows exists in English and in Dutch, and nothing is left behind unused.</summary>
public partial class LocalizationTests
{
    // Texts that are the same in both languages on purpose (names of programs, units).
    private static readonly HashSet<string> SameInBoth = new(StringComparer.Ordinal)
    {
        "status.deck", "status.msme", "status.mfme", "dialog.ok", "nav.help", "help.title",
        "editor.dim.value", "editor.section.lamp", "settings.deck.title", "conn.usb.device", "conn.usb.serials.watermark",
    };

    [GeneratedRegex(@"\{loc:T\s+([A-Za-z0-9_.\-]+)\s*\}")]
    private static partial Regex XamlKey();

    // A quoted dotted lower-case word in code: "deck.hint.play". Only the ones that start like a known group count as a key.
    [GeneratedRegex("\"([a-z][a-z0-9]*(?:\\.[a-z0-9\\-]+)+)\"")]
    private static partial Regex CodeKey();

    [GeneratedRegex("\\$\"([a-z][a-z0-9]*(?:\\.[a-z0-9\\-]+)*\\.\\{[^\"]*)\"")]
    private static partial Regex InterpolatedKey();

    [GeneratedRegex(@"\{(\d+)(?:[,:][^}]*)?\}")]
    private static partial Regex Placeholder();

    private static IEnumerable<string> SourceFiles()
    {
        foreach (string root in new[] { "src/VirtualPacDrive.UI", "src/VirtualPacDrive.App" })
        {
            string folder = Path.Combine(RepoPaths.Root, root);
            foreach (string file in Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(folder, file);
                if (relative.StartsWith("obj" + Path.DirectorySeparatorChar) || relative.StartsWith("bin" + Path.DirectorySeparatorChar)
                    || file.EndsWith("Strings.Text.cs", StringComparison.Ordinal))
                {
                    continue;
                }

                if (file.EndsWith(".axaml", StringComparison.Ordinal) || file.EndsWith(".cs", StringComparison.Ordinal))
                {
                    yield return file;
                }
            }
        }
    }

    private static string[] Groups() =>
        [.. Strings.Keys.Select(k => k[..k.IndexOf('.')]).Distinct()];

    /// <summary>The keys that are built at run time ("editor.action.{n}"): every value they can take.</summary>
    private static IEnumerable<string> DynamicKeys(string pattern)
    {
        int actions = Enum.GetValues<KeyActionKind>().Length;
        switch (pattern)
        {
            case "template.{t.Id}.title":
            case "template.{t.Id}.desc":
                foreach (var t in Templates.All)
                {
                    yield return pattern.Replace("{t.Id}", t.Id);
                }

                break;
            case "template.{id}.name":
                foreach (var t in Templates.All)
                {
                    yield return $"template.{t.Id}.name";
                }

                break;
            case "template.{id}.note":
                foreach (var t in Templates.All)
                {
                    yield return $"template.{t.Id}.note";
                }

                break;
            case "editor.action.{(int)key.Action}":
                for (int i = 0; i < actions; i++)
                {
                    yield return $"editor.action.{i}";
                }

                break;
            case "editor.action.help.{(int)Action}":
                for (int i = 0; i < actions; i++)
                {
                    yield return $"editor.action.help.{i}";
                }

                break;
            case "editor.mode.help.{_modeIndex}":
                for (int i = 0; i < 3; i++)
                {
                    yield return $"editor.mode.help.{i}";
                }

                break;
            default:
                throw new InvalidOperationException(
                    $"The code builds the text key \"{pattern}\" at run time: add it to DynamicKeys in LocalizationTests so every value is checked.");
        }
    }

    private static (HashSet<string> Used, List<string> Unknown) CollectKeys()
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        var unknown = new List<string>();
        var groups = Groups().ToHashSet();

        foreach (string file in SourceFiles())
        {
            string text = File.ReadAllText(file);
            string name = Path.GetFileName(file);

            if (file.EndsWith(".axaml", StringComparison.Ordinal))
            {
                foreach (Match m in XamlKey().Matches(text))
                {
                    used.Add(m.Groups[1].Value);
                }
            }

            foreach (Match m in InterpolatedKey().Matches(text))
            {
                string pattern = m.Groups[1].Value;
                if (!groups.Contains(pattern[..pattern.IndexOf('.')]))
                {
                    continue;
                }

                foreach (string key in DynamicKeys(pattern))
                {
                    used.Add(key);
                }
            }

            foreach (Match m in CodeKey().Matches(text))
            {
                string key = m.Groups[1].Value;
                if (groups.Contains(key[..key.IndexOf('.')]))
                {
                    used.Add(key);
                    if (!Strings.TryGet(key, out _))
                    {
                        unknown.Add($"{name}: {key}");
                    }
                }
            }
        }

        return (used, unknown);
    }

    [Fact]
    public void Every_text_that_is_used_exists_in_both_languages()
    {
        var (used, _) = CollectKeys();
        Assert.True(used.Count > 200, $"Only {used.Count} text keys were found in the sources: the scan is not working.");

        var missing = used.Where(k => !Strings.TryGet(k, out _)).OrderBy(k => k).ToList();
        Assert.True(missing.Count == 0, "Texts used but not defined:\n" + string.Join("\n", missing));

        foreach (string key in used)
        {
            Strings.TryGet(key, out var text);
            Assert.False(string.IsNullOrWhiteSpace(text.En), $"English text of {key} is empty");
            Assert.False(string.IsNullOrWhiteSpace(text.Nl), $"Dutch text of {key} is empty");
        }
    }

    [Fact]
    public void Text_keys_in_code_are_all_defined()
    {
        var (_, unknown) = CollectKeys();
        Assert.True(unknown.Count == 0, "Quoted text keys that are not defined:\n" + string.Join("\n", unknown));
    }

    [Fact]
    public void No_text_is_defined_without_being_used()
    {
        var (used, _) = CollectKeys();
        var unused = Strings.Keys.Where(k => !used.Contains(k)).OrderBy(k => k).ToList();
        Assert.True(unused.Count == 0, "Texts defined but never used (remove them or use them):\n" + string.Join("\n", unused));
    }

    [Fact]
    public void Both_languages_have_the_same_placeholders_and_format_without_errors()
    {
        var problems = new List<string>();
        foreach (string key in Strings.Keys.OrderBy(k => k))
        {
            Strings.TryGet(key, out var text);
            var en = Placeholder().Matches(text.En).Select(m => m.Groups[1].Value).Distinct().Order().ToList();
            var nl = Placeholder().Matches(text.Nl).Select(m => m.Groups[1].Value).Distinct().Order().ToList();
            if (!en.SequenceEqual(nl))
            {
                problems.Add($"{key}: English uses {{{string.Join(",", en)}}} but Dutch uses {{{string.Join(",", nl)}}}");
            }

            object[] args = [.. Enumerable.Range(0, 6).Select(i => (object)$"<{i}>")];
            foreach (string one in new[] { text.En, text.Nl })
            {
                try
                {
                    string.Format(CultureInfo.InvariantCulture, one, args);
                }
                catch (FormatException ex)
                {
                    problems.Add($"{key}: {ex.Message}");
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void The_dutch_text_is_really_dutch_not_a_copy_of_the_english()
    {
        var same = Strings.Keys.Where(k =>
        {
            Strings.TryGet(k, out var t);
            return t.En == t.Nl && !SameInBoth.Contains(k);
        }).OrderBy(k => k).ToList();
        Assert.True(same.Count == 0, "Dutch text identical to the English (translate it, or add it to SameInBoth if it should be):\n" + string.Join("\n", same));
    }

    [Fact]
    public void The_cabinet_vocabulary_is_what_the_user_asked_for()
    {
        // The names on the keys of a Dutch fruit machine (the user's own list): they come from the templates, not from the translations.
        var profile = Templates.Dutch(InputTarget.MsmeLink, "x");
        var labels = profile.Keys.OfType<KeyDef>().Select(k => k.Label.Replace("\n", " ").Replace("- ", "")).ToList();
        foreach (string wanted in new[] { "HOLD 1", "HOLD 2", "HOLD 3", "HOLD 4", "HELD", "START", "INZET", "NEEM METER", "NEEM CLUB", "UITBETALEN" })
        {
            Assert.Contains(wanted, labels);
        }
    }

    [Fact]
    public void Switching_language_changes_the_texts_and_tells_the_window()
    {
        Ui.Run(() =>
        {
            var changed = new List<string?>();
            void Handler(object? s, System.ComponentModel.PropertyChangedEventArgs e) => changed.Add(e.PropertyName);
            Loc.Instance.PropertyChanged += Handler;
            try
            {
                Loc.Instance.Apply("en");
                Assert.Equal("Deck", Loc.T("nav.deck"));
                Loc.Instance.Apply("nl");
                Assert.Equal("Paneel", Loc.T("nav.deck"));
                Assert.Equal("nl", Loc.Instance.Code);
                Assert.Contains("Item[]", changed);
                Assert.Equal("Toets 5  (rij 1, kolom 5)", Loc.F("editor.title", 5, 1, 5));
                Loc.Instance.Apply("en");
                Assert.Equal("Key 5  (row 1, column 5)", Loc.F("editor.title", 5, 1, 5));
                Assert.Equal("some.unknown.key", Loc.T("some.unknown.key"));
            }
            finally
            {
                Loc.Instance.PropertyChanged -= Handler;
                Loc.Instance.Apply("en");
            }
        });
    }

    [Fact]
    public void Action_list_in_the_key_editor_follows_the_enum_order()
    {
        // The combo box in the window lists the actions by number: editor.action.N must be the N-th KeyActionKind.
        var xaml = File.ReadAllText(Path.Combine(RepoPaths.Root, "src/VirtualPacDrive.UI/Views/KeyEditorView.axaml"));
        var listed = Regex.Matches(xaml, @"\{loc:T editor\.action\.(\d+)\}").Select(m => int.Parse(m.Groups[1].Value)).ToList();
        Assert.Equal(Enumerable.Range(0, KeyEditorViewModel.Actions.Length), listed);

        // And the numbers mean what the texts say.
        Assert.Equal(KeyActionKind.Default, KeyEditorViewModel.Actions[0]);
        Assert.Equal(KeyActionKind.None, KeyEditorViewModel.Actions[1]);
        Assert.Equal(KeyActionKind.Keyboard, KeyEditorViewModel.Actions[2]);
        Assert.Equal(KeyActionKind.PanelButton, KeyEditorViewModel.Actions[3]);
        Assert.Equal(KeyActionKind.NextProfile, KeyEditorViewModel.Actions[4]);
        Assert.Equal(KeyActionKind.PreviousProfile, KeyEditorViewModel.Actions[5]);
        Assert.Equal(KeyActionKind.SwitchProfile, KeyEditorViewModel.Actions[6]);
        Assert.Equal(KeyActionKind.BrightnessUp, KeyEditorViewModel.Actions[7]);
        Assert.Equal(KeyActionKind.BrightnessDown, KeyEditorViewModel.Actions[8]);
        Assert.Equal(KeyActionKind.LampTest, KeyEditorViewModel.Actions[9]);
    }

    [Fact]
    public void Press_mode_and_lamp_lists_follow_the_enum_order()
    {
        Assert.Equal(0, (int)PressMode.Hold);
        Assert.Equal(1, (int)PressMode.Pulse);
        Assert.Equal(2, (int)PressMode.Toggle);
        Assert.Equal(0, (int)LampMode.Follow);
        Assert.Equal(1, (int)LampMode.AlwaysOn);
        Assert.Equal(2, (int)LampMode.AlwaysOff);
        Assert.Equal(0, (int)InputTarget.MsmeLink);
        Assert.Equal(1, (int)InputTarget.Keyboard);
    }
}
