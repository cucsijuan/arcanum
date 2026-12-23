// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Career;
using Arcanum.Data.Decks;
using Arcanum.Data.Formats;
using Arcanum.Data.Limited;
using Arcanum.Games.Cards;

namespace Arcanum.Data.Tests;

/// <summary>The career's rules with a game that isn't the classic one: its own cards, costs, colors and decks.</summary>
public partial class CareerTests
{
    private sealed record PaintCard : CardInfo
    {
        public override string RulesId => Name;
        public required char Hue { get; init; }
        public int Coats { get; init; }
    }

    private sealed class PaintListing(PaintCard card) : CardListing
    {
        public PaintCard Card => card;
        public override string Name => card.Name;
        public override CardInfo Info => card;
        public override bool IsSupported => true;
    }

    private sealed class PaintSearch : ICardSearchLanguage
    {
        public CardTerm? Keyword(string key, string op, string raw) => null;
        public CardTerm? Is(string value) => null;
        public bool LacksData(string value) => false;
        public IReadOnlyDictionary<string, Func<CardListing, double?>> Numbers => new Dictionary<string, Func<CardListing, double?>>();
        public IReadOnlyDictionary<string, Func<CardListing, IComparable>> Orders => new Dictionary<string, Func<CardListing, IComparable>>();
        public IReadOnlyList<Rarity> Rarities => Array.Empty<Rarity>();
    }

    private sealed class PaintCareer : ICareerGame
    {
        private static PaintCard Tube(int i, string name, char hue, string rarity) => new()
        {
            Name = name, Hue = hue, Coats = i % 3,
            Printings = new[] { new Printing("abc", "Alphabet", $"{i}", rarity, $"p{i}", "2026-01-01", "expansion", true, Array.Empty<RelatedToken>()) },
        };

        public ICardCatalog Cards { get; } = new CardCatalog(
            Enumerable.Range(1, 40).Select(i => Tube(i, $"Tube {i}", i % 2 == 0 ? 'x' : 'y', i <= 20 ? "common" : i <= 30 ? "uncommon" : i <= 36 ? "rare" : "mythic"))
                .Append(Tube(41, "Water", '-', "common")).Select(c => new PaintListing(c)), new PaintSearch());

        public FormatRules Casual { get; } = new() { Id = "wall", Name = "Wall", MinDeckSize = 12, MaxCopies = 3 };
        public FormatRules Multiplayer => Casual;
        public bool IsFree(CardListing card) => card.Name == "Water";
        public bool IsSwappable(CardListing card) => !IsFree(card);
        public int CostOf(CardListing card) => ((PaintListing)card).Card.Coats;
        public IEnumerable<char> ColorsOf(CardListing card) => new[] { ((PaintListing)card).Card.Hue }.Where(c => c != '-');
        public IReadOnlyList<DeckIssue> Check(DeckList deck, FormatRules format) =>
            deck.Main.Sum(e => e.Count) >= format.MinDeckSize ? Array.Empty<DeckIssue>() : new[] { new DeckIssue(IssueSeverity.Error, "Not enough paint.") };
    }

    private static CareerWorld PaintWorld()
    {
        var decks = new Dictionary<string, string>
        {
            ["starter"] = "3 Tube 2 (ABC) 2\n3 Tube 4 (ABC) 4\n6 Water (ABC) 41",
            ["sixty"] = "3 Tube 1 (ABC) 1\n3 Tube 3 (ABC) 3\n6 Water (ABC) 41",
            ["other"] = "3 Tube 6 (ABC) 6\n9 Water (ABC) 41",
        };
        return new CareerWorld(CareerContent.Parse(ContentJson), new PaintCareer(), new[] { SetDefinition.Parse(SetJson) }, decks.GetValueOrDefault);
    }

    [Fact]
    public void AnotherGamesCareerFollowsTheSameRulesWithItsOwnCards()
    {
        var world = PaintWorld();
        world.PrepareTrading();
        var (state, journal) = (new CareerState(), new List<CareerAction>());
        Do(state, journal, world, new StartCareer(T0, 42, "starter"));
        Assert.True(state.OwnedByName("Tube 2") >= 3);

        // Its boosters, from its own printings; the free card is worth nothing and never one of them to sell.
        int before = state.Cards.Sum(c => c.Count);
        Do(state, journal, world, new OpenBooster(T0.AddMinutes(5), "abc"));
        Assert.Equal(before + 8, state.Cards.Sum(c => c.Count));
        Assert.Equal(0, world.Value(new CardKey("Water", "abc", "41")));
        Assert.True(world.Value(new CardKey("Tube 38", "abc", "38")) > world.Value(new CardKey("Tube 2", "abc", "2")));
        Assert.DoesNotContain(world.Singles("abc"), s => s.Card.Name == "Water");

        // Its own word on a deck, and the collection's.
        Assert.Empty(CareerRules.DeckProblems(world.Deck("starter"), state, world));
        Assert.Contains("Not enough paint.", CareerRules.DeckProblems(DeckList.Parse("3 Tube 2"), state, world));
        Assert.Contains(CareerRules.DeckProblems(DeckList.Parse("99 Tube 2"), state, world), p => p.StartsWith("You have "));
        Assert.Equal(new[] { 'x' }, CareerRules.DeckColors(world.Deck("starter"), world));
    }

    [Fact]
    public void AnotherGamesComputerPlayersChangeTheirDecksWithinItsColorsAndCosts()
    {
        var world = PaintWorld();
        var home = CareerRules.Homebrew(world, "sixty", 7);
        Assert.NotEqual(world.Deck("sixty").Export(), home.Export());
        Assert.Equal(6, home.Main.Where(e => e.Name == "Water").Sum(e => e.Count)); // what isn't swappable stays
        Assert.Equal(12, home.Main.Sum(e => e.Count));
        Assert.Equal(new[] { 'y' }, CareerRules.DeckColors(home, world));

        var state = new CareerState();
        CareerRules.Apply(state, new StartCareer(T0, 42, "starter"), world);
        state.Day = state.Day.AddDays(28);
        var rival = CareerRules.OpponentDeck(state, world, "dee", "sixty");
        Assert.True(CareerRules.DeckValue(rival, world) > CareerRules.DeckValue(world.Deck("sixty"), world));
        Assert.All(rival.Main.Where(e => e.Name != "Water").GroupBy(e => e.Name), g => Assert.InRange(g.Sum(e => e.Count), 1, 3)); // its format's copies
    }

    [Fact]
    public void AnotherGamesCareerIsCheckedByReplayingIt()
    {
        var world = PaintWorld();
        var (state, journal) = (new CareerState(), new List<CareerAction>());
        Do(state, journal, world, new StartCareer(T0, 42, "starter"));
        Do(state, journal, world, new BuyBooster(T0.AddMinutes(1), "abc"));
        Do(state, journal, world, new OpenBooster(T0.AddMinutes(2), "abc"));
        var again = new CareerState();
        foreach (var action in journal) CareerRules.Apply(again, action, PaintWorld());
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(state), System.Text.Json.JsonSerializer.Serialize(again));
    }
}
