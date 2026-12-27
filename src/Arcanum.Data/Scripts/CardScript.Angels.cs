// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Engine.Abilities;

namespace Arcanum.Data.Scripts;

/// <summary>Vocabulary for the effects in <see cref="AngelsEffect"/> (see "Angels" in docs/card-scripts.md).</summary>
public static partial class CardScriptParser
{
    /// <summary>Null when the effect isn't one of these.</summary>
    private static Effect? ParseAngelsEffect(JsonElement e)
    {
        if (e.TryGetProperty("gatherAuras", out var ga)) return new GatherAuras(ParseSubject(ga));
        if (e.TryGetProperty("attacksPlayerUntilEndOfYourNextTurn", out var apu))
            return new AttacksPlayerUntilEndOfYourNextTurn(ParseSubject(apu), ParseSubject(e.GetProperty("player")));
        if (e.TryGetProperty("eachPlayerExilesPermanentsOrHand", out var epe)) return new EachPlayerExilesPermanentsOrHand(ParseQuantity(epe));
        if (e.TryGetProperty("sacrificeTypesInChosenOrder", out var sto))
            return new SacrificeTypesInChosenOrder(sto.EnumerateArray().Select(t => Enum.Parse<Engine.Cards.CardType>(t.GetString()!, ignoreCase: true)).ToList());
        if (e.TryGetProperty("sacrificeAtRandomUntilLand", out var sar)) return new SacrificeAtRandomUntilLand(ParseSubject(sar));
        if (Bool(e, "exileTopPutPermanentRepeat")) return new ExileTopPutPermanentRepeat();
        return null;
    }
}
