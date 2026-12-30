// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;

namespace Arcanum.Engine;

public sealed partial class Game
{
    private enum ZoneReplacementKind
    {
        /// <summary>"If it would die this turn, exile it instead."</summary>
        ExileIfDies,
        /// <summary>An opponent's "if a card would be put into an opponent's graveyard from anywhere, instead exile it with a void counter on it".</summary>
        ExiledWithVoidCounter,
        /// <summary>"If a nontoken creature an opponent controls would die, exile that card with a [kind] counter on it instead."</summary>
        ExiledWithCounter,
        /// <summary>"… exile it instead. Return it to the battlefield under its owner's control at the beginning of the next end step."</summary>
        ExiledUntilEndStep,
        /// <summary>The card's own "if it would be put into a graveyard from anywhere, shuffle it into its owner's library instead".</summary>
        ShuffleIntoLibrary,
        /// <summary>"If a creature an opponent controls would die, exile it instead" (<see cref="ZoneReplacement.By"/>).</summary>
        ExiledByOpponentsPermanent,
        /// <summary>A spell cast with "if it would be put into a graveyard, exile it instead".</summary>
        ExileInsteadOfGraveyard,
        /// <summary>A spell cast with "if that spell would be put into a graveyard, put it on the bottom of its owner's library instead".</summary>
        BottomInsteadOfGraveyard,
        /// <summary>A permanent that exiles instants and sorceries that would be put into a graveyard.</summary>
        ExileInstantsAndSorceries,
        /// <summary>"If a card or token would be put into a graveyard from anywhere, exile it instead" (<see cref="ZoneReplacement.By"/>).</summary>
        ExileAllInsteadOfGraveyard,
        /// <summary>A commander that would be put into a hand or library may go to the command zone instead (903.9b).</summary>
        CommandZone,
        /// <summary>The card's own "if a spell or ability an opponent controls causes you to discard it, put it onto the battlefield instead".</summary>
        OntoBattlefieldInsteadOfDiscard,
        /// <summary>"If it would leave the battlefield, exile it instead of putting it anywhere else" (a permanent put there by such an effect).</summary>
        ExileIfLeaves,
        /// <summary>"If a nontoken creature would enter the battlefield and it wasn't cast, exile it instead" (until end of turn).</summary>
        ExileUncastEntering,
        /// <summary>The creature's own "if this creature would die, exile it instead".</summary>
        ExileInsteadOfDying,
        /// <summary>A permanent with a finality counter that would be put into a graveyard from the battlefield is exiled instead (rule 122.1h).</summary>
        Finality,
        /// <summary>An opponent's "if a card would be put into an opponent's graveyard from anywhere, exile it instead" (<see cref="ZoneReplacement.By"/>; linked to it with <see cref="Cards.ExtraRules.OpponentsCardsExiledWithThis"/>).</summary>
        ExiledInsteadOfOpponentsGraveyard,
        /// <summary>Madness (rule 702.35a): a discarded card with madness is exiled instead of put into its owner's graveyard.</summary>
        Madness,
        /// <summary>A countered spell put onto the battlefield under the countering spell's controller's control instead of into its owner's graveyard.</summary>
        BattlefieldInsteadOfGraveyard,
        /// <summary>"If a spell or ability an opponent controls causes you to discard a card, you may reveal that card and put it on top of your library instead" (<see cref="ZoneReplacement.By"/>).</summary>
        TopOfLibraryInsteadOfDiscard,
        /// <summary>The creature's own "if this creature would die, put it on the bottom of its owner's library instead".</summary>
        LibraryBottomInsteadOfDying,
        /// <summary>The permanent's own "if this would be put into a graveyard from the battlefield, instead exile it and take an extra turn after this one".</summary>
        ExileForExtraTurn,
    }

    /// <summary>One replacement effect that would modify where a card goes (rule 614.1a).</summary>
    private readonly record struct ZoneReplacement(ZoneReplacementKind Kind, Card? By = null)
    {
        /// <summary>The owner's own permanent exiles what would go to their graveyard ("if a card or token would be put into your graveyard").</summary>
        public bool YoursToExile { get; init; }

        /// <summary>For <see cref="ZoneReplacementKind.Madness"/>: what the card may then be cast for.</summary>
        public Mana.ManaCost? MadnessCost { get; init; }

        /// <summary>The affected player may decline it ("may put it into the command zone instead").</summary>
        public bool Optional => Kind is ZoneReplacementKind.CommandZone or ZoneReplacementKind.TopOfLibraryInsteadOfDiscard;
    }

    /// <summary>Where a card goes once every replacement effect that modifies its zone change has been applied.</summary>
    private sealed record MovePlan(Zone To, bool Shuffle, IReadOnlyList<ZoneReplacement> Applied)
    {
        /// <summary>For a merged permanent leaving the battlefield: where each card that represents it goes, in the order chosen for them (rule 731.3).</summary>
        public IReadOnlyList<PartMove>? Parts { get; init; }
    }

    /// <summary>Linked exiles leaving exile now that go back to a hand, not the battlefield (cards exiled from a hand).</summary>
    private readonly HashSet<CardId> _linkedReturnToHand = new();

    /// <summary>Moves already decided (as the card moves, or ahead for cards leaving at the same time), by card and version: the requested zone and the plan.</summary>
    private readonly Dictionary<(CardId Card, int Version), (Zone Requested, MovePlan Plan)> _movePlans = new();

    /// <summary>
    /// The replacement effects that would apply to the card going from one zone to another, except those already applied (rule 614.5).
    /// <paramref name="discardedByOpponent"/>: the move is a discard that a spell or ability an opponent of the card's owner controls caused.
    /// </summary>
    private List<ZoneReplacement> ZoneReplacements(Card card, Zone from, Zone to, IReadOnlyList<ZoneReplacement> applied, bool discardedByOpponent = false,
        bool transformed = false, PlayerId? enteringController = null, bool discarded = false)
    {
        var list = new List<ZoneReplacement>();
        if (from == Zone.Battlefield && to != Zone.Exile && State.ExileIfLeaves.Contains((card.Id, card.Version))) list.Add(new(ZoneReplacementKind.ExileIfLeaves));
        if (to is Zone.Hand or Zone.Library && from != to && Config.Commander is not null && card.IsCommander && card.Merged is null) // of a merged permanent, only the commander may (PlanPartsAsync)
            list.Add(new(ZoneReplacementKind.CommandZone));
        // "… put it on top of your library instead of putting it anywhere else" (a permanent the discarding player controls).
        if (discardedByOpponent && from == Zone.Hand && to != Zone.Library)
            list.AddRange(State.PermanentsControlledBy(card.Owner).Where(c => c.HasTextAbilities && c.Definition.TopOfLibraryIfOpponentMakesYouDiscard)
                .Select(c => new ZoneReplacement(ZoneReplacementKind.TopOfLibraryInsteadOfDiscard, c)));
        if (to == Zone.Graveyard)
        {
            if (from == Zone.Battlefield && (State.ExileIfDies.Contains((card.Id, card.Version))
                                             || (card.IsCreature && State.OpponentsCreaturesExileIfDie.Any(p => State.OpponentsOf(p).Contains(card.Controller)))
                                             || (card.IsCreature && State.AllCreaturesExileIfDieTurn == State.TurnNumber)))
                list.Add(new(ZoneReplacementKind.ExileIfDies));
            if (from == Zone.Battlefield && card.IsCreature && ((card.Replaces & Cards.Replacements.ExileInsteadOfDying) != 0 || card.Has(Cards.Keyword.ExiledInsteadOfDying)))
                list.Add(new(ZoneReplacementKind.ExileInsteadOfDying));
            if (from == Zone.Battlefield && card.IsCreature && card.HasTextAbilities && card.Definition.LibraryBottomInsteadOfDying)
                list.Add(new(ZoneReplacementKind.LibraryBottomInsteadOfDying));
            if (from == Zone.Battlefield && card.HasTextAbilities && card.Definition.ExiledForExtraTurnInsteadOfGraveyard)
                list.Add(new(ZoneReplacementKind.ExileForExtraTurn));
            if (from == Zone.Battlefield && card.CounterCount(Abilities.CounterKind.Finality) > 0) list.Add(new(ZoneReplacementKind.Finality));
            if ((card.Replaces & Cards.Replacements.ShuffleIntoLibraryInsteadOfGraveyard) != 0) list.Add(new(ZoneReplacementKind.ShuffleIntoLibrary));
            if (discarded && from == Zone.Hand)
            {
                if (card.Definition.Madness is { } ownMadness && card.HasTextAbilities) list.Add(new(ZoneReplacementKind.Madness) { MadnessCost = ownMadness });
                // "Each Vampire creature card you own that isn't on the battlefield has madness. The madness cost is equal to its mana cost."
                foreach (var granter in State.PermanentsControlledBy(card.Owner).Where(p => p.HasTextAbilities && p.Definition.OffBattlefieldMadness is not null))
                    if (Matches(granter.Definition.OffBattlefieldMadness! with { Controller = Abilities.ControllerFilter.Any }, card, card.Owner, granter, granter.Controller)
                        && list.All(r => !card.Definition.ManaCost.Equals(r.MadnessCost)))
                        list.Add(new(ZoneReplacementKind.Madness, granter) { MadnessCost = card.Definition.ManaCost });
            }
            if (discardedByOpponent && from == Zone.Hand && card.Definition.OntoBattlefieldIfOpponentMakesYouDiscard)
                list.Add(new(ZoneReplacementKind.OntoBattlefieldInsteadOfDiscard));
            if (from == Zone.Battlefield && card.IsCreature)
                list.AddRange(State.Battlefield.Select(State.GetCard)
                    .Where(c => c.Controller != card.Controller && ((c.Replaces & Cards.Replacements.OpponentsCreaturesExiledInsteadOfDying) != 0
                        || c.HasTextAbilities && c.Definition.ExilesOpponentsDying && State.OpponentsOf(c.Controller).Contains(card.Controller)
                        || (!card.Definition.IsToken && (c.Replaces & (Cards.Replacements.OpponentsNontokenCreaturesExiledInsteadOfDying | Cards.Replacements.OpponentsNontokenCreaturesExiledGainTwoLife)) != 0)))
                    .Select(c => new ZoneReplacement(ZoneReplacementKind.ExiledByOpponentsPermanent, c)));
            // "If a [Warlock] you control would die, exile it instead."
            if (from == Zone.Battlefield)
                list.AddRange(State.PermanentsControlledBy(card.Controller).Where(c => c.HasTextAbilities && c.Definition.ExilesYourDying is { } yours
                        && Matches(yours with { Controller = Abilities.ControllerFilter.Any }, card, card.Controller, c, c.Controller))
                    .Select(c => new ZoneReplacement(ZoneReplacementKind.ExiledByOpponentsPermanent, c) { YoursToExile = true }));
            if (from == Zone.Battlefield && State.DyingPermanentsReturn.Any(d => d.Controller == card.Controller && d.Turn == State.TurnNumber)) list.Add(new(ZoneReplacementKind.ExiledUntilEndStep));
            if (from == Zone.Battlefield && card.IsCreature && !card.Definition.IsToken)
                list.AddRange(State.Battlefield.Select(State.GetCard)
                    .Where(c => c.HasTextAbilities && c.Definition.OpponentsNontokenCreaturesExiledWithCounter is not null && State.OpponentsOf(c.Controller).Contains(card.Controller))
                    .Select(c => new ZoneReplacement(ZoneReplacementKind.ExiledWithCounter, c)));
            if (card.Definition.ThisExiledInsteadOfGraveyard && (from != Zone.Battlefield || card.HasTextAbilities)) list.Add(new(ZoneReplacementKind.ExileInsteadOfGraveyard));
            if (State.ExileInsteadOfGraveyard.Contains((card.Id, card.Version))) list.Add(new(ZoneReplacementKind.ExileInsteadOfGraveyard));
            if (State.BattlefieldInsteadOfGraveyard.ContainsKey((card.Id, card.Version))) list.Add(new(ZoneReplacementKind.BattlefieldInsteadOfGraveyard));
            if (State.BottomInsteadOfGraveyard.Contains((card.Id, card.Version))) list.Add(new(ZoneReplacementKind.BottomInsteadOfGraveyard));
            if (!card.Definition.IsToken) list.AddRange(AboutCardsGoingToGraveyard(card.Owner, from, card.Controller));
            if (PermanentsAndEmblemsOf(card.Owner).FirstOrDefault(c => (c.Replaces & Cards.Replacements.ExileInsteadOfYourGraveyard) != 0) is { } eld)
                list.Add(new(ZoneReplacementKind.ExiledByOpponentsPermanent, eld) { YoursToExile = true });
            // "If a card that has a cycling ability would be put into your graveyard from anywhere and it wasn't cycled, exile it instead."
            if (!card.Definition.IsToken && _cycled != card.Id && HasCycling(card))
                list.AddRange(State.PermanentsControlledBy(card.Owner).Where(c => c.HasTextAbilities && c.Definition.YourCyclingCardsExiledUnlessCycled)
                    .Select(c => new ZoneReplacement(ZoneReplacementKind.ExileAllInsteadOfGraveyard, c)));
            if ((card.Is(Cards.CardType.Instant) || card.Is(Cards.CardType.Sorcery))
                && State.Battlefield.Any(b => (State.GetCard(b).Replaces & Cards.Replacements.ExileInstantsAndSorceries) != 0))
                list.Add(new(ZoneReplacementKind.ExileInstantsAndSorceries));
            if (State.Battlefield.Select(State.GetCard).FirstOrDefault(c => c.HasTextAbilities && c.Definition.AllExiledInsteadOfGraveyard) is { } restInPeace)
                list.Add(new ZoneReplacement(ZoneReplacementKind.ExileAllInsteadOfGraveyard, restInPeace));
            list.AddRange(State.Battlefield.Select(State.GetCard)
                .Where(c => c.HasTextAbilities && c.Definition.ExiledInsteadOfGraveyard is { } only && Matches(only, card, card.Controller, c, c.Controller))
                .Select(c => new ZoneReplacement(ZoneReplacementKind.ExileAllInsteadOfGraveyard, c)));
        }
        // A card entering the battlefield from anywhere but the stack wasn't cast (rule 601.2a puts a spell on the stack first);
        // nor was a copy of a permanent spell (rule 707.12) resolving from the stack.
        // Whether it is "a creature" is decided as it would exist on the battlefield (rule 614.12): its back face if it enters
        // transformed, with the type-changing effects that would apply to it there.
        if (to == Zone.Battlefield && from != Zone.Battlefield && !(from == Zone.Stack && card.WasCast) && UncastEnteringExiled().Any(r =>
                WouldEnterMatching(card, transformed, enteringController ?? card.Owner, r.Filter with { Controller = Abilities.ControllerFilter.Any }, r.Controller)))
            list.Add(new(ZoneReplacementKind.ExileUncastEntering));
        // A replacement effect gets only one opportunity to affect an event (rule 614.5).
        list.RemoveAll(applied.Contains);
        return list;
    }

