// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Diagnostics;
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
/// Shortcuts for loops a player can keep going as long as they like (rule 732.2). Every answer given in a step is noted; when a player
/// has gone twice through the same round of actions and choices, everybody else only passed and nothing of theirs was used up,
/// they are offered to repeat it (<see cref="RepeatLoop"/>): they say how many times (732.2a), each other player in turn order
/// lets it happen or names the round in which they want to act (732.2b), and the rounds are played one by one with the same answers,
/// each checked as if it had just been given. The first answer that isn't possible any more gives the game back to the players.
/// </summary>
public sealed partial class Game
{
    /// <summary>The most rounds one shortcut may ask for: they are really played, one by one. More can be asked for afterwards.</summary>
    public const int MostLoopRounds = 1000;

    /// <summary>The rounds suggested for a loop that kills nobody by itself.</summary>
    private const int UsualLoopRounds = 40;

    /// <summary>The most answers one round of a loop may take to be noticed.</summary>
    private const int LongestLoopRound = 200;

    private enum AnswerKind { Action, Payment, Targets, YesNo, Discard, Cards, Modes, Number, Option, Other }

    /// <summary>An answer a player gave; <paramref name="Automatic"/>: a payment taken as it was suggested.</summary>
    private sealed record LoopNote(PlayerId Player, AnswerKind Kind, object? Answer, bool Automatic = false);

    /// <summary>A moment a player was asked for an action: how many answers had been given, and what everybody had.</summary>
    private sealed record LoopMark(PlayerId Player, int Notes, int Passes, int Stack, int LastId, (uint, uint, uint, uint) Luck, IReadOnlyList<int[]> Left);

    /// <summary>A round found twice in a row: the answers of both times, the objects made in each, and what everybody had before and after.</summary>
    private sealed record LoopRound(IReadOnlyList<LoopNote> Before, IReadOnlyList<LoopNote> Last, int Created, LoopMark From, LoopMark To);

    /// <summary>A shortcut being taken.</summary>
    private sealed class LoopRun
    {
        public required LoopRound Round { get; init; }
        public required RepeatLoop Loop { get; init; }
        public required PlayerId By { get; init; }
        public required int Times { get; init; }

        /// <summary>The round (from 0) in which each player who didn't just let it happen is asked for real.</summary>
        public Dictionary<PlayerId, int> Responding { get; } = new();

        public int Done { get; set; }
        public int Next { get; set; }
    }

    // Not copied with the game (see CopyRule): a copy starts noting anew, and a shortcut under way isn't one there.
    private List<LoopNote>? _loopNotes;
    private List<LoopMark>? _loopMarks;
    private LoopRun? _loopRun;

    private void ForgetLoops()
    {
        _loopNotes = null;
        _loopMarks = null;
    }

    private void NoteAnswer(PlayerId player, AnswerKind kind, object? answer, bool automatic = false) =>
        (_loopNotes ??= new()).Add(new LoopNote(player, kind, answer, automatic));

    /// <summary>Notes that a player is about to be asked for an action.</summary>
    private void MarkLoop(PlayerId player) =>
        (_loopMarks ??= new()).Add(new LoopMark(player, _loopNotes?.Count ?? 0, _passesInARow, State.Stack.Count, State.Cards.Keys.Max(k => k.Value), Rng.Position,
            WhatEachPlayerHas()));

    /// <summary>What each player has that a loop could use up, or build up (in the order of <see cref="Held"/>).</summary>
    private enum Held { Life, Energy, Experience, Hand, Mana, Permanents, Untapped, Counters, Toughness, Library, Graveyard, Poison, Power }

    private const int Things = (int)Held.Power + 1;

