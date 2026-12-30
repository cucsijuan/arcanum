// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;

namespace Arcanum.Engine;

/// <summary>Mutate (rule 702.140) and permanents represented by several cards (rule 731).</summary>
public sealed partial class Game
{
    /// <summary>Where one card of a merged permanent goes as the permanent leaves; <paramref name="By"/>: the effect that sends this card alone somewhere else.</summary>
    private readonly record struct PartMove(CardId Card, Zone To, ZoneReplacement? By = null);

    /// <summary>"You may cast this card from your graveyard using its mutate ability."</summary>
    private static bool MutateFromGraveyard(Card card) =>
        card.Zone == Zone.Graveyard && card.Definition.MutateFromGraveyard && card.PrintedDefinition.Mutate is not null;

    /// <summary>Cast for its mutate cost it needs a non-Human creature with its owner to target (rules 702.140a, 601.2c).</summary>
    private bool CanMutate(Card card, PlayerId caster, CastingChoices c)
    {
        bool before = card.Mutating;
        card.Mutating = true;
        try { return HasLegalTargets(CastingTargets(card.Definition), caster, card.Id) && CanPayToCast(card, caster, c); }
        finally { card.Mutating = before; }
    }

    /// <summary>
    /// A mutating creature spell resolves (rule 702.140c): it doesn't enter the battlefield but merges with the creature, on top of it or under it
    /// as its controller chooses. The creature is the same object as before (rule 731.2c), with its counters, damage and attachments.
    /// </summary>
    private async Task MutateAsync(SpellOnStack spell, Card card, Card onto)
    {
        var who = spell.Controller;
        string before = onto.TurnedFaceDown ? "the face-down creature" : onto.Name;
        var options = new[] { $"On top of {before}", $"Under {before}" };
        int pick = await ControllerOf(who).ChooseOptionAsync(ViewFor(who), new OptionRequest(
            $"Put {card.Name} on top of {before} or under it?", card.Id, options, OptionKind.MutateOver) { About = onto.Id });
        Require(pick is 0 or 1, "Choose on top or under.");
        bool onTop = pick == 0;

        var was = (card.Id, card.Version);
        string name = card.Name;
        bool haste = card.HasteOnEnter | _copiesGainHaste.Remove(card.Id), hasteAndSacrifice = _copiesGainHasteAndSacrifice.Remove(card.Id) | State.HasteAndSacrificeOnEnter.Remove(was);
        card.LastOnStack = (card.Version, ManaValueOf(card));
        card.LastStackName = card.Name;
        card.ResetStatus();
        card.Zone = Zone.Battlefield;
        card.MergedInto = onto.Id;
        onto.MergeWith(card, onTop, NewTimestamp());
        onto.TimesMutated++;

        // What referred to the spell or changed it now refers to the permanent (rule 702.140f).
        foreach (var list in new[] { State.LastingEffects, State.UntilEndOfTurn })
            for (int i = 0; i < list.Count; i++)
                if (list[i].Card == was.Id && list[i].Version == was.Version) list[i] = list[i] with { Card = onto.Id, Version = onto.Version };
        if (State.SubtypesOnEnter.Remove(was, out var subtypes))
            State.LastingEffects.Add(new UntilEndOfTurnEffect(onto.Id, onto.Version, 0, 0, Array.Empty<Keyword>()) { AddSubtypes = subtypes.ToList(), Timestamp = NewTimestamp() });
        if (State.AbilitiesOnEnter.Remove(was, out var gained))
            State.LastingEffects.Add(new UntilEndOfTurnEffect(onto.Id, onto.Version, 0, 0, Array.Empty<Keyword>())
                { Abilities = gained.Select(a => BindGranter(a, onto.Controller)).ToList(), Timestamp = NewTimestamp() });
        if (haste)
            State.UntilEndOfTurn.Add(new UntilEndOfTurnEffect(onto.Id, onto.Version, 0, 0, new[] { Keyword.Haste }) { Timestamp = NewTimestamp() });
        if (hasteAndSacrifice)
            State.LastingEffects.Add(new UntilEndOfTurnEffect(onto.Id, onto.Version, 0, 0, new[] { Keyword.Haste })
                { Abilities = new AbilityDefinition[] { BindGranter(SacrificeThisAtEndStep, who) }, Timestamp = NewTimestamp() });
        RecomputeContinuousEffects();
        Emit(new CreatureMutated(onto.Id, card.Id, onTop, before, name));
        Emit(new SpellResolved(card.Id));
    }

    /// <summary>"Whenever this creature mutates" of every card it is represented by, and "whenever a creature you control mutates" (rule 702.140d).</summary>
    private void CollectMutateTriggers(CreatureMutated e)
    {
        var mutated = State.GetCard(e.Creature);
        if (mutated.Zone != Zone.Battlefield) return;
        var about = new TriggerInfo(mutated.Id, mutated.Version, mutated.Controller);
        foreach (var ability in TriggerAbilitiesOf(mutated).Where(a => a.Trigger == TriggerEvent.Mutates && a.Filter is null).ToList())
            AddPending(mutated.Id, ability, mutated.Controller, about);
        foreach (var (observer, abilities) in Observers())
            foreach (var ability in abilities.Where(a => a.Trigger == TriggerEvent.Mutates && a.Filter is not null))
                if (Matches(ability.Filter!, mutated, mutated.Controller, observer, observer.Controller))
                    AddPending(observer.Id, ability, observer.Controller, about);
    }

