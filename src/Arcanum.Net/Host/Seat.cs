// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Games.Online;
using Arcanum.Net.Protocol;
using Arcanum.Net.Transport;

namespace Arcanum.Net.Host;

/// <summary>
/// One seat of a hosted match: its decisions go to the connected player, or to the computer while the player is away
/// (after the grace period) or if the seat was the computer's from the start. An answer the game doesn't accept
/// (<see cref="SeatQuestion{T}.Check"/>) is asked again instead of reaching the match.
/// </summary>
internal sealed class Seat
{
    private readonly GameHost _host;
    private IGameCodec _codec = null!; // the connection's
    private Pending? _pending;
    private int _nextAsk;
    private int _invalidInARow;
    private DateTime? _disconnectedAt;
    private string? _lastView;

    public int Id { get; }
    public bool IsComputerSeat { get; }
    public string Token { get; }

    public Peer? Peer { get; private set; }
    public bool ViewDirty { get; set; } = true;

    /// <summary>The computer plays this seat for now (the person dropped, or the host replaced them).</summary>
    public bool ComputerPlays { get; private set; }

    public Seat(GameHost host, int id, bool isComputer, string? token)
    {
        _host = host;
        Id = id;
        IsComputerSeat = isComputer;
        Token = token ?? Tokens.New();
        if (!isComputer) _disconnectedAt = host.Options.Clock();
    }

    private bool ComputerDecides => IsComputerSeat || ComputerPlays;

    public SeatState State => ComputerDecides ? SeatState.Computer : Peer is null ? SeatState.Disconnected : SeatState.Connected;

    public SeatStatus Status()
    {
        int left = 0;
        if (State == SeatState.Disconnected)
            left = _host.Options.Grace is { } grace && _disconnectedAt is { } since
                ? Math.Max(0, (int)Math.Ceiling((since + grace - _host.Options.Clock()).TotalSeconds))
                : -1;
        return new SeatStatus(Id, State, left);
    }

    // ------------------------------------------------------------------ connection

    /// <summary>The playmat the player chose (from their greeting), shown to the others.</summary>
    public string? Playmat { get; set; }

    public void Connect(IConnection connection, IEnumerable<NetMessage>? early = null)
    {
        Peer?.Close();
        _codec = _host.Match.Connect(Id);
        Peer = new Peer(connection, _host.Options.Clock);
        if (early is not null) Peer.Hold(early);
        _disconnectedAt = null;
        _lastView = null;
        _invalidInARow = 0;
        ViewDirty = true;
        if (!IsComputerSeat) ComputerPlays = false; // back in charge from the next decision
        _host.SendWelcome(this);
        PushView();
        if (_pending is not null)
        {
            _pending.Deadline = null; // the full time again after reconnecting
            SendAsk(_pending);
        }
        _host.NotifySeatChanged(this);
    }

