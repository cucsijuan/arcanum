// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;
using Arcanum.Engine.Mana;

namespace Arcanum.Engine;

public sealed partial class Game
{
    /// <summary>"Each other creature you control enters with additional +1/+1 counters equal to …" of the entering creature's controller's permanents, and the like.</summary>
    private int ExtraEnterCounters(Card entering) =>
        OthersGivingEnterCounters(entering).Where(c => c.Definition.OthersEnterCounterKind is null or CounterKind.PlusOnePlusOne)
            .Sum(c => c.Definition.OthersEnterManaValueAbove is { } above && entering.ManaValue > above ? c.Definition.OthersEnterCountersAbove
                : Math.Max(0, Eval(c.Definition.OthersEnterWithCounters!, new EffectContext(c.Controller, c, Array.Empty<ChosenTarget>(), Array.Empty<bool>()))))
        + (!entering.IsCreature ? 0 : State.CreaturesEnterWithCountersThisTurn.Where(e => e.Player == entering.Controller && e.Turn == State.TurnNumber).Sum(e => e.Count))
        + (!entering.IsCreature ? 0 : State.CreaturesUntilNextTurn.Where(e => e.Player == entering.Controller).Sum(e => e.Counters))
        + (!entering.IsCreature ? 0 : State.GetPlayer(entering.Controller).Graveyard.Select(State.GetCard)
            .Count(g => g.Definition.GraveyardEnterBonus is { } bonus && Matches(bonus with { Controller = ControllerFilter.Any }, entering, entering.Controller, g, entering.Controller))
        // "Each creature you control enters with an additional +1/+1 counter on it for each mana from an artifact source spent to cast it."
        + State.PermanentsControlledBy(entering.Controller).Count(c => c.Definition.CountersPerArtifactManaSpent && c.HasTextAbilities) * entering.ArtifactManaSpent
        // "Other creatures you control enter with an additional +1/+1 counter for each mana from a Treasure spent to cast them."
        + (!entering.IsCreature ? 0 : State.PermanentsControlledBy(entering.Controller).Count(c => c.Id != entering.Id && c.Definition.CountersPerTreasureManaSpent && c.HasTextAbilities) * entering.TreasureManaSpent)
        // A granted bloodthirst N ("each other colorless creature you control has bloodthirst 2"): each instance on its own (702.54c).
        + (!entering.IsCreature || !State.OpponentsOf(entering.Controller).Any(o => State.GetPlayer(o).DamageTakenThisTurn > 0) ? 0
            : State.PermanentsControlledBy(entering.Controller).Where(c => c.Id != entering.Id && c.HasTextAbilities && c.Definition.OthersBloodthirst > 0
                    && (c.Definition.OthersBloodthirstFilter is not { } bf || Matches(bf with { Controller = ControllerFilter.Any }, entering, entering.Controller, c, c.Controller)))
                .Sum(c => c.Definition.OthersBloodthirst)));

    /// <summary>The permanents of the entering object's controller whose "each other … you control enters with counters" applies to it.</summary>
    private IEnumerable<Card> OthersGivingEnterCounters(Card entering) =>
        State.PermanentsControlledBy(entering.Controller).Where(c => c.Id != entering.Id && c.Definition.OthersEnterWithCounters is not null && c.HasTextAbilities
            && (entering.IsCreature || c.Definition.OthersEnterAnyType)
            && (c.Definition.OthersEnterWithCountersIf is not { } othersIf || Holds(othersIf, c.Controller, c))
            && (c.Definition.OthersEnterWithCountersFilter is not { } only || Matches(only with { Controller = ControllerFilter.Any }, entering, entering.Controller, c, c.Controller)));

    /// <summary>"… and as a Mutant in addition to its other types": the subtypes the entering permanent gets for as long as it stays.</summary>
    private void AddEnterSubtypes(Card entering)
    {
        var subtypes = OthersGivingEnterCounters(entering).SelectMany(c => c.Definition.OthersEnterAddSubtypes ?? Array.Empty<string>()).Distinct().ToList();
        if (subtypes.Count > 0)
            State.LastingEffects.Add(new UntilEndOfTurnEffect(entering.Id, entering.Version, 0, 0, Array.Empty<Keyword>()) { AddSubtypes = subtypes, Timestamp = NewTimestamp() });
    }

