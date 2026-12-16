// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>Which players a spell or ability on the stack affects, as the board says it ("— Affects: …").</summary>
public class StackEffectsTests
{
    private static IReadOnlyList<PlayerId>? Affected(Scenario s, PlayerId controller, IReadOnlyList<Effect> effects, params Target[] targets)
    {
        var source = s.Add(controller, Creature("Test Herald", 2, 2));
        var ability = new TriggeredAbility { Trigger = TriggerEvent.EntersBattlefield, Effects = effects, Text = "invented" };
        var item = new AbilityOnStack(source, ability, controller, targets.Select(t => new ChosenTarget(t, 0)).ToList());
        return StackEffects.AffectedPlayers(s.Game.State, item);
    }

    [Fact]
    public void YouIsTheAbilitysControllerNotThePlayerLooking()
    {
        // "The Ring tempts you" on an opponent's trigger tempts that opponent.
        var s = new Scenario();
        Assert.Equal(new[] { P1 }, Affected(s, P1, new Effect[] { new RingTemptsYou() }));
    }

    [Fact]
    public void EachOpponentAndYouAreBothNamedInSeatOrder()
    {
        var s = new Scenario();
        Assert.Equal(new[] { P0, P1 }, Affected(s, P1, new Effect[] { new LoseLife(1, Subject.EachOpponent), new GainLife(1, Subject.You) }));
    }

    [Fact]
    public void ATargetPlayerIsAffected()
    {
        var s = new Scenario();
        Assert.Equal(new[] { P0 }, Affected(s, P1, new Effect[] { new DrawCards(2, Subject.TargetAt(0)) }, Target.Of(P0)));
    }

    [Fact]
    public void ATargetCreaturesControllerIsAffectedThroughIt()
    {
        var s = new Scenario();
        var bear = s.Add(P0, Creature("Test Bear", 2, 2));
        var effects = new Effect[] { new Destroy(Subject.TargetAt(0)), new GainLife(3, new Subject(SubjectKind.TargetController)) };
        Assert.Equal(new[] { P0 }, Affected(s, P1, effects, Target.Of(bear)));
    }

    [Fact]
    public void OnlyACardTargetAffectsNoPlayer()
    {
        var s = new Scenario();
        var bear = s.Add(P0, Creature("Test Bear", 2, 2));
        Assert.Null(Affected(s, P1, new Effect[] { new Destroy(Subject.TargetAt(0)) }, Target.Of(bear)));
    }

    [Fact]
    public void CardsBesidesTheTargetsLeaveItUnknown()
    {
        // "Destroy all creatures. You gain 2 life.": naming only the life gain would leave out whose creatures die.
        var s = new Scenario();
        var effects = new Effect[] { new Destroy(Subject.Each(new ObjectFilter(CardType.Creature))), new GainLife(2, Subject.You) };
        Assert.Null(Affected(s, P1, effects));
    }

    [Fact]
    public void APlayerChosenAsItResolvesLeavesItUnknown()
    {
        var s = new Scenario();
        Assert.Null(Affected(s, P1, new Effect[] { new LoseLife(2, new Subject(SubjectKind.ChosenPlayer)) }));
    }

    [Fact]
    public void TheViewCarriesItForTheBoard()
    {
        var s = new Scenario();
        var source = s.Add(P1, Creature("Test Herald", 2, 2));
        var ability = new TriggeredAbility { Trigger = TriggerEvent.EntersBattlefield, Effects = new Effect[] { new RingTemptsYou() }, Text = "invented" };
        s.Game.State.Stack.Add(new AbilityOnStack(source, ability, P1, Array.Empty<ChosenTarget>()) { Id = 7 });
        Assert.Equal(new[] { P1 }, s.Game.ViewFor(P0).Stack.Single().Affects);
    }
}
