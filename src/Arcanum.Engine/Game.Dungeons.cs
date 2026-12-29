// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;

namespace Arcanum.Engine;

/// <summary>Dungeons (rules 309 and 701.49) and dice (rule 706). See "Dungeons and dice" in docs/card-scripts.md.</summary>
public sealed partial class Game
{
    private async Task ApplyDungeonsAsync(DungeonsEffect effect, EffectContext ctx)
    {
        switch (effect)
        {
            case VentureIntoDungeon:
                await VentureAsync(ctx.Controller, ctx.Source);
                break;
            case PlayExiledNow:
                await PlayAnyNumberNowAsync(ctx, ctx.Results.Exiled.ToList(), "from among them", paying: true);
                break;
            case RollDie die:
                await RollDiceAsync(die, ctx);
                break;
        }
    }

    // ------------------------------------------------------------------ dungeons

    private async Task VentureAsync(PlayerId who, Card source)
    {
        var player = State.GetPlayer(who);
        if (player.LastVentureTurn == State.TurnNumber
            && State.OpponentsOf(who).Any(o => State.PermanentsControlledBy(o).Any(c => c.HasTextAbilities && c.Definition.OpponentsVentureOncePerTurn))) return;

        int room = 0;
        if (player.Dungeon is { } current && State.GetCard(current).Definition.Dungeon!.Rooms[player.DungeonRoom].LeadsTo is { Count: > 0 } next)
        {
            // 701.49b: a room the current one's arrows lead to.
            var rooms = State.GetCard(current).Definition.Dungeon!.Rooms;
            room = next.Count == 1 ? next[0] : next[await ControllerOf(who).ChooseOptionAsync(ViewFor(who), new OptionRequest(
                $"{State.GetCard(current).Name}: choose the next room", source.Id, next.Select(r => $"{rooms[r].Name} — {rooms[r].Ability.Text}").ToList(), OptionKind.Other)
                { Suggested = 0 })];
        }
        else
        {
            // 701.49c: on the bottommost room, that dungeon is completed first; 701.49a: then a new one starts.
            if (player.Dungeon is not null) CompleteDungeon(player);
            if (Config.Dungeons is not { Count: > 0 } dungeons) return;
            // The computer starts the one it has completed the fewest times.
            int suggested = Enumerable.Range(0, dungeons.Count).MinBy(i => player.CompletedDungeons.Count(n => n == dungeons[i].Name));
            int pick = dungeons.Count == 1 ? 0 : await ControllerOf(who).ChooseOptionAsync(ViewFor(who), new OptionRequest(
                $"{source.Name}: choose a dungeon to enter", source.Id, dungeons.Select(d => d.Name).ToList(), OptionKind.Dungeon) { Suggested = suggested });
            var id = new CardId(State.Cards.Keys.Max(k => k.Value) + 1);
            State.Cards.Add(id, new Card(id, dungeons[pick] with { IsEmblem = true, IsToken = true }, who) { Zone = Zone.Command, Timestamp = NewTimestamp() });
            player.Dungeon = id;
        }
        player.DungeonRoom = room;
        player.LastVentureTurn = State.TurnNumber;
        var dungeon = State.GetCard(player.Dungeon!.Value);
        var entered = dungeon.Definition.Dungeon!.Rooms[room];
        Emit(new VenturedIntoDungeon(who, dungeon.Id, dungeon.Name, entered.Name, entered.Ability.Text));
        AddPending(dungeon.Id, entered.Ability, who, new TriggerInfo(Player: who));
    }

    /// <summary>
    /// Rule 704.5t: a dungeon whose venture marker is on the bottommost room leaves the game once that room's ability has left the stack.
    /// </summary>
    private bool CompleteFinishedDungeons()
    {
        bool any = false;
        foreach (var player in State.LivingPlayers.Where(p => p.Dungeon is not null).ToList())
        {
            var id = player.Dungeon!.Value;
            if (State.GetCard(id).Definition.Dungeon!.Rooms[player.DungeonRoom].LeadsTo.Count > 0) continue;
            if (_pendingTriggers.Any(t => t.Source == id) || State.Stack.Any(s => s is AbilityOnStack a && a.Source == id)) continue;
            CompleteDungeon(player);
            any = true;
        }
        return any;
    }