    private List<int[]> WhatEachPlayerHas()
    {
        var all = State.Players.Select(p =>
        {
            var has = new int[Things];
            has[(int)Held.Life] = p.Life;
            has[(int)Held.Energy] = p.Energy;
            has[(int)Held.Experience] = p.Experience;
            has[(int)Held.Hand] = p.Hand.Count;
            has[(int)Held.Mana] = p.ManaPool.Total;
            has[(int)Held.Library] = p.Library.Count;
            has[(int)Held.Graveyard] = p.Graveyard.Count;
            has[(int)Held.Poison] = p.Poison;
            return has;
        }).ToList();
        foreach (var id in State.Battlefield)
        {
            var card = State.GetCard(id);
            var has = all[card.Controller.Value];
            has[(int)Held.Permanents]++;
            if (!card.Tapped) has[(int)Held.Untapped]++;
            foreach (var (_, n) in card.Counters) has[(int)Held.Counters] += n;
            if (!card.IsCreature) continue;
            has[(int)Held.Power] += card.Power;
            has[(int)Held.Toughness] += card.Toughness - card.Damage;
        }
        return all;
    }

    /// <summary>The round the player has just gone through twice, or null. Called while they are being asked for an action.</summary>
    private LoopRound? FindLoop(PlayerId player)
    {
        if (_loopNotes is not { } notes || _loopMarks is not { Count: > 2 } marks || marks[^1] is not { } now || now.Player != player || now.Notes != notes.Count) return null;
        for (int i = marks.Count - 2; i >= 0; i--)
        {
            var middle = marks[i];
            int length = now.Notes - middle.Notes;
            if (length > LongestLoopRound || middle.Notes < length) return null;
            if (length == 0 || !SamePlace(middle, now)) continue;
            var first = marks.LastOrDefault(m => m.Notes == middle.Notes - length && SamePlace(m, now));
            if (first is null || now.LastId - middle.LastId != middle.LastId - first.LastId) continue;
            var round = new LoopRound(notes.GetRange(first.Notes, length), notes.GetRange(middle.Notes, length), now.LastId - middle.LastId, middle, now);
            if (IsALoopOf(player, round) && !UsesUp(player, first, middle) && !UsesUp(player, middle, now)) return round;
        }
        return null;

        // Nothing left to luck either (732.2a: the result must be predictable): no random number was drawn since.
        bool SamePlace(LoopMark a, LoopMark b) => a.Player == b.Player && a.Passes == b.Passes && a.Stack == b.Stack && a.Luck == b.Luck;
    }

    private bool IsALoopOf(PlayerId player, LoopRound round)
    {
        bool acts = false, chooses = false;
        for (int i = 0; i < round.Last.Count; i++)
        {
            var (before, last) = (round.Before[i], round.Last[i]);
            if (before.Player != last.Player || before.Kind != last.Kind) return false;
            bool passes = last.Answer is PassPriority;
            if (last.Player != player && !passes) return false; // somebody else decides something in it
            if (!(before.Automatic && last.Automatic) && NextAnswer(before.Answer, last.Answer, round.Created, 1) is null) return false;
            acts |= last.Kind == AnswerKind.Action && !passes;
            chooses |= last.Kind != AnswerKind.Action;
        }
        // Offered where the round begins: at the player's own action, or, in a loop of "you may" abilities, at any pass in it.
        return acts ? round.Last[0].Answer is PlayerAction and not PassPriority : chooses && State.Stack.Count > 0;
    }

    /// <summary>Something of the player's own fell: the loop ends by itself. Their library and graveyard only bound how many times it can be repeated.</summary>
    private static bool UsesUp(PlayerId player, LoopMark from, LoopMark to)
    {
        var (before, after) = (from.Left[player.Value], to.Left[player.Value]);
        for (int k = 0; k < (int)Held.Library; k++) if (after[k] < before[k]) return true;
        return after[(int)Held.Poison] > before[(int)Held.Poison];
    }

    /// <summary>The most times the round can be repeated.</summary>
    private static int MostRounds(PlayerId player, LoopRound round)
    {
        int most = MostLoopRounds;
        foreach (var thing in new[] { Held.Library, Held.Graveyard })
        {
            int left = round.To.Left[player.Value][(int)thing], used = round.From.Left[player.Value][(int)thing] - left;
            if (used > 0) most = Math.Min(most, left / used);
        }
        return most;
    }

