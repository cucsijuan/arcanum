// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Cards;

namespace Arcanum.Engine.Abilities;

/// <summary>Effects carried out in <c>Game.Angels.cs</c>, first needed by a set of angels and paired creatures (see "Angels" in docs/card-scripts.md).</summary>
public abstract record AngelsEffect : Effect;

/// <summary>
/// "You may attach to [creature] any number of Auras on the battlefield and you may put onto the battlefield attached to it any number of Aura
/// cards that could enchant it from your graveyard and/or hand."
/// </summary>
public sealed record GatherAuras(Subject Host) : AngelsEffect;

/// <summary>"Each player exiles N permanents they control and/or cards from their hand": all of them at the same time.</summary>
public sealed record EachPlayerExilesPermanentsOrHand(Quantity Count) : AngelsEffect;

/// <summary>
/// "Choose an order for artifacts, creatures, and lands. Each player sacrifices one permanent of the first type, two of the second type, then
/// three of the third type."
/// </summary>
public sealed record SacrificeTypesInChosenOrder(IReadOnlyList<CardType> Types) : AngelsEffect;

/// <summary>"[Player] chooses a permanent they control at random and sacrifices it. If a nonland permanent is sacrificed this way, repeat this process."</summary>
public sealed record SacrificeAtRandomUntilLand(Subject Who) : AngelsEffect;

/// <summary>"Exile the top card of your library. If it's a permanent card, you may put it onto the battlefield. If you do, repeat this process."</summary>
public sealed record ExileTopPutPermanentRepeat : AngelsEffect;

/// <summary>"Until the end of your next turn, [creature] attacks [player] each combat if able": a requirement to attack that player (rule 508.1d).</summary>
public sealed record AttacksPlayerUntilEndOfYourNextTurn(Subject What, Subject Player) : AngelsEffect;

/// <summary>"This creature is paired with a creature with [keyword]" (soulbond's pairs, rule 702.95).</summary>
public sealed record PairedWithKeyword(Keyword Keyword) : Condition;