    /// <summary>The library a card is moving to is shuffled right after ("shuffles it into their library").</summary>
    private bool _shuffledAfterMove;

    /// <summary>
    /// Decides where each card of a merged permanent goes as the permanent leaves the battlefield (rule 731.3). They go together, except that a
    /// commander among them may go to the command zone from a hand or library (rule 903.9b), and that a replacement effect about cards still
    /// applies to the cards of a permanent that is a token (rule 731.3e). Put into a library, their owner arranges them.
    /// </summary>
    private async Task<IReadOnlyList<PartMove>> PlanPartsAsync(Card card, Zone to, bool shuffle, bool canAsk)
    {
        var moves = new List<PartMove>();
        foreach (var part in card.Merged!.Select(m => m.Card))
        {
            if (to is Zone.Hand or Zone.Library && part.IsCommanderCard && Config.Commander is not null)
            {
                if (!canAsk) throw new InvalidOperationException($"Moving {card.Name} to {to} needs a replacement choice: move it with MoveCardAsync.");
                if (await ControllerOf(part.Owner).ChooseYesNoAsync(ViewFor(part.Owner),
                        new YesNoRequest($"Put {part.PrintedDefinition.Name} into the command zone instead of your {to.ToString().ToLowerInvariant()}?", card.Id)))
                {
                    moves.Add(new PartMove(part.Id, Zone.Command));
                    continue;
                }
            }
            if (to == Zone.Graveyard && card.Definition.IsToken && !part.PrintedDefinition.IsToken
                && AboutCardsGoingToGraveyard(part.Owner, Zone.Battlefield, card.Controller).ToList() is { Count: > 0 } aboutCards)
            {
                var chosen = aboutCards[0];
                if (aboutCards.Count > 1)
                {
                    if (!canAsk) throw new InvalidOperationException($"Moving {card.Name} to {to} needs a replacement choice: move it with MoveCardAsync.");
                    int index = await ControllerOf(card.Controller).ChooseOptionAsync(ViewFor(card.Controller), new OptionRequest(
                        $"{part.PrintedDefinition.Name} would be put into the graveyard: choose which replacement applies", card.Id, aboutCards.Select(o => Describe(o, part)).ToList(), OptionKind.Other));
                    Require(index >= 0 && index < aboutCards.Count, "Choose one of the listed replacements.");
                    chosen = aboutCards[index];
                }
                moves.Add(new PartMove(part.Id, Zone.Exile, chosen));
                continue;
            }
            moves.Add(new PartMove(part.Id, to));
        }
        if (to == Zone.Library && !shuffle && canAsk
            && moves.Where(m => m.To == Zone.Library && !State.GetCard(m.Card).PrintedDefinition.IsToken).Select(m => m.Card).ToList() is { Count: > 1 } together)
        {
            var ordered = (await OrderAsync(card.Owner, together, "Choose the next card from the top", card, asPrinted: true)).ToList();
            moves = moves.Where(m => !ordered.Contains(m.Card)).Concat(ordered.Select(id => new PartMove(id, Zone.Library))).ToList();
        }
        return moves;
    }

    /// <summary>Everything a merged permanent was represented by, but the card that carries it, goes to its place (rule 731.3); its own card already has.</summary>
    private void MoveParts(Card card, IReadOnlyList<PartMove> parts, bool toBottom)
    {
        foreach (var move in parts.Where(p => p.Card != card.Id))
        {
            var part = State.GetCard(move.Card);
            part.Zone = move.To;
            part.EnteredFrom = Zone.Battlefield;
            part.ZoneChangedTurn = State.TurnNumber;
            part.LeftBattlefieldTurn = State.TurnNumber;
            foreach (var p in State.Players) part.KnownTo.Add(p.Id);
            NoteCommanderMove(part, move.To);
            if (part.PrintedDefinition.IsToken) part.CeasedToExist = true; // rules 111.7, 731.3e
            else State.GetPlayer(part.Owner).GetZone(move.To).Add(part.Id);
            if (move.By is null && move.To == Zone.Exile)
            {
                part.ExiledWith = card.ExiledWith;
                part.FaceDown = card.FaceDown;
                foreach (var (kind, n) in card.Counters) part.Counters[kind] = n;
            }
        }
        foreach (var move in parts.Where(p => p.By is not null))
        {
            var part = State.GetCard(move.Card);
            var by = move.By!.Value;
            if (by.Kind == ZoneReplacementKind.ExiledWithVoidCounter) part.Counters[CounterKind.Void] = part.CounterCount(CounterKind.Void) + 1;
            if (by.Kind == ZoneReplacementKind.ExiledInsteadOfOpponentsGraveyard && (by.By!.Definition.ExtraRules & ExtraRules.OpponentsCardsExiledWithThis) != 0)
                part.ExiledWith = (by.By.Id, by.By.Version);
        }
        // In a library they lie together, in the order chosen.
        var inLibrary = parts.Where(p => p.To == Zone.Library && !State.GetCard(p.Card).PrintedDefinition.IsToken).Select(p => p.Card).ToList();
        if (inLibrary.Count == 0) return;
        var library = State.GetPlayer(card.Owner).Library;
        library.RemoveAll(inLibrary.Contains);
        library.InsertRange(toBottom ? library.Count : 0, inLibrary);
    }

