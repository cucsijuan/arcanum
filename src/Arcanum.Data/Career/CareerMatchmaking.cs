// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Decks;
using Arcanum.Engine.Cards;

namespace Arcanum.Data.Career;

/// <summary>
/// Who the player meets and how strong they are. Each computer player plays at a level (1 a newcomer to 5 the
/// strongest, see the bots' <c>BotLevel</c>) with a deck of a power (1 a starter deck, 2 a set's deck, 3 a tournament
/// deck). The player has a hidden rating that follows their results; the daily matches pick a regular of a middling
/// level, a little stronger for a player rated high. Not all the regulars are at the store at once: some come and go
/// every few weeks. Nothing here applies before <see cref="Since"/>, so older careers replay as they were.
/// </summary>
public sealed record MatchmakingSpec
{
    /// <summary>The day this applies from (null: never; the regulars are all at the store and dailies pick at random).</summary>
    public DateOnly? Since { get; init; }

    /// <summary>The regulars at the store at once: the core ones (and rivals) always, others in turns (0: all of them).</summary>
    public int Lineup { get; init; }

    /// <summary>Weeks between changes of the regulars who come and go.</summary>
    public int LineupWeeks { get; init; } = 4;

    /// <summary>The rating of a player of each level (1 to 5).</summary>
    public IReadOnlyList<int> LevelRatings { get; init; } = new[] { 800, 950, 1100, 1250, 1400 };

    /// <summary>What a deck's power (1 to 3) adds to its player's rating.</summary>
    public IReadOnlyList<int> PowerRatings { get; init; } = new[] { -100, 0, 100 };

    /// <summary>Module deck name prefixes and their power (the longest prefix that fits); other decks are of power 2.</summary>
    public IReadOnlyDictionary<string, int> DeckPower { get; init; } = new Dictionary<string, int>();

    /// <summary>How much one match moves the rating (the Elo K factor).</summary>
    public int K { get; init; } = 32;

    /// <summary>The share of daily matches against a regular of <see cref="DailyLevel"/> (the rest: any level).</summary>
    public double DailyMiddle { get; init; } = 0.9;

    /// <summary>The level of most daily opponents.</summary>
    public int DailyLevel { get; init; } = 3;

    /// <summary>From this rating the daily opponents are a level stronger, and their decks any of theirs.</summary>
    public int HighRating { get; init; } = 1300;
}

/// <summary>
/// The computer players an event draws: weights of their levels (1 to 5) and of their decks' powers (1 to 3), the share
/// of seats the store's regulars take, and the lowest level of a regular who comes.
/// </summary>
public sealed record FieldSpec
{
    public IReadOnlyList<int> Levels { get; init; } = new[] { 0, 0, 1, 0, 0 };
    public IReadOnlyList<int> Powers { get; init; } = new[] { 0, 1, 0 };

    /// <summary>The share of the computer's seats the regulars at the store take (the rest are visitors).</summary>
    public double Regulars { get; init; } = 0.75;

    /// <summary>The lowest level of a regular who plays it (a big tournament draws only the strong ones).</summary>
    public int MinRegularLevel { get; init; } = 1;

    /// <summary>Visitors of the two lowest levels bring a deck of their own: the event's deck with some of its cards swapped.</summary>
    public bool Homebrew { get; init; } = true;
}

/// <summary>A computer player at an event: who, how well they play, and the deck they bring.</summary>
/// <param name="Regular">The regular's id; empty for a visitor.</param>
/// <param name="Deck">The module deck (null in a draft, where they draft).</param>
/// <param name="Homebrew">The deck's cards were swapped (see <see cref="CareerRules.Homebrew"/>): its seed, 0 for none.</param>
public sealed record FieldSeat(string Name, string Regular, int Level, string? Deck, ulong Homebrew = 0);

public static partial class CareerRules
{
    public const int MinLevel = 1, MaxLevel = 5;

    /// <summary>A module deck's power: 1 (a starter deck), 2 (a set's deck) or 3 (a tournament deck).</summary>
    public static int DeckPower(CareerWorld world, string deck)
    {
        int power = 2, length = -1;
        foreach (var (prefix, value) in world.Content.Matchmaking.DeckPower)
            if (deck.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && prefix.Length > length) (power, length) = (value, prefix.Length);
        return Math.Clamp(power, 1, 3);
    }

