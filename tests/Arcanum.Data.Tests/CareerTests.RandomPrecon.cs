// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Career;
using Arcanum.Data.Limited;

namespace Arcanum.Data.Tests;

/// <summary>A product with some of its decks picked at random (<see cref="PreconSpec.Pick"/>).</summary>
public partial class CareerTests
{
    [Fact]
    public void AProductWithRandomDecksGivesDifferentOnesAndItsBoosters()
    {
        var lists = new Dictionary<string, string>
        {
            ["abc-small-one"] = "# One — one of the small decks (official decklist).\n2 Card 3 (ABC) 3",
            ["abc-small-two"] = "# Two — one of the small decks (official decklist).\n2 Card 4 (ABC) 4",
            ["abc-small-three"] = "# Three — one of the small decks (official decklist).\n2 Card 5 (ABC) 5",
        };
        var json = ContentJson.Replace("\"precons\": [{ \"deck\": \"other\" }],",
            "\"precons\": [{ \"deck\": \"abc-small-one\", \"with\": [\"abc-small-two\", \"abc-small-three\"], \"pick\": 2, \"name\": \"Small Pack\", \"price\": 100, \"boosters\": 2, \"boosterSet\": \"abc\" }],");
        var world = new CareerWorld(CareerContent.Parse(json), Database(), new[] { SetDefinition.Parse(SetJson) }, name => lists.GetValueOrDefault(name) ?? Decks.GetValueOrDefault(name));
        var state = new CareerState();
        var journal = new List<CareerAction> { new StartCareer(T0, 42, "sixty") };
        CareerRules.Apply(state, journal[0], world);
        state.Cash = 100_000;
        int boosters = state.Sealed["abc"];
        var pairs = new HashSet<string>();
        for (int i = 1; i <= 40; i++)
        {
            int before = state.CollectionSize;
            var bought = Do(state, journal, world, new BuyPrecon(T0.AddMinutes(i), "abc-small-one"));
            Assert.Equal(2, bought.Decks.Distinct().Count());
            Assert.Equal(4, bought.Cards.Count);
            Assert.Equal(before + 4, state.CollectionSize);
            Assert.Equal(boosters + 2 * i, state.Sealed["abc"]);
            pairs.Add(string.Join("+", bought.Decks));
        }
        Assert.Equal(3, pairs.Count); // every pair comes up
        Assert.Contains(state.Notes, n => n.Text.StartsWith("Bought Small Pack: ", StringComparison.Ordinal));
    }

    [Fact]
    public void AProductGivesOnlyTheCombinationsItComesIn()
    {
        var spec = new PreconSpec("a") { Contents = new[] { new[] { "a", "b" }, new[] { "c1|c2", "a" } } };
        Assert.Equal(new[] { "a", "b", "c1", "c2" }, spec.AllDecks);
        Assert.Equal(2, spec.RandomDecks);
        var seen = Enumerable.Range(0, 100).Select(n => string.Join("+", spec.Draw(CareerRandom.For(7, "test", n)))).ToHashSet();
        Assert.Equal(new[] { "a+b", "c1+a", "c2+a" }, seen.Order());
        Assert.Equal(0, new PreconSpec("a").RandomDecks);
        Assert.Equal(new[] { "a" }, new PreconSpec("a").Draw(new CareerRandom(1)));
    }
}
