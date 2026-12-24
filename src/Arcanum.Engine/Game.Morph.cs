// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.Rules;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;

namespace Arcanum.Engine;

/// <summary>
/// Morph (rule 702.37) and face-down spells and permanents (rule 708): cast face down as a 2/2 creature for {3}, turned face up
/// for its morph cost as a special action any time its controller has priority.
/// </summary>
public sealed partial class Game
{
    /// <summary>What casting a card face down costs (702.37c).</summary>
    private static readonly ManaCost FaceDownCastCost = ManaCost.Parse("{3}");

    /// <summary>Works something out as if the card were face down (its costs, the way a face-down spell is paid for).</summary>
    private T AsFaceDown<T>(Card card, Func<T> work)
    {
        bool before = card.TurnedFaceDown;
        card.TurnedFaceDown = true;
        try { return work(); }
        finally { card.TurnedFaceDown = before; }
    }

    /// <summary>Face-down permanents the player controls that they can turn face up now, paying their morph costs (702.37e, 116.2b).</summary>
    private IEnumerable<PlayerAction> TurnFaceUpActions(PlayerId playerId)
    {
        bool Affordable(ManaCost cost, bool morphCost) => AffordableForSpecialAction(playerId, cost, unlock: false, morphCost);
        foreach (var c in State.PermanentsControlledBy(playerId).Where(c => c.TurnedFaceDown && !CantBeTurnedFaceUp(c)).ToList())
        {
            if (TurnFaceUpCostOf(c) is { } morph && (c.PrintedDefinition.MorphRevealsColor is null || MorphReveals(c).Count > 0) && CanPayEffectCost(playerId, c.PrintedDefinition.MorphExtraCost, c.Id) && Affordable(morph, IsMorphCostPayment(c, forManaCost: false))) yield return new TurnFaceUp(c.Id);
            if (ManifestTurnUpCost(c) is { } cost && Affordable(cost, IsMorphCostPayment(c, forManaCost: true))) yield return new TurnFaceUp(c.Id, ForManaCost: true);
        }
    }

    /// <summary>"Morph—Reveal a [color] card in your hand": the cards its controller may reveal to pay it.</summary>
    private List<CardId> MorphReveals(Card card) => card.PrintedDefinition.MorphRevealsColor is not { } color ? new()
        : State.GetPlayer(card.Controller).Hand.Where(id => ColorsOf(State.GetCard(id)).Contains(color)).ToList();

    /// <summary>
    /// Turning it face up pays a morph cost (megamorph too, not disguise) or a manifested creature's mana cost (not a cloaked one's):
    /// what mana "only to pay a morph cost or turn a manifested creature face up" may pay for.
    /// </summary>
    private static bool IsMorphCostPayment(Card card, bool forManaCost) =>
        forManaCost ? card.Manifested : card.PrintedDefinition.Morph is not null;

    /// <summary>An Aura on it says "as long as enchanted creature is face down, it can't be turned face up".</summary>
    private bool CantBeTurnedFaceUp(Card card) =>
        State.Battlefield.Select(State.GetCard).Any(a => a.AttachedTo == card.Id && a.HasTextAbilities && (a.Definition.ExtraRules & Cards.ExtraRules.EnchantedCantBeTurnedFaceUp) != 0)
        // "Permanents your opponents control can't be turned face up during your turn."
        || (card.Controller != State.ActivePlayer && State.OpponentsOf(card.Controller).Contains(State.ActivePlayer)
            && State.PermanentsControlledBy(State.ActivePlayer).Any(w => w.HasTextAbilities && (w.Definition.ExtraRules & Cards.ExtraRules.OpponentsCantTurnFaceUpDuringYourTurn) != 0));

    /// <summary>An Aura on it says "enchanted creature can't become suspected".</summary>
    private bool CantBecomeSuspected(Card card) =>
        State.Battlefield.Select(State.GetCard).Any(a => a.AttachedTo == card.Id && a.HasTextAbilities && (a.Definition.ExtraRules & Cards.ExtraRules.EnchantedCantBecomeSuspected) != 0);