    /// <summary>How strong a player of a level with a deck is, on the rating scale.</summary>
    public static int Strength(CareerWorld world, int level, string? deck)
    {
        var mm = world.Content.Matchmaking;
        int rating = mm.LevelRatings[Math.Clamp(level, MinLevel, MaxLevel) - 1];
        return deck is null ? rating : rating + mm.PowerRatings[DeckPower(world, deck) - 1];
    }

    /// <summary>The average strength of an event's field (what its results move the rating against).</summary>
    public static int FieldStrength(CareerWorld world, EventSpec e)
    {
        var field = e.Field ?? new FieldSpec();
        var mm = world.Content.Matchmaking;
        double Average(IReadOnlyList<int> weights, IReadOnlyList<int> values)
        {
            double total = weights.Take(values.Count).Sum();
            return total <= 0 ? values[values.Count / 2] : weights.Take(values.Count).Select((w, i) => w * (double)values[i]).Sum() / total;
        }
        double level = Average(field.Levels, mm.LevelRatings);
        // A draft's decks are what the players draft: their power is their level's.
        return (int)Math.Round(e.Kind == Draft ? level : level + Average(field.Powers, mm.PowerRatings));
    }

    /// <summary>Whether matchmaking applies on a day.</summary>
    public static bool Matchmaking(CareerWorld world, DateOnly day) => world.Content.Matchmaking.Since is { } since && day >= since;

    /// <summary>
    /// The regulars at the store on a day: the core ones and rivals always, and in turns of a few weeks some of the
    /// others (drawn by the career's seed), up to the content's lineup. All of them before matchmaking applies.
    /// </summary>
    public static IReadOnlyList<OpponentSpec> AtTheStore(CareerState state, CareerWorld world, DateOnly day)
    {
        var all = world.Content.Opponents;
        var mm = world.Content.Matchmaking;
        if (!Matchmaking(world, day) || mm.Lineup <= 0 || mm.Lineup >= all.Count) return all;
        var core = all.Where(o => o.Core || o.Rival).ToList();
        var others = all.Where(o => !o.Core && !o.Rival).ToList();
        int turn = WeekOf(day) / Math.Max(1, mm.LineupWeeks);
        var random = CareerRandom.For(state.Seed, "lineup", turn);
        var visiting = others.OrderBy(_ => random.Next()).Take(Math.Max(0, mm.Lineup - core.Count)).ToHashSet();
        return all.Where(o => core.Contains(o) || visiting.Contains(o)).ToList();
    }

    /// <summary>The day the regulars who come and go next change (matchmaking only).</summary>
    public static DateOnly? NextLineupChange(CareerWorld world, DateOnly day)
    {
        var mm = world.Content.Matchmaking;
        if (!Matchmaking(world, day) || mm.Lineup <= 0) return null;
        int weeks = Math.Max(1, mm.LineupWeeks);
        int next = (WeekOf(day) / weeks + 1) * weeks;
        return DateOnly.FromDayNumber(next * 7);
    }

    /// <summary>The daily opponent with matchmaking: mostly a regular of the middle level, now and then anyone.</summary>
    private static (OpponentSpec Opponent, string Deck) MatchedDaily(CareerState state, CareerWorld world, DateOnly day, int played)
    {
        var mm = world.Content.Matchmaking;
        var random = CareerRandom.For(state.Seed, "matched daily", day.DayNumber, played);
        var pool = Opponents(state, world, day).ToList();
        // Not the same regular twice in a row on one day when there is a choice.
        if (played > 0 && pool.Count > 1) pool.RemoveAll(o => o.Id == state.LastDailyOpponent);
        bool high = state.Rating >= mm.HighRating;
        bool middle = random.NextDouble() < mm.DailyMiddle;
        int level = middle ? Math.Min(MaxLevel, mm.DailyLevel + (high ? 1 : 0)) : random.Next(MinLevel, MaxLevel + 1);
        int nearest = pool.Min(o => Math.Abs(o.Level - level));
        var candidates = pool.Where(o => Math.Abs(o.Level - level) == nearest).ToList();
        var opponent = candidates[random.Next(candidates.Count)];
        // A middle match is one the player can win: the regular's decks short of a tournament deck (any for a player rated high).
        var decks = opponent.Decks.Where(d => !middle || high || DeckPower(world, d) < 3).ToList();
        if (decks.Count == 0) decks = opponent.Decks.ToList();
        return (opponent, decks[random.Next(decks.Count)]);
    }

