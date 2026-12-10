// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Engine.Abilities;

namespace Arcanum.Data.Scripts;

/// <summary>Vocabulary for the effects in <see cref="HorizonsEffect"/>.</summary>
public static partial class CardScriptParser
{
    /// <summary>
    /// { "exileOtherSpellsCounterAbilities": true }, { "eachPlayerChoosesColorExileOthers": true }, { "temptingCopies": "target" },
    /// { "copyForAnotherOpponentsPermanent": true }, { "copyAllYouControlOnStack": true }, { "chooseNonbasicLandType": true }.
    /// Null when the effect isn't one of these.
    /// </summary>
    private static Effect? ParseHorizonsEffect(JsonElement e)
    {
        bool Flag(string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

        if (Flag("exileOtherSpellsCounterAbilities")) return new ExileOtherSpellsCounterAbilities();
        if (Flag("eachPlayerChoosesColorExileOthers")) return new EachPlayerChoosesColorExileOthers();
        if (e.TryGetProperty("temptingCopies", out var tempting)) return new TemptingCopies(ParseSubject(tempting));
        if (Flag("copyForAnotherOpponentsPermanent")) return new CopyForAnotherOpponentsPermanent();
        if (Flag("copyAllYouControlOnStack")) return new CopyAllYouControlOnStack();
        if (Flag("chooseNonbasicLandType")) return new ChooseNonbasicLandType();
        return null;
    }
}