    /// <summary>The replacement effects about a card (not a token or a copy of a spell) going to the graveyard of an opponent of a permanent's controller.</summary>
    private IEnumerable<ZoneReplacement> AboutCardsGoingToGraveyard(PlayerId owner, Zone from, PlayerId lastController)
    {
        foreach (var c in State.Battlefield.Select(State.GetCard))
            if (c.HasTextAbilities && c.Definition.OpponentsCardsExiledWithVoidCounter && State.OpponentsOf(c.Controller).Contains(owner))
                yield return new ZoneReplacement(ZoneReplacementKind.ExiledWithVoidCounter, c);
        // "If a card [you didn't control] would be put into an opponent's graveyard from anywhere, exile it instead."
        foreach (var c in State.Battlefield.Select(State.GetCard))
            if (c.HasTextAbilities && State.OpponentsOf(c.Controller).Contains(owner)
                && ((c.Definition.ExtraRules & Cards.ExtraRules.OpponentsCardsExiledInsteadOfGraveyard) != 0
                    || ((c.Definition.ExtraRules & Cards.ExtraRules.OpponentsCardsExiledWithThis) != 0 && (from is Zone.Battlefield or Zone.Stack ? lastController : owner) != c.Controller)))
                yield return new ZoneReplacement(ZoneReplacementKind.ExiledInsteadOfOpponentsGraveyard, c);
    }

    private static Zone Destination(ZoneReplacement replacement) => replacement.Kind switch
    {
        ZoneReplacementKind.ShuffleIntoLibrary or ZoneReplacementKind.BottomInsteadOfGraveyard or ZoneReplacementKind.TopOfLibraryInsteadOfDiscard
            or ZoneReplacementKind.LibraryBottomInsteadOfDying => Zone.Library,
        ZoneReplacementKind.CommandZone => Zone.Command,
        ZoneReplacementKind.OntoBattlefieldInsteadOfDiscard or ZoneReplacementKind.BattlefieldInsteadOfGraveyard => Zone.Battlefield,
        _ => Zone.Exile,
    };

    private string Describe(ZoneReplacement replacement, Card card) => replacement.Kind switch
    {
        ZoneReplacementKind.ExileIfDies => "Exile it (it would die this turn)",
        ZoneReplacementKind.ExileIfLeaves => "Exile it instead (it would leave the battlefield)",
        ZoneReplacementKind.ExiledWithVoidCounter => $"Exile it with a void counter ({replacement.By!.Name}, {State.GetPlayer(replacement.By.Controller).Name})",
        ZoneReplacementKind.ExiledUntilEndStep => "Exile it and return it at the beginning of the next end step",
        ZoneReplacementKind.ExiledWithCounter => $"Exile it with {(CounterName(replacement.By!.Definition.OpponentsNontokenCreaturesExiledWithCounter!.Value) is var counterName && "aeiou".Contains(counterName[0]) ? "an" : "a")} {counterName} counter ({replacement.By.Name}, {State.GetPlayer(replacement.By.Controller).Name})",
        ZoneReplacementKind.ShuffleIntoLibrary => $"Shuffle it into its owner's library ({card.Name})",
        ZoneReplacementKind.ExiledByOpponentsPermanent when replacement.YoursToExile => $"Exile it ({replacement.By!.Name})",
        ZoneReplacementKind.ExiledByOpponentsPermanent => $"Exile it ({replacement.By!.Name}, {State.GetPlayer(replacement.By.Controller).Name})",
        ZoneReplacementKind.ExileInsteadOfGraveyard => "Exile it (the effect it was cast with)",
        ZoneReplacementKind.BottomInsteadOfGraveyard => "Put it on the bottom of its owner's library (the effect it was cast with)",
        ZoneReplacementKind.ExileInstantsAndSorceries => "Exile it (instants and sorceries are exiled)",
        ZoneReplacementKind.ExileAllInsteadOfGraveyard => $"Exile it ({replacement.By?.Name ?? "cards going to a graveyard are exiled"})",
        ZoneReplacementKind.OntoBattlefieldInsteadOfDiscard => $"Put it onto the battlefield ({card.Name}: an opponent made you discard it)",
        ZoneReplacementKind.ExileUncastEntering => "Exile it (it would enter the battlefield without being cast)",
        ZoneReplacementKind.ExileInsteadOfDying => $"Exile it ({card.Name} would die)",
        ZoneReplacementKind.LibraryBottomInsteadOfDying => $"Put it on the bottom of its owner's library ({card.Name} would die)",
        ZoneReplacementKind.ExileForExtraTurn => $"Exile it and take an extra turn ({card.Name})",
        ZoneReplacementKind.Finality => $"Exile it ({card.Name} has a finality counter)",
        ZoneReplacementKind.ExiledInsteadOfOpponentsGraveyard => $"Exile it ({replacement.By!.Name}, {State.GetPlayer(replacement.By.Controller).Name})",
        ZoneReplacementKind.Madness => $"Exile it (madness: {card.Name} may then be cast for {replacement.MadnessCost})",
        ZoneReplacementKind.BattlefieldInsteadOfGraveyard => "Put it onto the battlefield (the spell that countered it)",
        ZoneReplacementKind.TopOfLibraryInsteadOfDiscard => $"Reveal it and put it on top of your library ({replacement.By!.Name})",
        _ => "Put it into the command zone",
    };

    /// <summary>
    /// Applies the replacement effects that modify where a card goes (rule 616.1): while any apply, the affected object's
    /// controller (its owner if it has none) chooses one, applies it, and the rest are checked again against the modified
    /// event, so one about the new destination may then apply (616.1e). An optional one ("may … instead") can be declined.
    /// Without <paramref name="canAsk"/> the move must need no choice; it then completes synchronously.
    /// </summary>
    private async Task<MovePlan> PlanMoveAsync(Card card, Zone to, bool canAsk = true, bool discardedByOpponent = false, bool transformed = false,
        PlayerId? enteringController = null, bool discarded = false)
    {
        var from = card.Zone;
        var chooser = from is Zone.Battlefield or Zone.Stack ? card.Controller : card.Owner;
        var applied = new List<ZoneReplacement>();
        var declined = new List<ZoneReplacement>();
        bool shuffle = false;
        while (ZoneReplacements(card, from, to, applied.Concat(declined).ToList(), discardedByOpponent, transformed, enteringController, discarded) is { Count: > 0 } options)
        {
            ZoneReplacement? pick = options[0];
            if (options.Count > 1 || options[0].Optional)
            {
                if (!canAsk) throw new InvalidOperationException($"Moving {card.Name} to {to} needs a replacement choice: move it with MoveCardAsync.");
                var zoneName = to.ToString().ToLowerInvariant();
                if (options.Count == 1)
                {
                    var request = new Players.YesNoRequest(options[0].Kind == ZoneReplacementKind.CommandZone
                        ? $"Put {card.Name} into the command zone instead of your {zoneName}?" : $"{Describe(options[0], card)} instead of putting it into your {zoneName}?", card.Id);
                    if (!await ControllerOf(chooser).ChooseYesNoAsync(ViewFor(chooser), request)) pick = null;
                }
                else
                {
                    var labels = options.Select(o => Describe(o, card)).ToList();
                    // Not applying any is possible only when every one left is optional.
                    if (options.All(o => o.Optional)) labels.Add($"Put it into the {zoneName}");
                    int index = await ControllerOf(chooser).ChooseOptionAsync(ViewFor(chooser), new Players.OptionRequest(
                        $"{card.Name} would be put into the {zoneName}: choose which replacement applies", card.Id, labels, Players.OptionKind.Other));
                    Require(index >= 0 && index < labels.Count, "Choose one of the listed replacements.");
                    pick = index < options.Count ? options[index] : null;
                }
            }
            if (pick is not { } chosen)
            {
                declined.AddRange(options.Where(o => o.Optional));
                continue;
            }
            applied.Add(chosen);
            to = Destination(chosen);
            if (chosen.Kind == ZoneReplacementKind.TopOfLibraryInsteadOfDiscard) Emit(new CardsRevealed(card.Owner, new[] { card.Id }));
            if (chosen.Kind == ZoneReplacementKind.ShuffleIntoLibrary) shuffle = true;
        }
        return new MovePlan(to, shuffle, applied) { Parts = card.Merged is not null && from == Zone.Battlefield ? await PlanPartsAsync(card, to, shuffle || _shuffledAfterMove, canAsk) : null };
    }

    /// <summary>
    /// Decides how each of these cards moves before any of them does, for cards that leave at the same time (rule 704.3):
    /// the choices among replacement effects are made as the event happens.
    /// </summary>
    private async Task PlanMovesAsync(IEnumerable<CardId> ids, Zone to)
    {
        foreach (var id in ids.ToList())
        {
            var card = State.GetCard(id);
            _movePlans[(id, card.Version)] = (to, await PlanMoveAsync(card, to));
        }
    }

    /// <summary>The impending spell resolving now: it enters with its impending counters (rule 702.176a).</summary>
    private CardId? _enteringImpended;

    /// <summary>The spell resolving now whose offspring cost was paid (rule 702.175a).</summary>
    private CardId? _enteringOffspring;

    /// <summary>The spell resolving now that was cast for its evoke cost (rule 702.74a).</summary>
    private CardId? _enteringEvoked;
    private CardId? _enteringEscaped;
    private CardId? _enteringProwled;

    /// <summary>The permanent spell that is resolving: what the permanent it becomes keeps of how it was cast.</summary>
    private SpellOnStack? _enteringSpell;
    /// <summary>The kicker costs paid for the permanent spell now resolving (<see cref="Card.KickedWith"/>).</summary>
    private (CardId Card, int With)? _enteringKickedWith;
    /// <summary>The spell resolving now that was cast using web-slinging (rule 702.188a).</summary>
    private CardId? _enteringWebSlung;
    /// <summary>The total mana value of the permanents just returned to hand to pay a cost (web-slinging's returned creature).</summary>
    private int _lastReturnedForCostManaValue;
    private CardId? _enteringSneaked;

    /// <summary>A card being put onto the battlefield face down (a manifest): face down as it enters (rule 701.40a, 708.3).</summary>
    private CardId? _enteringFaceDown;

    /// <summary>The characteristics the card entering face down has, if not a 2/2 creature ("it's a Forest land").</summary>
    private Cards.CardDefinition? _enteringFaceDownAs;

    /// <summary>The compleated spell resolving now and how many fewer loyalty counters it enters with (rule 702.150a).</summary>
    private (CardId Card, int Fewer)? _enteringFewerLoyalty;

    /// <summary>An Aura spell that enchants a player, entering attached to that player (rule 303.4f).</summary>
    private (CardId Card, PlayerId Player)? _enteringAttachedPlayer;

    /// <summary>The source of the "put onto the battlefield" effect now resolving (see <see cref="Card.PutOntoBattlefieldBy"/>).</summary>
    private CardId? _puttingOntoBattlefieldBy;

    /// <summary>The X of the permanent spell now entering the battlefield; any other permanent enters with X = 0 (rule 107.3m).</summary>
    private (CardId Card, int X)? _enteringCastX;

