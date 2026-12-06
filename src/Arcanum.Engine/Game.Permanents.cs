// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.State;

namespace Arcanum.Engine;

/// <summary>The one path for tapping and untapping permanents (rule 701.26), so "becomes tapped" triggers and conditions always see it.</summary>
public sealed partial class Game
{
    /// <summary>Taps a permanent that is untapped, announcing it. Nothing happens if it is already tapped.</summary>
    private void Tap(Card card, Core.PlayerId? by = null)
    {
        if (card.Tapped) return;
        card.Tapped = true;
        Emit(new PermanentTapped(card.Id) { By = by });
        if (WatchesLandsWhileTapped(card)) RecomputeContinuousEffects();
    }

    /// <summary>"If this creature is tapped": lands' mana abilities change as it taps and untaps.</summary>
    private static bool WatchesLandsWhileTapped(Card card) =>
        card.HasTextAbilities && (card.Definition.ExtraRules & Cards.ExtraRules.LandsTappedAddOneAndDamageWhileTapped) != 0;

    /// <summary>
    /// Untaps a permanent that is tapped, announcing it. Nothing happens if it is already untapped. A permanent with a stun counter
    /// stays tapped and loses one stun counter instead, whatever is untapping it (rule 122.1d).
    /// </summary>
    private void Untap(Card card)
    {
        if (!card.Tapped || card.Has(Cards.Keyword.CantBecomeUntapped)) return;
        if (card.CounterCount(Abilities.CounterKind.Stun) > 0)
        {
            RemoveCountersFrom(card, Abilities.CounterKind.Stun, 1);
            return;
        }
        card.Tapped = false;
        State.DoesntUntapWhileSourceTapped.RemoveAll(l => l.Source == card.Id); // "for as long as this remains tapped" is over
        Emit(new PermanentUntapped(card.Id));
        if (WatchesLandsWhileTapped(card)) RecomputeContinuousEffects();
    }

    /// <summary>
    /// A permanent that is still choosing "as it enters" (pay life or enter tapped, reveal or enter tapped) enters tapped:
    /// it never becomes tapped, so there is no event (rule 614.1c).
    /// </summary>
    /// <summary>
    /// "If a creature you control would enter while you control an attacking creature, instead it enters tapped and attacking": it
    /// attacks the player (or a planeswalker's controller) one of the attackers attacks, its controller choosing among several (rule 508.4).
    /// </summary>
    private void EnterAttackingIfReplaced(Card card)
    {
        if (!card.IsCreature || State.Combat is not { } combat) return;
        var mine = combat.Attacks.Where(a => a.Attacker != card.Id && State.GetCard(a.Attacker) is { Zone: Zone.Battlefield } at && at.Controller == card.Controller).ToList();
        if (mine.Count == 0 || !State.PermanentsControlledBy(card.Controller).Any(p => p.Id != card.Id && p.HasTextAbilities && p.Definition.CreaturesEnterAttackingWhileAttacking)) return;
        card.Tapped = true;
        combat.Attacks.RemoveAll(a => a.Attacker == card.Id);
        var defenders = combat.Attacks.Select(a => a.Defender).Distinct().ToList();
        combat.Attacks.Add(new AttackInfo { Attacker = card.Id, Defender = mine[0].Defender });
        if (defenders.Count > 1) State.PendingAttackDefenderChoices.Add((card.Id, card.Version));
    }

    /// <summary>The controller of a creature that entered attacking picks the defending player it attacks.</summary>
    private async Task ChooseEnteredAttackersDefendersAsync()
    {
        while (State.PendingAttackDefenderChoices.Count > 0)
        {
            var (id, version) = State.PendingAttackDefenderChoices[0];
            State.PendingAttackDefenderChoices.RemoveAt(0);
            var card = State.GetCard(id);
            if (card.Version != version || card.Zone != Zone.Battlefield || State.Combat is not { } combat) continue;
            var defenders = combat.Attacks.Where(a => a.Attacker != id).Select(a => a.Defender).Distinct().ToList();
            if (defenders.Count < 2 || combat.Attacks.FirstOrDefault(a => a.Attacker == id) is not { } current) continue;
            var picked = await ChooseOpponentAsync(card.Controller, card, $"Choose the player {card.Name} attacks", defenders) ?? current.Defender;
            if (picked == current.Defender) continue;
            combat.Attacks.Remove(current);
            combat.Attacks.Add(new AttackInfo { Attacker = id, Defender = picked });
        }
    }

    /// <summary>
    /// "Whenever an opponent activates an ability of a source with the chosen name": every activated ability counts, mana abilities
    /// included, wherever the source is.
    /// </summary>
    private void QueueOpponentActivatedAnyAbility(PlayerId activator, Card source)
    {
        foreach (var (observer, abilities) in Observers().Where(o => State.OpponentsOf(o.Card.Controller).Contains(activator)))
            foreach (var watching in abilities.Where(a => a.Trigger == TriggerEvent.OpponentActivatesAnyAbility))
                if (Matches((watching.Filter ?? ObjectFilter.Anything) with { Controller = ControllerFilter.Any }, source, source.Controller, observer, observer.Controller))
                    AddPending(observer.Id, watching, observer.Controller, new TriggerInfo(source.Id, source.Version, activator));
    }

    private void EnterTapped(Card card)
    {
        if (card.Is(Cards.CardType.Land) && Has(card.Controller, Cards.Replacements.YourLandsEnterUntapped)) return; // "lands you control enter untapped"
        card.Tapped = true;
    }
}