    /// <summary>The other cards of a merged permanent that left are announced after it.</summary>
    private void AnnouncePartsMoved(Card card)
    {
        foreach (var (part, version) in card.LeftWith?.Others ?? Array.Empty<(Card, int)>())
            if (part.Version == version) Emit(new MergedPartMoved(part.Id, part.Owner, part.Zone, card.Id));
    }

    /// <summary>
    /// The cards an effect finds when it looks for the object <paramref name="card"/> was as <paramref name="version"/>: several if it left the
    /// battlefield as one permanent with others (rule 731.3c, 712.4c). A token that ceased to exist isn't found.
    /// </summary>
    private static IEnumerable<Card> FoundWith(Card card, int version)
    {
        if (card.Version == version && !card.CeasedToExist) yield return card;
        if (card.LeftWith is not { } left || left.Version != version) yield break;
        foreach (var (part, partVersion) in left.Others)
            if (part.Version == partVersion && !part.CeasedToExist) yield return part;
    }

    /// <summary>An effect that exiles it can return it later: it isn't a token, or not only that.</summary>
    private static bool CanBeFoundLater(Card card) => !card.PrintedDefinition.IsToken || FoundWith(card, card.Version).Any();

    /// <summary>
    /// The cards a subject names, with those that left the battlefield as one permanent with them when the effect follows that permanent
    /// ("exile target creature, then return it"); a card chosen or targeted where it is now is only itself.
    /// </summary>
    private IEnumerable<Card> WithTheirParts(Subject subject, EffectContext ctx, IEnumerable<Card> named)
    {
        switch (subject.Kind)
        {
            case SubjectKind.Triggered when ctx.Trigger is { Subject: { } id } info && State.GetCard(id).LeftWith is { } left && left.Version == info.SubjectVersion:
                return FoundWith(State.GetCard(id), left.Version).ToList();
            case SubjectKind.Target or SubjectKind.EachTarget or SubjectKind.ExiledThisWay or SubjectKind.ExiledForCost or SubjectKind.Sacrificed or SubjectKind.Chosen or SubjectKind.Batch
                or SubjectKind.TargetsNotChosen:
                var cards = named.ToList();
                if (!cards.Any(Leads)) return cards;
                return cards.SelectMany(c => Leads(c) ? FoundWith(c, c.Version) : new[] { c }).Distinct().ToList();
            default:
                return named;
        }

        bool Leads(Card c) => c.LeftWith is { } left && left.Version == c.Version && c.Zone != Zone.Battlefield
                              && !ctx.Targets.Any(t => t.Target.Card == c.Id && t.Version == c.Version) && !ctx.Results.ChosenElsewhere.Contains((c.Id, c.Version));
    }

    /// <summary>A permanent represented by a double-faced card can't be turned face down once it's merged and face up (rule 731.2j).</summary>
    private static bool HasDoubleFacedPart(Card card) => card.Merged?.Any(m => m.Card.PrintedDefinition.BackFace is not null) == true;

    /// <summary>Transforming a merged permanent turns each of its double-faced cards to its other face (rule 731.2i).</summary>
    private bool TransformParts(Card card, bool byDayNight)
    {
        if (card.Has(Keyword.CantTransform) || !byDayNight && (card.Has(Keyword.Daybound) || card.Has(Keyword.Nightbound))) return false;
        var turning = card.Merged!.Select(m => m.Card).Where(c => c.PrintedDefinition.BackFace is { } back
            && (c.Transformed ? c.PrintedDefinition : back) is var into && !into.Is(CardType.Instant) && !into.Is(CardType.Sorcery)).ToList();
        if (turning.Count == 0) return false;
        if (State.Battlefield.Select(State.GetCard).Any(c => c.HasTextAbilities && c.Definition.CantTransform is { } banned && Matches(banned, card, card.Controller, c, c.Controller))) return false;
        foreach (var part in turning) part.Transformed = !part.Transformed;
        card.TransformCount++;
        RecomputeContinuousEffects();
        if (card.AttachedPlayer is not null && card.Definition.EnchantTarget is null) card.AttachedPlayer = null;
        Emit(new PermanentTransformed(card.Id, card.Merged![0].Card.Transformed) { ByDayNight = byDayNight });
        return true;
    }
}