    /// <summary>The rounds it takes to beat every opponent the loop hurts (life, poison, library), or a usual number.</summary>
    private int SuggestedRounds(PlayerId player, LoopRound round)
    {
        int most = 0;
        foreach (var opponent in State.LivingPlayers.Where(p => p.Id != player))
        {
            var (before, after) = (round.From.Left[opponent.Id.Value], round.To.Left[opponent.Id.Value]);
            int needed = int.MaxValue;
            void Ends(int left, int lost) { if (lost > 0) needed = Math.Min(needed, (left + lost - 1) / lost); }
            Ends(after[(int)Held.Life], before[(int)Held.Life] - after[(int)Held.Life]);
            Ends(10 - after[(int)Held.Poison], after[(int)Held.Poison] - before[(int)Held.Poison]);
            Ends(after[(int)Held.Library], before[(int)Held.Library] - after[(int)Held.Library]);
            if (needed != int.MaxValue) most = Math.Max(most, needed);
        }
        return most > 0 ? most : UsualLoopRounds;
    }

    /// <summary>The legal actions, with the offer to repeat the loop the player is in.</summary>
    private IReadOnlyList<PlayerAction> WithLoop(PlayerId player, IReadOnlyList<PlayerAction> legal) =>
        FindLoop(player) is { } round && MostRounds(player, round) > 1 ? legal.Append(OfferOf(round)).ToList() : legal;

    private RepeatLoop OfferOf(LoopRound round) => round.Last[0].Answer switch
    {
        ActivateAbility a => new RepeatLoop(a.Source, a.Index),
        CastSpell c => new RepeatLoop(c.Card),
        ActivateManaAbility m => new RepeatLoop(m.Source),
        PlayLand l => new RepeatLoop(l.Card),
        _ => new RepeatLoop(State.Stack.Count > 0 ? State.Stack[^1] switch { AbilityOnStack a => a.Source, SpellOnStack spell => spell.Card, _ => State.Battlefield[0] } : State.Battlefield[0]) { Passing = true },
    };

    /// <summary>The player proposes the shortcut (732.2a), the others answer it (732.2b), and it begins.</summary>
    private async Task ProposeLoopAsync(PlayerId player, RepeatLoop loop)
    {
        var round = FindLoop(player);
        Require(round is not null, "There is no loop to repeat.");
        string name = State.GetCard(loop.Source).Name;
        int most = MostRounds(player, round!);
        int times = await _controllers[DeciderFor(player).Value].ChooseNumberAsync(ViewFor(player),
            new NumberRequest($"{name}: repeat the loop how many times?", loop.Source, 1, most) { CanCancel = true, Suggested = Math.Min(most, SuggestedRounds(player, round!)) });
        if (times == NumberRequest.Cancelled)
        {
            ForgetLoops(); // it is offered again only after going around twice more
            return;
        }
        Require(times >= 1 && times <= most, $"Choose a number from 1 to {most}.");
        Emit(new LoopProposed(player, loop.Source, times));
        var run = new LoopRun { Round = round!, Loop = loop, By = player, Times = times };
        for (var other = State.NextLivingPlayer(player); other != player; other = State.NextLivingPlayer(other))
        {
            var controller = _controllers[DeciderFor(other).Value];
            string who = State.GetPlayer(player).Name;
            if (await controller.ChooseYesNoAsync(ViewFor(other), new YesNoRequest($"{who} goes infinite with {name} and repeats it {times} times. Respond?", loop.Source))
                && !State.GetPlayer(other).HasLost)
            {
                int after = times == 1 ? 0 : await controller.ChooseNumberAsync(ViewFor(other),
                    new NumberRequest($"{name}: after how many times do you want to respond?", loop.Source, 0, times - 1) { Suggested = 0 });
                Require(after >= 0 && after < times, $"Choose a number from 0 to {times - 1}.");
                run.Responding[other] = after;
            }
        }
        ForgetLoops();
        _loopRun = run;
    }