    /// <summary>Moves a card, asking for the choices its zone-change replacement effects need (rule 616.1).</summary>
    /// <param name="transformed">"Put onto the battlefield transformed": a double-faced card enters with its back face up (rule 712.14a).</param>
    private async Task MoveCardAsync(CardId id, Zone to, bool toBottom = false, PlayerId? controller = null, CardId? attachTo = null, bool kicked = false,
        bool castFromHand = false, bool wasCast = false, int timesKicked = 0, int squadPaid = 0, bool tapped = false, bool faceDown = false, bool transformed = false,
        IReadOnlyList<(Abilities.CounterKind Kind, int Count)>? withCounters = null)
    {
        var card = State.GetCard(id);
        if (card.CeasedToExist) return; // a token that left the battlefield stays where it is (rule 111.8)
        // "While an opponent is searching their library, they exile each card they find": playable by the controlling opponent.
        if (_searchControl is { } searching && card.Zone == Zone.Library && card.Owner == searching.Searcher && to != Zone.Library && to != Zone.Exile)
        {
            await MoveCardAsync(id, Zone.Exile);
            if (card.Zone == Zone.Exile)
                State.PlayableFromExile.Add(new PlayableFromExile(id, card.Version, searching.Agent, int.MaxValue) { AnyManaType = true, AnyColorOnly = true, MadeOnTurn = State.TurnNumber });
            return;
        }
        transformed &= to == Zone.Battlefield && card.Zone != Zone.Battlefield && card.IsDoubleFaced;
        transformed |= to == Zone.Battlefield && card.Zone != Zone.Battlefield && !faceDown && _enteringFaceDown != id && EntersNightSide(card);
        // A modal double-faced card put onto the battlefield other than as a resolving spell enters with its front face up, and
        // stays where it is when that face isn't a permanent card (rule 712.14b).
        if (to == Zone.Battlefield && card.Zone is not (Zone.Battlefield or Zone.Stack) && card.PrintedDefinition.IsModalDoubleFaced
            && !Cards.CardTypeExtensions.IsPermanent((transformed && card.PrintedDefinition.BackFace is { } upFace ? upFace : card.PrintedDefinition).Types))
            return;
        // "Creature cards in graveyards and libraries can't enter the battlefield": it stays where it is.
        if (to == Zone.Battlefield && card.Zone is Zone.Graveyard or Zone.Library && card.PrintedDefinition.Is(Cards.CardType.Creature)
            && State.Battlefield.Select(State.GetCard).Any(c => c.HasTextAbilities && c.Definition.CreatureCardsInGraveyardsAndLibrariesCantEnter))
            return;
        // "Nonland permanent cards in graveyards and libraries can't enter the battlefield."
        if (to == Zone.Battlefield && card.Zone is Zone.Graveyard or Zone.Library && !card.PrintedDefinition.Is(Cards.CardType.Land) && Cards.CardTypeExtensions.IsPermanent(card.PrintedDefinition.Types)
            && State.Battlefield.Select(State.GetCard).Any(c => c.HasTextAbilities && c.Definition.NonlandPermanentCardsInGraveyardsAndLibrariesCantEnter))
            return;
        // "They enter under your control instead": before anything else that changes how it enters (rule 616.1b).
        if (to == Zone.Battlefield && card.Zone != Zone.Battlefield && State.EnterUnderYourControl.Count > 0)
            controller = await EnteringControllerAsync(card, transformed, controller ?? card.Owner);
        // "This enters under the control of an opponent of your choice" (rule 616.1b, too).
        if (to == Zone.Battlefield && card.Zone != Zone.Battlefield && _enteringFaceDown != id && EnteringFace(card, transformed).Precincts is { EntersUnderOpponentsControl: true }
            && await ChooseOpponentAsync(controller ?? card.Owner, card, $"{card.Name}: choose the opponent who controls it") is { } givenTo)
            controller = givenTo;
        // If something exiles it instead of letting it enter, it makes none of the choices for entering (rule 614.1).
        if (to == Zone.Battlefield && card.Zone != Zone.Battlefield && UncastEnteringExiled().Any())
            _movePlans[(id, card.Version)] = (to, await PlanMoveAsync(card, to, transformed: transformed, enteringController: controller));
        if (to == Zone.Battlefield && card.Zone != Zone.Battlefield
            && !(_movePlans.TryGetValue((id, card.Version), out var early) && early.Requested == to && early.Plan.To != Zone.Battlefield))
        {
            var newController = controller ?? card.Owner;
            // "You may have this creature enter as a copy of …": chosen as it enters, so it enters with the copy's characteristics.
            // A card entering face down has no such ability (rule 708.2a).
            if (_enteringFaceDown != id && await ChooseCopyAsync(card, newController, transformed) is { } copied) _pendingCopies[(id, card.Version)] = copied;
            if (await EnterAsYourMoldAsync(card, _pendingCopies.GetValueOrDefault((id, card.Version)) ?? EnteringFace(card, transformed), newController, _enteringFaceDown == id) is { } molded)
                _pendingCopies[(id, card.Version)] = molded;
            // Its other "as this enters" abilities are those it has as that copy.
            var asEntering = _pendingCopies.GetValueOrDefault((id, card.Version)) ?? EnteringFace(card, transformed);
            // "As this enters, you get an emblem with 'you may play cards exiled with this …'."
            if (asEntering.EntersEmblem is { } emblem && _enteringFaceDown != id) GivePlayExiledEmblem(newController, card, emblem.Name, emblem.Text, card.Version + 1);
            if (_pendingCopyCounters.Remove((id, card.Version), out int copyCounters))
                withCounters = (withCounters ?? Array.Empty<(Abilities.CounterKind, int)>()).Append((Abilities.CounterKind.PlusOnePlusOne, copyCounters)).ToList();
            if (_pendingCopyCounterKinds.Remove((id, card.Version), out var copiedKinds))
                withCounters = (withCounters ?? Array.Empty<(Abilities.CounterKind, int)>()).Concat(copiedKinds).ToList();
            // "As this enters, exile up to X creature cards from your graveyard. It enters with three +1/+1 counters for each one" (rule 614.1c).
            // "As this enters, exile a creature card from a graveyard" (imprint): exactly one, from any graveyard.
            bool exileOneFromYours = asEntering.AsEntersExileOneFromYourGraveyard;
            bool exileOne = asEntering.AsEntersExileOneFromAnyGraveyard || exileOneFromYours;
            if (asEntering.AsEntersExileFromGraveyard is { } asEntersExile
                && (exileOne ? 1 : asEntering.AsEntersExileAnyNumber ? int.MaxValue : _enteringCastX is { } enteringX && enteringX.Card == id ? enteringX.X : 0) is var exileUpTo and > 0)
            {
                var exilable = (exileOne && !exileOneFromYours ? State.ApnapOrder().SelectMany(p => State.GetPlayer(p).Graveyard) : State.GetPlayer(newController).Graveyard).Select(State.GetCard)
                    .Where(c => c.Id != id && Matches(asEntersExile with { Controller = Abilities.ControllerFilter.Any }, c, c.Owner, card, newController)).ToList();
                if (exilable.Count > 0)
                {
                    int most = Math.Min(exileUpTo, exilable.Count);
                    int least = exileOne ? 1 : 0;
                    var picked = await ControllerOf(newController).ChooseCardsAsync(ViewFor(newController), new Players.CardChoiceRequest(
                        exileOneFromYours ? $"{card.Name}: exile a card from your graveyard" : exileOne ? $"{card.Name}: exile a card from a graveyard" : $"{card.Name}: exile up to {most} card{(most == 1 ? "" : "s")} from your graveyard", id,
                        exilable.Select(c => ViewBuilder.Card(State, c.Id, newController)).ToList(), least, most, Players.CardChoicePurpose.Keep));
                    Require(picked.Count >= least && picked.Count <= most && picked.Distinct().Count() == picked.Count && picked.All(p => exilable.Any(c => c.Id == p)),
                        exileOne ? "Choose one of them." : $"Choose up to {most} of them.");
                    int enteringVersion = card.Version + 1;
                    BeginSimultaneous();
                    foreach (var p in picked) await MoveCardAsync(p, Zone.Exile);
                    EndSimultaneous();
                    int exiledCount = 0;
                    foreach (var p in picked.Where(p => State.GetCard(p).Zone == Zone.Exile))
                    {
                        State.GetCard(p).ExiledWith = (id, enteringVersion);
                        exiledCount++;
                    }
                    int each = asEntering.AsEntersExileCountersEach;
                    if (exiledCount > 0 && each > 0)
                        withCounters = (withCounters ?? Array.Empty<(Abilities.CounterKind, int)>()).Append((Abilities.CounterKind.PlusOnePlusOne, exiledCount * each)).ToList();
                }
            }
            // Tribute N (702.104a): as it enters, an opponent of the controller's choice may put N +1/+1 counters on it.
            if (asEntering is { Tribute: > 0 and var tribute } && _enteringFaceDown != id
                && await ChooseOpponentAsync(newController, card, $"{card.Name}: choose an opponent for tribute {tribute}") is { } tributeOpponent)
            {
                bool paid = await ControllerOf(tributeOpponent).ChooseYesNoAsync(ViewFor(tributeOpponent), new Players.YesNoRequest(
                    $"Tribute {tribute}: put {tribute} +1/+1 counter{(tribute == 1 ? "" : "s")} on {card.Name}? If you don't, its tribute ability applies.", id));
                Emit(new Events.ChoiceMade(id, paid ? $"{State.GetPlayer(tributeOpponent).Name} pays tribute" : $"{State.GetPlayer(tributeOpponent).Name} doesn't pay tribute") { Sentence = true });
                if (paid)
                {
                    withCounters = (withCounters ?? Array.Empty<(Abilities.CounterKind, int)>()).Append((Abilities.CounterKind.PlusOnePlusOne, tribute)).ToList();
                    _pendingTribute.Add((id, card.Version));
                }
            }
            // Read ahead (702.155): as the Saga enters, its controller chooses the chapter it starts on.
            if (asEntering is { ReadAhead: true, FinalChapter: > 1 and var lastChapter })
            {
                int chapter = await ControllerOf(newController).ChooseNumberAsync(ViewFor(newController),
                    new Players.NumberRequest($"{card.Name}: read ahead — choose the chapter to start on", id, 1, lastChapter));
                Require(chapter >= 1 && chapter <= lastChapter, $"Choose a chapter from 1 to {lastChapter}.");
                _pendingReadAhead[(id, card.Version)] = chapter;
            }
            // An Aura put onto the battlefield without being cast: the player putting it there chooses what it enchants; with
            // nothing legal to enchant it stays where it is (rules 303.4f, 303.4g).
            if (attachTo is null && card.Zone != Zone.Stack && (_pendingCopies.GetValueOrDefault((id, card.Version)) ?? EnteringFace(card, transformed)) is { EnchantTarget: { } enchant } aura
                && aura.Subtypes.Contains("Aura", StringComparer.OrdinalIgnoreCase))
            {
                var hosts = AuraHosts(card, aura, enchant, newController);
                bool onPlayer = enchant.Kind == Abilities.TargetKind.Player;
                bool playerKnown = onPlayer && _enteringAttachedPlayer is { } knownHost && knownHost.Card == id;
                if (onPlayer && !playerKnown && PlayersAuraMayEnchant(card, aura, newController) is { Count: > 0 } enchantable)
                {
                    var player = enchantable.Count == 1 ? enchantable[0] : await ChooseAuraPlayerAsync(card, enchant, enchantable, newController);
                    _enteringAttachedPlayer = (id, player);
                    playerKnown = true;
                }
                if (onPlayer ? !playerKnown : hosts.Count == 0)
                {
                    _pendingCopies.Remove((id, card.Version));
                    _pendingCopyOrigins.Remove((id, card.Version));
                    return;
                }
                if (!onPlayer) attachTo = hosts.Count == 1 ? hosts[0] : await ChooseAuraHostAsync(card, enchant, hosts, newController);
            }
        }
        if (!(_movePlans.TryGetValue((id, card.Version), out var planned) && planned.Requested == to))
            _movePlans[(id, card.Version)] = (to, await PlanMoveAsync(card, to));
        var move = BeginMove(id, to, toBottom, controller, attachTo, kicked, castFromHand, wasCast, timesKicked, squadPaid, tapped, faceDown, transformed, withCounters);
        // A permanent that enters with counters its controller must order replacement effects for (rule 616.1): asked as it
        // enters, so the counters are on it before it is announced, as in every other case.
        var ordered = await OrderEnterCountersAsync(move.Card, move.EnterCounters);
        foreach (var returning in FinishMove(move, ordered))
            await MoveCardAsync(returning, _linkedReturnToHand.Remove(returning) ? Zone.Hand : Zone.Battlefield, controller: State.GetCard(returning).Owner);
        if (to == Zone.Battlefield && State.GetCard(id) is { Zone: Zone.Battlefield, AttachedTo: not null } enteredAttached)
            await ChooseCopiedOnAttachAsync(enteredAttached); // "as this Equipment becomes attached to a creature, choose …"
        await GainPendingLifeAsync();
    }

    /// <summary>
    /// Moves a card between zones. Cards always go to their owner's per-player zones (rule 400.3). Directly only for moves
    /// that need no replacement choice (or whose choices were made); everything else goes through <see cref="MoveCardAsync"/>.
    /// Counters a permanent enters with that need their replacement effects ordered are, here, put on right after the current effect.
    /// </summary>
    /// <param name="tapped">A permanent entering the battlefield tapped (rule 614.1c): it is tapped from the start, with no event.</param>
    /// <param name="kicked">A spell cast with kicker becoming a permanent: it remembers it was kicked (for "if it was kicked").</param>
    /// <param name="faceDown">Exiled face down (rule 406.3): only the players who could see it as it moved know it.</param>
    private void MoveCard(CardId id, Zone to, bool toBottom = false, PlayerId? controller = null, CardId? attachTo = null, bool kicked = false,
        bool castFromHand = false, bool wasCast = false, int timesKicked = 0, int squadPaid = 0, bool tapped = false, bool faceDown = false, bool transformed = false)
    {
        var card = State.GetCard(id);
        if (card.CeasedToExist) return; // a token that left the battlefield stays where it is (rule 111.8)
        transformed &= to == Zone.Battlefield && card.Zone != Zone.Battlefield && card.IsDoubleFaced;
        transformed |= to == Zone.Battlefield && card.Zone != Zone.Battlefield && !faceDown && _enteringFaceDown != id && EntersNightSide(card);
        if (to == Zone.Battlefield && card.Zone != Zone.Battlefield && State.EnterUnderYourControl.Count > 0 && EntersUnderAnother(card, transformed, controller ?? card.Owner))
        {
            _deferredEnters.Add((id, card.Version, controller ?? card.Owner, transformed));
            return;
        }
        if (to == Zone.Battlefield && card.Zone != Zone.Battlefield && attachTo is null)
        {
            // Entering needs a choice that can't be asked here (a copy, or what an Aura enchants): it enters as soon as the
            // choice can be made, before anything else happens. An Aura with nothing to enchant stays where it is (303.4g).
            var newController = controller ?? card.Owner;
            var entering = EnteringFace(card, transformed);
            bool copyChoice = entering.EntersAsCopyOf is { } copyFilter && (entering.EntersAsCopyIf is not { } onlyIf || Holds(onlyIf, newController, card)) && CopyCandidates(card, copyFilter, newController).Count > 0
                || entering.IsCreature() && MoldsForCreatures(card, newController).Count > 1 || NextCopiesFor(entering).Any();
            if (!copyChoice && entering.IsCreature() && MoldsForCreatures(card, newController) is [{ } mold]) _pendingCopies[(id, card.Version)] = CastFromMold(card, mold);
            if (entering.EnchantTarget is { } enchant && entering.Subtypes.Contains("Aura", StringComparer.OrdinalIgnoreCase))
            {
                var hosts = AuraHosts(card, entering, enchant, newController);
                if (enchant.Kind == Abilities.TargetKind.Player)
                {
                    if (PlayersAuraMayEnchant(card, entering, newController).Count == 0) return;
                    copyChoice = true;
                }
                else if (hosts.Count == 0) return;
                else if (hosts.Count == 1 && !copyChoice) attachTo = hosts[0];
                else copyChoice = true;
            }
            if (copyChoice)
            {
                _deferredEnters.Add((id, card.Version, newController, transformed));
                return;
            }
        }
        var move = BeginMove(id, to, toBottom, controller, attachTo, kicked, castFromHand, wasCast, timesKicked, squadPaid, tapped, faceDown, transformed);
        foreach (var returning in FinishMove(move, null))
            MoveCard(returning, _linkedReturnToHand.Remove(returning) ? Zone.Hand : Zone.Battlefield, controller: State.GetCard(returning).Owner);
    }

