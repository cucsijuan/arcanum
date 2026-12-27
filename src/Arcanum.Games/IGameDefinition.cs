// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Games.Cards;
using Arcanum.Games.Online;

namespace Arcanum.Games;

/// <summary>
/// A card game the platform can play: its rules, run through matches. Collection, boosters, career, online services
/// and the client stay the same for every game; what a game brings is what makes it that game.
/// </summary>
public interface IGameDefinition
{
    /// <summary>Stable id ("classic" for the game Arcanum started with); a content module names the game it is for by it.</summary>
    string Id { get; }

    /// <summary>What the deck screens need to know about the game's cards.</summary>
    ICardGuide Cards { get; }

    /// <summary>How the game is played over the network; null when it can't be.</summary>
    IOnlineGame? Online { get; }

    /// <summary>
    /// A new match with <paramref name="setup"/>, not started yet. The setup is this game's own kind
    /// (<see cref="MatchSetup"/> extended); another kind is refused with an <see cref="ArgumentException"/>.
    /// </summary>
    IMatch CreateMatch(MatchSetup setup);
}

/// <summary>Who plays a seat.</summary>
public enum SeatKind
{
    /// <summary>A person: their answers come from <see cref="MatchSeat.Input"/>.</summary>
    Person,

    /// <summary>The game's computer player, at <see cref="MatchSeat.ComputerLevel"/>.</summary>
    Computer,
}

/// <param name="Name">The name shown for this seat.</param>
/// <param name="Input">For a person: where their answers come from, of the kind the game asks for (the screen, a recording, a remote player).</param>
/// <param name="ComputerLevel">For the computer: how well it plays, on the game's own scale (online, also for a person's seat: the computer that takes over).</param>
public sealed record MatchSeat(string Name, SeatKind Kind, object? Input = null, int ComputerLevel = 0);

/// <summary>
/// What every match starts from; each game extends it with its own settings and each seat's cards. The seed decides
/// every random event, so the same setup and the same answers play the same match.
/// </summary>
public abstract record MatchSetup(ulong Seed, IReadOnlyList<MatchSeat> Seats)
{
    /// <summary>Awaited before each decision of the computer, so that a screen can show what happened first; null: no wait.</summary>
    public Func<Task>? ComputerPace { get; init; }
}

/// <summary>How a match ended: the seats that won (none: a draw).</summary>
public sealed record MatchResult(IReadOnlyList<int> Winners)
{
    public bool IsDraw => Winners.Count == 0;
}

/// <summary>One match of a game, from its setup to its result.</summary>
public interface IMatch
{
    /// <summary>The game being played.</summary>
    IGameDefinition Definition { get; }

    int PlayerCount { get; }

    /// <summary>Plays the match until it ends, asking each seat for its decisions.</summary>
    Task RunAsync(CancellationToken ct = default);

    /// <summary>The result once the match is over; null while it is being played.</summary>
    MatchResult? Result { get; }
}
