// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Engine.Abilities;

namespace Arcanum.Data.Scripts;

/// <summary>Vocabulary for the effects in <see cref="GuildsEffect"/> (see "Guilds" in docs/card-scripts.md).</summary>
public static partial class CardScriptParser
{
    /// <summary>Null when the effect isn't one of these.</summary>
    private static Effect? ParseGuildsEffect(JsonElement e)
    {
        Subject Who(string fallback) => e.TryGetProperty("who", out var w) ? ParseSubject(w) : ParseSubject(fallback);
        if (e.TryGetProperty("revealTopMayPut", out var rtmp)) return new RevealTopMayPut(ParseQuantity(rtmp), ParseFilter(e.GetProperty("filter"), ControllerFilter.Any), Who("you"));
        if (Bool(e, "enteredFightEachOther")) return new EnteredFightEachOther();
        if (e.TryGetProperty("exiledWithThisToHand", out var ewth)) return new ExiledWithThisToHand(ParseFilter(ewth, ControllerFilter.Any)) { UpTo = e.TryGetProperty("upTo", out var ewtu) ? ParseQuantity(ewtu) : null };
        if (e.TryGetProperty("yourCreaturesEnterWithCountersThisTurn", out var ycec)) return new YourCreaturesEnterWithCountersThisTurn(ParseQuantity(ycec));
        if (e.TryGetProperty("forEachTarget", out var fet)) return new ForEachTarget(EffectList(fet));
        if (e.TryGetProperty("revealTopLoseLifeToHand", out var rtll)) return new RevealTopLoseLifeToHand(ParseSubject(rtll));
        if (Bool(e, "shuffleSelfAndTargetsIntoLibraries")) return new ShuffleSelfAndTargetsIntoLibraries();
        if (e.TryGetProperty("searchRevealRandomToHand", out var srr)) return new SearchRevealRandomToHand(ParseFilter(srr, ControllerFilter.Any), e.GetProperty("count").GetInt32());
        if (e.TryGetProperty("sacrificeOneOfEach", out var soe))
            return new SacrificeOneOfEach(soe.EnumerateArray().Select(t => t.ValueKind == JsonValueKind.String
                ? new ObjectFilter(Enum.Parse<Engine.Cards.CardType>(t.GetString()!, ignoreCase: true)) : ParseFilter(t, ControllerFilter.You)).ToList(), Who("you"));
        if (Bool(e, "exileForSharedTypeCastFree")) return new ExileForSharedTypeCastFree();
        if (e.TryGetProperty("changeColorOrLandTypeText", out var ccl)) return new ChangeColorOrLandTypeText(ParseSubject(ccl));
        if (e.TryGetProperty("cantAttackThisCombat", out var catc)) return new CantAttackThisCombat(ParseSubject(catc));
        if (e.TryGetProperty("blocksThisCombat", out var btc)) return new BlocksThisCombat(ParseSubject(btc));
        return null;
    }
}