    /// <summary>What turning it face up for its morph or disguise cost costs: "this cost is reduced by {1} for each ...".</summary>
    private ManaCost? TurnFaceUpCostOf(Card card) =>
        card.PrintedDefinition.TurnFaceUpCost is not { } cost ? null
        : card.PrintedDefinition.TurnFaceUpReduction is { } less
            ? cost.MinusGeneric(Math.Max(0, Eval(less, new EffectContext(card.Controller, card, Array.Empty<ChosenTarget>(), Array.Empty<bool>()))))
            : cost;

    /// <summary>A manifested or cloaked creature card's mana cost, which turns it face up (701.40b, 701.58b; X is 0); null for any other card.</summary>
    private static ManaCost? ManifestTurnUpCost(Card card) =>
        (card.Manifested || card.Cloaked) && card.PrintedDefinition.IsCreature() ? card.PrintedDefinition.ManaCost.WithX(0) : null;

    /// <summary>
    /// Manifest (rule 701.40a): the player puts the top card of their library onto the battlefield face down as a 2/2 creature.
    /// </summary>
    private async Task<CardId?> ManifestTopAsync(PlayerId player)
    {
        var library = State.GetPlayer(player).Library;
        return library.Count == 0 ? null : await ManifestAsync(player, library[0]);
    }

    /// <summary>
    /// Manifest dread (rule 701.62a): the player looks at the top two cards of their library, manifests one of them, then puts the other
    /// into their graveyard. With one card left, that one is manifested.
    /// </summary>
    private async Task<CardId?> ManifestDreadAsync(PlayerId player, CardId source)
    {
        var looked = State.GetPlayer(player).Library.Take(2).ToList();
        foreach (var id in looked) State.GetCard(id).KnownTo.Add(player);
        CardId? made = null;
        var rest = new List<CardId>();
        if (looked.Count > 0)
        {
            var pick = looked.Count == 1 ? looked : await ControllerOf(player).ChooseCardsAsync(ViewFor(player), new CardChoiceRequest(
                "Manifest dread: choose the card to manifest (the other goes into your graveyard)", source,
                looked.Select(id => ViewBuilder.Card(State, id, player)).ToList(), 1, 1, CardChoicePurpose.Keep));
            Require(pick.Count == 1 && looked.Contains(pick[0]), "Choose one of the two cards.");
            made = await ManifestAsync(player, pick[0]);
            rest = looked.Where(id => id != pick[0] && State.GetCard(id).Zone == Zone.Library).ToList();
            BeginSimultaneous();
            foreach (var id in rest) await MoveCardAsync(id, Zone.Graveyard);
            EndSimultaneous();
        }
        Emit(new ManifestedDread(player, made, rest));
        return made;
    }

    /// <summary>
    /// "Look at the top N cards of your library. Manifest one of those cards, then put the other on the top or bottom of your library."
    /// </summary>
    private async Task<CardId?> ManifestOneOfTopAsync(PlayerId player, CardId source, int look)
    {
        var looked = State.GetPlayer(player).Library.Take(look).ToList();
        if (looked.Count == 0) return null;
        foreach (var id in looked) State.GetCard(id).KnownTo.Add(player);
        var pick = looked.Count == 1 ? looked : await ControllerOf(player).ChooseCardsAsync(ViewFor(player), new CardChoiceRequest(
            $"{State.GetCard(source).Name}: choose the card to manifest", source,
            looked.Select(id => ViewBuilder.Card(State, id, player)).ToList(), 1, 1, CardChoicePurpose.Keep));
        Require(pick.Count == 1 && looked.Contains(pick[0]), "Choose one of the cards.");
        var made = await ManifestAsync(player, pick[0]);
        foreach (var other in looked.Where(id => id != pick[0] && State.GetCard(id).Zone == Zone.Library).ToList())
        {
            var bottom = await ControllerOf(player).ChooseCardsAsync(ViewFor(player), new CardChoiceRequest(
                $"{State.GetCard(source).Name}: choose it to put it on the bottom of your library (otherwise it stays on top)", source,
                new[] { ViewBuilder.Card(State, other, player) }, 0, 1, CardChoicePurpose.ScryToBottom));
            Require(bottom.Count == 0 || bottom[0] == other, "Choose that card or none.");
            if (bottom.Count == 1)
            {
                await MoveCardAsync(other, Zone.Library, toBottom: true);
                Emit(new ChoiceMade(source, "put a card on the bottom of their library"));
            }
            else Emit(new ChoiceMade(source, "put a card on top of their library"));
        }
        return made;
    }

