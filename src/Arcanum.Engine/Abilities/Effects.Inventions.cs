// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Abilities;

/// <summary>Effects carried out in <c>Game.Inventions.cs</c>, first needed by a block about inventors and vehicles (see "Inventions" in docs/card-scripts.md).</summary>
public abstract record InventionsEffect : Effect;

/// <summary>"Choose a counter on target permanent or player. Give that permanent or player another counter of that kind."</summary>
public sealed record AnotherCounterOfChosenKind(Subject What) : InventionsEffect;

/// <summary>"You may move any number of [kind] counters from [one permanent] onto [another]": the controller chooses how many, zero included.</summary>
public sealed record MoveAnyNumberOfCounters(Subject From, Subject To, CounterKind Kind = CounterKind.PlusOnePlusOne) : InventionsEffect;

/// <summary>
/// "Exile any number of cards from your hand face down. Put that many cards from the top of your library into your hand. Then look at the
/// exiled cards and put them on top of your library in any order."
/// </summary>
public sealed record ExchangeHandCardsWithLibraryTop : InventionsEffect;

/// <summary>
/// "[An opponent] may choose one of the exiled cards and put it onto the battlefield under their control. Put the rest onto the battlefield
/// under your control": the cards exiled this way.
/// </summary>
public sealed record OpponentMayTakeOneOfExiled(Subject Opponent) : InventionsEffect;

/// <summary>"You may play that card until end of turn": the cards exiled this way.</summary>
public sealed record PlayExiledThisTurn : InventionsEffect;

/// <summary>"Pay {E}{E}. If you can't, [effects]": not a choice; it's paid whenever there is enough.</summary>
public sealed record PayEnergyOrElse(int Amount, IReadOnlyList<Effect> Else) : InventionsEffect;

/// <summary>"If this attacked or blocked this combat".</summary>
public sealed record SourceAttackedOrBlockedThisCombat : Condition;
