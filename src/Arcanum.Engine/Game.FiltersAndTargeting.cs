// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;

namespace Arcanum.Engine;

public sealed partial class Game
{
    /// <summary>The object version the trigger being put on the stack or resolving is about (with <see cref="_triggeredSubject"/>).</summary>
    private int _triggeredSubjectVersion;

    /// <summary>
    /// Filter parts about keywords lacked, power against toughness, owners, the triggering object, the resolving spell's X and
    /// what a spell targets. <paramref name="power"/>, <paramref name="toughness"/> and <paramref name="hasKeyword"/> are the
    /// object's as <see cref="Matches"/> judges it (as it last existed, when asked to).
    /// </summary>
    private bool MatchesOriginsFilters(ObjectFilter filter, Card obj, int power, int toughness, Func<Keyword, bool> hasKeyword, PlayerId sourceController)
    {
        if (filter.WithoutKeywords is { Count: > 0 } without && without.Any(hasKeyword)) return false;
        if (filter.NotSubtypes is { Count: > 0 } notSubtypes && notSubtypes.Any(obj.HasSubtype)) return false;
        if (filter.AllSubtypes is { Count: > 0 } allSubtypes && !allSubtypes.All(obj.HasSubtype)) return false;
        if (filter.Devoid && !obj.Definition.Devoid) return false;
        if (!MatchesMoonsFilters(filter, obj, sourceController)) return false;
        if (filter.InZone is { } zone && obj.Zone != zone) return false;
        if (filter.NotInZone is { } notZone && obj.Zone == notZone) return false;
        if (filter.HasAwaken && !obj.Definition.CleaveIsAwaken) return false;
        if (filter.NotPutThereThisCombat && State.Combat is not null && obj.GraveyardCombat == (State.TurnNumber, State.CombatsThisTurn)) return false;
        if (filter.HasNonManaActivatedAbility && !obj.Abilities.OfType<ActivatedAbility>().Any(a => !IsManaAbilityOf(a))) return false;
        if (filter.EvenManaValue && ManaValueOf(obj) % 2 != 0) return false;
        if (filter.OddManaValue && ManaValueOf(obj) % 2 == 0) return false;
        if (filter.NoXInCost && obj.Definition.ManaCost.XCount > 0) return false;
        if (filter.HasAdventure && (obj.Definition.Adventure is null || obj.Definition.AlternativeSpellKind != "Adventure")) return false;
        if (filter.HasKicker && !obj.Definition.Keywords.Any(k => k is "Kicker" or "Multikicker")) return false;
        if (filter.BlockedThisTurn && !State.BlocksThisTurn.Any(b => b.Blocker == obj.Id && b.BlockerVersion == obj.Version)) return false;
        if (filter.ControllerGraveyardAtLeast is { } buried && State.GetPlayer(obj.Controller).Graveyard.Count < buried) return false;
        if (filter.HasFlashback && obj.Definition.Flashback is null && obj.Definition.FlashbackExtra is null
            && !HasGrantedFlashback(obj)) return false;
        if (filter.PowerNotEqualToughness && power == toughness) return false;
        if (filter.NotOwnedByYou && obj.Owner == sourceController) return false;
        if (filter.HasMutate && obj.Definition.Mutate is null) return false;
        if (filter.OwnedByOpponent && !State.OpponentsOf(sourceController).Contains(obj.Owner)) return false;
        if (filter.NotOwnedByItsController && obj.Owner == obj.Controller) return false;
        if (filter.OwnedByYou && obj.Owner != sourceController) return false;
        if (filter.AttackedThisTurn && obj.AttacksThisTurn == 0) return false;
        if (filter.AttackedThisCombat && (obj.AttackedCombat != State.CombatSerial || State.Combat is null)) return false;
        if (filter.AmongFound && !(_triggeredFound?.Contains(obj.Id) ?? false)) return false;
        if (filter.EnteredThisTurn && !(obj.Zone == Zone.Battlefield && obj.ZoneChangedTurn == State.TurnNumber)) return false;
        if (filter.OpponentOf is { } fixedPlayer && !State.OpponentsOf(fixedPlayer).Contains(obj.Controller)) return false;
        if (filter.Modified && !IsModified(obj)) return false;
        if (filter.Blocked && State.Combat?.FindAttack(obj.Id) is not { IsBlocked: true }) return false;
        if (filter.Unblocked && (State.Step is not (Step.DeclareBlockers or Step.CombatDamage or Step.EndCombat) || State.Combat?.FindAttack(obj.Id) is not { IsBlocked: false })) return false;
        if (filter.Monstrous && !obj.Monstrous) return false;
        if (filter.FirstTappedThisTurn && !(obj.TapTurn == State.TurnNumber && obj.TapsThisTurn == 1)) return false;
        if (filter.CastUsingTeamwork && !(obj.AdditionalCostPaid && obj.Definition.OptionalAdditionalCost is { Teamwork: true })) return false;
        if (filter.AttackingAlone && !(State.Combat is { } alone && alone.Attacks.Count == 1 && alone.Attacks[0].Attacker == obj.Id)) return false;
        // "Each other creature": a different object from the one the trigger is about (the same card back as a new object counts, rule 400.7).
        if (filter.NotTriggered && _triggeredSubject is { } about && obj.Id == about && obj.Version == _triggeredSubjectVersion) return false;
        // "Another target card" after "whenever a creature dies": not that creature's card, in whatever zone it went to.
        if (filter.NotTriggeredCard && _triggeredSubject == obj.Id) return false;
        if (filter.SingleTargetSpell && !(State.Stack.OfType<SpellOnStack>().FirstOrDefault(s => s.Card == obj.Id) is { } single
                                         && single.Targets.Select(t => t.Target).Where(t => t != Target.None).Distinct().Count() == 1)) return false;
        if (filter.LesserManaValueThanTriggered && !(_triggeredSubject is { } lesserThan && ManaValueOf(obj) < ManaValueOf(State.GetCard(lesserThan)))) return false;
        if (filter.SameManaValueAsTriggered && !(_triggeredSubject is { } same && ManaValueOf(obj) == ManaValueOf(State.GetCard(same)))) return false;
        if (filter.AtMostManaValueOfTriggered && !(_triggeredSubject is { } atMost && ManaValueOf(obj) <= ManaValueOf(State.GetCard(atMost)))) return false;
        if (filter.MaxManaValueTriggeredCounters && !(_triggeredSubject is { } counted
                                                      && ManaValueOf(obj) <= TriggeredCounterTotal(State.GetCard(counted), _triggeredSubjectVersion))) return false;
        if (filter.MaxManaValueX && (_announcedX < 0 || ManaValueOf(obj) > _announcedX)) return false;
        if (filter.ManaValueLessThanX && (_announcedX < 0 || ManaValueOf(obj) >= _announcedX)) return false;
        if (filter.MaxToughnessX && (_announcedX < 0 || obj.Toughness > _announcedX)) return false;
        if (filter.TargetsYou && !(obj.Zone == Zone.Stack && State.Stack.OfType<SpellOnStack>().FirstOrDefault(s => s.Card == obj.Id) is { } spell
                                   && spell.Targets.Any(t => t.Target.Player == sourceController))) return false;
        if (filter.OnlyCreatureOfItsController && State.PermanentsControlledBy(obj.Controller).Any(c => c.Id != obj.Id && c.IsCreature)) return false;
        if (filter.TargetsAPlayer && !(obj.Zone == Zone.Stack && State.Stack.OfType<SpellOnStack>().FirstOrDefault(s => s.Card == obj.Id) is { } atPlayer
                                       && atPlayer.Targets.Any(t => t.Target.Player is not null))) return false;
        if (filter.SpellNumberOfTurn is { } nth && !(obj.Zone == Zone.Stack && obj.WasCast && obj.SpellNumberOfTurn == nth)) return false;
        if (filter.TargetsYourPermanent && !(obj.Zone == Zone.Stack && State.Stack.OfType<SpellOnStack>().FirstOrDefault(s => s.Card == obj.Id) is { } atYours
                                   && atYours.Targets.Any(t => t.Target.Card is { } yc && State.GetCard(yc) is { Zone: Zone.Battlefield } yp && yp.Controller == sourceController))) return false;
        if (filter.TargetsYouOrYourPermanent && !(obj.Zone == Zone.Stack && State.Stack.OfType<SpellOnStack>().FirstOrDefault(s => s.Card == obj.Id) is { } yours
                                   && yours.Targets.Any(t => t.Target.Player == sourceController
                                       || (t.Target.Card is { } tc && State.GetCard(tc) is { Zone: Zone.Battlefield } tp && tp.Controller == sourceController)))) return false;
        return true;
    }

