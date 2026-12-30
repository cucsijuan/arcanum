// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Bots;
using Arcanum.Data.CardData;
using Arcanum.Data.Decks;
using Arcanum.Data.Formats;
using Arcanum.Data.Localization;
using Arcanum.Data.Play;
using Arcanum.Engine;
using Arcanum.Games.Cards;

namespace Arcanum.Games.Classic;

/// <summary>The classic game's content: a content module's cards and formats, decks checked by the classic rules.</summary>
/// <param name="search">How the computer thinks ahead in the matches made here; null: it doesn't.</param>
public sealed class ClassicContent(CardDatabase cards, IReadOnlyList<FormatRules> formats, Func<ClassicSearch?>? search = null) : IGameContent
{
    public ICardCatalog Cards => cards;
    public IReadOnlyList<FormatRules> Formats => formats;

    public ILimitedGame Limited { get; } = new ClassicLimited(cards, formats);
    ILimitedGame? IGameContent.Limited => Limited;

    public IReadOnlyList<DeckIssue> Check(DeckList deck, FormatRules format) => DeckValidator.Validate(deck, format, cards);

    public DeckSummary Describe(DeckList deck, string? fileName) => DeckSummaries.Describe(deck, fileName, cards, formats.Where(f => !f.Limited));

    public DeckSections Sections(FormatRules format) => new(format.Commander ? new DeckSection(Loc.T("Commander"),
        format.PlaneswalkerCommanders ? Loc.T("Click a legendary creature or planeswalker on the left to make it your commander.") : Loc.T("Click a legendary creature on the left to make it your commander."),
        format.PlaneswalkerCommanders ? Loc.T("No commander yet: choose a legendary creature or planeswalker in Search cards.") : Loc.T("No commander yet: choose a legendary creature in Search cards."), "Commander") : null, DeckSection.Sideboard);

    public OpeningHand Opening(DeckList deck, FormatRules format) => new(7, Mulligans: true);

    public IReadOnlyList<FormatFact> Facts(FormatRules format) => FactsOf(format);

    /// <summary>The facts of a format, known without the cards too.</summary>
    public static IReadOnlyList<FormatFact> FactsOf(FormatRules format)
    {
        var facts = new List<FormatFact>
        {
            format.MultiplayerLife is { } more && more != format.StartingLife
                ? new(Loc.T("Life"), Loc.T($"{format.StartingLife}, or {more} with 3 or more players"), Loc.T($"{format.StartingLife} life ({more} with 3 or more players)"))
                : new(Loc.T("Life"), format.StartingLife.ToString(), Loc.T($"{format.StartingLife} life")), GameContent.DeckFact(format),
            new(Loc.T("Commander"), format.Commander ? Loc.T("Yes, with commander tax") : Loc.T("No")),
        };
        if (format is { Commander: true, CommanderDamage: > 0 and var damage })
            facts.Add(new(Loc.T("Commander damage"), damage.ToString(), Loc.T($"{damage} commander damage")));
        if (format.FreeMulligan == true) facts.Add(new(Loc.T("First mulligan"), Loc.T("Free")));
        if (GameContent.PlayersFact(format) is { } players) facts.Add(players);
        return facts;
    }

    /// <summary>A game's settings with those of its format: life, commander rules and free mulligan.</summary>
    public static GameConfig Rules(GameConfig config, FormatRules format, int players) => config with
    {
        StartingLife = format.LifeFor(players),
        Commander = format.Commander ? new CommanderRules { CommanderDamageToLose = format.CommanderDamage } : null,
        FreeFirstMulligan = format.FreeMulligan,
        MinimumDeckSize = format.MinDeckSize,
    };

    public MatchSetup Setup(MatchOrder order)
    {
        var format = order.Format;
        var config = new GameConfig
        {
            Seed = order.Seed, CardNames = cards.Names, NonbasicLandNames = cards.NonbasicLandNames, CreatureCardNames = cards.CreatureCardNames, ArtifactCardNames = cards.ArtifactCardNames, Dungeons = cards.Dungeons,
        };
        config = Rules(config, format, order.Seats.Count);
        if (format.Mode is { } mode) config = mode.ApplyTo(config);
        var decks = order.Decks.Select(deck =>
        {
            var (main, _) = deck.Resolve(cards);
            if (format.Commander) return new ClassicDeck(main, deck.ResolveCommanders(cards));
            main.AddRange(deck.ResolveCommanders(cards));
            return new ClassicDeck(main, null, deck.ResolveSideboard(cards));
        }).ToList();
        return new ClassicSetup(config, order.Seats.Select(s => s.ComputerLevel == 0 ? s with { ComputerLevel = BotLevel.Expert } : s).ToList(), decks)
        {
            ComputerPace = order.ComputerPace, Search = search?.Invoke(),
        };
    }
}
