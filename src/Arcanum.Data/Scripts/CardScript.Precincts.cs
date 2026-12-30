// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;

namespace Arcanum.Data.Scripts;

/// <summary>The "Precincts" vocabulary (docs/card-scripts.md).</summary>
public static partial class CardScriptParser
{
    /// <summary>Null when the effect isn't one of these.</summary>
    private static Effect? ParsePrecinctsEffect(JsonElement e)
    {
        if (e.TryGetProperty("flipCoinForEach", out var each))
            return new FlipCoinForEach(ParseFilter(each, ControllerFilter.Any),
                e.TryGetProperty("heads", out var heads) ? EffectList(heads) : Array.Empty<Effect>(),
                e.TryGetProperty("tails", out var tails) ? EffectList(tails) : Array.Empty<Effect>());
        if (e.TryGetProperty("flipUntilYouLose", out _)) return new FlipUntilYouLose();
        if (e.TryGetProperty("opponentLeavesInGraveyard", out var leaves)) return new OpponentLeavesInGraveyard(leaves.GetInt32(), ParseSubject(e.GetProperty("of")));
        if (e.TryGetProperty("exileOnResolutionThenToHand", out _)) return new ExileOnResolutionThenToHand();
        if (e.TryGetProperty("reanimateOneOfEach", out var one)) return new ReturnOneOfEachToBattlefield(one.EnumerateArray().Select(f => ParseFilter(f, ControllerFilter.Any)).ToList());
        if (e.TryGetProperty("youChooseAttackersThisTurn", out _)) return new YouChooseAttackersThisTurn();
        if (e.TryGetProperty("revealTopOpponentChooses", out var opponentPicks)) return new RevealTopOpponentChoosesToHand(opponentPicks.GetInt32(), ParseCounterKind(e.GetProperty("restCounter").GetString()));
        if (e.TryGetProperty("putExiledIntoHand", out var fromExile)) return new PutExiledIntoHand(ParseFilter(fromExile, ControllerFilter.Any));
        if (e.TryGetProperty("revealHandForChosenName", out var namedHand)) return new RevealHandForChosenName(ParseSubject(namedHand), EffectList(e.GetProperty("effects")));
        return null;
    }

    /// <summary>The card-wide rules of this vocabulary; null when the script has none.</summary>
    private static PrecinctRules? ParsePrecincts(JsonElement root)
    {
        var rules = new PrecinctRules
        {
            YouCantCastNoncreatureSpells = Bool(root, "youCantCastNoncreatureSpells"),
            YouCantPlayFromHand = Bool(root, "youCantPlayFromHand"),
            OpponentsNoncreatureSpellsUpToTheirLands = Bool(root, "opponentsNoncreatureSpellsUpToTheirLands"),
            GraveyardCardsUntargetableByOpponents = root.TryGetProperty("graveyardCardsUntargetableByOpponents", out var graveyard) ? ParseFilter(graveyard, ControllerFilter.Any) : null,
            OpponentsCantPlayLandsFromGraveyards = Bool(root, "opponentsCantPlayLandsFromGraveyards"),
            MayRevealFirstDrawEachTurn = Bool(root, "mayRevealFirstDrawEachTurn"),
            PreventsDamageRemovingThatManyCounters = Bool(root, "preventsDamageRemovingThatManyCounters"),
            EntersUnderOpponentsControl = Bool(root, "entersUnderOpponentsControl"),
            YourInstantSorcerySpellsHaveDeathtouch = Bool(root, "yourInstantSorcerySpellsHaveDeathtouch"),
            CombatDamageToPlayersCountersAndMill = Bool(root, "combatDamageToPlayersCountersAndMill"),
            // { "entersMayReturn": { "filter": f, "counters": 1 } }
            EntersMayReturn = root.TryGetProperty("entersMayReturn", out var back) ? (ParseFilter(back.GetProperty("filter"), ControllerFilter.You), back.GetProperty("counters").GetInt32()) : null,
        };
        return rules == new PrecinctRules() ? null : rules;
    }
}
