// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;

namespace Arcanum.Engine;

/// <summary>Effects and rules first needed by a block of five three-colored worlds (see "Shards" in docs/card-scripts.md).</summary>
public sealed partial class Game
{
    private async Task ApplyShardsAsync(ShardsEffect effect, EffectContext ctx)
    {
        switch (effect)
        {
            case OnlyMayAttackThisTurn only:
                foreach (var card in CardsFor(only.What, ctx).ToList())
                    State.OnlyMayAttackThisTurn.Add((card.Id, card.Version, State.TurnNumber));
                break;
            case EnterUnderYourControlThisTurn enter:
                State.EnterUnderYourControl.RemoveAll(e => e.Turn != State.TurnNumber);
                State.EnterUnderYourControl.Add((NewTimestamp(), ctx.Controller, enter.Filter with { Controller = ControllerFilter.Any }, State.TurnNumber, ctx.Source.Id));
                break;
            case RevealTopCards reveal:
            {
                var top = State.GetPlayer(ctx.Controller).Library.Take(Math.Max(0, Eval(reveal.Count, ctx))).ToList();
                if (top.Count == 0) break;
                RevealToAll(top);
                Emit(new CardsRevealed(ctx.Controller, top));
                ctx.Results.Found.AddRange(top);
                break;
            }
            case SearchNamesakesOfChosen search:
                await SearchNamesakesOfChosenAsync(search, ctx);
                break;
            case ExilePilesPlayOne piles:
                await ExilePilesPlayOneAsync(piles, ctx);
                break;
            default:
                throw new InvalidOperationException($"Unknown effect {effect.GetType().Name}");
        }
    }

