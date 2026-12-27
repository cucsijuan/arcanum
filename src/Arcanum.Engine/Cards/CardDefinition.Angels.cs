// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Cards;

public sealed partial record CardDefinition
{
    /// <summary>"Damage that would be dealt by this creature can't be prevented."</summary>
    public bool DamageBySelfCantBePrevented { get; init; }

    /// <summary>"If combat damage would be dealt to this creature, prevent that damage and exile that many cards from the top of your library."</summary>
    public bool CombatDamageToSelfExilesLibrary { get; init; }

    /// <summary>"Nontoken creatures you control enter as a copy of enchanted creature."</summary>
    public bool NontokenCreaturesEnterAsEnchanted { get; init; }

    /// <summary>The permanents tapped for <see cref="CastTapAny"/> don't reduce the spell's cost.</summary>
    public bool TapAnyNoReduction { get; init; }
}
