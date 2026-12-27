// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Games.Online;

/// <summary>
/// How a game is played over the network. The host runs the match and is the only one with all of it; each player gets
/// what their seat may see and answers questions. Connections, seats, reconnecting, time limits and saving are the
/// platform's; what is in a view, an event, a question or an answer is the game's.
/// </summary>
public interface IOnlineGame
{
    /// <summary>Writes with the match's real card ids: the record of answers kept by the host. It never goes to a player.</summary>
    IGameCodec Codec { get; }

    /// <summary>
    /// A new match with <paramref name="setup"/> for the host, not started yet. Its people have no
    /// <see cref="MatchSeat.Input"/>: every seat, the computer's too, asks through <paramref name="table"/>.
    /// </summary>
    IHostedMatch Host(MatchSetup setup, IMatchTable table);

    /// <summary>The game's side of one connection on a player's device.</summary>
    IRemoteMatch Join();
}

/// <summary>A match the host runs, as the host uses it.</summary>
public interface IHostedMatch : IMatch
{
    /// <summary>
    /// A person's new connection to <paramref name="seat"/>: what it is sent is written with this codec from now on, and
    /// whatever ids an earlier connection was given are no longer valid (see <see cref="CardAliases"/>).
    /// </summary>
    IGameCodec Connect(int seat);

    /// <summary>The match as <paramref name="seat"/> may see it now.</summary>
    GameData ViewFor(int seat, IGameCodec codec);

    /// <summary>A message of the game's own from a player (<see cref="IRemoteMatch.Welcome"/>): their settings, not an answer.</summary>
    void Receive(int seat, GameData message, IGameCodec codec);

    /// <summary>The turn the round's time was called at, in an event's match; null before.</summary>
    int? TimeCalledAt => null;

    /// <summary>
    /// The round's time is up: the match ends as the game's tournament rules say (a few more turns). A game without such
    /// rules plays on until it is won.
    /// </summary>
    /// <param name="turn">The turn it was called at, in a match being resumed; null: now.</param>
    void CallTime(int? turn = null) { }
}

/// <summary>What the host does for the match it runs. Everything happens on the host's thread.</summary>
public interface IMatchTable
{
    /// <summary>Asks for a decision of <paramref name="seat"/> and records the answer (a match being resumed takes it from its record).</summary>
    Task<T> AskAsync<T>(int seat, SeatQuestion<T> question);

    /// <summary>Something happened: each connected player is told what <paramref name="forSeat"/> writes for their seat.</summary>
    void Happened(Func<int, IGameCodec, GameData> forSeat);
}

/// <summary>A decision asked to a seat.</summary>
/// <param name="Question">The question, written for the person's connection (again when they reconnect).</param>
/// <param name="Check">
/// Why an answer that arrived can't be accepted, or null. Answers come from other devices: check everything the rules need.
/// </param>
/// <param name="Computer">The computer's decision, when it plays the seat or the person's time runs out.</param>
public sealed record SeatQuestion<T>(Func<IGameCodec, GameData> Question, Func<T, string?> Check, Func<Task<T>> Computer)
{
    /// <summary>What the person already said they want here (passing by their own settings), so they aren't asked over the network.</summary>
    public Func<(bool Settled, T Answer)>? AlreadySettled { get; init; }
}

/// <summary>
/// The game's side of a player's connection: keeps what arrives for its board and answers the questions. After a lost
/// connection a new one starts empty, and the host sends the view and the open question again.
/// </summary>
public interface IRemoteMatch
{
    /// <summary>The host accepted this player at <paramref name="seat"/>; <paramref name="send"/> sends the host a message of the game's own.</summary>
    void Welcome(int seat, Action<GameData> send);

    void View(GameData view);

    void Happened(GameData happened);

    /// <summary>Answers a question; it may take as long as the player does, and is ignored if a newer question replaced it.</summary>
    Task<GameData> AnswerAsync(GameData question);
}
