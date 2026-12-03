// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Core;
using Arcanum.Engine.Players;

namespace Arcanum.Engine.Tests;

/// <summary>
/// <see cref="TargetRequest.SoleChoice"/>: the board picks the targets by itself only when the choice can't be cancelled and
/// exactly one complete set of targets is legal, with a fixed number of them.
/// </summary>
public class SoleTargetChoiceTests
{
    private static readonly TargetSpec Creature = new(TargetKind.Creature);
    private static Target C(int id) => Target.Of(new CardId(id));

    private static TargetRequest Request(bool canCancel, TargetSpec[] specs, params Target[][] legal) =>
        new(new CardId(99), "", specs, legal.Select(l => (IReadOnlyList<Target>)l).ToList(), canCancel);

    [Fact]
    public void OneTargetThatCantBeCancelledIsTheSoleChoice() =>
        Assert.Equal(new[] { C(1) }, Request(false, new[] { Creature }, new[] { C(1) }).SoleChoice());

    [Fact]
    public void ACancellableChoiceIsLeftToThePlayer() =>
        Assert.Null(Request(true, new[] { Creature }, new[] { C(1) }).SoleChoice());

    [Fact]
    public void TwoLegalTargetsAreAChoice() =>
        Assert.Null(Request(false, new[] { Creature }, new[] { C(1), C(2) }).SoleChoice());

    [Fact]
    public void UpToOneTargetMayBeNone() =>
        Assert.Null(Request(false, new[] { Creature with { Optional = true } }, new[] { Target.None, C(1) }).SoleChoice());

    [Fact]
    public void AnyNumberOfTargetsIsNeverForced() =>
        Assert.Null(Request(false, new[] { Creature with { AnyNumber = true } }, new[] { C(1) }).SoleChoice());

    [Fact]
    public void TwoTargetWordsWithOneCandidateEach()
    {
        var other = new TargetSpec(TargetKind.Player);
        Assert.Equal(new[] { C(1), Target.Of(new PlayerId(1)) },
            Request(false, new[] { Creature, other }, new[] { C(1) }, new[] { Target.Of(new PlayerId(1)) }).SoleChoice());
    }

    [Fact]
    public void TwoTargetsOfOneWordMustDiffer()
    {
        // Two targets with two candidates: which goes in which slot is still the player's to say (slots of equal specs may
        // be different words with different effects), so nothing is picked for them.
        var request = Request(false, new[] { Creature, Creature }, new[] { C(1), C(2) }, new[] { C(1), C(2) });
        Assert.Null(request.SoleChoice());
        // One candidate for two targets: no legal set at all.
        Assert.Null(Request(false, new[] { Creature, Creature }, new[] { C(1) }, new[] { C(1) }).SoleChoice());
    }

    [Fact]
    public void RulesBetweenTargetsLeaveOneSet()
    {
        // The second target must be controlled by someone else than the first's, say: only 1 then 3 is allowed.
        var request = Request(false, new[] { Creature, new TargetSpec(TargetKind.Creature, ControllerFilter.Any) }, new[] { C(1) }, new[] { C(2), C(3) })
            with { Allowed = (index, candidate, before) => index == 0 || candidate == C(3) };
        Assert.Equal(new[] { C(1), C(3) }, request.SoleChoice());
    }
}