    private async Task SearchNamesakesOfChosenAsync(SearchNamesakesOfChosen s, EffectContext ctx)
    {
        var who = ctx.Controller;
        var yours = State.PermanentsControlledBy(who).ToList();
        var chosen = yours;
        if (yours.Count > s.Count)
        {
            var pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest($"{ctx.Source.Name}: choose {s.Count} permanents you control",
                ctx.Source.Id, yours.Select(c => ViewBuilder.Card(State, c.Id, who, reveal: true)).ToList(), s.Count, s.Count, CardChoicePurpose.Keep));
            Require(pick.Count == s.Count && pick.Distinct().Count() == s.Count && pick.All(id => yours.Any(c => c.Id == id)), $"Choose {s.Count} permanents you control.");
            chosen = pick.Select(State.GetCard).ToList();
        }
        if (chosen.Count > 0) Emit(new ChoiceMade(ctx.Source.Id, string.Join(", ", chosen.Select(c => c.Name))));
        await PutNamesakesOntoBattlefieldAsync(chosen, c => c.PrintedDefinition.Types.IsPermanent(), s.Tapped, ctx);
    }

    /// <summary>One search for these permanents: for each name, up to as many cards with it as permanents that have it, all entering together.</summary>
    private async Task PutNamesakesOntoBattlefieldAsync(IReadOnlyList<Card> of, Func<Card, bool> fits, bool tapped, EffectContext ctx)
    {
        var who = ctx.Controller;
        var player = State.GetPlayer(who);
        var found = new List<CardId>();
        if (of.Count > 0 && await BeginSearchAsync(who, player, ctx.Source.Id))
            foreach (var name in of.Select(c => c.Name).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            {
                int most = of.Count(c => HasName(c, name));
                var options = SearchedCards(player).Where(id => !found.Contains(id) && HasName(State.GetCard(id), name) && fits(State.GetCard(id))).ToList();
                if (options.Count == 0) continue;
                most = Math.Min(most, options.Count);
                var pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest($"Search your library: choose up to {most} to put onto the battlefield",
                    ctx.Source.Id, options.Select(id => ViewBuilder.Card(State, id, who, reveal: true)).ToList(), 0, most, CardChoicePurpose.ToBattlefield));
                Require(pick.Count <= most && pick.Distinct().Count() == pick.Count && pick.All(options.Contains), "Choose among the cards with that name.");
                found.AddRange(pick);
            }
        BeginEnteringTogether();
        foreach (var id in found) await MoveCardAsync(id, Zone.Battlefield, controller: who, tapped: tapped);
        EndEnteringTogether();
        ctx.Results.Found.AddRange(found);
        Shuffle(player);
    }

    private async Task ExilePilesPlayOneAsync(ExilePilesPlayOne piles, EffectContext ctx)
    {
        var who = ctx.Controller;
        var player = State.GetPlayer(who);
        var cards = new List<CardId>();
        BeginSimultaneous();
        foreach (var id in player.Library.Take(piles.Count).ToList())
        {
            await MoveCardAsync(id, Zone.Exile);
            if (State.GetCard(id).Zone == Zone.Exile) cards.Add(id);
        }
        EndSimultaneous();
        ctx.Results.Exiled.AddRange(cards);
        if (cards.Count == 0 || await ChooseOpponentAsync(who, ctx.Source, $"{ctx.Source.Name}: choose the opponent who separates the piles") is not { } opponent) return;
        var first = await ControllerOf(opponent).ChooseCardsAsync(ViewFor(opponent), new CardChoiceRequest(
            $"Separate {player.Name}'s exiled cards into two piles: choose the first pile", ctx.Source.Id,
            cards.Select(id => ViewBuilder.Card(State, id, opponent, reveal: true)).ToList(), 0, cards.Count, CardChoicePurpose.Keep));
        Require(first.All(cards.Contains) && first.Distinct().Count() == first.Count, "Choose among the exiled cards.");
        var second = cards.Where(id => !first.Contains(id)).ToList();
        string Names(IReadOnlyCollection<CardId> pile) => string.Join(", ", pile.Select(id => State.GetCard(id).Name));
        int chosen = await ControllerOf(who).ChooseOptionAsync(ViewFor(who), new OptionRequest($"{ctx.Source.Name}: choose the pile you may play cards from", ctx.Source.Id,
            new[] { $"Pile 1 ({first.Count}): {Names(first)}", $"Pile 2 ({second.Count}): {Names(second)}" }, OptionKind.Other));
        Require(chosen is 0 or 1, "Choose one of the piles.");
        Emit(new ChoiceMade(ctx.Source.Id, $"pile {chosen + 1}"));
        await PlayAnyNumberNowAsync(ctx, chosen == 0 ? first : second, "from the pile without paying its mana cost");
    }

    /// <summary>
    /// "You may play lands and cast spells from among [these exiled cards] without paying their mana costs", in any order, during a resolution:
    /// timing by card type doesn't matter for spells (rule 608.2g), but a land is only played on its player's turn with a land play left (rule 305.3).
    /// </summary>
    /// <param name="paying">"You may play them": spells are cast for their costs.</param>
    private async Task PlayAnyNumberNowAsync(EffectContext ctx, IReadOnlyList<CardId> cards, string from, bool paying = false)
    {
        var who = ctx.Controller;
        var player = State.GetPlayer(who);
        var backedOut = new HashSet<CardId>();
        // The land face it may be played with: its own, or the back of a modal double-faced card (rule 712.8).
        bool BackIsLand(Card c) => c.PrintedDefinition.IsModalDoubleFaced && c.PrintedDefinition.BackFace is { } back && back.Is(CardType.Land);
        bool LandNow(Card c) => (c.PrintedDefinition.Is(CardType.Land) || BackIsLand(c)) && State.ActivePlayer == who && player.LandsPlayedThisTurn < LandsAllowed(who);
        bool SpellNow(Card c) => !backedOut.Contains(c.Id) && !c.PrintedDefinition.Is(CardType.Land) && (paying ? CastablePayingNow(c) : CastableFreeNow(c, who));
        bool CastablePayingNow(Card c)
        {
            var permission = new PlayableFromExile(c.Id, c.Version, who, State.TurnNumber) { CastOnly = true };
            State.PlayableFromExile.Add(permission);
            try { return !SpellsForbidden(who) && CanBeCastAnyFace(c, who); }
            finally { State.PlayableFromExile.Remove(permission); }
        }
        async Task<bool> CastPayingAsync(Card c)
        {
            var permission = new PlayableFromExile(c.Id, c.Version, who, State.TurnNumber) { CastOnly = true };
            State.PlayableFromExile.Add(permission);
            try { return await CastSpellAsync(player, c.Id); }
            finally { State.PlayableFromExile.Remove(permission); }
        }
        while (!State.IsGameOver)
        {
            var playable = cards.Select(State.GetCard).Where(c => c.Zone == Zone.Exile && (LandNow(c) || SpellNow(c))).ToList();
            if (playable.Count == 0) break;
            var pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(
                $"{ctx.Source.Name}: you may play a card {from}", ctx.Source.Id,
                playable.Select(c => ViewBuilder.Card(State, c.Id, who, reveal: true)).ToList(), 0, 1, CardChoicePurpose.ToBattlefield));
            if (pick.Count == 0) break;
            Require(pick.Count == 1 && playable.Any(c => c.Id == pick[0]), "Choose one of the cards.");
            var played = State.GetCard(pick[0]);
            if (LandNow(played) && (!SpellNow(played)
                || await ControllerOf(who).ChooseYesNoAsync(ViewFor(who), new YesNoRequest($"Play {played.Name} as a land? (No: cast it.)", played.Id))))
            {
                player.LandsPlayedThisTurn++;
                player.PlayedOrCastNotFromHandThisTurn = true;
                await MovePlayedLandAsync(pick[0], who, transformed: !played.PrintedDefinition.Is(CardType.Land));
                Emit(new LandPlayed(who, pick[0]));
            }
            else if (!(paying ? await CastPayingAsync(played) : await CastNowWithoutPayingAsync(player, pick[0]))) backedOut.Add(pick[0]);
        }
    }

    /// <summary>
    /// The player a permanent about to enter under <paramref name="controller"/>'s control enters under, once the "enters under your control
    /// instead" effects are applied: before any other replacement of how it enters (rule 616.1b), each at most once (rule 614.5), the player it
    /// would enter under choosing among several.
    /// </summary>
    private async Task<PlayerId> EnteringControllerAsync(Card card, bool transformed, PlayerId controller)
    {
        var left = State.EnterUnderYourControl.Where(e => e.Turn == State.TurnNumber && !State.GetPlayer(e.Controller).HasLost).ToList();
        while (left.Count > 0)
        {
            var applying = left.Where(e => EntersUnder(e, card, transformed, controller)).ToList();
            if (applying.Count == 0) break;
            var takers = applying.Select(e => e.Controller).Distinct().ToList();
            int pick = takers.Count == 1 ? 0 : await ControllerOf(controller).ChooseOptionAsync(ViewFor(controller), new OptionRequest(
                $"Choose the player {card.Name} enters under the control of", card.Id, takers.Select(p => State.GetPlayer(p).Name).ToList(), OptionKind.Other));
            Require(pick >= 0 && pick < takers.Count, "Choose one of the players.");
            var used = applying.First(e => e.Controller == takers[pick]);
            left.Remove(used);
            controller = used.Controller;
            Emit(new ChoiceMade(used.Source, $"{card.Name} enters under {State.GetPlayer(controller).Name}'s control"));
        }
        return controller;
    }

    private bool EntersUnder((long Id, PlayerId Controller, ObjectFilter Filter, int Turn, CardId Source) effect, Card card, bool transformed, PlayerId controller)
    {
        if (!State.OpponentsOf(effect.Controller).Contains(controller)) return false;
        // Face down it's a creature; a permanent entering as an Aura (bestowed) isn't one.
        if (_enteringFaceDown == card.Id) return effect.Filter.Types == 0 || (effect.Filter.Types & CardType.Creature) != 0;
        if (_enteringAsAura is { } asAura && asAura.Card == card.Id) return effect.Filter.Types == 0 || (effect.Filter.Types & asAura.Aura.Types) != 0;
        return WouldEnterMatching(card, transformed, controller, effect.Filter, effect.Controller);
    }

    /// <summary>Whether some effect changes whose control a permanent about to enter under this player enters under.</summary>
    private bool EntersUnderAnother(Card card, bool transformed, PlayerId controller) =>
        State.EnterUnderYourControl.Any(e => e.Turn == State.TurnNumber && !State.GetPlayer(e.Controller).HasLost && EntersUnder(e, card, transformed, controller));

    /// <summary>"As this enters, you may reveal any number of other [filter] cards from your hand": those entering from the hand with it are still there then.</summary>
    private async Task RevealForCountersAsync(Card card, PlayerId who, ObjectFilter filter)
    {
        var withIt = _enteredTogether.Contains(card.Id) && card.EnteredFrom == Zone.Hand
            ? _enteredTogether.Select(State.GetCard).Where(c => c.Id != card.Id && c.Zone == Zone.Battlefield && c.EnteredFrom == Zone.Hand && c.Owner == who) : Array.Empty<Card>();
        var options = State.GetPlayer(who).Hand.Select(State.GetCard).Concat(withIt).Where(c => Matches(filter with { Controller = ControllerFilter.Any }, c, who, card, who)).ToList();
        IReadOnlyList<CardId> shown = Array.Empty<CardId>();
        if (options.Count > 0)
        {
            shown = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest($"{card.Name}: reveal any number of cards (a +1/+1 counter for each)", card.Id,
                options.Select(c => ViewBuilder.Card(State, c.Id, who)).ToList(), 0, options.Count, CardChoicePurpose.Keep));
            Require(shown.Distinct().Count() == shown.Count && shown.All(s => options.Any(c => c.Id == s)), "Reveal among the listed cards.");
        }
        if (shown.Count > 0)
        {
            Emit(new CardsRevealed(who, shown.ToList()));
            PutCounters(card, CounterKind.PlusOnePlusOne, shown.Count, who);
        }
        Emit(new ChoiceMade(card.Id, $"{shown.Count} card{(shown.Count == 1 ? "" : "s")} revealed"));
    }

    /// <summary>The permanent whose "if you would lose the game, instead …" replaces that player's loss, or null.</summary>
    private Card? LossReplacementOf(PlayerId player) =>
        State.PermanentsControlledBy(player).FirstOrDefault(c => c.HasTextAbilities && c.Definition.LoseGameInstead is not null);

    /// <summary>Losses owed by a mode's rules to players whose loss is replaced: they're replaced at the next check.</summary>
    private readonly List<(PlayerId Player, string Reason)> _owedLosses = new();

    /// <summary>Cards that go to the graveyard at the same time as a replaced loss shuffles their owner's cards away: they aren't shuffled.</summary>
    private readonly HashSet<(CardId Card, int Version)> _notShuffledAway = new();

    /// <summary>Losses replaced in a row by checks of state-based actions with nothing in between: an involuntary loop is a draw (rule 104.4b).</summary>
    private int _lossesReplacedInARow;
    private const int MostLossesReplacedInARow = 50;

    /// <summary>Players who lose at the same time, from an effect: those whose loss is replaced do what replaces it once the others have lost.</summary>
    private async Task LoseAllOrInsteadAsync(IReadOnlyList<(PlayerId Player, string Reason)> losers)
    {
        var replaced = losers.Select(l => (l.Player, By: LossReplacementOf(l.Player))).Where(r => r.By is not null).ToList();
        var lost = losers.Where(l => replaced.All(r => r.Player != l.Player)).ToList();
        if (lost.Count > 0) LoseAll(lost);
        foreach (var (player, by) in replaced)
            if (!State.IsGameOver) await ReplaceLossAsync(player, await ChooseLossReplacementAsync(player, by!));
    }

    /// <summary>Several "if you would lose the game, instead …": the player chooses which one applies, and then nothing is left to replace (rule 616.1).</summary>
    private async Task<Card> ChooseLossReplacementAsync(PlayerId player, Card first)
    {
        var all = State.PermanentsControlledBy(player).Where(c => c.HasTextAbilities && c.Definition.LoseGameInstead is not null).ToList();
        if (all.Count < 2) return first;
        var pick = await ControllerOf(player).ChooseCardsAsync(ViewFor(player), new CardChoiceRequest("You would lose the game: choose the permanent whose effect applies instead", first.Id,
            all.Select(c => ViewBuilder.Card(State, c.Id, player)).ToList(), 1, 1, CardChoicePurpose.Keep));
        Require(pick.Count == 1 && all.Any(c => c.Id == pick[0]), "Choose one of those permanents.");
        return State.GetCard(pick[0]);
    }

    private EffectContext LossContext(PlayerId player, Card by) => new(player, by, Array.Empty<ChosenTarget>(), Array.Empty<bool>());

    private async Task ReplaceLossAsync(PlayerId player, Card by)
    {
        Emit(new ChoiceMade(by.Id, $"{State.GetPlayer(player).Name} doesn't lose the game") { Sentence = true });
        await ApplyAllAsync(by.Definition.LoseGameInstead!, LossContext(player, by));
    }

    /// <summary>
    /// A loss replaced during a check of state-based actions happens at the same time as the permanents that check puts into graveyards: a
    /// permanent owned by that player is either shuffled away or put into the graveyard, as its controller chooses (rule 616.1). Takes out of
    /// <paramref name="leaving"/> those that are shuffled.
    /// </summary>
    private async Task ChooseBetweenDeathAndShuffleAsync(IReadOnlyList<(PlayerId Player, Card By)> replaced, params List<Card>[] leaving)
    {
        foreach (var (player, by) in replaced)
        {
            // "If you would lose the game, instead exile this and …" while this dies: it's exiled or put into the graveyard, as its controller chooses.
            if (by.Definition.LoseGameInstead!.OfType<ExileIt>().Any(e => e.What.Kind == SubjectKind.Self) && leaving.Any(l => l.Contains(by))
                && await ControllerOf(by.Controller).ChooseYesNoAsync(ViewFor(by.Controller), new YesNoRequest($"Exile {by.Name}? (No: it goes to the graveyard.)", by.Id)))
                foreach (var list in leaving) list.RemoveAll(c => c.Id == by.Id);
            if (by.Definition.LoseGameInstead!.OfType<ShuffleIntoLibraries>().FirstOrDefault(s => s.Permanents) is null) continue;
            var both = leaving.SelectMany(l => l).Distinct().Where(c => c.Zone == Zone.Battlefield && c.Owner == player).ToList();
            foreach (var controller in State.ApnapOrder().ToList())
            {
                var yours = both.Where(c => c.Controller == controller).ToList();
                if (yours.Count == 0) continue;
                var buried = await ControllerOf(controller).ChooseCardsAsync(ViewFor(controller), new CardChoiceRequest(
                    $"{by.Name}: choose the permanents put into the graveyard (the rest are shuffled into {State.GetPlayer(player).Name}'s library)", by.Id,
                    yours.Select(c => ViewBuilder.Card(State, c.Id, controller, reveal: true)).ToList(), 0, yours.Count, CardChoicePurpose.Keep));
                Require(buried.Distinct().Count() == buried.Count && buried.All(id => yours.Any(c => c.Id == id)), "Choose among those permanents.");
                foreach (var card in yours)
                    if (buried.Contains(card.Id)) _notShuffledAway.Add((card.Id, card.Version + 1));
                    else foreach (var list in leaving) list.RemoveAll(c => c.Id == card.Id);
            }
        }
    }
}
