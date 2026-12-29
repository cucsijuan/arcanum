// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Engine.Abilities;

namespace Arcanum.Data.Scripts;

/// <summary>Vocabulary for the effects in <see cref="VoyagesEffect"/> (see "Voyages" in docs/card-scripts.md).</summary>
public static partial class CardScriptParser
{
    /// <summary>Null when the effect isn't one of these.</summary>
    private static Effect? ParseVoyagesEffect(JsonElement e)
    {
        if (e.TryGetProperty("revealTopIntoHandUnlessOpponentPaysLife", out var rtu)) return new RevealTopIntoHandUnlessOpponentPaysLife(rtu.GetInt32(), e.GetProperty("life").GetInt32());
        if (e.TryGetProperty("exiledPilesOntoBattlefield", out var epb)) return new ExiledPilesOntoBattlefield(ParseSubject(epb));
        if (Bool(e, "opponentsTokensAreYoursThisTurn")) return new OpponentsTokensAreYoursThisTurn();
        if (e.TryGetProperty("cantCastDuringNextTurn", out var ccn))
            return new CantCastDuringNextTurn(ParseFilter(ccn, ControllerFilter.Any), e.TryGetProperty("who", out var ccw) ? ParseSubject(ccw) : Subject.You);
        if (e.TryGetProperty("spellsFlashThisTurn", out var sft)) return new SpellsFlashThisTurn(ParseFilter(sft, ControllerFilter.Any));
        if (e.TryGetProperty("spellGainsAbilities", out var sga)) return new SpellGainsAbilities(ParseSubject(sga), Parse("{\"abilities\":" + e.GetProperty("abilities").GetRawText() + "}").Abilities!);
        if (e.TryGetProperty("noteAmount", out var noa)) return new NoteAmount(ParseQuantity(noa));
        return null;
    }
}
