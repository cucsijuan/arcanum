// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Games;
using Arcanum.Games.Online;
using Arcanum.Net.Protocol;
using Arcanum.Net.Transport;

namespace Arcanum.Net.Host;

public sealed record HostOptions
{
    /// <summary>How long a disconnected player's seat waits before the computer takes over; null waits for the host.</summary>
    public TimeSpan? Grace { get; init; } = TimeSpan.FromMinutes(2);

    public Func<DateTime> Clock { get; init; } = () => DateTime.UtcNow;

    /// <summary>Must match the players' <see cref="Hello.Version"/> and <see cref="Hello.Content"/>.</summary>
    public string Version { get; init; } = "";
    public string Content { get; init; } = "";

    /// <summary>
    /// How long a connected player may take over one decision before the computer makes it for them (they keep their
    /// seat); null for no limit.
    /// </summary>
    public TimeSpan? DecisionTime { get; init; }

    /// <summary>Refused answers in a row before a seat is handed to the computer (a broken or hostile client).</summary>
    public int MaxInvalidAnswers { get; init; } = 5;

    /// <summary>Answers of an earlier run of this game (same config and seats), to resume it where it stopped.</summary>
    public IReadOnlyList<RecordedAnswer>? Replay { get; init; }
}

/// <summary>
/// Runs a game for players connected over the network (the host's own player too, through an in-memory connection).
/// The host is the only one with the full game state: each player receives what the game writes for their seat
/// (<see cref="IHostedMatch"/>), and every answer is checked before the match uses it.
/// A player who drops keeps their seat for <see cref="HostOptions.Grace"/>, then the computer plays it until they
/// reconnect. Everything happens on the thread that calls <see cref="Poll"/>.
/// </summary>
public sealed class GameHost : IMatchTable
{
    private readonly List<Seat> _seats;
    private readonly List<IConnectionListener> _listeners = new();
    private readonly List<Peer> _greeting = new();
    private readonly Queue<RecordedAnswer> _replay;
    private readonly List<RecordedAnswer> _answers = new();
    private readonly IGameCodec _store; // real ids, for the record of answers
    private readonly IReadOnlyList<string> _names;
    private readonly string _game;

    internal HostOptions Options { get; }

    /// <summary>The match being played: all of it, only for the host.</summary>
    public IHostedMatch Match { get; }

    /// <summary>Every answer so far: save them with the game's setup to resume it later.</summary>
    public IReadOnlyList<RecordedAnswer> Answers => _answers;

    public Task? Running { get; private set; }

    public event Action<Exception>? Failed;

    /// <summary>A seat changed hands (connected, dropped, computer took over); for the host's screen.</summary>
    public event Action<int, SeatState>? SeatChanged;

    /// <param name="setup">What the match starts from, of the game's own kind; its people have no input (they connect).</param>
    /// <param name="tokens">Each seat's secret, in seat order, for a match being resumed; without one, a seat gets a new one.</param>
    /// <exception cref="ArgumentException">The game isn't played online, or the setup isn't its kind.</exception>
    public GameHost(IGameDefinition game, MatchSetup setup, HostOptions? options = null, IReadOnlyList<string?>? tokens = null)
    {
        var online = game.Online ?? throw new ArgumentException($"The {game.Id} game isn't played online.", nameof(game));
        Options = options ?? new HostOptions();
        _game = game.Id;
        _store = online.Codec;
        _replay = new Queue<RecordedAnswer>(Options.Replay ?? Array.Empty<RecordedAnswer>());
        _names = setup.Seats.Select(s => s.Name).ToList();
        _seats = setup.Seats.Select((s, i) => new Seat(this, i, s.Kind == SeatKind.Computer, tokens?.ElementAtOrDefault(i))).ToList();
        Match = online.Host(setup, this);
    }

    /// <summary>The secret a player presents to take (or retake) this seat.</summary>
    public string TokenOf(int seat) => _seats[seat].Token;

    public SeatState StateOf(int seat) => _seats[seat].State;

    public void AddListener(IConnectionListener listener) => _listeners.Add(listener);

    /// <summary>A new connection; it must say <see cref="Hello"/> with a seat's token.</summary>
    /// <param name="received">Messages already read from it (its greeting, when another host routed it here).</param>
    public void Accept(IConnection connection, IEnumerable<NetMessage>? received = null)
    {
        var peer = new Peer(connection, Options.Clock);
        if (received is not null) peer.Hold(received);
        _greeting.Add(peer);
    }