    /// <summary>"For each kind of counter on this, each other [filter] you control enters with a counter of that kind on it."</summary>
    private List<(CounterKind Kind, int Count)> CounterKindsFromOthers(Card entering) =>
        State.PermanentsControlledBy(entering.Controller).Where(c => c.Id != entering.Id && c.HasTextAbilities && c.Definition.OthersEnterWithCounterKindsOfThis is { } kinds
                && Matches(kinds with { Controller = ControllerFilter.Any }, entering, entering.Controller, c, c.Controller))
            .SelectMany(c => c.Counters.Where(kv => kv.Value > 0).Select(kv => (kv.Key, 1)))
            // "Face-down creatures you control enter with a flying counter on them."
            .Concat(OthersGivingEnterCounters(entering).Where(c => c.Definition.OthersEnterCounterKind is { } kind && kind != CounterKind.PlusOnePlusOne)
                .Select(c => (c.Definition.OthersEnterCounterKind!.Value, Math.Max(0, Eval(c.Definition.OthersEnterWithCounters!, new EffectContext(c.Controller, c, Array.Empty<ChosenTarget>(), Array.Empty<bool>()))))))
            .Where(k => k.Item2 > 0).ToList();

    /// <summary>Puts counters on a permanent (doubled by "twice that many counters" effects of its controller).</summary>
    /// <summary>A counter kind as players read it ("first strike", "+1/+1").</summary>
    private static string CounterName(CounterKind kind) => kind switch
    {
        CounterKind.PlusOnePlusOne => "+1/+1",
        CounterKind.MinusOneMinusOne => "-1/-1",
        CounterKind.MinusZeroMinusOne => "-0/-1",
        _ => System.Text.RegularExpressions.Regex.Replace(kind.ToString(), "(?<=[a-z])([A-Z])", " $1").ToLowerInvariant(),
    };

    /// <summary>Keyword counters and the keyword each gives (rule 122.1b).</summary>
    private static readonly (CounterKind Counter, Keyword Keyword)[] KeywordCounters =
    {
        (CounterKind.Trample, Keyword.Trample), (CounterKind.Indestructible, Keyword.Indestructible), (CounterKind.Lifelink, Keyword.Lifelink),
        (CounterKind.Shadow, Keyword.Shadow), (CounterKind.FirstStrike, Keyword.FirstStrike), (CounterKind.DoubleStrike, Keyword.DoubleStrike),
        (CounterKind.Deathtouch, Keyword.Deathtouch), (CounterKind.Flying, Keyword.Flying), (CounterKind.Haste, Keyword.Haste),
        (CounterKind.Hexproof, Keyword.Hexproof), (CounterKind.Menace, Keyword.Menace), (CounterKind.Reach, Keyword.Reach),
        (CounterKind.Vigilance, Keyword.Vigilance), (CounterKind.Decayed, Keyword.Decayed), (CounterKind.Exalted, Keyword.Exalted),
    };

    /// <summary>The keyword counters a discarded card's keywords give (flying, first strike, double strike, deathtouch, hexproof, haste,
    /// indestructible, lifelink, menace, reach, trample and vigilance).</summary>
    private static readonly (CounterKind Counter, Keyword Keyword)[] DiscardKeywordCounters =
    {
        (CounterKind.Flying, Keyword.Flying), (CounterKind.FirstStrike, Keyword.FirstStrike), (CounterKind.DoubleStrike, Keyword.DoubleStrike),
        (CounterKind.Deathtouch, Keyword.Deathtouch), (CounterKind.Hexproof, Keyword.Hexproof), (CounterKind.Haste, Keyword.Haste),
        (CounterKind.Indestructible, Keyword.Indestructible), (CounterKind.Lifelink, Keyword.Lifelink), (CounterKind.Menace, Keyword.Menace),
        (CounterKind.Reach, Keyword.Reach), (CounterKind.Trample, Keyword.Trample), (CounterKind.Vigilance, Keyword.Vigilance),
    };

    /// <summary>Whether an effect keeps counters from being put on this permanent, or given to this player, while its source remains.</summary>
    private bool CountersBannedOn(Card? card, PlayerId? player)
    {
        State.CounterBans.RemoveAll(b => State.GetCard(b.Source) is var source && (source.Version != b.SourceVersion || source.Zone != Zone.Battlefield));
        return State.CounterBans.Any(b => card is not null && b.Card == card.Id && b.CardVersion == card.Version || player is not null && b.Player == player)
            // "Players can't get counters. Counters can't be put on artifacts, creatures, enchantments, or lands."
            || (card is null || card.Zone == Zone.Battlefield && (card.IsArtifact || card.IsCreature || card.Is(CardType.Enchantment) || card.Is(CardType.Land)))
               && State.Battlefield.Select(State.GetCard).Any(c => c.HasTextAbilities && c.Definition.NoCountersOnPlayersOrMostPermanents);
    }

