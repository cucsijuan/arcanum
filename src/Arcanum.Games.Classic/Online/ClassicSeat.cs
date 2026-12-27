// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Bots;
using Arcanum.Bots.Simulation;
using Arcanum.Engine;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Core;
using Arcanum.Engine.Players;
using Arcanum.Engine.Rules;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;
using Arcanum.Games.Online;

namespace Arcanum.Games.Classic.Online;

/// <summary>
/// One seat of a hosted match, as the engine sees it: its decisions are asked through the host's table, to the person or
/// to the computer. Answers from the network are checked here, with the engine's own request, so a wrong or hostile
/// answer is asked again instead of reaching the game.
/// </summary>
internal sealed class ClassicSeat : IPlayerController
{
    private readonly ClassicHostedMatch _match;
    private readonly IMatchTable _table;
    private readonly int _level;
    private Game _game = null!;
    private BotController? _computer;

    public PlayerId Id { get; }

    /// <summary>The ids this seat's current connection knows cards by.</summary>
    public CardAliases Aliases { get; private set; } = new();

    /// <summary>Priority stops of the person (sent by their client); used to pass priority for them.</summary>
    private AutoPassPolicy Policy { get; } = new();

    public ClassicSeat(ClassicHostedMatch match, IMatchTable table, int seat, int level)
    {
        _match = match;
        _table = table;
        _level = level;
        Id = new PlayerId(seat);
    }

    public void Play(Game game) => _game = game;

    private BotController Computer
    {
        get
        {
            if (_computer is not null) return _computer;
            _computer = new BotController(Id) { Pace = _match.Setup.ComputerPace, AlwaysKeep = _match.Setup.ComputerAlwaysKeeps, Level = _level };
            _computer.UseCardRules(id => _game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null);
            // The seat's own cards (its deck and commanders): the deck the computer now plays.
            _computer.KnowDeck(_game.State.Cards.Values.Where(c => c.Owner == Id && !c.PrintedDefinition.IsToken).Select(c => c.PrintedDefinition).ToList());
            if (_match.Recording is { } recording && _match.Setup.Search is { } search)
                _computer.Search = new Simulator(recording, Id) { Budget = search.Budget, Rollouts = search.Rollouts, Horizon = search.Horizon };
            return _computer;
        }
    }

    public IGameCodec Connect()
    {
        Aliases = new CardAliases(); // a new connection never learns ids given to an earlier one
        return new ClassicCodec(Aliases);
    }

    public void ApplyStops(Stops stops)
    {
        Policy.OwnTurnStops.Clear();
        Policy.OwnTurnStops.UnionWith(stops.OwnTurn);
        Policy.OpponentTurnStops.Clear();
        Policy.OpponentTurnStops.UnionWith(stops.OpponentTurn);
        Policy.FullControl = stops.FullControl;
        Policy.CancelPassTurn();
        if (stops.PassingTurn is { } turn) Policy.PassTurn(turn);
        if (stops.ResolvingTurn is { } resolving) Policy.ResolveAllThisTurn(resolving);
    }

    /// <summary>Asks the person (checking their answer), or the computer when it plays the seat.</summary>
    private Task<T> Ask<T>(GameView view, Question question, Func<T, string?> check, Func<BotController, Task<T>> computer) =>
        _table.AskAsync(Id.Value, new SeatQuestion<T>(Written(view, question), check, () => computer(Computer)));

    private Func<IGameCodec, GameData> Written(GameView view, Question question)
    {
        // A decision for the player this seat controls this turn (rule 722.4) says whose it is.
        if (view.Viewer != Id) question = question with { For = view.Viewer };
        return codec => codec.Write(question);
    }

    private GameState S => _game.State;

    private static string? Distinct(IReadOnlyList<CardId>? ids) =>
        ids is not null && ids.Distinct().Count() != ids.Count ? "The same card was chosen twice." : null;

    private string? FromHand(IReadOnlyList<CardId>? chosen, int count, PlayerId player) =>
        chosen is null || chosen.Count != count ? $"Choose exactly {count} card{(count == 1 ? "" : "s")}."
        : Distinct(chosen) ?? (chosen.All(S.GetPlayer(player).Hand.Contains) ? null : "Choose cards from the hand.");

    // ------------------------------------------------------------------ IPlayerController

