// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Abilities;

/// <summary>Effects carried out in <c>Game.Voyages.cs</c>, first needed by a block about voyages, dinosaurs and lost cities (see "Voyages" in docs/card-scripts.md).</summary>
public abstract record VoyagesEffect : Effect;

/// <summary>"Reveal the top N cards of your library. For each of those cards, put that card into your hand unless any opponent pays M life. Then exile the rest."</summary>
public sealed record RevealTopIntoHandUnlessOpponentPaysLife(int Count, int Life) : VoyagesEffect;

/// <summary>"An opponent separates those cards into two piles. Put all cards from the pile of your choice onto the battlefield under your control and the rest into their owners' graveyards."</summary>
public sealed record ExiledPilesOntoBattlefield(Subject Cards) : VoyagesEffect;

/// <summary>"Each token that would be created under an opponent's control this turn is created under your control instead."</summary>
public sealed record OpponentsTokensAreYoursThisTurn : VoyagesEffect;

/// <summary>"Each opponent can't cast [filter] spells during that player's next turn."</summary>
public sealed record CantCastDuringNextTurn(ObjectFilter Spells, Subject Who) : VoyagesEffect;

/// <summary>"You may cast [filter] spells this turn as though they had flash": any number of them.</summary>
public sealed record SpellsFlashThisTurn(ObjectFilter Spells) : VoyagesEffect;

/// <summary>"[That spell] gains '…'": the permanent the spell becomes has the abilities.</summary>
public sealed record SpellGainsAbilities(Subject What, IReadOnlyList<AbilityDefinition> Abilities) : VoyagesEffect;

/// <summary>Works out an amount now for the effects that follow ("destroy them. [This] deals damage equal to their total power").</summary>
public sealed record NoteAmount(Quantity Amount) : VoyagesEffect;

/// <summary>"If two cards that share a card type are discarded this way": among the cards this spell or ability made anyone discard.</summary>
public sealed record DiscardedSharingCardType : Condition;