    /// <summary>The rating after a result against a player of <paramref name="strength"/> (score 1 a win, 0 a loss, ½ a draw).</summary>
    public static int Rated(int rating, int strength, double score, int k)
    {
        double expected = 1 / (1 + Math.Pow(10, (strength - rating) / 400.0));
        return (int)Math.Round(rating + k * (score - expected));
    }

    private static void RateMatch(CareerState state, CareerWorld world, OpponentSpec? opponent, string deck, bool won)
    {
        if (!Matchmaking(world, state.Day)) return;
        int strength = Strength(world, opponent?.Level ?? world.Content.Matchmaking.DailyLevel, deck);
        state.Rating = Rated(state.Rating, strength, won ? 1 : 0, world.Content.Matchmaking.K);
    }

    private static void RateEvent(CareerState state, CareerWorld world, EventSpec e, FinishEvent finish)
    {
        if (!Matchmaking(world, state.Day)) return;
        int strength = FieldStrength(world, e), k = world.Content.Matchmaking.K;
        for (int i = 0; i < finish.Wins; i++) state.Rating = Rated(state.Rating, strength, 1, k);
        for (int i = 0; i < finish.Losses; i++) state.Rating = Rated(state.Rating, strength, 0, k);
        for (int i = 0; i < finish.Draws; i++) state.Rating = Rated(state.Rating, strength, 0.5, k);
    }

    /// <summary>What the player has seen of a regular: their record against them and the decks they played.</summary>
    private static void Meet(CareerState state, string regular, string deck, bool won)
    {
        if (!state.Regulars.TryGetValue(regular, out var met)) state.Regulars[regular] = met = new RegularRecord();
        if (won) met.Wins++;
        else met.Losses++;
        if (!met.Decks.Contains(deck)) met.Decks.Add(deck);
    }

    /// <summary>
    /// The computer players of an event run (matchmaking only; null before): for each seat a level drawn from the event's
    /// field, a regular at the store of about that level when the draw gives a regular's seat (each comes once), else a
    /// visitor; the deck a regular's own of the drawn power or the nearest, a visitor's one of the event's decks of that
    /// power (the store's precons when it lists none), swapped about for the two lowest levels when the field says so.
    /// Pure: the same run always seats the same players.
    /// </summary>
    /// <param name="visitorNames">The visitors' names to use, in order.</param>
    /// <param name="legal">The decks of a list fit for the event (its format), in their order.</param>
    public static List<FieldSeat>? Field(CareerState state, CareerWorld world, EventSpec e, EventEntry entry, int seats,
        IReadOnlyList<string> visitorNames, Func<IReadOnlyList<string>, IReadOnlyList<string>> legal)
    {
        if (!Matchmaking(world, entry.Start)) return null;
        var field = e.Field ?? new FieldSpec();
        var random = CareerRandom.For(entry.Seed, "field");
        var regulars = AtTheStore(state, world, entry.Start).Where(o => o.Level >= field.MinRegularLevel).OrderBy(_ => random.Next()).ToList();
        var listed = legal(e.Decks.Count > 0 ? e.Decks : world.Content.Precons.Select(p => p.Deck).ToList());
        var result = new List<FieldSeat>();
        int visitor = 0;
        for (int i = 0; i < seats; i++)
        {
            int level = Draw(random, field.Levels) + 1, power = Draw(random, field.Powers) + 1;
            bool regularSeat = random.NextDouble() < field.Regulars;
            var regular = regularSeat && regulars.Count > 0
                ? regulars.Where(o => Math.Abs(o.Level - level) <= 1).OrderBy(o => Math.Abs(o.Level - level)).FirstOrDefault()
                : null;
            if (regular is not null)
            {
                regulars.Remove(regular);
                string? deck = null;
                if (e.Kind == Constructed)
                {
                    var theirs = legal(regular.Decks);
                    int nearest = theirs.Min(d => Math.Abs(DeckPower(world, d) - power));
                    var fit = theirs.Where(d => Math.Abs(DeckPower(world, d) - power) == nearest).ToList();
                    deck = fit[random.Next(fit.Count)];
                }
                result.Add(new FieldSeat(regular.Name, regular.Id, regular.Level, deck));
                continue;
            }
            string name = visitor < visitorNames.Count ? visitorNames[visitor] : $"Visitor {visitor + 1}";
            visitor++;
            string? brought = null;
            ulong homebrew = 0;
            if (e.Kind == Constructed && listed.Count > 0)
            {
                int nearest = listed.Min(d => Math.Abs(DeckPower(world, d) - power));
                var fit = listed.Where(d => Math.Abs(DeckPower(world, d) - power) == nearest).ToList();
                brought = fit[random.Next(fit.Count)];
                if (field.Homebrew && level <= 2 && string.IsNullOrEmpty(e.Format)) homebrew = (ulong)random.NextInt64() | 1;
            }
            result.Add(new FieldSeat(name, "", level, brought, homebrew));
        }
        return result;
    }

