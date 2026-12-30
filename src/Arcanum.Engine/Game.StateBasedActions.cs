// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;

namespace Arcanum.Engine;

public sealed partial class Game
{
    /// <summary>Performs state-based actions until none apply (rule 704.3).</summary>
    private async Task CheckStateBasedActionsAsync()
    {
        _lossesReplacedInARow = 0;
        while (!State.IsGameOver && await ApplyStateBasedActionsOnceAsync()) { }
    }

    /// <summary>
    /// One check: every state-based action that applies is performed at the same time (rule 704.3), so permanents
    /// put into graveyards together see each other leave.
    /// </summary>
    private async Task<bool> ApplyStateBasedActionsOnceAsync()
    {
        bool any = false;
        RecomputeContinuousEffects();
        if (_asTransformedByDayNight.Count > 0) await CarryOutTransformedByDayNightAsync();

        var losers = new List<(PlayerId Player, string Reason)>();
        foreach (var player in State.LivingPlayers)
        {
            if (CantLose(player.Id)) continue;
            if (player.Life <= 0 && !HasRule(player.Id, Cards.ExtraRules.NoLossForZeroLife)) losers.Add((player.Id, "life total 0 or less")); // 704.5a
            else if (player.AttemptedDrawFromEmptyLibrary) losers.Add((player.Id, "drew from an empty library"));    // 704.5b
            else if (player.Poison >= 10) losers.Add((player.Id, "ten poison counters"));                            // 704.5c
            else if (CommanderDamageLoss(player)) losers.Add((player.Id, "21 combat damage from a commander"));      // 704.6c
        }
        // 704.5b looks only at draws attempted since the last check: a player who couldn't lose then doesn't lose later for it.
        foreach (var player in State.Players) player.AttemptedDrawFromEmptyLibrary = false;
        losers.AddRange(_owedLosses.Where(o => losers.All(l => l.Player != o.Player) && !State.GetPlayer(o.Player).HasLost && !CantLose(o.Player)));
        _owedLosses.Clear();
        // "If you would lose the game, instead …": the others lose; one replacement covers every reason that player would lose for.
        var lossesReplaced = losers.Select(l => (l.Player, By: LossReplacementOf(l.Player))).Where(r => r.By is not null).Select(r => (r.Player, By: r.By!)).ToList();
        for (int i = 0; i < lossesReplaced.Count; i++) lossesReplaced[i] = (lossesReplaced[i].Player, await ChooseLossReplacementAsync(lossesReplaced[i].Player, lossesReplaced[i].By));
        losers.RemoveAll(l => lossesReplaced.Any(r => r.Player == l.Player));
        if (losers.Count > 0) { LoseAll(losers); any = true; }
        if (State.IsGameOver) return any;
        if (StartEngines()) any = true; // 704.5z
        if (CompleteFinishedDungeons()) any = true; // 704.5t

        var permanents = State.Battlefield.Select(State.GetCard).ToList();
        var toGraveyard = new List<Card>();
        var died = new List<Card>();
        var unattach = new List<Card>();
        var bestowedUnattach = new List<Card>();

        foreach (var card in permanents)
        {
            // Auras attached to nothing legal go to the graveyard (704.5m); Equipment just becomes unattached (704.5n).
            if (card.Definition.EnchantTarget is { } enchant)
            {
                bool legal = enchant.Kind == Abilities.TargetKind.Player
                    // "Enchant player" / "Enchant opponent": a player still in the game, an opponent if it says so, without protection from it.
                    ? card.AttachedPlayer is { } enchanted && !State.GetPlayer(enchanted).HasLost && !State.GetPlayer(enchanted).Protected && !PlayerProtectedFromSource(enchanted, card)
                      && (enchant.Controller != Abilities.ControllerFilter.Opponent || State.OpponentsOf(card.Controller).Contains(enchanted))
                    // "Enchant creature put onto the battlefield with this Aura": only that creature (Animate-style Auras).
                    : card.Animated is { } animated && animated.AuraVersion == card.Version
                      ? card.AttachedTo == animated.Creature && State.GetCard(animated.Creature) is { Zone: Zone.Battlefield, IsCreature: true } back && back.Version == animated.CreatureVersion
                    // "Enchant creature card in a graveyard": attached to such a card while it stays there.
                    : enchant.Kind == Abilities.TargetKind.GraveyardCard
                      ? card.AttachedTo is { } buried && State.GetCard(buried) is { Zone: Zone.Graveyard } g
                        && (enchant.Filter is not { } gf || Matches(gf with { Controller = Abilities.ControllerFilter.Any }, g, g.Owner, card, card.Controller))
                    : card.AttachedTo is { } host && State.GetCard(host) is { Zone: Zone.Battlefield } h && CanEnchant(card, enchant, h);
                // A bestowed Aura that is unattached or attached illegally becomes unattached and ceases to be bestowed: a creature again (702.103f).
                if (!legal && card.Bestowed) bestowedUnattach.Add(card);
                else if (!legal) toGraveyard.Add(card);
            }
            else if (card.BecameAura is { } ownEnchant && ownEnchant.Version == card.Version && card.HasSubtype("Aura"))
            {
                // "It becomes an Aura with enchant creature" (704.5m): attached to a permanent its enchant ability allows.
                if (!(card.AttachedTo is { } host && State.GetCard(host) is { Zone: Zone.Battlefield } h && CanEnchant(card, ownEnchant.Enchant, h)))
                    toGraveyard.Add(card);
            }
            else if (card.Animated is { } becameAura && becameAura.AuraVersion == card.Version && card.HasSubtype("Aura"))
            {
                // "Enchant creature put onto the battlefield with [this]" on an enchantment that became an Aura (704.5m).
                if (!(card.AttachedTo == becameAura.Creature && State.GetCard(becameAura.Creature) is { Zone: Zone.Battlefield, IsCreature: true } back && back.Version == becameAura.CreatureVersion))
                    toGraveyard.Add(card);
            }
            else if (card.AttachedTo is { } equipped && (State.GetCard(equipped) is not { Zone: Zone.Battlefield, IsCreature: true } eq || ProtectedFrom(eq, card)
                         || !MayBeAttachedTo(card, eq) // "can be attached only to a creature with toughness 4 or greater" (301.5c)
                         // An Equipment that's also a creature can't equip a creature unless it has reconfigure (301.5c, 704.5n).
                         || (card.IsCreature && card.HasSubtype("Equipment") && !card.Definition.Keywords.Contains("Reconfigure", StringComparer.OrdinalIgnoreCase))))
            {
                unattach.Add(card);
            }
            // A planeswalker with no loyalty goes to its owner's graveyard (704.5i).
            if (card.Is(CardType.Planeswalker) && card.CounterCount(Abilities.CounterKind.Loyalty) <= 0
                && !State.PermanentsControlledBy(card.Controller).Any(p => p.HasTextAbilities && p.Definition.YourPlaneswalkersSurviveZeroLoyalty)) toGraveyard.Add(card);
            // A battle with no defense goes to its owner's graveyard, unless an ability it's the source of has triggered and hasn't left the stack (704.5v).
            if (card.Is(CardType.Battle) && card.CounterCount(Abilities.CounterKind.Defense) <= 0
                && !State.Stack.Any(i => i is AbilityOnStack { Ability: Abilities.TriggeredAbility } a && a.Source == card.Id)
                && !_pendingTriggers.Any(t => t.Source == card.Id)) toGraveyard.Add(card);
            // A battle needs a protector: an opponent of its controller, for a Siege (704.5w, 704.5x).
            else if (card.Is(CardType.Battle) && !ValidProtector(card))
            {
                if (!await ChooseProtectorAsync(card)) toGraveyard.Add(card);
                any = true;
            }
            // 704.5f: toughness 0 or less (even if indestructible); 704.5g, 704.5h: lethal damage or deathtouch damage.
            if (card.IsCreature && card.Toughness <= 0) died.Add(card);
            else if (card.IsCreature && !card.Has(Keyword.Indestructible) && (card.Damage > 0 && card.Damage >= LethalThreshold(card) || card.DamagedByDeathtouch) && !await SurvivesDestructionAsync(card, byEffect: false))
                died.Add(card); // lethal damage destroys it (704.5g–h); a regeneration shield replaces that
        }

        // Legend rule (704.5j): a player with two or more legendary permanents with the same name chooses one; the
        // rest go to their owners' graveyards.
        bool CreatureRuleOff(Card c) => (c.IsCreature && permanents.Any(p => p.Controller == c.Controller && p.HasTextAbilities
            && p.Abilities.OfType<Abilities.StaticAbility>().Any(a => a.NoLegendRuleForYourCreatures)))
            || permanents.Any(p => p.Controller == c.Controller && p.HasTextAbilities
                && p.Abilities.OfType<Abilities.StaticAbility>().Any(a => a.NoLegendRuleFor is { } exempt && Matches(exempt, c, c.Controller, p, p.Controller)));
        foreach (var group in permanents.Where(c => (c.Supertypes & Supertype.Legendary) != 0 && !CreatureRuleOff(c))
                     .GroupBy(c => (c.Controller, c.Name)).Where(g => g.Count() > 1 && !State.GetPlayer(g.Key.Controller).NoLegendRuleThisTurn
                         && !permanents.Any(p => p.Controller == g.Key.Controller && p.HasTextAbilities && p.Abilities.OfType<Abilities.StaticAbility>().Any(a => a.NoLegendRuleForYou))).ToList())
        {
            var options = group.Select(c => ViewBuilder.Card(State, c.Id, group.Key.Controller, reveal: true)).ToList();
            var keep = await ControllerOf(group.Key.Controller).ChooseCardsAsync(ViewFor(group.Key.Controller),
                new CardChoiceRequest($"Legend rule: choose the {group.Key.Name} to keep", group.First().Id, options, 1, 1, CardChoicePurpose.Keep));
            var kept = keep.Count == 1 && group.Any(c => c.Id == keep[0]) ? keep[0] : group.Last().Id;
            toGraveyard.AddRange(group.Where(c => c.Id != kept));
        }

        // A Saga with as many lore counters as its final chapter, and no chapter ability of it waiting or on the
        // stack, is sacrificed (714.4).
        var sagasDone = permanents.Where(c => c.Definition.FinalChapter is > 0 and var last && c.CounterCount(Abilities.CounterKind.Lore) >= last
                                              && !State.Stack.Any(i => i is AbilityOnStack { Ability: Abilities.TriggeredAbility { Trigger: Abilities.TriggerEvent.Chapter } } a && a.Source == c.Id)
                                              && !_pendingTriggers.Any(t => t.Source == c.Id && t.Ability.Trigger == Abilities.TriggerEvent.Chapter)).ToList();

        // World rule (704.5k): only the newest world permanent stays.
        var worlds = permanents.Where(c => (c.Supertypes & Supertype.World) != 0).ToList();
        if (worlds.Count > 1) toGraveyard.AddRange(worlds.Take(worlds.Count - 1));

        // 704.5y: of the Roles one player controls on the same permanent, only the newest stays.
        foreach (var roles in permanents.Where(c => c.HasSubtype("Role") && c.AttachedTo is not null).GroupBy(c => (c.AttachedTo, c.Controller)))
            toGraveyard.AddRange(roles.OrderBy(r => r.Timestamp).SkipLast(1).Where(r => !toGraveyard.Contains(r)));

        // +1/+1 and -1/-1 counters on the same permanent cancel out (704.5q).
        foreach (var card in permanents)
        {
            int pairs = Math.Min(card.CounterCount(Abilities.CounterKind.PlusOnePlusOne), card.CounterCount(Abilities.CounterKind.MinusOneMinusOne));
            if (pairs == 0) continue;
            RemoveCountersFrom(card, Abilities.CounterKind.PlusOnePlusOne, pairs);
            RemoveCountersFrom(card, Abilities.CounterKind.MinusOneMinusOne, pairs);
            any = true;
        }

        foreach (var card in bestowedUnattach)
        {
            NoteUnattached(card);
            card.AttachedTo = null;
            card.Bestowed = false;
            any = true;
        }
        if (bestowedUnattach.Count > 0) RecomputeContinuousEffects();
        foreach (var card in unattach)
        {
            // Unattached because what it was attached to left: remember that object ("an Equipment that was attached to it").
            if (card.AttachedTo is { } formerHost && State.GetCard(formerHost) is { Zone: not Zone.Battlefield } gone)
                card.FormerHost = (formerHost, gone.LastKnownInfo?.Version ?? gone.Version - 1);
            NoteUnattached(card);
            card.AttachedTo = null;
        }
        if (unattach.Count > 0) { RecomputeContinuousEffects(); any = true; }

        if (lossesReplaced.Count > 0)
        {
            any = true;
            if (++_lossesReplacedInARow > MostLossesReplacedInARow)
            {
                State.IsGameOver = true;
                State.Winner = null;
                State.PriorityPlayer = null;
                Emit(new GameEnded(null));
                return true;
            }
            await ChooseBetweenDeathAndShuffleAsync(lossesReplaced, died, toGraveyard, sagasDone);
        }
        var lossContexts = lossesReplaced.Select(r => (Context: LossContext(r.Player, r.By), Instead: r.By.Definition.LoseGameInstead!)).ToList();
        foreach (var survivor in permanents) survivor.DamagedByDeathtouch = false;
        await PlanMovesAsync(died.Concat(toGraveyard).Where(c => c.Zone == Zone.Battlefield).Select(c => c.Id).Distinct(), Zone.Graveyard);
        BeginSimultaneous(); // all at once (rule 704.3)
        foreach (var card in died.Concat(toGraveyard).Distinct().ToList())
        {
            if (card.Zone != Zone.Battlefield) continue;
            await MoveCardAsync(card.Id, Zone.Graveyard);
            if (died.Contains(card) && card.Zone == Zone.Graveyard) Emit(new CreatureDied(card.Id)); // not when exiled instead
            any = true;
        }
        foreach (var saga in sagasDone.Where(c => c.Zone == Zone.Battlefield))
        {
            await SacrificePermanentAsync(saga.Id);
            any = true;
        }
        // What replaces a loss happens with the rest of the check; the parts after its first (drawing, the life total) follow it.
        foreach (var (player, by) in lossesReplaced) Emit(new ChoiceMade(by.Id, $"{State.GetPlayer(player).Name} doesn't lose the game") { Sentence = true });
        foreach (var (context, instead) in lossContexts) await ApplyAllAsync(instead.Take(1).ToList(), context);
        EndSimultaneous();
        _notShuffledAway.Clear();
        foreach (var (context, instead) in lossContexts) await ApplyAllAsync(instead.Skip(1).ToList(), context);
        return any;
    }

