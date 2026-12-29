// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;
using CardType = Arcanum.Engine.Cards.CardType;

namespace Arcanum.Engine;

/// <summary>Effects and rules first needed by a block about voyages, dinosaurs and lost cities (see "Voyages" in docs/card-scripts.md).</summary>
public sealed partial class Game
{
    private async Task ApplyVoyagesAsync(VoyagesEffect effect, EffectContext ctx)
    {
        switch (effect)
        {
            case RevealTopIntoHandUnlessOpponentPaysLife reveal:
                await RevealTopIntoHandUnlessOpponentPaysLifeAsync(reveal, ctx);
                break;
            case ExiledPilesOntoBattlefield piles:
                await ExiledPilesOntoBattlefieldAsync(piles, ctx);
                break;
            case OpponentsTokensAreYoursThisTurn:
                State.TokensCreatedForThisTurn.RemoveAll(t => t.Turn != State.TurnNumber);
                State.TokensCreatedForThisTurn.Add((ctx.Controller, State.TurnNumber, ctx.Source.Id));
                break;
            case CantCastDuringNextTurn ban:
                foreach (var player in PlayersFor(ban.Who, ctx).ToList())
                    State.CantCastDuringNextTurn.Add((player, ban.Spells with { Controller = ControllerFilter.Any }, State.TurnNumber));
                break;
            case SpellsFlashThisTurn flash:
                State.GetPlayer(ctx.Controller).SpellsFlashThisTurn.Add(flash.Spells with { Controller = ControllerFilter.Any });
                break;
            case SpellGainsAbilities gains:
                foreach (var card in CardsFor(gains.What, ctx).Where(c => c.Zone == Zone.Stack).ToList())
                    State.AbilitiesOnEnter[(card.Id, card.Version)] =
                        (State.AbilitiesOnEnter.GetValueOrDefault((card.Id, card.Version)) ?? Array.Empty<AbilityDefinition>()).Concat(gains.Abilities).ToList();
                break;
            case NoteAmount note:
                ctx.Results.NotedAmount = Eval(note.Amount, ctx);
                break;
        }
    }

    private async Task RevealTopIntoHandUnlessOpponentPaysLifeAsync(RevealTopIntoHandUnlessOpponentPaysLife reveal, EffectContext ctx)
    {
        var player = State.GetPlayer(ctx.Controller);
        var cards = player.Library.Take(reveal.Count).ToList();
        if (cards.Count == 0) return;
        Emit(new CardsRevealed(player.Id, cards));
        var taken = new List<CardId>();
        foreach (var id in cards)
        {
            bool paid = false;
            // Any opponent may pay, each asked in turn order until one does.
            foreach (var opponent in State.ApnapOrder().Where(o => State.OpponentsOf(ctx.Controller).Contains(o)).ToList())
            {
                if (State.GetPlayer(opponent).Life < reveal.Life) continue; // rule 119.4
                if (!await ControllerOf(opponent).ChooseYesNoAsync(ViewFor(opponent), new YesNoRequest(
                        $"{ctx.Source.Name}: pay {reveal.Life} life to exile {State.GetCard(id).Name}? (Otherwise {player.Name} puts it into their hand.)", id))) continue;
                PayLife(opponent, reveal.Life);
                Emit(new ChoiceMade(ctx.Source.Id, $"{State.GetPlayer(opponent).Name} pays {reveal.Life} life: {State.GetCard(id).Name} is exiled") { Sentence = true });
                paid = true;
                break;
            }
            if (!paid) taken.Add(id);
        }
        BeginSimultaneous();
        foreach (var id in taken) await MoveCardAsync(id, Zone.Hand);
        EndSimultaneous();
        BeginSimultaneous();
        foreach (var id in cards.Where(id => !taken.Contains(id) && State.GetCard(id).Zone == Zone.Library)) await MoveCardAsync(id, Zone.Exile);
        EndSimultaneous();
    }

