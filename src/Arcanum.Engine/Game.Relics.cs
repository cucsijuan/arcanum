// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;

namespace Arcanum.Engine;

/// <summary>
/// Equipment that becomes unattached, cards revealed from hand as a cost, rebound given to spells, names whose abilities can't be
/// activated, and the effects in <see cref="RelicsEffect"/>.
/// </summary>
public sealed partial class Game
{
    // ------------------------------------------------------------------ attachments

    /// <summary>
    /// "Whenever this becomes unattached from a permanent": called just before the attachment stops being attached to its host, for any reason,
    /// its leaving the battlefield included (rule 701.3d).
    /// </summary>
    private void NoteUnattached(Card attachment)
    {
        if (attachment.AttachedTo is not { } hostId || !State.Cards.TryGetValue(hostId, out var host)) return;
        int version = host.Zone == Zone.Battlefield ? host.Version : host.LastKnownInfo?.Version ?? host.Version - 1;
        Queue(attachment.Id, TriggerEvent.BecomesUnattached, attachment.Controller, new TriggerInfo(hostId, version, host.Controller));
    }

    // ------------------------------------------------------------------ what cards have and can do

    /// <summary>The cards a player may reveal from hand to pay a cost (never the card being paid for).</summary>
    private List<CardId> RevealableFromHand(PlayerId player, ObjectFilter filter, CardId source) =>
        State.GetPlayer(player).Hand.Where(id => id != source
            && Matches(filter with { Controller = ControllerFilter.Any }, State.GetCard(id), player, State.GetCard(source), player)).ToList();

    /// <summary>The spell has rebound (rule 702.88): its own, given to it, or from "spells you control have rebound".</summary>
    private bool HasRebound(Card spell) =>
        spell.GainedRebound || spell.Definition.Keywords.Contains("Rebound", StringComparer.OrdinalIgnoreCase)
        || State.PermanentsControlledBy(spell.Controller).Any(p => p.Abilities.OfType<SpellsHaveRebound>()
            .Any(g => Matches(g.Spells with { Controller = ControllerFilter.Any }, spell, spell.Controller, p, p.Controller)));

    /// <summary>Whether a face-up card exiled with the source has one of these card types.</summary>
    private bool SharesCardTypeWithExiledWith(Card source, CardType types) =>
        State.Cards.Values.Any(c => c.Zone == Zone.Exile && !c.FaceDown && c.ExiledWith == (source.Id, LinkedVersion(source)) && (c.Types & types) != 0);

    /// <summary>What permanents forbid players for as long as they are there: worked out again with the continuous effects.</summary>
    private void RefreshLocks()
    {
        State.NamesThatCantActivate.Clear();
        State.CostsCantTakeLife = State.CostsCantSacrificeNonlands = State.CostsCantSacrificeCreatures = false;
        foreach (var player in State.Players) player.LifeLockedByPermanent = false;
        foreach (var card in State.Battlefield.Select(State.GetCard).Where(c => c.Definition.ExtraRules != ExtraRules.None && c.HasTextAbilities))
        {
            if ((card.Definition.ExtraRules & ExtraRules.YourLifeTotalCantChange) != 0) State.GetPlayer(card.Controller).LifeLockedByPermanent = true;
            if ((card.Definition.ExtraRules & ExtraRules.ChosenNameCantBeActivated) != 0 && card.ChosenName is { Length: > 0 } name) State.NamesThatCantActivate.Add(name);
            if ((card.Definition.ExtraRules & ExtraRules.NoLifeOrNonlandSacrificeForCosts) != 0) State.CostsCantTakeLife = State.CostsCantSacrificeNonlands = true;
            if ((card.Definition.ExtraRules & ExtraRules.NoLifeOrCreatureSacrificeForCosts) != 0) State.CostsCantTakeLife = State.CostsCantSacrificeCreatures = true;
        }
    }

    /// <summary>"Spells and abilities your opponents control can't cause you to sacrifice permanents."</summary>
    private bool ShieldedFromOpponentsSacrifice(PlayerId who) =>
        _resolvingController is { } cause && State.OpponentsOf(who).Contains(cause) && HasRule(who, ExtraRules.OpponentsCantMakeYouSacrifice);

    /// <summary>
    /// Whether the player who controls the permanent the trigger was about had another matching permanent enter under their control this
    /// turn, those that entered at the same time included, as each last existed if it's gone.
    /// </summary>
    private bool HadAnotherEnter(ObjectFilter filter, EffectContext ctx)
    {
        if (ctx.Trigger is not { Subject: { } subject, SubjectVersion: { } version, Player: { } player }) return false;
        var any = filter with { Controller = ControllerFilter.Any };
        return State.GetPlayer(player).EnteredThisTurn.Where(e => e != (subject, version)).Any(e => State.GetCard(e.Card) is var c
            && (c.Version == e.Version && c.Zone == Zone.Battlefield
                ? Matches(any, c, c.Controller, ctx.Source, ctx.Controller)
                : c.LastKnownInfo is { } gone && gone.Version == e.Version && Matches(any, c, gone.Controller, ctx.Source, ctx.Controller, lastKnown: true)));
    }

    // ------------------------------------------------------------------ choices

