// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Data.Tests;

public class ModuleCareerTests
{
    /// <summary>
    /// Optional check of a module's career: with ARCANUM_MODULE_PATH set, its career.json reads, and every deck its
    /// starter, regulars, events and precons name is one of the module's decks; regulars have distinct ids and levels 1 to
    /// 5, and each event's field has five level weights and three power weights.
    /// </summary>
    [Fact]
    public void TheModulesCareerReadsAndNamesItsOwnDecksWhenProvided()
    {
        var dir = Environment.GetEnvironmentVariable("ARCANUM_MODULE_PATH");
        if (string.IsNullOrEmpty(dir)) return;
        var module = Arcanum.Data.Modules.ContentModule.Load(dir);
        var errors = new List<string>();
        var content = module.LoadCareer(errors);
        Assert.Empty(errors);
        if (content is null) return;
        var decks = module.DeckNames().ToHashSet();
        var named = content.Starter.Decks
            .Concat(content.Opponents.SelectMany(o => o.Decks))
            .Concat(content.Events.SelectMany(e => e.Decks))
            .Concat(content.Precons.SelectMany(p => p.AllDecks))
            .Concat(content.GiftDecks);
        Assert.Empty(named.Where(d => !decks.Contains(d)).Distinct());
        Assert.All(content.Opponents, o => Assert.InRange(o.Level, 1, 5));
        // A prize that gives a gift deck needs decks to give.
        if (content.Events.SelectMany(e => e.Prizes.Concat(e.Online?.Prizes ?? Array.Empty<Arcanum.Data.Career.PrizeSpec>())).Any(p => p.GiftDeck)) Assert.NotEmpty(content.GiftDecks);
        Assert.Equal(content.Opponents.Count, content.Opponents.Select(o => o.Id).Distinct().Count());
        foreach (var e in content.Events.Where(e => e.Field is not null))
        {
            Assert.Equal(5, e.Field!.Levels.Count);
            Assert.Equal(3, e.Field.Powers.Count);
        }
        // A starter deck's pitch shows cards of that deck; the owner's tour shows places and pages there are.
        foreach (var (deck, pitch) in content.Starter.Pitches)
        {
            Assert.Contains(deck, content.Starter.Decks);
            var cards = module.SharedDeck(deck).Main.Select(e => e.Name).ToHashSet();
            Assert.Empty(pitch.Also.Prepend(pitch.KeyCard).Where(c => !cards.Contains(c)));
            Assert.InRange(pitch.Difficulty, 1, 3);
        }
        string[] targets = { "", "mail", "tab:mail", "tab:store", "tab:mart", "web:forum", "web:regulars", "web:challenges", "web:standings", "web:cards",
            "room:computer", "room:decks", "room:collection", "room:door", "store:boosters", "store:precons", "store:counter", "store:offers", "store:mats" };
        Assert.Empty(content.Tour.Select(t => t.Target).Where(t => !targets.Contains(t)));
    }

    /// <summary>
    /// Optional check: with ARCANUM_MODULE_PATH set, every deck the career store sells (all real products) has an official
    /// header line, so the store shows the product's name instead of the deck file's name.
    /// </summary>
    [Fact]
    public void EveryStoreDeckHasItsProductNameWhenProvided()
    {
        var dir = Environment.GetEnvironmentVariable("ARCANUM_MODULE_PATH");
        if (string.IsNullOrEmpty(dir)) return;
        var module = Arcanum.Data.Modules.ContentModule.Load(dir);
        var content = module.LoadCareer();
        if (content is null) return;
        var untitled = content.Precons.SelectMany(p => p.AllDecks).Distinct()
            .Where(d => Arcanum.Data.Career.CareerWorld.ParseOfficialTitle(module.ReadDeck(d)) is null).ToList();
        Assert.Empty(untitled);
    }

    [Theory]
    [InlineData("# Moon Garden — the set's preconstructed Commander deck (official decklist).", "Moon Garden (Commander deck)")]
    [InlineData("# Sky Riders: Core Starter Deck, a skies deck (official list, the March version)", "Sky Riders (Core Starter Deck)")]
    [InlineData("# Red-White — one of the set's two Starter Kit decks, built to play against each other (official decklist).", "Red-White (Starter Kit deck)")]
    [InlineData("# Lifegain — one of the set's two 60-card theme decks (official decklist).", "Lifegain (theme deck)")]
    [InlineData("# Jump In! Collector's Edition — the set's preconstructed Commander deck (official decklist).", "Jump In! Collector's Edition (Commander deck)")]
    [InlineData("# Low Tide — one of the set's five Intro Packs: a 60-card deck and two boosters (official decklist).", "Low Tide (Intro Pack)")]
    [InlineData("# Heavy — one of the two decks of the set's Clash Pack, built to play against each other (official decklist).", "Heavy (Clash Pack deck)")]
    [InlineData("# Lantern Guild — one of the five 22-card decks of the set's Booster Battle Packs (official decklist).", "Lantern Guild (Booster Battle Pack deck)")]
    [InlineData("# Otter — one of the four 60-card themed decks of the set's cooperative box (official decklist).", "Otter (theme deck)")]
    [InlineData("# White and Blue — two of the set's five free 30-card sample decks, shuffled together (official decklists).", "White and Blue (Sample Deck)")]
    [InlineData("# Black-red archetype deck built from game data.", null)]
    [InlineData("Deck", null)]
    public void AnOfficialHeaderGivesTheProductName(string header, string? expected) =>
        Assert.Equal(expected, Arcanum.Data.Career.CareerWorld.ParseOfficialTitle(header + "\nDeck\n1 Card (ABC) 1\n"));
}