    /// <summary>
    /// The player can't get poison counters: "You can't get poison counters" on a permanent they control, or a ban on
    /// counters being put on them.
    /// </summary>
    private bool PoisonBanned(PlayerId player) => CountersBannedOn(null, player)
        || State.PermanentsControlledBy(player).Any(c => c.HasTextAbilities && c.Definition.YouCantGetPoisonCounters);

    /// <summary>The subject names players (a chosen player, "each opponent"), not objects.</summary>
    private static bool IsPlayerSubject(Subject subject) =>
        subject.Kind is SubjectKind.You or SubjectKind.TriggeredController or SubjectKind.EachOpponent or SubjectKind.EachPlayer or SubjectKind.PlayersWithoutMaxSpeed or SubjectKind.Target
            or SubjectKind.TriggeredPlayer or SubjectKind.OtherPlayers or SubjectKind.OtherOpponents or SubjectKind.TriggeredControllerOpponents or SubjectKind.TriggeredOwner or SubjectKind.AttackedBySource or SubjectKind.PlayersAttackedBySourceThisTurn or SubjectKind.AttackedByTriggered
            or SubjectKind.SourceOwner or SubjectKind.AttachedOwner or SubjectKind.AttachedController or SubjectKind.PlayersOtherThanSourceOwner or SubjectKind.PlayersOtherThanTargetController;

    private void PutCounters(Card card, CounterKind kind, int count, PlayerId? placedBy = null)
    {
        if (CountersAfterReplacements(card, kind, count, placedBy) is { } amount) PlaceCounters(card, kind, amount, placedBy);
    }

    /// <summary>
    /// How many counters are put on after the replacement effects that modify them ("that many plus one", "twice that many"); null
    /// when both kinds apply, since the permanent's controller then chooses their order (rule 616.1) as soon as the engine can ask
    /// (right after the current effect): the counters wait in <see cref="_pendingCounters"/>. Counters a permanent enters with
    /// are ordered as it enters instead (<see cref="OrderEnterCountersAsync"/>), so they never wait.
    /// </summary>
    private int? CountersAfterReplacements(Card card, CounterKind kind, int count, PlayerId? placedBy)
    {
        if (count <= 0 || CountersBannedOn(card, null) || card.Has(Keyword.CantHaveCounters)) return null;
        // "Creatures you control can't have -1/-1 counters put on them."
        if (kind == CounterKind.MinusOneMinusOne && card.Zone == Zone.Battlefield && card.IsCreature
            && State.PermanentsControlledBy(card.Controller).Any(p => p.HasTextAbilities && p.Definition.YourCreaturesCantHaveMinusCounters)) return null;
        int plusOnes = ExtraCounterInstances(card, kind, placedBy), doublings = CounterDoublings(card, kind, placedBy);
        int halvings = CounterHalvings(placedBy ?? card.Controller), minusOnes = MinusCounterReductions(card, kind);
        if ((plusOnes > 0 ? 1 : 0) + (doublings > 0 ? 1 : 0) + (halvings > 0 ? 1 : 0) + (minusOnes > 0 ? 1 : 0) > 1)
        {
            _pendingCounters.Add((card.Id, card.Version, kind, count, placedBy));
            return null;
        }
        return ((count + plusOnes) << doublings >> halvings) - minusOnes is > 0 and var put ? put : null;
    }

    /// <summary>
    /// Puts on a permanent the counters it enters with, before it is announced as entered: it enters with them (rules 614.1c,
    /// 122.6), so its enters triggers and their intervening "if" conditions (rule 603.4) see them. Counter replacement effects
    /// still apply. Returns what was placed, to be announced afterwards with <see cref="AnnounceEnterCounters"/>. Counters whose
    /// replacement effects need their controller to choose an order have it asked first (<see cref="OrderEnterCountersAsync"/>,
    /// the result passed as <paramref name="ordered"/>); without it (a move that can't ask) they are put right after the
    /// current effect instead (see <see cref="PutCounters"/>).
    /// </summary>
    private List<(CounterKind Kind, int Count)> PlaceEnterCounters(Card card, IReadOnlyList<(CounterKind Kind, int Count)> counters, IReadOnlyDictionary<int, int>? ordered = null)
    {
        var placed = new List<(CounterKind, int)>();
        for (int i = 0; i < counters.Count; i++)
        {
            var (kind, count) = counters[i];
            int amount;
            if (ordered is not null && ordered.TryGetValue(i, out var orderedAmount)) amount = orderedAmount;
            else if (CountersAfterReplacements(card, kind, count, card.Controller) is { } plain) amount = plain;
            else continue;
            if (amount <= 0) continue;
            card.Counters[kind] = card.CounterCount(kind) + amount;
            placed.Add((kind, amount));
        }
        return placed;
    }

