// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Abilities;

/// <summary>Effects carried out in <c>Game.Monuments.cs</c>, first needed by a block about monuments, gods and deserts (see "Monuments" in docs/card-scripts.md).</summary>
public abstract record MonumentsEffect : Effect;

/// <summary>"Each opponent chooses two cards in their graveyard and exiles the rest."</summary>
public sealed record KeepGraveyardCards(Subject Who, int Count) : MonumentsEffect;

/// <summary>"Choose a card name. Until your next turn, your opponents can't cast spells with the chosen name."</summary>
public sealed record OpponentsCantCastANameUntilYourNextTurn : MonumentsEffect;

/// <summary>"Search your library and graveyard for a card named A, a card named B and a card named C. Reveal those cards, put them into your hand, then shuffle."</summary>
public sealed record SearchLibraryAndGraveyardForNames(IReadOnlyList<string> Names) : MonumentsEffect;

/// <summary>"Its controller reveals their hand and exiles all cards from it with the same name as that creature": the object as it last existed.</summary>
public sealed record RevealHandExileNamesakes(Subject Of) : MonumentsEffect;

/// <summary>
/// "Lands you control don't untap during your next untap step", "during that player's next untap step, creatures they control don't untap":
/// the permanents that match in that step, not only those there now (rule 611.2c); "those creatures don't untap" is <see cref="SkipNextUntap"/>.
/// </summary>
public sealed record DontUntapNextStep(ObjectFilter Filter, Subject Who) : MonumentsEffect;

/// <summary>"Creatures target opponent controls attack this turn if able": every creature they control in the turn's combats, not only those there now (rule 611.2c).</summary>
public sealed record CreaturesOfPlayerAttackThisTurn(Subject Who) : MonumentsEffect;

/// <summary>"You've cast another spell named [this] this game": not counting the spell itself when it was cast.</summary>
public sealed record CastAnotherSpellOfThisNameThisGame : Condition;