    public Task<bool> KeepHandAsync(GameView view, int mulligansTaken) =>
        Ask(view, new KeepHandQuestion(mulligansTaken), (bool _) => null, c => c.KeepHandAsync(view, mulligansTaken));

    public Task<IReadOnlyList<CardId>> ChooseCardsToBottomAsync(GameView view, int count) =>
        Ask(view, new BottomQuestion(count), (IReadOnlyList<CardId> c) => FromHand(c, count, view.Viewer), c => c.ChooseCardsToBottomAsync(view, count));

    public Task<PlayerAction> ChooseActionAsync(GameView view, IReadOnlyList<PlayerAction> legalActions) =>
        _table.AskAsync(Id.Value, new SeatQuestion<PlayerAction>(Written(view, new ActionQuestion(legalActions)),
            a => a is not null && legalActions.Contains(a) ? null : "That action isn't possible now.",
            () => Computer.ChooseActionAsync(view, legalActions))
        {
            // Passing by the person's own stops is decided here, not over the network each time.
            AlreadySettled = () => (Policy.ShouldAutoPass(view, legalActions), PassPriority.Instance),
        });

    public Task<IReadOnlyList<ManaTap>?> ChooseManaPaymentAsync(GameView view, ManaPaymentRequest request) =>
        Ask(view, new ManaQuestion(request), (IReadOnlyList<ManaTap>? taps) => CheckPayment(request, taps), c => c.ChooseManaPaymentAsync(view, request));

    private string? CheckPayment(ManaPaymentRequest request, IReadOnlyList<ManaTap>? taps)
    {
        if (taps is null) return null; // cancel
        if (taps.Select(t => t.Source).Distinct().Count() != taps.Count) return "Each source can be tapped only once.";
        if (!taps.All(t => ManaPayment.Offered(request.Sources, S.GetCard(t.Source), t)))
            return "That source can't pay for this.";
        var (owed, excess) = ManaPayment.ApplyTaps(S, request.RemainingAfterPool, taps);
        if (owed.ManaValue != 0) return $"Payment is short by {owed}.";
        if (excess != 0 && !taps.Any(t => ManaPayment.AmountOf(S.GetCard(t.Source), t.Option) > 1)) return "That taps more mana than the cost.";
        return null;
    }

    public Task<IReadOnlyList<Target>?> ChooseTargetsAsync(GameView view, TargetRequest request)
    {
        // Rules between targets stay on the host (they need the game): the player gets the sets they leave, and the choice is checked here too.
        var sent = request with
        {
            Specs = request.Specs.Select(s => s with { Filter = null, Text = s.Describe() }).ToList(),
            Allowed = null,
        };
        return Ask(view, new TargetsQuestion(sent, TargetsQuestion.SetsOf(request)), (IReadOnlyList<Target>? chosen) =>
        {
            if (chosen is null) return request.CanCancel ? null : "These targets must be chosen.";
            if (!request.IsComplete(chosen.Count) || (!request.LastIsAnyNumber && chosen.Count != request.Legal.Count))
                return $"Choose {request.Legal.Count} target{(request.Legal.Count == 1 ? "" : "s")}.";
            for (int i = 0; i < chosen.Count; i++)
                if (!request.IsAllowed(i, chosen[i], chosen.Take(i).ToList())) return "Those targets can't be chosen together.";
            return null;
        }, c => c.ChooseTargetsAsync(view, request));
    }

    public Task<IReadOnlyList<AttackDeclaration>> DeclareAttackersAsync(GameView view, IReadOnlyList<CardId> possibleAttackers, IReadOnlyList<PlayerId> defenders) =>
        Ask(view, new AttackQuestion(possibleAttackers, defenders), (IReadOnlyList<AttackDeclaration> declared) =>
        {
            if (declared is null) return "Declare attackers.";
            if (declared.Select(d => d.Attacker).Distinct().Count() != declared.Count) return "A creature can attack only once.";
            if (!declared.All(d => possibleAttackers.Contains(d.Attacker) && defenders.Contains(d.Defender))) return "That creature can't attack that player.";
            if (!declared.All(d => d.Planeswalker is not { } pw
                                   || S.Cards.TryGetValue(pw, out var w) && w.Zone == Zone.Battlefield
                                   && (w.Is(Engine.Cards.CardType.Planeswalker) && w.Controller == d.Defender || w.Is(Engine.Cards.CardType.Battle) && w.Protector == d.Defender)))
                return "A planeswalker can only be attacked through its controller, a battle through its protector.";
            // Restrictions and requirements, as the engine checks them (rule 508.1c-d).
            if (view.AttackRequest is { } rules && !rules.IsLegal(declared, out var reason)) return reason ?? "Those attacks aren't allowed.";
            return null;
        }, c => c.DeclareAttackersAsync(view, possibleAttackers, defenders));

