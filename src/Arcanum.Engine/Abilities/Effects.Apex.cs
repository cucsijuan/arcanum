// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Abilities;

/// <summary>Effects carried out in <c>Game.Apex.cs</c> (see "Apex" in docs/card-scripts.md).</summary>
public abstract record ApexEffect : Effect;

/// <summary>"Choose a kind of counter at random that [it] doesn't have on it from among […]. Put a counter of that kind on [it]."</summary>
public sealed record AddRandomMissingCounter(IReadOnlyList<CounterKind> Kinds, Subject What) : ApexEffect;

/// <summary>"Exile any number of [permanents matching the filter]. Return those cards to the battlefield at the beginning of the next end step."</summary>
public sealed record FlickerAnyNumber(ObjectFilter Filter) : ApexEffect;

/// <summary>"Move any number of counters from among [creatures matching the filter] onto [it]": any kinds, each number chosen.</summary>
public sealed record MoveAnyCountersFromAmong(ObjectFilter From, Subject To) : ApexEffect;

/// <summary>
/// "Reveal the top N cards of your library. Choose from among them a card with [the first keyword], a card with [the next], and so on. Put one of
/// the chosen cards onto the battlefield, the other chosen cards into your hand, and the rest into your graveyard."
/// </summary>
public sealed record RevealTopChooseOneForEachKeyword(int Count, IReadOnlyList<Cards.Keyword> Keywords) : ApexEffect;

/// <summary>
/// "Put a flying counter on any creature you control if a creature card in your graveyard has flying. Repeat this process for […]": one keyword
/// counter at a time, each on a creature of the controller's choice.
/// </summary>
public sealed record KeywordCountersForGraveyard(IReadOnlyList<CounterKind> Kinds) : ApexEffect;

/// <summary>"Until your next turn, you and planeswalkers you control gain protection from that player."</summary>
public sealed record ProtectionFromPlayerUntilYourNextTurn(Subject From) : ApexEffect;

/// <summary>
/// "Return [it] to its owner's hand unless its controller has you draw a card": each controller decides in turn order; then the cards are drawn
/// and the others return at the same time.
/// </summary>
public sealed record ReturnUnlessControllerHasYouDraw(Subject What) : ApexEffect;

/// <summary>"Each opponent chooses a [filter] card in their graveyard. Put those cards onto the battlefield under your control."</summary>
public sealed record EachChoosesFromGraveyardForYou(Subject Who, ObjectFilter Filter) : ApexEffect;
