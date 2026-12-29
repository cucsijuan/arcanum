// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;

namespace Arcanum.Engine;

/// <summary>The monarch (rule 724): a designation a player can have, with two inherent triggered abilities.</summary>
public sealed partial class Game
{
    /// <summary>"At the beginning of the monarch's end step, that player draws a card." (rule 724.2)</summary>
    private static readonly TriggeredAbility MonarchDraw = new()
    {
        Trigger = TriggerEvent.MonarchEndStep,
        Effects = new Effect[] { new DrawCards(1, Subject.You) },
        Text = "At the beginning of the monarch's end step, that player draws a card.",
    };

    /// <summary>"Whenever a creature deals combat damage to the monarch, its controller becomes the monarch." (rule 724.2)</summary>
    private static readonly TriggeredAbility MonarchTaken = new()
    {
        Trigger = TriggerEvent.DealsCombatDamageToPlayer,
        Effects = new Effect[] { new BecomeMonarch(Subject.Triggered) },
        Text = "Whenever a creature deals combat damage to the monarch, its controller becomes the monarch.",
    };

    /// <summary>
    /// The object shown as the source of the monarch's inherent abilities. They have no source (rule 724.2); this object
    /// only names them on the stack and in the log, and is controlled by the monarch.
    /// </summary>
    private CardId MonarchSource()
    {
        if (State.MonarchDesignation is not { } id)
        {
            id = new CardId(State.Cards.Keys.Max(k => k.Value) + 1);
            var designation = new Card(id, new CardDefinition
            {
                Name = "The Monarch", IsEmblem = true, IsToken = true,
                OracleText = $"{MonarchDraw.Text}\n{MonarchTaken.Text}",
            }, State.Monarch ?? State.ActivePlayer) { Zone = Zone.Command };
            State.Cards.Add(id, designation);
            State.MonarchDesignation = id;
        }
        if (State.Monarch is { } monarch) State.GetCard(id).Controller = monarch;
        return id;
    }

    /// <summary>A player becomes the monarch; cards exiled until an opponent of their exiler does come back (rule 724.3).</summary>
    private void BecomeMonarch(PlayerId player)
    {
        if (State.GetPlayer(player).HasLost || State.Monarch == player) return;
        if (State.GetPlayer(player).CantBecomeMonarchTurn == State.TurnNumber) return; // "you can't become the monarch this turn" // a player who already is the monarch doesn't become it again
        State.Monarch = player;
        MonarchSource();
        Emit(new MonarchChanged(player));
        RecomputeContinuousEffects(); // control that lasts "for as long as they're the monarch" ends with it
        var returning = State.ExiledUntilOpponentIsMonarch.Where(e => e.Controller != player).ToList();
        ReturnFromMonarchExile(returning);
    }

    private void ReturnFromMonarchExile(List<(CardId Card, int Version, PlayerId Controller)> entries)
    {
        if (entries.Count == 0) return;
        foreach (var entry in entries) State.ExiledUntilOpponentIsMonarch.Remove(entry);
        BeginEnteringTogether();
        foreach (var (id, version, _) in entries)
            if (State.GetCard(id) is { Zone: Zone.Exile } card && card.Version == version)
                MoveCard(id, Zone.Battlefield, controller: card.Owner);
        EndEnteringTogether();
    }

    /// <summary>
    /// A player left the game (rule 800.4a): if they were the monarch, the active player becomes the monarch, or the next
    /// player in turn order if the active player is leaving too (rule 724.4). Their "until an opponent becomes the monarch"
    /// exiles end with them.
    /// </summary>
    private void NoteMonarchLeaving(IReadOnlyCollection<PlayerId> leaving)
    {
        ReturnFromMonarchExile(State.ExiledUntilOpponentIsMonarch.Where(e => leaving.Contains(e.Controller)).ToList());
        if (State.Monarch is not { } monarch || !leaving.Contains(monarch)) return;
        State.Monarch = null;
        var next = State.ActivePlayer;
        for (int i = 0; i < State.Players.Count && (leaving.Contains(next) || State.GetPlayer(next).HasLost); i++)
            next = State.Players[(next.Value + 1) % State.Players.Count].Id;
        if (!leaving.Contains(next) && !State.GetPlayer(next).HasLost) BecomeMonarch(next);
    }

