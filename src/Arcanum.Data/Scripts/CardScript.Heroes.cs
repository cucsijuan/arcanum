// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Engine.Abilities;

namespace Arcanum.Data.Scripts;

/// <summary>Vocabulary for the effects in <see cref="HeroesEffect"/> (see "Heroes, summons and jobs" in docs/card-scripts.md).</summary>
public static partial class CardScriptParser
{
    /// <summary>
    /// { "searchLibraryOrGraveyard": filter }, { "putSourceCountersOn": "target" }, { "attachFormerlyAttached": "target", "filter": f }.
    /// Null when the effect isn't one of these.
    /// </summary>
    private static Effect? ParseHeroesEffect(JsonElement e)
    {
        if (e.TryGetProperty("flipCoin", out _) && (e.TryGetProperty("heads", out _) || e.TryGetProperty("tails", out _)))
            return new FlipCoin(e.TryGetProperty("heads", out var heads) ? EffectList(heads) : Array.Empty<Effect>(), e.TryGetProperty("tails", out var tails) ? EffectList(tails) : Array.Empty<Effect>())
                { HeadsOrTails = true };
        if (e.TryGetProperty("flipCoin", out _))
            return new FlipCoin(e.TryGetProperty("won", out var won) ? EffectList(won) : Array.Empty<Effect>(), e.TryGetProperty("lost", out var lost) ? EffectList(lost) : Array.Empty<Effect>());
        if (e.TryGetProperty("chooseNumber", out var chn)) return new ChooseNumber(chn[0].GetInt32(), chn[1].GetInt32());
        if (e.TryGetProperty("castFromHandFreeThisTurn", out _)) return new CastFromHandFreeThisTurn();
        if (e.TryGetProperty("cantBlockThisCombat", out var cbtc)) return new CantBlockThisCombat(ParseSubject(cbtc));
        if (e.TryGetProperty("assignsNoCombatDamageThisCombat", out _)) return new AssignsNoCombatDamageThisCombat();
        if (e.TryGetProperty("extraLoyaltyActivationEachPlaneswalker", out _)) return new ExtraLoyaltyActivationEachPlaneswalker();
        if (e.TryGetProperty("copyAbility", out var cab))
            return new CopyAbility(ParseSubject(cab), e.TryGetProperty("count", out var cac) ? ParseQuantity(cac) : 1);
        if (e.TryGetProperty("additionalEndStep", out var aes)) return new AdditionalEndStep(aes.ValueKind == JsonValueKind.String && aes.GetString() == "ifFirst");
        if (e.TryGetProperty("additionalUpkeepStep", out _)) return new AdditionalUpkeepStep();
        if (e.TryGetProperty("additionalUpkeepsAfterPhase", out var aup)) return new AdditionalUpkeepsAfterPhase(ParseQuantity(aup));
        if (e.TryGetProperty("additionalBeginningPhase", out _)) return new AdditionalBeginningPhase();
        if (e.TryGetProperty("ownerMayCastWhileExiled", out var omc)) return new OwnerMayCastWhileExiled(ParseSubject(omc), Bool(e, "free"));
        if (e.TryGetProperty("unattachWhenControlLost", out var uwc)) return new UnattachWhenControlLost(ParseSubject(uwc));
        if (e.TryGetProperty("revealAndAlternate", out var raa)) return new RevealAndAlternate(raa.GetInt32());
        if (e.TryGetProperty("rememberChosen", out _)) return new RememberChosen();
        if (e.TryGetProperty("exileTop", out var ext))
            return new ExileTop(ParseQuantity(ext), e.TryGetProperty("who", out var exw) ? ParseSubject(exw) : Subject.You)
            {
                PlayableDuringLoreTurns = e.TryGetProperty("playableDuringLoreTurns", out var pdl) && pdl.GetBoolean(),
                Linked = e.TryGetProperty("linked", out var etl) && etl.GetBoolean(),
                AndAtRandomFrom = e.TryGetProperty("andAtRandomFrom", out var eta)
                    ? eta.EnumerateArray().Select(z => Enum.Parse<Engine.State.Zone>(z.GetString()!, ignoreCase: true)).ToList() : null,
                FaceDown = e.TryGetProperty("faceDown", out var etfd) && etfd.GetBoolean(),
                UntilTotalManaValue = e.TryGetProperty("untilTotalManaValue", out var etu) ? etu.GetInt32() : 0,
                OwnerMayPlayUntilEndOfTheirNextTurn = e.TryGetProperty("ownerMayPlayUntilEndOfNextTurn", out var etop) && etop.GetBoolean(),
            };
        if (e.TryGetProperty("nextCreatureSpell", out var ncs))
            return new NextCreatureSpell(ncs.TryGetProperty("haste", out var nh) && nh.GetBoolean(), ncs.TryGetProperty("counters", out var nc) ? nc.GetInt32() : 0)
            {
                Type = ncs.TryGetProperty("type", out var nt) ? nt.GetString() : null,
                Uncounterable = ncs.TryGetProperty("uncounterable", out var nun) && nun.GetBoolean(),
                Flash = ncs.TryGetProperty("flash", out var nfl) && nfl.GetBoolean(),
            };
        if (e.TryGetProperty("eachExilesTopPlayLesser", out _)) return new EachExilesTopPlayLesser();
        if (e.TryGetProperty("removeCounterFromAnyNumber", out var rca))
            return new RemoveCounterFromAnyNumber(ParseFilter(rca, ControllerFilter.You), ParseCounterKind(e.TryGetProperty("kind", out var rck) ? rck.GetString() : null));
        if (e.TryGetProperty("exileRandomPermanentCardCopyTapped", out _)) return new ExileRandomPermanentCardCopyTapped();
        if (e.TryGetProperty("countersUpTo", out var cut))
            return new CountersUpTo(cut.GetInt32(), ParseCounterKind(e.TryGetProperty("kind", out var cuk) ? cuk.GetString() : null), e.TryGetProperty("what", out var cuw) ? ParseSubject(cuw) : Subject.Self);
        if (e.TryGetProperty("attachAnyNumber", out var aan)) return new AttachAnyNumber(ParseFilter(aan, ControllerFilter.You), e.TryGetProperty("to", out var aat) ? ParseSubject(aat) : Subject.TargetAt(0));
        if (e.TryGetProperty("shuffleFromGraveyard", out var sfg))
            return new ShuffleFromGraveyard(ParseFilter(sfg, ControllerFilter.Any)) { UpTo = e.TryGetProperty("upTo", out var sfu) ? ParseQuantity(sfu) : null };
        if (e.TryGetProperty("lookHandLandsGraveyard", out var lhl)) return new LookHandLandsGraveyard(ParseQuantity(lhl));
        if (e.TryGetProperty("doubleDamageUntilYourNextTurn", out var ddy)) return new DoubleDamageToPlayerUntilYourNextTurn(ParseSubject(ddy));
        if (e.TryGetProperty("eachDealsDamageEqualToPower", out var edp)) return new EachDealsDamageEqualToPower(ParseSubject(edp), e.TryGetProperty("to", out var edt) && edt.GetString() is not ("itself" or "itsController" or "attachedTo") ? ParseSubject(edt) : Subject.TargetAt(0))
            {
                ToItself = e.TryGetProperty("to", out var edi) && edi.GetString() == "itself",
                ToItsController = e.TryGetProperty("to", out var edc) && edc.GetString() == "itsController",
                ToAttached = e.TryGetProperty("to", out var eda2) && eda2.GetString() == "attachedTo",
                Amount = e.TryGetProperty("amount", out var eda) ? eda.GetInt32() : null,
            };
        if (e.TryGetProperty("doublePower", out var dpw)) return new MultiplyPower(ParseSubject(dpw), 2, false);
        if (e.TryGetProperty("triplePowerAndToughness", out var tpt)) return new MultiplyPower(ParseSubject(tpt), 3, true);
        if (e.TryGetProperty("becomeLicidAura", out var bla)) return new BecomeLicidAura(Arcanum.Engine.Mana.ManaCost.Parse(bla.GetString()!)) { Curse = e.TryGetProperty("curse", out var blc) && blc.GetBoolean() };
        if (e.TryGetProperty("flip", out var flp) && flp.ValueKind == JsonValueKind.String) return new Flip(ParseSubject(flp.GetString()));
        if (e.TryGetProperty("bothSecretlyChooseCreatureToSacrifice", out var bsc)) return new BothSecretlyChooseCreatureToSacrifice(ParseSubject(bsc));
        if (e.TryGetProperty("gainsBloodthirst", out var gbt)) return new GainsBloodthirst(ParseSubject(e.GetProperty("what")), gbt.GetInt32());
        if (e.TryGetProperty("entersWithAdditionalCounters", out var ewac)) return new EntersWithAdditionalCounters(ParseSubject(ewac), ParseQuantity(e.GetProperty("count")))
            { Kind = ParseCounterKind(e.TryGetProperty("kind", out var ewk) ? ewk.GetString() : null) };
        if (e.TryGetProperty("thisSpellOntoBattlefieldTransformed", out var tsb))
            return new ThisSpellOntoBattlefieldTransformed(tsb.ValueKind == JsonValueKind.String ? ParseCounterKind(tsb.GetString()) : null);
        if (e.TryGetProperty("unattachAtNextEndStep", out _)) return new UnattachAtNextEndStep();
        if (e.TryGetProperty("unattach", out var unat)) return new Unattach(ParseSubject(unat)); // "Unattach this permanent" (reconfigure)
        if (e.TryGetProperty("castExiledNow", out var cen))
            return new CastExiledNow(ParseSubject(cen), e.TryGetProperty("else", out var cel) ? EffectList(cel) : Array.Empty<Effect>())
            {
                OneOf = e.TryGetProperty("oneOf", out var ceo) ? ParseFilter(ceo, ControllerFilter.Any) : null,
                AnyMana = e.TryGetProperty("anyMana", out var cea) && cea.GetBoolean(),
                BottomInstead = e.TryGetProperty("bottomInstead", out var ceb) && ceb.GetBoolean(),
            };
        if (e.TryGetProperty("playableThisTurn", out var ptt))
            return new PlayableThisTurn(ParseSubject(ptt), e.TryGetProperty("anyMana", out var pam) && pam.GetBoolean())
            {
                UntilEndOfYourNextTurn = e.TryGetProperty("untilEndOfYourNextTurn", out var pun) && pun.GetBoolean(),
                OwnedOnly = e.TryGetProperty("ownedOnly", out var pow) && pow.GetBoolean(),
                Filter = e.TryGetProperty("filter", out var ptf) ? ParseFilter(ptf, ControllerFilter.Any) : null,
                WithoutPaying = e.TryGetProperty("free", out var ptfr) && ptfr.GetBoolean(),
            };
        if (e.TryGetProperty("meld", out _)) return new Meld();
        if (e.TryGetProperty("handToTop", out var htt)) return new HandToTop(htt.GetInt32());
        if (e.TryGetProperty("commanderToHand", out _)) return new CommanderToHand();
        if (e.TryGetProperty("damageRandomOpponent", out var dro)) return new DamageRandomOpponent(ParseQuantity(dro));
        if (e.TryGetProperty("addManaOneColor", out var amo1)) return new AddManaOfOneColor(ParseQuantity(amo1), e.TryGetProperty("optional", out var amop) && amop.GetBoolean())
            {
                OnlyFor = e.TryGetProperty("onlyFor", out var amof) ? CardScriptParser.ParseOnlyFor(amof) : null,
                AbilitiesToo = e.TryGetProperty("abilitiesToo", out var amat) && amat.GetBoolean(),
                AnyAbility = e.TryGetProperty("anyAbility", out var amaa) && amaa.GetBoolean(),
                EquipToo = e.TryGetProperty("equipToo", out var amet) && amet.GetBoolean(),
                UntilEndOfTurn = e.TryGetProperty("untilEndOfTurn", out var amue) && amue.GetBoolean(),
                Who = e.TryGetProperty("who", out var amw) ? ParseSubject(amw) : null,
            };
        if (e.TryGetProperty("rollDie", out var rd)) return new RollDie(rd.GetInt32());
        if (e.TryGetProperty("exileUntilLesserCastFree", out var eul))
            return new ExileUntilLesserCastFree(ParseFilter(eul, ControllerFilter.Any)) { UntilEndOfTurn = e.TryGetProperty("untilEndOfTurn", out var eue) && eue.GetBoolean() };
        if (e.TryGetProperty("revealOnePerCardType", out var rop)) return new RevealOnePerCardType(rop.GetInt32());
        if (e.TryGetProperty("revealOnePerColorPair", out var rocp)) return new RevealOnePerColorPair(rocp.GetInt32());
        if (e.TryGetProperty("ninjutsuEnter", out _)) return new NinjutsuEnter();
        if (e.TryGetProperty("searchLibraryOrGraveyard", out var slg)) return new SearchLibraryOrGraveyard(ParseFilter(slg, ControllerFilter.Any))
        {
            ToBattlefield = e.TryGetProperty("to", out var slgt) && slgt.GetString() == "battlefield",
            WithCounters = e.TryGetProperty("counters", out var slgc) ? ParseQuantity(slgc) : null,
            MaxManaValueFrom = e.TryGetProperty("maxManaValue", out var slgm) ? ParseQuantity(slgm) : null,
            AttachTo = e.TryGetProperty("attachTo", out var slga) ? ParseSubject(slga.GetString()) : null,
        };
        if (e.TryGetProperty("putSourceCountersOn", out var psc)) return new PutSourceCountersOn(ParseSubject(psc));
        if (e.TryGetProperty("attachFormerlyAttached", out var afa))
            return new AttachFormerlyAttached(ParseSubject(afa), e.TryGetProperty("filter", out var aff) ? ParseFilter(aff, ControllerFilter.Any) : null);
        return null;
    }

