// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Abilities;

/// <summary>Effects carried out in <c>Game.Relics.cs</c>.</summary>
public abstract record RelicsEffect : Effect;

/// <summary>"[Player] reveals the top card of their library": the card is "found" for what follows; it stays where it is.</summary>
public sealed record RevealTopOf(Subject Whose) : RelicsEffect;

/// <summary>"Look at the top [card] of target player's library": only the controller sees it.</summary>
public sealed record LookAtLibraryTop(int Count, Subject Whose) : RelicsEffect;

/// <summary>"Any opponent may have [effects]. If no player does, [otherwise]": each opponent in turn order is asked until one does.</summary>
public sealed record AnyOpponentMay(string Question, IReadOnlyList<Effect> Effects, IReadOnlyList<Effect> Otherwise) : RelicsEffect;

/// <summary>"Creatures can't be blocked this turn": a rules effect for the turn (creatures that arrive later are affected too, rule 611.2c).</summary>
public sealed record CantBeBlockedThisTurn(ObjectFilter Filter) : RelicsEffect;

/// <summary>"Shuffle a card from your hand into your library" (N cards, chosen by the controller).</summary>
public sealed record ShuffleFromHand(int Count) : RelicsEffect;

/// <summary>
/// "Cast any number of [filter] spells from among cards you own outside the game without paying their mana costs": one at a time, as this
/// resolves (rule 608.2g), until the player stops.
/// </summary>
public sealed record CastFromOutsideFree(ObjectFilter Filter) : RelicsEffect;

/// <summary>"Instant and sorcery spells you control have rebound" (rule 702.88).</summary>
public sealed record SpellsHaveRebound(ObjectFilter Spells) : AbilityDefinition;
