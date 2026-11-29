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
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>Invented cards for script mechanics: activation taxes, searches, filters, exile, counters, casting conditions and optional costs.</summary>
public class StoryMechanicsTestsA
{
    private static int _next;

    /// <summary>An invented card imported from card-source JSON and scripted (for root script keys that only the whole card carries).</summary>
    private static CardDefinition Make(string name, string typeLine, string script, string cost = "", string? pt = null)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"story-a-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = "",
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = Array.Empty<string>(),
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        return CardFactory.Create(record, CardScriptParser.Parse(script)).Definition;
    }

    private static Scenario Casting()
    {
        var s = new Scenario();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().Cast<PlayerAction>().FirstOrDefault() ?? PassPriority.Instance;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        return s;
    }

    private static int DrawsBeyondOpeningHand(Scenario s, PlayerId player) => s.Game.Log.OfType<CardDrawn>().Count(d => d.Player == player) - 7;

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
    public async Task AnOpponentsActivatedAbilityCostsOneMoreAndItsControllersDoesNot()
    {
        CardDefinition ping = Creature("Ping Idol", 1, 1) with
        {
            Abilities = CardScriptParser.Parse("""{ "abilities": [{ "cost": "{1}", "effects": [{ "gainLife": 1 }] }] }""").Abilities,
        };
        foreach (int opponentLands in new[] { 1, 2 })
        {
            var s = Casting();
            s.Attacker.Act = (_, legal) => legal.OfType<ActivateAbility>().Cast<PlayerAction>().FirstOrDefault() ?? PassPriority.Instance;
            s.Defender.Act = (_, legal) => legal.OfType<ActivateAbility>().Cast<PlayerAction>().FirstOrDefault() ?? PassPriority.Instance;
            s.Add(P0, Creature("Tax Totem", 1, 1) with
            {
                Abilities = CardScriptParser.Parse("""{ "abilities": [{ "abilityCostIncrease": { "amount": 1, "opponentsOnly": true } }] }""").Abilities,
            });
            s.Add(P0, ping);
            s.Add(P1, ping);
            s.Lands(P0, 1);
            s.Lands(P1, opponentLands);
            int ownLife = s.Game.State.GetPlayer(P0).Life, opponentLife = s.Game.State.GetPlayer(P1).Life;
            await s.RunUntilTurn();
            Assert.Equal(ownLife + 1, s.Game.State.GetPlayer(P0).Life); // the controller pays {1}: no tax
            // The opponent pays {2} now: one land is not enough, two are.
            Assert.Equal(opponentLife + (opponentLands == 2 ? 1 : 0), s.Game.State.GetPlayer(P1).Life);
        }
    }

    [Fact]
    public async Task ASearchWithOneFilterPerPartFindsOneCardForEachPart()
    {
        var s = Casting();
        s.Lands(P0, 1);
        var plains = s.Game.SetupInLibrary(P0, GenericCards.Plains);
        var asked = new List<CardChoiceRequest>();
        s.Attacker.Choose = (_, request) =>
        {
            asked.Add(request);
            return request.Options.Take(request.Max).Select(c => c.Id).ToList(); // each part asks for one card (min 0, max 1)
        };
        var pair = s.InHand(P0, new CardDefinition
        {
            Name = "Fetch Pair", ManaCost = ManaCost.Parse("{1}"), Types = CardType.Sorcery,
            Spell = CardScriptParser.Parse("""
                { "spell": { "effects": [ { "search": {}, "each": [ {"subtype":"Forest"}, {"subtype":"Plains"} ], "to": "hand" } ] } }
                """).Spell,
        });
        await s.RunUntilTurn();
        Assert.Equal(2, asked.Count);
        Assert.All(asked[0].Options, o => Assert.Equal("Forest", s.Card(o.Id).Name));
        Assert.Single(asked[1].Options);
        Assert.Equal(plains, asked[1].Options[0].Id);
        // Both were moved to hand (the hand is over seven at cleanup, so they may be discarded afterwards).
        Assert.Contains(s.Game.Log, e => e is CardMoved m && m.Card == plains && m.To == Zone.Hand);
        Assert.Contains(s.Game.Log, e => e is CardMoved m && m.Card == asked[0].Options[0].Id && m.To == Zone.Hand);
        Assert.Equal(Zone.Graveyard, s.Card(pair).Zone);
    }

    [Fact]
    public async Task DestroyEachWithAPowerQuantityLeavesTheCreaturesNotGreaterThanIt()
    {
        var s = Casting();
        s.Lands(P0, 1);
        var big = s.Add(P1, Creature("Big Bear", 3, 3));
        var small = s.Add(P0, Creature("Small Bear", 2, 2));
        s.InHand(P0, new CardDefinition
        {
            Name = "Purge", ManaCost = ManaCost.Parse("{1}"), Types = CardType.Sorcery,
            Spell = CardScriptParser.Parse("""{ "spell": { "effects": [{ "destroy": { "each": { "types": ["creature"], "powerGreaterThan": 2 } } }] } }""").Spell,
        });
        await s.RunUntilTurn();
        Assert.Equal(Zone.Graveyard, s.Card(big).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(small).Zone);
    }

    [Fact]
    public async Task ACounterspellCannotCounterAnEnchantmentSpellWhileYourShieldIsOnTheBoard()
    {
        var s = Casting();
        s.Defender.Act = (_, legal) => legal.OfType<CastSpell>().Cast<PlayerAction>().FirstOrDefault() ?? PassPriority.Instance;
        s.Add(P0, Make("Shield Sage", "Creature — Sage", """{ "yourEnchantmentSpellsCantBeCountered": true }""", "{1}", "1/1"));
        s.Lands(P0, 1);
        s.Lands(P1, 1);
        var vow = s.InHand(P0, Make("Glade Vow", "Enchantment", "{}", "{1}"));
        var stop = s.InHand(P1, Make("Stop Card", "Instant", """{ "spell": { "targets": ["spell"], "effects": [{ "counter": "target" }] } }""", "{1}"));
        await s.RunUntilTurn();
        Assert.Equal(Zone.Graveyard, s.Card(stop).Zone); // the counterspell was cast and resolved
        Assert.Equal(Zone.Battlefield, s.Card(vow).Zone); // but it did not counter the enchantment spell
    }

    [Fact]
    public async Task ExileTopOfLibraryExilesExactlyTheTopThreeCards()
    {
        var top = new List<CardId>();
        int libraryBefore = -1;
        var s = new Scenario();
        s.Attacker.Act = (_, legal) =>
        {
            var cast = legal.OfType<CastSpell>().Cast<PlayerAction>().FirstOrDefault();
            if (cast is not null && top.Count == 0)
            {
                top.AddRange(s.Game.State.GetPlayer(P0).Library.Take(3));
                libraryBefore = s.Game.State.GetPlayer(P0).Library.Count;
            }
            return cast ?? PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Lands(P0, 1);
        s.InHand(P0, new CardDefinition
        {
            Name = "Vanish Three", ManaCost = ManaCost.Parse("{1}"), Types = CardType.Sorcery,
            Spell = CardScriptParser.Parse("""{ "spell": { "effects": [{ "exileTopOfLibrary": 3, "who": "you" }] } }""").Spell,
        });
        await s.RunUntilTurn();
        Assert.Equal(3, top.Count);
        Assert.All(top, id => Assert.Equal(Zone.Exile, s.Card(id).Zone));
        Assert.Equal(libraryBefore - 3, s.Game.State.GetPlayer(P0).Library.Count);
    }

    [Fact]
    public async Task ATapTriggerDrawsWhenItsControllerTapsAnOpponentsCreature()
    {
        var s = Casting();
        s.Lands(P0, 1);
        s.Add(P0, Creature("Watcher", 1, 1) with
        {
            Abilities = CardScriptParser.Parse("""{ "abilities": [{ "trigger": "youTapOpponentsCreature", "effects": [{ "draw": 1 }] }] }""").Abilities,
        });
        var bear = s.Add(P1, Creature("Target Bear", 2, 2));
        s.InHand(P0, new CardDefinition
        {
            Name = "Tap Down", ManaCost = ManaCost.Parse("{1}"), Types = CardType.Sorcery,
            Spell = CardScriptParser.Parse("""{ "spell": { "targets": ["creature:opponent"], "effects": [{ "tap": "target" }] } }""").Spell,
        });
        await s.RunUntilTurn();
        Assert.Equal(1, DrawsBeyondOpeningHand(s, P0));
        Assert.Equal(Zone.Battlefield, s.Card(bear).Zone);
    }

    [Fact]
    public async Task ADestroyedCountDrawsOnlyWhenTheDestroyedEnchantmentWasYours()
    {
        foreach (bool ownEnchantment in new[] { true, false })
        {
            var s = Casting();
            s.Lands(P0, 1);
            s.Add(ownEnchantment ? P0 : P1, new CardDefinition { Name = "Glade Shrine", Types = CardType.Enchantment });
            s.InHand(P0, new CardDefinition
            {
                Name = "Unmake", ManaCost = ManaCost.Parse("{1}"), Types = CardType.Sorcery,
                Spell = CardScriptParser.Parse("""
                    { "spell": { "targets": ["enchantment"], "effects": [ { "destroy": "target" },
                        { "if": { "atLeast": { "destroyed": { "controller": "you" } }, "value": 1 }, "then": [ { "draw": 1 } ] } ] } }
                    """).Spell,
            });
            await s.RunUntilTurn();
            Assert.Equal(ownEnchantment ? 1 : 0, DrawsBeyondOpeningHand(s, P0));
        }
    }

    [Fact]
    public async Task ACastConditionHeldFromTheCastingMomentGivesTheBonusEvenIfTheFaerieIsGone()
    {
        foreach (bool faerieAtCast in new[] { true, false })
        {
            var s = Casting();
            // The opponent answers only once the Rite is on the stack, so the Faerie is still there when it is cast.
            s.Defender.Act = (view, legal) => view.Stack.Count > 0 ? legal.OfType<CastSpell>().Cast<PlayerAction>().FirstOrDefault() ?? PassPriority.Instance : PassPriority.Instance;
            s.Lands(P0, 1);
            s.Lands(P1, 1);
            CardId? faerie = faerieAtCast ? s.Add(P0, Make("Faerie Scout", "Creature — Faerie", "{}", "{1}", "1/1")) : null;
            s.InHand(P1, Make("Quiet Snuffing", "Instant", """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }] } }""", "{1}"));
            s.InHand(P0, Make("Faerie Rite", "Sorcery", """
                { "asCastCondition": { "control": { "subtype": "Faerie" } }, "spell": { "effects": [{ "if": "asCastConditionHeld", "then": [{ "draw": 1 }] }] } }
                """, "{1}"));
            await s.RunUntilTurn();
            Assert.Equal(faerieAtCast ? 1 : 0, DrawsBeyondOpeningHand(s, P0));
            if (faerie is { } f) Assert.Equal(Zone.Graveyard, s.Card(f).Zone); // gone by resolution, and the bonus still applied
        }
    }

    [Fact]
    public async Task TokensCountTheOpponentsWhosePermanentsWereReturned()
    {
        var s = Casting();
        s.Lands(P0, 1);
        var bear = s.Add(P1, Creature("Bear", 2, 2));
        s.InHand(P0, new CardDefinition
        {
            Name = "Recall Tide", ManaCost = ManaCost.Parse("{1}"), Types = CardType.Sorcery,
            Spell = CardScriptParser.Parse("""
                { "spell": { "effects": [
                    { "bounce": { "each": { "types": ["creature"], "controller": "any" } } },
                    { "tokens": { "quantity": "opponentsWhosePermanentsReturned", "times": 2 }, "token": { "name": "Spirit", "types": "Creature — Spirit", "power": 1, "toughness": 1 } } ] } }
                """).Spell,
        });
        await s.RunUntilTurn();
        Assert.Equal(Zone.Hand, s.Card(bear).Zone);
        Assert.Equal(2, s.Game.State.Battlefield.Count(id => s.Card(id).Definition.IsToken));
    }

    [Fact]
    public async Task LookAtTopKeepsTwoOnTopAndPutsTheRestInTheGraveyard()
    {
        var top = new List<CardId>();
        var s = new Scenario();
        s.Attacker.Act = (_, legal) =>
        {
            var cast = legal.OfType<CastSpell>().Cast<PlayerAction>().FirstOrDefault();
            if (cast is not null && top.Count == 0) top.AddRange(s.Game.State.GetPlayer(P0).Library.Take(4));
            return cast ?? PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(c => c.Id).ToList(); // the two kept are the first two
        s.Lands(P0, 1);
        s.InHand(P0, new CardDefinition
        {
            Name = "Scry Four", ManaCost = ManaCost.Parse("{1}"), Types = CardType.Sorcery,
            Spell = CardScriptParser.Parse("""{ "spell": { "effects": [{ "lookAtTop": 4, "take": 2, "to": "top", "rest": "graveyard" }] } }""").Spell,
        });
        await s.RunUntilTurn();
        Assert.Equal(4, top.Count);
        var kept = s.Game.State.GetPlayer(P0).Library.Take(2).ToList();
        Assert.All(kept, id => Assert.Contains(id, top));
        var rest = top.Except(kept).ToList();
        Assert.Equal(2, rest.Count);
        Assert.All(rest, id => Assert.Equal(Zone.Graveyard, s.Card(id).Zone));
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task AnUnpaidAdditionalCostSendsBothTargetsToHandAndAPaidOneLetsOneStayOnTheBattlefield(bool pay, int onBattlefield)
    {
        var s = Casting();
        s.Attacker.YesNo = (_, _) => pay;
        s.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(c => c.Id).ToList(); // the one put onto the battlefield is the first
        s.Lands(P0, 1);
        var first = PutInGraveyard(s, P0, Creature("Ash Bear", 2, 2));
        var second = PutInGraveyard(s, P0, Creature("Ember Wolf", 3, 3));
        s.InHand(P0, Make("Twin Recall", "Sorcery", """
            { "optionalAdditionalCost": { "life": 2 },
              "spell": { "targets": [ { "kind": "graveyardCard", "controller": "you", "filter": { "types": ["creature"] } },
                                      { "kind": "graveyardCard", "controller": "you", "filter": { "types": ["creature"] } } ],
                         "effects": [{ "bounce": "eachTarget", "oneToBattlefield": { "maxManaValue": 4 }, "oneToBattlefieldIf": "additionalCostPaid" }] } }
            """, "{1}"));
        int life = s.Game.State.GetPlayer(P0).Life;
        await s.RunUntilTurn();
        // Checked in the log: cleanup discards from the over-full hand, which would hide the move.
        bool MovedTo(CardId id, Zone zone) => s.Game.Log.OfType<CardMoved>().Any(m => m.Card == id && m.To == zone);
        var ids = new[] { first, second };
        Assert.Equal(onBattlefield, ids.Count(id => MovedTo(id, Zone.Battlefield)));
        Assert.Equal(2 - onBattlefield, ids.Count(id => MovedTo(id, Zone.Hand)));
        Assert.Equal(pay ? life - 2 : life, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task AnInstantDamageGainsItsControllerThatMuchLife()
    {
        var s = Casting();
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Add(P0, Make("Lifelink Sage", "Creature — Sage", """{ "yourInstantSorcerySpellsHaveLifelink": true }""", "{1}", "1/1"));
        s.Lands(P0, 1);
        s.InHand(P0, Make("Tide Bolt", "Instant", """{ "spell": { "targets": ["any"], "effects": [{ "damage": 3, "to": "target" }] } }""", "{1}"));
        int life = s.Game.State.GetPlayer(P0).Life;
        await s.RunUntilTurn();
        Assert.Equal(life + 3, s.Game.State.GetPlayer(P0).Life);
    }
}
