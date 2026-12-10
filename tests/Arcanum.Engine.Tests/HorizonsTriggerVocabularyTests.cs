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
/// Trigger and permanent vocabulary: a granted trigger that resolves twice a turn; a granted trigger that fires once a turn; an aura
/// that stops its creature attacking and blocking only while another player controls it; an aura on a player with a trigger at that
/// player's postcombat main phase; a colorless spell's cast trigger that triggers an extra time; a card revealed from the opening hand
/// that looks at the top of the library at the first upkeep; a land in the graveyard with dredge that replaces a draw; a graveyard
/// creature that can be cast with retrace on its owner's turn only; a land whose mana depends on an exiled card; a permanent that
/// becomes a creature with annihilator once it has counters; and two-faced cards that transform by a blink. The cards are invented.
/// </summary>
public class HorizonsTriggerVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"horizons-trigger-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords,
            ["loyalty"] = typeLine.Contains("Planeswalker") ? "2" : null,
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = script is null ? null : CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    /// <summary>
    /// A two-faced card: the front is a 1/1 creature, the back has the given type and loyalty (null for no loyalty). The script holds
    /// the front's abilities and the back's "back" section.
    /// </summary>
    private static CardDefinition Transforming(string front, string back, string backType, string? backLoyalty, string script)
    {
        var faces = new[]
        {
            new Dictionary<string, object?> { ["name"] = front, ["mana_cost"] = "{0}", ["type_line"] = "Creature — Test", ["oracle_text"] = "Invented test text.", ["power"] = "1", ["toughness"] = "1" },
            new Dictionary<string, object?> { ["name"] = back, ["mana_cost"] = "", ["type_line"] = backType, ["oracle_text"] = "Invented test text.", ["loyalty"] = backLoyalty },
        };
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"horizons-trigger-{_next++}", ["name"] = $"{front} // {back}", ["layout"] = "transform", ["mana_cost"] = "{0} // ",
            ["type_line"] = $"Creature — Test // {backType}", ["oracle_text"] = "", ["card_faces"] = faces,
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    /// <summary>The first of the steps that is legal now, else pass.</summary>
    private static Func<GameView, IReadOnlyList<PlayerAction>, PlayerAction> Steps(params Func<IReadOnlyList<PlayerAction>, PlayerAction?>[] steps) => (_, legal) =>
        steps.Select(step => step(legal)).FirstOrDefault(a => a is not null) ?? PassPriority.Instance;

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Activate(CardId source) => legal => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == source);

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Cast(CardId card) => legal => legal.OfType<CastSpell>().FirstOrDefault(a => a.Card == card);

    /// <summary>Puts a card into a player's exile or graveyard before the game starts: the last one put into a graveyard is its top.</summary>
    private static CardId PutInZone(Scenario s, PlayerId owner, CardDefinition card, Zone zone)
    {
        var id = s.Game.SetupInLibrary(owner, card);
        var player = s.Game.State.GetPlayer(owner);
        player.Library.Remove(id);
        s.Card(id).Zone = zone;
        (zone == Zone.Exile ? player.Exile : player.Graveyard).Add(id);
        return id;
    }

    /// <summary>An instant that deals 1 damage to target creature, cast for no mana.</summary>
    private static CardDefinition Jab(string name) => Make(name, "Instant", "{0}", null, "Invented test text.",
        """{ "spell": { "targets": ["creature"], "effects": [{ "damage": 1, "to": "target" }], "text": "Invented test text." } }""");

    [Fact]
    public async Task AGrantedTriggerWithTimesPerTurnResolvesOnlyTwiceEachTurnForEachCreature()
    {
        var s = new Scenario();
        s.Add(P0, Make("Test Winged Sage", "Creature — Test", "{0}", "2/2", "Creatures you control have \"Whenever this creature becomes the target of a spell or ability, reveal the top card of your library. If it's a land card, put it onto the battlefield. Otherwise, put it into your hand. This ability triggers only twice each turn.\"",
            """{ "abilities": [{ "static": { "affects": "creatures:you", "pump": [0, 0], "grants": [{ "trigger": "becomesTargetOfAny", "timesPerTurn": 2, "effects": [{ "revealTop": { "types": ["land"] }, "effects": [{ "reanimate": "found" }], "else": [{ "bounce": "found" }] }], "text": "Invented test text." }] }, "text": "Invented test text." }] }"""));
        var bear = s.Add(P0, Creature("Test Brute", 4, 4));
        var mine = new[] { s.InHand(P0, Jab("Test Jab One")), s.InHand(P0, Jab("Test Jab Two")), s.InHand(P0, Jab("Test Jab Three")) };
        var theirs = new[] { s.InHand(P1, Jab("Test Jab Four")), s.InHand(P1, Jab("Test Jab Five")), s.InHand(P1, Jab("Test Jab Six")) };
        var libraries = new Dictionary<int, int>(); // the controller's library at each turn's start, before its draw
        s.Game.EventRaised += e => { if (e is TurnBegan t) libraries[t.TurnNumber] = s.Game.State.GetPlayer(P0).Library.Count; };
        s.Attacker.Targets = (_, _) => new[] { Target.Of(bear) };
        s.Defender.Targets = (_, _) => new[] { Target.Of(bear) };
        s.Attacker.Act = (view, legal) => s.Game.State.Stack.Count > 0 || s.Game.State.TurnNumber != 1 ? PassPriority.Instance : Steps(mine.Select(Cast).ToArray())(view, legal);
        s.Defender.Act = (view, legal) => s.Game.State.Stack.Count > 0 || s.Game.State.TurnNumber != 2 ? PassPriority.Instance : Steps(theirs.Select(Cast).ToArray())(view, legal);
        await s.RunUntilTurn(3);

        Assert.Equal(2, libraries[1] - libraries[2]); // turn 1: three targetings, two reveals (each reveal takes one card)
        Assert.Equal(2, libraries[2] - libraries[3]); // turn 2: three targetings by the opponent, again two reveals
    }

    [Fact]
    public async Task AGrantedOnceEachTurnCounterTriggerAddsACounterOnlyTheFirstTimeEachTurn()
    {
        var s = new Scenario();
        s.Add(P0, Make("Test Grove Lord", "Creature — Test", "{0}", "1/1", "Permanents you control have \"Whenever one or more +1/+1 counters are put on this permanent, put an additional +1/+1 counter on it. This ability triggers only once each turn.\"",
            """{ "abilities": [{ "static": { "affects": "permanents:you", "pump": [0, 0], "grants": [{ "trigger": "countersPlaced", "onSelf": true, "oncePerTurn": true, "effects": [{ "counters": 1, "what": "self" }], "text": "Invented test text." }] }, "text": "Invented test text." }] }"""));
        var bear = s.Add(P0, Creature("Test Brute", 2, 2));
        var dot = (string name) => Make(name, "Instant", "{0}", null, "Invented test text.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "counters": 1, "what": "target" }], "text": "Invented test text." } }""");
        var first = s.InHand(P0, dot("Test Dot One"));
        var second = s.InHand(P0, dot("Test Dot Two"));
        var third = s.InHand(P0, dot("Test Dot Three"));
        var afterFirstTurn = -1;
        s.Game.EventRaised += e => { if (e is TurnBegan { TurnNumber: 2 }) afterFirstTurn = s.Card(bear).CounterCount(CounterKind.PlusOnePlusOne); };
        s.Attacker.Targets = (_, _) => new[] { Target.Of(bear) };
        s.Attacker.Act = (view, legal) =>
        {
            if (s.Game.State.Stack.Count > 0 || s.Game.State.TurnNumber == 2) return PassPriority.Instance;
            return (s.Game.State.TurnNumber == 1 ? Steps(Cast(first), Cast(second)) : Steps(Cast(third)))(view, legal);
        };
        await s.RunUntilTurn(4);

        Assert.Equal(3, afterFirstTurn); // one counter, its trigger's counter, then the second counter with the trigger used up
        Assert.Equal(5, s.Card(bear).CounterCount(CounterKind.PlusOnePlusOne)); // the trigger works again on the next turn
    }

    [Fact]
    public async Task AStaticWhileAttachedToAnotherPlayersStopsTheEnchantedCreatureAttackingOnlyForAnOpponentsCreature()
    {
        var s = new Scenario();
        var hex = s.Add(P0, Make("Test Hex", "Enchantment — Aura", "{0}", null, "Enchant creature\nAs long as another player controls enchanted creature, it can't attack or block.",
            """{ "abilities": [{ "static": { "affects": "enchanted", "while": "attachedToAnotherPlayers", "pump": [0, 0], "keywords": ["Can't attack", "Can't block"] }, "text": "Invented test text." }] }""", "Enchant"));
        var snared = s.Add(P1, Creature("Test Snared", 2, 2));
        var free = s.Add(P1, Creature("Test Free", 2, 2));
        s.Card(hex).AttachedTo = snared;
        var declared = new List<CardId>();
        s.Defender.Attack = (_, attackers, defenders) =>
        {
            if (s.Game.State.TurnNumber == 2) declared.AddRange(attackers);
            return attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        };
        await s.RunUntilTurn(3);

        Assert.Contains(free, declared);
        Assert.DoesNotContain(snared, declared);
    }

    [Fact]
    public async Task AnAuraOnAPlayerTriggersOnlyAtThatPlayersPostcombatMainPhase()
    {
        var s = new Scenario();
        var tithe = s.Add(P0, Make("Test Tithe", "Enchantment — Aura", "{0}", null, "Enchant player\nWhenever enchanted player's postcombat main phase begins, you gain 1 life.",
            """{ "abilities": [{ "trigger": "enchantedPlayersPostcombatMain", "effects": [{ "gainLife": 1 }], "text": "Invented test text." }] }""", "Enchant"));
        s.Card(tithe).AttachedPlayer = P1;
        await s.RunUntilTurn(4); // turns 1 and 3 are player 0's postcombat main phases, turn 2 is the enchanted player's

        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(20, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task AColorlessSpellsCastTriggerTriggersAnExtraTimeWhileTheStaticIsOut()
    {
        var s = new Scenario();
        s.Add(P0, Make("Test Echo Lens", "Enchantment", "{0}", null, "If a triggered ability of a colorless spell you control triggers, that ability triggers an additional time.",
            """{ "abilities": [{ "static": { "affects": "permanents:you", "other": true, "filter": { "colorless": true }, "extraTriggers": true, "extraTriggersSpells": true }, "text": "Invented test text." }] }"""));
        var prism = s.InHand(P0, Make("Test Prism", "Instant", "{0}", null, "When you cast this spell, you gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 0 }], "text": "Invented test text." }, "abilities": [{ "trigger": "castThis", "effects": [{ "gainLife": 1 }], "text": "Invented test text." }] }"""));
        s.Attacker.Act = (_, legal) => Cast(prism)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life); // the cast trigger resolves twice
    }

    [Fact]
    public async Task ARevealedOpeningHandCardMakesItsAbilityHappenAtTheFirstUpkeep()
    {
        var s = new Scenario();
        var seer = s.InHand(P0, Make("Test Seer", "Creature — Test", "{0}", "1/1", "You may reveal this card from your opening hand. If you do, at the beginning of your first upkeep, look at the top four cards of your library. You may put one of those cards back on top of your library. Exile the rest.",
            """{ "openingHandReveal": { "trigger": "upkeep", "effects": [{ "lookAtTop": 4, "take": 1, "to": "top", "rest": "exile" }], "text": "Invented test text." }, "abilities": [] }"""));
        s.Attacker.YesNo = (_, _) => true; // reveals the card from the opening hand
        s.Attacker.Choose = (_, request) => request.Options.Take(1).Select(c => c.Id).ToList(); // one card goes back on top
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        await s.RunUntilTurn(4);

        Assert.Equal(3, s.Game.State.GetPlayer(P0).Exile.Count); // the four looked at: one back on top, three exiled, once only
        Assert.Equal(Zone.Hand, s.Card(seer).Zone);
    }

    [Fact]
    public async Task ALandInTheGraveyardWithDredgeReplacesADrawByMillingTwoAndReturningTheLand()
    {
        var s = new Scenario();
        s.Add(P0, Make("Test Necro Root", "Enchantment", "{0}", null, "Land cards in your graveyard have dredge 2.",
            """{ "graveyardLandsHaveDredge": 2, "abilities": [] }"""));
        var land = PutInZone(s, P0, GenericCards.Forest, Zone.Graveyard);
        var libraries = new Dictionary<int, int>(); // the controller's library at each turn's start, before its draw
        s.Game.EventRaised += e => { if (e is TurnBegan t) libraries[t.TurnNumber] = s.Game.State.GetPlayer(P0).Library.Count; };
        s.Attacker.Option = (_, request) => request.Options.ToList().FindIndex(o => o.StartsWith("Dredge")); // dredge instead of drawing
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        await s.RunUntilTurn(4);

        Assert.Equal(Zone.Hand, s.Card(land).Zone); // returned instead of drawn
        Assert.Equal(libraries[3] - 2, s.Game.State.GetPlayer(P0).Library.Count); // the draw became a mill of two
    }

    [Fact]
    public async Task ACreatureCardInTheGraveyardIsCastWithRetraceByDiscardingALandOnlyOnItsOwnersTurn()
    {
        var s = new Scenario();
        s.Add(P0, Make("Test Lore Root", "Enchantment", "{0}", null, "Permanent cards in your graveyard have retrace. You may cast them only during your turn.",
            """{ "grantsRetraceInGraveyard": { "types": ["artifact", "creature", "enchantment", "planeswalker", "battle"] }, "retraceYourTurnOnly": true, "abilities": [] }"""));
        var sprite = PutInZone(s, P0, Make("Test Sprite", "Creature — Test", "{0}", "1/1", "Invented test text.", """{ "abilities": [] }"""), Zone.Graveyard);
        s.InHand(P0, GenericCards.Forest);
        var offered = new List<(int Turn, bool Castable)>();
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => s.Card(c.Id).Types.HasFlag(CardType.Land)).Take(count).Select(c => c.Id).ToList();
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            var turn = s.Game.State.TurnNumber;
            if (turn != 3) { offered.Add((turn, legal.OfType<CastSpell>().Any(c => c.Card == sprite))); return PassPriority.Instance; }
            return Cast(sprite)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn(4);

        Assert.Contains((1, true), offered); // player 0's own turn, with a land to discard
        Assert.DoesNotContain((2, true), offered); // the opponent's turn: not offered
        Assert.Equal(Zone.Battlefield, s.Card(sprite).Zone);
    }

    [Fact]
    public async Task ALandWithAnExiledCardTapsForTwoColorlessAndReturnsTheExiledCardToHand()
    {
        var s = new Scenario();
        var colossus = s.InHand(P0, Make("Test Colossus", "Artifact", "{7}", null, "Invented test text.", """{ "abilities": [] }"""));
        var vault = s.InHand(P0, Make("Test Vault", "Land", "", null, "Invented test text.",
            """{ "extraMana": [{ "types": "{C}", "amount": 1, "while": { "not": "cardsExiledWithThis" } }, { "types": "{C}", "amount": 2, "while": "cardsExiledWithThis" }], "abilities": [{ "trigger": "enters", "effects": [{ "exileFromHand": 1, "upTo": true, "linked": true, "filter": { "colorless": true, "minManaValue": 7 } }], "text": "Invented test text." }, { "cost": "{T}", "effects": [{ "returnExiledWithThis": true }], "text": "Invented test text." }] }"""));
        s.Attacker.Choose = (_, request) => request.Options.Take(1).Select(c => c.Id).ToList(); // exile the colorless card from hand
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Id != colossus).TakeLast(count).Select(c => c.Id).ToList(); // the returned card stays in hand
        var pooled = -1;
        var tapped = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (s.Card(vault).Zone == Zone.Hand) return legal.Contains(new PlayLand(vault)) ? (PlayerAction)new PlayLand(vault) : PassPriority.Instance;
            if (s.Game.State.TurnNumber == 1 && !tapped && legal.OfType<ActivateManaAbility>().FirstOrDefault(a => a.Source == vault) is { } mana)
            {
                tapped = true;
                return mana;
            }
            if (tapped && pooled < 0) pooled = s.Game.State.GetPlayer(P0).ManaPool[ManaType.Colorless];
            return s.Game.State.TurnNumber == 3 ? Activate(vault)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        };
        await s.RunUntilTurn(4);

        Assert.Equal(2, pooled); // {C}{C} with a card exiled with the land
        Assert.Equal(Zone.Hand, s.Card(colossus).Zone); // the return ability puts the exiled card into its owner's hand
    }

    [Fact]
    public async Task AStaticWhileCountersMakeAPermanentACreatureWithAnnihilatorOnlyAtEightCounters()
    {
        var s = new Scenario();
        var annihilator = """{ "trigger": "attacks", "effects": [{ "sacrifice": 2, "filter": {}, "who": "triggeredPlayer" }], "text": "Invented test text." }""";
        var idolScript = $$"""{ "abilities": [{ "static": { "affects": "self", "addTypes": ["creature"], "setPower": 0, "setToughness": 0, "grants": [{{annihilator}}], "while": { "atLeast": { "counters": "+1/+1" }, "value": 8 } }, "text": "Invented test text." }] }""";
        var small = s.Add(P0, Make("Test Idol Small", "Artifact", "{0}", null, "Invented test text.", idolScript));
        var big = s.Add(P0, Make("Test Idol Big", "Artifact", "{0}", null, "Invented test text.", idolScript));
        s.Card(small).Counters[CounterKind.PlusOnePlusOne] = 7;
        s.Card(big).Counters[CounterKind.PlusOnePlusOne] = 8;
        s.Lands(P1, 3);
        var before = s.Game.State.PermanentsControlledBy(P1).Count();
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        await s.RunUntilTurn(2);

        Assert.False(s.Card(small).Types.HasFlag(CardType.Creature));
        Assert.True(s.Card(big).Types.HasFlag(CardType.Creature));
        Assert.Equal(8, s.Card(big).Power);
        Assert.Equal(8, s.Card(big).Toughness);
        Assert.Equal(before - 2, s.Game.State.PermanentsControlledBy(P1).Count()); // annihilator 2 on the attack
    }

    [Fact]
    public async Task ADrawingTheThirdCardOfATurnExilesTheFrontAndReturnsItTransformed()
    {
        var s = new Scenario();
        var front = Transforming("Test Scout", "Test Scout Back", "Legendary Planeswalker — Test", "3",
            """{ "abilities": [{ "trigger": "draw", "nth": 3, "effects": [{ "blink": "self", "transformed": true }], "text": "Invented test text." }], "back": { "abilities": [], "text": "Invented test text." } }""");
        s.Add(P0, front);
        var draw = s.InHand(P0, Make("Test Draw Three", "Instant", "{0}", null, "Draw three cards.",
            """{ "spell": { "effects": [{ "draw": 3 }], "text": "Invented test text." } }"""));
        s.Attacker.Act = (_, legal) => Cast(draw)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn(2);

        var back = s.Game.State.PermanentsControlledBy(P0).Single(c => c.Name == "Test Scout Back");
        Assert.True(back.Types.HasFlag(CardType.Planeswalker));
        Assert.Equal(3, back.CounterCount(CounterKind.Loyalty));
    }

    [Fact]
    public async Task ABackFaceEntersWithLoyaltyPlusTheInstantsCastThisTurnAfterTheFlip()
    {
        var s = new Scenario();
        var front = Transforming("Test Flame Sage", "Test Flame Sage Back", "Legendary Planeswalker — Test", "3",
            """{ "abilities": [{ "trigger": "castSpell", "filter": { "types": ["instant"] }, "nth": 2, "effects": [{ "blink": "self", "transformed": true }], "text": "Invented test text." }], "back": { "entersWithCounters": { "spellsCast": { "types": ["instant"] } }, "entersWithCounterKind": "loyalty", "abilities": [], "text": "Invented test text." } }""");
        s.Add(P0, front);
        var first = s.InHand(P0, Make("Test Pulse One", "Instant", "{0}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "Invented test text." } }"""));
        var second = s.InHand(P0, Make("Test Pulse Two", "Instant", "{0}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "Invented test text." } }"""));
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            return Cast(first)(legal) ?? Cast(second)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn(2);

        var back = s.Game.State.PermanentsControlledBy(P0).Single(c => c.Name == "Test Flame Sage Back");
        Assert.Equal(5, back.CounterCount(CounterKind.Loyalty)); // printed 3 plus the two instants cast this turn
    }
}
