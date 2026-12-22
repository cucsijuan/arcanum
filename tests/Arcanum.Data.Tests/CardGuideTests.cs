// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.CardData;
using Arcanum.Data.Decks;
using Arcanum.Engine.Cards;

namespace Arcanum.Data.Tests;

/// <summary>What the classic game says of its cards for the deck screens, and the same search with another game's cards.</summary>
public class CardGuideTests
{
    private static CardRecord Card(string name, string type, string cost, string[] colors, string[]? produces = null) => new()
    {
        OracleId = "o-" + name, Name = name, Layout = "normal", TypeLine = type, ManaCost = cost, Colors = colors, ProducedMana = produces ?? Array.Empty<string>(),
    };

    private static readonly CardDatabase Db = new(new[]
    {
        Card("Glade Cub", "Creature — Bear", "{1}{G}", new[] { "G" }),
        Card("Ashen Pact", "Sorcery", "{B}{R}", new[] { "B", "R" }),
        Card("Ember Bolt", "Instant", "{R}", new[] { "R" }),
        Card("Old Relic", "Artifact", "{9}", Array.Empty<string>()),
        Card("Forest", "Basic Land — Forest", "", Array.Empty<string>(), new[] { "G" }),
    });

    private static ICardGuide Guide => ClassicCardGuide.Instance;

    private static List<string> Found(string facet, params string[] options)
    {
        var f = Guide.Facets.Single(x => x.Id == facet);
        var test = f.Test(options.Select(id => f.Options.Single(o => o.Id == id)));
        return Db.Search(new CardQuery { Tests = test is null ? Array.Empty<Func<CardListing, bool>>() : new[] { test } }).Select(e => e.Name).ToList();
    }

    [Fact]
    public void FiltersFindWhatTheyFound()
    {
        Assert.Equal(new[] { "Ashen Pact", "Ember Bolt" }, Found("color", "R"));
        Assert.Equal(new[] { "Ashen Pact" }, Found("color", "R", "B")); // every color chosen
        Assert.Equal(new[] { "Forest", "Old Relic" }, Found("color", "C"));
        Assert.Equal(new[] { "Ember Bolt", "Old Relic" }, Found("value", "1", "7")); // any value chosen; 7 and up
        Assert.Equal(new[] { "Glade Cub" }, Found("type", nameof(CardType.Creature)));
        Assert.Equal(5, Found("type", nameof(CardType.None)).Count);
        Assert.Equal(5, Found("color").Count);
    }

    [Theory]
    [InlineData("MV 2–4", "2", "3", "4")]
    [InlineData("MV 5–7+", "5", "6", "7")]
    [InlineData("MV 1,7+", "7", "1")]
    [InlineData("MV 3", "3")]
    public void ChosenManaValuesInShort(string expected, params string[] ids)
    {
        var facet = Guide.Facets.Single(f => f.Id == "value");
        Assert.Equal(expected, facet.Describe(ids.Select(id => facet.Options.Single(o => o.Id == id)).ToList()));
    }

    [Fact]
    public void PilesByTypeValueAndColorEndWithLandsAndUnknownCards()
    {
        var cards = new[] { "Forest", "Old Relic", "Nobody", "Ashen Pact", "Glade Cub", "Ember Bolt" }.Select(n => (CardListing?)Db.Find(n)).ToList();
        List<string> Piles(int grouping) => cards.Select(Guide.Groupings[grouping].GroupOf).Distinct().OrderBy(g => g.Order).Select(g => g.Id).ToList();
        Assert.Equal(new[] { "Creatures", "Instants", "Sorceries", "Artifacts", "Lands", "Unknown" }, Piles(0));
        Assert.Equal(new[] { "1", "2", "7+", "Lands", "Unknown" }, Piles(1));
        Assert.Equal(new[] { "R", "G", "M", "C", "Lands", "Unknown" }, Piles(2));
    }

    [Fact]
    public void StatisticsCountTheDeck()
    {
        var spells = new[] { new DeckLine(Db.Find("Glade Cub")!, 20), new DeckLine(Db.Find("Ashen Pact")!, 3) };
        var main = spells.Append(new DeckLine(Db.Find("Forest")!, 17)).ToList();
        var panels = Guide.Panels(new DeckCount(main.Append(new DeckLine(Db.Find("Old Relic")!, 1)).ToList(), main, First: true));
        var curve = Assert.IsType<ColumnsPanel>(panels[0]);
        Assert.Equal(new[] { "0", "0", "23", "0", "0", "0", "0", "1" }, curve.Columns.Select(c => c.Value));
        Assert.Equal(new[] { "G", "M", "C" }, curve.Legend.Select(c => c.Id));
        var colors = Assert.IsType<PairsPanel>(panels[1]);
        Assert.Equal((20.0, 17.0), (colors.Items[^1].Above, colors.Items[^1].Below));
        Assert.Equal(new[] { "Creatures", "Sorceries", "Artifacts", "Lands" }, Assert.IsType<BarsPanel>(panels[2]).Rows.Select(r => r.Id));
        // The odds count only the cards drawn: 17 lands in 40.
        Assert.Equal(DeckStatistics.Exactly(40, 17, 7, 3), Assert.IsType<ColumnsPanel>(panels[3]).Columns[3].Parts[0].Amount);
        Assert.Equal(DeckStatistics.LandDrops(40, 17, 2, onThePlay: true), Assert.IsType<BarsPanel>(panels[4]).Rows[1].Amount);
    }

