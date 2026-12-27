// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;

namespace Arcanum.Engine.Cards;

public sealed partial record CardDefinition
{
    /// <summary>"Players can't untap more than N permanents during their untap steps" (0: no such limit).</summary>
    public int UntapAtMost { get; init; }

    /// <summary>With <see cref="UntapAtMost"/>: "as long as this is untapped", which is looked at as the step's permanents are determined (rule 502.3).</summary>
    public bool UntapAtMostWhileUntapped { get; init; }

    /// <summary>"Your opponents can't untap more than N permanents during their untap steps" (a permanent's or an emblem's; 0: no such limit).</summary>
    public int OpponentsUntapAtMost { get; init; }

    /// <summary>"Your maximum hand size is equal to [quantity]".</summary>
    public Quantity? YourMaximumHandSizeFrom { get; init; }

    /// <summary>With <see cref="PlusOneCountersPlusOneOn"/> and <see cref="CountersPlusOneAnyKind"/>: "if one or more counters would be put on …", whoever puts them.</summary>
    public bool CountersPlusOneByAnyone { get; init; }

    /// <summary>"If you would get one or more counters, you get that many plus one of each of those kinds of counters instead."</summary>
    public bool YourPlayerCountersPlusOne { get; init; }
}
