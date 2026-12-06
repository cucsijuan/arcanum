// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Data.Decks;

/// <summary>
/// One line of a deck as the statistics see it: how many copies, the mana value, whether it is a land, its colors, the
/// colored mana symbols in its cost (a hybrid symbol counts for each of its colors), the colors of mana it can make (for
/// lands) and its type group ("Creatures", "Lands", ...).
/// </summary>
public sealed record StatCard(
    int Count,
    int ManaValue,
    bool IsLand,
    IReadOnlyList<string> Colors,
    IReadOnlyDictionary<string, int> Pips,
    IReadOnlyCollection<string> Produces,
    string Group);

/// <summary>
/// The numbers the deck builder shows under a deck: the mana curve by color, the colored symbols the spells ask for
/// against the lands that make each color, the card types, and the odds of drawing lands (hypergeometric: drawing
/// without putting cards back).
/// </summary>
public static class DeckStatistics
{
    /// <summary>The five colors in their usual order.</summary>
    public static readonly string[] ColorOrder = { "W", "U", "B", "R", "G" };

    /// <summary>The curve's last bucket holds every mana value from this one up.</summary>
    public const int CurveTop = 7;

    /// <summary>
    /// The spells (not lands) by mana value, 0 to <see cref="CurveTop"/>+, each bucket split by color: a one-color card
    /// under its color, a card of two or more colors under "M", a colorless one under "C".
    /// </summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, int>> Curve(IEnumerable<StatCard> cards)
    {
        var buckets = Enumerable.Range(0, CurveTop + 1).Select(_ => new Dictionary<string, int>()).ToList();
        foreach (var card in cards.Where(c => !c.IsLand))
        {
            string key = card.Colors.Count switch { 0 => "C", 1 => card.Colors[0], _ => "M" };
            var bucket = buckets[Math.Clamp(card.ManaValue, 0, CurveTop)];
            bucket[key] = bucket.GetValueOrDefault(key) + card.Count;
        }
        return buckets;
    }

    /// <summary>The spells' average mana value (0 with no spells).</summary>
    public static double AverageManaValue(IEnumerable<StatCard> cards)
    {
        var spells = cards.Where(c => !c.IsLand).ToList();
        int count = spells.Sum(c => c.Count);
        return count == 0 ? 0 : spells.Sum(c => (double)c.ManaValue * c.Count) / count;
    }

    /// <summary>How many symbols of each color the spells' costs have, copies counted.</summary>
    public static IReadOnlyDictionary<string, int> ColorDemand(IEnumerable<StatCard> cards)
    {
        var demand = new Dictionary<string, int>();
        foreach (var card in cards.Where(c => !c.IsLand))
        foreach (var (color, n) in card.Pips)
            demand[color] = demand.GetValueOrDefault(color) + n * card.Count;
        return demand;
    }

    /// <summary>How many lands can make each color, copies counted.</summary>
    public static IReadOnlyDictionary<string, int> ColorSources(IEnumerable<StatCard> cards)
    {
        var sources = new Dictionary<string, int>();
        foreach (var card in cards.Where(c => c.IsLand))
        foreach (var color in card.Produces.Where(ColorOrder.Contains).Distinct())
            sources[color] = sources.GetValueOrDefault(color) + card.Count;
        return sources;
    }

    /// <summary>The number of cards in each type group.</summary>
    public static IReadOnlyDictionary<string, int> Types(IEnumerable<StatCard> cards) =>
        cards.GroupBy(c => c.Group).ToDictionary(g => g.Key, g => g.Sum(c => c.Count));

    /// <summary>The chance of exactly <paramref name="wanted"/> of the <paramref name="hits"/> cards among <paramref name="drawn"/> drawn from <paramref name="deckSize"/>.</summary>
    public static double Exactly(int deckSize, int hits, int drawn, int wanted)
    {
        if (deckSize <= 0 || drawn < 0 || wanted < 0 || wanted > hits || wanted > drawn || drawn - wanted > deckSize - hits || drawn > deckSize) return 0;
        return Math.Exp(LogChoose(hits, wanted) + LogChoose(deckSize - hits, drawn - wanted) - LogChoose(deckSize, drawn));
    }

    /// <summary>The chance of at least <paramref name="wanted"/> of the <paramref name="hits"/> cards among <paramref name="drawn"/>.</summary>
    public static double AtLeast(int deckSize, int hits, int drawn, int wanted)
    {
        double sum = 0;
        for (int k = Math.Max(0, wanted); k <= Math.Min(hits, drawn); k++) sum += Exactly(deckSize, hits, drawn, k);
        return Math.Min(1, sum);
    }

    /// <summary>
    /// The chance of having played a land every turn up to <paramref name="turn"/>: at least that many lands among the
    /// opening hand and the cards drawn by then (none on the first turn when playing first).
    /// </summary>
    public static double LandDrops(int deckSize, int lands, int turn, bool onThePlay, int handSize = 7)
    {
        int seen = Math.Min(deckSize, handSize + turn - (onThePlay ? 1 : 0));
        return AtLeast(deckSize, lands, seen, turn);
    }

    private static double LogChoose(int n, int k)
    {
        if (k < 0 || k > n) return double.NegativeInfinity;
        double sum = 0;
        for (int i = 1; i <= k; i++) sum += Math.Log(n - k + i) - Math.Log(i);
        return sum;
    }
}
