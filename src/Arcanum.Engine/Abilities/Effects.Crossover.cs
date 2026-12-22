// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Abilities;

/// <summary>
/// Effects carried out in <c>Game.Crossover.cs</c>, first needed by a dinosaur crossover bonus sheet: exploit and delayed
/// triggered abilities that last until your next turn.
/// </summary>
public abstract record CrossoverEffect : Effect;

/// <summary>Exploit's trigger (rule 702.110a): "you may sacrifice a creature". The sacrifice makes the source "exploit" that creature.</summary>
public sealed record ExploitSacrifice : CrossoverEffect;

/// <summary>"Until your next turn, whenever [event], [effects]": a delayed triggered ability that ends as its controller's next turn begins.</summary>
public sealed record UntilYourNextTurnWhenever(TriggeredAbility Ability) : CrossoverEffect;

/// <summary>"Each opponent can't block with more than one creature this combat."</summary>
public sealed record OpponentsBlockWithOneThisCombat : CrossoverEffect;

/// <summary>"Creatures your opponents control block this turn if able, and you choose how those creatures block" (rule 509.1a, 509.1c).</summary>
public sealed record OpponentsBlockThisTurnYouChoose : CrossoverEffect;

/// <summary>"The next time you cast an instant or sorcery spell from your hand this turn, put that card into your hand instead of into your graveyard as it resolves."</summary>
public sealed record NextInstantSorceryFromHandToHand : CrossoverEffect;
