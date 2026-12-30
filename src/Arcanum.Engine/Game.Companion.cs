// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.Rules;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;

namespace Arcanum.Engine;

/// <summary>
/// Companion (rule 702.139): before the game, a player may reveal a card from outside the game whose companion condition their
/// starting deck fulfills (103.2b); once during the game, at sorcery timing, they may pay {3} to put it into their hand (116.2g).
/// </summary>
public sealed partial class Game
{
    private static readonly ManaCost CompanionCost = ManaCost.Parse("{3}");

    /// <summary>The cards a player's starting deck is made of: their library and their commanders.</summary>
    private IEnumerable<CardDefinition> StartingDeck(Player player) =>
        player.Library.Concat(State.Cards.Values.Where(c => c.Owner == player.Id && c.Zone == Zone.Command).Select(c => c.Id))
            .Select(id => State.GetCard(id).PrintedDefinition);

    /// <summary>
    /// "As you create your deck, circle two of the colors below": asked before anything else happens in the game, for each such card of the
    /// deck. A commander's deck can only hold cards of the commander's color identity, so only those colors can be circled in it.
    /// </summary>
    private async Task CircleColorsAsync()
    {
        foreach (var playerId in State.ApnapOrder().ToList())
        {
            var player = State.GetPlayer(playerId);
            var commanders = State.Cards.Values.Where(c => c.IsCommanderCard && c.Owner == playerId).Select(c => c.PrintedDefinition).ToList();
            var allowed = commanders.SelectMany(d => d.ColorIdentity.Count > 0 ? d.ColorIdentity : d.ColorList).ToHashSet();
            var letters = ColorLetters.Where(l => commanders.Count == 0 || allowed.Contains(l)).ToList();
            var cards = player.Library.Where(id => State.GetCard(id).PrintedDefinition.CirclesTwoColors).OrderBy(id => id.Value).ToList();
            if (letters.Count < 2) continue; // no two colors it could have in this deck
            for (int n = 0; n < cards.Count; n++)
            {
                var circled = new List<string>();
                while (circled.Count < 2)
                {
                    var left = letters.Except(circled).ToList();
                    int pick = await ControllerOf(playerId).ChooseOptionAsync(ViewFor(playerId), new OptionRequest(
                        $"{State.GetCard(cards[n]).Name} ({n + 1} of {cards.Count} in your deck): circle two colors ({circled.Count + 1} of 2)", cards[n],
                        left.Select(l => ColorNames[Array.IndexOf(ColorLetters, l)]).ToList(), OptionKind.Color)
                    {
                        // A computer circles the colors its deck has the most cards of.
                        Suggested = left.IndexOf(left.MaxBy(l => player.Library.Count(id => State.GetCard(id).PrintedDefinition.ColorList.Contains(l)))!),
                    });
                    Require(pick >= 0 && pick < left.Count, "Choose one of the colors.");
                    circled.Add(left[pick]);
                }
                State.GetCard(cards[n]).CircleColors(circled.OrderBy(l => Array.IndexOf(ColorLetters, l)).ToList());
            }
        }
    }

    /// <summary>Each player in APNAP order may reveal one companion their starting deck allows (103.2b).</summary>
    private async Task RevealCompanionsAsync()
    {
        foreach (var playerId in State.ApnapOrder().ToList())
        {
            var player = State.GetPlayer(playerId);
            var deck = StartingDeck(player).ToList();
            var candidates = player.Outside.Where(id => State.GetCard(id).PrintedDefinition is var def
                && def.Companion is { } condition && condition.FulfilledBy(deck, Config.MinimumDeckSize) && MayComeIntoCommanderGame(player.Id, def, deck)).ToList();
            if (candidates.Count == 0) continue;
            var pick = await ControllerOf(playerId).ChooseCardsAsync(ViewFor(playerId), new CardChoiceRequest(
                "Reveal a companion? (Once during the game you may pay {3} to put it into your hand.)", null,
                candidates.Select(id => ViewBuilder.Card(State, id, playerId, reveal: true)).ToList(), 0, 1, CardChoicePurpose.Keep));
            Require(pick.All(candidates.Contains), "Choose one of your companions or none.");
            if (pick.Count == 0) continue;
            player.Companion = pick[0];
            State.GetCard(pick[0]).KnownTo.UnionWith(State.Players.Select(p => p.Id)); // revealed: everyone knows it
            Emit(new CardsRevealed(playerId, new[] { pick[0] }));
            Emit(new CompanionRevealed(playerId, pick[0]));
        }
    }

    /// <summary>
    /// Rule 903.11a: in a Commander game, a card brought in from outside the game can't share a name with a card of the
    /// player's starting deck (its commanders included, 903.5a), nor have a color outside their commanders' color identity.
    /// So a commander with companion can't also be its owner's companion, not even as a second copy.
    /// </summary>
    private bool MayComeIntoCommanderGame(PlayerId player, CardDefinition card, IReadOnlyList<CardDefinition> startingDeck)
    {
        if (Config.Commander is null) return true;
        if (startingDeck.Any(d => string.Equals(d.Name, card.Name, StringComparison.OrdinalIgnoreCase))) return false;
        static IEnumerable<string> Identity(CardDefinition d) => d.ColorIdentity.Count > 0 ? d.ColorIdentity : d.ColorList;
        var allowed = State.Cards.Values.Where(c => c.IsCommanderCard && c.Owner == player).SelectMany(c => Identity(c.PrintedDefinition)).ToHashSet();
        return Identity(card).All(allowed.Contains);
    }

