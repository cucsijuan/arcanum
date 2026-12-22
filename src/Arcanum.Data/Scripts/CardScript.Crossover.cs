// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Engine.Abilities;

namespace Arcanum.Data.Scripts;

/// <summary>Vocabulary for the effects in <see cref="CrossoverEffect"/>.</summary>
public static partial class CardScriptParser
{
    /// <summary>
    /// { "untilYourNextTurnWhenever": { "trigger": "permanentBecomesTapped", "filter": f, "effects": [...], "text": "…" } }.
    /// Null when the effect isn't one of these.
    /// </summary>
    private static Effect? ParseCrossoverEffect(JsonElement e)
    {
        if (e.TryGetProperty("untilYourNextTurnWhenever", out var uynt))
            return new UntilYourNextTurnWhenever(Parse("{\"abilities\":[" + uynt.GetRawText() + "]}").Abilities.OfType<TriggeredAbility>().Single());
        if (e.TryGetProperty("opponentsBlockWithOneThisCombat", out _)) return new OpponentsBlockWithOneThisCombat();
        if (e.TryGetProperty("opponentsBlockThisTurnYouChoose", out _)) return new OpponentsBlockThisTurnYouChoose();
        if (e.TryGetProperty("nextInstantSorceryFromHandToHand", out _)) return new NextInstantSorceryFromHandToHand();
        return null;
    }
}
