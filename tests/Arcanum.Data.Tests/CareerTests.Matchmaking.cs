// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Career;
using Arcanum.Data.Decks;
using Arcanum.Data.Limited;

namespace Arcanum.Data.Tests;

/// <summary>Matchmaking: the regulars at the store, the daily opponents, the hidden rating and an event's field.</summary>
public partial class CareerTests
{
    private static readonly DateOnly MatchmakingSince = new(2026, 10, 19);

    private static CareerWorld MatchmakingWorld()
    {
        var json = ContentJson.Replace("\"challengesPerWeek\": 2", "\"challengesPerWeek\": 0");
        int from = json.IndexOf("\"opponents\": [", StringComparison.Ordinal), to = json.IndexOf("\n  ]", from, StringComparison.Ordinal) + 4;
        json = json[..from] + """
            "opponents": [
                { "id": "new", "name": "New", "decks": ["weak-one"], "level": 1, "core": true },
                { "id": "fun", "name": "Fun", "decks": ["other"], "level": 2 },
                { "id": "mid1", "name": "Mid One", "decks": ["other", "std-best"], "level": 3, "core": true },
                { "id": "mid2", "name": "Mid Two", "decks": ["other", "std-best"], "level": 3 },
                { "id": "mid3", "name": "Mid Three", "decks": ["other"], "level": 3 },
                { "id": "good", "name": "Good", "decks": ["std-best"], "level": 4 },
                { "id": "best", "name": "Best", "decks": ["std-best"], "level": 5, "rival": true }
              ],
              "visitors": ["Vic", "Val"],
              "matchmaking": {
                "since": "2026-10-19", "lineup": 5, "lineupWeeks": 4,
                "deckPower": { "std-": 3, "weak-": 1 }, "dailyMiddle": 0.9, "dailyLevel": 3, "highRating": 1300
              }
            """ + json[to..];
        Assert.Contains("matchmaking", json);
        var decks = new Dictionary<string, string>(Decks) { ["weak-one"] = Decks["starter"], ["std-best"] = Decks["other"] };
        return new CareerWorld(CareerContent.Parse(json), Database(), new[] { SetDefinition.Parse(SetJson) }, name => decks.GetValueOrDefault(name));
    }

    private static CareerState MatchmakingCareer(CareerWorld world, ulong seed = 42)
    {
        var state = new CareerState();
        CareerRules.Apply(state, new StartCareer(T0, seed, "starter"), world);
        return state;
    }

    [Fact]
    public void TheCoreRegularsAreAlwaysAtTheStoreAndTheOthersComeAndGoEveryFewWeeks()
    {
        var world = MatchmakingWorld();
        var state = MatchmakingCareer(world);
        // Before matchmaking applies: everyone.
        Assert.Equal(7, CareerRules.AtTheStore(state, world, MatchmakingSince.AddDays(-1)).Count);
        var seen = new HashSet<string>();
        for (int week = 0; week < 40; week++)
        {
            var day = MatchmakingSince.AddDays(7 * week);
            var there = CareerRules.AtTheStore(state, world, day).Select(o => o.Id).ToList();
            Assert.Equal(5, there.Count);
            Assert.Contains("new", there);
            Assert.Contains("mid1", there);
            Assert.Contains("best", there); // a rival
            // The lineup holds for its weeks: the same up to the last day of its turn.
            int turn = CareerRules.WeekOf(day) / 4;
            Assert.Equal(there, CareerRules.AtTheStore(state, world, DateOnly.FromDayNumber((turn * 4 + 3) * 7 + 6)).Select(o => o.Id).ToList());
            seen.UnionWith(there);
        }
        // Everyone shows up sooner or later.
        Assert.Equal(7, seen.Count);
    }

