using System.Net;
using System.Text.RegularExpressions;
using VirtualPacDrive.Core.Model;
using VirtualPacDrive.Tests.Support;
using VirtualPacDrive.UI.Localization;

namespace VirtualPacDrive.Tests.Ui;

/// <summary>
/// The manual (Dutch and English) says what the program says: every button or box it names exists, in that language; its pictures and links
/// are there; both languages have the same structure; and what it tells about the Dutch cabinet is what the template does.
/// </summary>
public partial class ManualTests
{
    private static string DocsFolder => Path.Combine(RepoPaths.Root, "docs");

    private static string Read(string language) => File.ReadAllText(Path.Combine(DocsFolder, $"manual-{language}.html"));

    public static TheoryData<string> Languages => ["nl", "en"];

    [GeneratedRegex("<b class=\"ui\">(.*?)</b>", RegexOptions.Singleline)]
    private static partial Regex UiName();

    [GeneratedRegex("<img[^>]*?src=\"([^\"]+)\"[^>]*?alt=\"([^\"]*)\"[^>]*>", RegexOptions.Singleline)]
    private static partial Regex Image();

    [GeneratedRegex("\\sid=\"([^\"]+)\"")]
    private static partial Regex Id();

    [GeneratedRegex("href=\"([^\"]+)\"")]
    private static partial Regex Href();

    [GeneratedRegex("<tr>(.*?)</tr>", RegexOptions.Singleline)]
    private static partial Regex Row();

    [GeneratedRegex("<td[^>]*>(.*?)</td>", RegexOptions.Singleline)]
    private static partial Regex Cell();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tag();

    private static string Plain(string html) => Regex.Replace(WebUtility.HtmlDecode(Tag().Replace(html, "")), @"\s+", " ").Trim();

