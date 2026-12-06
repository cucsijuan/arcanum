// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Decks;
using Xunit;

namespace Arcanum.Data.Tests;

public class DeckStatisticsTests
{
    private static StatCard Spell(int count, int mv, string colors, string pips, string group = "Creatures") => new(
        count, mv, false, colors.Select(c => c.ToString()).ToList(),
        pips.GroupBy(c => c.ToString()).ToDictionary(g => g.Key, g => g.Count()), Array.Empty<string>(), group);

    private static StatCard Land(int count, string produces) => new(
        count, 0, true, Array.Empty<string>(), new Dictionary<string, int>(), produces.Select(c => c.ToString()).ToList(), "Lands");

    private static readonly StatCard[] Sample =
    {
        Spell(4, 1, "R", "R"), Spell(4, 2, "RG", "RG"), Spell(2, 3, "", ""), Spell(1, 9, "G", "GG", "Sorceries"),
        Land(10, "R"), Land(10, "G"), Land(4, "RG"),
    };

    [Fact]
    public void TheCurveSplitsEachManaValueByColor()
    {
        var curve = DeckStatistics.Curve(Sample);
        Assert.Equal(8, curve.Count);
        Assert.Equal(4, curve[1]["R"]);
        Assert.Equal(4, curve[2]["M"]);
        Assert.Equal(2, curve[3]["C"]);
        Assert.Equal(1, curve[7]["G"]); // 9 goes in the last bucket
        Assert.Empty(curve[0]); // lands are left out
    }

    [Fact]
    public void ColoredSymbolsAreCountedAgainstTheLandsThatMakeThem()
    {
        var demand = DeckStatistics.ColorDemand(Sample);
        Assert.Equal(8, demand["R"]);
        Assert.Equal(6, demand["G"]);
        var sources = DeckStatistics.ColorSources(Sample);
        Assert.Equal(14, sources["R"]);
        Assert.Equal(14, sources["G"]);
    }

    [Fact]
    public void TypesAndTheAverageManaValueCountCopies()
    {
        Assert.Equal(10, DeckStatistics.Types(Sample)["Creatures"]);
        Assert.Equal(24, DeckStatistics.Types(Sample)["Lands"]);
        Assert.Equal((4 * 1 + 4 * 2 + 2 * 3 + 9) / 11.0, DeckStatistics.AverageManaValue(Sample), 6);
    }

    [Fact]
    public void LandOddsFollowTheHypergeometricDistribution()
    {
        // 24 lands in 60 cards, 7 drawn.
        Assert.Equal(0.3090, DeckStatistics.Exactly(60, 24, 7, 3), 3);
        Assert.Equal(0.0220, DeckStatistics.Exactly(60, 24, 7, 0), 3);
        double sum = Enumerable.Range(0, 8).Sum(k => DeckStatistics.Exactly(60, 24, 7, k));
        Assert.Equal(1.0, sum, 9);
        Assert.Equal(0, DeckStatistics.Exactly(60, 24, 7, 8));
    }

    [Fact]
    public void LandDropsCountTheCardsSeenByThatTurn()
    {
        // On the play, three lands by turn three means three among nine cards; on the draw, among ten.
        Assert.Equal(DeckStatistics.AtLeast(60, 24, 9, 3), DeckStatistics.LandDrops(60, 24, 3, onThePlay: true), 9);
        Assert.Equal(DeckStatistics.AtLeast(60, 24, 10, 3), DeckStatistics.LandDrops(60, 24, 3, onThePlay: false), 9);
        Assert.True(DeckStatistics.LandDrops(60, 24, 3, false) > DeckStatistics.LandDrops(60, 24, 3, true));
        Assert.Equal(0.789, DeckStatistics.LandDrops(60, 24, 3, true), 3);
    }
}