    private void EndLoop()
    {
        if (_loopRun is not { } run) return;
        _loopRun = null;
        ForgetLoops();
        Emit(new LoopEnded(run.By, run.Loop.Source, run.Done));
    }

    /// <summary>The answer the shortcut under way gives for the player, without asking them; false: ask them (the shortcut may have ended).</summary>
    private bool LoopAnswers<T>(PlayerId player, AnswerKind kind, Func<T, bool> possible, out T answer, Func<T>? automatic = null)
    {
        answer = default!;
        if (_loopRun is not { } run) return false;
        var (before, last) = (run.Round.Before[run.Next], run.Round.Last[run.Next]);
        if (last.Player != player || last.Kind != kind) { EndLoop(); return false; }
        // This is the round this player wanted to act in: asked for real, and the shortcut goes on if they only pass (see LoopLetsPass).
        if (last.Answer is PassPriority && run.Responding.TryGetValue(player, out int round) && round == run.Done) return false;
        object? next = before.Automatic && last.Automatic && automatic is not null ? automatic()
            : NextAnswer(before.Answer, last.Answer, run.Round.Created, run.Done + 1);
        if (next is not T given || !possible(given)) { EndLoop(); return false; }
        answer = given;
        StepLoop(run);
        return true;
    }

    /// <summary>A player who was asked for real during the shortcut has answered: it goes on only if they passed.</summary>
    private void LoopLetsPass(PlayerId player, PlayerAction action)
    {
        if (_loopRun is not { } run) return;
        if (action is PassPriority)
        {
            StepLoop(run);
            return;
        }
        Emit(new LoopAnswered(player, run.Loop.Source, run.Done));
        EndLoop();
    }

    private void StepLoop(LoopRun run)
    {
        if (++run.Next < run.Round.Last.Count) return;
        run.Next = 0;
        if (++run.Done == run.Times) EndLoop();
    }

    /// <summary>
    /// What was answered in the round before and in the last one, as it would be <paramref name="times"/> rounds after the last. The same objects stay the same,
    /// and one made during a round becomes the one made at the same moment of the later round. Null: the two answers don't continue each other.
    /// </summary>
    private static object? NextAnswer(object? before, object? last, int created, int times)
    {
        CardId? Id(CardId b, CardId l) => l.Value - b.Value is var step && (step == 0 || step == created) ? new CardId(l.Value + step * times) : null;
        switch (before, last)
        {
            case (CastSpell b, CastSpell l): return b with { Card = l.Card } == l && Id(b.Card, l.Card) is { } card ? l with { Card = card } : null;
            case (ActivateAbility b, ActivateAbility l): return b.Index == l.Index && Id(b.Source, l.Source) is { } source ? l with { Source = source } : null;
            case (ActivateManaAbility b, ActivateManaAbility l): return b with { Source = l.Source } == l && Id(b.Source, l.Source) is { } made ? l with { Source = made } : null;
            case (IReadOnlyList<CardId> b, IReadOnlyList<CardId> l): return Each(b, l, (x, y) => Id(x, y));
            case (IReadOnlyList<Target> b, IReadOnlyList<Target> l):
                return Each(b, l, (x, y) => x.Player != y.Player || x.Card is null != y.Card is null || x.StackObject is null != y.StackObject is null ? null
                    : x.StackObject is { } so && y.StackObject is { } sl ? y with { StackObject = sl + (sl - so) * times }
                    : x.Card is { } c && y.Card is { } d ? Id(c, d) is { } shifted ? y with { Card = shifted } : null
                    : y);
            case (IReadOnlyList<ManaTap> b, IReadOnlyList<ManaTap> l):
                return b.Count != l.Count ? null : l.Select((y, i) => SameMana(b[i], y) && Id(b[i].Source, y.Source) is { } s ? y with { Source = s } : null).ToList() is var taps
                    && taps.All(t => t is not null) ? (IReadOnlyList<ManaTap>)taps! : null;
            case (IReadOnlyList<int> b, IReadOnlyList<int> l): return b.SequenceEqual(l) ? l : null;
            case (not null, not null): return before.Equals(last) ? last : null; // passing, yes or no, numbers, options
            default: return null;
        }

