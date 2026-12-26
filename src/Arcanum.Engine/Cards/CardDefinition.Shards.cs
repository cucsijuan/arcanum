// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;

namespace Arcanum.Engine.Cards;

public sealed partial record CardDefinition
{
    /// <summary>"If you would lose the game, instead [effects]" (a replacement effect, rule 614): not for conceding, nor when an opponent wins the game.</summary>
    public IReadOnlyList<Effect>? LoseGameInstead { get; init; }

    /// <summary>"As this enters, you may reveal any number of other [filter] cards from your hand. It enters with a +1/+1 counter on it for each card revealed this way."</summary>
    public ObjectFilter? EntersRevealingForCounters { get; init; }
}
