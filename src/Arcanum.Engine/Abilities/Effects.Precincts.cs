// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Abilities;

/// <summary>Effects carried out in <c>Game.Precincts.cs</c> (see "Precincts" in docs/card-scripts.md).</summary>
public abstract record PrecinctsEffect : Effect;

/// <summary>
/// "Flip a coin for each [filter]. [Do this to] each one whose coin comes up tails": nobody calls the flips, so nobody wins or loses them
/// (rule 705.3). Each list of effects happens once, with the permanents of that result as "found".
/// </summary>
public sealed record FlipCoinForEach(ObjectFilter Filter, IReadOnlyList<Effect> Heads, IReadOnlyList<Effect> Tails) : PrecinctsEffect;

/// <summary>"Flip a coin until you lose a flip": the flips won are the "coinFlipsWon" quantity.</summary>
public sealed record FlipUntilYouLose : PrecinctsEffect;

/// <summary>
/// "An opponent chooses [N] of them. Leave the chosen cards in your graveyard and put the rest into your hand": the opponent is one of the
/// controller's choice; with fewer cards than that, all of them stay.
/// </summary>
public sealed record OpponentLeavesInGraveyard(int Count, Subject Of) : PrecinctsEffect;

/// <summary>
/// "Exile that card instead of putting it into your graveyard as it resolves. If you do, return it to your hand at the beginning of the next
/// end step": the spell the trigger is about.
/// </summary>
public sealed record ExileOnResolutionThenToHand : PrecinctsEffect;

/// <summary>
/// "Choose a [filter] card in your graveyard, then do the same for [the other filters]. Return those cards to the battlefield": one card for each
/// filter that has one, all entering together.
/// </summary>
public sealed record ReturnOneOfEachToBattlefield(IReadOnlyList<ObjectFilter> Filters) : PrecinctsEffect;

/// <summary>"You choose which creatures attack this turn."</summary>
public sealed record YouChooseAttackersThisTurn : PrecinctsEffect;

/// <summary>
/// "Reveal the top [N] cards of your library. An opponent chooses one of them. Put that card into your hand and exile the other[s] with a
/// [kind] counter on [them]": the opponent is one of the controller's choice.
/// </summary>
public sealed record RevealTopOpponentChoosesToHand(int Count, CounterKind RestCounter) : PrecinctsEffect;

/// <summary>"Put a card you own [matching the filter] from exile into your hand": one of the controller's choice.</summary>
public sealed record PutExiledIntoHand(ObjectFilter Filter) : PrecinctsEffect;

/// <summary>"That player reveals their hand. If a card with the chosen name is revealed this way, [effects]."</summary>
public sealed record RevealHandForChosenName(Subject Who, IReadOnlyList<Effect> Effects) : PrecinctsEffect;

/// <summary>"If this spell's spectacle cost was paid" (rule 702.137), for the spell and the permanent it becomes.</summary>
public sealed record SpectacleCostWasPaid : Condition;

/// <summary>"As long as you've surveilled this turn".</summary>
public sealed record SurveilledThisTurn : Condition;

/// <summary>"If it entered from your library or was cast from your library."</summary>
public sealed record EnteredOrCastFromLibrary : Condition;