    /// <summary>Manifest (rule 701.40a): the card goes onto the battlefield face down as a 2/2 creature under the player's control.</summary>
    private async Task<CardId?> ManifestAsync(PlayerId player, CardId top)
    {
        _enteringFaceDown = top;
        try { await MoveCardAsync(top, Zone.Battlefield, controller: player); }
        finally { _enteringFaceDown = null; }
        var card = State.GetCard(top);
        if (card.Zone != Zone.Battlefield) return null;
        card.Manifested = true;
        Emit(new Manifested(player, top));
        return top;
    }

    /// <summary>
    /// Cloak (rule 701.58a): the card goes onto the battlefield face down as a 2/2 creature with ward {2} under the player's control.
    /// It can be turned face up for its mana cost if it's a creature card (701.58b), or for its disguise cost (701.58c).
    /// </summary>
    private async Task<CardId?> CloakAsync(PlayerId player, CardId cardId)
    {
        _enteringFaceDown = cardId;
        _enteringFaceDownAs = Card.FaceDownWardCreature;
        try { await MoveCardAsync(cardId, Zone.Battlefield, controller: player); }
        finally { _enteringFaceDown = null; _enteringFaceDownAs = null; }
        var card = State.GetCard(cardId);
        if (card.Zone != Zone.Battlefield) return null;
        card.Cloaked = true;
        Emit(new Cloaked(player, cardId));
        return cardId;
    }

    /// <summary>
    /// Turning a face-down permanent face up: pay its morph cost, then it has its own characteristics (702.37e). This doesn't use the
    /// stack; the permanent stays the same object, with its counters, damage and status.
    /// </summary>
    private async Task<bool> TurnFaceUpAsync(Player player, TurnFaceUp action)
    {
        var card = State.GetCard(action.Card);
        var cost = action.ForManaCost ? ManifestTurnUpCost(card) : TurnFaceUpCostOf(card);
        Require(card.Zone == Zone.Battlefield && card.TurnedFaceDown && card.Controller == player.Id && cost is not null && !CantBeTurnedFaceUp(card),
            action.ForManaCost ? "Only a manifested creature card you control can be turned face up for its mana cost."
                : "Only a face-down permanent you control with morph or disguise can be turned face up.");
        // "Morph—Reveal a white card in your hand": the player chooses the card, and it is shown to everyone.
        if (!action.ForManaCost && card.PrintedDefinition.MorphRevealsColor is not null)
        {
            var reveals = MorphReveals(card);
            Require(reveals.Count > 0, "You have no card to reveal.");
            var shown = reveals.Count == 1 ? reveals : await ControllerOf(player.Id).ChooseCardsAsync(ViewFor(player.Id), new CardChoiceRequest(
                $"Turn {card.PrintedDefinition.Name} face up: choose the card to reveal", card.Id,
                reveals.Select(id => ViewBuilder.Card(State, id, player.Id)).ToList(), 1, 1, CardChoicePurpose.Keep));
            Require(shown.Count == 1 && reveals.Contains(shown[0]), "Choose one of the cards.");
            Emit(new CardsRevealed(player.Id, shown.ToList()));
        }
        // A cost with {X} (disguise {X}{3}{W}): X is chosen now, as large as the player can pay.
        card.TurnedFaceUpX = 0;
        if (!action.ForManaCost && cost!.XCount > 0)
        {
            int most = 0;
            while (most < 40 && AffordableForSpecialAction(player.Id, cost.WithX(most + 1), unlock: false, IsMorphCostPayment(card, action.ForManaCost))) most++;
            int x = await ControllerOf(player.Id).ChooseNumberAsync(ViewFor(player.Id), new NumberRequest($"Turn {card.PrintedDefinition.Name} face up: choose X", card.Id, 0, most));
            Require(x >= 0 && x <= most, "Choose an X you can pay.");
            cost = cost.WithX(x);
            card.TurnedFaceUpX = x;
        }
        if (!await PayForSpecialActionAsync(player, card.Id, cost!, unlock: false, IsMorphCostPayment(card, action.ForManaCost))) return false;
        if (!action.ForManaCost && card.PrintedDefinition.MorphExtraCost is { } morphExtra)
        {
            Require(CanPayEffectCost(player.Id, morphExtra, card.Id), "You can't pay its morph cost.");
            await PayEffectCostAsync(player.Id, morphExtra, card.Id);
            if (card.Zone != Zone.Battlefield) return true; // it left as its own cost was paid
        }
        await CopyAsTurnedFaceUpAsync(card);
        // Megamorph: as it's turned face up, if its megamorph cost was paid, it gets a +1/+1 counter (702.37b).
        TurnFaceUpNow(card, player.Id, megamorph: !action.ForManaCost && card.PrintedDefinition.Megamorph);
        return true;
    }

