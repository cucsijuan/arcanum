// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Engine.Abilities;

namespace Arcanum.Data.Scripts;

/// <summary>Vocabulary for the effects in <see cref="HeroesCommanderEffect"/> (see "Heroes commander decks" in docs/card-scripts.md).</summary>
public static partial class CardScriptParser
{
    /// <summary>
    /// { "adapt": 3 }, { "bolster": 2 }, { "monstrosity": "X" }, { "explore": "triggered" }, { "connive": subject } (adapt and monstrosity take "what",
    /// default the source), { "sacrificeAllBut": 2, "filter": f, "who": subject }. Null when the effect isn't one of these.
    /// </summary>
    private static Effect? ParseHeroesCommanderEffect(JsonElement e)
    {
        Subject What() => e.TryGetProperty("what", out var w) ? ParseSubject(w) : Subject.Self;
        if (e.TryGetProperty("adapt", out var adapt)) return new Adapt(ParseQuantity(adapt), What());
        if (e.TryGetProperty("bolster", out var bolster)) return new Bolster(ParseQuantity(bolster));
        if (e.TryGetProperty("monstrosity", out var monstrosity)) return new Monstrosity(ParseQuantity(monstrosity), What());
        if (e.TryGetProperty("explore", out var explore)) return new Explore(ParseSubject(explore));
        if (e.TryGetProperty("connive", out var connive)) return new Connive(ParseSubject(connive), e.TryGetProperty("count", out var conniveCount) ? ParseQuantity(conniveCount) : null);
        if (e.TryGetProperty("opponentSplitsExiled", out _)) return new OpponentSplitsExiled();
        if (e.TryGetProperty("opponentsChooseFromYourGraveyard", out var ocg)) return new OpponentsChooseFromYourGraveyard(ParseFilter(ocg, ControllerFilter.Any));
        if (e.TryGetProperty("exileRandomFromOpponentsGraveyards", out _)) return new ExileRandomFromOpponentsGraveyards();
        if (e.TryGetProperty("castExiledFreeAnyNumber", out _))
            return new CastExiledFreeAnyNumber(e.TryGetProperty("ownersLoseLife", out var oll) && oll.GetBoolean())
            {
                MaxManaValue = e.TryGetProperty("maxManaValue", out var cemv) ? ParseQuantity(cemv) : null,
                Filter = e.TryGetProperty("filter", out var cef) ? ParseFilter(cef, ControllerFilter.Any) : null,
                RestToGraveyard = e.TryGetProperty("rest", out var cer) && cer.GetString() == "graveyard",
                RestToHand = e.TryGetProperty("rest", out var cerh) && cerh.GetString() == "hand",
                RestToBottomRandom = e.TryGetProperty("rest", out var cerb) && cerb.GetString() == "bottomRandom",
                TotalManaValueAtMost = e.TryGetProperty("totalManaValueAtMost", out var cetm) ? ParseQuantity(cetm) : null,
                MaxCount = e.TryGetProperty("max", out var cemx) ? cemx.GetInt32() : 0,
                Among = e.TryGetProperty("among", out var cea) ? ParseSubject(cea) : null,
            };
        if (e.TryGetProperty("chooseOneOf", out var coo)) return new ChooseOneOf(ParseSubject(coo)) { Filter = e.TryGetProperty("filter", out var coof) ? ParseFilter(coof, ControllerFilter.You) : null };
        if (e.TryGetProperty("exileWithSameNameTokens", out var ewsn)) return new ExileWithSameNameTokens(ParseSubject(ewsn));
        if (e.TryGetProperty("putExiledWithThis", out var pew))
            return new PutExiledWithThis(ParseFilter(pew, ControllerFilter.Any),
                e.TryGetProperty("counterKinds", out var pek) ? pek.EnumerateArray().Select(k => ParseCounterKind(k.GetString())).ToList() : Array.Empty<CounterKind>())
            {
                Required = e.TryGetProperty("required", out var per) && per.GetBoolean(),
                AddSubtypes = e.TryGetProperty("addSubtypes", out var pes) ? pes.EnumerateArray().Select(t => t.GetString()!).ToList() : Array.Empty<string>(),
            };
        // { "putExiledThisWay": filter }: "you may put any number of [filter] cards from among them onto the battlefield" (after "exileTop").
        if (e.TryGetProperty("putExiledThisWay", out var petw))
            return new PutExiledWithThis(ParseFilter(petw, ControllerFilter.Any), Array.Empty<CounterKind>()) { AnyNumberExiledThisWay = true };
        if (e.TryGetProperty("whenDealtDamageThisTurn", out var wddt))
            return new WhenDealtDamageThisTurn(ParseSubject(wddt), EffectList(e.GetProperty("effects")), e.TryGetProperty("text", out var wddx) ? wddx.GetString()! : "Whenever that creature is dealt damage this turn");
        if (e.TryGetProperty("whenDiesThisTurn", out var wdt))
            return new WhenDiesThisTurn(ParseSubject(wdt), EffectList(e.GetProperty("effects")), e.TryGetProperty("text", out var wdx) ? wdx.GetString()! : "When that creature dies this turn") { UnderYourControl = e.TryGetProperty("underYourControl", out var wdu) && wdu.GetBoolean(), Lasting = e.TryGetProperty("lasting", out var wdl) && wdl.GetBoolean(), OrExiled = e.TryGetProperty("orExiled", out var wdo) && wdo.GetBoolean(), Targets = e.TryGetProperty("targets", out _) ? Targets(e) : Array.Empty<TargetSpec>() };
        if (e.TryGetProperty("earthbend", out var ebd)) return new Earthbend(e.TryGetProperty("what", out var ebw) ? ParseSubject(ebw) : Subject.TargetAt(0), ParseQuantity(ebd));
        if (e.TryGetProperty("firebend", out var fbd)) return new Firebend(ParseQuantity(fbd));
        if (e.TryGetProperty("unlessDealtDamage", out var udd))
            return new UnlessDealtDamage(ParseSubject(e.GetProperty("who")), ParseQuantity(udd), EffectList(e.GetProperty("otherwise")));
        if (e.TryGetProperty("playerExilesLinked", out var pel))
            return new PlayerExilesLinked(e.TryGetProperty("who", out var pelw) ? ParseSubject(pelw) : ParseSubject("target"), ParseFilter(pel, ControllerFilter.Any),
                e.TryGetProperty("fromGraveyard", out var pelg) && pelg.GetBoolean())
            {
                CastYourTurnFlashAnyMana = e.TryGetProperty("castYourTurnFlashAnyMana", out var pelc) && pelc.GetBoolean(),
            };
        if (e.TryGetProperty("distributeCountersAmong", out var dca))
            return new DistributeCountersAmong(ParseFilter(dca, ControllerFilter.Any), ParseQuantity(e.GetProperty("count")),
                ParseCounterKind(e.TryGetProperty("kind", out var dck) ? dck.GetString() : "+1/+1"))
            { ControlledBy = e.TryGetProperty("controlledBy", out var dcab) ? ParseSubject(dcab.GetString()) : null };
        if (e.TryGetProperty("attackTaxUntilYourNextTurn", out var atx)) return new AttackTaxUntilYourNextTurn(Arcanum.Engine.Mana.ManaCost.Parse(atx.GetString()!)) { PlaneswalkersToo = e.TryGetProperty("planeswalkersToo", out var atxp) && atxp.GetBoolean() };
        if (e.TryGetProperty("distributeCountersFromSelf", out var dcs)) return new DistributeSourceCounters(ParseCounterKind(dcs.GetString()));
        if (e.TryGetProperty("sacrificeAllBut", out var sab))
            return new SacrificeAllBut(e.TryGetProperty("filter", out var sabf) ? ParseFilter(sabf, ControllerFilter.Any) : ObjectFilter.Anything, sab.GetInt32(),
                e.TryGetProperty("who", out var sabw) ? ParseSubject(sabw) : Subject.You)
            {
                Exactly = e.TryGetProperty("exactly", out var sabx) && sabx.GetBoolean(),
                PutCounter = e.TryGetProperty("putCounter", out var sabc) ? ParseCounterKind(sabc.GetString()) : null,
                KeptCantAttackYouWhileCounter = e.TryGetProperty("keptCantAttackYou", out var sabk) && sabk.GetBoolean(),
            };
        if (e.TryGetProperty("adventureFromGraveyardUntilYourNextTurn", out var afg)) return new AdventureFromGraveyardUntilYourNextTurn(ParseSubject(afg.GetString()));
        if (e.TryGetProperty("exileReturnAttackingNextTurn", out var erant)) return new ExileReturnAttackingNextTurn(ParseSubject(erant.GetString()));
        if (e.TryGetProperty("warpStrike", out var ws)) return new WarpStrike(ParseSubject(ws.GetString()));
        if (e.TryGetProperty("exileOneFromEachGraveyard", out var eoeg))
            return new ExileOneFromEachGraveyard(ParseFilter(eoeg, ControllerFilter.Any))
            {
                Whose = e.TryGetProperty("whose", out var eoew) ? ParseSubject(eoew) : null,
                UpTo = e.TryGetProperty("upTo", out var eoeu) && eoeu.GetBoolean(),
                WaterbendCast = e.TryGetProperty("waterbendCast", out var eoewc) && eoewc.GetBoolean(),
            };
        if (e.TryGetProperty("playExiledWithThisThisTurn", out var pewt) && pewt.GetBoolean())
            return new PlayExiledWithThisThisTurn(e.TryGetProperty("costLess", out var pewc) ? pewc.GetInt32() : 0)
            {
                CastOnly = e.TryGetProperty("castOnly", out var pewo) && pewo.GetBoolean(),
                Filter = e.TryGetProperty("filter", out var pewf) ? ParseFilter(pewf, ControllerFilter.Any) : null,
                OneSpell = Bool(e, "oneSpell"),
                AnyColor = e.TryGetProperty("anyColorMana", out var pewa) && pewa.GetBoolean(),
            };
        // { "villainousChoice": "triggeredPlayer", "options": [ { "text": …, "effects": [...] }, { "text": …, "effects": [...] } ] }
        if (e.TryGetProperty("villainousChoice", out var vch))
        {
            var options = e.GetProperty("options").EnumerateArray().Select(o => new EffectChoice(o.GetProperty("text").GetString()!, EffectList(o.GetProperty("effects")))).ToList();
            return new VillainousChoice(ParseSubject(vch), options[0], options[1]);
        }
        if (e.TryGetProperty("castExiledThisTurnAnyMana", out var cetam)) return new CastExiledThisTurnAnyMana(ParseSubject(cetam));
        if (e.TryGetProperty("keepFromLibraryAndGraveyard", out var kflg)) return new KeepNFromLibraryAndGraveyard(kflg.GetInt32());
        if (e.TryGetProperty("exileSuspended", out var exsu)) return new ExileWithTimeCountersSuspended(ParseSubject(exsu), e.GetProperty("timeCounters").GetInt32());
        if (e.TryGetProperty("cantAttackYouDuringTheirNextTurn", out var caynt)) return new CantAttackYouDuringTheirNextTurn(ParseSubject(caynt));
        if (e.TryGetProperty("keywordCountersFrom", out var kcf)) return new KeywordCountersFromTarget(ParseSubject(kcf));
        if (e.TryGetProperty("harness", out var hrn)) return new Harness(ParseSubject(hrn));
        if (e.TryGetProperty("revealTopOneToBattlefieldOneToHand", out var rtob))
            return new RevealTopOneToBattlefieldOneToHand(rtob.GetInt32(), e.TryGetProperty("filter", out var rtobf) ? ParseFilter(rtobf, ControllerFilter.Any) : ObjectFilter.Anything,
                e.TryGetProperty("withCounter", out var rtobc) ? ParseCounterKind(rtobc.GetString()) : null);
        if (e.TryGetProperty("exileFromRevealedHandOrCreatureUntilLeaves", out var efrh))
            return new ExileFromRevealedHandOrCreatureUntilLeaves(ParseSubject(efrh), ParseSubject(e.GetProperty("creature")),
                e.TryGetProperty("filter", out var efrhf) ? ParseFilter(efrhf, ControllerFilter.Any) : ObjectFilter.Anything);
        if (e.TryGetProperty("attachSelfToPlayer", out var astp)) return new AttachSelfToPlayer(ParseSubject(astp));
        if (e.TryGetProperty("redirectYourDamageToThisTurn", out var rydt)) return new RedirectYourDamageToThisTurn(ParseSubject(rydt));
        if (e.TryGetProperty("toughnessAboveAssignsThisTurn", out _)) return new ToughnessAboveAssignsThisTurn();
        if (e.TryGetProperty("anotherCounterOfEachKind", out var acek)) return new AnotherCounterOfEachKind(ParseSubject(acek));
        if (e.TryGetProperty("removeACounter", out var rac)) return new RemoveACounter(ParseSubject(rac));
        if (e.TryGetProperty("becomeCopy", out var bc))
            return new BecomeCopy(ParseSubject(bc), e.TryGetProperty("target", out var bct) ? ParseSubject(bct) : Subject.TargetAt(0),
                e.TryGetProperty("exceptName", out var bcn) ? bcn.GetString() : null)
            {
                Lasting = e.TryGetProperty("lasting", out var bcl) && bcl.GetBoolean(),
                MustChoose = Bool(e, "required"),
                OfChosenExiledCard = Bool(e, "ofChosenExiledCard"),
                AddColors = e.TryGetProperty("addColors", out var bcac) ? bcac.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
                UntilYourNextTurn = e.TryGetProperty("untilYourNextTurn", out var bcu) && bcu.GetBoolean(),
                UntilSourceLeaves = e.TryGetProperty("untilSourceLeaves", out var bcsl) && bcsl.GetBoolean(),
                AddLegendary = e.TryGetProperty("addLegendary", out var bcal) && bcal.GetBoolean(),
                KeepPrintedAbilities = e.TryGetProperty("keepPrintedAbilities", out var bckp) && bckp.GetBoolean(),
                NotLegendary = e.TryGetProperty("notLegendary", out var bcnl) && bcnl.GetBoolean(),
                AddSubtypes = e.TryGetProperty("addSubtypes", out var bcas) ? bcas.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
                AddTypes = e.TryGetProperty("addTypes", out var bcat) ? CardScriptParser.ParseTypes(bcat) : 0,
                SetPower = e.TryGetProperty("setPower", out var bcsp) ? bcsp.GetInt32() : null,
                SetToughness = e.TryGetProperty("setToughness", out var bcst) ? bcst.GetInt32() : null,
                Keywords = e.TryGetProperty("keywords", out var bck) ? bck.EnumerateArray().Select(k => k.GetString()!).ToList() : Array.Empty<string>(),
                KeepThisAbility = e.TryGetProperty("keepThisAbility", out var bca) && bca.GetBoolean(),
                MayChooseAmong = e.TryGetProperty("mayChooseAmong", out var bcm) ? ParseFilter(bcm, ControllerFilter.Any) : null,
                OfGraveyardCard = e.TryGetProperty("ofGraveyardCard", out var bcg) && bcg.GetBoolean(),
                OfLibraryCard = e.TryGetProperty("ofLibraryCard", out var bcLib) && bcLib.GetBoolean(),
                OfExiledCard = e.TryGetProperty("ofExiledCard", out var bce) && bce.GetBoolean(),
                SetTypes = e.TryGetProperty("setTypes", out var bcstp) ? CardScriptParser.ParseTypes(bcstp) : null,
                SetSubtypes = e.TryGetProperty("setSubtypes", out var bcsst) ? bcsst.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
            };
        return null;
    }

