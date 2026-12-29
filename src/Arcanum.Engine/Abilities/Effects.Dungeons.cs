// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Abilities;

/// <summary>Effects carried out in <c>Game.Dungeons.cs</c>: dungeons and dice (see "Dungeons and dice" in docs/card-scripts.md).</summary>
public abstract record DungeonsEffect : Effect;

/// <summary>"Venture into the dungeon" (rule 701.49).</summary>
public sealed record VentureIntoDungeon : DungeonsEffect;

/// <summary>
/// "You may play them" (no duration): the cards exiled this way are played while this resolves, their costs paid, timing by card type ignored
/// (rule 608.2g). A land needs its player's turn and a land play left (305.2, 305.3).
/// </summary>
public sealed record PlayExiledNow : DungeonsEffect;

/// <summary>"You may play a card you own from outside the game this turn": one land play or spell, with its normal timing and costs.</summary>
public sealed record PlayOneFromOutsideThisTurn : DungeonsEffect;

/// <summary>
/// "Until end of turn, that player can't cast spells, you may look at the top card of their library any time, you may play the top card of their
/// library, and you may spend mana as though it were mana of any color to cast spells this way."
/// </summary>
public sealed record LockAndPlayLibraryTop(Subject Who) : DungeonsEffect;

/// <summary>"Exchange your hand and library, then shuffle": the cards change places all at once; none is drawn (rule 701.12).</summary>
public sealed record ExchangeHandAndLibrary : DungeonsEffect;

/// <summary>"Return half the creatures they control to their owner's hand, rounded up": the effect's controller chooses which.</summary>
public sealed record BounceHalfCreaturesOf(Subject Whose) : DungeonsEffect;

/// <summary>
/// "Each player rolls a d20. If one or more opponents had the highest result, this creature can't attack those players or planeswalkers they
/// control this combat."
/// </summary>
public sealed record EachRollsCantAttackHighest(int Sides) : DungeonsEffect;

/// <summary>"For each opponent, …": carried out for each in turn order, that opponent being "that player" (the triggering player), each time afresh.</summary>
public sealed record ForEachOpponent(IReadOnlyList<Effect> Effects) : DungeonsEffect;

/// <summary>
/// "Roll a d20" (rule 706), with what each result does. The result (the total of several dice, with <see cref="Add"/>) is "rolled".
/// </summary>
public sealed record RollDie(int Sides) : DungeonsEffect
{
    /// <summary>"Roll two d8": how many dice (1 when null).</summary>
    public Quantity? Count { get; init; }

    /// <summary>"… and ignore the lower roll": how many of the lowest rolls are ignored.</summary>
    public int IgnoreLowest { get; init; }

    /// <summary>"… and add the number of cards in your hand" (rule 706.2).</summary>
    public Quantity? Add { get; init; }

    /// <summary>"… and subtract the number of cards in your hand."</summary>
    public Quantity? Subtract { get; init; }

    /// <summary>"… and choose one result": the controller's choice is "rolled", and the other die's result "otherRolled".</summary>
    public bool ChooseOne { get; init; }

    /// <summary>The results table (rule 706.3): what each range of results does.</summary>
    public IReadOnlyList<DieRow> Table { get; init; } = Array.Empty<DieRow>();
}

/// <summary>A row of a results table: results from <paramref name="Min"/> to <paramref name="Max"/>, both included.</summary>
public sealed record DieRow(int Min, int Max, IReadOnlyList<Effect> Effects)
{
    /// <summary>"You may roll again": the whole instruction is followed once more if the player wants.</summary>
    public bool MayRollAgain { get; init; }
}

/// <summary>"If you've completed a dungeon" (rule 309.7), or the one named <paramref name="Name"/>.</summary>
public sealed record CompletedDungeon(string? Name) : Condition;
