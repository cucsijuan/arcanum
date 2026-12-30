// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;
using Arcanum.Engine.Mana;

namespace Arcanum.Engine;

public sealed partial class Game
{
    /// <summary>Effects handled by the group-3 part of the effect switch; false when the effect belongs to another group (the switch order is kept).</summary>
    private async Task<bool> ApplyGroup3Async(Effect effect, EffectContext ctx)
    {
        switch (effect)
        {
            case LoseGame lg:
                // All of them at the same time (rule 104.4a).
                await LoseAllOrInsteadAsync((lg.Who is { } losing ? PlayersFor(losing, ctx) : new[] { ctx.Controller }).Distinct()
                    .Where(loser => !State.GetPlayer(loser).HasLost && !CantLose(loser) && (lg.UnlessControls is not { } spared
                            || !State.PermanentsControlledBy(loser).Any(c => Matches(spared, c, loser, ctx.Source, ctx.Controller))))
                    .Select(loser => (loser, ctx.Source.Name)).ToList());
                break;
            case NameNonlandRevealTop nrt:
            {
                if (await ChooseCardNameAsync(ctx.Controller, ctx.Source.Id, $"{ctx.Source.Name}: choose a nonland card name", nonland: true) is not { } named) break;
                Emit(new ChoiceMade(ctx.Source.Id, named));
                var revealed = State.GetPlayer(ctx.Controller).Library.Take(nrt.Count).ToList();
                if (revealed.Count == 0) break;
                RevealToAll(revealed);
                Emit(new CardsRevealed(ctx.Controller, revealed));
                var withName = revealed.Where(c => string.Equals(State.GetCard(c).PrintedDefinition.Name, named, StringComparison.OrdinalIgnoreCase)).ToList();
                BeginSimultaneous();
                foreach (var id in withName) await MoveCardAsync(id, Zone.Hand);
                foreach (var id in revealed.Except(withName)) await MoveCardAsync(id, Zone.Graveyard);
                EndSimultaneous();
                break;
            }
            case ExileHandCardOrPermanent ehp:
            {
                // Each player chooses in turn order (rule 101.4), then the chosen cards are exiled at once.
                var picked = new List<CardId>();
                foreach (var who in PlayersFor(ehp.Who, ctx).ToList())
                {
                    var player = State.GetPlayer(who);
                    var options = player.Hand.Select(id => ViewBuilder.Card(State, id, who))
                        .Concat(State.PermanentsControlledBy(who).Select(c => ViewBuilder.Card(State, c.Id, who))).ToList();
                    if (options.Count == 0) continue;
                    var chosen = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(
                        $"{ctx.Source.Name}: exile a card from your hand or a permanent you control", ctx.Source.Id, options, 1, 1, CardChoicePurpose.Sacrifice));
                    Require(chosen.Count == 1 && options.Any(o => o.Id == chosen[0]), "Choose a card from your hand or a permanent you control.");
                    picked.Add(chosen[0]);
                }
                BeginSimultaneous();
                foreach (var id in picked)
                    if (State.GetCard(id).Zone is Zone.Hand or Zone.Battlefield) await MoveCardAsync(id, Zone.Exile);
                EndSimultaneous();
                break;
            }
            case RemoveFromCombat rc:
                foreach (var card in (rc.What.Kind == SubjectKind.Self ? (IsSourceObject(ctx) ? new[] { ctx.Source } : Array.Empty<Card>()) : CardsFor(rc.What, ctx)).ToList())
                    State.Combat?.Remove(card.Id);
                break;
            case LoseAllAbilitiesUntilEndOfTurn la:
                foreach (var card in (la.What.Kind == SubjectKind.Triggered && ctx.Trigger is { Subject: { } lid } li && State.GetCard(lid) is { Zone: Zone.Battlefield } lc && lc.Version == li.SubjectVersion
                             ? new[] { lc } : CardsFor(la.What, ctx)).ToList())
                    State.UntilEndOfTurn.Add(new UntilEndOfTurnEffect(card.Id, card.Version, 0, 0, Array.Empty<Keyword>()) { LosesAbilities = true, Timestamp = NewTimestamp() });
                break;
            case ReturnToHand r:
                if (r.What.Kind == SubjectKind.Self && SourceIn(ctx, Zone.Graveyard)) // "return this card"
                    foreach (var found in (ctx.SourceLeftVersion is null ? new[] { ctx.Source } : FoundWith(ctx.Source, ctx.Source.Version)).ToList()) await MoveCardAsync(found.Id, Zone.Hand);
                var returning = CardsFor(r.What, ctx).ToList();
                // "Return target nonland permanent and all other permanents with the same name as that permanent to their owners' hands."
                if (r.AlsoSameName)
                    returning.AddRange(State.Battlefield.Select(State.GetCard)
                        .Where(p => returning.All(e => e.Id != p.Id) && returning.Any(e => e.Zone == Zone.Battlefield && HasName(p, e.Name))).ToList());
                if (r.AlsoSameName) BeginSimultaneous();
                // "You may put one of those cards with mana value 4 or less onto the battlefield instead of putting it into your hand."
                if (r.OneToBattlefieldFilter is { } oneFilter && (r.OneToBattlefieldIf is not { } oneIf || HoldsIn(oneIf, ctx)))
                {
                    var fits = returning.Where(c => Matches(oneFilter with { Controller = ControllerFilter.Any }, c, c.Owner, ctx.Source, ctx.Controller)).ToList();
                    if (fits.Count > 0)
                    {
                        var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                            "Choose a card to put onto the battlefield instead of into your hand, or none", ctx.Source.Id,
                            fits.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), 0, 1, CardChoicePurpose.ToBattlefield));
                        Require(pick.Count <= 1 && pick.All(id => fits.Any(c => c.Id == id)), "Choose one of those cards.");
                        if (pick.Count == 1)
                        {
                            returning.RemoveAll(c => c.Id == pick[0]);
                            await MoveCardAsync(pick[0], Zone.Battlefield, controller: ctx.Controller);
                        }
                    }
                }
                foreach (var card in returning)
                {
                    var controlledBy = card.Zone == Zone.Battlefield ? card.Controller : (PlayerId?)null;
                    await MoveCardAsync(card.Id, Zone.Hand);
                    if (controlledBy is { } returnedFrom && State.GetCard(card.Id).Zone != Zone.Battlefield) ctx.Results.ReturnedFromControllers.Add(returnedFrom);
                    if (State.GetCard(card.Id).Zone == Zone.Hand) ctx.Results.Returned.Add(card.Id);
                }
                if (r.AlsoSameName) EndSimultaneous();
                break;
            case MayPay mp:
            {
                if (mp.OncePerTurn && ctx.Source.DoneThisTurn.Contains(mp)) break; // "Do this only once each turn"
                // "Then that creature's controller may pay {U}{U}": another player may be the one who pays and decides.
                var payerId = mp.Who is { } payWho ? PlayersFor(payWho, ctx).Cast<PlayerId?>().FirstOrDefault() : ctx.Controller;
                if (payerId is null) { if (mp.Else is { } noPayer) await ApplyAllAsync(noPayer, ctx); break; }
                var payer = State.GetPlayer(payerId.Value);
                // The ways to pay: one cost, or a choice among several ("sacrifice a Food or pay {2}{W}").
                var lifeFrom = mp.LifeFrom is { } lf ? Eval(lf, ctx) : 0;
                if (mp.LifeFrom is not null && lifeFrom <= 0 && !mp.PayZero) { if (mp.Else is { } none) await ApplyAllAsync(none, ctx); break; }
                var energyFrom = mp.EnergyFrom is { } ef ? Math.Max(0, Eval(ef, ctx)) : 0;
                var mayMana = mp.ManaTimes is { } manaTimes && mp.Mana is { } perTime
                    ? Enumerable.Repeat(perTime, Math.Max(0, Eval(manaTimes, ctx))).Aggregate(Mana.ManaCost.Zero, (sum, one) => sum.Plus(one)) : mp.Mana;
                var ways = (mp.Options ?? new[] { new CostOption(mayMana, mp.LifeFrom is not null ? (mp.Extra ?? new ExtraCost()) with { PayLife = lifeFrom }
                        : mp.EnergyFrom is not null ? (mp.Extra ?? new ExtraCost()) with { Energy = energyFrom } : mp.Extra) })
                    .Select(o => o.Extra is { Sacrifice: { NotGranter: true } notGranter } granted
                        ? o with { Extra = granted with { Sacrifice = notGranter with { NotCard = ctx.GrantedBy } } }
                        : o.Extra is { Sacrifice: { IsGranter: true } isGranter } own
                            ? o with { Extra = own with { Sacrifice = isGranter with { OnlyCard = ctx.GrantedBy } } } : o)
                    .Where(o => (o.Extra is { Waterbend: > 0 } wbOption
                                    ? WaterbendPayable(payer.Id, (o.Mana ?? Mana.ManaCost.Zero).PlusGeneric(wbOption.Waterbend), wbOption.Waterbend, null)
                                    : o.Mana is null || Payable(payer.Id, o.Mana, null))
                                && CanPayEffectCost(payer.Id, o.Extra, ctx.Source.Id)).ToList();
                CostOption? way = null;
                if (ways.Count > 0)
                {
                    if (mp.Options is null)
                        way = mp.Must || await ControllerOf(payer.Id).ChooseYesNoAsync(ViewFor(payer.Id), new YesNoRequest(mp.Prompt, ctx.Source.Id)) ? ways[0] : null;
                    else
                    {
                        var labels = ways.Select(o => string.Join(" and ", new[] { o.Mana?.ToString(), o.Extra is { } x ? DescribeCost(x) : null }.Where(t => !string.IsNullOrEmpty(t)))).Append("Don't pay").ToList();
                        int pick = await ControllerOf(payer.Id).ChooseOptionAsync(ViewFor(payer.Id), new OptionRequest(mp.Prompt, ctx.Source.Id, labels, OptionKind.Other));
                        Require(pick >= 0 && pick < labels.Count, "Choose one of the listed options.");
                        way = pick < ways.Count ? ways[pick] : null;
                    }
                }
                // "You may collect evidence X": X is chosen now, at most the total mana value the graveyard can give.
                if (way?.Extra is { CollectEvidenceX: true } evidenceX)
                {
                    int most = ExilableFromGraveyard(payer, evidenceX, ctx.Source.Id).Sum(id => State.GetCard(id).ManaValue);
                    int x = await ControllerOf(payer.Id).ChooseNumberAsync(ViewFor(payer.Id), new NumberRequest("Collect evidence X: choose X", ctx.Source.Id, 0, most));
                    Require(x >= 0 && x <= most, "Choose an X the graveyard can pay for.");
                    way = way with { Extra = evidenceX with { CollectEvidenceX = false, CollectEvidence = x } };
                    ctx.Results.EvidenceX = x;
                }
                // "Unless you waterbend {2}": the waterbend is paid as mana, with artifacts and creatures tapped to help.
                if (way is not null && way.Extra is { Waterbend: > 0 } wbWay
                    ? await PayWaterbendAsync(payer, ctx.Source.Id, (way.Mana ?? Mana.ManaCost.Zero).PlusGeneric(wbWay.Waterbend), wbWay.Waterbend, null) is not null
                    : way is not null && (way.Mana is not { } mana || await PayManaAsync(payer, ctx.Source.Id, mana, null)))
                {
                    if (mp.OncePerTurn) ctx.Source.DoneThisTurn.Add(mp);
                    _lastDiscardedForCost.Clear();
                    ctx.Results.Sacrificed.AddRange(await PayEffectCostAsync(payer.Id, way.Extra, ctx.Source.Id)); // "the sacrificed permanent"
                    ctx.Results.Discarded.AddRange(_lastDiscardedForCost); // "a creature card was discarded this way"
                    await ApplyAllAsync(mp.Effects, ctx);
                }
                else if (mp.Else is { } otherwise) await ApplyAllAsync(otherwise, ctx);
                break;
            }
            case ReturnFromGraveyard rg:
            {
                var who = ctx.Controller;
                var options = (rg.AnyGraveyard ? State.ApnapOrder().SelectMany(p => State.GetPlayer(p).Graveyard) : State.GetPlayer(who).Graveyard).Select(State.GetCard)
                    .Where(c => !(rg.ExcludeSacrificed && ctx.Results.Sacrificed.Contains(c.Id)))
                    .Where(c => !rg.AmongDestroyed || ctx.Results.DestroyedCards.Contains(c.Id))
                    .Where(c => rg.Filter is null || Matches(rg.Filter with { Controller = ControllerFilter.Any }, c, who, ctx.Source, who))
                    .Select(c => ViewBuilder.Card(State, c.Id, who)).ToList();
                if (options.Count == 0) break;
                int max = Math.Min(rg.CountFrom is { } countFrom ? Math.Max(0, Eval(countFrom, ctx)) : rg.Count, options.Count);
                if (max == 0) break;
                var purpose = rg.To == Zone.Battlefield ? CardChoicePurpose.ToBattlefield : CardChoicePurpose.ToHand;
                IReadOnlyList<CardId> chosen;
                if (rg.TotalManaValueAtMost is { } totalAtMost)
                {
                    // "With total mana value 4 or less": one at a time, each within what is left of the total.
                    var picked = new List<CardId>();
                    while (picked.Count < max)
                    {
                        int room = totalAtMost - picked.Sum(p => ManaValueOf(State.GetCard(p)));
                        var left = options.Where(o => !picked.Contains(o.Id) && ManaValueOf(State.GetCard(o.Id)) <= room).ToList();
                        if (left.Count == 0) break;
                        var one = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(
                            $"Choose a card from your graveyard (total mana value {totalAtMost} or less, {room} left; choose none to stop)", ctx.Source.Id, left,
                            rg.UpTo || picked.Count > 0 ? 0 : 1, 1, purpose));
                        Require(one.Count <= 1 && one.All(id => left.Any(o => o.Id == id)), "Choose among the listed cards.");
                        if (one.Count == 0) break;
                        picked.Add(one[0]);
                    }
                    chosen = picked;
                }
                else if (rg.DifferentNames)
                {
                    // "With different names": one at a time, each among the names not chosen yet.
                    var picked = new List<CardId>();
                    while (picked.Count < max)
                    {
                        var left = options.Where(o => picked.All(p => State.GetCard(p).Name != State.GetCard(o.Id).Name)).ToList();
                        if (left.Count == 0) break;
                        var one = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(
                            $"Choose a card with a different name from your graveyard ({picked.Count + 1}; choose none to stop)", ctx.Source.Id, left, 0, 1, purpose));
                        Require(one.Count <= 1 && one.All(id => left.Any(o => o.Id == id)), "Choose among the listed cards.");
                        if (one.Count == 0) break;
                        picked.Add(one[0]);
                    }
                    chosen = picked;
                }
                else chosen = await ControllerOf(who).ChooseCardsAsync(ViewFor(who),
                    new CardChoiceRequest($"Choose {(rg.UpTo ? "up to " : "")}{max} from {(rg.AnyGraveyard ? "any graveyard" : "your graveyard")}", ctx.Source.Id, options, rg.UpTo ? 0 : max, max, purpose));
                Require(chosen.Count <= max && (rg.UpTo || chosen.Count == max) && chosen.Distinct().Count() == chosen.Count && chosen.All(id => options.Any(o => o.Id == id)),
                    "Choose among the listed cards.");
                // "With different mana values": a card with a mana value already chosen isn't returned.
                if (rg.DifferentManaValues) chosen = chosen.GroupBy(id => ManaValueOf(State.GetCard(id))).Select(g => g.First()).ToList();
                foreach (var id in chosen)
                {
                    await MoveCardAsync(id, rg.To, controller: who, tapped: rg.Tapped && rg.To == Zone.Battlefield,
                        withCounters: rg.EntersWithCounter is { } enterKind && rg.To == Zone.Battlefield ? new[] { (enterKind, 1) }
                            : rg.EnterCounters is { } enterCounted && rg.To == Zone.Battlefield && Eval(enterCounted, ctx) is var returnedWith and > 0 ? new[] { (CounterKind.PlusOnePlusOne, returnedWith) } : null);
                    if (rg.To == Zone.Battlefield && State.GetCard(id).Zone == Zone.Battlefield) ctx.Results.Entered.Add(id);
                    if (rg.To == Zone.Hand && State.GetCard(id).Zone == Zone.Hand) ctx.Results.Returned.Add(id); // "if you can't, draw a card"
                }
                break;
            }
            case DiscardHand dh:
                foreach (var player in PlayersFor(dh.Who, ctx).ToList())
                {
                    if (dh.Filter is { } discardFilter)
                    {
                        // "Reveals their hand and discards all [kind] cards": the matching cards are discarded at once.
                        var hand = State.GetPlayer(player).Hand.ToList();
                        if (hand.Count > 0) Emit(new CardsRevealed(player, hand));
                        BeginSimultaneous();
                        foreach (var id in hand.Where(c => Matches(discardFilter, State.GetCard(c), player, ctx.Source, ctx.Controller)).ToList())
                        {
                            await DiscardCardAsync(player, id, ctx.Controller, byEffect: true);
                            ctx.Results.Discarded.Add(id);
                        }
                        EndSimultaneous();
                        continue;
                    }
                    ctx.Results.HandDiscarders.Add(player); // "each opponent who discarded their hand this way" (an empty hand too)
                    foreach (var id in State.GetPlayer(player).Hand.ToList())
                    {
                        await DiscardCardAsync(player, id, ctx.Controller, byEffect: true);
                        ctx.Results.Discarded.Add(id);
                    }
                }
                break;
            case TapIt t:
                foreach (var card in CardsFor(t.What, ctx).Where(c => !c.Tapped).ToList())
                {
                    Tap(card, ctx.Controller);
                    if (card.Tapped) ctx.Results.TappedCards.Add(card.Id);
                }
                break;
            case UntapIt u:
                foreach (var card in CardsFor(u.What, ctx).Where(c => c.Tapped)) Untap(card);
                break;
            case ExileTopOfLibrary et:
                foreach (var player in PlayersFor(et.Who, ctx).ToList())
                {
                    BeginSimultaneous();
                    foreach (var id in State.GetPlayer(player).Library.Take(Math.Max(0, Eval(et.Count, ctx with { AffectedPlayer = player }))).ToList())
                    {
                        await MoveCardAsync(id, Zone.Exile, faceDown: et.FaceDown);
                        if (State.GetCard(id).Zone != Zone.Exile) continue;
                        State.GetCard(id).ExiledBy = ctx.Controller; // "cards you exiled that have [kind] counters on them"
                        ctx.Results.Exiled.Add(id);
                    }
                    EndSimultaneous();
                }
                break;
            case Mill m:
                foreach (var player in PlayersFor(m.Who, ctx).ToList())
                {
                    bool again;
                    do
                    {
                        var milled = new List<Card>();
                        int count = Eval(m.Count, ctx with { AffectedPlayer = player });
                        // "If an opponent would mill one or more cards, they mill that many cards plus four instead" (each such permanent applies).
                        if (count > 0 && !m.FromBottom) count = await MillReplacementsAsync(player, count);
                        var library = State.GetPlayer(player).Library;
                        foreach (var id in (m.FromBottom ? library.AsEnumerable().Reverse().Take(count) : library.Take(count)).ToList())
                        {
                            await MoveCardAsync(id, Zone.Graveyard);
                            // A card a replacement effect sent elsewhere wasn't put into the graveyard "this way".
                            if (State.GetCard(id).Zone != Zone.Graveyard) continue;
                            ctx.Results.Milled.Add(id);
                            milled.Add(State.GetCard(id));
                        }
                        var nonland = milled.Where(c => !c.Is(CardType.Land)).ToList();
                        again = m.RepeatWhileNonlandShareColor && nonland.Count >= 2
                                && nonland.SelectMany(c => c.Colors).GroupBy(c => c).Any(g => g.Count() >= 2);
                    }
                    while (again && State.GetPlayer(player).Library.Count > 0);
                    if (!m.FromBottom && ctx.Results.Milled.Any(id => State.GetCard(id).Owner == player))
                        foreach (var (observer, abilities) in Observers().Where(o => State.OpponentsOf(o.Card.Controller).Contains(player)).ToList())
                            foreach (var ability in abilities.Where(a => a.Trigger == TriggerEvent.OpponentMills))
                                AddPending(observer.Id, ability, observer.Controller, new TriggerInfo(Player: player));
                }
                break;
            case RevealFromHandYouChooseExile rh:
                foreach (var revealer in PlayersFor(rh.Who, ctx).ToList())
                {
                    var hand = State.GetPlayer(revealer).Hand.ToList();
                    int n = Math.Min(Eval(rh.Count, ctx), hand.Count);
                    if (n <= 0) continue;
                    // The revealing player chooses which cards to reveal.
                    var shown = n == hand.Count ? hand : (await ControllerOf(revealer).ChooseCardsAsync(ViewFor(revealer), new CardChoiceRequest(
                        $"{ctx.Source.Name}: reveal {n} cards from your hand", ctx.Source.Id, hand.Select(id => ViewBuilder.Card(State, id, revealer)).ToList(), n, n, CardChoicePurpose.Keep))).ToList();
                    Require(shown.Count == n && shown.Distinct().Count() == n && shown.All(hand.Contains), $"Reveal {n} cards from your hand.");
                    Emit(new CardsRevealed(revealer, shown));
                    var chosenCard = shown.Count == 1 ? shown : (await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                        $"{ctx.Source.Name}: choose the card that player exiles", ctx.Source.Id, shown.Select(id => ViewBuilder.Card(State, id, ctx.Controller, reveal: true)).ToList(), 1, 1, CardChoicePurpose.Discard))).ToList();
                    Require(chosenCard.Count == 1 && shown.Contains(chosenCard[0]), "Choose one of the revealed cards.");
                    var exiledCard = State.GetCard(chosenCard[0]);
                    await MoveCardAsync(exiledCard.Id, Zone.Exile);
                    if (exiledCard.Zone != Zone.Exile) continue;
                    ctx.Results.Exiled.Add(exiledCard.Id);
                    if (exiledCard.Is(CardType.Instant) || exiledCard.Is(CardType.Sorcery))
                        State.PlayableFromExile.Add(new PlayableFromExile(exiledCard.Id, exiledCard.Version, ctx.Controller, int.MaxValue, false)
                        {
                            AnyManaType = true, CastOnly = true, MadeOnTurn = State.TurnNumber,
                            WhileControlling = (ctx.Source.Id, ExpectedSourceVersion(ctx) ?? ctx.Source.Version),
                        });
                }
                break;
            case RevealNonlandExileOnePerColor:
            {
                var player = State.GetPlayer(ctx.Controller);
                var colors = State.PermanentsControlledBy(ctx.Controller).SelectMany(c => c.Colors).Distinct()
                    .OrderBy(c => Array.IndexOf(ColorLetters, c)).ToList();
                int wanted = colors.Count, nonland = 0;
                var revealed = new List<CardId>();
                foreach (var id in player.Library.ToList())
                {
                    if (nonland >= wanted) break;
                    revealed.Add(id);
                    if (!State.GetCard(id).Is(CardType.Land)) nonland++;
                }
                if (revealed.Count > 0) Emit(new CardsRevealed(ctx.Controller, revealed));
                var toExile = new List<CardId>();
                foreach (var color in colors)
                {
                    var ofColor = revealed.Where(id => !toExile.Contains(id) && State.GetCard(id).Colors.Contains(color)).ToList();
                    if (ofColor.Count == 0) continue;
                    var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                        $"{ctx.Source.Name}: you may exile a {ColorNames[Array.IndexOf(ColorLetters, color)].ToLowerInvariant()} card", ctx.Source.Id,
                        ofColor.Select(id => ViewBuilder.Card(State, id, ctx.Controller, reveal: true)).ToList(), 0, 1, CardChoicePurpose.ToHand));
                    Require(pick.Count <= 1 && pick.All(ofColor.Contains), "Choose one of the revealed cards of that color.");
                    toExile.AddRange(pick);
                }
                foreach (var id in toExile)
                {
                    await MoveCardAsync(id, Zone.Exile);
                    if (State.GetCard(id) is not { Zone: Zone.Exile } exiled) continue;
                    ctx.Results.Exiled.Add(id);
                    State.PlayableFromExile.Add(new PlayableFromExile(id, exiled.Version, ctx.Controller, State.TurnNumber) { CastOnly = true, MadeOnTurn = State.TurnNumber });
                }
                Shuffle(player);
                break;
            }
            case Champion ch:
            {
                // "Sacrifice it unless you exile another [filter] you control" (rule 702.72a): the player may choose one, or none.
                var options = State.PermanentsControlledBy(ctx.Controller)
                    .Where(c => c.Id != ctx.Source.Id && Matches(ch.Filter with { Controller = ControllerFilter.Any }, c, c.Controller, ctx.Source, ctx.Controller)).ToList();
                var pick = options.Count == 0 ? Array.Empty<CardId>() : await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                    $"Champion: exile another one you control, or {ctx.Source.Name} is sacrificed", ctx.Source.Id,
                    options.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), 0, 1, CardChoicePurpose.Sacrifice));
                Require(pick.Count <= 1 && pick.All(id => options.Any(c => c.Id == id)), "Choose one of the listed permanents, or none.");
                if (pick.Count == 1)
                {
                    var championed = State.GetCard(pick[0]);
                    var championBy = (ctx.Source.Id, ExpectedSourceVersion(ctx) ?? ctx.Source.Version);
                    await MoveCardAsync(championed.Id, Zone.Exile);
                    if (championed.Zone == Zone.Exile)
                    {
                        championed.ExiledWith = championBy;
                        ctx.Results.Exiled.Add(championed.Id);
                        Queue(ctx.Source.Id, TriggerEvent.Championed, ctx.Controller, new TriggerInfo(championed.Id, championed.Version, ctx.Controller));
                    }
                }
                else if (SourceOnBattlefield(ctx) && ctx.Source.Controller == ctx.Controller)
                    await SacrificePermanentAsync(ctx.Source.Id);
                break;
            }
            case SacrificeNotSharingTypeWithChosen:
            {
                var doomed = new List<CardId>();
                foreach (var player in State.ApnapOrder().ToList())
                {
                    var creatures = State.PermanentsControlledBy(player).Where(c => c.IsCreature).ToList();
                    if (creatures.Count == 0) continue;
                    var pick = creatures.Count == 1 ? new[] { creatures[0].Id } : await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                        $"{ctx.Source.Name}: choose a creature {State.GetPlayer(player).Name} controls", ctx.Source.Id,
                        creatures.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), 1, 1, CardChoicePurpose.Keep));
                    Require(pick.Count == 1 && creatures.Any(c => c.Id == pick[0]), "Choose one of that player's creatures.");
                    var kept = State.GetCard(pick[0]);
                    Emit(new ChoiceMade(kept.Id, kept.Name));
                    doomed.AddRange(creatures.Where(c => c.Id != kept.Id && !SharesCreatureType(c, kept)).Select(c => c.Id));
                }
                BeginSimultaneous();
                foreach (var id in doomed)
                    if (State.GetCard(id) is { Zone: Zone.Battlefield } victim && CanBeSacrificedBy(victim, victim.Controller)) await SacrificePermanentAsync(id);
                EndSimultaneous();
                break;
            }
            case CounterAllOfOpponents counterAll:
                // "Counter all spells your opponents control and all abilities your opponents control" (rule 701.6).
                foreach (var item in State.Stack.Where(s => counterAll.SpellsOnly ? s is SpellOnStack && s.Controller != ctx.Controller : State.OpponentsOf(ctx.Controller).Contains(s.Controller)).ToList())
                {
                    if (!State.Stack.Contains(item)) continue;
                    if (item is SpellOnStack spell && State.GetCard(spell.Card) is { Zone: Zone.Stack } spellCard && CanBeCountered(spellCard))
                    {
                        ctx.Results.Countered.Add((spell.Card, spellCard.Version));
                        await CounterSpellOnStackAsync(spell.Card, ctx.Controller);
                    }
                    else if (item is AbilityOnStack ability && AbilityCanBeCountered())
                    {
                        State.Stack.Remove(ability);
                        ctx.Results.AbilitiesCountered++;
                        Emit(new AbilityCountered(ability.SourceCard));
                    }
                }
                break;
            case CounterSpell c when c.UnlessPays is not null || c.UnlessPaysGeneric is not null:
                // "Counter target spell unless …", or "counter it unless that player pays …" (the spell a trigger is about).
                var taxedCard = c.What.Kind == SubjectKind.Target ? ctx.TargetAt(c.What.Index)?.Card
                    : c.What.Kind == SubjectKind.Triggered && ctx.Trigger is { Subject: { } castId } castInfo
                      && State.GetCard(castId) is { Zone: Zone.Stack } castCard && castCard.Version == castInfo.SubjectVersion ? castId : null;
                if (taxedCard is { } taxed && State.Stack.OfType<SpellOnStack>().FirstOrDefault(sp => sp.Card == taxed) is { } taxedItem)
                {
                    var tax = c.UnlessPays ?? ManaCost.Zero.PlusGeneric(Math.Max(0, Eval(c.UnlessPaysGeneric!, ctx)));
                    await ApplyAsync(new CounterUnlessPays(taxedItem.Id, tax, 0) { ExileIfCountered = c.ExileIfCountered, IfPaid = c.IfPaid }, ctx);
                }
                break;
            case CounterSpell c when c.What.Kind == SubjectKind.Target && ctx.TargetAt(c.What.Index)?.StackObject is { } abilityItem:
                // "Counter target activated or triggered ability": it's removed from the stack (rule 701.6b).
                if (State.Stack.FirstOrDefault(s => s.Id == abilityItem) is AbilityOnStack counteredAbility && AbilityCanBeCountered())
                {
                    State.Stack.Remove(counteredAbility);
                    ctx.Results.CounteredAbilityControllers[abilityItem] = counteredAbility.Controller;
                    Emit(new AbilityCountered(counteredAbility.SourceCard));
                    if (c.AbilitySourceLosesAbilities && SourceOnBattlefield(ctx) && State.GetCard(counteredAbility.SourceCard) is { Zone: Zone.Battlefield } abilitySource
                        && (abilitySource.IsCreature || abilitySource.Is(CardType.Artifact) || abilitySource.Is(CardType.Planeswalker)))
                        State.LastingEffects.Add(new UntilEndOfTurnEffect(abilitySource.Id, abilitySource.Version, 0, 0, Array.Empty<Keyword>())
                        {
                            LosesAbilities = true, WhileSource = (ctx.Source.Id, ctx.Source.Version), Timestamp = NewTimestamp(),
                        });
                }
                break;
            case CounterSpell c:
                // "Counter that spell": the spell the trigger was about, if it's still on the stack.
                if (c.What.Kind == SubjectKind.Triggered && ctx.Trigger?.Subject is { } triggeredSpell && State.GetCard(triggeredSpell) is { Zone: Zone.Stack } onStack
                    && onStack.Version == ctx.Trigger.SubjectVersion && CanBeCountered(onStack))
                {
                    ctx.Results.Countered.Add((triggeredSpell, onStack.Version));
                    if (c.ExileIfCountered) State.ExileInsteadOfGraveyard.Add((triggeredSpell, onStack.Version));
                    await CounterSpellOnStackAsync(triggeredSpell, ctx.Controller);
                }
                else if (c.What.Kind == SubjectKind.Target && ctx.TargetAt(c.What.Index)?.Card is { } spellCard && CanBeCountered(State.GetCard(spellCard)))
                {
                    var countered = State.GetCard(spellCard);
                    bool permanent = countered.Types.IsPermanent() && !countered.Definition.IsToken;
                    if (countered.Zone == Zone.Stack) ctx.Results.Countered.Add((spellCard, countered.Version));
                    // "If that spell is countered this way, exile it instead of putting it into its owner's graveyard. You may cast that card without
                    // paying its mana cost for as long as it remains exiled."
                    bool exilePlayable = c.ExilePlayable && !countered.Definition.IsToken;
                    if (exilePlayable || c.ExileIfCountered) State.ExileInsteadOfGraveyard.Add((spellCard, countered.Version));
                    bool toYourBattlefield = c.BattlefieldInsteadIf is { } bif && countered.Zone == Zone.Stack && !countered.Definition.IsToken
                                             && Matches(bif with { Controller = ControllerFilter.Any }, countered, countered.Controller, ctx.Source, ctx.Controller);
                    if (toYourBattlefield) State.BattlefieldInsteadOfGraveyard[(spellCard, countered.Version)] = ctx.Controller;
                    bool? toBottom = c.TopIfCountered ? false : null;
                    if (c.TopOrBottomIfCountered && countered.Zone == Zone.Stack)
                    {
                        int end = await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller), new OptionRequest(
                            $"Put {countered.Name} on the top or the bottom of its owner's library?", ctx.Source.Id, new[] { "Top", "Bottom" }, OptionKind.Other));
                        Require(end is 0 or 1, "Choose the top or the bottom.");
                        toBottom = end == 1;
                    }
                    await CounterSpellOnStackAsync(spellCard, ctx.Controller, toHand: c.ToHandIfCountered && !exilePlayable && !toYourBattlefield, toLibraryBottom: toBottom);
                    State.BattlefieldInsteadOfGraveyard.Remove((spellCard, countered.Version));
                    if (exilePlayable && countered.Zone == Zone.Exile)
                        State.PlayableFromExile.Add(new PlayableFromExile(spellCard, countered.Version, ctx.Controller, int.MaxValue, WithoutPaying: true));
                    if (c.ExilePermanentPlayable && permanent && countered.Zone != Zone.Exile)
                    {
                        // "Exile it instead …; you may cast that card without paying its mana cost for as long as it remains exiled."
                        await MoveCardAsync(spellCard, Zone.Exile);
                        if (countered.Zone == Zone.Exile)
                            State.PlayableFromExile.Add(new PlayableFromExile(spellCard, countered.Version, ctx.Controller, int.MaxValue, WithoutPaying: true));
                    }
                }
                break;
            case PumpUntilEndOfTurn p:
            {
                if (p.WhileSourceRemains && !SourceOnBattlefield(ctx)) break;
                if (p.WhileSourceTapped && !ctx.Source.Tapped) break; // "for as long as this remains tapped" is already over (rule 611.2b)
                if (p.WhileYouControlSource && ctx.Source.Controller != ctx.Controller) break;
                int power = Eval(p.Power, ctx), toughness = Eval(p.Toughness, ctx);
                var granted = p.Keywords ?? (IReadOnlyList<Keyword>)Array.Empty<Keyword>();
                // "Gain protection from the color of your choice": the color chosen earlier in this resolution.
                if (p.ProtectionFromChosenColor && ctx.Source.ChosenColor is { } chosenColor && Keywords.ProtectionFrom(chosenColor) is { } protection)
                    granted = granted.Append(protection).ToList();
                foreach (var card in CardsFor(p.What, ctx).ToList())
                {
                    // Per object: its own amounts, worked out with it as the subject (its defending player, for an attacking creature).
                    if (p.PerObject)
                    {
                        var each = ctx with { Trigger = (ctx.Trigger ?? new TriggerInfo()) with { Subject = card.Id } };
                        (power, toughness) = (Eval(p.Power, each), Eval(p.Toughness, each));
                    }
                    // A permanent that isn't a creature gets it too, to no effect until it becomes one (rule 208.3a): a Vehicle before its crew ability resolves.
                    if (!(card.IsCreature || card.Zone == Zone.Battlefield || (power == 0 && toughness == 0))) continue;
                    (p.WhileSourceRemains || p.UntilYourNextTurn || p.Permanent ? State.LastingEffects : State.UntilEndOfTurn).Add(new UntilEndOfTurnEffect(card.Id, card.Version, power, toughness,
                        granted)
                    {
                        LoseKeywords = p.LoseKeywords,
                        ProtectionFromTypes = p.ProtectionFromTypes,
                        ProtectionFrom = p.ProtectionFrom,
                        Timestamp = p.CantHaveLostKeywords ? long.MaxValue : NewTimestamp(), WhileSource = p.WhileSourceRemains ? (ctx.Source.Id, ctx.Source.Version) : null,
                        WhileSourceTapped = p.WhileSourceTapped,
                        WhileControlledBy = p.WhileYouControlSource ? ctx.Controller : null,
                        UntilTurnOf = p.UntilYourNextTurn ? ctx.Controller : null,
                        // "Can't be blocked by creatures your opponents control": the opponents of this effect's controller.
                        CantBeBlockedBy = p.CantBeBlockedBy is { Controller: ControllerFilter.Opponent } byOpponents
                            ? byOpponents with { OpponentOf = ctx.Controller }
                            // "By creatures of that color": the color chosen for this effect, whatever is chosen later.
                            : p.CantBeBlockedBy is { ChosenColor: true } ofThatColor && ctx.Source.ChosenColor is { } blockColor ? ofThatColor with { ChosenColor = false, Colors = new[] { blockColor } }
                            : p.CantBeBlockedBy,
                    });
                }
            }
                break;
            case DoublePowerAndToughness dpt:
                // 701.10d-e: it gets +X/+X, X being its power and toughness now (a negative power doubles down).
                foreach (var card in CardsFor(dpt.What, ctx).Where(c => c.IsCreature).ToList())
                    State.UntilEndOfTurn.Add(new UntilEndOfTurnEffect(card.Id, card.Version, card.Power, card.Toughness, Array.Empty<Keyword>()) { Timestamp = NewTimestamp() });
                break;
            case AddCounters a:
            {
                int count = Eval(a.Count, ctx);
                if (count <= 0) break;
                var putter = a.By is { } by ? PlayersFor(by, ctx).Cast<PlayerId?>().FirstOrDefault() ?? ctx.Controller : ctx.Controller;
                BeginSimultaneous(); // counters put on several permanents at once: "one or more" triggers see one event
                foreach (var card in CardsFor(a.What, ctx))
                {
                    ctx.Results.CountersPutOn.Add((card.Id, a.Kind, card.CounterCount(a.Kind)));
                    // "If a modular triggered ability would put one or more +1/+1 counters on a creature you control, that many plus
                    // one are put on it instead": one more for each such permanent its controller controls.
                    int modularExtra = a.FromModular && a.Kind == CounterKind.PlusOnePlusOne && card.IsCreature
                        ? State.PermanentsControlledBy(card.Controller).Count(p => p.HasTextAbilities && p.Definition.ModularCountersPlusOne) : 0;
                    PutCounters(card, a.Kind, count + modularExtra, putter);
                }
                EndSimultaneous();
            }
                break;
            case Abilities.Blight blight:
                await ApplyBlightAsync(blight, ctx);
                break;
            case BecomePlotted plot:
                foreach (var card in CardsFor(plot.What, ctx).Where(c => c.Zone == Zone.Exile).ToList())
                {
                    card.PlottedTurn = State.TurnNumber;
                    Emit(new BecamePlotted(card.Id));
                }
                break;
            case CopyExiledWhileAttached:
            {
                // The duration is already over if the Equipment isn't attached to that creature any more.
                if (ctx.Trigger is not { Subject: { } hostId } about || State.GetCard(hostId) is not { Zone: Zone.Battlefield } host || host.Version != about.SubjectVersion
                    || !SourceOnBattlefield(ctx) || ctx.Source.AttachedTo != host.Id) break;
                var exiled = CardsFor(new Subject(SubjectKind.ExiledWithSource), ctx).Where(c => c.Zone == Zone.Exile && c.Is(CardType.Creature)).ToList();
                if (exiled.Count == 0) break;
                var copied = exiled[0];
                if (exiled.Count > 1)
                {
                    var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                        $"{ctx.Source.Name}: choose the card {host.Name} becomes a copy of", ctx.Source.Id,
                        exiled.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller, reveal: true)).ToList(), 1, 1, CardChoicePurpose.Keep));
                    Require(pick.Count == 1 && exiled.Any(c => c.Id == pick[0]), "Choose one of the cards.");
                    copied = State.GetCard(pick[0]);
                }
                State.AttachedCopies.Add((ctx.Source.Id, ctx.Source.Version, host.Id, host.Version, copied.Id, NewTimestamp()));
                RecomputeContinuousEffects();
                break;
            }
            case NoncombatDamageBonusThisTurn ndb:
                State.NoncombatDamageBonusThisTurn.Add((ctx.Controller, ctx.Source.Id, Math.Max(0, Eval(ndb.Amount, ctx)), State.TurnNumber));
                break;
            case YourCreatureCountersPlusOneThisTurn plusOne:
                (plusOne.AnyKindAnyPermanent ? State.AnyCountersPlusOneThisTurn : State.CountersPlusOneThisTurn).Add((ctx.Controller, State.TurnNumber));
                break;
            case PutExiledCardIntoGraveyard pe:
                foreach (var owner in PlayersFor(pe.Owner, ctx).ToList())
                {
                    var exiled = State.GetPlayer(owner).Exile.Select(State.GetCard)
                        .Where(c => !c.FaceDown && (pe.Filter is not { } exiledFilter || Matches(exiledFilter with { Controller = ControllerFilter.Any }, c, owner, ctx.Source, ctx.Controller))).ToList();
                    if (exiled.Count == 0) continue;
                    var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                        $"You may put a face-up exiled card {State.GetPlayer(owner).Name} owns into their graveyard", ctx.Source.Id,
                        exiled.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller, reveal: true)).ToList(), 0, 1, CardChoicePurpose.Keep));
                    Require(pick.Count <= 1 && pick.All(id => exiled.Any(c => c.Id == id)), "Choose one of the exiled cards.");
                    foreach (var id in pick) await MoveCardAsync(id, Zone.Graveyard);
                }
                break;
            case PlotOnResolution por:
                if (por.What.Kind == SubjectKind.Triggered && ctx.Trigger?.Subject is { } plotSpell && State.GetCard(plotSpell) is { Zone: Zone.Stack } plotCard
                    && plotCard.Version == ctx.Trigger.SubjectVersion)
                    State.PlotOnResolution.Add((plotSpell, plotCard.Version));
                break;
            case ExileSpell es:
                // "Exile it" about the spell the ability triggered on, or a target spell.
                var esSpellChoice = es.What.Kind == SubjectKind.Triggered && ctx.Trigger is { Subject: { } triggeringSpell } esTrig && State.GetCard(triggeringSpell).Version == esTrig.SubjectVersion
                    ? triggeringSpell : es.What.Kind == SubjectKind.Target ? ctx.TargetAt(es.What.Index)?.Card : null;
                if (esSpellChoice is { } exiledSpell && State.GetCard(exiledSpell) is { Zone: Zone.Stack } spellToExile)
                {
                    var exiledEntry = State.Stack.OfType<SpellOnStack>().FirstOrDefault(sp => sp.Card == exiledSpell);
                    var (wasKicked, kickedWith, timesKicked, additionalPaid) = (spellToExile.Kicked, spellToExile.KickedWith, spellToExile.TimesKicked, spellToExile.AdditionalCostPaid);
                    State.Stack.RemoveAll(s => s is SpellOnStack sp && sp.Card == exiledSpell);
                    await MoveCardAsync(exiledSpell, Zone.Exile);
                    if (spellToExile.Zone == Zone.Exile)
                    {
                        ctx.Results.Exiled.Add(exiledSpell);
                        if (es.Linked) spellToExile.ExiledWith = (ctx.Source.Id, ctx.SourceVersion ?? ctx.Source.Version);
                        if (es.DelayCounters is { } delay && exiledEntry is not null)
                        {
                            int count = Math.Max(0, Eval(delay, ctx));
                            if (count > 0) PutCounters(spellToExile, CounterKind.Delay, count, exiledEntry.Controller); // the spell's controller exiles it
                            State.DelayedSpells.Add(new DelayedSpell(exiledSpell, spellToExile.Version, exiledEntry.Controller, exiledEntry, wasKicked, kickedWith, timesKicked, additionalPaid));
                        }
                        if (es.Plot)
                        {
                            spellToExile.PlottedTurn = State.TurnNumber;
                            Emit(new BecamePlotted(exiledSpell));
                        }
                    }
                }
                break;
            case BecomeSaddled { Who: { } saddleWho }:
                foreach (var mount in CardsFor(saddleWho, ctx).Where(c => c.Zone == Zone.Battlefield && c.HasSubtype("Mount")).ToList())
                {
                    State.Saddled.Add((mount.Id, mount.Version, State.TurnNumber));
                    Emit(new BecameSaddled(mount.Id));
                }
                break;
            case BecomeSaddled:
                if (SourceOnBattlefield(ctx))
                {
                    State.Saddled.Add((ctx.Source.Id, ctx.Source.Version, State.TurnNumber));
                    Emit(new BecameSaddled(ctx.Source.Id));
                }
                break;
            case AttachSelf a:
                if (SourceOnBattlefield(ctx))
                    foreach (var card in CardsFor(a.To, ctx).Where(c => (!ctx.Source.HasSubtype("Equipment") || c.IsCreature) && MayBeAttachedTo(ctx.Source, c)))
                    {
                        BecomeAttached(ctx.Source, card.Id); await ChooseCopiedOnAttachAsync(ctx.Source); // a new timestamp as it becomes attached (rule 613.7e)
                        ctx.Source.ReconfiguredTo = a.Reconfigure ? card.Id : null;
                        if (a.Reconfigure) RecomputeContinuousEffects();
                    }
                break;
            case LinkedExiledOwnerCreatesToken lo:
            {
                int version = (ctx.SourceVersion ?? ctx.Source.Version) - (ctx.Source.Zone == Zone.Battlefield ? 0 : 1);
                foreach (var card in State.Cards.Values.Where(c => c.Zone == Zone.Exile && c.ExiledWith is { } w && w.Source == ctx.Source.Id && w.Version == version).ToList())
                    ctx.Results.Created.AddRange((await CreateTokenEventAsync(card.Owner, lo.Token with { Power = card.ManaValue, Toughness = card.ManaValue }, 1, false, ctx.Source)).Originals);
                break;
            }
            case ReturnOtherExiledWithThisToGraveyard:
            {
                var justExiled = ctx.Results.Exiled.Where(id => State.GetCard(id).Zone == Zone.Exile).ToHashSet();
                if (justExiled.Count == 0) break;
                var others = State.Cards.Values.Where(c => c.Zone == Zone.Exile && !justExiled.Contains(c.Id)
                    && c.ExiledWith == (ctx.Source.Id, ctx.SourceVersion ?? ctx.Source.Version)).Select(c => c.Id).ToList();
                BeginSimultaneous();
                foreach (var id in others) await MoveCardAsync(id, Zone.Graveyard);
                EndSimultaneous();
                break;
            }
            case ChangeCreatureTypeText ctt:
                foreach (var changed in CardsFor(ctt.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                {
                    // Any creature type may be chosen; one its text doesn't mention changes nothing, so those mentioned are offered.
                    var known = CreatureTypeOptions(ctx.Controller).Concat(changed.CurrentSubtypes.Where(IsCreatureType));
                    var types = Rules.TextChange.CreatureTypesMentioned(changed.Definition, known.Where(IsCreatureType))
                        .Where(t => !t.Equals(ctt.To, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (types.Count == 0) continue;
                    int pick = types.Count == 1 ? 0 : await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller), new OptionRequest(
                        $"{ctx.Source.Name}: choose the creature type to replace with {ctt.To} in the text of {changed.Name}", ctx.Source.Id, types, OptionKind.CreatureType));
                    Require(pick >= 0 && pick < types.Count, "Choose one of the creature types.");
                    changed.TextChanges.Add(new Rules.TextReplacement(types[pick], ctt.To));
                    Emit(new ChoiceMade(ctx.Source.Id, types[pick]));
                }
                break;
            case PutFromHandOfAttacking pfh:
            {
                if (PlayersFor(pfh.Whose, ctx).Cast<PlayerId?>().FirstOrDefault() is not { } victim) break;
                var hand = State.GetPlayer(victim).Hand.ToList();
                var options = hand.Where(id => Matches(pfh.Filter with { Controller = ControllerFilter.Any }, State.GetCard(id), victim, ctx.Source, ctx.Controller)).ToList();
                if (options.Count == 0) break;
                var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                    $"{ctx.Source.Name}: you may put a creature card from this hand onto the battlefield tapped and attacking", ctx.Source.Id,
                    options.Select(id => ViewBuilder.Card(State, id, ctx.Controller, reveal: true)).ToList(), 0, 1, CardChoicePurpose.ToBattlefield));
                Require(pick.Count <= 1 && pick.All(options.Contains), "Choose a creature card from that hand.");
                if (pick.Count == 0) break;
                await MoveCardAsync(pick[0], Zone.Battlefield, controller: ctx.Controller, tapped: true);
                var stolen = State.GetCard(pick[0]);
                if (stolen.Zone != Zone.Battlefield) break;
                ctx.Results.Found.Add(stolen.Id);
                if (State.Combat is { } stolenCombat && stolen.IsCreature) stolenCombat.Attacks.Add(new AttackInfo { Attacker = stolen.Id, Defender = victim });
                State.AtNextEndStep.Add(new DelayedAction(stolen.Id, stolen.Version, Return: false, ctx.Controller) { ToHand = true });
                break;
            }
            case LinkExiledToCreated:
                if (ctx.Results.Created.FirstOrDefault() is { } holderId && State.GetCard(holderId) is { Zone: Zone.Battlefield } holder)
                    foreach (var id in ctx.Results.Exiled.Where(id => State.GetCard(id).Zone == Zone.Exile))
                        State.GetCard(id).ExiledWith = (holder.Id, holder.Version);
                break;
            case NoteStats note:
                foreach (var card in CardsFor(note.What, ctx).ToList())
                {
                    ctx.Results.Found.Add(card.Id);
                    ctx.Results.FoundStats[card.Id] = (card.Power, card.Toughness);
                }
                break;
            case OwnersMayCastLinkedFree:
            {
                // The object that exiled them, as it was on the battlefield (this ability triggered as it left).
                int version = (ctx.SourceVersion ?? ctx.Source.Version) - (ctx.Source.Zone == Zone.Battlefield ? 0 : 1);
                foreach (var card in State.Cards.Values.Where(c => c.Zone == Zone.Exile && c.ExiledWith is { } w && w.Source == ctx.Source.Id && w.Version == version).ToList())
                {
                    var results = new EffectResults();
                    results.Found.Add(card.Id);
                    await ApplyAsync(new CastFromGraveyardNow(ObjectFilter.Anything) { FromExile = true, Free = true, Card = new Subject(SubjectKind.Found) },
                        ctx with { Controller = card.Owner, Results = results });
                }
                break;
            }
            case ReturnLinkedExiled linkedReturn:
            {
                // The object that exiled them, as it was on the battlefield (this ability triggered as it left).
                int version = (ctx.SourceVersion ?? ctx.Source.Version) - (ctx.Source.Zone == Zone.Battlefield ? 0 : 1);
                BeginEnteringTogether();
                foreach (var card in State.Cards.Values.Where(c => c.Zone == Zone.Exile && c.ExiledWith is { } w && w.Source == ctx.Source.Id && w.Version == version).ToList())
                    if (linkedReturn.ToHand) await MoveCardAsync(card.Id, Zone.Hand);
                    else await MoveCardAsync(card.Id, Zone.Battlefield, controller: card.Owner, tapped: linkedReturn.Tapped);
                EndEnteringTogether();
                break;
            }
            case AttacksThisTurnIfAble ata:
                State.AttacksThisTurnIfAble.RemoveAll(r => r.Turn != State.TurnNumber);
                foreach (var creature in CardsFor(ata.What, ctx).Where(c => c.Zone == Zone.Battlefield))
                    State.AttacksThisTurnIfAble.Add((creature.Id, creature.Version, State.TurnNumber));
                break;
            case CantBlockSourceThisTurn cbs:
                // "Target creature can't block this creature this turn" (the source as it is now; a new object is unaffected).
                if (SourceOnBattlefield(ctx))
                    foreach (var blocker in CardsFor(cbs.What, ctx).Where(c => c.Zone == Zone.Battlefield))
                        State.CantBlockSourceThisTurn.Add((blocker.Id, blocker.Version, ctx.Source.Id, ctx.Source.Version, State.TurnNumber));
                break;
            case CantBlockThisTurn cb:
                // "Creatures with mana value of the chosen quality can't block this turn": the quality chosen now, kept for the turn.
            {
                var cantBlock = cb.Filter.ManaValueParityChosen ? cb.Filter with { ManaValueParityChosen = false, ManaValueParity = ctx.Source.ChosenParity ?? "none" } : cb.Filter;
                if (cantBlock.MaxPowerFrom is { } mostPower) cantBlock = cantBlock with { MaxPowerFrom = null, MaxPower = Eval(mostPower, ctx) }; // "that number", counted as this resolves
                if (cb.OtherThanTarget || cb.ControlledByTargetController)
                {
                    if (ctx.TargetAt(0)?.Card is not { } spared) break;
                    if (cb.OtherThanTarget) cantBlock = cantBlock with { NotObject = (spared, State.GetCard(spared).Version) };
                    if (cb.ControlledByTargetController) cantBlock = cantBlock with { OfPlayer = State.GetCard(spared).Controller };
                }
                if (cb.ControlledBy is { } ofWhom)
                {
                    foreach (var one in PlayersFor(ofWhom, ctx).ToList()) State.CantBlockThisTurn.Add((cantBlock with { OfPlayer = one }, ctx.Controller, State.TurnNumber));
                    break;
                }
                State.CantBlockThisTurn.Add((cantBlock, ctx.Controller, State.TurnNumber));
            }
                break;
            case UnblockableByMostLifePlayer ub:
            {
                int most = State.LivingPlayers.Max(p => p.Life);
                var tied = State.ApnapOrder().Where(p => State.GetPlayer(p).Life == most).ToList();
                var chosen = tied[0];
                if (tied.Count > 1)
                {
                    int pick = await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller),
                        new OptionRequest($"{ctx.Source.Name}: choose a player with the most life", ctx.Source.Id, tied.Select(p => State.GetPlayer(p).Name).ToList(), OptionKind.Other));
                    Require(pick >= 0 && pick < tied.Count, "Choose one of the players.");
                    chosen = tied[pick];
                }
                Emit(new ChoiceMade(ctx.Source.Id, State.GetPlayer(chosen).Name));
                foreach (var card in CardsFor(ub.What, ctx))
                    State.UntilEndOfTurn.Add(new UntilEndOfTurnEffect(card.Id, card.Version, 0, 0, Array.Empty<Keyword>()) { UnblockableBy = chosen, Timestamp = NewTimestamp() });
                break;
            }
            case PhaseOut po:
                // "Until this leaves the battlefield": if it already left, they don't phase out at all.
                if (po.UntilSourceLeaves && !SourceOnBattlefield(ctx)) break;
                ctx.Results.PhasedOut += PhaseOutPermanents(CardsFor(po.What, ctx), po.UntilSourceLeaves ? (ctx.Source.Id, ctx.Source.Version) : null, po.TapAsItPhasesIn);
                break;
            case RingTemptsYou:
            {
                var player = State.GetPlayer(ctx.Controller);
                player.RingLevel++;
                var creatures = State.PermanentsControlledBy(ctx.Controller).Where(c => c.IsCreature).ToList();
                if (creatures.Count > 0)
                {
                    var pick = creatures.Count == 1 ? new[] { creatures[0].Id } : await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller),
                        new CardChoiceRequest("The Ring tempts you: choose your Ring-bearer", ctx.Source.Id, creatures.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), 1, 1, CardChoicePurpose.Keep));
                    Require(pick.Count == 1 && creatures.Any(c => c.Id == pick[0]), "Choose one of your creatures.");
                    player.RingBearer = (pick[0], State.GetCard(pick[0]).Version);
                }
                Emit(new RingTempted(ctx.Controller, player.RingLevel, player.RingBearer?.Card));
                // "Whenever the Ring tempts you, if you chose a creature other than …": the trigger knows the creature chosen this time.
                var chosen = creatures.Count > 0 && RingBearerOf(ctx.Controller) is { } bearer ? new TriggerInfo(bearer.Id, bearer.Version, ctx.Controller) : new TriggerInfo(Player: ctx.Controller);
                foreach (var card in State.PermanentsControlledBy(ctx.Controller).ToList())
                {
                    Queue(card.Id, TriggerEvent.RingTemptsYou, ctx.Controller, chosen);
                    if (creatures.Count > 0) Queue(card.Id, TriggerEvent.RingBearerChosen, ctx.Controller, chosen);
                }
                foreach (var card in player.Graveyard.Select(State.GetCard).ToList())
                    foreach (var ability in card.Definition.Abilities.OfType<TriggeredAbility>().Where(a => a.FromGraveyard && a.Trigger == TriggerEvent.RingTemptsYou))
                        AddPending(card.Id, ability, ctx.Controller, chosen);
                break;
            }
            case PlayerProtection:
                State.GetPlayer(ctx.Controller).Protected = true;
                break;
            case CascadeEffect:
            {
                int manaValue = ctx.Trigger?.Amount ?? 0;
                var player = State.GetPlayer(ctx.Controller);
                var exiled = new List<CardId>();
                CardId? hit = null;
                while (player.Library.Count > 0)
                {
                    var top = player.Library[0];
                    await MoveCardAsync(top, Zone.Exile);
                    exiled.Add(top);
                    var card = State.GetCard(top);
                    if (!card.Is(CardType.Land) && card.ManaValue < manaValue) { hit = top; break; }
                }
                if (hit is { } found && HasLegalTargets(CastingTargets(State.GetCard(found).Definition), ctx.Controller, found)
                    && await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"Cascade: cast {State.GetCard(found).Name} without paying its mana cost?", found)))
                {
                    await CastNowWithoutPayingAsync(player, found);
                }
                var rest = exiled.Where(id => State.GetCard(id).Zone == Zone.Exile).ToList();
                Rng.Shuffle(rest);
                foreach (var id in rest) await MoveCardAsync(id, Zone.Library, toBottom: true);
                PlacedInUnseenOrder(rest, null);
                break;
            }
            case RippleEffect ripple:
            {
                var who = ctx.Controller;
                var player = State.GetPlayer(who);
                var name = ctx.Source.Name;
                int n = Math.Min(ripple.Count, player.Library.Count);
                if (n == 0 || !await ControllerOf(who).ChooseYesNoAsync(ViewFor(who), new YesNoRequest($"Ripple: reveal the top {n} card(s) of your library?", ctx.Source.Id))) break;
                var revealed = player.Library.Take(n).ToList();
                Emit(new CardsRevealed(who, revealed.ToList()));
                while (true)
                {
                    var options = revealed.Where(id => State.GetCard(id) is { Zone: Zone.Library } c && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)
                        && !c.Is(CardType.Land) && HasLegalTargets(CastingTargets(c.Definition), who, id)).ToList();
                    if (options.Count == 0) break;
                    var pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest($"Ripple: you may cast {name} for free (any number, one at a time)", ctx.Source.Id,
                        options.Select(id => ViewBuilder.Card(State, id, who, reveal: true)).ToList(), 0, 1, CardChoicePurpose.ToBattlefield));
                    if (pick.Count != 1 || !options.Contains(pick[0]) || !await CastNowWithoutPayingAsync(player, pick[0])) break;
                }
                var rest = revealed.Where(id => State.GetCard(id).Zone == Zone.Library).ToList();
                foreach (var id in (rest = (await OrderAsync(who, rest, "Choose the card to put on the bottom next", ctx.Source)).ToList()))
                {
                    player.Library.Remove(id);
                    player.Library.Add(id);
                }
                PlacedInUnseenOrder(rest, who);
                break;
            }
            case CastFromHandFree cf:
            {
                var who = ctx.Controller;
                int max = Eval(cf.MaxManaValue, ctx);
                // "Lesser mana value that shares a card type with it": the triggering spell as it is (or last was) on the stack.
                var spell = cf.LesserSharingTypeWithTriggered && ctx.Trigger?.Subject is { } spellId ? State.GetCard(spellId) : null;
                if (cf.LesserSharingTypeWithTriggered && spell is null) break;
                // "Counter target spell. You may cast a spell that shares a card type with it": the countered spell's types (it has left the stack).
                var shared = cf.SharingTypeWithTarget && ctx.TargetAt(0)?.Card is { } sharedId ? State.GetCard(sharedId) : null;
                if (cf.SharingTypeWithTarget && shared is null) break;
                var sharedTypes = shared?.Types ?? CardType.None;
                if (spell is not null)
                    max = Math.Min(max, (spell.Zone != Zone.Stack && spell.LastOnStack is { } lastSpell ? lastSpell.ManaValue : ManaValueOf(spell)) - 1);
                while (true)
                {
                    var options = State.GetPlayer(who).Hand.Select(State.GetCard)
                        .Where(c => !c.Is(CardType.Land) && (cf.Exactly ? CastableFaces(c, f => f.ManaValue == max).Count > 0 : c.ManaValue <= max) && Matches(cf.Filter with { Controller = ControllerFilter.Any }, c, who, ctx.Source, who)
                                    && (spell is null || (c.Definition.Types & spell.Definition.Types) != 0)
                                    && (shared is null || (c.Definition.Types & sharedTypes) != 0)
                                    && HasLegalTargets(CastingTargets(c.Definition), who, c.Id)).ToList();
                    if (options.Count == 0) break;
                    var prompt = cf.AnyNumber ? "You may cast a spell from your hand for free (any number, one at a time)"
                        : shared is not null ? $"You may cast a spell that shares a card type with {shared.Name} from your hand for free"
                        : cf.Exactly ? $"You may cast a spell with mana value {max} from your hand for free"
                        : max >= 99 ? "You may cast a spell from your hand for free"
                        : $"You may cast a spell with mana value {max} or less from your hand for free";
                    var pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(prompt, ctx.Source.Id,
                        options.Select(c => ViewBuilder.Card(State, c.Id, who)).ToList(), 0, 1, CardChoicePurpose.ToBattlefield));
                    if (pick.Count != 1 || options.All(c => c.Id != pick[0])) break;
                    if (await CastNowWithoutPayingAsync(State.GetPlayer(who), pick[0])) ctx.Results.CastThisWay = true;
                    else break;
                    if (!cf.AnyNumber) break;
                }
                break;
            }
            case PutFromHand ph:
            {
                PlayerId? putterId = ph.Who is { } putter ? PlayersFor(putter, ctx).Where(p => !State.GetPlayer(p).HasLost).Cast<PlayerId?>().FirstOrDefault() : ctx.Controller;
                if (putterId is not { } who) break;
                int? mvCap = ph.MaxManaValue is { } cap ? Eval(cap, ctx) : null; // "with mana value X or less, where X is …"
                var options = State.GetPlayer(who).Hand.Concat(ph.OrGraveyard ? State.GetPlayer(who).Graveyard : Enumerable.Empty<CardId>()).Select(State.GetCard)
                    .Where(c => Matches(ph.Filter with { Controller = ControllerFilter.Any }, c, who, ctx.Source, who) && (mvCap is not { } m || c.ManaValue <= m)).ToList();
                var putHost = ph.AttachTo is { } putHostSubject ? CardsFor(putHostSubject, ctx).FirstOrDefault(c => c.Zone == Zone.Battlefield) : null;
                if (ph.AttachTo is not null)
                    options = putHost is null ? new List<Card>() : options.Where(c => c.Definition.EnchantTarget is not { } putEnchant || CanEnchant(c, putEnchant, putHost)).ToList();
                if (options.Count == 0) break;
                int most = ph.One ? 1 : ph.UpTo is { } upTo ? Math.Min(options.Count, Math.Max(0, Eval(upTo, ctx))) : options.Count;
                if (most == 0) break;
                var pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(ph.One ? "You may put one onto the battlefield" : $"Put up to {most} onto the battlefield", ctx.Source.Id,
                    options.Select(c => ViewBuilder.Card(State, c.Id, who)).ToList(), 0, most, CardChoicePurpose.ToBattlefield));
                Require(pick.Count <= most, $"Choose at most {most} cards.");
                BeginEnteringTogether();
                foreach (var id in pick.Where(id => options.Any(c => c.Id == id)))
                {
                    bool tappedAttacking = ph.TappedAttackingIf is { } taf && Matches(taf with { Controller = ControllerFilter.Any }, State.GetCard(id), who, ctx.Source, who);
                    _puttingOntoBattlefieldBy = ctx.Source.Id;
                    var enterCounters = new List<(CounterKind Kind, int Count)>();
                    if (ph.WithCounter is { } phKind) enterCounters.Add((phKind, 1));
                    foreach (var (kind, count, ifMatches) in ph.EnterCountersIf ?? Array.Empty<(CounterKind, Quantity, ObjectFilter)>())
                        if (Matches(ifMatches with { Controller = ControllerFilter.Any }, State.GetCard(id), who, ctx.Source, who) && Eval(count, ctx) is var n and > 0)
                            enterCounters.Add((kind, n));
                    if (ph.FaceDownAs is not null) { _enteringFaceDown = id; _enteringFaceDownAs = ph.FaceDownAs; }
                    try
                    {
                        await MoveCardAsync(id, Zone.Battlefield, controller: who, attachTo: putHost?.Id, tapped: ph.Tapped || tappedAttacking,
                            withCounters: enterCounters.Count > 0 ? enterCounters : null);
                    }
                    finally { if (ph.FaceDownAs is not null) { _enteringFaceDown = null; _enteringFaceDownAs = null; } }
                    _puttingOntoBattlefieldBy = null;
                    var entered = State.GetCard(id);
                    if (entered.Zone != Zone.Battlefield) continue;
                    ctx.Results.Entered.Add(id); // "that creature gains haste", "sacrifice it at the next end step"
                    if ((ph.Attacking || tappedAttacking) && State.Combat is { } combat && entered.IsCreature)
                    {
                        // "Attacking that opponent": the player the source attacked as the ability triggered (even if it left combat since).
                        if (ph.AttackingSameDefender && ctx.Trigger?.Defender is { } thatOpponent && !State.GetPlayer(thatOpponent).HasLost)
                            combat.Attacks.Add(new AttackInfo { Attacker = entered.Id, Defender = thatOpponent });
                        else if (!ph.AttackingSameDefender) combat.Attacks.Add(await AttackFor(entered, ctx));
                    }
                }
                EndEnteringTogether();
                if (ph.IfYouDo is { } putThen && pick.Count > 0) await ApplyAllAsync(putThen, ctx);
                break;
            }
            case RevealAnyNumberFromHand ranh:
            {
                var revealable = State.GetPlayer(ctx.Controller).Hand
                    .Where(id => Matches(ranh.Filter with { Controller = ControllerFilter.Any }, State.GetCard(id), ctx.Controller, ctx.Source, ctx.Controller)).ToList();
                if (revealable.Count == 0) break;
                var shown = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                    "Reveal any number of these cards from your hand", ctx.Source.Id,
                    revealable.Select(id => ViewBuilder.Card(State, id, ctx.Controller)).ToList(), 0, revealable.Count, CardChoicePurpose.Keep));
                Require(shown.Distinct().Count() == shown.Count && shown.All(revealable.Contains), "Reveal cards from among the listed ones.");
                if (shown.Count == 0) break;
                Emit(new CardsRevealed(ctx.Controller, shown.ToList()));
                ctx.Results.Found.AddRange(shown);
                break;
            }
            case RevealHandOrTopPut rht:
            {
                var revealer = State.GetPlayer(ctx.Controller);
                var options = revealer.Hand.ToList();
                if (revealer.Library.Count > 0) options.Add(revealer.Library[0]);
                if (options.Count == 0) break;
                var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                    "Reveal a card from your hand or the top card of your library", ctx.Source.Id,
                    options.Select(id => ViewBuilder.Card(State, id, ctx.Controller, reveal: true)).ToList(), 1, 1, CardChoicePurpose.ToBattlefield));
                Require(pick.Count == 1 && options.Contains(pick[0]), "Reveal one of the listed cards.");
                Emit(new CardsRevealed(ctx.Controller, new[] { pick[0] }));
                if (Matches(rht.Filter with { Controller = ControllerFilter.Any }, State.GetCard(pick[0]), ctx.Controller, ctx.Source, ctx.Controller))
                {
                    await MoveCardAsync(pick[0], Zone.Battlefield, controller: ctx.Controller);
                    ctx.Results.Entered.Add(pick[0]);
                }
                break;
            }
            case DestroyAllButChosen dab:
            {
                var all = State.Battlefield.Select(State.GetCard).Where(c => Matches(dab.Filter with { Controller = ControllerFilter.Any }, c, c.Controller, ctx.Source, ctx.Controller)).ToList();
                var keep = all.Count == 0 ? Array.Empty<CardId>() : await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller),
                    new CardChoiceRequest($"Choose up to {dab.Keep} to keep", ctx.Source.Id, all.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), 0, Math.Min(dab.Keep, all.Count), CardChoicePurpose.Keep));
                await DestroyTogetherAsync(all.Where(c => !keep.Contains(c.Id)).ToList(), ctx);
                break;
            }
            case HandToBottom hb:
            {
                var who = ctx.Controller;
                var hand = State.GetPlayer(who).Hand.ToList();
                if (hb.AnyNumber)
                {
                    if (hand.Count == 0) break;
                    var any = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest("Put any number of cards from your hand on the bottom of your library", ctx.Source.Id,
                        hand.Select(id => ViewBuilder.Card(State, id, who)).ToList(), 0, hand.Count, CardChoicePurpose.ScryToBottom));
                    Require(any.Distinct().Count() == any.Count && any.All(hand.Contains), "Choose cards from your hand.");
                    foreach (var id in any)
                    {
                        await MoveCardAsync(id, Zone.Library, toBottom: true);
                        if (State.GetCard(id).Zone == Zone.Library) ctx.Results.PutIntoLibrary.Add(id);
                    }
                    PlacedInUnseenOrder(any, who);
                    break;
                }
                int n = Math.Min(hb.Count, hand.Count);
                if (n == 0) break;
                if (hb.Count == HandToBottom.WholeHand)
                {
                    var bottomed = (await OrderAsync(who, hand, "Choose the card to put on the bottom next", ctx.Source)).ToList();
                    foreach (var id in bottomed)
                    {
                        await MoveCardAsync(id, Zone.Library, toBottom: true);
                        if (State.GetCard(id).Zone == Zone.Library) ctx.Results.PutIntoLibrary.Add(id);
                    }
                    PlacedInUnseenOrder(bottomed, who);
                    break;
                }
                var pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest($"Put {n} card(s) from your hand on the bottom of your library", ctx.Source.Id,
                    hand.Select(id => ViewBuilder.Card(State, id, who)).ToList(), n, n, CardChoicePurpose.ScryToBottom));
                Require(pick.Count == n && pick.All(hand.Contains), "Choose cards from your hand.");
                foreach (var id in pick) await MoveCardAsync(id, Zone.Library, toBottom: true);
                PlacedInUnseenOrder(pick, who);
                break;
            }
            case TapAnyNumber ta:
            {
                var who = ctx.Controller;
                var options = State.PermanentsControlledBy(who).Where(c => !c.Tapped && Matches(ta.Filter with { Controller = ControllerFilter.Any }, c, who, ctx.Source, who)).ToList();
                if (options.Count == 0) break;
                var pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(ta.Max > 0 ? $"Tap up to {ta.Max}" : "Tap any number", ctx.Source.Id,
                    options.Select(c => ViewBuilder.Card(State, c.Id, who)).ToList(), 0, ta.Max > 0 ? Math.Min(ta.Max, options.Count) : options.Count, CardChoicePurpose.Sacrifice));
                Require(ta.Max == 0 || pick.Count <= ta.Max, $"Tap up to {ta.Max}.");
                foreach (var card in options.Where(c => pick.Contains(c.Id)))
                {
                    Tap(card);
                    ctx.Results.TappedPower += Math.Max(0, card.Power);
                    ctx.Results.Tapped++;
                }
                break;
            }
            case OpponentChooses oc:
            {
                var opponent = Enumerable.Range(0, ctx.Targets.Count - ctx.TargetOffset).Select(i => ctx.TargetAt(i)?.Player).FirstOrDefault(p => p is not null)
                               ?? await ChooseOpponentAsync(ctx.Controller, ctx.Source, "Choose an opponent");
                if (opponent is not { } chooser) break;
                bool yes = await ControllerOf(chooser).ChooseYesNoAsync(ViewFor(chooser), new YesNoRequest($"{ctx.Source.Name}: {oc.Prompt}", ctx.Source.Id));
                await ApplyAllAsync(yes ? oc.IfYes : oc.IfNo, ctx with { Trigger = new TriggerInfo(Player: chooser) });
                break;
            }
            case MayExileTriggeredSpellWithSource mayExile:
            {
                if (ctx.Trigger is { Subject: { } exileSpellId } exileAbout && State.GetCard(exileSpellId) is { Zone: Zone.Stack } exileSpell && exileSpell.Version == exileAbout.SubjectVersion)
                    State.ExileWithSourceOnResolution[(exileSpellId, exileSpell.Version)] = (ctx.Source.Id, ctx.SourceVersion ?? ctx.Source.Version, mayExile.Mandatory ? null : ctx.Controller);
                break;
            }
            case CastEncodedCopy ec:
            {
                if (State.GetCard(ec.Card) is not { Zone: Zone.Exile } encoded || encoded.Version != ec.Version) break;
                var single = ctx with { Results = new EffectResults() };
                single.Results.Found.Add(ec.Card);
                await ApplyAsync(new CastCopyOfExiled(new Subject(SubjectKind.Found)), single);
                break;
            }
            case CastCopyOfExiled { Times: { } times } repeated:
            {
                // The copies are made together and cast one at a time, in the order the player chooses; they are identical.
                int copies = Eval(times, ctx);
                for (int i = 0; i < copies; i++) await ApplyAsync(repeated with { Times = null }, ctx);
                break;
            }
            case CastCopyOfExiled cc when cc.What.Kind == SubjectKind.ExiledThisWay:
                // "For each card exiled this way, copy it, and you may cast the copy": in the order the player chooses.
                foreach (var id in await OrderAsync(ctx.Controller, ctx.Results.Exiled.Where(e => State.GetCard(e).Zone == Zone.Exile).ToList(), "Choose the next card to copy and cast", ctx.Source))
                {
                    var single = ctx with { Results = new EffectResults() };
                    single.Results.Found.Add(id);
                    await ApplyAsync(cc with { What = new Subject(SubjectKind.Found) }, single);
                }
                break;
            case CountDownDelayedSpell cd:
            {
                var delayed = cd.Delayed;
                var card = State.GetCard(delayed.Card);
                if (card.Zone != Zone.Exile || card.Version != delayed.Version) { State.DelayedSpells.Remove(delayed); break; } // rechecked on resolution (603.4)
                if (card.CounterCount(CounterKind.Delay) > 0) RemoveCountersFrom(card, CounterKind.Delay, 1);
                if (card.CounterCount(CounterKind.Delay) > 0) break;
                State.DelayedSpells.Remove(delayed);
                // Put onto the stack, not cast (no cast triggers, no costs), with the original spell's choices: modes, X, targets, kicker.
                await MoveCardAsync(card.Id, Zone.Stack, controller: delayed.Player);
                if (card.Zone != Zone.Stack) break;
                card.Kicked = delayed.Kicked;
                card.KickedWith = delayed.KickedWith;
                card.TimesKicked = delayed.TimesKicked;
                card.AdditionalCostPaid = delayed.AdditionalCostPaid;
                PushStack(delayed.Spell with { Card = card.Id, Controller = delayed.Player, Flashback = false, Id = 0 });
                Emit(new ChoiceMade(card.Id, $"{State.GetPlayer(delayed.Player).Name} puts {card.Name} onto the stack as a copy of the original spell") { Sentence = true });
                break;
            }
            case CopyEpicSpell ce:
                for (int i = ExtraSpellCopies(ctx.Controller); i >= 0; i--) await CopySpellAsync(ce.Epic.Spell, ctx.Controller, definition: ce.Epic.Definition);
                break;
            case CastParadigmCopy pc:
            {
                var id = new CardId(State.Cards.Keys.Max(k => k.Value) + 1);
                var copy = new Card(id, pc.Spell with { IsToken = true }, ctx.Controller) { Zone = Zone.Exile };
                State.Cards.Add(id, copy);
                State.GetPlayer(ctx.Controller).Exile.Add(id);
                if (HasLegalTargets(CastingTargets(copy.Definition), ctx.Controller, id)
                    && await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"Cast the copy of {copy.Name} without paying its mana cost?", id)))
                    await CastNowWithoutPayingAsync(State.GetPlayer(ctx.Controller), id);
                if (copy.Zone == Zone.Exile)
                {
                    State.GetPlayer(ctx.Controller).Exile.Remove(id); // an uncast copy ceases to exist (rule 707.10a)
                    copy.CeasedToExist = true;
                }
                break;
            }
            case ExileUntilGains eu:
            {
                var you = State.GetPlayer(ctx.Controller);
                while (you.Library.Count > 0)
                {
                    var top = you.Library[0];
                    await MoveCardAsync(top, Zone.Exile);
                    ctx.Results.Exiled.Add(top);
                    var exiled = State.GetCard(top);
                    if (exiled.Zone != Zone.Exile || !Matches(eu.Filter, exiled, exiled.Owner, ctx.Source, ctx.Controller)) continue;
                    ctx.Results.Found.Add(top);
                    foreach (var gained in eu.Abilities) exiled.ExileGrantedAbilities.Add((exiled.Version, gained));
                    break;
                }
                break;
            }
            case ChooseUnchosenNameCreateCopy:
            {
                var named = ctx.Source.Definition.NamedCards ?? Array.Empty<CardDefinition>();
                var left = named.Where(d => !ctx.Source.NamesChosen.Contains(d.Name)).ToList();
                if (left.Count == 0) break;
                int pick = await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller), new OptionRequest(
                    $"{ctx.Source.Name}: choose a card name that hasn't been chosen", ctx.Source.Id, left.Select(d => d.Name).ToList(), OptionKind.Other));
                Require(pick >= 0 && pick < left.Count, "Choose one of the names.");
                var chosen = left[pick];
                ctx.Source.NamesChosen.Add(chosen.Name);
                Emit(new ChoiceMade(ctx.Source.Id, chosen.Name));
                var id = new CardId(State.Cards.Keys.Max(k => k.Value) + 1);
                var copy = new Card(id, chosen with { IsToken = true }, ctx.Controller) { Zone = Zone.Exile };
                State.Cards.Add(id, copy);
                State.GetPlayer(ctx.Controller).Exile.Add(id);
                _miracleCost[id] = chosen.ManaCost; // "you still pay its costs"
                try
                {
                    if (!copy.Is(CardType.Land) && CanBeCastAnyFace(copy, ctx.Controller)
                        && await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"Cast the copy of {copy.Name}?", id)))
                        await CastSpellAsync(State.GetPlayer(ctx.Controller), id);
                }
                finally { _miracleCost.Remove(id); }
                if (copy.Zone == Zone.Exile)
                {
                    State.GetPlayer(ctx.Controller).Exile.Remove(id); // an uncast copy ceases to exist (rule 704.5e)
                    copy.CeasedToExist = true;
                }
                break;
            }
            case CastCopyOfExiled cc:
            {
                // "Create a copy of this card" from an ability of a card in exile: the card stays where it is.
                bool ownCard = cc.What.Kind == SubjectKind.Self && ctx.Source.Zone != Zone.Battlefield;
                var original = ownCard ? ctx.Source : cc is { InPlace: true, What.Kind: SubjectKind.Triggered } && ctx.Trigger?.Subject is { } copiedId ? State.GetCard(copiedId) : CardsFor(cc.What, ctx).FirstOrDefault() ?? (ctx.TargetAt(0)?.Card is { } tc ? State.GetCard(tc) : null);
                if (original is null || (!ownCard && !cc.InPlace && original.Zone == Zone.Battlefield)) break;
                if (!ownCard && !cc.InPlace && original.Zone != Zone.Exile) await MoveCardAsync(original.Id, Zone.Exile);
                var id = new CardId(State.Cards.Keys.Max(k => k.Value) + 1);
                var copy = new Card(id, (cc.InPlace ? original.PrintedDefinition : original.Definition) with { IsToken = true }, ctx.Controller) { Zone = Zone.Exile };
                State.Cards.Add(id, copy);
                State.GetPlayer(ctx.Controller).Exile.Add(id);
                if (cc.InPlace)
                {
                    _copyCostLess[id] = cc.CostLess;
                    try
                    {
                        if (!copy.Is(CardType.Land) && CanBeCastAnyFace(copy, ctx.Controller)
                            && await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"Cast the copy of {copy.Name}? (It costs {{{cc.CostLess}}} less.)", id)))
                            await CastSpellAsync(State.GetPlayer(ctx.Controller), id);
                    }
                    finally { _copyCostLess.Remove(id); }
                }
                else if ((cc.PayManaCost ? original.Definition.ManaCost : cc.Cost) is { } instead)
                {
                    // "You may cast the copy by paying [cost] rather than paying its mana cost."
                    _miracleCost[id] = instead;
                    try
                    {
                        if (CanBeCastAnyFace(copy, ctx.Controller)
                            && await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"Cast the copy of {copy.Name} by paying {instead}?", id)))
                            await CastSpellAsync(State.GetPlayer(ctx.Controller), id);
                    }
                    finally { _miracleCost.Remove(id); }
                }
                else if (cc.Must)
                {
                    if (!copy.Is(CardType.Land)) await CastFreeIfAbleAsync(State.GetPlayer(ctx.Controller), id, Zone.Exile);
                }
                else if (!copy.Is(CardType.Land) && HasLegalTargets(CastingTargets(copy.Definition), ctx.Controller, id)
                    && await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"Cast the copy of {copy.Name} without paying its mana cost?", id)))
                {
                    await CastNowWithoutPayingAsync(State.GetPlayer(ctx.Controller), id);
                }
                if (copy.Zone == Zone.Exile)
                {
                    State.GetPlayer(ctx.Controller).Exile.Remove(id); // an uncast copy ceases to exist (rule 704.5e)
                    copy.CeasedToExist = true;
                }
                break;
            }
            case Recruit rc:
                foreach (var player in PlayersFor(rc.Who, ctx).ToList())
                {
                    await DrawAsync(player);
                    var discarded = await DiscardAsync(player, 1, player);
                    ctx.Results.Discarded.AddRange(discarded);
                    if (!discarded.Any(id => !State.GetCard(id).Is(CardType.Land))) continue;
                    ctx.Results.Created.AddRange((await CreateTokenEventAsync(player, rc.Token, 1, false, ctx.Source)).Originals);
                }
                break;
            case AttachToRandomOtherOpponent:
            {
                if (!SourceOnBattlefield(ctx) || ctx.Source.AttachedPlayer is not { } enchanted) break;
                var others = State.OpponentsOf(ctx.Controller).Where(p => p != enchanted && !State.GetPlayer(p).HasLost).ToList();
                if (others.Count == 0) break; // no other opponent: it stays attached
                var next = others[Rng.Next(others.Count)];
                ctx.Source.AttachedPlayer = next;
                ctx.Source.Timestamp = 0; // a new timestamp as it becomes attached (rule 613.7e)
                Emit(new ChoiceMade(ctx.Source.Id, $"now enchanting {State.GetPlayer(next).Name} (chosen at random)"));
                break;
            }
            case Attach at:
            {
                var host = CardsFor(at.To, ctx).FirstOrDefault(c => c.Zone == Zone.Battlefield);
                if (at.To.Kind == SubjectKind.ChooseOne && at.To.Filter is { } hostFilter)
                {
                    // "Attach it to a creature you control": chosen as this happens.
                    var hosts = State.Battlefield.Select(State.GetCard).Where(c => Matches(hostFilter, c, c.Controller, ctx.Source, ctx.Controller)).ToList();
                    if (hosts.Count == 0) break;
                    var chosenHost = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest("Choose what to attach it to", ctx.Source.Id,
                        hosts.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), 1, 1, CardChoicePurpose.Keep));
                    Require(chosenHost.Count == 1 && hosts.Any(c => c.Id == chosenHost[0]), "Choose one of the listed permanents.");
                    host = State.GetCard(chosenHost[0]);
                }
                if (host is null) break;
                IEnumerable<Card> attaching = CardsFor(at.What, ctx);
                if (at.What.Kind == SubjectKind.ChooseOne && at.What.Filter is { } choose)
                {
                    var options = State.Battlefield.Select(State.GetCard)
                        .Where(c => c.Id != host.Id && Matches(choose, c, c.Controller, ctx.Source, ctx.Controller)).ToList();
                    if (options.Count == 0) break;
                    var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                        $"Choose what to attach to {host.Name} (or none)", ctx.Source.Id, options.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(),
                        0, 1, CardChoicePurpose.ToBattlefield));
                    attaching = options.Where(c => pick.Contains(c.Id));
                }
                foreach (var card in attaching.Where(c => c.Zone == Zone.Battlefield && c.Id != host.Id).ToList())
                {
                    // Only an Aura, Equipment or Fortification can become attached (rule 701.3a); Equipment only to creatures, an Aura only
                    // to what it can enchant (rule 701.3b).
                    if (!(card.HasSubtype("Equipment") || card.HasSubtype("Aura") || card.HasSubtype("Fortification"))) continue;
                    if (card.HasSubtype("Equipment") && !host.IsCreature) continue;
                    if (!MayBeAttachedTo(card, host)) continue;
                    if (card.Definition.EnchantTarget is { } enchant && !CanEnchant(card, enchant, host)) continue;
                    if (card.AttachedTo == host.Id) continue;
                    BecomeAttached(card, host.Id); await ChooseCopiedOnAttachAsync(card); // a new timestamp as it becomes attached (rule 613.7e)
                    ctx.Results.Attached++;
                    ctx.Results.AttachedCards.Add(card.Id);
                }
                break;
            }
            case TakeMilled tm:
            {
                var who = ctx.Controller;
                var eligible = (tm.FromGraveyardOf is { } graveOf ? PlayersFor(graveOf, ctx).SelectMany(p => State.GetPlayer(p).Graveyard).ToList() : ctx.Results.Milled.ToList()).Select(State.GetCard)
                    .Where(c => c.Zone == Zone.Graveyard && (tm.Filter is null || Matches(tm.Filter with { Controller = ControllerFilter.Any }, c, c.Owner, ctx.Source, who))).ToList();
                if (eligible.Count == 0) break;
                IReadOnlyList<CardId> taken = eligible.Select(c => c.Id).ToList();
                if (tm.Count >= 0)
                {
                    int max = Math.Min(tm.Count, eligible.Count);
                    taken = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(tm.ToTop ? $"Put up to {max} on top of your library" : tm.ToBattlefield ? $"Put up to {max} onto the battlefield" : $"Put up to {max} into your hand", ctx.Source.Id,
                        eligible.Select(c => ViewBuilder.Card(State, c.Id, who)).ToList(), tm.Required ? max : 0, max, tm.ToBattlefield ? CardChoicePurpose.ToBattlefield : CardChoicePurpose.ToHand));
                    if (tm.Required && taken.Count < max) taken = eligible.Take(max).Select(c => c.Id).ToList();
                    Require(taken.Count <= max && taken.Distinct().Count() == taken.Count && taken.All(id => eligible.Any(c => c.Id == id)), "Choose among the milled cards.");
                }
                if (tm.ToBattlefield)
                {
                    // Put onto the battlefield at the same time.
                    BeginSimultaneous();
                    foreach (var id in taken) await MoveCardAsync(id, Zone.Battlefield, controller: who, tapped: tm.Tapped);
                    EndSimultaneous();
                    break;
                }
                foreach (var id in taken)
                {
                    if (tm.ToTop) { await MoveCardAsync(id, Zone.Library); continue; } // the top: where a card put into a library goes
                    await MoveCardAsync(id, Zone.Hand);
                    if (State.GetCard(id).Zone == Zone.Hand) ctx.Results.Found.Add(id);
                }
                break;
            }
            case RemoveAllCounters rac:
                foreach (var card in CardsFor(rac.What, ctx).ToList())
                    foreach (var (kind, n) in card.Counters.Where(kv => kv.Value > 0 && (rac.Kind is not { } only || kv.Key == only)).ToList())
                    {
                        int before = card.CounterCount(kind);
                        RemoveCountersFrom(card, kind, n);
                        ctx.Results.CountersRemoved += before - card.CounterCount(kind); // "draw a card for each counter removed this way"
                    }
                foreach (var player in PlayersFor(rac.What, ctx).Where(_ => IsPlayerSubject(rac.What)))
                {
                    var p = State.GetPlayer(player);
                    ctx.Results.CountersRemoved += p.Poison + p.Experience + p.Energy; // "for each counter removed this way"
                    p.Poison = 0;
                    p.Experience = 0;
                    p.EnergyPaidOrLostThisTurn += p.Energy;
                    p.Energy = 0;
                }
                break;
            case RevealTopPutOntoBattlefield rtp:
            {
                BeginEnteringTogether();
                foreach (var player in PlayersFor(rtp.Who, ctx).ToList())
                {
                    var library = State.GetPlayer(player).Library;
                    if (library.Count == 0) continue;
                    var top = library[0];
                    Emit(new CardsRevealed(player, new[] { top }));
                    if (Matches(rtp.Filter with { Controller = ControllerFilter.Any }, State.GetCard(top), player, ctx.Source, ctx.Controller))
                        await MoveCardAsync(top, Zone.Battlefield, controller: player);
                }
                EndEnteringTogether();
                break;
            }
            case RevealRandomFromHand rrfh:
                foreach (var player in PlayersFor(rrfh.Who, ctx).Distinct().ToList())
                    if (State.GetPlayer(player).Hand is { Count: > 0 } randomHand && randomHand[Rng.Next(randomHand.Count)] is var randomCard)
                    {
                        Emit(new CardsRevealed(player, new[] { randomCard }));
                        ctx.Results.Found.Add(randomCard);
                    }
                break;
            case RevealTopLoseOthersManaValue rtlo:
            {
                var players = PlayersFor(rtlo.Who, ctx).Distinct().ToList();
                var revealed = new Dictionary<PlayerId, CardId>();
                foreach (var player in players)
                    if (State.GetPlayer(player).Library is { Count: > 0 } revealedLibrary && revealedLibrary[0] is var top)
                    {
                        revealed[player] = top;
                        Emit(new CardsRevealed(player, new[] { top }));
                    }
                // Each loses life equal to the mana value the other revealed (none if the other's library was empty).
                foreach (var player in players)
                {
                    int loss = players.Where(p => p != player && revealed.ContainsKey(p)).Sum(p => ManaValueOf(State.GetCard(revealed[p])));
                    if (loss > 0) ChangeLife(player, -loss);
                }
                foreach (var (_, card) in revealed) if (State.GetCard(card).Zone == Zone.Library) await MoveCardAsync(card, Zone.Hand);
                break;
            }
            case ExileLibraryAllButBottom elb:
                foreach (var player in PlayersFor(elb.Who, ctx).ToList())
                {
                    var library = State.GetPlayer(player).Library;
                    foreach (var id in library.Take(Math.Max(0, library.Count - elb.Keep)).ToList()) await MoveCardAsync(id, Zone.Exile, faceDown: elb.FaceDown);
                }
                break;
            case ExileUncastEntering eu:
                State.ExileUncastEntering.Add((eu.Filter, ctx.Controller, State.TurnNumber));
                break;
            case PreventCounters pc:
                // The ban holds while this permanent stays on the battlefield (rule 611.2b: it applies to what it was about as it began).
                foreach (var card in CardsFor(pc.What, ctx).ToList())
                    State.CounterBans.Add((card.Id, card.Version, null, ctx.Source.Id, ctx.Source.Version));
                foreach (var player in PlayersFor(pc.What, ctx).Where(_ => IsPlayerSubject(pc.What)))
                    State.CounterBans.Add((null, 0, player, ctx.Source.Id, ctx.Source.Version));
                break;
            case Blink bl:
            {
                var blinked = new List<Card>();
                foreach (var card in CardsFor(bl.What, ctx).Where(c => c.Zone == Zone.Battlefield && (bl.What.Kind != SubjectKind.Self || IsSourceObject(ctx)))
                             .Concat(bl.And is { } also ? CardsFor(also, ctx).Where(c => c.Zone == Zone.Battlefield) : Enumerable.Empty<Card>()).DistinctBy(c => c.Id).ToList())
                {
                    await MoveCardAsync(card.Id, Zone.Exile);
                    // A merged permanent is found as each of its cards (rule 731.3c); a token doesn't return.
                    if (card.Zone == Zone.Exile) blinked.AddRange(FoundWith(card, card.Version).Where(c => c.Zone == Zone.Exile && !c.PrintedDefinition.IsToken).ToList());
                }
                PlayerId? newController = bl.UnderAnOpponentsControl && blinked.Count > 0 && State.OpponentsOf(ctx.Controller).Any()
                    ? await ChooseOpponentAsync(ctx.Controller, ctx.Source, "Choose the opponent who gets control of it") ?? State.OpponentsOf(ctx.Controller).First()
                    : null;
                BeginEnteringTogether();
                foreach (var card in blinked)
                {
                    if (bl.Transformed && !card.IsDoubleFaced) continue;
                    if (bl.FaceDown) _enteringFaceDown = card.Id;
                    try
                    {
                        await MoveCardAsync(card.Id, Zone.Battlefield, controller: newController ?? (bl.UnderYourControl ? ctx.Controller : card.Owner), tapped: bl.Tapped, transformed: bl.Transformed,
                            withCounters: bl.EnterCounters > 0 ? new[] { (CounterKind.PlusOnePlusOne, bl.EnterCounters) } : null);
                    }
                    finally { if (bl.FaceDown) _enteringFaceDown = null; }
                    if (card.Zone == Zone.Battlefield) ctx.Results.Entered.Add(card.Id); // "if it entered under your control"
                    if (bl.Attacking && card.Zone == Zone.Battlefield) await PutIntoCombatAttackingAsync(card, ctx, triggeredPlayer: false);
                }
                EndEnteringTogether();
                break;
            }
            case ShuffleIntoLibrary sil:
                foreach (var card in (sil.What.Kind == SubjectKind.Self ? (ctx.Source.Zone != Zone.Library && IsSourceObject(ctx) ? new[] { ctx.Source } : Array.Empty<Card>()) : CardsFor(sil.What, ctx)).ToList())
                {
                    _shuffledAfterMove = true; // the cards of a merged permanent needn't be arranged
                    try { await MoveCardAsync(card.Id, Zone.Library); }
                    finally { _shuffledAfterMove = false; }
                    Shuffle(State.GetPlayer(card.Owner));
                }
                break;
            case AdditionalLandThisTurn extraLands:
                State.GetPlayer(ctx.Controller).ExtraLandsThisTurn += Math.Max(0, Eval(extraLands.Count, ctx));
                break;
            case YourLandsEnterTappedThisTurn:
                State.GetPlayer(ctx.Controller).LandsEnterTappedTurn = State.TurnNumber;
                break;
            case UnattachFromYourCreature uy:
            {
                var worn = State.Battlefield.Select(State.GetCard).Where(e => e.HasSubtype("Equipment") && e.AttachedTo is { } host
                    && State.GetCard(host) is { Zone: Zone.Battlefield, IsCreature: true } wearer && wearer.Controller == ctx.Controller).ToList();
                if (worn.Count == 0) break;
                var loose = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(uy.Prompt, ctx.Source.Id,
                    worn.Select(e => ViewBuilder.Card(State, e.Id, ctx.Controller)).ToList(), 0, 1, CardChoicePurpose.Keep));
                Require(loose.Count <= 1 && loose.All(id => worn.Any(e => e.Id == id)), "Choose one of the listed Equipment.");
                if (loose.Count == 0) break;
                var gear = State.GetCard(loose[0]);
                var formerHost = gear.AttachedTo!.Value;
                NoteUnattached(gear);
                gear.AttachedTo = null;
                Emit(new ChoiceMade(gear.Id, "unattached"));
                RecomputeContinuousEffects();
                ctx.Results.Found.Clear();
                ctx.Results.Found.Add(formerHost);
                await ApplyAllAsync(uy.Effects, ctx);
                break;
            }
            case WarpWorld warp:
            {
                var players = warp.YoursPermanentsThenAuras ? new List<PlayerId> { ctx.Controller } : State.ApnapOrder().ToList();
                var owned = players.ToDictionary(p => p, p => State.Battlefield.Where(b => State.GetCard(b).Owner == p).ToList());
                // Each player shuffles all permanents they own into their library (at the same time; tokens cease to exist).
                var leaving = owned.Values.SelectMany(x => x).ToList();
                await PlanMovesAsync(leaving, Zone.Library);
                BeginSimultaneous();
                foreach (var id in leaving)
                    if (State.GetCard(id).Zone == Zone.Battlefield) await MoveCardAsync(id, Zone.Library);
                EndSimultaneous();
                foreach (var p in players) Shuffle(State.GetPlayer(p));
                // ... then reveals that many cards from the top of their library.
                var revealed = players.ToDictionary(p => p, p => State.GetPlayer(p).Library.Take(owned[p].Count).ToList());
                foreach (var p in players.Where(p => revealed[p].Count > 0)) Emit(new CardsRevealed(p, revealed[p]));
                // Artifact, creature and land cards onto the battlefield, then (another event) enchantment cards.
                // Or: all non-Aura permanent cards, then the Aura cards.
                const CardType permanentTypes = CardType.Artifact | CardType.Creature | CardType.Land | CardType.Enchantment | CardType.Planeswalker | CardType.Battle;
                var batches = warp.YoursPermanentsThenAuras
                    ? new Func<Card, bool>[] { c => c.Is(permanentTypes) && !c.HasSubtype("Aura"), c => c.Is(CardType.Enchantment) && c.HasSubtype("Aura") }
                    : new Func<Card, bool>[] { c => c.Is(CardType.Artifact | CardType.Creature | CardType.Land), c => c.Is(CardType.Enchantment) };
                foreach (var batch in batches)
                {
                    BeginEnteringTogether();
                    foreach (var p in players)
                        foreach (var id in revealed[p].Where(id => State.GetCard(id) is { Zone: Zone.Library } c && batch(c)).ToList())
                            await MoveCardAsync(id, Zone.Battlefield, controller: p);
                    EndEnteringTogether();
                }
                // The rest on the bottom of their library, in an order their owner chooses (rule 401.4).
                foreach (var p in players)
                {
                    var library = State.GetPlayer(p).Library;
                    var rest = revealed[p].Where(library.Contains).ToList();
                    if (warp.YoursPermanentsThenAuras) Rng.Shuffle(rest); // "in a random order"
                    var ordered = warp.YoursPermanentsThenAuras ? rest
                        : await OrderAsync(p, rest, "Choose the next card for the bottom of your library (first goes deepest)", ctx.Source);
                    foreach (var id in ordered) { library.Remove(id); library.Add(id); }
                    PlacedInUnseenOrder(ordered, warp.YoursPermanentsThenAuras ? null : p);
                }
                break;
            }
            case RebuildLibraryFromExile rb:
            {
                var player = State.GetPlayer(ctx.Controller);
                var faceUp = player.Exile.Select(State.GetCard).Where(c => !c.FaceDown && c.Owner == ctx.Controller).ToList();
                IReadOnlyList<CardId> chosen = Array.Empty<CardId>();
                if (faceUp.Count > 0)
                {
                    chosen = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                        $"{ctx.Source.Name}: choose up to {rb.Count} face-up exiled cards you own to put on top of your library", ctx.Source.Id,
                        faceUp.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), 0, Math.Min(rb.Count, faceUp.Count), CardChoicePurpose.ToHand));
                    Require(chosen.Count <= rb.Count && chosen.Distinct().Count() == chosen.Count && chosen.All(id => faceUp.Any(c => c.Id == id)),
                        $"Choose up to {rb.Count} of your face-up exiled cards.");
                }
                var picked = chosen.Select(id => (Id: id, State.GetCard(id).Version)).ToList();
                // Exile all the cards from your library ...
                BeginSimultaneous();
                foreach (var id in player.Library.ToList()) await MoveCardAsync(id, Zone.Exile);
                EndSimultaneous();
                // ... then put the chosen cards on top of your library, in the order you choose.
                var stillExiled = picked.Where(x => State.GetCard(x.Id) is { Zone: Zone.Exile } c && c.Version == x.Version).Select(x => x.Id).ToList();
                var ordered = await OrderAsync(ctx.Controller, stillExiled, "Choose the card to put on top of your library next", ctx.Source);
                foreach (var id in ordered.Reverse()) await MoveCardAsync(id, Zone.Library);
                PlacedInUnseenOrder(ordered, ctx.Controller);
                break;
            }
            case ExileGraveyardAndNamesakes en:
                foreach (var p in PlayersFor(en.Who, ctx).ToList())
                {
                    var player = State.GetPlayer(p);
                    var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var exiling = player.Graveyard.Select(State.GetCard)
                        .Where(c => en.Filter is not { } f || Matches(f with { Controller = ControllerFilter.Any }, c, c.Owner, ctx.Source, ctx.Controller)).ToList();
                    BeginSimultaneous();
                    foreach (var card in exiling)
                    {
                        await MoveCardAsync(card.Id, Zone.Exile);
                        if (card.Zone != Zone.Exile) continue;
                        ctx.Results.Exiled.Add(card.Id);
                        names.Add(card.Name);
                    }
                    EndSimultaneous();
                    // Searching a hidden zone for cards with a stated quality: the searcher may find fewer than all (rule 701.19b).
                    bool canSearch = await BeginSearchAsync(ctx.Controller, player, ctx.Source.Id);
                    var namesakes = (canSearch ? SearchedCards(player) : new List<CardId>()).Where(id => names.Contains(State.GetCard(id).Name)).ToList();
                    if (namesakes.Count > 0)
                    {
                        var found = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                            $"{ctx.Source.Name}: exile the cards from {player.Name}'s library with those names (you may leave some)", ctx.Source.Id,
                            namesakes.Select(id => ViewBuilder.Card(State, id, ctx.Controller, reveal: true)).ToList(), 0, namesakes.Count, CardChoicePurpose.Keep));
                        Require(found.Distinct().Count() == found.Count && found.All(namesakes.Contains), "Choose among the cards with those names.");
                        BeginSimultaneous();
                        foreach (var id in found)
                        {
                            await MoveCardAsync(id, Zone.Exile);
                            if (State.GetCard(id).Zone == Zone.Exile) ctx.Results.Exiled.Add(id);
                        }
                        EndSimultaneous();
                    }
                    Shuffle(player);
                }
                break;
            case SearchThenNameCard sn:
                foreach (var p in PlayersFor(sn.Whose, ctx).ToList())
                {
                    var player = State.GetPlayer(p);
                    // Search that player's library for a card: with no stated quality, one is found if there is any (rule 701.19b).
                    bool canSearch = await BeginSearchAsync(ctx.Controller, player, ctx.Source.Id);
                    CardId? found = null;
                    if (canSearch && SearchedCards(player).Count > 0)
                    {
                        var options = SearchedCards(player).Select(id => ViewBuilder.Card(State, id, ctx.Controller, reveal: true)).ToList();
                        var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                            $"{ctx.Source.Name}: search {player.Name}'s library for a card", ctx.Source.Id, options, 1, 1, CardChoicePurpose.ToBattlefield));
                        Require(pick.Count == 1 && options.Any(o => o.Id == pick[0]), "Choose one card from the library.");
                        found = pick[0];
                    }
                    // Then that player chooses a card name, without knowing which card was found.
                    var named = await ChooseCardNameAsync(p, ctx.Source.Id, $"{ctx.Source.Name}: choose a card name");
                    if (named is not null) Emit(new ChoiceMade(ctx.Source.Id, $"{player.Name} names {named}"));
                    if (found is { } card && State.GetCard(card) is { Zone: Zone.Library } foundCard
                        && Matches(sn.Filter with { Controller = ControllerFilter.Any }, foundCard, p, ctx.Source, ctx.Controller)
                        && !string.Equals(foundCard.Name, named, StringComparison.OrdinalIgnoreCase)
                        && await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"Put {foundCard.Name} onto the battlefield under your control?", card)))
                    {
                        BeginEnteringTogether();
                        await MoveCardAsync(card, Zone.Battlefield, controller: ctx.Controller);
                        EndEnteringTogether();
                    }
                    Shuffle(player);
                }
                break;
            case PlayTopFreeOrExile playTop:
            {
                var player = State.GetPlayer(ctx.Controller);
                if (player.Library.Count == 0) break;
                var top = State.GetCard(player.Library[0]);
                if (!playTop.StaysOnTop) Emit(new CardsRevealed(ctx.Controller, new[] { top.Id }));
                bool played = false;
                if (top.Is(CardType.Land))
                {
                    // Playing a land this way is the player's land play: only during their turn, with one left (rules 305.2, 305.3).
                    if (State.ActivePlayer == ctx.Controller && player.LandsPlayedThisTurn < LandsAllowed(ctx.Controller)
                        && await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"Play {top.Name}?", top.Id)))
                    {
                        player.LandsPlayedThisTurn++;
                        player.PlayedOrCastNotFromHandThisTurn = true;
                        await MovePlayedLandAsync(top.Id, ctx.Controller);
                        Emit(new LandPlayed(ctx.Controller, top.Id));
                        played = true;
                    }
                }
                else if (HasLegalTargets(CastingTargets(top.Definition), ctx.Controller, top.Id) && !SpellsForbidden(ctx.Controller)
                         && await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"Cast {top.Name} without paying its mana cost?", top.Id)))
                    played = await CastNowWithoutPayingAsync(player, top.Id);
                // "If you don't, exile it."
                if (!played && !playTop.StaysOnTop && top.Zone == Zone.Library) await MoveCardAsync(top.Id, Zone.Exile);
                break;
            }
            case ShuffleLibrary sh:
                foreach (var player in PlayersFor(sh.Who, ctx).ToList()) Shuffle(State.GetPlayer(player));
                break;
            case EachPlayerDiscardsHandDrawsOneFewer:
            {
                var discardedBy = new Dictionary<PlayerId, int>();
                foreach (var who in State.ApnapOrder().ToList())
                {
                    int count = 0;
                    foreach (var id in State.GetPlayer(who).Hand.ToList())
                    {
                        await DiscardCardAsync(who, id, ctx.Controller, byEffect: true);
                        ctx.Results.Discarded.Add(id);
                        count++;
                    }
                    discardedBy[who] = count;
                }
                foreach (var who in State.ApnapOrder().ToList())
                    if (discardedBy.TryGetValue(who, out int n) && n > 1) await DrawAsync(who, n - 1);
                break;
            }
            case SkipCombatPhasesNextTurn skip:
                foreach (var who in PlayersFor(skip.Who, ctx).ToList()) State.GetPlayer(who).SkipCombatsNextTurn = true;
                break;
            case OpponentsCastOnlyFromHandUntilYourNextTurn:
                foreach (var opponent in State.OpponentsOf(ctx.Controller).ToList()) State.CastOnlyFromHand.Add((opponent, ctx.Controller));
                break;
            case ChooseLinkedExiledCard cle:
            {
                var source = ctx.Source;
                if (source.Zone != Zone.Battlefield) break;
                var options = State.Cards.Values.Where(c => c.Zone == Zone.Exile && c.ExiledWith is { } w && w.Source == source.Id && w.Version == source.Version
                                                            && Matches(cle.Filter with { Controller = ControllerFilter.Any }, c, c.Owner, source, ctx.Controller)).ToList();
                if (options.Count == 0) break;
                var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest($"{source.Name}: choose a card exiled with it", source.Id,
                    options.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), 1, 1, CardChoicePurpose.Keep));
                var chosen = pick.FirstOrDefault(id => options.Any(o => o.Id == id));
                if (chosen == default) chosen = options[0].Id;
                source.ChosenLinkedCard = chosen;
                Emit(new CardsRevealed(ctx.Controller, new[] { chosen }));
                break;
            }
            case KeepRedManaThisTurn:
                State.GetPlayer(ctx.Controller).KeepRedManaTurn = State.TurnNumber;
                break;
            case AnyPlayerMayPay apm:
                foreach (var payer in State.ApnapOrder().ToList())
                {
                    if (!CanPayEffectCost(payer, apm.Cost, ctx.Source.Id)) continue;
                    if (!await ControllerOf(payer).ChooseYesNoAsync(ViewFor(payer), new YesNoRequest($"{ctx.Source.Name}: {DescribeCost(apm.Cost)}?", ctx.Source.Id))) continue;
                    await PayEffectCostAsync(payer, apm.Cost, ctx.Source.Id, causedBy: ctx.Controller);
                    Emit(new ChoiceMade(ctx.Source.Id, $"{State.GetPlayer(payer).Name} pays: {DescribeCost(apm.Cost)}"));
                    await ApplyAllAsync(apm.Effects, ctx);
                    break;
                }
                break;
            case AnyPlayerMayTakeDamage apt:
            {
                bool taken = false;
                foreach (var asked in State.ApnapOrder().ToList())
                {
                    if (!await ControllerOf(asked).ChooseYesNoAsync(ViewFor(asked), new YesNoRequest($"{ctx.Source.Name}: have it deal {apt.Amount} damage to you?", ctx.Source.Id))) continue;
                    Emit(new ChoiceMade(ctx.Source.Id, $"{State.GetPlayer(asked).Name} takes {apt.Amount} damage"));
                    await DealDamageAsync(ctx.Source, null, asked, apt.Amount);
                    taken = true; // accepting is what counts, even if the damage is prevented
                    break;
                }
                if (!taken) await ApplyAllAsync(apt.IfNoOne, ctx);
                break;
            }
            case SacrificeUnlessPaysManaCost sup:
                foreach (var card in CardsFor(sup.What, ctx).Where(c => c.Zone == Zone.Battlefield && c.Controller == ctx.Controller).ToList())
                {
                    var price = card.Definition.ManaCost.WithX(0).MinusGeneric(sup.ReducedBy);
                    // An object with no mana cost has a cost that can't be paid (rule 118.6).
                    bool can = !card.Definition.NoManaCost && (price.ManaValue == 0 || Payable(ctx.Controller, price, null));
                    if (can && await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"Pay {price} so {card.Name} isn't sacrificed?", card.Id))
                        && (price.ManaValue == 0 || await PayManaAsync(State.GetPlayer(ctx.Controller), ctx.Source.Id, price, null))) continue;
                    await SacrificePermanentAsync(card.Id);
                    ctx.Results.Sacrificed.Add(card.Id);
                    ctx.Results.YouSacrificed = true;
                }
                break;
            case RedirectDamageFromThisTurn rdf:
                if (CardsFor(rdf.To, ctx).FirstOrDefault(c => c.Zone == Zone.Battlefield) is { } receiver)
                    foreach (var from in CardsFor(rdf.From, ctx).Where(c => c.Zone == Zone.Battlefield && c.Id != receiver.Id).ToList())
                        State.DamageMovedThisTurn.Add((from.Id, from.Version, receiver.Id, receiver.Version));
                break;
            case RememberPlayer remember:
                if (SourceOnBattlefield(ctx) && PlayersFor(remember.Who, ctx).Cast<PlayerId?>().FirstOrDefault() is { } remembered) ctx.Source.ChosenPlayer = remembered;
                break;
            case NextDrawThisTurnInstead ndi:
                State.NextDrawShields.Add(new DrawShield(ctx.Controller, ctx.Source.Id, State.TurnNumber, ndi.Effects, ctx.Targets.ToList(), ndi.Text));
                break;
            case CantCastNoncreatureUntilYourNextTurn ccn:
                foreach (var restricted in PlayersFor(ccn.Who, ctx)) State.NoncreatureForbiddenUntilYourNextTurn.Add((ctx.Controller, restricted));
                break;
            case OpponentSpellsCostMoreUntilYourNextTurn osc:
                State.OpponentSpellTaxesUntilYourNextTurn.Add((ctx.Controller, osc.Spells, osc.Amount));
                break;
            case OpponentsCantCastSpellsThisTurn oc:
                foreach (var opponent in (oc.Who is { } ocWho ? PlayersFor(ocWho, ctx) : State.OpponentsOf(ctx.Controller)).ToList())
                    (oc.NoncreatureOnly ? State.NoncreatureSpellsForbiddenFor : State.SpellsForbiddenFor).Add((opponent, State.TurnNumber));
                break;
            case YouCantCastSpellsUntilYourNextTurn:
                State.GetPlayer(ctx.Controller).CantCastSpellsUntilNextTurn = true;
                break;
            case AddOrRemoveEachCounterKind aor:
                foreach (var card in CardsFor(aor.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                    foreach (var kind in card.Counters.Where(k => k.Value > 0).Select(k => k.Key).ToList())
                    {
                        // The kinds on it as the effect begins; each is a choice of its own.
                        int add = await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller), new OptionRequest(
                            $"{ctx.Source.Name}: {CounterName(kind)} counters on {card.Name}", ctx.Source.Id,
                            new[] { $"Put another {CounterName(kind)} counter on it", $"Remove a {CounterName(kind)} counter from it" }, OptionKind.Other));
                        if (add == 0) PutCounters(card, kind, 1, ctx.Controller);
                        else RemoveCountersFrom(card, kind, 1);
                    }
                break;
            case NextEnchantmentCreaturesEnterWithCounters necc:
                State.NextEnchantmentCreaturesEnterWithCounters.Add((ctx.Controller, State.TurnNumber, necc.Counters));
                break;
            case OpponentsCantCastSameManaValueUntilYourNextTurn:
            {
                if (ctx.Trigger?.Subject is not { } castSpell) break;
                // The spell's mana value on the stack ({X} counts as the X chosen).
                var spellCard = State.GetCard(castSpell);
                int bannedValue = ManaValueOf(spellCard);
                foreach (var opponent in State.OpponentsOf(ctx.Controller).ToList())
                    State.ManaValuesForbiddenUntilYourNextTurn.Add((ctx.Controller, opponent, bannedValue));
                Emit(new ChoiceMade(ctx.Source.Id, $"Opponents can't cast spells with mana value {bannedValue} until {State.GetPlayer(ctx.Controller).Name}'s next turn"));
                break;
            }
            case YouCantCastSpellsThisTurn:
                State.SpellsForbiddenFor.Add((ctx.Controller, State.TurnNumber));
                break;
            case NoSpellsThisTurn:
                State.SpellsForbiddenTurn = State.TurnNumber;
                break;
            case RotateNonlandControl:
            {
                // Turn order goes to the left, so "left" is the next player in turn order.
                var directions = new[] { "Left", "Right" };
                int dir = await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller),
                    new OptionRequest($"{ctx.Source.Name}: choose left or right", ctx.Source.Id, directions, OptionKind.Other));
                Require(dir is 0 or 1, "Choose left or right.");
                Emit(new ChoiceMade(ctx.Source.Id, directions[dir]));
                var seats = State.LivingPlayers.Select(p => p.Id).ToList();
                if (seats.Count < 2) break;
                var moves = new List<(Card Card, PlayerId To)>();
                for (int i = 0; i < seats.Count; i++)
                {
                    var next = seats[(i + (dir == 0 ? 1 : seats.Count - 1)) % seats.Count];
                    moves.AddRange(State.PermanentsControlledBy(next).Where(c => !c.Is(CardType.Land) && c.Id != ctx.Source.Id).Select(c => (c, seats[i])));
                }
                long stamp = NewTimestamp();
                foreach (var (card, to) in moves)
                    State.ControlEffects.Add(new ControlEffect(card.Id, card.Version, to, stamp) { MadeOnTurn = State.TurnNumber });
                RecomputeContinuousEffects();
                break;
            }
            case ExchangeControl ex:
            {
                var first = CardsFor(ex.First, ctx).FirstOrDefault();
                var second = CardsFor(ex.Second, ctx).FirstOrDefault();
                // Both must still be there, or nothing happens (rule 701.12b).
                if (first is null || second is null || first.Controller == second.Controller) break;
                var (a, b) = (first.Controller, second.Controller);
                long stamp = NewTimestamp();
                State.ControlEffects.Add(new ControlEffect(first.Id, first.Version, b, stamp) { MadeOnTurn = State.TurnNumber });
                State.ControlEffects.Add(new ControlEffect(second.Id, second.Version, a, stamp) { MadeOnTurn = State.TurnNumber });
                RecomputeContinuousEffects();
                // "If you do": what the controller now controls through the exchange ("that creature").
                foreach (var gained in new[] { first, second }.Where(c => c.Controller == ctx.Controller && c.Zone == Zone.Battlefield))
                    ctx.Results.ControlGained.Add(gained.Id);
                break;
            }
            case AtNextUpkeep nu:
            {
                var nuAbout = nu.Player is { } delayedAbout ? PlayersFor(delayedAbout, ctx).Cast<PlayerId?>().FirstOrDefault() : null;
                if (nu.Theirs && nuAbout is null) break;
                (nu.EndStep ? State.AtNextEndStepTriggers : State.AtNextUpkeep).Add(new DelayedTrigger(ctx.Source.Id, nu.Ability, ctx.Controller, nu.Amount is { } nuAmount ? Eval(nuAmount, ctx) : 0)
                {
                    OnlyAtUpkeepOf = nu.Theirs ? nuAbout : nu.Yours ? ctx.Controller : null, SourceVersion = ExpectedSourceVersion(ctx),
                    About = nuAbout, AvoidCost = nu.UnlessPaid,
                    AboutCard = nu.AboutCard is { } aboutCardSubject && CardsFor(aboutCardSubject, ctx).FirstOrDefault() is { } aboutCard ? (aboutCard.Id, aboutCard.Version) : null,
                    SourceTransforms = ctx.Source.TransformCount,
                    AboutBatch = nu.AboutAll is { } aboutAll ? CardsFor(aboutAll, ctx).Distinct().Select(c => (c.Id, c.Version)).ToList() : null,
                });
                break;
            }
            case EachPlayerChoosesTypeReanimate:
            {
                var chosenTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var chooser in State.ApnapOrder().ToList())
                {
                    var options = CreatureTypeOptions(chooser);
                    int i = await ControllerOf(chooser).ChooseOptionAsync(ViewFor(chooser),
                        new OptionRequest($"{ctx.Source.Name}: choose a creature type", ctx.Source.Id, options, OptionKind.CreatureType));
                    Require(i >= 0 && i < options.Count, "Choose one of the creature types.");
                    chosenTypes.Add(options[i]);
                    Emit(new ChoiceMade(ctx.Source.Id, $"{State.GetPlayer(chooser).Name} chose {options[i]}"));
                }
                BeginEnteringTogether();
                foreach (var owner in State.ApnapOrder().ToList())
                    foreach (var card in State.GetPlayer(owner).Graveyard.Select(State.GetCard)
                                 .Where(c => c.IsCreature && chosenTypes.Any(c.HasSubtype)).ToList())
                        await MoveCardAsync(card.Id, Zone.Battlefield, controller: owner);
                EndEnteringTogether();
                break;
            }
            case ChooseCreatureType chooseType:
            {
                var types = chooseType.Options ?? CreatureTypeOptions(ctx.Controller);
                int i = await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller), new OptionRequest(
                    $"{ctx.Source.Name}: {(chooseType.Secret ? "secretly " : "")}choose a creature type", ctx.Source.Id, types, chooseType.Options is null ? OptionKind.CreatureType : OptionKind.Other));
                Require(i >= 0 && i < types.Count, "Choose one of the creature types.");
                ctx.Source.ChosenType = types[i];
                ctx.Source.ChosenTypeSecret = chooseType.Secret;
                Emit(new ChoiceMade(ctx.Source.Id, chooseType.Secret ? "chose a creature type secretly" : types[i]));
                break;
            }
            case RevealChosenType:
            {
                var chosen = ctx.Source.ChosenType ?? ctx.Source.LastKnownInfo?.ChosenType;
                ctx.Source.ChosenTypeSecret = false;
                if (chosen is not null) Emit(new ChoiceMade(ctx.Source.Id, $"revealed the chosen creature type: {chosen}"));
                break;
            }
            case RevealTopPutRandom rr:
            {
                var player = State.GetPlayer(ctx.Controller);
                var top = player.Library.Take(rr.Count).ToList();
                if (top.Count == 0) break;
                Emit(new CardsRevealed(ctx.Controller, top));
                var hits = top.Where(id => Matches(rr.Filter with { Controller = ControllerFilter.Any }, State.GetCard(id), ctx.Controller, ctx.Source, ctx.Controller)).ToList();
                CardId? picked = hits.Count > 0 ? hits[Rng.Next(hits.Count)] : null;
                if (picked is { } chosen) await MoveCardAsync(chosen, rr.To, controller: ctx.Controller);
                var rest = top.Where(id => id != picked).ToList();
                Rng.Shuffle(rest);
                foreach (var id in rest) { player.Library.Remove(id); player.Library.Add(id); }
                PlacedInUnseenOrder(rest, null);
                break;
            }
            case SearchHandOrLibrary shl:
            {
                var who = ctx.Controller;
                var player = State.GetPlayer(who);
                var filter = shl.Filter with { Controller = ControllerFilter.Any };
                var searchHost = shl.AttachTo is { } hostSubject ? CardsFor(hostSubject, ctx).FirstOrDefault(c => c.Zone == Zone.Battlefield) : null;
                if (shl.AttachTo is not null && searchHost is null) break;
                // The library part only for a player who can search it (looked through as it's searched, rule 701.23a).
                bool canSearch = !CantSearch(who);
                if (canSearch) { LimitSearch(who, player); Look(who, SearchedCards(player)); await CastWhileSearchingAsync(who); }
                var options = (shl.AlsoGraveyard ? player.Graveyard.Concat(player.Hand) : player.Hand).Concat(canSearch ? SearchedCards(player) : new List<CardId>()).Select(State.GetCard).Where(c => Matches(filter, c, who, ctx.Source, who)
                        && (searchHost is null || c.Definition.EnchantTarget is not { } enchants || CanEnchant(c, enchants, searchHost)))
                    .Select(c => ViewBuilder.Card(State, c.Id, who, reveal: true)).ToList();
                if (options.Count > 0)
                {
                    var pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(shl.AlsoGraveyard ? "Search your graveyard, hand and library: choose a card" : "Search your hand and library: choose a card", ctx.Source.Id,
                        options, 0, 1, shl.To == Zone.Battlefield ? CardChoicePurpose.ToBattlefield : CardChoicePurpose.ToHand));
                    Require(pick.Count <= 1 && pick.All(id => options.Any(o => o.Id == id)), "Choose one of the matching cards.");
                    // "If you search your library this way, shuffle": not when the card comes from the hand.
                    bool fromHand = pick.Count == 1 && State.GetCard(pick[0]).Zone is Zone.Hand or Zone.Graveyard;
                    foreach (var id in pick) await MoveCardAsync(id, shl.To, controller: who, attachTo: searchHost?.Id);
                    if (fromHand) break;
                }
                if (!canSearch) break;
                SearchedOwnLibrary(who);
                Shuffle(player);
                break;
            }
            case AddManaInAnyCombination amc:
                for (int n = 0, total = Eval(amc.Count, ctx); n < total; n++)
                {
                    var allowed = amc.Types ?? new[] { ManaType.White, ManaType.Blue, ManaType.Black, ManaType.Red, ManaType.Green };
                    var names = allowed.Select(t => Array.IndexOf(new[] { ManaType.White, ManaType.Blue, ManaType.Black, ManaType.Red, ManaType.Green }, t) is >= 0 and var color ? ColorNames[color] : "Colorless").ToList();
                    int i = allowed.Count == 1 ? 0 : await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller),
                        new OptionRequest($"Choose the color of mana {n + 1} of {total}", ctx.Source.Id, names, OptionKind.Color));
                    Require(i >= 0 && i < allowed.Count, "Choose a color.");
                    var type = allowed[i];
                    var pool = State.GetPlayer(ctx.Controller).ManaPool;
                    if (amc.OnlyFor is { } only) pool.AddSpecial(new ManaUnit(type, ctx.Source.Id, only, amc.AbilitiesToo, ManaRider.None)
                    {
                        UntilEndOfTurn = amc.KeepThisTurn, FromTreasure = MadeByTreasure(ctx.Source),
                    });
                    else if (amc.KeepThisTurn) pool.AddUntilEndOfTurn(type);
                    else pool.Add(type);
                    Emit(new ManaAdded(ctx.Controller, type, ctx.Source.Id));
                }
                break;
            case Behold bh:
            {
                var who = ctx.Controller;
                var filter = bh.Filter with { Controller = ControllerFilter.Any };
                var options = State.PermanentsControlledBy(who).Where(c => Matches(filter, c, who, ctx.Source, who))
                    .Concat(State.GetPlayer(who).Hand.Select(State.GetCard).Where(c => Matches(filter, c, who, ctx.Source, who))).ToList();
                if (options.Count == 0) break;
                var pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest("Behold: choose one you control or reveal one from your hand (or none)", ctx.Source.Id,
                    options.Select(c => ViewBuilder.Card(State, c.Id, who)).ToList(), 0, 1, CardChoicePurpose.Keep));
                if (pick.Count != 1 || options.All(c => c.Id != pick[0])) break;
                if (State.GetCard(pick[0]).Zone == Zone.Hand) Emit(new CardsRevealed(who, pick.ToList()));
                await ApplyAllAsync(bh.Effects, ctx);
                break;
            }
            case CastFromGraveyardNow cg:
            {
                var who = ctx.Controller;
                var player = State.GetPlayer(who);
                int? budget = cg.TotalManaValueAtMost;
                for (int round = 0; round < Math.Max(1, cg.Count); round++)
                {
                int? maxValue = cg.MaxManaValue is { } mmv ? Eval(mmv, ctx) : null;
                // "With total mana value 6 or less": what the spells already cast this way leave.
                if (budget is { } left) maxValue = Math.Min(maxValue ?? int.MaxValue, left);
                IEnumerable<Card> pool = cg.Card is { } targeted ? CardsFor(targeted, ctx).Concat(ctx.ChosenAt(targeted.Index)?.Card is { } tc ? new[] { State.GetCard(tc) } : Array.Empty<Card>()).Distinct()
                    : cg.FromMilled ? ctx.Results.Milled.Select(State.GetCard)
                    : cg.FromExile ? player.Exile.Select(State.GetCard)
                    : (cg.Of is { } of ? PlayersFor(of, ctx) : new[] { who }).SelectMany(p => State.GetPlayer(p).Graveyard).Select(State.GetCard);
                if (cg.AlsoFromHand) pool = pool.Concat(player.Hand.Select(State.GetCard));
                var fromZone = cg.FromExile ? Zone.Exile : Zone.Graveyard;
                var permissions = cg.FromExile ? State.PlayableFromExile : State.PlayableFromGraveyard;
                var castable = pool
                    .Where(c => (c.Zone == fromZone || (cg.AlsoFromHand && c.Zone == Zone.Hand)) && CastableFaces(c, Fits).Count > 0)
                    .ToList();
                // A face of the card that's of the kind this effect lets a player cast, and castable with its permission.
                bool Fits(Card c) => !c.Is(CardType.Land) && Matches(cg.Filter with { Controller = ControllerFilter.Any }, c, c.Owner, ctx.Source, who)
                                     && (maxValue is null || c.ManaValue <= maxValue) && CastableWith(c);
                // Whether it could be cast with the permission this effect gives (tried, then taken back).
                bool CastableWith(Card c)
                {
                    var trial = new PlayableFromExile(c.Id, c.Version, who, State.TurnNumber) { AnyManaType = cg.AnyMana };
                    permissions.Add(trial);
                    bool free = cg.Free && _castFree.Add(c.Id);
                    try { return CanBeCast(c, who, flashExtra: false); }
                    finally
                    {
                        permissions.Remove(trial);
                        if (free) _castFree.Remove(c.Id);
                    }
                }
                if (castable.Count == 0) break;
                bool castThisRound = false;
                // "For each player, you may cast a card that player milled this way": one choice per owner, in turn order.
                foreach (var group in cg.PerPlayer ? State.ApnapOrder().Select(o => castable.Where(c => c.Owner == o).ToList()).Where(g => g.Count > 0).ToList() : new List<List<Card>> { castable })
                {
                var offered = group.Where(c => c.Zone == fromZone || (cg.AlsoFromHand && c.Zone == Zone.Hand)).ToList();
                if (offered.Count == 0) continue;
                var pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(cg.Free ? "You may cast a spell without paying its mana cost" : cg.FromExile ? "You may cast a spell from exile" : "You may cast a spell from your graveyard", ctx.Source.Id,
                    offered.Select(c => ViewBuilder.Card(State, c.Id, who)).ToList(), 0, 1, CardChoicePurpose.ToBattlefield));
                if (pick.Count != 1 || offered.All(c => c.Id != pick[0])) continue;
                var card = State.GetCard(pick[0]);
                var permission = new PlayableFromExile(card.Id, card.Version, who, State.TurnNumber) { AnyManaType = cg.AnyMana };
                permissions.Add(permission);
                if (cg.Free) _castFree.Add(card.Id);
                try
                {
                    // "If that spell would be put into a graveyard, exile it instead."
                    bool castNow = await CastSpellAsync(player, card.Id, faceAllowed: Fits);
                    if (castNow) { ctx.Results.CastThisWay = true; ctx.Results.CastCards.Add(card.Id); castThisRound = true; }
                    if (castNow && budget is not null) budget -= ManaValueOf(card);
                    if (castNow && !cg.NoExile && (!cg.FromExile || cg.ExileInstead)) State.ExileInsteadOfGraveyard.Add((card.Id, card.Version));
                }
                finally
                {
                    // The permission is for this cast only: a cast that was backed out of leaves the card where it was.
                    _castFree.Remove(card.Id);
                    permissions.Remove(permission);
                }
                }
                if (!castThisRound) break; // declined: no more this way
                }
                break;
            }
            default:
                return false;
        }
        return true;
    }
}