    public void Poll()
    {
        if (Peer is not null)
        {
            foreach (var message in Peer.Receive())
            {
                switch (message)
                {
                    case Answer answer: OnAnswer(answer); break;
                    case OwnMessage own:
                        try { _host.Match.Receive(Id, own.Data, _codec); }
                        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException) { } // ignored, like any message that can't be read
                        break;
                }
                if (Peer is null) return;
            }
            if (!Peer.IsOpen)
            {
                Peer = null;
                _disconnectedAt = _host.Options.Clock();
                _host.NotifySeatChanged(this);
            }
            else if (_pending is { Deadline: { } deadline } && _host.Options.Clock() >= deadline) Expire();
            return;
        }
        if (!ComputerDecides && _disconnectedAt is { } since && _host.Options.Grace is { } grace && _host.Options.Clock() - since >= grace)
            TakeOver(onlyIfDisconnected: true);
    }

    /// <summary>The computer plays this seat from now on (until the person reconnects).</summary>
    public bool TakeOver(bool onlyIfDisconnected)
    {
        if (ComputerDecides || (onlyIfDisconnected && Peer is not null)) return false;
        ComputerPlays = true;
        _host.NotifySeatChanged(this);
        var pending = _pending;
        _pending = null;
        pending?.Abandon(); // the computer answers the question the person left open
        return true;
    }

    public void PushView()
    {
        if (Peer is null || !ViewDirty) return;
        ViewDirty = false;
        var json = WireFormat.Write(new ViewUpdate(_host.Match.ViewFor(Id, _codec)));
        if (json == _lastView) return;
        _lastView = json;
        Peer.SendRaw(json);
    }

    /// <summary>Tells the connected person what happened.</summary>
    public void Tell(Func<int, IGameCodec, GameData> forSeat) => Peer?.Send(new Happened(forSeat(Id, _codec)));

    // ------------------------------------------------------------------ questions

    /// <summary>A question waiting for the person's answer.</summary>
    private sealed class Pending(int id, Func<IGameCodec, GameData> question, Func<GameData, IGameCodec, string?> check, Action complete, Action abandon)
    {
        public int Id { get; } = id;
        public Func<IGameCodec, GameData> Question { get; } = question;
        public string? Error { get; set; }

        /// <summary>When the player's time to answer runs out (null: no limit, or not sent to them yet).</summary>
        public DateTime? Deadline { get; set; }

        /// <summary>Reads and checks an answer; null when it's acceptable (then call <see cref="Complete"/>).</summary>
        public string? Check(GameData value, IGameCodec codec) => check(value, codec);

        public void Complete() => complete();

        public void Abandon() => abandon();
    }

    private void SendAsk(Pending pending)
    {
        if (Peer is null) return;
        PushView();
        var now = _host.Options.Clock();
        if (_host.Options.DecisionTime is { } limit) pending.Deadline ??= now + limit;
        int seconds = pending.Deadline is { } d ? Math.Max(0, (int)Math.Ceiling((d - now).TotalSeconds)) : -1;
        Peer.Send(new Ask(pending.Id, pending.Question(_codec), pending.Error, seconds));
    }

    /// <summary>The player took too long: the computer makes this one decision for them.</summary>
    private void Expire()
    {
        var pending = _pending!;
        _pending = null;
        Peer?.Send(new AskExpired(pending.Id));
        pending.Abandon();
    }

    private void OnAnswer(Answer answer)
    {
        var pending = _pending;
        if (pending is null || pending.Id != answer.Ask || Peer is null) return; // stale (already answered or taken over)
        var error = pending.Check(answer.Value, _codec);
        if (error is null)
        {
            _invalidInARow = 0;
            _pending = null;
            _host.MarkViewsDirty();
            pending.Complete(); // the game goes on from here, and may ask this seat again
            return;
        }
        if (++_invalidInARow >= _host.Options.MaxInvalidAnswers)
        {
            Peer.Close();
            Peer = null;
            _disconnectedAt = _host.Options.Clock();
            TakeOver(onlyIfDisconnected: false);
            return;
        }
        pending.Error = error;
        SendAsk(pending);
    }

    /// <summary>Replayed (resuming a game), or decided now; recorded either way.</summary>
    private async Task<T> Decide<T>(Func<Task<T>> decide)
    {
        if (!_host.TryReplay(Id, out T answer)) answer = await decide();
        _host.Record(Id, answer);
        return answer;
    }

    /// <summary>Asks the person, or the computer when it plays the seat.</summary>
    public Task<T> Ask<T>(SeatQuestion<T> question) =>
        Decide(async () =>
        {
            if (!ComputerDecides)
            {
                if (question.AlreadySettled?.Invoke() is { Settled: true } settled) return settled.Answer;
                var (answered, value) = await AskPerson(question);
                if (answered) return value;
            }
            return await question.Computer();
        });

    private Task<(bool Answered, T Value)> AskPerson<T>(SeatQuestion<T> question)
    {
        var result = new TaskCompletionSource<(bool, T)>();
        T parsed = default!;
        var pending = new Pending(++_nextAsk, question.Question,
            (data, codec) =>
            {
                try
                {
                    parsed = codec.Read<T>(data)!;
                }
                catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException)
                {
                    return "That choice is no longer possible.";
                }
                return question.Check(parsed);
            },
            () => result.TrySetResult((true, parsed)),
            () => result.TrySetResult((false, default!)));
        _pending = pending;
        SendAsk(pending);
        return result.Task;
    }
}
