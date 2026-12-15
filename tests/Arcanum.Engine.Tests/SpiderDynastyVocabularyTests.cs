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
/// Script vocabulary for Phyrexian hybrid costs, damage and cast history, exile with counters, targets by total mana value, ninjutsu
/// costs and grants, equipment that copies keywords of exiled cards, searches that attach, and cards that play exiled cards together.
/// </summary>
public class SpiderDynastyVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string script, string cost = "", string? pt = null, string text = "", string? loyalty = null)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"spdy-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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
    public async Task APhyrexianHybridSymbolCanBePaidWithTwoLifeWhenNoLandCanPayIt()
    {
        var s = new Scenario();
        var glimmer = s.InHand(P0, Make("Test Glimmer", "Sorcery", """{ "spell": { "effects": [{ "draw": 1 }] } }""", "{G/U/P}"));
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == glimmer) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(18, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(Zone.Graveyard, s.Card(glimmer).Zone);
    }

    [Fact]
    public async Task ADealsDamageTriggerGainsOnlyTheDamageThatSourceDealtToThatPlayerThisTurn()
    {
        var s = new Scenario();
        s.Add(P0, Make("Test Lifegiver", "Creature — Beast", """
            { "abilities": [{ "trigger": "dealsDamageToPlayer", "effects": [{ "gainLife": "sourceDamageToTriggeredPlayerThisTurn" }] }] }
            """, "{2}", "3/3"));
        await s.RunUntilTurn(4); // attacks on turn 1 and again on turn 3

        Assert.Equal(14, s.Game.State.GetPlayer(P1).Life);
        Assert.Equal(26, s.Game.State.GetPlayer(P0).Life); // 3 gained each turn, not 3 then 6
    }

    [Fact]
    public async Task AnOpponentCantCastASpellWithTheSameManaValueAsTheSpellCastUntilYourNextTurn()
    {
        var s = new Scenario();
        Mountains(s, 1);
        s.Lands(P1, 2);
        s.Add(P0, Make("Test Herald", "Creature — Advisor", """
            { "abilities": [{ "trigger": "castSpell", "effects": [{ "opponentsCantCastSameManaValueUntilYourNextTurn": true }] }] }
            """, "{1}", "1/1"));
        var spark = s.InHand(P0, Make("Test Spark", "Instant", """{ "spell": { "effects": [{ "gainLife": 0 }] } }""", "{R}"));
        var ember = s.InHand(P1, Make("Test Ember", "Instant", """{ "spell": { "effects": [{ "gainLife": 0 }] } }""", "{R}"));
        var bolt = s.InHand(P1, Make("Test Bolt", "Instant", """{ "spell": { "effects": [{ "gainLife": 0 }] } }""", "{1}{R}"));
        bool cast = false;
        IReadOnlyList<CardId>? offered = null;
        s.Attacker.Act = (_, legal) =>
        {
            if (!cast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spark) is { } play) { cast = true; return play; }
            return PassPriority.Instance;
        };
        s.Defender.Act = (_, legal) =>
        {
            if (cast && offered is null && s.Game.State.Stack.Count == 0) offered = legal.OfType<CastSpell>().Select(c => c.Card).ToList();
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.NotNull(offered);
        Assert.Contains(bolt, offered!);
        Assert.DoesNotContain(ember, offered!);
    }

    [Fact]
    public async Task AFilterOnlyMatchesCreaturesDamagedThisTurnBySourcesYouControl()
    {
        var s = new Scenario();
        s.Add(P0, Make("Test Ledger", "Artifact", """{ "exiledInsteadOfGraveyard": { "types": ["creature"], "dealtDamageThisTurnByYourSource": true } }"""));
        s.Add(P0, Scenario.Creature("Test Striker", 2, 2));
        var wall = s.Add(P1, Scenario.Creature("Test Wall", 0, 2));
        s.Defender.Block = (_, blockers, attackers) => attackers.Count > 0
            ? blockers.Take(1).Select(b => new BlockDeclaration(b, attackers[0])).ToList()
            : Array.Empty<BlockDeclaration>();
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(wall).Zone);
    }

    [Fact]
    public async Task ALookAtTopCardExiledFaceDownGetsAHatchingCounter()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var tops = new[]
        {
            s.InHand(P0, Scenario.Creature("Test Scout A", 1, 1)),
            s.InHand(P0, Scenario.Creature("Test Scout B", 1, 1)),
            s.InHand(P0, Scenario.Creature("Test Scout C", 1, 1)),
        };
        var survey = s.InHand(P0, Make("Test Survey", "Sorcery", """
            { "spell": { "effects": [{ "lookAtTop": 3, "take": 1, "to": "exile", "required": true, "faceDown": true, "exileCounter": "hatching", "restAnyOrder": true }] } }
            """, "{R}"));
        bool restacked = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!restacked) { restacked = true; s.Restack(P0, tops); }
            return legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == survey) is { } cast ? cast : PassPriority.Instance;
        };
        await s.RunUntilTurn();

        var exiled = tops.Where(id => s.Card(id).Zone == Zone.Exile).ToList();
        Assert.Single(exiled);
        Assert.True(s.Card(exiled[0]).FaceDown);
        Assert.Equal(1, s.Card(exiled[0]).CounterCount(CounterKind.Hatching));
    }

    [Fact]
    public async Task ATargetOfAnyNumberWithTotalManaValueAtMostOnlyTakesTargetsWithinTheTotal()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var recall = s.InHand(P0, Make("Test Recall", "Sorcery", """
            { "spell": { "targets": [{ "kind": "permanent", "anyNumber": true, "totalManaValueAtMost": 4, "filter": { "types": ["artifact"] }, "text": "any number of target artifacts with total mana value 4 or less" }], "effects": [{ "bounce": "eachTarget" }] } }
            """, "{R}"));
        var coinA = s.Add(P1, Make("Test Coin A", "Artifact", "{}", "{2}"));
        var coinB = s.Add(P1, Make("Test Coin B", "Artifact", "{}", "{2}"));
        var coinC = s.Add(P1, Make("Test Coin C", "Artifact", "{}", "{3}"));
        s.Attacker.Targets = (_, request) => request.LegalAt(0).Where(t => t.Card == coinA || t.Card == coinB).ToList();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == recall) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Hand, s.Card(coinA).Zone);
        Assert.Equal(Zone.Hand, s.Card(coinB).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(coinC).Zone);
    }

    [Fact]
    public async Task ANinjutsuCostedAbilityIsReducedByOneForYourNinjutsuAbilities()
    {
        var s = new Scenario();
        var island = s.Add(P0, GenericCards.Island);
        var swamp = s.Add(P0, GenericCards.Swamp);
        var mountain = Mountains(s, 1)[0];
        s.Add(P0, Make("Test Furback Master", "Creature — Ninja", """
            { "abilities": [{ "abilityCost": { "amount": 1, "ninjutsuOnly": true }, "text": "Ninjutsu abilities you activate cost {1} less to activate." }] }
            """, "{2}{U}", "2/2"));
        var raider = s.Add(P0, Scenario.Creature("Test Raider", 2, 2));
        var shade = s.InHand(P0, Make("Test Shade", "Creature — Ninja", """{ "ninjutsu": "{2}{U}{B}", "abilities": [{ "cost": "{2}{U}{B}, ninjutsu", "effects": [{ "ninjutsuEnter": true }], "text": "Ninjutsu {2}{U}{B}" }] }""", "{1}{B}", "2/2", "Ninjutsu {2}{U}{B}"));
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Where(id => id == raider).Select(id => new AttackDeclaration(id, defenders[0])).ToList();
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Name == GenericCards.Forest.Name).Take(count).Select(c => c.Id).ToList(); // keeps the returned attacker in hand
        bool activated = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == shade) is { } ninjutsu) { activated = true; return ninjutsu; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.True(activated);
        Assert.Equal(Zone.Battlefield, s.Card(shade).Zone);
        Assert.Equal(Zone.Hand, s.Card(raider).Zone);
        Assert.All(new[] { island, swamp, mountain }, id => Assert.True(s.Card(id).Tapped)); // {1}{U}{B} rather than {2}{U}{B}
    }

    [Fact]
    public async Task ACreatureCardInHandHasNinjutsuAndYourNinjutsuLooksAtTheTopThree()
    {
        var s = new Scenario();
        var island = s.Add(P0, GenericCards.Island);
        var swamp = s.Add(P0, GenericCards.Swamp);
        Mountains(s, 2);
        var umbraScout = s.Add(P0, Make("Test Umbra Scout", "Legendary Creature — Ninja", """
            { "handCreaturesHaveNinjutsu": "{2}{U}{B}", "abilities": [{ "trigger": "youActivateNinjutsu", "oncePerTurn": true, "effects": [{ "lookAtTop": 3, "take": 1, "required": true, "restAnyOrder": true }] }] }
            """, "{1}", "1/1"));
        var shade = s.InHand(P0, Make("Test Shade", "Creature — Ninja", "{}", "{1}", "2/2"));
        var raider = s.Add(P0, Scenario.Creature("Test Raider", 2, 2));
        var tops = new[]
        {
            s.InHand(P0, Make("Test Charm A", "Instant", """{ "spell": { "effects": [{ "gainLife": 0 }] } }""", "{0}")),
            s.InHand(P0, Make("Test Charm B", "Instant", """{ "spell": { "effects": [{ "gainLife": 0 }] } }""", "{0}")),
            s.InHand(P0, Make("Test Charm C", "Instant", """{ "spell": { "effects": [{ "gainLife": 0 }] } }""", "{0}")),
        };
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Where(id => id == raider).Select(id => new AttackDeclaration(id, defenders[0])).ToList();
        s.Attacker.Choose = (_, request) => request.Options.Take(1).Select(o => o.Id).ToList(); // the top card taken
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Name == GenericCards.Forest.Name).Take(count).Select(c => c.Id).ToList(); // keeps the taken card in hand
        bool restacked = false, activated = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!restacked) { restacked = true; s.Restack(P0, tops); }
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == shade) is { } ninjutsu) { activated = true; return ninjutsu; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.True(activated);
        Assert.Equal(Zone.Battlefield, s.Card(shade).Zone);
        Assert.Equal(1, tops.Count(id => s.Card(id).Zone == Zone.Hand));
        Assert.All(new[] { island, swamp }, id => Assert.True(s.Card(id).Tapped));
    }

    [Fact]
    public async Task ASpellWithTargetsCostsOneLessForEachTargetWhileYouControlThatCreature()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var dawnlight = s.Add(P0, Make("Test Dawnlight", "Legendary Creature — Test", """{ "yourSpellsCostLessPerTarget": true, "opponentSpellsCostMorePerTarget": true }""", "{2}{R}", "2/2"));
        var victim = s.Add(P1, Scenario.Creature("Test Victim", 2, 2));
        var strike = s.InHand(P0, Make("Test Strike", "Sorcery", """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }] } }""", "{1}{R}"));
        var zap = s.InHand(P1, Make("Test Zap", "Instant", """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }] } }""", "{R}"));
        s.Lands(P1, 1);
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Targets = (_, _) => new[] { Target.Of(victim) };
        s.Defender.Targets = (_, _) => new[] { Target.Of(dawnlight) };
        bool zapTried = false;
        s.Defender.Act = (_, legal) =>
        {
            if (!zapTried && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == zap) is { } tryZap) { zapTried = true; return tryZap; }
            return PassPriority.Instance;
        };
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == strike) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(victim).Zone); // {1}{R} less one: only {R} from the one Mountain
        Assert.True(s.Card(dawnlight).Zone == Zone.Battlefield); // the opponent's {R} spell costs {1} more for its target, so it can't be paid
    }

    [Fact]
    public async Task AVehicleCantBeCrewedByACreatureThatCantCrew()
    {
        var s = new Scenario();
        var walker = s.Add(P0, Make("Test Walker", "Artifact — Vehicle", "{}", "{3}", "4/4", "Crew 2"));
        s.Add(P0, Scenario.Creature("Test Pilot", 2, 2, Keyword.CantCrew));
        bool crewOffered = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (legal.OfType<ActivateAbility>().Any(a => a.Source == walker)) crewOffered = true;
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.False(crewOffered);
        Assert.False(s.Card(walker).Tapped);
    }

    [Fact]
    public async Task ACreatureThatCantActivateNonManaAbilitiesHasNoActivatedAbilityOffered()
    {
        var s = new Scenario();
        var mute = s.Add(P0, Make("Test Mute", "Creature — Beast", """{ "abilities": [{ "cost": "{0}", "effects": [{ "gainLife": 2 }] }] }""", "", "2/2") with
        {
            Keywords = new List<string> { Keywords.DisplayName(Keyword.CantActivateNonManaAbilities) },
        });
        bool offered = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (legal.OfType<ActivateAbility>().Any(a => a.Source == mute)) offered = true;
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.False(offered);
        Assert.Equal(20, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task AnEnchantmentCreatureEntersWithCountersAfterTheNextEnchantmentCreatureCounterSpell()
    {
        var s = new Scenario();
        Mountains(s, 2);
        var ward = s.InHand(P0, Make("Test Ward", "Sorcery", """{ "spell": { "effects": [{ "nextEnchantmentCreaturesEnterWithCounters": 2 }] } }""", "{R}"));
        var spirit = s.InHand(P0, Make("Test Spirit", "Enchantment Creature — Spirit", "{}", "{1}", "1/1"));
        s.Attacker.Act = (_, legal) =>
        {
            if (legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == ward) is { } first) return first;
            if (legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spirit) is { } second) return second;
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(spirit).Zone);
        Assert.Equal(2, s.Card(spirit).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(3, s.Card(spirit).Power);
    }

    [Fact]
    public async Task ANonCreaturePermanentReturnedToHandDrawsOnceEachTurn()
    {
        var s = new Scenario();
        Mountains(s, 1);
        s.Add(P0, Make("Test Watcher", "Creature — Scout", """
            { "abilities": [{ "trigger": "permanentReturnedToHand", "filter": { "not": ["creature"], "controller": "any" }, "batched": true, "oncePerTurn": true, "effects": [{ "draw": 1 }] }] }
            """, "{1}", "2/2"));
        s.Add(P1, Make("Test Trinket", "Artifact", "{}", "{1}"));
        var recall = s.InHand(P0, Make("Test Recall", "Sorcery", """{ "spell": { "targets": [{ "kind": "permanent", "filter": { "types": ["artifact"] } }], "effects": [{ "bounce": "target" }] } }""", "{R}"));
        int library = 0;
        s.Attacker.Act = (_, legal) =>
        {
            if (legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == recall) is { } cast)
            {
                library = s.Game.State.GetPlayer(P0).Library.Count;
                return cast;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(library - 1, s.Game.State.GetPlayer(P0).Library.Count);
    }

    [Fact]
    public async Task CreaturesDyingThisTurnAreExiledInsteadOfGoingToTheGraveyard()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var wisp = s.Add(P0, Scenario.Creature("Test Wisp", 2, 2));
        var thrall = s.Add(P1, Scenario.Creature("Test Thrall", 1, 1));
        var malfunction = s.InHand(P0, Make("Test Malfunction", "Sorcery", """
            { "spell": { "effects": [{ "pump": [-2, -2], "what": { "each": { "types": ["creature"], "controller": "any" } } }, { "creaturesExiledIfDieThisTurn": true }] } }
            """, "{R}"));
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == malfunction) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(wisp).Zone);
        Assert.Equal(Zone.Exile, s.Card(thrall).Zone);
    }

    [Fact]
    public async Task ASacrificedArtifactsManaValueIsTheLimitForTheArtifactReturnedFromTheGraveyard()
    {
        var s = new Scenario();
        var scrapsmith = s.Add(P0, Make("Test Scrapsmith", "Artifact", """
            { "abilities": [{ "cost": "{T}, sacrifice:artifact", "xFromSacrificedManaValue": { "targetBelowX": true }, "targets": [{ "kind": "graveyardCard", "controller": "you", "filter": { "types": ["artifact"] }, "text": "target artifact card with mana value less than X from your graveyard" }], "effects": [{ "reanimate": "target" }, { "pump": [0, 0], "what": "enteredThisWay", "keywords": ["Haste"] }] }] }
            """, "{2}"));
        var cog = s.Add(P0, Make("Test Cog", "Artifact", "{}", "{4}"));
        var gear = PutInGraveyard(s, P0, Make("Test Gear", "Artifact", "{}", "{2}"));
        var anchor = PutInGraveyard(s, P0, Make("Test Anchor", "Artifact", "{}", "{4}"));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Choose = (_, request) => request.Options.Where(o => o.Id == cog).Select(o => o.Id).ToList();
        bool activated = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == scrapsmith) is { } use) { activated = true; return use; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.True(activated);
        Assert.Equal(Zone.Battlefield, s.Card(gear).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(anchor).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(cog).Zone);
    }

    [Fact]
    public async Task APutCounterOrRemoveCounterOfEachKindOnTheTargetWhenItEnters()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var target = s.Add(P1, Scenario.Creature("Test Target", 2, 2));
        s.Card(target).Counters[CounterKind.PlusOnePlusOne] = 2;
        var puppet = s.InHand(P0, Make("Test Puppet", "Creature — Construct", """
            { "abilities": [{ "trigger": "enters", "targets": ["permanent"], "effects": [{ "addOrRemoveEachCounterKind": "target" }] }] }
            """, "{R}", "1/1"));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(target) };
        s.Attacker.Option = (_, _) => 0; // put another counter of that kind on it
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == puppet) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(3, s.Card(target).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task AnEquipmentGivesTheEquippedCreatureTheKeywordsOfACardExiledWithIt()
    {
        var s = new Scenario();
        var gear = s.Add(P0, Make("Test Gorger", "Artifact — Equipment", """
            { "equippedHasKeywordsOfExiled": ["Flying"], "abilities": [{ "cost": "{0}", "sorcery": true, "targets": ["creature:you"], "effects": [{ "attach": "target" }] }] }
            """, "{0}"));
        var glider = s.InHand(P0, Scenario.Creature("Test Glider", 1, 1, Keyword.Flying));
        var player = s.Game.State.GetPlayer(P0);
        player.Hand.Remove(glider);
        player.Exile.Add(glider);
        s.Card(glider).Zone = Zone.Exile;
        s.Card(glider).ExiledWith = (gear, s.Card(gear).Version);
        var bearer = s.Add(P0, Scenario.Creature("Test Bearer", 2, 2));
        bool equipped = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (!equipped && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == gear) is { } equip) { equipped = true; return equip; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(bearer, s.Card(gear).AttachedTo);
        Assert.True(s.Card(bearer).Has(Keyword.Flying));
    }

    [Fact]
    public async Task ACastFromGraveyardEffectCastsTwoCardsFromGraveyardOrHandWithinTheTotalManaValue()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var bolt = PutInGraveyard(s, P0, Make("Test Bolt", "Instant", """{ "spell": { "effects": [{ "damage": 2, "to": "opponents" }] } }""", "{1}{R}"));
        var blast = s.InHand(P0, Make("Test Blast", "Sorcery", """{ "spell": { "effects": [{ "damage": 3, "to": "opponents" }] } }""", "{2}{R}"));
        var invoke = s.InHand(P0, Make("Test Invoke", "Sorcery", """
            { "spell": { "effects": [{ "castFromGraveyard": { "types": ["instant", "sorcery"] }, "alsoFromHand": true, "count": 2, "totalManaValueAtMost": 6, "free": true }, { "exileThisSpell": true }] } }
            """, "{R}"));
        var picks = new Queue<CardId>(new[] { bolt, blast });
        s.Attacker.Choose = (_, request) =>
            request.Prompt.StartsWith("You may cast") && picks.Count > 0 && request.Options.Any(o => o.Id == picks.Peek())
                ? new[] { picks.Dequeue() }
                : Array.Empty<CardId>();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == invoke) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(15, s.Game.State.GetPlayer(P1).Life); // 2 + 3 damage, both cast free
        Assert.Empty(picks);
    }

    [Fact]
    public async Task ASearchAttachesTheFoundAuraToTheSourceAndSkipsAurasNamedLikeAnAuraYouControl()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var host = s.Add(P0, Scenario.Creature("Test Host", 2, 2));
        var thorn = s.Add(P0, Make("Test Thorn", "Enchantment — Aura", "{}", "{1}", null, "Enchant creature"));
        s.Card(thorn).AttachedTo = host;
        var copy = s.InHand(P0, Make("Test Thorn", "Enchantment — Aura", "{}", "{1}", null, "Enchant creature"));
        var vine = s.InHand(P0, Make("Test Vine", "Enchantment — Aura", "{}", "{1}", null, "Enchant creature"));
        var hunter = s.InHand(P0, Make("Test Hunter", "Creature — Hound", """
            { "abilities": [{ "trigger": "enters", "effects": [{ "search": { "types": ["enchantment"], "subtype": "Aura", "notNamedLikeYour": "Aura" }, "to": "battlefield", "attachTo": "self" }] }] }
            """, "{R}", "2/2"));
        bool restacked = false;
        s.Attacker.Choose = (_, request) => request.Options.Where(o => o.Id == vine).Select(o => o.Id).ToList();
        s.Attacker.Act = (_, legal) =>
        {
            if (!restacked) { restacked = true; s.Restack(P0, copy, vine); }
            return legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == hunter) is { } cast ? cast : PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(vine).Zone);
        Assert.Equal(hunter, s.Card(vine).AttachedTo);
        Assert.Equal(Zone.Library, s.Card(copy).Zone);
    }

    [Fact]
    public async Task AnEnteringCardExilesNamesakesAndLetsYouPlayOneOfThemWhileItLasts()
    {
        var s = new Scenario();
        Mountains(s, 3);
        var fallen = Make("Test Fallen Blast", "Instant", """{ "spell": { "effects": [{ "damage": 2, "to": "opponents" }] } }""", "{R}");
        var grave = PutInGraveyard(s, P1, fallen);
        var namesake = s.InHand(P1, fallen);
        s.Attacker.Choose = (_, request) => request.Options.Select(o => o.Id).ToList(); // the namesakes searched for
        var silentweaver = s.InHand(P0, Make("Test Silentweaver", "Creature — Spider", """
            { "abilities": [{ "trigger": "enters", "targets": [{ "kind": "graveyardCard", "controller": "opponent", "filter": { "anyOf": [{ "not": ["land"] }, { "notSupertype": "basic" }] }, "text": "target card other than a basic land card from an opponent's graveyard" }], "effects": [{ "namesakesOfTargetGraveyardCard": true, "exileTargetFirst": true, "playOneWhileYouControl": true }] }] }
            """, "{1}{R}", "2/2"));
        CardId? played = null;
        bool otherOffered = false, silentweaverCast = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!silentweaverCast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == silentweaver) is { } k) { silentweaverCast = true; return k; }
            if (played is null && s.Game.State.Stack.Count == 0 && legal.OfType<CastSpell>().FirstOrDefault(c => s.Card(c.Card).Zone == Zone.Exile) is { } play)
            {
                played = play.Card;
                return play;
            }
            if (played is { } p && legal.OfType<CastSpell>().Any(c => c.Card != p && s.Card(c.Card).Zone == Zone.Exile)) otherOffered = true;
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.NotNull(played);
        var other = played == grave ? namesake : grave;
        Assert.Equal(Zone.Exile, s.Card(other).Zone);
        Assert.False(otherOffered);
        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task ACostThatExilesArtifactCreaturesReturnsThemWhenTheTokenLeaves()
    {
        var s = new Scenario();
        Mountains(s, 6);
        var core = s.Add(P0, Make("Test Core", "Artifact — Vehicle", """
            { "abilities": [{ "cost": "{5}, exile", "exileYouControl": { "allTypes": ["artifact", "creature"] }, "exileYouControlCount": 2, "effects": [{ "tokens": 1, "token": { "name": "Test Titan", "types": "Artifact Creature — Construct", "power": 4, "toughness": 4 } }, { "whenLeaves": "created", "carryExiledForCost": true, "effects": [{ "reanimate": "found", "tapped": true, "ownerControl": true }] }] }] }
            """, "{4}"));
        var cogs = new[]
        {
            s.Add(P0, Make("Test Cog A", "Artifact Creature — Construct", "{}", "{0}", "1/1")),
            s.Add(P0, Make("Test Cog B", "Artifact Creature — Construct", "{}", "{0}", "1/1")),
        };
        var smite = s.InHand(P0, Make("Test Smite", "Sorcery", """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }] } }""", "{R}"));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Choose = (_, request) => request.Options.Where(o => cogs.Contains(o.Id)).Select(o => o.Id).ToList();
        s.Attacker.Targets = (_, _) => new[] { Target.Of(s.Game.State.Battlefield.First(id => s.Card(id).Name == "Test Titan")) };
        bool activated = false, destroyed = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == core) is { } use) { activated = true; return use; }
            if (activated && !destroyed && s.Game.State.Battlefield.Any(id => s.Card(id).Name == "Test Titan")
                && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == smite) is { } cast) { destroyed = true; return cast; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.True(destroyed);
        Assert.Equal(Zone.Exile, s.Card(core).Zone);
        Assert.All(cogs, id =>
        {
            Assert.Equal(Zone.Battlefield, s.Card(id).Zone);
            Assert.True(s.Card(id).Tapped);
        });
        Assert.DoesNotContain(s.Game.State.Battlefield, id => s.Card(id).Name == "Test Titan");
    }

    [Fact]
    public async Task ADestroyedCreatureSurvivesWhenItsEnchantingAuraIsSacrificedInstead()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var bear = s.Add(P0, Scenario.Creature("Test Bear", 2, 2));
        var aura = s.Add(P0, Make("Test Ward Aura", "Enchantment — Aura", """
            { "sacrificeToSaveEnchanted": true, "abilities": [{ "static": { "affects": "enchanted", "pump": [1, 1] } }] }
            """, "{1}", null, "Enchant creature"));
        s.Card(aura).AttachedTo = bear;
        var smite = s.InHand(P0, Make("Test Smite", "Sorcery", """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }] } }""", "{R}"));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Targets = (_, _) => new[] { Target.Of(bear) };
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == smite) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(bear).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(aura).Zone);
    }

    [Fact]
    public async Task APileTheOpponentMakesGoesToHandAndTheOtherGoesToTheBottomOfTheLibrary()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var surveyor = s.Add(P0, Make("Test Surveyor", "Legendary Planeswalker — Test", """
            { "abilities": [{ "cost": "-2", "effects": [{ "piles": 3, "opponentSeparates": true, "revealed": true, "restOnBottom": true }] }] }
            """, "{2}{R}", null, "", "4"));
        s.Card(surveyor).Counters[CounterKind.Loyalty] = 4; // setup permanents don't get their entering counters
        var top = new[]
        {
            s.InHand(P0, Scenario.Creature("Test Scout A", 1, 1)),
            s.InHand(P0, Scenario.Creature("Test Scout B", 1, 1)),
            s.InHand(P0, Scenario.Creature("Test Scout C", 1, 1)),
        };
        s.Defender.Choose = (_, request) => request.Options.Take(1).Select(o => o.Id).ToList(); // the face-up pile: the first card
        s.Attacker.Option = (_, _) => 0; // the face-up pile goes to hand
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Name == GenericCards.Forest.Name).Take(count).Select(c => c.Id).ToList(); // keeps the card put in hand
        bool restacked = false, activated = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!restacked) { restacked = true; s.Restack(P0, top); }
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == surveyor) is { } use) { activated = true; return use; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        var player = s.Game.State.GetPlayer(P0);
        var bottom = player.Library.TakeLast(2).ToList();
        Assert.True(activated);
        Assert.Equal(Zone.Hand, s.Card(top[0]).Zone);
        Assert.Contains(top[1], bottom);
        Assert.Contains(top[2], bottom);
        Assert.DoesNotContain(top[1], player.Graveyard);
        Assert.DoesNotContain(top[2], player.Graveyard);
    }

    [Fact]
    public async Task AnEmblemMakesEachAttackingOpponentCreatureGetMinusOneUntilYourNextTurn()
    {
        var s = new Scenario();
        var surveyor = s.Add(P0, Make("Test Surveyor", "Legendary Planeswalker — Test", """
            { "abilities": [{ "cost": "+1", "effects": [{ "emblem": "Test Surveyor", "untilYourNextTurn": true, "abilities": [{ "trigger": "creatureAttacks", "filter": { "types": ["creature"], "controller": "opponent" }, "effects": [{ "pump": [-1, 0], "what": "triggered" }] }] }] }] }
            """, "{2}{R}", null, "", "4"));
        s.Card(surveyor).Counters[CounterKind.Loyalty] = 4; // setup permanents don't get their entering counters
        s.Add(P1, Scenario.Creature("Test Bruiser", 3, 3));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Attack = (_, attackers, _) => attackers.Select(id => new AttackDeclaration(id, P0)).ToList();
        bool activated = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == surveyor) is { } use) { activated = true; return use; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3); // the opponent attacks on turn 2, before the emblem ends

        Assert.True(activated);
        Assert.Equal(18, s.Game.State.GetPlayer(P0).Life); // 3 power less 1
    }

    [Fact]
    public async Task ACardFoundInTheOpponentsLibraryIsCastForFreeByYou()
    {
        var s = new Scenario();
        var surveyor = s.Add(P0, Make("Test Surveyor", "Legendary Planeswalker — Test", """
            { "abilities": [{ "cost": "-8", "effects": [{ "search": { "not": ["land"] }, "to": "exile", "libraryOf": "everyone" }, { "castFromGraveyard": {}, "card": "found", "fromExile": true, "free": true, "count": 8, "noExile": true }] }] }
            """, "{2}{R}", null, "", "8"));
        s.Card(surveyor).Counters[CounterKind.Loyalty] = 8; // setup permanents don't get their entering counters
        var bear = s.InHand(P1, Scenario.Creature("Test Bear", 2, 2));
        s.Attacker.Choose = (_, request) => request.Options.Take(1).Select(o => o.Id).ToList();
        bool restacked = false, activated = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!restacked) { restacked = true; s.Restack(P1, bear); }
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == surveyor) is { } use) { activated = true; return use; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.True(activated);
        Assert.Equal(Zone.Battlefield, s.Card(bear).Zone);
        Assert.Equal(P0, s.Card(bear).Controller);
    }

    [Fact]
    public async Task ACopyOfAnOpponentsCreatureEntersAsANoncreatureVehicleWithCrewThree()
    {
        var s = new Scenario();
        Mountains(s, 2);
        var bear = s.Add(P1, Scenario.Creature("Test Bear", 3, 3));
        s.Add(P0, Scenario.Creature("Test Crewman", 3, 3));
        var mech = s.InHand(P0, Make("Test Mimic Mech", "Artifact Creature — Construct", """
            { "entersAsCopy": { "types": ["creature"], "controller": "opponent" }, "entersAsCopySetTypes": ["artifact"], "entersAsCopyAddSubtypes": ["Vehicle"], "entersAsCopyAddAbilities": [{ "cost": "crew:3", "effects": [{ "become": "self", "addTypes": ["creature"] }] }] }
            """, "{2}", "1/1"));
        s.Attacker.Choose = (_, request) => request.Options.Where(o => o.Id == bear).Select(o => o.Id).ToList();
        bool cast = false, crewOffered = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (!cast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == mech) is { } play) { cast = true; return play; }
            if (legal.OfType<ActivateAbility>().Any(a => a.Source == mech)) crewOffered = true;
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.True(crewOffered);
        Assert.Equal("Test Bear", s.Card(mech).Name);
        Assert.True(s.Card(mech).Is(CardType.Artifact));
        Assert.False(s.Card(mech).IsCreature);
        Assert.Equal(new[] { "Vehicle" }, s.Card(mech).CurrentSubtypes);
    }

    [Fact]
    public async Task EachPlayersCreaturesGoToTheLibraryAndEachShufflerGetsACreatureBack()
    {
        var s = new Scenario();
        Mountains(s, 1);
        s.Add(P0, Scenario.Creature("Test Bear", 2, 2));
        s.Add(P1, Scenario.Creature("Test Wolf", 2, 2));
        var clash = s.InHand(P0, Make("Test Clash", "Sorcery", """
            { "spell": { "effects": [{ "shuffleIntoLibraries": "everyone", "permanentFilter": { "types": ["creature"] }, "revealCreatureIfNontokenShuffled": true }] } }
            """, "{R}"));
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == clash) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        var owners = s.Game.State.Battlefield.Where(id => s.Card(id).IsCreature).Select(id => s.Card(id).Owner).ToList();
        Assert.Equal(1, owners.Count(p => p == P0)); // one creature revealed from the shuffled library
        Assert.Equal(1, owners.Count(p => p == P1));
    }

    [Fact]
    public async Task ACreatureWithAnAuraThatSetsItsTypesIsAnArtifactVehicleWithCrewFive()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var bear = s.Add(P0, Scenario.Creature("Test Bear", 3, 3));
        var binding = s.InHand(P0, Make("Test Binding", "Enchantment — Aura", """
            { "abilities": [{ "static": { "affects": "enchanted", "pump": [0, 0], "setTypes": ["artifact"], "addSubtypes": ["Vehicle"], "grants": [{ "cost": "crew:5", "effects": [{ "become": "self", "addTypes": ["creature"] }] }] } }] }
            """, "{1}", null, "Enchant permanent"));
        s.Add(P0, Scenario.Creature("Test Crew", 5, 5));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(bear) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        bool cast = false, crewOffered = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!cast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == binding) is { } play) { cast = true; return play; }
            if (legal.OfType<ActivateAbility>().Any(a => a.Source == bear)) crewOffered = true;
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(binding).Zone);
        Assert.False(s.Card(bear).Is(CardType.Creature)); // it loses the creature type
        Assert.True(s.Card(bear).Is(CardType.Artifact));
        Assert.True(crewOffered);
    }

    [Fact]
    public async Task AVehicleWithoutCrewGainsCrewTwoFromAStaticAndCanBeCrewedByATwoPowerCreature()
    {
        var s = new Scenario();
        var walker = s.Add(P0, Make("Test Walker", "Artifact — Vehicle", "{}", "{3}", "4/4"));
        var prodigy = s.Add(P0, Make("Test Prodigy", "Legendary Creature — Test", """
            { "abilities": [{ "static": { "affects": "permanents:you", "subtype": "Vehicle", "grants": [{ "cost": "crew:2", "effects": [{ "become": "self", "addTypes": ["creature"] }] }] } }] }
            """, "{2}", "2/2"));
        bool crewed = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (!crewed && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == walker) is { } crew) { crewed = true; return crew; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.True(crewed);
        Assert.True(s.Card(prodigy).Tapped); // the crew cost tapped the two-power creature
    }

    [Fact]
    public async Task AGrantedUpkeepTriggerDestroysTheCreatureAndAttachesTheAuraToTheFirstCreatureRevealed()
    {
        var s = new Scenario();
        var bear = s.Add(P1, Scenario.Creature("Test Bear", 2, 2));
        var shadow = s.Add(P1, Make("Test Shadow", "Enchantment — Aura", """
            { "abilities": [{ "static": { "affects": "enchanted", "pump": [0, 0], "keywords": ["Haste"], "grants": [{ "trigger": "upkeep", "effects": [{ "destroy": "self" }, { "revealUntil": { "types": ["creature"] }, "to": "battlefield" }, { "attach": "granterPermanent", "to": "found" }] }] } }] }
            """, "{1}", null, "Enchant creature"));
        s.Card(shadow).AttachedTo = bear;
        var newcomer = s.InHand(P1, Scenario.Creature("Test Newcomer", 1, 1));
        bool restacked = false;
        s.Attacker.Act = (_, _) =>
        {
            if (!restacked) { restacked = true; s.Restack(P1, newcomer); } // on top of the opponent's library for their upkeep
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3);

        Assert.Equal(Zone.Graveyard, s.Card(bear).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(newcomer).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(shadow).Zone);
        Assert.Equal(newcomer, s.Card(shadow).AttachedTo);
    }

    [Fact]
    public async Task AnAuraTokenIsAttachedToEachOfUpToXTargetsAndPaysOffWhenItsCreatureDies()
    {
        var s = new Scenario();
        Mountains(s, 4);
        var bearA = s.Add(P1, Scenario.Creature("Test Bear A", 2, 2));
        var bearB = s.Add(P1, Scenario.Creature("Test Bear B", 2, 2));
        var omens = s.InHand(P0, Make("Test Omens", "Sorcery", """
            { "spell": { "targets": [{ "kind": "creature", "optional": true, "upTo": "X" }], "effects": [{ "tokens": 1, "attachTo": "eachTarget", "attachToEach": true, "token": { "name": "Test Blessing", "types": "Enchantment — Aura", "colors": ["R"], "keywords": [], "aura": "creature", "abilities": [{ "trigger": "creatureDies", "filter": { "types": ["creature"], "controller": "any", "attachedToSource": true }, "effects": [{ "damage": 1, "from": "triggered", "to": "triggeredController" }, { "tokens": 1, "token": "Treasure" }] }] } }] } }
            """, "{X}{R}"));
        var smite = s.InHand(P0, Make("Test Smite", "Sorcery", """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }] } }""", "{R}"));
        s.Attacker.Number = (_, _) => 2;
        s.Attacker.Targets = (_, request) => request.Source == omens
            ? request.LegalAt(0).Where(t => t.Card == bearA || t.Card == bearB).ToList()
            : request.LegalAt(0).Where(t => t.Card == bearA).ToList();
        bool cast = false, struck = false;
        List<CardId?> attached = new();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (!cast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == omens) is { } first) { cast = true; return first; }
            if (cast && !struck && s.Game.State.Stack.Count == 0 && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == smite) is { } second)
            {
                struck = true;
                attached = s.Game.State.Battlefield.Where(id => s.Card(id).Name == "Test Blessing").Select(id => s.Card(id).AttachedTo).ToList();
                return second;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.True(struck);
        Assert.Equal(2, attached.Count);
        Assert.Contains(bearA, attached);
        Assert.Contains(bearB, attached);
        Assert.Equal(19, s.Game.State.GetPlayer(P1).Life); // the token's damage when its creature died
        Assert.Equal(1, s.Game.State.Battlefield.Count(id => s.Card(id).Name == "Treasure" && s.Card(id).Controller == P0));
    }

    private const string RoninScript = """
        { "abilities": [{ "static": { "affects": "self", "pump": [0, 0], "while": { "sourceIs": { "enchanted": true, "equipped": true, "hasCounters": true } }, "grants": [{ "trigger": "combatDamageToPlayer", "if": "triggeredPlayerIsOpponent", "effects": [{ "draw": "triggerAmount" }, { "damage": "triggerAmount", "to": "otherOpponents" }] }] } }] }
        """;

    [Fact]
    public async Task AWhileClauseWithAnAuraEquipmentAndACounterGivesCombatDamageDraws()
    {
        var s = new Scenario();
        var ronin = s.Add(P0, Make("Test Ronin", "Legendary Creature — Test", RoninScript, "{2}", "2/2"));
        var veil = s.Add(P0, Make("Test Veil", "Enchantment — Aura", "{}", "{1}", null, "Enchant creature"));
        s.Card(veil).AttachedTo = ronin;
        var gear = s.Add(P0, Make("Test Gear", "Artifact — Equipment", "{}", "{1}"));
        s.Card(gear).AttachedTo = ronin;
        s.Card(ronin).Counters[CounterKind.PlusOnePlusOne] = 1;
        int library = -1;
        s.Attacker.Attack = (_, attackers, _) => attackers.Where(id => id == ronin).Select(id => new AttackDeclaration(id, P1)).ToList();
        s.Attacker.Act = (_, _) =>
        {
            if (library < 0) library = s.Game.State.GetPlayer(P0).Library.Count;
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(17, s.Game.State.GetPlayer(P1).Life); // the counter makes the creature 3/3
        Assert.Equal(library - 3, s.Game.State.GetPlayer(P0).Library.Count); // drew as many cards as the damage dealt
    }

    [Fact]
    public async Task AWhileClauseWithoutACounterGivesNoCombatDamageDraws()
    {
        var s = new Scenario();
        var ronin = s.Add(P0, Make("Test Ronin", "Legendary Creature — Test", RoninScript, "{2}", "2/2"));
        var veil = s.Add(P0, Make("Test Veil", "Enchantment — Aura", "{}", "{1}", null, "Enchant creature"));
        s.Card(veil).AttachedTo = ronin;
        var gear = s.Add(P0, Make("Test Gear", "Artifact — Equipment", "{}", "{1}"));
        s.Card(gear).AttachedTo = ronin;
        int library = -1;
        s.Attacker.Attack = (_, attackers, _) => attackers.Where(id => id == ronin).Select(id => new AttackDeclaration(id, P1)).ToList();
        s.Attacker.Act = (_, _) =>
        {
            if (library < 0) library = s.Game.State.GetPlayer(P0).Library.Count;
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life);
        Assert.Equal(library, s.Game.State.GetPlayer(P0).Library.Count); // no draw without a counter
    }

    [Fact]
    public async Task ReturnedArtifactsBecomeFourByFourCreaturesWhenXIsSixOrMore()
    {
        var s = new Scenario();
        Mountains(s, 7);
        var relicA = PutInGraveyard(s, P0, Make("Test Relic A", "Artifact", "{}", "{2}"));
        var relicB = PutInGraveyard(s, P0, Make("Test Relic B", "Artifact", "{}", "{2}"));
        var revival = s.InHand(P0, Make("Test Revival", "Sorcery", """
            { "spell": { "targets": [{ "kind": "graveyardCard", "controller": "you", "optional": true, "upTo": "X", "filter": { "anyOf": [{ "types": ["artifact"] }, { "types": ["enchantment"], "notSubtype": "Aura" }], "maxManaValueX": true } }], "effects": [{ "reanimate": "eachTarget" }, { "if": { "xAtLeast": 6 }, "then": [{ "become": "enteredThisWay", "addTypes": ["creature"], "power": 4, "toughness": 4, "permanent": true }] }] } }
            """, "{X}{R}"));
        s.Attacker.Number = (_, _) => 6;
        // "up to X": one optional slot per X; the two artifacts take the first two, the rest stay empty
        s.Attacker.Targets = (_, request) => request.Specs.Select((_, i) => i == 0 ? Target.Of(relicA) : i == 1 ? Target.Of(relicB) : Target.None).ToList();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == revival) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(relicA).Zone);
        Assert.True(s.Card(relicA).IsCreature);
        Assert.Equal(4, s.Card(relicA).Power);
        Assert.Equal(4, s.Card(relicA).Toughness);
    }

    [Fact]
    public async Task DistributedCountersGoToTheChosenTargetsAndTheyGainTrample()
    {
        var s = new Scenario();
        Mountains(s, 2);
        var colossus = s.InHand(P0, Make("Test Colossus", "Legendary Creature — Test", """
            { "entersWithCounters": 1, "entersWithCounterKind": "indestructible", "entersWithCountersIf": "castFromHand", "abilities": [{ "cost": "removeCounters:1:indestructible", "targets": [{ "kind": "creature", "controller": "you", "anyNumber": true }], "effects": [{ "distributeCounters": 8 }, { "pump": [0, 0], "what": "eachTarget", "keywords": ["Trample"] }] }] }
            """, "{1}{R}", "2/2"));
        var allyA = s.Add(P0, Scenario.Creature("Test Ally A", 1, 1));
        var allyB = s.Add(P0, Scenario.Creature("Test Ally B", 1, 1));
        s.Attacker.Targets = (_, request) => request.LegalAt(0).Where(t => t.Card == allyA || t.Card == allyB).ToList();
        bool cast = false, activated = false, resolved = false, trample = false;
        int countersA = 0, countersB = 0;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (!cast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == colossus) is { } play) { cast = true; return play; }
            if (cast && !activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == colossus) is { } use) { activated = true; return use; }
            if (activated && !resolved && s.Game.State.Stack.Count == 0)
            {
                resolved = true;
                countersA = s.Card(allyA).CounterCount(CounterKind.PlusOnePlusOne);
                countersB = s.Card(allyB).CounterCount(CounterKind.PlusOnePlusOne);
                trample = s.Card(allyA).Has(Keyword.Trample) && s.Card(allyB).Has(Keyword.Trample);
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.True(resolved);
        Assert.Equal(8, countersA + countersB);
        Assert.True(countersA > 0 && countersB > 0);
        Assert.True(trample); // until end of turn: checked the turn it resolved
    }

    [Fact]
    public async Task AnAbilityThatTapsItselfAndAnotherArtifactIsOfferedOnlyWithAnotherUntappedArtifact()
    {
        const string script = """{ "abilities": [{ "cost": "{T}, tapPermanents:1:artifact", "effects": [{ "gainLife": 2 }] }] }""";
        var alone = new Scenario();
        var terminal = alone.Add(P0, Make("Test Relay Box", "Artifact", script));
        bool offered = false;
        alone.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        alone.Attacker.Act = (_, legal) =>
        {
            if (legal.OfType<ActivateAbility>().Any(a => a.Source == terminal)) offered = true;
            return PassPriority.Instance;
        };
        await alone.RunUntilTurn();
        Assert.False(offered);

        var paired = new Scenario();
        var box = paired.Add(P0, Make("Test Relay Box", "Artifact", script));
        var other = paired.Add(P0, Make("Test Spare Cog", "Artifact", """{ "abilities": [] }"""));
        bool activated = false;
        paired.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        paired.Attacker.Act = (_, legal) =>
        {
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == box) is { } use) { activated = true; return use; }
            return PassPriority.Instance;
        };
        await paired.RunUntilTurn();
        Assert.True(activated);
        Assert.Equal(22, paired.Game.State.GetPlayer(P0).Life);
        Assert.True(paired.Card(box).Tapped);
        Assert.True(paired.Card(other).Tapped);
    }
}
