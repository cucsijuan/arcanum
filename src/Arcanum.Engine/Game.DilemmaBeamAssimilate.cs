// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;

namespace Arcanum.Engine;

/// <summary>Facing a dilemma, beam me up and assimilate.</summary>
public sealed partial class Game
{
    /// <summary>Dilemmas faced while a cast or an activation is still being announced: they count only once it's done.</summary>
    private List<PlayerId>? _heldDilemmas;

    /// <summary>"You face a dilemma as you choose one or more modes for a spell or ability."</summary>
    private void FaceDilemma(PlayerId player)
    {
        if (_heldDilemmas is { } held) { held.Add(player); return; }
        State.GetPlayer(player).DilemmasThisTurn++;
        foreach (var (observer, abilities) in Observers()
                     .Where(o => (o.Card.Zone == Zone.Graveyard ? o.Card.Owner : o.Card.Controller) == player).ToList())
            foreach (var ability in abilities.Where(a => a.Trigger == TriggerEvent.YouFaceDilemma))
                AddPending(observer.Id, ability, player, new TriggerInfo(Player: player));
    }

    /// <summary>A cast or activation backed out of chose no modes after all (rule 732): its dilemmas are dropped.</summary>
    private async Task<bool> HoldingDilemmasAsync(Func<Task<bool>> act)
    {
        var outer = _heldDilemmas;
        var held = _heldDilemmas = new List<PlayerId>();
        bool done;
        try { done = await act(); }
        finally { _heldDilemmas = outer; }
        if (done) foreach (var player in held) FaceDilemma(player);
        return done;
    }

    /// <summary>
    /// Beam me up costs a card in its owner's graveyard has now: its own, and "during your main phase, each card in your graveyard
    /// has beam me up" for its mana cost from each permanent granting it (which can't be the creature returned). Only instant
    /// and sorcery spells can be cast this way.
    /// </summary>
    private List<CastingWay> BeamMeUpWays(Card card, PlayerId caster)
    {
        var ways = new List<CastingWay>();
        if (card.Zone != Zone.Graveyard || card.Owner != caster || !(card.Is(CardType.Instant) || card.Is(CardType.Sorcery))) return ways;
        if (card.Definition.BeamMeUp is { } own) ways.Add(new(CastingWayKind.BeamMeUp, own));
        if (State.ActivePlayer == caster && State.Step.IsMain() && !card.Definition.NoManaCost)
            foreach (var granter in State.PermanentsControlledBy(caster).Where(p => p.HasTextAbilities && p.Definition.GraveyardBeamMeUpInMainPhase))
                ways.Add(new(CastingWayKind.BeamMeUp, card.Definition.ManaCost) { BeamExcept = granter.Id });
        return ways;
    }

    /// <summary>Assimilate: onto the battlefield (or under your control) with a +1/+1 counter, a Borg artifact creature.</summary>
    private async Task AssimilateAsync(Assimilate a, EffectContext ctx)
    {
        var cards = CardsFor(a.What, ctx).Where(c => c.Is(CardType.Creature)).Distinct().ToList();
        if (a.ChooseOne && cards.Count > 1)
        {
            var options = cards.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller, reveal: true)).ToList();
            var pick = (await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                $"{ctx.Source.Name}: choose a creature card to assimilate", ctx.Source.Id, options, 1, 1, CardChoicePurpose.ToBattlefield))).ToList();
            Require(pick.Count == 1 && cards.Any(c => c.Id == pick[0]), "Choose one of the creature cards.");
            cards = cards.Where(c => c.Id == pick[0]).ToList();
        }
        else if (a.ChooseOne) cards = cards.Take(1).ToList();
        int assimilated = 0;
        BeginEnteringTogether();
        foreach (var card in cards)
        {
            if (card.Zone == Zone.Battlefield)
            {
                State.ControlEffects.Add(new ControlEffect(card.Id, card.Version, ctx.Controller, NewTimestamp()) { MadeOnTurn = State.TurnNumber });
                RecomputeContinuousEffects();
                PutCounters(card, CounterKind.PlusOnePlusOne, 1, ctx.Controller);
            }
            else
            {
                await MoveCardAsync(card.Id, Zone.Battlefield, controller: ctx.Controller,
                    withCounters: new List<(CounterKind Kind, int Count)> { (CounterKind.PlusOnePlusOne, 1) });
                if (card.Zone != Zone.Battlefield) continue;
                ctx.Results.Entered.Add(card.Id);
            }
            State.LastingEffects.Add(new UntilEndOfTurnEffect(card.Id, card.Version, 0, 0, Array.Empty<Keyword>())
            {
                AddTypes = CardType.Artifact | CardType.Creature, SetSubtypes = new[] { "Borg" }, Timestamp = NewTimestamp(),
            });
            State.Assimilated.Add((ctx.Source.Id, ctx.SourceVersion ?? ctx.Source.Version, card.Id, card.Version));
            assimilated++;
        }
        EndEnteringTogether();
        RecomputeContinuousEffects();
        if (assimilated == 0 && a.IfCant is { } ifCant) await ApplyAllAsync(ifCant, ctx);
    }
}
