// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Core;
using Arcanum.Engine.Players;
using Arcanum.Engine.Views;
using Arcanum.Games.Classic.Online;
using Arcanum.Net.Client;

namespace Arcanum.Client;

/// <summary>
/// This screen's seat in a classic game run by a host (another device, or this one through an in-memory connection).
/// Questions from the host become board decisions; views and events come from the host already filtered for this seat.
/// </summary>
public sealed class NetSession : OnlineSession, IBoardSession
{
    private readonly UiPlayerController _controller;

    /// <summary>The classic game's side of a connection.</summary>
    private static ClassicRemote MatchOf(GameClient client) => (ClassicRemote)client.Match;

    /// <summary>Makes the session once the first view of the game arrives.</summary>
    public static void WhenReady(GameClient client, Action<IOnlineSession> ready) =>
        FirstViewOf(client, () => ready(new NetSession(client, PolicyFromSettings(), Settings.Current.ConfirmManaPayment)));

    private static void FirstViewOf(GameClient client, Action then)
    {
        var match = MatchOf(client);
        void First(GameView _)
        {
            match.ViewChanged -= First;
            then();
        }
        match.ViewChanged += First;
    }

    protected override void OnFirstView(GameClient client, Action then) => FirstViewOf(client, then);

    private static AutoPassPolicy PolicyFromSettings()
    {
        var policy = new AutoPassPolicy();
        policy.OwnTurnStops.Clear();
        policy.OwnTurnStops.UnionWith(Settings.ParseSteps(Settings.Current.OwnTurnStops));
        policy.OpponentTurnStops.UnionWith(Settings.ParseSteps(Settings.Current.OpponentTurnStops));
        policy.FullControl = Settings.Current.FullControl;
        return policy;
    }

    public DecisionHub Hub { get; } = new();
    public AutoPassPolicy Policy { get; }

    private NetSession(GameClient client, AutoPassPolicy policy, bool confirmManaPayment) : base(client)
    {
        Policy = policy;
        _controller = new UiPlayerController(new PlayerId(client.Seat), Hub, new DecisionLog(), policy, () => Presentation?.Invoke() ?? Task.CompletedTask)
        {
            ConfirmManaPayment = confirmManaPayment,
        };
        Hub.DecisionRequested += _ => RaiseChanged();
        WireConnection();
    }

    /// <summary>What this seat sees now (null: nothing arrived yet on this connection).</summary>
    public GameView? View => MatchOf(Client).View;

    public override bool IsOver => View is { IsGameOver: true };

    protected override void Wire(GameClient client)
    {
        var match = MatchOf(client);
        match.ViewChanged += OnView;
        match.EventReceived += OnEvent;
        match.Policy = Policy;
        match.Controller = _controller;
    }

    protected override void Unwire(GameClient client)
    {
        var match = MatchOf(client);
        match.ViewChanged -= OnView;
        match.EventReceived -= OnEvent;
        match.Policy = null;
        match.Controller = null;
    }

    private void OnView(GameView _) => RaiseChanged();
    private void OnEvent(EventView ev) => EventRaised?.Invoke(ev);
    protected override void QuestionWithdrawn() => Hub.Clear();

    public PlayerId LocalSeat => MatchOf(Client).Seat;

    /// <summary>This seat's view, or the view of the player it controls this turn (rule 722) for that player's decisions.</summary>
    public GameView ViewFor(PlayerId viewer) => View is { ControlledView: { } controlled } && controlled.Viewer == viewer ? controlled : View!;
    public string? PlaymatOf(PlayerId player) => Client.Playmats.ElementAtOrDefault(player.Value);
    public Decision? CurrentDecision => Hub.Current is { IsAnswered: false } d ? d : null;
    public override object? Question => CurrentDecision;
    public bool Announces(PlayerId player) => player != LocalSeat;

    public event Action<EventView>? EventRaised;
}
