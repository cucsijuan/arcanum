// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Engine.Abilities;

namespace Arcanum.Data.Scripts;

/// <summary>Vocabulary for the effects in <see cref="RelicsEffect"/>.</summary>
public static partial class CardScriptParser
{
    /// <summary>
    /// { "revealTopOf": "target" }, { "lookAtLibraryTop": 1, "of": "target" }, { "anyOpponentMay": "Question?", "effects": [effects],
    /// "otherwise": [effects] }, { "cantBeBlockedThisTurn": filter }, { "shuffleFromHand": 1 }, { "castFromOutsideFree": filter }. Null when the
    /// effect isn't one of these.
    /// </summary>
    private static Effect? ParseRelicsEffect(JsonElement e)
    {
        if (e.TryGetProperty("revealTopOf", out var rto)) return new RevealTopOf(ParseSubject(rto));
        if (e.TryGetProperty("lookAtLibraryTop", out var llt)) return new LookAtLibraryTop(llt.GetInt32(), e.TryGetProperty("of", out var of) ? ParseSubject(of) : Subject.You);
        if (e.TryGetProperty("anyOpponentMay", out var aom)) return new AnyOpponentMay(aom.GetString()!, Effects(e), EffectList(e.GetProperty("otherwise")));
        if (e.TryGetProperty("cantBeBlockedThisTurn", out var cbb)) return new CantBeBlockedThisTurn(ParseFilter(cbb, ControllerFilter.Any));
        if (e.TryGetProperty("shuffleFromHand", out var sfh)) return new ShuffleFromHand(sfh.GetInt32());
        if (e.TryGetProperty("castFromOutsideFree", out var cof)) return new CastFromOutsideFree(ParseFilter(cof, ControllerFilter.Any));
        return null;
    }
}
