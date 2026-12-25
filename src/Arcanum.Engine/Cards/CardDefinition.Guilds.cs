// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Cards;

public sealed partial record CardDefinition
{
    /// <summary>"Creatures your opponents control with hexproof can be the targets of spells and abilities you control as though they didn't have hexproof."</summary>
    public bool IgnoresOpponentsCreaturesHexproof { get; init; }

    /// <summary>"You may look at cards exiled with this."</summary>
    public bool MayLookAtCardsExiledWithThis { get; init; }

    /// <summary>"Each [filter] card in your graveyard has scavenge. The scavenge cost is equal to its mana cost."</summary>
    public Abilities.ObjectFilter? GraveyardCardsHaveScavenge { get; init; }

    /// <summary>"Prevent all combat damage that would be dealt to this creature by [filter]."</summary>
    public Abilities.ObjectFilter? PreventsCombatDamageToSelfFrom { get; init; }
}
