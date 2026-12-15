// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using System.Text.Json;
using Arcanum.Cards;
using Arcanum.Data.CardData;
using Arcanum.Data.Scripts;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>
/// Script vocabulary for vehicles, channel lands and costs paid by exiling or tapping any number: becoming crewed, costs reduced per
/// card exiled or creature tapped, quantities fixed as a spell is cast or counted per resolution, and statics about same-named creatures.
/// </summary>
public class MechCityVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string script, string cost = "", string? pt = null, string text = "", string? loyalty = null)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"mech-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["loyalty"] = loyalty,
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    private static List<CardId> Mountains(Scenario s, int n)
    {
        var ids = new List<CardId>();
        for (int i = 0; i < n; i++) ids.Add(s.Add(P0, GenericCards.Mountain));
        return ids;
    }

    private static CardId PutInGraveyard(Scenario s, PlayerId owner, CardDefinition card)
    {
        var id = s.InHand(owner, card);
        var player = s.Game.State.GetPlayer(owner);
        player.Hand.Remove(id);
        player.Graveyard.Add(id);
        s.Card(id).Zone = Zone.Graveyard;
        return id;
    }

    [Fact]
    public async Task AVehicleBecomesCrewedWhenItsCrewAbilityResolves()
    {
        var s = new Scenario();
        var walker = s.Add(P0, Make("Test Walker", "Artifact — Vehicle", """
            { "abilities": [{ "trigger": "becomesCrewed", "effects": [{ "gainLife": 3 }], "text": "Whenever this Vehicle becomes crewed, you gain 3 life." }] }
            """, "{3}", "4/4", "Whenever this Vehicle becomes crewed, you gain 3 life.\nCrew 2"));
        s.Add(P0, Scenario.Creature("Test Pilot", 2, 2));
        bool crewed = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!crewed && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == walker) is { } crew) { crewed = true; return crew; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.True(crewed);
        Assert.Equal(23, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task ExilingCardsFromHandAsTheSpellIsCastTakesTwoOffEach()
    {
        var s = new Scenario();
        var mountains = Mountains(s, 1);
        var flareA = s.InHand(P0, Make("Red Flare", "Instant", """{ "spell": { "effects": [{ "gainLife": 0 }] } }""", "{R}"));
        var flareB = s.InHand(P0, Make("Red Spark", "Instant", """{ "spell": { "effects": [{ "gainLife": 0 }] } }""", "{R}"));
        var march = s.InHand(P0, Make("Ember March", "Sorcery", """
            { "additionalExileFromHandAny": { "colors": ["R"] }, "spell": { "effects": [{ "damage": 3, "to": "opponents" }] } }
            """, "{4}{R}"));
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == march) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(17, s.Game.State.GetPlayer(P1).Life);
        Assert.Equal(Zone.Exile, s.Card(flareA).Zone);
        Assert.Equal(Zone.Exile, s.Card(flareB).Zone);
        Assert.True(s.Card(mountains[0]).Tapped); // {R} after {4} less
    }

    [Fact]
    public async Task TappingCreaturesAsTheSpellIsCastTakesOneOffEach()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var crew = new[] { s.Add(P0, Scenario.Creature("Test Hand A", 1, 1)), s.Add(P0, Scenario.Creature("Test Hand B", 1, 1)), s.Add(P0, Scenario.Creature("Test Hand C", 1, 1)) };
        var blast = s.InHand(P0, Make("Gathered Blast", "Sorcery", """
            { "additionalTapAny": { "types": ["creature"] }, "spell": { "effects": [{ "damage": 4, "to": "opponents" }] } }
            """, "{3}{R}"));
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == blast) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(16, s.Game.State.GetPlayer(P1).Life);
        Assert.All(crew, id => Assert.True(s.Card(id).Tapped));
    }

    [Fact]
    public async Task AnAsCastQuantityIsTheCountWhenTheSpellWasCast()
    {
        var s = new Scenario();
        Mountains(s, 1);
        s.Add(P0, Scenario.Creature("Test Hand A", 1, 1));
        s.Add(P0, Scenario.Creature("Test Hand B", 1, 1));
        var tally = s.InHand(P0, Make("Tally Up", "Instant", """
            { "asCastQuantity": { "count": { "types": ["creature"], "controller": "you" } }, "spell": { "effects": [{ "gainLife": "asCastQuantity" }] } }
            """, "{R}"));
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == tally) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task TimesThisResolvedThisTurnCountsTheResolutionInProgress()
    {
        var s = new Scenario();
        var drum = s.Add(P0, Make("Test Drum", "Artifact", """
            { "abilities": [{ "cost": "{0}", "effects": [{ "gainLife": "timesThisResolvedThisTurn" }] }] }
            """));
        int uses = 0;
        s.Attacker.Act = (_, legal) =>
        {
            if (uses < 2 && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == drum) is { } use) { uses++; return use; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(23, s.Game.State.GetPlayer(P0).Life); // 1, then 2
    }

    [Fact]
    public async Task CreaturesGetBonusesForOtherCreaturesWithTheirName()
    {
        var s = new Scenario();
        s.Add(P0, Make("Test Mirror", "Artifact", """
            { "abilities": [{ "static": { "affects": "creatures:you", "filter": { "token": false }, "pump": ["otherCreaturesYouControlNamedLikeAffected", "otherCreaturesYouControlNamedLikeAffected"] } }] }
            """));
        var twinA = s.Add(P0, Scenario.Creature("Test Twin", 1, 1));
        var twinB = s.Add(P0, Scenario.Creature("Test Twin", 1, 1));
        var loner = s.Add(P0, Scenario.Creature("Test Loner", 1, 1));
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(2, s.Card(twinA).Power);
        Assert.Equal(2, s.Card(twinB).Toughness);
        Assert.Equal(1, s.Card(loner).Power);
    }

    [Fact]
    public async Task ReconfigureFromRulesTextAttachesAsASorcery()
    {
        var s = new Scenario();
        Mountains(s, 2);
        var gear = s.Add(P0, Make("Test Gear Hound", "Artifact Creature — Equipment Dog", """
            { "abilities": [{ "static": { "affects": "equipped", "pump": [2, 0] }, "text": "Equipped creature gets +2/+0." }] }
            """, "{1}", "1/1", "Equipped creature gets +2/+0.\nReconfigure {2}"));
        var bearer = s.Add(P0, Scenario.Creature("Test Bearer", 2, 2));
        bool attached = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!attached && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == gear) is { } attach) { attached = true; return attach; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(bearer, s.Card(gear).AttachedTo);
        Assert.False(s.Card(gear).IsCreature);
        Assert.Equal(4, s.Card(bearer).Power);
    }

    [Fact]
    public async Task AnEquippedCreatureThatGrantsYouCantLoseKeepsItsControllerInTheGameAtZeroLife()
    {
        var s = new Scenario();
        var gear = s.Add(P0, Make("Test Lifeline", "Artifact — Equipment", """
            { "abilities": [
                { "static": { "affects": "equipped", "grantsReplaces": ["YouCantLose"] } },
                { "cost": "{0}", "sorcery": true, "targets": ["creature:you"], "effects": [{ "attach": "target" }] }
            ] }
            """, "{0}"));
        var bearer = s.Add(P0, Scenario.Creature("Test Bearer", 2, 2));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        bool equipped = false, drained = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!equipped && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == gear) is { } equip) { equipped = true; return equip; }
            if (equipped && !drained && s.Card(gear).AttachedTo == bearer) { drained = true; s.Game.State.GetPlayer(P0).Life = 0; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        var player = s.Game.State.GetPlayer(P0);
        Assert.True(drained);
        Assert.Equal(0, player.Life);
        Assert.False(player.HasLost);
    }

    [Fact]
    public async Task ATargetFilterWithMaxToughnessFromCountOnlyOffersCreaturesNoTougherThanTheCount()
    {
        var s = new Scenario();
        var relic = s.Add(P0, Make("Test Relic", "Artifact", """
            { "abilities": [{ "cost": "{0}", "targets": [{ "kind": "creature", "filter": { "maxToughnessFrom": { "count": { "types": ["artifact"], "controller": "you" } } }, "text": "t" }], "effects": [{ "destroy": "target" }] }] }
            """));
        var big = s.Add(P1, Scenario.Creature("Test Big", 3, 3));
        var small = s.Add(P1, Scenario.Creature("Test Small", 1, 1));
        var offered = new List<CardId?>();
        s.Attacker.Targets = (v, r) => { offered.AddRange(r.LegalAt(0).Select(t => t.Card)); return TestController.FirstAllowed(v, r); };
        bool used = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!used && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == relic) is { } use) { used = true; return use; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(new CardId?[] { small }, offered);
        Assert.Equal(Zone.Battlefield, s.Card(big).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(small).Zone);
    }

    [Fact]
    public async Task ATargetFilterWithMaxManaValueFromCountOnlyOffersCardsNoMoreExpensiveThanTheCount()
    {
        var s = new Scenario();
        Mountains(s, 2);
        var gauge = s.Add(P0, Make("Test Gauge", "Artifact", """
            { "abilities": [{ "cost": "{0}", "targets": [{ "kind": "creature", "filter": { "maxManaValueFrom": { "count": { "types": ["land"], "controller": "you" } } }, "text": "t" }], "effects": [{ "destroy": "target" }] }] }
            """));
        var four = s.Add(P1, Make("Test Four", "Creature — Beast", "{}", "{4}", "4/4"));
        var two = s.Add(P1, Make("Test Two", "Creature — Beast", "{}", "{2}", "2/2"));
        var offered = new List<CardId?>();
        s.Attacker.Targets = (v, r) => { offered.AddRange(r.LegalAt(0).Select(t => t.Card)); return TestController.FirstAllowed(v, r); };
        bool used = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!used && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == gauge) is { } use) { used = true; return use; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(new CardId?[] { two }, offered);
        Assert.Equal(Zone.Battlefield, s.Card(four).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(two).Zone);
    }

    [Fact]
    public async Task AnEquippedCreatureThatBecomesBlockedMakesTheDefendingPlayerLoseOneLife()
    {
        var s = new Scenario();
        var gear = s.Add(P0, Make("Test Spur", "Artifact — Equipment", """
            { "abilities": [
                { "trigger": "equippedBecomesBlocked", "effects": [{ "damage": 1, "to": "defendingPlayer", "from": "triggered" }] },
                { "cost": "{0}", "sorcery": true, "targets": ["creature:you"], "effects": [{ "attach": "target" }] }
            ] }
            """, "{0}"));
        var bearer = s.Add(P0, Scenario.Creature("Test Bearer", 2, 2));
        s.Add(P1, Scenario.Creature("Test Wall", 0, 4));
        s.Defender.Block = (_, blockers, attackers) => attackers.Count > 0
            ? blockers.Take(1).Select(b => new BlockDeclaration(b, attackers[0])).ToList()
            : Array.Empty<BlockDeclaration>();
        bool equipped = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!equipped && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == gear) is { } equip) { equipped = true; return equip; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(bearer, s.Card(gear).AttachedTo);
        Assert.Equal(19, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task AnExiledCardThatCanNoLongerBePlayedAfterThePlayLimitStaysInExile()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var cascade = s.InHand(P0, Make("Test Cascade", "Sorcery", """
            { "spell": { "effects": [{ "exileTopPlayable": 3, "chooseOne": false, "playLimit": 2 }] } }
            """, "{R}"));
        var tricks = new[]
        {
            s.InHand(P0, Make("Test Trick A", "Instant", """{ "spell": { "effects": [{ "gainLife": 0 }] } }""", "{0}")),
            s.InHand(P0, Make("Test Trick B", "Instant", """{ "spell": { "effects": [{ "gainLife": 0 }] } }""", "{0}")),
            s.InHand(P0, Make("Test Trick C", "Instant", """{ "spell": { "effects": [{ "gainLife": 0 }] } }""", "{0}")),
        };
        bool restacked = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!restacked) { restacked = true; s.Restack(P0, tricks); }
            if (s.Card(cascade).Zone == Zone.Hand && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == cascade) is { } cast) return cast;
            if (legal.OfType<CastSpell>().FirstOrDefault(c => tricks.Contains(c.Card) && s.Card(c.Card).Zone == Zone.Exile) is { } play) return play;
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(2, tricks.Count(id => s.Card(id).Zone != Zone.Exile));
        Assert.Equal(1, tricks.Count(id => s.Card(id).Zone == Zone.Exile));
    }

    [Fact]
    public async Task ASpellWithXCanTargetOnlyCreaturesWithManaValueLessThanX()
    {
        var s = new Scenario();
        Mountains(s, 4);
        var four = s.Add(P1, Make("Test Four", "Creature — Beast", "{}", "{4}", "4/4"));
        var two = s.Add(P1, Make("Test Two", "Creature — Beast", "{}", "{2}", "2/2"));
        var shatter = s.InHand(P0, Make("Test Shatter", "Sorcery", """
            { "spell": { "targets": [{ "kind": "creature", "filter": { "manaValueLessThanX": true }, "text": "t" }], "effects": [{ "destroy": "target" }] } }
            """, "{X}{R}"));
        s.Attacker.Number = (_, _) => 3;
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == shatter) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(four).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(two).Zone);
    }

    [Fact]
    public async Task ASearchForASameNamedCreatureBringsTheCopyOntoTheBattlefieldTapped()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var echo = s.Add(P0, Scenario.Creature("Test Echo", 1, 1));
        var copy = s.InHand(P0, Scenario.Creature("Test Echo", 1, 1));
        var summon = s.InHand(P0, Make("Test Summon", "Sorcery", """
            { "spell": { "targets": ["creature"], "effects": [{ "search": { "types": ["creature"] }, "sameNameAs": "target", "to": "battlefield", "tapped": true }] } }
            """, "{R}"));
        s.Attacker.Choose = (_, req) => req.Options.Where(o => o.Id == copy).Select(o => o.Id).ToList(); // the search's choice
        bool restacked = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!restacked) { restacked = true; s.Restack(P0, copy); }
            return legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == summon) is { } cast ? cast : PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(copy).Zone);
        Assert.True(s.Card(copy).Tapped);
        Assert.Equal(Zone.Battlefield, s.Card(echo).Zone);
    }

    [Fact]
    public async Task DistributedCountersOnlyGoToCreaturesOfTheTargetedPlayer()
    {
        var s = new Scenario();
        var relic = s.Add(P0, Make("Test Distributor", "Artifact", """
            { "abilities": [{ "cost": "{0}", "targets": ["player"], "effects": [{ "distributeCountersAmong": { "types": ["creature"] }, "count": 2, "controlledBy": "target" }] }] }
            """));
        var mine = s.Add(P0, Scenario.Creature("Test Mine", 1, 1));
        var theirs = s.Add(P1, Scenario.Creature("Test Theirs", 1, 1));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        bool used = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!used && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == relic) is { } use) { used = true; return use; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(0, s.Card(mine).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(2, s.Card(theirs).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task AConditionIsTrueOnlyAfterAnEnchantmentWasPutIntoYourGraveyardFromTheBattlefieldThisTurn()
    {
        var s = new Scenario();
        var gauge = s.Add(P0, Make("Test Gauge", "Artifact", """
            { "abilities": [{ "cost": "{0}", "effects": [{ "if": "enchantmentPutIntoYourGraveyardFromBattlefieldThisTurn", "then": [{ "gainLife": 5 }] }] }] }
            """));
        var pact = s.Add(P0, Make("Test Pact", "Enchantment", """{ "abilities": [{ "cost": "sacrifice", "effects": [{ "gainLife": 0 }] }] }"""));
        int step = 0, before = 0;
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (step == 0 && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == gauge) is { } first) { step = 1; return first; }
            if (step == 1)
            {
                before = s.Game.State.GetPlayer(P0).Life;
                if (legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == pact) is { } sacrifice) { step = 2; return sacrifice; }
            }
            if (step == 2 && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == gauge) is { } second) { step = 3; return second; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(3, step);
        Assert.Equal(Zone.Graveyard, s.Card(pact).Zone);
        Assert.Equal(20, before);
        Assert.Equal(25, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task AnAttackTriggerCountsTheDefendingPlayersCreatureCardsInTheirGraveyard()
    {
        var s = new Scenario();
        s.Add(P0, Make("Test Raider", "Creature — Warrior", """
            { "abilities": [{ "trigger": "attacks", "effects": [{ "pump": [{ "graveyard": { "types": ["creature"] }, "of": "defendingPlayer" }, 0], "what": "self" }] }] }
            """, "", "2/2"));
        PutInGraveyard(s, P1, Scenario.Creature("Test Fallen A", 1, 1));
        PutInGraveyard(s, P1, Scenario.Creature("Test Fallen B", 1, 1));
        PutInGraveyard(s, P1, Make("Test Relic", "Artifact", "{}"));
        await s.RunUntilTurn();

        Assert.Equal(16, s.Game.State.GetPlayer(P1).Life); // 2 power and 2 more for the two creature cards
    }

    [Fact]
    public async Task ALoyaltyAbilityCanBeActivatedAtInstantSpeedOnTheTurnThePlaneswalkerEntered()
    {
        var s = new Scenario();
        Mountains(s, 3);
        var beacon = s.InHand(P0, Make("Test Beacon", "Legendary Planeswalker — Test", """
            { "loyaltyAtInstantSpeedIfEnteredThisTurn": true, "abilities": [{ "cost": "+1", "effects": [{ "gainLife": 1 }] }] }
            """, "{2}", null, "", "3"));
        var ping = s.InHand(P0, Make("Test Ping", "Instant", """{ "spell": { "effects": [{ "gainLife": 0 }] } }""", "{R}"));
        bool cast = false, pinged = false, activated = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!cast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == beacon) is { } play) { cast = true; return play; }
            if (cast && !pinged && s.Game.State.Stack.Count == 0 && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == ping) is { } spell) { pinged = true; return spell; }
            if (pinged && !activated && s.Game.State.Stack.Count > 0 && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == beacon) is { } use) { activated = true; return use; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.True(activated);
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task AnEntersTriggerThatNeedsEnteringFromHandDoesNothingWhenTheCreatureIsCast()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var arrival = s.InHand(P0, Make("Test Arrival", "Creature — Beast", """
            { "abilities": [{ "trigger": "enters", "if": { "sourceIs": { "enteredFromHand": true } }, "effects": [{ "gainLife": 2 }] }] }
            """, "{R}", "2/2"));
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == arrival) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(arrival).Zone);
        Assert.Equal(20, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task ACostReductionListTakesEveryEntryThatApplies()
    {
        var s = new Scenario();
        var lands = Mountains(s, 3);
        s.Add(P0, Make("Test Ward Stone", "Artifact", "{}"));
        s.Add(P0, Scenario.Creature("Test Guard", 1, 1));
        var surge = s.InHand(P0, Make("Test Surge", "Sorcery", """
            { "costReduction": [
                { "amount": 1, "if": { "control": { "types": ["artifact"], "controller": "you" } } },
                { "amount": 1, "if": { "control": { "types": ["creature"], "controller": "you" } } }
              ], "spell": { "effects": [{ "damage": 2, "to": "opponents" }] } }
            """, "{4}{R}"));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>(); // the creature's attack would add to the life lost
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == surge) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life);
        Assert.All(lands, id => Assert.True(s.Card(id).Tapped));
    }
}
