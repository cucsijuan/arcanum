// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;

namespace Arcanum.Engine;

/// <summary>Opponents who can't both cast spells and attack in a turn, and the effects in <see cref="AlmanacEffect"/>.</summary>
public sealed partial class Game
{
    /// <summary>"Each opponent who cast a spell this turn can't attack with creatures": the player cast one and an opponent of theirs has it.</summary>
    private bool AttackForbiddenByCasting(PlayerId player) =>
        State.GetPlayer(player).SpellsCastThisTurn.Count > 0
        && State.OpponentsOf(player).Any(o => State.PermanentsControlledBy(o).Any(c => c.HasTextAbilities && c.Definition.OpponentsWhoCastCantAttack));

    /// <summary>"Each opponent who attacked with a creature this turn can't cast spells": the player attacked and an opponent of theirs has it.</summary>
    private bool CastingForbiddenByAttacking(PlayerId player) =>
        State.GetPlayer(player).AttackedThisTurn
        && State.OpponentsOf(player).Any(o => State.PermanentsControlledBy(o).Any(c => c.HasTextAbilities && c.Definition.OpponentsWhoAttackedCantCast));

    private static readonly ObjectFilter NontokenCreature = new(CardType.Creature, Token: false);

    /// <summary>What is exiled instead of entering when it wasn't cast: this turn's effects, and permanents that say so.</summary>
    private IEnumerable<(ObjectFilter Filter, PlayerId Controller)> UncastEnteringExiled() =>
        State.ExileUncastEntering.Where(r => r.Turn == State.TurnNumber).Select(r => (r.Filter, r.Controller))
            .Concat(State.Battlefield.Select(State.GetCard).Where(c => c.HasTextAbilities && c.Definition.UncastNontokenCreaturesExiled).Select(c => (NontokenCreature, c.Controller)));