    /// <summary>Whether <paramref name="token"/> belongs to a person's seat in this game.</summary>
    public bool HasToken(string token) => _seats.Any(s => !s.IsComputerSeat && Tokens.Same(s.Token, token));

    /// <summary>Closes every connection (the game is over and its players went back elsewhere).</summary>
    public void Close()
    {
        foreach (var peer in _greeting) peer.Close();
        _greeting.Clear();
        foreach (var seat in _seats) seat.Peer?.Close();
    }

    internal bool IsReplaying => _replay.Count > 0;

    public void Start()
    {
        if (Running is not null) return;
        Running = RunAsync();
    }

    private async Task RunAsync()
    {
        try
        {
            await Match.RunAsync();
        }
        catch (Exception e)
        {
            Failed?.Invoke(e);
            throw;
        }
        finally
        {
            PushViews();
        }
    }

    /// <summary>The computer plays a disconnected player's seat now instead of waiting for the grace period to end.</summary>
    public bool ReplaceWithComputer(int seat) => _seats[seat].TakeOver(onlyIfDisconnected: true);

    /// <summary>Handles connections and messages, timeouts, and sends players what changed. Call regularly (every frame).</summary>
    public void Poll()
    {
        foreach (var listener in _listeners)
            while (listener.TryAccept(out var connection)) Accept(connection);

        foreach (var peer in _greeting.ToList())
        {
            // A player coming from the lobby may have changed their deck just as the game started: that lobby message
            // arrives before their greeting and is dropped. Anything else before a greeting closes the connection.
            var messages = peer.Receive().SkipWhile(m => m is SubmitDeck).ToList();
            if (messages.Count > 0)
            {
                peer.Hold(messages.Skip(1));
                if (messages[0] is Hello hello) Greet(peer, hello);
                else peer.Close();
            }
            if (!peer.IsOpen) _greeting.Remove(peer);
        }

        foreach (var seat in _seats) seat.Poll();
        PushViews();
    }

    private void Greet(Peer peer, Hello hello)
    {
        _greeting.Remove(peer);
        string? refusal = Greeting.Refusal(hello, _game, Options.Version, Options.Content);
        var seat = _seats.FirstOrDefault(s => !s.IsComputerSeat && Tokens.Same(s.Token, hello.Token));
        refusal ??= seat is null ? "No seat in this game for you." : null;
        if (refusal is not null)
        {
            peer.Send(new Rejected(refusal));
            peer.Close();
            return;
        }
        seat!.Playmat = hello.Playmat is { Length: > 0 and <= 32 } playmat && playmat.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ? playmat : null;
        seat.Connect(peer.Connection, peer.TakeHeld());
        Broadcast(Looks()); // the others learn this seat's playmat
    }

    private SeatLooks Looks() => new(_seats.Select(s => s.Playmat).ToList());

    internal void SendWelcome(Seat seat)
    {
        seat.Peer!.Send(new Welcome(seat.Id, _names));
        seat.Peer.Send(Looks());
        foreach (var other in _seats) seat.Peer.Send(other.Status());
    }

    internal void Broadcast(NetMessage message)
    {
        foreach (var seat in _seats) seat.Peer?.Send(message);
    }

    internal void NotifySeatChanged(Seat seat)
    {
        Broadcast(seat.Status());
        SeatChanged?.Invoke(seat.Id, seat.State);
    }

    internal void MarkViewsDirty()
    {
        foreach (var seat in _seats) seat.ViewDirty = true;
    }

    internal void PushViews()
    {
        foreach (var seat in _seats) seat.PushView();
    }

    // ------------------------------------------------------------------ answers record

    internal bool TryReplay<T>(int seat, out T value)
    {
        value = default!;
        if (!_replay.TryPeek(out var next)) return false;
        if (next.Seat != seat) throw new InvalidOperationException($"Saved game is out of order: expected an answer from seat {next.Seat}, asked seat {seat}.");
        _replay.Dequeue();
        value = _store.Read<T>(next.Value)!;
        return true;
    }

    internal void Record<T>(int seat, T value) => _answers.Add(new RecordedAnswer(seat, _store.Write(value)));

    // ------------------------------------------------------------------ what the match asks of its table

    Task<T> IMatchTable.AskAsync<T>(int seat, SeatQuestion<T> question) => _seats[seat].Ask(question);

    void IMatchTable.Happened(Func<int, IGameCodec, GameData> forSeat)
    {
        MarkViewsDirty();
        if (IsReplaying) return;
        foreach (var seat in _seats) seat.Tell(forSeat);
    }
}
