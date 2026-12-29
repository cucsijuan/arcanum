// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Engine.Abilities;

namespace Arcanum.Data.Scripts;

/// <summary>Vocabulary for the effects in <see cref="AlmanacEffect"/>.</summary>
public static partial class CardScriptParser
{
    /// <summary>
    /// { "eachNamesThenRevealsTop": "everyone" }, { "revealRandomPutLandOrCastFree": "triggeredPlayer" }, { "scrambleControl": filter },
    /// { "skipNextCombatPhase": "target" }, { "cantBeRegeneratedThisTurn": subject }, { "searchNamesakesOfYours": filter, "card": filter },
    /// { "youChooseBlocksThisCombat": true }, { "searchOneOfEach": [filter, filter], "to": "hand", "reveal": true },
    /// { "nextSpellFlash": filter }, { "copyOneExiledThisWay": filter, "times": 3 },
    /// { "guessHandCardManaValue": "triggeredPlayer", "greaterThan": 4 }, { "nameThenRevealUntil": true },
    /// { "makeUncounterable": "target" }, { "destroyLandOfEachBasicType": true },
    /// { "sacrificeEachUnlessPaysLife": filter, "life": "X" }.
    /// Null when the effect isn't one of these.
    /// </summary>
    private static Effect? ParseAlmanacEffect(JsonElement e)
    {
        if (e.TryGetProperty("eachNamesThenRevealsTop", out var ent)) return new EachNamesThenRevealsTop(ParseSubject(ent));
        if (e.TryGetProperty("revealRandomPutLandOrCastFree", out var rrp)) return new RevealRandomPutLandOrCastFree(ParseSubject(rrp));
        if (e.TryGetProperty("scrambleControl", out var scc)) return new ScrambleControl(ParseFilter(scc, ControllerFilter.Any));
        if (e.TryGetProperty("skipNextCombatPhase", out var snc)) return new SkipNextCombatPhase(ParseSubject(snc));
        if (e.TryGetProperty("cantBeRegeneratedThisTurn", out var cbr)) return new CantBeRegeneratedThisTurn(ParseSubject(cbr));
        if (e.TryGetProperty("searchNamesakesOfYours", out var sny))
            return new SearchNamesakesOfYours(ParseFilter(sny, ControllerFilter.You), ParseFilter(e.GetProperty("card"), ControllerFilter.Any));
        if (e.TryGetProperty("youChooseBlocksThisCombat", out _)) return new YouChooseBlocksThisCombat();
        if (e.TryGetProperty("youChooseBlocksThisTurn", out _)) return new YouChooseBlocksThisCombat { ThisTurn = true };
        if (e.TryGetProperty("searchOneOfEach", out var soe))
            return new SearchOneOfEach(soe.EnumerateArray().Select(f => ParseFilter(f, ControllerFilter.Any)).ToList(),
                Enum.Parse<Arcanum.Engine.State.Zone>(e.GetProperty("to").GetString()!, ignoreCase: true), e.TryGetProperty("reveal", out var soer) && soer.GetBoolean());
        if (e.TryGetProperty("nextSpellFlash", out var nsf)) return new NextSpellFlash(ParseFilter(nsf, ControllerFilter.Any));
        if (e.TryGetProperty("copyOneExiledThisWay", out var coe)) return new CopyOneExiledThisWay(ParseFilter(coe, ControllerFilter.Any), e.TryGetProperty("times", out var coet) ? coet.GetInt32() : 1);
        if (e.TryGetProperty("guessHandCardManaValue", out var ghm)) return new GuessHandCardManaValue(ParseSubject(ghm), e.GetProperty("greaterThan").GetInt32());
        if (e.TryGetProperty("nameThenRevealUntil", out _)) return new NameThenRevealUntil();
        if (e.TryGetProperty("makeUncounterable", out var mun)) return new MakeUncounterable(ParseSubject(mun));
        if (e.TryGetProperty("sacrificeEachUnlessPaysLife", out var sel))
            return new SacrificeEachUnlessPaysLife(ParseFilter(sel, ControllerFilter.Any), ParseQuantity(e.GetProperty("life")));
        if (e.TryGetProperty("destroyLandOfEachBasicType", out _)) return new DestroyLandOfEachBasicType();
        return null;
    }
}
