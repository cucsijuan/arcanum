// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Cards;

public sealed partial record CardDefinition
{

    /// <summary>"Creatures you control can boast twice during each of your turns rather than once."</summary>
    public bool YourCreaturesBoastTwice { get; init; }

    /// <summary>"Foretelling cards from your hand costs {N} less."</summary>
    public int ForetellReduction { get; init; }

    /// <summary>"Foretelling cards from your hand … can be done on any player's turn."</summary>
    public bool ForetellOnAnyTurn { get; init; }

    /// <summary>"Each nonland card in your hand without foretell has foretell. Its foretell cost is equal to its mana cost reduced by {N}" (0: no).</summary>
    public int HandCardsHaveForetell { get; init; }

    /// <summary>"If a [filter] source you control would deal damage to a permanent or player, it deals double that damage instead."</summary>
    public Abilities.ObjectFilter? DoublesDamageOf { get; init; }

    /// <summary>"If an opponent would put one or more counters on a permanent or player, they put half that many of each of those kinds instead, rounded down."</summary>
    public bool HalvesCountersOpponentsPut { get; init; }

    /// <summary>"Nonland permanent cards in graveyards and libraries can't enter the battlefield."</summary>
    public bool NonlandPermanentCardsInGraveyardsAndLibrariesCantEnter { get; init; }

    /// <summary>"[Filter] your opponents control enter tapped."</summary>
    public Abilities.ObjectFilter? OpponentsPermanentsEnterTapped { get; init; }

    /// <summary>"If a source an opponent controls would deal damage to you or a permanent you control, prevent N of that damage."</summary>
    public int PreventsFromEachOpponentSource { get; init; }

    /// <summary>"If a nontoken creature an opponent controls would die, exile that card with a [kind] counter on it instead."</summary>
    public Abilities.CounterKind? OpponentsNontokenCreaturesExiledWithCounter { get; init; }

    /// <summary>"You may cast spells from among cards in exile your opponents own with [kind] counters on them, and you may spend mana from snow sources as though it were mana of any color to cast those spells."</summary>
    public Abilities.CounterKind? CastOpponentsExiledWithCounterSnow { get; init; }

    /// <summary>"You may pay [cost] rather than pay the mana cost for [filter] spells you cast."</summary>
    public (Abilities.ObjectFilter Spells, Mana.ManaCost Cost)? SpellsAlternativeCost { get; init; }

    /// <summary><see cref="GraveyardAlternativeCost"/> can be used only while this holds.</summary>
    public Abilities.Condition? GraveyardAlternativeCostIf { get; init; }

    /// <summary>A spell cast for <see cref="GraveyardAlternativeCost"/> is exiled instead of being put into a graveyard.</summary>
    public bool GraveyardAlternativeCostExile { get; init; }

    /// <summary>The copy, if it's a creature, enters with this many additional +1/+1 counters.</summary>
    public int EntersAsCopyCreatureCounters { get; init; }

    /// <summary>Keywords the copy also has if it's a creature.</summary>
    public IReadOnlyList<string>? EntersAsCopyCreatureKeywords { get; init; }

    /// <summary>"Except it's snow in addition to its other types."</summary>
    public bool EntersAsCopySnow { get; init; }

    /// <summary>"As this enters, you get an emblem with 'You may play cards exiled with this, and you may spend mana as though it were mana of any color to cast those spells.'"</summary>
    public (string Name, string Text)? EntersEmblem { get; init; }

    /// <summary>"The first card you foretell each turn costs {0} to foretell."</summary>
    public bool FirstForetellEachTurnFree { get; init; }
}