    /// <summary>
    /// Whether a card about to enter the battlefield would match <paramref name="filter"/> as it would exist there (rule 614.12):
    /// with the face it enters with up, under the player it enters under, and the type-changing static abilities that would
    /// apply to it ("each other non-Aura enchantment you control is a creature").
    /// </summary>
    private bool WouldEnterMatching(Card card, bool transformed, PlayerId controller, Abilities.ObjectFilter filter, PlayerId sourceController)
    {
        var (zone, wasTransformed, wasController, wasTypes) = (card.Zone, card.Transformed, card.Controller, card.TypesOverride);
        try
        {
            card.Zone = Zone.Battlefield;
            card.Transformed = transformed && card.PrintedDefinition.BackFace is not null;
            card.Controller = controller;
            card.TypesOverride = null;
            var types = card.Definition.Types;
            var alone = new List<Card> { card };
            foreach (var source in State.Battlefield.Select(State.GetCard).Where(c => c.Id != card.Id).OrderBy(c => c.Timestamp))
                foreach (var ability in source.Abilities.OfType<Abilities.StaticAbility>().Where(a => !a.FromGraveyard && (a.AddTypes != 0 || a.SetTypes is not null)))
                {
                    if (ability.While is { } condition && !Holds(condition, source.Controller, source)) continue;
                    if (!Affected(source, ability.Affects, alone).Contains(card)) continue;
                    if (ability.Filter is { } f && !Matches(f with { Controller = Abilities.ControllerFilter.Any }, card, controller, source, source.Controller)) continue;
                    if (ability.SetTypes is { } set) types = set;
                    types |= ability.AddTypes;
                }
            card.TypesOverride = types;
            return Matches(filter, card, controller, null, sourceController);
        }
        finally
        {
            (card.Zone, card.Transformed, card.Controller, card.TypesOverride) = (zone, wasTransformed, wasController, wasTypes);
        }
    }

    /// <summary>The face a card about to enter the battlefield will have up: its back face if it enters transformed (rule 712.14a).</summary>
    private Cards.CardDefinition EnteringFace(Card card, bool transformed) =>
        _enteringAsAura is { } asAura && asAura.Card == card.Id ? asAura.Aura
        : transformed && card.PrintedDefinition.BackFace is { } back ? back : card.Definition;

    /// <summary>Chapters chosen for read ahead Sagas about to enter (by card and version before the move).</summary>
    private readonly Dictionary<(CardId Card, int Version), int> _pendingReadAhead = new();
    private readonly HashSet<(CardId Card, int Version)> _pendingTribute = new();

    /// <summary>Copies chosen for cards about to enter (by card and version before the move).</summary>
    private readonly Dictionary<(CardId Card, int Version), Cards.CardDefinition> _pendingCopies = new();

    /// <summary>The card each pending copy copies, when entering as that copy triggers "when you do, exile that card".</summary>
    private readonly Dictionary<(CardId Card, int Version), (CardId Original, int Version)> _pendingCopyOrigins = new();

    /// <summary>The additional +1/+1 counters a card entering as a copy enters with ("equal to the power of the other card").</summary>
    private readonly Dictionary<(CardId Card, int Version), int> _pendingCopyCounters = new();

    /// <summary>"It enters with additional counters on it equal to the same number and kinds of counters the copied permanent has on it."</summary>
    private readonly Dictionary<(CardId Card, int Version), List<(Abilities.CounterKind Kind, int Count)>> _pendingCopyCounterKinds = new();

    private static readonly Abilities.TriggeredAbility CopyExileOriginalTrigger = new()
    {
        Trigger = Abilities.TriggerEvent.Reflexive,
        Effects = new Abilities.Effect[] { new Abilities.ExileIt(Abilities.Subject.Triggered) },
        Text = "When you do, exile that card.",
    };

    /// <summary>Cards that were to enter the battlefield where no choice could be asked: they enter (asking) before the next priority.</summary>
    private readonly List<(CardId Card, int Version, PlayerId Controller, bool Transformed)> _deferredEnters = new();

    private async Task EnterDeferredAsync()
    {
        if (_deferredEnters.Count == 0) return;
        var entering = _deferredEnters.ToList();
        _deferredEnters.Clear();
        BeginEnteringTogether();
        foreach (var (id, version, controller, transformed) in entering)
            if (State.GetCard(id) is { } card && card.Version == version && card.Zone != Zone.Battlefield)
                await MoveCardAsync(id, Zone.Battlefield, controller: controller, transformed: transformed);
        EndEnteringTogether();
    }

    /// <summary>Creatures a card entering "as a copy of any [filter] on the battlefield" may copy (not those entering with it).</summary>
    private List<Card> CopyCandidates(Card card, Abilities.ObjectFilter filter, PlayerId controller) =>
        (EnteringFace(card, card.Transformed).EntersAsCopyFromGraveyards
            ? State.Players.SelectMany(p => p.Graveyard).Select(State.GetCard) // "a copy of any land card in a graveyard"
            : State.Battlefield.Select(State.GetCard))
            .Where(c => c.Id != card.Id && !(_enteringTogether?.Contains(c.Id) ?? false)
                        && Matches(filter with { Controller = Abilities.ControllerFilter.Any }, c, c.Controller, card, controller))
            .ToList();

    /// <summary>"You may have this enter as a copy of …": the player chooses one (or none); the copy's copiable values (rule 707.2).</summary>
    private async Task<Cards.CardDefinition?> ChooseCopyAsync(Card card, PlayerId controller, bool transformed = false)
    {
        if (EnteringFace(card, transformed).EntersAsCopyOf is not { } filter) return null;
        if (EnteringFace(card, transformed).EntersAsCopyIf is { } onlyIf && !Holds(onlyIf, controller, card)) return null;
        var candidates = CopyCandidates(card, filter, controller);
        if (candidates.Count == 0) return null;
        Card original;
        if (EnteringFace(card, transformed).EntersAsCopyExilingTwo)
        {
            // "You may exile two creature cards from graveyards. If you do, it enters as a copy of one of those cards with a number of
            // additional +1/+1 counters on it equal to the power of the other card."
            if (candidates.Count < 2) return null;
            var pair = await ControllerOf(controller).ChooseCardsAsync(ViewFor(controller), new Players.CardChoiceRequest(
                $"{card.Name}: you may exile two cards from graveyards (or none)", card.Id,
                candidates.Select(c => ViewBuilder.Card(State, c.Id, controller)).ToList(), 0, 2, Players.CardChoicePurpose.Keep));
            Require(pair.Count is 0 or 2 && pair.Distinct().Count() == pair.Count && pair.All(c => candidates.Any(x => x.Id == c)), "Choose two of them, or none.");
            if (pair.Count == 0) return null;
            var copiedPick = await ControllerOf(controller).ChooseCardsAsync(ViewFor(controller), new Players.CardChoiceRequest(
                $"{card.Name}: choose the card to enter as a copy of (the other's power is its number of +1/+1 counters)", card.Id,
                pair.Select(c => ViewBuilder.Card(State, c, controller)).ToList(), 1, 1, Players.CardChoicePurpose.ToBattlefield));
            Require(copiedPick.Count == 1 && pair.Contains(copiedPick[0]), "Choose one of the two.");
            original = State.GetCard(copiedPick[0]);
            var other = State.GetCard(pair.First(c => c != copiedPick[0]));
            int otherPower = other.Power;
            BeginSimultaneous();
            foreach (var id in pair) await MoveCardAsync(id, Zone.Exile);
            EndSimultaneous();
            if (original.Zone != Zone.Exile || other.Zone != Zone.Exile) return null; // "if you do"
            if (otherPower > 0) _pendingCopyCounters[(card.Id, card.Version)] = otherPower;
        }
        else
        {
            var chosen = await ControllerOf(controller).ChooseCardsAsync(ViewFor(controller), new Players.CardChoiceRequest(
                $"{card.Name}: choose what to enter as a copy of (or none)", card.Id,
                candidates.Select(c => ViewBuilder.Card(State, c.Id, controller)).ToList(), 0, 1, Players.CardChoicePurpose.ToBattlefield));
            Require(chosen.Count <= 1 && chosen.All(c => candidates.Any(x => x.Id == c)), "Choose one of them, or none.");
            if (chosen.Count == 0) return null;
            original = State.GetCard(chosen[0]);
        }
        Emit(new ChoiceMade(card.Id, $"a copy of {original.Name}"));
        // The copiable values are the original's own (with any copy effect on it), not counters or other effects (rule 707.2);
        // being a card (or a token) stays the copy's own.
        var values = original.CopiableDefinition with { IsToken = card.PrintedDefinition.IsToken, Foil = card.PrintedDefinition.Foil };
        // "Except it has haste": part of the copy effect, so of its copiable values (rule 707.9b).
        var entering = EnteringFace(card, transformed);
        // "Except it has vanishing 3 if that creature doesn't have vanishing."
        if (entering.CopyGetsVanishingIfNone > 0 && values.Vanishing == 0) values = values with { Vanishing = entering.CopyGetsVanishingIfNone };
        if (entering.EntersAsCopyAddTypes != 0) values = values with { Types = values.Types | entering.EntersAsCopyAddTypes };
        if (entering.EntersAsCopySetTypes is { } copyTypes)
            values = values with { Types = copyTypes, Subtypes = values.Subtypes.Where(s => Card.SubtypeFits(s, copyTypes)).ToList() };
        if (entering.EntersAsCopyAddSubtypes is { } extraSubtypes) values = values with { Subtypes = values.Subtypes.Concat(extraSubtypes).Distinct().ToList() };
        if (entering.EntersAsCopyAddKeywords is { } extraKeywords) values = values with { Keywords = values.Keywords.Concat(extraKeywords).Distinct().ToList() };
        if (entering.EntersAsCopyAddAbilities is { } extraAbilities) values = values with { Abilities = values.Abilities.Concat(extraAbilities).ToList() };
        // "Except his name is Superior …, and he's a 4/4": copiable values of the copy (rule 707.9b).
        if (entering.EntersAsCopyKeepName) values = values with { Name = entering.Name };
        if (entering.EntersAsCopyIfEmbalmed && card.PrintedDefinition.Embalmed)
            values = values with { ManaCost = Mana.ManaCost.Zero, NoManaCost = true, Colors = new[] { "W" }, Subtypes = values.Subtypes.Append("Zombie").Distinct().ToList() };
        if (entering.EntersAsCopyPower is { } copyPower) values = values with { Power = copyPower };
        if (entering.EntersAsCopyToughness is { } copyToughness) values = values with { Toughness = copyToughness };
        // "Except it isn't legendary."
        if (entering.EntersAsCopyNotLegendary) values = values with { Supertypes = values.Supertypes & ~Cards.Supertype.Legendary };
        if (entering.EntersAsCopySnow) values = values with { Supertypes = values.Supertypes | Cards.Supertype.Snow };
        // "If it's a creature, it enters with two additional +1/+1 counters on it and has changeling."
        if (values.Types.HasFlag(Cards.CardType.Creature))
        {
            if (entering.EntersAsCopyCreatureKeywords is { } creatureKeywords) values = values with { Keywords = values.Keywords.Concat(creatureKeywords).Distinct().ToList() };
            if (entering.EntersAsCopyCreatureCounters > 0) _pendingCopyCounters[(card.Id, card.Version)] = entering.EntersAsCopyCreatureCounters;
        }
        if (entering.EntersAsCopyLegendary) values = values with { Supertypes = values.Supertypes | Cards.Supertype.Legendary };
        if (entering.EntersAsCopyPowerToughnessFrom is { } ptFrom) values = values with { PowerFrom = ptFrom, ToughnessFrom = ptFrom };
        // "If you do, it enters with additional counters on it equal to the same number and kinds of counters the copied permanent has on it."
        if (entering.EntersAsCopyWithItsCounters && original.Zone == Zone.Battlefield)
            _pendingCopyCounterKinds[(card.Id, card.Version)] = original.Counters.Where(kv => kv.Value > 0).Select(kv => (kv.Key, kv.Value)).ToList();
        // "Except it enters with an additional +1/+1 counter on it if it's a creature, … an additional loyalty counter … if it's a planeswalker."
        if (entering.EntersAsCopyExtraCounter)
        {
            var extra = new List<(Abilities.CounterKind, int)>();
            if (values.Types.HasFlag(Cards.CardType.Creature)) extra.Add((Abilities.CounterKind.PlusOnePlusOne, 1));
            if (values.Types.HasFlag(Cards.CardType.Planeswalker)) extra.Add((Abilities.CounterKind.Loyalty, 1));
            if (extra.Count > 0)
            {
                if (_pendingCopyCounterKinds.TryGetValue((card.Id, card.Version), out var already)) already.AddRange(extra);
                else _pendingCopyCounterKinds[(card.Id, card.Version)] = extra;
            }
        }
        // "When you do, exile that card": triggers once it has entered as the copy.
        if (entering.EntersAsCopyExileOriginal) _pendingCopyOrigins[(card.Id, card.Version)] = (original.Id, original.Version);
        return entering.EntersAsCopyWithHaste ? values with { Keywords = values.Keywords.Append("Haste").Distinct().ToList() } : values;
    }

    /// <summary>
    /// What an Aura entering without being cast may enchant (rule 303.4f): what its enchant ability allows, under the player it
    /// enters for, that it isn't protected from, and not anything entering at the same time.
    /// </summary>
    /// <summary>"Only creatures can be enchanted this way" while an effect returns Auras (Retether).</summary>
    private bool _aurasEnchantCreaturesOnly;

