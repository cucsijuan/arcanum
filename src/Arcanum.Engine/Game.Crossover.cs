// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;

namespace Arcanum.Engine;

/// <summary>Exploit (rule 702.110) and delayed triggered abilities until your next turn (see <see cref="CrossoverEffect"/>).</summary>
public sealed partial class Game
{
    /// <summary>Exploit (702.110a): "When this creature enters, you may sacrifice a creature."</summary>
    private static readonly TriggeredAbility ExploitOnEnter = new()
    {
        Trigger = TriggerEvent.EntersBattlefield,
        Effects = new Effect[] { new ExploitSacrifice() },
        Text = "Exploit (When this creature enters, you may sacrifice a creature.)",
    };

    private async Task ApplyCrossoverAsync(CrossoverEffect effect, EffectContext ctx)
    {
        switch (effect)
        {
            case ExploitSacrifice:
            {
                var who = ctx.Controller;
                var candidates = State.PermanentsControlledBy(who).Where(c => c.IsCreature).ToList();
                if (candidates.Count == 0) break;
                var pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest($"Exploit: you may sacrifice a creature ({ctx.Source.Name})", ctx.Source.Id,
                    candidates.Select(c => ViewBuilder.Card(State, c.Id, who)).ToList(), 0, 1, CardChoicePurpose.Sacrifice));
                Require(pick.Count <= 1 && pick.All(id => candidates.Any(c => c.Id == id)), "Choose a creature you control.");
                if (pick.Count == 0) break;
                var victim = State.GetCard(pick[0]);
                victim.ExploitedBy = (ctx.Source.Id, ctx.Source.Version); // "if it exploited that creature"
                await SacrificePermanentAsync(victim.Id);
                if (victim.Zone == Zone.Battlefield) break; // it wasn't sacrificed
                ctx.Results.Sacrificed.Add(victim.Id);
                // "Whenever a creature you control exploits a creature": that creature, as it last existed on the battlefield.
                QueueObservers(TriggerEvent.CreatureExploits, victim, who);
                // "When this creature exploits a creature" (looking back in time if it sacrificed itself).
                var exploiter = ctx.Source;
                var exploiterAbilities = exploiter.Zone == Zone.Battlefield ? exploiter.Abilities : exploiter.LastKnownInfo?.Abilities ?? exploiter.Abilities;
                foreach (var ability in exploiterAbilities.OfType<TriggeredAbility>().Where(a => a.Trigger == TriggerEvent.SelfExploits))
                    AddPending(exploiter.Id, ability, who, new TriggerInfo(victim.Id, victim.Version, who));
                break;
            }
            case UntilYourNextTurnWhenever later:
                State.UntilYourNextTurnTriggers.Add((ctx.Source.Id, ctx.Controller, later.Ability with { OnlyForVersion = ctx.SourceVersion ?? ctx.Source.Version }));
                break;
            case OpponentsBlockThisTurnYouChoose:
                State.BlocksChosenThisTurn.Add((ctx.Controller, State.TurnNumber, ctx.Source.Id));
                Emit(new Events.ChoiceMade(ctx.Source.Id, $"creatures {State.GetPlayer(ctx.Controller).Name}'s opponents control block this turn if able, and {State.GetPlayer(ctx.Controller).Name} chooses how they block") { Sentence = true });
                break;
            case NextInstantSorceryFromHandToHand:
                State.NextInstantSorceryFromHandToHand.Add((ctx.Controller, State.TurnNumber));
                break;
            case OpponentsBlockWithOneThisCombat:
                foreach (var opponent in State.OpponentsOf(ctx.Controller)) State.OneBlockerThisCombat.Add((opponent, State.CombatSerial));
                break;
        }
    }
}
