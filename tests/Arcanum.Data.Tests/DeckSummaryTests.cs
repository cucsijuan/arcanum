// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.CardData;
using Arcanum.Data.Decks;
using Arcanum.Data.Formats;
using Xunit;

namespace Arcanum.Data.Tests;

public class DeckSummaryTests
{
    private static CardRecord Card(string name, string type, string cost, string[] colors, double? eur = null, string[]? identity = null) => new()
    {
        OracleId = "o-" + name, Name = name, Layout = "normal", TypeLine = type, ManaCost = cost, Colors = colors,
        ColorIdentity = identity ?? colors, Power = type.Contains("Creature") ? "2" : null, Toughness = type.Contains("Creature") ? "2" : null,
        Legalities = new Dictionary<string, string> { ["eternal"] = "legal", ["grand"] = "legal" },
        Printings = new[] { new Printing("abc", "Alpha Set", "1", "common", "id-" + name, "2020-01-01", "expansion", true, Array.Empty<RelatedToken>()) { Prices = new PrintingPrices(eur, null, null, null) } },
    };

    private static readonly CardDatabase Db = new(new[]
    {
        Card("Forest", "Basic Land — Forest", "", Array.Empty<string>()),
        Card("Mountain", "Basic Land — Mountain", "", Array.Empty<string>()),
        Card("Glade Cub", "Creature — Bear", "{1}{G}", new[] { "G" }, 0.10),
        Card("Ember Bolt", "Instant", "{R}", new[] { "R" }, 2.50),
        Card("Grove Queen", "Legendary Creature — Elf", "{2}{G}{W}", new[] { "G", "W" }, 4.00),
    });

    private static readonly FormatRules Eternal = FormatRules.Parse("""
        { "id": "eternal", "name": "Eternal", "legality": "eternal", "minDeckSize": 60, "maxCopies": 4, "sideboardMax": 15 }
        """);

    private static readonly FormatRules Grand = FormatRules.Parse("""
        { "id": "grand", "name": "Grand", "legality": "grand", "minDeckSize": 100, "maxDeckSize": 100, "maxCopies": 1, "commander": true, "sideboardMax": 0 }
        """);

    [Fact]
    public void AnArchetypeDeckFromOneSetIsDescribed()
    {
        var deck = DeckList.Parse("4 Glade Cub (ABC) 1\n4 Ember Bolt (ABC) 1\n26 Forest\n26 Mountain\n");
        var summary = DeckSummaries.Describe(deck, "abc-rg", Db, new[] { Eternal, Grand });
        Assert.Equal("Archetype", summary.Kind);
        Assert.Equal("abc", summary.Set); // basic lands without a printing don't make it a mix
        Assert.Equal(new[] { "R", "G" }, summary.Colors);
        Assert.Equal(60, summary.Cards);
        Assert.Equal(4 * 0.10 + 4 * 2.50, summary.Price!.Value, 6);
        Assert.Equal(new[] { "Ember Bolt" }, summary.Covers); // the most expensive spell
        Assert.Equal(new[] { "eternal" }, summary.LegalFormats);
    }

    [Fact]
    public void KindsComeFromTheFileNameAndMixedSetsHaveNoSet()
    {
        var deck = DeckList.Parse("4 Glade Cub (ABC) 1\n4 Ember Bolt (XYZ) 7\n52 Forest\n");
        Assert.Null(DeckSummaries.Describe(deck, "tournament-red-aggro", Db, new[] { Eternal }).Set);
        Assert.Null(DeckSummaries.Describe(deck, null, Db, new[] { Eternal }).Set);
        // A ready-made deck's file name gives its product set when some of its cards are printed from it.
        Assert.Equal("abc", DeckSummaries.Describe(deck, "abc-starter-big-cats", Db, new[] { Eternal }).Set);
        Assert.Null(DeckSummaries.Describe(deck, "qrs-starter-big-cats", Db, new[] { Eternal }).Set);
        Assert.Equal("Starter", DeckSummaries.Describe(deck, "abc-starter-big-cats", Db, new[] { Eternal }).Kind);
        Assert.Equal("Welcome", DeckSummaries.Describe(deck, "abc-welcome-red", Db, new[] { Eternal }).Kind);
        Assert.Equal("Constructed", DeckSummaries.Describe(deck, "tournament-red-aggro", Db, new[] { Eternal }).Kind);
        Assert.Equal(DeckSummaries.Yours, DeckSummaries.Describe(deck, null, Db, new[] { Eternal }).Kind);
    }

    [Fact]
    public void ACommanderDeckShowsItsCommanderAndColorIdentity()
    {
        var deck = DeckList.Parse("Commander\n1 Grove Queen\nDeck\n99 Forest\n");
        var summary = DeckSummaries.Describe(deck, "abc-grove", Db, new[] { Eternal, Grand });
        Assert.Equal("Commander", summary.Kind);
        Assert.Equal(new[] { "W", "G" }, summary.Colors);
        Assert.Equal(new[] { "Grove Queen" }, summary.Covers);
        Assert.Equal(100, summary.Cards);
        Assert.Contains("grand", summary.LegalFormats);
    }

    [Fact]
    public void StatCardsCountColoredSymbolsAndGroupByType()
    {
        var deck = DeckList.Parse("2 Grove Queen\n4 Ember Bolt\n10 Forest\n1 Nowhere Card\n");
        var stats = DeckSummaries.StatCards(deck.Main, Db);
        Assert.Equal(3, stats.Count); // the unknown card is left out
        var queen = stats[0];
        Assert.Equal(4, queen.ManaValue);
        Assert.Equal(1, queen.Pips["G"]);
        Assert.Equal(1, queen.Pips["W"]);
        Assert.Equal("Creatures", queen.Group);
        Assert.Equal("Instants", stats[1].Group);
        Assert.True(stats[2].IsLand);
        Assert.Equal(16, DeckStatistics.Types(stats).Values.Sum());
    }

    [Fact]
    public void AChosenCoverWins()
    {
        var deck = DeckList.Parse("# cover: Glade Cub\n4 Glade Cub\n4 Ember Bolt\n52 Forest\n");
        Assert.Equal(new[] { "Glade Cub" }, DeckSummaries.Covers(deck, Db));
    }
}
