// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Core;
using Arcanum.Engine.Players;
using Arcanum.Engine.Views;
using Arcanum.Games.Classic.Online;
using Arcanum.Net.Client;
using Arcanum.Net.Protocol;

namespace Arcanum.Client;

/// <summary>
/// This screen's seat in a game run by a host (another device, or this one through an in-memory connection).
/// Questions from the host become board decisions; views and events come from the host already filtered for this seat.
/// A new connection (after a drop) is attached with <see cref="Attach"/> without the board noticing.
/// </summary>
public sealed class NetSession : IBoardSession
{
    private GameClient _client;
    private ClassicRemote _match;
    private readonly UiPlayerController _controller;
    private readonly Dictionary<PlayerId, SeatStatus> _seats = new();

    /// <summary>The classic game's side of a connection.</summary>
    public static ClassicRemote MatchOf(GameClient client) => (ClassicRemote)client.Match;

    public DecisionHub Hub { get; } = new();
    public AutoPassPolicy Policy { get; }

    public NetSession(GameClient client, AutoPassPolicy policy, bool confirmManaPayment)
    {
        Policy = policy;
        _controller = new UiPlayerController(new PlayerId(client.Seat), Hub, new DecisionLog(), policy, () => Presentation?.Invoke() ?? Task.CompletedTask)
        {
            ConfirmManaPayment = confirmManaPayment,
        };
        Hub.DecisionRequested += _ => Changed?.Invoke();
        _client = client;
        _match = MatchOf(client);
        Wire(client);
    }

    public GameClient Client => _client;

    /// <summary>What this seat sees now (null: nothing arrived yet on this connection).</summary>
    public GameView? View => _match.View;

    /// <summary>Continues on a new connection to the same seat (the host sends the current view and question again).</summary>
    public void Attach(GameClient client)
    {
        Unwire(_client);
        _client = client;
        _match = MatchOf(client);
        Wire(client);
        ConnectionChanged?.Invoke(true);
    }

    private void Wire(GameClient client)
    {
        foreach (var status in client.Seats.Values) _seats[new PlayerId(status.Seat)] = status;
        MatchOf(client).ViewChanged += OnView;
        MatchOf(client).EventReceived += OnEvent;
        client.SeatChanged += OnSeat;
        client.AnswerRefused += OnRefused;
        client.Disconnected += OnDisconnected;
        client.Failed += OnFailed;
        client.QuestionExpired += OnExpired;
        MatchOf(client).Policy = Policy;
        MatchOf(client).Controller = _controller;
    }

    private void Unwire(GameClient client)
    {
        MatchOf(client).ViewChanged -= OnView;
        MatchOf(client).EventReceived -= OnEvent;
        client.SeatChanged -= OnSeat;
        client.AnswerRefused -= OnRefused;
        client.Disconnected -= OnDisconnected;
        client.Failed -= OnFailed;
        client.QuestionExpired -= OnExpired;
        MatchOf(client).Policy = null;
        MatchOf(client).Controller = null;
    }

    private void OnView(GameView _) => Changed?.Invoke();
    private void OnEvent(EventView ev) => EventRaised?.Invoke(ev);
    private void OnRefused(string reason) => Notice?.Invoke(Loc.Said(reason));
    private void OnFailed(Exception e) => Failed?.Invoke(e);
    private void OnDisconnected() => ConnectionChanged?.Invoke(false);

    private void OnExpired()
    {
        Hub.Clear();
        Notice?.Invoke(Loc.T("Time ran out: the computer made that choice for you."));
    }

    /// <summary>Seconds left to answer the pending question (the host's time limit), or -1 without a limit.</summary>
    public int DecisionSecondsLeft => CurrentDecision is not null && _client.QuestionDeadline is { } d
        ? Math.Max(0, (int)Math.Ceiling((d - DateTime.UtcNow).TotalSeconds))
        : -1;

    private void OnSeat(SeatStatus status)
    {
        _seats[new PlayerId(status.Seat)] = status;
        SeatChanged?.Invoke(status);
    }

    public IReadOnlyDictionary<PlayerId, SeatStatus> Seats => _seats;

    public bool IsConnected => _client.IsConnected;

    /// <summary>Who plays each seat changed (someone dropped, the computer took over, they came back).</summary>
    public event Action<SeatStatus>? SeatChanged;

    /// <summary>A message for the player (an answer the host refused).</summary>
    public event Action<string>? Notice;

    /// <summary>The connection to the host was lost (false) or restored (true).</summary>
    public event Action<bool>? ConnectionChanged;

    public int PlayerCount => _client.Players.Count;
    public PlayerId LocalSeat => _match.Seat;
    /// <summary>This seat's view, or the view of the player it controls this turn (rule 722) for that player's decisions.</summary>
    public GameView ViewFor(PlayerId viewer) => _match.View is { ControlledView: { } controlled } && controlled.Viewer == viewer ? controlled : _match.View!;
    public bool RevealAll => false;
    public string? PlaymatOf(PlayerId player) => _client.Playmats.ElementAtOrDefault(player.Value);
    public Decision? CurrentDecision => Hub.Current is { IsAnswered: false } d ? d : null;
    public bool Announces(PlayerId player) => player != LocalSeat;
    public bool FollowsOthers => true;
    public bool IsReplaying => false;
    public bool CanUndo => false;
    public Func<Task>? Presentation { get; set; }

    public event Action? Changed;
    public event Action<Exception>? Failed;
    public event Action<EventView>? EventRaised;

    public void Start() => Changed?.Invoke();

    public void Poll() { } // the online service polls the connection, also between screens

    public void Leave() => App.Instance.Online.LeaveGame();
}
