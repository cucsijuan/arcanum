// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;

namespace Arcanum.Engine;

/// <summary>Rules and effects of the "Precincts" vocabulary (docs/card-scripts.md).</summary>
public sealed partial class Game
{
    /// <summary>The permanents a player controls whose text has a rule of this vocabulary.</summary>
    private IEnumerable<Card> WithPrecinctRule(PlayerId player, Func<PrecinctRules, bool> rule) =>
        State.PermanentsControlledBy(player).Where(c => c.HasTextAbilities && c.Definition.Precincts is { } rules && rule(rules));

    private bool HasPrecinctRule(PlayerId player, Func<PrecinctRules, bool> rule) => WithPrecinctRule(player, rule).Any();

    private async Task ApplyPrecinctsAsync(PrecinctsEffect effect, EffectContext ctx)
    {
        switch (effect)
        {
            case FlipCoinForEach flips:
            {
                var player = State.GetPlayer(ctx.Controller);
                var (heads, tails) = (new List<CardId>(), new List<CardId>());
                var each = State.Battlefield.Select(State.GetCard).Where(c => Matches(flips.Filter, c, c.Controller, ctx.Source, ctx.Controller)).ToList();
                // "The first time you flip one or more coins each turn, those coins come up heads": these are flipped at once.
                bool allHeads = player.CoinFlipTurn != State.TurnNumber && Has(ctx.Controller, Replacements.FirstCoinFlipEachTurnWins);
                if (each.Count > 0) player.CoinFlipTurn = State.TurnNumber;
                foreach (var card in each)
                {
                    bool cameUpHeads = allHeads || await FlipOneCoinAsync(ctx.Controller, ctx.Source, "heads", "tails");
                    (cameUpHeads ? heads : tails).Add(card.Id);
                    Emit(new ChoiceMade(card.Id, cameUpHeads ? "heads" : "tails"));
                }
                foreach (var (found, then) in new[] { (heads, flips.Heads), (tails, flips.Tails) })
                {
                    if (found.Count == 0 || then.Count == 0) continue;
                    var about = ctx with { Results = new EffectResults() };
                    about.Results.Found.AddRange(found);
                    await ApplyAllAsync(then, about);
                }
                break;
            }
            case FlipUntilYouLose:
                for (int lost = ctx.Results.CoinFlipsLost; ctx.Results.CoinFlipsLost == lost;)
                    await ApplyAsync(new FlipCoin(Array.Empty<Effect>(), Array.Empty<Effect>()), ctx);
                break;
            case OpponentLeavesInGraveyard leaves:
            {
                var cards = CardsFor(leaves.Of, ctx).Where(c => c.Zone == Zone.Graveyard).Distinct().ToList();
                if (cards.Count == 0) break;
                IReadOnlyList<CardId> staying = cards.Select(c => c.Id).ToList();
                if (cards.Count > leaves.Count)
                {
                    if (await ChooseOpponentAsync(ctx.Controller, ctx.Source, $"{ctx.Source.Name}: choose the opponent who chooses the cards that stay") is not { } chooser) break;
                    staying = await ControllerOf(chooser).ChooseCardsAsync(ViewFor(chooser), new CardChoiceRequest(
                        $"{ctx.Source.Name}: choose {leaves.Count} cards to leave in the graveyard (the rest go to their owner's hand)", ctx.Source.Id,
                        cards.Select(c => ViewBuilder.Card(State, c.Id, chooser, reveal: true)).ToList(), leaves.Count, leaves.Count, CardChoicePurpose.Discard));
                    Require(staying.Count == leaves.Count && staying.Distinct().Count() == staying.Count && staying.All(id => cards.Any(c => c.Id == id)), $"Choose {leaves.Count} of the listed cards.");
                    Emit(new ChoiceMade(ctx.Source.Id, $"{State.GetPlayer(chooser).Name} leaves {string.Join(", ", staying.Select(id => State.GetCard(id).Name))} in the graveyard") { Sentence = true });
                }
                BeginSimultaneous();
                foreach (var card in cards.Where(c => !staying.Contains(c.Id)))
                {
                    await MoveCardAsync(card.Id, Zone.Hand);
                    if (card.Zone == Zone.Hand) ctx.Results.Returned.Add(card.Id);
                }
                EndSimultaneous();
                break;
            }
            case ExileOnResolutionThenToHand:
                if (ctx.Trigger is { Subject: { } spellId } about1 && State.GetCard(spellId) is { Zone: Zone.Stack } spell && spell.Version == about1.SubjectVersion)
                    State.ExileThenToHandOnResolution.TryAdd((spellId, spell.Version), ctx.Source.Id);
                break;
            case ReturnOneOfEachToBattlefield returns:
            {
                var chosen = new List<CardId>();
                foreach (var filter in returns.Filters)
                {
                    var options = State.GetPlayer(ctx.Controller).Graveyard.Select(State.GetCard)
                        .Where(c => !chosen.Contains(c.Id) && Matches(filter with { Controller = ControllerFilter.Any }, c, ctx.Controller, ctx.Source, ctx.Controller)).ToList();
                    if (options.Count == 0) continue;
                    var pick = options.Count == 1 ? new[] { options[0].Id } : await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                        $"{ctx.Source.Name}: choose a card to return to the battlefield", ctx.Source.Id,
                        options.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), 1, 1, CardChoicePurpose.ToBattlefield));
                    Require(pick.Count == 1 && options.Any(c => c.Id == pick[0]), "Choose one of the listed cards.");
                    chosen.Add(pick[0]);
                }
                BeginEnteringTogether();
                foreach (var id in chosen)
                {
                    await MoveCardAsync(id, Zone.Battlefield, controller: ctx.Controller);
                    if (State.GetCard(id).Zone == Zone.Battlefield) ctx.Results.Entered.Add(id);
                }
                EndEnteringTogether();
                break;
            }
            case YouChooseAttackersThisTurn:
                State.AttackersChosenThisTurn.RemoveAll(c => c.Turn != State.TurnNumber);
                State.AttackersChosenThisTurn.Add((ctx.Controller, State.TurnNumber, ctx.Source.Id));
                Emit(new ChoiceMade(ctx.Source.Id, $"{State.GetPlayer(ctx.Controller).Name} chooses which creatures attack this turn") { Sentence = true });
                break;
            case RevealTopOpponentChoosesToHand reveal:
            {
                var top = State.GetPlayer(ctx.Controller).Library.Take(reveal.Count).ToList();
                if (top.Count == 0) break;
                Emit(new CardsRevealed(ctx.Controller, top));
                var picked = top[0];
                if (top.Count > 1)
                {
                    if (await ChooseOpponentAsync(ctx.Controller, ctx.Source, $"{ctx.Source.Name}: choose the opponent who chooses a card") is not { } chooser) break;
                    var pick = await ControllerOf(chooser).ChooseCardsAsync(ViewFor(chooser), new CardChoiceRequest(
                        $"{ctx.Source.Name}: choose the card that goes to {State.GetPlayer(ctx.Controller).Name}'s hand (the rest are exiled)", ctx.Source.Id,
                        top.Select(id => ViewBuilder.Card(State, id, chooser, reveal: true)).ToList(), 1, 1, CardChoicePurpose.Discard));
                    Require(pick.Count == 1 && top.Contains(pick[0]), "Choose one of the listed cards.");
                    picked = pick[0];
                    Emit(new ChoiceMade(ctx.Source.Id, $"{State.GetPlayer(chooser).Name} chooses {State.GetCard(picked).Name}") { Sentence = true });
                }
                BeginSimultaneous();
                await MoveCardAsync(picked, Zone.Hand);
                foreach (var id in top.Where(id => id != picked))
                {
                    await MoveCardAsync(id, Zone.Exile);
                    if (State.GetCard(id) is { Zone: Zone.Exile } exiled) PutCounters(exiled, reveal.RestCounter, 1, ctx.Controller);
                }
                EndSimultaneous();
                break;
            }
            case PutExiledIntoHand fromExile:
            {
                var options = State.GetPlayer(ctx.Controller).Exile.Select(State.GetCard)
                    .Where(c => Matches(fromExile.Filter with { Controller = ControllerFilter.Any }, c, c.Owner, ctx.Source, ctx.Controller)).ToList();
                if (options.Count == 0) break;
                var pick = options.Count == 1 ? new[] { options[0].Id } : await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                    $"{ctx.Source.Name}: choose a card to put into your hand", ctx.Source.Id,
                    options.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), 1, 1, CardChoicePurpose.ToHand));
                Require(pick.Count == 1 && options.Any(c => c.Id == pick[0]), "Choose one of the listed cards.");
                await MoveCardAsync(pick[0], Zone.Hand);
                break;
            }
            case RevealHandForChosenName named:
                foreach (var player in PlayersFor(named.Who, ctx).Select(State.GetPlayer).ToList())
                {
                    var hand = player.Hand.ToList();
                    if (hand.Count > 0) Emit(new CardsRevealed(player.Id, hand));
                    if (ctx.Source.ChosenName is { Length: > 0 } name && hand.Any(id => HasName(State.GetCard(id), name))) await ApplyAllAsync(named.Effects, ctx);
                }
                break;
        }
    }

    /// <summary>
    /// "Exile that card instead of putting it into your graveyard as it resolves. If you do, return it to your hand at the beginning of the next
    /// end step." When another replacement (flashback, rebound, buyback) would also apply, its controller chooses (rule 616.1). True if it was exiled.
    /// </summary>
    private async Task<bool> ExileThenToHandAsync(SpellOnStack spell, Card card, bool toGraveyard)
    {
        if (card.Types.IsPermanent() || !State.ExileThenToHandOnResolution.TryGetValue((card.Id, card.Version), out var source)) return false;
        if (!toGraveyard && !spell.Flashback) return false; // it exiles itself: it isn't being put into the graveyard
        if (spell.Flashback || spell.BuybackPaid || (card.CastFromHand && HasRebound(card)))
            if (!await ControllerOf(spell.Controller).ChooseYesNoAsync(ViewFor(spell.Controller), new YesNoRequest(
                    $"Exile {card.Name} with {State.GetCard(source).Name}? It returns to your hand at the beginning of the next end step.", card.Id))) return false;
        State.ExileThenToHandOnResolution.Remove((card.Id, card.Version));
        await MoveCardAsync(card.Id, Zone.Exile);
        if (card.Zone == Zone.Exile)
            State.AtNextEndStepEffects.Add((source, spell.Controller, card.Id, card.Version, new Effect[] { new ReturnToHand(Subject.Triggered) }, null, null));
        Emit(new SpellResolved(card.Id));
        return true;
    }

    /// <summary>"You may reveal the first card you draw each turn as you draw it", and the abilities about revealing it.</summary>
    private async Task MayRevealFirstDrawAsync(Player player, CardId drawn)
    {
        if (player.CardsDrawnThisTurn != 1 || State.GetCard(drawn).Zone != Zone.Hand) return;
        foreach (var revealer in WithPrecinctRule(player.Id, r => r.MayRevealFirstDrawEachTurn).ToList())
        {
            var card = State.GetCard(drawn);
            if (!await ControllerOf(player.Id).ChooseYesNoAsync(ViewFor(player.Id), new YesNoRequest($"{revealer.Name}: reveal {card.Name} as you draw it?", drawn))) continue;
            Emit(new CardsRevealed(player.Id, new[] { drawn }));
            foreach (var ability in revealer.Abilities.OfType<TriggeredAbility>().Where(a => a.Trigger == TriggerEvent.YouRevealFirstDraw))
                if (Matches((ability.Filter ?? ObjectFilter.Anything) with { Controller = ControllerFilter.Any }, card, player.Id, revealer, revealer.Controller))
                    AddPending(revealer.Id, ability, revealer.Controller, new TriggerInfo(drawn, card.Version, player.Id));
        }
    }

    /// <summary>"As this enters, you may return a [filter] you control to its owner's hand. If you do, this enters with N +1/+1 counters on it."</summary>
    private async Task EnterMayReturnAsync(Card card, PlayerId who, ObjectFilter filter, int counters)
    {
        var options = State.PermanentsControlledBy(who).Where(c => c.Id != card.Id && Matches(filter with { Controller = ControllerFilter.Any }, c, who, card, who)).ToList();
        if (options.Count == 0) return;
        var pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(
            $"{card.Name}: you may return a permanent to its owner's hand (it enters with {counters} +1/+1 counter{(counters == 1 ? "" : "s")})", card.Id,
            options.Select(c => ViewBuilder.Card(State, c.Id, who)).ToList(), 0, 1, CardChoicePurpose.Sacrifice));
        Require(pick.Count <= 1 && pick.All(id => options.Any(c => c.Id == id)), "Choose one of the listed permanents, or none.");
        if (pick.Count == 0) return;
        await MoveCardAsync(pick[0], Zone.Hand);
        PutCounters(card, CounterKind.PlusOnePlusOne, counters, who);
    }

    /// <summary>"Remove up to N counters from target … opponent": the effect's controller chooses how many of each kind (rule 122.1).</summary>
    private async Task RemoveCountersFromPlayerAsync(Player player, int most, EffectContext ctx)
    {
        async Task<int> AskAsync(string kind, int have)
        {
            int limit = Math.Min(most, have);
            if (limit <= 0) return 0;
            int n = await ControllerOf(ctx.Controller).ChooseNumberAsync(ViewFor(ctx.Controller),
                new NumberRequest($"{ctx.Source.Name}: remove how many {kind} counters from {player.Name}?", ctx.Source.Id, 0, limit));
            Require(n >= 0 && n <= limit, $"Choose a number from 0 to {limit}.");
            most -= n;
            ctx.Results.CountersRemoved += n;
            if (n > 0) Emit(new ChoiceMade(ctx.Source.Id, $"{player.Name} loses {n} {kind} counter{(n == 1 ? "" : "s")}") { Sentence = true });
            return n;
        }
        player.Poison -= await AskAsync("poison", player.Poison);
        if (await AskAsync("energy", player.Energy) is > 0 and var energy)
        {
            player.Energy -= energy;
            player.EnergyPaidOrLostThisTurn += energy;
            Emit(new EnergyChanged(player.Id, -energy, player.Energy, ctx.Source.Id));
        }
        player.Experience -= await AskAsync("experience", player.Experience);
    }

    /// <summary>The target at the index, or a permanent that shares a color with it (as it last existed, if it's gone, it isn't a target any more).</summary>
    private bool SharesColorWithTarget(Card card, int index, EffectContext ctx) =>
        ctx.TargetAt(index)?.Card is { } target && (card.Id == target || card.Colors.Any(State.GetCard(target).Colors.Contains));

    /// <summary>Who chooses which of the active player's creatures attack, when an effect of this turn has another player do it (the latest one).</summary>
    private (PlayerId Chooser, CardId Source)? AttackersChosenFor(PlayerId active) =>
        State.AttackersChosenThisTurn.LastOrDefault(c => c.Turn == State.TurnNumber) is { Turn: > 0 } now && now.Chooser != active && !State.GetPlayer(now.Chooser).HasLost ? (now.Chooser, now.Source) : null;

    /// <summary>
    /// "You choose which creatures attack this turn": the chooser picks the creatures, within the restrictions and requirements of the attack, and
    /// the active player still decides which player, planeswalker or battle each one attacks.
    /// </summary>
    private async Task<IReadOnlyList<AttackDeclaration>> AttackersChosenByAsync(PlayerId chooser, CardId source, PlayerId active, AttackRequest request)
    {
        var picked = await ControllerOf(chooser).ChooseCardsAsync(ViewFor(chooser), new CardChoiceRequest(
            $"{State.GetCard(source).Name}: choose which creatures attack", source,
            request.Attackers.Select(id => ViewBuilder.Card(State, id, chooser)).ToList(), 0, request.Attackers.Count, CardChoicePurpose.Keep));
        Require(picked.Distinct().Count() == picked.Count && picked.All(request.Attackers.Contains), "Choose among the creatures that can attack.");
        AttackDeclaration? First(CardId id) => request.Defenders.Select(d => new AttackDeclaration(id, d))
            .Concat(request.Planeswalkers.Select(p => new AttackDeclaration(id, p.Controller, p.Planeswalker)))
            .Cast<AttackDeclaration?>().FirstOrDefault(d => request.IsLegal(new[] { d! }, out _) || !Forbids(d!));
        bool Forbids(AttackDeclaration d) => request.Forbidden.Any(f => f.Attacker == d.Attacker && f.Defender == d.Defender && (d.Planeswalker is null ? !f.OnlyPlaneswalkers : f.Planeswalkers));
        IReadOnlyList<AttackDeclaration> declared = picked.Select(First).OfType<AttackDeclaration>().ToList();
        if (!request.IsLegal(declared, out _)) declared = request.Complete(declared).ToList();
        var attackers = declared.Select(d => d.Attacker).ToList();
        Emit(new ChoiceMade(source, attackers.Count == 0 ? $"{State.GetPlayer(chooser).Name} chooses that no creature attacks"
            : $"{State.GetPlayer(chooser).Name} chooses the attackers: {string.Join(", ", attackers.Select(id => State.GetCard(id).Name))}") { Sentence = true });
        if (attackers.Count == 0 || request.Defenders.Count + request.Planeswalkers.Count < 2) return declared;
        // The active player chooses what each of them attacks: all of them attack.
        var assigning = request with { Attackers = attackers, Requirements = request.Requirements.Where(r => attackers.Contains(r.Attacker))
            .Concat(attackers.Select(id => new AttackRequirement(id, AttackRequirementKind.Attacks))).ToList() };
        _attackRequest = assigning;
        var assigned = await ControllerOf(active).DeclareAttackersAsync(ViewFor(active), attackers, request.Defenders);
        bool all = assigned.Count == attackers.Count && assigned.Select(d => d.Attacker).Distinct().Count() == attackers.Count && assigned.All(d => attackers.Contains(d.Attacker));
        return all && request.IsLegal(assigned, out _) ? assigned : declared;
    }

    /// <summary>A spell's own mana cost (the half or face being cast), or null when it has none.</summary>
    private static Mana.ManaCost? SpellManaCost(Card card) => card.Definition.NoManaCost ? null : card.Definition.ManaCost;

    /// <summary>Whether a rule of this vocabulary stops <paramref name="caster"/> casting this card (its timing and costs aside).</summary>
    private bool CastForbiddenByPrecincts(Card card, PlayerId caster) =>
        !card.Is(CardType.Creature) && HasPrecinctRule(caster, r => r.YouCantCastNoncreatureSpells)
        || card.Zone == Zone.Hand && HasPrecinctRule(caster, r => r.YouCantPlayFromHand)
        || (card.CastHalf is null && !card.AsAdventure && card.PrintedDefinition.SplitHalves is { } halves
            ? halves.All(h => AboveOwnLands(caster, h.ManaCost.ManaValue, h.Types))
            : AboveOwnLands(caster, card.Definition.ManaCost.ManaValue, card.Definition.Types));

    /// <summary>"Can't cast noncreature spells with mana value greater than the number of lands that player controls" (checked again once X is announced).</summary>
    private bool AboveOwnLands(PlayerId caster, int manaValue, CardType types) =>
        (types & CardType.Creature) == 0 && State.OpponentsOf(caster).Any(o => HasPrecinctRule(o, r => r.OpponentsNoncreatureSpellsUpToTheirLands))
        && manaValue > State.PermanentsControlledBy(caster).Count(c => c.Is(CardType.Land));

    /// <summary>Whether a rule of this vocabulary stops a player playing this land from where it is.</summary>
    private bool LandPlayForbiddenByPrecincts(Card land, PlayerId player) =>
        land.Zone == Zone.Hand && HasPrecinctRule(player, r => r.YouCantPlayFromHand)
        || land.Zone == Zone.Graveyard && State.OpponentsOf(player).Any(o => HasPrecinctRule(o, r => r.OpponentsCantPlayLandsFromGraveyards));

    /// <summary>"Land cards in graveyards can't be the targets of spells or abilities your opponents control."</summary>
    private bool GraveyardCardUntargetableBy(Card card, PlayerId controller) =>
        State.OpponentsOf(controller).SelectMany(o => WithPrecinctRule(o, r => r.GraveyardCardsUntargetableByOpponents is not null))
            .Any(p => Matches(p.Definition.Precincts!.GraveyardCardsUntargetableByOpponents! with { Controller = ControllerFilter.Any }, card, card.Owner, p, p.Controller));
}