    /// <summary>Monarch triggers at the beginning of an end step: the inherent draw and "at the beginning of the monarch's end step" abilities.</summary>
    private void QueueMonarchEndStep(PlayerId active)
    {
        if (State.Monarch != active) return;
        _pendingTriggers.Add(new PendingTrigger(MonarchSource(), MonarchDraw, active));
        foreach (var card in State.Battlefield.Select(State.GetCard).ToList())
            Queue(card.Id, TriggerEvent.MonarchEndStep, card.Controller, new TriggerInfo(Player: active));
    }

    /// <summary>A creature dealt combat damage to the monarch: its controller will become the monarch.</summary>
    private void QueueMonarchTaken(Card creature, PlayerId hurt)
    {
        if (State.Monarch != hurt) return;
        _pendingTriggers.Add(new PendingTrigger(MonarchSource(), MonarchTaken, hurt, new TriggerInfo(creature.Id, creature.Version, creature.Controller)));
    }

    /// <summary>
    /// Whether a destruction of <paramref name="card"/> doesn't happen: it already left the battlefield (an earlier replacement in the same
    /// event destroyed it, as umbra armor destroys its Aura), or a replacement applies instead. The replacements are a regeneration shield
    /// (701.19: tap it, remove all damage, remove it from combat), a shield counter when an effect destroys it (<paramref name="byEffect"/>,
    /// rule 122.1c), and umbra armor on each Aura attached to it (702.89a: "If enchanted permanent would be destroyed, instead remove all
    /// damage marked on it and destroy this Aura"; "can't be regenerated" doesn't stop it). When more than one could apply, its controller
    /// chooses which (616.1).
    /// </summary>
    private async Task<bool> SurvivesDestructionAsync(Card card, bool canBeRegenerated = true, bool byEffect = true)
    {
        if (card.Zone != Zone.Battlefield) return true;
        var umbras = State.Battlefield.Select(State.GetCard).Where(a => a.AttachedTo == card.Id && a.Has(Keyword.UmbraArmor)).ToList();
        bool shield = byEffect && card.CounterCount(CounterKind.Shield) > 0, regenerate = canBeRegenerated && card.RegenerationShields > 0 && card.CantRegenerateTurn != State.TurnNumber;
        // "If another creature you control with a +1/+1 counter on it would be destroyed, instead remove all +1/+1 counters from it and
        // all damage already dealt to it is healed."
        var surgeon = card.IsCreature && card.CounterCount(CounterKind.PlusOnePlusOne) > 0
            ? State.PermanentsControlledBy(card.Controller).FirstOrDefault(p => p.Id != card.Id && p.HasTextAbilities && p.Definition.OtherCreaturesWithCountersSurviveDestruction)
            : null;
        var options = new List<string>();
        if (shield) options.Add("Remove a shield counter");
        if (regenerate) options.Add("Regenerate");
        if (surgeon is not null) options.Add($"{surgeon.Name}: remove its +1/+1 counters");
        options.AddRange(umbras.Select(a => $"Umbra armor: destroy {a.Name}"));
        // "If enchanted land would be destroyed, instead sacrifice this Aura and that land gains indestructible until end of turn."
        var savers = State.Battlefield.Select(State.GetCard).Where(a => a.AttachedTo == card.Id && a.HasTextAbilities && a.Definition.SacrificeToSaveEnchanted).ToList();
        options.AddRange(savers.Select(a => $"{a.Name}: sacrifice it instead"));
        if (options.Count == 0) return false;
        int pick = options.Count == 1 ? 0 : await ControllerOf(card.Controller).ChooseOptionAsync(ViewFor(card.Controller),
            new OptionRequest($"{card.Name} would be destroyed: which applies?", card.Id, options, OptionKind.Other));
        pick = Math.Clamp(pick, 0, options.Count - 1);
        if (shield && pick == 0)
        {
            RemoveCountersFrom(card, CounterKind.Shield, 1);
            Emit(new ChoiceMade(card.Id, "a shield counter was removed instead"));
            return true;
        }
        if (shield) pick--;
        if (regenerate && pick == 0)
        {
            card.RegenerationShields--;
            card.Damage = 0;
            card.DamagedByDeathtouch = false;
            State.Combat?.Remove(card.Id);
            Tap(card);
            Emit(new ChoiceMade(card.Id, "regenerated"));
            return true;
        }
        if (regenerate) pick--;
        if (surgeon is not null && pick == 0)
        {
            RemoveCountersFrom(card, CounterKind.PlusOnePlusOne, card.CounterCount(CounterKind.PlusOnePlusOne));
            card.Damage = 0;
            card.DamagedByDeathtouch = false;
            Emit(new ChoiceMade(card.Id, $"{surgeon.Name}: its +1/+1 counters were removed instead"));
            return true;
        }
        if (surgeon is not null) pick--;
        if (pick >= umbras.Count)
        {
            var saver = savers[pick - umbras.Count];
            Emit(new ChoiceMade(card.Id, $"{saver.Name} is sacrificed instead and {card.Name} gains indestructible until end of turn"));
            await SacrificePermanentAsync(saver.Id);
            State.UntilEndOfTurn.Add(new UntilEndOfTurnEffect(card.Id, card.Version, 0, 0, new[] { Keyword.Indestructible }) { Timestamp = NewTimestamp() });
            RecomputeContinuousEffects();
            return true;
        }
        var aura = umbras[pick];
        card.Damage = 0;
        card.DamagedByDeathtouch = false;
        Emit(new ChoiceMade(card.Id, $"umbra armor: {aura.Name} is destroyed instead"));
        // Destroying the Aura is a destruction of its own: indestructible or its own replacements may stop it, and the permanent is
        // still saved (the replacement was applied).
        if (!aura.Has(Keyword.Indestructible) && !await SurvivesDestructionAsync(aura))
        {
            bool creature = aura.IsCreature;
            await MoveCardAsync(aura.Id, Zone.Graveyard);
            Emit(new PermanentDestroyed(aura.Id));
            if (creature && aura.Zone == Zone.Graveyard) Emit(new CreatureDied(aura.Id));
        }
        return true;
    }

