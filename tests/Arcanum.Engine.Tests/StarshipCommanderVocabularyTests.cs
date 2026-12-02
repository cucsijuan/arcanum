// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using System.Text.Json;
using Arcanum.Cards;
using Arcanum.Data.CardData;
using Arcanum.Data.Scripts;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>
/// Vocabulary for an extra combat after the second main phase, blocks by creatures, counts of counters and of cards put into a
/// library, ending combat, names and commanders, copies, replicate, undaunted, draws that reveal, shared combat keywords, cards put from
/// a hand, revealing the top of a library to cast, goad while you control a source, graveyard exiles that link, and an opponent's
/// turn to pick a card to copy. The cards are invented.
/// </summary>
public class StarshipCommanderVocabularyTests
{
    private static int _next;

    private const string GainOne = """{ "spell": { "effects": [{ "gainLife": 1 }] } }""";

    private static CardDefinition Make(string name, string typeLine, string script, string cost = "", string? pt = null, string oracle = "", string[]? keywords = null)
    {
        var fields = new Dictionary<string, object?>
        {
            ["oracle_id"] = $"scv-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine,
            ["oracle_text"] = oracle, ["keywords"] = keywords ?? Array.Empty<string>(),
        };
        if (pt is not null) { fields["power"] = pt.Split('/')[0]; fields["toughness"] = pt.Split('/')[1]; }
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(fields)))).First();
        var parsed = CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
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

    /// <summary>Casts the given cards one after another, each as soon as it can be cast (the first must be cast before the next).</summary>
    private static void CastInOrder(Scenario s, params CardId[] ids)
    {
        var queue = new Queue<CardId>(ids);
        s.Attacker.Act = (_, legal) =>
        {
            if (queue.Count > 0 && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == queue.Peek()) is { } a) { queue.Dequeue(); return a; }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
    }

    // ------------------------------------------------------------------ Additional combat after the second main phase

    [Fact]
    public async Task AnExtraCombatAfterTheSecondMainPhaseComesAfterIt()
    {
        var s = new Scenario();
        var spell = s.InHand(P0, Make("Late Rally", "Sorcery", """{ "spell": { "effects": [{ "additionalCombatAfterSecondMain": true }] } }""", "{0}"));
        var steps = new List<Step>();
        s.Game.EventRaised += e => { if (e is StepBegan began) steps.Add(began.Step); };
        CastOnce(s, spell);
        await s.RunUntilTurn();
        int firstCombat = steps.IndexOf(Step.BeginCombat);
        int secondCombat = steps.LastIndexOf(Step.BeginCombat);
        Assert.NotEqual(firstCombat, secondCombat);
        Assert.True(secondCombat > steps.IndexOf(Step.PostcombatMain));
    }

    [Fact]
    public async Task TheExtraCombatsBeginningEffectRunsWhenItBegins()
    {
        var s = new Scenario();
        var spell = s.InHand(P0, Make("Late Rally", "Sorcery", """{ "spell": { "effects": [{ "additionalCombatAfterSecondMain": true, "atItsBeginning": { "effects": [{ "gainLife": 2 }] } }] } }""", "{0}"));
        CastOnce(s, spell);
        await s.RunUntilTurn();
        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life);
    }

    // ------------------------------------------------------------------ Blocked by creatures

    [Fact]
    public async Task ABlockedCreatureTriggersOncePerBlockingCreature()
    {
        var s = new Scenario();
        var bear = s.Add(P0, Make("Blocked Bear", "Creature — Bear", """{ "abilities": [{ "trigger": "blockedByCreature", "effects": [{ "gainLife": 1 }], "text": "invented" }] }""", "{1}", "2/2"));
        var wolf = s.Add(P1, Make("Foe Wolf", "Creature — Wolf", "{}", "{1}{G}", "2/2"));
        var boar = s.Add(P1, Make("Foe Boar", "Creature — Boar", "{}", "{1}{G}", "2/2"));
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Where(a => a == bear).Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        s.Defender.Block = (_, blockers, attackers) => blockers.Where(b => b == wolf || b == boar).Select(b => new BlockDeclaration(b, attackers[0])).ToList();
        await s.RunUntilTurn();
        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life);
    }

    // ------------------------------------------------------------------ Counts

    [Fact]
    public async Task LifeGainedCountsTheCountersPutByTheSpell()
    {
        var s = new Scenario();
        var bear = s.Add(P0, Make("Brass Bear", "Creature — Bear", "{}", "{1}", "2/2"));
        var spell = s.InHand(P0, Make("Tally Counters", "Sorcery", """{ "spell": { "targets": ["creature:you"], "effects": [{ "counters": 2, "kind": "+1/+1", "what": "target" }, { "gainLife": "countersPutThisWay" }] } }""", "{0}"));
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == bear) };
        CastOnce(s, spell);
        await s.RunUntilTurn();
        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task LifeGainedCountsTheCardsPutIntoLibraryByTheSpell()
    {
        var s = new Scenario();
        var bear = s.Add(P1, Make("Foe Bear", "Creature — Bear", "{}", "{1}{G}", "2/2"));
        var spell = s.InHand(P0, Make("Tuck Note", "Sorcery", """{ "spell": { "targets": ["creature:opponent"], "effects": [{ "toLibrary": "target", "top": true }, { "gainLife": "putIntoLibraryThisWay" }] } }""", "{0}"));
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == bear) };
        CastOnce(s, spell);
        await s.RunUntilTurn();
        Assert.Equal(Zone.Library, s.Card(bear).Zone);
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task LifeGainedIsTheGreatestManaValueOfYourCommanders()
    {
        var attacker = new TestController();
        var defender = new TestController { Attack = (_, _, _) => Array.Empty<AttackDeclaration>() };
        var commander = Make("Crown Captain", "Creature — Captain", "{}", "{G}", "2/2");
        var game = new Game(new GameConfig { Seed = 1, StartingPlayer = P0, StartingLife = 40, Commander = new CommanderRules() }, new[]
        {
            new PlayerSetup("Attacker", attacker, Decks.Of((GenericCards.Forest, 20)), new[] { commander }),
            new PlayerSetup("Defender", defender, Decks.Of((GenericCards.Forest, 20))),
        });
        var commanderId = game.State.Cards.Values.Single(c => c.IsCommander).Id;
        var gain = game.SetupInHand(P0, Make("Crown Gift", "Sorcery", """{ "spell": { "effects": [{ "gainLife": "greatestCommanderManaValueYouControl" }] } }""", "{0}"));
        bool landPlayed = false, commanderCast = false, gainCast = false;
        attacker.Act = (_, legal) =>
        {
            if (!landPlayed && legal.OfType<PlayLand>().FirstOrDefault() is { } land) { landPlayed = true; return land; }
            if (!commanderCast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == commanderId) is { } cc) { commanderCast = true; return cc; }
            if (!gainCast && game.State.GetCard(commanderId).Zone == Zone.Battlefield && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == gain) is { } g) { gainCast = true; return g; }
            return PassPriority.Instance;
        };
        attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        game.EventRaised += e => { if (e is TurnBegan t && t.TurnNumber == 2) cts.Cancel(); };
        try { await game.RunAsync(cts.Token); } catch (OperationCanceledException) { }
        Assert.True(gainCast);
        Assert.Equal(41, game.State.GetPlayer(P0).Life); // the commander's mana value is 1
    }

    // ------------------------------------------------------------------ Ending combat

    [Fact]
    public async Task EndingCombatDuringDeclareAttackersSkipsTheDamage()
    {
        var s = new Scenario();
        s.Add(P0, Make("Brass Bear", "Creature — Bear", "{}", "{1}", "2/2"));
        var spell = s.InHand(P0, Make("Cease Note", "Instant", """{ "spell": { "effects": [{ "endCombatPhase": true }] } }""", "{0}"));
        bool cast = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!cast && s.Game.State.Step == Step.DeclareAttackers && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spell) is { } a) { cast = true; return a; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.True(cast);
        Assert.Equal(20, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task WithoutEndingCombatTheAttackDamagesTheDefender()
    {
        var s = new Scenario();
        s.Add(P0, Make("Brass Bear", "Creature — Bear", "{}", "{1}", "2/2"));
        await s.RunUntilTurn();
        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life);
    }

    // ------------------------------------------------------------------ Names and counters you put

    [Fact]
    public async Task AnEnteringCreatureWhoseNameIsUniqueGainsYouLife()
    {
        var s = new Scenario();
        s.Add(P0, Make("Count Watcher", "Creature — Watcher", """{ "abilities": [{ "trigger": "creatureEnters", "filter": { "types": ["creature"], "controller": "you" }, "effects": [{ "if": "triggeredNameUnique", "then": [{ "gainLife": 1 }] }], "text": "invented" }] }""", "{1}", "2/2"));
        var bear = s.InHand(P0, Make("Brass Bear", "Creature — Bear", "{}", "{0}", "2/2"));
        CastOnce(s, bear);
        await s.RunUntilTurn();
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task AnEnteringCreatureSharingANameDoesNotGainYouLife()
    {
        var s = new Scenario();
        s.Add(P0, Make("Count Watcher", "Creature — Watcher", """{ "abilities": [{ "trigger": "creatureEnters", "filter": { "types": ["creature"], "controller": "you" }, "effects": [{ "if": "triggeredNameUnique", "then": [{ "gainLife": 1 }] }], "text": "invented" }] }""", "{1}", "2/2"));
        s.Add(P0, Make("Brass Bear", "Creature — Bear", "{}", "{1}", "2/2"));
        var bear = s.InHand(P0, Make("Brass Bear", "Creature — Bear", "{}", "{0}", "2/2"));
        CastOnce(s, bear);
        await s.RunUntilTurn();
        Assert.Equal(20, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task CreaturesWithCountersYouPutThisTurnGetAPump()
    {
        var s = new Scenario();
        s.Add(P0, Make("Count Lord", "Creature — Lord", """{ "abilities": [{ "static": { "affects": "creatures:you", "filter": { "youPutCounterOnThisTurn": true }, "pump": [1, 1] }, "text": "invented" }] }""", "{1}", "2/2"));
        var put = s.Add(P0, Make("Brass Bear", "Creature — Bear", "{}", "{1}", "2/2"));
        var other = s.Add(P0, Make("Ferry Hound", "Creature — Hound", "{}", "{1}", "2/2"));
        var spell = s.InHand(P0, Make("Grow Note", "Sorcery", """{ "spell": { "targets": ["creature:you"], "effects": [{ "counters": 1, "kind": "+1/+1", "what": "target" }] } }""", "{0}"));
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == put) };
        int duringTurn = 0;
        CastOnce(s, spell);
        var casting = s.Attacker.Act;
        s.Attacker.Act = (view, legal) =>
        {
            // The pump lasts only this turn: read it while the turn goes on, once the counter is on.
            if (duringTurn == 0 && s.Card(put).CounterCount(CounterKind.PlusOnePlusOne) > 0) duringTurn = s.Card(put).Power;
            return casting(view, legal);
        };
        await s.RunUntilTurn();
        Assert.Equal(4, duringTurn); // 2 base, +1/+1 counter, +1/+1 from the lord
        Assert.Equal(2, s.Card(other).Power);
    }

    // ------------------------------------------------------------------ Copies

    [Fact]
    public async Task ACopyEntersWithThePowerAndToughnessOfAQuantity()
    {
        var s = new Scenario();
        var giant = s.Add(P1, Scenario.Creature("Hill Giant", 3, 3));
        var clone = s.InHand(P0, Make("Mirror Clone", "Creature — Shapeshifter", """{ "entersAsCopy": { "types": ["creature"], "controller": "any" }, "entersAsCopyPowerToughnessFrom": 4 }""", "{0}", "0/0"));
        s.Attacker.Choose = (_, request) => request.Options.Where(c => c.Id == giant).Select(c => c.Id).ToList();
        CastOnce(s, clone);
        await s.RunUntilTurn();
        Assert.Equal(Zone.Battlefield, s.Card(clone).Zone);
        Assert.Equal(4, s.Card(clone).Power);
        Assert.Equal(4, s.Card(clone).Toughness);
    }

    [Fact]
    public async Task ACopyEntersLegendaryWhenTheRootSaysSo()
    {
        var s = new Scenario();
        var giant = s.Add(P1, Scenario.Creature("Hill Giant", 3, 3));
        var clone = s.InHand(P0, Make("Crown Clone", "Creature — Shapeshifter", """{ "entersAsCopy": { "types": ["creature"], "controller": "any" }, "entersAsCopyLegendary": true }""", "{0}", "0/0"));
        s.Attacker.Choose = (_, request) => request.Options.Where(c => c.Id == giant).Select(c => c.Id).ToList();
        CastOnce(s, clone);
        await s.RunUntilTurn();
        Assert.Equal(Zone.Battlefield, s.Card(clone).Zone);
        Assert.True(s.Card(clone).Supertypes.HasFlag(Supertype.Legendary));
    }

    // ------------------------------------------------------------------ Replicate granted to spells

    [Fact]
    public async Task EachPaidReplicateMakesACopyOfTheSpell()
    {
        var s = new Scenario();
        s.Add(P0, Make("Replicate Warden", "Creature — Warden", """{ "abilities": [{ "spellsHaveReplicate": { "types": ["instant"] }, "cost": "{1}", "text": "invented" }] }""", "{1}", "2/2"));
        s.Lands(P0, 2);
        var spell = s.InHand(P0, Make("Gift Flash", "Instant", GainOne, "{0}"));
        s.Attacker.Number = (_, _) => 2; // two paid instances of replicate
        CastOnce(s, spell);
        await s.RunUntilTurn();
        Assert.Equal(23, s.Game.State.GetPlayer(P0).Life); // the spell and two copies each gain 1
    }

    // ------------------------------------------------------------------ Undaunted for the next spell

    [Fact]
    public async Task TheNextCreatureSpellCostsOneLessForEachOpponent()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var first = s.InHand(P0, Make("Ready Note", "Sorcery", """{ "spell": { "effects": [{ "nextSpellThisTurnHas": "undaunted", "filter": { "types": ["creature"] } }] } }""", "{0}"));
        var bear = s.InHand(P0, Make("Brass Bear", "Creature — Bear", "{}", "{2}", "2/2"));
        CastInOrder(s, first, bear);
        await s.RunUntilTurn();
        Assert.Equal(Zone.Battlefield, s.Card(bear).Zone);
    }

    [Fact]
    public async Task WithoutTheEffectTheCreatureSpellCostsItsFullManaCost()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var bear = s.InHand(P0, Make("Brass Bear", "Creature — Bear", "{}", "{2}", "2/2"));
        CastOnce(s, bear);
        await s.RunUntilTurn();
        Assert.Equal(Zone.Hand, s.Card(bear).Zone);
    }

    // ------------------------------------------------------------------ Draws that reveal a kind instead

    [Fact]
    public async Task ADrawCanBeReplacedByRevealingUntilTheChosenKind()
    {
        var s = new Scenario();
        s.Add(P0, Make("Draw Warden", "Creature — Warden", """{ "drawRevealKindInstead": true }""", "{1}", "2/2"));
        var draw = s.InHand(P0, Make("Draw Note", "Sorcery", """{ "spell": { "effects": [{ "draw": 1 }] } }""", "{0}"));
        IReadOnlyList<string> labels = Array.Empty<string>();
        s.Attacker.Option = (_, request) => { labels = request.Options; return 0; };
        CastOnce(s, draw);
        await s.RunUntilTurn();
        Assert.Equal(new[] { "Land", "Nonland", "Draw the card instead" }, labels);
        Assert.Contains(s.Game.Log, e => e is CardsRevealed { Player: var p } && p == P0);
    }

    // ------------------------------------------------------------------ Shared combat keywords

    [Fact]
    public async Task YourCreaturesShareTheCombatKeywordsOfTheirGroup()
    {
        var s = new Scenario();
        s.Add(P0, Make("Sky Bear", "Creature — Bear", "{}", "{1}", "2/2", "Flying", new[] { "Flying" }));
        var plain = s.Add(P0, Make("Brass Bear", "Creature — Bear", "{}", "{1}", "2/2"));
        var spell = s.InHand(P0, Make("Share Note", "Sorcery", """{ "spell": { "effects": [{ "shareCombatKeywords": true }] } }""", "{0}"));
        bool flyingSeen = false;
        bool cast = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (cast && s.Card(plain).Has(Keyword.Flying)) flyingSeen = true;
            if (!cast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spell) is { } a) { cast = true; return a; }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.True(flyingSeen);
    }

    // ------------------------------------------------------------------ Assimilate what an opponent reveals

    [Fact]
    public async Task TheFirstCreatureAnOpponentRevealsIsAssimilatedByYou()
    {
        var s = new Scenario();
        var foe = s.InHand(P1, Make("Foe Drone", "Creature — Drone", "{}", "{1}{G}", "2/2"));
        var spell = s.InHand(P0, Make("Pull Note", "Sorcery", """{ "spell": { "effects": [{ "opponentsRevealUntilCreatureAssimilateOne": true }] } }""", "{0}"));
        bool cast = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!cast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spell) is { } a)
            {
                cast = true;
                s.Restack(P1, foe);
                return a;
            }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.Equal(P0, s.Card(foe).Controller);
        Assert.Equal(1, s.Card(foe).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task OnlyTheCreatureThatFoughtAndSurvivedGetsTheCounterThisWay()
    {
        var s = new Scenario();
        var ogre = s.Add(P0, Make("Brass Ogre", "Creature — Ogre", "{}", "{2}{G}", "4/4"));
        var wolf = s.Add(P1, Make("Foe Wolf", "Creature — Wolf", "{}", "{1}{G}", "2/2"));
        var spell = s.InHand(P0, Make("Brawl Note", "Sorcery", """{ "spell": { "targets": ["creature:you", "creature:opponent"], "effects": [{ "fight": "target", "with": "target2" }, { "counters": 1, "kind": "+1/+1", "what": "foughtThisWay" }] } }""", "{0}"));
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == ogre), request.LegalAt(1).First(t => t.Card == wolf) };
        CastOnce(s, spell);
        await s.RunUntilTurn();
        Assert.Equal(1, s.Card(ogre).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(Zone.Graveyard, s.Card(wolf).Zone);
    }

    // ------------------------------------------------------------------ Put from hand with counters

    [Fact]
    public async Task ACreatureTakenFromYourHandEntersWithCountersWhenItMatches()
    {
        var s = new Scenario();
        var creature = s.InHand(P0, Make("Brass Bear", "Creature — Bear", "{}", "{1}", "2/2"));
        var spell = s.InHand(P0, Make("Fetch Note", "Sorcery", """{ "spell": { "effects": [{ "putFromHand": { "types": ["creature"] }, "enterCountersIf": [{ "kind": "+1/+1", "count": 2, "if": { "types": ["creature"] } }] }] } }""", "{0}"));
        s.Attacker.Choose = (_, request) => request.Options.Where(c => c.Id == creature).Select(c => c.Id).ToList();
        CastOnce(s, spell);
        await s.RunUntilTurn();
        Assert.Equal(Zone.Battlefield, s.Card(creature).Zone);
        Assert.Equal(2, s.Card(creature).CounterCount(CounterKind.PlusOnePlusOne));
    }

    // ------------------------------------------------------------------ Reveal the top and cast it free

    [Fact]
    public async Task ATopCardRevealedInNumberOfCreaturesYouControlIsCastFree()
    {
        var s = new Scenario();
        s.Add(P0, Make("Brass Bear", "Creature — Bear", "{}", "{1}", "2/2"));
        var first = s.InHand(P0, Make("Free Gift", "Instant", GainOne, "{1}"));
        var second = s.InHand(P0, Make("Next Gift", "Instant", GainOne, "{1}"));
        var caster = s.InHand(P0, Make("Reveal Note", "Sorcery", """{ "spell": { "effects": [{ "revealTopCastFree": { "count": { "types": ["creature"] } }, "of": "you", "casts": 1 }] } }""", "{0}"));
        bool cast = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!cast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == caster) is { } a)
            {
                cast = true;
                s.Restack(P0, first, second);
                return a;
            }
            return PassPriority.Instance;
        };
        s.Attacker.Choose = (_, request) => request.Options.Where(c => c.Id == first).Select(c => c.Id).ToList();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(Zone.Library, s.Card(second).Zone); // only the one card was revealed
    }

    // ------------------------------------------------------------------ Goad while you control the source

    [Fact]
    public async Task AGoadLastsWhileYouControlTheSource()
    {
        var s = new Scenario();
        var banner = s.Add(P0, Make("Goad Banner", "Artifact", """{ "abilities": [{ "cost": "{0}", "targets": ["creature:opponent"], "effects": [{ "goad": "target", "whileYouControlSource": true }], "text": "invented" }] }""", "{1}"));
        var wolf = s.Add(P1, Make("Foe Wolf", "Creature — Wolf", "{}", "{1}{G}", "2/2"));
        bool activated = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == banner) is { } a) { activated = true; return a; }
            return PassPriority.Instance;
        };
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == wolf) };
        // The goaded wolf must attack on its controller's turn: the defender declares it attacking the player who goaded it.
        s.Defender.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        await s.RunUntilTurn(4);
        Assert.True(activated);
        Assert.Equal(18, s.Game.State.GetPlayer(P0).Life); // the goaded creature must attack on its controller's turn
    }

    [Fact]
    public async Task AGoadEndsWhenYouNoLongerControlTheSource()
    {
        var s = new Scenario();
        var banner = s.Add(P0, Make("Goad Banner", "Artifact", """{ "abilities": [{ "cost": "{0}", "targets": ["creature:opponent"], "effects": [{ "goad": "target", "whileYouControlSource": true }], "text": "invented" }] }""", "{1}"));
        var wolf = s.Add(P1, Make("Foe Wolf", "Creature — Wolf", "{}", "{1}{G}", "2/2"));
        // The opponent takes control of the banner with a spell: the goad ends (the restriction holds only while you control it).
        var steal = s.InHand(P1, Make("Steal Note", "Instant", """{ "spell": { "targets": ["artifact:opponent"], "effects": [{ "gainControl": "target", "to": "you" }] } }""", "{0}"));
        bool activated = false, stolen = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == banner) is { } a) { activated = true; return a; }
            return PassPriority.Instance;
        };
        s.Defender.Act = (_, legal) =>
        {
            if (activated && !stolen && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == steal) is { } a) { stolen = true; return a; }
            return PassPriority.Instance;
        };
        s.Defender.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == banner) };
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == wolf) };
        s.Defender.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn(4);
        Assert.True(stolen);
        Assert.Equal(P1, s.Card(banner).Controller);
        Assert.Equal(20, s.Game.State.GetPlayer(P0).Life); // the wolf isn't forced to attack
    }

    // ------------------------------------------------------------------ Exile a linked card from a graveyard

    [Fact]
    public async Task AChosenCreatureCardFromYourGraveyardIsExiledAndLinked()
    {
        var s = new Scenario();
        var dead = PutInGraveyard(s, P0, Make("Lost Hound", "Creature — Hound", "{}", "{1}", "2/2"));
        var spell = s.InHand(P0, Make("Bind Note", "Sorcery", """{ "spell": { "effects": [{ "exileFromGraveyardChosen": { "types": ["creature"] }, "upToOne": true, "linked": true }] } }""", "{0}"));
        s.Attacker.Choose = (_, request) => request.Options.Where(c => c.Id == dead).Select(c => c.Id).ToList();
        CastOnce(s, spell);
        await s.RunUntilTurn();
        Assert.Equal(Zone.Exile, s.Card(dead).Zone);
        Assert.True(s.Card(dead).ExiledWith.HasValue); // linked to the spell that exiled it
    }

    [Fact]
    public async Task ChoosingNoCardLeavesTheGraveyardAlone()
    {
        var s = new Scenario();
        var dead = PutInGraveyard(s, P0, Make("Lost Hound", "Creature — Hound", "{}", "{1}", "2/2"));
        var spell = s.InHand(P0, Make("Bind Note", "Sorcery", """{ "spell": { "effects": [{ "exileFromGraveyardChosen": { "types": ["creature"] }, "upToOne": true, "linked": true }] } }""", "{0}"));
        s.Attacker.Choose = (_, _) => Array.Empty<CardId>();
        CastOnce(s, spell);
        await s.RunUntilTurn();
        Assert.Equal(Zone.Graveyard, s.Card(dead).Zone);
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

    // ------------------------------------------------------------------ Reveal the top: land, cheap spell, or draw

    [Fact]
    public async Task ARevealedLandGoesOntoTheBattlefieldTapped()
    {
        var s = new Scenario();
        var spell = s.InHand(P0, Make("Dig Note", "Sorcery", """{ "spell": { "effects": [{ "revealTopCastAtMostOrLandThenDraw": 2 }] } }""", "{0}"));
        CastOnce(s, spell);
        CardId? top = null;
        var casting = s.Attacker.Act;
        s.Attacker.Act = (view, legal) =>
        {
            top ??= s.Game.State.GetPlayer(P0).Library[0];
            return casting(view, legal);
        };
        await s.RunUntilTurn();
        Assert.NotNull(top);
        Assert.Equal(Zone.Battlefield, s.Card(top!.Value).Zone);
        Assert.True(s.Card(top!.Value).Tapped);
    }

    [Fact]
    public async Task ACheapRevealedSpellIsCastFree()
    {
        var s = new Scenario();
        var cheap = s.InHand(P0, Make("Cheap Gift", "Instant", GainOne, "{3}"));
        var caster = s.InHand(P0, Make("Dig Note", "Sorcery", """{ "spell": { "effects": [{ "revealTopCastAtMostOrLandThenDraw": 3 }] } }""", "{0}"));
        bool cast = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!cast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == caster) is { } a)
            {
                cast = true;
                s.Restack(P0, cheap);
                return a;
            }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life); // cast without paying its {3}: mana value 3 is at most 3
    }

    [Fact]
    public async Task AnExpensiveRevealedSpellIsDrawn()
    {
        var s = new Scenario();
        var dear = s.InHand(P0, Make("Dear Gift", "Instant", GainOne, "{6}"));
        var caster = s.InHand(P0, Make("Dig Note", "Sorcery", """{ "spell": { "effects": [{ "revealTopCastAtMostOrLandThenDraw": 3 }] } }""", "{0}"));
        bool cast = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!cast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == caster) is { } a)
            {
                cast = true;
                s.Restack(P0, dear);
                return a;
            }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        // The drawn card is kept: the cleanup step's discard takes another card.
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Id != dear).Take(count).Select(c => c.Id).ToList();
        await s.RunUntilTurn();
        Assert.Equal(Zone.Hand, s.Card(dear).Zone); // mana value 6 is more than 3: drawn instead
        Assert.Equal(20, s.Game.State.GetPlayer(P0).Life);
    }

    // ------------------------------------------------------------------ Active player targets; an opponent may cast a copied spell

    [Fact]
    public async Task AnOpponentMayCastAFreeSpellWhichYouCopy()
    {
        var s = new Scenario();
        var gain = s.InHand(P1, Make("Foe Gift", "Instant", GainOne, "{0}"));
        var spell = s.InHand(P0, Make("Borrow Note", "Instant", """{ "spell": { "targets": [{ "kind": "player", "activePlayer": true, "text": "t" }], "effects": [{ "targetMayCastFreeYouCopyElseDraw": true }] } }""", "{0}"));
        s.Defender.Act = (_, _) => PassPriority.Instance;
        s.Defender.Choose = (_, request) => request.Options.Where(c => c.Id == gain).Select(c => c.Id).ToList();
        bool cast = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!cast && s.Game.State.TurnNumber == 2 && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spell) is { } a) { cast = true; return a; }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn(3);
        Assert.True(cast);
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life); // the copy gains 1 for you
        Assert.Equal(21, s.Game.State.GetPlayer(P1).Life); // the opponent's spell gains 1 for them
    }

    [Fact]
    public async Task WhenTheOpponentDeclinesYouDrawInstead()
    {
        var s = new Scenario();
        var gain = s.InHand(P1, Make("Foe Gift", "Instant", GainOne, "{0}"));
        var spell = s.InHand(P0, Make("Borrow Note", "Instant", """{ "spell": { "targets": [{ "kind": "player", "activePlayer": true, "text": "t" }], "effects": [{ "targetMayCastFreeYouCopyElseDraw": true }] } }""", "{0}"));
        s.Defender.Act = (_, _) => PassPriority.Instance;
        s.Defender.Choose = (_, _) => Array.Empty<CardId>();
        int drawsBefore = -1;
        bool cast = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!cast && s.Game.State.TurnNumber == 2 && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spell) is { } a)
            {
                cast = true;
                drawsBefore = s.Game.Log.Count(e => e is CardDrawn d && d.Player == P0);
                return a;
            }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn(3);
        Assert.Equal(20, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(20, s.Game.State.GetPlayer(P1).Life);
        Assert.Equal(drawsBefore + 1, s.Game.Log.Count(e => e is CardDrawn d && d.Player == P0));
        Assert.Equal(Zone.Hand, s.Card(gain).Zone);
    }

    [Fact]
    public async Task OnlyTheActivePlayerCanBeTargetedByAnActivePlayerTarget()
    {
        var s = new Scenario();
        var spell = s.InHand(P0, Make("Borrow Note", "Instant", """{ "spell": { "targets": [{ "kind": "player", "activePlayer": true, "text": "t" }], "effects": [{ "gainLife": 1 }] } }""", "{0}"));
        IReadOnlyList<Target> legal = Array.Empty<Target>();
        s.Attacker.Targets = (_, request) => { legal = request.LegalAt(0); return new[] { legal[0] }; };
        CastOnce(s, spell);
        await s.RunUntilTurn();
        Assert.Single(legal);
        Assert.Equal<PlayerId?>(P0, legal[0].Player);
    }
}