    public Task<IReadOnlyList<BlockDeclaration>> DeclareBlockersAsync(GameView view, BlockRequest request) =>
        Ask(view, new BlockQuestion(request), (IReadOnlyList<BlockDeclaration> blocks) =>
            blocks is null ? "Declare blockers." : request.IsLegal(blocks, out var reason) ? null : reason ?? "Illegal blocks.",
            c => c.DeclareBlockersAsync(view, request));

    public Task<DamageAssignment> AssignCombatDamageAsync(GameView view, DamageAssignmentRequest request) =>
        Ask(view, new DamageQuestion(request), (DamageAssignment a) =>
        {
            if (a?.ToBlockers is null) return "Assign the damage.";
            if (!a.ToBlockers.Keys.All(request.Lethal.ContainsKey)) return "Damage can only be assigned to blocking creatures.";
            if (a.ToBlockers.Values.Any(v => v < 0) || a.ToPlayer < 0) return "Damage amounts can't be negative.";
            if (a.Total != request.Power) return $"Assign exactly {request.Power} damage.";
            if (a.ToPlayer != 0 && !request.Trample) return request.ByBlocker ? "That damage can't go to a player." : "Only trample can assign damage to the player.";
            if (a.ToPlayer != 0 && !request.Lethal.All(kv => a.ToBlockers.GetValueOrDefault(kv.Key) >= kv.Value))
                return "Assign lethal damage to every blocker before the player.";
            return null;
        }, c => c.AssignCombatDamageAsync(view, request));

    public Task<bool> ChooseYesNoAsync(GameView view, YesNoRequest request) =>
        Ask(view, new YesNoQuestion(request), (bool _) => null, c => c.ChooseYesNoAsync(view, request));

    public Task<IReadOnlyList<CardId>> ChooseDiscardAsync(GameView view, int count) =>
        Ask(view, new DiscardQuestion(count), (IReadOnlyList<CardId> c) => FromHand(c, count, view.Viewer), c => c.ChooseDiscardAsync(view, count));

    public Task<IReadOnlyList<CardId>> ChooseCardsAsync(GameView view, CardChoiceRequest request) =>
        Ask(view, new CardsQuestion(request), (IReadOnlyList<CardId> chosen) =>
        {
            if (request.CanCancel && chosen is { Count: 0 }) return null; // backing out of the spell or ability
            if (chosen is null || chosen.Count < request.Min || chosen.Count > request.Max)
                return request.Min == request.Max ? $"Choose {request.Min}." : $"Choose from {request.Min} to {request.Max}.";
            return Distinct(chosen) ?? (chosen.All(id => request.Options.Any(o => o.Id == id)) ? null : "Choose among the cards shown.");
        }, c => c.ChooseCardsAsync(view, request));

    public Task<IReadOnlyList<int>?> ChooseModesAsync(GameView view, ModeRequest request) =>
        Ask(view, new ModesQuestion(request), (IReadOnlyList<int>? modes) =>
        {
            if (modes is null) return request.CanCancel ? null : "Modes must be chosen.";
            return modes.Count >= request.Min && modes.Count <= request.Max && modes.Distinct().Count() == modes.Count && modes.All(request.Possible.Contains)
                ? null : "Choose among the possible modes.";
        }, c => c.ChooseModesAsync(view, request));

    public Task<int> ChooseNumberAsync(GameView view, NumberRequest request) =>
        Ask(view, new NumberQuestion(request), (int n) => n >= request.Min && n <= request.Max ? null : $"Choose a number from {request.Min} to {request.Max}.",
            c => c.ChooseNumberAsync(view, request));

    public Task<int> ChooseOptionAsync(GameView view, OptionRequest request) =>
        Ask(view, new OptionQuestion(request), (int i) => i >= 0 && i < request.Options.Count ? null : "Choose one of the options.",
            c => c.ChooseOptionAsync(view, request));
}
