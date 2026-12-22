// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Localization;
using Xunit;

namespace Arcanum.Data.Tests;

/// <summary>The interface's translations: how texts are looked up and shown, and that the files in locale/ are sound.</summary>
[Collection("Localization")] // the language in use is one for the whole process
public class LocalizationTests : IDisposable
{
    private const string Header = "msgid \"\"\nmsgstr \"\"\n\"Language: es\\n\"\n\"X-Language-Name: Español\\n\"\n";

    public void Dispose() => Loc.Use(null);

    private static void Use(string entries) => Loc.Use(Catalog.Parse(Header + entries));

    [Fact]
    public void WithoutATranslationTheEnglishTextShows()
    {
        int left = 2;
        Assert.Equal("Settings", Loc.T("Settings"));
        Assert.Equal("Braces {} and 2 left", Loc.T($"Braces {{}} and {left} left"));
        Use("");
        Assert.Equal("2 left", Loc.T($"{left} left"));
        Assert.Equal("Settings", Loc.T("Settings"));
    }

    [Fact]
    public void ATranslationMayReorderAndReformatItsValues()
    {
        Use("\nmsgid \"Won {0:P1} of {1}\"\nmsgstr \"De {1}, ganó {0:0.00}\"\n");
        double rate = 0.5;
        int games = 10;
        Assert.Equal($"De 10, ganó {0.5.ToString("0.00", Loc.Culture)}", Loc.T($"Won {rate:P1} " + $"of {games}"));
    }

    [Theory]
    [InlineData(1, "1 carta")]
    [InlineData(0, "0 cartas")]
    [InlineData(5, "5 cartas")]
    public void NumbersTakeTheirPluralForm(int n, string shown)
    {
        Assert.Equal(n == 1 ? "1 card" : $"{n} cards", Loc.N(n, $"{n} card", $"{n} cards"));
        Use("\nmsgid \"{0} card\"\nmsgid_plural \"{0} cards\"\nmsgstr[0] \"{0} carta\"\nmsgstr[1] \"{0} cartas\"\n");
        Assert.Equal(shown, Loc.N(n, $"{n} card", $"{n} cards"));
    }

    [Theory]
    [InlineData("fr", 0, 0)] // French counts zero as one
    [InlineData("fr", 2, 1)]
    [InlineData("de", 0, 1)]
    [InlineData("de", 1, 0)]
    [InlineData("ja", 5, 0)] // no plurals
    [InlineData("ko", 5, 0)]
    [InlineData("zh_CN", 1, 0)]
    [InlineData("zh_TW", 5, 0)]
    public void EachLanguageHasItsPluralForms(string language, int n, int form)
    {
        var forms = language is "fr" or "de" ? new[] { "a", "b" } : new[] { "a" };
        var catalog = Catalog.Parse($"msgid \"\"\nmsgstr \"\"\n\"Language: {language}\\n\"\n\nmsgid \"x\"\nmsgid_plural \"y\"\n"
            + string.Concat(forms.Select((f, i) => $"msgstr[{i}] \"{f}\"\n")));
        Assert.Equal(forms[form], catalog.FindPlural(null, "x", n));
        Loc.Use(catalog);
        Assert.StartsWith(language[..2], Loc.Culture.Name);
    }

    [Fact]
    public void AContextTellsApartTheSameEnglishText()
    {
        Use("\nmsgctxt \"menu\"\nmsgid \"Play\"\nmsgstr \"Jugar\"\n\nmsgctxt \"button\"\nmsgid \"Play\"\nmsgstr \"Reproducir\"\n");
        Assert.Equal("Jugar", Loc.C("menu", "Play"));
        Assert.Equal("Reproducir", Loc.C("button", "Play"));
        Assert.Equal("Play", Loc.T("Play"));
    }

    [Fact]
    public void ABrokenOrDoubtfulTranslationShowsTheEnglishText()
    {
        Use("\nmsgid \"{0} left\"\nmsgstr \"quedan {3}\"\n\n#, fuzzy\nmsgid \"Quit\"\nmsgstr \"Quitar\"\n");
        int n = 4;
        Assert.Equal("4 left", Loc.T($"{n} left"));
        Assert.Equal("Quit", Loc.T("Quit"));
    }

    [Fact]
    public void LongAndEscapedTextsAreReadWhole()
    {
        Use("\nmsgid \"\"\n\"First\\n\"\n\"\\\"second\\\"\"\nmsgstr \"\"\n\"Primero\\n\"\n\"\\\"segundo\\\"\"\n");
        Assert.Equal("Primero\n\"segundo\"", Loc.T("First\n\"second\""));
    }

    [Fact]
    public void OrdinalsAreWrittenTheLanguagesWay()
    {
        var eighth = new Ordinal(8);
        Assert.Equal("Usually picked 8th", Loc.T($"Usually picked {eighth}"));
        Use("\nmsgid \"Usually picked {0}\"\nmsgstr \"Turno {0:n}\"\n");
        Assert.Equal("Turno 8", Loc.T($"Usually picked {eighth}"));
    }

    [Fact]
    public void TheTranslationFilesAreSound()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "Arcanum.sln"))) folder = Path.GetDirectoryName(folder)!;
        var files = Directory.GetFiles(Path.Combine(folder, "locale"), "*.po");
        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            var catalog = Catalog.Parse(File.ReadAllText(file));
            Assert.Equal(Path.GetFileNameWithoutExtension(file), catalog.Language);
            Assert.Empty(catalog.Entries.Select(Catalog.Problem).Where(p => p is not null));
        }
    }
}
