// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;
using CardType = Arcanum.Engine.Cards.CardType;

namespace Arcanum.Engine;

/// <summary>Effects and rules first needed by a block about the day, the night and a wedding (see "Moons" in docs/card-scripts.md).</summary>
public sealed partial class Game
{
    private async Task ApplyMoonsAsync(MoonsEffect effect, EffectContext ctx)
    {
        switch (effect)
        {
            case BecomeDayNight becomes:
                BecomeDayOrNight(becomes.Day ?? State.IsDay == false);
                await CarryOutTransformedByDayNightAsync();
                break;
            case AttachToChosenPlayer:
                await AttachToChosenPlayerAsync(ctx);
                break;
            case ChooseWithDifferentPowers powers:
                await ChooseWithDifferentPowersAsync(powers, ctx);
                break;
            case ChooseFromGraveyards buried:
                await ChooseFromGraveyardsAsync(buried, ctx);
                break;
            case NoteLifeTotal:
                ctx.Source.NotedLifeTotal = State.GetPlayer(ctx.Controller).Life;
                Emit(new ChoiceMade(ctx.Source.Id, $"life total noted: {ctx.Source.NotedLifeTotal}"));
                break;
            case ExileFromMilled milled:
                await ExileFromMilledAsync(milled, ctx);
                break;
            case MoveCurseToOpponent curse:
                await MoveCurseToOpponentAsync(curse, ctx);
                break;
            case ReturnWithTotalPower powerful:
                await ReturnWithTotalPowerAsync(powerful, ctx);
                break;
            case ChooseOpponentWithMoreLands:
            {
                int Lands(PlayerId player) => State.PermanentsControlledBy(player).Count(c => c.Is(CardType.Land));
                int mine = Lands(ctx.Controller);
                var richer = State.OpponentsOf(ctx.Controller).Where(o => Lands(o) > mine).ToList();
                ctx.Results.NotedAmount = 0;
                if (richer.Count == 0) break;
                if (await ChooseOpponentAsync(ctx.Controller, ctx.Source, $"{ctx.Source.Name}: choose an opponent who controls more lands than you", richer) is not { } rich) break;
                ctx.Results.ChosenPlayer = rich;
                ctx.Results.NotedAmount = Lands(rich) - mine;
                Emit(new ChoiceMade(ctx.Source.Id, State.GetPlayer(rich).Name));
                break;
            }
            case VoteToReturnFromGraveyard ballot:
            {
                await ApplyAsync(new Vote(Array.Empty<string>(), For: VoteFor.CardInYourGraveyard, CreatureFilter: ballot.Filter), ctx);
                var tally = VotesIn(ctx).Where(v => v.Choice.StartsWith('c')).GroupBy(v => v.Choice).Select(v => (Card: new CardId(int.Parse(v.Key[1..])), Votes: v.Count())).ToList();
                if (tally.Count == 0) break;
                int most = tally.Max(t => t.Votes);
                BeginSimultaneous();
                foreach (var (card, _) in tally.Where(t => t.Votes == most && State.GetCard(t.Card).Zone == Zone.Graveyard))
                {
                    await MoveCardAsync(card, Zone.Hand);
                    if (State.GetCard(card).Zone == Zone.Hand) ctx.Results.Returned.Add(card);
                }
                EndSimultaneous();
                break;
            }
            case Train:
            {
                if (!SourceOnBattlefield(ctx)) break;
                int before = ctx.Source.CounterCount(CounterKind.PlusOnePlusOne);
                await ApplyAsync(new AddCounters(1, Subject.Self), ctx);
                await ResolvePendingCountersAsync();
                if (ctx.Source.CounterCount(CounterKind.PlusOnePlusOne) > before) Queue(ctx.Source.Id, TriggerEvent.Trains, ctx.Source.Controller, new TriggerInfo(ctx.Source.Id, ctx.Source.Version, ctx.Source.Controller));
                break;
            }
            case ReduceMaximumHandSize less:
                State.MaximumHandSizeReductions.Add((ctx.Controller, less.By, NewTimestamp()));
                Emit(new ChoiceMade(ctx.Source.Id, $"{State.GetPlayer(ctx.Controller).Name}'s maximum hand size is reduced by {less.By} for the rest of the game"));
                break;
            case CreaturesUntilNextTurn creatures:
                State.CreaturesUntilNextTurn.Add((ctx.Controller, creatures.Counters));
                break;
            case HexproofFromChosenColor shielded when ctx.Source.ChosenColor is { } color:
                foreach (var card in CardsFor(shielded.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                    card.HexproofFromColorsThisTurn = (State.TurnNumber, card.HexproofFromColorsThisTurn.Turn == State.TurnNumber
                        ? card.HexproofFromColorsThisTurn.Colors.Union(new[] { color }).ToList() : new List<string> { color });
                break;
        }
    }

    /// <summary>The Aura a permanent transformed into becomes attached to a player its controller chooses, among those it can enchant.</summary>
    private async Task AttachToChosenPlayerAsync(EffectContext ctx)
    {
        var card = ctx.Source;
        if (card.Zone != Zone.Battlefield || card.Definition.EnchantTarget is not { Kind: TargetKind.Player }) return;
        var hosts = PlayersAuraMayEnchant(card, card.Definition, card.Controller).ToList();
        if (hosts.Count == 0) return; // it's put into the graveyard as a state-based action
        int i = hosts.Count == 1 ? 0 : await ControllerOf(card.Controller).ChooseOptionAsync(ViewFor(card.Controller),
            new OptionRequest($"Choose the player {card.Name} is attached to.", card.Id, hosts.Select(h => State.GetPlayer(h).Name).ToList(), OptionKind.Other));
        Require(i >= 0 && i < hosts.Count, "Choose one of the players.");
        card.AttachedPlayer = hosts[i];
        Emit(new ChoiceMade(card.Id, $"now enchanting {State.GetPlayer(hosts[i]).Name}"));
    }

    // ------------------------------------------------------------------ choices

    private async Task ChooseWithDifferentPowersAsync(ChooseWithDifferentPowers choice, EffectContext ctx)
    {
        ctx.Results.Chosen.Clear();
        var creatures = State.Battlefield.Select(State.GetCard).Where(c => Matches(choice.Filter with { Controller = ControllerFilter.Any }, c, c.Controller, ctx.Source, ctx.Controller)).ToList();
        while (true)
        {
            // One at a time: a creature whose power is already represented can't be chosen.
            var left = creatures.Where(c => ctx.Results.Chosen.All(id => State.GetCard(id).Power != c.Power)).ToList();
            if (left.Count == 0) break;
            int most = ctx.Results.Chosen.Count + left.Select(c => c.Power).Distinct().Count();
            var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                choice.Every ? $"{ctx.Source.Name}: choose a creature for each different power ({ctx.Results.Chosen.Count + 1} of {most})"
                    : $"{ctx.Source.Name}: choose a creature with a different power ({ctx.Results.Chosen.Count + 1}; choose none to stop)",
                ctx.Source.Id, left.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), choice.Every ? 1 : 0, 1, CardChoicePurpose.Keep));
            Require(pick.Count <= 1 && (!choice.Every || pick.Count == 1) && pick.All(id => left.Any(c => c.Id == id)), "Choose one of the listed creatures.");
            if (pick.Count == 0) break;
            ctx.Results.Chosen.Add(pick[0]);
            Emit(new ChoiceMade(pick[0], "chosen"));
        }
    }

    private async Task ChooseFromGraveyardsAsync(ChooseFromGraveyards choice, EffectContext ctx)
    {
        ctx.Results.Chosen.Clear();
        var owners = choice.Owner is { } named ? PlayersFor(named, ctx).ToList() : State.ApnapOrder().ToList();
        foreach (var owner in State.ApnapOrder().Where(owners.Contains).ToList())
        {
            var chooser = choice.Owner is null ? ctx.Controller : owner;
            var options = State.GetPlayer(owner).Graveyard.Select(State.GetCard)
                .Where(c => Matches(choice.Filter with { Controller = ControllerFilter.Any }, c, c.Owner, ctx.Source, ctx.Controller)).ToList();
            if (options.Count == 0) continue;
            var pick = await ControllerOf(chooser).ChooseCardsAsync(ViewFor(chooser), new CardChoiceRequest(
                chooser == owner ? $"{ctx.Source.Name}: choose a card in your graveyard" : $"{ctx.Source.Name}: choose a card in {State.GetPlayer(owner).Name}'s graveyard", ctx.Source.Id,
                options.Select(c => ViewBuilder.Card(State, c.Id, chooser)).ToList(), 1, 1, CardChoicePurpose.ToBattlefield));
            Require(pick.Count == 1 && options.Any(c => c.Id == pick[0]), "Choose one of the listed cards.");
            ctx.Results.Chosen.Add(pick[0]);
            ctx.Results.ChosenElsewhere.Add((pick[0], State.GetCard(pick[0]).Version));
            Emit(new ChoiceMade(pick[0], $"chosen by {State.GetPlayer(chooser).Name}"));
        }
    }

    private async Task ExileFromMilledAsync(ExileFromMilled choice, EffectContext ctx)
    {
        var options = ctx.Results.Milled.Distinct().Select(State.GetCard).Where(c => c.Zone == Zone.Graveyard
            && Matches(choice.Filter with { Controller = ControllerFilter.Any }, c, c.Owner, ctx.Source, ctx.Controller)).ToList();
        if (options.Count == 0) return;
        int most = Math.Min(choice.Count, options.Count);
        var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
            $"{ctx.Source.Name}: exile {(most == 1 ? "a card" : $"up to {most} cards")} from among the milled cards?", ctx.Source.Id,
            options.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), 0, most, CardChoicePurpose.ToHand));
        Require(pick.Count <= most && pick.Distinct().Count() == pick.Count && pick.All(id => options.Any(c => c.Id == id)), "Choose among the listed cards.");
        BeginSimultaneous();
        foreach (var id in pick)
        {
            await MoveCardAsync(id, Zone.Exile);
            if (State.GetCard(id).Zone == Zone.Exile) ctx.Results.Exiled.Add(id);
        }
        EndSimultaneous();
    }

    private async Task MoveCurseToOpponentAsync(MoveCurseToOpponent move, EffectContext ctx)
    {
        var opponents = State.OpponentsOf(ctx.Controller).ToList();
        var curses = State.Battlefield.Select(State.GetCard).Where(c => c.AttachedPlayer == ctx.Controller && c.HasSubtype("Curse")
            && PlayersAuraMayEnchant(c, c.Definition, c.Controller).Intersect(opponents).Any()).ToList();
        if (curses.Count == 0) return;
        var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
            $"{ctx.Source.Name}: attach a Curse attached to you to one of your opponents?", ctx.Source.Id,
            curses.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), 0, 1, CardChoicePurpose.Keep));
        Require(pick.Count <= 1 && pick.All(id => curses.Any(c => c.Id == id)), "Choose one of the Curses.");
        if (pick.Count == 0) return;
        var curse = State.GetCard(pick[0]);
        var hosts = PlayersAuraMayEnchant(curse, curse.Definition, curse.Controller).Intersect(opponents).ToList();
        if (await ChooseOpponentAsync(ctx.Controller, ctx.Source, $"Choose the opponent {curse.Name} is attached to.", hosts) is not { } host) return;
        curse.AttachedPlayer = host;
        curse.Timestamp = NewTimestamp(); // rule 613.7e
        RecomputeContinuousEffects();
        Emit(new ChoiceMade(curse.Id, $"now enchanting {State.GetPlayer(host).Name}"));
        await ApplyAllAsync(move.Then, ctx);
    }

    private async Task ReturnWithTotalPowerAsync(ReturnWithTotalPower back, EffectContext ctx)
    {
        int most = Math.Max(0, Eval(back.AtMost, ctx));
        var picked = new List<CardId>();
        while (true)
        {
            int used = picked.Sum(id => State.GetCard(id).Power);
            var left = State.GetPlayer(ctx.Controller).Graveyard.Where(id => !picked.Contains(id)).Select(State.GetCard)
                .Where(c => Matches(back.Filter with { Controller = ControllerFilter.Any }, c, c.Owner, ctx.Source, ctx.Controller) && used + c.Power <= most).ToList();
            if (left.Count == 0) break;
            var one = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                $"Choose a card from your graveyard (total power {most} or less, {most - used} left; choose none to stop)", ctx.Source.Id,
                left.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), 0, 1, CardChoicePurpose.ToBattlefield));
            Require(one.Count <= 1 && one.All(id => left.Any(c => c.Id == id)), "Choose among the listed cards.");
            if (one.Count == 0) break;
            picked.Add(one[0]);
        }
        BeginSimultaneous();
        foreach (var id in picked)
        {
            await MoveCardAsync(id, Zone.Battlefield, controller: ctx.Controller);
            if (State.GetCard(id).Zone == Zone.Battlefield) ctx.Results.Entered.Add(id);
        }
        EndSimultaneous();
    }

    // ------------------------------------------------------------------ rules of permanents

    /// <summary>The cards' exiling permanent a card or land being played now came from, for "when you play a card exiled with this".</summary>
    private (CardId Source, int Version)? _playedExiledWith;

    /// <summary>The attackers are being tapped as they are declared ("if it isn't being declared as an attacker").</summary>
    private bool _declaringAttackers;

    /// <summary>A land played through "once each turn, you may play a land or cast a spell from among the cards exiled with this" uses it up.</summary>
    private void NotePlayedFromExiledWith(Card land, PlayerId player)
    {
        if (land.Zone == Zone.Exile && StaticExiledWithPermission(land, player) is { Definition.CastExiledWithThisOncePerTurn: true } holder)
            State.ExiledWithSpellsCast.Add((holder.Id, holder.Version, State.TurnNumber));
    }

    /// <summary>The permanent that lets <paramref name="player"/> play this card, which they own in exile with a counter of its kind on it.</summary>
    private Card? PlaysOwnExiledWithCounter(Card card, PlayerId player) =>
        card.Zone != Zone.Exile || card.Owner != player || card.Counters.Count == 0 ? null
            : State.PermanentsControlledBy(player).FirstOrDefault(c => c.HasTextAbilities && c.Definition.PlaysOwnExiledWithCounterKind is { } kind && card.CounterCount(kind) > 0);

    /// <summary>The permanent that prevents this damage because a spell deals it.</summary>
    private Card? SpellDamagePreventedBy(Card source, Card? targetCard, PlayerId? targetPlayer) =>
        source.Zone != Zone.Stack || (targetPlayer ?? targetCard?.Controller) is not { } hurt ? null
            : State.PermanentsControlledBy(hurt).FirstOrDefault(c => c.HasTextAbilities && c.Definition.PreventsSpellDamageToYouAndOtherPermanents && c.Id != targetCard?.Id);

    /// <summary>
    /// "If your life total would be reduced to 0 or less, instead transform this and your life total becomes N. Then if it didn't transform this
    /// way, you lose the game": the new life total, or null when nothing replaces the loss.
    /// </summary>
    private int? TransformsInsteadOfZeroLife(PlayerId player)
    {
        if (State.PermanentsControlledBy(player).FirstOrDefault(c => c.HasTextAbilities && c.Definition.ZeroLifeTransformsInto is not null) is not { } angel) return null;
        int life = angel.Definition.ZeroLifeTransformsInto!.Value;
        if (!TransformPermanent(angel) && !CantLose(player)) Lose(player, angel.Name);
        return life;
    }

    /// <summary>The emblems of a player with "untap all permanents you control during each opponent's untap step. You draw a card during each opponent's draw step."</summary>
    private IEnumerable<Card> EmblemsUntappingAndDrawing(PlayerId player) =>
        State.Emblems.Select(State.GetCard).Where(e => e.Owner == player && e.Definition.UntapsYoursAndDrawsInOpponentsTurns);

    /// <summary>How many of the spell's card types are among those of the face-up cards exiled with the permanent.</summary>
    private int TypesSharedWithExiled(Card permanent, Card spell) =>
        System.Numerics.BitOperations.PopCount((uint)(spell.Types & State.Cards.Values
            .Where(c => c.Zone == Zone.Exile && !c.FaceDown && c.ExiledWith == (permanent.Id, permanent.Version)).Aggregate((CardType)0, (all, c) => all | c.Types)));

    private bool MatchesMoonsFilters(ObjectFilter filter, Card obj, PlayerId? viewer)
    {
        bool disturb = (filter.HasDisturb || filter.CastWithDisturb) && (obj.PrintedDefinition.Disturb ?? obj.PrintedDefinition.BackFace?.Disturb) is not null;
        if (filter.HasDisturb && !disturb) return false;
        if (filter.CastWithDisturb && !(disturb && (obj.Zone == Zone.Graveyard || obj.Zone == Zone.Stack && obj.Transformed))) return false; // the only way to cast it from there
        if (filter.HasManaAbility is { } mana && mana != (obj.ManaOptions.Count > 0 || obj.Abilities.Any(IsManaAbilityDefinition))) return false;
        if (filter.SharesNoLandTypeWithYours && (viewer is not { } you || State.PermanentsControlledBy(you).Where(c => c.Is(CardType.Land))
                .Any(c => c.CurrentSubtypes.Any(t => Card.IsLandType(t) && obj.HasSubtype(t))))) return false;
        return true;
    }

    // ------------------------------------------------------------------ quantities

    private static readonly Cards.Keyword[] CombatKeywords =
    {
        Cards.Keyword.Flying, Cards.Keyword.FirstStrike, Cards.Keyword.DoubleStrike, Cards.Keyword.Deathtouch, Cards.Keyword.Haste, Cards.Keyword.Hexproof,
        Cards.Keyword.Indestructible, Cards.Keyword.Lifelink, Cards.Keyword.Menace, Cards.Keyword.Reach, Cards.Keyword.Trample, Cards.Keyword.Vigilance,
    };

    private int EvalMoons(Quantity q, EffectContext ctx)
    {
        IEnumerable<Card> Matching() => State.Battlefield.Select(State.GetCard).Where(c => Matches(q.Filter ?? ObjectFilter.YourCreatures, c, c.Controller, ctx.Source, ctx.Controller));
        switch (q.Kind)
        {
            // Without a noted life total nothing is greater than or equal to it.
            case QuantityKind.NotedLifeTotal: return ctx.Source.NotedLifeTotal ?? int.MaxValue / 2;
            case QuantityKind.GreatestSacrificedPower:
                return ctx.Results.Sacrificed.Select(id => State.GetCard(id).LastKnownInfo?.Power ?? State.GetCard(id).Power).DefaultIfEmpty(0).Max();
            case QuantityKind.YourNontokenPermanentsReturned:
                return ctx.Results.Returned.Distinct().Select(State.GetCard).Count(c => !c.PrintedDefinition.IsToken && c.LastKnownInfo?.Controller == ctx.Controller);
            case QuantityKind.CombatKeywordsAmong:
            {
                var creatures = Matching().ToList();
                // "Hexproof from [quality]" is hexproof too (rule 702.11d).
                return CombatKeywords.Count(k => creatures.Any(c => c.Has(k) || k == Cards.Keyword.Hexproof && (c.Definition.HexproofFromColors.Count > 0 && c.HasTextAbilities
                    || c.Has(Cards.Keyword.HexproofFromItsColors) || c.Has(Cards.Keyword.HexproofFromMonocolored) || c.Has(Cards.Keyword.HexproofFromMulticolored)
                    || c.HexproofFromColorsThisTurn.Turn == State.TurnNumber)));
            }
            case QuantityKind.GreatestCountOfAPlayer: return Matching().GroupBy(c => c.Controller).Select(g => g.Count()).DefaultIfEmpty(0).Max();
            case QuantityKind.OpponentsControllingEntered:
                return ctx.Results.Entered.Distinct().Select(State.GetCard).Where(c => c.Zone == Zone.Battlefield).Select(c => c.Controller).Distinct().Count(State.OpponentsOf(ctx.Controller).Contains);
            case QuantityKind.CountersOnAffected: return ctx.AffectedCard?.CounterCount(q.Counter) ?? 0;
            default: throw new InvalidOperationException($"Not a quantity of this group: {q.Kind}");
        }
    }
}
