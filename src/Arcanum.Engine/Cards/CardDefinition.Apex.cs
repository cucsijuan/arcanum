// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;

namespace Arcanum.Engine.Cards;

public sealed partial record CardDefinition
{
    /// <summary>Card-wide rules of the "Apex" vocabulary; null for a card with none of them.</summary>
    public ApexRules? Apex { get; init; }
}

/// <summary>Card-wide rules (see "Apex" in docs/card-scripts.md).</summary>
public sealed record ApexRules
{
    /// <summary>"This enters with your choice of [N different counters] on it from among […]": chosen as it enters.</summary>
    public IReadOnlyList<CounterKind>? EntersWithCounterChoice { get; init; }

    /// <summary>How many different counters of <see cref="EntersWithCounterChoice"/> it enters with.</summary>
    public int EntersWithCounterChoices { get; init; } = 1;

    /// <summary>"If noncombat damage would be dealt to this, prevent that damage. Put a +1/+1 counter on this for each 1 damage prevented this way."</summary>
    public bool PreventsNoncombatDamageToSelfForCounters { get; init; }

    /// <summary>"Lethal damage dealt to creatures you control is determined by their power rather than their toughness."</summary>
    public bool YourCreaturesLethalDamageByPower { get; init; }

    /// <summary>
    /// "If a cycling ability of another nonland card would cause you to draw a card, instead exile cards from the top of your library until you
    /// exile a card that shares a card type with the cycled card. You may cast that card without paying its mana cost."
    /// </summary>
    public bool CyclingDrawsCastSharedTypeInstead { get; init; }

    /// <summary>"You may pay {0} rather than pay the cycling cost of the first card you cycle each turn."</summary>
    public bool FirstCyclingEachTurnFree { get; init; }

    /// <summary>"Players can't cast spells of the chosen type" (a card type chosen as it entered).</summary>
    public bool PlayersCantCastChosenCardType { get; init; }

    /// <summary>"No more than one creature can attack each combat."</summary>
    public bool OneAttackerEachCombat { get; init; }

    /// <summary>"No more than one creature can block each combat."</summary>
    public bool OneBlockerEachCombat { get; init; }

    /// <summary>
    /// "If you would copy a spell one or more times, instead copy it that many times plus an additional time. You may choose new targets for the
    /// additional copy."
    /// </summary>
    public bool CopiesOfYourSpellsPlusOne { get; init; }

    /// <summary>"You may spend mana as though it were mana of any color to pay the activation costs of this permanent's abilities."</summary>
    public bool SpendAnyColorOnOwnAbilities { get; init; }

    /// <summary>"As this becomes attached to a creature, choose a color."</summary>
    public bool ChoosesColorAsAttached { get; init; }

    /// <summary>
    /// "You may play lands and cast [filter] spells from among cards you exiled that have [kind] counters on them, and you may spend mana as though
    /// it were mana of any color to cast those spells": whoever owns the cards.
    /// </summary>
    public (CounterKind Kind, ObjectFilter Spells)? PlaysCardsYouExiledWithCounter { get; init; }
}
