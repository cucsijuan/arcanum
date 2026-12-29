// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;

namespace Arcanum.Engine;

/// <summary>Effects and rules first needed by a block about inventors and vehicles (see "Inventions" in docs/card-scripts.md).</summary>
public sealed partial class Game
{
    private async Task ApplyInventionsAsync(InventionsEffect effect, EffectContext ctx)
    {
        switch (effect)
        {
            case AnotherCounterOfChosenKind another:
                await AnotherCounterOfChosenKindAsync(another, ctx);
                break;
            case MoveAnyNumberOfCounters move:
            {
                var from = CardsFor(move.From, ctx).FirstOrDefault();
                var to = CardsFor(move.To, ctx).FirstOrDefault();
                if (from is not { Zone: Zone.Battlefield } || to is not { Zone: Zone.Battlefield } || from.Id == to.Id) break;
                // A counter that can't be put on the other permanent isn't moved (rule 122.5).
                int most = from.CounterCount(move.Kind);
                if (most == 0 || CountersBannedOn(to, null) || to.Has(Cards.Keyword.CantHaveCounters)) break;
                int moved = await ControllerOf(ctx.Controller).ChooseNumberAsync(ViewFor(ctx.Controller), new NumberRequest(
                    $"{ctx.Source.Name}: move how many {CounterName(move.Kind)} counters from {from.Name} to {to.Name}?", ctx.Source.Id, 0, most));
                Require(moved >= 0 && moved <= most, "Choose a number of counters it has.");
                if (moved == 0) break;
                RemoveCountersFrom(from, move.Kind, moved);
                PutCounters(to, move.Kind, moved, ctx.Controller);
                break;
            }
            case ExchangeHandCardsWithLibraryTop:
                await ExchangeHandCardsWithLibraryTopAsync(ctx);
                break;
            case OpponentMayTakeOneOfExiled offered:
                await OpponentMayTakeOneOfExiledAsync(offered, ctx);
                break;
            case PlayExiledThisTurn:
                foreach (var id in ctx.Results.Exiled.Where(id => State.GetCard(id).Zone == Zone.Exile).ToList())
                    State.PlayableFromExile.Add(new PlayableFromExile(id, State.GetCard(id).Version, ctx.Controller, State.TurnNumber) { MadeOnTurn = State.TurnNumber });
                break;
            case PayEnergyOrElse pay:
                if (State.GetPlayer(ctx.Controller).Energy >= pay.Amount) PayEnergy(ctx.Controller, pay.Amount, ctx.Source.Id);
                else await ApplyAllAsync(pay.Else, ctx);
                break;
            default:
                throw new InvalidOperationException($"Unknown effect {effect.GetType().Name}");
        }
    }

