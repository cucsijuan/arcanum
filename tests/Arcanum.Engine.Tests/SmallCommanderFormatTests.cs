// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.CardData;
using Arcanum.Data.Decks;
using Arcanum.Data.Formats;
using Arcanum.Engine;
using Arcanum.Games.Classic;
using Xunit;

namespace Arcanum.Engine.Tests;

/// <summary>
/// The rules a commander format can change (rule 903.12): 60-card decks, planeswalkers as commanders, basic lands for a commander without colors,
/// life by the number of players, a free first mulligan and no commander damage.
/// </summary>
public class SmallCommanderFormatTests
{
    private static CardRecord Card(string name, string type, string[] identity) => new()
    {
        OracleId = "o-" + name, Name = name, Layout = "normal", TypeLine = type, Colors = identity, ColorIdentity = identity,
        Power = type.Contains("Creature") ? "2" : null, Toughness = type.Contains("Creature") ? "2" : null, Loyalty = type.Contains("Planeswalker") ? "4" : null,
    };

    private static readonly CardDatabase Db = new(new[]
    {
        Card("Forest", "Basic Land — Forest", new[] { "G" }), Card("Island", "Basic Land — Island", new[] { "U" }), Card("Wastes", "Basic Land", Array.Empty<string>()),
        Card("Grove Regent", "Legendary Creature — Elf", new[] { "G" }), Card("Wandering Sage", "Legendary Planeswalker — Sage", new[] { "G" }),
        Card("Blank Idol", "Legendary Artifact Creature — Golem", Array.Empty<string>()), Card("Lost Sage", "Planeswalker — Sage", new[] { "G" }),
    });

    private static readonly FormatRules Small = FormatRules.Parse("""
        { "id": "small", "name": "Small", "minDeckSize": 60, "maxDeckSize": 60, "maxCopies": 1, "sideboardMax": 0, "commander": true, "planeswalkerCommanders": true,
          "colorlessCommanderBasics": true, "commanderDamage": 0, "freeMulligan": true, "startingLife": 25, "multiplayerLife": 30 }
        """);

    private static readonly FormatRules Grand = FormatRules.Parse("""
        { "id": "grand", "name": "Grand", "minDeckSize": 100, "maxDeckSize": 100, "maxCopies": 1, "sideboardMax": 0, "commander": true, "startingLife": 40 }
        """);

    private static List<string> Errors(string deck, FormatRules format) =>
        DeckValidator.Validate(DeckList.Parse(deck), format, Db).Where(i => i.Severity == IssueSeverity.Error).Select(i => i.Message).ToList();

    [Theory]
    [InlineData("Grove Regent", true)]
    [InlineData("Wandering Sage", true)]
    [InlineData("Lost Sage", false)] // not legendary
    public void ALegendaryPlaneswalkerCanLeadADeck(string commander, bool legal) =>
        Assert.Equal(legal, Errors($"Commander\n1 {commander}\nDeck\n59 Forest\n", Small).Count == 0);

    [Fact]
    public void WhereTheFormatDoesntSaySoAPlaneswalkerCantLeadADeck() =>
        Assert.Contains(Errors("Commander\n1 Wandering Sage\nDeck\n99 Forest\n", Grand), e => e.Contains("can't be a commander"));

    [Theory]
    [InlineData("59 Forest", true)]
    [InlineData("40 Forest\n19 Wastes", true)]
    [InlineData("30 Forest\n29 Island", false)] // only one basic land type
    public void ACommanderWithoutColorsMayUseBasicLandsOfOneType(string lands, bool legal) =>
        Assert.Equal(legal, Errors($"Commander\n1 Blank Idol\nDeck\n{lands}\n", Small).Count == 0);

    [Fact]
    public void WhereTheFormatDoesntSaySoItMayNot() =>
        Assert.Contains(Errors("Commander\n1 Blank Idol\nDeck\n99 Forest\n", Grand), e => e.Contains("color identity"));

    [Theory]
    [InlineData(2, 25)]
    [InlineData(3, 30)]
    [InlineData(4, 30)]
    public void TheGameFollowsTheFormat(int players, int life)
    {
        var config = ClassicContent.Rules(new GameConfig(), Small, players);
        Assert.Equal((life, 0, true), (config.StartingLife, config.Commander!.CommanderDamageToLose, config.FreeFirstMulligan));
        var grand = ClassicContent.Rules(new GameConfig(), Grand, players);
        Assert.Equal((40, 21, (bool?)null), (grand.StartingLife, grand.Commander!.CommanderDamageToLose, grand.FreeFirstMulligan));
    }

    [Theory]
    [InlineData(59, "Small")]
    [InlineData(99, "Commander")]
    public void AReadyMadeDeckIsOfTheFormatItsSizeIsFor(int lands, string kind) =>
        Assert.Equal(kind, DeckSummaries.Describe(DeckList.Parse($"Commander\n1 Grove Regent\nDeck\n{lands} Forest\n"), "abc-grove", Db, new[] { Grand, Small }).Kind);
}