    /// <summary>"Can't attack you or permanents you control during their next turn", in force this turn.</summary>
    private bool CantAttackThisTurnByNextTurnBan(PlayerId attacker, PlayerId defender) =>
        State.ActivePlayer == attacker && State.CantAttackDuringNextTurn.Any(r => r.Attacker == attacker && r.Protected == defender && State.TurnNumber > r.Made);

    /// <summary>Whether <paramref name="attacker"/> may attack <paramref name="defender"/> this combat (restrictions only).</summary>
    private bool AttackForbidden(Card attacker, PlayerId defender) =>
        State.CantAttackThisCombat.Any(r => r.Attacker == attacker.Controller && r.Protected == defender && r.Turn == State.TurnNumber && (r.Combat == State.CombatsThisTurn || r.Combat == -1))
        || State.CantAttackUntilProtectedsTurn.Contains((attacker.Controller, defender))
        || State.CreatureCantAttackPlayerThisCombat.Contains((attacker.Id, attacker.Version, defender, State.CombatSerial))
        || CantAttackThisTurnByNextTurnBan(attacker.Controller, defender)
        || attacker.CantAttackPlayers.Contains(defender) || (attacker.CantAttackOwner && attacker.Owner == defender)
        || (attacker.HasTextAbilities && attacker.Definition.CantAttackPlayerAttackedThisTurn && attacker.PlayersAttackedThisTurn.Contains(defender));
}
