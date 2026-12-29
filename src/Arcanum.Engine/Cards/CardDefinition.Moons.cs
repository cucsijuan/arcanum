// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;

namespace Arcanum.Engine.Cards;

public sealed partial record CardDefinition
{
    /// <summary>"If it's neither day nor night, it becomes day as this creature enters."</summary>
    public bool BecomesDayAsItEnters { get; init; }

    /// <summary>"Creatures enchanted player controls enter tapped."</summary>
    public bool EnchantedPlayersCreaturesEnterTapped { get; init; }

    /// <summary>An emblem with "Untap all permanents you control during each opponent's untap step. You draw a card during each opponent's draw step."</summary>
    public bool UntapsYoursAndDrawsInOpponentsTurns { get; init; }

    /// <summary>What madness costs besides mana ("Madness—{2}{B}, Pay 8 life").</summary>
    public ExtraCost? MadnessExtra { get; init; }

    /// <summary>"As this enters, note your life total."</summary>
    public bool NotesLifeAsItEnters { get; init; }

    /// <summary>"If a spell would deal damage to you or another permanent you control, prevent that damage."</summary>
    public bool PreventsSpellDamageToYouAndOtherPermanents { get; init; }

    /// <summary>"If a spell would deal damage to an opponent or a permanent an opponent controls, it deals that much damage plus N instead."</summary>
    public int? SpellDamageToOpponentsPlus { get; init; }

    /// <summary>"If a creature an opponent controls would die, exile it instead" (among the cards exiled with this).</summary>
    public bool ExilesOpponentsDying { get; init; }

    /// <summary>With "you may cast … exiled with this": without paying its mana cost.</summary>
    public bool CastExiledWithThisFree { get; init; }

    /// <summary>With "you may play … exiled with this": one land or spell each turn in all.</summary>
    public bool CastExiledWithThisOncePerTurn { get; init; }

    /// <summary>"If your life total would be reduced to 0 or less, instead transform this and your life total becomes N. Then if it didn't transform this way, you lose the game."</summary>
    public int? ZeroLifeTransformsInto { get; init; }

    /// <summary>"You may play lands and cast spells from among cards you own in exile with [kind] counters on them."</summary>
    public CounterKind? PlaysOwnExiledWithCounterKind { get; init; }

    /// <summary>"[Others] enter with an additional counter if …": the counters come only while this holds.</summary>
    public Condition? OthersEnterWithCountersIf { get; init; }

    /// <summary>"As an additional cost to cast this spell, you may exile any number of [filter] cards from your graveyard. This spell costs {N} less for each."</summary>
    public ExileAnyFromGraveyard? CastExileGraveyardAny { get; init; }

    /// <summary>"If damage would be dealt to this while it has a +1/+1 counter on it, prevent that damage and remove that many +1/+1 counters": what triggers when any are.</summary>
    public TriggeredAbility? PreventsDamageToSelfRemovingCounters { get; init; }
}

/// <summary>The cards that may be exiled from the graveyard as a spell is cast, and how much less it costs for each.</summary>
public sealed record ExileAnyFromGraveyard(ObjectFilter Filter, int ReducesEach);