    /// <summary>
    /// "colorsAmongYourPermanents", "counterKindsOnSelf", { "manaValue": "exiled" }, { "diff": [a, b] }. Null when the quantity isn't one of these.
    /// </summary>
    private static Quantity? ParseHeroesCommanderQuantity(JsonElement e)
    {
        if (e.ValueKind == JsonValueKind.String)
            return e.GetString() switch
            {
                "colorsAmongYourPermanents" => new Quantity(0, QuantityKind.ColorsAmongYourPermanents),
                "cardTypesAmongPermanentsAndGraveyard" => new Quantity(0, QuantityKind.CardTypesAmongPermanentsAndGraveyard),
                "yourPermanentsOpponentsControl" => new Quantity(0, QuantityKind.YourPermanentsOpponentsControl),
                "cardTypesInAllGraveyards" => new Quantity(0, QuantityKind.CardTypesInAllGraveyards),
                "cardTypesInOpponentsGraveyards" => new Quantity(0, QuantityKind.CardTypesInOpponentsGraveyards),
                "cardTypesInGraveyard" => new Quantity(0, QuantityKind.CardTypesInYourGraveyard),
                "opponentsWhosePermanentsReturned" => new Quantity(0, QuantityKind.OpponentsWhosePermanentsReturned),
                "manaValueOwnedInExile" => new Quantity(0, QuantityKind.ManaValueOwnedInExile),
                "permanentTypesInGraveyard" => new Quantity(0, QuantityKind.PermanentTypesInYourGraveyard),
                "cardTypesYouSacrificedThisTurn" => new Quantity(0, QuantityKind.CardTypesYouSacrificedThisTurn),
                "counterKindsOnSelf" => new Quantity(0, QuantityKind.CounterKindsOnSource),
                "playersWhoLostLifeThisTurn" => new Quantity(0, QuantityKind.PlayersWhoLostLifeThisTurn),
                "opponentsWhoLostLifeThisTurn" => new Quantity(0, QuantityKind.OpponentsWhoLostLifeThisTurn),
                "greatestPowerAsCast" => new Quantity(0, QuantityKind.GreatestPowerAsCast),
                "triggeredCounterCount" => new Quantity(0, QuantityKind.TriggeredCounterCount),
                "sacrificedManaValue" => new Quantity(0, QuantityKind.SacrificedManaValue),
                "damageToOpponentsThisTurn" => new Quantity(0, QuantityKind.DamageToOpponentsThisTurn),
                "sourceDamageToTriggeredPlayerThisTurn" => new Quantity(0, QuantityKind.SourceDamageToTriggeredPlayerThisTurn),
                "opponentsCombatDamagedBySelfOrDragon" => new Quantity(0, QuantityKind.OpponentsCombatDamagedBySourceOrDragon),
                _ => null,
            };
        if (e.ValueKind != JsonValueKind.Object) return null;
        if (e.TryGetProperty("manaValue", out var mv) && mv.ValueKind == JsonValueKind.String && mv.GetString() == "exiled")
            return new Quantity(0, QuantityKind.ExiledManaValue);
        if (e.TryGetProperty("enteredThisTurn", out var ett))
            return new Quantity(0, e.TryGetProperty("evenIfGone", out var etg) && etg.GetBoolean() ? QuantityKind.EnteredThisTurnEver : QuantityKind.EnteredThisTurnCount,
                ParseFilter(ett, ControllerFilter.Any));
        if (e.TryGetProperty("opponentsControlling", out var opc))
            return new Quantity(0, QuantityKind.OpponentsControlling, ParseFilter(opc, ControllerFilter.Any));
        if (e.TryGetProperty("creatureTypesAmongYours", out var ctay)) return new Quantity(ctay.GetInt32(), QuantityKind.CreatureTypesAmongYours);
        if (e.TryGetProperty("affectedCreatureTypes", out var act)) return new Quantity(act.GetInt32(), QuantityKind.AffectedCreatureTypes);
        if (e.TryGetProperty("divide", out var divide))
            return new Quantity(e.GetProperty("by").GetInt32(), QuantityKind.Per) { Parts = new[] { ParseQuantity(divide) } };
        if (e.TryGetProperty("absDiff", out var adiff))
            return new Quantity(0, QuantityKind.AbsoluteDifference) { Parts = adiff.EnumerateArray().Select(ParseQuantity).ToList() };
        if (e.TryGetProperty("diff", out var diff))
            return new Quantity(0, QuantityKind.Difference) { Parts = diff.EnumerateArray().Select(ParseQuantity).ToList() };
        return null;
    }
}