    /// <summary>
    /// For a permanent entering with counters, has its controller order the "plus one" and "twice that many" replacement effects
    /// where both apply (rule 616.1), as it enters and before its counters are put on. Returns the resulting amounts, by index.
    /// </summary>
    private async Task<Dictionary<int, int>> OrderEnterCountersAsync(Card card, IReadOnlyList<(CounterKind Kind, int Count)> counters)
    {
        var ordered = new Dictionary<int, int>();
        for (int i = 0; i < counters.Count; i++)
        {
            var (kind, count) = counters[i];
            if (count > 0 && (ExtraCounterInstances(card, kind) > 0 ? 1 : 0) + (CounterDoublings(card, kind, card.Controller) > 0 ? 1 : 0) + (CounterHalvings(card.Controller) > 0 ? 1 : 0)
                + (MinusCounterReductions(card, kind) > 0 ? 1 : 0) > 1)
                ordered[i] = await OrderedCounterCountAsync(card, kind, count, card.Controller);
        }
        return ordered;
    }

    /// <summary>
    /// The number of counters after every "that many plus one" and "twice that many" effect applied once, in the order the
    /// permanent's controller chooses (rules 614.5 and 616.1).
    /// </summary>
    private async Task<int> OrderedCounterCountAsync(Card card, CounterKind kind, int count, PlayerId? placedBy)
    {
        var waiting = Enumerable.Repeat("That many plus one", ExtraCounterInstances(card, kind, placedBy)).Concat(Enumerable.Repeat("Twice that many", CounterDoublings(card, kind, placedBy)))
            .Concat(Enumerable.Repeat("Half that many, rounded down", CounterHalvings(placedBy ?? card.Controller)))
            .Concat(Enumerable.Repeat("That many minus one", MinusCounterReductions(card, kind))).ToList();
        while (waiting.Count > 0 && count > 0)
        {
            var kinds = waiting.Distinct().ToList();
            int i = kinds.Count == 1 ? 0 : await ControllerOf(card.Controller).ChooseOptionAsync(ViewFor(card.Controller),
                new OptionRequest($"{count} {CounterName(kind)} counter{(count == 1 ? "" : "s")} on {card.Name}: which replacement applies next?", card.Id, kinds, OptionKind.Other));
            Require(i >= 0 && i < kinds.Count, "Choose one of the replacement effects.");
            count = kinds[i] switch { "Twice that many" => count * 2, "That many plus one" => count + 1, "That many minus one" => count - 1, _ => count / 2 };
            waiting.Remove(kinds[i]);
        }
        return count;
    }

    /// <summary>Announces counters placed by <see cref="PlaceEnterCounters"/>.</summary>
    private void AnnounceEnterCounters(Card card, List<(CounterKind Kind, int Count)> placed)
    {
        if (placed.Count == 0) return;
        // Every counter it enters with is put on at once ("one or more counters" triggers once, learning each kind).
        _counterPlacements++;
        BeginSimultaneous();
        foreach (var (kind, amount) in placed) Emit(new CountersPlaced(card.Id, kind, amount, card.Controller) { Total = card.CounterCount(kind) });
        EndSimultaneous();
    }

    private void PlaceCounters(Card card, CounterKind kind, int count, PlayerId? placedBy)
    {
        if (kind == CounterKind.Lore && count > 0) State.LoreCounterTurns.Add((card.Id, card.Version, State.TurnNumber));
        card.Counters[kind] = card.CounterCount(kind) + count;
        _counterPlacements++;
        Emit(new CountersPlaced(card.Id, kind, count, placedBy) { Total = card.CounterCount(kind) });
    }

    /// <summary>Counter placements so far: the kinds a single placement puts on a permanent count as one event for it.</summary>
    private int _counterPlacements;
    private (Core.CardId Card, int Turn, int Placement) _lastCounterPlacement;

