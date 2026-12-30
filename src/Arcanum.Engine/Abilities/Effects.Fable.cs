// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Abilities;

/// <summary>Effects applied in <c>Game.Fable.cs</c>.</summary>
public abstract record FableEffect : Effect;

/// <summary>"[Player] reveals their hand. You choose a [filter] card from that player's graveyard or hand and exile it. You may cast that card for as long
/// as it remains exiled, and you may spend mana as though it were mana of any color to cast that spell."</summary>
public sealed record ExileChosenFromHandOrGraveyard(Subject Who, ObjectFilter Filter) : FableEffect
{
    /// <summary>The card is only exiled: it can't be cast.</summary>
    public bool NoCasting { get; init; }
}

/// <summary>"You can cast only N more spells this turn."</summary>
public sealed record OnlyMoreSpellsThisTurn(int Count) : FableEffect;

/// <summary>"Players can't cast [filter] spells until the end of your next turn."</summary>
public sealed record SpellsForbiddenUntilEndOfYourNextTurn(ObjectFilter Spells) : FableEffect;

/// <summary>"The next time [creature] adapts this turn, it adapts as though it had no +1/+1 counters on it."</summary>
public sealed record NextAdaptAsWithoutCounters(Subject What) : FableEffect;

/// <summary>"At least N mana of the same color was spent to cast it" (colorless isn't a color).</summary>
public sealed record SameColorSpentToCast(int Count) : Condition;