    private List<CardId> AuraHosts(Card aura, Cards.CardDefinition auraDefinition, Abilities.TargetSpec enchant, PlayerId controller)
    {
        var colors = auraDefinition.ColorList;
        return State.Battlefield.Select(State.GetCard)
            .Where(h => h.Id != aura.Id && !(_enteringTogether?.Contains(h.Id) ?? false) && MatchesKind(h, enchant.Kind) && (!_aurasEnchantCreaturesOnly || h.IsCreature)
                        && enchant.Controller switch
                        {
                            Abilities.ControllerFilter.You => h.Controller == controller,
                            Abilities.ControllerFilter.Opponent => h.Controller != controller,
                            _ => true,
                        }
                        && (enchant.Filter is not { } f || Matches(f with { Controller = Abilities.ControllerFilter.Any }, h, h.Controller, aura, controller))
                        && !h.Has(Cards.Keyword.ProtectionFromEverything) && !h.ProtectedFromPlayers.Contains(controller)
                        && (h.ProtectionFromTypes & auraDefinition.Types) == 0
                        && !colors.Any(c => Cards.Keywords.ProtectionFrom(c) is { } protection && h.Has(protection))
                        && !(!colors.Any() && h.Has(Cards.Keyword.ProtectionFromColorless)))
            .Select(h => h.Id).ToList();
    }

    private async Task<CardId> ChooseAuraHostAsync(Card aura, Abilities.TargetSpec enchant, List<CardId> hosts, PlayerId controller)
    {
        var request = new Players.TargetRequest(aura.Id, $"Choose what {aura.Name} enchants as it enters", new[] { enchant with { Optional = false, Text = $"what {aura.Name} enchants" } },
            new[] { (IReadOnlyList<Abilities.Target>)hosts.Select(Abilities.Target.Of).ToList() }, CanCancel: false);
        var pick = await ControllerOf(controller).ChooseTargetsAsync(ViewFor(controller), request);
        Require(pick is { Count: 1 } && pick[0].Card is { } c && hosts.Contains(c), "Choose one of the permanents it can enchant.");
        return pick![0].Card!.Value;
    }

    /// <summary>A card that has moved, before anything is announced: the counters it enters with are still to be put on.</summary>
    private sealed record MoveInProgress(Card Card, Zone From, Zone To, PlayerId LastController, MovePlan Plan, List<(Abilities.CounterKind Kind, int Count)> EnterCounters);

