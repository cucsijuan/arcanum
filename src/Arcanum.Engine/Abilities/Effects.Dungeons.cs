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
