using System.Globalization;
using VirtualPacDrive.UI.Localization;

namespace VirtualPacDrive.Tests.Ui;

/// <summary>What "automatic" means for the language. Runs alone: it changes the language of the whole process.</summary>
[Collection("Alone")]
public class AutomaticLanguageTests
{
    [Theory]
    [InlineData("nl-NL", new string[0], true)]
    [InlineData("nl", new string[0], true)]
    [InlineData("nl-BE", new[] { "en-US" }, true)]
    [InlineData("en-GB", new[] { "en-NL", "en-US", "nl-NL" }, true)]      // a Dutch speaker on an English Windows
    [InlineData("en-US", new[] { "en-US", "fr-FR" }, false)]
    [InlineData("en-GB", new string[0], false)]
    [InlineData("de-DE", new[] { "de-DE", "nds-DE" }, false)]
    [InlineData("en-US", new[] { "nld-XX", "nlx-YY" }, false)]            // only the language code nl counts
    public void Automatic_language_is_Dutch_when_Windows_has_Dutch_among_its_languages(string ui, string[] languages, bool dutch) =>
        Assert.Equal(dutch, Loc.ChoosesDutch(ui, languages));

    // Runs on the UI thread, like every other test that switches the language: windows left over from earlier tests may still be bound to
    // Loc.Instance, and Avalonia only lets a control be changed from the thread that owns it.
    [Fact]
    public void Automatic_follows_the_windows_language() => Ui.Run(() =>
    {
        var before = CultureInfo.CurrentUICulture;
        var languagesBefore = Loc.UserLanguages;
        try
        {
            Loc.UserLanguages = () => ["de-DE"];
            CultureInfo.CurrentUICulture = new CultureInfo("nl-NL");
            Loc.Instance.Apply("auto");
            Assert.True(Loc.Instance.Dutch);
            CultureInfo.CurrentUICulture = new CultureInfo("de-DE");
            Loc.Instance.Apply("auto");
            Assert.False(Loc.Instance.Dutch);
            Loc.Instance.Apply(null);
            Assert.False(Loc.Instance.Dutch);
            Loc.Instance.Apply("NL");
            Assert.True(Loc.Instance.Dutch);

            // English Windows, but Dutch is one of the user's languages.
            CultureInfo.CurrentUICulture = new CultureInfo("en-GB");
            Loc.UserLanguages = () => ["en-NL", "en-US", "nl-NL"];
            Loc.Instance.Apply("en");
            Loc.Instance.Apply("auto");
            Assert.True(Loc.Instance.Dutch);

            // The user's own choice always wins.
            Loc.Instance.Apply("en");
            Assert.False(Loc.Instance.Dutch);
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
            Loc.UserLanguages = languagesBefore;
            Loc.Instance.Apply("en");
        }
    });
}
