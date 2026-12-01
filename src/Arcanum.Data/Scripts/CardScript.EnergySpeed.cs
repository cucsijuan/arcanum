// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Engine.Abilities;

namespace Arcanum.Data.Scripts;

/// <summary>Script vocabulary for energy counters ({E}) and speed (start your engines!, max speed).</summary>
public static partial class CardScriptParser
{
    /// <summary>An exhaust ability: <c>"exhaust": true</c>, or its text starts with "Exhaust —".</summary>
    private static bool IsExhaust(JsonElement a) =>
        (a.TryGetProperty("exhaust", out var x) && x.ValueKind == JsonValueKind.True)
        || (a.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String && t.GetString()!.StartsWith("Exhaust —", StringComparison.Ordinal));

    private static Effect? ParseEnergySpeedEffect(JsonElement e)
    {
        if (e.TryGetProperty("copyNextExhaustThisTurn", out var cne) && cne.ValueKind == JsonValueKind.True) return new CopyNextExhaustThisTurn();
        // { "getEnergy": 2 } or { "getEnergy": quantity }: "you get {E}{E}" / "you get an amount of {E} equal to …".
        if (e.TryGetProperty("getEnergy", out var ge)) return new GetEnergy(ParseQuantity(ge));
        // { "becomeSaddled": subject }: "that Mount becomes saddled until end of turn".
        if (e.TryGetProperty("becomeSaddled", out var bsd)) return new BecomeSaddled { Who = ParseSubject(bsd) };
        if (e.TryGetProperty("doublePlayerCounters", out var dpc)) return new DoublePlayerCounters(ParseSubject(dpc));
        if (e.TryGetProperty("increaseSpeed", out var inc) && inc.ValueKind == JsonValueKind.True) return new IncreaseSpeed();
        // { "reduceSpeedIfFastest": subject }: reduce that player's speed by 1 if it's greater than each other player's, not below 1.
        if (e.TryGetProperty("reduceSpeedIfFastest", out var rs)) return new ReduceSpeedIfFastest(ParseSubject(rs));
        return null;
    }
}