    /// <summary>The move itself, with its replacement effects applied: the card is in its new zone but nothing has been announced yet.</summary>
    /// <param name="withCounters">Counters the effect putting it onto the battlefield has it enter with ("with two +1/+1 counters on it", rule 614.1c).</param>
    private MoveInProgress BeginMove(CardId id, Zone to, bool toBottom, PlayerId? controller, CardId? attachTo, bool kicked,
        bool castFromHand, bool wasCast, int timesKicked, int squadPaid, bool tapped, bool faceDown, bool transformed = false,
        IReadOnlyList<(Abilities.CounterKind Kind, int Count)>? withCounters = null)
    {
        var enterCounters = new List<(Abilities.CounterKind Kind, int Count)>();
        var card = State.GetCard(id);
        var from = card.Zone;
        var owner = State.GetPlayer(card.Owner);
        var lastController = card.Controller;
        if (from == Zone.Battlefield && _simultaneousDepth == 0) _grantsBefore = GrantsNow();
        if (from == Zone.Battlefield) NoteLibraryTopLooks(); // a permission to look at it may be leaving with this card
        // The players who see the card as it moves keep knowing it where it goes, even into a hidden zone.
        var knewIt = State.Players.Where(p => card.IsVisibleTo(p.Id)).Select(p => p.Id).ToList();

        // Replacement effects on where the card goes (rule 614), decided as it moves or ahead for a simultaneous move.
        var plan = _movePlans.Remove((id, card.Version), out var planned) && planned.Requested == to
            ? planned.Plan
            : PlanMoveAsync(card, to, canAsk: false).GetAwaiter().GetResult();
        to = plan.To;
        foreach (var applied in plan.Applied)
        {
            if (applied.Kind == ZoneReplacementKind.ExileInsteadOfGraveyard) State.ExileInsteadOfGraveyard.Remove((id, card.Version));
            if (applied.Kind == ZoneReplacementKind.BattlefieldInsteadOfGraveyard && State.BattlefieldInsteadOfGraveyard.Remove((id, card.Version), out var taker)) controller = taker;
            if (applied.Kind == ZoneReplacementKind.LibraryBottomInsteadOfDying) toBottom = true;
            if (applied.Kind == ZoneReplacementKind.ExileForExtraTurn) State.ExtraTurns.Add(card.Controller); // rule 500.7
            if (applied.Kind == ZoneReplacementKind.BottomInsteadOfGraveyard)
            {
                State.BottomInsteadOfGraveyard.Remove((id, card.Version));
                toBottom = true;
            }
            // "If a creature an opponent controls would die, exile it instead. When you do, …"
            if (applied is { Kind: ZoneReplacementKind.ExiledByOpponentsPermanent, By: { } replacer, YoursToExile: false })
                Queue(replacer.Id, Abilities.TriggerEvent.CreatureExiledInstead, replacer.Controller);
        }

        if (from == Zone.Stack) { card.LastOnStack = (card.Version, ManaValueOf(card)); card.LastStackName = card.Name; }
        switch (from)
        {
            case Zone.Battlefield:
                card.LeftBattlefieldTurn = State.TurnNumber;
                NoteUnattached(card);
                foreach (var watcher in State.Battlefield.Select(State.GetCard).Where(w => w.ChosenCreature is { } chosen && chosen.Card == id && chosen.Version == card.Version).ToList())
                    Queue(watcher.Id, Abilities.TriggerEvent.ChosenCreatureLeaves, watcher.Controller, new TriggerInfo(id, card.Version, card.Controller));
                card.WasAttacking = State.Combat?.FindAttack(id) is not null;
                if (State.Combat?.FindAttack(id) is { } leftAttack) State.Combat.BlockersWhenLeft[id] = leftAttack.Blockers.Select(b => (b, State.GetCard(b).Version)).ToList();
                card.WasBlocking = State.Combat?.IsBlocking(id) == true;
                State.Battlefield.Remove(id);
                State.Combat?.Remove(id);
                break;
            case Zone.Stack:
                State.Stack.RemoveAll(s => s is SpellOnStack spell && spell.Card == id);
                break;
            default:
                owner.GetZone(from).Remove(id);
                break;
        }

        // A merged permanent leaving the battlefield: each card that represents it goes to its own place (rule 731.3).
        var partsLeaving = from == Zone.Battlefield ? plan.Parts : null;
        bool leavesAsToken = partsLeaving is not null && card.Definition.IsToken;
        if (partsLeaving is not null) to = partsLeaving.First(p => p.Card == id).To;
        // A melded permanent leaving the battlefield: its other card goes to the same zone (rule 712.4c).
        var meldPartnerLeaving = from == Zone.Battlefield && card.MeldPartner is { } leavingPartner ? leavingPartner : null;
        // A promised gift stays known to the permanent a spell becomes ("when it enters, they draw a card", rule 702.174).
        var giftTo = from == Zone.Stack && to == Zone.Battlefield && card.GiftPromised ? card.GiftTo : null;
        int? resolvingSpellVersion = from == Zone.Stack && to == Zone.Battlefield ? card.Version : null;
        bool castFromGraveyard = from == Zone.Stack && to == Zone.Battlefield && card.CastFromGraveyard;
        bool castFromExile = from == Zone.Stack && to == Zone.Battlefield && card.CastFromExile;
        // A prepared creature leaving the battlefield stops being prepared: the copy of its prepare spell in exile ceases to exist.
        if (from == Zone.Battlefield) Unprepare(card, announce: false);
        // A face-down spell stays face down as it becomes a permanent (708.4); anywhere else it's turned face up and revealed (708.9).
        bool wasFaceDown = card.TurnedFaceDown;
        bool staysFaceDown = wasFaceDown && ((from == Zone.Hand && to == Zone.Stack) || (from == Zone.Stack && to == Zone.Battlefield));
        var stayingFaceDownAs = staysFaceDown ? card.FaceDownAs : null; // a disguised spell keeps its ward {2} as it resolves (708.2a)
        var spentToCast = from == Zone.Stack && to == Zone.Battlefield ? card.SpentManaTypes : null; // what paid for the spell stays known (rule 601.2h)
        int manaSpentToCast = spentToCast is not null ? card.ManaSpent : 0;
        var snowSpentToCast = spentToCast is not null ? card.SnowManaSpent : Array.Empty<Mana.ManaType>();
        int spellNumber = spentToCast is not null ? card.SpellNumberThisTurn : 0;
        int artifactManaSpentToCast = spentToCast is not null ? card.ArtifactManaSpent : 0;
        int treasureManaSpentToCast = spentToCast is not null ? card.TreasureManaSpent : 0;
        var delvedToCast = spentToCast is not null ? card.Delved.ToList() : null; // "exiled with delve to cast it" stays known too
        // Cast bestowed, it's a bestowed Aura spell on the stack, and the bestowed Aura it becomes as it resolves (702.103b).
        bool staysBestowed = card.Bestowed && (to == Zone.Stack || (from == Zone.Stack && to == Zone.Battlefield));
        // A prototyped spell becomes a prototyped permanent; in any other zone it has its normal characteristics (718.3c, 718.4).
        bool staysPrototyped = card.Prototyped && (to == Zone.Stack || (from == Zone.Stack && to == Zone.Battlefield));
        // A Room spell becomes a Room with the door that was cast unlocked; put onto the battlefield any other way, its doors are locked (709.5e).
        int? castDoor = from == Zone.Stack && to == Zone.Battlefield && card.PrintedDefinition.IsRoom ? card.CastHalf : null;
        // "Counters remain on this as it moves to any zone other than a player's hand or library" (from the battlefield, only if it still had the ability).
        var keptCounters = to is not (Zone.Hand or Zone.Library) && card.Counters.Count > 0
                           && (from == Zone.Battlefield ? card.HasTextAbilities && card.Definition.CountersRemainExceptHandOrLibrary : card.PrintedDefinition.CountersRemainExceptHandOrLibrary)
            ? card.Counters.Where(kv => kv.Value > 0).ToList() : null;
        int spellTimesKicked = card.TimesKicked;
        bool castForMadness = to == Zone.Stack && card.CastForMadness;
        // "If you revealed a Dragon card or controlled a Dragon as you cast this spell": the permanent it becomes knows too.
        bool revealedOrControlled = from == Zone.Stack && to == Zone.Battlefield && card.RevealedOrControlledAsCast;
        bool staysMutating = card.Mutating && to == Zone.Stack;
        card.ResetStatus();
        card.Mutating = staysMutating;
        if (partsLeaving is not null)
        {
            var others = partsLeaving.Where(p => p.Card != id).Select(p => State.GetCard(p.Card)).ToList();
            foreach (var part in others) part.ResetStatus();
            card.LeftWith = (card.Version, others.Select(o => (o, o.Version)).ToList());
            foreach (var part in others.Append(card)) part.LeftAsToken = leavesAsToken;
        }
        card.RevealedOrControlledAsCast = revealedOrControlled;
        card.CastForMadness = castForMadness;
        if (keptCounters is not null) foreach (var (kind, n) in keptCounters) card.Counters[kind] = n;
        if (castDoor is { } door) card.UnlockedDoors = 1 << door;
        if (spentToCast is not null) { card.SpentManaTypes = spentToCast; card.ManaSpent = manaSpentToCast; card.ArtifactManaSpent = artifactManaSpentToCast; card.TreasureManaSpent = treasureManaSpentToCast; card.SnowManaSpent = snowSpentToCast; card.SpellNumberThisTurn = spellNumber; card.Delved.AddRange(delvedToCast!); }
        card.Bestowed = staysBestowed;
        card.Prototyped = staysPrototyped;
        card.TurnedFaceDown = staysFaceDown || (to == Zone.Battlefield && _enteringFaceDown == id);
        if (to == Zone.Battlefield && _enteringFaceDown == id) card.FaceDownAs = _enteringFaceDownAs;
        else if (staysFaceDown) card.FaceDownAs = stayingFaceDownAs;
        if (wasFaceDown && !staysFaceDown && from is Zone.Stack or Zone.Battlefield) Emit(new CardsRevealed(lastController, new[] { id }));
        card.EnteredCastFromGraveyard = castFromGraveyard;
        card.EnteredCastFromExile = castFromExile;
        card.GiftPromised = giftTo is not null;
        card.GiftTo = giftTo;
        // Effects that changed the characteristics of the permanent spell keep applying to the permanent it becomes (rule 400.7a).
        if (resolvingSpellVersion is { } spellVersion)
            foreach (var list in new[] { State.LastingEffects, State.UntilEndOfTurn })
                for (int i = 0; i < list.Count; i++)
                    if (list[i].Card == id && list[i].Version == spellVersion) list[i] = list[i] with { Version = card.Version };
        // A double-faced card enters front face up unless it's put onto the battlefield transformed (rule 712.14).
        card.Transformed = transformed && to == Zone.Battlefield && card.IsDoubleFaced;
        card.MeldPartner = null;
        if (to == Zone.Battlefield && _pendingMeld.Remove((id, card.Version - 1), out var meldWith))
        {
            // The other card becomes part of this permanent: it leaves its zone, in no zone of its own (rule 712.4a).
            State.GetPlayer(meldWith.Owner).GetZone(meldWith.Zone).Remove(meldWith.Id);
            meldWith.ResetStatus();
            meldWith.Zone = Zone.Battlefield;
            meldWith.MeldedInto = id;
            card.MeldPartner = meldWith;
        }
        bool enteredTappedAsCopy = false;
        if (to == Zone.Battlefield && _pendingCopies.Remove((id, card.Version - 1), out var copied))
        {
            // Whether the copy lasts until end of turn is the entering card's own rule, read before the copy took over.
            card.CopyEndsAtCleanup = EnteringFace(card, card.Transformed).EntersAsCopyUntilEndOfTurn;
            enteredTappedAsCopy = EnteringFace(card, card.Transformed).EntersTappedAsCopy;
            card.CopyEndsWhenTurnedFaceDown = EnteringFace(card, card.Transformed).CopyAsTurnedFaceUp;
            card.CopiedDefinition = copied;
            if (_pendingCopyOrigins.Remove((id, card.Version - 1), out var origin))
                _pendingTriggers.Add(new PendingTrigger(id, CopyExileOriginalTrigger, controller ?? card.Owner, new TriggerInfo(origin.Original, origin.Version)));
        }
        _pendingCopies.Remove((id, card.Version - 1));
        _pendingCopyOrigins.Remove((id, card.Version - 1));
        card.ZoneChangedTurn = State.TurnNumber;
        card.EnteredFrom = from;
        card.EnteredPlayed = to == Zone.Battlefield && _playingLand == id;
        card.Kicked = kicked;
        // A spell keeps the kick count set as it was cast, so its targets, triggers and resolution can count it.
        card.TimesKicked = to == Zone.Battlefield ? timesKicked : to == Zone.Stack ? spellTimesKicked : 0;
        card.SquadPaid = to == Zone.Battlefield ? squadPaid : 0;
        card.Impended = to == Zone.Battlefield && _enteringImpended == id;
        card.ReconfiguredTo = null; // a new object (rule 400.7)
        card.OffspringPaid = to == Zone.Battlefield && _enteringOffspring == id;
        card.Evoked = to == Zone.Battlefield && _enteringEvoked == id;
        card.Escaped = to == Zone.Battlefield && _enteringEscaped == id;
        card.Prowled = to == Zone.Battlefield && _enteringProwled == id;
        var becoming = to == Zone.Battlefield && _enteringSpell is { } entering && entering.Card == id ? entering : null;
        card.SpectaclePaid = becoming?.SpectaclePaid == true;
        card.GainedRiot = becoming?.GainedRiot ?? 0;
        card.EnteredCastFromLibrary = becoming?.CastFromLibrary == true;
        if (to == Zone.Graveyard) card.GraveyardCombat = State.Combat is not null ? (State.TurnNumber, State.CombatsThisTurn) : null;
        card.KickedWith = to == Zone.Battlefield && _enteringKickedWith is { } kw && kw.Card == id ? kw.With : 0;
        card.Sneaked = to == Zone.Battlefield && _enteringSneaked == id;
        card.WebSlung = to == Zone.Battlefield && _enteringWebSlung == id;
        card.PutOntoBattlefieldBy = to == Zone.Battlefield ? _puttingOntoBattlefieldBy : null;
        card.CastX = to == Zone.Battlefield && _enteringCastX is { } enteringX && enteringX.Card == id ? enteringX.X : 0;
        card.ClassLevel = to == Zone.Battlefield ? 1 : 0;
        card.CastFromHand = castFromHand;
        card.WasCast = wasCast;
        card.Zone = to;
        if (to == Zone.Battlefield && _enteringAsAura is { } enteringAura && enteringAura.Card == id) card.ReturnedAura = enteringAura.Aura;
        // "Instead exile it and you gain 2 life": the life is gained as part of the same event, and the card is "exiled with" that permanent.
        foreach (var applied in plan.Applied)
        {
            if (applied is { Kind: ZoneReplacementKind.ExiledByOpponentsPermanent, By: { } keeper } && to == Zone.Exile && keeper.Definition.ExilesOpponentsDying)
                card.ExiledWith = (keeper.Id, keeper.Version); // "creature cards exiled with this"
            if (applied is { Kind: ZoneReplacementKind.ExiledByOpponentsPermanent, By: { } gainer } && to == Zone.Exile
                && (gainer.Replaces & Cards.Replacements.OpponentsNontokenCreaturesExiledGainTwoLife) != 0)
            {
                card.ExiledWith = (gainer.Id, gainer.Version);
                _pendingLifeGains.Add((gainer.Controller, 2));
            }
        }
        // "Instead exile it with a void counter on it": the counter is put on as it's exiled (rule 614.1c), once per such effect applied.
        foreach (var applied in plan.Applied)
            if (applied.Kind == ZoneReplacementKind.ExiledWithVoidCounter && to == Zone.Exile)
                card.Counters[Abilities.CounterKind.Void] = card.CounterCount(Abilities.CounterKind.Void) + 1;
        if (to == Zone.Exile && CanBeFoundLater(card) && plan.Applied.Any(a => a.Kind == ZoneReplacementKind.ExiledUntilEndStep))
            State.AtNextEndStep.Add(new DelayedAction(card.Id, card.Version, Return: true, card.Owner));
        foreach (var applied in plan.Applied)
            if (applied is { Kind: ZoneReplacementKind.ExiledWithCounter, By.Definition.OpponentsNontokenCreaturesExiledWithCounter: { } exileCounter } && to == Zone.Exile)
                card.Counters[exileCounter] = card.CounterCount(exileCounter) + 1;
        // Exiled instead by a permanent that keeps what it exiles this way ("cards exiled with Valgavoth").
        foreach (var applied in plan.Applied)
            if (applied is { Kind: ZoneReplacementKind.ExiledInsteadOfOpponentsGraveyard, By: { } keeper } && to == Zone.Exile
                && (keeper.Definition.ExtraRules & Cards.ExtraRules.OpponentsCardsExiledWithThis) != 0)
                card.ExiledWith = (keeper.Id, keeper.Version);
        card.FaceDown = faceDown && to == Zone.Exile;
        card.KnownTo.UnionWith(knewIt);
        NoteCommanderMove(card, to);
        switch (to)
        {
            case Zone.Battlefield:
                card.Controller = controller ?? card.Owner;
                card.BaseController = card.Controller;
                card.AttachedTo = attachTo;
                card.AttachedPlayer = _enteringAttachedPlayer is { } enchanting && enchanting.Card == id ? enchanting.Player : null;
                if (card.AttachedPlayer is not null) _enteringAttachedPlayer = null;
                // Replacement effects that modify how the permanent enters (rule 614.1c): its own don't apply when it would have lost them there (614.12).
                card.EnteredWithoutItsRules = card.Is(Cards.CardType.Land) && EntersWithoutItsRules(card);
                BringsTheDay(card);
                card.NotedLifeTotal = card.Definition.NotesLifeAsItEnters && !card.EnteredWithoutItsRules ? State.GetPlayer(card.Controller).Life : null;
                if (tapped || enteredTappedAsCopy || card.Definition.EntersTapped && !card.EnteredWithoutItsRules || (from == Zone.Stack && State.EntersTappedFromStack.Remove((id, card.Version - 1)))) card.Tapped = true;
                // "If you do, it gains '…'" (cast with a permission that grants abilities): for as long as it stays on the battlefield.
                if (from == Zone.Stack && State.SubtypesOnEnter.Remove((id, card.Version - 1), out var typesOnEnter))
                    State.LastingEffects.Add(new UntilEndOfTurnEffect(id, card.Version, 0, 0, Array.Empty<Cards.Keyword>())
                        { AddSubtypes = typesOnEnter.ToList(), Timestamp = NewTimestamp() });
                if (from == Zone.Stack && State.AbilitiesOnEnter.Remove((id, card.Version - 1), out var gainedOnEnter))
                    State.LastingEffects.Add(new UntilEndOfTurnEffect(id, card.Version, 0, 0, Array.Empty<Cards.Keyword>())
                    {
                        Abilities = gainedOnEnter.Select(a => BindGranter(a, card.Controller)).ToList(), Timestamp = NewTimestamp(),
                    });
                if (!card.EnteredWithoutItsRules && card.Definition.EntersTappedUnless is { } unless && !Holds(unless, card.Controller, card)) card.Tapped = true;
                if (card.IsCreature && OpponentsCreaturesEnterTapped(card.Controller)) card.Tapped = true;
                if (State.PermanentsEnterTappedTurn == State.TurnNumber) card.Tapped = true; // permanents enter tapped this turn
                if (card.Is(Cards.CardType.Land) && State.GetPlayer(card.Controller).LandsEnterTappedTurn == State.TurnNumber) card.Tapped = true; // "lands you control enter tapped this turn"
                // "Lands you control enter untapped" (it wins over "enters tapped": its controller applies it last, rule 616.1).
                // "Artifacts and lands enter tapped" (any player's permanent saying so).
                if (EntersTappedByOtherPermanents(id, card.Controller, card.Is(Cards.CardType.Artifact), card.IsCreature, card.Is(Cards.CardType.Land))) card.Tapped = true;
                if (card.Is(Cards.CardType.Land) && Has(card.Controller, Cards.Replacements.YourLandsEnterUntapped)) card.Tapped = false;
                EnterAttackingIfReplaced(card);
                // Counters it enters with (rule 122.6) are on it before it is announced as entered, so its enters triggers see them.
                if (!card.EnteredWithoutItsRules) AddOwnEnterCounters(card, enterCounters);
                // "The next time one or more enchantment creatures you control enter this turn": all those entering together get the counters.
                if (card.IsCreature && card.Is(Cards.CardType.Enchantment))
                    foreach (var next in State.NextEnchantmentCreaturesEnterWithCounters.Where(n => n.Player == card.Controller && n.Turn == State.TurnNumber).ToList())
                    {
                        enterCounters.Add((Abilities.CounterKind.PlusOnePlusOne, next.Counters));
                        if (_enteringTogether is null) State.NextEnchantmentCreaturesEnterWithCounters.Remove(next);
                        else _enterBonusesUsed.Add(next);
                    }
                int sunburst = card.Definition.Sunburst + (card.Definition.ModularSunburst ? 1 : 0) + (from == Zone.Stack && State.SunburstOnEnter.Remove((id, card.Version - 1)) ? 1 : 0);
                if (sunburst > 0 && from == Zone.Stack
                    && card.SpentManaTypes.Where(t => t is Mana.ManaType.White or Mana.ManaType.Blue or Mana.ManaType.Black or Mana.ManaType.Red or Mana.ManaType.Green).Distinct().Count() is var colors and > 0)
                    for (int i = 0; i < sunburst; i++) // 702.44a, b, d: the printed types decide, not type-changing effects
                        enterCounters.Add((card.Definition.Types.HasFlag(Cards.CardType.Creature) ? Abilities.CounterKind.PlusOnePlusOne : Abilities.CounterKind.Charge, colors));
                if (withCounters is not null) enterCounters.AddRange(withCounters.Where(c => c.Count > 0));
                if (from == Zone.Stack && State.FinalityOnEnter.Remove((id, card.Version - 1))) enterCounters.Add((Abilities.CounterKind.Finality, 1));
                // A Saga enters with a lore counter (714.3a); read ahead, with as many as the chosen chapter, and the chapters it skips don't
                // trigger (702.155c).
                if (_pendingTribute.Remove((id, card.Version - 1))) card.TributePaid = true;
                if (card.Definition.FinalChapter > 0)
                {
                    int lore = _pendingReadAhead.Remove((id, card.Version - 1), out var startChapter) ? startChapter : 1;
                    card.ReadAheadChapter = lore;
                    enterCounters.Add((Abilities.CounterKind.Lore, lore));
                }
                // "Each other Angel you control enters with an additional +1/+1 counter for each Angel you already control."
                if (card.HasSubtype("Angel"))
                {
                    int angels = State.Battlefield.Select(State.GetCard).Count(c => c.Controller == card.Controller && c.HasSubtype("Angel"));
                    int extraCounterSources = State.Battlefield.Select(State.GetCard)
                        .Count(c => c.Controller == card.Controller && (c.Replaces & Cards.Replacements.AngelsEnterWithCounters) != 0);
                    enterCounters.Add((Abilities.CounterKind.PlusOnePlusOne, angels * extraCounterSources));
                }
                State.Battlefield.Add(id);
                // "This creature enters prepared": prepared as it enters, so its enters abilities see it prepared.
                if (card.Definition.EntersPrepared) Prepare(card, announce: false);
                if (ExtraEnterCounters(card) is var extraCounters and > 0) enterCounters.Add((Abilities.CounterKind.PlusOnePlusOne, extraCounters));
                enterCounters.AddRange(CounterKindsFromOthers(card));
                AddEnterSubtypes(card);
                if (ChoosesAsItEnters(card)) State.PendingEnterChoices.Add((id, card.Version));
                break;
            case Zone.Stack:
                card.Controller = controller ?? card.Owner;
                break;
            case Zone.Library:
                if (toBottom) owner.Library.Add(id);
                else owner.Library.Insert(0, id);
                break;
            default:
                owner.GetZone(to).Add(id);
                break;
        }
        if (meldPartnerLeaving is not null)
        {
            MovePartnerWithMeld(meldPartnerLeaving, to, toBottom);
            card.LeftWith = (card.Version, (card.LeftWith is { } alsoLeft && alsoLeft.Version == card.Version ? alsoLeft.Others : Array.Empty<(Card, int)>()).Append((meldPartnerLeaving, meldPartnerLeaving.Version)).ToList());
        }
        if (partsLeaving is not null) MoveParts(card, partsLeaving, toBottom);
        return new MoveInProgress(card, from, to, lastController, plan, enterCounters);
    }

