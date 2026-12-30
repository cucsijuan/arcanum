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

/// <summary>Rules and effects of the "Apex" vocabulary (docs/card-scripts.md).</summary>
public sealed partial class Game
{
    /// <summary>The card whose cycling ability is resolving ("if a cycling ability of another nonland card would cause you to draw a card").</summary>
    private CardId? _resolvingCycling;

    /// <summary>The permanents on the battlefield (of one player, or of anyone) whose text has a rule of this vocabulary.</summary>
    private IEnumerable<Card> WithApexRule(PlayerId? player, Func<ApexRules, bool> rule) =>
        (player is { } one ? State.PermanentsControlledBy(one) : State.Battlefield.Select(State.GetCard))
            .Where(c => c.HasTextAbilities && c.Definition.Apex is { } rules && rule(rules));

    private async Task ApplyApexAsync(ApexEffect effect, EffectContext ctx)
    {
        switch (effect)
        {
            case AddRandomMissingCounter random:
                foreach (var card in CardsFor(random.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                {
                    var missing = random.Kinds.Where(k => card.CounterCount(k) == 0).ToList();
                    if (missing.Count == 0) continue;
                    var kind = missing[Rng.Next(missing.Count)];
                    Emit(new ChoiceMade(card.Id, CounterName(kind)));
                    PutCounters(card, kind, 1, ctx.Controller);
                }
                break;
            case FlickerAnyNumber flicker:
            {
                var options = State.Battlefield.Select(State.GetCard).Where(c => Matches(flicker.Filter, c, c.Controller, ctx.Source, ctx.Controller)).ToList();
                if (options.Count == 0) break;
                var picked = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                    $"{ctx.Source.Name}: exile any number of permanents (they return at the beginning of the next end step)", ctx.Source.Id,
                    options.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), 0, options.Count, CardChoicePurpose.Keep));
                Require(picked.Distinct().Count() == picked.Count && picked.All(id => options.Any(c => c.Id == id)), "Choose among the listed permanents.");
                if (picked.Count == 0) break;
                var about = ctx with { Results = new EffectResults() };
                about.Results.Found.AddRange(picked);
                await ApplyAsync(new ExileAndReturnAtEndStep(new Subject(SubjectKind.Found)), about);
                break;
            }
            case MoveAnyCountersFromAmong move:
                await MoveAnyCountersFromAmongAsync(move, ctx);
                break;
            case RevealTopChooseOneForEachKeyword adaptation:
                await RevealTopChooseOneForEachKeywordAsync(adaptation, ctx);
                break;
            case KeywordCountersForGraveyard counters:
                foreach (var kind in counters.Kinds)
                {
                    var keyword = KeywordCounters.First(k => k.Counter == kind).Keyword;
                    if (!State.GetPlayer(ctx.Controller).Graveyard.Select(State.GetCard).Any(c => c.IsCreature && c.Has(keyword))) continue;
                    var creatures = State.PermanentsControlledBy(ctx.Controller).Where(c => c.IsCreature).ToList();
                    if (creatures.Count == 0) break;
                    var pick = creatures.Count == 1 ? new[] { creatures[0].Id } : await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                        $"{ctx.Source.Name}: choose a creature to put a {CounterName(kind)} counter on", ctx.Source.Id,
                        creatures.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), 1, 1, CardChoicePurpose.Keep));
                    Require(pick.Count == 1 && creatures.Any(c => c.Id == pick[0]), "Choose one of your creatures.");
                    var chosen = State.GetCard(pick[0]);
                    ctx.Results.CountersPutOn.Add((chosen.Id, kind, chosen.CounterCount(kind))); // "for each counter put on a creature this way"
                    PutCounters(chosen, kind, 1, ctx.Controller);
                    await ResolvePendingCountersAsync();
                }
                break;
            case ProtectionFromPlayerUntilYourNextTurn protection:
                foreach (var from in PlayersFor(protection.From, ctx).ToList())
                {
                    State.PlayerProtectionsUntilYourNextTurn.Add((ctx.Controller, from));
                    // An effect that changes objects' abilities locks in the set it affects (rule 611.2c).
                    foreach (var walker in State.PermanentsControlledBy(ctx.Controller).Where(c => c.Is(CardType.Planeswalker)).ToList())
                        State.UntilEndOfTurn.Add(new UntilEndOfTurnEffect(walker.Id, walker.Version, 0, 0, Array.Empty<Keyword>())
                        {
                            ProtectionFromPlayers = new[] { from }, UntilTurnOf = ctx.Controller, Timestamp = NewTimestamp(),
                        });
                }
                break;
            case ReturnUnlessControllerHasYouDraw gambit:
            {
                var creatures = CardsFor(gambit.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList();
                var returning = new List<Card>();
                int draws = 0;
                foreach (var creature in State.ApnapOrder().SelectMany(p => creatures.Where(c => c.Controller == p)).ToList())
                    if (await ControllerOf(creature.Controller).ChooseYesNoAsync(ViewFor(creature.Controller), new YesNoRequest(
                            $"{ctx.Source.Name}: have {State.GetPlayer(ctx.Controller).Name} draw a card? (Otherwise {creature.Name} returns to its owner's hand.)", creature.Id)))
                        draws++;
                    else returning.Add(creature);
                if (draws > 0) await DrawAsync(ctx.Controller, draws);
                BeginSimultaneous();
                foreach (var creature in returning) await MoveCardAsync(creature.Id, Zone.Hand);
                EndSimultaneous();
                break;
            }
            case EachChoosesFromGraveyardForYou dredge:
            {
                var chosen = new List<CardId>();
                var who = PlayersFor(dredge.Who, ctx).ToList();
                foreach (var player in State.ApnapOrder().Where(who.Contains).ToList())
                {
                    var options = State.GetPlayer(player).Graveyard.Select(State.GetCard)
                        .Where(c => Matches(dredge.Filter with { Controller = ControllerFilter.Any }, c, player, ctx.Source, ctx.Controller)).ToList();
                    if (options.Count == 0) continue;
                    var pick = options.Count == 1 ? new[] { options[0].Id } : await ControllerOf(player).ChooseCardsAsync(ViewFor(player), new CardChoiceRequest(
                        $"{ctx.Source.Name}: choose a card in your graveyard ({State.GetPlayer(ctx.Controller).Name} puts it onto the battlefield)", ctx.Source.Id,
                        options.Select(c => ViewBuilder.Card(State, c.Id, player)).ToList(), 1, 1, CardChoicePurpose.Discard));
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
            default:
                throw new InvalidOperationException($"Unknown effect {effect.GetType().Name}");
        }
    }

    private async Task MoveAnyCountersFromAmongAsync(MoveAnyCountersFromAmong move, EffectContext ctx)
    {
        if (CardsFor(move.To, ctx).FirstOrDefault() is not { Zone: Zone.Battlefield } to) return;
        // A counter that can't be put on the other permanent isn't moved (rule 122.5).
        if (CountersBannedOn(to, null) || to.Has(Keyword.CantHaveCounters)) return;
        var from = State.Battlefield.Select(State.GetCard).Where(c => c.Id != to.Id && Matches(move.From, c, c.Controller, ctx.Source, ctx.Controller)).ToList();
        var moved = new List<(Card From, CounterKind Kind, int Count)>();
        foreach (var card in from)
            foreach (var (kind, most) in card.Counters.Where(kv => kv.Value > 0).OrderBy(kv => kv.Key).ToList())
            {
                int count = await ControllerOf(ctx.Controller).ChooseNumberAsync(ViewFor(ctx.Controller), new NumberRequest(
                    $"{ctx.Source.Name}: move how many {CounterName(kind)} counters from {card.Name} to {to.Name}?", ctx.Source.Id, 0, most));
                Require(count >= 0 && count <= most, "Choose a number of counters it has.");
                if (count > 0) moved.Add((card, kind, count));
            }
        foreach (var (card, kind, count) in moved) RemoveCountersFrom(card, kind, count);
        foreach (var kind in moved.GroupBy(m => m.Kind)) PutCounters(to, kind.Key, kind.Sum(m => m.Count), ctx.Controller);
    }

    private async Task RevealTopChooseOneForEachKeywordAsync(RevealTopChooseOneForEachKeyword effect, EffectContext ctx)
    {
        var player = State.GetPlayer(ctx.Controller);
        var top = player.Library.Take(effect.Count).ToList();
        if (top.Count == 0) return;
        Emit(new CardsRevealed(player.Id, top));
        var chosen = new List<CardId>();
        foreach (var keyword in effect.Keywords)
        {
            // The same card may be chosen for several of its abilities.
            var having = top.Where(id => State.GetCard(id).Has(keyword)).ToList();
            if (having.Count == 0) continue;
            var pick = having.Count == 1 ? having : await ControllerOf(player.Id).ChooseCardsAsync(ViewFor(player.Id), new CardChoiceRequest(
                $"{ctx.Source.Name}: choose a card with {keyword.ToString().ToLowerInvariant()}", ctx.Source.Id,
                having.Select(id => ViewBuilder.Card(State, id, player.Id, reveal: true)).ToList(), 1, 1, CardChoicePurpose.ToHand));
            Require(pick.Count == 1 && having.Contains(pick[0]), "Choose one of the listed cards.");
            if (!chosen.Contains(pick[0])) chosen.Add(pick[0]);
        }
        CardId? onto = null;
        if (chosen.Count > 0)
        {
            var pick = chosen.Count == 1 ? chosen : await ControllerOf(player.Id).ChooseCardsAsync(ViewFor(player.Id), new CardChoiceRequest(
                $"{ctx.Source.Name}: choose the card to put onto the battlefield (the other chosen cards go to your hand)", ctx.Source.Id,
                chosen.Select(id => ViewBuilder.Card(State, id, player.Id, reveal: true)).ToList(), 1, 1, CardChoicePurpose.ToBattlefield));
            Require(pick.Count == 1 && chosen.Contains(pick[0]), "Choose one of the chosen cards.");
            onto = pick[0];
        }
        BeginSimultaneous();
        // A card that isn't a permanent card can't be put onto the battlefield: it stays where it is (rule 307.4).
        if (onto is { } entering && State.GetCard(entering).Definition.Types.IsPermanent()) await MoveCardAsync(entering, Zone.Battlefield, controller: player.Id);
        foreach (var id in chosen.Where(id => id != onto)) await MoveCardAsync(id, Zone.Hand);
        foreach (var id in top.Where(id => !chosen.Contains(id))) await MoveCardAsync(id, Zone.Graveyard);
        EndSimultaneous();
    }

    /// <summary>"Enters with your choice of [counters] on it from among […]": different ones, chosen as it enters (rule 614.12).</summary>
    private async Task ChooseEnteringCountersAsync(Card card, PlayerId who)
    {
        if (card.Definition.Apex is not { EntersWithCounterChoice: { Count: > 0 } kinds } rules) return;
        var left = kinds.ToList();
        for (int n = 0; n < rules.EntersWithCounterChoices && left.Count > 0; n++)
        {
            var names = left.Select(CounterName).ToList();
            int pick = await ControllerOf(who).ChooseOptionAsync(ViewFor(who), new OptionRequest($"{card.Name} enters with your choice of counter", card.Id, names, OptionKind.Other));
            Require(pick >= 0 && pick < names.Count, "Choose one of the counters.");
            Emit(new ChoiceMade(card.Id, names[pick]));
            PutCounters(card, left[pick], 1, who);
            left.RemoveAt(pick);
        }
        await ResolvePendingCountersAsync();
        RecomputeContinuousEffects();
    }

    /// <summary>"As this Equipment becomes attached to a creature, choose a color": asked before anything else happens.</summary>
    private async Task ResolveAttachChoicesAsync()
    {
        while (State.PendingAttachChoices.Count > 0)
        {
            var (id, version) = State.PendingAttachChoices[0];
            State.PendingAttachChoices.RemoveAt(0);
            var card = State.GetCard(id);
            if (card.Version != version || card.Zone != Zone.Battlefield || card.AttachedTo is null) continue;
            int pick = await ControllerOf(card.Controller).ChooseOptionAsync(ViewFor(card.Controller), new OptionRequest($"{card.Name}: choose a color", id, ColorNames, OptionKind.Color));
            Require(pick >= 0 && pick < ColorNames.Length, "Choose one of the colors.");
            card.ChosenColor = ColorLetters[pick];
            Emit(new ChoiceMade(id, ColorNames[pick]));
            RecomputeContinuousEffects();
        }
    }

    /// <summary>What marked damage is compared with to see if it's lethal (rule 704.5g): the creature's toughness, or its power when an effect says so.</summary>
    private int LethalThreshold(Card creature) =>
        creature.Zone == Zone.Battlefield && WithApexRule(creature.Controller, r => r.YourCreaturesLethalDamageByPower).Any() ? Math.Max(1, creature.Power) : creature.Toughness;

    /// <summary>How many more times a player's spells are copied when an effect of theirs copies one.</summary>
    private int ExtraSpellCopies(PlayerId player) => WithApexRule(player, r => r.CopiesOfYourSpellsPlusOne).Count();

    /// <summary>After an effect copied a spell, the additional copies: their controller may choose new targets for each.</summary>
    private async Task CopySpellAdditionalTimesAsync(SpellOnStack original, PlayerId controller)
    {
        for (int i = ExtraSpellCopies(controller); i > 0; i--) await CopySpellAsync(original, controller);
    }

    private bool CastForbiddenByApex(Card card, PlayerId caster) =>
        WithApexRule(null, r => r.PlayersCantCastChosenCardType)
            .Any(c => Enum.TryParse<CardType>(c.ChosenType, ignoreCase: true, out var type) && card.Is(type));

    /// <summary>Whether this player has cycled no card yet this turn and a permanent of theirs makes the first one free.</summary>
    private bool FirstCyclingFree(Player player) =>
        player.CyclesThisTurn(State.TurnNumber) == 0 && WithApexRule(player.Id, r => r.FirstCyclingEachTurnFree).Any();

    /// <summary>The replacements of this draw by "if a cycling ability of another nonland card would cause you to draw a card".</summary>
    private IEnumerable<Card> CyclingDrawReplacers(PlayerId player) =>
        _resolvingCycling is not { } cycled || State.GetCard(cycled).Definition.Types.HasFlag(CardType.Land) ? Enumerable.Empty<Card>()
            : WithApexRule(player, r => r.CyclingDrawsCastSharedTypeInstead).Where(c => c.Id != cycled);

    /// <summary>The permanent that lets a player play this exiled card because they exiled it and it has a counter of its kind.</summary>
    private Card? PlaysCardsYouExiledWithCounter(Card card, PlayerId player) =>
        card.Zone != Zone.Exile || card.ExiledBy != player || card.Counters.Count == 0 ? null
            : WithApexRule(player, r => r.PlaysCardsYouExiledWithCounter is { } rule && card.CounterCount(rule.Kind) > 0
                && (card.Is(CardType.Land) || Matches(rule.Spells with { Controller = ControllerFilter.Any }, card, player, null, player))).FirstOrDefault();
}