    /// <summary>
    /// A face-down permanent becomes face up: it gets its own characteristics, with what happens "as it's turned face up" (the megamorph
    /// counter, "put N +1/+1 counters on it") done before it's announced, so its turned-face-up triggers see them.
    /// </summary>
    private void TurnFaceUpNow(Card card, PlayerId by, bool megamorph = false)
    {
        card.TurnedFaceDown = false;
        RecomputeContinuousEffects();
        if (megamorph) PutCounters(card, Abilities.CounterKind.PlusOnePlusOne, 1, card.Controller);
        if (card.Definition.AsTurnedFaceUpCounters is { } asUp
            && Math.Max(0, Eval(asUp, new EffectContext(card.Controller, card, Array.Empty<ChosenTarget>(), Array.Empty<bool>()))) is var n and > 0)
            PutCounters(card, Abilities.CounterKind.PlusOnePlusOne, n, card.Controller);
        card.TurnedFaceUpOnTurn = State.TurnNumber;
        RecomputeContinuousEffects();
        Emit(new TurnedFaceUp(card.Id, by));
        State.GetPlayer(by).TurnedFaceUpTurn = State.TurnNumber;
    }

    /// <summary>"Reveal target face-down permanent. If it's a creature card, you may turn it face up" (without paying a cost).</summary>
    private async Task RevealFaceDownAsync(RevealFaceDown effect, EffectContext ctx)
    {
        foreach (var card in CardsFor(effect.What, ctx).Where(c => c.Zone == Zone.Battlefield && c.TurnedFaceDown).ToList())
        {
            foreach (var p in State.Players) card.KnownTo.Add(p.Id);
            Emit(new CardsRevealed(card.Controller, new[] { card.Id }));
            if (!card.PrintedDefinition.IsCreature() || CantBeTurnedFaceUp(card)) continue;
            if (!await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"Turn {card.PrintedDefinition.Name} face up?", card.Id))) continue;
            await CopyAsTurnedFaceUpAsync(card);
            TurnFaceUpNow(card, ctx.Controller);
        }
    }

    /// <summary>"As this is turned face up, you may choose another creature": it is face up as that copy from the start.</summary>
    private async Task CopyAsTurnedFaceUpAsync(Card card)
    {
        if (!card.TurnedFaceDown || card.CopiedDefinition is not null || !card.PrintedDefinition.CopyAsTurnedFaceUp) return;
        card.TurnedFaceDown = false;
        Cards.CardDefinition? copied;
        try { copied = await ChooseCopyAsync(card, card.Controller); }
        finally { card.TurnedFaceDown = true; }
        if (copied is null) return;
        card.CopiedDefinition = copied;
        card.CopyEndsAtCleanup = false;
        card.CopyEndsWhenTurnedFaceDown = true;
    }
}