    /// <summary>{ "manaValueSum": filter }, "controlGainedThisWay". Null when the quantity isn't one of these.</summary>
    private static Quantity? ParseHeroesQuantity(JsonElement e)
    {
        if (e.ValueKind == JsonValueKind.String)
            return e.GetString() switch
            {
                "controlGainedThisWay" => new Quantity(0, QuantityKind.ControlGainedThisWay),
                "foundManaValue" => new Quantity(0, QuantityKind.FoundManaValue),
                "discardedPower" => new Quantity(0, QuantityKind.DiscardedPower),
                "discardedManaValue" => new Quantity(0, QuantityKind.DiscardedManaValue),
                "cardTypesAmongDiscarded" => new Quantity(0, QuantityKind.CardTypesAmongDiscarded),
                "cardTypesAmongSpellsCastThisTurn" => new Quantity(0, QuantityKind.CardTypesAmongSpellsCastThisTurn),
                "creaturesDiedThisTurn" => new Quantity(0, QuantityKind.CreaturesDiedThisTurn),
                "timesYouCycledThisName" => new Quantity(0, QuantityKind.TimesYouCycledThisName),
                "countersRemovedThisWay" => new Quantity(0, QuantityKind.CountersRemovedThisWay),
                "spellsAndAbilitiesCounteredThisWay" => new Quantity(0, QuantityKind.SpellsAndAbilitiesCounteredThisWay),
                "rolled" => new Quantity(0, QuantityKind.Rolled),
                "opponentsDealtCombatDamage" => new Quantity(0, QuantityKind.OpponentsDealtCombatDamage),
                _ => null,
            };
        if (e.ValueKind != JsonValueKind.Object) return null;
        if (e.TryGetProperty("manaValueSum", out var mvs)) return new Quantity(0, QuantityKind.ManaValueSum, ParseFilter(mvs));
        if (e.TryGetProperty("found", out var fnd)) return new Quantity(0, QuantityKind.FoundMatching, ParseFilter(fnd, ControllerFilter.Any));
        return null;
    }
}
