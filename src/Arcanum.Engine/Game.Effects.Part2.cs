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
    /// <summary>Effects handled by the group-2 part of the effect switch; false when the effect belongs to another group (the switch order is kept).</summary>
    private async Task<bool> ApplyGroup2Async(Effect effect, EffectContext ctx)
    {
        switch (effect)
        {
            case CounterUnlessPays cu:
            {
                var item = State.Stack.FirstOrDefault(x => x.Id == cu.StackObject);
                if (item is null) break;
                if (cu.LifeFromPowerOf is { } lifeFrom) cu = cu with { Life = Math.Max(0, PowerOrLastKnown(State.GetCard(lifeFrom))) };
                var payer = State.GetPlayer(item.Controller);
                // "Ward—Waterbend {4}": the waterbend is mana, paid with artifacts and creatures tapped to help.
                int wardWaterbend = cu.Extra?.Waterbend ?? 0;
                var unlessMana = cu.Mana.PlusGeneric(wardWaterbend);
                bool canPay = payer.Life >= cu.Life
                              && (unlessMana.ManaValue == 0 || (wardWaterbend > 0 ? WaterbendPayable(item.Controller, unlessMana, wardWaterbend, null) : Payable(item.Controller, cu.Mana, null)))
                              && CanPayEffectCost(item.Controller, cu.Extra, item.SourceCard);
                bool paid = false;
                // "Ward—Discard a card or pay {2}": the payer picks either way (or neither).
                if (cu.OrMana is { } orMana)
                {
                    bool canMana = Payable(item.Controller, orMana, null);
                    var labels = new List<string>();
                    if (canPay) labels.Add(DescribeCost(cu.Extra!));
                    if (canMana) labels.Add($"Pay {orMana}");
                    labels.Add("Don't pay");
                    int pick = labels.Count == 1 ? 0 : await ControllerOf(item.Controller).ChooseOptionAsync(ViewFor(item.Controller),
                        new OptionRequest($"Pay so {State.GetCard(item.SourceCard).Name} isn't countered?", ctx.Source.Id, labels, OptionKind.Other));
                    Require(pick >= 0 && pick < labels.Count, "Choose one of the options.");
                    if (canPay && pick == 0) { await PayEffectCostAsync(item.Controller, cu.Extra!, item.SourceCard); paid = true; }
                    else if (canMana && labels[pick] == $"Pay {orMana}") paid = await PayManaAsync(payer, item.SourceCard, orMana, null);
                    canPay = false;
                }
                if (canPay && await ControllerOf(item.Controller).ChooseYesNoAsync(ViewFor(item.Controller),
                        new YesNoRequest($"{(cu.Extra is { } wardCost ? DescribeCost(wardCost) : "Pay")} {(cu.Mana.ManaValue > 0 ? cu.Mana.ToString() : "")}{(cu.Mana.ManaValue > 0 && cu.Life > 0 ? " and " : "")}{(cu.Life > 0 ? $"{cu.Life} life" : "")} so {State.GetCard(item.SourceCard).Name} isn't countered?", ctx.Source.Id)))
                {
                    paid = unlessMana.ManaValue == 0
                           || (wardWaterbend > 0 ? await PayWaterbendAsync(payer, item.SourceCard, unlessMana, wardWaterbend, null) is not null
                               : await PayManaAsync(payer, item.SourceCard, cu.Mana, null));
                    if (paid && cu.Life > 0) PayLife(item.Controller, cu.Life);
                    if (paid && cu.Extra is { } extraCost) await PayEffectCostAsync(item.Controller, extraCost, item.SourceCard);
                }
                if (paid)
                {
                    if (cu.IfPaid is { } ifPaid) await ApplyAllAsync(ifPaid, ctx);
                    break;
                }
                if (item is SpellOnStack sp)
                {
                    if (CanBeCountered(State.GetCard(sp.Card)))
                    {
                        // "If that spell is countered this way, exile it instead of putting it into its owner's graveyard."
                        if (cu.ExileIfCountered) State.ExileInsteadOfGraveyard.Add((sp.Card, State.GetCard(sp.Card).Version));
                        await CounterSpellOnStackAsync(sp.Card, ctx.Controller);
                    }
                }
                else if (AbilityCanBeCountered())
                {
                    State.Stack.Remove(item);
                    Emit(new AbilityCountered(item.SourceCard));
                }
                break;
            }
            case ChangeTarget { ToSource: true } or ChangeTarget { ToAttached: true }:
                await ChangeTargetToSourceAsync((ChangeTarget)effect, ctx);
                break;
            case GainControlOfSpell gcs:
            {
                var newController = ctx.Controller;
                // The spell's controller changes (rule 110.2a for spells); it keeps its choices, and the new controller may choose new targets.
                if (CardsFor(gcs.What, ctx).FirstOrDefault(c => c.Zone == Zone.Stack) is not { } taken
                    || State.Stack.OfType<SpellOnStack>().FirstOrDefault(s => s.Card == taken.Id) is not { } spell) break;
                // "Exchange control of this creature and that spell": nothing if one of them is gone or one player controls both (rule 701.12b).
                if (gcs.InExchangeFor is { } given)
                {
                    if (CardsFor(given, ctx).FirstOrDefault(c => c.Zone == Zone.Battlefield) is not { } permanent || permanent.Controller == spell.Controller) break;
                    if (given.Kind == SubjectKind.Self && !IsSourceObject(ctx)) break;
                    if (!await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"Exchange control of {permanent.Name} and {taken.Name}?", ctx.Source.Id))) break;
                    newController = permanent.Controller;
                    State.ControlEffects.Add(new ControlEffect(permanent.Id, permanent.Version, spell.Controller, NewTimestamp()) { MadeOnTurn = State.TurnNumber });
                    RecomputeContinuousEffects();
                }
                var spellAbility = spell.Ability ?? CastingTargets(taken.Definition);
                taken.Controller = newController;
                IReadOnlyList<ChosenTarget> newTargets = spell.Targets;
                if (spellAbility is { Targets.Count: > 0 } && spell.Targets.Count > 0
                    && await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"Choose new targets for {taken.Name}?", taken.Id)))
                {
                    int savedX = _announcedX;
                    _announcedX = spell.X;
                    try { newTargets = await ChooseTargetsAsync(ctx.Controller, spellAbility, taken.Id, taken.Name, canCancel: true, exactCount: spell.Targets.Count) ?? spell.Targets; }
                    finally { _announcedX = savedX; }
                }
                int at = State.Stack.IndexOf(spell);
                var taken2 = spell with { Controller = newController, Targets = newTargets };
                State.Stack[at] = taken2;
                _spellsOnStack[(taken.Id, taken.Version)] = taken2;
                Emit(new ChoiceMade(taken.Id, $"now controlled by {State.GetPlayer(newController).Name}"));
                break;
            }
            case ChooseAmong among:
            {
                var options = CardsFor(among.Among, ctx).Distinct()
                    .Where(c => among.Filter is not { } amongFilter || Matches(amongFilter with { Controller = ControllerFilter.Any }, c, c.Zone == Zone.Battlefield ? c.Controller : c.Owner, ctx.Source, ctx.Controller)).ToList();
                int most = Math.Min(options.Count, Math.Max(0, Eval(among.UpTo, ctx)));
                if (most == 0) break;
                int least = among.Required ? most : 0;
                var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                    among.Required ? $"{ctx.Source.Name}: choose {most}" : $"{ctx.Source.Name}: choose up to {most}", ctx.Source.Id,
                    options.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), least, most, CardChoicePurpose.Keep));
                Require(pick.Count >= least && pick.Count <= most && pick.Distinct().Count() == pick.Count && pick.All(p => options.Any(c => c.Id == p)), $"Choose up to {most} of them.");
                foreach (var id in pick) Emit(new ChoiceMade(id, "chosen"));
                ctx.Results.Chosen.AddRange(pick);
                // Cards chosen among exiled or graveyard cards ("a creature card exiled with this creature") stay "chosen" there.
                ctx.Results.ChosenElsewhere.AddRange(pick.Select(State.GetCard).Where(c => c.Zone != Zone.Battlefield).Select(c => (c.Id, c.Version)));
                break;
            }
            case StealCopyRetargetAtRandom steal:
            {
                if (CardsFor(steal.What, ctx).FirstOrDefault(c => c.Zone == Zone.Stack) is not { } taken
                    || State.Stack.OfType<SpellOnStack>().FirstOrDefault(s => s.Card == taken.Id) is not { } spell) break;
                taken.Controller = ctx.Controller;
                var stolen = spell with { Controller = ctx.Controller };
                State.Stack[State.Stack.IndexOf(spell)] = stolen;
                _spellsOnStack[(taken.Id, taken.Version)] = stolen;
                Emit(new ChoiceMade(taken.Id, $"now controlled by {State.GetPlayer(ctx.Controller).Name}"));
                int before = State.Stack.Count;
                if (!taken.Definition.CantBeCopied) 
                {
                    await CopySpellAsync(stolen, ctx.Controller, fixedTargets: stolen.Targets);
                    await CopySpellAdditionalTimesAsync(stolen, ctx.Controller);
                }
                var retarget = new List<SpellOnStack> { stolen };
                if (State.Stack.Count > before && State.Stack[^1] is SpellOnStack copied) retarget.Add(copied);
                foreach (var item in retarget) RetargetAtRandom(item, ctx.Controller);
                break;
            }
            case ChangeTarget { AllTargets: true } changeAll:
            {
                var target = changeAll.What.Kind == SubjectKind.Target ? ctx.TargetAt(changeAll.What.Index) : null;
                var item = target is { StackObject: { } so } ? State.Stack.FirstOrDefault(s => s.Id == so)
                    : target is { Card: { } targetedSpell } ? State.Stack.OfType<SpellOnStack>().FirstOrDefault(s => s.Card == targetedSpell)
                    // "You may choose new targets for that spell" (the spell the ability triggered on).
                    : changeAll.What.Kind == SubjectKind.Triggered && ctx.Trigger is { Subject: { } triggeringSpell }
                        ? State.Stack.OfType<SpellOnStack>().FirstOrDefault(s => s.Card == triggeringSpell) : null;
                if (item is not null && item.Targets.Count > 0) await ChooseNewTargetsAsync(item, ctx, ask: true);
                break;
            }
            case ChooseNewTargetsForOthers:
                foreach (var item in State.Stack.Where(s => s.Targets.Count > 0).ToList())
                    await ChooseNewTargetsAsync(item, ctx, ask: true);
                break;
            case LookAtTopRoutes routes:
            {
                var looker = State.GetPlayer(ctx.Controller);
                if (looker.Library.Count == 0) break;
                var top = State.GetCard(looker.Library[0]);
                Look(ctx.Controller, new[] { top.Id });
                Emit(new LookedAtTop(ctx.Controller, 1, 0, false));
                var fits = routes.Routes.Where(r => Matches(r.Filter with { Controller = ControllerFilter.Any }, top, ctx.Controller, ctx.Source, ctx.Controller)).ToList();
                // "Otherwise, you may put it into your graveyard": when the last instruction's quality doesn't apply.
                bool otherwise = routes.Otherwise is not null && !Matches(routes.Routes[^1].Filter with { Controller = ControllerFilter.Any }, top, ctx.Controller, ctx.Source, ctx.Controller);
                var labels = fits.Select(r => r.To switch
                {
                    Zone.Battlefield => "Put it onto the battlefield",
                    Zone.Hand => r.Reveal ? "Reveal it and put it into your hand" : "Put it into your hand",
                    Zone.Graveyard => "Put it into your graveyard",
                    _ => "Move it",
                }).ToList();
                if (otherwise) labels.Add("Put it into your graveyard");
                labels.Add("Leave it on top");
                int pick = await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller),
                    new OptionRequest($"{ctx.Source.Name}: the top card of your library is {top.Name}", top.Id, labels, OptionKind.Other));
                Require(pick >= 0 && pick < labels.Count, "Choose one of the listed options.");
                if (pick < fits.Count)
                {
                    if (fits[pick].Reveal) Emit(new CardsRevealed(ctx.Controller, new[] { top.Id }));
                    await MoveCardAsync(top.Id, fits[pick].To, controller: ctx.Controller);
                    ctx.Results.Found.Add(top.Id);
                }
                else if (otherwise && pick == fits.Count) await MoveCardAsync(top.Id, routes.Otherwise!.Value);
                break;
            }
            case SearchLibraryTakeOnto take:
                foreach (var p in PlayersFor(take.Whose, ctx).ToList())
                {
                    var owner = State.GetPlayer(p);
                    // Searching another player's library: its cards are looked at, then that player shuffles (rule 701.23).
                    bool canSearch = await BeginSearchAsync(ctx.Controller, owner, ctx.Source.Id);
                    var options = (canSearch ? SearchedCards(owner) : new List<CardId>()).Select(State.GetCard).Where(c => Matches(take.Filter with { Controller = ControllerFilter.Any }, c, p, ctx.Source, ctx.Controller))
                        .Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller, reveal: true)).ToList();
                    if (options.Count > 0)
                    {
                        int most = Math.Min(take.Count, options.Count);
                        string prompt = take.ExilePlayableThisTurn ? $"{ctx.Source.Name}: search {owner.Name}'s library for a card to exile (you may play it this turn)"
                            : take.ExileFaceDownPlayable ? $"{ctx.Source.Name}: search {owner.Name}'s library for a card to exile face down (you may play it while it stays exiled)"
                            : take.ToGraveyard ? $"{ctx.Source.Name}: search {owner.Name}'s library for up to {most} card(s) to put into their graveyard"
                            : take.ToExile ? $"{ctx.Source.Name}: search {owner.Name}'s library for {(take.Exactly ? "" : "up to ")}{most} card(s) to exile"
                            : $"{ctx.Source.Name}: search {owner.Name}'s library for a card to put onto the battlefield under your control";
                        int fewest = take.Exactly ? most : 0;
                        var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(prompt, ctx.Source.Id, options, fewest, most,
                            take.ExilePlayableThisTurn || take.ExileFaceDownPlayable ? CardChoicePurpose.ToHand : take.ToGraveyard || take.ToExile ? CardChoicePurpose.Discard
                            : CardChoicePurpose.ToBattlefield));
                        Require(pick.Count >= fewest && pick.Count <= most && pick.Distinct().Count() == pick.Count && pick.All(id => options.Any(o => o.Id == id)), "Choose among the matching cards.");
                        if (take.ToExile)
                        {
                            BeginSimultaneous();
                            foreach (var id in pick)
                            {
                                await MoveCardAsync(id, Zone.Exile);
                                if (State.GetCard(id).Zone == Zone.Exile) ctx.Results.Exiled.Add(id);
                            }
                            EndSimultaneous();
                            pick = Array.Empty<CardId>();
                        }
                        if (take.ToGraveyard)
                        {
                            BeginSimultaneous();
                            foreach (var id in pick) await MoveCardAsync(id, Zone.Graveyard);
                            EndSimultaneous();
                            pick = Array.Empty<CardId>();
                        }
                        foreach (var id in pick)
                        {
                            if (take.ExileFaceDownPlayable)
                            {
                                // Exiled face down: only you may look at it (rule 406.3), and you may play it for as long as it remains exiled.
                                Look(ctx.Controller, new[] { id });
                                await MoveCardAsync(id, Zone.Exile, faceDown: true);
                                if (State.GetCard(id) is { Zone: Zone.Exile } hidden)
                                {
                                    State.PlayableFromExile.Add(new PlayableFromExile(id, hidden.Version, ctx.Controller, int.MaxValue));
                                    ctx.Results.Exiled.Add(id);
                                }
                                continue;
                            }
                            if (take.ExilePlayableThisTurn)
                            {
                                await MoveCardAsync(id, Zone.Exile);
                                if (State.GetCard(id) is { Zone: Zone.Exile } exiledCard)
                                {
                                    State.PlayableFromExile.Add(new PlayableFromExile(id, exiledCard.Version, ctx.Controller, State.TurnNumber));
                                    ctx.Results.Exiled.Add(id);
                                }
                                continue;
                            }
                            await MoveCardAsync(id, Zone.Battlefield, controller: ctx.Controller);
                            if (State.GetCard(id).Zone == Zone.Battlefield) ctx.Results.Found.Add(id);
                        }
                    }
                    Shuffle(owner);
                }
                break;

            case ChangeTarget ct:
            {
                var target = ct.What.Kind == SubjectKind.Target ? ctx.TargetAt(ct.What.Index) : null;
                var item = target is { StackObject: { } so } ? State.Stack.FirstOrDefault(s => s.Id == so)
                    : target is { Card: { } targetedSpell } ? State.Stack.OfType<SpellOnStack>().FirstOrDefault(s => s.Card == targetedSpell) : null;
                if (item is null || item.Targets.Count != 1) break;
                var ability = item switch
                {
                    SpellOnStack sp => sp.Ability ?? CastingTargets(State.GetCard(sp.Card).Definition),
                    AbilityOnStack ab => ab.Ability,
                    _ => null,
                };
                if (ability is null) break;
                var current = item.Targets[0].Target;
                var saved = _triggeredPlayer;
                _triggeredPlayer = (item as AbilityOnStack)?.Trigger?.Player;
                var options = LegalTargets(SpecAt(ability, 0), item.Controller, item.SourceCard).Where(t => t != current && !t.IsNone).ToList();
                _triggeredPlayer = saved;
                if (options.Count == 0) break;
                var request = new TargetRequest(ctx.Source.Id, $"Choose the new target for {State.GetCard(item.SourceCard).Name}", new[] { SpecAt(ability, 0) },
                    new[] { (IReadOnlyList<Target>)options }, CanCancel: true);
                var pick = await ControllerOf(ctx.Controller).ChooseTargetsAsync(ViewFor(ctx.Controller), request);
                if (pick is not { Count: 1 } || !options.Contains(pick[0])) break;
                int index = State.Stack.IndexOf(item);
                State.Stack[index] = item with { Targets = new[] { new ChosenTarget(pick[0], VersionOf(pick[0])) } };
                if (State.Stack[index] is SpellOnStack retargeted) _spellsOnStack[(retargeted.Card, State.GetCard(retargeted.Card).Version)] = retargeted;
                if (pick[0].Card is { } newTarget) QueueBecameTarget(State.Stack[index], new[] { newTarget });
                break;
            }
            case DestroySameName dn:
                foreach (var target in CardsFor(dn.What, ctx).ToList())
                {
                    var name = target.Name;
                    foreach (var card in State.Battlefield.Select(State.GetCard).Where(c => c.Name == name && !c.Has(Keyword.Indestructible)).ToList())
                    {
                        if (await SurvivesDestructionAsync(card)) continue;
                        bool creature = card.IsCreature;
                        await MoveCardAsync(card.Id, Zone.Graveyard);
                        ctx.Results.Destroyed++;
                        if (card.Zone == Zone.Graveyard) ctx.Results.DestroyedCards.Add(card.Id);
                        Emit(new PermanentDestroyed(card.Id, ctx.Controller));
                        if (creature && card.Zone == Zone.Graveyard) Emit(new CreatureDied(card.Id));
                    }
                }
                break;
            case DistributeCounters dc:
            {
                if (dc.LeadingTargets > 0) ctx = ctx with { TargetOffset = ctx.TargetOffset + dc.LeadingTargets };
                // Distributed as it was cast or put on the stack (rule 601.2d); a target that became illegal gets nothing.
                var division = await DivisionAtResolutionAsync(ctx, dc.TotalFrom is { } countersTotal ? Math.Max(0, Eval(countersTotal, ctx)) : dc.Total, "Counters");
                BeginSimultaneous();
                foreach (var (index, n) in division)
                    if (ctx.TargetAt(index)?.Card is { } c && n > 0) PutCounters(State.GetCard(c), dc.Kind, n, ctx.Controller);
                EndSimultaneous();
                break;
            }
            case RevealUntilPerDestroyed rud:
            {
                // "For each permanent destroyed this way, its controller reveals cards from the top of their library until a matching
                // card is revealed and exiles that card. Those players put the exiled cards onto the battlefield, then shuffle."
                var found = new List<(CardId Card, PlayerId Player)>();
                foreach (var who in State.ApnapOrder().SelectMany(p => ctx.Results.DestroyedControllers.Where(c => c == p)).ToList())
                {
                    var revealer = State.GetPlayer(who);
                    if (revealer.HasLost) continue;
                    var shown = new List<CardId>();
                    CardId? hit = null;
                    foreach (var id in revealer.Library.ToList())
                    {
                        shown.Add(id);
                        if (Matches(rud.Filter with { Controller = ControllerFilter.Any }, State.GetCard(id), who, ctx.Source, ctx.Controller)) { hit = id; break; }
                    }
                    Emit(new CardsRevealed(who, shown));
                    if (hit is not { } exiledHit) continue;
                    await MoveCardAsync(exiledHit, Zone.Exile);
                    if (State.GetCard(exiledHit).Zone == Zone.Exile) found.Add((exiledHit, who));
                }
                if (found.Count > 0)
                {
                    BeginEnteringTogether();
                    foreach (var (id, who) in found.Where(f => State.GetCard(f.Card).Zone == Zone.Exile))
                        await MoveCardAsync(id, Zone.Battlefield, controller: who);
                    EndEnteringTogether();
                }
                foreach (var who in ctx.Results.DestroyedControllers.Distinct().Where(p => !State.GetPlayer(p).HasLost)) Shuffle(State.GetPlayer(who));
                break;
            }
            case RevealUntil ru:
            {
                var owners = ru.From is { } revealFrom ? PlayersFor(revealFrom, ctx).ToList() : new List<PlayerId> { ctx.Controller };
                if (owners.Count == 0) break;
                var player = State.GetPlayer(owners[0]);
                if (ru.ManaValue is { } exactValue)
                {
                    int wantedValue = Eval(exactValue, ctx); // "with mana value equal to the result"
                    ru = ru with { ManaValue = null, Filter = ru.Filter with { MinManaValue = wantedValue, MaxManaValue = wantedValue } };
                }
                if (ru.CastThisTurn)
                {
                    // Every card is exiled face up as it goes; only the one found may be cast, and only this turn.
                    while (player.Library.Count > 0)
                    {
                        var top = player.Library[0];
                        await MoveCardAsync(top, Zone.Exile);
                        var exiledCard = State.GetCard(top);
                        if (exiledCard.Zone != Zone.Exile || !Matches(ru.Filter with { Controller = ControllerFilter.Any }, exiledCard, player.Id, ctx.Source, ctx.Controller)) continue;
                        if (ru.FoundOnly) ctx.Results.Found.Add(top);
                        else State.PlayableFromExile.Add(new PlayableFromExile(top, exiledCard.Version, ctx.Controller, State.TurnNumber, WithoutPaying: ru.CastFree) { CastOnly = true });
                        break;
                    }
                    break;
                }
                if (ru.CastFree)
                {
                    // "Exiles cards until an instant or sorcery card; you may cast it without paying its mana cost; the rest go to the bottom."
                    var exiled = new List<CardId>();
                    CardId? revealedHit = null;
                    // "Reveal cards until you reveal a nonland card. Exile that card and put the rest on the bottom": only that card is exiled.
                    var missed = new List<CardId>();
                    if (ru.HitStaysExiled)
                    {
                        foreach (var id in player.Library.ToList())
                        {
                            if (Matches(ru.Filter with { Controller = ControllerFilter.Any }, State.GetCard(id), player.Id, ctx.Source, ctx.Controller)) { revealedHit = id; break; }
                            missed.Add(id);
                        }
                        Emit(new CardsRevealed(player.Id, revealedHit is { } shown ? missed.Append(shown).ToList() : missed));
                        if (revealedHit is { } hitCard) await MoveCardAsync(hitCard, Zone.Exile);
                        foreach (var id in missed) player.Library.Remove(id);
                        Rng.Shuffle(missed);
                        player.Library.AddRange(missed);
                        PlacedInUnseenOrder(missed, null);
                    }
                    while (!ru.HitStaysExiled && player.Library.Count > 0)
                    {
                        var top = player.Library[0];
                        await MoveCardAsync(top, Zone.Exile);
                        exiled.Add(top);
                        if (Matches(ru.Filter with { Controller = ControllerFilter.Any }, State.GetCard(top), player.Id, ctx.Source, ctx.Controller)) { revealedHit = top; break; }
                    }
                    if (revealedHit is { } free && !State.GetCard(free).Is(CardType.Land) && HasLegalTargets(CastingTargets(State.GetCard(free).Definition), ctx.Controller, free)
                        && (!ru.CastByDiscarding || State.GetPlayer(ctx.Controller).Hand.Count > 0)
                        && (!ru.CastForEnergy || State.GetPlayer(ctx.Controller).Energy >= State.GetCard(free).ManaValue)
                        && (!ru.CastForLife || State.GetCard(free).ManaValue == 0 || (State.GetPlayer(ctx.Controller).Life >= State.GetCard(free).ManaValue && !State.CostsCantTakeLife)) // rule 119.4
                        && await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest(ru.CastByDiscarding
                            ? $"Cast {State.GetCard(free).Name} by discarding a card rather than paying its mana cost?"
                            : ru.CastForEnergy ? $"Cast {State.GetCard(free).Name} by paying {State.GetCard(free).ManaValue} energy rather than its mana cost?"
                            : ru.CastForLife ? $"Cast {State.GetCard(free).Name} by paying {State.GetCard(free).ManaValue} life rather than its mana cost?"
                            : $"Cast {State.GetCard(free).Name} without paying its mana cost?", free)))
                    {
                        if (ru.CastByDiscarding) _castFreeExtra[free] = new ExtraCost(Discard: 1);
                        if (ru.CastForEnergy && State.GetCard(free).ManaValue > 0) _castFreeExtra[free] = new ExtraCost { Energy = State.GetCard(free).ManaValue };
                        if (ru.CastForLife && State.GetCard(free).ManaValue > 0) _castFreeExtra[free] = new ExtraCost(PayLife: State.GetCard(free).ManaValue);
                        try { await CastNowWithoutPayingAsync(State.GetPlayer(ctx.Controller), free, hasteAndSacrifice: ru.CreatureHasteAndSacrifice && State.GetCard(free).IsCreature); }
                        finally { _castFreeExtra.Remove(free); }
                    }
                    if (ru.RestStaysExiled) break; // "the rest stay exiled"
                    var leftover = exiled.Where(id => State.GetCard(id).Zone == Zone.Exile && !(ru.HitStaysExiled && id == revealedHit)).ToList();
                    Rng.Shuffle(leftover);
                    foreach (var id in leftover) await MoveCardAsync(id, Zone.Library, toBottom: true);
                    PlacedInUnseenOrder(leftover, null);
                    break;
                }
                if (ru.RestStaysExiled)
                {
                    // "Exile cards from the top of your library until you exile a [card]. Put that card [somewhere]": the rest stay exiled.
                    CardId? exiledCard = null;
                    while (exiledCard is null && player.Library.Count > 0)
                    {
                        var top = player.Library[0];
                        await MoveCardAsync(top, Zone.Exile);
                        if (State.GetCard(top).Zone != Zone.Exile) continue;
                        State.GetCard(top).ExiledBy = ctx.Controller;
                        if (Matches(ru.Filter with { Controller = ControllerFilter.Any }, State.GetCard(top), player.Id, ctx.Source, ctx.Controller)) exiledCard = top;
                    }
                    if (exiledCard is not { } put) break;
                    var onto = ru.MayBattlefield && await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller),
                        new YesNoRequest($"Put {State.GetCard(put).Name} onto the battlefield? (Otherwise it goes into your hand.)", put)) ? Zone.Battlefield : ru.To;
                    await MoveCardAsync(put, onto, controller: onto == Zone.Battlefield ? ctx.Controller : null);
                    if (State.GetCard(put).Zone == Zone.Battlefield) ctx.Results.Entered.Add(put);
                    break;
                }
                var revealed = new List<CardId>();
                var hits = new List<CardId>();
                int wanted = ru.CountFrom is { } untilCount ? Eval(untilCount, ctx) : 1;
                if (ru.Filter.GreaterManaValueThanExiled)
                {
                    // "With greater mana value [than the creature exiled]", as it last existed on the battlefield (a token's too). With nothing exiled there's nothing to be greater than.
                    if (ctx.Results.Exiled.Count == 0) wanted = 0;
                    else ru = ru with { Filter = ru.Filter with { GreaterManaValueThanExiled = false, MinManaValue = (State.GetCard(ctx.Results.Exiled[^1]) is var gone && gone.LastKnownInfo is { } left ? left.ManaValue : gone.ManaValue) + 1 } };
                }
                var sharingWith = ru.SharesCreatureTypeWith is { } shareSubject ? CardsFor(shareSubject, ctx).ToList() : null;
                if (wanted > 0)
                    foreach (var id in player.Library.ToList())
                    {
                        if (Matches(ru.Filter with { Controller = ControllerFilter.Any }, State.GetCard(id), ctx.Controller, ctx.Source, ctx.Controller)
                            && (sharingWith is null || sharingWith.Any(other => SharesCreatureType(State.GetCard(id), other))))
                        {
                            hits.Add(id);
                            if (hits.Count == wanted) break;
                        }
                        else revealed.Add(id);
                    }
                Emit(new CardsRevealed(player.Id, revealed.Concat(hits).ToList()));
                ctx.Results.RevealedCount += revealed.Count + hits.Count; // "damage equal to the number of cards revealed this way"
                // "Exiles cards from the top of their library until they exile a creature card": every card is exiled, one at a time,
                // the hit staying there; the rest go from exile to the bottom of that library in a random order.
                bool exiling = ru.To == Zone.Exile;
                if (exiling)
                    foreach (var id in revealed.Concat(hits).OrderBy(player.Library.IndexOf).ToList())
                        await MoveCardAsync(id, Zone.Exile);
                if (ru.AnyNumber && hits.Count > 0)
                {
                    // "Put any number of those cards onto the battlefield": the others join the rest of the revealed cards.
                    var keep = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest("Choose any number of them to put onto the battlefield", ctx.Source.Id,
                        hits.Select(id => ViewBuilder.Card(State, id, ctx.Controller, reveal: true)).ToList(), 0, hits.Count, CardChoicePurpose.ToBattlefield));
                    Require(keep.All(hits.Contains) && keep.Distinct().Count() == keep.Count, "Choose among the revealed cards.");
                    revealed.AddRange(hits.Where(id => !keep.Contains(id)));
                    hits = hits.Where(keep.Contains).ToList();
                }
                ctx.Results.Found.AddRange(hits); // "when you reveal a creature card this way", "that card's mana value"
                // "Put the revealed cards on the bottom of your library in a random order": the card found goes there with the rest.
                if (ru.To == Zone.Library) { revealed.AddRange(hits); hits = new List<CardId>(); }
                if (hits.Count > 0) BeginEnteringTogether();
                foreach (var hit in exiling ? new List<CardId>() : hits)
                {
                    var to = ru.BattlefieldIf is { } toBattlefield
                             && Matches(toBattlefield with { Controller = ControllerFilter.Any }, State.GetCard(hit), ctx.Controller, ctx.Source, ctx.Controller)
                        ? Zone.Battlefield : ru.To;
                    if (ru.MayBattlefield && await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller),
                            new YesNoRequest($"Put {State.GetCard(hit).Name} onto the battlefield? (Otherwise it goes into your hand.)", ctx.Source.Id)))
                        to = Zone.Battlefield;
                    var host = ru.AttachTo is { } attachTo ? CardsFor(attachTo, ctx).FirstOrDefault(c => c.Zone == Zone.Battlefield && c.IsCreature) : null;
                    await MoveCardAsync(hit, to, controller: ru.RevealerPuts ? player.Id : ctx.Controller, attachTo: to == Zone.Battlefield && host is not null && State.GetCard(hit).HasSubtype("Equipment") ? host.Id : null, tapped: ru.Tapped);
                    if (State.GetCard(hit).Zone == Zone.Battlefield) ctx.Results.Entered.Add(hit); // "sacrifice those lands at the beginning of your next end step"
                    if (ru.Attacking && State.GetCard(hit).Zone == Zone.Battlefield) await PutIntoCombatAttackingAsync(State.GetCard(hit), ctx, triggeredPlayer: false);
                }
                if (hits.Count > 0) EndEnteringTogether();
                if (ru.RestToGraveyard)
                {
                    foreach (var id in revealed) await MoveCardAsync(id, Zone.Graveyard);
                    break;
                }
                if (ru.RestToHand)
                {
                    foreach (var id in revealed) await MoveCardAsync(id, Zone.Hand);
                    break;
                }
                if (ru.RestShuffled)
                {
                    Shuffle(player);
                    break;
                }
                if (ru.RestBottomAnyOrder)
                {
                    // "The rest on the bottom of their library in any order": the revealing player orders them, each next one under the last.
                    var ordered = await OrderAsync(player.Id, revealed, "Put on the bottom of your library next", ctx.Source);
                    foreach (var id in ordered) { player.Library.Remove(id); player.Library.Add(id); }
                    PlacedInUnseenOrder(ordered, player.Id);
                    break;
                }
                Rng.Shuffle(revealed);
                if (exiling)
                    foreach (var id in revealed.Where(id => State.GetCard(id).Zone == Zone.Exile).ToList()) await MoveCardAsync(id, Zone.Library, toBottom: true);
                else
                    foreach (var id in revealed) { player.Library.Remove(id); player.Library.Add(id); }
                PlacedInUnseenOrder(revealed, null);
                break;
            }
            case Unless un:
                foreach (var player in PlayersFor(un.Who, ctx).ToList())
                {
                    var payable = un.Options
                        .Select(o => un.NotTheTarget && o.Sacrifice is { } other && ctx.ChosenAt(0)?.Card is { } aimed && ctx.ChosenVersionAt(0) is { } aimedVersion
                            ? o with { Sacrifice = other with { NotObject = (aimed, aimedVersion) } } : o)
                        .Where(o => CanPayEffectCost(player, o, ctx.Source.Id)).ToList();
                    int pick = payable.Count;
                    if (un.Must && payable.Count == 1) pick = 0;
                    else if (payable.Count > 0)
                    {
                        var labels = payable.Select(DescribeCost).Concat(un.Must ? Array.Empty<string>() : new[] { "Neither" }).ToList();
                        pick = await ControllerOf(player).ChooseOptionAsync(ViewFor(player), new OptionRequest($"{ctx.Source.Name}: pay a cost, or suffer the effect", ctx.Source.Id, labels, OptionKind.Other));
                        Require(pick >= 0 && pick < labels.Count, "Choose one of the options.");
                    }
                    if (pick < payable.Count) await PayEffectCostAsync(player, payable[pick], ctx.Source.Id, causedBy: ctx.Controller);
                    else await ApplyAllAsync(un.Otherwise, ctx with { Trigger = (ctx.Trigger ?? new TriggerInfo()) with { Player = player } });
                }
                break;
            case OpponentMaySacrifice os:
            {
                bool someone = false;
                foreach (var player in State.ApnapOrder().Where(p => p != ctx.Controller).ToList())
                {
                    var candidates = State.PermanentsControlledBy(player).Where(c => Matches(os.Filter with { Controller = ControllerFilter.Any }, c, player, ctx.Source, player) && CanBeSacrificedBy(c, player)).ToList();
                    if (candidates.Count == 0) continue;
                    if (!await ControllerOf(player).ChooseYesNoAsync(ViewFor(player), new YesNoRequest($"Sacrifice a creature to {ctx.Source.Name}?", ctx.Source.Id))) continue;
                    var gone = await SacrificeAsync(player, 1, os.Filter, ctx.Source);
                    if (gone.Count == 0) continue;
                    someone = true;
                    await ApplyAllAsync(os.Effects, ctx);
                    break;
                }
                if (!someone) await ApplyAllAsync(os.Otherwise, ctx);
                break;
            }
            case Piles { OpponentSeparates: true } pl:
            {
                // "Choose an opponent. They look at the top four cards of your library and separate them into a face-down pile and
                // a face-up pile. Put one pile into your hand and the other into your graveyard."
                var player = State.GetPlayer(ctx.Controller);
                var top = player.Library.Take(pl.CountFrom is { } pileCount ? Math.Max(0, Eval(pileCount, ctx)) : pl.Count).ToList();
                if (top.Count == 0) break;
                if (pl.Revealed) Emit(new CardsRevealed(ctx.Controller, top));
                var separator = pl.Separator is { } named && PlayersFor(named, ctx).ToList() is [var namedSeparator, ..] ? namedSeparator : await ChooseOpponentAsync(ctx.Controller, ctx.Source, "Choose the opponent who separates the piles") ?? State.OpponentsOf(ctx.Controller).First();
                Look(separator, top);
                var options = top.Select(id => ViewBuilder.Card(State, id, separator, reveal: true)).ToList();
                var faceUp = await ControllerOf(separator).ChooseCardsAsync(ViewFor(separator),
                    new CardChoiceRequest(pl.Revealed ? $"Separate {player.Name}'s revealed cards into two piles: choose the first pile" : $"Choose the cards for {player.Name}'s face-up pile (the rest go face down)",
                        ctx.Source.Id, options, 0, top.Count, CardChoicePurpose.ToHand));
                Require(faceUp.All(top.Contains) && faceUp.Distinct().Count() == faceUp.Count, "Choose among the top cards.");
                RevealToAll(faceUp); // the face-up pile is seen by everyone
                var faceDown = top.Where(id => !faceUp.Contains(id)).ToList();
                var labels = pl.Revealed
                    ? new[]
                    {
                        $"Pile 1 ({faceUp.Count}): {string.Join(", ", faceUp.Select(id => State.GetCard(id).Name))}",
                        $"Pile 2 ({faceDown.Count}): {string.Join(", ", faceDown.Select(id => State.GetCard(id).Name))}",
                    }
                    : new[]
                    {
                        $"Face-up pile ({faceUp.Count}): {string.Join(", ", faceUp.Select(id => State.GetCard(id).Name))}",
                        $"Face-down pile ({faceDown.Count} cards)",
                    };
                int chosen = await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller),
                    new OptionRequest(pl.RestOnBottom ? "Choose the pile you put into your hand (the other goes on the bottom of your library)"
                        : "Choose the pile you put into your hand (the other goes to your graveyard)", ctx.Source.Id, labels, OptionKind.Other));
                var toHand = chosen == 0 ? faceUp : faceDown;
                foreach (var id in toHand) await MoveCardAsync(id, Zone.Hand);
                var rest = top.Where(id => !toHand.Contains(id)).ToList();
                if (pl.RestOnBottom)
                {
                    // "On the bottom of your library in any order": the controller orders them (the first one picked goes lowest).
                    foreach (var id in await OrderAsync(ctx.Controller, rest, "Choose the card to put on the bottom next", ctx.Source))
                    {
                        player.Library.Remove(id);
                        player.Library.Add(id);
                    }
                }
                else foreach (var id in rest) await MoveCardAsync(id, Zone.Graveyard);
                break;
            }
            case Piles pl:
            {
                var player = State.GetPlayer(ctx.Controller);
                var top = player.Library.Take(pl.CountFrom is { } pileCount ? Math.Max(0, Eval(pileCount, ctx)) : pl.Count).ToList();
                if (top.Count == 0) break;
                Look(ctx.Controller, top);
                // "Reveal the top five cards of your library and separate them into two piles": both piles are face up.
                if (pl.Revealed) { RevealToAll(top); Emit(new CardsRevealed(ctx.Controller, top)); }
                var options = top.Select(id => ViewBuilder.Card(State, id, ctx.Controller, reveal: true)).ToList();
                var faceUp = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller),
                    new CardChoiceRequest(pl.Revealed ? "Separate the revealed cards into two piles: choose the first pile" : "Choose the cards for the face-up pile (the rest go face down)",
                        ctx.Source.Id, options, 0, top.Count, CardChoicePurpose.ToHand));
                Require(faceUp.All(top.Contains) && faceUp.Distinct().Count() == faceUp.Count, "Choose among the top cards.");
                RevealToAll(faceUp); // the face-up pile is seen by everyone
                var faceDown = top.Where(id => !faceUp.Contains(id)).ToList();
                var opponent = await ChooseOpponentAsync(ctx.Controller, ctx.Source, "Choose the opponent who picks the pile") ?? State.OpponentsOf(ctx.Controller).First();
                var labels = new[]
                {
                    $"Face-up pile ({faceUp.Count}): {string.Join(", ", faceUp.Select(id => State.GetCard(id).Name))}",
                    pl.Revealed ? $"Other pile ({faceDown.Count}): {string.Join(", ", faceDown.Select(id => State.GetCard(id).Name))}" : $"Face-down pile ({faceDown.Count} cards)",
                };
                int chosen = await ControllerOf(opponent).ChooseOptionAsync(ViewFor(opponent),
                    new OptionRequest($"Choose the pile {player.Name} puts into their hand", ctx.Source.Id, labels, OptionKind.Other));
                var toHand = chosen == 0 ? faceUp : faceDown;
                foreach (var id in toHand) await MoveCardAsync(id, Zone.Hand);
                foreach (var id in top.Where(id => !toHand.Contains(id)).ToList())
                {
                    await MoveCardAsync(id, Zone.Graveyard);
                    if (State.GetCard(id).Zone == Zone.Graveyard) ctx.Results.PutIntoGraveyard.Add(id);
                }
                break;
            }
            case WinGame:
                if (CantWin(ctx.Controller)) break;
                foreach (var opponent in State.OpponentsOf(ctx.Controller).ToList())
                    if (!CantLose(opponent)) Lose(opponent, $"{State.GetPlayer(ctx.Controller).Name} won the game");
                break;
            case UntapUpTo uu:
            {
                var tapped = State.PermanentsControlledBy(ctx.Controller).Where(c => c.Tapped && Matches(uu.Filter, c, c.Controller, ctx.Source, ctx.Controller)).ToList();
                if (uu.CountFrom is { } untapFrom) uu = uu with { Count = Math.Max(0, Eval(untapFrom, ctx)) };
                if (tapped.Count == 0 || uu.Count == 0) break;
                var options = tapped.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList();
                var chosen = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller),
                    new CardChoiceRequest($"Untap up to {uu.Count}", ctx.Source.Id, options, 0, Math.Min(uu.Count, tapped.Count), CardChoicePurpose.ToBattlefield));
                foreach (var id in chosen.Where(id => tapped.Any(c => c.Id == id)))
                {
                    Untap(State.GetCard(id));
                }
                break;
            }
            case AddPoison ap:
                foreach (var player in PlayersFor(ap.Who, ctx).Where(p => !PoisonBanned(p)))
                {
                    int poison = ap.UpTo > 0 ? PlayerCounters(ctx.Controller, Math.Max(0, ap.UpTo - State.GetPlayer(player).Poison), player, poison: true) : PlayerCounters(ctx.Controller, ap.Count, player, poison: true);
                    if (poison == 0) continue;
                    State.GetPlayer(player).Poison += poison;
                    Emit(new PoisonGiven(player, poison));
                    Emit(new PlayerCountersPut(player, poison, ctx.Controller));
                }
                break;
            case EndTheCombatPhase:
                if (State.Combat is null || State.Step is not (Step.BeginCombat or Step.DeclareAttackers or Step.DeclareBlockers or Step.CombatDamage or Step.EndCombat)) break;
                foreach (var item in State.Stack.ToList())
                {
                    State.Stack.Remove(item);
                    if (item is SpellOnStack sp) await MoveCardAsync(sp.Card, Zone.Exile);
                }
                if (ctx.Source.Zone == Zone.Stack) _exileResolvingSpell = ctx.Source.Id;
                _pendingTriggers.Clear(); // no triggered abilities are put onto the stack (rule 723.2c)
                State.Combat = null;      // all creatures are removed from combat (rule 723.2d)
                _endCombatRequested = true;
                break;
            case EndTheTurn:
                // Exile every spell on the stack and drop abilities; skip to the cleanup step (rule 724).
                foreach (var item in State.Stack.ToList())
                {
                    State.Stack.Remove(item);
                    if (item is SpellOnStack sp) await MoveCardAsync(sp.Card, Zone.Exile);
                }
                // The resolving spell is exiled too (rule 723.1b), instead of going to its owner's graveyard.
                if (ctx.Source.Zone == Zone.Stack) _exileResolvingSpell = ctx.Source.Id;
                State.Combat = null;
                _endTurnRequested = true;
                break;
            case AdditionalCombat { AfterThisMainWithMain: true }:
                if (State.Step.IsMain()) _extraCombatsAfterMain++;
                break;
            case AdditionalCombatAfterSecondMain asm:
                // Still to come: before the second main phase ends (resolving during it puts the phases right after it).
                if (MainPhasesThisTurn < 2 || (MainPhasesThisTurn == 2 && State.Step.IsMain()))
                    _extraCombatsAfterSecondMain.Add(asm.AtItsBeginning is { } atItsBeginning
                        ? new DelayedTrigger(ctx.Source.Id, new TriggeredAbility { Trigger = TriggerEvent.YourBeginCombat, Effects = atItsBeginning, Text = asm.Text }, ctx.Controller, 0)
                            { SourceVersion = ctx.Source.Version, SourceTransforms = ctx.Source.TransformCount }
                        : null);
                break;
            case AdditionalCombatAfterThisMain acm:
                if (State.Step.IsMain())
                    _extraCombatsAfterMainOnly.Add(acm.AtItsBeginning is { } atBeginning
                        ? new DelayedTrigger(ctx.Source.Id, new TriggeredAbility { Trigger = TriggerEvent.YourBeginCombat, Effects = atBeginning, Text = acm.Text }, ctx.Controller, 0)
                            { SourceVersion = ctx.Source.Version, SourceTransforms = ctx.Source.TransformCount }
                        : null);
                break;
            case AdditionalCombat ac:
                _extraCombats++;
                _extraCombatAttackers.Add(ac.OnlyAttackers);
                if (ac.UntapCreatures)
                    foreach (var card in State.PermanentsControlledBy(ctx.Controller).Where(c => c.IsCreature && c.Tapped).ToList())
                    {
                        Untap(card);
                    }
                break;
            case CopySpell cs:
            {
                if (cs.CounteredThisWay)
                {
                    // "You may copy the spell countered this way": as it last existed on the stack (rule 707.10).
                    foreach (var (counteredCard, counteredVersion) in ctx.Results.Countered.ToList())
                        if (_spellsOnStack.TryGetValue((counteredCard, counteredVersion), out var countered) && !State.GetCard(counteredCard).Definition.CantBeCopied)
                            for (int i = Eval(cs.Count, ctx) is > 0 and var some ? some + ExtraSpellCopies(ctx.Controller) : 0; i > 0; i--) await CopySpellAsync(countered, ctx.Controller, cs.NotLegendary);
                    break;
                }
                var originals = cs.What.Kind == SubjectKind.Triggered ? (ctx.Trigger?.Subject is { } ts ? new[] { ts } : Array.Empty<CardId>())
                    // "Copy this spell" as it resolves, or while it is on the stack ("when you cast this spell, copy it").
                    : cs.What.Kind == SubjectKind.Self && (_resolvingSpell is { } selfSpell && selfSpell.Card == ctx.Source.Id
                                                                         || State.Stack.OfType<SpellOnStack>().Any(onStack => onStack.Card == ctx.Source.Id)) ? new[] { ctx.Source.Id }
                    : cs.What.Kind is SubjectKind.EachTarget or SubjectKind.CastThisWay ? CardsFor(cs.What, ctx).Select(c => c.Id).ToArray()
                    : CardsFor(cs.What, ctx).Take(1).Select(c => c.Id).ToArray();
                int copies = Eval(cs.Count, ctx);
                foreach (var oid in originals)
                {
                    // "Copy that spell" still copies a spell that has left the stack, as it last existed there (rule 707.10, 608.2h).
                    var original = State.Stack.OfType<SpellOnStack>().FirstOrDefault(s => s.Card == oid)
                                   ?? (cs.What.Kind == SubjectKind.Triggered && ctx.Trigger is { } copiedAbout
                                       && _spellsOnStack.TryGetValue((oid, copiedAbout.SubjectVersion), out var gone) ? gone : null)
                                   // "Copy this spell" while it resolves: it's no longer on the stack, but it's still this spell.
                                   ?? (_resolvingSpell is { } resolvingSelf && resolvingSelf.Card == oid ? resolvingSelf : null);
                    if (original is null) continue;
                    if (State.GetCard(oid).Definition.CantBeCopied) continue; // "This spell can't be copied."
                    var copiers = cs.EachOtherPlayer ? State.ApnapOrder().Where(p => p != original.Controller).ToList()
                        : cs.By is { } by ? PlayersFor(by, ctx).Take(1).ToList() : new List<PlayerId> { ctx.Controller };
                    foreach (var copier in copiers)
                    {
                        if (cs.Optional && !await ControllerOf(copier).ChooseYesNoAsync(ViewFor(copier), new YesNoRequest($"{ctx.Source.Name}: copy {State.GetCard(oid).Name}?", oid))) continue;
                        for (int i = copies > 0 ? copies + ExtraSpellCopies(copier) : 0; i > 0; i--)
                        {
                            await CopySpellAsync(original, copier, cs.NotLegendary, except: cs.SetPower is null && cs.AddSubtypes is null ? null : cs);
                            if (cs.SpellsGain is { } gained && State.Stack.OfType<SpellOnStack>().LastOrDefault() is { } made && made.Card != oid)
                                State.GetCard(made.Card).GrantedKeywords.UnionWith(gained);
                            if (cs.GainsHasteAndSacrifice && State.Stack.OfType<SpellOnStack>().LastOrDefault() is { } hasty && hasty.Card != oid)
                                _copiesGainHasteAndSacrifice.Add(hasty.Card);
                            if (cs.GainsHaste && State.Stack.OfType<SpellOnStack>().LastOrDefault() is { } hasted && hasted.Card != oid)
                            {
                                State.GetCard(hasted.Card).GrantedKeywords.Add(Keyword.Haste);
                                _copiesGainHaste.Add(hasted.Card);
                            }
                        }
                    }
                    if (cs.SpellsGain is { } gains && State.GetCard(oid) is { Zone: Zone.Stack } stillOnStack) stillOnStack.GrantedKeywords.UnionWith(gains);
                }
                break;
            }
            case OpponentsMaySacrificeSharingType share:
            {
                if (ctx.Results.Sacrificed.Count == 0) break;
                var gone = State.GetCard(ctx.Results.Sacrificed[^1]);
                var types = (gone.LastKnownInfo?.Types ?? gone.Types)
                    & (CardType.Artifact | CardType.Creature | CardType.Enchantment | CardType.Land | CardType.Planeswalker | CardType.Battle);
                var chosen = new List<CardId>();
                var refused = new List<PlayerId>();
                foreach (var opponent in State.ApnapOrder().Where(State.OpponentsOf(ctx.Controller).Contains).ToList())
                {
                    var options = State.PermanentsControlledBy(opponent).Where(c => (c.Types & types) != 0 && CanBeSacrificedBy(c, opponent)).ToList();
                    var picked = options.Count == 0 ? new List<CardId>()
                        : await ControllerOf(opponent).ChooseCardsAsync(ViewFor(opponent), new CardChoiceRequest(
                            $"Sacrifice a permanent that shares a card type with {gone.Name}? (Otherwise you lose {share.LifeLoss} life and its controller draws a card.)",
                            ctx.Source.Id, options.Select(c => ViewBuilder.Card(State, c.Id, opponent)).ToList(), 0, 1, CardChoicePurpose.Sacrifice));
                    Require(picked.Count <= 1 && picked.All(id => options.Any(c => c.Id == id)), "Choose among the listed permanents.");
                    if (picked.Count == 1) chosen.Add(picked[0]);
                    else refused.Add(opponent);
                }
                BeginSimultaneous();
                foreach (var id in chosen) await SacrificePermanentAsync(id);
                EndSimultaneous();
                foreach (var opponent in refused)
                {
                    ChangeLife(opponent, -share.LifeLoss);
                    await DrawAsync(ctx.Controller, share.Draw);
                }
                break;
            }
            case AddManaOfAnyColor { EachSeparately: true } eachColor:
            {
                int manaCount = eachColor.CountFrom is { } each ? Eval(each, ctx) : eachColor.Count;
                var chosenColors = new List<ManaType>();
                for (int n = 0; n < manaCount; n++)
                {
                    _lastAnyColorMana = null;
                    await ApplyAsync(eachColor with { EachSeparately = false, Count = 1, CountFrom = null, ExceptColors = eachColor.DifferentColors ? chosenColors.ToList() : null }, ctx);
                    if (_lastAnyColorMana is { } added) chosenColors.Add(added);
                }
                break;
            }
            case AddManaOfAnyColor anyColor:
                foreach (var adder in anyColor.Who is { } manaWho ? PlayersFor(manaWho, ctx).ToList() : new List<PlayerId> { ctx.Controller })
                {
                    var allColors = new[] { ManaType.White, ManaType.Blue, ManaType.Black, ManaType.Red, ManaType.Green };
                    var colors = anyColor.CommanderIdentity ? allColors.Where(CommanderIdentityTypes(adder).Contains).ToArray() : allColors;
                    if (anyColor.ExceptColors is { } taken) colors = colors.Where(c => !taken.Contains(c)).ToArray(); // "of different colors"
                    if (colors.Length == 0) continue; // a colorless identity: no mana (rule 903.4f)
                    int i = colors.Length == 1 ? 0 : await ControllerOf(adder).ChooseOptionAsync(ViewFor(adder), new OptionRequest("Choose a color of mana", ctx.Source.Id,
                        colors.Select(c => ColorNames[Array.IndexOf(allColors, c)]).ToList(), OptionKind.Color));
                    Require(i >= 0 && i < colors.Length, "Choose a color.");
                    var type = colors[i];
                    _lastAnyColorMana = type;
                    if (anyColor.SourceBecomesThatColor && SourceOnBattlefield(ctx))
                        State.UntilEndOfTurn.Add(new UntilEndOfTurnEffect(ctx.Source.Id, ctx.Source.Version, 0, 0, Array.Empty<Keyword>())
                            { SetColors = new[] { ColorLetters[Array.IndexOf(allColors, type)] }, Timestamp = NewTimestamp() });
                    if (anyColor.SourceBecomesThatColor) RecomputeContinuousEffects();
                    int count = anyColor.DevotionToThatColor ? DevotionTo(adder, new[] { ColorLetters[Array.IndexOf(allColors, type)] })
                        : anyColor.CountFrom is { } manaCount ? Eval(manaCount, ctx) : anyColor.Count;
                    for (int n = 0; n < count; n++)
                    {
                        if (anyColor.Rider != ManaRider.None || anyColor.OnlyFor is not null)
                            State.GetPlayer(adder).ManaPool.AddSpecial(new ManaUnit(type, ctx.Source.Id, anyColor.OnlyFor, anyColor.OnlyFor is null, anyColor.Rider) { Snow = (ctx.Source.Supertypes & Supertype.Snow) != 0, FromArtifact = ctx.Source.IsArtifact, FromDesert = ctx.Source.HasSubtype("Desert"), FromTreasure = MadeByTreasure(ctx.Source), FromCreature = ctx.Source.IsCreature, FromBasicLand = IsBasicLand(ctx.Source) });
                        else if (anyColor.UntilEndOfTurn) State.GetPlayer(adder).ManaPool.AddUntilEndOfTurn(type);
                        else AddPoolMana(State.GetPlayer(adder), type, ctx.Source);
                        Emit(new ManaAdded(adder, type, ctx.Source.Id));
                    }
                }
                break;
            case Incubate inc:
            {
                // Incubate N (rule 701.53a): create an Incubator token with N +1/+1 counters on it.
                int n = Eval(inc.Amount, ctx);
                ctx.Results.Created.AddRange((await CreateTokenEventAsync(ctx.Controller, inc.Token, 1, false, ctx.Source, enterCounters: n)).Originals);
                break;
            }
            case PlayerExilesPermanents pe:
            {
                // Each player chooses in turn order, then everything chosen is exiled at the same time (rule 101.4).
                var players = PlayersFor(pe.Who, ctx).ToList();
                var chosenToExile = new List<CardId>();
                foreach (var player in State.ApnapOrder().Where(players.Contains).ToList())
                {
                    var options = State.PermanentsControlledBy(player).Where(c => Matches(pe.Filter with { Controller = ControllerFilter.Any }, c, player, ctx.Source, ctx.Controller)).ToList();
                    int n = Math.Min(Eval(pe.Count, ctx), options.Count);
                    if (n == 0) continue;
                    var picked = options.Count == n ? options.Select(c => c.Id).ToList()
                        : await ControllerOf(player).ChooseCardsAsync(ViewFor(player), new CardChoiceRequest($"Exile {n} you control", ctx.Source.Id,
                            options.Select(c => ViewBuilder.Card(State, c.Id, player)).ToList(), n, n, CardChoicePurpose.Sacrifice));
                    Require(picked.Count == n && picked.Distinct().Count() == n && picked.All(id => options.Any(c => c.Id == id)), "Choose among the listed permanents.");
                    chosenToExile.AddRange(picked);
                }
                BeginSimultaneous();
                foreach (var id in chosenToExile)
                {
                    await MoveCardAsync(id, Zone.Exile);
                    if (State.GetCard(id).Zone == Zone.Exile) ctx.Results.Exiled.Add(id);
                }
                EndSimultaneous();
                break;
            }
            case RevealExileOnePerType rx:
            {
                var who = ctx.Controller;
                var library = State.GetPlayer(who).Library;
                var revealed = library.Take(Math.Max(0, Eval(rx.Count, ctx))).ToList();
                if (revealed.Count == 0) break;
                Emit(new CardsRevealed(who, revealed));
                var picked = new List<CardId>();
                foreach (var type in new[] { CardType.Artifact, CardType.Battle, CardType.Creature, CardType.Enchantment, CardType.Instant, CardType.Kindred,
                             CardType.Land, CardType.Planeswalker, CardType.Sorcery })
                {
                    var ofType = revealed.Where(id => !picked.Contains(id) && State.GetCard(id).Is(type)).ToList();
                    if (ofType.Count == 0) continue;
                    var pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest($"You may exile a {type.ToString().ToLowerInvariant()} card", ctx.Source.Id,
                        ofType.Select(id => ViewBuilder.Card(State, id, who, reveal: true)).ToList(), 0, 1, CardChoicePurpose.Keep));
                    Require(pick.Count <= 1 && pick.All(ofType.Contains), "Choose at most one of the listed cards.");
                    picked.AddRange(pick);
                }
                foreach (var id in picked) await MoveCardAsync(id, Zone.Exile);
                foreach (var id in revealed.Where(id => !picked.Contains(id) && State.GetCard(id).Zone == Zone.Library).ToList()) await MoveCardAsync(id, Zone.Graveyard);
                var exiled = picked.Where(id => State.GetCard(id).Zone == Zone.Exile).ToList();
                if (exiled.Count >= rx.CastIfAtLeast)
                {
                    var castable = exiled.Where(id => !State.GetCard(id).Is(CardType.Land) && HasLegalTargets(CastingTargets(State.GetCard(id).Definition), who, id)).ToList();
                    if (castable.Count > 0)
                    {
                        var cast = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest("You may cast one of them without paying its mana cost", ctx.Source.Id,
                            castable.Select(id => ViewBuilder.Card(State, id, who)).ToList(), 0, 1, CardChoicePurpose.Keep));
                        Require(cast.Count <= 1 && cast.All(castable.Contains), "Choose at most one of the listed cards.");
                        if (cast.Count == 1) await CastNowWithoutPayingAsync(State.GetPlayer(who), cast[0]);
                    }
                }
                foreach (var id in exiled.Where(id => State.GetCard(id).Zone == Zone.Exile)) await MoveCardAsync(id, Zone.Hand);
                break;
            }
            case DamageEachPlayerByCount dep:
                foreach (var player in State.ApnapOrder().ToList())
                {
                    int amount = State.PermanentsControlledBy(player).Count(c => Matches(dep.Filter with { Controller = ControllerFilter.Any }, c, player, ctx.Source, ctx.Controller));
                    if (amount > 0) await ApplyAsync(new DealDamage(amount, new Subject(SubjectKind.FixedPlayer) { Player = player }), ctx);
                }
                break;
            case ExileFromOwnHand eh:
                foreach (var player in State.ApnapOrder().Where(PlayersFor(eh.Who, ctx).Contains).ToList())
                {
                    var hand = State.GetPlayer(player).Hand
                        .Where(id => eh.Filter is not { } ehf || Matches(ehf with { Controller = ControllerFilter.Any }, State.GetCard(id), player, ctx.Source, ctx.Controller)).ToList();
                    int n = Math.Min(Eval(eh.Count, ctx), hand.Count);
                    if (n == 0) continue;
                    int least = eh.UpTo ? 0 : n;
                    var picked = await ControllerOf(player).ChooseCardsAsync(ViewFor(player), new CardChoiceRequest(eh.UpTo ? $"Exile up to {n} from your hand" : $"Exile {n} from your hand", ctx.Source.Id,
                        hand.Select(id => ViewBuilder.Card(State, id, player)).ToList(), least, n, CardChoicePurpose.Discard));
                    Require(picked.Count >= least && picked.Count <= n && picked.Distinct().Count() == picked.Count && picked.All(hand.Contains), "Choose cards from your hand.");
                    foreach (var id in picked)
                    {
                        await MoveCardAsync(id, Zone.Exile, faceDown: eh.FaceDown);
                        if (State.GetCard(id).Zone != Zone.Exile) continue;
                        ctx.Results.Exiled.Add(id);
                        if (eh.Linked) State.GetCard(id).ExiledWith = (ctx.Source.Id, ctx.SourceVersion ?? ctx.Source.Version);
                    }
                }
                break;
            case TopCardToHand th:
                foreach (var player in PlayersFor(th.Who, ctx).ToList())
                    if (State.GetPlayer(player).Library.Count > 0) await MoveCardAsync(State.GetPlayer(player).Library[0], Zone.Hand);
                break;
            case CastExiledThisWay cet:
                foreach (var id in (cet.Found ? ctx.Results.Found : ctx.Results.Exiled).Where(id => State.GetCard(id).Zone == Zone.Exile).ToList())
                    State.PlayableFromExile.Add(cet.FreeThisTurn
                        ? new PlayableFromExile(id, State.GetCard(id).Version, ctx.Controller, State.TurnNumber, WithoutPaying: true) { CastOnly = true }
                        : cet.PlayUntilEndOfNextTurn
                        ? new PlayableFromExile(id, State.GetCard(id).Version, ctx.Controller, int.MaxValue) { UntilEndOfNextTurnOf = ctx.Controller, MadeOnTurn = State.TurnNumber }
                        : new PlayableFromExile(id, State.GetCard(id).Version, ctx.Controller, int.MaxValue) { AnyManaType = true });
                break;
            case PlayersGainHexproof ph:
                foreach (var player in PlayersFor(ph.Who, ctx))
                    if (ph.Shroud) State.GetPlayer(player).ShroudTurn = State.TurnNumber;
                    else if (ph.UntilYourNextTurn) State.GetPlayer(player).HexproofUntilNextTurn = true;
                    else State.GetPlayer(player).HexproofTurn = State.TurnNumber;
                break;
            case BecomeClassLevel bcl:
                // The level of the Class the ability came from, if it is still that permanent (rule 716.2a).
                if (ctx.Source.Zone == Zone.Battlefield && IsSourceObject(ctx) && ctx.Source.ClassLevel < bcl.Level)
                {
                    ctx.Source.ClassLevel = bcl.Level;
                    Emit(new ClassLevelChanged(ctx.Source.Id, bcl.Level));
                }
                break;
            case PutExiledWithThisIntoGraveyard pg:
            {
                var exiled = State.Cards.Values.Where(c => c.Zone == Zone.Exile && c.ExiledWith == (ctx.Source.Id, ctx.SourceVersion ?? ctx.Source.Version)).ToList();
                if (exiled.Count == 0) break;
                var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest("Choose an exiled card to put into its owner's graveyard",
                    ctx.Source.Id, exiled.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller, reveal: true)).ToList(), 1, 1, CardChoicePurpose.Keep));
                Require(pick.Count == 1 && exiled.Any(c => c.Id == pick[0]), "Choose one of the exiled cards.");
                var card = State.GetCard(pick[0]);
                bool land = card.Is(CardType.Land);
                await MoveCardAsync(card.Id, Zone.Graveyard);
                await ApplyAllAsync(land ? pg.IfLand : pg.IfNonland, ctx);
                break;
            }
            case ReturnExiledWithThis rew:
            {
                var exiled = State.Cards.Values.Where(c => c.Zone == Zone.Exile && c.ExiledWith is { } w && w.Source == ctx.Source.Id
                                                           && (w.Version == ctx.Source.Version || w.Version == ctx.Source.Version - 1)
                                                           && (rew.Filter is not { } rewf || Matches(rewf with { Controller = ControllerFilter.Any }, c, c.Owner, ctx.Source, ctx.Controller))).ToList();
                if (rew.Count > 0 && exiled.Count > rew.Count)
                {
                    var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest($"Choose {rew.Count} exiled card(s) to put into its owner's hand",
                        ctx.Source.Id, exiled.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller, reveal: true)).ToList(), rew.Count, rew.Count, CardChoicePurpose.ToHand));
                    Require(pick.Count == rew.Count && pick.All(id => exiled.Any(c => c.Id == id)), "Choose among the exiled cards.");
                    exiled = exiled.Where(c => pick.Contains(c.Id)).ToList();
                }
                if (rew.ToBattlefield)
                {
                    // "Return those cards to the battlefield under their owner's control": all at once.
                    BeginSimultaneous();
                    foreach (var card in exiled)
                    {
                        await MoveCardAsync(card.Id, Zone.Battlefield, controller: rew.UnderYourControl ? ctx.Controller : card.Owner);
                        if (rew.Keywords.Count > 0 && card.Zone == Zone.Battlefield)
                            State.LastingEffects.Add(new UntilEndOfTurnEffect(card.Id, card.Version, 0, 0, rew.Keywords) { Timestamp = NewTimestamp() });
                    }
                    EndSimultaneous();
                    if (rew.Keywords.Count > 0) RecomputeContinuousEffects();
                }
                else foreach (var card in exiled) await MoveCardAsync(card.Id, Zone.Hand);
                break;
            }
            case EachExilesTopPlayableUntilYourNextTurn eet:
            {
                var exiledNow = new List<CardId>();
                BeginSimultaneous();
                foreach (var each in State.ApnapOrder().ToList())
                    foreach (var id in State.GetPlayer(each).Library.Take(eet.Count).ToList())
                    {
                        await MoveCardAsync(id, Zone.Exile);
                        if (State.GetCard(id).Zone == Zone.Exile) exiledNow.Add(id);
                    }
                EndSimultaneous();
                ctx.Results.Exiled.AddRange(exiledNow);
                foreach (var id in exiledNow)
                    State.PlayableFromExile.Add(new PlayableFromExile(id, State.GetCard(id).Version, State.GetCard(id).Owner, int.MaxValue)
                    {
                        UntilTurnOf = ctx.Controller, MadeOnTurn = State.TurnNumber,
                    });
                State.NoPlaysFromHandUntil.Add(ctx.Controller);
                break;
            }
            case PutRandomExiledWithThisOntoBattlefield prx:
            {
                int sourceVersion = prx.ToHand ? ctx.SourceVersion ?? ctx.Source.Version : ctx.Source.Version;
                var exiledHere = State.Players.SelectMany(p => p.Exile).Select(State.GetCard)
                    .Where(c => c.ExiledWith == (ctx.Source.Id, sourceVersion)).ToList();
                if (exiledHere.Count == 0) break;
                var picked = exiledHere[Rng.Next(exiledHere.Count)];
                Emit(new ChoiceMade(ctx.Source.Id, $"{picked.Name} (chosen at random)"));
                if (prx.ToHand) await MoveCardAsync(picked.Id, Zone.Hand);
                else await MoveCardAsync(picked.Id, Zone.Battlefield, controller: ctx.Controller, tapped: prx.Tapped);
                break;
            }
            case SearchAndExileWithThis se:
            {
                var player = State.GetPlayer(ctx.Controller);
                bool canSearch = await BeginSearchAsync(ctx.Controller, player, ctx.Source.Id);
                var options = (canSearch ? SearchedCards(player) : new List<CardId>()).Select(State.GetCard).Where(c => Matches(se.Filter with { Controller = ControllerFilter.Any }, c, ctx.Controller, ctx.Source, ctx.Controller))
                    .Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller, reveal: true)).ToList();
                if (options.Count > 0)
                {
                    var chosen = se.DifferentNames
                        ? await ChooseDifferentNamesAsync(ctx, options, se.Count, n => $"Search your library: choose a card with a different name to exile ({n} of up to {se.Count})")
                        : await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest($"Search your library: choose up to {se.Count} to exile",
                            ctx.Source.Id, options, 0, Math.Min(se.Count, options.Count), CardChoicePurpose.ToHand));
                    BeginSimultaneous();
                    foreach (var id in chosen.Where(id => options.Any(o => o.Id == id)))
                    {
                        await MoveCardAsync(id, Zone.Exile);
                        State.GetCard(id).ExiledWith = (ctx.Source.Id, ctx.Source.Version);
                    }
                    EndSimultaneous();
                }
                Shuffle(player);
                break;
            }
            case GrantFlashback gf:
                foreach (var card in (gf.EachInYourGraveyard is { } each
                             ? State.GetPlayer(ctx.Controller).Graveyard.Select(State.GetCard).Where(c => Matches(each, c, c.Owner, ctx.Source, ctx.Controller)).ToList()
                             : CardsFor(gf.What, ctx)).Where(c => c.Zone == Zone.Graveyard).ToList())
                    State.FlashbackGranted.Add(new PlayableFromExile(card.Id, card.Version, ctx.Controller, State.TurnNumber) { AltCost = gf.Cost });
                break;
            case GrantEmbalm ge:
                foreach (var card in CardsFor(ge.What, ctx).Where(c => c.Zone == Zone.Graveyard).ToList())
                    State.EmbalmGranted.Add((card.Id, card.Version, ctx.Source.Id, State.TurnNumber));
                break;
            case PlayableFromGraveyardThisTurn pg:
            {
                int group = pg.OneOnly ? ++_playGroups : 0;
                var gaining = pg.EachInYourGraveyard is { } each
                    ? State.GetPlayer(ctx.Controller).Graveyard.Select(State.GetCard).Where(c => Matches(each with { Controller = ControllerFilter.Any }, c, c.Owner, ctx.Source, ctx.Controller)).ToList()
                    : pg.What.Kind == SubjectKind.Self ? (IsSourceObject(ctx) ? new List<Card> { ctx.Source } : new List<Card>()) // "you may cast it from your graveyard"
                    : CardsFor(pg.What, ctx).ToList();
                foreach (var card in gaining.Where(c => c.Zone == Zone.Graveyard && !(pg.OneOnly && c.Is(CardType.Land))))
                    State.PlayableFromGraveyard.Add(new PlayableFromExile(card.Id, card.Version, ctx.Controller, State.TurnNumber) { ExileInstead = pg.ExileInstead, Group = group, EntersTapped = pg.EntersTapped });
                break;
            }
            case Become { SetChosenColor: true } chosenColored:
                if (ctx.Source.ChosenColor is { } became) await ApplyAsync(chosenColored with { SetChosenColor = false, SetColors = new[] { became } }, ctx);
                break;
            case Become { SetLandType: "choice" } typed:
            {
                if (!CardsFor(typed.What, ctx).Any()) break;
                int picked = await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller),
                    new OptionRequest($"{ctx.Source.Name}: choose a basic land type", ctx.Source.Id, BasicLandTypes, OptionKind.Other));
                Require(picked >= 0 && picked < BasicLandTypes.Length, "Choose a basic land type.");
                Emit(new ChoiceMade(ctx.Source.Id, BasicLandTypes[picked]));
                await ApplyAsync(typed with { SetLandType = BasicLandTypes[picked] }, ctx);
                break;
            }
            case Become b:
            {
                // "For as long as this remains on the battlefield": nothing happens if it already left (or left and came back as a new object).
                if (b.WhileSourceRemains && !SourceOnBattlefield(ctx)) break;
                if (b.WhileYouControlSource && (!SourceOnBattlefield(ctx) || ctx.Source.Controller != ctx.Controller)) break;
                if (b.WhileSourceTapped && (!SourceOnBattlefield(ctx) || !ctx.Source.Tapped)) break;
                int? power = b.Power ?? (b.PowerFrom is { } pf && !b.Continuous ? Eval(pf, ctx) : null);
                int? toughness = b.Toughness ?? (b.ToughnessFrom is { } tf && !b.Continuous ? Eval(tf, ctx) : null);
                foreach (var card in CardsFor(b.What, ctx).ToList())
                {
                    // "Target spell becomes colorless": for as long as it stays on the stack (it's a new object once it leaves, rule 400.7).
                    if (card.Zone == Zone.Stack)
                    {
                        if (b.SetColors is { } spellColors) card.ColorsOverride = spellColors;
                        // "This spell gains '…'": kept by the permanent the spell becomes (rule 400.7a).
                        if (b.Abilities is { Count: > 0 } spellGains && b.Permanent)
                            State.LastingEffects.Add(new UntilEndOfTurnEffect(card.Id, card.Version, 0, 0, Array.Empty<Keyword>()) { Abilities = spellGains.Select(a => BindGranter(a, ctx.Controller)).ToList(), Timestamp = NewTimestamp() });
                        continue;
                    }
                    bool stats = !b.PowerOnlyIfCreature || card.IsCreature;
                    var becomes = new UntilEndOfTurnEffect(card.Id, card.Version, 0, 0, b.Keywords ?? (IReadOnlyList<Keyword>)Array.Empty<Keyword>())
                    {
                        AddTypes = b.AddTypes, SetName = b.SetName, AddSupertypes = b.AddSupertypes, SetPower = stats ? power : null, SetToughness = stats ? toughness : null, UntilTurnOf = b.UntilYourNextTurn ? ctx.Controller : null, UntilEndOfNextTurnOf = b.UntilEndOfYourNextTurn ? ctx.Controller : null, MadeOnTurn = State.TurnNumber, AddSubtypes = b.AddSubtypes, SetSubtypes = b.SetSubtypes, SetColors = b.SetColors, AddColors = b.AddColors,
                        SetPowerFrom = b.Continuous ? b.PowerFrom : null, SetToughnessFrom = b.Continuous ? b.ToughnessFrom : null,
                        Abilities = b.Abilities?.Select(a => BindGranter(a, ctx.Controller)).ToList(),
                        WhileSource = b.WhileSourceRemains || b.WhileYouControlSource || b.WhileSourceTapped ? (ctx.Source.Id, ctx.Source.Version) : null,
                        WhileSourceTapped = b.WhileSourceTapped,
                        WhileControlledBy = b.WhileYouControlSource ? ctx.Controller : null,
                        LosesAbilities = b.LosesAbilities, AddsEveryCreatureType = b.EveryCreatureType, SetTypes = b.SetTypes,
                        WhileCounter = b.WhileCounter,
                        LosesLandTypes = b.LosesLandTypes, SetLandType = b.SetLandType, LosesCreatureTypes = b.LosesCreatureTypes,
                        GrantsMana = b.GrantsMana, GrantsWard = b.GrantsWard,
                        GrantsReplaces = b.GrantsReplaces,
                        Timestamp = NewTimestamp(),
                    };
                    (b.Permanent || b.WhileSourceRemains || b.WhileYouControlSource || b.WhileSourceTapped || b.WhileCounter is not null || b.UntilYourNextTurn || b.UntilEndOfYourNextTurn ? State.LastingEffects : State.UntilEndOfTurn).Add(becomes);
                    ctx.Results.Became.Add(card.Id);
                }
                break;
            }
            case MillUntil mu:
                foreach (var player in PlayersFor(mu.Who, ctx).ToList())
                {
                    // "Reveals cards … until they reveal N [filter] cards, then puts all cards revealed this way into their graveyard."
                    int wanted = Eval(mu.Count, ctx), matching = 0;
                    var shown = new List<CardId>();
                    foreach (var id in State.GetPlayer(player).Library)
                    {
                        if (matching >= wanted) break;
                        shown.Add(id);
                        if (Matches(mu.Until with { Controller = ControllerFilter.Any }, State.GetCard(id), player, ctx.Source, ctx.Controller)) matching++;
                    }
                    if (shown.Count == 0) continue;
                    ctx.Results.RevealedCount += shown.Count;
                    Emit(new CardsRevealed(player, shown));
                    BeginSimultaneous();
                    foreach (var id in shown) await MoveCardAsync(id, Zone.Graveyard);
                    EndSimultaneous();
                }
                break;
            case ExileGraveyard eg:
                BeginSimultaneous();
                foreach (var player in PlayersFor(eg.Who, ctx).ToList())
                    foreach (var id in State.GetPlayer(player).Graveyard.ToList())
                    {
                        var card = State.GetCard(id);
                        if (eg.Filter is { } egFilter && !Matches(egFilter with { Controller = ControllerFilter.Any }, card, card.Owner, ctx.Source, ctx.Controller)) continue;
                        await MoveCardAsync(id, Zone.Exile);
                        if (card.Zone == Zone.Exile) ctx.Results.Exiled.Add(id);
                        if (eg.Linked && card.Zone == Zone.Exile) card.ExiledWith = (ctx.Source.Id, ctx.SourceVersion ?? ctx.Source.Version);
                        if (eg.Playable && card.Zone == Zone.Exile)
                            State.PlayableFromExile.Add(new PlayableFromExile(id, card.Version, ctx.Controller, int.MaxValue) { AnyManaType = true });
                        if (eg.CastableThisTurn && card.Zone == Zone.Exile)
                            State.PlayableFromExile.Add(new PlayableFromExile(id, card.Version, ctx.Controller, State.TurnNumber) { AnyManaType = true, CastOnly = true });
                    }
                EndSimultaneous();
                break;
            case DoubleCounters dbl:
                foreach (var card in CardsFor(dbl.What, ctx).ToList())
                    foreach (var (kind, have) in card.Counters.Where(kv => kv.Value > 0 && (dbl.Kind is null || kv.Key == dbl.Kind)).ToList())
                        PutCounters(card, kind, have, ctx.Controller);
                break;
            case RemoveCounters rc:
            {
                int count = Eval(rc.Count, ctx);
                foreach (var card in CardsFor(rc.What, ctx).ToList())
                {
                    int before = card.CounterCount(rc.Kind);
                    RemoveCountersFrom(card, rc.Kind, count);
                    ctx.Results.CountersRemoved += before - card.CounterCount(rc.Kind); // "for each counter removed this way"
                }
                break;
            }
            case ShuffleGraveyardIntoLibrary sg:
                foreach (var player in PlayersFor(sg.Who, ctx).ToList())
                {
                    foreach (var id in State.GetPlayer(player).Graveyard.ToList()) await MoveCardAsync(id, Zone.Library);
                    Shuffle(State.GetPlayer(player));
                }
                break;
            case AddManaColorsAmong amc:
            {
                var colors = (amc.ExiledWithSource ? CardsExiledWith(ctx.Source).SelectMany(c => c.Definition.ColorList)
                        : State.PermanentsControlledBy(ctx.Controller).Where(p => Matches(amc.Filter with { Controller = ControllerFilter.Any }, p, p.Controller, ctx.Source, ctx.Controller))
                            .SelectMany(p => p.Colors)).Distinct()
                    .Select(c => Mana.ManaTypeExtensions.TryParse(c[0], out var t) ? t : (ManaType?)null).OfType<ManaType>().OrderBy(t => t).ToList();
                foreach (var type in colors)
                {
                    AddPoolMana(State.GetPlayer(ctx.Controller), type, ctx.Source);
                    Emit(new ManaAdded(ctx.Controller, type, ctx.Source.Id));
                }
                ManaPoolChanged();
                break;
            }
            case AddMana am:
            {
                var manaTo = am.Who is { } manaWho ? PlayersFor(manaWho, ctx).Cast<PlayerId?>().FirstOrDefault() ?? ctx.Controller : ctx.Controller;
                for (int n = am.Times is { } times ? Eval(times, ctx) : 1; n > 0; n--)
                    foreach (var type in am.Types)
                    {
                        if (am.NotForSpellsFromHand)
                            State.GetPlayer(manaTo).ManaPool.AddSpecial(new ManaUnit(type, ctx.Source.Id, am.OnlyFor, false, ManaRider.None) { NotForSpellsFromHand = true, Snow = (ctx.Source.Supertypes & Supertype.Snow) != 0, FromArtifact = ctx.Source.IsArtifact, FromDesert = ctx.Source.HasSubtype("Desert"), FromTreasure = MadeByTreasure(ctx.Source), FromCreature = ctx.Source.IsCreature, FromBasicLand = IsBasicLand(ctx.Source) });
                        else if (am.Rider != ManaRider.None || am.XCostsOnly)
                            State.GetPlayer(manaTo).ManaPool.AddSpecial(new ManaUnit(type, ctx.Source.Id, am.OnlyFor, am.AbilitiesToo, am.Rider) { XCostsOnly = am.XCostsOnly, Snow = (ctx.Source.Supertypes & Supertype.Snow) != 0, FromArtifact = ctx.Source.IsArtifact, FromDesert = ctx.Source.HasSubtype("Desert"), FromTreasure = MadeByTreasure(ctx.Source), FromCreature = ctx.Source.IsCreature, FromBasicLand = IsBasicLand(ctx.Source) });
                        else if (am.OnlyFor is { } only) State.GetPlayer(manaTo).ManaPool.AddSpecial(new ManaUnit(type, ctx.Source.Id, only, am.AbilitiesToo, ManaRider.None) { ForForetell = am.ForForetell, ForUnlock = am.ForUnlock, AnyAbility = am.AnyAbility, Snow = (ctx.Source.Supertypes & Supertype.Snow) != 0, FromArtifact = ctx.Source.IsArtifact, FromDesert = ctx.Source.HasSubtype("Desert"), FromTreasure = MadeByTreasure(ctx.Source), FromCreature = ctx.Source.IsCreature, FromBasicLand = IsBasicLand(ctx.Source) });
                        else AddPoolMana(State.GetPlayer(manaTo), type, ctx.Source);
                        Emit(new ManaAdded(manaTo, type, ctx.Source.Id));
                    }
                ManaPoolChanged();
                break;
            }
            case DealsDamageEqualToPower dp:
            {
                // "Each creature you control with a +1/+1 counter on it deals damage equal to its power to that creature": all at once.
                if (CardsFor(dp.Source, ctx).Where(c => c.IsCreature).ToList() is { Count: > 1 } biters)
                {
                    var struck = CardsFor(dp.To, ctx).ToList();
                    await DealDamageEventAsync(biters.SelectMany(b => struck.Select(c => new DamagePart(b, c, null, b.Power * dp.Times, false) { Report = ctx.Results })
                        .Concat(PlayersFor(dp.To, ctx).Select(p => new DamagePart(b, null, p, b.Power * dp.Times, false)))).Where(p => p.Amount > 0).ToList());
                    break;
                }
                var biter = CardsFor(dp.Source, ctx).FirstOrDefault();
                if (biter is null || !biter.IsCreature) break;
                int power = biter.Power * dp.Times;
                var bitten = CardsFor(dp.To, ctx).ToList();
                // "If the creature you control has trample, excess damage is dealt to that creature's controller instead":
                // what's beyond lethal damage (1 from a deathtouch source, rule 702.2c).
                if (dp.ExcessToControllerIfTrample && biter.Has(Keyword.Trample))
                {
                    var excessParts = new List<DamagePart>();
                    foreach (var c in bitten)
                    {
                        int left = Math.Max(0, LethalThreshold(c) - c.Damage);
                        int lethal = left > 0 && HasDeathtouch(biter) ? 1 : left;
                        int toCreature = c.IsCreature ? Math.Min(power, lethal) : power;
                        excessParts.Add(new DamagePart(biter, c, null, toCreature, false) { Report = ctx.Results, CountExcess = false });
                        if (power > toCreature) excessParts.Add(new DamagePart(biter, null, c.Controller, power - toCreature, false) { Report = ctx.Results });
                    }
                    await DealDamageEventAsync(excessParts);
                    break;
                }
                // "Dealt damage this way" and excess damage are noted as the damage is dealt (DamagePart.Report).
                await DealDamageEventAsync(bitten.Select(c => new DamagePart(biter, c, null, power, false) { Report = ctx.Results })
                    .Concat(PlayersFor(dp.To, ctx).Select(p => new DamagePart(biter, null, p, power, false))).ToList());
                break;
            }
            case AurasOntoCreated:
                foreach (var host in ctx.Results.Created.Select(State.GetCard).Where(h => h.Zone == Zone.Battlefield).ToList())
                {
                    var player = State.GetPlayer(ctx.Controller);
                    var options = player.Hand.Concat(player.Graveyard).Select(State.GetCard)
                        .Where(a => a.Definition.Subtypes.Contains("Aura") && a.Definition.EnchantTarget is { } enchant && AuraHosts(a, a.Definition, enchant, ctx.Controller).Contains(host.Id))
                        .ToList();
                    if (options.Count == 0) continue;
                    var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                        $"You may put an Aura card from your hand or graveyard onto the battlefield attached to {host.Name}", ctx.Source.Id,
                        options.Select(a => ViewBuilder.Card(State, a.Id, ctx.Controller, reveal: true)).ToList(), 0, 1, CardChoicePurpose.ToBattlefield));
                    Require(pick.Count <= 1 && pick.All(id => options.Any(a => a.Id == id)), "Choose one of the Aura cards.");
                    if (pick.Count == 1) await MoveCardAsync(pick[0], Zone.Battlefield, controller: ctx.Controller, attachTo: host.Id);
                }
                break;
            case ReanimateAll ra:
                _aurasEnchantCreaturesOnly = ra.AurasEnchantCreaturesOnly;
                BeginEnteringTogether();
                foreach (var player in PlayersFor(ra.Who, ctx).ToList())
                    foreach (var card in State.GetPlayer(player).Graveyard.Select(State.GetCard)
                                 .Where(c => Matches(ra.Filter with { Controller = ControllerFilter.Any }, c, player, ctx.Source, ctx.Controller)
                                     && !(ra.ExceptSacrificed && ctx.Results.Sacrificed.Contains(c.Id))).ToList())
                    {
                        if (ra.As is { Transformed: true } && !card.IsDoubleFaced) continue; // stays in the graveyard (rule 712.14a)
                        await MoveCardAsync(card.Id, Zone.Battlefield, controller: ra.As?.UnderOwnersControl == true ? card.Owner : ctx.Controller,
                            transformed: ra.As?.Transformed == true);
                        if (ra.As is { } becomes && card.Zone == Zone.Battlefield) BecomeAsItEnters(card, becomes, ctx);
                        if (card.Zone == Zone.Battlefield) ctx.Results.Entered.Add(card.Id); // "exile those creatures at the beginning of your next upkeep"
                    }
                EndEnteringTogether();
                _aurasEnchantCreaturesOnly = false;
                break;
            case BounceAll ba:
            {
                var relative = ba.RelativeTo is { } rel ? PlayersFor(rel, ctx).FirstOrDefault() : ctx.Controller;
                BeginSimultaneous(); // all of them return at once: leaves-the-battlefield abilities see each other leave (rule 603.10a)
                var returning = State.Battlefield.Select(State.GetCard).Where(c => Matches(ba.Filter, c, c.Controller, ctx.Source, relative)).ToList();
                if (ba.AndGraveyards)
                    returning.AddRange(State.Players.SelectMany(p => p.Graveyard).Select(State.GetCard).Where(c => Matches(ba.Filter, c, c.Owner, ctx.Source, relative)));
                foreach (var card in returning) await MoveCardAsync(card.Id, Zone.Hand);
                EndSimultaneous();
                break;
            }
            case PutOntoBattlefield p:
            {
                // "Return it": only the same object (a card that changed zones again is a new object, rule 400.7).
                var cards = p.What.Kind == SubjectKind.Self
                    ? (ctx.Source.Zone is Zone.Graveyard or Zone.Hand or Zone.Exile or Zone.Command && (IsSourceObject(ctx)
                            // "When enchanted creature dies, return this card to the battlefield": the Aura has gone to the graveyard since (rule 400.7).
                            || (ctx.Trigger is not null && ctx.Source.Zone == Zone.Graveyard && ExpectedSourceVersion(ctx) is { } wasThere
                                && ctx.Source.LastKnownInfo?.Version == wasThere && ctx.Source.Version == wasThere + 1))
                        ? new[] { ctx.Source } : Array.Empty<Card>())
                    : CardsFor(p.What, ctx).Where(c => c.Zone != Zone.Battlefield).ToArray();
                var attachTo = p.AttachTo is { } host ? CardsFor(host, ctx).FirstOrDefault()?.Id : null;
                // "… transformed under your control attached to target opponent": an Aura that enchants players.
                PlayerId? attachToPlayer = p.AttachTo is { } playerHost && attachTo is null ? PlayersFor(playerHost, ctx).Cast<PlayerId?>().FirstOrDefault() : null;
                if (p.AttachTo is not null && attachTo is null && attachToPlayer is null) break; // an Aura returned attached to a creature that is gone stays where it is
                BeginEnteringTogether();
                foreach (var card in cards)
                {
                    if (p.Transformed && !card.IsDoubleFaced) continue; // a card that isn't double-faced stays where it is (rule 712.14a)
                    if (p.Matching is { } among && !Matches(among with { Controller = ControllerFilter.Any }, card, card.Owner, ctx.Source, ctx.Controller)) continue;
                    if (p.PermanentCardsOnly && !card.PrintedDefinition.Types.IsPermanent()) continue;
                    // "With two +1/+1 counters on it", "with a vigilance counter and a lifelink counter on it": counters it enters with
                    // (rule 614.1c), on it before anything sees it enter.
                    var withCounters = new List<(CounterKind Kind, int Count)>();
                    if (p.Counters > 0 && (!p.CountersIfCreature || EnteringFace(card, p.Transformed).IsCreature())) withCounters.Add((p.CounterKind, p.Counters));
                    if (p.CountersFrom is { } countersFrom && Eval(countersFrom, ctx) is > 0 and var counted) withCounters.Add((p.CounterKind, counted));
                    if (p.CounterKinds is { } kinds) withCounters.AddRange(kinds.Select(k => (k, 1)));
                    bool faceDown = p.FaceDown || (p.FaceDownChoice && await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller),
                        new OptionRequest($"{card.Name}: return it face up or face down?", card.Id, new[] { "Face up", "Face down" }, OptionKind.Other)) == 1);
                    if (faceDown) { _enteringFaceDown = card.Id; _enteringFaceDownAs = p.FaceDownAs; }
                    if (attachToPlayer is { } cursedPlayer)
                    {
                        if (!PlayersAuraMayEnchant(card, EnteringFace(card, p.Transformed), ctx.Controller).Contains(cursedPlayer)) continue; // it stays where it is
                        _enteringAttachedPlayer = (card.Id, cursedPlayer);
                    }
                    try
                    {
                        await MoveCardAsync(card.Id, Zone.Battlefield, controller: p.UnderOwnersControl ? card.Owner : ctx.Controller, attachTo: attachTo, tapped: p.Tapped,
                            transformed: p.Transformed, withCounters: withCounters);
                    }
                    finally
                    {
                        if (faceDown) { _enteringFaceDown = null; _enteringFaceDownAs = null; }
                        if (attachToPlayer is not null) _enteringAttachedPlayer = null;
                    }
                    if (p.Attacking) await PutIntoCombatAttackingAsync(card, ctx, p.AttackingTriggeredPlayer);
                    if (card.Zone == Zone.Battlefield) ctx.Results.Entered.Add(card.Id);
                    BecomeAsItEnters(card, p, ctx);
                    if (p.ExileIfLeaves && card.Zone == Zone.Battlefield) State.ExileIfLeaves.Add((card.Id, card.Version));
                    RecomputeContinuousEffects();
                }
                EndEnteringTogether();
                break;
            }
            case CantAttackYouOrPlaneswalkersThisTurn cay:
                foreach (var player in PlayersFor(cay.Who, ctx).Where(p => p != ctx.Controller).ToList())
                {
                    State.CantAttackThisCombat.Add((player, ctx.Controller, State.TurnNumber, -1));
                    State.PlaneswalkerAttackBans.Add((player, ctx.Controller, "", State.TurnNumber)); // "" bans every planeswalker
                }
                break;
            case CantActivateWhileTapped cwt:
                foreach (var card in CardsFor(cwt.What, ctx).Where(c => c.Zone == Zone.Battlefield && c.Tapped))
                    State.LastingEffects.Add(new UntilEndOfTurnEffect(card.Id, card.Version, 0, 0, Array.Empty<Keyword>())
                        { CantActivateAbilities = true, WhileTapped = true, Timestamp = NewTimestamp() });
                RecomputeContinuousEffects();
                break;
            case BlocksThisCombatIfAble bta:
                foreach (var blocker in CardsFor(bta.Blocker, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                    foreach (var attacker in CardsFor(bta.Attacker, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                        State.BlockRequirementsThisCombat.Add((blocker.Id, blocker.Version, attacker.Id, attacker.Version, bta.ThisTurn ? -State.TurnNumber : State.CombatSerial));
                break;
            case SpellGains sg:
                foreach (var spell in CardsFor(sg.What, ctx).Where(c => c.Zone == Zone.Stack))
                    spell.SpellKeywords.UnionWith(sg.Keywords);
                break;
            case CantActivateThisTurn cat:
                foreach (var card in CardsFor(cat.What, ctx).Where(c => c.Zone == Zone.Battlefield))
                    (cat.UntilYourNextTurn || cat.Permanent ? State.LastingEffects : State.UntilEndOfTurn).Add(new UntilEndOfTurnEffect(card.Id, card.Version, 0, 0, Array.Empty<Keyword>())
                        { CantActivateAbilities = true, UntilTurnOf = cat.UntilYourNextTurn ? ctx.Controller : null, Timestamp = NewTimestamp() });
                RecomputeContinuousEffects();
                break;
            case ReturnCrafted:
            {
                var card = ctx.Source;
                if (card.Zone != Zone.Exile || !IsSourceObject(ctx) || !card.IsDoubleFaced) break; // rule 712.14a: a single-faced card stays in exile
                var materials = ctx.Results.ExiledForCost.Select(State.GetCard).Where(m => m.Zone == Zone.Exile).ToList();
                // Linked before it enters, so its "as it enters" choices and its enters triggers see them (rule 702.167c).
                foreach (var m in materials) m.ExiledWith = (card.Id, card.Version + 1);
                await MoveCardAsync(card.Id, Zone.Battlefield, controller: card.Owner, transformed: true);
                if (card.Zone != Zone.Battlefield) break;
                foreach (var m in materials.Where(m => m.Zone == Zone.Exile)) m.ExiledWith = (card.Id, card.Version);
                ctx.Results.Entered.Add(card.Id);
                RecomputeContinuousEffects();
                break;
            }
            case SearchLibrary sl:
                foreach (var searcher in (sl.Who is { } who ? PlayersFor(who, ctx) : new[] { ctx.Controller }).ToList())
                {
                    // "You may search …": not a choice for a player who can't search (and so no shuffle either).
                    if (sl.Optional && (CantSearch(searcher) || !await ControllerOf(searcher).ChooseYesNoAsync(ViewFor(searcher), new YesNoRequest("Search your library?", ctx.Source.Id)))) continue;
                    var search = sl.MaxManaValueX ? sl with { Filter = sl.Filter with { MaxManaValue = ctx.X } } : sl;
                    if (sl.CountFrom is { } countFrom) search = search with { Count = Eval(countFrom, ctx) };
                    if (sl.MaxManaValueFrom is { } maxFrom) search = search with { Filter = search.Filter with { MaxManaValue = Eval(maxFrom, ctx) } };
                    if (sl.SharesCreatureTypeWithSacrificed)
                    {
                        if (ctx.Results.Sacrificed.Count == 0) break;
                        search = search with { Filter = search.Filter with { SharesCreatureTypeWith = ctx.Results.Sacrificed[0] } };
                    }
                    if (sl.ManaValueIs is { } exactValue && Eval(exactValue, ctx) is var exact) search = search with { Filter = search.Filter with { MinManaValue = exact, MaxManaValue = exact } };
                    if (sl.SameNameAs is { } namedAs)
                    {
                        if (CardsFor(namedAs, ctx).FirstOrDefault() is not { FaceDown: false } namesake || string.IsNullOrEmpty(namesake.Name)) continue;
                        search = search with { Filter = search.Filter with { Name = namesake.Name } };
                    }
                    if (search.Count <= 0) continue;
                    if (sl.AttachTo is { } searchHost)
                    {
                        if (CardsFor(searchHost, ctx).FirstOrDefault(c => c.Zone == Zone.Battlefield) is { } hostCard) search = search with { AttachToCard = hostCard.Id };
                        else if (PlayersFor(searchHost, ctx).Cast<PlayerId?>().FirstOrDefault() is { } hostPlayer) search = search with { AttachToPlayer = hostPlayer };
                        else continue;
                    }
                    if (sl.UnderControlOf is { } underWhom) search = search with { UnderPlayer = PlayersFor(underWhom, ctx).Cast<PlayerId?>().FirstOrDefault() };
                    _searchWithExiled = sl.WithExiled ? ctx.Results.Exiled.ToList() : new List<CardId>();
                    // "For each player, search that player's library": every listed library in turn order, each shuffled by its owner.
                    var libraryOwners = sl.LibraryOf is { } libraryOf
                        ? State.ApnapOrder().Where(PlayersFor(libraryOf, ctx).ToList().Contains).Select(p => (PlayerId?)p).ToList()
                        : new List<PlayerId?> { null };
                    foreach (var libraryOwner in libraryOwners)
                    {
                        var searched = await SearchLibraryAsync(searcher, search, ctx.Source, libraryOwner);
                        ctx.Results.Found.AddRange(searched);
                        if (sl.Linked)
                            foreach (var exiled in searched.Select(State.GetCard).Where(c => c.Zone == Zone.Exile))
                                exiled.ExiledWith = (ctx.Source.Id, ctx.SourceVersion ?? ctx.Source.Version);
                    }
                }
                break;
            case Sacrifice sac:
            {
                // Each player chooses in turn order, then everything chosen is sacrificed at the same time (rule 101.4).
                var players = PlayersFor(sac.Who, ctx).ToList();
                var choices = new List<(PlayerId Player, IReadOnlyList<CardId> Chosen)>();
                // "A creature that's blocking it": the blocked creature the trigger is about.
                var (sacrificed, about) = sac.Filter.BlockingTriggered && ctx.Trigger?.Subject is { } blockedOne
                    ? (sac.Filter with { BlockingTriggered = false, BlockingSource = true }, State.GetCard(blockedOne)) : (sac.Filter, ctx.Source);
                foreach (var player in State.ApnapOrder().Where(players.Contains).ToList())
                    choices.Add((player, sac.And is { } andAlso ? await ChooseSacrificePairAsync(player, sac.Filter, andAlso, ctx.Source)
                        : await ChooseSacrificesAsync(player, Eval(sac.Count, ctx with { AffectedPlayer = player }), sacrificed, about)));
                BeginSimultaneous();
                foreach (var (player, chosen) in choices)
                {
                    foreach (var id in chosen) await SacrificePermanentAsync(id);
                    ctx.Results.Sacrificed.AddRange(chosen);
                    if (player == ctx.Controller && chosen.Count > 0) ctx.Results.YouSacrificed = true;
                }
                EndSimultaneous();
                if (sac.OtherwiseDiscard > 0)
                    foreach (var (player, chosen) in choices.Where(c => c.Chosen.Count == 0))
                        ctx.Results.Discarded.AddRange(await DiscardAsync(player, sac.OtherwiseDiscard, ctx.Controller));
                break;
            }
            case PutIntoGraveyard pg:
            {
                BeginSimultaneous();
                foreach (var card in CardsFor(pg.What, ctx).ToList())
                {
                    await MoveCardAsync(card.Id, Zone.Graveyard);
                    if (card.Zone == Zone.Graveyard) ctx.Results.PutIntoGraveyard.Add(card.Id);
                }
                EndSimultaneous();
                break;
            }
            case PutIntoLibrary pl:
            {
                int position = pl.PositionFrom is { } from ? Math.Max(1, Eval(from, ctx)) : pl.Position; // counted before anything moves
                var placed = new List<(CardId Card, PlayerId Owner, bool Bottom)>();
                var pending = new List<(CardId Card, PlayerId Owner, bool Bottom)>();
                foreach (var card in (pl.What.Kind == SubjectKind.Self && (SourceIn(ctx, Zone.Graveyard) || SourceIn(ctx, Zone.Exile) || SourceIn(ctx, Zone.Stack)) ? new[] { ctx.Source } : CardsFor(pl.What, ctx)).ToList())
                {
                    if (pl.What.Kind == SubjectKind.Found && card.Zone == Zone.Stack) continue;
                    if (position > 0 && pl.OrBottom && await ControllerOf(card.Owner).ChooseYesNoAsync(ViewFor(card.Owner),
                            new YesNoRequest($"Put {card.Name} on the bottom of your library? (No: {OrdinalPosition(position)} from the top)", card.Id)))
                    {
                        await MoveCardAsync(card.Id, Zone.Library, toBottom: true);
                        if (card.Zone == Zone.Library) ctx.Results.PutIntoLibrary.Add(card.Id);
                        placed.Add((card.Id, card.Owner, true));
                        continue;
                    }
                    if (position > 0)
                    {
                        // "Second from the top": below that many cards, or at the bottom of a shorter library.
                        await MoveCardAsync(card.Id, Zone.Library);
                        var library = State.GetPlayer(card.Owner).Library;
                        if (!library.Remove(card.Id)) continue; // a replacement effect put it elsewhere
                        library.Insert(Math.Min(position - 1, library.Count), card.Id);
                        ctx.Results.PutIntoLibrary.Add(card.Id);
                        continue;
                    }
                    bool bottom = !pl.Top && (pl.Bottom || await ControllerOf(card.Owner).ChooseYesNoAsync(ViewFor(card.Owner),
                        new YesNoRequest($"Put {card.Name} on the bottom of your library? (No: on top)", card.Id)));
                    pending.Add((card.Id, card.Owner, bottom));
                }
                // Several cards put on the same end of one library at once: their owner arranges them in any order (rule 401.4).
                foreach (var group in pending.GroupBy(x => (x.Owner, x.Bottom)))
                {
                    var cards = group.Select(x => x.Card).ToList();
                    if (cards.Count > 1)
                        cards = (await OrderAsync(group.Key.Owner, cards, group.Key.Bottom
                            ? "Choose the card to put on the bottom of your library next (first goes deepest)"
                            : "Choose the card to put on top of your library next (the last one ends on top)", ctx.Source)).ToList();
                    // Each card put on the bottom goes under the ones before it: the first chosen (the deepest) moves last.
                    if (group.Key.Bottom) cards.Reverse();
                    foreach (var id in cards)
                    {
                        await MoveCardAsync(id, Zone.Library, toBottom: group.Key.Bottom);
                        if (State.GetCard(id).Zone == Zone.Library) ctx.Results.PutIntoLibrary.Add(id);
                        placed.Add((id, group.Key.Owner, group.Key.Bottom));
                    }
                }
                // Several cards put on the same end of a library at once: their owner doesn't reveal the order (rule 401.4).
                foreach (var group in placed.GroupBy(x => (x.Owner, x.Bottom)))
                    PlacedInUnseenOrder(group.Select(x => x.Card), group.Key.Owner);
                break;
            }
            case GainControl g:
            {
                PlayerId? chosen = g.NewController is { Kind: SubjectKind.EachOpponent }
                    ? await ChooseOpponentAsync(ctx.Controller, ctx.Source, "Choose the opponent who gains control") ?? ctx.Controller
                    : g.NewController is { } who ? PlayersFor(who, ctx).Cast<PlayerId?>().FirstOrDefault() : ctx.Controller;
                // The player who would gain control is an illegal target now: nobody gains control (rule 608.2b).
                if (chosen is not { } newController) break;
                if (g.WhileYouControlSource && (!SourceOnBattlefield(ctx) || ctx.Source.Controller != newController)) break; // already over
                if (g.WhileSourceRemains && !SourceOnBattlefield(ctx)) break;
                if (g.WhileSourceTapped && !ctx.Source.Tapped) break; // "for as long as this remains tapped" is already over (rule 611.2b)
                PlayerId? whileMonarch = g.WhileTriggeredPlayerIsMonarch ? ctx.Trigger?.Player : null;
                if (g.WhileTriggeredPlayerIsMonarch && (whileMonarch is null || State.Monarch != whileMonarch)) break; // already over
                var whileAttached = g.WhileTriggeringAttachmentAttached ? ctx.Trigger?.Attachment : null;
                if (g.WhileTriggeringAttachmentAttached && (whileAttached is not { } aura || State.GetCard(aura.Card) is not { Zone: Zone.Battlefield } auraNow
                    || auraNow.Version != aura.Version || CardsFor(g.What, ctx).All(c => auraNow.AttachedTo != c.Id))) break; // already over
                long stamp = NewTimestamp();
                ctx.Results.ControlGained.AddRange(CardsFor(g.What, ctx).Select(c => c.Id));
                foreach (var card in CardsFor(g.What, ctx).ToList())
                    State.ControlEffects.Add(new ControlEffect(card.Id, card.Version, newController, stamp)
                    {
                        UntilEndOfTurn = g.UntilEndOfTurn,
                        UntilEndOfNextTurnOf = g.UntilEndOfYourNextTurn ? ctx.Controller : null,
                        MadeOnTurn = State.TurnNumber,
                        WhileSource = g.WhileYouControlSource || g.WhileSourceRemains ? (ctx.Source.Id, ctx.Source.Version) : null,
                        WhileSourceRemainsOnly = g.WhileSourceRemains,
                        WhileSourceTapped = g.WhileSourceTapped,
                        WhileMonarch = whileMonarch,
                        WhileCounter = g.WhileCounter,
                        WhileAttached = whileAttached,
                    });
                RecomputeContinuousEffects();
            }
                break;
            case Scry sc:
                foreach (var scrier in sc.Who is { } scryWho ? PlayersFor(scryWho, ctx).ToList() : new List<PlayerId> { ctx.Controller })
                    await LookAtTopAsync(scrier, sc.CountFrom is { } scryCount ? Eval(scryCount, ctx) : sc.Count, CardChoicePurpose.ScryToBottom, ctx.Source);
                break;
            case Surveil sv:
            {
                var graveyardBefore = State.GetPlayer(ctx.Controller).Graveyard.ToHashSet();
                int surveilCount = sv.CountFrom is { } svFrom ? Math.Max(0, Eval(svFrom, ctx)) : sv.Count;
                int lookedAt = Math.Min(surveilCount, State.GetPlayer(ctx.Controller).Library.Count);
                await LookAtTopAsync(ctx.Controller, surveilCount, CardChoicePurpose.SurveilToGraveyard, ctx.Source);
                int surveilledNow = State.GetPlayer(ctx.Controller).Graveyard.Count(id => !graveyardBefore.Contains(id));
                ctx.Results.Surveilled.AddRange(State.GetPlayer(ctx.Controller).Graveyard.Where(id => !graveyardBefore.Contains(id)));
                ctx.Results.SurveilKeptOnTop += Math.Max(0, lookedAt - surveilledNow);
                break;
            }
            case SurveilledToHand sh:
            {
                int? most = sh.MaxManaValue is { } mmv ? Eval(mmv, ctx) : null;
                foreach (var card in ctx.Results.Surveilled.Select(State.GetCard).Where(c => c.Zone == Zone.Graveyard).ToList())
                    if (Matches(sh.Filter, card, card.Owner, ctx.Source, ctx.Controller) && (most is not { } m || ManaValueOf(card) <= m))
                        await MoveCardAsync(card.Id, Zone.Hand);
                break;
            }
            case ExileTopMayCast et:
            {
                var you = State.GetPlayer(ctx.Controller);
                if (you.Library.Count == 0) { await ApplyAllAsync(et.IfNot, ctx); break; }
                var topId = you.Library[0];
                await MoveCardAsync(topId, Zone.Exile);
                var top = State.GetCard(topId);
                bool cast = false;
                if (top.Zone == Zone.Exile && CanBeCastAnyFace(top, ctx.Controller)
                    && await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"Cast {top.Name}?", topId)))
                {
                    await CastSpellAsync(you, topId);
                    cast = top.Zone == Zone.Stack;
                }
                if (!cast) await ApplyAllAsync(et.IfNot, ctx);
                break;
            }
            case OwnerMayPutOnTop ot:
                foreach (var card in CardsFor(ot.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                {
                    bool onTop = await ControllerOf(card.Owner).ChooseYesNoAsync(ViewFor(card.Owner), new YesNoRequest($"{ctx.Source.Name}: put {card.Name} on top of your library?", card.Id));
                    await MoveCardAsync(card.Id, Zone.Library, toBottom: !onTop);
                    if (onTop) await ApplyAllAsync(ot.IfTop, ctx);
                }
                break;
            case Fight f:
            {
                var first = CardsFor(f.First, ctx).FirstOrDefault();
                var second = CardsFor(f.Second, ctx).FirstOrDefault();
                // If either creature is gone (or no longer a creature), no damage is dealt (rule 701.14b).
                if (first is null || second is null || !first.IsCreature || !second.IsCreature) break;
                await FightAsync(first, second, ctx);
                break;
            }
            case TokensFightOpponentsCreatures tf:
            {
                // "For each creature your opponents control, create a [token]. Each of those tokens fights a different one of those creatures."
                var prey = State.Battlefield.Select(State.GetCard).Where(c => c.IsCreature && State.OpponentsOf(ctx.Controller).Contains(c.Controller)).ToList();
                if (prey.Count == 0) break;
                var made = (await CreateTokenEventAsync(ctx.Controller, tf.Token, prey.Count, false, ctx.Source)).All;
                ctx.Results.Created.AddRange(made);
                var fights = new List<DamagePart>();
                foreach (var (hunter, quarry) in made.Select(State.GetCard).Zip(prey))
                {
                    if (hunter.Zone != Zone.Battlefield || !hunter.IsCreature || quarry.Zone != Zone.Battlefield || !quarry.IsCreature) continue;
                    fights.Add(new DamagePart(hunter, quarry, null, hunter.Power, false));
                    fights.Add(new DamagePart(quarry, hunter, null, quarry.Power, false));
                    QueueFighters(hunter, quarry);
                }
                await DealDamageEventAsync(fights);
                break;
            }
            case Discard { AtRandom: false, OtherwiseLoseLife: 0 } together when PlayersFor(together.Who, ctx).Count() > 1:
            {
                // Each player chooses in turn order without revealing, then all of those cards are discarded at the same time (rule 101.4).
                var picks = new List<(PlayerId Player, IReadOnlyList<CardId> Cards)>();
                var discarders = PlayersFor(together.Who, ctx).ToList();
                foreach (var player in State.ApnapOrder().Where(discarders.Contains).ToList())
                {
                    var hand = State.GetPlayer(player).Hand;
                    int n = Math.Min(Eval(together.Count, ctx with { AffectedPlayer = player }), hand.Count);
                    if (n <= 0 || ShieldedFromOpponentsDiscardOrSacrifice(player, ctx.Controller)) continue;
                    var picked = await ControllerOf(player).ChooseDiscardAsync(ViewFor(player), n);
                    Require(picked.Count == n && picked.Distinct().Count() == n && picked.All(hand.Contains), $"Must discard exactly {n} distinct cards from hand.");
                    picks.Add((player, picked));
                }
                BeginSimultaneous();
                foreach (var (player, cards) in picks)
                    foreach (var id in cards) await DiscardCardAsync(player, id, ctx.Controller, byEffect: true);
                EndSimultaneous();
                foreach (var (_, cards) in picks) ctx.Results.Discarded.AddRange(cards);
                break;
            }
            case Discard d:
                foreach (var player in PlayersFor(d.Who, ctx).ToList())
                    if (d.OtherwiseLoseLife > 0 && State.GetPlayer(player).Hand.Count == 0)
                    {
                        int before = State.GetPlayer(player).Life;
                        ChangeLife(player, -d.OtherwiseLoseLife);
                        ctx.Results.LifeLost += Math.Max(0, before - State.GetPlayer(player).Life);
                    }
                    else ctx.Results.Discarded.AddRange(d.AtRandom
                        ? await DiscardAtRandomAsync(player, Eval(d.Count, ctx with { AffectedPlayer = player }), ctx.Controller)
                        : await DiscardAsync(player, Eval(d.Count, ctx with { AffectedPlayer = player }), ctx.Controller));
                break;
            case DiscardAnyNumber dan:
            {
                // "Discard any number of cards" / "discard up to two cards": the player chooses which (none is fine).
                PlayerId? discarderOrNone = dan.Who is { } danWho ? PlayersFor(danWho, ctx).Cast<PlayerId?>().FirstOrDefault() : ctx.Controller;
                if (discarderOrNone is not { } discarder) break;
                var hand = State.GetPlayer(discarder).Hand
                    .Where(id => dan.Filter is not { } only || Matches(only with { Controller = ControllerFilter.Any }, State.GetCard(id), discarder, ctx.Source, ctx.Controller)).ToList();
                if (hand.Count == 0) break;
                int most = Math.Min(hand.Count, dan.Max ?? hand.Count);
                var picked = await ControllerOf(discarder).ChooseCardsAsync(ViewFor(discarder), new CardChoiceRequest(
                    dan.Max is { } upTo ? $"{ctx.Source.Name}: discard up to {upTo} cards" : $"{ctx.Source.Name}: discard any number of cards", ctx.Source.Id,
                    hand.Select(id => ViewBuilder.Card(State, id, discarder)).ToList(), 0, most, CardChoicePurpose.Discard));
                Require(picked.Distinct().Count() == picked.Count && picked.All(hand.Contains) && picked.Count <= most, "Choose cards from your hand.");
                foreach (var id in picked)
                {
                    await DiscardCardAsync(discarder, id, ctx.Controller, byEffect: true);
                    ctx.Results.Discarded.Add(id);
                }
                break;
            }
            case IfThen c:
                await ApplyAllAsync(HoldsIn(c.Condition, ctx) ? c.Then : c.Else ?? Array.Empty<Effect>(), ctx);
                break;
            case MayDo m:
                if (m.OncePerTurn && ctx.Source.DoneThisTurn.Contains(m)) break; // "Do this only once each turn"
                var decider = m.Who is { } mayWho ? PlayersFor(mayWho, ctx).Cast<PlayerId?>().FirstOrDefault() : ctx.Controller;
                if (decider is null) { if (m.Else is { } noOne) await ApplyAllAsync(noOne, ctx); break; }
                // "You may search your library … If you do, shuffle": a player who can't search can't choose to (so doesn't shuffle).
                bool searchFirst = m.Effects.FirstOrDefault() is SearchLibrary or SearchLibraryTakeOnto or SearchAndExileWithThis or SearchThenNameCard
                    or SearchOneOfEachColor or SearchLibraryAndOutsideOpponentChooses;
                if (!(searchFirst && CantSearch(decider.Value))
                    && await ControllerOf(decider.Value).ChooseYesNoAsync(ViewFor(decider.Value), new YesNoRequest(m.Prompt, ctx.Source.Id)))
                {
                    if (m.OncePerTurn) ctx.Source.DoneThisTurn.Add(m);
                    await ApplyAllAsync(m.Effects, ctx);
                }
                else if (m.Else is { } otherwise) await ApplyAllAsync(otherwise, ctx);
                break;
            case DealDamage d:
            {
                int amount = Eval(d.Amount, ctx);
                var cards = CardsFor(d.To, ctx).ToList();
                var parts = new List<DamagePart>();
                // "It deals X damage": another object deals the damage (no damage if there's no such object).
                var dealer = ctx.Source;
                if (d.From is { } from)
                {
                    // An object that has left its zone still deals the damage, as it last existed (rule 608.2h).
                    var other = from.Kind == SubjectKind.Triggered && ctx.Trigger?.Subject is { } dealerId ? State.GetCard(dealerId) : CardsFor(from, ctx).FirstOrDefault();
                    if (other is null) break;
                    dealer = other;
                }
                // Lethal damage is 1 from a deathtouch source (rule 702.2c).
                int LethalFor(Card card) => Math.Max(0, card.Toughness - card.Damage) is var l && HasDeathtouch(dealer) && l > 0 ? 1 : Math.Max(0, card.Toughness - card.Damage);
                // "Dealt damage this way" and excess damage are noted as the damage is dealt (DamagePart.Report): inside
                // "simultaneously" that's once the whole event has been put together and dealt.
                foreach (var card in cards)
                {
                    int lethal = LethalFor(card);
                    if (d.ExcessToController && card.IsCreature && amount > lethal)
                    {
                        // "Excess damage is dealt to that creature's controller instead."
                        parts.Add(new DamagePart(dealer, card, null, lethal, false) { Report = ctx.Results, CountExcess = false, Unpreventable = d.Unpreventable });
                        parts.Add(new DamagePart(dealer, null, card.Controller, amount - lethal, false) { Report = ctx.Results, Unpreventable = d.Unpreventable });
                        continue;
                    }
                    parts.Add(new DamagePart(dealer, card, null, amount, false) { Report = ctx.Results, Unpreventable = d.Unpreventable });
                }
                // "That creature" is the object the trigger is about, never its controller as well.
                if (d.To.Kind != SubjectKind.Triggered)
                    // "Equal to the number of cards in that player's hand": the amount worked out for each player dealt damage.
                    foreach (var player in PlayersFor(d.To, ctx))
                        parts.Add(new DamagePart(dealer, null, player, d.Amount.Kind is QuantityKind.AffectedHandSize or QuantityKind.AffectedCardsDrawnThisTurn ? Eval(d.Amount, ctx with { AffectedPlayer = player }) : amount, false)
                            { Report = ctx.Results, Unpreventable = d.Unpreventable });
                await DealDamageEventAsync(parts);
            }
                break;
            case DrawCards d:
                foreach (var player in PlayersFor(d.Who, ctx).ToList())
                {
                    int drawnBefore = State.GetPlayer(player).CardsDrawnThisTurn;
                    await DrawAsync(player, Eval(d.Count, ctx with { AffectedPlayer = player }));
                    if (State.GetPlayer(player).CardsDrawnThisTurn > drawnBefore) ctx.Results.PlayersWhoDrew.Add(player);
                    int drawnNow = State.GetPlayer(player).CardsDrawnThisTurn - drawnBefore;
                    ctx.Results.Drawn += drawnNow;
                    if (d.Reveal && drawnNow > 0)
                    {
                        var shown = State.GetPlayer(player).DrawnThisTurn.TakeLast(drawnNow).Where(id => State.GetCard(id).Zone == Zone.Hand).ToList();
                        if (shown.Count > 0) Emit(new CardsRevealed(player, shown));
                        ctx.Results.Found.Clear();
                        ctx.Results.Found.AddRange(shown);
                    }
                }
                break;
            case GainLife g:
                foreach (var player in PlayersFor(g.Who, ctx).ToList()) await GainLifeAsync(player, Eval(g.Amount, ctx), ctx.Source);
                break;
            case LifeTotalBecomes lb:
                foreach (var player in PlayersFor(lb.Who, ctx).ToList())
                {
                    int difference = Eval(lb.Amount, ctx with { AffectedPlayer = player }) - State.GetPlayer(player).Life;
                    if (difference > 0) await GainLifeAsync(player, difference, ctx.Source);
                    else if (difference < 0) ChangeLife(player, difference);
                }
                break;
            case LoseLife l:
                foreach (var player in PlayersFor(l.Who, ctx))
                {
                    int before = State.GetPlayer(player).Life;
                    ChangeLife(player, -Math.Max(0, Eval(l.Amount, ctx with { AffectedPlayer = player }))); // a negative amount is zero (rule 107.1b)
                    ctx.Results.LifeLost += Math.Max(0, before - State.GetPlayer(player).Life);
                }
                break;
            case Destroy d:
            {
                int? destroyedManaValue = d.ManaValueIs is { } mvq ? Eval(mvq, ctx) : null;
                BeginSimultaneous();
                var doomed = new List<Card>();
                foreach (var card in CardsFor(d.What, ctx).Where(c => !c.Has(Keyword.Indestructible) && !(d.ExceptCreatedThisWay && ctx.Results.Created.Contains(c.Id))
                                                                      && (destroyedManaValue is not { } mv || ManaValueOf(c) == mv)).ToList())
                    if (!await SurvivesDestructionAsync(card, !d.CantBeRegenerated)) doomed.Add(card);
                // They leave at the same time: a replacement effect of one of them applies to the others too.
                if (doomed.Count > 1) await PlanMovesAsync(doomed.Select(c => c.Id), Zone.Graveyard);
                foreach (var card in doomed)
                {
                    bool creature = card.IsCreature;
                    var destroyedController = card.Controller;
                    ctx.Results.DestroyedControllers.Add(destroyedController);
                    await MoveCardAsync(card.Id, Zone.Graveyard);
                    ctx.Results.Destroyed++;
                    if (card.Zone == Zone.Graveyard) { ctx.Results.DestroyedCards.Add(card.Id); ctx.Results.DestroyedToGraveyardControllers.Add(destroyedController); }
                    Emit(new PermanentDestroyed(card.Id, ctx.Controller));
                    if (creature && card.Zone == Zone.Graveyard) Emit(new CreatureDied(card.Id));
                }
                EndSimultaneous();
                break;
            }
            case ExileIt x:
            {
                var exiling = x.What.Kind == SubjectKind.Triggered && ctx.Trigger is { Subject: { } tid } ti && State.GetCard(tid) is { } tc && tc.Version == ti.SubjectVersion
                    ? new[] { tc }
                    : x.What.Kind == SubjectKind.Self && SourceIn(ctx, Zone.Graveyard) ? new[] { ctx.Source } // "exile this card from your graveyard"
                    : CardsFor(x.What, ctx).ToArray();
                if (x.MaxManaValue is { } mostValue && Eval(mostValue, ctx) is var most) exiling = exiling.Where(c => ManaValueOf(c) <= most).ToArray();
                if (x.AlsoSameName)
                    exiling = exiling.Concat(State.Battlefield.Select(State.GetCard)
                        .Where(p => exiling.All(e => e.Id != p.Id) && exiling.Any(e => e.Zone == Zone.Battlefield && HasName(p, e.Name)))).ToArray();
                if (x.AlsoSameName) BeginSimultaneous();
                foreach (var card in exiling.Where(c => !(x.ExceptCreatedThisWay && ctx.Results.Created.Contains(c.Id))))
                {
                    await MoveCardAsync(card.Id, Zone.Exile);
                    ctx.Results.Exiled.Add(card.Id);
                    if (x.WithCounter is { } kind && card.Zone == Zone.Exile) card.Counters[kind] = card.CounterCount(kind) + 1;
                    if (x.Linked && card.Zone == Zone.Exile) card.ExiledWith = (ctx.Source.Id, ctx.SourceVersion ?? ctx.Source.Version);
                    if (x.PlayableThisTurn && card.Zone == Zone.Exile) State.PlayableFromExile.Add(new PlayableFromExile(card.Id, card.Version, ctx.Controller, State.TurnNumber));
                    if (x.OwnerMayPlayUntilEndOfTheirNextTurn && card.Zone == Zone.Exile) OwnerMayPlayUntilEndOfTheirNextTurn(card);
                    if (x.OwnerMayPlay && State.GetCard(card.Id) is { Zone: Zone.Exile } playable)
                        State.PlayableFromExile.Add(new PlayableFromExile(playable.Id, playable.Version, playable.Owner, int.MaxValue) { MadeOnTurn = State.TurnNumber });
                    if (x.YouMayPlayWhileYouControlSource && card.Zone == Zone.Exile)
                        State.PlayableFromExile.Add(new PlayableFromExile(card.Id, card.Version, ctx.Controller, int.MaxValue)
                        {
                            WhileControlling = (ctx.Source.Id, ExpectedSourceVersion(ctx) ?? ctx.Source.Version), MadeOnTurn = State.TurnNumber,
                        });
                    if (x.YouMayCastColorlessAsAnyColor && card.Zone == Zone.Exile)
                        State.PlayableFromExile.Add(new PlayableFromExile(card.Id, card.Version, ctx.Controller, int.MaxValue) { CastOnly = true, ColorlessAsAnyColor = true, MadeOnTurn = State.TurnNumber });
                    if (x.YouMayPlayAnyMana && card.Zone == Zone.Exile)
                        State.PlayableFromExile.Add(new PlayableFromExile(card.Id, card.Version, ctx.Controller, int.MaxValue) { AnyManaType = true, MadeOnTurn = State.TurnNumber });
                    if (x.Airbend && card.Zone == Zone.Exile)
                        State.PlayableFromExile.Add(new PlayableFromExile(card.Id, card.Version, card.Owner, int.MaxValue) { AltCost = AirbendCost, CastOnly = true });
                    if (x.WaterbendCast && card.Zone == Zone.Exile)
                        State.PlayableFromExile.Add(new PlayableFromExile(card.Id, card.Version, ctx.Controller, int.MaxValue)
                        {
                            AltCost = new Mana.ManaCost(card.ManaValue, Array.Empty<Mana.ManaType>()), AltWaterbend = true, CastOnly = true, While = new YourTurn(),
                            WhileControlling = (ctx.Source.Id, ExpectedSourceVersion(ctx) ?? ctx.Source.Version), MadeOnTurn = State.TurnNumber,
                        });
                    if (x.CastThisTurnAnyManaExileInstead && card.Zone == Zone.Exile)
                        State.PlayableFromExile.Add(new PlayableFromExile(card.Id, card.Version, ctx.Controller, State.TurnNumber)
                        {
                            CastOnly = true, AnyManaType = true, ExileInstead = true,
                        });
                    if (x.CastableUntilEndOfNextTurn && card.Zone == Zone.Exile)
                        State.PlayableFromExile.Add(new PlayableFromExile(card.Id, card.Version, ctx.Controller, int.MaxValue)
                        {
                            CastOnly = !x.PlayableUntilEndOfNextTurn, UntilEndOfNextTurnOf = ctx.Controller, MadeOnTurn = State.TurnNumber, AnyManaType = x.CastWithAnyColorMana, AnyColorOnly = x.CastWithAnyColorMana,
                        });
                }
                if (x.AlsoSameName) EndSimultaneous();
                if (x.Airbend && exiling.Length > 0) Bend(ctx.Controller, Bending.Air);
                break;
            }
            default:
                return false;
        }
        return true;
    }
}
