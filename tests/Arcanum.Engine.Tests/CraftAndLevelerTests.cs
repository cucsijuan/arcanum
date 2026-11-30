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

/// <summary>Craft (rule 702.167): materials from the battlefield and the graveyard, the cards used to craft a permanent; and levelers (rule 711).</summary>
public class CraftAndLevelerTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string script, string cost = "", string? pt = null, string keywords = "", string layout = "normal")
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"craft-{_next++}", ["name"] = name, ["layout"] = layout, ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = "",
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1],
            ["keywords"] = keywords == "" ? Array.Empty<string>() : new[] { keywords },
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    private delegate PlayerAction? Step(IReadOnlyList<PlayerAction> legal);

    private static void Script(Scenario s, params Step[] steps)
    {
        var q = new Queue<Step>(steps);
        s.Attacker.Act = (_, legal) =>
        {
            if (q.Count > 0 && q.Peek()(legal) is { } a) { q.Dequeue(); return a; }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
    }

    private static Step Activate(Scenario s, string name) => legal => legal.OfType<ActivateAbility>().FirstOrDefault(a => s.Card(a.Source).Name == name);

    private static void Mountains(Scenario s, int n) { for (int i = 0; i < n; i++) s.Add(P0, GenericCards.Mountain); }

    private static CardId PutInGraveyard(Scenario s, PlayerId owner, CardDefinition card)
    {
        var id = s.InHand(owner, card);
        var player = s.Game.State.GetPlayer(owner);
        player.Hand.Remove(id);
        player.Graveyard.Add(id);
        s.Card(id).Zone = Zone.Graveyard;
        return id;
    }

    /// <summary>An artifact that crafts into a creature whose power is the total power of the cards used to craft it.</summary>
    private static CardDefinition Lattice(string materials)
    {
        var front = Make("Clockwork Lattice", "Artifact", $$"""{ "abilities": [{ "craft": {{materials}}, "cost": "{1}", "text": "Craft with creature {1}" }] }""", "{1}", keywords: "Craft");
        var back = Make("Clockwork Raptor", "Artifact Creature — Dinosaur", """
            { "powerFrom": "powerExiledWithSource",
              "abilities": [{ "trigger": "enters", "effects": [{ "gainLife": "manaValueExiledWithSource" }], "text": "When this creature enters, you gain life equal to the mana value of the exiled cards used to craft it." }] }
            """, "", "*/3");
        return front with { BackFace = back };
    }

    [Fact]
    public async Task CraftingExilesTheMaterialsAndReturnsTheCardTransformedLinkedToThem()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var lattice = s.Add(P0, Lattice("""{ "filter": { "types": ["creature"] } }"""));
        var bear = PutInGraveyard(s, P0, Scenario.Creature("Cave Bear", 3, 3) with { ManaCost = Mana.ManaCost.Parse("{2}{G}") });
        int life = s.Game.State.GetPlayer(P0).Life;
        Script(s, Activate(s, "Clockwork Lattice"));
        s.Attacker.Choose = (_, req) => req.Options.Where(o => o.Id == bear).Select(o => o.Id).ToList();
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(lattice).Zone);
        Assert.True(s.Card(lattice).Transformed);
        Assert.Equal(Zone.Exile, s.Card(bear).Zone);
        Assert.Equal((lattice, s.Card(lattice).Version), s.Card(bear).ExiledWith);
        Assert.Equal(3, s.Card(lattice).Power);
        Assert.Equal(life + 3, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task CraftUsesAnotherPermanentYouControlButNotTheSource()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var lattice = s.Add(P0, Lattice("""{ "filter": { "types": ["artifact"] } }"""));
        var relic = s.Add(P0, new CardDefinition { Name = "Old Relic", Types = CardType.Artifact });
        Script(s, Activate(s, "Clockwork Lattice"));
        IReadOnlyList<CardId>? offered = null;
        s.Attacker.Choose = (_, req) => { offered ??= req.Options.Select(o => o.Id).ToList(); return req.Options.Take(1).Select(o => o.Id).ToList(); };
        await s.RunUntilTurn();

        Assert.Equal(new[] { relic }, offered);
        Assert.Equal(Zone.Exile, s.Card(relic).Zone);
        Assert.True(s.Card(lattice).Transformed);
    }

    [Fact]
    public async Task CraftCantBeActivatedWithoutMaterialsOrAtInstantSpeed()
    {
        var s = new Scenario();
        Mountains(s, 1);
        s.Add(P0, Lattice("""{ "filter": { "types": ["creature"] } }"""));
        bool offered = false;
        s.Attacker.Act = (_, legal) =>
        {
            offered |= legal.OfType<ActivateAbility>().Any(a => s.Card(a.Source).Name == "Clockwork Lattice");
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.False(offered);
    }

    [Fact]
    public async Task CraftWithOneOfEachNeedsADifferentObjectForEachKind()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var lattice = s.Add(P0, Lattice("""{ "eachOf": [{ "subtype": "Dinosaur" }, { "subtype": "Pirate" }] }"""));
        var dino = PutInGraveyard(s, P0, Scenario.Creature("Small Dinosaur", 2, 2) with { Subtypes = new[] { "Dinosaur" } });
        var dino2 = s.Add(P0, Scenario.Creature("Big Dinosaur", 5, 5) with { Subtypes = new[] { "Dinosaur" } });
        var pirate = PutInGraveyard(s, P0, Scenario.Creature("Old Pirate", 1, 1) with { Subtypes = new[] { "Pirate" } });
        Script(s, Activate(s, "Clockwork Lattice"));
        s.Attacker.Choose = (_, req) => req.Options.Where(o => o.Id == dino || o.Id == pirate).Select(o => o.Id).ToList();
        await s.RunUntilTurn();

        Assert.True(s.Card(lattice).Transformed);
        Assert.Equal(3, s.Card(lattice).Power);
        Assert.Equal(Zone.Battlefield, s.Card(dino2).Zone);
    }

    [Fact]
    public async Task CraftWithTwoThatShareACardTypeNeedsAPairThatSharesOne()
    {
        var s = new Scenario();
        Mountains(s, 1);
        s.Add(P0, Lattice("""{ "count": 2, "shareCardType": true }"""));
        s.Add(P0, new CardDefinition { Name = "Old Relic", Types = CardType.Artifact });
        PutInGraveyard(s, P0, Scenario.Creature("Cave Bear", 3, 3));
        bool offered = false;
        s.Attacker.Act = (_, legal) =>
        {
            offered |= legal.OfType<ActivateAbility>().Any(a => s.Card(a.Source).Name == "Clockwork Lattice");
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.False(offered);

        var s2 = new Scenario();
        Mountains(s2, 1);
        var lattice = s2.Add(P0, Lattice("""{ "count": 2, "shareCardType": true }"""));
        var relic = s2.Add(P0, new CardDefinition { Name = "Old Relic", Types = CardType.Artifact });
        var bear = PutInGraveyard(s2, P0, Scenario.Creature("Cave Bear", 3, 3));
        var wolf = PutInGraveyard(s2, P0, Scenario.Creature("Cave Wolf", 2, 2));
        Script(s2, Activate(s2, "Clockwork Lattice"));
        s2.Attacker.Choose = (_, req) => req.Options.Where(o => o.Id == bear || o.Id == wolf).Select(o => o.Id).ToList();
        await s2.RunUntilTurn();
        Assert.Equal(Zone.Battlefield, s2.Card(relic).Zone);
        Assert.True(s2.Card(lattice).Transformed);
        Assert.Equal(5, s2.Card(lattice).Power);
    }

    [Fact]
    public async Task ALevelerGetsLevelCountersAsASorceryAndItsLevelRangesApply()
    {
        var leveler = Make("Reef Captain", "Creature — Merfolk Soldier", """
            { "abilities": [
              { "cost": "{1}", "sorcery": true, "effects": [{ "counters": 1, "what": "self", "kind": "level" }], "text": "Level up {1}" },
              { "static": { "affects": "self", "while": { "counters": 2, "kind": "level", "atMost": 3 }, "setPower": 3, "setToughness": 3, "keywords": ["Flying"] }, "text": "LEVEL 2-3 3/3 Flying" },
              { "static": { "affects": "self", "while": { "counters": 4, "kind": "level" }, "setPower": 4, "setToughness": 4, "keywords": ["Flying"] }, "text": "LEVEL 4+ 4/4 Flying" }
            ] }
            """, "{U}{U}", "2/2", "Level up", "leveler");
        var s2 = new Scenario();
        Mountains(s2, 2);
        var id2 = s2.Add(P0, leveler);
        Script(s2, Activate(s2, "Reef Captain"), Activate(s2, "Reef Captain"));
        await s2.RunUntilTurn();
        Assert.Equal(2, s2.Card(id2).CounterCount(CounterKind.Level));
        Assert.Equal(3, s2.Card(id2).Power);
        Assert.True(s2.Card(id2).Has(Keyword.Flying));

        var s4 = new Scenario();
        Mountains(s4, 4);
        var id4 = s4.Add(P0, leveler);
        Script(s4, Activate(s4, "Reef Captain"), Activate(s4, "Reef Captain"), Activate(s4, "Reef Captain"), Activate(s4, "Reef Captain"));
        await s4.RunUntilTurn();
        Assert.Equal(4, s4.Card(id4).Power);
    }

    [Fact]
    public void ALevelerWithoutCountersHasItsPrintedPowerAndToughness()
    {
        var s = new Scenario();
        var id = s.Add(P0, Make("Plain Leveler", "Creature — Merfolk", """
            { "abilities": [{ "static": { "affects": "self", "while": { "counters": 2, "kind": "level", "atMost": 3 }, "setPower": 3, "setToughness": 3 }, "text": "LEVEL 2-3 3/3" }] }
            """, "{U}", "2/2", "Level up", "leveler"));
        Assert.Equal(2, s.Card(id).Power);
    }

    /// <summary>A craft front face that returns the given back face when crafted.</summary>
    private static CardDefinition Crafter(string name, string materials, CardDefinition back) =>
        Make(name, "Artifact", $$"""{ "abilities": [{ "craft": {{materials}}, "cost": "{1}", "text": "Craft with {1}" }] }""", "{1}", keywords: "Craft") with { BackFace = back };

    [Fact]
    public async Task ACraftedCardChoosesASharedTypeAndItsTapAbilityMakesTheNextSpellOfThatTypeFree()
    {
        var back = Make("Clockwork Relay", "Artifact Creature — Construct", """
            { "chooseOnEnter": "cardType", "chooseCardTypeSharedByExiled": true,
              "abilities": [{ "cost": "{T}", "effects": [{ "nextSpellOfChosenTypeFree": true }], "text": "The next creature spell you cast this turn costs {0}." }] }
            """, "", "1/1", "Haste");
        var s = new Scenario();
        Mountains(s, 1);
        s.Add(P0, Crafter("Clockwork Crate", """{ "count": 2, "shareCardType": true }""", back));
        var gear = PutInGraveyard(s, P0, Scenario.Creature("Old Gear", 1, 1) with { Types = CardType.Artifact | CardType.Creature });
        var bolt = PutInGraveyard(s, P0, Scenario.Creature("Old Bolt", 2, 2) with { Types = CardType.Artifact | CardType.Creature });
        var bear = s.InHand(P0, Scenario.Creature("Cave Bear", 3, 3));
        var offered = new List<string>();
        s.Attacker.Option = (_, req) => { offered.AddRange(req.Options); return offered.IndexOf("Creature"); };
        Script(s, Activate(s, "Clockwork Crate"), Activate(s, "Clockwork Relay"), legal => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == bear));
        s.Attacker.Choose = (_, req) => req.Options.Where(o => o.Id == gear || o.Id == bolt).Select(o => o.Id).ToList();
        await s.RunUntilTurn();

        Assert.Equal(new[] { "Artifact", "Creature" }, offered.OrderBy(o => o));
        Assert.Equal(Zone.Battlefield, s.Card(bear).Zone);
        Assert.Empty(s.Game.State.GetPlayer(P0).NextSpellOfTypeFreeThisTurn);
    }

    [Fact]
    public async Task ACraftedCardsTapAbilityCastsARandomExiledInstantFreeWithoutAChoice()
    {
        var back = Make("Clockwork Vault", "Artifact", """
            { "abilities": [{ "cost": "{T}", "effects": [
                { "choose": { "types": ["instant"], "zone": "exile" }, "among": "exiledWithThis", "atRandom": true },
                { "castFreeNow": "chosen" }
              ], "text": "Cast a random instant exiled with this for free." }] }
            """);
        var s = new Scenario();
        Mountains(s, 1);
        var vault = s.Add(P0, Crafter("Clockwork Lock", """{ "filter": { "types": ["instant"] } }""", back));
        var charm = PutInGraveyard(s, P0, Make("Quick Charm", "Instant", """{ "spell": { "effects": [{ "gainLife": 1 }] } }""", "{R}"));
        int life = s.Game.State.GetPlayer(P0).Life;
        int chooseCalls = 0;
        Script(s, Activate(s, "Clockwork Lock"), Activate(s, "Clockwork Vault"));
        s.Attacker.Choose = (_, req) => { chooseCalls++; return req.Options.Where(o => o.Id == charm).Select(o => o.Id).ToList(); };
        await s.RunUntilTurn();

        Assert.True(s.Card(vault).Transformed);
        Assert.Equal(2, chooseCalls); // the craft's materials, then the "you may cast" prompt for the chosen card; the random pick asks nothing
        Assert.NotEqual(Zone.Exile, s.Card(charm).Zone);
        Assert.Equal(life + 1, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task ACraftedCreatureHasTheFlyingAndProtectionOfTheExiledCardsAndNotTrample()
    {
        var back = Make("Clockwork Griffin", "Artifact Creature — Construct", """
            { "abilities": [{ "static": { "affects": "self", "keywordsFromExiled": ["Flying", "Protection"] }, "text": "This creature has flying and protection from each exiled card's keywords." }] }
            """, "", "2/2");
        var s = new Scenario();
        Mountains(s, 1);
        var griffin = s.Add(P0, Crafter("Clockwork Eggs", """{ "count": 2, "filter": { "types": ["creature"] } }""", back));
        var flyer = PutInGraveyard(s, P0, Scenario.Creature("Old Wing", 1, 1, Keyword.Flying));
        var shield = PutInGraveyard(s, P0, Scenario.Creature("Old Shield", 1, 1, Keyword.ProtectionFromRed));
        Script(s, Activate(s, "Clockwork Eggs"));
        s.Attacker.Choose = (_, req) => req.Options.Where(o => o.Id == flyer || o.Id == shield).Select(o => o.Id).ToList();
        await s.RunUntilTurn();

        Assert.True(s.Card(griffin).Transformed);
        Assert.True(s.Card(griffin).Has(Keyword.Flying));
        Assert.True(s.Card(griffin).Has(Keyword.ProtectionFromRed));
        Assert.False(s.Card(griffin).Has(Keyword.Trample));
    }

    [Fact]
    public async Task AnEquipmentCraftedWithACreatureIsACopyOfItWhileAttached()
    {
        var back = Make("Clockwork Hilt", "Artifact — Equipment", """
            { "copyChosenExiledWhenAttached": true,
              "abilities": [{ "cost": "{1}", "equip": true, "sorcery": true, "targets": [{ "kind": "creature", "controller": "you" }], "effects": [{ "attach": "target" }], "text": "Equip {1}" }] }
            """);
        var s = new Scenario();
        Mountains(s, 3);
        var hilt =s.Add(P0, Crafter("Clockwork Pommel", """{ "filter": { "types": ["creature"] } }""", back));
        PutInGraveyard(s, P0, Scenario.Creature("Cave Bear", 3, 3));
        var host = s.Add(P0, Scenario.Creature("Host Wolf", 2, 2));
        var other = s.Add(P0, Scenario.Creature("Other Wolf", 2, 2));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(s.Card(hilt).AttachedTo == host ? other : host) };
        Script(s, Activate(s, "Clockwork Pommel"), Activate(s, "Clockwork Hilt"), Activate(s, "Clockwork Hilt"));
        s.Attacker.Choose = (_, req) => req.Options.Where(o => o.Name == "Cave Bear").Select(o => o.Id).ToList();
        await s.RunUntilTurn();

        Assert.Equal(other, s.Card(hilt).AttachedTo);
        Assert.Equal("Cave Bear", s.Card(other).Name);
        Assert.Equal(3, s.Card(other).Power);
        Assert.Equal("Host Wolf", s.Card(host).Name);
        Assert.Equal(2, s.Card(host).Power);
    }

    [Fact]
    public async Task ACreatureTappedByAnAbilityCantActivateItsAbilitiesUntilItUntaps()
    {
        var s = new Scenario();
        Mountains(s, 2);
        var golem = s.Add(P0, Make("Ruin Golem", "Artifact Creature — Golem", """
            { "abilities": [{ "cost": "{1}", "effects": [{ "gainLife": 1 }], "text": "{1}: You gain 1 life." }] }
            """, "{1}", "2/2"));
        var tapper = s.Add(P0, Make("Clockwork Tapper", "Artifact", """
            { "abilities": [{ "cost": "{1}", "targets": [{ "kind": "creature", "controller": "you" }], "effects": [{ "tap": "target" }, { "cantActivateWhileTapped": "target" }], "text": "Tap target creature you control. It can't activate its abilities while it's tapped." }] }
            """, "{1}"));
        bool used = false, sawTapped = false, offeredWhileTapped = false, offeredAfterUntap = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!used && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == tapper) is { } use) { used = true; return use; }
            if (!used) return PassPriority.Instance;
            bool offered = legal.OfType<ActivateAbility>().Any(a => a.Source == golem);
            if (s.Card(golem).Tapped)
            {
                sawTapped = true;
                offeredWhileTapped |= offered;
                s.Card(golem).Tapped = false; // untapped by the next untap step
            }
            else offeredAfterUntap |= offered;
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();

        Assert.True(sawTapped);
        Assert.False(offeredWhileTapped);
        Assert.True(offeredAfterUntap);
    }

    [Fact]
    public async Task APermanentEnteringTriggersAForDoubleFacedArtifactButNotASingleFacedOne()
    {
        var watcher = Make("Twin Watcher", "Enchantment", """
            { "abilities": [{ "trigger": "permanentEnters", "filter": { "types": ["artifact"], "controller": "you", "doubleFaced": true }, "effects": [{ "gainLife": 1 }], "text": "Whenever a double-faced artifact you control enters, you gain 1 life." }] }
            """);
        var twin = Make("Twin Relic", "Artifact", "{}", "{1}") with { BackFace = Make("Twin Relic Back", "Artifact", "{}") };
        var plain = Make("Plain Relic", "Artifact", "{}", "{1}");

        Assert.Equal(1, await LifeGainedByCasting(watcher, twin));
        Assert.Equal(0, await LifeGainedByCasting(watcher, plain));
    }

    /// <summary>The life a player gains from casting <paramref name="cast"/> while a watcher is on the battlefield.</summary>
    private static async Task<int> LifeGainedByCasting(CardDefinition watcher, CardDefinition cast)
    {
        var s = new Scenario();
        Mountains(s, 1);
        s.Add(P0, watcher);
        var id = s.InHand(P0, cast);
        int life = s.Game.State.GetPlayer(P0).Life;
        Script(s, legal => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == id));
        await s.RunUntilTurn();
        return s.Game.State.GetPlayer(P0).Life - life;
    }
}
