// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Engine.Abilities;

namespace Arcanum.Data.Scripts;

public static partial class CardScriptParser
{
    /// <summary>
    /// "drawnThisWay", "domain", "distinctPowers", { "loyalty": "target" }, { "greatestManaValueInGraveyard": filter },
    /// { "milledThisTurn": "target" }. Null when the quantity isn't one of these.
    /// </summary>
    private static Quantity? ParseFractureQuantity(JsonElement e)
    {
        if (e.ValueKind == JsonValueKind.String)
            return e.GetString() switch
            {
                "drawnThisWay" => new Quantity(0, QuantityKind.DrawnThisWay),
                "domain" => new Quantity(0, QuantityKind.Domain),
                "discardedThisTurn" => new Quantity(0, QuantityKind.DiscardedThisTurn),
                "playersWhoDiscardedThisTurn" => new Quantity(0, QuantityKind.PlayersWhoDiscardedThisTurn),
                "dilemmasThisTurn" => new Quantity(0, QuantityKind.DilemmasThisTurn),
                "creatureTypesAmongNonBorg" => new Quantity(0, QuantityKind.CreatureTypesAmongNonBorg),
                "planeswalkerTypes" => new Quantity(0, QuantityKind.PlaneswalkerTypesAmongYours),
                "unspentMana" => new Quantity(0, QuantityKind.UnspentMana),
                "distinctPowers" => new Quantity(0, QuantityKind.DistinctPowersAmongYourCreatures),
                _ => null,
            };
        if (e.ValueKind != JsonValueKind.Object) return null;
        if (e.TryGetProperty("loyalty", out var l) && l.GetString() == "target") return new Quantity(0, QuantityKind.TargetLoyalty);
        if (e.TryGetProperty("greatestManaValueInGraveyard", out var g))
            return new Quantity(0, QuantityKind.GreatestManaValueInYourGraveyard, ParseFilter(g, ControllerFilter.Any), Multiplier: e.TryGetProperty("times", out var gt) ? gt.GetInt32() : 1);
        if (e.TryGetProperty("colorsAmong", out var ca)) return new Quantity(0, QuantityKind.ColorsAmongYourMatching, ParseFilter(ca, ControllerFilter.You));
        if (e.TryGetProperty("opponentsWhoDiscardedFewer", out var odf))
            return new Quantity(odf.GetInt32(), QuantityKind.OpponentsWhoDiscardedFewer, e.TryGetProperty("filter", out var odff) ? ParseFilter(odff, ControllerFilter.Any) : null);
        if (e.TryGetProperty("milledThisTurn", out var m) && m.GetString() == "target") return new Quantity(0, QuantityKind.TargetPlayerMilledThisTurn);
        return null;
    }
}
