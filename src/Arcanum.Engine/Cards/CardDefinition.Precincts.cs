// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;

namespace Arcanum.Engine.Cards;

public sealed partial record CardDefinition
{
    /// <summary>Card-wide rules of the "Precincts" vocabulary; null for a card with none of them.</summary>
    public PrecinctRules? Precincts { get; init; }
}

/// <summary>Card-wide rules (see "Precincts" in docs/card-scripts.md).</summary>
public sealed record PrecinctRules
{
    /// <summary>"You can't cast noncreature spells."</summary>
    public bool YouCantCastNoncreatureSpells { get; init; }

    /// <summary>"You can't play lands or cast spells from your hand."</summary>
    public bool YouCantPlayFromHand { get; init; }

    /// <summary>"Each opponent can't cast noncreature spells with mana value greater than the number of lands that player controls."</summary>
    public bool OpponentsNoncreatureSpellsUpToTheirLands { get; init; }

    /// <summary>"[Filter] cards in graveyards can't be the targets of spells or abilities your opponents control."</summary>
    public ObjectFilter? GraveyardCardsUntargetableByOpponents { get; init; }

    /// <summary>"Your opponents can't play land cards from graveyards."</summary>
    public bool OpponentsCantPlayLandsFromGraveyards { get; init; }

    /// <summary>"You may reveal the first card you draw each turn as you draw it."</summary>
    public bool MayRevealFirstDrawEachTurn { get; init; }

    /// <summary>
    /// "If damage would be dealt to this creature while it has a +1/+1 counter on it, prevent that damage and remove that many +1/+1 counters
    /// from this creature."
    /// </summary>
    public bool PreventsDamageRemovingThatManyCounters { get; init; }

    /// <summary>"This enters under the control of an opponent of your choice."</summary>
    public bool EntersUnderOpponentsControl { get; init; }

    /// <summary>"Instant and sorcery spells you control have deathtouch."</summary>
    public bool YourInstantSorcerySpellsHaveDeathtouch { get; init; }

    /// <summary>"If this would deal combat damage to a player, instead put that many +1/+1 counters on it and that player mills that many cards."</summary>
    public bool CombatDamageToPlayersCountersAndMill { get; init; }

    /// <summary>On an emblem: "You may cast [filter] spells from your graveyard. If a spell cast this way would be put into your graveyard, exile it instead."</summary>
    public ObjectFilter? EmblemCastsFromGraveyardExiling { get; init; }

    /// <summary>"As this enters, you may return a [filter] you control to its owner's hand. If you do, this enters with N +1/+1 counters on it."</summary>
    public (ObjectFilter Filter, int Counters)? EntersMayReturn { get; init; }
}