    /// <summary>"Twice that many" effects that apply to these counters on this permanent (each instance once).</summary>
    private int CounterDoublings(Card card, CounterKind kind, PlayerId? placedBy) =>
        Instances(card.Controller, Replacements.DoubleCounters) + (placedBy is { } by ? CountersYouPutDoublings(by) : 0)
        + State.PermanentsControlledBy(card.Controller).Count(c => c.HasTextAbilities && c.Definition.DoublesCountersOnYour is { } on
            && Matches(on with { Controller = ControllerFilter.Any }, card, card.Controller, c, card.Controller))
        + ((placedBy ?? card.Controller) == card.Controller
            ? State.PermanentsControlledBy(card.Controller).Count(c => c.HasTextAbilities && c.Definition.DoublesCountersYouPutOnYour is { } yours
                && (c.Definition.DoublesCountersYouPutKind is not { } only || only == kind)
                && Matches(yours with { Controller = ControllerFilter.Any }, card, card.Controller, c, card.Controller)) : 0)
        + (kind == CounterKind.PlusOnePlusOne && card.IsCreature ? Instances(card.Controller, Replacements.DoubleCreaturePlusOneCounters)
            + State.Battlefield.Select(State.GetCard).Count(c => c.HasTextAbilities && c.Definition.DoublesPlusOneCountersOnAnyCreature) : 0);

    /// <summary>"If you would put one or more counters on a permanent or player, put twice that many of each of those kinds of counters on that permanent or player instead."</summary>
    private int CountersYouPutDoublings(PlayerId player) =>
        State.PermanentsControlledBy(player).Count(c => c.HasTextAbilities && c.Definition.DoublesCountersYouPut);

    /// <summary>"That many plus one +1/+1 counters are put on it instead" effects that apply (Armies, Goblins and Orcs you control).</summary>
    private int ExtraCounterInstances(Card card, CounterKind kind, PlayerId? placedBy = null) =>
        State.AnyCountersPlusOneThisTurn.Count(x => x.Player == card.Controller && x.Turn == State.TurnNumber) +
        // "Until end of turn, if you would put one or more +1/+1 counters on a creature you control, put that many plus one … instead."
        (kind == CounterKind.PlusOnePlusOne && card.IsCreature && (placedBy ?? card.Controller) == card.Controller
            ? State.CountersPlusOneThisTurn.Count(x => x.Player == card.Controller && x.Turn == State.TurnNumber) : 0)
        + (kind == CounterKind.PlusOnePlusOne && card.IsCreature && (card.HasSubtype("Army") || card.HasSubtype("Goblin") || card.HasSubtype("Orc"))
            ? Instances(card.Controller, Replacements.ExtraCounterOnArmiesGoblinsOrcs) : 0)
        // "If one or more +1/+1 counters would be put on a creature you control, that many plus one +1/+1 counters are put on it instead."
        + (kind == CounterKind.PlusOnePlusOne && card.IsCreature
            ? State.PermanentsControlledBy(card.Controller).Count(c => c.HasTextAbilities && c.Definition.CreaturePlusOneCountersPlusOne) : 0)
        // The same on other kinds of permanents ("another creature you control", "a permanent you control", "an artifact or creature you control").
        // "If one or more charge counters would be put on an artifact you control, that many plus one … instead": another kind of counter.
        + State.PermanentsControlledBy(card.Controller).Count(c => c.HasTextAbilities && c.Definition.PlusOneCountersPlusOneOn is { } on
            && (c.Definition.CountersPlusOneAnyKind ? c.Definition.CountersPlusOneByAnyone || (placedBy ?? card.Controller) == c.Controller : kind == (c.Definition.CountersPlusOneKind ?? CounterKind.PlusOnePlusOne))
            && Matches(on, card, card.Controller, c, c.Controller));

    /// <summary>"If one or more -1/-1 counters would be put on a creature you control, that many -1/-1 counters minus one are put on it instead": each such permanent.</summary>
    private int MinusCounterReductions(Card card, CounterKind kind) =>
        kind == CounterKind.MinusOneMinusOne && card.IsCreature
            ? State.PermanentsControlledBy(card.Controller).Count(c => c.HasTextAbilities && c.Definition.YourCreaturesMinusCountersMinusOne) : 0;

    /// <summary>Counters waiting for their controller to order the replacement effects that modify them.</summary>
    private readonly List<(CardId Card, int Version, CounterKind Kind, int Count, PlayerId? PlacedBy)> _pendingCounters = new();

