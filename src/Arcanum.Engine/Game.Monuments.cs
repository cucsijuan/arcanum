// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;

namespace Arcanum.Engine;

/// <summary>Effects and rules first needed by a block about monuments, gods and deserts (see "Monuments" in docs/card-scripts.md).</summary>
public sealed partial class Game
{
    /// <summary>The card being discarded to cycle it, while it moves ("… and it wasn't cycled").</summary>
    private CardId? _cycled;

    /// <summary>"That player searches the top four cards of that library instead": the cards the search under way sees, when it doesn't see the whole library.</summary>
    private (PlayerId Owner, IReadOnlyList<CardId> Cards)? _searchLimit;

    private async Task ApplyMonumentsAsync(MonumentsEffect effect, EffectContext ctx)
    {
        switch (effect)
        {
            case KeepGraveyardCards keep:
                await KeepGraveyardCardsAsync(keep, ctx);
                break;
            case OpponentsCantCastANameUntilYourNextTurn:
            {
                if (await ChooseCardNameAsync(ctx.Controller, ctx.Source.Id, $"{ctx.Source.Name}: choose a card name") is not { } name) break;
                foreach (var opponent in State.OpponentsOf(ctx.Controller).ToList())
                    State.NamesForbiddenUntilYourNextTurn.Add((ctx.Controller, opponent, name));
                Emit(new ChoiceMade(ctx.Source.Id, name));
                break;
            }
            case SearchLibraryAndGraveyardForNames search:
                await SearchLibraryAndGraveyardForNamesAsync(search, ctx);
                break;
            case RevealHandExileNamesakes reveal:
                foreach (var card in CardsFor(reveal.Of, ctx).ToList())
                {
                    bool gone = card.Zone != Zone.Battlefield && card.LastKnownInfo is not null;
                    var player = State.GetPlayer(gone ? card.LastKnownInfo!.Controller : card.Controller);
                    var hand = player.Hand.ToList();
                    if (hand.Count == 0) continue;
                    Emit(new CardsRevealed(player.Id, hand));
                    var name = gone ? card.LastKnownInfo!.Name : card.Name;
                    if (name.Length == 0) continue; // a face-down creature has no name
                    BeginSimultaneous();
                    foreach (var id in hand.Where(id => HasName(State.GetCard(id), name))) await MoveCardAsync(id, Zone.Exile);
                    EndSimultaneous();
                }
                break;
            case CreaturesOfPlayerAttackThisTurn attack:
                State.CreaturesAttackThisTurn.RemoveWhere(r => r.Turn != State.TurnNumber);
                foreach (var player in PlayersFor(attack.Who, ctx).ToList()) State.CreaturesAttackThisTurn.Add((player, State.TurnNumber));
                break;
            case DontUntapNextStep dont:
                foreach (var player in PlayersFor(dont.Who, ctx).ToList())
                    State.DontUntapNextStep.Add((player, dont.Filter with { Controller = ControllerFilter.Any }));
                break;
            default:
                throw new InvalidOperationException($"Unknown effect {effect.GetType().Name}");
        }
    }

