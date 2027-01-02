// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Core;
using Arcanum.Engine.Players;
using Arcanum.Engine.Views;
using Arcanum.Games.Online;

namespace Arcanum.Games.Classic.Online;

/// <summary>
/// Gives a seat's answers back from a game's record (<see cref="RecordedAnswer"/>, every seat's in the order the game
/// asked, as <see cref="AnswerRecorder"/> keeps them) while any are left, then asks its real controller: a match made
/// again with the same seed goes on from where the recorded one stopped (a game on this device resumed after it closed).
/// </summary>
public sealed class AnswerReplayer : IPlayerController, IReplayingController
{
    private static readonly ClassicCodec Store = new(); // real ids, like the record
    private readonly IPlayerController _inner;
    private readonly int _seat;
    private readonly Queue<RecordedAnswer> _answers;

    /// <param name="answers">The record's answers still to give back, shared by every seat of the game.</param>
    public AnswerReplayer(IPlayerController inner, int seat, Queue<RecordedAnswer> answers)
    {
        _inner = inner;
        _seat = seat;
        _answers = answers;
    }

    public bool Replaying
    {
        get { lock (_answers) return _answers.Count > 0; }
    }

    private Task<T> Next<T>(Func<IPlayerController, Task<T>> live)
    {
        RecordedAnswer? next;
        lock (_answers)
        {
            if (!_answers.TryPeek(out next)) return live(_inner);
            if (next.Seat != _seat)
                throw new InvalidOperationException($"The game's record is out of order: the next answer is seat {next.Seat}'s, but seat {_seat} was asked.");
            _answers.Dequeue();
        }
        return Task.FromResult(Store.Read<T>(next.Value)!);
    }

    public Task<bool> KeepHandAsync(GameView view, int mulligansTaken) => Next(c => c.KeepHandAsync(view, mulligansTaken));
    public Task<IReadOnlyList<CardId>> ChooseCardsToBottomAsync(GameView view, int count) => Next(c => c.ChooseCardsToBottomAsync(view, count));
    public Task<PlayerAction> ChooseActionAsync(GameView view, IReadOnlyList<PlayerAction> legalActions) => Next(c => c.ChooseActionAsync(view, legalActions));
    public Task<IReadOnlyList<ManaTap>?> ChooseManaPaymentAsync(GameView view, ManaPaymentRequest request) => Next(c => c.ChooseManaPaymentAsync(view, request));
    public Task<IReadOnlyList<Target>?> ChooseTargetsAsync(GameView view, TargetRequest request) => Next(c => c.ChooseTargetsAsync(view, request));
    public Task<IReadOnlyList<AttackDeclaration>> DeclareAttackersAsync(GameView view, IReadOnlyList<CardId> possibleAttackers, IReadOnlyList<PlayerId> defenders) =>
        Next(c => c.DeclareAttackersAsync(view, possibleAttackers, defenders));
    public Task<IReadOnlyList<BlockDeclaration>> DeclareBlockersAsync(GameView view, BlockRequest request) => Next(c => c.DeclareBlockersAsync(view, request));
    public Task<DamageAssignment> AssignCombatDamageAsync(GameView view, DamageAssignmentRequest request) => Next(c => c.AssignCombatDamageAsync(view, request));
    public Task<bool> ChooseYesNoAsync(GameView view, YesNoRequest request) => Next(c => c.ChooseYesNoAsync(view, request));
    public Task<IReadOnlyList<CardId>> ChooseDiscardAsync(GameView view, int count) => Next(c => c.ChooseDiscardAsync(view, count));
    public Task<IReadOnlyList<CardId>> ChooseCardsAsync(GameView view, CardChoiceRequest request) => Next(c => c.ChooseCardsAsync(view, request));
    public Task<IReadOnlyList<int>?> ChooseModesAsync(GameView view, ModeRequest request) => Next(c => c.ChooseModesAsync(view, request));
    public Task<int> ChooseNumberAsync(GameView view, NumberRequest request) => Next(c => c.ChooseNumberAsync(view, request));
    public Task<int> ChooseOptionAsync(GameView view, OptionRequest request) => Next(c => c.ChooseOptionAsync(view, request));
}
