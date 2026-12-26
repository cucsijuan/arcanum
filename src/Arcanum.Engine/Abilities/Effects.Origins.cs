// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Abilities;

/// <summary>Effects carried out in <c>Game.Origins.cs</c> (zone sweeps, casting during resolution, naming and searching).</summary>
public abstract record OriginsEffect : Effect;

/// <summary>
/// "Each player shuffles their hand and graveyard into their library" / "… all cards from their hand and all
/// permanents they own into their library, then draws that many cards" (Grand Aurora): every card moves at once (one event,
/// tokens included and then gone), each library is shuffled, and with <see cref="DrawThatMany"/> each player draws as many cards
/// as they put into their library this way (tokens counted).
/// </summary>
public sealed record ShuffleIntoLibraries(Subject Who, bool Hand, bool Graveyard, bool Permanents) : OriginsEffect
{
    /// <summary>With <see cref="Permanents"/>: only the permanents matching this ("all creatures they own").</summary>
    public ObjectFilter? PermanentFilter { get; init; }

    /// <summary>
    /// "Each player who shuffled a nontoken creature into their library this way reveals cards from the top of their library until they
    /// reveal a creature card, then puts that card onto the battlefield and the rest on the bottom of their library in a random order."
    /// </summary>
    public bool RevealCreatureIfNontokenShuffled { get; init; }

    public bool DrawThatMany { get; init; }
}

/// <summary>
/// "Each player may put any number of [filter] cards from their hand onto the battlefield": each player chooses in turn order
/// (rule 101.4), then all the chosen cards enter at the same time, each under the control of the player who put it there.
/// </summary>
public sealed record EachPutsFromHand(Subject Who, ObjectFilter Filter) : OriginsEffect
{
    /// <summary>"May put a [filter] card": at most this many each (0: any number).</summary>
    public int Max { get; init; }
}

/// <summary>
/// "[Player] reveals the top N cards of their library. You may cast [filter] spells from among them without paying their mana
/// costs (up to <see cref="Casts"/>, or <see cref="MoreCasts"/> while <see cref="MoreCastsIf"/> holds). Then that player puts the
/// rest into their graveyard." The spells are cast while this resolves (rule 608.2g), so timing permissions don't matter.
/// </summary>
public sealed record RevealTopCastFree(Subject Whose, int Count, ObjectFilter Filter, int Casts) : OriginsEffect
{
    public Condition? MoreCastsIf { get; init; }

    /// <summary>The number of cards as a quantity ("the top X cards, where X is …"), instead of <see cref="Count"/>.</summary>
    public Quantity? CountFrom { get; init; }
    public int MoreCasts { get; init; }

    /// <summary>The revealed cards not cast go to their owner's graveyard (otherwise they stay on top of the library).</summary>
    public bool RestToGraveyard { get; init; }

    /// <summary>"Exile the top N cards … Then put the rest on the bottom of your library in a random order": the cards are exiled, cast from exile.</summary>
    public bool ExileRestToBottom { get; init; }

    /// <summary>"Look at the top card" rather than reveal it: only the controller sees it (the one cast is seen as it's cast).</summary>
    public bool Look { get; init; }

    /// <summary>"You may cast that card without paying its mana cost. Do this only once each turn": no cast once one was made this turn.</summary>
    public bool OncePerTurn { get; init; }
}

/// <summary>
/// "At the beginning of the next combat this turn, [effects about that creature]": a delayed ability (rule 603.7) about each object
/// <see cref="About"/> names as this resolves ("triggered" in its effects). It lapses if no combat begins before the turn ends.
/// </summary>
public sealed record AtNextCombatThisTurn(Subject? About, TriggeredAbility Ability) : OriginsEffect
{
    /// <summary>"At the beginning of the next combat": whichever turn it comes in.</summary>
    public bool AnyTurn { get; init; }

    /// <summary>"Return those cards": the delayed ability is about all the objects this names, as its batch.</summary>
    public Subject? AboutAll { get; init; }
}

/// <summary>"At end of combat, [effects]": a delayed ability (rule 603.7) that triggers at the beginning of the next end of combat step.</summary>
public sealed record AtEndOfCombatDelayed(TriggeredAbility Ability) : OriginsEffect
{
    /// <summary>"It phases out at end of combat": the permanents this names as it resolves ("triggered" in its effects), one delayed ability each.</summary>
    public Subject? About { get; init; }

    /// <summary>One delayed ability about all the objects this names as it resolves (its "batch").</summary>
    public Subject? AboutAll { get; init; }

    /// <summary>"At this turn's next end of combat": not in a later turn.</summary>
    public bool ThisTurn { get; init; }
}

/// <summary>
/// "Choose a [filter] card name. Search target opponent's graveyard, hand, and library for any number of cards with that name and
/// exile them. That player shuffles." The searcher sees the hand and library and may leave any of those cards (rule 701.19b).
/// </summary>
public sealed record NameThenExileFromAllZones(Subject Whose, ObjectFilter NameFilter) : OriginsEffect
{
    /// <summary>"[Player] reveals their hand. [This] deals N damage to that player for each card with the chosen name revealed this way", before the search.</summary>
    public int DamagePerRevealed { get; init; }

    /// <summary>"That player reveals their hand. You choose a [filter] card from it": its name is the one searched for (<see cref="NameFilter"/>: which cards).</summary>
    public bool FromRevealedHand { get; init; }

    /// <summary>
    /// "Exile a card from an opponent's graveyard. Then search its owner's graveyard, hand, and library for any number of cards with that
    /// name and exile them. That player shuffles, then draws a card for each card exiled from their hand this way." No name is chosen.
    /// </summary>
    public bool FromOpponentsGraveyardCard { get; init; }

    /// <summary>
    /// "Exile target creature or planeswalker. Search its controller's graveyard, hand, and library for any number of cards with the same
    /// name as that permanent and exile them. That player shuffles, then draws a card for each card exiled from their hand this way."
    /// </summary>
    public bool FromTargetPermanent { get; init; }

    /// <summary>
    /// "Choose target card in a graveyard … Search its owner's graveyard, hand, and library for any number of cards with the same name as that
    /// card and exile them. Then that player shuffles." The target itself is one of the cards found (no draw).
    /// </summary>
    public bool FromTargetGraveyardCard { get; init; }

    /// <summary>
    /// "Search the graveyard, hand, and library of that spell's controller for any number of cards with the same name as that spell":
    /// the target spell (countered earlier by the same effect or not); nothing else is exiled first.
    /// </summary>
    public bool FromTargetSpell { get; init; }

    /// <summary>"With the same name as the exiled card": the card this effect exiled earlier, in its owner's zones.</summary>
    public bool FromExiled { get; init; }

    /// <summary>"That player shuffles, then draws a card for each card exiled from their hand this way" (a named card or a target spell's name).</summary>
    public bool DrawForHandExiled { get; init; }

    /// <summary>"Up to four cards with that name": the most that may be exiled (all of them when null).</summary>
    public int? MaxCount { get; init; }

    /// <summary>"For all cards with the same name": every namesake in the graveyard is exiled; in the hidden hand and library the
    /// searcher may still leave some (rule 701.19b).</summary>
    public bool All { get; init; }

    /// <summary>With <see cref="FromTargetGraveyardCard"/>: "exile target card … Search that player's graveyard, hand, and library": the target is exiled first.</summary>
    public bool ExileTargetFirst { get; init; }

    /// <summary>"For as long as you control [this], you may play one of the exiled cards, and you may spend mana as though it were mana of any color to cast it."</summary>
    public bool PlayOneWhileYouControl { get; init; }
}
