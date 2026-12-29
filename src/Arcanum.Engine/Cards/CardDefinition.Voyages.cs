// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;

namespace Arcanum.Engine.Cards;

public sealed partial record CardDefinition
{
    /// <summary>"Your opponents must attack you or a planeswalker you control with at least one creature each combat if able."</summary>
    public bool OpponentsMustAttackYouWithOne { get; init; }

    /// <summary>"Players can't cast spells from graveyards."</summary>
    public bool PlayersCantCastFromGraveyards { get; init; }

    /// <summary>"Players can't activate abilities of cards in graveyards."</summary>
    public bool GraveyardCardAbilitiesCantBeActivated { get; init; }

    /// <summary>"If this creature would deal combat damage to a player, it deals double that damage to that player instead."</summary>
    public bool DoublesOwnCombatDamageToPlayers { get; init; }

    /// <summary>With <see cref="EntersAsCopyOf"/>: it may enter as a copy only if this holds ("if you attacked this turn, you may have it enter as a copy of …").</summary>
    public Condition? EntersAsCopyIf { get; init; }
}
