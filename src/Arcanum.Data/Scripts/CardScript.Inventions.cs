// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Engine.Abilities;

namespace Arcanum.Data.Scripts;

/// <summary>Vocabulary for the effects in <see cref="InventionsEffect"/> (see "Inventions" in docs/card-scripts.md).</summary>
public static partial class CardScriptParser
{
    /// <summary>Null when the effect isn't one of these.</summary>
    private static Effect? ParseInventionsEffect(JsonElement e)
    {
        if (e.TryGetProperty("anotherCounterOfChosenKind", out var acc)) return new AnotherCounterOfChosenKind(ParseSubject(acc));
        if (e.TryGetProperty("moveAnyNumberOfCounters", out var mac))
            return new MoveAnyNumberOfCounters(ParseSubject(mac.GetProperty("from")), ParseSubject(mac.GetProperty("to")),
                ParseCounterKind(e.TryGetProperty("kind", out var mak) ? mak.GetString() : null));
        if (Bool(e, "exchangeHandCardsWithLibraryTop")) return new ExchangeHandCardsWithLibraryTop();
        if (e.TryGetProperty("opponentMayTakeOneOfExiled", out var omt)) return new OpponentMayTakeOneOfExiled(ParseSubject(omt));
        if (Bool(e, "playExiledThisTurn")) return new PlayExiledThisTurn();
        if (e.TryGetProperty("payEnergyOrElse", out var peo)) return new PayEnergyOrElse(peo.GetInt32(), EffectList(e.GetProperty("else")));
        return null;
    }
}
