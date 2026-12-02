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
/// Vocabulary of libraries and legends: a card put into a library triggers once per action, an opponent milling, ice counters
/// removed for a state trigger that sacrifices the land, the legend rule ignored for its controller, cumulative upkeep,
/// searching an opponent's library onto the battlefield, and sacrificing half the lands. The cards are invented.
/// </summary>
public class LibraryAndLegendVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string script, string cost = "", string? pt = null, string oracle = "", string[]? keywords = null)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"library-legend-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = oracle,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords ?? Array.Empty<string>(),
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        return CardFactory.Create(record, CardScriptParser.Parse(script)).Definition;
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

    private static void CastOnce(Scenario s, CardId id)
    {
        bool cast = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!cast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == id) is { } a) { cast = true; return a; }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
    }

    private const string Watcher = """
        { "abilities": [{ "trigger": "cardsPutIntoLibrary", "effects": [{ "counters": 1, "what": "self" }], "text": "Whenever cards are put into a library, put a +1/+1 counter on this creature." }] }
        """;

    [Fact]
    public async Task ACardPutOnTheBottomOfALibraryFromAGraveyardGivesOneCounter()
    {
        var s = new Scenario();
        var watcher = s.Add(P0, Make("Library Watcher", "Creature — Watcher", Watcher, "{1}", "1/1"));
        var card = PutInGraveyard(s, P1, Make("Dusty Bear", "Creature — Bear", "{}", "{1}{G}", "2/2"));
        var spell = s.InHand(P0, Make("Bottom Drop", "Sorcery", """
            { "spell": { "targets": [{ "kind": "graveyardCard", "controller": "any", "text": "t" }], "effects": [{ "toLibrary": "target", "bottom": true }] } }
            """, "{0}"));
        CastOnce(s, spell);
        await s.RunUntilTurn();
        Assert.Equal(Zone.Library, s.Card(card).Zone);
        Assert.Equal(1, s.Card(watcher).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task TwoCreaturesPutIntoLibrariesAtOnceGiveOneCounter()
    {
        var s = new Scenario();
        var watcher = s.Add(P0, Make("Library Watcher", "Creature — Watcher", Watcher, "{1}", "1/1"));
        var first = s.Add(P1, Make("Foe Bear", "Creature — Bear", "{}", "{1}{G}", "2/2"));
        var second = s.Add(P1, Make("Foe Wolf", "Creature — Wolf", "{}", "{1}{G}", "2/2"));
        var spell = s.InHand(P0, Make("Mass Drop", "Sorcery", """
            { "spell": { "effects": [{ "toLibrary": { "each": { "types": ["creature"], "controller": "opponent" } }, "bottom": true }] } }
            """, "{0}"));
        CastOnce(s, spell);
        await s.RunUntilTurn();
        Assert.Equal(Zone.Library, s.Card(first).Zone);
        Assert.Equal(Zone.Library, s.Card(second).Zone);
        Assert.Equal(1, s.Card(watcher).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(true, 1)]  // the opponent milled three: the watcher gets a counter
    [InlineData(false, 0)] // the watcher's controller milled themself: no counter
    public async Task AnOpponentMillingGivesTheWatcherACounter(bool opponent, int counters)
    {
        var s = new Scenario();
        var watcher = s.Add(P0, Make("Mill Watcher", "Creature — Watcher", """
            { "abilities": [{ "trigger": "opponentMills", "effects": [{ "counters": 1, "what": "self" }], "text": "Whenever an opponent mills cards, put a +1/+1 counter on this creature." }] }
            """, "{1}", "1/1"));
        var mill = s.InHand(P0, Make("Deep Dig", "Sorcery", opponent
            ? """{ "spell": { "targets": ["opponent"], "effects": [{ "mill": 3, "who": "target" }] } }"""
            : """{ "spell": { "effects": [{ "mill": 3 }] } }""", "{0}"));
        if (opponent) s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        CastOnce(s, mill);
        await s.RunUntilTurn();
        Assert.Equal(counters, s.Card(watcher).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task RemovingTheLastIceCounterSacrificesTheLandForA20x20Token()
    {
        var s = new Scenario();
        var land = s.Add(P0, Make("Ice Shelf", "Land", """
            { "entersWithCounters": 1, "entersWithCounterKind": "ice", "abilities": [
                { "cost": "{0}", "effects": [{ "removeCounters": 1, "what": "self", "kind": "ice" }], "text": "Remove an ice counter from this land." },
                { "trigger": "state", "when": { "counters": 0, "kind": "ice", "atMost": 0 }, "effects": [
                    { "sacrificeIt": "self" },
                    { "if": "youSacrificed", "then": [{ "tokens": 1, "token": { "name": "Deep Thing", "types": "Legendary Creature — Avatar", "power": 20, "toughness": 20, "colors": ["B"], "keywords": ["Flying", "Indestructible"] } }] }
                ], "text": "When there are no ice counters on this land, sacrifice it." }] }
            """));
        // Setting up a permanent does not run its enter-with counters: the land starts with its one ice counter as if it had entered.
        s.Card(land).Counters[CounterKind.Ice] = 1;
        bool removed = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!removed && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == land) is { } act) { removed = true; return act; }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.True(removed);
        Assert.Equal(Zone.Graveyard, s.Card(land).Zone);
        Assert.Contains(s.Game.State.Battlefield, id => s.Card(id).Name == "Deep Thing" && s.Card(id).Power == 20 && s.Card(id).Controller == P0);
    }

    [Theory]
    [InlineData(true, 2)]  // the static: the controller keeps both legends with the same name
    [InlineData(false, 1)] // without it: the legend rule puts one of them into the graveyard
    public async Task ANoLegendRuleStaticLetsItsControllerKeepTwoLegendsWithTheSameName(bool ignoreRule, int kept)
    {
        var s = new Scenario();
        if (ignoreRule) s.Add(P0, Make("Rule Breaker", "Enchantment", """
            { "abilities": [{ "static": { "affects": "self", "noLegendRuleForYou": true }, "text": "You aren't affected by the legend rule." }] }
            """, "{2}"));
        var captain = Make("Ash Captain", "Legendary Creature — Knight", "{}", "{2}{R}", "2/2");
        s.Add(P0, captain);
        s.Add(P0, captain);
        await s.RunUntilTurn();
        Assert.Equal(kept, s.Game.State.Battlefield.Count(id => s.Card(id).Name == "Ash Captain"));
    }

    [Theory]
    [InlineData(2, true, Zone.Battlefield)]  // pays {1} for its one age counter: stays
    [InlineData(2, false, Zone.Graveyard)]   // declines to pay: sacrificed
    [InlineData(0, true, Zone.Graveyard)]    // cannot pay: sacrificed
    public async Task CumulativeUpkeepSacrificesTheCreatureUnlessItsControllerPays(int lands, bool pay, Zone expected)
    {
        var s = new Scenario();
        var vine = s.Add(P0, Make("Vine Hulk", "Creature — Plant", "{}", "{2}{G}", "3/3", "Cumulative upkeep {1}", new[] { "Cumulative upkeep" }));
        s.Lands(P0, lands);
        s.Attacker.YesNo = (_, _) => pay;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        // The first upkeep (the game's first turn) is the one that puts the first age counter on it.
        await s.RunUntilTurn();
        Assert.Equal(expected, s.Card(vine).Zone);
        if (expected == Zone.Battlefield) Assert.Equal(1, s.Card(vine).CounterCount(CounterKind.Age));
    }

    [Fact]
    public async Task SearchingAnOpponentsLibraryTakesACreatureOntoTheBattlefieldUnderYourControl()
    {
        var s = new Scenario();
        var bear = s.Game.SetupInLibrary(P1, Make("Hidden Bear", "Creature — Bear", "{}", "{1}{G}", "2/2"));
        var search = s.InHand(P0, Make("Quiet Search", "Sorcery", """
            { "spell": { "targets": ["opponent"], "effects": [{ "searchLibraryTakeOnto": { "types": ["creature"] }, "whose": "target" }] } }
            """, "{0}"));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Choose = (_, request) => request.Options.Take(1).Select(o => o.Id).ToList();
        CastOnce(s, search);
        // Libraries are shuffled as the game starts: the creature is put back on top so it is not drawn into the opening hand.
        bool restacked = false;
        var cast = s.Attacker.Act;
        s.Attacker.Act = (view, legal) =>
        {
            if (!restacked) { restacked = true; s.Restack(P1, bear); }
            return cast(view, legal);
        };
        await s.RunUntilTurn();
        Assert.Equal(Zone.Battlefield, s.Card(bear).Zone);
        Assert.Equal(P0, s.Card(bear).Controller);
    }

    [Fact]
    public async Task SacrificingHalfTheLandsRoundsUp()
    {
        var s = new Scenario();
        s.Lands(P0, 5);
        var ritual = s.InHand(P0, Make("Half Price", "Sorcery", """
            { "additionalCost": { "sacrifice": { "types": ["land"] }, "sacrificeHalf": true }, "spell": { "effects": [{ "gainLife": 1 }] } }
            """, "{0}"));
        CastOnce(s, ritual);
        await s.RunUntilTurn();
        Assert.Equal(2, s.Game.State.Battlefield.Count(id => s.Card(id).Owner == P0 && s.Card(id).Types.HasFlag(CardType.Land)));
    }
}