        static IReadOnlyList<S>? Each<S>(IReadOnlyList<S> b, IReadOnlyList<S> l, Func<S, S, S?> next) where S : struct
        {
            if (b.Count != l.Count) return null;
            var all = new List<S>();
            for (int i = 0; i < l.Count; i++)
            {
                if (next(b[i], l[i]) is not { } one) return null;
                all.Add(one);
            }
            return all;
        }
    }

    private static bool SameMana(ManaTap a, ManaTap b) =>
        a.Type == b.Type && a.Option == b.Option && a.Amount == b.Amount
        && (a.Combination ?? Array.Empty<ManaType>()).SequenceEqual(b.Combination ?? Array.Empty<ManaType>());

    /// <summary>Why the taps don't pay what is asked, or null.</summary>
    private string? PaymentError(ManaPaymentRequest request, IReadOnlyList<ManaTap> taps)
    {
        if (taps.Select(t => t.Source).Distinct().Count() != taps.Count) return "Each source can be tapped only once.";
        if (!taps.All(t => State.Cards.ContainsKey(t.Source) && ManaPayment.Offered(request.Sources, State.GetCard(t.Source), t) && ManaPayment.IsValid(State.GetCard(t.Source), t)))
            return "Illegal mana source.";
        var (owed, excess) = ManaPayment.ApplyTaps(State, request.RemainingAfterPool, taps);
        if (owed.ManaValue != 0) return $"Payment is short by {owed}.";
        // No pointless taps: surplus is only allowed when a source adds more mana than is still needed.
        return excess == 0 || taps.Any(t => ManaPayment.AmountOf(State.GetCard(t.Source), t.Option) > 1) ? null : "Payment taps more mana than the cost.";
    }

    /// <summary>The controller of a player's choices as the engine asks it: it notes the answers, and gives those of a shortcut under way.</summary>
    private sealed class LoopSeat(Game game, PlayerId player, IPlayerController inner) : IPlayerController
    {
        private async Task<T> Ask<T>(GameView view, AnswerKind kind, Func<T, bool> possible, Func<GameView, Task<T>> ask, Func<T>? automatic = null)
        {
            bool shortcut = game._loopRun is not null;
            if (game.LoopAnswers(player, kind, possible, out var known, automatic)) return known;
            var answer = await ask(shortcut ? game.ViewFor(view.Viewer) : view); // no view was built for an answer already known
            game.NoteAnswer(player, kind, answer, automatic is not null && answer is IReadOnlyList<ManaTap> taps && automatic() is IReadOnlyList<ManaTap> usual
                && taps.Count == usual.Count && taps.Zip(usual).All(t => t.First.Source == t.Second.Source && SameMana(t.First, t.Second)));
            return answer;
        }

        private static bool Distinct<T>(IReadOnlyList<T> chosen) => chosen.Distinct().Count() == chosen.Count;

        public Task<IReadOnlyList<ManaTap>?> ChooseManaPaymentAsync(GameView view, ManaPaymentRequest request) =>
            Ask<IReadOnlyList<ManaTap>?>(view, AnswerKind.Payment, taps => game.PaymentError(request, taps!) is null, v => inner.ChooseManaPaymentAsync(v, request),
                () => request.SuggestedTaps);

        public Task<IReadOnlyList<Target>?> ChooseTargetsAsync(GameView view, TargetRequest request) =>
            Ask<IReadOnlyList<Target>?>(view, AnswerKind.Targets, targets =>
            {
                if (!request.IsComplete(targets!.Count)) return false;
                for (int i = 0; i < targets.Count; i++) if (!request.IsAllowed(i, targets[i], targets.Take(i).ToList())) return false;
                return true;
            }, v => inner.ChooseTargetsAsync(v, request));

        public Task<bool> ChooseYesNoAsync(GameView view, YesNoRequest request) => Ask(view, AnswerKind.YesNo, _ => true, v => inner.ChooseYesNoAsync(v, request));

