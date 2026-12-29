// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Engine.Abilities;

namespace Arcanum.Data.Scripts;

/// <summary>Vocabulary for the effects in <see cref="MonumentsEffect"/> (see "Monuments" in docs/card-scripts.md).</summary>
public static partial class CardScriptParser
{
    /// <summary>Null when the effect isn't one of these.</summary>
    private static Effect? ParseMonumentsEffect(JsonElement e)
    {
        if (e.TryGetProperty("keepGraveyardCards", out var kgc)) return new KeepGraveyardCards(e.TryGetProperty("who", out var kgw) ? ParseSubject(kgw) : Subject.You, kgc.GetInt32());
        if (Bool(e, "opponentsCantCastANameUntilYourNextTurn")) return new OpponentsCantCastANameUntilYourNextTurn();
        if (e.TryGetProperty("searchLibraryAndGraveyardForNames", out var sln))
            return new SearchLibraryAndGraveyardForNames(sln.EnumerateArray().Select(n => n.GetString()!).ToList());
        if (e.TryGetProperty("revealHandExileNamesakes", out var rhn)) return new RevealHandExileNamesakes(ParseSubject(rhn));
        if (e.TryGetProperty("creaturesOfPlayerAttackThisTurn", out var cpa)) return new CreaturesOfPlayerAttackThisTurn(ParseSubject(cpa));
        if (e.TryGetProperty("dontUntapNextStep", out var dun))
            return new DontUntapNextStep(ParseFilter(dun, ControllerFilter.Any), e.TryGetProperty("who", out var duw) ? ParseSubject(duw) : Subject.You);
        return null;
    }
}
