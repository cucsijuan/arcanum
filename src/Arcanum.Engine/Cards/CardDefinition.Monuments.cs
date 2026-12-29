// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;

namespace Arcanum.Engine.Cards;

public sealed partial record CardDefinition
{
    /// <summary>"If a source you control would deal noncombat damage to a creature an opponent controls, put that many -1/-1 counters on that creature instead."</summary>
    public bool NoncombatDamageToOpponentsCreaturesAsMinusCounters { get; init; }

    /// <summary>"If one or more -1/-1 counters would be put on a creature you control, that many -1/-1 counters minus one are put on it instead."</summary>
    public bool YourCreaturesMinusCountersMinusOne { get; init; }

    /// <summary>"If an opponent would search a library, that player searches the top N cards of that library instead" (0: no such limit).</summary>
    public int OpponentsSearchTopOnly { get; init; }

    /// <summary>"As long as you have N or more cards in hand, you may pay {0} rather than pay cycling costs" (0: no such thing).</summary>
    public int FreeCyclingWithHandSize { get; init; }

    /// <summary>"Players can't get counters. Counters can't be put on artifacts, creatures, enchantments, or lands."</summary>
    public bool NoCountersOnPlayersOrMostPermanents { get; init; }

    /// <summary>"Enchanted player can't activate abilities that aren't mana abilities or loyalty abilities."</summary>
    public bool EnchantedPlayerOnlyManaAndLoyaltyAbilities { get; init; }

    /// <summary>"If a card that has a cycling ability would be put into your graveyard from anywhere and it wasn't cycled, exile it instead."</summary>
    public bool YourCyclingCardsExiledUnlessCycled { get; init; }

    /// <summary>"You may cast [filter] spells from your graveyard" (paying their costs, no limit of times).</summary>
    public ObjectFilter? CastFromGraveyardMatching { get; init; }

    /// <summary>An emblem's "As long as you control a [filter], you can't lose the game and your opponents can't win the game."</summary>
    public ObjectFilter? YouCantLoseWhileControlling { get; init; }
}
