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

/// <summary>
/// Rules first needed by a super-hero set and its commander decks: web-slinging (an alternative cost that returns a tapped creature),
/// power-up costs with hybrid symbols, and "power-up abilities of other creatures you control cost less". The cards are invented;
/// their scripts use the same vocabulary as the module's.
/// </summary>
public class SuperHeroesTests
{
    private static int _next;

    private static CardDefinition Scripted(string name, string typeLine, string manaCost, string script, string oracle, string? power = null, string? toughness = null, params string[] keywords)
    {
        var fields = new Dictionary<string, object?>
        {
            ["oracle_id"] = $"hero-sh-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = manaCost,
            ["type_line"] = typeLine, ["oracle_text"] = oracle,
        };
        if (power is not null) { fields["power"] = power; fields["toughness"] = toughness; }
        if (keywords.Length > 0) fields["keywords"] = keywords;
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(fields)))).First();
        var parsed = CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    private static CardDefinition Slinger() => Scripted("Test Slinger", "Creature — Spider Human Hero", "{2}{W}{W}", """{ "abilities": [] }""",
        "Web-slinging {W} (You may cast this spell for {W} if you also return a tapped creature you control to its owner's hand.)",
        "3", "3", "Web-slinging");

    /// <summary>Player 0 casts <paramref name="card"/> as soon as it's offered, and records whether it was.</summary>
    /// <param name="tapFirst">A creature tapped at player 0's first priority (after the untap step).</param>
    private static Func<bool> CastWhenOffered(Scenario s, CardId card, CardId? tapFirst = null)
    {
        bool offered = false, tapped = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (!tapped && tapFirst is { } t) { tapped = true; s.Card(t).Tapped = true; return PassPriority.Instance; }
            if (!offered && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == card) is { } spell) { offered = true; return spell; }
            return PassPriority.Instance;
        };
        return () => offered;
    }

    [Fact]
    public async Task WebSlingingCastsForItsCostByReturningATappedCreature()
    {
        var s = new Scenario();
        s.Add(P0, GenericCards.Plains);
        var tapped = s.Add(P0, Creature("Tired Bear", 2, 2));
        var untapped = s.Add(P0, Creature("Fresh Bear", 2, 2));
        var slinger = s.InHand(P0, Slinger());
        var offered = CastWhenOffered(s, slinger, tapped);
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Id != tapped).Take(count).Select(c => c.Id).ToList(); // keep it in hand
        await s.RunUntilTurn();
        Assert.True(offered());
        Assert.Equal(Zone.Battlefield, s.Card(slinger).Zone);
        Assert.Equal(Zone.Hand, s.Card(tapped).Zone);       // the tapped creature paid for it
        Assert.Equal(Zone.Battlefield, s.Card(untapped).Zone); // an untapped one can't be returned
    }

    [Fact]
    public async Task WebSlingingNeedsATappedCreature()
    {
        var s = new Scenario();
        s.Add(P0, GenericCards.Plains);
        s.Add(P0, Creature("Fresh Bear", 2, 2));
        var slinger = s.InHand(P0, Slinger());
        var offered = CastWhenOffered(s, slinger);
        await s.RunUntilTurn();
        Assert.False(offered()); // {W} for the mana cost {2}{W}{W} is too little, and no tapped creature to web-sling with
        Assert.Equal(Zone.Hand, s.Card(slinger).Zone);
    }

    [Fact]
    public async Task WebSlingingIsOnlyAnOptionBesideTheManaCost()
    {
        var s = new Scenario();
        s.Add(P0, GenericCards.Plains);
        s.Add(P0, GenericCards.Plains);
        s.Lands(P0, 2);
        var tapped = s.Add(P0, Creature("Tired Bear", 2, 2));
        var slinger = s.InHand(P0, Slinger());
        CastWhenOffered(s, slinger, tapped);
        s.Attacker.YesNo = (_, r) => !r.Prompt.Contains("web-slinging");
        await s.RunUntilTurn();
        Assert.Equal(Zone.Battlefield, s.Card(slinger).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(tapped).Zone); // paid its mana cost: nothing returned
    }

    private static CardDefinition HybridPowered() => Scripted("Test Hybrid Brute", "Creature — Gamma Villain", "{3}{R/G}", """
        { "abilities": [ { "cost": "{5}{R/G}{R/G}", "powerUp": true, "effects": [ { "counters": 1, "what": "self" } ],
          "text": "Power-up — {5}{R/G}{R/G}: Put a +1/+1 counter on this creature." } ] }
        """, "Power-up — {5}{R/G}{R/G}: Put a +1/+1 counter on this creature. (Activate each power-up ability only once. Reduce the cost by its mana cost if it entered this turn.)",
        "4", "4", "Power-up");

    /// <summary>Player 0 casts <paramref name="card"/> and then activates its ability once; the lands it tapped are counted.</summary>
    private static Func<bool> CastAndPowerUp(Scenario s, CardId card, CardId? source = null)
    {
        bool activated = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == card) is { } cast) return cast;
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == (source ?? card)) is { } power) { activated = true; return power; }
            return PassPriority.Instance;
        };
        return () => activated;
    }

    [Fact]
    public async Task APowerUpCostLosesTheSameHybridSymbolAsTheManaCost()
    {
        var s = new Scenario();
        var lands = new List<CardId>();
        for (int i = 0; i < 7; i++) lands.Add(s.Add(P0, GenericCards.Mountain));
        var brute = s.InHand(P0, HybridPowered());
        var activated = CastAndPowerUp(s, brute);
        await s.RunUntilTurn();
        Assert.True(activated());
        // {3}{R/G} to cast, then {5}{R/G}{R/G} less {3}{R/G} = {2}{R/G}: 7 lands in all.
        Assert.Equal(7, lands.Count(id => s.Card(id).Tapped));
        Assert.Equal(1, s.Card(brute).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task PowerUpAbilitiesOfOtherCreaturesCostLess()
    {
        var s = new Scenario();
        var lands = new List<CardId>();
        for (int i = 0; i < 4; i++) lands.Add(s.Add(P0, GenericCards.Mountain));
        s.Add(P0, Scripted("Test Coach", "Creature — Human Hero", "{3}{R}{G}", """
            { "abilities": [ { "abilityCost": { "sources": { "controller": "you", "other": true, "types": ["creature"] }, "amount": 3, "powerUpOnly": true },
              "text": "Power-up abilities of other creatures you control cost {3} less to activate." } ] }
            """, "Power-up abilities of other creatures you control cost {3} less to activate.", "5", "5"));
        var brute = s.Add(P0, HybridPowered()); // on the battlefield since before this turn: no reduction from its mana cost
        var activated = CastAndPowerUp(s, brute, brute);
        await s.RunUntilTurn();
        Assert.True(activated());
        // {5}{R/G}{R/G} less {3}: 4 lands.
        Assert.Equal(4, lands.Count(id => s.Card(id).Tapped));
        Assert.Equal(1, s.Card(brute).CounterCount(CounterKind.PlusOnePlusOne));
    }

    // ------------------------------------------------------------------ attacking alone, extra counters, Vibranium, copy until your next turn

    private static CardDefinition Cheerleader() => Scripted("Test Cheerleader", "Creature — Human Citizen", "{1}", """
        { "abilities": [ { "trigger": "attacks", "effects": [ { "pump": [1, 0], "what": { "each": { "types": ["creature"], "controller": "any", "attackingAlone": true } } } ],
          "text": "Whenever this creature attacks, each creature that's attacking alone gets +1/+0 until end of turn." } ] }
        """, "Whenever this creature attacks, each creature that's attacking alone gets +1/+0 until end of turn.", "2", "2");

    [Fact]
    public async Task OnlyTheCreatureAttackingAloneIsAttackingAlone()
    {
        var alone = new Scenario();
        alone.Add(P0, Cheerleader());
        await alone.RunUntilTurn();
        Assert.Equal(17, alone.Game.State.GetPlayer(P1).Life); // 2 + 1

        var together = new Scenario();
        together.Add(P0, Cheerleader());
        together.Add(P0, Creature("Bear", 2, 2));
        await together.RunUntilTurn();
        Assert.Equal(16, together.Game.State.GetPlayer(P1).Life); // 2 + 2, no bonus
    }

    [Fact]
    public async Task CountersOfAnyKindYouPutGetOneMore()
    {
        var s = new Scenario();
        s.Add(P0, Scripted("Test Coach", "Creature — Gamma Doctor Hero", "{4}{G}", """{ "plusOneCountersPlusOneOn": {}, "countersPlusOneAnyKind": true }""",
            "If you would put one or more counters on a permanent you control, put that many plus one of each of those kinds of counters on that permanent instead.", "3", "3"));
        s.Lands(P0, 1);
        var battery = s.InHand(P0, Scripted("Test Battery", "Artifact", "{1}", """
            { "abilities": [ { "trigger": "enters", "effects": [ { "counters": 1, "kind": "charge", "what": "self" }, { "counters": 1, "what": { "each": { "types": ["creature"], "controller": "any" } } } ],
              "text": "When this artifact enters, put a charge counter on it and a +1/+1 counter on each creature." } ] }
            """, "When this artifact enters, put a charge counter on it and a +1/+1 counter on each creature."));
        var foe = s.Add(P1, Creature("Foe", 2, 2));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == battery) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(2, s.Card(battery).CounterCount(CounterKind.Charge));      // a kind other than +1/+1
        Assert.Equal(1, s.Card(foe).CounterCount(CounterKind.PlusOnePlusOne));  // not a permanent you control
    }

    [Fact]
    public async Task VibraniumManaPaysForArtifactSpellsAndAbilitiesButNotOtherSpells()
    {
        var s = new Scenario();
        var vibranium = s.Add(P0, PredefinedTokens.Vibranium);
        var bear = s.InHand(P0, Creature("Bear", 2, 2));
        var trinket = s.InHand(P0, new CardDefinition { Name = "Test Trinket", ManaCost = ManaCost.Parse("{1}"), Types = CardType.Artifact });
        bool bearOffered = false, trinketOffered = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            bearOffered |= legal.OfType<CastSpell>().Any(c => c.Card == bear);
            trinketOffered |= legal.OfType<CastSpell>().Any(c => c.Card == trinket);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.False(bearOffered);
        Assert.True(trinketOffered);
        Assert.True(s.Card(vibranium).Has(Keyword.Indestructible));
    }

    [Fact]
    public async Task ACopyUntilYourNextTurnEndsAsThatTurnBegins()
    {
        var s = new Scenario();
        var mimic = s.Add(P0, Scripted("Test Mimic", "Legendary Creature — Human Villain", "{1}{G}{U}", """
            { "abilities": [ { "trigger": "precombatMain", "targets": [ { "kind": "artifact", "controller": "any" } ],
              "effects": [ { "becomeCopy": "self", "target": "target", "exceptName": "Test Mimic", "addLegendary": true, "addTypes": ["creature"], "addSubtypes": ["Human", "Villain"],
                "setPower": 4, "setToughness": 4, "untilYourNextTurn": true } ],
              "text": "At the beginning of your first main phase, until your next turn, this creature becomes a copy of up to one target artifact, except it's a 4/4 creature." } ] }
            """, "At the beginning of your first main phase, until your next turn, this creature becomes a copy of up to one target artifact.", "1", "1"));
        s.Add(P0, new CardDefinition { Name = "Test Idol", ManaCost = ManaCost.Parse("{2}"), Types = CardType.Artifact });
        var seen = new Dictionary<int, (int Power, bool Artifact)>();
        s.Game.EventRaised += e =>
        {
            if (e is Events.TurnBegan t) seen[t.TurnNumber] = (s.Card(mimic).Power, s.Card(mimic).Is(CardType.Artifact));
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        await s.RunUntilTurn(4);
        Assert.Equal((4, true), seen[2]);  // still a copy during the opponent's turn
        Assert.Equal((1, false), seen[3]); // back to itself as its controller's next turn begins
    }

    // ------------------------------------------------------------------ power-up helpers, connive watchers

    private static CardDefinition Pumper(string name = "Test Pumper", string cost = "{1}{R}{R}") => Scripted(name, "Creature — Human Hero", "{R}", $$"""
        { "abilities": [ { "cost": "{{cost}}", "powerUp": true, "effects": [ { "counters": 1, "what": "self" } ], "text": "Power-up — {{cost}}: Put a +1/+1 counter on this creature." } ] }
        """, $"Power-up — {cost}: Put a +1/+1 counter on this creature.", "1", "1", "Power-up");

    /// <summary>Player 0 activates <paramref name="source"/>'s first ability whenever it's offered, counting the activations.</summary>
    private static Func<int> ActivateWhenever(Scenario s, CardId source)
    {
        int count = 0;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == source) is { } act) { count++; return act; }
            return PassPriority.Instance;
        };
        return () => count;
    }

    [Fact]
    public async Task PowerUpWatchersAndAnAdditionalActivation()
    {
        var s = new Scenario();
        s.Lands(P0, 6);
        var pumper = s.Add(P0, Pumper());
        var watcher = s.Add(P0, Scripted("Test Watcher", "Creature — Kree Soldier Hero", "{1}{R}", """
            { "powerUpExtraActivation": true, "abilities": [ { "trigger": "youActivatePowerUp", "effects": [ { "counters": 1, "what": "self" } ], "text": "Whenever you activate a power-up ability, put a +1/+1 counter on this creature." } ] }
            """, "Whenever you activate a power-up ability, put a +1/+1 counter on this creature.", "1", "1"));
        var activations = ActivateWhenever(s, pumper);
        await s.RunUntilTurn();
        Assert.Equal(2, activations());  // once, then once more thanks to the watcher
        Assert.Equal(2, s.Card(pumper).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(2, s.Card(watcher).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task TheFirstPowerUpOfYourTurnMayBeFree()
    {
        var s = new Scenario();
        var pumper = s.Add(P0, Pumper());
        s.Add(P0, Scripted("Test Spirit", "Enchantment", "{2}{G}", """{ "freeFirstPowerUp": true }""",
            "You may pay {0} rather than pay the power-up cost of the first power-up ability you activate during each of your turns."));
        var activations = ActivateWhenever(s, pumper);
        await s.RunUntilTurn();
        Assert.Equal(1, activations()); // no lands: only the free one
        Assert.Equal(1, s.Card(pumper).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task ManaOnlyForPowerUpAbilities()
    {
        var s = new Scenario();
        s.Add(P0, Scripted("Test Technician", "Creature — Human Artificer", "{1}{R}", """{ "extraMana": [ { "types": "{R}", "amount": 2, "onlyFor": "none", "powerUpOnly": true } ] }""",
            "{T}: Add {R}.\n{T}: Add {R}{R}. Spend this mana only to activate power-up abilities.", "1", "1"));
        var pumper = s.Add(P0, Pumper(cost: "{R}{R}"));
        var bolt = s.InHand(P0, new CardDefinition { Name = "Test Bolt", ManaCost = ManaCost.Parse("{R}{R}"), Types = CardType.Sorcery });
        bool boltOffered = false;
        var activations = ActivateWhenever(s, pumper);
        var act = s.Attacker.Act;
        s.Attacker.Act = (v, legal) => { boltOffered |= legal.OfType<CastSpell>().Any(c => c.Card == bolt); return act(v, legal); };
        await s.RunUntilTurn();
        Assert.Equal(1, activations());
        Assert.False(boltOffered);
    }

    [Fact]
    public async Task PowerUpAbilitiesCantBeActivatedDuringTheExtraTurn()
    {
        var s = new Scenario();
        s.Lands(P0, 8);
        var kang = s.Add(P0, Scripted("Test Tyrant", "Legendary Creature — Human Villain", "{2}{U}{U}", """
            { "abilities": [ { "cost": "{1}", "powerUp": true, "effects": [ { "extraTurn": true, "noPowerUp": true } ], "text": "Power-up — {1}: Take an extra turn after this one. During that turn, power-up abilities can't be activated." } ] }
            """, "Power-up — {1}: Take an extra turn after this one. During that turn, power-up abilities can't be activated.", "2", "2", "Power-up"));
        var pumper = s.Add(P0, Pumper(cost: "{1}"));
        var offeredOnTurn = new List<int>();
        var activeOnTurn = new Dictionary<int, PlayerId>();
        s.Game.EventRaised += e => { if (e is Events.TurnBegan t) activeOnTurn[t.TurnNumber] = t.ActivePlayer; };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == kang) is { } k) return k;
            if (legal.OfType<ActivateAbility>().Any(a => a.Source == pumper)) offeredOnTurn.Add(s.Game.State.TurnNumber);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3);
        Assert.Equal(P0, activeOnTurn[2]); // the extra turn
        Assert.Contains(1, offeredOnTurn);
        Assert.DoesNotContain(2, offeredOnTurn);
    }

    [Fact]
    public async Task ConniveWatchersAndDrawingFirst()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var plotter = s.Add(P0, Scripted("Test Plotter", "Legendary Creature — Gamma Scientist Villain", "{2}{U}{U}", """
            { "drawBeforeConnive": true, "abilities": [ { "trigger": "creatureConnives", "filter": { "types": ["creature"], "controller": "you" }, "effects": [ { "counters": 1, "what": "self" } ],
              "text": "Whenever a creature you control connives, put a +1/+1 counter on this creature." } ] }
            """, "If a creature you control would connive, instead you draw a card, then that creature connives.", "2", "2"));
        var schemer = s.InHand(P0, Scripted("Test Schemer", "Creature — Human Spy Villain", "{R}", """
            { "abilities": [ { "trigger": "enters", "effects": [ { "connive": "self" } ], "text": "When this creature enters, it connives." } ] }
            """, "When this creature enters, it connives.", "1", "1"));
        int handBefore = -1, handAfter = -1;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == schemer) is { } cast) { handBefore = s.Game.State.GetPlayer(P0).Hand.Count - 1; return cast; }
            if (s.Game.State.Step == Step.PostcombatMain && handAfter < 0) handAfter = s.Game.State.GetPlayer(P0).Hand.Count;
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.Equal(handBefore + 1, handAfter); // drew two, discarded one
        Assert.Equal(1, s.Card(plotter).CounterCount(CounterKind.PlusOnePlusOne));
    }

    // ------------------------------------------------------------------ teamwork watchers and flash through teamwork

    private static CardDefinition TeamSpell() => Scripted("Test Huddle", "Sorcery", "{1}", """
        { "spell": { "effects": [ { "gainLife": 1 } ], "text": "You gain 1 life." } }
        """, "Teamwork 2 (As an additional cost to cast this spell, you may tap any number of creatures you control with total power 2 or more.)\nYou gain 1 life.", null, null, "Teamwork");

    [Fact]
    public async Task TeamworkTapsAndCastsAreWatched()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var agent = s.Add(P0, Scripted("Test Agent", "Legendary Creature — Human Spy Hero", "{W}", """
            { "abilities": [ { "trigger": "tappedForTeamwork", "effects": [ { "counters": 1, "what": "self" } ], "text": "Whenever this creature becomes tapped to pay a teamwork cost, put a +1/+1 counter on it." } ] }
            """, "Whenever this creature becomes tapped to pay a teamwork cost, put a +1/+1 counter on it.", "2", "2"));
        s.Add(P0, Scripted("Test Assistant", "Artifact Creature — Illusion Advisor", "{1}{U}", """
            { "abilities": [ { "trigger": "castSpell", "filter": { "castUsingTeamwork": true }, "effects": [ { "tokens": 1, "token": { "name": "Robot Hero", "types": "Artifact Creature — Robot Hero", "power": 1, "toughness": 1, "keywords": ["Flying"] } } ],
              "text": "Whenever you cast a spell using teamwork, create a 1/1 colorless Robot Hero artifact creature token with flying." } ] }
            """, "Whenever you cast a spell using teamwork, create a 1/1 colorless Robot Hero artifact creature token with flying.", "0", "3", "Defender"));
        var huddle = s.InHand(P0, TeamSpell());
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == huddle) is { } cast ? cast : PassPriority.Instance;
        s.Attacker.Choose = (_, r) => r.Options.Where(o => o.Id == agent).Select(o => o.Id).ToList(); // tap the agent for teamwork
        await s.RunUntilTurn();
        Assert.Equal(1, s.Card(agent).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Contains(s.Game.State.Battlefield, id => s.Card(id).Name == "Robot Hero");
    }

    [Fact]
    public async Task TeamworkLetsItBeCastAsThoughItHadFlash()
    {
        var s = new Scenario();
        s.Add(P0, GenericCards.Island);
        s.Add(P0, GenericCards.Island);
        var bear = s.Add(P0, Creature("Bear", 2, 2));
        var foe = s.Add(P1, Creature("Foe", 3, 3));
        var aura = s.InHand(P0, Scripted("Test Shrink", "Enchantment — Aura", "{1}{U}", """
            { "flashExtraCost": { "teamwork": 2 }, "abilities": [ { "static": { "affects": "enchanted", "pump": [-5, 0], "losesAbilities": true }, "text": "Enchanted creature gets -5/-0 and loses all abilities." } ] }
            """, "Teamwork 2\nYou may cast this spell as though it had flash if it's cast using teamwork.\nEnchant creature\nEnchanted creature gets -5/-0 and loses all abilities.", null, null, "Teamwork", "Enchant"));
        int castStep = -1;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Targets = (_, _) => new[] { Abilities.Target.Of(foe) };
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Step == Step.BeginCombat && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == aura) is { } cast) { castStep = (int)s.Game.State.Step; return cast; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.Equal((int)Step.BeginCombat, castStep);
        Assert.True(s.Card(bear).Tapped);                   // tapped for teamwork, once
        Assert.Equal(Zone.Battlefield, s.Card(aura).Zone);
    }

    // ------------------------------------------------------------------ returned to hand, exiled card checks, ward or mana, next spell free

    [Fact]
    public async Task APermanentReturnedToItsOwnersHandIsWatched()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var watcher = s.Add(P0, Scripted("Test Watcher", "Legendary Creature — Mutant Hero", "{2}{U}", """
            { "abilities": [ { "trigger": "permanentLeaves", "filter": { "not": ["land"], "other": true, "controller": "you" }, "when": "triggeredInHand",
              "effects": [ { "counters": 1, "what": "self" } ], "text": "Whenever another nonland permanent you control is returned to its owner's hand, put a +1/+1 counter on this creature." } ] }
            """, "Whenever another nonland permanent you control is returned to its owner's hand, put a +1/+1 counter on this creature.", "2", "2"));
        var bear = s.Add(P0, Creature("Bear", 2, 2));
        var other = s.Add(P0, Creature("Other", 2, 2));
        var unsummon = s.InHand(P0, Scripted("Test Unsummon", "Instant", "{R}", """{ "spell": { "targets": ["creature"], "effects": [ { "bounce": "target" } ], "text": "Return target creature to its owner's hand." } }""",
            "Return target creature to its owner's hand."));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Targets = (_, _) => new[] { Abilities.Target.Of(bear) };
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == unsummon) is { } cast ? cast : PassPriority.Instance;
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Id != bear).Take(count).Select(c => c.Id).ToList();
        await s.RunUntilTurn();
        Assert.Equal(Zone.Hand, s.Card(bear).Zone);
        Assert.Equal(1, s.Card(watcher).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(Zone.Battlefield, s.Card(other).Zone);
    }

    [Fact]
    public async Task WardMayBePaidEitherWay()
    {
        var s = new Scenario();
        s.Lands(P1, 3);
        var titan = s.Add(P0, Scripted("Test Titan", "Legendary Creature — Human Villain", "{2}{B/G}", """{ "wardCost": { "discard": 1 }, "wardCostOrMana": "{2}" }""",
            "Ward—Discard a card or pay {2}.", "4", "4"));
        var shock = s.InHand(P1, Scripted("Test Shock", "Instant", "{R}", """{ "spell": { "targets": ["creature"], "effects": [ { "damage": 2, "to": "target" } ], "text": "Deal 2 damage to target creature." } }""",
            "Deal 2 damage to target creature."));
        var offered = new List<string>();
        s.Defender.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == shock) is { } cast ? cast : PassPriority.Instance;
        s.Defender.Option = (_, r) => { offered.AddRange(r.Options); return r.Options.ToList().IndexOf("Pay {2}"); };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        int damage = 0;
        s.Game.EventRaised += e => { if (e is Events.DamageDealt d && d.TargetCard == titan) damage += d.Amount; };
        await s.RunUntilTurn(3);
        Assert.Contains("Pay {2}", offered);
        Assert.Contains(offered, o => o.StartsWith("Discard"));
        Assert.Equal(2, damage); // paid {2}: not countered
    }

    [Fact]
    public async Task TheNextMatchingSpellIsFree()
    {
        var s = new Scenario();
        var giant = s.InHand(P0, new CardDefinition { Name = "Test Giant", ManaCost = ManaCost.Parse("{5}{G}"), Types = CardType.Creature, Colors = new[] { "G" }, Power = 6, Toughness = 6 });
        var spark = s.InHand(P0, Scripted("Test Spark", "Sorcery", "{0}", """{ "spell": { "effects": [ { "nextSpellFree": { "types": ["creature"], "colors": ["R", "G"] } } ], "text": "The next red or green creature spell you cast this turn can be cast without paying its mana cost." } }""",
            "The next red or green creature spell you cast this turn can be cast without paying its mana cost."));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
            legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spark) is { } a ? a
            : legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == giant) is { } b ? b : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(Zone.Battlefield, s.Card(giant).Zone);
    }

    [Fact]
    public async Task PayingUpToThreeTimesChoosesUpToThatManyModes()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var archer = s.Add(P0, Scripted("Test Archer", "Legendary Creature — Human Archer Hero", "{1}{R}", """
            { "abilities": [ { "trigger": "becomesTapped", "effects": [ { "mayPayX": "Pay {1} up to three times?", "eachTime": "{1}", "max": 3, "effects": [ { "whenYouDo": {
              "amount": "X", "chooseUpTo": "triggerAmount", "text": "Choose up to that many —", "modes": [
                { "text": "Net — Target creature can't block this turn.", "targets": ["creature"], "effects": [ { "pump": [0, 0], "what": "target", "keywords": ["Can't block"] } ] },
                { "text": "Explosive — It deals 2 damage to target player.", "targets": ["player"], "effects": [ { "damage": 2, "to": "target" } ] },
                { "text": "Boomerang — Discard a card, then draw a card.", "effects": [ { "discard": 1 }, { "draw": 1 } ] } ] } } ] } ],
              "text": "Whenever this creature becomes tapped, you may pay {1} up to three times. When you do, choose up to that many —" } ] }
            """, "Whenever this creature becomes tapped, you may pay {1} up to three times. When you do, choose up to that many —", "1", "1"));
        int maxModes = -1;
        s.Attacker.Modes = (_, r) => { maxModes = r.Max; return r.Possible.Where(i => i == 1).ToList(); };
        s.Attacker.Targets = (_, _) => new[] { Abilities.Target.Of(P1) };
        await s.RunUntilTurn();
        Assert.Equal(3, maxModes);                               // paid {1} three times (two lands and the land played this turn)
        Assert.Equal(20 - 2 - 1, s.Game.State.GetPlayer(P1).Life); // Explosive, then 1 combat damage
    }

    [Fact]
    public async Task RemovingAnyNumberOfCountersPaysForThatMany()
    {
        var s = new Scenario();
        s.Lands(P0, 3);
        var ant = s.Add(P0, Scripted("Test Shrinker", "Legendary Creature — Human Scientist Hero", "{G}{U}", """
            { "abilities": [ { "cost": "{2}, {T}, removeCounters:X", "effects": [ { "tokens": "X", "token": { "name": "Insect", "types": "Creature — Insect", "colors": ["G"], "power": 1, "toughness": 1 } } ],
              "text": "{2}, {T}, Remove any number of +1/+1 counters from this creature: Create that many 1/1 green Insect creature tokens." } ] }
            """, "{2}, {T}, Remove any number of +1/+1 counters from this creature: Create that many 1/1 green Insect creature tokens.", "1", "1"));
        s.Game.State.GetCard(ant).Counters[CounterKind.PlusOnePlusOne] = 3;
        s.Attacker.Number = (_, r) => 2;
        ActivateWhenever(s, ant);
        await s.RunUntilTurn();
        Assert.Equal(1, s.Card(ant).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(2, s.Game.State.Battlefield.Count(id => s.Card(id).Name == "Insect"));
    }

    [Fact]
    public async Task YouHaveHexproofOnlyWhileTheConditionHolds()
    {
        var s = new Scenario();
        s.Lands(P1, 1);
        s.Add(P0, Scripted("Test Captain", "Legendary Creature — Human Soldier Hero", "{1}{W}{W}", """{ "givesHexproofWhile": { "counters": 1, "kind": "shield" } }""",
            "As long as this creature has a shield counter on it, you have hexproof.", "3", "3"));
        var spark = s.InHand(P1, Scripted("Test Spark", "Instant", "{R}", """{ "spell": { "targets": ["player"], "effects": [ { "damage": 1, "to": "target" } ], "text": "Deal 1 damage to target player." } }""",
            "Deal 1 damage to target player."));
        var targetable = new List<bool>();
        s.Defender.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Act = (_, legal) => PassPriority.Instance;
        s.Defender.Targets = (_, r) => { targetable.Add(r.LegalAt(0).Any(t => t.Player == P0)); return TestController.FirstAllowed(_, r); };
        s.Defender.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spark) is { } cast ? cast : PassPriority.Instance;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn(3);
        Assert.Contains(true, targetable); // no shield counter: P0 can be targeted
    }

    [Fact]
    public async Task TokensForEachBlueSymbolOfTheSpell()
    {
        var s = new Scenario();
        s.Add(P0, GenericCards.Island);
        s.Add(P0, GenericCards.Island);
        var king = s.Add(P0, Scripted("Test Sea King", "Legendary Creature — Mutant Merfolk Villain", "{1}{U}{U}", """
            { "powerFrom": { "count": { "types": ["creature"], "subtype": "Merfolk", "controller": "you" } }, "abilities": [ { "trigger": "castSpell", "filter": { "not": ["creature"] },
              "when": { "atLeast": "triggeredBlueSymbols", "value": 1 }, "effects": [ { "tokens": "triggeredBlueSymbols", "token": { "name": "Merfolk", "types": "Creature — Merfolk", "colors": ["U"], "power": 1, "toughness": 1 } } ],
              "text": "Whenever you cast a noncreature spell with one or more blue mana symbols in its mana cost, create that many 1/1 blue Merfolk creature tokens." } ] }
            """, "Whenever you cast a noncreature spell with one or more blue mana symbols in its mana cost, create that many 1/1 blue Merfolk creature tokens.", "*", "3"));
        var study = s.InHand(P0, Scripted("Test Study", "Sorcery", "{U}{U}", """{ "spell": { "effects": [ { "scry": 1 } ], "text": "Scry 1." } }""", "Scry 1."));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == study) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(2, s.Game.State.Battlefield.Count(id => s.Card(id).Name == "Merfolk"));
        Assert.Equal(3, s.Card(king).Power);
    }

    [Fact]
    public async Task SpellCostsLessIfAPlayerAttackedYouDuringTheirLastTurn()
    {
        var s = new Scenario();
        s.Lands(P0, 4);
        var raider = s.Add(P1, Creature("Test Raider", 2, 2));
        var wrath = s.InHand(P0, Scripted("Test Retaliation", "Sorcery", "{6}", """
            { "costReduction": { "amount": 2, "if": "playerAttackedYouDuringTheirLastTurn" }, "spell": { "effects": [ { "destroy": { "each": { "types": ["creature"] } } } ] } }
            """, "This spell costs {2} less to cast if a player attacked you during their last turn.\nDestroy all creatures."));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        await s.RunUntilTurn(2);
        Assert.Equal(Zone.Hand, s.Card(wrath).Zone); // nobody attacked P0 yet: {6} with four lands
        await s.RunUntilTurn(4);
        Assert.Equal(Zone.Graveyard, s.Card(wrath).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(raider).Zone);
    }

    [Fact]
    public async Task AnotherCounterOfEachKindOnTargetPermanent()
    {
        var s = new Scenario();
        var broker = s.Add(P0, Scripted("Test Broker", "Creature — Human Villain", "{2}{G}", """
            { "abilities": [ { "cost": "{T}", "sorcery": true, "targets": ["permanentOrPlayer"], "effects": [ { "anotherCounterOfEachKind": "target" } ],
              "text": "{T}: For each kind of counter on target permanent or player, give that permanent or player another counter of that kind. Activate only as a sorcery." } ] }
            """, "{T}: For each kind of counter on target permanent or player, give that permanent or player another counter of that kind. Activate only as a sorcery.", "3", "3"));
        var bear = s.Add(P0, Creature("Test Bear", 2, 2));
        s.Card(bear).Counters[CounterKind.PlusOnePlusOne] = 2;
        s.Card(bear).Counters[CounterKind.Shield] = 1;
        s.Attacker.Targets = (_, r) => new[] { Abilities.Target.Of(bear) };
        var activations = ActivateWhenever(s, broker);
        await s.RunUntilTurn();
        Assert.Equal(1, activations());
        Assert.Equal(3, s.Card(bear).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(2, s.Card(bear).CounterCount(CounterKind.Shield));
    }

    [Fact]
    public async Task AModifiedCreatureLeavingIsSeenAsItLastExisted()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var closet = s.Add(P0, Scripted("Test Closet", "Artifact", "{1}{W}", """
            { "abilities": [ { "trigger": "permanentLeaves", "filter": { "types": ["creature"], "controller": "you", "modified": true }, "effects": [ { "counters": 1, "what": "self" } ],
              "text": "Whenever a modified creature you control leaves the battlefield, put a +1/+1 counter on this artifact." } ] }
            """, "Whenever a modified creature you control leaves the battlefield, put a +1/+1 counter on this artifact."));
        var plain = s.Add(P0, Creature("Test Plain", 1, 1));
        var modified = s.Add(P0, Creature("Test Modified", 1, 1));
        s.Card(modified).Counters[CounterKind.PlusOnePlusOne] = 1;
        var shatter = Scripted("Test Doom", "Sorcery", "{R}", """{ "spell": { "targets": ["creature"], "effects": [ { "destroy": "target" } ] } }""", "Destroy target creature.");
        var first = s.InHand(P0, shatter);
        var second = s.InHand(P0, shatter);
        s.Lands(P0, 1);
        var queue = new Queue<CardId>(new[] { plain, modified });
        s.Attacker.Targets = (_, r) => new[] { Abilities.Target.Of(queue.Dequeue()) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == first || c.Card == second) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(Zone.Graveyard, s.Card(plain).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(modified).Zone);
        Assert.Equal(1, s.Card(closet).CounterCount(CounterKind.PlusOnePlusOne)); // only the one with a counter
    }

    [Fact]
    public async Task OtherAttackersGetABonusAgainstAPlayerWithMoreLife()
    {
        var s = new Scenario();
        s.Add(P0, Scripted("Test Sea Lord", "Legendary Creature — Merfolk Noble", "{1}{W}{U}", """
            { "abilities": [ { "trigger": "attacks", "when": "defenderHasMoreLifeThanYou", "effects": [ { "pump": [2, 0], "what": { "each": { "types": ["creature"], "controller": "you", "other": true, "attackingTriggeredDefender": true } } } ],
              "text": "Whenever this creature attacks a player who has more life than you, other creatures you control attacking that player get +2/+0 until end of turn." } ] }
            """, "Whenever this creature attacks a player who has more life than you, other creatures you control attacking that player get +2/+0 until end of turn.", "2", "2"));
        s.Add(P0, Creature("Test Soldier", 1, 1));
        s.Game.State.GetPlayer(P0).Life = 10;
        await s.RunUntilTurn();
        Assert.Equal(20 - 2 - 3, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task ACardNotCastFromTheExiledOnesStaysExiled()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        s.Add(P0, Scripted("Test Vision", "Enchantment", "{3}{R}{R}", """
            { "abilities": [ { "trigger": "castSpell", "nth": 2, "effects": [ { "discover": 99, "anyNonland": true, "restStaysExiled": true, "notCastStaysExiled": true } ],
              "text": "Whenever you cast your second spell each turn, exile cards from the top of your library until you exile a nonland card. You may cast that card without paying its mana cost." } ] }
            """, "Whenever you cast your second spell each turn, exile cards from the top of your library until you exile a nonland card. You may cast that card without paying its mana cost."));
        var spark = Scripted("Test Ping", "Instant", "{R}", """{ "spell": { "effects": [ { "damage": 1, "to": "opponents" } ] } }""", "This spell deals 1 damage to each opponent.");
        s.InHand(P0, spark);
        s.InHand(P0, spark);
        var giant = s.Game.SetupInLibrary(P0, Creature("Test Giant", 5, 5));
        bool restacked = false;
        s.Attacker.YesNo = (_, _) => false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (!restacked) { restacked = true; s.Restack(P0, giant); }
            return legal.OfType<CastSpell>().FirstOrDefault() is { } cast ? cast : PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.Equal(Zone.Exile, s.Card(giant).Zone);
    }

    [Fact]
    public async Task EnteringAsACopyWithAnExtraCounterAndNotLegendary()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var lord = s.Add(P0, Scripted("Test Lord", "Legendary Creature — Human Noble", "{2}", """{ "abilities": [] }""", "", "2", "2"));
        var mimic = s.InHand(P0, Scripted("Test Mimic", "Creature — Illusion", "{1}", """
            { "entersAsCopy": { "types": ["creature", "planeswalker"], "controller": "you" }, "entersAsCopyNotLegendary": true, "entersAsCopyExtraCounter": true }
            """, "You may have this creature enter as a copy of a creature or planeswalker you control, except it enters with an additional +1/+1 counter on it if it's a creature, it enters with an additional loyalty counter on it if it's a planeswalker, and it isn't legendary.", "0", "0"));
        s.Attacker.Choose = (_, r) => r.Options.Where(o => o.Id == lord).Select(o => o.Id).Take(Math.Max(1, r.Min)).ToList();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == mimic) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        var copy = s.Card(mimic);
        Assert.Equal(Zone.Battlefield, copy.Zone);
        Assert.Equal("Test Lord", copy.Name);
        Assert.False(copy.Supertypes.HasFlag(Supertype.Legendary));
        Assert.Equal(1, copy.CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(Zone.Battlefield, s.Card(lord).Zone); // no legend rule
    }

    [Fact]
    public async Task ACopyUntilTheAuraLeavesEndsWhenItLeaves()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var mine = s.Add(P0, Creature("Test Agent", 1, 1));
        var theirs = s.Add(P1, Creature("Test Brute", 4, 4));
        var aura = s.InHand(P0, Scripted("Test Infiltration", "Enchantment — Aura", "{1}", """
            { "abilities": [ { "trigger": "enters", "targets": [ { "kind": "creature", "optional": true, "filter": { "notAttachedToSource": true } } ],
              "effects": [ { "exileUntilLeaves": "target" }, { "becomeCopy": "attached", "target": "exiled", "ofExiledCard": true, "untilSourceLeaves": true } ],
              "text": "When this Aura enters, exile up to one target creature other than enchanted creature until this Aura leaves the battlefield. Enchanted creature becomes a copy of that creature until this Aura leaves the battlefield." } ] }
            """, "Enchant creature you control\nWhen this Aura enters, exile up to one target creature other than enchanted creature until this Aura leaves the battlefield. Enchanted creature becomes a copy of that creature until this Aura leaves the battlefield."));
        var removal = s.InHand(P0, Scripted("Test Disenchant", "Sorcery", "{1}", """{ "spell": { "targets": ["enchantment"], "effects": [ { "destroy": "target" } ] } }""", "Destroy target enchantment."));
        var picks = new Queue<CardId>(new[] { mine, theirs, aura });
        s.Attacker.Targets = (_, r) => new[] { Abilities.Target.Of(picks.Dequeue()) };
        bool copied = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Card(aura).Zone == Zone.Hand) return legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == aura) is { } a ? a : PassPriority.Instance;
            if (!copied && s.Card(mine).Name == "Test Brute" && s.Card(mine).Power == 4) copied = true;
            return copied && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == removal) is { } r ? r : PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.True(copied);
        Assert.Equal(Zone.Graveyard, s.Card(aura).Zone);
        Assert.Equal("Test Agent", s.Card(mine).Name);
        Assert.Equal(1, s.Card(mine).Power);
        Assert.Equal(Zone.Battlefield, s.Card(theirs).Zone); // back from exile
    }

    [Fact]
    public async Task DrawWhenACreatureWithTheChosenNameDealsCombatDamage()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P0, Creature("Test Raider", 2, 2));
        var order = s.InHand(P0, Scripted("Test Order", "Sorcery", "{1}", """
            { "spell": { "effects": [ { "chooseCardName": true }, { "whenYourCreatureDealsCombatDamageThisTurn": "self", "creatureWithChosenName": true, "effects": [ { "draw": 1 } ],
              "text": "Whenever a creature with the chosen name deals combat damage to a player this turn, draw a card." } ] } }
            """, "Choose a card name. Whenever a creature with the chosen name deals combat damage to a player this turn, draw a card."));
        s.Attacker.Option = (_, r) => r.Kind == OptionKind.CardName ? r.Options.ToList().IndexOf("Test Raider") : 0;
        bool cast = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!cast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == order) is { } c) { cast = true; return c; }
            return PassPriority.Instance;
        };
        int drawsAfterCast = 0;
        bool resolved = false;
        s.Game.EventRaised += e =>
        {
            if (e is Arcanum.Engine.Events.SpellResolved r && r.Card == order) resolved = true;
            else if (resolved && e is Arcanum.Engine.Events.CardDrawn d && d.Player == P0) drawsAfterCast++;
        };
        await s.RunUntilTurn();
        Assert.Equal(1, drawsAfterCast);
    }

    [Fact]
    public async Task AWardThatGivesPoisonCountersCanAlwaysBePaid()
    {
        var s = new Scenario();
        var snake = s.Add(P0, Scripted("Test Cult", "Legendary Creature — Human Snake Villain", "{1}{B}{G}", """{ "wardCost": { "poison": 5 }, "abilities": [] }""",
            "Ward—Get five poison counters.", "3", "4"));
        s.Lands(P1, 1);
        var kill = s.InHand(P1, Scripted("Test Doom", "Instant", "{1}", """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }] } }""", "Destroy target creature."));
        s.Defender.Targets = (_, _) => new[] { Abilities.Target.Of(snake) };
        s.Defender.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == kill) is { } cast ? cast : PassPriority.Instance;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.Equal(5, s.Game.State.GetPlayer(P1).Poison);
        Assert.Equal(Zone.Graveyard, s.Card(snake).Zone);
    }

    [Fact]
    public async Task CreaturesWithMoreToughnessAssignDamageByToughnessThisTurn()
    {
        var s = new Scenario();
        s.Add(P0, Scripted("Test Boss", "Legendary Creature — Human Villain", "{1}{W}{B}", """
            { "abilities": [ { "trigger": "youAttack", "effects": [ { "mayPay": "Pay 2 life?", "cost": { "life": 2 }, "effects": [ { "toughnessAboveAssignsThisTurn": true } ] } ],
              "text": "Whenever you attack, you may pay 2 life. If you do, until end of turn, creatures you control with toughness greater than their power assign combat damage equal to their toughness rather than their power." } ] }
            """, "Whenever you attack, you may pay 2 life. If you do, until end of turn, creatures you control with toughness greater than their power assign combat damage equal to their toughness rather than their power.", "1", "5"));
        s.Add(P0, Creature("Test Brawler", 3, 2));
        await s.RunUntilTurn();
        Assert.Equal(18, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(20 - 5 - 3, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task TheLegendRuleCanBeOffForCreaturesOnly()
    {
        var s = new Scenario();
        s.Add(P0, Scripted("Test Council", "Legendary Creature — Human Scientist Hero", "{2}{U}", """
            { "abilities": [ { "static": { "affects": "self", "pump": [0, 0], "noLegendRuleForYourCreatures": true }, "text": "The \"legend rule\" doesn't apply to creatures you control." } ] }
            """, "The \"legend rule\" doesn't apply to creatures you control.", "2", "2"));
        var twinA = s.Add(P0, Scripted("Test Twin", "Legendary Creature — Human", "{1}", """{ "abilities": [] }""", "", "1", "1"));
        var twinB = s.Add(P0, Scripted("Test Twin", "Legendary Creature — Human", "{1}", """{ "abilities": [] }""", "", "1", "1"));
        var relicA = s.Add(P0, Scripted("Test Relic", "Legendary Artifact", "{1}", """{ "abilities": [] }""", ""));
        var relicB = s.Add(P0, Scripted("Test Relic", "Legendary Artifact", "{1}", """{ "abilities": [] }""", ""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.Equal(Zone.Battlefield, s.Card(twinA).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(twinB).Zone);
        Assert.Equal(1, new[] { relicA, relicB }.Count(r => s.Card(r).Zone == Zone.Battlefield));
    }

    [Fact]
    public async Task DamageToYouOrYourHeroesIsReducedToOne()
    {
        var s = new Scenario();
        s.Add(P1, Scripted("Test Guardian", "Legendary Creature — Eternal Hero", "{4}{W}{W}{W}", """{ "preventAllButOneToYouAnd": { "subtype": "Hero", "controller": "you" } }""",
            "If a source would deal damage to you or a Hero you control, prevent all but 1 of that damage.", "7", "7"));
        s.Add(P0, Creature("Test Ogre", 5, 5));
        await s.RunUntilTurn();
        Assert.Equal(19, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task TheFirstDrawOutsideTheDrawStepBecomesFour()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        s.Add(P0, Scripted("Test Genius", "Legendary Creature — Human Scientist Hero", "{5}{U}", """{ "firstDrawEachTurnFourInstead": true }""",
            "The first time you would draw a card each turn except the first card you draw during each of your draw steps, you draw four cards instead.", "2", "4"));
        var study = Scripted("Test Study", "Sorcery", "{1}", """{ "spell": { "effects": [ { "draw": 1 } ] } }""", "Draw a card.");
        s.InHand(P0, study);
        s.InHand(P0, study);
        int draws = 0;
        s.Game.EventRaised += e => { if (e is Arcanum.Engine.Events.CardDrawn { Player: var p } && p == P0 && s.Game.State.TurnNumber == 1) draws++; };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => s.Card(c.Card).Name == "Test Study") is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(4 + 1, draws); // four for the first spell, one for the second
    }

    [Fact]
    public async Task ManaThatCantPayForSpellsFromYourHand()
    {
        var s = new Scenario();
        s.Add(P0, Scripted("Test Runaway", "Legendary Creature — Alien Hero", "{3}{R}", """
            { "abilities": [ { "trigger": "precombatMain", "effects": [ { "addMana": "{W}{U}{B}{R}{G}", "notForSpellsFromHand": true } ],
              "text": "At the beginning of your first main phase, add {W}{U}{B}{R}{G}. This mana can't be spent to cast spells from your hand." } ] }
            """, "At the beginning of your first main phase, add {W}{U}{B}{R}{G}. This mana can't be spent to cast spells from your hand.", "3", "3"));
        var bolt = s.InHand(P0, Scripted("Test Bolt", "Instant", "{R}", """{ "spell": { "effects": [ { "damage": 3, "to": "opponents" } ] } }""", "This spell deals 3 damage to each opponent."));
        bool offered = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => { if (legal.OfType<CastSpell>().Any(c => c.Card == bolt)) offered = true; return PassPriority.Instance; };
        await s.RunUntilTurn();
        Assert.False(offered);
    }

    [Fact]
    public async Task AVillainousChoiceIsMadeByThePlayerFacingIt()
    {
        var s = new Scenario();
        s.Add(P0, Scripted("Test Warship", "Creature — Construct", "{4}{B}", """
            { "abilities": [ { "trigger": "combatDamageToPlayer", "effects": [ { "villainousChoice": "triggeredPlayer", "options": [
              { "text": "Sacrifice a nontoken creature", "effects": [ { "sacrifice": 1, "who": "triggeredPlayer", "filter": { "types": ["creature"], "token": false } } ] },
              { "text": "Lose 2 life and the attacking player draws two cards", "effects": [ { "loseLife": 2, "who": "triggeredPlayer" }, { "draw": 2 } ] } ] } ],
              "text": "Whenever this creature deals combat damage to a player, that player faces a villainous choice — They sacrifice a nontoken creature of their choice, or they lose 2 life and you draw two cards." } ] }
            """, "Whenever this creature deals combat damage to a player, that player faces a villainous choice — They sacrifice a nontoken creature of their choice, or they lose 2 life and you draw two cards.", "5", "5"));
        var pawn = s.Add(P1, Creature("Test Pawn", 1, 1));
        s.Defender.Option = (_, r) => 0;
        await s.RunUntilTurn();
        Assert.Equal(Zone.Graveyard, s.Card(pawn).Zone);
        Assert.Equal(15, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task AnAuraMakesTheCreatureLegendaryAndAttachesEquipmentWhenItAttacks()
    {
        var s = new Scenario();
        var soldier = s.Add(P0, Creature("Test Recruit", 1, 1));
        var serum = s.Add(P0, Scripted("Test Serum", "Enchantment — Aura", "{1}{W}", """
            { "abilities": [ { "static": { "affects": "enchanted", "pump": [2, 2], "keywords": ["First strike", "Vigilance"], "addSubtypes": ["Soldier"], "addLegendary": true },
                "text": "Enchanted creature gets +2/+2, has first strike and vigilance, and is a legendary Soldier in addition to its other types." },
              { "trigger": "enchantedAttacksOrBlocks", "targets": [ { "kind": "permanent", "controller": "you", "anyNumber": true, "filter": { "subtype": "Equipment" } } ],
                "effects": [ { "attach": "eachTarget", "to": "attached" } ], "text": "Whenever enchanted creature attacks or blocks, attach any number of target Equipment you control to it." } ] }
            """, "Enchant creature\nEnchanted creature gets +2/+2, has first strike and vigilance, and is a legendary Soldier in addition to its other types.\nWhenever enchanted creature attacks or blocks, attach any number of target Equipment you control to it."));
        var sword = s.Add(P0, Scripted("Test Blade", "Artifact — Equipment", "{1}", """{ "abilities": [ { "static": { "affects": "equipped", "pump": [1, 0] }, "text": "Equipped creature gets +1/+0." } ] }""",
            "Equipped creature gets +1/+0.\nEquip {1}"));
        s.Card(serum).AttachedTo = soldier;
        s.Attacker.Targets = (_, r) => new[] { Abilities.Target.Of(sword) };
        bool legendary = false;
        s.Game.EventRaised += e => { if (e is Arcanum.Engine.Events.AttacksDeclared) legendary = s.Card(soldier).Supertypes.HasFlag(Supertype.Legendary); };
        await s.RunUntilTurn();
        Assert.True(legendary);
        Assert.True(s.Card(soldier).HasSubtype("Soldier"));
        Assert.Equal(soldier, s.Card(sword).AttachedTo);
        Assert.Equal(20 - 4, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task KeepingFiveCardsFromLibraryAndGraveyardExilesTheRest()
    {
        var s = new Scenario();
        s.Lands(P0, 3);
        var doom = s.InHand(P0, Scripted("Test Last Day", "Sorcery", "{3}", """
            { "spell": { "effects": [ { "keepFromLibraryAndGraveyard": 5 }, { "loseLife": "affectedHalfLife", "who": "you" } ] } }
            """, "Search your library and graveyard for five cards and exile the rest. Put the chosen cards on top of your library in any order. You lose half your life, rounded up."));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == doom) is { } cast ? cast : PassPriority.Instance;
        int libraryAfter = -1;
        s.Game.EventRaised += e => { if (e is Arcanum.Engine.Events.SpellResolved r && r.Card == doom) libraryAfter = s.Game.State.GetPlayer(P0).Library.Count; };
        await s.RunUntilTurn();
        Assert.Equal(5, libraryAfter);
        Assert.Equal(10, s.Game.State.GetPlayer(P0).Life);
        Assert.Contains(doom, s.Game.State.GetPlayer(P0).Graveyard);
    }

    [Fact]
    public async Task EquipmentThatDoublesDamageAndOneThatTurnsDamageIntoCounters()
    {
        var s = new Scenario();
        var hero = s.Add(P0, Creature("Test Thunderer", 3, 3));
        var hammer = s.Add(P0, Scripted("Test Hammer", "Legendary Artifact — Equipment", "{3}{R}", """{ "doublesEquippedDamage": true }""", "Double all damage equipped creature would deal."));
        s.Card(hammer).AttachedTo = hero;
        var cat = s.Add(P1, Creature("Test Panther", 2, 2));
        var habit = s.Add(P1, Scripted("Test Habit", "Artifact — Equipment", "{4}", """{ "preventsDamageToEquippedForCounters": true }""",
            "If equipped creature would be dealt damage, prevent that damage and put that many +1/+1 counters on it."));
        s.Card(habit).AttachedTo = cat;
        s.Defender.Block = (_, _, _) => new[] { new BlockDeclaration(cat, hero) };
        // The damaged creature's controller orders the replacement effects (rule 616.1): doubling first, then the prevention.
        s.Defender.Option = (_, r) => Math.Max(0, r.Options.ToList().FindIndex(o => o.StartsWith("Double")));
        await s.RunUntilTurn();
        Assert.Equal(Zone.Battlefield, s.Card(cat).Zone);
        Assert.Equal(6, s.Card(cat).CounterCount(CounterKind.PlusOnePlusOne)); // 3 doubled, prevented and turned into counters
    }

    [Fact]
    public async Task TwoTriggersOfOneAbilityShareTheOncePerTurnLimit()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var bat = s.InHand(P0, Scripted("Test Glider", "Artifact Creature — Human Villain", "{1}", """
            { "abilities": [ { "trigger": "enters", "oncePerTurnGroup": "scry", "effects": [ { "gainLife": 1 } ], "text": "When this enters and whenever you gain life, you gain 1 life. This ability triggers only once each turn." },
              { "trigger": "gainLife", "oncePerTurnGroup": "scry", "effects": [ { "gainLife": 1 } ], "text": "When this enters and whenever you gain life, you gain 1 life. This ability triggers only once each turn." } ] }
            """, "When this enters and whenever you gain life, you gain 1 life. This ability triggers only once each turn.", "1", "3"));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == bat) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task ADelayedTriggerWhenThatCreatureAttacksTheMonarch()
    {
        var s = new Scenario();
        s.Add(P0, Scripted("Test General", "Legendary Creature — Human Warrior Hero", "{2}{G}{W}", """
            { "abilities": [ { "trigger": "beginCombat", "targets": ["creature"], "effects": [ { "counters": 1, "what": "target" },
              { "whenAttacksThisTurn": "target", "when": "defenderIsMonarch", "effects": [ { "pump": [0, 0], "what": "triggered", "keywords": ["Double strike", "Trample"] } ],
                "text": "Whenever that creature attacks the monarch this turn, it gains double strike and trample until end of turn." } ],
              "text": "At the beginning of combat on your turn, put a +1/+1 counter on target creature. Whenever that creature attacks the monarch this turn, it gains double strike and trample until end of turn." } ] }
            """, "At the beginning of combat on your turn, put a +1/+1 counter on target creature. Whenever that creature attacks the monarch this turn, it gains double strike and trample until end of turn.", "3", "3"));
        var bear = s.Add(P0, Creature("Test Bear", 2, 2));
        s.Game.State.Monarch = P1;
        s.Attacker.Targets = (_, _) => new[] { Abilities.Target.Of(bear) };
        s.Attacker.Attack = (_, _, defenders) => new[] { new AttackDeclaration(bear, defenders[0]) };
        await s.RunUntilTurn();
        Assert.Equal(20 - 6, s.Game.State.GetPlayer(P1).Life); // a 3/3 with double strike
    }

    [Fact]
    public async Task ItAttacksTheOpponentWithTheMostLifeIfAble()
    {
        var s = new Scenario();
        var eater = s.Add(P0, Scripted("Test Devourer", "Legendary Creature — Elder Alien", "{10}", """{ "attacksMostLifeOpponentUnless": "Test Herald" }""",
            "This creature attacks an opponent with the most life among your opponents each combat if able unless you control a creature named Test Herald.", "5", "5"));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await Assert.ThrowsAsync<Arcanum.Engine.Players.InvalidDecisionException>(() => s.RunUntilTurn()); // not attacking breaks the requirement
        var herald = new Scenario();
        herald.Add(P0, s.Card(eater).PrintedDefinition);
        herald.Add(P0, Creature("Test Herald", 1, 1));
        herald.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await herald.RunUntilTurn(); // with the named creature, it needn't attack
        Assert.Equal(20, herald.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task CountersOnEachFlyerOfTheBatchThatDealtCombatDamage()
    {
        var s = new Scenario();
        s.Add(P0, Scripted("Test Vulture", "Legendary Creature — Human Artificer Villain", "{2}{U}{U}", """
            { "abilities": [ { "trigger": "creatureCombatDamageToPlayer", "batched": true, "filter": { "types": ["creature"], "controller": "you", "keyword": "Flying" },
              "effects": [ { "counters": 1, "what": "batch" }, { "draw": 1 } ], "text": "Whenever one or more creatures you control with flying deal combat damage to a player, put a +1/+1 counter on each of those creatures and draw a card." } ] }
            """, "Whenever one or more creatures you control with flying deal combat damage to a player, put a +1/+1 counter on each of those creatures and draw a card.", "2", "4"));
        var birdA = s.Add(P0, Creature("Test Hawk", 1, 1, Keyword.Flying));
        var birdB = s.Add(P0, Creature("Test Owl", 1, 1, Keyword.Flying));
        var walker = s.Add(P0, Creature("Test Walker", 1, 1));
        await s.RunUntilTurn();
        Assert.Equal(1, s.Card(birdA).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(1, s.Card(birdB).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(0, s.Card(walker).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task APlayerWhoDrewCantAttackYouDuringTheirNextTurn()
    {
        var s = new Scenario();
        s.Add(P0, Scripted("Test Postman", "Legendary Creature — Human Citizen", "{W}{U}", """
            { "abilities": [ { "trigger": "combatDamageToPlayer", "when": "triggeredPlayerIsOpponent", "effects": [ { "draw": 1 },
              { "may": "Draw a card?", "who": "triggeredPlayer", "effects": [ { "draw": 1, "who": "triggeredPlayer" }, { "cantAttackYouDuringTheirNextTurn": "triggeredPlayer" } ] } ],
              "text": "Whenever this creature deals combat damage to an opponent, you draw a card and that player may draw a card. If they do, that player can't attack you or permanents you control during their next turn." } ] }
            """, "Whenever this creature deals combat damage to an opponent, you draw a card and that player may draw a card. If they do, that player can't attack you or permanents you control during their next turn.", "1", "3"));
        s.Add(P1, Creature("Test Brute", 4, 4));
        await s.RunUntilTurn(2);
        Assert.Equal(19, s.Game.State.GetPlayer(P1).Life);
        Assert.Contains(s.Game.State.CantAttackDuringNextTurn, r => r.Attacker == P1 && r.Protected == P0);
    }

    [Fact]
    public async Task EverySpellCastThisTurnTriggersTheDelayedAbility()
    {
        var s = new Scenario();
        s.Lands(P0, 3);
        var bear = s.Add(P0, Creature("Test Bear", 2, 2));
        var rally = s.InHand(P0, Scripted("Test Rally", "Sorcery", "{1}", """
            { "spell": { "effects": [ { "wheneverYouCastThisTurn": { "targets": ["creature:you"], "effects": [ { "counters": 1, "what": "target" } ],
              "text": "Whenever you cast a spell this turn, put a +1/+1 counter on target creature you control." } } ] } }
            """, "Whenever you cast a spell this turn, put a +1/+1 counter on target creature you control."));
        var ping = Scripted("Test Ping", "Instant", "{1}", """{ "spell": { "effects": [ { "damage": 1, "to": "opponents" } ] } }""", "This spell deals 1 damage to each opponent.");
        var first = s.InHand(P0, ping);
        var second = s.InHand(P0, ping);
        s.Attacker.Targets = (_, _) => new[] { Abilities.Target.Of(bear) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => (s.Card(rally).Zone == Zone.Hand ? legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == rally)
            : s.Card(rally).Zone == Zone.Stack || s.Game.State.Stack.Count > 0 ? null : legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == first || c.Card == second)) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(2, s.Card(bear).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task ColorsAmongPermanentsAndSpellsCastThisTurn()
    {
        var s = new Scenario();
        foreach (var land in new[] { GenericCards.Forest, GenericCards.Forest, GenericCards.Island, GenericCards.Island }) s.Add(P0, land);
        s.Add(P0, new CardDefinition { Name = "Test Green Bear", Types = CardType.Creature, Power = 2, Toughness = 2, Colors = new[] { "G" } });
        var family = s.InHand(P0, Scripted("Test Family", "Instant", "{2}{G}{U}", """
            { "spell": { "effects": [ { "draw": "colorsAmongYourPermanentsAndSpellsThisTurn" }, { "gainLife": "colorsAmongYourPermanentsAndSpellsThisTurn" } ] } }
            """, "You draw X cards and gain X life, where X is the number of colors among permanents you control and spells you've cast this turn."));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Pay = (_, r) => r.SuggestedTaps;
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == family) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life); // green (the bear and the spell) and blue (the spell)
    }

    [Fact]
    public async Task BecomingACopyOfAGraveyardCardExceptItsNameAndTypes()
    {
        var s = new Scenario();
        var mimic = s.Add(P0, Scripted("Test Mimic Master", "Legendary Creature — Human Mercenary Villain", "{2}{U}{B}", """
            { "abilities": [ { "trigger": "precombatMain", "targets": [ { "kind": "creatureOrGraveyardCreatureCard", "optional": true } ],
              "effects": [ { "becomeCopy": "self", "target": "target", "untilYourNextTurn": true, "ofGraveyardCard": true, "exceptName": "Test Mimic Master", "addLegendary": true,
                "setTypes": ["creature"], "setSubtypes": ["Human", "Mercenary", "Villain"] } ], "text": "copy" } ] }
            """, "At the beginning of your first main phase, until your next turn, this creature becomes a copy of up to one target creature on the battlefield or creature card in a graveyard, except its name is Test Mimic Master and it's a legendary Human Mercenary Villain creature.", "3", "5"));
        var giant = s.InHand(P1, Scripted("Test Granite Hulk", "Artifact Creature — Giant Golem", "{5}", """{ "abilities": [] }""", "", "6", "6"));
        s.Game.State.GetPlayer(P1).Hand.Remove(giant);
        s.Game.State.GetPlayer(P1).Graveyard.Add(giant);
        s.Card(giant).Zone = Zone.Graveyard;
        s.Attacker.Targets = (_, _) => new[] { Abilities.Target.Of(giant) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        var copy = s.Card(mimic);
        Assert.Equal("Test Mimic Master", copy.Name);
        Assert.Equal(6, copy.Power);
        Assert.False(copy.Is(CardType.Artifact));
        Assert.True(copy.HasSubtype("Mercenary"));
        Assert.False(copy.HasSubtype("Giant"));
        Assert.True(copy.Supertypes.HasFlag(Supertype.Legendary));
    }

    [Fact]
    public async Task AGreenDinosaurFiveFiveWhileItHasTheCounter()
    {
        var s = new Scenario();
        var victim = s.Add(P1, Creature("Test Squire", 1, 1));
        var sauron = s.InHand(P0, Scripted("Test Dino Lord", "Legendary Creature — Dinosaur Vampire Villain", "{1}", """
            { "abilities": [ { "trigger": "enters", "chooseCount": 1, "modes": [ { "text": "Gain 3 life.", "effects": [ { "gainLife": 3 } ] },
              { "text": "Dinosaur.", "targets": [ { "kind": "creature", "filter": { "other": true } } ], "effects": [ { "counters": 1, "kind": "saurian", "what": "target" },
                { "become": "target", "setColors": ["G"], "setSubtypes": ["Dinosaur"], "power": 5, "toughness": 5, "whileCounter": "saurian" } ] } ], "text": "choose one" } ] }
            """, "When this creature enters, choose one —\n• You gain 3 life.\n• Put a saurian counter on another target creature. It's a green Dinosaur with base power and toughness 5/5 for as long as it has a saurian counter on it.", "4", "4"));
        s.Lands(P0, 1);
        s.Attacker.Modes = (_, r) => new List<int> { 1 };
        s.Attacker.Targets = (_, _) => new[] { Abilities.Target.Of(victim) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == sauron) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        var dino = s.Card(victim);
        Assert.Equal(5, dino.Power);
        Assert.True(dino.HasSubtype("Dinosaur"));
        Assert.Contains("G", dino.Colors);
    }

    [Fact]
    public async Task KeywordCountersForWhatTheOtherCreatureHas()
    {
        var s = new Scenario();
        s.Add(P1, Creature("Test Hawk", 1, 1, Keyword.Flying, Keyword.Lifelink));
        var droid = s.InHand(P0, Scripted("Test Adaptoid", "Legendary Artifact Creature — Robot Villain", "{1}", """
            { "abilities": [ { "trigger": "enters", "targets": [ { "kind": "creature", "filter": { "other": true } } ], "effects": [ { "keywordCountersFrom": "target" } ], "text": "adapt" } ] }
            """, "When this creature enters, choose another target creature. If that creature has flying and this creature doesn't, put a flying counter on it. Do the same for lifelink.", "1", "2"));
        s.Lands(P0, 1);
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == droid) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(1, s.Card(droid).CounterCount(CounterKind.Flying));
        Assert.Equal(1, s.Card(droid).CounterCount(CounterKind.Lifelink));
        Assert.Equal(0, s.Card(droid).CounterCount(CounterKind.Trample));
    }

    [Fact]
    public async Task TheFirstSpellIsExiledAndTheDifferenceOfManaValuesIsDealt()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P0, Scripted("Test Trickster", "Legendary Creature — God Sorcerer Villain", "{5}{R}", """
            { "abilities": [ { "trigger": "castSpell", "filter": { "anyOf": [ { "types": ["instant", "sorcery"] }, { "subtype": "Villain" } ] }, "nth": 1, "effects": [
              { "exileSpell": "triggered" }, { "revealUntil": { "not": ["land"] }, "foundOnly": true },
              { "damage": { "absDiff": ["triggeredManaValue", "foundManaValue"] }, "to": "opponents" },
              { "castFromGraveyard": {}, "card": "found", "free": true, "fromExile": true } ], "text": "chaos" } ] }
            """, "Whenever you cast your first instant, sorcery, or Villain spell each turn, exile it, then exile cards from the top of your library until you exile a nonland card. This creature deals damage to each opponent equal to the difference between that spell's mana value and that nonland card's mana value. You may cast that card without paying its mana cost.", "5", "5"));
        var spark = s.InHand(P0, Scripted("Test Spark", "Sorcery", "{1}", """{ "spell": { "effects": [ { "damage": 1, "to": "opponents" } ] } }""", "This spell deals 1 damage to each opponent."));
        var giant = s.Game.SetupInLibrary(P0, Scripted("Test Giant", "Creature — Giant", "{4}", """{ "abilities": [] }""", "", "5", "5"));
        bool restacked = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (!restacked) { restacked = true; s.Restack(P0, giant); }
            return legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spark) is { } cast ? cast : PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.Equal(Zone.Exile, s.Card(spark).Zone);
        Assert.Equal(20 - 3, s.Game.State.GetPlayer(P1).Life); // |1 - 4|, and the exiled spell never resolved
        Assert.Equal(Zone.Exile, s.Card(giant).Zone);
    }

    [Fact]
    public async Task AnInfinityAbilityWorksOnlyOnceHarnessed()
    {
        var s = new Scenario();
        for (int i = 0; i < 6; i++) s.Add(P0, GenericCards.Plains);
        var stone = s.Add(P0, Scripted("Test Stone", "Legendary Artifact — Infinity Stone", "{1}{W}", """
            { "abilities": [ { "cost": "{5}{W}, {T}", "effects": [ { "harness": "self" } ], "text": "{5}{W}, {T}: Harness this." },
              { "trigger": "endStep", "when": "harnessed", "targets": [ { "kind": "permanent", "controller": "you", "optional": true, "filter": { "other": true, "not": ["land"] } } ],
                "effects": [ { "blink": "target" } ], "text": "∞ — blink" } ] }
            """, "{5}{W}, {T}: Harness this.\n∞ — At the beginning of your end step, exile up to one other target nonland permanent you control, then return that card to the battlefield under its owner's control."));
        var bear = s.Add(P0, Creature("Test Bear", 2, 2));
        s.Card(bear).Counters[CounterKind.PlusOnePlusOne] = 2;
        s.Attacker.Targets = (_, _) => new[] { Abilities.Target.Of(bear) };
        bool harnessedOnce = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (!harnessedOnce && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == stone) is { } act) { harnessedOnce = true; return act; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.True(s.Card(stone).Harnessed);
        Assert.Equal(0, s.Card(bear).CounterCount(CounterKind.PlusOnePlusOne)); // exiled and returned: a new object
        Assert.Equal(Zone.Battlefield, s.Card(bear).Zone);
    }

    [Fact]
    public async Task ExileACardFromTheRevealedHandOrTheChosenCreatureUntilThisLeaves()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var brute = s.Add(P1, Creature("Test Brute", 4, 4));
        var duo = s.InHand(P0, Scripted("Test Duo", "Legendary Creature — Human Hero", "{1}", """
            { "abilities": [ { "trigger": "enters", "targets": ["opponent", { "kind": "creature", "optional": true, "controlledByPlayerTarget": "target" }],
              "effects": [ { "exileFromRevealedHandOrCreatureUntilLeaves": "target", "creature": "target2", "filter": { "not": ["land"] } } ], "text": "entwined" } ] }
            """, "When this creature enters, choose target opponent and up to one target creature they control. They reveal their hand. You may exile a nonland card from their hand or the chosen creature until this creature leaves the battlefield.", "2", "2"));
        s.Attacker.Targets = (_, r) => new[] { Abilities.Target.Of(P1), Abilities.Target.Of(brute) };
        s.Attacker.Choose = (_, r) => r.Options.Where(o => o.Id == brute).Select(o => o.Id).ToList();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == duo) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(Zone.Exile, s.Card(brute).Zone);
        Assert.Contains(s.Game.State.LinkedExiles, l => l.Exiled == brute && l.Source == duo);
    }

    [Fact]
    public async Task ARandomTargetIsCastFreeAtYourNextUpkeepAndExiledAfter()
    {
        var s = new Scenario();
        s.Add(P0, Scripted("Test Pack", "Legendary Creature — Human Hero", "{1}{R}{G}{W}{U}", """
            { "abilities": [ { "trigger": "combatDamageToPlayer", "targets": [ { "kind": "graveyardCard", "controller": "you", "atRandom": true, "filter": { "types": ["instant", "sorcery"] } } ],
              "effects": [ { "exile": "target" }, { "atNextUpkeep": { "effects": [ { "castFromGraveyard": {}, "card": "triggered", "free": true, "fromExile": true, "exileInstead": true } ], "text": "cast it" }, "yours": true, "about": "exiled" } ],
              "text": "pack" } ] }
            """, "Whenever this creature deals combat damage to a player, exile target instant or sorcery card from your graveyard chosen at random. At the beginning of your next upkeep, you may cast that card without paying its mana cost. If that spell would be put into your graveyard, exile it instead.", "4", "4"));
        var bolt = s.InHand(P0, Scripted("Test Blast", "Sorcery", "{1}", """{ "spell": { "effects": [ { "damage": 2, "to": "opponents" } ] } }""", "This spell deals 2 damage to each opponent."));
        s.Game.State.GetPlayer(P0).Hand.Remove(bolt);
        s.Game.State.GetPlayer(P0).Graveyard.Add(bolt);
        s.Card(bolt).Zone = Zone.Graveyard;
        s.Attacker.Choose = (_, r) => r.Options.Where(o => o.Id == bolt).Select(o => o.Id).Take(Math.Max(1, r.Min)).ToList();
        s.Attacker.Attack = (_, attackers, defenders) => s.Game.State.TurnNumber == 1 ? attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList() : Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => PassPriority.Instance;
        await s.RunUntilTurn(4);
        Assert.Equal(20 - 4 - 2, s.Game.State.GetPlayer(P1).Life);
        Assert.Equal(Zone.Exile, s.Card(bolt).Zone);
    }

    [Fact]
    public async Task DamageToYouGoesToTheChosenCreatureWhichPassesItsCountersOnWhenItDies()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var hero = s.Add(P0, Creature("Test Hero", 1, 1));
        s.Card(hero).Counters[CounterKind.PlusOnePlusOne] = 2;
        var friend = s.Add(P0, Creature("Test Friend", 1, 1));
        var sacrifice = s.InHand(P0, Scripted("Test Sacrifice", "Instant", "{1}", """
            { "spell": { "targets": ["creature:you"], "effects": [ { "redirectYourDamageToThisTurn": "target" },
              { "whenDiesThisTurn": "target", "targets": [ { "kind": "creature", "controller": "you", "optional": true } ], "effects": [ { "takeCountersOfTriggered": true, "onto": "target" }, { "draw": 1 } ],
                "text": "When that creature dies this turn, put its counters on up to one target creature you control and draw a card." } ] } }
            """, "Choose target creature you control. Until end of turn, all damage that would be dealt to you and creatures you control is dealt to the chosen creature instead (if it's still on the battlefield). When that creature dies this turn, put its counters on up to one target creature you control and draw a card."));
        var blast = s.InHand(P0, Scripted("Test Blast", "Instant", "{1}", """{ "spell": { "targets": ["player"], "effects": [ { "damage": 4, "to": "target" } ] } }""", "This spell deals 4 damage to target player."));
        var picks = new Queue<Abilities.Target>(new[] { Abilities.Target.Of(hero), Abilities.Target.Of(P0), Abilities.Target.Of(friend) });
        s.Attacker.Targets = (_, _) => new[] { picks.Dequeue() };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => s.Game.State.Stack.Count > 0 ? PassPriority.Instance
            : (s.Card(sacrifice).Zone == Zone.Hand ? legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == sacrifice) : legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == blast)) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(20, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(Zone.Graveyard, s.Card(hero).Zone);
        Assert.Equal(2, s.Card(friend).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task BoastExilesBlackCardsWithEnoughSymbolsAndCastsUpToThreeCopies()
    {
        var s = new Scenario();
        var baron = s.Add(P0, Scripted("Test Baron", "Legendary Creature — Human Noble Villain", "{B}{B}{B}", """
            { "abilities": [ { "cost": "", "exileBlackSymbols": 15, "activateIf": "attackedThisTurn", "oncePerTurn": true,
              "effects": [ { "castCopiesOfExiledFree": "exiledForCost", "max": 3 } ], "text": "Boast" } ] }
            """, "Boast — Exile any number of black cards from your graveyard with fifteen or more black mana symbols among their mana costs: Copy those exiled cards. You may cast up to three of the copies without paying their mana costs. (Activate only if this creature attacked this turn and only once each turn.)", "3", "3"));
        var dark = Scripted("Test Dark Rite", "Sorcery", "{B}{B}{B}{B}{B}", """{ "spell": { "effects": [ { "damage": 1, "to": "opponents" } ] } }""", "This spell deals 1 damage to each opponent.");
        var rites = Enumerable.Range(0, 4).Select(_ => s.InHand(P0, dark)).ToList();
        foreach (var rite in rites)
        {
            s.Game.State.GetPlayer(P0).Hand.Remove(rite);
            s.Game.State.GetPlayer(P0).Graveyard.Add(rite);
            s.Card(rite).Zone = Zone.Graveyard;
        }
        s.Attacker.Choose = (_, r) => r.Purpose == CardChoicePurpose.Sacrifice ? r.Options.Take(3).Select(o => o.Id).ToList() : r.Options.Take(Math.Max(1, r.Min)).Select(o => o.Id).ToList();
        bool boasted = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!boasted && s.Card(baron).AttacksThisTurn > 0 && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == baron) is { } act) { boasted = true; return act; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.True(boasted);
        Assert.Equal(20 - 3 - 3, s.Game.State.GetPlayer(P1).Life);
        Assert.Equal(3, rites.Count(r => s.Card(r).Zone == Zone.Exile));
    }

    [Fact]
    public async Task EntwineChoosesBothModesForTheExtraCost()
    {
        var s = new Scenario();
        s.Lands(P0, 3);
        var bear = s.Add(P0, Creature("Test Bear", 2, 2));
        var spell = s.InHand(P0, Scripted("Test Twin Strike", "Sorcery", "{1}", """
            { "entwine": "{2}", "spell": { "text": "Choose one —", "chooseCount": 1, "modes": [
              { "text": "You gain 2 life.", "effects": [ { "gainLife": 2 } ] },
              { "text": "This deals 2 damage to each opponent.", "effects": [ { "damage": 2, "to": "opponents" } ] } ] } }
            """, "Choose one —\n• You gain 2 life.\n• This spell deals 2 damage to each opponent.\nEntwine {2}"));
        int maxOffered = 0;
        s.Attacker.Modes = (_, r) => { maxOffered = r.Max; return r.Possible.ToList(); };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spell) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(2, maxOffered);
        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life);
        Assert.Equal(0, s.Game.State.Battlefield.Count(id => s.Card(id).Name == "Mountain" && !s.Card(id).Tapped)); // {1} plus entwine {2}
    }

    [Fact]
    public async Task AnOpponentsSearchIsControlledAndTheFoundCardExiledForYou()
    {
        var s = new Scenario();
        s.Add(P1, Scripted("Test Agent", "Creature — Human Rogue", "{2}{B}", """{ "controlsOpponentsSearches": true }""",
            "You control your opponents while they're searching their libraries.\nWhile an opponent is searching their library, they exile each card they find. You may play those cards for as long as they remain exiled, and you may spend mana as though it were mana of any color to cast them.", "3", "2"));
        s.Lands(P0, 1);
        var tutor = s.InHand(P0, Scripted("Test Tutor", "Sorcery", "{1}", """{ "spell": { "effects": [ { "search": {}, "count": 1, "to": "hand" } ] } }""", "Search your library for a card, put that card into your hand, then shuffle."));
        bool agentChose = false;
        s.Defender.Choose = (_, r) => { agentChose = true; return r.Options.Take(Math.Max(1, r.Min)).Select(o => o.Id).ToList(); };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == tutor) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.True(agentChose);
        var exiled = s.Game.State.GetPlayer(P0).Exile.Where(id => id != tutor).ToList();
        Assert.Single(exiled);
        Assert.Contains(s.Game.State.PlayableFromExile, p => p.Card == exiled[0] && p.Player == P1);
    }

    [Fact]
    public async Task DamageToYouIsPreventedForACounterAndTheNinthExilesIt()
    {
        var s = new Scenario();
        var lives = s.Add(P1, Scripted("Test Lives", "Enchantment", "{1}{W}{W}", """
            { "preventDamageToYouAddCounter": "incarnation", "abilities": [
              { "trigger": "countersPlaced", "onSelf": true, "counterKind": "incarnation", "reachesCount": 9, "effects": [ { "exile": "self" } ], "text": "nine" },
              { "trigger": "leaves", "effects": [ { "loseGame": true } ], "text": "lose" } ] }
            """, "If a source would deal damage to you, prevent that damage and put an incarnation counter on this enchantment.\nWhen there are nine or more incarnation counters on this enchantment, exile it.\nWhen this enchantment leaves the battlefield, you lose the game."));
        s.Card(lives).Counters[CounterKind.Incarnation] = 7;
        s.Add(P0, Creature("Test Ogre", 3, 3));
        await s.RunUntilTurn();
        Assert.Equal(20, s.Game.State.GetPlayer(P1).Life);
        Assert.Equal(8, s.Card(lives).CounterCount(CounterKind.Incarnation));
    }

    [Fact]
    public async Task ACreatureThatDamagesYouIsDestroyed()
    {
        var s = new Scenario();
        s.Add(P1, Scripted("Test Grim Reprisal", "Enchantment", "{2}{B}{B}", """{ "abilities": [ { "trigger": "creatureDealsDamageToYou", "effects": [ { "destroy": "triggered" } ], "text": "no mercy" } ] }""",
            "Whenever a creature deals damage to you, destroy it."));
        var ogre = s.Add(P0, Creature("Test Ogre", 3, 3));
        await s.RunUntilTurn();
        Assert.Equal(17, s.Game.State.GetPlayer(P1).Life);
        Assert.Equal(Zone.Graveyard, s.Card(ogre).Zone);
    }
}