        public Task<IReadOnlyList<CardId>> ChooseDiscardAsync(GameView view, int count) =>
            Ask<IReadOnlyList<CardId>>(view, AnswerKind.Discard, cards => cards.Count == count && Distinct(cards) && cards.All(game.State.GetPlayer(player).Hand.Contains),
                v => inner.ChooseDiscardAsync(v, count));

        public Task<IReadOnlyList<CardId>> ChooseCardsAsync(GameView view, CardChoiceRequest request) =>
            Ask<IReadOnlyList<CardId>>(view, AnswerKind.Cards, cards =>
            {
                var chosen = request.Options.Where(o => cards.Contains(o.Id)).ToList();
                return cards.Count >= request.Min && cards.Count <= request.Max && Distinct(cards) && chosen.Count == cards.Count
                    && (request.MinTotalPower == 0 || chosen.Sum(c => c.Power ?? 0) >= request.MinTotalPower)
                    && (request.MinTotalManaValue == 0 || chosen.Sum(c => game.State.GetCard(c.Id).ManaValue) >= request.MinTotalManaValue);
            }, v => inner.ChooseCardsAsync(v, request));

        public Task<IReadOnlyList<int>?> ChooseModesAsync(GameView view, ModeRequest request) =>
            Ask<IReadOnlyList<int>?>(view, AnswerKind.Modes, modes => modes!.Count >= request.Min && modes.Count <= request.Max && modes.All(request.Possible.Contains),
                v => inner.ChooseModesAsync(v, request));

        public Task<int> ChooseNumberAsync(GameView view, NumberRequest request) =>
            Ask(view, AnswerKind.Number, n => n >= request.Min && n <= request.Max, v => inner.ChooseNumberAsync(v, request));

        public Task<int> ChooseOptionAsync(GameView view, OptionRequest request) =>
            Ask(view, AnswerKind.Option, i => i >= 0 && i < request.Options.Count, v => inner.ChooseOptionAsync(v, request));

        // Not asked while players get priority: never part of a loop.
        private Task<T> Outside<T>(GameView view, Func<GameView, Task<T>> ask) => Ask(view, AnswerKind.Other, _ => false, ask);
        public Task<bool> KeepHandAsync(GameView view, int mulligansTaken) => Outside(view, v => inner.KeepHandAsync(v, mulligansTaken));
        public Task<IReadOnlyList<CardId>> ChooseCardsToBottomAsync(GameView view, int count) => Outside(view, v => inner.ChooseCardsToBottomAsync(v, count));
        public Task<PlayerAction> ChooseActionAsync(GameView view, IReadOnlyList<PlayerAction> legalActions) => Outside(view, v => inner.ChooseActionAsync(v, legalActions));
        public Task<IReadOnlyList<AttackDeclaration>> DeclareAttackersAsync(GameView view, IReadOnlyList<CardId> possibleAttackers, IReadOnlyList<PlayerId> defenders) =>
            Outside(view, v => inner.DeclareAttackersAsync(v, possibleAttackers, defenders));
        public Task<IReadOnlyList<BlockDeclaration>> DeclareBlockersAsync(GameView view, BlockRequest request) => Outside(view, v => inner.DeclareBlockersAsync(v, request));
        public Task<DamageAssignment> AssignCombatDamageAsync(GameView view, DamageAssignmentRequest request) => Outside(view, v => inner.AssignCombatDamageAsync(v, request));
    }

    /// <summary>
    /// Waited for now and then during a long shortcut, so a screen on the game's own thread isn't frozen by it. Null (computers' rebuilt games,
    /// tests): the rounds follow one another at once.
    /// </summary>
    public Func<Task>? Breathe { get; set; }

    /// <summary>When a shortcut last let the screen breathe.</summary>
    private long _loopRested;

    private async Task RestInLoopAsync()
    {
        if (_loopRun is null || Breathe is null || Stopwatch.GetElapsedTime(_loopRested).TotalMilliseconds < 12) return;
        await Breathe();
        _loopRested = Stopwatch.GetTimestamp();
    }
}
