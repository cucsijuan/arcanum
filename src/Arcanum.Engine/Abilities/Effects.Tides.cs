// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Abilities;

/// <summary>Effects carried out in <c>Game.Tides.cs</c>, first needed by a block of awakened lands and colorless creatures (see "Tides" in docs/card-scripts.md).</summary>
public abstract record TidesEffect : Effect;

/// <summary>"That creature's owner can't cast spells with the same name as that creature until your next turn."</summary>
public sealed record OwnerCantCastSameName(Subject What) : TidesEffect;

/// <summary>"Reveal your hand."</summary>
public sealed record RevealYourHand : TidesEffect;

/// <summary>"If you or a teammate has cast another spell this turn" (surge, rule 702.117a).</summary>
public sealed record CastAnotherSpellThisTurn : Condition;

/// <summary>"If you own a card named [name] in exile, in your hand, in your graveyard, and on the battlefield."</summary>
public sealed record OwnNamedInEachZone(string Name) : Condition;