    [Fact]
    public void MostDailyMatchesAreAgainstAMiddleRegularWithADeckShortOfATournamentDeck()
    {
        var world = MatchmakingWorld();
        int middle = 0, total = 0, setDecks = 0;
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var state = MatchmakingCareer(world, seed);
            for (int day = 0; day < 10; day++)
            {
                var utc = new DateTime(MatchmakingSince.AddDays(day), new TimeOnly(10, 0), DateTimeKind.Utc);
                var (opponent, deck) = CareerRules.NextDailyOpponent(state, world, utc);
                total++;
                if (opponent.Level != 3) continue;
                middle++;
                if (deck == "other") setDecks++;
            }
        }
        double share = middle / (double)total;
        Assert.InRange(share, 0.8, 0.97);
        // Only the few drawn at any level may bring a tournament deck.
        Assert.True(setDecks >= middle * 0.93, $"{setDecks} of {middle}");
    }

    [Fact]
    public void APlayerRatedHighMeetsStrongerDailyOpponents()
    {
        var world = MatchmakingWorld();
        double StrongShare(int rating)
        {
            int strong = 0, total = 0;
            for (ulong seed = 1; seed <= 40; seed++)
            {
                var state = MatchmakingCareer(world, seed);
                state.Rating = rating;
                for (int day = 0; day < 10; day++)
                {
                    var utc = new DateTime(MatchmakingSince.AddDays(day), new TimeOnly(10, 0), DateTimeKind.Utc);
                    var (opponent, _) = CareerRules.NextDailyOpponent(state, world, utc);
                    total++;
                    if (opponent.Level >= 4) strong++;
                }
            }
            return strong / (double)total;
        }
        double usual = StrongShare(1000), high = StrongShare(1400);
        Assert.True(usual < 0.1, $"{usual}");
        Assert.True(high > usual + 0.4, $"{high} against {usual}");
    }

    [Fact]
    public void TheRatingFollowsTheResultsAndTheRegularsRecordIsKept()
    {
        var world = MatchmakingWorld();
        var state = MatchmakingCareer(world);
        var journal = new List<CareerAction>();
        var day = new DateTime(MatchmakingSince, new TimeOnly(10, 0), DateTimeKind.Utc);
        Do(state, journal, world, new StartDaily(day, CareerRules.CashReward));
        var opponent = state.Pending!.OpponentId;
        Do(state, journal, world, new FinishMatch(day.AddMinutes(20), Won: true));
        Assert.True(state.Rating > 1000);
        int afterWin = state.Rating;
        Assert.Equal(1, state.Regulars[opponent].Wins);
        Assert.Single(state.Regulars[opponent].Decks);
        Do(state, journal, world, new StartDaily(day.AddMinutes(30), CareerRules.CashReward));
        Assert.NotEqual(opponent, state.Pending!.OpponentId);
        Do(state, journal, world, new FinishMatch(day.AddMinutes(50), Won: false));
        Assert.True(state.Rating < afterWin);

        // Elo: beating a stronger player moves the rating more than beating a weaker one.
        Assert.True(CareerRules.Rated(1000, 1200, 1, 32) - 1000 > CareerRules.Rated(1000, 800, 1, 32) - 1000);
        // Before matchmaking applies the rating stays where it is.
        var early = MatchmakingCareer(world);
        var before = new DateTime(MatchmakingSince.AddDays(-2), new TimeOnly(10, 0), DateTimeKind.Utc);
        CareerRules.Apply(early, new StartDaily(before, CareerRules.CashReward), world);
        CareerRules.Apply(early, new FinishMatch(before.AddMinutes(20), Won: true), world);
        Assert.Equal(1000, early.Rating);
    }

    [Fact]
    public void BeforeMatchmakingTheDailyOpponentsAreTheOldDraw()
    {
        var world = MatchmakingWorld();
        // The same regulars by position in both worlds' lists: the old draw picks the same index.
        var state = MatchmakingCareer(world);
        var utc = new DateTime(MatchmakingSince.AddDays(-3), new TimeOnly(10, 0), DateTimeKind.Utc);
        var random = CareerRandom.For(42, "daily", DateOnly.FromDateTime(utc).DayNumber, 0);
        var all = CareerRules.Opponents(state, world);
        Assert.Equal(all[random.Next(all.Count)].Id, CareerRules.NextDailyOpponent(state, world, utc).Opponent.Id);
    }

    [Fact]
    public void AnEventsFieldFollowsItsWeightsAndABigTournamentDrawsOnlyStrongRegulars()
    {
        var world = MatchmakingWorld();
        var state = MatchmakingCareer(world);
        state.Reputation = 1000;
        var casual = world.Content.Events.First(e => e.Id == "sat") with
        {
            Field = new FieldSpec { Levels = new[] { 1, 1, 0, 0, 0 }, Powers = new[] { 1, 0, 0 }, Regulars = 0 },
        };
        var entry = new EventEntry("sat", MatchmakingSince.AddDays(5), 1234);
        var field = CareerRules.Field(state, world, casual, entry, 7, new[] { "Vic", "Val" }, names => names)!;
        Assert.Equal(7, field.Count);
        Assert.All(field, f => Assert.InRange(f.Level, 1, 2));
        Assert.All(field, f => Assert.Equal("", f.Regular));
        // Visitors of the two lowest levels at a casual event bring a deck of their own.
        Assert.All(field, f => Assert.NotEqual(0UL, f.Homebrew));
        Assert.Equal(new[] { "Vic", "Val", "Visitor 3" }, field.Take(3).Select(f => f.Name));
        // The same run seats the same players.
        Assert.Equal(field, CareerRules.Field(state, world, casual, entry, 7, new[] { "Vic", "Val" }, names => names));

        var big = casual with { Format = "standard", Field = new FieldSpec { Levels = new[] { 0, 0, 0, 1, 1 }, Powers = new[] { 0, 0, 1 }, Regulars = 1, MinRegularLevel = 4 } };
        var pros = CareerRules.Field(state, world, big, entry, 7, Array.Empty<string>(), names => names)!;
        Assert.All(pros.Where(f => f.Regular != ""), f => Assert.True(f.Level >= 4));
        Assert.All(pros, f => Assert.Equal(0UL, f.Homebrew));
        Assert.True(CareerRules.FieldStrength(world, big) > CareerRules.FieldStrength(world, casual));
        // Before matchmaking: no field (the old seating).
        Assert.Null(CareerRules.Field(state, world, casual, new EventEntry("sat", MatchmakingSince.AddDays(-1), 1234), 7, Array.Empty<string>(), names => names));
    }

    [Fact]
    public void AHomebrewDeckKeepsItsSizeAndSwapsAThirdOfItsSpells()
    {
        var world = MatchmakingWorld();
        var original = world.Deck("sixty");
        var brewed = CareerRules.Homebrew(world, "sixty", 99);
        Assert.Equal(original.Main.Sum(e => e.Count), brewed.Main.Sum(e => e.Count));
        Assert.Equal(original.Main.Where(e => e.Name == "Card 19").Sum(e => e.Count), brewed.Main.Where(e => e.Name == "Card 19").Sum(e => e.Count));
        Assert.Equal(CareerRules.Homebrew(world, "sixty", 99).Export(), brewed.Export());
    }
}