    private async Task ApplyAlmanacAsync(AlmanacEffect effect, EffectContext ctx)
    {
        switch (effect)
        {
            case EachNamesThenRevealsTop each:
            {
                var players = InTurnOrder(each.Who, ctx);
                var named = new Dictionary<PlayerId, string?>();
                foreach (var player in players)
                {
                    named[player] = await ChooseCardNameAsync(player, ctx.Source.Id, $"{ctx.Source.Name}: choose a card name");
                    if (named[player] is { } name) Emit(new ChoiceMade(ctx.Source.Id, $"{State.GetPlayer(player).Name} names {name}"));
                }
                var revealed = players.Where(p => State.GetPlayer(p).Library.Count > 0).ToDictionary(p => p, p => State.GetPlayer(p).Library[0]);
                foreach (var (player, top) in revealed) Emit(new CardsRevealed(player, new[] { top }));
                foreach (var (player, top) in revealed)
                {
                    if (State.GetCard(top).Zone != Zone.Library) continue;
                    if (named[player] is { } name && HasName(State.GetCard(top), name)) await MoveCardAsync(top, Zone.Hand);
                    else await MoveCardAsync(top, Zone.Library, toBottom: true);
                }
                break;
            }
            case RevealRandomPutLandOrCastFree random:
                foreach (var pid in PlayersFor(random.Who, ctx).Distinct().ToList())
                {
                    var player = State.GetPlayer(pid);
                    if (player.Hand.Count == 0) continue;
                    var id = player.Hand[Rng.Next(player.Hand.Count)];
                    Emit(new CardsRevealed(pid, new[] { id }));
                    if (State.GetCard(id).Is(CardType.Land)) await MoveCardAsync(id, Zone.Battlefield, controller: pid);
                    else await CastFreeIfAbleAsync(player, id, Zone.Hand);
                }
                break;
            case ScrambleControl scramble:
            {
                var players = State.LivingPlayers.Select(p => p.Id).ToList();
                var all = State.Battlefield.Select(State.GetCard).Where(c => Matches(scramble.Filter, c, c.Controller, ctx.Source, ctx.Controller)).ToList();
                long stamp = NewTimestamp();
                foreach (var card in all)
                    State.ControlEffects.Add(new ControlEffect(card.Id, card.Version, players[Rng.Next(players.Count)], stamp) { MadeOnTurn = State.TurnNumber });
                RecomputeContinuousEffects();
                foreach (var card in all) Untap(card);
                break;
            }
            case SkipNextCombatPhase skip:
                foreach (var who in PlayersFor(skip.Who, ctx).ToList()) State.GetPlayer(who).CombatPhasesToSkip++;
                break;
            case CantBeRegeneratedThisTurn no:
                foreach (var card in CardsFor(no.What, ctx).Where(c => c.Zone == Zone.Battlefield)) card.CantRegenerateTurn = State.TurnNumber;
                break;
            case YouChooseBlocksThisCombat:
                State.BlocksChosenThisCombat.RemoveAll(b => b.Combat != State.CombatSerial);
                State.BlocksChosenThisCombat.Add((ctx.Controller, State.CombatSerial, ctx.Source.Id));
                Emit(new ChoiceMade(ctx.Source.Id, $"{State.GetPlayer(ctx.Controller).Name} chooses which creatures block this combat and how they block") { Sentence = true });
                break;
            case NextSpellFlash flash:
                State.GetPlayer(ctx.Controller).NextSpellFlashThisTurn.Add(flash.Spells);
                break;
            case CopyOneExiledThisWay copies:
            {
                var options = ctx.Results.Exiled.Distinct().Where(id => State.GetCard(id) is { Zone: Zone.Exile } c
                    && Matches(copies.Filter with { Controller = ControllerFilter.Any }, c, c.Owner, ctx.Source, ctx.Controller)).ToList();
                if (options.Count == 0) break;
                var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest($"{ctx.Source.Name}: choose a card to copy", ctx.Source.Id,
                    options.Select(id => ViewBuilder.Card(State, id, ctx.Controller, reveal: true)).ToList(), 1, 1, CardChoicePurpose.Keep));
                Require(pick.Count == 1 && options.Contains(pick[0]), "Choose one of the exiled cards.");
                var single = ctx with { Results = new EffectResults() };
                single.Results.Found.Add(pick[0]);
                await ApplyAsync(new CastCopyOfExiled(new Subject(SubjectKind.Found)) { Times = copies.Times }, single);
                break;
            }
            case GuessHandCardManaValue guess:
            {
                var player = State.GetPlayer(ctx.Controller);
                if (player.Hand.Count == 0 || PlayersFor(guess.Guesser, ctx).Cast<PlayerId?>().FirstOrDefault() is not { } guesser) break;
                var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest($"{ctx.Source.Name}: choose a card in your hand", ctx.Source.Id,
                    player.Hand.Select(id => ViewBuilder.Card(State, id, ctx.Controller)).ToList(), 1, 1, CardChoicePurpose.Keep));
                Require(pick.Count == 1 && player.Hand.Contains(pick[0]), "Choose a card in your hand.");
                int answer = await ControllerOf(guesser).ChooseOptionAsync(ViewFor(guesser), new OptionRequest(
                    $"{ctx.Source.Name}: guess whether the mana value of the card {player.Name} chose is greater than {guess.GreaterThan}", ctx.Source.Id,
                    new[] { "It's greater", "It isn't greater" }, OptionKind.Other));
                Require(answer is 0 or 1, "Guess one of the options.");
                bool right = (answer == 0) == (State.GetCard(pick[0]).ManaValue > guess.GreaterThan);
                Emit(new ChoiceMade(ctx.Source.Id, $"{State.GetPlayer(guesser).Name} guesses {(right ? "right" : "wrong")}") { Sentence = true });
                if (!right && State.GetCard(pick[0]) is { } card && !card.Is(CardType.Land) && HasLegalTargets(CastingTargets(card.Definition), ctx.Controller, card.Id)
                    && await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"Cast {card.Name} without paying its mana cost?", card.Id)))
                    await CastNowWithoutPayingAsync(player, card.Id);
                break;
            }
            case NameThenRevealUntil:
            {
                var player = State.GetPlayer(ctx.Controller);
                if (await ChooseCardNameAsync(ctx.Controller, ctx.Source.Id, $"{ctx.Source.Name}: choose a card name") is not { } name) break;
                Emit(new ChoiceMade(ctx.Source.Id, $"{player.Name} names {name}"));
                int at = player.Library.FindIndex(id => HasName(State.GetCard(id), name));
                var revealed = player.Library.Take(at < 0 ? player.Library.Count : at + 1).ToList();
                if (revealed.Count == 0) break;
                Emit(new CardsRevealed(ctx.Controller, revealed));
                if (at >= 0) await MoveCardAsync(revealed[^1], Zone.Hand);
                var others = at >= 0 ? revealed.SkipLast(1).ToList() : revealed;
                BeginSimultaneous();
                foreach (var id in others) await MoveCardAsync(id, Zone.Exile);
                EndSimultaneous();
                int exiled = others.Count(id => State.GetCard(id).Zone == Zone.Exile);
                if (exiled > 0) ChangeLife(ctx.Controller, -exiled);
                break;
            }
            case SacrificeEachUnlessPaysLife eachPays:
                await SacrificeEachUnlessPaysLifeAsync(eachPays, ctx);
                break;
            case DefeatSiege:
                await DefeatSiegeAsync(ctx);
                break;
            case MakeUncounterable sure:
                foreach (var spell in CardsFor(sure.What, ctx).Where(c => c.Zone == Zone.Stack)) spell.Uncounterable = true;
                break;
            case DestroyLandOfEachBasicType:
            {
                var chosen = new List<Card>();
                foreach (var type in new[] { "Plains", "Island", "Swamp", "Mountain", "Forest" })
                {
                    var lands = State.Battlefield.Select(State.GetCard).Where(c => c.HasSubtype(type)).ToList();
                    if (lands.Count == 0) continue;
                    var pick = lands.Count == 1 ? new[] { lands[0].Id } : await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                        $"{ctx.Source.Name}: choose the {type} to destroy", ctx.Source.Id,
                        lands.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), 1, 1, CardChoicePurpose.Weaken));
                    Require(pick.Count == 1 && lands.Any(c => c.Id == pick[0]), "Choose one of the lands.");
                    if (chosen.All(c => c.Id != pick[0])) chosen.Add(State.GetCard(pick[0]));
                }
                await DestroyTogetherAsync(chosen, ctx);
                break;
            }
            case SearchOneOfEach each:
                await SearchOneOfEachAsync(each, ctx);
                break;
            case SearchNamesakesOfYours search:
                await SearchNamesakesOfYoursAsync(search, ctx);
                break;
        }
    }

    private async Task SearchOneOfEachAsync(SearchOneOfEach s, EffectContext ctx)
    {
        var who = ctx.Controller;
        var player = State.GetPlayer(who);
        var found = new List<CardId>();
        if (await BeginSearchAsync(who, player, ctx.Source.Id))
            foreach (var filter in s.Filters)
            {
                var options = player.Library.Where(id => !found.Contains(id) && Matches(filter with { Controller = ControllerFilter.Any }, State.GetCard(id), who, ctx.Source, who)).ToList();
                if (options.Count == 0) continue;
                var pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest($"Search your library: choose {(filter.Subtype is { Length: > 0 } type && "AEIOU".Contains(type[0]) ? "an" : "a")} {filter.Subtype ?? "matching"} card", ctx.Source.Id,
                    options.Select(id => ViewBuilder.Card(State, id, who, reveal: true)).ToList(), 0, 1, s.To == Zone.Battlefield ? CardChoicePurpose.ToBattlefield : CardChoicePurpose.ToHand));
                Require(pick.Count <= 1 && pick.All(options.Contains), "Choose among the matching cards.");
                found.AddRange(pick);
            }
        if (s.Reveal && found.Count > 0) Emit(new CardsRevealed(who, found.ToList()));
        BeginSimultaneous();
        foreach (var id in found) await MoveCardAsync(id, s.To, controller: s.To == Zone.Battlefield ? who : null);
        EndSimultaneous();
        ctx.Results.Found.AddRange(found);
        Shuffle(player);
    }

    /// <summary>One search for every matching permanent: for each name, up to as many cards with it as permanents that have it.</summary>
    private async Task SearchNamesakesOfYoursAsync(SearchNamesakesOfYours s, EffectContext ctx)
    {
        var who = ctx.Controller;
        var player = State.GetPlayer(who);
        var yours = State.PermanentsControlledBy(who).Where(c => Matches(s.Yours, c, c.Controller, ctx.Source, who)).ToList();
        var found = new List<CardId>();
        if (yours.Count > 0 && await BeginSearchAsync(who, player, ctx.Source.Id))
            foreach (var name in yours.Select(c => c.Name).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            {
                int most = yours.Count(c => HasName(c, name));
                var options = player.Library.Where(id => !found.Contains(id) && HasName(State.GetCard(id), name)
                    && Matches(s.Card with { Controller = ControllerFilter.Any }, State.GetCard(id), who, ctx.Source, who)).ToList();
                if (options.Count == 0) continue;
                most = Math.Min(most, options.Count);
                var pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest($"Search your library: choose up to {most} to put onto the battlefield",
                    ctx.Source.Id, options.Select(id => ViewBuilder.Card(State, id, who, reveal: true)).ToList(), 0, most, CardChoicePurpose.ToBattlefield));
                Require(pick.Count <= most && pick.Distinct().Count() == pick.Count && pick.All(options.Contains), "Choose among the cards with that name.");
                found.AddRange(pick);
            }
        BeginEnteringTogether();
        foreach (var id in found) await MoveCardAsync(id, Zone.Battlefield, controller: who);
        EndEnteringTogether();
        ctx.Results.Found.AddRange(found);
        Shuffle(player);
    }

    /// <summary>The planeswalkers dealt combat damage in the current damage step, with who controlled each.</summary>
    private readonly Dictionary<CardId, PlayerId> _hurtPlaneswalkersThisStep = new();

    /// <summary>"Whenever combat damage is dealt to you or a planeswalker you control" (also from a graveyard).</summary>
    private void QueueCombatDamageToYouOrPlaneswalker(PlayerId hurt)
    {
        foreach (var (observer, abilities) in Observers().Where(o => o.Card.Controller == hurt).ToList())
            foreach (var ability in abilities.Where(a => a.Trigger == TriggerEvent.CombatDamageToYouOrPlaneswalker).ToList())
                AddPending(observer.Id, ability, hurt, new TriggerInfo(Player: hurt));
    }

    /// <summary>
    /// Each player, in turn order, chooses which of their permanents to pay for, never for more life than they have; then all the life is
    /// paid and the other permanents are sacrificed at the same time.
    /// </summary>
    private async Task SacrificeEachUnlessPaysLifeAsync(SacrificeEachUnlessPaysLife s, EffectContext ctx)
    {
        int life = Math.Max(0, Eval(s.Life, ctx));
        var all = State.Battlefield.Select(State.GetCard).Where(c => Matches(s.Filter with { Controller = ControllerFilter.Any }, c, c.Controller, ctx.Source, ctx.Controller)).ToList();
        var paid = new List<(PlayerId Player, int Count)>();
        var lost = new List<CardId>();
        foreach (var player in State.ApnapOrder().ToList())
        {
            var yours = all.Where(c => c.Controller == player).ToList();
            if (yours.Count == 0) continue;
            int most = life == 0 ? yours.Count : Math.Min(yours.Count, Math.Max(0, State.GetPlayer(player).Life) / life);
            IReadOnlyList<CardId> kept = most == 0 ? Array.Empty<CardId>() : await ControllerOf(player).ChooseCardsAsync(ViewFor(player), new CardChoiceRequest(
                $"Choose the permanents to pay {life} life for. The others are sacrificed.", ctx.Source.Id,
                yours.Select(c => ViewBuilder.Card(State, c.Id, player)).ToList(), 0, most, CardChoicePurpose.PayLife) { Amount = life });
            Require(kept.Count <= most && kept.Distinct().Count() == kept.Count && kept.All(id => yours.Any(c => c.Id == id)), $"Choose at most {most} of the listed permanents.");
            if (kept.Count > 0) paid.Add((player, kept.Count));
            lost.AddRange(yours.Where(c => !kept.Contains(c.Id) && CanBeSacrificedBy(c, player)).Select(c => c.Id));
        }
        foreach (var (player, count) in paid) PayLife(player, life * count);
        BeginSimultaneous();
        foreach (var id in lost) await SacrificePermanentAsync(id);
        EndSimultaneous();
    }

    /// <summary>"Casts it without paying its mana cost if able": the cast isn't optional; a cast backed out of is asked again while it can still be cast.</summary>
    private async Task CastFreeIfAbleAsync(Player player, CardId id, Zone from)
    {
        for (int tries = 0; tries < 20; tries++)
        {
            var card = State.GetCard(id);
            if (card.Zone != from || !HasLegalTargets(CastingTargets(card.Definition), player.Id, id)) return;
            int cancelsBefore = _playerCancels;
            if (await CastNowWithoutPayingAsync(player, id) || _playerCancels == cancelsBefore) return;
        }
    }
}