    private async Task KeepGraveyardCardsAsync(KeepGraveyardCards keep, EffectContext ctx)
    {
        // Each player chooses in turn order, then every card is exiled at once (rule 101.4).
        var leaving = new List<CardId>();
        foreach (var who in PlayersFor(keep.Who, ctx).ToList())
        {
            var graveyard = State.GetPlayer(who).Graveyard.ToList();
            if (graveyard.Count <= keep.Count) continue;
            var kept = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest($"{ctx.Source.Name}: choose {keep.Count} cards to keep in your graveyard",
                ctx.Source.Id, graveyard.Select(id => ViewBuilder.Card(State, id, who)).ToList(), keep.Count, keep.Count, CardChoicePurpose.Keep));
            Require(kept.Count == keep.Count && kept.Distinct().Count() == kept.Count && kept.All(graveyard.Contains), $"Choose {keep.Count} cards of your graveyard.");
            leaving.AddRange(graveyard.Where(id => !kept.Contains(id)));
        }
        BeginSimultaneous();
        foreach (var id in leaving) await MoveCardAsync(id, Zone.Exile);
        EndSimultaneous();
    }

    private async Task SearchLibraryAndGraveyardForNamesAsync(SearchLibraryAndGraveyardForNames search, EffectContext ctx)
    {
        var who = ctx.Controller;
        var player = State.GetPlayer(who);
        bool canSearch = await BeginSearchAsync(who, player, ctx.Source.Id);
        var found = new List<CardId>();
        foreach (var name in search.Names)
        {
            var inGraveyard = player.Graveyard.Where(id => !found.Contains(id) && HasName(State.GetCard(id), name)).ToList();
            var options = inGraveyard.Concat((canSearch ? SearchedCards(player) : Array.Empty<CardId>()).Where(id => !found.Contains(id) && HasName(State.GetCard(id), name))).ToList();
            if (options.Count == 0) continue;
            // A card of the library needn't be found (rule 701.23b); one in the graveyard, a public zone, is.
            int least = inGraveyard.Count > 0 ? 1 : 0;
            var pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest($"{ctx.Source.Name}: choose a card named {name} to put into your hand", ctx.Source.Id,
                options.Select(id => ViewBuilder.Card(State, id, who, reveal: true)).ToList(), least, 1, CardChoicePurpose.ToHand));
            Require(pick.Count >= least && pick.Count <= 1 && pick.All(options.Contains), "Choose one of the cards with that name.");
            found.AddRange(pick);
        }
        if (found.Count > 0) Emit(new CardsRevealed(who, found.ToList()));
        BeginSimultaneous();
        foreach (var id in found) await MoveCardAsync(id, Zone.Hand);
        EndSimultaneous();
        ctx.Results.Found.AddRange(found);
        Shuffle(player);
    }

    /// <summary>
    /// A creature is exerted (rule 701.39a), as it attacks or to pay a cost: it won't untap during that player's next untap step, and
    /// "whenever you exert a creature" triggers. ("When you do" of an attacking creature's own exert is up to the attack declaration.)
    /// </summary>
    private void Exert(Card creature, PlayerId player)
    {
        creature.ExertedTurn = State.TurnNumber;
        State.SkipNextUntap.Add((creature.Id, creature.Version, player)); // that player's, whoever controls it by then
        Emit(new ChoiceMade(creature.Id, "exerted"));
        var about = new TriggerInfo(creature.Id, creature.Version, player);
        foreach (var (observer, abilities) in Observers())
            foreach (var ability in abilities.Where(a => a.Trigger == TriggerEvent.Exerted && a.Filter is not null))
                if (Matches(ability.Filter!, creature, player, observer, observer.Controller)) AddPending(observer.Id, ability, observer.Controller, about);
    }

    /// <summary>
    /// The start of a search: which cards of the library it sees. "If an opponent would search a library, that player searches the top four
    /// cards of that library instead": those four, set as the search begins; with several such limits, the smallest.
    /// </summary>
    private void LimitSearch(PlayerId searcher, Player owner)
    {
        var limits = State.Battlefield.Select(State.GetCard)
            .Where(c => c.HasTextAbilities && c.Definition.OpponentsSearchTopOnly > 0 && State.OpponentsOf(c.Controller).Contains(searcher))
            .Select(c => c.Definition.OpponentsSearchTopOnly).ToList();
        _searchLimit = limits.Count > 0 ? (owner.Id, owner.Library.Take(limits.Min()).ToList()) : null;
    }

    /// <summary>The cards of <paramref name="owner"/>'s library the search under way sees (after <see cref="LimitSearch"/>).</summary>
    private IReadOnlyList<CardId> SearchedCards(Player owner) =>
        _searchLimit is { } limit && limit.Owner == owner.Id ? limit.Cards.Where(id => State.GetCard(id).Zone == Zone.Library).ToList() : owner.Library;

    /// <summary>"As long as you have seven or more cards in hand, you may pay {0} rather than pay cycling costs": the ability with that choice of costs.</summary>
    private ActivatedAbility WithFreeCycling(ActivatedAbility ability, PlayerId player)
    {
        if (!ability.IsCycling || ability.CostOptions is not null || ability.Cost.Mana.Equals(ManaCost.Zero) && ability.Cost.Extra is null) return ability;
        int hand = State.GetPlayer(player).Hand.Count;
        if (!State.PermanentsControlledBy(player).Any(c => c.HasTextAbilities && c.Definition.FreeCyclingWithHandSize is > 0 and var needed && hand >= needed) && !FirstCyclingFree(State.GetPlayer(player))) return ability;
        return ability with
        {
            CostOptions = new[] { (new AbilityCost(ManaCost.Zero) { FromHand = true }, "{0}"), (ability.Cost, ability.Cost.Mana.Equals(ManaCost.Zero) ? "The cycling cost" : ability.Cost.Mana.ToString()) },
        };
    }

    /// <summary>"Enchanted player can't activate abilities that aren't mana abilities or loyalty abilities."</summary>
    private bool OnlyManaAndLoyaltyAbilities(PlayerId player) =>
        State.Battlefield.Select(State.GetCard).Any(c => c.HasTextAbilities && c.Definition.EnchantedPlayerOnlyManaAndLoyaltyAbilities && EnchantedPlayerOf(c) == player);

    /// <summary>"You may cast [filter] spells from your graveyard": a permanent the card's owner controls lets it be cast from there.</summary>
    private bool GraveyardFilterPermission(Card card) =>
        card.Zone == Zone.Graveyard && !card.Is(Cards.CardType.Land)
        && State.PermanentsControlledBy(card.Owner).Any(c => c.HasTextAbilities && c.Definition.CastFromGraveyardMatching is { } which
            && Matches(which with { Controller = ControllerFilter.Any }, card, card.Owner, c, c.Controller));

    /// <summary>A card with a cycling ability (typecycling too, rule 702.29e): its own, or given to it.</summary>
    private static bool HasCycling(Card card) =>
        (card.Zone != Zone.Battlefield || card.HasTextAbilities) && card.Definition.Abilities.Any(a => a is ActivatedAbility { IsCycling: true })
        || card.GrantedAbilities.Any(a => a is ActivatedAbility { IsCycling: true });

    /// <summary>An embalm or eternalize ability (rules 702.128a, 702.129a): it makes the token they make.</summary>
    private static bool IsEmbalmOrEternalize(ActivatedAbility ability) => ability.Effects is [CreateTokenCopy { Embalm: true } or CreateTokenCopy { Eternalize: true }];

    /// <summary>An emblem's "As long as you control a [filter], you can't lose the game and your opponents can't win the game."</summary>
    private bool EmblemKeepsFromLosing(PlayerId player) =>
        State.Emblems.Select(State.GetCard).Any(e => e.Owner == player && e.Definition.YouCantLoseWhileControlling is { } kept
            && State.PermanentsControlledBy(player).Any(c => Matches(kept with { Controller = ControllerFilter.Any }, c, player, e, player)));

    /// <summary>Whether a creature blocked, or was blocked by, a creature matching the filter this turn (that creature as it is, or last was on the battlefield).</summary>
    private bool BlockedOrBlockedByThisTurn(Card creature, ObjectFilter filter, Card? source, PlayerId sourceController)
    {
        bool Fits(CardId id, int version)
        {
            var other = State.GetCard(id);
            bool left = other.Version != version;
            if (left && other.LastKnownInfo is null) return false;
            return Matches(filter with { Controller = ControllerFilter.Any }, other, left ? other.LastKnownInfo!.Controller : other.Controller, source, sourceController, lastKnown: left);
        }
        return State.BlocksThisTurn.Any(b => b.Blocker == creature.Id && b.BlockerVersion == creature.Version && Fits(b.Attacker, b.AttackerVersion)
            || b.Attacker == creature.Id && b.AttackerVersion == creature.Version && Fits(b.Blocker, b.BlockerVersion));
    }
}
