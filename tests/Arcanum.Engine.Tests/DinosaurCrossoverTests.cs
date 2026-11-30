// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using System.Text.Json;
using Arcanum.Cards;
using Arcanum.Data.CardData;
using Arcanum.Data.Scripts;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>Card rules of a crossover set's cards: emerge, prowl, exploit, bloodthirst, delayed triggers, become, escape, cast from exile and filters on the controller's graveyard.</summary>
public class DinosaurCrossoverTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string script, string cost = "", string? pt = null)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"dino-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = "",
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1],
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
    public async Task EmergeSacrificesACreatureAndPaysTheReducedCost()
    {
        var s = new Scenario();
        var islands = new List<CardId>();
        for (int i = 0; i < 3; i++) islands.Add(s.Add(P0, GenericCards.Island));
        var sacrificed = s.Add(P0, Make("Grove Herald", "Creature — Human", "{}", "{3}{G}", "2/2"));
        var titan = s.InHand(P0, Make("Murk Behemoth", "Creature — Giant", """{ "emerge": "{6}{U}" }""", "{6}{U}{U}", "5/5"));
        s.Attacker.YesNo = (_, _) => true;
        s.Attacker.Option = (_, req) => Math.Max(0, req.Options.ToList().FindIndex(o => o.Contains("Emerge")));
        s.Attacker.Choose = (_, req) => req.Options.Where(o => o.Id == sacrificed).Select(o => o.Id).ToList();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == titan) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(titan).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(sacrificed).Zone);
        Assert.All(islands, id => Assert.True(s.Card(id).Tapped));
    }

    private const string BounceNonDinosaursScript = """
        { "abilities": [{ "trigger": "enters", "when": "wasCast",
            "effects": [{ "bounce": { "each": { "types": ["creature"], "notSubtype": "Dinosaur", "controller": "any" } } }] }] }
        """;

    [Fact]
    public async Task WhenCastItBouncesEachNonDinosaurCreatureButNotADinosaur()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var human = s.Add(P1, Make("Field Hand", "Creature — Human", "{}", "", "2/2"));
        var lizard = s.Add(P1, Make("Ridge Lizard", "Creature — Dinosaur", "{}", "", "3/3"));
        var raptor = s.InHand(P0, Make("Vale Raptor", "Creature — Dinosaur", BounceNonDinosaursScript, "{R}", "2/2"));
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == raptor) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Hand, s.Card(human).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(lizard).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(raptor).Zone);
    }

    private const string ProwlBannerScript = """{ "spellsHaveProwl": { "filter": { "subtype": "Dinosaur" }, "cost": "{R}" } }""";

    [Fact]
    public async Task ADinosaurSpellCanBeCastForProwlAfterADinosaurDealtCombatDamage()
    {
        var s = new Scenario();
        Mountains(s, 1);
        s.Add(P0, Make("Prowl Banner", "Artifact", ProwlBannerScript));
        s.Add(P0, Make("Field Raptor", "Creature — Dinosaur", "{}", "", "2/2"));
        var giant = s.InHand(P0, Make("Granite Tusker", "Creature — Dinosaur", "{}", "{5}{R}", "3/3"));
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == giant) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(giant).Zone);
    }

    [Fact]
    public async Task ADinosaurSpellCannotBeCastForProwlWithoutCombatDamage()
    {
        var s = new Scenario();
        Mountains(s, 1);
        s.Add(P0, Make("Prowl Banner", "Artifact", ProwlBannerScript));
        s.Add(P0, Make("Field Raptor", "Creature — Dinosaur", "{}", "", "2/2"));
        var giant = s.InHand(P0, Make("Granite Tusker", "Creature — Dinosaur", "{}", "{5}{R}", "3/3"));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == giant) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Hand, s.Card(giant).Zone);
    }

    private const string ExploitHallScript = """
        { "abilities": [
            { "static": { "affects": "creatures:you", "subtype": "Human", "keywords": ["Exploit"] } },
            { "trigger": "creatureExploits", "filter": { "types": ["creature"], "notSubtype": "Human", "controller": "you" },
              "effects": [{ "draw": 1 }, { "if": { "atLeast": "triggeredPower", "value": 3 }, "then": [{ "tokens": 1, "token": "Treasure" }] }] }
        ] }
        """;

    [Fact]
    public async Task AnExploitingHumanDrawsAndMakesATreasureWhenItSacrificesAThreePowerCreature()
    {
        var s = new Scenario();
        Mountains(s, 1);
        s.Add(P0, Make("Exploit Hall", "Enchantment", ExploitHallScript));
        var ox = s.Add(P0, Make("Iron Ox", "Creature — Ox", "{}", "", "3/3"));
        var scout = s.InHand(P0, Make("Hollow Tracker", "Creature — Human", "{}", "{R}", "2/2"));
        s.Attacker.Choose = (_, req) => req.Options.Where(o => o.Id == ox).Select(o => o.Id).ToList();
        int library = -1;
        s.Attacker.Act = (_, legal) =>
        {
            if (library < 0) library = s.Game.State.GetPlayer(P0).Library.Count;
            return legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == scout) is { } cast ? cast : PassPriority.Instance;
        };
        await s.RunUntilTurn();

        var p0 = s.Game.State.GetPlayer(P0);
        Assert.Equal(Zone.Graveyard, s.Card(ox).Zone);
        Assert.Equal(library - 1, p0.Library.Count);
        Assert.True(s.Game.State.Cards.Values.Any(c => c.Zone == Zone.Battlefield && c.Controller == P0 && c.Name == "Treasure"));
    }

    [Fact]
    public async Task AChooseOpponentAtRandomThatCannotSacrificeTakesFourDamage()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var grim = s.InHand(P0, Make("Grim Lottery", "Sorcery", """
            { "spell": { "effects": [
                { "chooseOpponent": true, "atRandom": true },
                { "unless": "chosenPlayer", "options": [{ "sacrifice": { "types": ["creature"], "token": false } }], "otherwise": [{ "damage": 4, "to": "triggeredPlayer" }] }
            ] } }
            """, "{R}"));
        int life = s.Game.State.GetPlayer(P1).Life;
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == grim) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(life - 4, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task ACreatureWithBloodthirstEntersWithTwoCountersAfterTwoDamageToOpponents()
    {
        var s = new Scenario();
        Mountains(s, 2);
        var ping = s.InHand(P0, Make("Scorch Ping", "Sorcery", """{ "spell": { "effects": [{ "damage": 2, "to": "opponents" }] } }""", "{R}"));
        var fiend = s.InHand(P0, Make("Crimson Stalker", "Creature — Dinosaur", """{ "entersWithCounters": "damageToOpponentsThisTurn" }""", "{R}", "1/1"));
        bool burned = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!burned && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == ping) is { } burn) { burned = true; return burn; }
            if (burned && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == fiend) is { } cast) return cast;
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(2, s.Card(fiend).CounterCount(CounterKind.PlusOnePlusOne));
    }

    private const string DecreeScript = """
        { "spell": { "effects": [{ "untilYourNextTurnWhenever": { "trigger": "permanentBecomesTapped",
            "filter": { "types": ["creature"], "controller": "any" }, "effects": [{ "destroy": "triggered" }],
            "text": "Whenever a creature becomes tapped, destroy it." } }] } }
        """;

    private const string TapForLifeScript = """{ "abilities": [{ "cost": "{T}", "effects": [{ "gainLife": 1 }] }] }""";

    [Fact]
    public async Task ACreatureThatBecomesTappedWhileTheDecreeLastsIsDestroyed()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var tapper = s.Add(P0, Make("Tap Oracle", "Creature — Human", TapForLifeScript, "", "2/2"));
        var decree = s.InHand(P0, Make("Tap Decree", "Sorcery", DecreeScript, "{R}"));
        bool cast = false, tapped = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!cast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == decree) is { } play) { cast = true; return play; }
            if (cast && !tapped && s.Card(decree).Zone == Zone.Graveyard && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == tapper) is { } use) { tapped = true; return use; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.True(tapped);
        Assert.Equal(Zone.Graveyard, s.Card(tapper).Zone);
    }

    [Fact]
    public async Task TheDecreeEndsWhenYourNextTurnBegins()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var decree = s.InHand(P0, Make("Tap Decree", "Sorcery", DecreeScript, "{R}"));
        var second = s.Add(P0, Make("Tap Oracle", "Creature — Human", TapForLifeScript, "", "2/2"));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>(); // attacking taps it, which the decree would destroy
        bool cast = false, used = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!cast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == decree) is { } play) { cast = true; return play; }
            if (!used && s.Game.State.TurnNumber == 3 && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == second) is { } use) { used = true; return use; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(4);

        Assert.True(used);
        Assert.Equal(Zone.Battlefield, s.Card(second).Zone);
        Assert.True(s.Card(second).Tapped);
    }

    private const string DelayedBurnScript = """
        { "spell": { "targets": ["creature"], "effects": [{ "atNextEndStepAbout": "target",
            "targets": [{ "kind": "land", "controller": "any", "text": "target land" }],
            "effects": [{ "damage": 3, "to": "triggered", "from": "target" }],
            "text": "At the beginning of the next end step, target land deals 3 damage to that creature." }] } }
        """;

    [Fact]
    public async Task ADelayedEndStepTriggerDealsDamageFromTheTargetLandToTheCreature()
    {
        var s = new Scenario();
        var mountain = Mountains(s, 1)[0];
        var bear = s.Add(P1, Scenario.Creature("Cave Bear", 3, 3));
        var burn = s.InHand(P0, Make("Ember Vow", "Sorcery", DelayedBurnScript, "{R}"));
        s.Attacker.Targets = (_, req) => Enumerable.Range(0, req.Legal.Count)
            .Select(i => req.LegalAt(i).Any(t => t.Card == bear) ? Target.Of(bear) : Target.Of(mountain)).ToList();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == burn) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(bear).Zone);
    }

    [Fact]
    public async Task AnEnchantmentMakesTheOpponentsArtifactAWallUntilItLeaves()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var idol = s.Add(P1, Make("Brass Idol", "Artifact", "{}"));
        var maker = s.Add(P0, Make("Wall Maker", "Enchantment", """
            { "abilities": [{ "cost": "{0}", "targets": [{ "kind": "artifact", "controller": "opponent" }],
                "effects": [{ "become": "target", "power": 0, "toughness": 4, "addTypes": ["creature"], "addSubtypes": ["Wall"], "keywords": ["Defender"], "whileYouControlSource": true }] }] }
            """));
        var glyph = s.InHand(P0, Make("Shatter Glyph", "Sorcery", """{ "spell": { "targets": ["enchantment"], "effects": [{ "destroy": "target" }] } }""", "{R}"));
        s.Attacker.Targets = (_, req) => req.LegalAt(0).Any(t => t.Card == idol) ? new[] { Target.Of(idol) } : new[] { Target.Of(maker) };
        bool made = false, cast = false, during = false, duringWall = false, after = true;
        int duringToughness = 0;
        s.Attacker.Act = (_, legal) =>
        {
            if (!made && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == maker) is { } use) { made = true; return use; }
            if (made && !cast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == glyph) is { } play)
            {
                cast = true;
                during = s.Card(idol).IsCreature;
                duringWall = s.Card(idol).HasSubtype("Wall");
                duringToughness = s.Card(idol).Toughness;
                return play;
            }
            if (cast && s.Card(maker).Zone == Zone.Graveyard) after = s.Card(idol).IsCreature;
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.True(during);
        Assert.True(duringWall);
        Assert.Equal(4, duringToughness);
        Assert.Equal(Zone.Graveyard, s.Card(maker).Zone);
        Assert.False(after);
    }

    [Fact]
    public async Task ADinosaurInYourGraveyardEscapesWhenYouExileThreeOtherCards()
    {
        var s = new Scenario();
        Mountains(s, 1);
        s.Add(P0, Make("Bone Ward", "Enchantment", """{ "rules": ["GraveyardDinosaursHaveEscape"] }"""));
        var raptor = PutInGraveyard(s, P0, Make("Dune Raptor", "Creature — Dinosaur", "{}", "{R}", "2/2"));
        var filler = Make("Dust Note", "Sorcery", "{}", "{1}");
        var others = new[] { PutInGraveyard(s, P0, filler), PutInGraveyard(s, P0, filler), PutInGraveyard(s, P0, filler) };
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == raptor) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(raptor).Zone);
        Assert.All(others, id => Assert.Equal(Zone.Exile, s.Card(id).Zone));
    }

    [Fact]
    public async Task OtherDinosaursEnterWithTheCounterKindsOfThisPermanent()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var hatch = s.Add(P0, Make("Nest Hatch", "Enchantment", """{ "othersEnterWithCounterKindsOfThis": { "types": ["creature"], "subtype": "Dinosaur" } }"""));
        s.Card(hatch).Counters[CounterKind.Flying] = 1;
        s.Card(hatch).Counters[CounterKind.PlusOnePlusOne] = 1;
        var raptor = s.InHand(P0, Make("Vale Raptor", "Creature — Dinosaur", "{}", "{R}", "2/2"));
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == raptor) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(1, s.Card(raptor).CounterCount(CounterKind.Flying));
        Assert.Equal(1, s.Card(raptor).CounterCount(CounterKind.PlusOnePlusOne));
    }

    private const string KeywordNestScript = """
        { "entersDiscardingForKeywordCounters": { "types": ["creature"] },
          "abilities": [{ "trigger": "enters", "effects": [{ "draw": "countersOnSelf" }] }] }
        """;

    [Fact]
    public async Task DiscardingACreatureGivesTheNewCreatureItsKeywordCountersAndYouDrawForThem()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var nest = s.InHand(P0, Make("Nest Keeper", "Creature — Dinosaur", KeywordNestScript, "{R}", "2/2"));
        var bird = s.InHand(P0, Scenario.Creature("Sky Bird", 1, 1, Keyword.Flying, Keyword.Trample));
        s.Attacker.Choose = (_, req) => req.Options.Where(o => o.Id == bird).Select(o => o.Id).ToList();
        int library = -1;
        s.Attacker.Act = (_, legal) =>
        {
            if (library < 0) library = s.Game.State.GetPlayer(P0).Library.Count;
            return legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == nest) is { } cast ? cast : PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(bird).Zone);
        Assert.Equal(1, s.Card(nest).CounterCount(CounterKind.Flying));
        Assert.Equal(1, s.Card(nest).CounterCount(CounterKind.Trample));
        Assert.Equal(library - 2, s.Game.State.GetPlayer(P0).Library.Count);
    }

    private const string RelayScript = """
        { "castExiledWithThis": { "filter": {}, "eachPlayerNotOwned": true, "anyMana": true },
          "abilities": [{ "cost": "{0}", "targets": [{ "kind": "graveyardCard", "controller": "any" }],
            "effects": [{ "exile": "target", "linked": true }] }] }
        """;

    [Fact]
    public async Task ACardExiledWithTheRelayIsCastByTheOpponentOnYourTurnButNotByItsOwner()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var relay = s.Add(P0, Make("Exile Relay", "Artifact", RelayScript));
        var theirs = PutInGraveyard(s, P1, Make("Tide Ripple", "Instant", """{ "spell": { "effects": [{ "gainLife": 1 }] } }""", "{U}"));
        var ownCard = PutInGraveyard(s, P0, Make("Ember Snap", "Instant", """{ "spell": { "effects": [{ "gainLife": 1 }] } }""", "{U}"));
        var aim = ownCard;
        int life = s.Game.State.GetPlayer(P0).Life;
        bool exiledOwn = false, exiledTheirs = false, cast = false, offeredOwn = false;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(aim) };
        s.Attacker.Act = (_, legal) =>
        {
            offeredOwn |= legal.OfType<CastSpell>().Any(c => c.Card == ownCard);
            if (!exiledOwn && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == relay) is { } own) { exiledOwn = true; aim = ownCard; return own; }
            if (exiledOwn && !exiledTheirs && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == relay) is { } other) { exiledTheirs = true; aim = theirs; return other; }
            if (exiledTheirs && !cast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == theirs) is { } play) { cast = true; return play; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.True(cast);
        Assert.False(offeredOwn);
        Assert.Equal(Zone.Exile, s.Card(ownCard).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(theirs).Zone);
        Assert.Equal(life + 1, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task EachPlayerMayPutOneCreatureFromTheirHandWhenTheSpellIsCast()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var show = s.InHand(P0, Make("Trade Summit", "Sorcery", """
            { "spell": { "effects": [{ "eachPutsFromHand": { "types": ["creature"] }, "who": "everyone", "max": 1 }] } }
            """, "{R}"));
        var first = s.InHand(P0, Make("Tide Hound", "Creature — Dog", "{}", "{1}", "2/2"));
        var second = s.InHand(P0, Make("Ash Hound", "Creature — Dog", "{}", "{1}", "2/2"));
        int? max = null;
        s.Attacker.Choose = (_, req) =>
        {
            max ??= req.Max;
            return req.Options.Take(1).Select(o => o.Id).ToList();
        };
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == show) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(1, max);
        Assert.Equal(1, new[] { first, second }.Count(id => s.Card(id).Zone == Zone.Battlefield));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task ACreatureOfManaValueTwoIsATargetOnlyWhenYourGraveyardHasTwoCards(int graveyardCards, bool legal)
    {
        var s = new Scenario();
        Mountains(s, 1);
        var hound = s.Add(P1, Make("Cave Hound", "Creature — Dinosaur", "{}", "{1}{1}", "2/2"));
        for (int i = 0; i < graveyardCards; i++) PutInGraveyard(s, P1, GenericCards.Forest);
        var cut = s.InHand(P0, Make("Hex Cut", "Sorcery", """
            { "spell": { "targets": [{ "kind": "creature", "controller": "any", "filter": { "maxManaValueControllersGraveyard": true } }], "effects": [{ "destroy": "target" }] } }
            """, "{R}"));
        bool allowed = false, tried = false;
        s.Attacker.Targets = (_, req) =>
        {
            allowed |= req.IsAllowed(0, Target.Of(hound), new List<Target>());
            return allowed ? new[] { Target.Of(hound) } : null;
        };
        s.Attacker.Act = (_, legal) =>
        {
            if (!tried && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == cut) is { } cast) { tried = true; return cast; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(legal, allowed);
        Assert.Equal(legal ? Zone.Graveyard : Zone.Battlefield, s.Card(hound).Zone);
    }

    private const string OneAttackerScript = """{ "oneAttackerAgainstYou": { "not": "untapped" } }""";

    [Fact]
    public async Task OneAttackerAgainstYouAllowsOnlyOneAttackerWhileTheCreatureIsTapped()
    {
        var s = new Scenario();
        var bear = s.Add(P0, Make("Fern Bear", "Creature — Bear", "{}", "", "2/2"));
        var cub = s.Add(P0, Make("Fern Cub", "Creature — Bear", "{}", "", "1/1"));
        var guard = s.Add(P1, Make("Hide Guard", "Creature — Dinosaur", OneAttackerScript, "", "1/4"));
        s.Card(guard).Tapped = true;
        AttackRequest? request = null;
        s.Attacker.Attack = (view, _, _) => { request = view.AttackRequest; return Array.Empty<AttackDeclaration>(); };
        await s.RunUntilTurn();
        Assert.NotNull(request);
        Assert.Contains(P1, request!.OneAttackerPlayers);
        var both = new[] { new AttackDeclaration(bear, P1), new AttackDeclaration(cub, P1) };
        Assert.False(request.IsLegal(both, out _));
        Assert.True(request.IsLegal(new[] { new AttackDeclaration(bear, P1) }, out _));
    }

    [Fact]
    public async Task OneAttackerAgainstYouIsNotInEffectWhileTheCreatureIsUntapped()
    {
        var s = new Scenario();
        var bear = s.Add(P0, Make("Fern Bear", "Creature — Bear", "{}", "", "2/2"));
        var cub = s.Add(P0, Make("Fern Cub", "Creature — Bear", "{}", "", "1/1"));
        s.Add(P1, Make("Hide Guard", "Creature — Dinosaur", OneAttackerScript, "", "1/4"));
        AttackRequest? request = null;
        s.Attacker.Attack = (view, _, _) => { request = view.AttackRequest; return Array.Empty<AttackDeclaration>(); };
        await s.RunUntilTurn();
        Assert.NotNull(request);
        Assert.Empty(request!.OneAttackerPlayers);
        Assert.True(request.IsLegal(new[] { new AttackDeclaration(bear, P1), new AttackDeclaration(cub, P1) }, out _));
    }

    private const string OneBlockerTriggerScript = """{ "abilities": [{ "trigger": "attacks", "effects": [{ "opponentsBlockWithOneThisCombat": true }] }] }""";

    [Fact]
    public async Task OpponentsBlockWithOneThisCombatAllowsOnlyOneBlockingCreature()
    {
        var s = new Scenario();
        var first = s.Add(P0, Make("Ridge Charger", "Creature — Dinosaur", OneBlockerTriggerScript, "", "3/3"));
        var second = s.Add(P0, Make("Field Raptor", "Creature — Dinosaur", "{}", "", "2/2"));
        var wallA = s.Add(P1, Make("Stone Sentry", "Creature — Wall", "{}", "", "0/4"));
        var wallB = s.Add(P1, Make("Clay Sentry", "Creature — Wall", "{}", "", "0/4"));
        BlockRequest? request = null;
        s.Defender.Block = (_, _, _) => { request = s.Defender.LastBlockRequest; return Array.Empty<BlockDeclaration>(); };
        await s.RunUntilTurn();
        Assert.NotNull(request);
        Assert.True(request!.OneBlockingCreature);
        var both = new[] { new BlockDeclaration(wallA, first), new BlockDeclaration(wallB, second) };
        Assert.False(request.IsLegal(both, out _));
        Assert.True(request.IsLegal(new[] { new BlockDeclaration(wallA, first) }, out _));
    }

    [Fact]
    public async Task WithoutTheOneBlockerEffectOpponentsMayBlockWithSeveralCreatures()
    {
        var s = new Scenario();
        s.Add(P0, Make("Ridge Charger", "Creature — Dinosaur", "{}", "", "3/3"));
        s.Add(P0, Make("Field Raptor", "Creature — Dinosaur", "{}", "", "2/2"));
        s.Add(P1, Make("Stone Sentry", "Creature — Wall", "{}", "", "0/4"));
        s.Add(P1, Make("Clay Sentry", "Creature — Wall", "{}", "", "0/4"));
        BlockRequest? request = null;
        s.Defender.Block = (_, _, _) => { request = s.Defender.LastBlockRequest; return Array.Empty<BlockDeclaration>(); };
        await s.RunUntilTurn();
        Assert.NotNull(request);
        Assert.False(request!.OneBlockingCreature);
    }

    private const string CopyCounterScript = """{ "abilities": [{ "trigger": "youCopySpell", "filter": { "types": ["instant"] }, "effects": [{ "counters": 1, "what": "self" }] }] }""";
    private const string CopyOnFirstCastScript = """{ "abilities": [{ "trigger": "castSpell", "filter": { "types": ["instant"] }, "nth": 1, "if": { "not": "untapped" }, "effects": [{ "copySpell": "triggered" }] }] }""";
    private const string GainLifeInstantScript = """{ "spell": { "effects": [{ "gainLife": 1 }] } }""";

    [Fact]
    public async Task YouCopySpellTriggersWhenTheCopierCopiesYourFirstInstantEachTurn()
    {
        var s = new Scenario();
        Mountains(s, 2);
        var counter = s.Add(P0, Make("Echo Hatchling", "Creature — Dinosaur", CopyCounterScript, "", "1/1"));
        var copier = s.Add(P0, Make("Echo Lens", "Creature — Dinosaur", CopyOnFirstCastScript, "", "1/1"));
        var first = s.InHand(P0, Make("Spark Ward", "Instant", GainLifeInstantScript, "{R}"));
        var second = s.InHand(P0, Make("Spark Ward", "Instant", GainLifeInstantScript, "{R}"));
        int life = s.Game.State.GetPlayer(P0).Life;
        bool cast1 = false, cast2 = false;
        s.Attacker.Act = (_, legal) =>
        {
            s.Card(copier).Tapped = true; // the first turn's untap step has already passed, so tap it once the game runs
            if (!cast1 && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == first) is { } one) { cast1 = true; return one; }
            if (cast1 && !cast2 && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == second) is { } two) { cast2 = true; return two; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.True(cast1 && cast2);
        Assert.Equal(life + 3, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(1, s.Card(counter).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task YouCopySpellDoesNotTriggerWhenNoCopyIsMade()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var counter = s.Add(P0, Make("Echo Hatchling", "Creature — Dinosaur", CopyCounterScript, "", "1/1"));
        s.Add(P0, Make("Echo Lens", "Creature — Dinosaur", CopyOnFirstCastScript, "", "1/1"));
        var spell = s.InHand(P0, Make("Spark Ward", "Instant", GainLifeInstantScript, "{R}"));
        int life = s.Game.State.GetPlayer(P0).Life;
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spell) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(spell).Zone);
        Assert.Equal(0, s.Card(counter).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(life + 1, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task YourBasicLandsMakeTheArtifactProduceOnlyTheTypesOfYourBasicLands()
    {
        var s = new Scenario();
        s.Add(P0, GenericCards.Swamp);
        s.Add(P0, Make("Ruin Quarry", "Land", """{ "tapForMana": "{R}" }"""));
        var charm = s.Add(P0, Make("Basic Charm", "Artifact", """{ "extraMana": [{ "yourBasicLands": true }] }""", "{2}"));
        s.Attacker.Act = (_, _) => PassPriority.Instance; // no land drop, so the Swamp is the only basic land
        await s.RunUntilTurn();

        Assert.Equal(new[] { ManaType.Black }, s.Card(charm).ManaOptions.SelectMany(o => o.Types).Distinct());
    }

    private const string SacrificeAnyReductionScript = """
        { "additionalSacrificeAny": { "types": ["artifact", "creature"] }, "sacrificeAnyReduction": 2,
          "costReduction": { "amount": 0, "amountFrom": { "youSacrificedThisTurn": { "types": ["artifact", "creature"] }, "times": 2 } } }
        """;

    private const string SacrificeSelfScript = """{ "abilities": [{ "cost": "{0}, sacrifice", "effects": [{ "gainLife": 0 }] }] }""";

    [Fact]
    public async Task SacrificingCreaturesToACastReducesTheCostByTwoEach()
    {
        var s = new Scenario();
        var mountains = Mountains(s, 3);
        var fodderA = s.Add(P0, Make("Fodder Imp", "Creature — Imp", "{}", "", "1/1"));
        var fodderB = s.Add(P0, Make("Fodder Elf", "Creature — Elf", "{}", "", "1/1"));
        var colossus = s.InHand(P0, Make("Grave Colossus", "Creature — Giant", SacrificeAnyReductionScript, "{6}{R}", "5/5"));
        s.Attacker.Number = (_, _) => 2;
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == colossus) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(colossus).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(fodderA).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(fodderB).Zone);
        Assert.All(mountains, id => Assert.True(s.Card(id).Tapped)); // {2}{R} after 4 less
    }

    [Fact]
    public async Task SacrificesEarlierThisTurnAlsoReduceTheCostOfTheCastWithSacrificeAny()
    {
        var s = new Scenario();
        var mountains = Mountains(s, 3);
        var charm = s.Add(P0, Make("Ash Charm", "Artifact", SacrificeSelfScript, ""));
        var fodder = s.Add(P0, Make("Fodder Imp", "Creature — Imp", "{}", "", "1/1"));
        var colossus = s.InHand(P0, Make("Grave Colossus", "Creature — Giant", SacrificeAnyReductionScript, "{6}{R}", "5/5"));
        bool sacrificed = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!sacrificed && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == charm) is { } use) { sacrificed = true; return use; }
            return legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == colossus) is { } cast ? cast : PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(charm).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(fodder).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(colossus).Zone);
        Assert.All(mountains, id => Assert.True(s.Card(id).Tapped)); // 7 - 2 (one creature) - 2 (the artifact) = {2}{R}
    }

    /// <summary>The life player 1 loses for casting an instant in the given player's turn, with a "not their turn" punisher in play.</summary>
    private static async Task<int> LifeLostByCasterInTurnOf(PlayerId active, int untilTurn)
    {
        var s = new Scenario();
        s.Add(P0, Make("Sentry Lizard", "Creature — Dinosaur", """
            { "abilities": [{ "trigger": "anyPlayerCastsSpell", "if": "notTriggeredPlayersTurn", "effects": [{ "damage": 4, "to": "triggeredPlayer" }],
                              "text": "Whenever a player casts a spell, if it's not their turn, this creature deals 4 damage to them." }] }
            """, "{2}{R}", "3/3"));
        s.Lands(P1, 1);
        var gift = s.InHand(P1, Make("Tidal Gift", "Instant", """{ "spell": { "effects": [{ "gainLife": 3 }] } }""", "{R}"));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        bool cast = false;
        s.Defender.Act = (_, legal) =>
        {
            if (!cast && s.Game.State.ActivePlayer == active && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == gift) is { } play) { cast = true; return play; }
            return PassPriority.Instance;
        };
        int life = s.Game.State.GetPlayer(P1).Life;
        await s.RunUntilTurn(untilTurn);
        Assert.True(cast);
        return life + 3 - s.Game.State.GetPlayer(P1).Life;
    }

    [Fact]
    public async Task ASpellCastOutsideItsCastersTurnIsPunished() => Assert.Equal(4, await LifeLostByCasterInTurnOf(P0, 2));

    [Fact]
    public async Task ASpellCastInItsCastersOwnTurnIsNotPunished() => Assert.Equal(0, await LifeLostByCasterInTurnOf(P1, 3));
}
