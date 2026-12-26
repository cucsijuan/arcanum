// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Core;
using Arcanum.Engine.Players;
using Arcanum.Engine.Views;
using Arcanum.Games.Online;

namespace Arcanum.Games.Classic.Online;

/// <summary>
/// A player's side of a hosted classic match: the latest view, the events, and an <see cref="IPlayerController"/> (the
/// board, or the computer in tests) that answers the host's questions.
/// </summary>
public sealed class ClassicRemote : IRemoteMatch
{
    private readonly ClassicCodec _codec = new();
    private TaskCompletionSource<IPlayerController> _ready = new();
    private IPlayerController? _controller;
    private AutoPassPolicy? _policy;
    private Action<GameData>? _send;

    public PlayerId Seat { get; private set; }

    public GameView? View { get; private set; }

    public event Action<GameView>? ViewChanged;
    public event Action<EventView>? EventReceived;

    /// <summary>Answers the host's questions; questions wait until one is set.</summary>
    public IPlayerController? Controller
    {
        get => _controller;
        set
        {
            _controller = value;
            if (value is null) return;
            var waiting = _ready;
            _ready = new TaskCompletionSource<IPlayerController>();
            waiting.TrySetResult(value);
        }
    }

    /// <summary>The player's priority stops, kept in sync with the host (which passes priority for them).</summary>
    public AutoPassPolicy? Policy
    {
        get => _policy;
        set
        {
            if (_policy is not null) _policy.Changed -= SendStops;
            _policy = value;
            if (_policy is not null) _policy.Changed += SendStops;
            SendStops();
        }
    }

    private void SendStops()
    {
        if (_policy is null || _send is null) return;
        _send(_codec.Write(new Stops(_policy.OwnTurnStops.ToList(), _policy.OpponentTurnStops.ToList(), _policy.FullControl, _policy.PassingTurn, _policy.ResolvingTurn)));
    }

    void IRemoteMatch.Welcome(int seat, Action<GameData> send)
    {
        Seat = new PlayerId(seat);
        _send = send;
        SendStops();
    }

    void IRemoteMatch.View(GameData view)
    {
        View = _codec.Read<GameView>(view)!;
        ViewChanged?.Invoke(View);
    }

    void IRemoteMatch.Happened(GameData happened) => EventReceived?.Invoke(_codec.Read<EventView>(happened)!);

    async Task<GameData> IRemoteMatch.AnswerAsync(GameData data)
    {
        var question = _codec.Read<Question>(data);
        var c = _controller ?? await _ready.Task;
        var view = View ?? throw new InvalidOperationException("Question before any view.");
        // A decision for the player this seat controls this turn (rule 722.4) is made from that player's view.
        if (question?.For is { } other && view.ControlledView is { } controlled && controlled.Viewer == other) view = controlled;
        return question switch
        {
            KeepHandQuestion q => _codec.Write(await c.KeepHandAsync(view, q.MulligansTaken)),
            BottomQuestion q => _codec.Write(await c.ChooseCardsToBottomAsync(view, q.Count)),
            ActionQuestion q => _codec.Write(await c.ChooseActionAsync(view, q.Legal)),
            ManaQuestion q => _codec.Write(await c.ChooseManaPaymentAsync(view, q.Request)),
            TargetsQuestion q => _codec.Write(await c.ChooseTargetsAsync(view, q.WithRules())),
            AttackQuestion q => _codec.Write(await c.DeclareAttackersAsync(view, q.PossibleAttackers, q.Defenders)),
            BlockQuestion q => _codec.Write(await c.DeclareBlockersAsync(view, q.Request)),
            DamageQuestion q => _codec.Write(await c.AssignCombatDamageAsync(view, q.Request)),
            YesNoQuestion q => _codec.Write(await c.ChooseYesNoAsync(view, q.Request)),
            DiscardQuestion q => _codec.Write(await c.ChooseDiscardAsync(view, q.Count)),
            CardsQuestion q => _codec.Write(await c.ChooseCardsAsync(view, q.Request)),
            ModesQuestion q => _codec.Write(await c.ChooseModesAsync(view, q.Request)),
            NumberQuestion q => _codec.Write(await c.ChooseNumberAsync(view, q.Request)),
            OptionQuestion q => _codec.Write(await c.ChooseOptionAsync(view, q.Request)),
            _ => throw new NotSupportedException($"Unknown question {data}."),
        };
    }
}
