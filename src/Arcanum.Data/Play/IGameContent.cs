// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Decks;
using Arcanum.Data.Formats;
using Arcanum.Data.Localization;
using Arcanum.Data.Modules;
using Arcanum.Games;
using Arcanum.Games.Table;

namespace Arcanum.Data.Play;

/// <summary>A game the platform's screens can offer whole (its decks, the play screen, online rooms), not only play.</summary>
public interface IPlayableGame : IGameDefinition
{
    /// <summary>What the game is called where the player chooses one.</summary>
    string Name { get; }

    /// <summary>What it is, in a line.</summary>
    string Description { get; }

    /// <summary>People can take turns on one device (the board shows the table to each in turn).</summary>
    bool Hotseat { get; }
}

/// <summary>
/// A game that loads its own content. (The classic game's is loaded by the client, which downloads its cards and keeps
/// them made between starts.)
/// </summary>
public interface IContentGame : IPlayableGame
{
    /// <summary>Its cards come from a content module: without one installed the game isn't offered.</summary>
    bool NeedsModule { get; }

    /// <summary>The game's cards, formats and decks. Called on a worker thread; it may take a while.</summary>
    /// <param name="module">The content module installed for the game (its manifest names it); null when it has none.</param>
    /// <param name="progress">Told what is being done, for the screen.</param>
    IGameContent Load(ContentModule? module, Action<string>? progress = null);
}

/// <summary>A game played on the platform's own board: it only describes its table (docs/making-a-game.md).</summary>
public interface ITableGame : IContentGame
{
    /// <summary>The game's table, for matches with this content.</summary>
    ITable Table(IGameContent content);
}

/// <summary>A deck the game comes with, when it isn't a file of its content module.</summary>
/// <param name="Id">What tells it apart from the others, the same in every version.</param>
/// <param name="FormatId">The format it is made for.</param>
/// <param name="Text">Its cards, as a <see cref="DeckList"/> reads them.</param>
public sealed record ReadyDeck(string Id, string Name, string FormatId, string Text);

/// <summary>What a match is started from, as the play screen and the online rooms have it.</summary>
/// <param name="Seats">Who plays; a person's answers are given by whoever runs the match.</param>
/// <param name="Decks">Each seat's deck, in seat order: lists <see cref="IGameContent.Check"/> found nothing wrong with.</param>
public sealed record MatchOrder(FormatRules Format, ulong Seed, IReadOnlyList<MatchSeat> Seats, IReadOnlyList<DeckList> Decks)
{
    /// <summary>Awaited before the computer acts, so the screens can show what happened; null: no wait.</summary>
    public Func<Task>? ComputerPace { get; init; }
}

/// <summary>
/// A game's content on this device: its cards, the kinds of game (formats) and what the screens ask about decks. The
/// screens know no rules: whether a deck is legal, what a format's rules are and how a match starts come from here.
/// </summary>
public interface IGameContent
{
    ICardCatalog Cards { get; }

    IReadOnlyList<FormatRules> Formats { get; }

    /// <summary>The decks the game comes with besides those of its content module's decks folder.</summary>
    IReadOnlyList<ReadyDeck> ReadyDecks => Array.Empty<ReadyDeck>();

    /// <summary>What is wrong with a deck in a format. Errors make it illegal; warnings don't.</summary>
    IReadOnlyList<DeckIssue> Check(DeckList deck, FormatRules format);

    /// <summary>The sections a deck has beside its main one in a format.</summary>
    DeckSections Sections(FormatRules format) => new(Side: format.SideboardMax > 0 ? DeckSection.Sideboard : null);

    /// <summary>The card goes to the leaders' section of a deck (<see cref="DeckSections.Leaders"/>) when it is added, whichever section is shown.</summary>
    bool Leads(CardListing card, FormatRules format) => false;

    /// <summary>The hand a deck starts with, for the deck builder's sample hand.</summary>
    OpeningHand Opening(DeckList deck, FormatRules format);

    /// <summary>What a format sets for the match, as the screens list it ("Life", "20").</summary>
    IReadOnlyList<FormatFact> Facts(FormatRules format);

    /// <summary>What the deck lists show of a deck.</summary>
    /// <param name="fileName">A ready-made deck's id or file name; null for one of the player's.</param>
    DeckSummary Describe(DeckList deck, string? fileName);

    /// <summary>Draft and sealed; null for a game that isn't played so.</summary>
    ILimitedGame? Limited => null;

    /// <summary>The match these seats, decks and format make, for <see cref="IGameDefinition.CreateMatch"/> or <see cref="Games.Online.IOnlineGame.Host"/>.</summary>
    MatchSetup Setup(MatchOrder order);
}

/// <param name="Cards">How many are drawn.</param>
/// <param name="Mulligans">A hand can be changed for as many new cards, of which one for each time goes to the bottom of the deck.</param>
public sealed record OpeningHand(int Cards, bool Mulligans = false);

/// <summary>A deck's sections besides the main one; null: decks have none.</summary>
/// <param name="Leaders">Who leads the deck and what starts in play with them (<see cref="DeckList.Commander"/>).</param>
/// <param name="Side">The cards beside it (<see cref="DeckList.Sideboard"/>).</param>
public sealed record DeckSections(DeckSection? Leaders = null, DeckSection? Side = null);

/// <param name="Hint">What the empty section says beside the search ("Click cards on the left to add them").</param>
/// <param name="Empty">What it says in the deck's own view.</param>
/// <param name="Heading">Its heading in a deck list (one <see cref="DeckList.Parse"/> knows), in English.</param>
public sealed record DeckSection(string Title, string Hint, string Empty, string Heading)
{
    public static DeckSection Sideboard => new(Loc.C("deck section", "Side"), Loc.T("The sideboard is empty."), Loc.T("The sideboard is empty."), "Sideboard");
}

/// <param name="Short">The same in few words, for the line a small screen shows ("20 life"); null: left out there.</param>
public sealed record FormatFact(string Label, string Value, string? Short = null);

public static class GameContentChecks
{
    public static bool IsLegal(this IGameContent content, DeckList deck, FormatRules format) =>
        content.Check(deck, format).All(i => i.Severity != IssueSeverity.Error);

    /// <summary>Why the deck written in <paramref name="list"/> can't be played in a format, or null when it can.</summary>
    public static string? Problem(this IGameContent content, string list, FormatRules format)
    {
        DeckList deck;
        try { deck = DeckList.Parse(list); }
        catch (Exception e) when (e is FormatException or OverflowException) { return $"Unreadable deck list: {e.Message}"; }
        var unknown = deck.Commander.Concat(deck.Main).Select(e => e.Name).Where(n => content.Cards.Find(n) is null).Distinct().ToList();
        if (unknown.Count > 0) return $"Cards the host doesn't know: {string.Join(", ", unknown.Take(3))}";
        return content.Check(deck, format).FirstOrDefault(i => i.Severity == IssueSeverity.Error)?.Message;
    }
}