    /// <summary>The dungeon card is removed from the game, which completes it (rule 309.7).</summary>
    private void CompleteDungeon(Player player)
    {
        var dungeon = State.GetCard(player.Dungeon!.Value);
        player.Dungeon = null;
        player.DungeonRoom = 0;
        player.CompletedDungeons.Add(dungeon.Name);
        Emit(new DungeonCompleted(player.Id, dungeon.Id, dungeon.Name));
        QueueForPlayer(TriggerEvent.YouCompleteDungeon, player.Id, 0);
    }

    /// <summary>Abilities of a player's objects (and of cards in their graveyard that work there) about something that player did.</summary>
    private void QueueForPlayer(TriggerEvent trigger, PlayerId who, int amount)
    {
        foreach (var (observer, abilities) in Observers().Where(o => (o.Card.Zone == Zone.Graveyard ? o.Card.Owner : o.Card.Controller) == who))
            foreach (var ability in abilities.Where(a => a.Trigger == trigger).ToList())
                AddPending(observer.Id, ability, who, new TriggerInfo(Player: who, Amount: amount));
    }

    private int ExtraRoomTriggers(TriggeredAbility ability, PlayerId owner) => ability.Trigger == TriggerEvent.DungeonRoomEntered
        ? State.PermanentsControlledBy(owner).Count(c => c.HasTextAbilities && c.Definition.RoomAbilitiesTriggerAgain) : 0;

    // ------------------------------------------------------------------ dice

    private async Task RollDiceAsync(RollDie die, EffectContext ctx)
    {
        while (true)
        {
            int count = die.Count is { } many ? Eval(many, ctx) : 1;
            if (count <= 0) { ctx.Results.Rolled = 0; return; }
            int added = (die.Add is { } add ? Eval(add, ctx) : 0) - (die.Subtract is { } less ? Eval(less, ctx) : 0);
            var results = Roll(ctx.Controller, ctx.Source, die.Sides, count, die.IgnoreLowest, added);
            int result = results.Sum() + added;
            if (die.ChooseOne && results.Count == 2)
            {
                int pick = results[0] == results[1] ? 0 : await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller), new OptionRequest(
                    $"{ctx.Source.Name}: choose one result", ctx.Source.Id, results.Select(r => r.ToString()).ToList(), OptionKind.Other)
                    { Suggested = results[0] >= results[1] ? 0 : 1 });
                result = results[pick] + added;
                ctx.Results.OtherRolled = results[1 - pick] + added;
            }
            ctx.Results.Rolled = result;
            if (die.Table.FirstOrDefault(r => result >= r.Min && result <= r.Max) is not { } row) return;
            await ApplyAllAsync(row.Effects, ctx);
            if (!row.MayRollAgain || State.IsGameOver
                || !await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"{ctx.Source.Name}: roll again?", ctx.Source.Id))) return;
        }
    }

    /// <summary>
    /// A player rolls dice (rule 706): the results that aren't ignored, in the order rolled. An ignored roll never happened (706.6), so only
    /// the others make abilities trigger.
    /// </summary>
    private List<int> Roll(PlayerId who, Card source, int sides, int count, int ignoreLowest, int added)
    {
        // "Instead roll that many dice plus one and ignore the lowest roll": each such effect adds its own die.
        int extra = State.PermanentsControlledBy(who).Count(c => c.HasTextAbilities && c.Definition.RollsExtraDie);
        var rolls = Enumerable.Range(0, count + extra).Select(_ => Rng.Next(sides) + 1).ToList();
        var ignored = rolls.Select((r, i) => (r, i)).OrderBy(x => x.r).Take(ignoreLowest + extra).Select(x => x.i).ToHashSet();
        var kept = rolls.Where((_, i) => !ignored.Contains(i)).ToList();
        Emit(new DiceRolled(who, source.Id, sides, kept, rolls.Where((_, i) => ignored.Contains(i)).ToList(), added));
        if (kept.Count == 0) return kept;
        QueueForPlayer(TriggerEvent.YouRollDice, who, kept.Max() + added);
        foreach (int natural in kept)
        {
            if (natural == 20) QueueForPlayer(TriggerEvent.YouRollNatural20, who, natural);
            if (natural == sides) QueueForPlayer(TriggerEvent.YouRollHighestNatural, who, natural);
        }
        return kept;
    }
}