    /// <summary>"Up to N cards with different names": the controller chooses one at a time, each among the names not chosen yet, until none.</summary>
    private async Task<IReadOnlyList<CardId>> ChooseDifferentNamesAsync(EffectContext ctx, IReadOnlyList<CardView> options, int count, Func<int, string> prompt)
    {
        var picked = new List<CardId>();
        while (picked.Count < count)
        {
            var left = options.Where(o => picked.All(p => State.GetCard(p).Name != State.GetCard(o.Id).Name)).ToList();
            if (left.Count == 0) break;
            var one = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(prompt(picked.Count + 1), ctx.Source.Id, left, 0, 1, CardChoicePurpose.ToHand));
            Require(one.Count <= 1 && one.All(id => left.Any(o => o.Id == id)), "Choose among the matching cards.");
            if (one.Count == 0) break;
            picked.Add(one[0]);
        }
        return picked;
    }

    // ------------------------------------------------------------------ effects

    private async Task ApplyRelicsAsync(RelicsEffect effect, EffectContext ctx)
    {
        switch (effect)
        {
            case RevealTopOf reveal:
                foreach (var player in PlayersFor(reveal.Whose, ctx).ToList())
                {
                    if (State.GetPlayer(player).Library.Count == 0) continue;
                    var top = State.GetCard(State.GetPlayer(player).Library[0]);
                    Emit(new CardsRevealed(player, new[] { top.Id }));
                    ctx.Results.Found.Add(top.Id);
                    ctx.Results.FoundStats[top.Id] = (top.Power, top.Toughness);
                }
                break;
            case LookAtLibraryTop look:
                foreach (var player in PlayersFor(look.Whose, ctx).ToList())
                {
                    var top = State.GetPlayer(player).Library.Take(look.Count).ToList();
                    if (top.Count == 0) continue;
                    Emit(new LibraryTopLookedAt(ctx.Controller, player, top));
                    foreach (var id in top)
                        await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller), new OptionRequest(
                            $"{State.GetCard(id).Name} is on top of {State.GetPlayer(player).Name}'s library", id, new[] { "OK" }, OptionKind.Other));
                }
                break;
            case AnyOpponentMay may:
            {
                bool done = false;
                foreach (var opponent in State.ApnapOrder().Where(State.OpponentsOf(ctx.Controller).Contains).ToList())
                {
                    if (!await ControllerOf(opponent).ChooseYesNoAsync(ViewFor(opponent), new YesNoRequest(may.Question, ctx.Source.Id))) continue;
                    Emit(new ChoiceMade(ctx.Source.Id, $"{State.GetPlayer(opponent).Name} says yes"));
                    done = true;
                    ctx.Results.ChosenPlayer = opponent; // "that player": the one who did
                    await ApplyAllAsync(may.Effects, ctx with { AffectedPlayer = opponent });
                    break;
                }
                if (!done) await ApplyAllAsync(may.Otherwise, ctx);
                break;
            }
            case CantBeBlockedThisTurn unblockable:
                State.CantBeBlockedThisTurn.RemoveAll(r => r.Turn != State.TurnNumber);
                State.CantBeBlockedThisTurn.Add((unblockable.Filter, ctx.Controller, State.TurnNumber));
                break;
            case ShuffleFromHand shuffle:
            {
                var player = State.GetPlayer(ctx.Controller);
                var hand = player.Hand.ToList();
                int n = Math.Min(shuffle.Count, hand.Count);
                if (n > 0)
                {
                    var picked = await ControllerOf(player.Id).ChooseCardsAsync(ViewFor(player.Id), new CardChoiceRequest(n == 1 ? "Choose a card from your hand to shuffle into your library" : $"Choose {n} cards from your hand to shuffle into your library",
                        ctx.Source.Id, hand.Select(id => ViewBuilder.Card(State, id, player.Id)).ToList(), n, n, CardChoicePurpose.ScryToBottom));
                    Require(picked.Count == n && picked.Distinct().Count() == n && picked.All(hand.Contains), "Choose cards from your hand.");
                    foreach (var id in picked) await MoveCardAsync(id, Zone.Library);
                }
                Shuffle(player);
                break;
            }
            case CastFromOutsideFree outside:
            {
                var player = State.GetPlayer(ctx.Controller);
                var backedOut = new HashSet<CardId>();
                while (true)
                {
                    var castable = player.Outside.Select(State.GetCard).Where(c => !c.Is(CardType.Land) && !backedOut.Contains(c.Id)
                        && Matches(outside.Filter with { Controller = ControllerFilter.Any }, c, player.Id, ctx.Source, player.Id) && CastableFreeNow(c, player.Id)).ToList();
                    if (castable.Count == 0) break;
                    var pick = await ControllerOf(player.Id).ChooseCardsAsync(ViewFor(player.Id), new CardChoiceRequest(
                        $"{ctx.Source.Name}: you may cast one of these without paying its mana cost (or none to stop)", ctx.Source.Id,
                        castable.Select(c => ViewBuilder.Card(State, c.Id, player.Id, reveal: true)).ToList(), 0, 1, CardChoicePurpose.ToBattlefield));
                    if (pick.Count == 0) break;
                    Require(pick.Count == 1 && castable.Any(c => c.Id == pick[0]), "Choose one of the listed cards.");
                    if (!await CastNowWithoutPayingAsync(player, pick[0])) backedOut.Add(pick[0]);
                }
                break;
            }
            default:
                throw new NotSupportedException($"Effect {effect.GetType().Name} is not implemented.");
        }
    }
}
