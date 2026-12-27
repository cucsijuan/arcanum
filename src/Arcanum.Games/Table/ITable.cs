// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Games.Cards;
using Arcanum.Games.Online;

namespace Arcanum.Games.Table;

/// <summary>What a table is described from. The view and the question are of the game's own kinds.</summary>
/// <param name="Seat">Whose screen it is.</param>
/// <param name="Picks">The cards picked so far for the question, in order.</param>
public sealed record TableMoment(object View, object? Question, int Seat, IReadOnlyList<int> Picks);

/// <summary>
/// The table of a game: turns what its matches show, tell and ask into what the platform draws, and what the player does
/// into the game's answers. It keeps nothing between calls. What it says is in the player's language.
/// </summary>
public interface ITable
{
    TableView Describe(TableMoment moment);

    /// <summary>Something that happened, as the log and the board tell it; null: it needs no telling.</summary>
    /// <param name="view">The match after it.</param>
    TableNews? Tell(object happened, object view, int seat);

    /// <summary>Whether these numbers answer the question.</summary>
    bool Takes(object question, IReadOnlyList<int> answer);

    /// <summary>What a person's <see cref="MatchSeat.Input"/> is in this game, answering with <paramref name="answer"/>.</summary>
    object Input(Func<object, Task<IReadOnlyList<int>>> answer);

    /// <summary>What the computer would answer (test runs that play by themselves).</summary>
    IReadOnlyList<int> Computer(object view, object question);

    /// <summary>The answer of a question that needn't be asked: it has only one, or the player settled it before; null: ask it.</summary>
    /// <param name="settled">What the last <see cref="TableButton.Settles"/> said; null: nothing.</param>
    IReadOnlyList<int>? Settled(object view, object question, int? settled) => null;

    /// <summary>The question is only a part of the decision before it (paying for a card): taking back goes over it.</summary>
    bool IsPart(object question) => false;

    /// <summary>A card as the deck screens draw it.</summary>
    /// <param name="set">The printing asked for; null: the usual one.</param>
    TableCard Listed(CardListing card, string? set, string? number);

    /// <summary>The illustration's place in a card's picture: what stands for a deck in the lists.</summary>
    TableArt Art => new();

    /// <summary>The cards' pictures have all their words, so the large view doesn't write them again.</summary>
    bool PicturesSayAll => false;
}

/// <summary>A place in a card's picture, as parts of its width and height.</summary>
public sealed record TableArt
{
    public float Left { get; init; } = 0.08f;
    public float Top { get; init; } = 0.11f;
    public float Width { get; init; } = 0.84f;
    public float Height { get; init; } = 0.44f;
}

/// <summary>Something that happened. Each part is told where it belongs; a part left out isn't.</summary>
public sealed record TableNews
{
    /// <summary>A turn began: whose. The board says it by itself.</summary>
    public int? TurnOf { get; init; }

    /// <summary>The log's line. It writes each card's name with the function it is given, which makes a link of it.</summary>
    public Func<Func<TableCard, string>, string>? Line { get; init; }

    /// <summary>What is said over the board while the match waits.</summary>
    public string Said { get; init; } = "";

    /// <summary>The card shown with it.</summary>
    public TableCard? Card { get; init; }

    /// <summary>What the card said is aimed at.</summary>
    public IReadOnlyList<TableSpot> Aims { get; init; } = Array.Empty<TableSpot>();
    public TableArrowKind AimKind { get; init; } = TableArrowKind.Target;

    /// <summary>A number that went up or down, floating over <see cref="At"/>.</summary>
    public int Change { get; init; }
    public TableSpot At { get; init; }

    /// <summary>The match waits so long, for it to be seen on the table.</summary>
    public double Seconds { get; init; }
}

/// <summary>A match the platform's board can follow.</summary>
public interface IWatchedMatch : IMatch
{
    /// <summary>The match as a seat may see it.</summary>
    object Seen(int seat);

    /// <summary>Everything that happens from now on goes to <paramref name="told"/>.</summary>
    void Watch(Action<object> told);
}

/// <summary>A seat in a match run by a host, as the platform's board follows it.</summary>
public interface IWatchedRemote : IRemoteMatch
{
    /// <summary>What this seat sees; null until the first view arrives.</summary>
    object? Seen { get; }

    event Action? ViewChanged;

    /// <summary>Who is told what happens and answers the questions from now on; nulls: nobody.</summary>
    void Follow(Action<object>? told, Func<object, Task<IReadOnlyList<int>>>? answer);
}