    private async Task AnotherCounterOfChosenKindAsync(AnotherCounterOfChosenKind another, EffectContext ctx)
    {
        async Task<int> Choose(string of, IReadOnlyList<string> kinds)
        {
            int pick = kinds.Count == 1 ? 0 : await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller),
                new OptionRequest($"{ctx.Source.Name}: give {of} another counter of which kind?", ctx.Source.Id, kinds, OptionKind.Other));
            Require(pick >= 0 && pick < kinds.Count, "Choose one of the counters.");
            return pick;
        }

        foreach (var card in CardsFor(another.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
        {
            var kinds = card.Counters.Where(kv => kv.Value > 0).Select(kv => kv.Key).ToList();
            if (kinds.Count > 0) PutCounters(card, kinds[await Choose(card.Name, kinds.Select(CounterName).ToList())], 1, ctx.Controller);
        }
        foreach (var player in PlayersFor(another.What, ctx).Distinct().Select(State.GetPlayer).ToList())
        {
            var kinds = PlayerCounterKinds(player);
            if (kinds.Count == 0) continue;
            int given = GivePlayerCounters(player.Id, kinds[await Choose(player.Name, kinds)], 1, ctx.Controller, ctx.Source.Id);
            if (given > 0) Emit(new PlayerCountersPut(player.Id, given, ctx.Controller));
        }
    }

    /// <summary>
    /// Gives a player counters of a kind they can have ("poison", "experience", "energy"), after what replaces getting them. Returns how many
    /// were given; the caller announces every kind given at once with <see cref="PlayerCountersPut"/>.
    /// </summary>
    private int GivePlayerCounters(PlayerId player, string kind, int count, PlayerId placedBy, CardId source)
    {
        if (count <= 0 || CountersBannedOn(null, player)) return 0;
        var p = State.GetPlayer(player);
        switch (kind)
        {
            case "poison":
                if (PoisonBanned(player)) return 0;
                count = PlayerCounters(placedBy, count, player, poison: true);
                p.Poison += count;
                if (count > 0) Emit(new PoisonGiven(player, count));
                return count;
            case "experience":
                count = PlayerCounters(placedBy, count, player);
                p.Experience += count;
                return count;
            default:
                count = EnergyGained(player, count, placedBy);
                p.Energy += count;
                if (count > 0) Emit(new EnergyChanged(player, count, p.Energy, source));
                return count;
        }
    }

    /// <summary>Another counter of each kind a player has (proliferate, "for each kind of counter on target player, give them another").</summary>
    private void GiveAnotherOfEachKind(PlayerId player, PlayerId placedBy, CardId source)
    {
        int given = PlayerCounterKinds(State.GetPlayer(player)).Sum(kind => GivePlayerCounters(player, kind, 1, placedBy, source));
        if (given > 0) Emit(new PlayerCountersPut(player, given, placedBy));
    }

    private async Task ExchangeHandCardsWithLibraryTopAsync(EffectContext ctx)
    {
        var who = ctx.Controller;
        var player = State.GetPlayer(who);
        var hand = player.Hand.ToList();
        if (hand.Count == 0) return;
        var picked = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(
            $"{ctx.Source.Name}: exile any number of cards from your hand face down", ctx.Source.Id,
            hand.Select(id => ViewBuilder.Card(State, id, who)).ToList(), 0, hand.Count, CardChoicePurpose.Discard));
        Require(picked.Distinct().Count() == picked.Count && picked.All(hand.Contains), "Choose cards from your hand.");
        if (picked.Count == 0) return;
        BeginSimultaneous();
        foreach (var id in picked) await MoveCardAsync(id, Zone.Exile, faceDown: true);
        EndSimultaneous();
        // As many as there are, when the library holds fewer; they're put into the hand, not drawn.
        foreach (var id in player.Library.Take(picked.Count).ToList()) await MoveCardAsync(id, Zone.Hand);
        var back = picked.Where(id => State.GetCard(id).Zone == Zone.Exile).ToList();
        // The first one chosen goes back first, so the last one chosen ends on top.
        foreach (var id in await OrderAsync(who, back, "Choose the card to put on top of your library next (the last one ends on top)", ctx.Source))
            await MoveCardAsync(id, Zone.Library);
        Emit(new ChoiceMade(ctx.Source.Id, $"{picked.Count} card{(picked.Count == 1 ? "" : "s")} exchanged"));
    }

    private async Task OpponentMayTakeOneOfExiledAsync(OpponentMayTakeOneOfExiled offered, EffectContext ctx)
    {
        var who = ctx.Controller;
        var exiled = ctx.Results.Exiled.Concat(ctx.Results.Found).Distinct().Where(id => State.GetCard(id).Zone == Zone.Exile).ToList();
        if (exiled.Count == 0) return;
        if (PlayersFor(offered.Opponent, ctx).Cast<PlayerId?>().FirstOrDefault() is { } opponent)
        {
            var taken = await ControllerOf(opponent).ChooseCardsAsync(ViewFor(opponent), new CardChoiceRequest(
                $"{ctx.Source.Name}: you may put one of these cards onto the battlefield under your control ({State.GetPlayer(who).Name} gets the rest)", ctx.Source.Id,
                exiled.Select(id => ViewBuilder.Card(State, id, opponent, reveal: true)).ToList(), 0, 1, CardChoicePurpose.ToBattlefield));
            Require(taken.Count <= 1 && taken.All(exiled.Contains), "Choose one of the exiled cards.");
            foreach (var id in taken)
            {
                await MoveCardAsync(id, Zone.Battlefield, controller: opponent);
                exiled.Remove(id);
            }
        }
        BeginEnteringTogether();
        foreach (var id in exiled) await MoveCardAsync(id, Zone.Battlefield, controller: who);
        EndEnteringTogether();
    }

    /// <summary>
    /// "Players can't untap more than two permanents during their untap steps": the active player chooses which ones untap (rule 502.3). Several
    /// such limits don't add up: the smallest one holds.
    /// </summary>
    private async Task KeepUntapLimitAsync(List<Card> untapping)
    {
        var active = State.ActivePlayer;
        var limits = State.Battlefield.Select(State.GetCard).Where(c => c.HasTextAbilities && c.Definition.UntapAtMost > 0 && !(c.Definition.UntapAtMostWhileUntapped && c.Tapped))
            .Select(c => (Source: c, Most: c.Definition.UntapAtMost))
            .Concat(State.Battlefield.Select(State.GetCard).Where(c => c.HasTextAbilities).Concat(State.Emblems.Select(State.GetCard))
                .Where(c => c.Definition.OpponentsUntapAtMost > 0 && State.OpponentsOf(c.Zone == Zone.Battlefield ? c.Controller : c.Owner).Contains(active))
                .Select(c => (Source: c, Most: c.Definition.OpponentsUntapAtMost)))
            .OrderBy(l => l.Most).ToList();
        if (limits.Count == 0 || untapping.Count <= limits[0].Most) return;
        var (source, most) = limits[0];
        var keep = await ControllerOf(active).ChooseCardsAsync(ViewFor(active), new CardChoiceRequest($"{source.Name}: choose {most} permanents to untap", source.Id,
            untapping.Select(c => ViewBuilder.Card(State, c.Id, active)).ToList(), most, most, CardChoicePurpose.Keep));
        Require(keep.Count == most && keep.Distinct().Count() == most && keep.All(id => untapping.Any(c => c.Id == id)), $"Choose {most} of the permanents.");
        untapping.RemoveAll(c => !keep.Contains(c.Id));
    }

    /// <summary>
    /// A player's maximum hand size, null for none: the effects that set, reduce or remove it apply in timestamp order (rule 613.11), so of
    /// "your maximum hand size is two" and "you have no maximum hand size" the later one holds.
    /// </summary>
    private int? MaximumHandSizeOf(PlayerId who)
    {
        var player = State.GetPlayer(who);
        var changes = new List<(long Timestamp, Func<int?, int?> Change)>();
        foreach (var c in State.Battlefield.Select(State.GetCard).Where(c => c.HasTextAbilities))
        {
            bool yours = c.Controller == who, opposing = State.OpponentsOf(c.Controller).Contains(who);
            if (yours && c.Definition.YourMaximumHandSize is { } size) changes.Add((c.Timestamp, _ => size));
            if (yours && c.Definition.YourMaximumHandSizeFrom is { } from)
                changes.Add((c.Timestamp, _ => Math.Max(0, Eval(from, new EffectContext(who, c, Array.Empty<ChosenTarget>(), Array.Empty<bool>())))));
            // "Delirium — … each opponent's maximum hand size is equal to seven minus the number of those card types."
            if (opposing && (c.Definition.ExtraRules & Cards.ExtraRules.OpponentsHandSizeSevenMinusCardTypes) != 0 && CardTypesIn(c.Controller) >= 4)
                changes.Add((c.Timestamp, _ => Math.Max(0, 7 - CardTypesIn(c.Controller))));
            // "Each opponent's maximum hand size is reduced by seven": nothing to reduce while there is no maximum.
            if (opposing && c.Definition.OpponentsMaximumHandSizeReduction is > 0 and var less) changes.Add((c.Timestamp, max => max - less));
            if (c.Definition.PlayersHaveNoMaximumHandSize || yours && (c.Replaces & Cards.Replacements.NoMaximumHandSize) != 0) changes.Add((c.Timestamp, _ => null));
        }
        foreach (var less in State.MaximumHandSizeReductions.Where(r => r.Player == who)) changes.Add((less.Timestamp, max => max - less.By));
        foreach (var emblem in State.Emblems.Select(State.GetCard).Where(e => e.Owner == who && (e.Replaces & Cards.Replacements.NoMaximumHandSize) != 0))
            changes.Add((emblem.Timestamp, _ => null));
        if (player.NoMaximumHandSize) changes.Add((player.NoMaximumHandSizeSince, _ => null));
        if (player.NoMaximumHandSizeUntilNextTurn) changes.Add((player.NoMaximumHandSizeUntilNextTurnSince, _ => null));
        int? size0 = Config.MaxHandSize;
        foreach (var (_, change) in changes.OrderBy(c => c.Timestamp)) size0 = change(size0);
        return size0 is { } final ? Math.Max(0, final) : null;
    }

    /// <summary>Whether this ability is a crew ability: its cost taps creatures for crew, or it's paid "rather than pay the crew cost".</summary>
    private static bool IsCrewAbility(AbilityDefinition ability) =>
        ability is ActivatedAbility { Cost.Extra: { } extra } && (extra.InsteadOfCrew || extra is { CrewPower: > 0, Teamwork: false, Saddle: false });
}