    private async Task ExiledPilesOntoBattlefieldAsync(ExiledPilesOntoBattlefield piles, EffectContext ctx)
    {
        var who = ctx.Controller;
        var cards = CardsFor(piles.Cards, ctx).Where(c => c.Zone == Zone.Exile).Select(c => c.Id).Distinct().ToList();
        if (cards.Count == 0 || await ChooseOpponentAsync(who, ctx.Source, $"{ctx.Source.Name}: choose the opponent who separates the piles") is not { } opponent) return;
        var first = await ControllerOf(opponent).ChooseCardsAsync(ViewFor(opponent), new CardChoiceRequest(
            "Separate the exiled cards into two piles: choose the first pile", ctx.Source.Id,
            cards.Select(id => ViewBuilder.Card(State, id, opponent, reveal: true)).ToList(), 0, cards.Count, CardChoicePurpose.Keep));
        Require(first.All(cards.Contains) && first.Distinct().Count() == first.Count, "Choose among the exiled cards.");
        var second = cards.Where(id => !first.Contains(id)).ToList();
        string Names(IReadOnlyCollection<CardId> pile) => string.Join(", ", pile.Select(id => State.GetCard(id).Name));
        int chosen = await ControllerOf(who).ChooseOptionAsync(ViewFor(who), new OptionRequest($"{ctx.Source.Name}: choose the pile put onto the battlefield", ctx.Source.Id,
            new[] { $"Pile 1 ({first.Count}): {Names(first)}", $"Pile 2 ({second.Count}): {Names(second)}" }, OptionKind.Other));
        Require(chosen is 0 or 1, "Choose one of the piles.");
        Emit(new ChoiceMade(ctx.Source.Id, $"pile {chosen + 1}"));
        // Both piles move at the same time.
        BeginEnteringTogether();
        foreach (var id in chosen == 0 ? first : second) await MoveCardAsync(id, Zone.Battlefield, controller: who);
        foreach (var id in chosen == 0 ? second : first) await MoveCardAsync(id, Zone.Graveyard);
        EndEnteringTogether();
    }

    /// <summary>
    /// The player tokens about to be created under <paramref name="player"/>'s control are created under: "each token that would be created under
    /// an opponent's control this turn is created under your control instead" applies before what changes their number or kind (rule 616.1b), each
    /// effect once (rule 614.5), the player who would create them choosing among several.
    /// </summary>
    private async Task<PlayerId> TokenCreatorAsync(PlayerId player, string token)
    {
        var left = State.TokensCreatedForThisTurn.Where(t => t.Turn == State.TurnNumber && !State.GetPlayer(t.Player).HasLost).ToList();
        while (left.Count > 0)
        {
            var takers = left.Where(t => State.OpponentsOf(t.Player).Contains(player)).Select(t => t.Player).Distinct().ToList();
            if (takers.Count == 0) break;
            int pick = takers.Count == 1 ? 0 : await ControllerOf(player).ChooseOptionAsync(ViewFor(player), new OptionRequest(
                $"Choose the player who creates the {token} instead", null, takers.Select(p => State.GetPlayer(p).Name).ToList(), OptionKind.Other));
            Require(pick >= 0 && pick < takers.Count, "Choose one of the players.");
            var used = left.First(t => t.Player == takers[pick]);
            left.Remove(used);
            player = used.Player;
            Emit(new ChoiceMade(used.Source, $"{State.GetPlayer(player).Name} creates the {token}") { Sentence = true });
        }
        return player;
    }

    /// <summary>
    /// Whether a land entering the battlefield would lose the abilities of its rules text there (rule 614.12): an effect sets the types of lands
    /// like it (305.7), or makes them lose their abilities.
    /// </summary>
    private bool EntersWithoutItsRules(Card card)
    {
        var alone = new[] { card };
        foreach (var source in State.Battlefield.Select(State.GetCard).Where(c => c.Id != card.Id))
            foreach (var ability in source.Abilities.OfType<StaticAbility>()
                         .Where(a => !a.FromGraveyard && (a.LosesNonManaAbilities || a.LosesAllAbilities || LandTypeSetBy(source, a) is not null)))
            {
                if (ability.While is { } condition && !Holds(condition, source.Controller, source)) continue;
                if (!Affected(source, ability.Affects, alone).Contains(card)) continue;
                if (ability.Filter is { } filter && !Matches(filter with { Controller = filter.Controller }, card, card.Controller, source, source.Controller)) continue;
                return true;
            }
        return false;
    }
}
