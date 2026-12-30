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
    /// <summary>Effects handled by the group-4 part of the effect switch; false when the effect belongs to another group (the switch order is kept).</summary>
    private async Task<bool> ApplyGroup4Async(Effect effect, EffectContext ctx)
    {
        switch (effect)
        {
            case PreventDamageBy pd:
                if (!SourceOnBattlefield(ctx)) break;
                foreach (var card in CardsFor(pd.What, ctx))
                    State.DamagePreventions.Add(new DamagePrevention(card.Id, card.Version, ctx.Source.Id, ctx.Source.Version));
                break;
            case AtPlayersNextEndStep an:
            {
                var whose = an.Whose.Kind == SubjectKind.EachOpponent
                    ? await ChooseOpponentAsync(ctx.Controller, ctx.Source, $"{ctx.Source.Name}: choose an opponent")
                    : PlayersFor(an.Whose, ctx).Cast<PlayerId?>().FirstOrDefault();
                if (whose is not { } watched) break;
                Emit(new ChoiceMade(ctx.Source.Id, State.GetPlayer(watched).Name));
                var aboutCard = an.About is { } endStepAbout && CardsFor(endStepAbout, ctx).FirstOrDefault() is { } aboutIt ? (aboutIt.Id, aboutIt.Version) : ((CardId, int)?)null;
                State.AtPlayersNextEndStep.Add((new DelayedTrigger(ctx.Source.Id, an.Ability, ctx.Controller, 0)
                    { SourceTransforms = ctx.Source.TransformCount, SourceVersion = ExpectedSourceVersion(ctx), AboutCard = aboutCard }, watched, State.TurnNumber, State.Step == Step.End));
                break;
            }
            case MoveCounterOfEachMissingKind mc:
            {
                var from = CardsFor(mc.From, ctx).FirstOrDefault();
                var to = mc.To.Kind == SubjectKind.Self ? (SourceOnBattlefield(ctx) ? ctx.Source : null) : CardsFor(mc.To, ctx).FirstOrDefault();
                if (from is null || to is null) break;
                foreach (var kind in from.Counters.Where(kv => kv.Value > 0 && to.CounterCount(kv.Key) == 0).Select(kv => kv.Key).ToList())
                {
                    RemoveCountersFrom(from, kind, 1);
                    PutCounters(to, kind, 1, ctx.Controller);
                }
                break;
            }
            case MoveChosenCounters mcc:
            {
                var from = mcc.From.Kind == SubjectKind.Self ? (SourceOnBattlefield(ctx) ? ctx.Source : null) : CardsFor(mcc.From, ctx).FirstOrDefault();
                var to = CardsFor(mcc.To, ctx).FirstOrDefault();
                if (mcc.FromEach is { } sources)
                {
                    if (to is null || to.Zone != Zone.Battlefield) break;
                    // Every amount is chosen first, then the counters move together.
                    var moves = new List<(Card From, CounterKind Kind, int Count)>();
                    foreach (var source in State.Battlefield.Select(State.GetCard).Where(c => c.Id != to.Id && Matches(sources, c, c.Controller, ctx.Source, ctx.Controller)).ToList())
                        foreach (var kind in source.Counters.Where(kv => kv.Value > 0 && (mcc.Kind is null || kv.Key == mcc.Kind)).Select(kv => kv.Key).ToList())
                        {
                            int count = await ControllerOf(ctx.Controller).ChooseNumberAsync(ViewFor(ctx.Controller),
                                new NumberRequest($"Move how many {CounterName(kind)} counters from {source.Name} onto {to.Name}?", ctx.Source.Id, 0, source.CounterCount(kind)));
                            Require(count >= 0 && count <= source.CounterCount(kind), "Choose how many counters to move.");
                            if (count > 0) moves.Add((source, kind, count));
                        }
                    foreach (var (source, kind, count) in moves)
                    {
                        RemoveCountersFrom(source, kind, count);
                        PutCounters(to, kind, count, ctx.Controller);
                    }
                    if (moves.Count > 0) await ApplyAllAsync(mcc.Then, ctx);
                    break;
                }
                if (from is null || to is null) break;
                int moved = 0;
                if (mcc.Single)
                {
                    var kinds = from.Counters.Where(kv => kv.Value > 0).Select(kv => kv.Key).ToList();
                    if (kinds.Count == 0) break;
                    int pick = kinds.Count == 1 ? 0 : await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller), new OptionRequest(
                        $"Move which counter from {from.Name} onto {to.Name}?", ctx.Source.Id, kinds.Select(k => $"A {CounterName(k)} counter").ToList(), OptionKind.Other));
                    Require(pick >= 0 && pick < kinds.Count, "Choose a kind of counter.");
                    RemoveCountersFrom(from, kinds[pick], 1);
                    PutCounters(to, kinds[pick], 1, ctx.Controller);
                    await ApplyAllAsync(mcc.Then, ctx);
                    break;
                }
                foreach (var kind in from.Counters.Where(kv => kv.Value > 0).Select(kv => kv.Key).ToList())
                {
                    int n = await ControllerOf(ctx.Controller).ChooseNumberAsync(ViewFor(ctx.Controller),
                        new NumberRequest($"Move how many {CounterName(kind)} counters from {from.Name} onto {to.Name}?", ctx.Source.Id, 0, from.CounterCount(kind)));
                    Require(n >= 0 && n <= from.CounterCount(kind), "Choose how many counters to move.");
                    if (n == 0) continue;
                    RemoveCountersFrom(from, kind, n);
                    PutCounters(to, kind, n, ctx.Controller);
                    moved += n;
                }
                if (moved > 0) await ApplyAllAsync(mcc.Then, ctx); // "one or more … If you do"
                break;
            }
            case Simultaneously sim:
            {
                BeginSimultaneous();
                // Damage dealt by its effects is one damage event (rule 120): replacement effects see it whole.
                bool collects = _damageBatch is null;
                if (collects) _damageBatch = new();
                try { await ApplyAllAsync(sim.Effects, ctx); }
                finally
                {
                    if (collects)
                    {
                        var batch = _damageBatch!;
                        _damageBatch = null;
                        if (batch.Count > 0) await DealDamageEventAsync(batch);
                    }
                }
                EndSimultaneous();
                break;
            }
            case RevealTop rt:
            {
                var player = State.GetPlayer(ctx.Controller);
                if (player.Library.Count == 0) break;
                if (rt.LookFirst)
                {
                    // Kinship: look at it; only a matching card may be revealed.
                    var looked = State.GetCard(player.Library[0]);
                    Look(ctx.Controller, new[] { looked.Id });
                    if (!rt.RevealAny && !Matches(rt.Filter with { Controller = ControllerFilter.Any }, looked, ctx.Controller, ctx.Source, ctx.Controller)) break;
                    if (rt.Optional && !await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"Reveal {looked.Name}?", looked.Id))) break;
                }
                else if (rt.Optional && !await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest("Reveal the top card of your library?", ctx.Source.Id))) break;
                var top = State.GetCard(player.Library[0]);
                Emit(new CardsRevealed(ctx.Controller, new[] { top.Id }));
                bool hit = Matches(rt.Filter with { Controller = ControllerFilter.Any }, top, ctx.Controller, ctx.Source, ctx.Controller);
                if (!hit && rt.Else is null) break;
                ctx.Results.Found.Add(top.Id);
                ctx.Results.FoundStats[top.Id] = (top.Power, top.Toughness);
                await ApplyAllAsync(hit ? rt.Effects : rt.Else!, ctx);
                break;
            }
            case DamageCantBePreventedThisTurn:
                State.DamageCantBePreventedTurn = State.TurnNumber;
                break;
            case PutOneExiledOntoBattlefield putOne:
            {
                var exiledHere = ctx.Results.Exiled.Select(State.GetCard)
                    .Where(c => c.Zone == Zone.Exile && Matches(putOne.Filter with { Controller = ControllerFilter.Any }, c, ctx.Controller, ctx.Source, ctx.Controller)).ToList();
                ctx.Results.Found.Clear();
                if (exiledHere.Count == 0) break;
                if (putOne.All)
                {
                    BeginEnteringTogether();
                    foreach (var card in exiledHere)
                    {
                        await MoveCardAsync(card.Id, Zone.Battlefield, controller: ctx.Controller);
                        if (State.GetCard(card.Id).Zone == Zone.Battlefield) { ctx.Results.Found.Add(card.Id); ctx.Results.Entered.Add(card.Id); }
                    }
                    EndEnteringTogether();
                    break;
                }
                var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest($"{ctx.Source.Name}: you may put one of these onto the battlefield",
                    ctx.Source.Id, exiledHere.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller, reveal: true)).ToList(), 0, 1, CardChoicePurpose.ToBattlefield));
                Require(pick.Count <= 1 && pick.All(id => exiledHere.Any(c => c.Id == id)), "Choose one of the exiled cards.");
                foreach (var id in pick)
                {
                    await MoveCardAsync(id, Zone.Battlefield, controller: ctx.Controller);
                    if (State.GetCard(id).Zone == Zone.Battlefield) ctx.Results.Found.Add(id);
                }
                break;
            }
            case TurnFaceUpElseExileCast upOrCast:
                foreach (var card in CardsFor(upOrCast.What, ctx).Where(c => c.Zone == Zone.Battlefield && c.TurnedFaceDown).ToList())
                {
                    if (!CantBeTurnedFaceUp(card) && !card.PrintedDefinition.Types.HasFlag(CardType.Instant) && !card.PrintedDefinition.Types.HasFlag(CardType.Sorcery))
                    {
                        await CopyAsTurnedFaceUpAsync(card);
                        TurnFaceUpNow(card, ctx.Controller);
                        continue;
                    }
                    await MoveCardAsync(card.Id, Zone.Exile);
                    if (State.GetCard(card.Id).Zone == Zone.Exile) await CastAnyNumberFreeAsync(ctx, new List<CardId> { card.Id }, 1, "the exiled card");
                }
                break;
            case LingeringRestrict lr:
                foreach (var card in CardsFor(lr.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                    State.LingeringRestrictions.Add(new LingeringRestriction(card.Id, card.Version, ctx.Controller)
                        { Goad = lr.Goad, CantAttack = lr.CantAttackYou, CantBlockCreatures = lr.CantBlockYourCreatures, WhileCounter = lr.WhileCounter });
                RecomputeContinuousEffects();
                break;
            case EachPlayerMayPutCounters eachPut:
            {
                var got = new List<Card>();
                foreach (var player in State.ApnapOrder().Where(p => !State.GetPlayer(p).HasLost).ToList())
                {
                    var creatures = State.PermanentsControlledBy(player).Where(c => c.IsCreature).ToList();
                    if (creatures.Count == 0) continue;
                    var pick = await ControllerOf(player).ChooseCardsAsync(ViewFor(player), new CardChoiceRequest(
                        $"{ctx.Source.Name}: you may put {eachPut.Count} +1/+1 counters on a creature you control", ctx.Source.Id,
                        creatures.Select(c => ViewBuilder.Card(State, c.Id, player)).ToList(), 0, 1, CardChoicePurpose.Keep));
                    Require(pick.Count <= 1 && pick.All(id => creatures.Any(c => c.Id == id)), "Choose a creature you control, or none.");
                    if (pick.Count == 0) continue;
                    var chosen = State.GetCard(pick[0]);
                    int before = chosen.CounterCount(CounterKind.PlusOnePlusOne);
                    PutCounters(chosen, CounterKind.PlusOnePlusOne, eachPut.Count, player);
                    if (chosen.CounterCount(CounterKind.PlusOnePlusOne) > before) got.Add(chosen);
                    if (eachPut.CantAttackYou && player != ctx.Controller && !State.CantAttackUntilProtectedsTurn.Contains((player, ctx.Controller)))
                        State.CantAttackUntilProtectedsTurn.Add((player, ctx.Controller));
                }
                if (eachPut.GoadThem)
                    foreach (var card in got.Where(c => c.Zone == Zone.Battlefield))
                    {
                        State.Goads.Add((card.Id, card.Version, ctx.Controller));
                        Emit(new ChoiceMade(card.Id, "goaded"));
                    }
                break;
            }
            case Ungoad ungoad:
                foreach (var card in CardsFor(ungoad.What, ctx).ToList())
                {
                    State.Goads.RemoveAll(g => g.Card == card.Id);
                    State.GoadsForever.RemoveAll(g => g.Card == card.Id);
                    for (int i = 0; i < State.LingeringRestrictions.Count; i++)
                        if (State.LingeringRestrictions[i] is { Goad: true } lr && lr.Card == card.Id)
                            State.LingeringRestrictions[i] = lr with { Goad = false };
                    RecomputeContinuousEffects();
                }
                break;
            case LookAtFaceDown lfd:
            {
                var looked = CardsFor(lfd.What, ctx).Where(c => c.Zone == Zone.Battlefield && c.TurnedFaceDown && c.Controller != ctx.Controller).ToList();
                if (looked.Count == 0) break;
                Look(ctx.Controller, looked.Select(c => c.Id));
                Emit(new Events.ChoiceMade(ctx.Source.Id,
                    $"{State.GetPlayer(ctx.Controller).Name} looks at {looked.Count} face-down creature{(looked.Count == 1 ? "" : "s")}") { Sentence = true });
                break;
            }
            case LookAtFaceDownThisTurn:
                State.GetPlayer(ctx.Controller).LooksAtFaceDownTurn = State.TurnNumber;
                break;
            case PlayersCantGainLifeThisTurn { OpponentsOnly: true }:
                State.OpponentsCantGainLifeThisTurn.Add((ctx.Controller, State.TurnNumber));
                break;
            case PlayersCantGainLifeThisTurn:
                State.PlayersCantGainLifeTurn = State.TurnNumber;
                break;
            case RestartGame restart:
            {
                var exiledWith = (ctx.Source.Id, ctx.SourceVersion ?? ctx.Source.Version);
                var held = restart.KeepExiledWithSource is { } keep
                    ? State.Cards.Values.Where(c => c.Zone == Zone.Exile && c.ExiledWith == exiledWith && !c.Definition.IsToken
                                                    && Matches(keep with { Controller = ControllerFilter.Any }, c, c.Owner, ctx.Source, ctx.Controller))
                        .Select(c => c.Id).OrderBy(id => id.Value).ToList()
                    : new List<CardId>();
                throw new GameRestartException(ctx.Controller, held);
            }
            case ExileTopLandOrCastFree omen:
                foreach (var pid in PlayersFor(omen.Who, ctx).Distinct().ToList())
                {
                    var exiler = State.GetPlayer(pid);
                    if (exiler.Library.Count == 0) continue;
                    var top = exiler.Library[0];
                    await MoveCardAsync(top, Zone.Exile);
                    var exiled = State.GetCard(top);
                    if (exiled.Zone != Zone.Exile) continue;
                    ctx.Results.Exiled.Add(top);
                    if (exiled.Is(CardType.Land))
                    {
                        await MoveCardAsync(top, Zone.Battlefield, controller: pid);
                        continue;
                    }
                    // "Casts it … if able": the cast isn't optional; a cast backed out of is asked again while it can still be cast.
                    for (int tries = 0; tries < 20; tries++)
                    {
                        exiled = State.GetCard(top);
                        if (exiled.Zone != Zone.Exile || !HasLegalTargets(CastingTargets(exiled.Definition), pid, top)) break;
                        int cancelsBefore = _playerCancels;
                        if (await CastNowWithoutPayingAsync(exiler, top) || _playerCancels == cancelsBefore) break;
                    }
                }
                break;
            case PermanentsEnterTappedThisTurn:
                State.PermanentsEnterTappedTurn = State.TurnNumber;
                break;
            case Suspect suspect:
                foreach (var card in CardsFor(suspect.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                {
                    if (card.Suspected == !suspect.No) continue;
                    if (!suspect.No && CantBecomeSuspected(card)) continue;
                    card.Suspected = !suspect.No;
                    RecomputeContinuousEffects();
                    Emit(new Suspected(card.Id, ctx.Controller, suspect.No));
                }
                break;
            case Cloak { FromHand: true } cloakHand:
                foreach (var player in PlayersFor(cloakHand.Who, ctx).ToList())
                {
                    var hand = State.GetPlayer(player).Hand.ToList();
                    if (hand.Count == 0) continue;
                    int n = Math.Min(cloakHand.Count, hand.Count);
                    var picked = await ControllerOf(player).ChooseCardsAsync(ViewFor(player), new CardChoiceRequest($"Choose {n} card{(n == 1 ? "" : "s")} from your hand to cloak", ctx.Source.Id,
                        hand.Select(id => ViewBuilder.Card(State, id, player)).ToList(), n, n, CardChoicePurpose.ToBattlefield));
                    Require(picked.Count == n && picked.Distinct().Count() == n && picked.All(hand.Contains), "Choose cards from your hand.");
                    foreach (var id in picked)
                        if (await CloakAsync(player, id) is { } cloakedFromHand) ctx.Results.Created.Add(cloakedFromHand);
                }
                break;
            case Cloak cloak:
                foreach (var player in PlayersFor(cloak.Who, ctx).ToList())
                    foreach (var owner in cloak.FromLibraryOf is { } of ? PlayersFor(of, ctx).ToList() : new List<PlayerId> { player })
                        for (int i = 0; i < cloak.Count; i++)
                            if (State.GetPlayer(owner).Library is { Count: > 0 } library && await CloakAsync(player, library[0]) is { } cloaked) ctx.Results.Created.Add(cloaked);
                break;
            case TurnFaceDown tfd:
                foreach (var card in CardsFor(tfd.What, ctx).Where(c => c.Zone == Zone.Battlefield && !c.TurnedFaceDown && !HasDoubleFacedPart(c)).ToList())
                {
                    card.TurnedFaceDown = true;
                    if (card.CopyEndsWhenTurnedFaceDown) (card.CopiedDefinition, card.CopyEndsWhenTurnedFaceDown) = (null, false);
                    card.FaceDownAs = null;
                    card.KnownTo.Add(card.Controller);
                    RecomputeContinuousEffects();
                    Emit(new ChoiceMade(card.Id, "turned face down"));
                }
                break;
            case CloakCards cloakCards:
                foreach (var card in CardsFor(cloakCards.What, ctx).Where(c => c.Zone != Zone.Battlefield && c.Zone != Zone.Stack).ToList())
                    if (await CloakAsync(ctx.Controller, card.Id) is { } cloakedCard) ctx.Results.Created.Add(cloakedCard);
                break;
            case ManifestOneOfTop oneOfTop:
                if (await ManifestOneOfTopAsync(ctx.Controller, ctx.Source.Id, oneOfTop.Look) is { } manifestedTop) ctx.Results.Created.Add(manifestedTop);
                break;
            case ManifestCards manifestCards:
            {
                var pile = CardsFor(manifestCards.What, ctx).Where(c => c.Zone != Zone.Battlefield && c.Zone != Zone.Stack).ToList();
                Rng.Shuffle(pile);
                foreach (var card in pile)
                    if (await ManifestAsync(ctx.Controller, card.Id) is { } manifestedCard) ctx.Results.Created.Add(manifestedCard);
                break;
            }
            case Goad gd:
                foreach (var card in CardsFor(gd.What, ctx).ToList())
                {
                    if (gd.WhileSource)
                    {
                        if (SourceOnBattlefield(ctx) && (!gd.WhileYouControlSource || ctx.Source.Controller == ctx.Controller))
                            State.LingeringRestrictions.Add(new LingeringRestriction(card.Id, card.Version, ctx.Controller)
                                { Goad = true, WhileSource = (ctx.Source.Id, ctx.Source.Version), WhilePlayerControlsSource = gd.WhileYouControlSource });
                        RecomputeContinuousEffects();
                    }
                    else (gd.ForRestOfGame ? State.GoadsForever : State.Goads).Add((card.Id, card.Version, ctx.Controller));
                    Emit(new ChoiceMade(card.Id, "goaded"));
                }
                break;
            case EachToADifferentOpponent eo:
            {
                var left = State.OpponentsOf(ctx.Controller).ToList();
                long stamp = NewTimestamp();
                foreach (var card in CardsFor(eo.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                {
                    if (left.Count == 0) break;
                    var chosen = await ChooseOpponentAsync(ctx.Controller, ctx.Source, $"Choose the opponent who gains control of {card.Name}", left) ?? left[0];
                    left.Remove(chosen);
                    State.ControlEffects.Add(new ControlEffect(card.Id, card.Version, chosen, stamp) { MadeOnTurn = State.TurnNumber });
                    Emit(new ChoiceMade(card.Id, State.GetPlayer(chosen).Name));
                }
                RecomputeContinuousEffects();
            }
                break;
            case ProtectionFromChosenType pt:
            {
                var types = ChoosableCardTypes;
                foreach (var card in CardsFor(pt.What, ctx).ToList())
                {
                    int pick = await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller),
                        new OptionRequest($"{card.Name} gains protection from which card type?", ctx.Source.Id, types.Select(t => t.ToString().ToLowerInvariant()).ToList(), OptionKind.Other));
                    Require(pick >= 0 && pick < types.Length, "Choose a card type.");
                    State.UntilEndOfTurn.Add(new UntilEndOfTurnEffect(card.Id, card.Version, 0, 0, Array.Empty<Keyword>()) { ProtectionFromTypes = types[pick], Timestamp = NewTimestamp() });
                }
                break;
            }
            case ProtectionFromColorsOf pc:
            {
                var of = pc.Of.Kind == SubjectKind.Target && ctx.ChosenAt(pc.Of.Index)?.Card is { } chosenId ? State.GetCard(chosenId) : CardsFor(pc.Of, ctx).FirstOrDefault();
                if (of is null) break;
                var colors = (of.Zone == Zone.Battlefield || of.LastKnownInfo is null ? of.Colors : of.LastKnownInfo.Colors);
                var keywords = colors.Select(Keywords.ProtectionFrom).OfType<Keyword>().ToList();
                if (keywords.Count == 0) break;
                foreach (var card in CardsFor(pc.What, ctx).ToList())
                    State.UntilEndOfTurn.Add(new UntilEndOfTurnEffect(card.Id, card.Version, 0, 0, keywords) { Timestamp = NewTimestamp() });
                break;
            }
            case ExileHand exileHand:
                BeginSimultaneous();
                foreach (var who in PlayersFor(exileHand.Who, ctx).Distinct().ToList())
                    foreach (var id in State.GetPlayer(who).Hand.ToList())
                    {
                        await MoveCardAsync(id, Zone.Exile, faceDown: exileHand.FaceDown);
                        if (State.GetCard(id).Zone != Zone.Exile) continue;
                        ctx.Results.Exiled.Add(id);
                        if (exileHand.Linked) State.GetCard(id).ExiledWith = (ctx.Source.Id, ctx.SourceVersion ?? ctx.Source.Version);
                    }
                EndSimultaneous();
                break;
            case GrantJumpStart gjs:
                foreach (var card in CardsFor(gjs.What, ctx).Where(c => c.Zone == Zone.Graveyard).ToList())
                    State.JumpStartGranted.Add((card.Id, card.Version, State.TurnNumber));
                break;
            case WhenLeaves wl:
                foreach (var card in CardsFor(wl.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                    State.WhenLeaves.Add(new LeavesWatch(card.Id, card.Version, ctx.Source.Id, ctx.Controller,
                        new TriggeredAbility { Trigger = TriggerEvent.LeavesBattlefield, Effects = wl.Effects, Text = wl.Text },
                        wl.CarryExiled ? ctx.Results.Exiled.ToList() : wl.CarryExiledForCost ? ctx.Results.ExiledForCost.ToList() : new List<CardId>()));
                break;
            case TurnExiledFaceUp turnUp:
                foreach (var card in CardsFor(turnUp.What, ctx).Where(c => c.Zone == Zone.Exile).ToList())
                {
                    if (card.FaceDown)
                    {
                        card.FaceDown = false;
                        RevealToAll(new[] { card.Id });
                        Emit(new CardsRevealed(card.Owner, new[] { card.Id }));
                    }
                    ctx.Results.Found.Add(card.Id);
                }
                break;
            case ExileHandDownTo eh:
                foreach (var who in PlayersFor(eh.Who, ctx).ToList())
                {
                    var hand = State.GetPlayer(who).Hand;
                    int excess = hand.Count - eh.Keep;
                    if (excess <= 0) continue;
                    var options = hand.Select(id => ViewBuilder.Card(State, id, who)).ToList();
                    var chosen = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest($"Exile {excess} card{(excess == 1 ? "" : "s")} from your hand", ctx.Source.Id, options, excess, excess, CardChoicePurpose.Discard));
                    Require(chosen.Count == excess && chosen.Distinct().Count() == excess && chosen.All(hand.Contains), $"Exile exactly {excess} cards from your hand.");
                    foreach (var id in chosen) await MoveCardAsync(id, Zone.Exile);
                }
                break;
            case AddChosenCounter acc:
                foreach (var card in CardsFor(acc.What, ctx).ToList())
                {
                    var names = acc.Kinds.Select(CounterName).ToList();
                    int pick = acc.Kinds.Count == 1 ? 0 : await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller),
                        new OptionRequest($"{ctx.Source.Name}: choose a counter to put on {card.Name}", ctx.Source.Id, names, OptionKind.Other));
                    Require(pick >= 0 && pick < acc.Kinds.Count, "Choose one of the listed counters.");
                    PutCounters(card, acc.Kinds[pick], 1, ctx.Controller);
                }
                break;
            case AddCountersOfTriggeredKinds act:
                BeginSimultaneous();
                foreach (var card in CardsFor(act.What, ctx).ToList())
                    foreach (var kind in ctx.Trigger?.CounterKinds ?? new List<CounterKind>())
                        PutCounters(card, kind, act.SameNumber ? Math.Max(1, ctx.Trigger?.Amount ?? 1) : 1, ctx.Controller);
                EndSimultaneous();
                break;
            case ChooseOneEffect { UpTo: { } upTo } cu:
            {
                int max = Math.Min(Eval(upTo, ctx), cu.Choices.Count);
                if (max <= 0) break;
                var answer = await ControllerOf(ctx.Controller).ChooseModesAsync(ViewFor(ctx.Controller), new ModeRequest(ctx.Source.Id,
                    $"{ctx.Source.Name}: choose up to {max}", cu.Choices.Select(c => c.Text).ToList(), Enumerable.Range(0, cu.Choices.Count).ToList(), 0, max, false)) ?? new List<int>();
                Require(answer.Count <= max && answer.Distinct().Count() == answer.Count && answer.All(i => i >= 0 && i < cu.Choices.Count), $"Choose up to {max} different options.");
                foreach (var i in answer.OrderBy(i => i)) await ApplyAllAsync(cu.Choices[i].Effects, ctx);
                break;
            }
            case ChooseOneEffect { AtRandom: true } random:
            {
                int at = Rng.Next(random.Choices.Count);
                Emit(new ChoiceMade(ctx.Source.Id, $"{random.Choices[at].Text} (chosen at random)"));
                await ApplyAllAsync(random.Choices[at].Effects, ctx);
                break;
            }
            case ChooseOneEffect co:
            {
                int pick = await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller),
                    new OptionRequest($"{ctx.Source.Name}: choose one", ctx.Source.Id, co.Choices.Select(c => c.Text).ToList(), OptionKind.Other));
                Require(pick >= 0 && pick < co.Choices.Count, "Choose one of the listed options.");
                await ApplyAllAsync(co.Choices[pick].Effects, ctx);
                break;
            }
            case Amass am:
                foreach (var player in PlayersFor(am.Who, ctx).ToList())
                    await AmassAsync(player, am, Eval(am.Count, ctx), ctx);
                break;
            case CreateTokens t:
            {
                int count = Eval(t.Count, ctx);
                if (t.Investigate)
                    foreach (var investigator in PlayersFor(t.Controller, ctx).ToList())
                        for (int i = 0; i < count; i++)
                        {
                            State.GetPlayer(investigator).InvestigatedThisTurn++;
                            Emit(new Investigated(investigator, State.GetPlayer(investigator).InvestigatedThisTurn));
                        }
                if (t.PowerAndToughness is { } size)
                {
                    int n = Eval(size, ctx);
                    t = t with { Token = t.Token with { Power = n, Toughness = n } };
                }
                if (t.Stats is { } stats) t = t with { Token = t.Token with { Power = Eval(stats.Power, ctx), Toughness = Eval(stats.Toughness, ctx) } };
                if (t.WithTriggersOfExiledForCost)
                    t = t with
                    {
                        Token = t.Token with
                        {
                            Abilities = t.Token.Abilities.Concat(ctx.Results.ExiledForCost.Append(ctx.Source.Id).Distinct().Select(State.GetCard).Where(c => c.Zone == Zone.Exile)
                                .SelectMany(c => c.PrintedDefinition.Abilities.OfType<TriggeredAbility>())).ToList(),
                        },
                    };
                if (t.ForEachOpponentMustAttack)
                {
                    foreach (var opponent in State.ApnapOrder().Where(o => State.OpponentsOf(ctx.Controller).Contains(o)).ToList())
                        foreach (var token in (await CreateTokenEventAsync(ctx.Controller, t.Token, count, t.Tapped, ctx.Source)).Originals)
                        {
                            ctx.Results.Created.Add(token);
                            var made = State.GetCard(token);
                            State.AttackPlayerRequirements.Add((token, made.Version, opponent, State.TurnNumber));
                            if (t.HasteUntilEndOfTurn)
                                State.UntilEndOfTurn.Add(new UntilEndOfTurnEffect(token, made.Version, 0, 0, new[] { Keyword.Haste }) { Timestamp = NewTimestamp() });
                        }
                    break;
                }
                if (t.AttackingEachOpponent)
                {
                    foreach (var opponent in State.ApnapOrder().Where(o => State.OpponentsOf(ctx.Controller).Contains(o)).ToList())
                        foreach (var token in (await CreateTokenEventAsync(ctx.Controller, t.Token, count, true, ctx.Source)).Originals)
                        {
                            ctx.Results.Created.Add(token);
                            if (State.Combat is not { } eachCombat || State.GetCard(token).Controller != State.ActivePlayer) continue;
                            var walkers = State.PermanentsControlledBy(opponent).Where(c => c.Is(CardType.Planeswalker)).ToList();
                            CardId? walker = null;
                            if (walkers.Count > 0)
                            {
                                var labels = walkers.Select(w => w.Name).Prepend(State.GetPlayer(opponent).Name).ToList();
                                int pick = await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller), new OptionRequest(
                                    "The token attacks that player or a planeswalker they control", token, labels, OptionKind.Other));
                                Require(pick >= 0 && pick < labels.Count, "Choose what the token attacks.");
                                walker = pick == 0 ? null : walkers[pick - 1].Id;
                            }
                            eachCombat.Attacks.Add(new AttackInfo { Attacker = token, Defender = opponent, Planeswalker = walker });
                        }
                    break;
                }
                foreach (var player in PlayersFor(t.Controller, ctx).ToList())
                {
                    // An Aura token made "attached to" something: one batch per host it can enchant (the first one, or each with
                    // AttachToEach); none when there is no such host (303.4h).
                    var hosts = new List<Card?> { null };
                    if (t.AttachTo is { } hostSubject && t.Token.EnchantTarget is { } enchantSpec)
                    {
                        var probe = new Card(new CardId(-1), t.Token, player) { Zone = Zone.Battlefield };
                        var legal = CardsFor(hostSubject, ctx).Where(h => h.Zone == Zone.Battlefield && CanEnchant(probe, enchantSpec, h)).Distinct().ToList();
                        hosts = (t.AttachToEach ? legal : legal.Take(1)).Cast<Card?>().ToList();
                    }
                    foreach (var host in hosts)
                    foreach (var token in (await CreateTokenEventAsync(player, NamingCreator(t.Token, ctx), count, t.Tapped, ctx.Source)).Originals)
                    {
                        ctx.Results.Created.Add(token);
                        if (host is { Zone: Zone.Battlefield } && State.GetCard(token) is { Definition.EnchantTarget: not null } auraToken)
                        {
                            BecomeAttached(auraToken, host.Id); await ChooseCopiedOnAttachAsync(auraToken); // a new timestamp as it becomes attached (rule 613.7e)
                        }
                        bool attacker = State.GetCard(token).Controller == State.ActivePlayer; // only the attacking player's creatures attack (rule 506.3a)
                        if (t.AttackingTriggerDefender && attacker && State.Combat is { } defenderCombat && ctx.Trigger?.Defender is { } attackedPlayer)
                            defenderCombat.Attacks.Add(new AttackInfo { Attacker = token, Defender = attackedPlayer });
                        // "Tapped and attacking": attacking what the creature the trigger was about attacks.
                        else if (t.Attacking && !t.AttackingChosenDefender && attacker && State.Combat is { } combat && ctx.Trigger?.Subject is { } attackerId && combat.FindAttack(attackerId) is { } attack)
                            combat.Attacks.Add(new AttackInfo { Attacker = token, Defender = attack.Defender, Planeswalker = attack.Planeswalker, Battle = attack.Battle });
                        else if (t.Attacking && attacker && State.Combat is { } openCombat)
                            openCombat.Attacks.Add(await AttackFor(State.GetCard(token), ctx));
                        if (t.BlockingTriggered && ctx.Trigger is { Subject: { } blockedOne } about && State.GetCard(blockedOne).Version == about.SubjectVersion) EnterBlocking(State.GetCard(token), blockedOne);
                        if (t.SacrificeAtEndOfCombat) State.SacrificeAtEndOfCombat.Add((token, State.GetCard(token).Version));
                        if (t.ExileAtEndOfCombat) State.ExileAtEndOfCombat.Add((token, State.GetCard(token).Version));
                        // Marked as made during an end step, so only the controller's end step of a later turn counts.
                        if (t.SacrificeAtEndStepOfYourNextTurn)
                            State.AtPlayersNextEndStep.Add((new DelayedTrigger(ctx.Source.Id, SacrificeThatToken, ctx.Controller, 0) { AboutCard = (token, State.GetCard(token).Version) },
                                ctx.Controller, State.TurnNumber, true));
                        if (t.SacrificeAtYourNextUpkeep)
                            State.AtNextUpkeep.Add(new DelayedTrigger(ctx.Source.Id, SacrificeThatToken, ctx.Controller, 0)
                                { AboutCard = (token, State.GetCard(token).Version), OnlyAtUpkeepOf = ctx.Controller });
                        if (t.HasteUntilEndOfTurn)
                            State.UntilEndOfTurn.Add(new UntilEndOfTurnEffect(token, State.GetCard(token).Version, 0, 0, new[] { Keyword.Haste }) { Timestamp = NewTimestamp() });
                    }
                }
            }
                break;
            case CantBecomeMonarchThisTurn cbm:
                foreach (var player in PlayersFor(cbm.Who, ctx).ToList()) State.GetPlayer(player).CantBecomeMonarchTurn = State.TurnNumber;
                break;
            case BecomeMonarch bm:
            {
                // "Its controller": the creature's controller, as it last existed if it left the battlefield.
                var who = bm.Who.Kind == SubjectKind.Triggered
                    ? (ctx.Trigger?.Subject is { } monarchMaker ? new[] { ControllerOrLastKnown(State.GetCard(monarchMaker), ctx.Trigger.SubjectVersion) } : Array.Empty<PlayerId>())
                    : PlayersFor(bm.Who, ctx).ToArray();
                foreach (var player in who.Take(1)) BecomeMonarch(player);
                break;
            }
            case ExileUntilOpponentIsMonarch eum:
                foreach (var card in CardsFor(eum.What, ctx).ToList())
                {
                    await MoveCardAsync(card.Id, Zone.Exile);
                    if (card.Zone == Zone.Exile && !card.Definition.IsToken) State.ExiledUntilOpponentIsMonarch.Add((card.Id, card.Version, ctx.Controller));
                }
                break;
            case PlayerMayPay pmp:
                foreach (var player in PlayersFor(pmp.Who, ctx).ToList())
                {
                    int amount = Math.Max(0, Eval(pmp.Generic, ctx with { AffectedPlayer = player }));
                    var cost = new ManaCost(amount, Array.Empty<ManaType>());
                    bool paid = amount == 0
                        ? await ControllerOf(player).ChooseYesNoAsync(ViewFor(player), new YesNoRequest($"{ctx.Source.Name}: pay {{0}}?", ctx.Source.Id))
                        : Payable(player, cost, null)
                          && await ControllerOf(player).ChooseYesNoAsync(ViewFor(player), new YesNoRequest($"{ctx.Source.Name}: pay {cost}?", ctx.Source.Id))
                          && await PayManaAsync(State.GetPlayer(player), ctx.Source.Id, cost, null);
                    if (!paid) await ApplyAllAsync(pmp.IfNot, ctx with { Trigger = (ctx.Trigger ?? new TriggerInfo()) with { Player = player } });
                }
                break;
            case PreventDamageThisTurn { To: { } shielded } pdt:
            {
                int? next = pdt.Next is { } nextQty ? Math.Max(0, Eval(nextQty, ctx)) : null;
                if (next == 0) break;
                // "By sources of the color of your choice": the color chosen earlier in this resolution.
                var bySources = pdt.Sources is { ChosenColor: true } ofColor && ctx.Source.ChosenColor is { } preventColor ? ofColor with { ChosenColor = false, Colors = new[] { preventColor } } : pdt.Sources;
                // "Prevent the next N damage that would be dealt to any target this turn": the target may be a player.
                if ((shielded.Kind == SubjectKind.You ? ctx.Controller : shielded.Kind == SubjectKind.Target ? ctx.TargetAt(shielded.Index)?.Player : null) is { } shieldedPlayer)
                {
                    State.PreventionShields.Add(new PreventionShield(State.TurnNumber, pdt.CombatOnly)
                        { ToPlayer = shieldedPlayer, ToPermanentsOf = pdt.ToYourPermanents ? ctx.Controller : null, SourceFilter = bySources, FilterController = ctx.Controller, Remaining = next, Controller = ctx.Controller, SourceCard = ctx.Source.Id, Id = NewTimestamp(),
                          // "If damage is prevented this way, this creature deals that much damage to target player."
                          WhenPrevented = pdt.WhenPrevented is { } toPlayerPrevented
                              ? new TriggeredAbility { Trigger = TriggerEvent.Reflexive, Effects = toPlayerPrevented, Text = pdt.WhenPreventedText ?? "If damage is prevented this way" } : null,
                          WhenPreventedImmediately = pdt.Immediately, Targets = ctx.Targets.Skip(ctx.TargetOffset).ToList() });
                    break;
                }
                foreach (var card in CardsFor(shielded, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                    State.PreventionShields.Add(new PreventionShield(State.TurnNumber, pdt.CombatOnly)
                        { ToObject = (card.Id, card.Version), SourceFilter = bySources, FilterController = ctx.Controller, CountersInstead = pdt.CountersInstead, Remaining = next, Controller = ctx.Controller, SourceCard = ctx.Source.Id, Id = NewTimestamp(),
                          UntilTurnOf = pdt.UntilYourNextTurn ? ctx.Controller : null,
                          // "For each 1 damage prevented this way, put a +1/+1 counter on that creature": part of the spell's effect (615.5), with its targets.
                          WhenPrevented = pdt.WhenPrevented is { } toPrevented
                              ? new TriggeredAbility { Trigger = TriggerEvent.Reflexive, Effects = toPrevented, Text = pdt.WhenPreventedText ?? "For each 1 damage prevented this way" } : null,
                          WhenPreventedImmediately = pdt.Immediately, Targets = ctx.Targets.Skip(ctx.TargetOffset).ToList() });
                break;
            }
            case AttacksSourceNextTurn asn:
                AddAttackSourceRequirements(asn, ctx);
                break;
            case PreventDamageThisTurn { FromChosenSource: true } chosenSource:
                if (await ChooseDamageSourceAsync(ctx, chosenSource.Sources) is { } dealing)
                    State.PreventionShields.Add(new PreventionShield(State.TurnNumber, chosenSource.CombatOnly)
                        { DealtBy = (dealing.Id, dealing.Version), ToPlayer = chosenSource.ToYou ? ctx.Controller : null, Controller = ctx.Controller, SourceCard = ctx.Source.Id, Id = NewTimestamp() });
                break;
            case PreventDamageThisTurn pdt:
                if (pdt.DealtBy is { } by)
                    foreach (var card in CardsFor(by, ctx).ToList())
                        State.PreventionShields.Add(new PreventionShield(State.TurnNumber, pdt.CombatOnly)
                            { DealtBy = (card.Id, card.Version), UntilTurnOf = pdt.UntilYourNextTurn ? ctx.Controller : null,
                              NextTimeOnly = pdt.NextTime, WholeEvent = pdt.NextTime, Controller = ctx.Controller, SourceCard = pdt.NextTime ? ctx.Source.Id : null, Id = pdt.NextTime ? NewTimestamp() : 0 });
                else State.PreventionShields.Add(new PreventionShield(State.TurnNumber, pdt.CombatOnly)
                {
                    UntilTurnOf = pdt.UntilYourNextTurn ? ctx.Controller : null,
                    SourceFilter = pdt.Sources, FilterController = ctx.Controller, ToPlayer = pdt.ToYou ? ctx.Controller : null, ToCreaturesOf = pdt.ToYourCreatures ? ctx.Controller : null,
                    ToPlaneswalkersOf = pdt.ToYourPlaneswalkers ? ctx.Controller : null, SourceNotControlledBy = pdt.SourcesNotYours ? ctx.Controller : null,
                    ToPermanentsOf = pdt.ToYourPermanents ? ctx.Controller : null, ToPlayersOnly = pdt.ToPlayersOnly, ToMatching = pdt.ToMatching,
                    ExceptSource = pdt.ExceptTarget && ctx.TargetAt(0)?.Card is { } spared ? (spared, State.GetCard(spared).Version) : null,
                    WhenPreventedImmediately = pdt.Immediately, Targets = ctx.Targets.Skip(ctx.TargetOffset).ToList(),
                    SourceControlledBy = pdt.SourcesControlledBy is { } theirSources ? PlayersFor(theirSources, ctx).Cast<PlayerId?>().FirstOrDefault() : null,
                    SourceOpponentsOf = pdt.SourcesOfOpponents ? ctx.Controller : null, Controller = ctx.Controller, SourceCard = ctx.Source.Id, Id = NewTimestamp(),
                    WhenCreatureDamagePrevented = pdt.WhenCreatureDamagePrevented is { } prevented
                        ? new TriggeredAbility { Trigger = TriggerEvent.Reflexive, Effects = prevented, Text = pdt.WhenPreventedText ?? "Whenever damage from a creature is prevented this way" }
                        : null,
                    // "For each 1 damage prevented this way, …": the reflexive ability's amount is the damage prevented.
                    WhenPrevented = pdt.WhenPrevented is { } anyPrevented
                        ? new TriggeredAbility { Trigger = TriggerEvent.Reflexive, Effects = anyPrevented, Text = pdt.WhenPreventedText ?? "For each 1 damage prevented this way" }
                        : null,
                });
                break;
            case TripleDamageThisTurn:
                State.DamageTripled.Add((ctx.Controller, State.TurnNumber));
                break;
            case DoubleDamageOfYourSourcesThisTurn:
                State.DamageDoubled.Add((ctx.Controller, State.TurnNumber));
                break;
            case CantLoseThisTurn:
                State.GetPlayer(ctx.Controller).CantLoseLifeTurn = State.TurnNumber;
                State.GetPlayer(ctx.Controller).CantLoseGameTurn = State.TurnNumber;
                break;
            case OwnersGainControl ogc:
            {
                long stamp = NewTimestamp();
                foreach (var card in State.Battlefield.Select(State.GetCard).Where(c => Matches(ogc.Filter with { Controller = ControllerFilter.Any }, c, c.Controller, ctx.Source, ctx.Controller)).ToList())
                    State.ControlEffects.Add(new ControlEffect(card.Id, card.Version, card.Owner, stamp) { MadeOnTurn = State.TurnNumber });
                RecomputeContinuousEffects();
                break;
            }
            case Repeat rp:
                for (int n = Eval(rp.Times, ctx); n > 0 && !State.IsGameOver; n--) await ApplyAllAsync(rp.Effects, rp.Fresh ? ctx with { Results = new EffectResults() } : ctx);
                break;
            case ProtectionFromOpponents po:
                foreach (var card in CardsFor(po.What, ctx).ToList())
                    (po.Permanent ? State.LastingEffects : State.UntilEndOfTurn).Add(new UntilEndOfTurnEffect(card.Id, card.Version, 0, 0, Array.Empty<Keyword>())
                    {
                        ProtectionFromPlayers = State.OpponentsOf(ctx.Controller).ToList(), Timestamp = NewTimestamp(),
                    });
                break;
            case ExileTopFaceDown etf:
                foreach (var whose in State.ApnapOrder().Where(PlayersFor(etf.Whose, ctx).ToList().Contains).ToList())
                {
                    if (State.GetPlayer(whose).Library.Count == 0) continue;
                    var topCard = State.GetPlayer(whose).Library[0];
                    if (!etf.Unseen) Look(ctx.Controller, new[] { topCard });
                    if (etf.Optional && !await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller),
                            new YesNoRequest($"Exile {State.GetCard(topCard).Name} face down?", topCard))) continue;
                    await MoveCardAsync(topCard, Zone.Exile, faceDown: true);
                    var hidden = State.GetCard(topCard);
                    if (hidden.Zone != Zone.Exile) continue;
                    if (!etf.Unseen) Look(ctx.Controller, new[] { topCard });
                    hidden.ExiledWith = (ctx.Source.Id, ctx.SourceVersion ?? ctx.Source.Version);
                    ctx.Results.Exiled.Add(topCard); // "the exiled card"
                }
                break;
            case PlayOneExiledWithThisFree pe:
            {
                int group = ++_playGroups;
                foreach (var hidden in State.Cards.Values.Where(c => c.Zone == Zone.Exile && c.ExiledWith is { } w && w.Source == ctx.Source.Id
                                                                     && w.Version == (ctx.SourceVersion ?? ctx.Source.Version)).ToList())
                    State.PlayableFromExile.Add(new PlayableFromExile(hidden.Id, hidden.Version, ctx.Controller, State.TurnNumber, WithoutPaying: !pe.Paying) { Group = group, CastOnly = pe.CastOnly });
                break;
            }
            case TakeCountersOfTriggered take:
            {
                // "Put those counters on [this / target permanent]": the counters it had as it left.
                var onto = take.Onto is { } ontoSubject ? CardsFor(ontoSubject, ctx).FirstOrDefault(c => c.Zone == Zone.Battlefield) : SourceOnBattlefield(ctx) ? ctx.Source : null;
                // The permanent the trigger is about, or this card itself ("when this dies, put its counters on …").
                var leftId = ctx.Trigger?.Subject ?? ctx.Source.Id;
                if (onto is null || State.GetCard(leftId).LastKnownInfo is not { } left) break;
                BeginSimultaneous();
                foreach (var (kind, n) in left.Counters.Where(kv => kv.Value > 0)) PutCounters(onto, kind, n, ctx.Controller);
                EndSimultaneous();
                break;
            }
            case MoveCounters mc:
            {
                var from = mc.From.Kind == SubjectKind.Self ? (SourceOnBattlefield(ctx) ? ctx.Source : null) : CardsFor(mc.From, ctx).FirstOrDefault();
                var to = CardsFor(mc.To, ctx).FirstOrDefault(c => c.Zone == Zone.Battlefield);
                if (from is null || to is null || from.Id == to.Id) break;
                int n = Math.Min(mc.Count, from.CounterCount(mc.Kind));
                if (n <= 0) break;
                from.Counters[mc.Kind] = from.CounterCount(mc.Kind) - n;
                PutCounters(to, mc.Kind, n, ctx.Controller);
                break;
            }
            case MoveAllCounters mac:
            {
                var from = mac.From.Kind == SubjectKind.Self ? (SourceOnBattlefield(ctx) ? ctx.Source : null) : CardsFor(mac.From, ctx).FirstOrDefault();
                var to = CardsFor(mac.To, ctx).FirstOrDefault();
                if (from is null || to is null || from.Id == to.Id) break;
                var moving = from.Counters.Where(kv => kv.Value > 0 && (mac.Kind is null || kv.Key == mac.Kind)).ToList();
                foreach (var (kind, _) in moving) from.Counters.Remove(kind);
                BeginSimultaneous();
                foreach (var (kind, n) in moving) PutCounters(to, kind, n, ctx.Controller);
                EndSimultaneous();
                ctx.Results.CountersRemoved += moving.Sum(m => m.Value); // the counters moved this way ("that much")
                break;
            }
            case MayBounceAnotherSharingType:
            {
                if (ctx.Trigger?.Subject is not { } enteredId || State.GetCard(enteredId) is not { Zone: Zone.Battlefield } entered) break;
                var permanentTypes = new[] { CardType.Artifact, CardType.Battle, CardType.Creature, CardType.Enchantment, CardType.Land, CardType.Planeswalker };
                var options = State.PermanentsControlledBy(ctx.Controller).Where(c => c.Id != entered.Id && permanentTypes.Any(t => c.Is(t) && entered.Is(t))).ToList();
                if (options.Count == 0) break;
                var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest($"You may return another permanent that shares a type with {entered.Name}", ctx.Source.Id,
                    options.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), 0, 1, CardChoicePurpose.ToHand));
                foreach (var id in pick.Where(id => options.Any(c => c.Id == id))) await MoveCardAsync(id, Zone.Hand);
                break;
            }
            case CopyCausedAbility:
            {
                if (ctx.Trigger is not { Subject: { } causer, CausedAbility: { } caused }) break;
                if (State.Stack.LastOrDefault(s => s is AbilityOnStack a && a.Source == causer && a.Ability is TriggeredAbility t
                                                   && (ReferenceEquals(t, caused) || (t.Trigger == caused.Trigger && t.Text == caused.Text))) is not AbilityOnStack original) break;
                IReadOnlyList<ChosenTarget> targets = original.Targets;
                if (original.Ability.Targets.Count > 0
                    && await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"Choose new targets for the copy of {original.Ability.Text}?", ctx.Source.Id)))
                    targets = await ChooseTargetsAsync(ctx.Controller, original.Ability, original.Source, original.Ability.Text, canCancel: true, exactCount: original.Targets.Count) ?? original.Targets;
                PushStack(original with { Controller = ctx.Controller, Targets = targets, Id = 0 });
                Emit(new AbilityTriggered(ctx.Controller, original.Source, $"Copy: {original.Ability.Text}"));
                break;
            }
            case CopyTriggeredAbility:
            {
                if (ctx.Trigger?.Amount is not { } stackId || State.Stack.FirstOrDefault(s => s.Id == stackId) is not AbilityOnStack original) break;
                IReadOnlyList<ChosenTarget> targets = original.Targets;
                if (original.Ability.Targets.Count > 0
                    && await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"Choose new targets for the copy of {original.Ability.Text}?", ctx.Source.Id)))
                    targets = await ChooseTargetsAsync(ctx.Controller, original.Ability, original.Source, original.Ability.Text, canCancel: true, exactCount: original.Targets.Count) ?? original.Targets;
                PushStack(original with { Controller = ctx.Controller, Targets = targets, Id = 0 });
                Emit(new AbilityTriggered(ctx.Controller, original.Source, $"Copy: {original.Ability.Text}"));
                break;
            }
            case SacrificeOthersReturnTheRest sort:
            {
                var filter = sort.Filter with { Controller = ControllerFilter.Any };
                var putThere = new HashSet<CardId>();
                BeginSimultaneous();
                foreach (var permanent in State.Battlefield.Select(State.GetCard).Where(c => c.Id != ctx.Source.Id && Matches(filter, c, c.Controller, ctx.Source, ctx.Controller)).ToList())
                {
                    await SacrificePermanentAsync(permanent.Id);
                    putThere.Add(permanent.Id);
                }
                EndSimultaneous();
                BeginEnteringTogether();
                foreach (var p in State.ApnapOrder().ToList())
                    foreach (var id in State.GetPlayer(p).Graveyard.Where(id => !putThere.Contains(id) && Matches(filter, State.GetCard(id), p, ctx.Source, ctx.Controller)).ToList())
                        await MoveCardAsync(id, Zone.Battlefield, controller: p);
                EndEnteringTogether();
                break;
            }
            case SwapGraveyardAndBattlefield swap:
            {
                var filter = swap.Filter with { Controller = ControllerFilter.Any };
                var exiled = new List<(PlayerId Player, CardId Card)>();
                foreach (var p in State.ApnapOrder().ToList())
                    foreach (var id in State.GetPlayer(p).Graveyard.Where(id => Matches(filter, State.GetCard(id), p, ctx.Source, ctx.Controller)).ToList())
                    {
                        await MoveCardAsync(id, Zone.Exile);
                        if (State.GetCard(id).Zone == Zone.Exile) exiled.Add((p, id));
                    }
                BeginSimultaneous();
                foreach (var permanent in State.Battlefield.Select(State.GetCard).Where(c => Matches(filter, c, c.Controller, ctx.Source, ctx.Controller)).ToList())
                    await SacrificePermanentAsync(permanent.Id);
                EndSimultaneous();
                BeginEnteringTogether();
                foreach (var (p, id) in exiled)
                    if (State.GetCard(id).Zone == Zone.Exile) await MoveCardAsync(id, Zone.Battlefield, controller: p);
                EndEnteringTogether();
                break;
            }
            case Parley:
            {
                var revealed = new List<CardId>();
                foreach (var revealer in State.ApnapOrder().Where(p => State.GetPlayer(p).Library.Count > 0).ToList())
                {
                    var top = State.GetPlayer(revealer).Library[0];
                    revealed.Add(top);
                    RevealToAll(new[] { top });
                    Emit(new CardsRevealed(revealer, new[] { top }));
                }
                ctx.Results.NonlandRevealed = revealed.Count(id => !State.GetCard(id).Is(CardType.Land));
                ctx.Results.GreatestManaValueRevealed = revealed.Count == 0 ? 0 : revealed.Max(id => ManaValueOf(State.GetCard(id)));
                break;
            }
            case TemptingOffer to:
            {
                var you = ctx.Controller;
                await ApplyAllAsync(to.Effects, ctx);
                var accepting = new List<PlayerId>();
                foreach (var opponent in State.ApnapOrder().Where(p => State.OpponentsOf(you).Contains(p)).ToList())
                    if (await ControllerOf(opponent).ChooseYesNoAsync(ViewFor(opponent), new YesNoRequest($"{ctx.Source.Name}: {to.Prompt} ({State.GetPlayer(you).Name} does it again if you do)", ctx.Source.Id)))
                        accepting.Add(opponent);
                foreach (var opponent in accepting) await ApplyAllAsync(to.Effects, ctx with { Controller = opponent, AffectedPlayer = opponent });
                foreach (var _ in accepting) await ApplyAllAsync(to.Effects, ctx);
                break;
            }
            case TemptingOfferSearch tos:
            {
                var you = ctx.Controller;
                var search = new SearchLibrary(tos.Filter, 1, Zone.Battlefield);
                ctx.Results.Found.AddRange(await SearchLibraryAsync(you, search, ctx.Source));
                int accepted = 0;
                foreach (var opponent in State.ApnapOrder().Where(p => p != you).ToList())
                {
                    if (CantSearch(opponent) || !await ControllerOf(opponent).ChooseYesNoAsync(ViewFor(opponent), new YesNoRequest($"{ctx.Source.Name}: search your library for a land card and put it onto the battlefield? ({State.GetPlayer(you).Name} searches again if you do)", ctx.Source.Id))) continue;
                    accepted++;
                    await SearchLibraryAsync(opponent, search, ctx.Source);
                }
                for (int n = 0; n < accepted; n++) ctx.Results.Found.AddRange(await SearchLibraryAsync(you, search, ctx.Source));
                break;
            }
            case CopyEachYouControl ce:
            {
                var owners = ce.Of is { } of ? PlayersFor(of, ctx).ToList() : new List<PlayerId> { ctx.Controller };
                var originals = owners.SelectMany(State.PermanentsControlledBy)
                    .Where(c => Matches(ce.Of is null ? ce.Filter : ce.Filter with { Controller = ControllerFilter.Any }, c, c.Controller, ctx.Source, ctx.Controller)).ToList();
                BeginEnteringTogether();
                foreach (var original in originals)
                {
                    var (copied, backFaceUp) = CopiableForToken(original);
                    if (ce.NotLegendary) copied = copied with { Supertypes = copied.Supertypes & ~Supertype.Legendary };
                    ctx.Results.Created.AddRange((await CreateTokenEventAsync(ctx.Controller, copied with { IsToken = true }, 1, false, ctx.Source, backFaceUp)).Originals);
                }
                EndEnteringTogether();
                break;
            }
            case OpponentsExileGreatestPower og:
            {
                var exiledPower = new List<(PlayerId Player, int Power)>();
                foreach (var opponent in State.ApnapOrder().Where(p => p != ctx.Controller).ToList())
                {
                    var creatures = State.PermanentsControlledBy(opponent).Where(c => c.IsCreature).ToList();
                    if (creatures.Count == 0) continue;
                    int most = creatures.Max(c => c.Power);
                    var biggest = creatures.Where(c => c.Power == most).ToList();
                    var pick = biggest.Count == 1 ? new[] { biggest[0].Id } : await ControllerOf(opponent).ChooseCardsAsync(ViewFor(opponent), new CardChoiceRequest(
                        $"{ctx.Source.Name}: exile a creature with the greatest power among creatures you control", ctx.Source.Id,
                        biggest.Select(c => ViewBuilder.Card(State, c.Id, opponent)).ToList(), 1, 1, CardChoicePurpose.Sacrifice));
                    Require(pick.Count == 1 && biggest.Any(c => c.Id == pick[0]), "Choose one of the creatures with the greatest power.");
                    var exiled = State.GetCard(pick[0]);
                    int power = exiled.Power;
                    await MoveCardAsync(exiled.Id, Zone.Exile);
                    exiledPower.Add((opponent, exiled.LastKnownInfo?.Power ?? power));
                }
                if (og.DamageIf is { } spellMastery && HoldsIn(spellMastery, ctx))
                    await DealDamageEventAsync(exiledPower.Select(e => new DamagePart(ctx.Source, null, e.Item1, e.Item2, false)).ToList());
                break;
            }
            case CopyIfOpponentsTopSharesType:
            {
                if (ctx.Trigger?.Subject is not { } spellId) break;
                var spellCard = State.GetCard(spellId);
                var revealed = new List<Card>();
                foreach (var opponent in State.ApnapOrder().Where(p => p != ctx.Controller).ToList())
                    if (State.GetPlayer(opponent).Library.Count > 0)
                    {
                        var top = State.GetCard(State.GetPlayer(opponent).Library[0]);
                        Emit(new CardsRevealed(opponent, new[] { top.Id }));
                        revealed.Add(top);
                    }
                var spellTypes = spellCard.Zone == Zone.Stack ? spellCard.Types : spellCard.Definition.Types;
                if (revealed.Any(c => (c.Definition.Types & spellTypes) != 0))
                {
                    if (State.Stack.OfType<SpellOnStack>().FirstOrDefault(s => s.Card == spellId) is { } original && !spellCard.Definition.CantBeCopied)
                    {
                        await CopySpellAsync(original, ctx.Controller);
                        await CopySpellAdditionalTimesAsync(original, ctx.Controller);
                    }
                    foreach (var opponent in State.ApnapOrder().Where(p => p != ctx.Controller).ToList()) await DrawAsync(opponent);
                }
                else await DrawAsync(ctx.Controller);
                break;
            }
            case SuspendTick:
                if (ctx.Source.Zone != Zone.Exile || !ctx.Source.Suspended || ctx.Source.CounterCount(CounterKind.Time) <= 0) break;
                RemoveCountersFrom(ctx.Source, CounterKind.Time, 1); // the last one triggers the play (RemoveCountersFrom)
                break;
            case PlaySuspendedFree:
            {
                var suspended = ctx.Source;
                if (suspended.Zone != Zone.Exile) break;
                var owner = State.GetPlayer(suspended.Owner);
                if (suspended.Is(CardType.Land))
                {
                    if (owner.LandsPlayedThisTurn >= LandsAllowed(owner.Id) || State.ActivePlayer != owner.Id) break;
                    if (!await ControllerOf(owner.Id).ChooseYesNoAsync(ViewFor(owner.Id), new YesNoRequest($"Play {suspended.Name}?", suspended.Id))) break;
                    owner.LandsPlayedThisTurn++;
                    owner.PlayedOrCastNotFromHandThisTurn = true;
                    await MovePlayedLandAsync(suspended.Id, owner.Id);
                    Emit(new LandPlayed(owner.Id, suspended.Id));
                    break;
                }
                if (!HasLegalTargets(CastingTargets(suspended.Definition), owner.Id, suspended.Id)
                    || !await ControllerOf(owner.Id).ChooseYesNoAsync(ViewFor(owner.Id), new YesNoRequest($"Cast {suspended.Name} without paying its mana cost?", suspended.Id))) break;
                // A creature cast this way gains haste, but only if it's actually cast.
                await CastNowWithoutPayingAsync(owner, suspended.Id, hasteOnEnter: suspended.IsCreature);
                break;
            }
            case ExileWithCounterWhenResolves ew:
                if (ctx.Trigger?.Subject is { } resolvingSpell && State.GetCard(resolvingSpell) is { Zone: Zone.Stack } marked)
                    State.ExileWithCounterOnResolution[(resolvingSpell, marked.Version)] = ew.Kind;
                break;
            case SuspendWhenResolves sw:
                if (ctx.Trigger?.Subject is { } resolving && State.GetCard(resolving) is { Zone: Zone.Stack } suspending)
                    State.SuspendOnResolution[(resolving, suspending.Version)] = sw.TimeCounters;
                // The resolving spell itself ("exile this spell with three time counters on it").
                else if (ctx.Trigger is null && ctx.Source.Zone == Zone.Stack)
                    State.SuspendOnResolution[(ctx.Source.Id, ctx.Source.Version)] = sw.TimeCounters;
                break;
            case DestroyPowerAbove dpa:
            {
                var reference = dpa.What.Kind == SubjectKind.Target && ctx.ChosenAt(dpa.What.Index)?.Card is { } refId ? State.GetCard(refId) : CardsFor(dpa.What, ctx).FirstOrDefault();
                if (reference is null || ctx.TargetAt(dpa.What.Index) is null) break;
                int threshold = reference.Power;
                await ApplyAsync(new Destroy(Subject.Each(new ObjectFilter(CardType.Creature, Controller: ControllerFilter.Any, MinPower: threshold + 1))), ctx);
                break;
            }
            case SearchAndCastFree scf:
            {
                var searcher = State.GetPlayer(ctx.Controller);
                if (!await BeginSearchAsync(ctx.Controller, searcher, ctx.Source.Id)) break;
                var filter = scf.Filter with { Controller = ControllerFilter.Any };
                var options = SearchedCards(searcher).Select(State.GetCard).Where(c => Matches(filter, c, ctx.Controller, ctx.Source, ctx.Controller)).ToList();
                if (options.Count > 0)
                {
                    var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                        "Search your library: choose a card to cast without paying its mana cost", ctx.Source.Id,
                        options.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller, reveal: true)).ToList(), 0, 1, CardChoicePurpose.ToHand));
                    Require(pick.Count <= 1 && pick.All(id => options.Any(o => o.Id == id)), "Choose among the matching cards.");
                    if (pick.Count == 1 && CastableFreeNow(State.GetCard(pick[0]), ctx.Controller)) await CastNowWithoutPayingAsync(searcher, pick[0]);
                }
                Shuffle(searcher);
                break;
            }
            case SearchDifferentNamesOpponentPicks gifts:
            {
                var searcher = State.GetPlayer(ctx.Controller);
                if (!await BeginSearchAsync(ctx.Controller, searcher, ctx.Source.Id)) break;
                var library = SearchedCards(searcher).Where(id => gifts.Filter is not { } giftFilter || Matches(giftFilter with { Controller = ControllerFilter.Any }, State.GetCard(id), ctx.Controller, ctx.Source, ctx.Controller)).ToList();
                var found = await ChooseDifferentNamesAsync(ctx, library.Select(id => ViewBuilder.Card(State, id, ctx.Controller, reveal: true)).ToList(), gifts.Count,
                    n => $"Search your library: choose a card with a different name ({n} of up to {gifts.Count})");
                if (found.Count > 0 && (!gifts.Exactly || found.Count == gifts.Count))
                {
                    Emit(new CardsRevealed(ctx.Controller, found.ToList()));
                    RevealToAll(found.ToList());
                    var chooser = PlayersFor(gifts.Chooser, ctx).Cast<PlayerId?>().FirstOrDefault() ?? State.OpponentsOf(ctx.Controller).First();
                    int picks = Math.Min(gifts.Picks, found.Count);
                    IReadOnlyList<CardId> chosen = found.ToList();
                    if (picks < found.Count)
                    {
                        chosen = await ControllerOf(chooser).ChooseCardsAsync(ViewFor(chooser), new CardChoiceRequest(
                            gifts.ChosenToHand ? $"{ctx.Source.Name}: choose {picks} card{(picks == 1 ? "" : "s")} for {searcher.Name} to put into their hand (the rest go to their graveyard)"
                                : $"{ctx.Source.Name}: choose {picks} cards for {searcher.Name} to put into their graveyard (the rest go to their hand)", ctx.Source.Id,
                            found.Select(id => ViewBuilder.Card(State, id, chooser, reveal: true)).ToList(), picks, picks, CardChoicePurpose.Discard));
                        Require(chosen.Count == picks && chosen.Distinct().Count() == picks && chosen.All(found.Contains), $"Choose {picks} of the revealed cards.");
                    }
                    Emit(new ChoiceMade(ctx.Source.Id, $"{State.GetPlayer(chooser).Name} chooses {string.Join(", ", chosen.Select(id => State.GetCard(id).Name))} for the {(gifts.ChosenToHand ? "hand" : "graveyard")}"));
                    BeginSimultaneous();
                    foreach (var id in chosen) await MoveCardAsync(id, gifts.ChosenToHand ? Zone.Hand : Zone.Graveyard);
                    foreach (var id in found.Where(id => !chosen.Contains(id))) await MoveCardAsync(id, gifts.ChosenToHand ? Zone.Graveyard : Zone.Hand);
                    EndSimultaneous();
                }
                Shuffle(searcher);
                break;
            }
            case CastFoundFreeElseToHand cfh:
            {
                var caster = State.GetPlayer(ctx.Controller);
                bool mayCast = cfh.If is not { } castIf || HoldsIn(castIf, ctx);
                foreach (var id in ctx.Results.Found.Where(id => State.GetCard(id).Zone == Zone.Exile).ToList())
                {
                    var found = State.GetCard(id);
                    if (mayCast && !found.Is(CardType.Land) && Matches(cfh.CastFilter with { Controller = ControllerFilter.Any }, found, ctx.Controller, ctx.Source, ctx.Controller)
                        && HasLegalTargets(CastingTargets(found.Definition), ctx.Controller, id)
                        && await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"Cast {found.Name} without paying its mana cost?", id))
                        && await CastNowWithoutPayingAsync(caster, id)) continue;
                    if (State.GetCard(id).Zone == Zone.Exile) await MoveCardAsync(id, Zone.Hand);
                }
                break;
            }
            case ExileChosenFromGraveyard ecg:
            {
                var who = ctx.Controller;
                var graveyards = ecg.UpToOneFromAnyGraveyard || ecg.OneFromAnyGraveyard ? State.Players.SelectMany(p => p.Graveyard) : State.GetPlayer(who).Graveyard;
                var options = graveyards.Select(State.GetCard).Where(c => Matches(ecg.Filter with { Controller = ControllerFilter.Any }, c, c.Owner, ctx.Source, who)).ToList();
                if (options.Count == 0) break;
                int exiling = ecg.CountFrom is { } counted ? Eval(counted, ctx) : ecg.Count;
                if (exiling <= 0) break;
                if (exiling > 1)
                {
                    // "Exiles two cards from their graveyard": all at once, as many as there are.
                    int take = Math.Min(exiling, options.Count);
                    var several = take == options.Count ? options.Select(c => c.Id).ToList() : (await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(
                        $"{ctx.Source.Name}: exile {take} cards from your graveyard", ctx.Source.Id, options.Select(c => ViewBuilder.Card(State, c.Id, who)).ToList(), take, take, CardChoicePurpose.Discard))).ToList();
                    Require(several.Count == take && several.Distinct().Count() == take && several.All(id => options.Any(c => c.Id == id)), "Choose cards from your graveyard.");
                    BeginSimultaneous();
                    foreach (var id in several)
                    {
                        await MoveCardAsync(id, Zone.Exile);
                        if (State.GetCard(id).Zone == Zone.Exile) ctx.Results.Exiled.Add(id);
                    }
                    EndSimultaneous();
                    break;
                }
                var pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(
                    ecg.AnyNumber ? "Exile any number of cards from your graveyard" : ecg.UpToOneFromAnyGraveyard ? $"{ctx.Source.Name}: you may exile a card from a graveyard"
                        : ecg.OneFromAnyGraveyard ? $"{ctx.Source.Name}: exile a card from a graveyard" : ecg.UpToOne ? $"{ctx.Source.Name}: you may exile a card from your graveyard" : "Exile a card from your graveyard", ctx.Source.Id,
                    options.Select(c => ViewBuilder.Card(State, c.Id, who)).ToList(), ecg.AnyNumber || ecg.UpToOneFromAnyGraveyard || ecg.UpToOne ? 0 : 1, ecg.AnyNumber ? options.Count : 1, CardChoicePurpose.Discard));
                Require((ecg.AnyNumber || pick.Count == 1 || ((ecg.UpToOneFromAnyGraveyard || ecg.UpToOne) && pick.Count == 0)) && pick.Distinct().Count() == pick.Count && pick.All(id => options.Any(c => c.Id == id)), "Choose among the listed cards.");
                foreach (var id in pick)
                {
                    await MoveCardAsync(id, Zone.Exile);
                    if (State.GetCard(id).Zone != Zone.Exile) continue;
                    ctx.Results.Exiled.Add(id);
                    if (ecg.Linked) State.GetCard(id).ExiledWith = (ctx.Source.Id, ctx.SourceVersion ?? ctx.Source.Version);
                }
                break;
            }
            case ReturnAllFromGraveyardToHand { ToBattlefield: true } ontoBattlefield:
                BeginEnteringTogether();
                foreach (var returner in PlayersFor(ontoBattlefield.Who ?? Subject.You, ctx).ToList())
                    foreach (var id in State.GetPlayer(returner).Graveyard.Where(id => Matches(ontoBattlefield.Filter with { Controller = ControllerFilter.Any }, State.GetCard(id), returner, ctx.Source, ctx.Controller)).ToList())
                    {
                        await MoveCardAsync(id, Zone.Battlefield, controller: ctx.Controller);
                        if (State.GetCard(id).Zone == Zone.Battlefield) ctx.Results.Entered.Add(id);
                    }
                EndEnteringTogether();
                break;
            case ReturnAllFromGraveyardToHand ra2:
                BeginSimultaneous(); // all of them at once
                foreach (var returner in PlayersFor(ra2.Who ?? Subject.You, ctx).ToList())
                    foreach (var id in State.GetPlayer(returner).Graveyard.Where(id => Matches(ra2.Filter with { Controller = ControllerFilter.Any }, State.GetCard(id), returner, ctx.Source, ctx.Controller)).ToList())
                        await MoveCardAsync(id, Zone.Hand);
                EndSimultaneous();
                break;
            case ChooseAnOpponent { AtRandom: true }:
            {
                var opponents = State.ApnapOrder().Where(o => State.OpponentsOf(ctx.Controller).Contains(o)).ToList();
                ctx.Results.ChosenPlayer = opponents.Count == 0 ? null : opponents[Rng.Next(opponents.Count)];
                if (ctx.Results.ChosenPlayer is { } randomOpponent) Emit(new ChoiceMade(ctx.Source.Id, $"{State.GetPlayer(randomOpponent).Name} chosen at random"));
                break;
            }
            case ChooseAnOpponent chooseOpp:
                ctx.Results.ChosenPlayer = await ChooseOpponentAsync(ctx.Controller, ctx.Source, $"{ctx.Source.Name}: choose an opponent");
                if (ctx.Results.ChosenPlayer is { } opp && !chooseOpp.Secret) Emit(new ChoiceMade(ctx.Source.Id, State.GetPlayer(opp).Name));
                break;
            case ChooseObjects perOpponent when perOpponent.PerOpponent || perOpponent.PerPlayer:
                ctx.Results.Chosen.Clear();
                foreach (var opponent in State.ApnapOrder().Where(p => perOpponent.PerPlayer || State.OpponentsOf(ctx.Controller).Contains(p)).ToList())
                {
                    var theirs = State.PermanentsControlledBy(opponent).Where(c => Matches(perOpponent.Filter with { Controller = ControllerFilter.Any }, c, c.Controller, ctx.Source, ctx.Controller)).ToList();
                    if (theirs.Count == 0) continue;
                    var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                        $"{ctx.Source.Name}: choose one that {State.GetPlayer(opponent).Name} controls", ctx.Source.Id,
                        theirs.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), perOpponent.Optional ? 0 : 1, 1, CardChoicePurpose.Keep));
                    Require(pick.Count <= 1 && (perOpponent.Optional || pick.Count == 1) && pick.All(id => theirs.Any(c => c.Id == id)), "Choose one of the listed permanents.");
                    ctx.Results.Chosen.AddRange(pick);
                    ctx.Results.ChosenElsewhere.AddRange(pick.Select(State.GetCard).Where(c => c.Zone != Zone.Battlefield).Select(c => (c.Id, c.Version)));
                    if (pick.Count == 1) Emit(new ChoiceMade(pick[0], "chosen"));
                }
                break;
            case ChooseObjects co:
                ctx.Results.Chosen.Clear();
                foreach (var chooser in State.ApnapOrder().Where(PlayersFor(co.Chooser, ctx).ToList().Contains).ToList())
                {
                    // Among cards elsewhere ("one of them" in your graveyard) when the filter names that zone.
                    var options = (co.Among is { } among ? CardsFor(among, ctx).Distinct().Where(c => co.Filter.InZone is not null || c.Zone == Zone.Battlefield) : State.Battlefield.Select(State.GetCard))
                        .Where(c => Matches(co.Filter, c, c.Controller, ctx.Source, chooser)).ToList();
                    if (options.Count == 0) continue;
                    int most = Math.Min(co.Count, options.Count);
                    if (co.AtRandom)
                    {
                        var shuffled = options.Select(c => c.Id).ToList();
                        Rng.Shuffle(shuffled);
                        var randomPick = shuffled.Take(most).ToList();
                        ctx.Results.Chosen.AddRange(randomPick);
                        ctx.Results.ChosenElsewhere.AddRange(randomPick.Select(State.GetCard).Where(c => c.Zone != Zone.Battlefield).Select(c => (c.Id, c.Version)));
                        foreach (var chosenId in randomPick) Emit(new ChoiceMade(chosenId, "chosen at random"));
                        break; // one random choice, not one per player
                    }
                    var pick = await ControllerOf(chooser).ChooseCardsAsync(ViewFor(chooser), new CardChoiceRequest(co.Count == 1 ? $"{ctx.Source.Name}: choose one" : $"{ctx.Source.Name}: choose up to {co.Count}",
                        ctx.Source.Id, options.Select(c => ViewBuilder.Card(State, c.Id, chooser)).ToList(), co.Optional ? 0 : most, most, CardChoicePurpose.Keep));
                    Require(pick.Count <= most && (co.Optional || pick.Count == most) && pick.Distinct().Count() == pick.Count && pick.All(id => options.Any(c => c.Id == id)),
                        "Choose among the listed permanents.");
                    ctx.Results.Chosen.AddRange(pick);
                    ctx.Results.ChosenElsewhere.AddRange(pick.Select(State.GetCard).Where(c => c.Zone != Zone.Battlefield).Select(c => (c.Id, c.Version)));
                    foreach (var chosenId in pick) Emit(new ChoiceMade(chosenId, $"chosen by {State.GetPlayer(chooser).Name}"));
                }
                break;
            case BounceSameManaValue bs:
            {
                var first = CardsFor(bs.What, ctx).FirstOrDefault();
                if (first is null) break;
                int value = ManaValueOf(first);
                var all = State.Battlefield.Select(State.GetCard).Where(c => !c.Is(CardType.Land) && (c.Id == first.Id || ManaValueOf(c) == value)).ToList();
                foreach (var card in all) await MoveCardAsync(card.Id, Zone.Hand);
                break;
            }
            case AttacksYouThisTurn ay:
                foreach (var card in CardsFor(ay.What, ctx).Where(c => c.IsCreature).ToList())
                    State.AttackPlayerRequirements.Add((card.Id, card.Version, ctx.Controller, State.TurnNumber));
                break;
            case DoesntUntapWhileYouControlSource lockUntap:
                if (ctx.Source.Zone != Zone.Battlefield || ctx.Source.Controller != ctx.Controller) break; // "for as long as" is already over (rule 611.2b)
                foreach (var card in CardsFor(lockUntap.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                    State.DoesntUntapWhileControlled.Add((card.Id, card.Version, ctx.Source.Id, ctx.Source.Version, ctx.Controller));
                break;
            case DoesntUntapWhileSourceTapped whileTapped:
                if (ctx.Source.Zone != Zone.Battlefield || !ctx.Source.Tapped) break; // "for as long as" is already over (rule 611.2b)
                foreach (var card in CardsFor(whileTapped.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                    State.DoesntUntapWhileSourceTapped.Add((card.Id, card.Version, ctx.Source.Id, ctx.Source.Version));
                break;
            case SkipNextUntap sn:
            {
                PlayerId? whose = sn.Player is { } who ? PlayersFor(who, ctx).Cast<PlayerId?>().FirstOrDefault() : null;
                if (sn.Player is not null && whose is null) break;
                foreach (var card in CardsFor(sn.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                    State.SkipNextUntap.Add((card.Id, card.Version, whose));
                break;
            }
            case TapAllToDamage tad:
            {
                if (CardsFor(tad.Target, ctx).FirstOrDefault() is not { } prey) break;
                var pack = State.PermanentsControlledBy(ctx.Controller)
                    .Where(c => !c.Tapped && Matches(tad.Filter with { Controller = ControllerFilter.Any }, c, c.Controller, ctx.Source, ctx.Controller)).ToList();
                foreach (var wolf in pack) Tap(wolf);
                pack = pack.Where(w => w.Tapped && w.Zone == Zone.Battlefield).ToList(); // "each one tapped this way"
                var hits = pack.Select(w => (Source: w, Target: prey, Amount: w.Power)).ToList();
                // "That creature deals damage equal to its power divided as its controller chooses among any number of those" ones.
                int bite = prey.IsCreature ? prey.Power : 0;
                if (bite > 0 && pack.Count > 0)
                {
                    var lethal = pack.ToDictionary(w => w.Id, w => LethalDamage(w, prey));
                    var suggested = SuggestDamage(bite, pack, lethal, trample: false);
                    var chooser = prey.Controller;
                    var split = await ControllerOf(chooser).AssignCombatDamageAsync(ViewFor(chooser),
                        new DamageAssignmentRequest(prey.Id, bite, pack.Select(w => w.Id).ToList(), lethal, false, chooser, suggested)
                        {
                            ByBlocker = true, Prompt = $"{prey.Name} deals {bite} damage divided among",
                        });
                    Require(split.ToBlockers.Keys.All(lethal.ContainsKey) && split.ToBlockers.Values.All(v => v >= 0) && split.ToPlayer == 0 && split.Total == bite,
                        $"Divide exactly {bite} damage among those creatures.");
                    hits.AddRange(split.ToBlockers.Where(kv => kv.Value > 0).Select(kv => (Source: prey, Target: State.GetCard(kv.Key), Amount: kv.Value)));
                }
                // All of it is dealt at once (one damage event).
                await DealDamageEventAsync(hits.Where(h => h.Amount > 0).Select(h => new DamagePart(h.Source, h.Target, null, h.Amount, false)).ToList());
                break;
            }
            case AtNextEndStepAbout { Targets.Count: > 0 } aimed:
                foreach (var card in CardsFor(aimed.About, ctx).Concat(aimed.About.Kind == SubjectKind.Target && ctx.ChosenAt(aimed.About.Index)?.Card is { } aimedAt ? new[] { State.GetCard(aimedAt) } : Array.Empty<Card>()).Distinct().ToList())
                    State.AtNextEndStepTargeted.Add((ctx.Source.Id, ctx.Controller, card.Id, card.Version,
                        new TriggeredAbility { Trigger = TriggerEvent.NextUpkeep, Targets = aimed.Targets, Effects = aimed.Effects, Text = aimed.Text ?? "At the beginning of the next end step" },
                        ctx.Source.TransformCount));
                break;
            case AtNextEndStepAbout an when ctx.Results.NotedAmount > 0 && !(an.Effects.Count > 0 && an.Effects[0] is NoteAmount):
                // The later effects read the amount noted now ("half that many"): they begin by noting it again.
                await ApplyAsync(an with { Effects = an.Effects.Prepend(new NoteAmount(ctx.Results.NotedAmount)).ToList() }, ctx);
                break;
            case AtNextEndStepAbout an:
                foreach (var card in CardsFor(an.About, ctx).Concat(an.About.Kind == SubjectKind.Target && ctx.ChosenAt(an.About.Index)?.Card is { } tc2 ? new[] { State.GetCard(tc2) } : Array.Empty<Card>()).Distinct().ToList())
                    State.AtNextEndStepEffects.Add((ctx.Source.Id, ctx.Controller, card.Id, card.Version, an.Effects, null, ctx.Source.TransformCount));
                // "When this creature dies, return it … at the beginning of the next end step": the card, where it went (rule 400.7).
                if (an.About.Kind == SubjectKind.Self && ctx.Source.Zone != Zone.Battlefield && IsSourceObject(ctx))
                    State.AtNextEndStepEffects.Add((ctx.Source.Id, ctx.Controller, ctx.Source.Id, ctx.Source.Version, an.Effects, null, ctx.Source.TransformCount));
                // "That artifact" after it left the battlefield (it was sacrificed): the later effects see it as it last existed there.
                if (an.About.Kind == SubjectKind.Triggered && ctx.Trigger is { Subject: { } goneId } goneInfo && State.GetCard(goneId).Version != goneInfo.SubjectVersion)
                    State.AtNextEndStepEffects.Add((ctx.Source.Id, ctx.Controller, goneId, goneInfo.SubjectVersion, an.Effects, null, ctx.Source.TransformCount));
                break;
            case AddCounterOfChosenKind another:
                foreach (var card in CardsFor(another.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                {
                    var kinds = card.Counters.Where(kv => kv.Value > 0).Select(kv => kv.Key).ToList();
                    if (kinds.Count == 0) continue;
                    int pick = kinds.Count == 1 ? 0 : await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller), new OptionRequest(
                        $"{ctx.Source.Name}: choose a counter on {card.Name}", card.Id, kinds.Select(k => $"Another {CounterName(k)} counter").ToList(), OptionKind.Other));
                    Require(pick >= 0 && pick < kinds.Count, "Choose one of the kinds of counters on it.");
                    PutCounters(card, kinds[pick], 1, ctx.Controller);
                }
                break;
            case ExtraTriggersWhileSourceTapped ets:
                if (ctx.Source.Zone == Zone.Battlefield && ctx.Source.Tapped)
                    foreach (var card in CardsFor(ets.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                        State.LastingEffects.Add(new UntilEndOfTurnEffect(card.Id, card.Version, 0, 0, Array.Empty<Keyword>())
                            { ExtraTriggers = true, WhileSource = (ctx.Source.Id, ctx.Source.Version), WhileSourceTapped = true, Timestamp = NewTimestamp() });
                break;
            case CreaturesCantAttackYouUntilYourNextTurn:
                foreach (var opponent in State.OpponentsOf(ctx.Controller).Where(o => !State.CantAttackUntilProtectedsTurn.Contains((o, ctx.Controller))).ToList())
                    State.CantAttackUntilProtectedsTurn.Add((opponent, ctx.Controller));
                break;
            case PlayerCantAttackThisTurn pca:
                foreach (var player in PlayersFor(pca.Who, ctx).ToList()) State.GetPlayer(player).CantAttackTurn = State.TurnNumber;
                break;
            case LookAtHand lh:
                foreach (var player in PlayersFor(lh.Whose, ctx).ToList())
                {
                    var hand = State.GetPlayer(player).Hand.ToList();
                    if (lh.Reveal) Emit(new HandRevealed(player, hand));
                    else Emit(new HandLookedAt(ctx.Controller, player, hand));
                }
                break;
            case DrawUpTo du:
                foreach (var player in PlayersFor(du.Who, ctx).ToList())
                {
                    int n = await ControllerOf(player).ChooseNumberAsync(ViewFor(player), new NumberRequest($"{ctx.Source.Name}: draw up to {du.Max} cards", ctx.Source.Id, 0, du.Max));
                    Require(n >= 0 && n <= du.Max, $"Draw between 0 and {du.Max} cards.");
                    await DrawAsync(player, n);
                }
                break;
            case Hideaway hw:
            {
                var player = State.GetPlayer(ctx.Controller);
                var top = player.Library.Take(hw.Count).ToList();
                if (top.Count == 0) break;
                Look(ctx.Controller, top);
                var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest("Hideaway: choose a card to exile face down", ctx.Source.Id,
                    top.Select(id => ViewBuilder.Card(State, id, ctx.Controller, reveal: true)).ToList(), 1, 1, CardChoicePurpose.Keep));
                Require(pick.Count == 1 && top.Contains(pick[0]), "Choose one of the cards.");
                await MoveCardAsync(pick[0], Zone.Exile, faceDown: true);
                var hidden = State.GetCard(pick[0]);
                hidden.ExiledWith = (ctx.Source.Id, ctx.SourceVersion ?? ctx.Source.Version);
                // "Put the rest on the bottom of your library in a random order" (rule 702.75a).
                var rest = top.Where(id => id != pick[0]).ToList();
                Rng.Shuffle(rest);
                foreach (var id in rest) { player.Library.Remove(id); player.Library.Add(id); }
                PlacedInUnseenOrder(rest, null);
                break;
            }
            case PlayLinkedExiledFree:
            {
                var exiledWithIt = State.Cards.Values.Where(c => c.Zone == Zone.Exile && c.ExiledWith is { } w && w.Source == ctx.Source.Id && w.Version == (ctx.SourceVersion ?? ctx.Source.Version)).ToList();
                if (exiledWithIt.Count == 0) break;
                var player = State.GetPlayer(ctx.Controller);
                var hidden = exiledWithIt[0];
                if (exiledWithIt.Count > 1)
                {
                    // "You may play one of them without paying its mana cost" (two hideaway abilities, or more).
                    var choice = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest("Choose a card to play without paying its mana cost", ctx.Source.Id,
                        exiledWithIt.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller, reveal: true)).ToList(), 0, 1, CardChoicePurpose.Keep));
                    Require(choice.Count <= 1 && choice.All(id => exiledWithIt.Any(c => c.Id == id)), "Choose one of the exiled cards.");
                    if (choice.Count == 0) break;
                    hidden = State.GetCard(choice[0]);
                }
                else if (!await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"Play {hidden.Name} without paying its mana cost?", hidden.Id))) break;
                if (hidden.Is(CardType.Land))
                {
                    // Playing a land this way uses a land play (rule 305.2).
                    if (player.LandsPlayedThisTurn >= LandsAllowed(ctx.Controller)) break;
                    player.LandsPlayedThisTurn++;
                    player.PlayedOrCastNotFromHandThisTurn = true;
                    await MovePlayedLandAsync(hidden.Id, ctx.Controller);
                    Emit(new LandPlayed(ctx.Controller, hidden.Id));
                    break;
                }
                if (!HasLegalTargets(CastingTargets(hidden.Definition), ctx.Controller, hidden.Id)) break;
                await CastNowWithoutPayingAsync(player, hidden.Id);
                break;
            }
            case BecomePrepared bp:
                foreach (var card in CardsFor(bp.What, ctx).Where(c => c.Zone == Zone.Battlefield).Distinct().ToList())
                    if (bp.Prepared) Prepare(card);
                    else Unprepare(card, announce: true);
                break;
            case GrantManaUntilCastFromExile gm:
                if (ctx.Source.Zone != Zone.Exile) break;
                foreach (var land in CardsFor(gm.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                    State.LastingEffects.Add(new UntilEndOfTurnEffect(land.Id, land.Version, 0, 0, Array.Empty<Keyword>())
                    {
                        GrantsMana = gm.Types, GrantsManaAmount = gm.Amount, UntilCastFromExile = (ctx.Source.Id, ctx.Source.Version), Timestamp = NewTimestamp(),
                    });
                // "You may cast this card for as long as it remains exiled."
                State.PlayableFromExile.Add(new PlayableFromExile(ctx.Source.Id, ctx.Source.Version, ctx.Source.Owner, int.MaxValue) { CastOnly = true });
                RecomputeContinuousEffects();
                break;
            case CastCopiesOfExiledFree cc:
            {
                int left = cc.MaxTotalManaValue;
                // "Copy each card exiled with this enchantment": the copies are all made, then cast in any order (rule 707.12).
                var unused = (cc.ExiledWithSource
                        ? State.Cards.Values.Where(c => c.Zone == Zone.Exile && c.ExiledWith is { } with && with.Source == ctx.Source.Id && with.Version == (ctx.SourceVersion ?? ctx.Source.Version))
                        : cc.ExiledForCost ? ctx.Results.ExiledForCost.Select(State.GetCard)
                        : ctx.Results.Exiled.Select(State.GetCard))
                    .Where(c => c.Zone == Zone.Exile && !c.Is(CardType.Land)).ToList();
                int castLeft = cc.MaxCount;
                while (castLeft-- > 0)
                {
                    var options = unused.Where(c => ManaValueOf(c) <= left && HasLegalTargets(CastingTargets(c.Definition), ctx.Controller, c.Id)).ToList();
                    if (options.Count == 0) break;
                    var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                        $"{ctx.Source.Name}: cast a copy of one of these without paying its mana cost{(left == int.MaxValue ? "" : $" ({left} mana value left)")}, or none", ctx.Source.Id,
                        options.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), 0, 1, CardChoicePurpose.Keep));
                    if (pick.Count != 1 || options.All(c => c.Id != pick[0])) break;
                    var original = State.GetCard(pick[0]);
                    unused.Remove(original);
                    left -= ManaValueOf(original);
                    var id = new CardId(State.Cards.Keys.Max(k => k.Value) + 1);
                    var copy = new Card(id, original.Definition with { IsToken = true }, ctx.Controller) { Zone = Zone.Exile };
                    State.Cards.Add(id, copy);
                    State.GetPlayer(ctx.Controller).Exile.Add(id);
                    await CastNowWithoutPayingAsync(State.GetPlayer(ctx.Controller), id);
                    if (copy.Zone == Zone.Exile)
                    {
                        State.GetPlayer(ctx.Controller).Exile.Remove(id); // a copy not cast ceases to exist (rule 704.5e)
                        copy.CeasedToExist = true;
                    }
                }
                break;
            }
            case PayLifeRounds rounds:
            {
                var order = new List<PlayerId>();
                for (int i = 0; i < State.Players.Count; i++)
                    if (State.Players[(ctx.Controller.Value + i) % State.Players.Count] is { HasLost: false } p) order.Add(p.Id);
                var paidBy = order.ToDictionary(p => p, _ => 0);
                bool anyPaid;
                do
                {
                    anyPaid = false;
                    foreach (var id in order.Where(id => !State.GetPlayer(id).HasLost))
                    {
                        var payer = State.GetPlayer(id);
                        int most = payer.CantLoseLifeNow(State.TurnNumber) ? 0 : Math.Max(0, payer.Life); // rule 119.4
                        if (most == 0) continue;
                        int paid = await ControllerOf(id).ChooseNumberAsync(ViewFor(id), new NumberRequest($"{ctx.Source.Name}: pay how much life? (paid so far: {paidBy[id]})", ctx.Source.Id, 0, most));
                        Require(paid >= 0 && paid <= most, $"Choose a number from 0 to {most}.");
                        if (paid == 0) continue;
                        PayLife(id, paid);
                        paidBy[id] += paid;
                        anyPaid = true;
                        Emit(new ChoiceMade(ctx.Source.Id, $"{payer.Name} pays {paid} life"));
                    }
                } while (anyPaid);
                foreach (var id in order.Where(id => !State.GetPlayer(id).HasLost))
                    await ApplyAllAsync(rounds.Each, ctx with { Controller = id, AffectedPlayer = id, X = paidBy[id] });
                break;
            }
            case PayAnyLife pl:
            {
                var payer = State.GetPlayer(ctx.Controller);
                // Paying life needs a life total that high (rule 119.4) and the ability to lose life.
                int most = payer.CantLoseLifeNow(State.TurnNumber) ? 0 : Math.Max(0, payer.Life);
                if (most == 0) break;
                int paid = await ControllerOf(ctx.Controller).ChooseNumberAsync(ViewFor(ctx.Controller), new NumberRequest($"{ctx.Source.Name}: pay how much life?", ctx.Source.Id, 0, most));
                Require(paid >= 0 && paid <= most, $"Choose a number from 0 to {most}.");
                if (paid == 0) break;
                PayLife(ctx.Controller, paid);
                await ApplyAllAsync(pl.Effects, ctx with { X = paid });
                break;
            }
            case FromOutsideOrExileToHand fo:
            {
                var you = ctx.Controller;
                bool Fits(Card c) => Matches(fo.Filter with { Controller = ControllerFilter.Any }, c, you, ctx.Source, you);
                var outside = State.GetPlayer(you).Outside.Select(State.GetCard).Where(Fits).ToList();
                var exiled = fo.OutsideOnly ? new List<Card>() : State.GetPlayer(you).Exile.Select(State.GetCard).Where(c => !c.FaceDown && Fits(c)).ToList();
                var options = outside.Concat(exiled).ToList();
                if (options.Count == 0) break;
                var pick = await ControllerOf(you).ChooseCardsAsync(ViewFor(you), new CardChoiceRequest($"{ctx.Source.Name}: you may put one of these into your hand", ctx.Source.Id,
                    options.Select(c => ViewBuilder.Card(State, c.Id, you, reveal: true)).ToList(), 0, 1, CardChoicePurpose.ToHand));
                Require(pick.Count <= 1 && pick.All(id => options.Any(c => c.Id == id)), "Choose one of the listed cards.");
                if (pick.Count == 0) break;
                if (outside.Any(c => c.Id == pick[0])) { RevealToAll(pick); Emit(new CardsRevealed(you, pick.ToList())); } // revealed from outside the game
                await MoveCardAsync(pick[0], Zone.Hand);
                break;
            }
            case RevealLibraryOpponentChooses fromLibrary:
            {
                var you = ctx.Controller;
                var library = State.GetPlayer(you).Library.ToList();
                if (library.Count == 0) break;
                Emit(new CardsRevealed(you, library.ToList()));
                if (await ChooseOpponentAsync(you, ctx.Source, $"{ctx.Source.Name}: choose the opponent who picks the cards") is not { } chooser) break;
                var chosen = new List<CardId>();
                for (int part = 0; part < fromLibrary.Filters.Count; part++)
                {
                    // A card that is of two of the kinds can be chosen for both.
                    var options = library.Where(id => Matches(fromLibrary.Filters[part] with { Controller = ControllerFilter.Any }, State.GetCard(id), you, ctx.Source, you)).ToList();
                    if (options.Count == 0) continue;
                    var pick = await ControllerOf(chooser).ChooseCardsAsync(ViewFor(chooser), new CardChoiceRequest(
                        $"{ctx.Source.Name}: choose a card {State.GetPlayer(you).Name} puts into their hand ({part + 1} of {fromLibrary.Filters.Count})", ctx.Source.Id,
                        options.Select(id => ViewBuilder.Card(State, id, chooser, reveal: true)).ToList(), 1, 1, CardChoicePurpose.ToHand));
                    Require(pick.Count == 1 && options.Contains(pick[0]), "Choose one of the revealed cards.");
                    Emit(new ChoiceMade(pick[0], $"chosen by {State.GetPlayer(chooser).Name}"));
                    chosen.Add(pick[0]);
                }
                foreach (var id in chosen.Distinct()) await MoveCardAsync(id, Zone.Hand);
                break;
            }
            case RevealTwoFromOutsideOpponentChooses:
            {
                var you = ctx.Controller;
                var outside = State.GetPlayer(you).Outside.Select(State.GetCard).ToList();
                if (outside.Select(c => c.Name).Distinct().Count() < 2) break; // exactly two with different names, or nothing
                if (!await ControllerOf(you).ChooseYesNoAsync(ViewFor(you), new YesNoRequest($"{ctx.Source.Name}: reveal two cards with different names from outside the game?", ctx.Source.Id)))
                    break;
                var first = await ControllerOf(you).ChooseCardsAsync(ViewFor(you), new CardChoiceRequest($"{ctx.Source.Name}: the first card to reveal from outside the game", ctx.Source.Id,
                    outside.Select(c => ViewBuilder.Card(State, c.Id, you, reveal: true)).ToList(), 1, 1, CardChoicePurpose.Keep));
                Require(first.Count == 1 && outside.Any(c => c.Id == first[0]), "Choose one of the listed cards.");
                var others = outside.Where(c => c.Name != State.GetCard(first[0]).Name).ToList();
                var second = await ControllerOf(you).ChooseCardsAsync(ViewFor(you), new CardChoiceRequest($"{ctx.Source.Name}: the second card to reveal (a different name)", ctx.Source.Id,
                    others.Select(c => ViewBuilder.Card(State, c.Id, you, reveal: true)).ToList(), 1, 1, CardChoicePurpose.Keep));
                Require(second.Count == 1 && others.Any(c => c.Id == second[0]), "Choose one of the listed cards.");
                var shown = new List<CardId> { first[0], second[0] };
                Emit(new CardsRevealed(you, shown.ToList()));
                if (await ChooseOpponentAsync(you, ctx.Source, $"{ctx.Source.Name}: choose the opponent who picks the card") is not { } chooser) break;
                var pick = await ControllerOf(chooser).ChooseCardsAsync(ViewFor(chooser), new CardChoiceRequest(
                    $"{ctx.Source.Name}: choose the card {State.GetPlayer(you).Name} puts into their hand", ctx.Source.Id,
                    shown.Select(id => ViewBuilder.Card(State, id, chooser, reveal: true)).ToList(), 1, 1, CardChoicePurpose.ToHand));
                Require(pick.Count == 1 && shown.Contains(pick[0]), "Choose one of the revealed cards.");
                Emit(new ChoiceMade(pick[0], $"chosen by {State.GetPlayer(chooser).Name}"));
                await MoveCardAsync(pick[0], Zone.Hand);
                break;
            }
            case OutsideCardToHand wish:
            {
                var you = ctx.Controller;
                var outside = State.GetPlayer(you).Outside.Select(State.GetCard).Where(c => c.Owner == you
                    && (wish.Filter is not { } wanted || Matches(wanted with { Controller = ControllerFilter.Any }, c, you, ctx.Source, you))).ToList();
                if (outside.Count == 0) break;
                var chosen = await ControllerOf(you).ChooseCardsAsync(ViewFor(you), new CardChoiceRequest($"{ctx.Source.Name}: you may put a card you own from outside the game {(wish.ToLibraryTop ? "on top of your library" : "into your hand")}", ctx.Source.Id,
                    outside.Select(c => ViewBuilder.Card(State, c.Id, you, reveal: true)).ToList(), 0, 1, CardChoicePurpose.ToHand));
                Require(chosen.Count <= 1 && chosen.All(id => outside.Any(c => c.Id == id)), "Choose one of the listed cards.");
                if (wish.Filter is not null && chosen.Count > 0) Emit(new CardsRevealed(you, chosen.ToList()));
                foreach (var id in chosen)
                {
                    await MoveCardAsync(id, wish.ToLibraryTop ? Zone.Library : Zone.Hand);
                    if (wish.ToLibraryTop && State.GetPlayer(you).Library is var library && library.Remove(id)) library.Insert(0, id);
                }
                break;
            }
            case ExileUntilLinked eu:
                foreach (var who in PlayersFor(eu.Who, ctx).ToList())
                {
                    var library = State.GetPlayer(who).Library;
                    while (library.Count > 0)
                    {
                        var top = library[0];
                        await MoveCardAsync(top, Zone.Exile);
                        var exiled = State.GetCard(top);
                        if (exiled.Zone != Zone.Exile) continue;
                        exiled.ExiledWith = (ctx.Source.Id, ctx.SourceVersion ?? ctx.Source.Version);
                        ctx.Results.Exiled.Add(top);
                        if (Matches(eu.Filter with { Controller = ControllerFilter.Any }, exiled, who, ctx.Source, ctx.Controller)) break;
                    }
                }
                break;
            case CastOneExiledWithSourceFree castOne:
            {
                var you = ctx.Controller;
                var linked = (ctx.Source.Id, ctx.SourceVersion ?? ctx.Source.Version);
                var exiledNow = ctx.Results.Exiled.Where(id => State.GetCard(id).Zone == Zone.Exile).ToList();
                if (castOne.OtherThanExiledThisWay && exiledNow.Count == 0) break;
                var castable = State.Players.SelectMany(p => p.Exile).Select(State.GetCard).Where(c => c.Zone == Zone.Exile && c.ExiledWith == linked && !c.Is(CardType.Land)
                    && !(castOne.OtherThanExiledThisWay && exiledNow.Contains(c.Id))
                    && (castOne.Filter is not { } castFilter || Matches(castFilter with { Controller = ControllerFilter.Any }, c, c.Owner, ctx.Source, you))
                    && HasLegalTargets(CastingTargets(c.Definition), you, c.Id)).Select(c => c.Id).ToList();
                if (castable.Count == 0) break;
                var cast = await ControllerOf(you).ChooseCardsAsync(ViewFor(you), new CardChoiceRequest($"{ctx.Source.Name}: you may cast one of these cards without paying its mana cost", ctx.Source.Id,
                    castable.Select(id => ViewBuilder.Card(State, id, you, reveal: true)).ToList(), 0, 1, CardChoicePurpose.Keep));
                Require(cast.Count <= 1 && cast.All(castable.Contains), "Choose at most one of the listed cards.");
                if (cast.Count == 1) await CastNowWithoutPayingAsync(State.GetPlayer(you), cast[0]);
                break;
            }
            case SearchLibraryAndOutsideOpponentChooses so:
            {
                var you = ctx.Controller;
                var player = State.GetPlayer(you);
                bool canSearch = await BeginSearchAsync(you, player, ctx.Source.Id);
                bool Fits(Card c) => c.Owner == you && Matches(so.Filter with { Controller = ControllerFilter.Any }, c, you, ctx.Source, you);
                var candidates = (canSearch ? SearchedCards(player) : new List<CardId>()).Concat(player.Outside).Select(State.GetCard).Where(Fits).ToList();
                // "Exactly four … with different names": with fewer different names to find, nothing is found.
                if (candidates.Select(c => c.Name).Distinct().Count() < so.Count
                    || !await ControllerOf(you).ChooseYesNoAsync(ViewFor(you), new YesNoRequest($"{ctx.Source.Name}: find {so.Count} cards with different names?", ctx.Source.Id)))
                {
                    break;
                }
                var found = new List<CardId>();
                while (found.Count < so.Count)
                {
                    var names = found.Select(id => State.GetCard(id).Name).ToHashSet();
                    var options = candidates.Where(c => !names.Contains(c.Name)).ToList();
                    var pick = await ControllerOf(you).ChooseCardsAsync(ViewFor(you), new CardChoiceRequest($"{ctx.Source.Name}: choose card {found.Count + 1} of {so.Count} (different names)", ctx.Source.Id,
                        options.Select(c => ViewBuilder.Card(State, c.Id, you, reveal: true)).ToList(), 1, 1, CardChoicePurpose.Keep));
                    Require(pick.Count == 1 && options.Any(c => c.Id == pick[0]), "Choose one of the listed cards.");
                    found.Add(pick[0]);
                }
                Emit(new CardsRevealed(you, found.ToList()));
                var chooser = await ChooseOpponentAsync(you, ctx.Source, $"{ctx.Source.Name}: choose the opponent who picks the cards") ?? you;
                var chosen = await ControllerOf(chooser).ChooseCardsAsync(ViewFor(chooser), new CardChoiceRequest(
                    $"{ctx.Source.Name}: choose {so.Chosen} cards {player.Name} puts into their hand", ctx.Source.Id,
                    found.Select(id => ViewBuilder.Card(State, id, chooser, reveal: true)).ToList(), so.Chosen, so.Chosen, CardChoicePurpose.ToHand));
                Require(chosen.Count == so.Chosen && chosen.Distinct().Count() == chosen.Count && chosen.All(found.Contains), "Choose among the revealed cards.");
                Emit(new ChoiceMade(chosen[0], $"chosen by {State.GetPlayer(chooser).Name}"));
                foreach (var id in chosen) await MoveCardAsync(id, Zone.Hand);
                foreach (var id in found.Where(id => !chosen.Contains(id) && State.GetCard(id).Zone != Zone.Library)) await MoveCardAsync(id, Zone.Library);
                Shuffle(player);
                break;
            }
            case YourPermanentsUntargetableBySpellsThisTurn yp:
                State.PermanentsUntargetableBySpells.Add((ctx.Controller, State.TurnNumber, yp.Spells));
                break;
            case UntargetableByOpponentsThisTurn ubo:
                foreach (var card in CardsFor(ubo.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                    card.UntargetableByOpponentsOf.Add((ctx.Controller, State.TurnNumber));
                break;
            case BecomeChosenColorWithHexproof bc:
            {
                if (ctx.Source.ChosenColor is not { } color) break;
                await ApplyAsync(new Become(bc.What) { SetColors = new[] { color } }, ctx);
                foreach (var card in CardsFor(bc.What, ctx).Where(c => c.Zone == Zone.Battlefield))
                    card.HexproofFromColorsThisTurn = (State.TurnNumber, card.HexproofFromColorsThisTurn.Turn == State.TurnNumber
                        ? card.HexproofFromColorsThisTurn.Colors.Union(new[] { color }).ToList() : new List<string> { color });
                break;
            }
            case ReturnLinkedCreatureRestToHand:
            {
                var linked = (ctx.Source.Id, ctx.SourceVersion ?? ctx.Source.Version);
                var exiled = State.Cards.Values.Where(c => c.Zone == Zone.Exile && c.ExiledWith == linked).Select(c => c.Id).ToList();
                var creatures = exiled.Where(id => State.GetCard(id).Is(CardType.Creature)).ToList();
                CardId? back = null;
                if (creatures.Count > 0)
                {
                    var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest($"{ctx.Source.Name}: choose a creature card to return to the battlefield", ctx.Source.Id,
                        creatures.Select(id => ViewBuilder.Card(State, id, ctx.Controller, reveal: true)).ToList(), 1, 1, CardChoicePurpose.ToBattlefield));
                    Require(pick.Count == 1 && creatures.Contains(pick[0]), "Choose one of the listed cards.");
                    back = pick[0];
                    await MoveCardAsync(pick[0], Zone.Battlefield, controller: ctx.Controller);
                }
                foreach (var id in exiled.Where(id => id != back && State.GetCard(id).Zone == Zone.Exile)) await MoveCardAsync(id, Zone.Hand);
                break;
            }
            case ReanimateWithSameName rs:
            {
                var first = CardsFor(rs.What, ctx).FirstOrDefault(c => c.Zone == Zone.Graveyard);
                if (first is null) break;
                var graveyard = State.GetPlayer(first.Owner).Graveyard;
                var all = graveyard.Select(State.GetCard).Where(c => c.Id == first.Id || c.Name == first.Name).Select(c => c.Id).ToList();
                if (rs.ToHand)
                {
                    foreach (var id in all) await MoveCardAsync(id, Zone.Hand);
                    break;
                }
                BeginEnteringTogether();
                foreach (var id in all) await MoveCardAsync(id, Zone.Battlefield, controller: ctx.Controller, tapped: rs.Tapped);
                EndEnteringTogether();
                foreach (var id in all.Where(id => State.GetCard(id).Zone == Zone.Battlefield)) ctx.Results.Entered.Add(id);
                break;
            }
            case MountainsAddExtraRedThisTurn:
                State.GetPlayer(ctx.Controller).ExtraRedFromMountainsThisTurn++;
                RecomputeContinuousEffects();
                break;
            case ProtectionAndLifeLockUntilTheirTurn pl:
                foreach (var who in PlayersFor(pl.Who, ctx).ToList())
                {
                    State.GetPlayer(who).Protected = true;
                    State.GetPlayer(who).LifeCantChange = true;
                }
                break;
            case LifeCantChangeThisTurn lc:
                foreach (var who in PlayersFor(lc.Who, ctx).ToList()) State.GetPlayer(who).LifeCantChangeThisTurn = true;
                break;
            case LockPlayerAndPlayFromTheirHandThisTurn locked:
                foreach (var who in PlayersFor(locked.Who, ctx).ToList())
                {
                    State.SpellsForbiddenFor.Add((who, State.TurnNumber));
                    State.AbilitiesForbiddenFor.Add((who, State.TurnNumber));
                    State.HandsRevealedFor.Add((who, State.TurnNumber));
                    State.PlayFromHandOf.Add((ctx.Controller, who, State.TurnNumber));
                    RevealToAll(State.GetPlayer(who).Hand.ToList());
                }
                break;
            case CantAttackYourPlaneswalkersThisTurn cp:
                foreach (var who in PlayersFor(cp.Who, ctx).ToList())
                    State.PlaneswalkerAttackBans.Add((who, ctx.Controller, cp.Subtype, State.TurnNumber));
                break;
            case NoLegendRuleThisTurn:
                State.GetPlayer(ctx.Controller).NoLegendRuleThisTurn = true;
                break;
            case NextSpellUncounterable:
                State.GetPlayer(ctx.Controller).NextSpellUncounterableThisTurn = true;
                break;
            case NextSpellFree nsf:
                State.GetPlayer(ctx.Controller).NextSpellFreeThisTurn.Add(nsf.Filter);
                break;
            case NextSpellOfChosenTypeFree:
                if (ctx.Source.ChosenType is { } chosenType && Enum.TryParse<CardType>(chosenType, out var freeType))
                    State.GetPlayer(ctx.Controller).NextSpellOfTypeFreeThisTurn.Add(freeType);
                break;
            case GrantEscapeThisTurn ge:
                State.GetPlayer(ctx.Controller).EscapeGrantsThisTurn.RemoveAll(g => g.Turn != State.TurnNumber);
                State.GetPlayer(ctx.Controller).EscapeGrantsThisTurn.Add((ge.Filter, ge.Cost, ge.Exile, State.TurnNumber));
                break;
            case NextSpellOfChosenTypeFlash:
                if (ctx.Source.ChosenType is { } flashType) State.GetPlayer(ctx.Controller).NextSpellOfSubtypeFlashThisTurn.Add(flashType);
                break;
            case NextSpellMayPayLife:
                State.GetPlayer(ctx.Controller).NextSpellMayPayLifeThisTurn = true;
                break;
            case NextNoncreatureSpellAffinity:
                State.GetPlayer(ctx.Controller).NextNoncreatureSpellAffinityThisTurn++;
                break;
            case SpellsCostLessThisTurn scl:
                State.GetPlayer(ctx.Controller).SpellCostReductionsThisTurn.Add(new SpellCostReductionThisTurn(scl.Filter, Math.Max(0, Eval(scl.Amount, ctx)), scl.Next) { UntilYourNextTurn = scl.UntilYourNextTurn });
                break;
            case LookAtTopMayBottom { Count: > 1 } lbn:
            {
                var library = State.GetPlayer(ctx.Controller).Library;
                var looked = library.Take(lbn.Count).ToList();
                bool bottomed = false;
                if (looked.Count > 0)
                {
                    Look(ctx.Controller, looked);
                    Emit(new LookedAtTop(ctx.Controller, looked.Count, 0, Scry: false));
                    if (await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller),
                            new YesNoRequest($"Put {(looked.Count == 1 ? "that card" : "those cards")} on the bottom of your library in any order?", ctx.Source.Id)))
                    {
                        foreach (var id in await OrderAsync(ctx.Controller, looked, "Choose the card to put on the bottom next", ctx.Source)) { library.Remove(id); library.Add(id); }
                        Emit(new ChoiceMade(ctx.Source.Id, $"{State.GetPlayer(ctx.Controller).Name} puts {looked.Count} card{(looked.Count == 1 ? "" : "s")} on the bottom of their library"));
                        bottomed = true;
                    }
                }
                // "If you do": with no cards to look at, nothing was put on the bottom (rule 609.3), so it's "otherwise".
                if (bottomed && lbn.IfYouDo is { } ifDone) await ApplyAllAsync(ifDone, ctx);
                else if (!bottomed && lbn.Otherwise is { } otherwise) await ApplyAllAsync(otherwise, ctx);
                break;
            }
            case LookAtTopMayBottom lb:
                foreach (var owner in PlayersFor(lb.Who, ctx).ToList())
                {
                    var library = State.GetPlayer(owner).Library;
                    if (library.Count == 0) continue;
                    var top = library[0];
                    Look(ctx.Controller, new[] { top });
                    Emit(new LookedAtTop(ctx.Controller, 1, 0, Scry: false));
                    if (await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller),
                            new YesNoRequest($"Put {State.GetCard(top).Name} on the bottom of {State.GetPlayer(owner).Name}'s library?", top)))
                    {
                        library.Remove(top);
                        library.Add(top);
                        Emit(new ChoiceMade(ctx.Source.Id, $"{State.GetPlayer(ctx.Controller).Name} puts the top card of {State.GetPlayer(owner).Name}'s library on the bottom"));
                    }
                }
                break;
            case SkipNextTurn snt:
                foreach (var player in PlayersFor(snt.Who, ctx).ToList()) State.GetPlayer(player).TurnsToSkip++;
                break;
            case SkipNextUntapStep snu:
                foreach (var player in PlayersFor(snu.Who, ctx).ToList()) State.GetPlayer(player).UntapStepsToSkip++;
                break;
            case SelfAndBlockedOnTopThenShuffle blockedOnTop:
            {
                var moving = new List<Card>();
                if (ctx.Source.Zone == Zone.Battlefield && IsSourceObject(ctx)) moving.Add(ctx.Source);
                if (State.Combat is { } fight)
                    moving.AddRange(fight.Attacks.Where(a => a.Blockers.Contains(ctx.Source.Id)).Select(a => State.GetCard(a.Attacker))
                        .Where(c => c.Zone == Zone.Battlefield && c.IsCreature));
                if (blockedOnTop.AndBlocking)
                    moving.AddRange(IsSourceObject(ctx) && ctx.Source.Zone == Zone.Battlefield
                        ? (State.Combat?.FindAttack(ctx.Source.Id)?.Blockers ?? new()).Select(State.GetCard).Where(c => c.Zone == Zone.Battlefield && c.IsCreature)
                        : (State.Combat?.BlockersWhenLeft.GetValueOrDefault(ctx.Source.Id) ?? new()).Select(b => (Card: State.GetCard(b.Card), b.Version))
                            .Where(b => b.Card.Zone == Zone.Battlefield && b.Card.Version == b.Version).Select(b => b.Card));
                if (moving.Count == 0) break;
                // They are put on top at the same time; then each of those players shuffles once.
                var owners = moving.Select(c => c.Owner).Distinct().ToList();
                BeginSimultaneous();
                foreach (var card in moving) await MoveCardAsync(card.Id, Zone.Library);
                EndSimultaneous();
                foreach (var owner in State.ApnapOrder().Where(owners.Contains).ToList()) Shuffle(State.GetPlayer(owner));
                break;
            }
            case TokenWithDestroyedStats tw:
                foreach (var died in ctx.Results.DestroyedCards.Select(State.GetCard).ToList())
                {
                    // It died (destroyed into the graveyard), judged by its power and toughness as it last existed on the battlefield.
                    if (died.LastKnownInfo is not { } lki || !lki.Types.HasFlag(CardType.Creature)) continue;
                    var token = tw.Token with { Power = lki.Power, Toughness = lki.Toughness, PowerFrom = null, ToughnessFrom = null };
                    ctx.Results.Created.AddRange((await CreateTokenEventAsync(ctx.Controller, token, 1, false, ctx.Source)).Originals);
                }
                break;
            case CopiesOfDestroyedHalved ch:
                foreach (var died in ctx.Results.DestroyedCards.Select(State.GetCard).ToList())
                {
                    // It died: a creature put into a graveyard from the battlefield (a token there too, before it ceased to exist).
                    if (died.LastKnownInfo is not { CopiableValues: { } values } lki || !lki.Types.HasFlag(CardType.Creature)) continue;
                    int HalfUp(int n) => (int)Math.Ceiling(n / 2.0);
                    var copy = values with
                    {
                        IsToken = true, ImageByName = values.ImageByName || (!values.IsToken && values.ImageKey is null),
                        Power = HalfUp(lki.Power), Toughness = HalfUp(lki.Toughness), PowerFrom = null, ToughnessFrom = null,
                    };
                    ctx.Results.Created.AddRange((await CreateTokenEventAsync(lki.Controller, copy, ch.Count, false, ctx.Source, lki.CopiableBackFaceUp)).Originals);
                }
                break;
            case EachDrawsDamageDealtToSource:
            {
                // The object as it was on the battlefield (this ability triggered as it left).
                int version = (ctx.SourceVersion ?? ctx.Source.Version) - (ctx.Source.Zone == Zone.Battlefield ? 0 : 1);
                var dealtBy = State.DamageLog.Where(r => r.Turn == State.TurnNumber && r.TargetCard == ctx.Source.Id && r.TargetVersion == version && r.SourceController is not null)
                    .GroupBy(r => r.SourceController!.Value).ToDictionary(g => g.Key, g => g.Sum(r => r.Amount));
                foreach (var player in State.ApnapOrder().ToList())
                    if (dealtBy.TryGetValue(player, out int amount) && amount > 0) await DrawAsync(player, amount);
                break;
            }
            case ReturnToHandAtEndOfCombat re:
                foreach (var card in CardsFor(re.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                    State.AtEndOfCombat.Add(new DelayedTrigger(ctx.Source.Id, ReturnThatCreatureToHand, ctx.Controller, 0) { AboutCard = (card.Id, card.Version) });
                break;
            case RevealTopCastOneFree rc:
            {
                var player = State.GetPlayer(ctx.Controller);
                var revealed = player.Library.Take(Math.Max(0, Eval(rc.Count, ctx))).ToList();
                if (revealed.Count == 0) break;
                if (!rc.Look)
                {
                    RevealToAll(revealed);
                    Emit(new CardsRevealed(ctx.Controller, revealed));
                }
                else foreach (var id in revealed) State.GetCard(id).KnownTo.Add(ctx.Controller);
                int maxValue = rc.MaxManaValue is { } rcMax ? Eval(rcMax, ctx) : int.MaxValue;
                var castable = revealed.Select(State.GetCard).Where(c => !c.Is(CardType.Land) && ManaValueOf(c) <= maxValue
                    && Matches(rc.Filter with { Controller = ControllerFilter.Any }, c, ctx.Controller, ctx.Source, ctx.Controller)
                    && HasLegalTargets(CastingTargets(c.Definition), ctx.Controller, c.Id)).ToList();
                if (castable.Count > 0)
                {
                    var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                        $"{ctx.Source.Name}: you may cast one of these without paying its mana cost", ctx.Source.Id,
                        castable.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller, reveal: true)).ToList(), 0, 1, CardChoicePurpose.Keep));
                    Require(pick.Count <= 1 && pick.All(id => castable.Any(c => c.Id == id)), "Choose one of the revealed cards.");
                    if (pick.Count == 1) await CastNowWithoutPayingAsync(player, pick[0]);
                }
                var rest = revealed.Where(id => State.GetCard(id).Zone == Zone.Library).ToList();
                Rng.Shuffle(rest);
                foreach (var id in rest) { player.Library.Remove(id); player.Library.Add(id); }
                PlacedInUnseenOrder(rest, null);
                break;
            }
            case AttackersAttackAgainNotYou:
            {
                if (State.Combat is not { } combat) break;
                var attackers = combat.Attacks.Select(a => State.GetCard(a.Attacker)).Where(c => c.Zone == Zone.Battlefield).ToList();
                foreach (var attacker in attackers)
                {
                    combat.Remove(attacker.Id);
                    Untap(attacker);
                    State.NextCombatRules.Add((attacker.Id, attacker.Version, ctx.Controller, State.TurnNumber));
                }
                _extraCombats++;
                _extraCombatAttackers.Add(null);
                break;
            }
            case ExileLibrary el:
                foreach (var owner in PlayersFor(el.Who, ctx).ToList())
                {
                    BeginSimultaneous();
                    foreach (var id in State.GetPlayer(owner).Library.ToList()) await MoveCardAsync(id, Zone.Exile);
                    EndSimultaneous();
                }
                break;
            case DiscardOrSacrifice ds:
            {
                var players = ds.Who.SelectMany(w => PlayersFor(w, ctx)).Distinct().ToHashSet();
                var discards = new List<(PlayerId Player, CardId Card)>();
                var sacrifices = new List<CardId>();
                foreach (var player in State.ApnapOrder().Where(players.Contains).ToList())
                {
                    var hand = State.GetPlayer(player).Hand.ToList();
                    var permanents = State.PermanentsControlledBy(player).Where(c => CanBeSacrificedBy(c, player)).ToList();
                    if (hand.Count == 0 && permanents.Count == 0) continue;
                    bool discard = permanents.Count == 0;
                    if (hand.Count > 0 && permanents.Count > 0)
                    {
                        int way = await ControllerOf(player).ChooseOptionAsync(ViewFor(player), new OptionRequest($"{ctx.Source.Name}: discard a card or sacrifice a permanent?",
                            ctx.Source.Id, new[] { "Discard a card", "Sacrifice a permanent" }, OptionKind.Other));
                        Require(way is 0 or 1, "Choose one of the options.");
                        discard = way == 0;
                    }
                    if (discard)
                    {
                        var pick = await ControllerOf(player).ChooseCardsAsync(ViewFor(player), new CardChoiceRequest("Discard a card", ctx.Source.Id,
                            hand.Select(id => ViewBuilder.Card(State, id, player)).ToList(), 1, 1, CardChoicePurpose.Discard));
                        Require(pick.Count == 1 && hand.Contains(pick[0]), "Choose a card from your hand.");
                        discards.Add((player, pick[0]));
                    }
                    else
                    {
                        var pick = await ControllerOf(player).ChooseCardsAsync(ViewFor(player), new CardChoiceRequest("Sacrifice a permanent", ctx.Source.Id,
                            permanents.Select(c => ViewBuilder.Card(State, c.Id, player)).ToList(), 1, 1, CardChoicePurpose.Sacrifice));
                        Require(pick.Count == 1 && permanents.Any(c => c.Id == pick[0]), "Choose a permanent you control.");
                        sacrifices.Add(pick[0]);
                    }
                }
                BeginSimultaneous();
                foreach (var (player, card) in discards) await DiscardCardAsync(player, card, ctx.Controller, byEffect: true);
                foreach (var card in sacrifices) await SacrificePermanentAsync(card);
                EndSimultaneous();
                ctx.Results.PutIntoGraveyard.Clear();
                ctx.Results.PutIntoGraveyard.AddRange(discards.Select(d => d.Card).Concat(sacrifices).Where(id => State.GetCard(id).Zone == Zone.Graveyard));
                break;
            }
            case SwitchPowerToughness sw:
                foreach (var switched in CardsFor(sw.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                    State.UntilEndOfTurn.Add(new UntilEndOfTurnEffect(switched.Id, switched.Version, 0, 0, Array.Empty<Keyword>())
                        { SwitchesPowerToughness = true, Timestamp = NewTimestamp() });
                break;
            case ControlPlayerNextTurn cp:
                // Applies from the start of that player's next turn (rule 722.1); the latest such effect wins.
                if (cp.ThenExtraTurn) State.ExtraTurnAfterNextTurn.AddRange(PlayersFor(cp.Player, ctx));
                foreach (var controlled in PlayersFor(cp.Player, ctx).ToList())
                    (cp.CombatPhaseOnly ? State.PendingCombatControl : State.PendingPlayerControl).Add((controlled, ctx.Controller, NewTimestamp()));
                break;
            case GainSunburst gs:
                foreach (var spell in CardsFor(gs.What, ctx).Where(c => c.Zone == Zone.Stack).ToList())
                    State.SunburstOnEnter.Add((spell.Id, spell.Version));
                break;
            case ShuffleHandIntoLibrary sh:
            {
                var shuffledFromHand = new List<(PlayerId Player, int Count)>();
                foreach (var owner in PlayersFor(sh.Who, ctx).ToList())
                {
                    var player = State.GetPlayer(owner);
                    shuffledFromHand.Add((owner, player.Hand.Count));
                    BeginSimultaneous();
                    foreach (var id in player.Hand.ToList()) await MoveCardAsync(id, Zone.Library);
                    if (sh.WithGraveyard) foreach (var id in player.Graveyard.ToList()) await MoveCardAsync(id, Zone.Library);
                    EndSimultaneous();
                    Shuffle(player);
                }
                if (sh.DrawThatMany)
                    foreach (var (drawer, count) in shuffledFromHand)
                        if (count > 0 && !State.GetPlayer(drawer).HasLost) await DrawAsync(drawer, count);
                break;
            }
            case RepeatProcess when ctx.Resolving is not null:
                ctx.Results.Milled.Clear(); // "if an Insect card was milled this way": each time through the process counts only its own
                ctx.Results.Found.Clear(); // "reveal the top card … If it's a land card, put it into your graveyard and repeat": the next card is the one revealed
                ctx.Process.Again = true; // it begins again once this time through is over (ApplyProcessAsync)
                break;
            case CreatureSpellsUncounterableThisTurn:
                // It covers the creature spells already cast this turn too, not only later ones.
                State.GetPlayer(ctx.Controller).CreatureSpellsUncounterableThisTurn = true;
                foreach (var spell in State.Stack.OfType<SpellOnStack>().Where(s => s.Controller == ctx.Controller && State.GetCard(s.Card).IsCreature))
                    State.GetCard(spell.Card).Uncounterable = true;
                break;
            case RemoveUpToCounters ru:
            {
                int upTo = ru.MaxFrom is { } maxFrom ? Math.Max(0, Eval(maxFrom, ctx)) : ru.Max;
                int leftAmong = upTo;
                foreach (var card in CardsFor(ru.From, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                {
                    int left = ru.Among ? leftAmong : upTo;
                    var kinds = card.Counters.Where(kv => kv.Value > 0 && (ru.Kind is null || kv.Key == ru.Kind)).Select(kv => kv.Key).ToList();
                    foreach (var kind in kinds)
                    {
                        if (left == 0) break;
                        int most = Math.Min(left, card.CounterCount(kind));
                        // "Remove X counters": what the kinds still to come can't make up for has to be of this kind.
                        int least = ru.Exactly ? Math.Clamp(left - kinds.SkipWhile(k => k != kind).Skip(1).Sum(card.CounterCount), 0, most) : 0;
                        int n = least == most ? most : await ControllerOf(ctx.Controller).ChooseNumberAsync(ViewFor(ctx.Controller),
                            new NumberRequest($"{ctx.Source.Name}: remove how many {kind} counters from {card.Name}?", ctx.Source.Id, least, most));
                        Require(n >= least && n <= most, $"Choose a number from {least} to {most}.");
                        if (n > 0)
                        {
                            int before = card.CounterCount(kind);
                            RemoveCountersFrom(card, kind, n);
                            ctx.Results.CountersRemoved += before - card.CounterCount(kind); // "the number of counters removed this way"
                        }
                        left -= n;
                    }
                    if (ru.Among) leftAmong = left;
                }
                if (ru.Kind is null && ru.From.Kind == SubjectKind.Target)
                    foreach (var player in PlayersFor(ru.From, ctx).Select(State.GetPlayer).ToList()) await RemoveCountersFromPlayerAsync(player, upTo, ctx);
                break;
            }
            case LoyaltyAbilitiesAtInstantSpeed li:
                State.GetPlayer(ctx.Controller).InstantLoyaltySubtypes.Add(li.Subtype);
                break;
            case EmpowerJace ej:
                await EmpowerJaceAsync(ctx.Controller, Eval(ej.Amount, ctx), ctx.Source);
                break;
            case BecomeRenowned br:
                foreach (var card in CardsFor(br.What, ctx).ToList())
                {
                    bool already = card.Renowned;
                    card.Renowned = true;
                    if (!already && card.Zone == Zone.Battlefield) QueueBecameRenowned(card);
                }
                break;
            case Transform tf:
                foreach (var card in CardsFor(tf.What, ctx).Distinct().ToList())
                {
                    if (card.Id == ctx.Source.Id)
                    {
                        // An ability of this permanent: only the object it came from (rule 400.7), and only if that object hasn't
                        // transformed since the ability was put on the stack or, for a delayed ability, was created (701.27f).
                        if (!IsSourceObject(ctx)) continue;
                        if (ctx.SourceTransforms is { } before && before != card.TransformCount) continue;
                    }
                    if (TransformPermanent(card)) await AsItTransformedAsync(card);
                }
                break;
            case Regenerate rg:
                foreach (var card in CardsFor(rg.What, ctx)) card.RegenerationShields++;
                break;
            case Populate:
            {
                var tokens = State.PermanentsControlledBy(ctx.Controller).Where(c => c.IsCreature && c.Definition.IsToken).ToList();
                if (tokens.Count == 0) break;
                var pick = tokens.Count == 1 ? new[] { tokens[0].Id } : await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller),
                    new CardChoiceRequest("Populate: choose a creature token to copy", ctx.Source.Id, tokens.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), 1, 1, CardChoicePurpose.Keep));
                Require(pick.Count == 1 && tokens.Any(c => c.Id == pick[0]), "Choose one of your creature tokens.");
                var original = State.GetCard(pick[0]);
                // A copy of a token copies its copiable values (rule 707.2): the original definition.
                var (populated, populatedBackUp) = CopiableForToken(original);
                foreach (var made in (await CreateTokenEventAsync(ctx.Controller, populated with { IsToken = true }, 1, false, ctx.Source, populatedBackUp)).Originals) ctx.Results.Created.Add(made);
                break;
            }
            case CastWithMadness:
            {
                // The card exiled by madness, still that object (rule 400.7); cast at this time whatever its type (702.35c).
                if (ctx.Trigger?.Subject is not { } madnessId || State.GetCard(madnessId) is not { Zone: Zone.Exile } card || card.Version != ctx.Trigger.SubjectVersion
                    || (State.MadnessCosts.LastOrDefault(m => m.Card == card.Id && m.Version == card.Version).Cost ?? card.Definition.Madness) is not { } madnessCost) break;
                bool cast = false;
                _miracleCost[card.Id] = madnessCost;
                card.CastForMadness = true; // known as its targets and any division are announced
                try
                {
                    if (CanBeCast(card, ctx.Controller, flashExtra: false)
                        && await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"Cast {card.Name} for its madness cost {madnessCost}?", card.Id)))
                        cast = await CastSpellAsync(State.GetPlayer(ctx.Controller), card.Id, back: false);
                }
                finally { _miracleCost.Remove(card.Id); }
                if (!cast) card.CastForMadness = false;
                State.MadnessCosts.RemoveAll(m => m.Card == madnessId);
                if (!cast && card.Zone == Zone.Exile && card.Version == ctx.Trigger.SubjectVersion) await MoveCardAsync(card.Id, Zone.Graveyard);
                break;
            }
            case CastForMiracle:
            {
                if (ctx.Trigger?.Subject is not { } drawn || State.GetCard(drawn) is not { Zone: Zone.Hand } card || card.Version != ctx.Trigger.SubjectVersion
                    || MiracleCost(card) is not { } miracle) break;
                _miracleCost[card.Id] = miracle;
                try
                {
                    if (!CanBeCast(card, ctx.Controller, flashExtra: false)
                        || !await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"Cast {card.Name} for its miracle cost {miracle}?", card.Id))) break;
                    await CastSpellAsync(State.GetPlayer(ctx.Controller), card.Id, back: false); // the face with miracle
                }
                finally { _miracleCost.Remove(card.Id); }
                break;
            }
            case ThisSpellToLibraryBottom:
                if (ctx.Source.Zone == Zone.Stack) _spellToLibraryBottom = ctx.Source.Id;
                break;
            case ThisSpellToHand:
                if (ctx.Source.Zone == Zone.Stack) _spellToHand = ctx.Source.Id;
                break;
            case ExileThisSpell:
                if (ctx.Source.Zone == Zone.Stack) _exileResolvingSpell = ctx.Source.Id;
                break;
            case Vote vote:
                await VoteAsync(vote, ctx);
                break;
            case DamageToYouGoesTo dtg:
                foreach (var card in CardsFor(dtg.What, ctx).Where(c => c.Zone == Zone.Battlefield).Take(1).ToList())
                    State.DamageSpongesThisTurn.Add((ctx.Controller, card.Id, card.Version, State.TurnNumber));
                break;
            case SecretlyChoose sc:
                await SecretlyChooseAsync(sc, ctx);
                break;
            case StunVotedCreatures:
                await StunVotedCreaturesAsync(ctx);
                break;
            case ShareCombatKeywordsAmongYourCreatures:
            {
                var yours = State.PermanentsControlledBy(ctx.Controller).Where(c => c.IsCreature).ToList();
                if (yours.Count == 0) break;
                var shared = Enum.GetValues<Keyword>().Where(k => k is Keyword.Flying or Keyword.Fear or Keyword.FirstStrike or Keyword.DoubleStrike or Keyword.Trample or Keyword.Vigilance
                        || k.ToString().StartsWith("ProtectionFrom", StringComparison.Ordinal) || k.ToString().EndsWith("walk", StringComparison.Ordinal))
                    .Where(k => yours.Any(c => c.Has(k)))
                    .Concat(yours.SelectMany(c => c.AuraColorProtections).Select(p => Keywords.ProtectionFrom(p.Color)).OfType<Keyword>())
                    .Distinct().ToList();
                var types = yours.Aggregate(CardType.None, (all, c) => all | c.ProtectionFromTypes);
                var players = yours.SelectMany(c => c.ProtectedFromPlayers).Distinct().ToList();
                var subtypes = yours.SelectMany(c => (c.HasTextAbilities ? c.Definition.ProtectionFromSubtypes : Array.Empty<string>()).Concat(c.GrantedProtectionFromSubtypes)).Distinct().ToList();
                var leasts = yours.Select(c => c.HasTextAbilities && c.Definition.ProtectionFromManaValueAtLeast is { } own ? Math.Min(own, c.GrantedProtectionFromManaValueAtLeast ?? own) : c.GrantedProtectionFromManaValueAtLeast)
                    .OfType<int>().ToList();
                bool ringBearers = yours.Any(c => c.ProtectedFromRingBearers);
                var fromMatching = yours.SelectMany(c => c.GrantedProtectionFromMatching).Distinct().ToList();
                if (shared.Count == 0 && types == CardType.None && players.Count == 0 && subtypes.Count == 0 && leasts.Count == 0 && !ringBearers && fromMatching.Count == 0) break;
                foreach (var from in fromMatching)
                    foreach (var creature in yours)
                        State.UntilEndOfTurn.Add(new UntilEndOfTurnEffect(creature.Id, creature.Version, 0, 0, Array.Empty<Keyword>()) { ProtectionFrom = from, Timestamp = NewTimestamp() });
                foreach (var creature in yours)
                    State.UntilEndOfTurn.Add(new UntilEndOfTurnEffect(creature.Id, creature.Version, 0, 0, shared)
                    {
                        ProtectionFromTypes = types, ProtectionFromPlayers = players.Count > 0 ? players : null, ProtectionFromSubtypes = subtypes.Count > 0 ? subtypes : null,
                        ProtectionFromManaValueAtLeast = leasts.Count > 0 ? leasts.Min() : null, ProtectionFromRingBearers = ringBearers, Timestamp = NewTimestamp(),
                    });
                RecomputeContinuousEffects();
                break;
            }
            case NextSpellThisTurnGains { Improvise: true } ni:
                State.NextSpellImprovise.Add((ctx.Controller, State.TurnNumber, ni.Spells));
                break;
            case NextSpellThisTurnGains { Undaunted: true } nu:
                State.NextSpellUndaunted.Add((ctx.Controller, State.TurnNumber, nu.Spells));
                break;
            case NextSpellThisTurnGains ns:
                State.NextSpellGrants.Add((ctx.Controller, State.TurnNumber, ns.Spells, ns.Cascade));
                break;
            case ExileMostVotedPermanents:
                await ExileMostVotedAsync(ctx);
                break;
            case VotersGiveCreatures vg:
                await VotersGiveCreaturesAsync(vg, ctx);
                break;
            case GainVotersPermanents gvp:
                await GainVotersPermanentsAsync(gvp, ctx);
                break;
            case ForEachPlayer fe:
            {
                var each = State.ApnapOrder().Where(PlayersFor(fe.Who, ctx).ToList().Contains)
                    .Select(p => ctx with { Controller = p, AffectedPlayer = p }).Where(c => fe.If is not { } cond || HoldsIn(cond, c)).ToList();
                // "Each player may …": everyone decides in turn order, then it's done (rule 101.4).
                if (fe.Effects is [MayDo may])
                {
                    var yes = new List<EffectContext>();
                    foreach (var c in each)
                        if (await ControllerOf(c.Controller).ChooseYesNoAsync(ViewFor(c.Controller), new YesNoRequest(may.Prompt, ctx.Source.Id))) yes.Add(c);
                    foreach (var c in yes) await ApplyAllAsync(may.Effects, c);
                    break;
                }
                foreach (var c in each) await ApplyAllAsync(fe.Effects, c);
                break;
            }
            case CantAttackPlayerThisTurn cap:
                foreach (var player in PlayersFor(cap.Player, ctx).ToList())
                    State.CantAttackThisCombat.Add((ctx.Controller, player, State.TurnNumber, -1));
                break;
            case CantSacrificeThisTurn cst:
                foreach (var card in CardsFor(cst.What, ctx).ToList())
                    State.CantSacrificeThisTurn.Add((card.Id, card.Version, ctx.Controller, State.TurnNumber));
                break;
            case OpponentsRevealUntilCreatureAssimilateOne:
            {
                var revealedBy = new List<(Engine.State.Player Player, List<CardId> Revealed)>();
                var hits = new List<CardId>();
                foreach (var opponent in State.OpponentsOf(ctx.Controller).Select(State.GetPlayer).Where(p => !p.HasLost).ToList())
                {
                    var revealed = new List<CardId>();
                    foreach (var id in opponent.Library)
                    {
                        revealed.Add(id);
                        if (State.GetCard(id).Is(CardType.Creature)) { hits.Add(id); break; }
                    }
                    if (revealed.Count == 0) continue;
                    RevealToAll(revealed);
                    Emit(new CardsRevealed(opponent.Id, revealed));
                    revealedBy.Add((opponent, revealed));
                }
                ctx.Results.Found.Clear();
                ctx.Results.Found.AddRange(hits);
                await AssimilateAsync(new Assimilate(new Subject(SubjectKind.Found)) { ChooseOne = true }, ctx);
                foreach (var (opponent, revealed) in revealedBy)
                {
                    var rest = revealed.Where(id => State.GetCard(id).Zone == Zone.Library && opponent.Library.Contains(id)).ToList();
                    foreach (var id in rest) opponent.Library.Remove(id);
                    Rng.Shuffle(rest);
                    opponent.Library.AddRange(rest);
                    PlacedInUnseenOrder(rest, null);
                }
                break;
            }
            case Assimilate asm:
                await AssimilateAsync(asm, ctx);
                break;
            case CantAttackYouThisCombat cay:
                foreach (var player in PlayersFor(cay.Who, ctx).ToList())
                    State.CantAttackThisCombat.Add((player, ctx.Controller, State.TurnNumber, State.CombatsThisTurn));
                break;
            default:
                return false;
        }
        return true;
    }
}