    /// <summary>Puts the waiting counters, each replacement effect applied once in the order the permanent's controller chooses.</summary>
    private async Task ResolvePendingCountersAsync()
    {
        await GainPendingLifeAsync();
        while (_pendingCounters.Count > 0)
        {
            var (id, version, kind, count, placedBy) = _pendingCounters[0];
            _pendingCounters.RemoveAt(0);
            var card = State.GetCard(id);
            if (card.Zone != Zone.Battlefield || card.Version != version) continue;
            if (await OrderedCounterCountAsync(card, kind, count, placedBy) is > 0 and var put) PlaceCounters(card, kind, put, placedBy);
        }
    }

    /// <summary>How many permanents with this replacement effect a player controls (each one applies, rule 616).</summary>
    /// <summary>
    /// "If an opponent would mill one or more cards, they mill that many plus four / twice that many instead": each instance applies once;
    /// with both kinds, the milling player chooses the order (rule 616.1).
    /// </summary>
    private async Task<int> MillReplacementsAsync(PlayerId player, int count)
    {
        int plusFour = State.OpponentsOf(player).Sum(o => Instances(o, Replacements.OpponentsMillFourMore));
        int twice = State.OpponentsOf(player).Sum(o => State.PermanentsControlledBy(o).Count(p => p.HasTextAbilities && p.Definition.OpponentsMillTwice));
        while (plusFour > 0 || twice > 0)
        {
            bool doubleNext = plusFour == 0 || twice > 0 && await ControllerOf(player).ChooseOptionAsync(ViewFor(player), new OptionRequest(
                $"You would mill {count} cards: apply which replacement first?", null,
                new[] { $"Mill four more ({count + 4})", $"Mill twice that many ({count * 2})" }, OptionKind.Other)) == 1;
            if (doubleNext) { count *= 2; twice--; }
            else { count += 4; plusFour--; }
        }
        return count;
    }

    private int Instances(PlayerId player, Replacements replacement) =>
        State.PermanentsControlledBy(player).Count(c => (c.Replaces & replacement) != 0);

    /// <summary>Whether a player controls a permanent with this replacement effect.</summary>
    private bool Has(PlayerId player, Replacements replacement) =>
        State.PermanentsControlledBy(player).Any(c => (c.Replaces & replacement) != 0)
        || State.Emblems.Select(State.GetCard).Any(e => e.Owner == player && (e.Replaces & replacement) != 0);

    /// <summary>
    /// "Artifacts and lands enter tapped" (any player's permanent saying so) and "Artifacts and creatures your opponents
    /// control enter tapped", for a permanent entering under <paramref name="controller"/>'s control.
    /// </summary>
    private bool EntersTappedByOtherPermanents(CardId id, PlayerId controller, bool artifact, bool creature, bool land) =>
        State.Battlefield.Select(State.GetCard).Any(c => c.Id != id && c.HasTextAbilities
            && ((c.Definition.ArtifactsAndLandsEnterTapped && (artifact || land))
                || (c.Definition.EnchantedPlayersCreaturesEnterTapped && creature && c.AttachedPlayer == controller)
                || (c.Definition.NonbasicLandsEnterTapped && land && (State.GetCard(id).Supertypes & Cards.Supertype.Basic) == 0)
                || (c.Definition.OpponentsNonbasicLandsEnterTapped && land && (State.GetCard(id).Supertypes & Cards.Supertype.Basic) == 0
                    && State.OpponentsOf(c.Controller).Contains(controller))
                || (c.Definition.OpponentsArtifactsAndCreaturesEnterTapped && (artifact || creature)
                    && State.OpponentsOf(c.Controller).Contains(controller))
                || (c.Definition.OpponentsPermanentsEnterTapped is { } tappedOnes && State.OpponentsOf(c.Controller).Contains(controller) && State.Cards.TryGetValue(id, out var enteringOne)
                    && Matches(tappedOnes with { Controller = ControllerFilter.Any }, enteringOne, controller, c, c.Controller))
                || (c.Definition.OpponentsArtifactsEnterTapped && artifact && State.OpponentsOf(c.Controller).Contains(controller))));

    private bool OpponentsCreaturesEnterTapped(PlayerId controller) =>
        State.OpponentsOf(controller).Any(o => Has(o, Replacements.OpponentsCreaturesEnterTapped));
}
