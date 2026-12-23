// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Localization;
using Xunit;

namespace Arcanum.Data.Tests;

/// <summary>The interface's translations: how texts are looked up and shown, and that the files in locale/ are sound.</summary>
[Collection("Localization")] // the language in use is one for the whole process
public class LocalizationTests : IDisposable
{
    private const string Header = "msgid \"\"\nmsgstr \"\"\n\"Language: es\\n\"\n\"X-Language-Name: Español\\n\"\n";

    public void Dispose()
    {
        Loc.UseContent(null);
        Loc.Use(null);
    }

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
    public void ATextKeptInEnglishIsRecognizedAndTranslatedWithItsValues()
    {
        Use("\nmsgctxt \"phrase\"\nmsgid \"Bought {0} for {1}.\"\nmsgstr \"Por {1} compraste {0}.\"\n"
            + "\nmsgctxt \"phrase\"\nmsgid \"{0} boosters\"\nmsgstr \"{0} sobres\"\n"
            + "\nmsgctxt \"phrase\"\nmsgid \"Pay {{T}} for {0}?\"\nmsgstr \"¿Pagar {{T}} por {0}?\"\n");
        Assert.Equal("Por 3.00 compraste 2 sobres.", Loc.Said("Bought 2 boosters for 3.00."));
        Assert.Equal("¿Pagar {T} por Night Vigil?", Loc.Said("Pay {T} for Night Vigil?"));
        Assert.Equal("Something else", Loc.Said("Something else"));
    }

    [Fact]
    public void AModulesTextsComeFromItsOwnCatalog()
    {
        Use("");
        Loc.UseContent(Catalog.Parse(Header
            + "\nmsgid \"Selling my {card} for {price}\"\nmsgstr \"Por {price} vendo {card}\"\n"
            + "\nmsgid \"Pay {1}{R}?\"\nmsgstr \"¿Pagar {1}{R}?\"\n"
            + "\nmsgid \"Draw a card?\"\nmsgstr \"¿Robar una carta?\"\n"));
        Assert.Equal("¿Robar una carta?", Loc.Content("Draw a card?"));
        Assert.Equal("Por 2.00 vendo Night Vigil", Loc.Said("Selling my Night Vigil for 2.00"));
        Assert.Equal("Night Vigil: ¿Robar una carta?", Loc.Said("Night Vigil: Draw a card?"));
        Assert.Equal("¿Pagar {1}{R}?", Loc.Said("Pay {1}{R}?"));
        Assert.Equal("Pay {5}{G}?", Loc.Said("Pay {5}{G}?")); // (mana symbols aren't values: another cost is another text)
        Loc.UseContent(null);
        Assert.Equal("Draw a card?", Loc.Content("Draw a card?"));
    }

    [Fact]
    public void AGameThatComesInAModuleHasItsTextsThere()
    {
        Use("\nmsgid \"Cost\"\nmsgstr \"Coste\"\n");
        Loc.UseContent(Catalog.Parse(Header
            + "\nmsgid \"Cost\"\nmsgstr \"Otro\"\n"
            + "\nmsgid \"Light: {0}\"\nmsgstr \"Luz: {0}\"\n"
            + "\nmsgctxt \"card\"\nmsgid \"Play\"\nmsgstr \"Jugar\"\n"
            + "\nmsgctxt \"phrase\"\nmsgid \"No lantern.\"\nmsgstr \"Falta un farol.\"\n"
            + "\nmsgctxt \"phrase\"\nmsgid \"{0} isn't for {1}.\"\nmsgstr \"{0} no es para {1}.\"\n"
            + "\nmsgid \"{0} lantern\"\nmsgid_plural \"{0} lanterns\"\nmsgstr[0] \"{0} farol\"\nmsgstr[1] \"{0} faroles\"\n"));
        int n = 2;
        Assert.Equal("Luz: 2", Loc.T($"Light: {n}"));
        Assert.Equal("Jugar", Loc.C("card", "Play"));
        Assert.Equal("2 faroles", Loc.N(n, $"{n} lantern", $"{n} lanterns"));
        Assert.Equal("Falta un farol.", Loc.Said("No lantern."));
        Assert.Equal("Aceite no es para Ana.", Loc.Said("Aceite isn't for Ana."));
        Assert.Equal("Coste", Loc.T("Cost")); // the program's own text wins
        Loc.UseContent(null);
        Assert.Equal("Light: 2", Loc.T($"Light: {n}"));
    }

    [Fact]
    public void ALanguageOfferedToPlayersHasEveryText()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "Arcanum.sln"))) folder = Path.GetDirectoryName(folder)!;
        foreach (var file in Directory.GetFiles(Path.Combine(folder, "locale"), "*.po"))
            if (Catalog.Parse(File.ReadAllText(file)) is { Offered: true } catalog)
                Assert.Empty(catalog.Entries.Where(e => !e.Translated).Select(e => $"{catalog.Language}: {e.Source}"));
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