    /// <summary>
    /// "You may change a target of target spell or ability to this creature" (rule 115.7): the controller picks one target of
    /// the spell or ability (whatever its number of targets) for which this permanent is a legal choice, or none. The change
    /// is made only if the permanent is still the object that put the ability on the stack and is on the battlefield, and
    /// only to a legal target: it must meet that target's requirement, not be chosen twice for the same "target" word, and
    /// keep the rules between the spell's targets.
    /// </summary>
    private async Task ChangeTargetToSourceAsync(ChangeTarget ct, EffectContext ctx)
    {
        var source = ctx.Source;
        if (ct.ToAttached)
        {
            if (CardsFor(new Subject(SubjectKind.Attached), ctx).FirstOrDefault() is not { Zone: Zone.Battlefield } host) return;
            source = host;
        }
        else if (!SourceOnBattlefield(ctx)) return;
        var target = ct.What.Kind == SubjectKind.Target ? ctx.TargetAt(ct.What.Index) : null;
        if (ct.What.Kind == SubjectKind.Triggered && ctx.Trigger?.Subject is { } triggeredSpell) target = Target.Of(triggeredSpell);
        var item = target is { StackObject: { } so } ? State.Stack.FirstOrDefault(s => s.Id == so)
            : target is { Card: { } targetedSpell } ? State.Stack.OfType<SpellOnStack>().FirstOrDefault(s => s.Card == targetedSpell) : null;
        if (item is null || item.Targets.Count == 0) return;
        var ability = item switch
        {
            SpellOnStack sp => sp.Ability ?? CastingTargets(State.GetCard(sp.Card).Definition),
            AbilityOnStack ab => ab.Ability,
            _ => null,
        };
        if (ability is null || ability.Targets.Count == 0) return;

        var newTarget = Target.Of(source.Id);
        var saved = _triggeredPlayer;
        _triggeredPlayer = (item as AbilityOnStack)?.Trigger?.Player;
        var changeable = new List<int>();
        try
        {
            for (int i = 0; i < item.Targets.Count; i++)
            {
                var current = item.Targets[i].Target;
                if (current.IsNone || current == newTarget) continue;
                if (!LegalTargets(SpecAt(ability, i), item.Controller, item.SourceCard).Contains(newTarget)) continue;
                var after = item.Targets.Select(t => t.Target).ToList();
                after[i] = newTarget;
                // The same object only once for one "target" word (115.3), and the rules between the targets (601.2c).
                bool repeated = after.Where((t, j) => j != i && t == newTarget && SpecAt(ability, j) == SpecAt(ability, i)).Any();
                bool allowed = Enumerable.Range(0, after.Count).All(k => TargetAllowed(ability, k, after[k], after.Take(k).ToList()));
                if (!repeated && allowed) changeable.Add(i);
            }
        }
        finally { _triggeredPlayer = saved; }
        if (changeable.Count == 0) return;

        string Describe(Target t) => t.Card is { } c ? State.GetCard(c).Name : t.Player is { } p ? State.GetPlayer(p).Name : "a spell or ability";
        var labels = changeable.Select(i => $"Change the target {Describe(item.Targets[i].Target)} to {source.Name}").ToList();
        if (!ct.Must) labels.Add("Don't change a target");
        int pick = await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller),
            new OptionRequest($"Change a target of {State.GetCard(item.SourceCard).Name} to {source.Name}?", source.Id, labels, OptionKind.Other));
        Require(pick >= 0 && pick < labels.Count, "Choose one of the options.");
        if (pick == changeable.Count) return;
        int index = State.Stack.IndexOf(item);
        var targets = item.Targets.ToList();
        targets[changeable[pick]] = new ChosenTarget(newTarget, source.Version);
        State.Stack[index] = item with { Targets = targets };
        if (State.Stack[index] is SpellOnStack retargeted) _spellsOnStack[(retargeted.Card, State.GetCard(retargeted.Card).Version)] = retargeted;
        QueueBecameTarget(State.Stack[index], new[] { source.Id });
    }

    /// <summary>
    /// "This creature can't be the target of nongreen spells or abilities from nongreen sources": the card's restriction on what
    /// may target it, matched against the spell or the ability's source (as it last existed if it has left the battlefield).
    /// It applies to every player's spells and abilities.
    /// </summary>
    private bool CantBeTargetedBy(Card card, Card source) =>
        card.Definition.CantBeTargetedBy is { } restriction && card.HasTextAbilities
        // "… abilities from artifact sources your opponents control": a spell (its source is on the stack) or a friendly source can still target it.
        && (!card.Definition.CantBeTargetedByOnlyOpponentsAbilities || source.Zone != Zone.Stack && State.OpponentsOf(card.Controller).Contains(source.Controller))
        // "… of blue or black spells": only a spell (being cast, or on the stack) is stopped, not an ability.
        && (!card.Definition.CantBeTargetedByOnlyOpponents || State.OpponentsOf(card.Controller).Contains(source.Controller))
        && (!card.Definition.CantBeTargetedByOnlySpells || !_abilityTargeting && source.Zone != Zone.Battlefield)
        && Matches(restriction with { Controller = ControllerFilter.Any }, source, source.Controller, card, card.Controller,
            lastKnown: source.Zone is not (Zone.Battlefield or Zone.Stack));
}
