// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Cards;

/// <summary>Spells matching the filter may be cast by paying this much energy rather than their mana costs (and as though they had flash).</summary>
public sealed record SpellsForEnergyGrant(Abilities.ObjectFilter Filter, int Energy, bool AsThoughFlash);

/// <summary>Prototype [cost] — [power]/[toughness] (rule 702.160): the characteristics a card cast prototyped has.</summary>
public sealed record PrototypeFace(Mana.ManaCost Cost, int Power, int Toughness);

public sealed partial record CardDefinition
{
    /// <summary>
    /// Prototype (rule 702.160a): "You may cast this spell with different mana cost, color, and size." Null: no prototype.
    /// </summary>
    public PrototypeFace? Prototype { get; init; }

    /// <summary>The card as prototyped, kept per definition object (not in a field: "with" would copy it).</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CardDefinition, CardDefinition> PrototypedDefinitions = new();

    /// <summary>
    /// A prototyped spell or permanent (rules 702.160b, 718.3b): the prototype's mana cost, power and toughness, and the color of that mana
    /// cost; every other characteristic is the card's.
    /// </summary>
    public CardDefinition AsPrototyped() => Prototype is not { } proto ? this : PrototypedDefinitions.GetValue(this, _ => this with
    {
        ManaCost = proto.Cost,
        Colors = proto.Cost.Colors(),
        Power = proto.Power,
        Toughness = proto.Toughness,
    });
}
