// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Abilities;

/// <summary>Effects carried out in <c>Game.Curses.cs</c>.</summary>
public abstract record CursesEffect : Effect;

/// <summary>
/// "This creature's owner shuffles it into their library. If that player does, they reveal cards from the top of that library until a card
/// named [Name] is revealed. The player puts that card onto the battlefield and all other cards revealed this way into their graveyard."
/// </summary>
public sealed record ShuffleSelfRevealNamed(string Name) : CursesEffect;

/// <summary>"[This] gains all activated abilities of that card until end of turn" (the card <paramref name="Of"/> names, mana abilities included).</summary>
public sealed record GainActivatedAbilitiesOf(Subject Of) : CursesEffect;

/// <summary>
/// "You may cast target [card] in a graveyard this turn. When you cast it this turn, [ability]": the permission, and a delayed ability about
/// that object only.
/// </summary>
public sealed record MayCastThisTurnWhenYouDo(Subject What, TriggeredAbility WhenCast) : CursesEffect;

/// <summary>"[This] deals N damage to that player or a planeswalker that player controls": not a target; the effect's controller chooses.</summary>
public sealed record DamagePlayerOrTheirPlaneswalker(Quantity Amount, Subject Who) : CursesEffect;

/// <summary>
/// "Spells you control can't be countered by blue or black spells this turn, and creatures you control can't be the targets of blue or black
/// spells this turn": the spells it wards off.
/// </summary>
public sealed record WardYourSpellsAndCreaturesFromSpells(ObjectFilter Spells) : CursesEffect;

/// <summary>"You gain protection from the color of your choice until end of turn" (after a "chooseColor" effect: the source's chosen color).</summary>
public sealed record YouGainProtectionFromChosenColor : CursesEffect;
