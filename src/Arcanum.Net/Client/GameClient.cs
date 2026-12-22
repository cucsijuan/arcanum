// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Games.Online;
using Arcanum.Net.Protocol;
using Arcanum.Net.Transport;

namespace Arcanum.Net.Client;

/// <param name="Game">The game this player plays (<see cref="Games.IGameDefinition.Id"/>).</param>
/// <param name="Token">The seat's secret, given by the host (the same one is used to reconnect).</param>
/// <param name="Playmat">The built-in playmat this player shows the others (see <see cref="Hello.Playmat"/>).</param>
public sealed record ClientIdentity(string Game, string Name, string Token, string Version, string Content, string? Playmat = null)
{
    internal Hello Greeting => new(WireFormat.ProtocolVersion, Version, Content, Name, Token, Game, Playmat);
}

/// <summary>
/// A player's end of a hosted game: the connection, who plays each seat and the time to answer. What the host sends of the
/// game goes to the game's side (<see cref="Match"/>), whose answers are sent back. Messages are handled on the thread that
/// calls <see cref="Poll"/>.
/// </summary>
public sealed class GameClient
{
    private readonly Peer _peer;
    private readonly Func<DateTime> _clock;
    private readonly Dictionary<int, SeatStatus> _seats = new();
    private int _currentAsk;
    private bool _wasOpen = true;

    /// <param name="match">The game's side of this connection (<see cref="IOnlineGame.Join"/>), new for each one.</param>
    /// <param name="received">Messages already read from the connection (by the lobby).</param>
    public GameClient(IConnection connection, ClientIdentity identity, IRemoteMatch match, Func<DateTime>? clock = null, IEnumerable<NetMessage>? received = null)
    {
        _clock = clock ?? (() => DateTime.UtcNow);
        Match = match;
        _peer = new Peer(connection, _clock);
        if (received is not null) _peer.Hold(received);
        _peer.Send(identity.Greeting);
    }

    /// <summary>The game's side of this connection.</summary>
    public IRemoteMatch Match { get; }

    public int Seat { get; private set; }
    public bool IsWelcomed { get; private set; }
    public IReadOnlyList<string> Players { get; private set; } = Array.Empty<string>();

    /// <summary>The playmat each seat chose, as far as the host knows (see <see cref="SeatLooks"/>).</summary>
    public IReadOnlyList<string?> Playmats { get; private set; } = Array.Empty<string?>();
    public string? RejectedReason { get; private set; }
    public bool IsConnected => _peer.IsOpen;
    public IReadOnlyDictionary<int, SeatStatus> Seats => _seats;

    public event Action? Welcomed;
    public event Action<string>? Rejected;
    public event Action<SeatStatus>? SeatChanged;
    /// <summary>The host refused the last answer and asks again (the reason is shown to the player).</summary>
    public event Action<string>? AnswerRefused;

    /// <summary>The player ran out of time on the current question: the computer answered it.</summary>
    public event Action? QuestionExpired;

    /// <summary>When the current question's time runs out (local clock), or null without a limit.</summary>
    public DateTime? QuestionDeadline { get; private set; }
    public event Action? Disconnected;
    public event Action<Exception>? Failed;

    public void Poll()
    {
        foreach (var message in _peer.Receive())
        {
            switch (message)
            {
                case Welcome w:
                    Seat = w.Seat;
                    Players = w.Players;
                    IsWelcomed = true;
                    Match.Welcome(w.Seat, data => _peer.Send(new OwnMessage(data)));
                    Welcomed?.Invoke();
                    break;
                case SeatLooks looks:
                    Playmats = looks.Playmats;
                    break;
                case Protocol.Rejected r:
                    RejectedReason = r.Reason;
                    Rejected?.Invoke(r.Reason);
                    break;
                case ViewUpdate v:
                    Handle(() => Match.View(v.View));
                    break;
                case Happened h:
                    Handle(() => Match.Happened(h.Event));
                    break;
                case SeatStatus s:
                    _seats[s.Seat] = s;
                    SeatChanged?.Invoke(s);
                    break;
                case AskExpired expired when expired.Ask == _currentAsk:
                    _currentAsk = -1;
                    QuestionDeadline = null;
                    QuestionExpired?.Invoke();
                    break;
                case Ask ask:
                    _currentAsk = ask.Id;
                    QuestionDeadline = ask.SecondsLeft >= 0 ? _clock() + TimeSpan.FromSeconds(ask.SecondsLeft) : null;
                    if (ask.Error is not null) AnswerRefused?.Invoke(ask.Error);
                    _ = AnswerAsync(ask); // it may wait for the player for as long as they take
                    break;
            }
        }
        if (_wasOpen && !_peer.IsOpen)
        {
            _wasOpen = false;
            Disconnected?.Invoke();
        }
    }

    /// <summary>Leaves the game (the seat waits for a reconnection, then the computer takes over).</summary>
    public void Close() => _peer.Close();

    /// <summary>Gives the game what arrived; what it can't read is reported, and the connection goes on.</summary>
    private void Handle(Action action)
    {
        try
        {
            action();
        }
        catch (System.Text.Json.JsonException e)
        {
            Failed?.Invoke(e);
        }
    }

    private async Task AnswerAsync(Ask ask)
    {
        try
        {
            var answer = await Match.AnswerAsync(ask.Question);
            if (ask.Id == _currentAsk) _peer.Send(new Answer(ask.Id, answer)); // else a newer question replaced this one
        }
        catch (Exception e)
        {
            Failed?.Invoke(e);
        }
    }
}