    /// <summary>The counters a permanent's own rules make it enter with (rule 614.1c), a token's too: its fixed or worked out counters, loyalty, time, fade and modular counters.</summary>
    private void AddOwnEnterCounters(Card card, List<(Abilities.CounterKind Kind, int Count)> enterCounters)
    {
        var id = card.Id;
        if (card.Definition.EntersWithCounters > 0 && card.Definition.ChooseOnEnter != Cards.EnterChoice.RevealForCounters // put as the choice is made
            && (card.Definition.EntersWithCountersIf is not { } cond || Holds(cond, card.Controller, card)))
        {
            enterCounters.Add((card.Definition.EntersWithCounterKind, card.Definition.EntersWithCounters));
            if (card.Definition.EntersWithMoreCounters is { } more) enterCounters.AddRange(more);
        }
        foreach (var bonus in card.Definition.EntersWithIf ?? Array.Empty<Cards.EnterBonus>())
        {
            if (!Holds(bonus.If, card.Controller, card)) continue;
            if (bonus.Counters > 0) enterCounters.Add((Abilities.CounterKind.PlusOnePlusOne, bonus.Counters));
            enterCounters.AddRange(bonus.OtherCounters);
            if (bonus.Keywords.Count > 0 || bonus.Abilities.Count > 0)
                State.LastingEffects.Add(new UntilEndOfTurnEffect(id, card.Version, 0, 0, bonus.Keywords)
                {
                    Abilities = bonus.Abilities.Select(a => BindGranter(a, card.Controller)).ToList(), Timestamp = NewTimestamp(),
                });
        }
        if (card.Definition.EntersWithCountersFrom is { } countFrom && card.Definition.ChooseOnEnter != Cards.EnterChoice.Opponent && (card.Definition.EntersWithCountersIf is not { } fromCond || Holds(fromCond, card.Controller, card)))
            enterCounters.Add((card.Definition.EntersWithCounterKind, // X is the X it was cast with (rule 107.3m)
                Math.Max(0, Eval(countFrom, new EffectContext(card.Controller, card, Array.Empty<ChosenTarget>(), Array.Empty<bool>(), card.CastX)))));
        if (card.Definition.EntersRollingCounters is { } rolling
            && Eval(rolling.Count, new EffectContext(card.Controller, card, Array.Empty<ChosenTarget>(), Array.Empty<bool>(), card.CastX)) is var dice and > 0)
            enterCounters.Add((Abilities.CounterKind.PlusOnePlusOne, Roll(card.Controller, card, rolling.Die, dice, 0, 0).Sum()));
        if (card.Definition.Loyalty is { } loyalty) // 306.5b
            enterCounters.Add((Abilities.CounterKind.Loyalty, Math.Max(0, loyalty - (_enteringFewerLoyalty is { } fewer && fewer.Card == id ? fewer.Fewer : 0))));
        if (card.Definition.Defense is { } defense) enterCounters.Add((Abilities.CounterKind.Defense, defense)); // 310.4b
        if (card.Definition.Vanishing > 0) enterCounters.Add((Abilities.CounterKind.Time, card.Definition.Vanishing)); // 702.63a
        if (card.Definition.Fading > 0) enterCounters.Add((Abilities.CounterKind.Fade, card.Definition.Fading)); // 702.32a
        if (card.Definition.Modular > 0) enterCounters.Add((Abilities.CounterKind.PlusOnePlusOne, card.Definition.Modular)); // 702.43a
    }

    /// <summary>
    /// Completes a move (<see cref="BeginMove"/>): the permanent gets the counters it enters with, then everything is announced.
    /// <paramref name="ordered"/> holds the amounts of counters (by index) whose replacement effects the controller already ordered.
    /// Returns the cards exiled "until this leaves the battlefield" that come back now (rule 610.3).
    /// </summary>
    private List<CardId> FinishMove(MoveInProgress move, IReadOnlyDictionary<int, int>? ordered)
    {
        var (card, from, to, lastController, plan, enterCounters) = move;
        var id = card.Id;
        var owner = State.GetPlayer(card.Owner);
        // The permanent is on the battlefield with its counters before anything reacts to it entering (rule 614.1c).
        var placedCounters = to == Zone.Battlefield ? PlaceEnterCounters(card, enterCounters, ordered) : new List<(Abilities.CounterKind Kind, int Count)>();
        RecomputeContinuousEffects();
        int leavingVersion = card.Version - 1;
        Emit(new CardMoved(id, card.Owner, from, to, lastController));
        if (from == Zone.Battlefield && plan.Parts is not null) AnnouncePartsMoved(card);
        // An Aura or Equipment that enters attached becomes attached as it enters: its own "whenever this becomes attached" abilities see it.
        if (to == Zone.Battlefield && card.Zone == Zone.Battlefield && card.AttachedTo is { } enteringHost) Emit(new BecameAttached(id, enteringHost));
        if (to == Zone.Battlefield && card.TurnedFaceDown) State.GetPlayer(card.Controller).FaceDownEnteredTurn = State.TurnNumber;
        // The door a Room spell was cast as is unlocked as it enters: "when you unlock this door" triggers (709.5e).
        if (to == Zone.Battlefield && card.PrintedDefinition.IsRoom)
            for (int door = 0; door < 2; door++)
                if (card.IsUnlocked(door)) Emit(new DoorUnlocked(id, card.Controller, door, Fully: false, card.PrintedDefinition.SplitHalves![door].Name));
        if (plan.Applied.Any(r => r.Kind == ZoneReplacementKind.CommandZone)) Emit(new CommanderReturned(id, card.Owner));
        AnnounceEnterCounters(card, placedCounters);
        // "Shuffle it into its owner's library": that library is shuffled even if the card went elsewhere instead.
        if (plan.Shuffle) Shuffle(owner);

        // "… becomes a copy of … until this leaves the battlefield" ends now.
        if (from == Zone.Battlefield)
        {
            var copies = State.Battlefield.Select(State.GetCard).Where(c => c.CopyEndsWhenLeaves == (id, leavingVersion)).ToList();
            foreach (var copy in copies)
            {
                copy.CopiedDefinition = copy.CopiedBeforeEndOfTurn;
                copy.CopiedBeforeEndOfTurn = null;
                copy.CopyEndsWhenLeaves = null;
            }
            if (copies.Count > 0) RecomputeContinuousEffects();
            // "… phase out until this leaves the battlefield": they phase in now (rule 702.26). "Permanents can't phase in" doesn't
            // end the effect early: they stay phased out, now until their controller's untap step.
            var phasedIn = State.PhasedOutUntilLeaves.Where(u => u.Source == id && u.SourceVersion == leavingVersion).ToList();
            bool phasingInBarred = State.Battlefield.Select(State.GetCard).Any(c => c.HasTextAbilities && c.Definition.PermanentsCantPhaseIn);
            foreach (var entry in phasedIn)
            {
                State.PhasedOutUntilLeaves.Remove(entry);
                if (phasingInBarred) continue;
                State.PhasedOut.RemoveAll(p => p.Card == entry.Card);
                if (State.GetCard(entry.Card).Zone != Zone.Battlefield) continue;
                State.Battlefield.Add(entry.Card);
                if (entry.Tap) State.GetCard(entry.Card).Tapped = true; // "tap that creature as it phases in" (it phases in tapped: no "becomes tapped" event)
                Emit(new PhasedIn(entry.Card));
            }
            if (phasedIn.Count > 0) RecomputeContinuousEffects();
        }
        // "Exile those tokens when [this] leaves the battlefield" triggers (rule 603.7).
        if (from == Zone.Battlefield && State.ExileWhenSourceLeaves.Where(l => l.Source == id && l.SourceVersion == leavingVersion).ToList() is { Count: > 0 } leaveLinks)
        {
            foreach (var link in leaveLinks) State.ExileWhenSourceLeaves.Remove(link);
            _pendingTriggers.Add(new PendingTrigger(id, new Abilities.TriggeredAbility
            {
                Trigger = Abilities.TriggerEvent.Reflexive,
                Effects = new Abilities.Effect[] { new Abilities.ExileListed(leaveLinks.Select(l => (l.Exiled, l.ExiledVersion)).ToList()) },
                Text = $"{card.Name} left the battlefield: exile those tokens.",
            }, lastController) { SourceVersion = leavingVersion });
        }
        // Cards exiled "until this leaves the battlefield" come back (rule 610.3).
        var returning = new List<CardId>();
        if (from == Zone.Battlefield)
            foreach (var link in State.LinkedExiles.Where(l => l.Source == id && l.SourceVersion == leavingVersion).ToList())
            {
                State.LinkedExiles.Remove(link);
                var exiled = State.GetCard(link.Exiled);
                if (exiled.Zone == Zone.Exile && exiled.Version == link.ExiledVersion)
                {
                    returning.Add(link.Exiled);
                    if (link.ToHand) _linkedReturnToHand.Add(link.Exiled);
                }
            }

        // A token that leaves the battlefield ceases to exist (rule 111.7, 704.5d), as does a copy of a spell that leaves the stack (704.5e).
        if (card.Definition.IsToken && to != Zone.Battlefield && to != Zone.Stack)
        {
            owner.GetZone(to).Remove(id);
            card.CeasedToExist = true;
        }
        return returning;
    }

    private async Task DrawAsync(PlayerId playerId, int count = 1)
    {
        // "As long as you have one or fewer cards in hand, if you would draw one or more cards, you draw that many plus one instead":
        // replaces the whole draw event once per such permanent (each applies once, 614.5; the hand hasn't changed in between).
        if (count > 0 && State.GetPlayer(playerId).Hand.Count <= 1)
            count += State.PermanentsControlledBy(playerId).Count(c => c.HasTextAbilities && c.Definition.DrawsOneMoreWithOneOrFewerInHand);
        for (int i = 0; i < count; i++) await DrawOneAsync(playerId, 0);
    }

