// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;

namespace Arcanum.Engine;

/// <summary>
/// Limits on the spells a player casts, creatures whose deaths don't cause abilities to trigger, mana of one color spent to cast a spell, and the
/// effects in <see cref="FableEffect"/>.
/// </summary>
public sealed partial class Game
{
    /// <summary>
    /// "You can cast spells only during your turn", "you can cast no more than N spells each turn" (spells cast before the permanent entered count)
    /// and "you can cast only one more spell this turn".
    /// </summary>
    private bool SpellLimitReached(PlayerId caster)
    {
        var player = State.GetPlayer(caster);
        int cast = player.SpellsCastThisTurn.Count;
        if (player.SpellTotalThisTurn is { } total && total.Turn == State.TurnNumber && cast >= total.Spells) return true;
        return State.PermanentsControlledBy(caster).Any(c => c.HasTextAbilities
            && (c.Definition.YouCastOnlyDuringYourTurn && State.ActivePlayer != caster
                || c.Definition.YourSpellsPerTurnLimit > 0 && cast >= c.Definition.YourSpellsPerTurnLimit));
    }

    /// <summary>The event being looked at doesn't cause abilities to trigger (nor count as their one time a turn).</summary>
    private bool _nothingTriggers;

    /// <summary>
    /// "Creatures dying don't cause abilities to trigger": whether <paramref name="e"/> is a creature dying while such a permanent was on the battlefield.
    /// Leaves-the-battlefield abilities look back in time (rule 603.10a), so one that left in the same event, or died itself, still counts.
    /// </summary>
    private bool DeathDoesntTrigger(GameEvent e) =>
        e is CardMoved { From: Zone.Battlefield, To: Zone.Graveyard } died && WasCreature(State.GetCard(died.Card))
        && (State.Battlefield.Select(State.GetCard).Any(c => c.HasTextAbilities && c.Definition.DyingCreaturesDontTrigger)
            || (_lookBack ?? new List<CardId>()).Append(died.Card).Select(State.GetCard)
                .Any(c => c.Zone != Zone.Battlefield && c.Definition.DyingCreaturesDontTrigger && c.LastKnownInfo is { HasTextAbilities: true }));

    /// <summary>The most mana of one color spent to cast <paramref name="source"/>.</summary>
    private static int MostManaOfOneColorSpent(Card source) =>
        source.SpentManaTypes.Where(t => t is ManaType.White or ManaType.Blue or ManaType.Black or ManaType.Red or ManaType.Green)
            .GroupBy(t => t).Select(g => g.Count()).DefaultIfEmpty(0).Max();

    private async Task ApplyFableAsync(FableEffect effect, EffectContext ctx)
    {
        switch (effect)
        {
            case ExileChosenFromHandOrGraveyard ec:
                foreach (var player in PlayersFor(ec.Who, ctx).ToList())
                {
                    var owner = State.GetPlayer(player);
                    Emit(new HandRevealed(player, owner.Hand.ToList(), Chooser: ctx.Controller));
                    var options = owner.Hand.Concat(owner.Graveyard).Select(State.GetCard)
                        .Where(c => Matches(ec.Filter with { Controller = ControllerFilter.Any }, c, player, ctx.Source, ctx.Controller))
                        .Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller, reveal: true)).ToList();
                    if (options.Count == 0) continue;
                    var chosen = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller),
                        new CardChoiceRequest($"Choose a card from {owner.Name}'s hand or graveyard to exile", ctx.Source.Id, options, 1, 1, CardChoicePurpose.Discard));
                    Require(chosen.Count == 1 && options.Any(o => o.Id == chosen[0]), "Choose among the revealed cards.");
                    var card = State.GetCard(chosen[0]);
                    if (card.Zone == Zone.Hand) Emit(new ChosenFromHand(ctx.Controller, player, chosen.ToList()));
                    await MoveCardAsync(card.Id, Zone.Exile);
                    if (card.Zone != Zone.Exile) continue;
                    ctx.Results.Exiled.Add(card.Id);
                    if (!ec.NoCasting) State.PlayableFromExile.Add(new PlayableFromExile(card.Id, card.Version, ctx.Controller, int.MaxValue) { AnyManaType = true, AnyColorOnly = true, CastOnly = true });
                }
                break;
            case SpellsForbiddenUntilEndOfYourNextTurn forbidden:
                State.SpellsForbiddenUntilEndOfNextTurn.Add((forbidden.Spells, ctx.Controller, State.TurnNumber));
                break;
            case NextAdaptAsWithoutCounters adapts:
                foreach (var card in CardsFor(adapts.What, ctx).Where(c => c.Zone == Zone.Battlefield)) State.AdaptsAsWithoutCounters.Add((card.Id, card.Version, State.TurnNumber));
                break;
            case OnlyMoreSpellsThisTurn only:
            {
                var player = State.GetPlayer(ctx.Controller);
                int total = player.SpellsCastThisTurn.Count + only.Count;
                player.SpellTotalThisTurn = (State.TurnNumber, player.SpellTotalThisTurn is { } before && before.Turn == State.TurnNumber ? Math.Min(before.Spells, total) : total);
                break;
            }
        }
    }
}
