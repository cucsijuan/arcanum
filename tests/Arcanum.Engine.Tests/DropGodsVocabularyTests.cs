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
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>
/// Vocabulary for god-era cards: a planeswalker's shield against one opponent's permanent until its controller's next turn, an emblem that
/// prevents all but one damage to its controller and their walkers, one batched trigger for loyalty counters removed at once, a trigger for
/// deathtouch creatures damaging a player or walker, a token ability that destroys a walker it damages, free casting of noncreature cards
/// exiled from the top of the library after an attack, a look at the top three cards with one exiled face down, ignoring an opponent's
/// hexproof, creature abilities borrowed from graveyards, a draw at each upkeep after a creature entered, a reveal trigger for the first
/// draw of each turn, a token for a player other than the controller, a counter-and-tokens trigger, and damage to a chosen player.
/// </summary>
public class DropGodsVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"drop-gods-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords,
            ["loyalty"] = typeLine.Contains("Planeswalker") ? "2" : null,
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = script is null ? null : CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Cast(CardId card) => legal => legal.OfType<CastSpell>().FirstOrDefault(a => a.Card == card);

    private static int Life(Scenario s, PlayerId p) => s.Game.State.GetPlayer(p).Life;

    /// <summary>Damage dealt to a permanent this game (damage itself wears off in the cleanup step).</summary>
    private static int Dealt(Scenario s, CardId id) => s.Game.Log.OfType<DamageDealt>().Where(d => d.TargetCard == id).Sum(d => d.Amount);

    /// <summary>The events logged during one turn (from its TurnBegan up to the next one).</summary>
    private static IEnumerable<GameEvent> DuringTurn(Scenario s, int turn) =>
        s.Game.Log.SkipWhile(e => e is not TurnBegan t || t.TurnNumber != turn).Skip(1).TakeWhile(e => e is not TurnBegan);

    /// <summary>Puts a card straight into its owner's graveyard before the game starts.</summary>
    private static CardId PutInGraveyard(Scenario s, PlayerId owner, CardDefinition card)
    {
        var id = s.InHand(owner, card);
        var player = s.Game.State.GetPlayer(owner);
        player.Hand.Remove(id);
        player.Graveyard.Add(id);
        s.Card(id).Zone = Zone.Graveyard;
        return id;
    }

    private static CardDefinition Flick() => Make("Ember Flick", "Instant", "{R}", null, "Ember Flick deals 2 damage to target creature.",
        """{ "spell": { "targets": ["creature"], "effects": [{ "damage": 2, "to": "target" }], "text": "Ember Flick deals 2 damage to target creature." } }""");

    private static CardDefinition Pulse() => Make("Ember Pulse", "Instant", "{R}", null, "Ember Pulse deals 1 damage to target player.",
        """{ "spell": { "targets": ["player"], "effects": [{ "damage": 1, "to": "target" }], "text": "Ember Pulse deals 1 damage to target player." } }""");

    private static CardDefinition GainSpell(string name, string typeLine, string cost) => Make(name, typeLine, cost, null, "You gain 1 life.",
        """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }""");

    // ------------------------------------------------------------------ prevention until your next turn, to and by one permanent

    [Fact]
    public async Task AShieldUntilYourNextTurnPreventsDamageToAndByOnePermanent()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var walker = s.Add(P0, Make("Test Warden", "Planeswalker — Warden", "{2}{W}", null,
            "−1: Until your next turn, prevent all damage that would be dealt to and dealt by target permanent an opponent controls.",
            """{ "abilities": [{ "cost": "-1", "targets": ["permanent:opponent"], "effects": [{ "preventDamage": true, "to": "target", "untilYourNextTurn": true }, { "preventDamage": true, "dealtBy": "target", "untilYourNextTurn": true }], "text": "−1: Until your next turn, prevent all damage that would be dealt to and dealt by target permanent an opponent controls." }] }"""));
        s.Card(walker).Counters[CounterKind.Loyalty] = 4;
        var bear = s.Add(P1, Creature("Test Bear", 2, 4));
        var earlyFlick = s.InHand(P0, Flick());
        var lateFlick = s.InHand(P0, Flick());
        bool shielded = false;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(bear) };
        s.Attacker.Act = (_, legal) =>
        {
            if (!shielded && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == walker) is { } shield)
            {
                shielded = true;
                return shield;
            }
            if (s.Game.State.TurnNumber == 2 && Cast(earlyFlick)(legal) is { } early) return early; // during the opponent's turn: prevented
            if (s.Game.State.TurnNumber == 3 && Cast(lateFlick)(legal) is { } late) return late; // after the next turn begins: dealt
            return PassPriority.Instance;
        };
        s.Defender.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        await s.RunUntilTurn(4);

        Assert.Equal(20, Life(s, P0)); // the bear's attack on P0 was prevented
        Assert.Equal(2, Dealt(s, bear)); // only the turn-three spell: the turn-two spell was prevented
    }

    // ------------------------------------------------------------------ an emblem that prevents all but one damage

    private static CardDefinition EmblemWalker() => Make("Test Oracle", "Planeswalker — Oracle", "{3}{W}", null,
        "−1: You get an emblem with \"If a source would deal damage to you or a planeswalker you control, prevent all but 1 of that damage.\"",
        """{ "abilities": [{ "cost": "-1", "effects": [{ "emblem": "Test emblem", "abilities": [], "preventAllButOneToYouAnd": { "types": ["planeswalker"] }, "emblemText": "If a source would deal damage to you or a planeswalker you control, prevent all but 1 of that damage." }], "text": "−1: You get an emblem with \"If a source would deal damage to you or a planeswalker you control, prevent all but 1 of that damage.\"" }] }""");

    [Fact]
    public async Task AnEmblemPreventsAllButOneDamageToYouAndYourWalkers()
    {
        var s = new Scenario();
        var walker = s.Add(P0, EmblemWalker());
        s.Card(walker).Counters[CounterKind.Loyalty] = 4;
        var beacon = s.Add(P0, Make("Test Beacon", "Planeswalker — Beacon", "{2}{W}", null, "", null));
        s.Card(beacon).Counters[CounterKind.Loyalty] = 5;
        var giant = s.Add(P1, Creature("Test Giant", 5, 5));
        var brute = s.Add(P1, Creature("Test Brute", 4, 4));
        bool emblemed = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!emblemed && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == walker) is { } emblem)
            {
                emblemed = true;
                return emblem;
            }
            return PassPriority.Instance;
        };
        s.Defender.Attack = (_, attackers, _) => attackers.Select(a => a == giant ? new AttackDeclaration(a, P0) : new AttackDeclaration(a, P0, beacon)).ToList();
        await s.RunUntilTurn(3);

        Assert.Equal(19, Life(s, P0)); // 5 damage to you: all but 1 prevented
        Assert.Equal(4, s.Card(beacon).CounterCount(CounterKind.Loyalty)); // 4 damage to your walker: all but 1 prevented
        Assert.Equal(Zone.Battlefield, s.Card(brute).Zone);
    }

    [Fact]
    public async Task TheEmblemDoesNotReduceDamageToYourCreatures()
    {
        var s = new Scenario();
        var walker = s.Add(P0, EmblemWalker());
        s.Card(walker).Counters[CounterKind.Loyalty] = 4;
        var wall = s.Add(P0, Creature("Test Wall", 2, 6));
        var giant = s.Add(P1, Creature("Test Giant", 5, 5));
        bool emblemed = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!emblemed && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == walker) is { } emblem)
            {
                emblemed = true;
                return emblem;
            }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>(); // the wall stays back to block
        s.Attacker.Block = (_, blockers, attackers) => new[] { new BlockDeclaration(blockers[0], attackers[0]) };
        s.Defender.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        await s.RunUntilTurn(3);

        Assert.Equal(5, Dealt(s, wall)); // the blocked attacker's full damage reaches the creature
        Assert.Equal(20, Life(s, P0));
        Assert.Equal(Zone.Battlefield, s.Card(giant).Zone);
    }

    // ------------------------------------------------------------------ one trigger for loyalty counters removed at once

    private static CardDefinition Crier() => Make("Test Crier", "Planeswalker — Crier", "{3}{R}", null,
        "Whenever one or more loyalty counters are removed from this, it deals that much damage to target opponent or planeswalker.\n−3: Nothing.",
        """{ "abilities": [{ "trigger": "counterRemoved", "counterKind": "loyalty", "batched": true, "targets": [{ "kind": "playerOrPlaneswalker", "playerOpponent": true, "text": "target opponent or planeswalker" }], "effects": [{ "damage": "triggerAmount", "to": "target" }], "text": "Whenever one or more loyalty counters are removed from this, it deals that much damage to target opponent or planeswalker." }, { "cost": "-3", "effects": [], "text": "−3: Nothing." }] }""");

    [Fact]
    public async Task ActivatingMinusThreeTriggersTheLoyaltyRemovalOnceForAllThreeCounters()
    {
        var s = new Scenario();
        var crier = s.Add(P0, Crier());
        s.Card(crier).Counters[CounterKind.Loyalty] = 5;
        bool activated = false;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Act = (_, legal) =>
        {
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == crier) is { } minusThree)
            {
                activated = true;
                return minusThree;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(2, s.Card(crier).CounterCount(CounterKind.Loyalty));
        Assert.Equal(17, Life(s, P1)); // three damage, dealt by one trigger
        Assert.Equal(1, s.Game.Log.OfType<AbilityTriggered>().Count(t => t.Source == crier));
    }

    // ------------------------------------------------------------------ deathtouch creatures damaging a player or planeswalker

    private const string DeathtouchRuneScript = """
        { "abilities": [
          { "trigger": "creatureDamageToPlayerOrPlaneswalker", "filter": { "types": ["creature"], "controller": "you", "keyword": "Deathtouch" },
            "effects": [{ "counters": 1, "what": "triggered" }],
            "text": "Whenever a deathtouch creature you control deals damage to a player or planeswalker, put a +1/+1 counter on it." } ] }
        """;

    [Fact]
    public async Task ADeathtouchCreatureThatDamagesAnOpponentGetsACounterAndANonDeathtouchCreatureDoesNot()
    {
        var s = new Scenario();
        s.Add(P0, Make("Test Rune", "Enchantment", "{1}", null, "Whenever a deathtouch creature you control deals damage to a player or planeswalker, put a +1/+1 counter on it.", DeathtouchRuneScript));
        var hound = s.Add(P0, Make("Test Hound", "Creature — Hound", "{1}", "2/2", "Deathtouch", null, "Deathtouch"));
        var bear = s.Add(P0, Creature("Test Bear", 2, 2));
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(1, s.Card(hound).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(0, s.Card(bear).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task NoncombatDamageFromADeathtouchCreatureToAnOpponentAlsoTriggersTheRune()
    {
        var s = new Scenario();
        s.Add(P0, Make("Test Rune", "Enchantment", "{1}", null, "Whenever a deathtouch creature you control deals damage to a player or planeswalker, put a +1/+1 counter on it.", DeathtouchRuneScript));
        var hound = s.Add(P0, Make("Test Hound", "Creature — Hound", "{1}", "2/2", "{T}: This creature deals 1 damage to any target.\nDeathtouch",
            """{ "abilities": [{ "cost": "{T}", "targets": ["any"], "effects": [{ "damage": 1, "to": "target" }], "text": "{T}: This creature deals 1 damage to any target." }] }""", "Deathtouch"));
        bool pinged = false;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>(); // keeps the creature untapped for its ability
        s.Attacker.Act = (_, legal) =>
        {
            if (!pinged && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == hound) is { } ping)
            {
                pinged = true;
                return ping;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(19, Life(s, P1));
        Assert.Equal(1, s.Card(hound).CounterCount(CounterKind.PlusOnePlusOne));
    }

    // ------------------------------------------------------------------ a creature that destroys a planeswalker it damages

    [Fact]
    public async Task ACreatureThatDamagesAPlaneswalkerDestroysThatPlaneswalker()
    {
        var s = new Scenario();
        var beacon = s.Add(P1, Make("Test Beacon", "Planeswalker — Beacon", "{2}{W}", null, "", null));
        s.Card(beacon).Counters[CounterKind.Loyalty] = 5;
        s.Add(P0, Make("Test Lancer", "Creature — Lancer", "{1}", "1/1",
            "Whenever this creature deals damage to a planeswalker, destroy that planeswalker.",
            """{ "abilities": [{ "trigger": "dealsDamageTo", "filter": { "types": ["planeswalker"], "controller": "any" }, "effects": [{ "destroy": "triggered" }], "text": "Whenever this creature deals damage to a planeswalker, destroy that planeswalker." }] }"""));
        s.Attacker.Attack = (_, attackers, _) => attackers.Select(a => new AttackDeclaration(a, P1, beacon)).ToList();
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(beacon).Zone);
    }

    // ------------------------------------------------------------------ noncreature cards exiled after an attack, cast for free

    private const string FreeCastScript = """
        { "abilities": [
          { "trigger": "attacks", "effects": [{ "exileTopPlayable": 4, "chooseOne": false, "castOnly": true, "free": true, "notCastTypes": ["creature"] }],
            "text": "Whenever this creature attacks, exile the top four cards of your library. You may cast noncreature spells exiled this way without paying their mana costs." } ] }
        """;

    [Fact]
    public async Task AnAttackExilesTheTopFourAndOnlyTheNoncreatureSpellsCanBeCastForFree()
    {
        var s = new Scenario();
        s.Add(P0, Make("Test Raider", "Creature — Raider", "{1}", "2/2", "Whenever this creature attacks, exile the top four cards of your library. You may cast noncreature spells exiled this way without paying their mana costs.", FreeCastScript));
        var sorcery = s.Game.SetupInLibrary(P0, GainSpell("Test Ritual", "Sorcery", "{1}"));
        var instant = s.Game.SetupInLibrary(P0, GainSpell("Test Snap", "Instant", "{1}"));
        var idol = s.Game.SetupInLibrary(P0, Make("Test Idol", "Artifact Creature — Idol", "{1}", "1/1", "", null));
        var land = s.Game.SetupInLibrary(P0, GenericCards.Forest);
        var playable = new HashSet<CardId>();
        bool stacked = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!stacked)
            {
                stacked = true;
                s.Restack(P0, sorcery, instant, idol, land);
            }
            playable.UnionWith(legal.OfType<CastSpell>().Select(c => c.Card));
            playable.UnionWith(legal.OfType<PlayLand>().Select(p => p.Card));
            return PassPriority.Instance; // no mana: only the free casts can happen
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(sorcery).Zone);
        Assert.Equal(Zone.Exile, s.Card(instant).Zone);
        Assert.Equal(Zone.Exile, s.Card(idol).Zone);
        Assert.Equal(Zone.Exile, s.Card(land).Zone);
        Assert.Contains(sorcery, playable);
        Assert.Contains(instant, playable);
        Assert.DoesNotContain(idol, playable); // a creature card
        Assert.DoesNotContain(land, playable); // a land card
    }

    // ------------------------------------------------------------------ the top three cards: one exiled face down, castable as a creature

    private static CardDefinition Lookout() => Make("Test Lookout", "Planeswalker — Lookout", "{2}{U}", null,
        "−2: Look at the top three cards of your library. Exile one of them face down. You may cast it as a creature spell for its mana cost. Put the rest on the bottom of your library in any order.",
        """{ "abilities": [{ "cost": "-2", "effects": [{ "lookAtTopExileOneFaceDown": 3, "of": "you", "castOnly": true, "castTypes": ["creature"], "normalMana": true, "restAnyOrder": true }], "text": "−2: Look at the top three cards of your library. Exile one of them face down. You may cast it as a creature spell for its mana cost. Put the rest on the bottom of your library in any order." }] }""");

    [Fact]
    public async Task ACreatureExiledFaceDownIsCastableLaterAndTheOtherCardsGoToTheBottom()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var lookout = s.Add(P0, Lookout());
        s.Card(lookout).Counters[CounterKind.Loyalty] = 4;
        var creature = s.Game.SetupInLibrary(P0, Creature("Test Sprite", 1, 1));
        var sorcery = s.Game.SetupInLibrary(P0, GainSpell("Test Ritual", "Sorcery", "{1}"));
        var instant = s.Game.SetupInLibrary(P0, GainSpell("Test Snap", "Instant", "{1}"));
        bool stacked = false, activated = false;
        s.Attacker.Choose = (_, request) => request.Options.Where(o => o.Id == creature).Select(o => o.Id).ToList();
        s.Attacker.Act = (_, legal) =>
        {
            if (!stacked)
            {
                stacked = true;
                s.Restack(P0, creature, sorcery, instant);
            }
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == lookout) is { } look)
            {
                activated = true;
                return look;
            }
            return Cast(creature)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(creature).Zone); // cast from exile, paying its mana cost
        var bottom = s.Game.State.GetPlayer(P0).Library.TakeLast(2).ToList();
        Assert.Contains(sorcery, bottom);
        Assert.Contains(instant, bottom);
    }

    [Fact]
    public async Task ANoncreatureCardExiledFaceDownCanNeverBeCast()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var lookout = s.Add(P0, Lookout());
        s.Card(lookout).Counters[CounterKind.Loyalty] = 4;
        var creature = s.Game.SetupInLibrary(P0, Creature("Test Sprite", 1, 1));
        var sorcery = s.Game.SetupInLibrary(P0, GainSpell("Test Ritual", "Sorcery", "{1}"));
        var instant = s.Game.SetupInLibrary(P0, GainSpell("Test Snap", "Instant", "{1}"));
        bool stacked = false, activated = false;
        var castable = new HashSet<CardId>();
        s.Attacker.Choose = (_, request) => request.Options.Where(o => o.Id == sorcery).Select(o => o.Id).ToList();
        s.Attacker.Act = (_, legal) =>
        {
            if (!stacked)
            {
                stacked = true;
                s.Restack(P0, creature, sorcery, instant);
            }
            castable.UnionWith(legal.OfType<CastSpell>().Select(c => c.Card));
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == lookout) is { } look)
            {
                activated = true;
                return look;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(sorcery).Zone);
        Assert.DoesNotContain(sorcery, castable);
    }

    // ------------------------------------------------------------------ ignoring an opponent's hexproof

    private static CardDefinition Lens() => Make("Test Lens", "Artifact", "{1}", null,
        "You can target permanents and players your opponents control that have hexproof, as though they didn't have hexproof.",
        """{ "ignoresOpponentsHexproof": true, "abilities": [] }""");

    private static CardDefinition Banner() => Make("Test Banner", "Artifact", "{1}", null, "You have hexproof.",
        """{ "givesHexproof": true, "abilities": [] }""");

    [Fact]
    public async Task WithTheKeyPermanentYouCanTargetAnOpponentsHexproofCreatureAndHexproofPlayer()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        s.Add(P0, Lens());
        var warded = s.Add(P1, Creature("Test Warded", 2, 3, Keyword.Hexproof));
        s.Add(P1, Banner());
        var atCreature = s.InHand(P0, Flick());
        var atPlayer = s.InHand(P0, Pulse());
        bool playerTarget = false;
        s.Attacker.Targets = (_, _) => new[] { playerTarget ? Target.Of(P1) : Target.Of(warded) };
        s.Attacker.Act = (_, legal) =>
        {
            if (Cast(atCreature)(legal) is { } creatureSpell) return creatureSpell;
            playerTarget = true;
            return Cast(atPlayer)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(2, Dealt(s, warded));
        Assert.Equal(19, Life(s, P1));
    }

    [Fact]
    public async Task WithoutTheKeyPermanentYouCannotTargetAnOpponentsHexproofCreature()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var warded = s.Add(P1, Creature("Test Warded", 2, 3, Keyword.Hexproof));
        var atCreature = s.InHand(P0, Flick());
        s.Attacker.Targets = (_, _) => new[] { Target.Of(warded) };
        s.Attacker.Act = (_, legal) => Cast(atCreature)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(0, Dealt(s, warded));
        Assert.Equal(Zone.Battlefield, s.Card(warded).Zone);
        Assert.Equal(Zone.Hand, s.Card(atCreature).Zone);
    }

    // ------------------------------------------------------------------ activated abilities of creature cards in any graveyard

    private static CardDefinition Golem() => Make("Test Golem", "Creature — Golem", "{0}", "2/2",
        "Creature cards in each graveyard have the activated abilities of creature cards in graveyards.",
        """{ "abilities": [{ "static": { "affects": "self", "graveyardAbilities": { "types": ["creature"] }, "allGraveyards": true }, "text": "Creature cards in each graveyard have their activated abilities." }] }""");

    private static CardDefinition LifeCard(string name, string typeLine) => Make(name, typeLine, "{0}", typeLine.Contains("Creature") ? "1/1" : null,
        "{0}: You gain 1 life.", """{ "abilities": [{ "cost": "{0}", "effects": [{ "gainLife": 1 }], "text": "{0}: You gain 1 life." }] }""");

    [Fact]
    public async Task ACreatureHasTheActivatedAbilitiesOfCreatureCardsInEitherGraveyardButNotOfNoncreatureCards()
    {
        var s = new Scenario();
        var golem = s.Add(P0, Golem());
        PutInGraveyard(s, P1, LifeCard("Test Shade", "Creature — Shade"));
        PutInGraveyard(s, P0, LifeCard("Test Wisp", "Creature — Wisp"));
        PutInGraveyard(s, P1, LifeCard("Test Charm", "Artifact"));
        List<ActivateAbility>? granted = null;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (granted is not { Count: > 0 }) granted = legal.OfType<ActivateAbility>().Where(a => a.Source == golem).ToList();
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(2, granted!.Count); // one from each creature card; the noncreature card gives none
    }

    // ------------------------------------------------------------------ a draw at each upkeep after a creature entered

    private const string UpkeepDrawScript = """
        { "abilities": [
          { "trigger": "eachUpkeep", "if": "anotherCreatureEnteredLastTurn", "effects": [{ "draw": 1 }],
            "text": "At the beginning of each upkeep, if another creature entered the battlefield last turn, you draw a card." } ] }
        """;

    [Fact]
    public async Task ACreatureEnteringInYourTurnMakesTheOpponentsUpkeepDrawForYou()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P0, Make("Test Lantern", "Enchantment", "{0}", null, "At the beginning of each upkeep, if another creature entered the battlefield last turn, you draw a card.", UpkeepDrawScript));
        var creature = s.InHand(P0, Creature("Test Bear", 1, 1));
        s.Attacker.Act = (_, legal) => Cast(creature)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn(3);

        Assert.Equal(Zone.Battlefield, s.Card(creature).Zone);
        Assert.Equal(1, DuringTurn(s, 2).OfType<CardDrawn>().Count(d => d.Player == P0));
    }

    [Fact]
    public async Task WithNoCreatureEnteringLastTurnTheUpkeepDrawDoesNotHappen()
    {
        var s = new Scenario();
        s.Add(P0, Make("Test Lantern", "Enchantment", "{0}", null, "At the beginning of each upkeep, if another creature entered the battlefield last turn, you draw a card.", UpkeepDrawScript));
        await s.RunUntilTurn(3);

        Assert.Equal(0, DuringTurn(s, 2).OfType<CardDrawn>().Count(d => d.Player == P0));
    }

    // ------------------------------------------------------------------ the first draw of each turn is revealed

    private static CardDefinition Compass() => Make("Test Compass", "Artifact", "{0}", null,
        "If the first card you draw each turn is a land, draw a card. If it's a nonland card, this deals 3 damage to any target.",
        """
        { "revealsFirstDrawEachTurn": true, "abilities": [
          { "trigger": "youRevealFirstDraw", "filter": { "types": ["land"] }, "effects": [{ "draw": 1 }], "text": "If the first card you draw each turn is a land, draw a card." },
          { "trigger": "youRevealFirstDraw", "filter": { "not": ["land"] }, "targets": ["any"], "effects": [{ "damage": 3, "to": "target" }], "text": "If the first card you draw each turn is a nonland card, this deals 3 damage to any target." } ] }
        """);

    [Fact]
    public async Task TheFirstDrawOfYourTurnRevealsALandAndDrawsAnExtraCard()
    {
        var s = new Scenario();
        s.Add(P0, Compass());
        var land = s.Game.SetupInLibrary(P0, GenericCards.Forest);
        bool stacked = false;
        s.Attacker.Act = (_, _) =>
        {
            if (!stacked)
            {
                stacked = true;
                s.Restack(P0, land);
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(4);

        Assert.Contains(DuringTurn(s, 3), e => e is CardsRevealed r && r.Player == P0);
        Assert.Equal(2, DuringTurn(s, 3).OfType<CardDrawn>().Count(d => d.Player == P0)); // the draw step, then the extra card
    }

    [Fact]
    public async Task TheFirstDrawOfYourTurnRevealingANonlandDealsThreeDamageAndAnOpponentsDrawDoesNot()
    {
        var s = new Scenario();
        s.Add(P0, Compass());
        var spirit = s.Game.SetupInLibrary(P0, Creature("Test Spirit", 1, 1));
        var opposing = s.Game.SetupInLibrary(P1, Creature("Test Spirit", 1, 1));
        bool stacked = false;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Act = (_, _) =>
        {
            if (!stacked)
            {
                stacked = true;
                s.Restack(P0, spirit);
                s.Restack(P1, opposing);
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(4);

        Assert.Equal(17, Life(s, P1)); // one trigger: the opponent's draw in their own turn did not trigger
        Assert.Equal(1, s.Game.Log.OfType<DamageDealt>().Count(d => d.TargetPlayer == P1));
    }

    // ------------------------------------------------------------------ tokens for a player other than the controller

    private static CardDefinition SnakeIdol() => Make("Test Idol", "Artifact", "{0}", null,
        "{0}, Exile target creature card from a graveyard: Its owner creates a 1/1 black and green Snake creature token with deathtouch.",
        """{ "abilities": [{ "cost": "{0}", "targets": [{ "kind": "graveyardCard", "controller": "any", "filter": { "types": ["creature"] } }], "effects": [{ "exile": "target" }, { "tokens": 1, "for": "targetOwner", "token": { "name": "Snake", "types": "Enchantment Creature — Snake", "power": 1, "toughness": 1, "colors": ["B", "G"], "keywords": ["Deathtouch"] } }], "text": "{0}, Exile target creature card from a graveyard: Its owner creates a 1/1 black and green Snake creature token with deathtouch." }] }""");

    [Fact]
    public async Task ExilingACreatureFromAnOpponentsGraveyardGivesTheTokenToThatOpponent()
    {
        var s = new Scenario();
        var idol = s.Add(P0, SnakeIdol());
        var card = PutInGraveyard(s, P1, Creature("Test Shade", 2, 2));
        bool used = false;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(card) };
        s.Attacker.Act = (_, legal) =>
        {
            if (!used && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == idol) is { } activate)
            {
                used = true;
                return activate;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(card).Zone);
        Assert.Equal(1, s.Game.State.PermanentsControlledBy(P1).Count(c => c.Name == "Snake"));
        Assert.Equal(0, s.Game.State.PermanentsControlledBy(P0).Count(c => c.Name == "Snake"));
    }

    // ------------------------------------------------------------------ countering a noncreature spell and tokens for its caster

    private static CardDefinition Silencer() => Make("Test Silencer", "Enchantment", "{0}", null,
        "Whenever a player casts a noncreature spell, counter that spell. That player creates a 1/1 white and blue Bird creature token with flying for each point of mana value of that spell.",
        """{ "abilities": [{ "trigger": "anyPlayerCastsSpell", "filter": { "not": ["creature"] }, "effects": [{ "counter": "triggered" }, { "tokens": { "manaValue": "triggered" }, "for": "triggeredPlayer", "token": { "name": "Bird", "types": "Creature — Bird", "power": 1, "toughness": 1, "colors": ["W", "U"], "keywords": ["Flying"] } }], "text": "Whenever a player casts a noncreature spell, counter that spell. That player creates a 1/1 white and blue Bird creature token with flying for each point of mana value of that spell." }] }""");

    [Fact]
    public async Task AnOpponentsNoncreatureSpellIsCounteredAndTheyGetBirdsForItsManaValue()
    {
        var s = new Scenario();
        s.Add(P0, Silencer());
        s.Lands(P1, 3);
        var spell = s.InHand(P1, Make("Test Ledger", "Sorcery", "{2}{R}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        s.Defender.Act = (_, legal) => Cast(spell)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn(3);

        Assert.Contains(s.Game.Log, e => e is SpellCountered counter && counter.Card == spell);
        Assert.Equal(3, s.Game.State.PermanentsControlledBy(P1).Count(c => c.Name == "Bird"));
    }

    // ------------------------------------------------------------------ damage from a creature to a chosen player

    private static CardDefinition Chooser() => Make("Test Chooser", "Creature — Test", "{0}", "2/2",
        "As this creature enters, choose a player. Whenever a creature you control deals combat damage to a player, it deals that much damage to the chosen player.",
        """{ "chooseOnEnter": "player", "abilities": [{ "trigger": "creatureCombatDamageToPlayer", "filter": { "types": ["creature"], "controller": "you" }, "effects": [{ "damage": "triggerAmount", "to": "chosenPlayer", "from": "triggered" }], "text": "Whenever a creature you control deals combat damage to a player, it deals that much damage to the chosen player." }] }""");

    [Fact]
    public async Task ACreatureThatDamagesAPlayerAlsoDamagesTheChosenPlayerForTheSameAmount()
    {
        var s = new Scenario(); // two players: the chooser picks the opponent
        var chooser = s.InHand(P0, Chooser());
        s.Attacker.Option = (_, request) => request.Options.ToList().IndexOf("Defender");
        s.Attacker.Act = (_, legal) => Cast(chooser)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn(4);

        Assert.Equal(16, Life(s, P1)); // 2 combat damage, then 2 more to the chosen player
    }
}
