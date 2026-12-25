// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;

namespace Arcanum.Engine;

/// <summary>Effects and rules first needed by a set of angels and paired creatures (see "Angels" in docs/card-scripts.md).</summary>
public sealed partial class Game
{
    /// <summary>"Prevent that damage and exile that many cards from the top of your library": the exiles owed once the damage is dealt.</summary>
    private readonly List<(PlayerId Player, int Count)> _damageExilesLibrary = new();

    private async Task ExileLibraryForDamageAsync()
    {
        var owed = _damageExilesLibrary.GroupBy(d => d.Player).Select(g => (Player: g.Key, Count: g.Sum(d => d.Count))).ToList();
        _damageExilesLibrary.Clear();
        foreach (var (player, count) in owed)
        {
            BeginSimultaneous();
            foreach (var id in State.GetPlayer(player).Library.Take(count).ToList()) await MoveCardAsync(id, Zone.Exile);
            EndSimultaneous();
        }
    }

    /// <summary>The creature a creature is paired with (rule 702.95), or null.</summary>
    private Card? PartnerOf(Card card) =>
        card.PairedWith is { } pair && State.GetCard(pair.Card) is { Zone: Zone.Battlefield } partner && partner.Version == pair.Version ? partner : null;

    private async Task ApplyAngelsAsync(AngelsEffect effect, EffectContext ctx)
    {
        switch (effect)
        {
            case GatherAuras gather:
                if (CardsFor(gather.Host, ctx).FirstOrDefault(c => c.Zone == Zone.Battlefield) is { } host) await GatherAurasAsync(host, ctx);
                break;
            case AttacksPlayerUntilEndOfYourNextTurn attacks:
                if (PlayersFor(attacks.Player, ctx).Cast<PlayerId?>().FirstOrDefault() is not { } attacked) break;
                foreach (var card in CardsFor(attacks.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                    State.AttackPlayerUntilEndOfNextTurn.Add((card.Id, card.Version, attacked, ctx.Controller, State.TurnNumber));
                break;
            case EachPlayerExilesPermanentsOrHand each:
                await EachPlayerExilesPermanentsOrHandAsync(Math.Max(0, Eval(each.Count, ctx)), ctx);
                break;
            case SacrificeTypesInChosenOrder order:
            {
                var left = order.Types.ToList();
                var chosen = new List<CardType>();
                while (left.Count > 1)
                {
                    int count = chosen.Count + 1;
                    int pick = await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller), new OptionRequest(
                        $"{ctx.Source.Name}: which permanents does each player sacrifice {(count == 1 ? "first (one of them)" : "next (two of them)")}?", ctx.Source.Id,
                        left.Select(t => $"{t}s").ToList(), OptionKind.Other));
                    Require(pick >= 0 && pick < left.Count, "Choose one of the types.");
                    chosen.Add(left[pick]);
                    left.RemoveAt(pick);
                }
                chosen.AddRange(left);
                Emit(new ChoiceMade(ctx.Source.Id, string.Join(", ", chosen.Select(t => $"{t}s"))));
                for (int i = 0; i < chosen.Count; i++)
                    await ApplyAllAsync(new Effect[] { new Sacrifice(i + 1, new ObjectFilter(chosen[i]), new Subject(SubjectKind.EachPlayer)) }, ctx);
                break;
            }
            case SacrificeAtRandomUntilLand random:
                foreach (var player in InTurnOrder(random.Who, ctx))
                    while (State.PermanentsControlledBy(player).ToList() is { Count: > 0 } theirs)
                    {
                        var picked = theirs[Rng.Next(theirs.Count)];
                        Emit(new ChoiceMade(ctx.Source.Id, picked.Name));
                        if (!CanBeSacrificedBy(picked, player)) break;
                        bool land = picked.Is(CardType.Land);
                        await SacrificePermanentAsync(picked.Id);
                        ctx.Results.Sacrificed.Add(picked.Id);
                        if (land || State.IsGameOver) break;
                    }
                break;
            case ExileTopPutPermanentRepeat:
                while (State.GetPlayer(ctx.Controller).Library is { Count: > 0 } library)
                {
                    var top = State.GetCard(library[0]);
                    await MoveCardAsync(top.Id, Zone.Exile);
                    if (top.Zone != Zone.Exile || !top.PrintedDefinition.Types.IsPermanent()) break;
                    if (!await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"Put {top.Name} onto the battlefield?", top.Id))) break;
                    await MoveCardAsync(top.Id, Zone.Battlefield, controller: ctx.Controller);
                    if (top.Zone != Zone.Battlefield) break;
                    ctx.Results.Entered.Add(top.Id);
                }
                break;
            default:
                throw new NotSupportedException($"Effect {effect.GetType().Name} is not implemented.");
        }
    }

    private async Task GatherAurasAsync(Card host, EffectContext ctx)
    {
        var you = ctx.Controller;
        bool Fits(Card c) => c.HasSubtype("Aura") && c.Definition.EnchantTarget is { } enchant && CanEnchant(c, enchant, host);
        async Task<IReadOnlyList<CardId>> Pick(List<Card> options, string prompt, CardChoicePurpose purpose)
        {
            if (options.Count == 0) return Array.Empty<CardId>();
            var picked = await ControllerOf(you).ChooseCardsAsync(ViewFor(you), new CardChoiceRequest(prompt, ctx.Source.Id,
                options.Select(c => ViewBuilder.Card(State, c.Id, you, reveal: true)).ToList(), 0, options.Count, purpose));
            Require(picked.Distinct().Count() == picked.Count && picked.All(id => options.Any(c => c.Id == id)), "Choose among the listed Auras.");
            return picked;
        }
        var attached = await Pick(State.Battlefield.Select(State.GetCard).Where(c => c.Id != host.Id && c.AttachedTo != host.Id && Fits(c)).ToList(),
            $"Attach any number of Auras to {host.Name}", CardChoicePurpose.Keep);
        foreach (var id in attached)
        {
            var aura = State.GetCard(id);
            BecomeAttached(aura, host.Id);
            await ChooseCopiedOnAttachAsync(aura);
            ctx.Results.Attached++;
            ctx.Results.AttachedCards.Add(id);
        }
        if (attached.Count > 0) RecomputeContinuousEffects();
        var player = State.GetPlayer(you);
        var put = await Pick(player.Graveyard.Concat(player.Hand).Select(State.GetCard).Where(Fits).ToList(),
            $"Put any number of Auras from your graveyard and hand onto the battlefield attached to {host.Name}", CardChoicePurpose.ToBattlefield);
        BeginSimultaneous();
        foreach (var id in put)
        {
            await MoveCardAsync(id, Zone.Battlefield, controller: you, attachTo: host.Id);
            if (State.GetCard(id).Zone == Zone.Battlefield) ctx.Results.Entered.Add(id);
        }
        EndSimultaneous();
    }

    /// <summary>Everyone chooses in turn order (the cards of a hand stay hidden until then), then all the chosen ones are exiled at the same time (rule 101.4).</summary>
    private async Task EachPlayerExilesPermanentsOrHandAsync(int count, EffectContext ctx)
    {
        if (count == 0) return;
        var exiled = new List<CardId>();
        foreach (var who in State.ApnapOrder().ToList())
        {
            var options = State.PermanentsControlledBy(who).Select(c => c.Id).Concat(State.GetPlayer(who).Hand).ToList();
            int n = Math.Min(count, options.Count);
            if (n == 0) continue;
            var pick = n == options.Count ? options : await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(
                $"{ctx.Source.Name}: exile {n} of your permanents and cards in hand", ctx.Source.Id, options.Select(id => ViewBuilder.Card(State, id, who)).ToList(), n, n, CardChoicePurpose.Sacrifice));
            Require(pick.Count == n && pick.Distinct().Count() == n && pick.All(options.Contains), "Choose that many of the listed cards.");
            exiled.AddRange(pick);
        }
        BeginSimultaneous();
        foreach (var id in exiled)
        {
            await MoveCardAsync(id, Zone.Exile);
            ctx.Results.Exiled.Add(id);
        }
        EndSimultaneous();
    }
}
