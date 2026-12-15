// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Views;

namespace Arcanum.Engine.Tests;

/// <summary>What the board shows of an ability on the stack: its effect, apart from its trigger condition or cost.</summary>
public class AbilityTextPartsTests
{
    [Theory]
    [InlineData("Whenever a creature dies, each opponent loses 1 life and you gain 1 life.", "Whenever a creature dies", "Each opponent loses 1 life and you gain 1 life.")]
    [InlineData("When this enchantment enters, exile target creature an opponent controls until this enchantment leaves the battlefield.",
        "When this enchantment enters", "Exile target creature an opponent controls until this enchantment leaves the battlefield.")]
    [InlineData("At the beginning of your upkeep, draw a card.", "At the beginning of your upkeep", "Draw a card.")]
    [InlineData("When this creature enters, if you control a Forest, draw a card.", "When this creature enters, if you control a Forest", "Draw a card.")]
    [InlineData("Landfall — Whenever a land you control enters, you gain 1 life.", "Whenever a land you control enters", "You gain 1 life.")]
    [InlineData("{2}, {T}, Sacrifice this token: You gain 3 life.", "{2}, {T}, Sacrifice this token", "You gain 3 life.")]
    [InlineData("−3: Draw a card.", "−3", "Draw a card.")]
    [InlineData("II \u2014 Target creature you control gets +2/+2 until end of turn.", "Chapter II", "Target creature you control gets +2/+2 until end of turn.")]
    [InlineData("Renown 2 (When this creature deals combat damage to a player, if it isn't renowned, put two +1/+1 counters on it and it becomes renowned.)",
        "Renown 2 \u2014 When this creature deals combat damage to a player, if it isn't renowned", "Put two +1/+1 counters on it and it becomes renowned.")]
    [InlineData("Copy: Whenever a creature dies, you gain 1 life.", "Copy: Whenever a creature dies", "You gain 1 life.")]
    public void TheEffectIsSplitFromWhatMakesItHappen(string text, string condition, string effect)
    {
        var parts = AbilityTextParts.Of(text);
        Assert.Equal(condition, parts.Condition);
        Assert.Equal(effect, parts.Effect);
    }

    [Theory]
    // A colon inside a token's quoted ability or a reminder is not a cost.
    [InlineData("Create a 1/1 artifact creature token with \"{T}: Add {C}.\"")]
    [InlineData("Crew 3")]
    [InlineData("Draw a card / Create a Treasure token.")]
    public void TextWithoutAConditionOrCostIsAllEffect(string text)
    {
        var parts = AbilityTextParts.Of(text);
        Assert.Null(parts.Condition);
        Assert.Equal(text, parts.Effect);
    }

    [Fact]
    public void ATriggerIsToldFromACost()
    {
        Assert.True(AbilityTextParts.Of("Whenever a creature dies, you gain 1 life.").Triggered);
        Assert.True(AbilityTextParts.Of("II \u2014 Draw a card.").Triggered);
        Assert.True(AbilityTextParts.Of("Renown 2 (When this creature deals combat damage to a player, if it isn't renowned, put two +1/+1 counters on it and it becomes renowned.)").Triggered);
        Assert.False(AbilityTextParts.Of("{2}, {T}: Draw a card.").Triggered);
        Assert.False(AbilityTextParts.Of("Draw a card.").Triggered);
    }

    [Fact]
    public void AModeChoiceKeepsItsModesInTheEffect()
    {
        var parts = AbilityTextParts.Of("When this creature enters, choose one —\n• Draw a card.\n• Create a Treasure token.");
        Assert.Equal("When this creature enters", parts.Condition);
        Assert.Equal("Choose one —\n• Draw a card.\n• Create a Treasure token.", parts.Effect);
    }
}
