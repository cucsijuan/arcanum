// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Core;

namespace Arcanum.Engine.Players;

/// <summary>Something a player can do while holding priority.</summary>
public abstract record PlayerAction;

public sealed record PassPriority : PlayerAction
{
    public static readonly PassPriority Instance = new();
}

/// <summary>Play a land (rule 305); <paramref name="Back"/>: a modal double-faced card played with its back face up (712.12).</summary>
public sealed record PlayLand(CardId Card, bool Back = false) : PlayerAction;

/// <summary>
/// Cast a spell (as the card's Adventure when <paramref name="Adventure"/>; a modal double-faced card's back face when <paramref name="Back"/>,
/// rule 712.11b). Mana is paid through a payment decision (auto-pay suggested).
/// </summary>
public sealed record CastSpell(CardId Card, bool Adventure = false, int? Half = null, bool Back = false) : PlayerAction;

/// <summary>
/// Activate a mana ability, e.g. tap a land for mana (rule 605). Mana abilities don't use the stack;
/// the mana floats in the pool until spent or until the step ends.
/// </summary>
/// <summary>Activate the <paramref name="Index"/>-th activated ability of a permanent (rule 602).</summary>
public sealed record ActivateAbility(CardId Source, int Index) : PlayerAction;

/// <summary>
/// Turn a face-down permanent face up, a special action: paying its morph cost (rule 702.37e) or, with <paramref name="ForManaCost"/>,
/// a manifested creature card's mana cost (rule 701.40b).
/// </summary>
public sealed record TurnFaceUp(CardId Card, bool ForManaCost = false) : PlayerAction;

/// <summary>Unlock a locked door of a Room you control (0 the left door, 1 the right), a special action paying that door's mana cost (rules 709.5, 116.2m).</summary>
public sealed record UnlockDoor(CardId Card, int Door) : PlayerAction;

/// <summary>
/// Pay the cost a permanent names to ignore its "players can't search libraries" until end of turn (a special action any time the player has
/// priority, rule 116.2).
/// </summary>
public sealed record IgnoreSearchBan(CardId Card) : PlayerAction;

/// <summary>
/// Pay the cost of a delayed ability about you ("you get another poison counter at the beginning of your next upkeep unless you pay {2} before
/// that step") to remove it: a special action any time you have priority. Source is the object that created it.
/// </summary>
public sealed record PayToAvoidDelayedTrigger(CardId Source) : PlayerAction;

/// <summary>"You may pay {W} to end this effect": end a licid's Aura effect (a special action any time you have priority).</summary>
public sealed record EndLicidEffect(CardId Card) : PlayerAction;

/// <summary>Pay {3} and put your companion from outside the game into your hand (a special action, rules 702.139a, 116.2g).</summary>
public sealed record PutCompanionIntoHand(CardId Card) : PlayerAction;

/// <summary>
/// Repeat the loop the player has just gone through twice (a shortcut, rule 732.2): they are asked how many times, and the other players
/// whether they respond. <paramref name="Source"/> is what the round begins with, <paramref name="Ability"/> the index of its activated ability (null: a spell, a land).
/// </summary>
public sealed record RepeatLoop(CardId Source, int? Ability = null) : PlayerAction
{
    /// <summary>The loop goes on by the player saying yes to abilities that trigger, without an action of theirs.</summary>
    public bool Passing { get; init; }
}

public sealed record ActivateManaAbility(CardId Source, Mana.ManaType Type, int Option = 0) : PlayerAction
{
    /// <summary>"Add N mana in any combination of …": N (which mana is asked as it's activated; <see cref="Type"/> is only its first type). 0 for others.</summary>
    public int AnyCombination { get; init; }

    /// <summary>"Add one mana of each …": the symbols of all it adds at once. Null for others.</summary>
    public string? AllOf { get; init; }
}
