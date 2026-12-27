// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Net.Client;
using Arcanum.Net.Protocol;

namespace Arcanum.Client;

/// <summary>
/// A seat in a match run by a host, whatever the game: what its board (<see cref="UI.Board.BoardScreen"/>) and the online
/// service need besides the match itself. A new connection (after a drop) takes the old one's place once its first view arrives.
/// </summary>
public interface IOnlineSession : IMatchSession
{
    bool IsConnected { get; }

    /// <summary>The match has ended.</summary>
    bool IsOver { get; }

    /// <summary>
    /// Continues on a new connection to the same seat, once its first view arrives (the host sends the current view and question
    /// again); until then the board keeps showing what the old one saw. A later call drops a connection still waiting for its view.
    /// </summary>
    void Attach(GameClient client);

    /// <summary>Who plays each seat now.</summary>
    IReadOnlyDictionary<int, SeatStatus> Seats { get; }

    /// <summary>Seconds left to answer the pending question (the host's time limit), or -1 without a limit.</summary>
    int DecisionSecondsLeft { get; }

    /// <summary>Who plays a seat changed (someone dropped, the computer took over, they came back).</summary>
    event Action<SeatStatus>? SeatChanged;

    /// <summary>A message for the player (an answer the host refused).</summary>
    event Action<string>? Notice;

    /// <summary>The connection to the host was lost (false) or restored (true).</summary>
    event Action<bool>? ConnectionChanged;
}

/// <summary>
/// The connection's part of any game's <see cref="IOnlineSession"/>: seats, notices, drops and time limits. A game's
/// session extends it with its own views, events and questions.
/// </summary>
public abstract class OnlineSession : IOnlineSession
{
    private readonly Dictionary<int, SeatStatus> _seats = new();

    protected OnlineSession(GameClient client) => Client = client;

    protected GameClient Client { get; private set; }

    /// <summary>Listens to a connection's match; the first one from the constructor of the game's session.</summary>
    protected abstract void Wire(GameClient client);
    protected abstract void Unwire(GameClient client);

    /// <summary>The host answered the question itself: nothing waits for this screen any more.</summary>
    protected abstract void QuestionWithdrawn();

    protected void WireConnection()
    {
        foreach (var status in Client.Seats.Values) _seats[status.Seat] = status;
        Client.SeatChanged += OnSeat;
        Client.AnswerRefused += OnRefused;
        Client.Disconnected += OnDisconnected;
        Client.Failed += OnFailed;
        Client.QuestionExpired += OnExpired;
        Wire(Client);
    }

    /// <summary>Calls <paramref name="then"/> once, when a connection's first view arrives.</summary>
    protected abstract void OnFirstView(GameClient client, Action then);

    private GameClient? _attaching;

    public void Attach(GameClient client)
    {
        _attaching = client;
        OnFirstView(client, () => { if (_attaching == client) Replace(client); });
    }

    private void Replace(GameClient client)
    {
        _attaching = null;
        QuestionWithdrawn(); // the host asks again, or the computer answered it meanwhile
        Client.SeatChanged -= OnSeat;
        Client.AnswerRefused -= OnRefused;
        Client.Disconnected -= OnDisconnected;
        Client.Failed -= OnFailed;
        Client.QuestionExpired -= OnExpired;
        Unwire(Client);
        Client = client;
        WireConnection();
        foreach (var status in client.Seats.Values.ToList()) SeatChanged?.Invoke(status);
        ConnectionChanged?.Invoke(true);
        RaiseChanged();
    }

    private void OnRefused(string reason) => Notice?.Invoke(Loc.Said(reason));
    private void OnFailed(Exception e) => Failed?.Invoke(e);

    private void OnDisconnected()
    {
        if (!IsOver) ConnectionChanged?.Invoke(false); // an event's host closes each game when it ends
    }

    private void OnExpired()
    {
        QuestionWithdrawn();
        Notice?.Invoke(Loc.T("Time ran out: the computer made that choice for you."));
    }

    private void OnSeat(SeatStatus status)
    {
        _seats[status.Seat] = status;
        SeatChanged?.Invoke(status);
    }

    protected void RaiseChanged() => Changed?.Invoke();

    public IReadOnlyDictionary<int, SeatStatus> Seats => _seats;
    public bool IsConnected => Client.IsConnected;
    public abstract bool IsOver { get; }
    public abstract object? Question { get; }
    public int DecisionSecondsLeft => Question is not null && Client.QuestionDeadline is { } d ? Math.Max(0, (int)Math.Ceiling((d - DateTime.UtcNow).TotalSeconds)) : -1;

    public event Action<SeatStatus>? SeatChanged;
    public event Action<string>? Notice;
    public event Action<bool>? ConnectionChanged;
    public event Action? Changed;
    public event Action<Exception>? Failed;

    public int PlayerCount => Client.Players.Count;
    public int Seat => Client.Seat;
    public bool RevealAll => false;
    public bool FollowsOthers => true;
    public bool IsReplaying => false;
    public bool CanUndo => false;
    public Func<Task>? Presentation { get; set; }

    public void Start() => Changed?.Invoke();

    public void Poll() { } // the online service polls the connection, also between screens

    public void Leave() => App.Instance.Online.LeaveGame();
}
