// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Abilities;

/// <summary>Effects carried out in <c>Game.Shards.cs</c>, first needed by a block of five three-colored worlds (see "Shards" in docs/card-scripts.md).</summary>
public abstract record ShardsEffect : Effect;

/// <summary>"Creatures other than [it] can't attack this turn": no other creature can, those that enter later included; none at all once it's gone.</summary>
public sealed record OnlyMayAttackThisTurn(Subject What) : ShardsEffect;

/// <summary>"If [matching permanents] would enter under an opponent's control this turn, they enter under your control instead."</summary>
public sealed record EnterUnderYourControlThisTurn(ObjectFilter Filter) : ShardsEffect;

/// <summary>"Reveal the top N cards of your library", which stay there: the cards are the ones "found" for the effects that follow.</summary>
public sealed record RevealTopCards(Quantity Count) : ShardsEffect;

/// <summary>
/// "Choose N permanents you control. For each of those permanents, you may search your library for a card with the same name as that permanent.
/// Put those cards onto the battlefield": one search, all of them entering at the same time.
/// </summary>
public sealed record SearchNamesakesOfChosen(int Count, bool Tapped) : ShardsEffect;

/// <summary>
/// "Exile the top N cards of your library. An opponent separates those cards into two piles. You may play lands and cast spells from one of
/// those piles without paying their mana costs", in any order as this resolves; the cards not played stay exiled.
/// </summary>
public sealed record ExilePilesPlayOne(int Count) : ShardsEffect;

/// <summary>"If [the player this is about] cast a [matching] spell this turn".</summary>
public sealed record TriggeredPlayerCastSpellThisTurn(ObjectFilter Filter) : Condition;
