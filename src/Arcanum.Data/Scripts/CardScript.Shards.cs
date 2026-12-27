// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Engine.Abilities;

namespace Arcanum.Data.Scripts;

/// <summary>Vocabulary for the effects in <see cref="ShardsEffect"/> (see "Shards" in docs/card-scripts.md).</summary>
public static partial class CardScriptParser
{
    /// <summary>Null when the effect isn't one of these.</summary>
    private static Effect? ParseShardsEffect(JsonElement e)
    {
        if (e.TryGetProperty("onlyMayAttackThisTurn", out var oma)) return new OnlyMayAttackThisTurn(ParseSubject(oma));
        if (e.TryGetProperty("enterUnderYourControlThisTurn", out var euy)) return new EnterUnderYourControlThisTurn(ParseFilter(euy, ControllerFilter.Any));
        if (e.TryGetProperty("revealTopCards", out var rtc)) return new RevealTopCards(ParseQuantity(rtc));
        if (e.TryGetProperty("searchNamesakesOfChosen", out var snc)) return new SearchNamesakesOfChosen(snc.GetInt32(), Bool(e, "tapped"));
        if (e.TryGetProperty("exilePilesPlayOne", out var epp)) return new ExilePilesPlayOne(epp.GetInt32());
        return null;
    }
}