    /// <summary>
    /// One draw, after replacement effects (rule 614.11): "draw two instead" and "instead that player skips that draw and you draw
    /// a card". When several apply the drawing player chooses one (rule 616.1); each applies once to an event (614.5), and the
    /// draws it makes are new events the others can still replace: with two Archives of Doubling a draw becomes four.
    /// </summary>
    private async Task DrawOneAsync(PlayerId playerId, int depth, IReadOnlySet<CardId>? applied = null)
    {
        applied ??= new HashSet<CardId>();
        var player = State.GetPlayer(playerId);
        // "Players can't draw cards" (draws simply don't happen, so drawing from an empty library loses nothing).
        if (State.Battlefield.Select(State.GetCard).Any(c => c.HasTextAbilities && c.Definition.PlayersCantDraw)) return;
        // "Each opponent can't draw more than one card each turn": a draw beyond the first doesn't happen.
        if (player.CardsDrawnThisTurn >= 1 && State.Battlefield.Select(State.GetCard)
                .Any(c => c.HasTextAbilities && (c.Definition.PlayersDrawAtMostOne || c.Definition.OpponentsDrawAtMostOne && State.OpponentsOf(c.Controller).Contains(playerId)))) return;
        // "If you would draw a card except the first one you draw in each of your draw steps …"
        bool firstInDrawStep = State.Step == Step.Draw && State.ActivePlayer == playerId && !player.DrewInDrawStep;
        if (State.Step == Step.Draw && State.ActivePlayer == playerId) player.DrewInDrawStep = true;
        // Dredge (702.52): the player may replace the draw with a dredge of a card in their graveyard. Asked first, so that declining
        // it lets another replacement apply and each draw that one makes can be dredged in turn (the player's order, 616.1).
        if (depth <= 8)
        {
            // Its own dredge, and dredge a permanent gives it ("land cards in your graveyard have dredge 2"): each instance is a way.
            var grantedLandDredge = State.PermanentsControlledBy(playerId).Where(p => p.HasTextAbilities && p.Definition.GraveyardLandsHaveDredge > 0)
                .Select(p => p.Definition.GraveyardLandsHaveDredge).Distinct().ToList();
            var dredgers = player.Graveyard.Select(State.GetCard)
                .SelectMany(c => (c.Is(Cards.CardType.Land) ? grantedLandDredge.Append(c.Definition.Dredge) : new[] { c.Definition.Dredge }).Distinct().Select(n => (Card: c, N: n)))
                .Where(d => d.N > 0 && d.N <= player.Library.Count).ToList();
            if (dredgers.Count > 0)
            {
                var labels = dredgers.Select(d => $"Dredge {d.N}: {d.Card.Name} (mill {d.N}, return it to your hand)").Prepend("Draw a card").ToList();
                int pick = await ControllerOf(playerId).ChooseOptionAsync(ViewFor(playerId), new Players.OptionRequest("Dredge instead of drawing?", dredgers[0].Card.Id, labels, Players.OptionKind.Other));
                Require(pick >= 0 && pick < labels.Count, "Choose to draw or one of the dredge cards.");
                if (pick > 0)
                {
                    var (dredged, dredgeN) = dredgers[pick - 1];
                    await ApplyAsync(new Abilities.Mill(dredgeN, Abilities.Subject.You), new EffectContext(playerId, dredged, Array.Empty<ChosenTarget>(), Array.Empty<bool>()));
                    if (dredged.Zone == Zone.Graveyard) await MoveCardAsync(dredged.Id, Zone.Hand);
                    Emit(new Events.ChoiceMade(dredged.Id, $"{player.Name} dredges {dredged.Name}"));
                    return;
                }
            }
        }
        var doublers = depth > 8 ? new List<Card>() : State.PermanentsControlledBy(playerId).Where(c => !applied.Contains(c.Id)
            && ((!firstInDrawStep && (c.Replaces & Cards.Replacements.DrawTwoExceptFirstInDrawStep) != 0)
                || (player.Hand.Count == 0 && (c.Replaces & Cards.Replacements.DrawTwoWithEmptyHand) != 0)
                || (c.HasTextAbilities && c.Definition.DrawTwoInstead && (c.Definition.DrawTwoInsteadWhile is not { } drawWhile || Holds(drawWhile, playerId, c))))).ToList();
        // "The first time you would draw a card each turn except the first card you draw during each of your draw steps": only that draw.
        var quadruplers = new List<Card>();
        if (!firstInDrawStep && depth <= 8)
            foreach (var reed in State.PermanentsControlledBy(playerId).Where(c => c.HasTextAbilities && c.Definition.FirstDrawEachTurnFourInstead && c.FirstDrawSeenTurn != State.TurnNumber).ToList())
            {
                reed.FirstDrawSeenTurn = State.TurnNumber;
                if (!applied.Contains(reed.Id)) quadruplers.Add(reed);
            }
        var thief = firstInDrawStep || depth > 8 ? null
            : State.Battlefield.Select(State.GetCard).FirstOrDefault(c => c.Controller != playerId && !applied.Contains(c.Id)
                && (c.Replaces & Cards.Replacements.StealsOpponentsExtraDraws) != 0);
        var options = new List<(Card Card, string Label)>();
        // "If you would draw a card while your library has no cards in it, you win the game instead."
        var maniac = player.Library.Count == 0 ? State.PermanentsControlledBy(playerId).FirstOrDefault(c => c.HasTextAbilities && c.Definition.WinsDrawingFromEmptyLibrary && !applied.Contains(c.Id)) : null;
        if (maniac is not null) options.Add((maniac, $"{maniac.Name}: win the game instead"));
        // "If you would draw a card while your library has no cards in it, skip that draw instead."
        var skipper = player.Library.Count == 0 ? State.PermanentsControlledBy(playerId).FirstOrDefault(c => c.HasTextAbilities && c.Definition.SkipsDrawingFromEmptyLibrary && !applied.Contains(c.Id)) : null;
        if (skipper is not null) options.Add((skipper, $"{skipper.Name}: skip this draw"));
        if (thief is not null) options.Add((thief, $"{thief.Name}: skip this draw ({State.GetPlayer(thief.Controller).Name} draws instead)"));
        options.AddRange(doublers.Select(d => (d, $"{d.Name}: draw two cards instead")));
        options.AddRange(quadruplers.Select(d => (d, $"{d.Name}: draw four cards instead")));
        // "You may instead choose land or nonland and reveal cards until you reveal a card of the chosen kind" (optional).
        var revealers = depth > 8 ? new List<Card>() : State.PermanentsControlledBy(playerId)
            .Where(c => !applied.Contains(c.Id) && c.HasTextAbilities && c.Definition.DrawRevealKindInstead).ToList();
        options.AddRange(revealers.Select(r => (r, $"{r.Name}: choose land or nonland and reveal until one instead")));
        // "If you would draw a card, [you may] … instead" and "the next time you would draw a card this turn, … instead".
        var others = new Dictionary<int, (Card Source, IReadOnlyList<Abilities.Effect> Effects, IReadOnlyList<ChosenTarget> Targets, bool Optional, DrawShield? Shield)>();
        if (depth <= 8)
        {
            foreach (var c in State.Battlefield.Select(State.GetCard).Where(c => (c.Controller == playerId || c.HasTextAbilities && c.Definition.DrawInsteadAnyPlayer)
                         && !applied.Contains(c.Id) && c.HasTextAbilities && c.Definition.DrawInstead is not null
                         && (!c.Definition.DrawInsteadEmptyLibraryOnly || player.Library.Count == 0)
                         && (c.Definition.DrawInsteadWhile is not { } drawInsteadWhile || Holds(drawInsteadWhile, c.Controller, c))).ToList())
            {
                others[options.Count] = (c, c.Definition.DrawInstead!, Array.Empty<ChosenTarget>(), c.Definition.DrawInsteadOptional, null);
                options.Add((c, $"{c.Name}: {c.Definition.DrawInsteadText ?? "instead of drawing"}"));
            }
            // "If a cycling ability of another nonland card would cause you to draw a card, instead exile cards until one shares a card type with it."
            foreach (var cyclone in CyclingDrawReplacers(playerId).Where(c => !applied.Contains(c.Id)).ToList())
            {
                var sharing = new Abilities.ObjectFilter(State.GetCard(_resolvingCycling!.Value).Definition.Types, Controller: Abilities.ControllerFilter.Any);
                others[options.Count] = (cyclone, new Abilities.Effect[] { new Abilities.RevealUntil(sharing, Zone.Exile) { CastFree = true } }, Array.Empty<ChosenTarget>(), false, null);
                options.Add((cyclone, $"{cyclone.Name}: exile cards until one shares a card type with the cycled card, and you may cast it free"));
            }
            foreach (var shield in State.NextDrawShields.Where(s => s.Player == playerId && s.Turn == State.TurnNumber).ToList())
            {
                var shieldSource = State.GetCard(shield.Source);
                others[options.Count] = (shieldSource, shield.Effects, shield.Targets, false, shield);
                options.Add((shieldSource, $"{shieldSource.Name}: {shield.Text}"));
            }
        }
        if (options.Count > 0)
        {
            int pick = options.Count == 1 ? 0 : await ControllerOf(playerId).ChooseOptionAsync(ViewFor(playerId), new Players.OptionRequest(
                "Several replacement effects apply to this draw: choose the one that applies", options[0].Card.Id,
                options.Select(o => o.Label).ToList(), Players.OptionKind.Other));
            Require(pick >= 0 && pick < options.Count, "Choose one of the replacement effects.");
            var chosen = options[pick].Card;
            var nowApplied = new HashSet<CardId>(applied) { chosen.Id };
            if (others.TryGetValue(pick, out var other))
            {
                if (other.Optional && !await ControllerOf(playerId).ChooseYesNoAsync(ViewFor(playerId), new Players.YesNoRequest($"{options[pick].Label}?", chosen.Id)))
                {
                    await DrawOneAsync(playerId, depth, nowApplied); // not applied: the draw (or another replacement) happens
                    return;
                }
                if (other.Shield is { } used) State.NextDrawShields.Remove(used); // "the next time": used up
                Emit(new Events.ChoiceMade(chosen.Id, $"{player.Name}: {options[pick].Label}"));
                await ApplyAllAsync(other.Effects, new EffectContext(playerId, chosen, other.Targets, other.Targets.Select(_ => true).ToArray()));
                return;
            }
            if (chosen == maniac)
            {
                if (!CantWin(playerId))
                    foreach (var opponent in State.OpponentsOf(playerId).ToList())
                        if (!CantLose(opponent)) Lose(opponent, $"{player.Name} won the game ({maniac.Name})");
                return;
            }
            if (chosen == skipper)
            {
                Emit(new Events.ChoiceMade(skipper.Id, $"{player.Name} skips a draw"));
                return;
            }
            if (revealers.Contains(chosen))
            {
                int kind = await ControllerOf(playerId).ChooseOptionAsync(ViewFor(playerId), new Players.OptionRequest(
                    $"{chosen.Name}: instead of drawing, reveal until a land or a nonland card?", chosen.Id,
                    new List<string> { "Land", "Nonland", "Draw the card instead" }, Players.OptionKind.Other));
                Require(kind is >= 0 and <= 2, "Choose land, nonland, or to draw.");
                if (kind == 2)
                {
                    await DrawOneAsync(playerId, depth, nowApplied); // not applied: the other replacement effects may still apply
                    return;
                }
                Emit(new Events.ChoiceMade(chosen.Id, kind == 0 ? "land" : "nonland"));
                var kindFilter = kind == 0 ? new Abilities.ObjectFilter(Types: Cards.CardType.Land, Controller: Abilities.ControllerFilter.Any)
                                           : new Abilities.ObjectFilter(ExcludedTypes: Cards.CardType.Land, Controller: Abilities.ControllerFilter.Any);
                await ApplyAsync(new Abilities.RevealUntil(kindFilter, Zone.Hand), new EffectContext(playerId, chosen, Array.Empty<ChosenTarget>(), Array.Empty<bool>()));
                return;
            }
            if (chosen == thief)
            {
                Emit(new Events.ChoiceMade(thief.Id, $"{player.Name} skips a draw"));
                await DrawOneAsync(thief.Controller, depth + 1, nowApplied);
            }
            else
                for (int n = 0, draws = quadruplers.Contains(chosen) ? 4 : 2; n < draws; n++) await DrawOneAsync(playerId, depth + 1, nowApplied);
            if (doublers.Contains(chosen) && chosen.Definition.DrawTwoInsteadLoseLife is > 0 and var lost)
                await ApplyAsync(new Abilities.LoseLife(lost, Abilities.Subject.You), new EffectContext(playerId, chosen, Array.Empty<ChosenTarget>(), Array.Empty<bool>()));
            return;
        }
        {
            if (player.Library.Count == 0)
            {
                if (State.PermanentsControlledBy(playerId).Any(c => c.HasTextAbilities && c.Definition.WinInsteadOfEmptyLibraryDraw))
                {
                    // "… you win the game instead": the draw is replaced (it doesn't happen), even if this player can't win.
                    if (!CantWin(playerId))
                        foreach (var opponent in State.OpponentsOf(playerId).ToList())
                            if (!CantLose(opponent)) Lose(opponent, $"{player.Name} won the game");
                    return;
                }
                player.AttemptedDrawFromEmptyLibrary = true; // loses at next SBA check (rule 704.5b)
                return;
            }
            var top = player.Library[0];
            // A drawn commander its owner puts into the command zone instead (rule 903.9b) is still a draw: that replacement
            // modifies only where the card goes, and the modified event happens instead of the original (rule 614.6), so the
            // player still drew the top card (rule 121.1). The draw isn't replaced by some different event, so it counts for
            // "cards drawn this turn" and "whenever you draw a card" triggers.
            await MoveCardAsync(top, Zone.Hand);
            Emit(new CardDrawn(playerId, top));
            // "Reveal the first card you draw on each of your turns. Whenever you reveal a land card this way, …"
            if (player.CardsDrawnThisTurn == 1 && State.ActivePlayer == playerId && State.GetCard(top).Zone == Zone.Hand
                && State.PermanentsControlledBy(playerId).Where(c => c.HasTextAbilities && c.Definition.RevealsFirstDrawEachTurn).ToList() is { Count: > 0 } firstDrawRevealers)
            {
                Emit(new CardsRevealed(playerId, new[] { top }));
                foreach (var revealer in firstDrawRevealers)
                    foreach (var ability in revealer.Abilities.OfType<Abilities.TriggeredAbility>().Where(a => a.Trigger == Abilities.TriggerEvent.YouRevealFirstDraw))
                        if (Matches((ability.Filter ?? Abilities.ObjectFilter.Anything) with { Controller = Abilities.ControllerFilter.Any }, State.GetCard(top), playerId, revealer, revealer.Controller))
                            AddPending(revealer.Id, ability, revealer.Controller, new TriggerInfo(top, State.GetCard(top).Version, playerId));
            }
            await MayRevealFirstDrawAsync(player, top);
            // Miracle: the first card a player draws in a turn may be revealed as it's drawn (702.94a).
            if (MiracleCost(State.GetCard(top)) is not null && player.CardsDrawnThisTurn == 1 && State.GetCard(top).Zone == Zone.Hand)
                _pendingTriggers.Add(new PendingTrigger(top, MiracleTrigger, playerId, new TriggerInfo(top, State.GetCard(top).Version, playerId)));
        }
    }

    private void Shuffle(Player player)
    {
        Rng.Shuffle(player.Library);
        // No one knows where any card of a shuffled library is (rule 701.24a).
        foreach (var id in player.Library) State.GetCard(id).KnownTo.Clear();
        RecomputeContinuousEffects(); // "as long as the top card of your library is …"
        Emit(new LibraryShuffled(player.Id));
        foreach (var (observer, abilities) in Observers().Where(o => State.OpponentsOf(o.Card.Controller).Contains(player.Id)))
            foreach (var ability in abilities.Where(a => a.Trigger == Abilities.TriggerEvent.OpponentShufflesLibrary))
                AddPending(observer.Id, ability, observer.Controller, new TriggerInfo(Player: player.Id));
    }

    /// <summary><paramref name="who"/> looks at these cards: they know them where they are, and as they move from there.</summary>
    private void Look(PlayerId who, IEnumerable<CardId> cards)
    {
        foreach (var id in cards) State.GetCard(id).KnownTo.Add(who);
    }

    /// <summary>Revealed cards (rule 701.20a): every player knows them.</summary>
    private void RevealToAll(IEnumerable<CardId> cards)
    {
        foreach (var id in cards) State.GetCard(id).KnownTo.UnionWith(State.Players.Select(p => p.Id));
    }

    /// <summary>
    /// Cards just put into a library together in an order only <paramref name="arranger"/> sees (rule 401.4), or in a random
    /// order (null): when more than one of them went there, the other players can no longer tell which card is where.
    /// </summary>
    private void PlacedInUnseenOrder(IEnumerable<CardId> cards, PlayerId? arranger)
    {
        var placed = cards.Where(id => State.GetCard(id).Zone == Zone.Library).ToList();
        if (placed.Count < 2) return;
        foreach (var id in placed) State.GetCard(id).KnownTo.RemoveWhere(p => p != arranger);
        KnowledgeLost?.Invoke();
    }

    /// <summary>"You may look at the top card of your library any time": the player knows that card.</summary>
    private void NoteLibraryTopLooks()
    {
        foreach (var player in State.Players)
            if (player.Library.Count > 0 && ViewBuilder.MayLookAtLibraryTop(State, player.Id))
                State.GetCard(player.Library[0]).KnownTo.Add(player.Id);
        // "You may look at cards exiled with this": once allowed, a player goes on seeing them (rule 406.3).
        foreach (var keeper in State.Battlefield.Select(State.GetCard).Where(c => c.Definition.MayLookAtCardsExiledWithThis && c.HasTextAbilities).ToList())
            foreach (var card in State.Cards.Values.Where(c => c.Zone == Zone.Exile && c.ExiledWith == (keeper.Id, keeper.Version))) card.KnownTo.Add(keeper.Controller);
        // Cards an effect keeps revealed (an opponent's hand, the top card of a library) are known to those who see them.
        foreach (var viewer in State.Players)
            foreach (var player in State.Players)
            {
                if (player.Library.Count > 0 && ViewBuilder.RevealedByEffect(State, State.GetCard(player.Library[0]), viewer.Id))
                    State.GetCard(player.Library[0]).KnownTo.Add(viewer.Id);
                if (player.Id != viewer.Id && player.Hand.Count > 0 && ViewBuilder.RevealedByEffect(State, State.GetCard(player.Hand[0]), viewer.Id))
                    foreach (var id in player.Hand) State.GetCard(id).KnownTo.Add(viewer.Id);
            }
    }

    /// <summary>What players learn from an event as it happens: revealed cards, and hands looked at.</summary>
    private void NoteKnowledge(GameEvent e)
    {
        switch (e)
        {
            case CardsRevealed r: RevealToAll(r.Cards); break;
            case HandRevealed h: RevealToAll(h.Cards); break;
            case HandLookedAt l: Look(l.Looker, l.Cards); break;
            case LibraryTopLookedAt t: Look(t.Looker, t.Cards); break;
        }
        NoteLibraryTopLooks();
    }
}