    [Fact]
    public void ADeckAtAGlanceIsItsCurve()
    {
        var glance = Guide.Glance(new[] { new DeckLine(Db.Find("Glade Cub")!, 3), new DeckLine(Db.Find("Old Relic")!, 1), new DeckLine(Db.Find("Forest")!, 9) });
        Assert.Equal(new[] { "0", "0", "3", "0", "0", "0", "0", "1" }, glance.Columns.Select(c => c.Value));
        Assert.Equal("7+", glance.Columns[^1].Key);
        Assert.NotEqual("", glance.Note);
    }

    [Fact]
    public void AnEmptyDeckHasPanelsToo()
    {
        var none = Array.Empty<DeckLine>();
        var panels = Guide.Panels(new DeckCount(none, none, First: false));
        Assert.Equal(5, panels.Count);
        Assert.Empty(Assert.IsType<ColumnsPanel>(panels[3]).Columns);
        Assert.NotNull(panels[3].Empty);
    }

    // ---------------------------------------------------------------- another game's cards

    private sealed record TileInfo : CardInfo
    {
        public override string RulesId => Name;
        public int Speed { get; init; }
        public string Clan { get; init; } = "";
    }

    private sealed class Tile(string name, string clan, int speed, string rarity) : CardListing
    {
        public override string Name => name;
        public override CardInfo Info { get; } = new TileInfo
        {
            Name = name, Clan = clan, Speed = speed,
            Printings = new[] { new Printing("abc", "First Set", "1", rarity, name, "2020-01-01", "expansion", true, Array.Empty<RelatedToken>()) },
        };
        public override bool IsSupported => true;
    }

    private sealed class TileSearch : ICardSearchLanguage
    {
        private static TileInfo Of(CardListing c) => (TileInfo)c.Info;
        public CardTerm? Keyword(string key, string op, string raw) => key switch
        {
            "clan" => CardTerm.Text(raw, c => new[] { Of(c).Clan }),
            "speed" => CardTerm.Number(op, raw, c => Of(c).Speed, Numbers),
            _ => null,
        };
        public CardTerm? Is(string value) => value == "fast" ? CardTerm.Is(c => Of(c.Card).Speed > 5) : null;
        public bool LacksData(string value) => false;
        public IReadOnlyDictionary<string, Func<CardListing, double?>> Numbers { get; } = new Dictionary<string, Func<CardListing, double?>> { ["speed"] = c => Of(c).Speed };
        public IReadOnlyDictionary<string, Func<CardListing, IComparable>> Orders { get; } = new Dictionary<string, Func<CardListing, IComparable>> { ["speed"] = c => Of(c).Speed };
        public IReadOnlyList<Rarity> Rarities { get; } = new Rarity[] { new("plain", "p"), new("grand", "g"), new("fabled", "f") };
    }

    [Theory]
    [InlineData("clan:river", "Heron,Otter")]
    [InlineData("speed>=4 -clan:river", "Lynx")]
    [InlineData("is:fast or name:otter", "Lynx,Otter")]
    [InlineData("r>=grand order:speed dir:desc", "Lynx,Heron")]
    [InlineData("s:abc r:p", "Otter")]
    [InlineData("prints<speed order:speed", "Otter,Heron,Lynx")]
    public void TheSearchLanguageServesAnotherGame(string search, string expected)
    {
        var tiles = new[] { new Tile("Heron", "River", 4, "grand"), new Tile("Lynx", "Hill", 7, "fabled"), new Tile("Otter", "River", 2, "plain") };
        var filter = CardSearch.Parse(search, new TileSearch());
        Assert.Empty(filter.Warnings);
        Assert.Equal(expected.Split(','), filter.Sort(tiles.Where(filter.Matches)).Select(t => t.Name));
    }

    [Fact]
    public void AnotherGamesSearchDoesNotKnowTheClassicTerms() =>
        Assert.Single(CardSearch.Parse("mv<=3", new TileSearch()).Warnings);
}