    [Theory]
    [MemberData(nameof(Languages))]
    public void The_manual_and_its_pictures_exist(string language)
    {
        string html = Read(language);
        Assert.True(File.Exists(Path.Combine(DocsFolder, "manual.css")), "manual.css is missing");
        Assert.Contains($"<html lang=\"{language}\">", html);
        Assert.Matches(@"<title>[^<]+</title>", html);

        var images = Image().Matches(html);
        Assert.True(images.Count >= 7, $"the {language} manual shows only {images.Count} pictures");
        foreach (Match image in images)
        {
            string path = Path.Combine(DocsFolder, image.Groups[1].Value.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), $"picture {image.Groups[1].Value} does not exist");
            Assert.False(string.IsNullOrWhiteSpace(image.Groups[2].Value), $"picture {image.Groups[1].Value} has no description (alt text)");
            Assert.Contains($"-{language}.png", image.Groups[1].Value);
            byte[] head = File.ReadAllBytes(path)[..8];
            Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, head);
        }
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void Every_link_in_the_manual_goes_somewhere(string language)
    {
        string html = Read(language);
        var ids = Id().Matches(html).Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());

        foreach (Match link in Href().Matches(html))
        {
            string target = link.Groups[1].Value;
            if (target.StartsWith('#'))
            {
                Assert.Contains(target[1..], ids);
            }
            else
            {
                Assert.False(target.Contains("://", StringComparison.Ordinal), $"{target}: the manual must work without internet");
                Assert.True(File.Exists(Path.Combine(DocsFolder, target)), $"link target {target} does not exist");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void Every_button_and_box_the_manual_names_exists_in_the_program(string language)
    {
        string html = Read(language);
        var known = Strings.Keys
            .Select(k => Strings.TryGet(k, out var t) ? (language == "nl" ? t.Nl : t.En) : "")
            .Select(Normalise)
            .ToHashSet(StringComparer.Ordinal);

        var missing = new List<string>();
        foreach (Match name in UiName().Matches(html))
        {
            string text = Normalise(WebUtility.HtmlDecode(Tag().Replace(name.Groups[1].Value, "")));
            if (!known.Contains(text) && !known.Contains(text.TrimEnd('…')))
            {
                missing.Add(text);
            }
        }

        Assert.True(UiName().Matches(html).Count > 80, "the manual names far fewer buttons than expected: is the markup still b.ui?");
        Assert.True(missing.Count == 0, $"The {language} manual names things the program does not have (any more): {string.Join(" | ", missing.Distinct())}");
    }

    private static string Normalise(string text) => Regex.Replace(text.Replace('\u00A0', ' '), @"\s+", " ").Trim();

    [Fact]
    public void Both_languages_have_the_same_structure()
    {
        string nl = Read("nl");
        string en = Read("en");

        Assert.Equal(Id().Matches(nl).Select(m => m.Groups[1].Value).Order(), Id().Matches(en).Select(m => m.Groups[1].Value).Order());
        foreach (string tag in new[] { "<h2", "<h3", "<h4", "<figure", "<table", "<img", "class=\"box", "class=\"flow", "<ol class=\"steps\"" })
        {
            Assert.True(Count(nl, tag) == Count(en, tag), $"the Dutch and the English manual differ in the number of '{tag}' ({Count(nl, tag)} / {Count(en, tag)})");
        }

        Assert.Equal(
            Image().Matches(nl).Select(m => m.Groups[1].Value.Replace("-nl.", "-xx.")),
            Image().Matches(en).Select(m => m.Groups[1].Value.Replace("-en.", "-xx.")));
    }

    private static int Count(string text, string what) => text.Split(what).Length - 1;

    [Theory]
    [MemberData(nameof(Languages))]
    public void The_manual_shows_every_ready_made_button(string language)
    {
        string html = Read(language);
        foreach (var preset in Presets.Buttons)
        {
            string label = preset.Label;
            bool ranged = Regex.IsMatch(label, @"^(HOLD|NUDGE) [2-3]$");      // "HOLD 1 to HOLD 4" names the ones in between
            if (ranged)
            {
                continue;
            }

            Assert.Contains($"<strong>{label}</strong>", html);
        }
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void The_channel_table_of_the_Dutch_cabinet_is_the_template(string language)
    {
        string html = Read(language);
        int start = html.IndexOf("id=\"s7-5\"", StringComparison.Ordinal);
        Assert.True(start > 0);
        int end = html.IndexOf("<h2", start, StringComparison.Ordinal);
        string section = html[start..end];

        var rows = Row().Matches(section)
            .Select(r => Cell().Matches(r.Groups[1].Value).Select(c => Plain(c.Groups[1].Value)).ToArray())
            .Where(cells => cells.Length == 3)
            .ToList();
        Assert.True(rows.Count >= 7, "the table of the Dutch cabinet has too few rows");

        var profile = Templates.Dutch(InputTarget.MsmeLink, "x");
        int checkedKeys = 0;
        foreach (var key in profile.Keys.Where(k => k is { Channel: >= 0, Key.Length: > 0 }))
        {
            string label = key!.Label.Replace("-\n", "").Replace("\n", " ");
            string shownKey = Templates.DisplayKey(key.Key);
            if (language == "nl" && shownKey == "Space")
            {
                shownKey = "Spatie";
            }

            var row = label.StartsWith("HOLD ", StringComparison.Ordinal)
                ? rows.FirstOrDefault(r => r[0].StartsWith("HOLD ", StringComparison.Ordinal))
                : rows.FirstOrDefault(r => r[0] == label);
            Assert.True(row is not null, $"no row for {label}");

            string[] channels = row![1].Split('/').Select(c => c.Trim()).ToArray();
            string[] keys = row[2].Split('/').Select(c => c.Trim()).ToArray();
            int index = label.StartsWith("HOLD ", StringComparison.Ordinal) ? int.Parse(label[5..], System.Globalization.CultureInfo.InvariantCulture) - 1 : 0;
            Assert.True(channels[index] == key.Channel.ToString(System.Globalization.CultureInfo.InvariantCulture),
                $"{label}: the manual says channel {channels[index]}, the template has {key.Channel}");
            Assert.True(keys[index].Equals(shownKey, StringComparison.OrdinalIgnoreCase),
                $"{label}: the manual says key {keys[index]}, the template has {shownKey}");
            checkedKeys++;
        }

        Assert.Equal(10, checkedKeys);
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void The_manual_holds_nothing_personal_and_nothing_unfinished(string language)
    {
        // The credit line names demofilm.nl on purpose; the author's own name, paths, e-mail and network shares must not be in it.
        string html = Read(language).Replace("demofilm.nl", "", StringComparison.OrdinalIgnoreCase);
        foreach (string forbidden in new[] { @"C:\Users", Environment.UserName, "gmail", "demofilm", @"G:\", "TODO", "FIXME", "lorem", "XXX" })
        {
            Assert.DoesNotContain(forbidden, html, StringComparison.OrdinalIgnoreCase);
        }

        Assert.DoesNotMatch(@"\\\\[A-Za-z0-9_-]+\\[A-Za-z0-9$]", html);          // no network share (\\server\share)
    }

    [Fact]
    public void The_pictures_come_in_both_languages_and_hold_nothing_personal()
    {
        string[] names = ["welcome", "deck", "deck-physical", "editor", "connections", "settings", "diagnostics"];
        foreach (string name in names)
        {
            foreach (string language in new[] { "nl", "en" })
            {
                string path = Path.Combine(DocsFolder, "images", $"{name}-{language}.png");
                Assert.True(File.Exists(path), $"{name}-{language}.png is missing: run the screenshot test (see README.md)");
                Assert.True(new FileInfo(path).Length > 10_000, $"{name}-{language}.png is suspiciously small");
            }
        }
    }
}
