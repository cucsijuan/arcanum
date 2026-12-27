// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Engine.Abilities;

namespace Arcanum.Data.Scripts;

/// <summary>Vocabulary for the effects in <see cref="SkaldEffect"/>.</summary>
public static partial class CardScriptParser
{
    /// <summary>
    /// { "castFreeFromHandGraveyardOrExile": filter }, { "redirectYourCreaturesDamageTo": "chosen" }, { "exileSelfGaining": { "trigger", "filter", "effects", "text" } },
    /// { "counterOnExiledSelfOrReturn": "Question?", "kind": "voyage" }, { "millThenCastDifferentNamed": "targetController", "upTo": 3 },
    /// { "exileAnyNumberUntilLeaves": filter }, { "copyChosenWithDifferentNames": filter }, { "eachOpponentRevealsExileUntilLeaves": filter },
    /// { "addManaOfTwoColors": 2, "onlyFor": filter }, { "shuffleChosenFromEachGraveyard": 3 }, { "nextEnteringAreCopiesOf": "target" },
    /// { "returnSelfAsAura": { "enchant": target, "abilities": [abilities] } }, { "lookAtTopMayGraveyard": "target" }, { "equipmentOntoCreated": true },
    /// { "chooseCardType": true }, { "exileDyingPermanentsAndReturn": true }, { "foretellFromHand": 2 }, { "drawUpToLargestHand": true }.
    /// Null when the effect isn't one of these.
    /// </summary>
    private static Effect? ParseSkaldEffect(JsonElement e)
    {
        if (e.TryGetProperty("castFreeFromHandGraveyardOrExile", out var cff)) return new CastFreeFromHandGraveyardOrExile(ParseFilter(cff, ControllerFilter.Any));
        if (e.TryGetProperty("redirectYourCreaturesDamageTo", out var rcd)) return new RedirectYourCreaturesDamageTo(ParseSubject(rcd));
        if (e.TryGetProperty("exileSelfGaining", out var esg))
            return new ExileSelfGaining(new TriggeredAbility
            {
                Trigger = ParseTrigger(esg.GetProperty("trigger").GetString()!), Filter = esg.TryGetProperty("filter", out var esgf) ? ParseFilter(esgf) : null,
                Effects = Effects(esg), Text = Text(esg),
            });
        if (e.TryGetProperty("counterOnExiledSelfOrReturn", out var cor)) return new CounterOnExiledSelfOrReturn(cor.GetString()!, ParseCounterKind(e.GetProperty("kind").GetString()));
        if (e.TryGetProperty("millThenCastDifferentNamed", out var mtc)) return new MillThenCastDifferentNamed(ParseSubject(mtc), e.GetProperty("upTo").GetInt32());
        if (e.TryGetProperty("exileAnyNumberUntilLeaves", out var ean)) return new ExileAnyNumberUntilLeaves(ParseFilter(ean, ControllerFilter.You));
        if (e.TryGetProperty("copyChosenWithDifferentNames", out var ccd)) return new CopyChosenWithDifferentNames(ParseFilter(ccd, ControllerFilter.You));
        if (e.TryGetProperty("eachOpponentRevealsExileUntilLeaves", out var eor)) return new EachOpponentRevealsExileUntilLeaves(ParseFilter(eor, ControllerFilter.Any));
        if (e.TryGetProperty("addManaOfTwoColors", out var amt)) return new AddManaOfTwoColors(amt.GetInt32(), e.TryGetProperty("onlyFor", out var amo) ? ParseFilter(amo, ControllerFilter.Any) : null);
        if (e.TryGetProperty("shuffleChosenFromEachGraveyard", out var scf)) return new ShuffleChosenFromEachGraveyard(scf.GetInt32());
        if (e.TryGetProperty("nextEnteringAreCopiesOf", out var nec)) return new NextEnteringAreCopiesOf(ParseSubject(nec));
        if (e.TryGetProperty("returnSelfAsAura", out var rsa)) return new ReturnSelfAsAura(ParseTarget(rsa.GetProperty("enchant")), Parse("{\"abilities\":" + rsa.GetProperty("abilities").GetRawText() + "}").Abilities);
        if (e.TryGetProperty("lookAtTopMayGraveyard", out var ltg)) return new LookAtTopMayGraveyard(ParseSubject(ltg));
        if (e.TryGetProperty("exileDyingPermanentsAndReturn", out _)) return new ExileDyingPermanentsAndReturn();
        if (e.TryGetProperty("foretellFromHand", out var ffh)) return new ForetellFromHand(ffh.GetInt32());
        if (e.TryGetProperty("drawUpToLargestHand", out _)) return new DrawUpToLargestHand();
        if (e.TryGetProperty("chooseCardType", out _)) return new ChooseACardType();
        if (e.TryGetProperty("equipmentOntoCreated", out _)) return new EquipmentOntoCreated();
        return null;
    }
}