    private static int Draw(Random random, IReadOnlyList<int> weights)
    {
        int total = weights.Sum(w => Math.Max(0, w));
        if (total <= 0) return weights.Count / 2;
        int roll = random.Next(total);
        for (int i = 0; i < weights.Count; i++)
            if ((roll -= Math.Max(0, weights[i])) < 0) return i;
        return weights.Count - 1;
    }

    /// <summary>
    /// A visitor's own take on a deck: a newcomer's or a casual player's version, where a third of its spells give way to
    /// cards of its colors and about the same mana value from the sets the store sells, chosen with no eye for how good
    /// they are (any rarity, never more than four of a card).
    /// </summary>
    public static DeckList Homebrew(CareerWorld world, string deckName, ulong seed)
    {
        var deck = DeckList.Parse(world.Deck(deckName).Export());
        var colors = DeckColors(deck, world);
        var pool = world.Content.Sets.SelectMany(world.Playable)
            .Where(c => world.Cards.Find(c.Card.Name) is { } e && (e.Types & CardType.Land) == 0
                && e.ManaCost.ToString().Where(ch => "WUBRG".Contains(ch)).All(colors.Contains))
            .GroupBy(c => c.Card.Name).Select(g => g.First().Card).OrderBy(c => c.Name, StringComparer.Ordinal).ToList();
        var random = CareerRandom.For(seed, "homebrew");
        var spells = deck.Main.Where(e => world.Cards.Find(e.Name) is { } c && (c.Types & CardType.Land) == 0).ToList();
        int swaps = spells.Sum(e => e.Count) / 3;
        for (int n = 0; n < swaps; n++)
        {
            var current = deck.Main.Where(e => world.Cards.Find(e.Name) is { } c && (c.Types & CardType.Land) == 0)
                .OrderBy(e => e.Name, StringComparer.Ordinal).ToList();
            if (current.Count == 0) break;
            var gone = current[random.Next(current.Count)];
            int manaValue = world.Cards.Find(gone.Name)!.ManaValue;
            var options = pool.Where(c => c.Name != gone.Name && Math.Abs(world.Cards.Find(c.Name)!.ManaValue - manaValue) <= 1
                && deck.Main.Where(e => e.Name == c.Name).Sum(e => e.Count) < 4).ToList();
            if (options.Count == 0) continue;
            var chosen = options[random.Next(options.Count)];
            DeckList.Adjust(deck.Main, gone.Name, -1, gone.Set, gone.Number);
            DeckList.Adjust(deck.Main, chosen.Name, 1, chosen.Set.ToUpperInvariant(), chosen.Number);
        }
        return deck;
    }
}

/// <summary>The player's matches against a regular: wins, losses and the module decks the regular played.</summary>
public sealed class RegularRecord
{
    public int Wins { get; set; }
    public int Losses { get; set; }
    public List<string> Decks { get; set; } = new();
}