    private IEnumerable<PlayerAction> CompanionActions(PlayerId playerId)
    {
        var player = State.GetPlayer(playerId);
        if (player.Companion is { } companion && !player.CompanionTaken && player.Outside.Contains(companion)
            && ManaPayment.FindPlan(State, playerId, CompanionCost) is not null)
            yield return new PutCompanionIntoHand(companion);
    }

    /// <summary>"Any player may pay {2} for that player to ignore this effect until end of turn": one action for each such permanent not ignored yet.</summary>
    private IEnumerable<PlayerAction> IgnoreSearchBanActions(PlayerId playerId) =>
        State.Battlefield.Select(State.GetCard).Where(c => c.HasTextAbilities && c.Definition.PlayersCantSearchLibraries && c.Definition.SearchBanIgnoreCost is { } cost
                && !State.SearchBanIgnored.Contains((playerId, c.Id, c.Version, State.TurnNumber)) && ManaPayment.FindPlan(State, playerId, cost) is not null)
            .Select(c => new IgnoreSearchBan(c.Id)).ToList();

    /// <summary>"Unless they pay {2} before that step": one action for each source with a payable delayed ability about this player.</summary>
    private IEnumerable<PlayerAction> AvoidDelayedTriggerActions(PlayerId playerId) =>
        State.AtNextUpkeep.Where(d => AvoiderOf(d) == playerId && d.AvoidCost is { } cost && ManaPayment.FindPlan(State, playerId, cost) is not null)
            .Select(d => d.Source).Distinct().Select(source => new PayToAvoidDelayedTrigger(source)).ToList();

    /// <summary>"Unless that player or that planeswalker's controller pays": who may pay, the controller of the permanent it's about as of now.</summary>
    private PlayerId? AvoiderOf(DelayedTrigger delayed) =>
        delayed.AboutCard is { } about && State.GetCard(about.Card) is { Zone: Zone.Battlefield } card && card.Version == about.Version ? card.Controller : delayed.About;

    private async Task<bool> PayToAvoidDelayedTriggerAsync(Player player, PayToAvoidDelayedTrigger action)
    {
        var delayed = State.AtNextUpkeep.FirstOrDefault(d => AvoiderOf(d) == player.Id && d.AvoidCost is not null && d.Source == action.Source);
        Require(delayed is not null, "Nothing to pay for there.");
        if (!await PayManaAsync(player, action.Source, delayed!.AvoidCost!, null)) return false;
        State.AtNextUpkeep.Remove(delayed);
        Emit(new ChoiceMade(action.Source, $"{player.Name} pays {delayed.AvoidCost} to avoid {State.GetCard(action.Source).Name}'s delayed ability") { Sentence = true });
        return true;
    }

    /// <summary>"You may pay {W} to end this effect": the licids that became Auras whose effect this player may end now.</summary>
    private IEnumerable<PlayerAction> EndLicidActions(PlayerId playerId) =>
        State.Battlefield.Select(State.GetCard).Where(c => c.LicidEnd is { } end && end.Player == playerId && ManaPayment.FindPlan(State, playerId, end.Cost) is not null)
            .Select(c => new EndLicidEffect(c.Id)).ToList();

    private async Task<bool> EndLicidEffectAsync(Player player, EndLicidEffect action)
    {
        var card = State.GetCard(action.Card);
        Require(card.Zone == Zone.Battlefield && card.LicidEnd is { } end && end.Player == player.Id, "Nothing to end there.");
        var cost = card.LicidEnd!.Value.Cost;
        if (!await PayManaAsync(player, card.Id, cost, null)) return false;
        if (card.Zone != Zone.Battlefield || card.LicidEnd is null) return true;
        // The effect ends: a creature again, no longer attached to anything (rule 301.5c, 704.5p).
        card.LicidEnd = null;
        if (card.AttachedTo is not null) { NoteUnattached(card); card.AttachedTo = null; }
        RecomputeContinuousEffects();
        Emit(new ChoiceMade(card.Id, $"{player.Name} pays {cost} to end the effect: {card.Name} is a creature again") { Sentence = true });
        return true;
    }

    private async Task<bool> IgnoreSearchBanAsync(Player player, IgnoreSearchBan action)
    {
        var card = State.GetCard(action.Card);
        Require(card.Zone == Zone.Battlefield && card.HasTextAbilities && card.Definition.PlayersCantSearchLibraries && card.Definition.SearchBanIgnoreCost is not null
                && !State.SearchBanIgnored.Contains((player.Id, card.Id, card.Version, State.TurnNumber)), "Nothing to ignore there.");
        if (!await PayManaAsync(player, card.Id, card.Definition.SearchBanIgnoreCost!, null)) return false;
        State.SearchBanIgnored.Add((player.Id, card.Id, card.Version, State.TurnNumber));
        Emit(new ChoiceMade(card.Id, $"{player.Name} pays {card.Definition.SearchBanIgnoreCost} to ignore {card.Name} until end of turn") { Sentence = true });
        return true;
    }

    private async Task<bool> PutCompanionIntoHandAsync(Player player, PutCompanionIntoHand action)
    {
        Require(player.Companion == action.Card && !player.CompanionTaken && player.Outside.Contains(action.Card)
                && player.Id == State.ActivePlayer && State.Step.IsMain() && State.Stack.Count == 0,
            "Your companion can be put into your hand once, any time you could cast a sorcery.");
        if (!await PayManaAsync(player, action.Card, CompanionCost, null)) return false;
        player.CompanionTaken = true;
        await MoveCardAsync(action.Card, Zone.Hand);
        Emit(new CompanionPutIntoHand(player.Id, action.Card));
        return true;
    }
}