    private void Lose(PlayerId playerId, string reason) => LoseAll(new[] { (playerId, reason) });

    /// <summary>
    /// Players who lose at the same time (rule 104.4a: if every remaining player loses at once, the game is a draw).
    /// </summary>
    private void LoseAll(IReadOnlyList<(PlayerId Player, string Reason)> losers)
    {
        foreach (var (playerId, reason) in losers)
        {
            State.GetPlayer(playerId).HasLost = true;
            Emit(new PlayerLost(playerId, reason));
        }

        var living = State.LivingPlayers.ToList();
        if (living.Count <= 1)
        {
            State.IsGameOver = true;
            State.Winner = living.Count == 1 ? living[0].Id : null;
            State.PriorityPlayer = null;
            Emit(new GameEnded(State.Winner));
            return;
        }

        NoteMonarchLeaving(losers.Select(l => l.Player).ToList());
        // The game goes on without them (rule 800.4a): their objects leave the game, effects giving them control of objects
        // end, and anything they still control is exiled.
        var leaving = losers.Select(l => l.Player).ToHashSet();
        State.ControlEffects.RemoveAll(c => leaving.Contains(c.NewController));
        RecomputeContinuousEffects();
        foreach (var (playerId, _) in losers)
        {
            foreach (var id in State.Battlefield.Where(id => State.GetCard(id).Owner == playerId || State.GetCard(id).Controller == playerId).ToList())
                MoveCard(id, Zone.Exile);
            State.Stack.RemoveAll(s => s.Controller == playerId);
            State.Combat?.Attacks.RemoveAll(a => a.Defender == playerId);
        }
    }
}
