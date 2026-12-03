// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Career;
using Arcanum.Data.Limited;

namespace Arcanum.Data.Tests;

/// <summary>A prize's gift deck: one of the content's free decks, of the event's set when it has some.</summary>
public partial class CareerTests
{
    private static readonly Dictionary<string, string> GiftDeckLists = new()
    {
        ["abc-gift-one"] = "# One Deck — one of the set's free decks (official decklist).\n2 Card 3 (ABC) 3\n1 Card 17 (ABC) 17",
        ["abc-gift-two"] = "# Two Deck — one of the set's free decks (official decklist).\n2 Card 4 (ABC) 4\n1 Card 16 (ABC) 16",
        ["xyz-gift-three"] = "# Three Deck — one of the set's free decks (official decklist).\n3 Card 5 (ABC) 5",
    };

    /// <summary>The test world whose Saturday tournament's first prize gives one of <paramref name="gifts"/>.</summary>
    private static CareerWorld GiftWorld(params string[] gifts) => SeasonGiftWorld(null, gifts);

    private static CareerWorld SeasonGiftWorld(string? season, params string[] gifts)
    {
        var json = ContentJson
            .Replace("\"challengesPerWeek\": 2", "\"challengesPerWeek\": 0")
            .Replace("\"precons\": [{ \"deck\": \"other\" }],", $"\"precons\": [{{ \"deck\": \"other\" }}], \"giftDecks\": [{string.Join(", ", gifts.Select(g => $"\"{g}\""))}],")
            .Replace("{ \"place\": 1, \"cash\": 10000, \"tokens\": 1 }", "{ \"place\": 1, \"cash\": 10000, \"tokens\": 1, \"giftDeck\": true }");
        return new CareerWorld(CareerContent.Parse(json), Database(), new[] { SetDefinition.Parse(SetJson) },
            name => GiftDeckLists.GetValueOrDefault(name) ?? Decks.GetValueOrDefault(name), season: season is null ? null : CareerSeason.Parse(season));
    }

    private static (CareerState State, CareerResult Result) PlaySaturday(CareerWorld world, int place, ulong seed = 42)
    {
        var state = new CareerState();
        var journal = new List<CareerAction> { new StartCareer(T0, seed, "sixty") };
        CareerRules.Apply(state, journal[0], world);
        state.Cash = 5000;
        var saturday = T0.AddDays(5);
        Do(state, journal, world, new EnterEvent(saturday, "sat", CareerRules.PayCash, Sixty));
        var result = Do(state, journal, world, new FinishEvent(saturday.AddHours(2), place == 1 ? 3 : 1, place == 1 ? 0 : 2, 0, place));
        return (state, result);
    }

    [Fact]
    public void TheFirstPrizeGivesOneOfTheFeaturedSetsGiftDecksAndItsCards()
    {
        var world = GiftWorld("abc-gift-one", "abc-gift-two", "xyz-gift-three");
        var (state, result) = PlaySaturday(world, 1);
        Assert.Contains(result.GiftDeck, new[] { "abc-gift-one", "abc-gift-two" });
        var cards = GiftDeckLists[result.GiftDeck!].Split('\n').Skip(1).Sum(line => int.Parse(line.Split(' ')[0]));
        Assert.Equal(cards, state.CollectionSize - PlaySaturday(GiftWorld(), 1).State.CollectionSize);
        Assert.Contains(state.Notes, entry => entry.Text.Contains("the Alphabet " + (result.GiftDeck == "abc-gift-one" ? "One Deck" : "Two Deck")));
    }

    [Fact]
    public void WithoutGiftDecksOfTheFeaturedSetTheFirstPrizeGivesOneOfAnySet()
    {
        var (_, result) = PlaySaturday(GiftWorld("xyz-gift-three"), 1);
        Assert.Equal("xyz-gift-three", result.GiftDeck);
    }

    [Fact]
    public void OnlyTheFirstPrizeGivesAGiftDeck()
    {
        var (_, result) = PlaySaturday(GiftWorld("abc-gift-one", "abc-gift-two"), 4);
        Assert.Null(result.GiftDeck);
    }

    [Fact]
    public void TheGiftDeckIsTheSameForTheSameCareer()
    {
        var world = GiftWorld("abc-gift-one", "abc-gift-two");
        Assert.Equal(PlaySaturday(world, 1, seed: 7).Result.GiftDeck, PlaySaturday(world, 1, seed: 7).Result.GiftDeck);
        // Over many careers both decks come up.
        var given = Enumerable.Range(1, 40).Select(s => PlaySaturday(world, 1, seed: (ulong)s).Result.GiftDeck).ToHashSet();
        Assert.Equal(new HashSet<string?> { "abc-gift-one", "abc-gift-two" }, given);
    }

    /// <summary>A season that gives the gift deck at the draft night too (as the season editor writes it).</summary>
    private const string GiftDraftSeason = """
        {
          "schemaVersion": 1,
          "changes": [
            { "from": "2026-10-12", "until": "2026-10-18", "events": [
                { "id": "draft", "name": "Draft night", "when": "Wednesday", "kind": "draft", "players": 8, "rounds": 3, "entry": 1500, "entryBoosters": 3,
                  "prizes": [{ "wins": 3, "boosters": 6, "reputation": 10, "giftDeck": true }, { "wins": 0, "reputation": 1 }] } ] }
          ]
        }
        """;

    [Fact]
    public void ASeasonCanGiveTheGiftDeckAtAnotherEvent()
    {
        var world = SeasonGiftWorld(GiftDraftSeason, "abc-gift-one", "abc-gift-two");
        Assert.Empty(world.Season!.Problems(world.Content, world.Sets, new HashSet<string>()));
        var state = new CareerState();
        var journal = new List<CareerAction> { new StartCareer(T0, 42, "sixty") };
        CareerRules.Apply(state, journal[0], world);
        var wednesday = T0.AddDays(2);
        Do(state, journal, world, new EnterEvent(wednesday, "draft", CareerRules.PayBoosters));
        var pool = Enumerable.Range(1, 24).Select(i => new CardKey($"Card {1 + i % 15}", "ABC", $"{1 + i % 15}").ToString()).ToList();
        var result = Do(state, journal, world, new FinishEvent(wednesday.AddHours(2), 3, 0, 0, 1, pool));
        Assert.Contains(result.GiftDeck, new[] { "abc-gift-one", "abc-gift-two" });
        // Without gift decks in the content, the season's prize is a problem.
        Assert.Contains(SeasonGiftWorld(GiftDraftSeason).Season!.Problems(GiftWorld().Content, world.Sets, new HashSet<string>()), p => p.Contains("gift deck"));
    }
}
