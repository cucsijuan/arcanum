// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Engine.Abilities;

namespace Arcanum.Data.Scripts;

/// <summary>Vocabulary for the effects in <see cref="FableEffect"/>.</summary>
public static partial class CardScriptParser
{
    /// <summary>
    /// { "exileChosenFromHandOrGraveyard": "target", "filter": filter }, { "onlyMoreSpellsThisTurn": 1 },
    /// { "spellsForbiddenUntilEndOfYourNextTurn": filter }, { "nextAdaptAsWithoutCounters": "target" }. Null when the effect isn't one of these.
    /// </summary>
    private static Effect? ParseFableEffect(JsonElement e)
    {
        if (e.TryGetProperty("exileChosenFromHandOrGraveyard", out var ehg))
            return new ExileChosenFromHandOrGraveyard(ParseSubject(ehg), e.TryGetProperty("filter", out var ehf) ? ParseFilter(ehf, ControllerFilter.Any) : ObjectFilter.Anything) { NoCasting = Bool(e, "noCasting") };
        if (e.TryGetProperty("onlyMoreSpellsThisTurn", out var oms)) return new OnlyMoreSpellsThisTurn(oms.GetInt32());
        if (e.TryGetProperty("spellsForbiddenUntilEndOfYourNextTurn", out var sfe)) return new SpellsForbiddenUntilEndOfYourNextTurn(ParseFilter(sfe, ControllerFilter.Any));
        if (e.TryGetProperty("nextAdaptAsWithoutCounters", out var nac)) return new NextAdaptAsWithoutCounters(ParseSubject(nac));
        return null;
    }
}
