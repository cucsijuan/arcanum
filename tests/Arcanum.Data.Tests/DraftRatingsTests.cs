// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Limited;

namespace Arcanum.Data.Tests;

public class DraftRatingsTests
{
    private const string File = """
        {
          "credit": "Card ratings: sample data", "set": "tst", "format": "Draft", "games": 1000000, "mean": 0.55, "sd": 0.03,
          "cards": {
            "Glade Cub": {"gih": 0.616, "games": 20000, "ata": 2.4, "picks": 50000},
            "Ember Bolt": {"gih": 0.55, "games": 9000, "ata": 5.1, "picks": 30000},
            "Mire Crawler": {"gih": 0.49, "games": 4000},
            "Rare Wonder": {"gih": 0.70, "games": 120, "ata": 1.2, "picks": 400},
            "Field Guide": {"ata": 9.5, "picks": 1000},
            "Stone Gate": {"gih": 0.58, "games": 1500}
          }
        }
        """;

    [Fact]
    public void ReadsTheSetsStatistics()
    {
        var ratings = DraftRatings.Parse(File);
        Assert.Equal("Card ratings: sample data", ratings.Credit);
        Assert.Equal("tst", ratings.Set);
        Assert.Equal(0.55, ratings.Mean);
        Assert.Equal(new CardDraftStats(0.616, 20000, 2.4, 50000), ratings.Stats("glade cub"));
        Assert.Equal(new CardDraftStats(null, 0, 9.5, 1000), ratings.Stats("Field Guide"));
        Assert.Null(ratings.Stats("Unknown Card"));
        // A two-faced card is listed by its front face.
        Assert.Equal(ratings.Stats("Stone Gate"), ratings.Stats("Stone Gate // Open Gate"));
    }

    [Fact]
    public void GradesGoByHowFarAboveTheAverageACardIs()
    {
        var ratings = DraftRatings.Parse(File);
        Assert.Equal("A+", ratings.Grade("Glade Cub"));  // 2.2 spreads above
        Assert.Equal("C+", ratings.Grade("Ember Bolt")); // the average
        Assert.Equal("F", ratings.Grade("Mire Crawler")); // 2 spreads below
        Assert.Equal("B+", ratings.Grade("Stone Gate"));  // 1 spread above
        // Too few games, or no games at all: no grade.
        Assert.Null(ratings.Grade("Rare Wonder"));
        Assert.Null(ratings.Grade("Field Guide"));
    }

    [Fact]
    public void ScoresAreOnTheBotsScaleWithTrustFromTheGames()
    {
        var ratings = DraftRatings.Parse(File);
        var (score, confidence) = ratings.Score("Ember Bolt")!.Value;
        Assert.Equal(5, score, 6);
        Assert.Equal(9000 / 9500.0, confidence, 6);
        Assert.Equal(6.5, ratings.Score("Stone Gate")!.Value.Score, 6); // one spread above: 5 + 1.5
        Assert.Equal(10, ratings.Score("Rare Wonder")!.Value.Score); // capped
        Assert.True(ratings.Score("Rare Wonder")!.Value.Confidence < 0.2);
        Assert.Null(ratings.Score("Field Guide"));
    }

    [Fact]
    public void APickOrderGradesAndScoresByPlace()
    {
        var cards = string.Join(",", Enumerable.Range(1, 101).Select(i => $"\"Card {i}\": {{\"rank\": {i}}}"));
        var ratings = DraftRatings.Parse($"{{\"credit\": \"Pick order: sample\", \"set\": \"tst\", \"cards\": {{{cards}}}}}");
        Assert.Equal(101, ratings.Ranked);
        Assert.Equal(new CardDraftStats(null, 0, null, 0, 1), ratings.Stats("Card 1"));
        Assert.Equal("A+", ratings.Grade("Card 1"));
        Assert.Equal("C+", ratings.Grade("Card 51")); // the middle card
        Assert.Equal("F", ratings.Grade("Card 101"));
        // The middle card is an average one; the order is kept, the same distance up and down.
        Assert.Equal(5, ratings.Score("Card 51")!.Value.Score, 6);
        var scores = Enumerable.Range(1, 101).Select(i => ratings.Score($"Card {i}")!.Value.Score).ToList();
        Assert.True(scores.Zip(scores.Skip(1)).All(p => p.First > p.Second));
        Assert.Equal(10, scores[20] + scores[80], 6);
        // One card in six is a spread or more above the average, as with win rates.
        Assert.Equal(16, scores.Count(x => x >= 6.5));
        Assert.Equal(DraftRatings.RankConfidence, ratings.Score("Card 1")!.Value.Confidence);
        Assert.Null(ratings.Score("Unknown Card"));
    }

    [Fact]
    public void StatisticsHaveNoPickOrder()
    {
        var ratings = DraftRatings.Parse(File);
        Assert.Equal(0, ratings.Ranked);
        Assert.Null(ratings.Stats("Glade Cub")!.Rank);
    }
}
