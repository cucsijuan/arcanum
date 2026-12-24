// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Cards;

public sealed partial record CardDefinition
{

    /// <summary>"Creatures dying don't cause abilities to trigger."</summary>
    public bool DyingCreaturesDontTrigger { get; init; }

    /// <summary>"If damage would be dealt to this creature while it has a +1/+1 counter on it, prevent that damage and remove a +1/+1 counter from it."</summary>
    public bool PreventsDamageToSelfWhileCountered { get; init; }

    /// <summary>"You can cast spells only during your turn."</summary>
    public bool YouCastOnlyDuringYourTurn { get; init; }

    /// <summary>"Players have no maximum hand size."</summary>
    public bool PlayersHaveNoMaximumHandSize { get; init; }

    /// <summary>"You can cast no more than N spells each turn" (0: no limit).</summary>
    public int YourSpellsPerTurnLimit { get; init; }

    /// <summary>"This creature can't attack unless defending player has N or more cards in their graveyard" (0: no such rule).</summary>
    public int CantAttackUnlessDefenderGraveyard { get; init; }
}
