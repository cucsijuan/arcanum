// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;

namespace Arcanum.Engine.Cards;

public sealed partial record CardDefinition
{
    /// <summary>"Your opponents can't cast spells with even mana values."</summary>
    public bool OpponentsCantCastEvenManaValues { get; init; }

    /// <summary>"Your opponents can't block with creatures with [filter]."</summary>
    public ObjectFilter? OpponentsCantBlockWith { get; init; }

    /// <summary>"As this enters, you may [pay a cost]. If you do, it enters with N +1/+1 counters on it."</summary>
    public EntersMayPay? EntersMayPay { get; init; }
}

/// <summary>What may be paid as a permanent enters, the question asked and the +1/+1 counters it enters with.</summary>
public sealed record EntersMayPay(ExtraCost Cost, int Counters, string Question);
