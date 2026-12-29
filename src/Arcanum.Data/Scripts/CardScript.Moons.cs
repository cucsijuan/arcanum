// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Engine.Abilities;

namespace Arcanum.Data.Scripts;

/// <summary>Vocabulary for the effects in <see cref="MoonsEffect"/> (see "Moons" in docs/card-scripts.md).</summary>
public static partial class CardScriptParser
{
    /// <summary>Null when the effect isn't one of these.</summary>
    private static Effect? ParseMoonsEffect(JsonElement e)
    {
        if (e.TryGetProperty("itBecomes", out var itb))
            return new BecomeDayNight(itb.GetString() switch { "day" => true, "night" => false, "other" => null, _ => throw new FormatException("\"itBecomes\" is \"day\", \"night\" or \"other\"") });
        if (Bool(e, "attachToChosenPlayer")) return new AttachToChosenPlayer();
        if (e.TryGetProperty("chooseDifferentPowers", out var cdp)) return new ChooseWithDifferentPowers(ParseFilter(cdp, ControllerFilter.Any)) { Every = Bool(e, "every") };
        if (e.TryGetProperty("chooseFromGraveyards", out var cfgs)) return new ChooseFromGraveyards(ParseFilter(cfgs, ControllerFilter.Any)) { Owner = e.TryGetProperty("owner", out var cfgo) ? ParseSubject(cfgo) : null };
        if (Bool(e, "noteLifeTotal")) return new NoteLifeTotal();
        if (e.TryGetProperty("exileFromMilled", out var efm)) return new ExileFromMilled(ParseFilter(efm, ControllerFilter.Any), e.TryGetProperty("count", out var efmc) ? efmc.GetInt32() : 1);
        if (e.TryGetProperty("moveCurseToOpponent", out var mco)) return new MoveCurseToOpponent(EffectList(mco));
        if (e.TryGetProperty("returnWithTotalPower", out var rtp)) return new ReturnWithTotalPower(ParseFilter(rtp, ControllerFilter.Any), ParseQuantity(e.GetProperty("atMost")));
        if (Bool(e, "chooseOpponentWithMoreLands")) return new ChooseOpponentWithMoreLands();
        if (e.TryGetProperty("voteToReturnFromGraveyard", out var vtr)) return new VoteToReturnFromGraveyard(ParseFilter(vtr, ControllerFilter.Any));
        if (e.TryGetProperty("reduceMaximumHandSize", out var rmh)) return new ReduceMaximumHandSize(rmh.GetInt32());
        if (e.TryGetProperty("creaturesUntilNextTurn", out var cun)) return new CreaturesUntilNextTurn(cun.GetInt32());
        if (e.TryGetProperty("hexproofFromChosenColor", out var hcc)) return new HexproofFromChosenColor(ParseSubject(hcc));
        return null;
    }
}
