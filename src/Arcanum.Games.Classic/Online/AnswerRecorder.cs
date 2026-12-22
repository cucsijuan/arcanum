// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Core;
using Arcanum.Engine.Players;
using Arcanum.Engine.Views;
using Arcanum.Games.Online;

namespace Arcanum.Games.Classic.Online;

/// <summary>
/// Passes a seat's decisions to its real controller and adds each answer, in the order the game asked, to a list shared by
/// every seat: the same record of answers a hosted game keeps (<see cref="RecordedAnswer"/>), so a game played on this
/// device can be saved and replayed like a hosted one (the "Record games" debug setting).
/// </summary>
public sealed class AnswerRecorder : IPlayerController, IReplayingController
{
    private static readonly ClassicCodec Store = new(); // real ids, like the host's record
    private readonly IPlayerController _inner;
    private readonly int _seat;
    private readonly List<RecordedAnswer> _answers;

    /// <param name="answers">The list every seat of the game adds to; lock it to read it.</param>
    public AnswerRecorder(IPlayerController inner, int seat, List<RecordedAnswer> answers)
    {
        _inner = inner;
        _seat = seat;
        _answers = answers;
    }

    /// <summary>Replaying when the real controller is (an undo rebuilding the game).</summary>
    public bool Replaying => _inner is IReplayingController { Replaying: true };

    private async Task<T> Record<T>(Task<T> asked)
    {
        var answer = await asked;
        var element = Store.Write(answer);
        lock (_answers) _answers.Add(new RecordedAnswer(_seat, element));
        return answer;
    }

    public Task<bool> KeepHandAsync(GameView view, int mulligansTaken) => Record(_inner.KeepHandAsync(view, mulligansTaken));
    public Task<IReadOnlyList<CardId>> ChooseCardsToBottomAsync(GameView view, int count) => Record(_inner.ChooseCardsToBottomAsync(view, count));
    public Task<PlayerAction> ChooseActionAsync(GameView view, IReadOnlyList<PlayerAction> legalActions) => Record(_inner.ChooseActionAsync(view, legalActions));
    public Task<IReadOnlyList<ManaTap>?> ChooseManaPaymentAsync(GameView view, ManaPaymentRequest request) => Record(_inner.ChooseManaPaymentAsync(view, request));
    public Task<IReadOnlyList<Target>?> ChooseTargetsAsync(GameView view, TargetRequest request) => Record(_inner.ChooseTargetsAsync(view, request));
    public Task<IReadOnlyList<AttackDeclaration>> DeclareAttackersAsync(GameView view, IReadOnlyList<CardId> possibleAttackers, IReadOnlyList<PlayerId> defenders) =>
        Record(_inner.DeclareAttackersAsync(view, possibleAttackers, defenders));
    public Task<IReadOnlyList<BlockDeclaration>> DeclareBlockersAsync(GameView view, BlockRequest request) => Record(_inner.DeclareBlockersAsync(view, request));
    public Task<DamageAssignment> AssignCombatDamageAsync(GameView view, DamageAssignmentRequest request) => Record(_inner.AssignCombatDamageAsync(view, request));
    public Task<bool> ChooseYesNoAsync(GameView view, YesNoRequest request) => Record(_inner.ChooseYesNoAsync(view, request));
    public Task<IReadOnlyList<CardId>> ChooseDiscardAsync(GameView view, int count) => Record(_inner.ChooseDiscardAsync(view, count));
    public Task<IReadOnlyList<CardId>> ChooseCardsAsync(GameView view, CardChoiceRequest request) => Record(_inner.ChooseCardsAsync(view, request));
    public Task<IReadOnlyList<int>?> ChooseModesAsync(GameView view, ModeRequest request) => Record(_inner.ChooseModesAsync(view, request));
    public Task<int> ChooseNumberAsync(GameView view, NumberRequest request) => Record(_inner.ChooseNumberAsync(view, request));
    public Task<int> ChooseOptionAsync(GameView view, OptionRequest request) => Record(_inner.ChooseOptionAsync(view, request));
}
