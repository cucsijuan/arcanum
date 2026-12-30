// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;

namespace Arcanum.Data.Scripts;

/// <summary>The "Apex" vocabulary (docs/card-scripts.md).</summary>
public static partial class CardScriptParser
{
    /// <summary>Null when the effect isn't one of these.</summary>
    private static Effect? ParseApexEffect(JsonElement e)
    {
        List<CounterKind> Kinds(JsonElement list) => list.EnumerateArray().Select(k => ParseCounterKind(k.GetString())).ToList();
        if (e.TryGetProperty("randomMissingCounter", out var missing))
            return new AddRandomMissingCounter(Kinds(missing), e.TryGetProperty("what", out var what) ? ParseSubject(what) : Subject.Self);
        if (e.TryGetProperty("flickerAnyNumber", out var flicker)) return new FlickerAnyNumber(ParseFilter(flicker, ControllerFilter.You));
        if (e.TryGetProperty("moveAnyCountersFromAmong", out var from)) return new MoveAnyCountersFromAmong(ParseFilter(from, ControllerFilter.You), ParseSubject(e.GetProperty("to")));
        if (e.TryGetProperty("revealTopOnePerKeyword", out var reveal))
            return new RevealTopChooseOneForEachKeyword(reveal.GetInt32(), e.GetProperty("keywords").EnumerateArray().Select(k => ParseKeyword(k.GetString()!)).ToList());
        if (e.TryGetProperty("keywordCountersForGraveyard", out var graveyard)) return new KeywordCountersForGraveyard(Kinds(graveyard));
        if (e.TryGetProperty("protectionFromPlayerUntilYourNextTurn", out var player)) return new ProtectionFromPlayerUntilYourNextTurn(ParseSubject(player));
        if (e.TryGetProperty("bounceUnlessControllerHasYouDraw", out var gambit)) return new ReturnUnlessControllerHasYouDraw(ParseSubject(gambit));
        if (e.TryGetProperty("eachChoosesFromGraveyardForYou", out var dredge))
            return new EachChoosesFromGraveyardForYou(e.TryGetProperty("who", out var who) ? ParseSubject(who) : ParseSubject("opponents"), ParseFilter(dredge, ControllerFilter.Any));
        return null;
    }

    /// <summary>The card-wide rules of this vocabulary; null when the script has none.</summary>
    private static ApexRules? ParseApex(JsonElement root)
    {
        var rules = new ApexRules
        {
            EntersWithCounterChoice = root.TryGetProperty("entersWithCounterChoice", out var choice) ? choice.EnumerateArray().Select(k => ParseCounterKind(k.GetString())).ToList() : null,
            EntersWithCounterChoices = root.TryGetProperty("entersWithCounterChoices", out var choices) ? choices.GetInt32() : 1,
            PreventsNoncombatDamageToSelfForCounters = Bool(root, "preventsNoncombatDamageToSelfForCounters"),
            YourCreaturesLethalDamageByPower = Bool(root, "yourCreaturesLethalDamageByPower"),
            CyclingDrawsCastSharedTypeInstead = Bool(root, "cyclingDrawsCastSharedTypeInstead"),
            FirstCyclingEachTurnFree = Bool(root, "firstCyclingEachTurnFree"),
            PlayersCantCastChosenCardType = Bool(root, "playersCantCastChosenCardType"),
            OneAttackerEachCombat = Bool(root, "oneAttackerEachCombat"),
            OneBlockerEachCombat = Bool(root, "oneBlockerEachCombat"),
            CopiesOfYourSpellsPlusOne = Bool(root, "copiesOfYourSpellsPlusOne"),
            SpendAnyColorOnOwnAbilities = Bool(root, "spendAnyColorOnOwnAbilities"),
            ChoosesColorAsAttached = Bool(root, "choosesColorAsAttached"),
            // { "playsCardsYouExiledWithCounter": { "kind": "fetch", "spells": filter } }
            PlaysCardsYouExiledWithCounter = root.TryGetProperty("playsCardsYouExiledWithCounter", out var exiled)
                ? (ParseCounterKind(exiled.GetProperty("kind").GetString()), ParseFilter(exiled.GetProperty("spells"), ControllerFilter.Any)) : null,
        };
        return rules == new ApexRules() ? null : rules;
    }

    /// <summary>"companion": the name of a condition, or { "among": cards, "each": cards, "differentNames", "shareCardType", "extraCards": N }.</summary>
    private static CompanionCondition ParseCompanion(JsonElement companion)
    {
        if (companion.ValueKind == JsonValueKind.String)
            return string.Equals(companion.GetString(), "noRepeatedManaSymbols", StringComparison.OrdinalIgnoreCase) ? new CompanionCondition { NoRepeatedManaSymbols = true }
                : throw new FormatException($"Unknown companion condition '{companion.GetString()}'.");
        return new CompanionCondition
        {
            Among = companion.TryGetProperty("among", out var among) ? Cards(among) : null,
            Each = companion.TryGetProperty("each", out var each) ? Cards(each) : null,
            DifferentNames = Bool(companion, "differentNames"),
            ShareCardType = Bool(companion, "shareCardType"),
            ExtraCards = companion.TryGetProperty("extraCards", out var extra) ? extra.GetInt32() : 0,
        };

        static CompanionCards Cards(JsonElement c) => new()
        {
            Types = c.TryGetProperty("types", out var types) ? ParseTypes(types) : CardType.None,
            NotTypes = c.TryGetProperty("not", out var not) ? ParseTypes(not) : CardType.None,
            Subtypes = c.TryGetProperty("subtypes", out var subtypes) ? subtypes.EnumerateArray().Select(s => s.GetString()!).ToList() : null,
            MinManaValue = c.TryGetProperty("minManaValue", out var least) ? least.GetInt32() : null,
            MaxManaValue = c.TryGetProperty("maxManaValue", out var most) ? most.GetInt32() : null,
            ManaValueParity = Bool(c, "evenManaValue") ? "even" : Bool(c, "oddManaValue") ? "odd" : null,
            HasActivatedAbility = Bool(c, "hasActivatedAbility"),
        };
    }
}
