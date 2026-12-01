// SPDX-License-Identifier: AGPL-3.0-or-later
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

/// <summary>
/// Extra vocabulary around Cases and collect evidence: activated abilities that can't be activated for a turn, lands whose
/// mana depends on whether a land was played this turn, base power and toughness counts, damage-triggered tokens, empty
/// libraries, toughness comparisons on entering creatures, discard-damage amounts, evidence as an additional cost on a
/// target, Cases cast with any color, solving triggers, face-down counters and land cards with disguise.
/// </summary>
public class CaseAndEvidenceExtrasTests
{
    private static CardDefinition Scripted(CardDefinition card, string json)
    {
        var script = CardScriptParser.Parse(json);
        return script.ApplyTo(card with { Abilities = script.Abilities, Spell = script.Spell ?? card.Spell });
    }

    private static void NoAttacks(Scenario s) => s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();

    /// <summary>A creature with disguise: cast face down for {3}, turned face up for the given disguise cost.</summary>
    private static CardDefinition Veiled(string name, string disguise) => new()
    {
        Name = name,
        ManaCost = ManaCost.Parse("{6}{R}"),
        Types = CardType.Creature,
        Power = 2,
        Toughness = 2,
        Disguise = ManaCost.Parse(disguise),
    };

    private static CardDefinition Sorcery(string name) => new()
    {
        Name = name, ManaCost = ManaCost.Parse("{1}"), Types = CardType.Sorcery,
    };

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
    public async Task AnOpponentsActivatedAbilityCantBeActivatedForTheRestOfTheTurnItsTapped()
    {
        var s = new Scenario();
        NoAttacks(s);
        var gear = s.Add(P1, Scripted(new CardDefinition { Name = "Gear Idol", ManaCost = ManaCost.Parse("{0}"), Types = CardType.Artifact },
            """{ "abilities": [ { "cost": "{1}", "effects": [ { "gainLife": 1 } ], "text": "{1}: You gain 1 life." } ] }"""));
        s.Lands(P1, 2);
        var spell = s.InHand(P0, Scripted(Sorcery("Gear Jam"),
            """{ "spell": { "targets": [ "artifact:opponent" ], "effects": [ { "tap": "target" }, { "cantActivateThisTurn": "target" } ], "text": "Tap target artifact an opponent controls. It can't be activated this turn." } }"""));
        s.Lands(P0, 1);
        var offered = new List<int>();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spell) is { } cast ? cast : PassPriority.Instance;
        s.Defender.Act = (_, legal) =>
        {
            if (s.Card(spell).Zone == Zone.Graveyard && legal.OfType<ActivateAbility>().Any(a => a.Source == gear))
                offered.Add(s.Game.State.TurnNumber);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3);
        Assert.DoesNotContain(1, offered);
        Assert.Contains(2, offered);
    }

    [Fact]
    public async Task ALandsManaDependsOnWhetherALandWasPlayedThisTurn()
    {
        var s = new Scenario();
        NoAttacks(s);
        s.Add(P0, Scripted(new CardDefinition { Name = "Split Ground", Types = CardType.Land },
            """{ "extraMana": [ { "types": "{U}", "while": { "not": "playedLandThisTurn" } }, { "types": "{B}", "while": "playedLandThisTurn" } ] }"""));
        var mountain = s.InHand(P0, Arcanum.Cards.GenericCards.Mountain);
        var blue = s.InHand(P0, Scripted(new CardDefinition { Name = "Blue Flash", ManaCost = ManaCost.Parse("{U}"), Types = CardType.Instant },
            """{ "spell": { "effects": [ { "gainLife": 1 } ] } }"""));
        var black = s.InHand(P0, Scripted(new CardDefinition { Name = "Black Flash", ManaCost = ManaCost.Parse("{B}"), Types = CardType.Instant },
            """{ "spell": { "effects": [ { "gainLife": 1 } ] } }"""));
        bool? blueBeforeLand = null, blackBeforeLand = null, blueAfterLand = null, blackAfterLand = null;
        bool? blueOnOpponentsTurn = null, blackOnOpponentsTurn = null;
        s.Attacker.Act = (_, legal) =>
        {
            var castable = legal.OfType<CastSpell>().Select(c => c.Card).ToList();
            if (s.Card(mountain).Zone == Zone.Hand && legal.Contains(new PlayLand(mountain)))
            {
                blueBeforeLand = castable.Contains(blue);
                blackBeforeLand = castable.Contains(black);
                return new PlayLand(mountain);
            }
            if (s.Game.State.TurnNumber == 1 && s.Card(mountain).Zone == Zone.Battlefield && blueAfterLand is null)
            {
                blueAfterLand = castable.Contains(blue);
                blackAfterLand = castable.Contains(black);
            }
            if (s.Game.State.TurnNumber == 2 && blueOnOpponentsTurn is null)
            {
                blueOnOpponentsTurn = castable.Contains(blue);
                blackOnOpponentsTurn = castable.Contains(black);
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3);
        Assert.True(blueBeforeLand);
        Assert.False(blackBeforeLand);
        Assert.False(blueAfterLand);
        Assert.True(blackAfterLand);
        Assert.True(blueOnOpponentsTurn);
        Assert.False(blackOnOpponentsTurn);
    }

    [Fact]
    public async Task ACountOfCreaturesWithBase2of2IgnoresTheOtherBasePowerAndToughness()
    {
        var s = new Scenario();
        NoAttacks(s);
        s.Add(P0, Creature("Square Pal", 2, 2));
        s.Add(P0, Creature("Tall Pal", 2, 3));
        s.Add(P0, Creature("Wide Pal", 3, 2));
        var board = s.InHand(P0, Scripted(new CardDefinition { Name = "Census Board", ManaCost = ManaCost.Parse("{1}"), Types = CardType.Enchantment },
            """{ "abilities": [ { "trigger": "enters", "effects": [ { "gainLife": { "count": { "types": [ "creature" ], "controller": "you", "basePower": 2, "baseToughness": 2 } } } ], "text": "When this enters, you gain 1 life for each creature you control with base power and toughness 2/2." } ] }"""));
        s.Lands(P0, 1);
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == board) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task AnOpponentsCombatDamageMakesATokenForEachPointOfDamage()
    {
        var s = new Scenario();
        s.Add(P0, Scripted(new CardDefinition { Name = "Soldier Post", ManaCost = ManaCost.Parse("{1}"), Types = CardType.Enchantment },
            """{ "abilities": [ { "trigger": "youAreDealtDamage", "effects": [ { "tokens": "triggerAmount", "token": { "name": "Soldier", "types": "Creature — Soldier", "colors": [ "W" ], "power": 1, "toughness": 1 } } ], "text": "Whenever you're dealt damage, create that many 1/1 Soldier tokens." } ] }"""));
        s.Add(P1, Creature("Charger", 3, 3));
        s.Defender.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        await s.RunUntilTurn(3);
        var soldiers = s.Game.State.Battlefield.Select(b => s.Card(b)).Where(c => c.Name == "Soldier").ToList();
        Assert.Equal(3, soldiers.Count);
        Assert.Equal(17, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task AControllerWithAnEmptyLibraryDoesNotLoseWhileControllingASkipsDrawingCreature()
    {
        var s = new Scenario();
        NoAttacks(s);
        s.Add(P0, Scripted(Creature("Hollow Warden", 2, 2),
            """{ "skipsDrawingFromEmptyLibrary": true }"""));
        s.Game.State.GetPlayer(P0).Library.Clear();
        await s.RunUntilTurn(4);
        Assert.False(s.Game.State.GetPlayer(P0).HasLost);
    }

    [Fact]
    public async Task AControllerWithAnEmptyLibraryLosesWithoutASkipsDrawingCreature()
    {
        var s = new Scenario();
        NoAttacks(s);
        s.Game.State.GetPlayer(P0).Library.Clear();
        await s.RunUntilTurn(4);
        Assert.True(s.Game.State.GetPlayer(P0).HasLost);
        Assert.Equal(P1, s.Game.State.Winner);
    }

    [Theory]
    [InlineData("Thin Wall", 1, 3, 1)]
    [InlineData("Even Mule", 2, 2, 0)]
    [InlineData("Quick Ram", 3, 1, 1)]
    public async Task ACreatureEnteringWithGreaterPowerOrToughnessTriggersTheCounterOnItself(string name, int power, int toughness, int counters)
    {
        var s = new Scenario();
        NoAttacks(s);
        var hound = s.Add(P0, Scripted(Creature("Growth Hound", 2, 2),
            """{ "abilities": [ { "trigger": "creatureEnters", "filter": { "types": [ "creature" ], "controller": "you", "anyOf": [ { "greaterPower": true }, { "greaterToughness": true } ] }, "effects": [ { "counters": 1, "what": "self" } ], "text": "Whenever a creature you control enters with greater power or toughness than this creature, put a +1/+1 counter on this creature." } ] }"""));
        var entering = s.InHand(P0, Creature(name, power, toughness));
        s.Lands(P0, 1);
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == entering) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(counters, s.Card(hound).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task TheGreatestManaValueDiscardedDealsDamageToEachCreature()
    {
        var s = new Scenario();
        NoAttacks(s);
        var spell = s.InHand(P0, Scripted(Sorcery("Dig Deep"),
            """
            { "spell": { "effects": [
                { "draw": 2 },
                { "mayPay": "Discard two cards?", "cost": { "discard": 2 }, "effects": [
                    { "whenYouDo": { "amount": "greatestManaValueDiscarded", "effects": [ { "damage": "triggerAmount", "to": { "each": { "types": [ "creature" ] } } } ], "text": "Dig Deep deals that much damage to each creature." } }
                ] }
              ], "text": "Draw two cards, then you may discard two cards. When you do, Dig Deep deals damage equal to the greatest mana value discarded to each creature." } }
            """));
        var heavy = s.InHand(P0, new CardDefinition { Name = "Heavy Idea", ManaCost = ManaCost.Parse("{3}{U}"), Types = CardType.Sorcery });
        var light = s.InHand(P0, Sorcery("Light Idea"));
        var bystander = s.Add(P1, Creature("Bystander", 1, 1));
        var ally = s.Add(P0, Creature("Ally", 2, 5));
        s.Lands(P0, 1);
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spell) is { } cast ? cast : PassPriority.Instance;
        // The mayPay discard takes the two idea cards; the cleanup discard that follows takes any two.
        s.Attacker.Discard = (view, count) => view.Self.Hand.Select(c => c.Id).OrderBy(id => id == heavy || id == light ? 0 : 1).Take(count).ToList();
        await s.RunUntilTurn();
        Assert.Equal(Zone.Graveyard, s.Card(bystander).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(ally).Zone);
    }

    [Fact]
    public async Task EvidenceAsAnAdditionalCostOnATargetNeedsGraveyardCardsWorthItsManaValue()
    {
        var s = new Scenario();
        NoAttacks(s);
        var target = s.Add(P1, Creature("Bulky Target", 3, 3) with { ManaCost = ManaCost.Parse("{2}{B}") });
        var small = PutInGraveyard(s, P0, Creature("Tiny Relic", 1, 1) with { ManaCost = ManaCost.Parse("{G}") });
        var bolt = s.InHand(P0, Scripted(new CardDefinition { Name = "Evidence Bolt", ManaCost = ManaCost.Parse("{R}"), Types = CardType.Instant },
            """{ "additionalCost": { "collectEvidence": "targetsManaValue" }, "spell": { "targets": [ { "kind": "creature", "optional": true } ], "effects": [ { "destroy": "target" } ], "text": "As an additional cost, collect evidence X, where X is the mana value of the target creature. Destroy target creature." } }"""));
        s.Lands(P0, 1);
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == bolt) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(Zone.Battlefield, s.Card(target).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(small).Zone);
    }

    [Fact]
    public async Task ACreatureLetsYouCastCasesWithAnyColorOfMana()
    {
        var s = new Scenario();
        NoAttacks(s);
        s.Add(P0, Scripted(Creature("Tinted Monk", 2, 2),
            """{ "anyColorForSpells": { "subtype": "Case" } }"""));
        s.Add(P0, Arcanum.Cards.GenericCards.Island);
        s.Add(P0, Arcanum.Cards.GenericCards.Island);
        var caseCard = s.InHand(P0, new CardDefinition { Name = "Sealed Case", ManaCost = ManaCost.Parse("{W}{W}"), Types = CardType.Enchantment, Subtypes = new[] { "Case" } });
        var plain = s.InHand(P0, new CardDefinition { Name = "Plain Charm", ManaCost = ManaCost.Parse("{W}{W}"), Types = CardType.Enchantment });
        bool caseOffered = false, plainOffered = false;
        s.Attacker.Act = (_, legal) =>
        {
            caseOffered |= legal.OfType<CastSpell>().Any(c => c.Card == caseCard);
            plainOffered |= legal.OfType<CastSpell>().Any(c => c.Card == plain);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.True(caseOffered);
        Assert.False(plainOffered);
    }

    [Fact]
    public async Task WhenACaseYouControlIsSolvedACreatureWithYouSolveCaseGainsLife()
    {
        var s = new Scenario();
        NoAttacks(s);
        var caseCard = s.Add(P0, Scripted(new CardDefinition { Name = "Mentor Case", ManaCost = ManaCost.Parse("{W}"), Types = CardType.Enchantment, Subtypes = new[] { "Case" } },
            """{ "abilities": [ { "trigger": "endStep", "if": { "not": "solved" }, "effects": [ { "solve": true } ], "text": "To solve, solve it at the beginning of your end step." } ] }"""));
        s.Add(P0, Scripted(Creature("Case Mentor", 2, 2),
            """{ "abilities": [ { "trigger": "youSolveCase", "effects": [ { "gainLife": 2 } ], "text": "Whenever you solve a Case, you gain 2 life." } ] }"""));
        await s.RunUntilTurn();
        Assert.True(s.Card(caseCard).Solved);
        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task ACreatureCastFaceDownEntersWithAFlyingCounterAndAFaceUpOneDoesNot()
    {
        var s = new Scenario();
        NoAttacks(s);
        var lens = s.InHand(P0, Scripted(new CardDefinition { Name = "Flyer Lens", ManaCost = ManaCost.Parse("{1}"), Types = CardType.Enchantment },
            """{ "othersEnterWithCounters": 1, "othersEnterCounterKind": "flying", "othersEnterFilter": { "faceDown": true } }"""));
        var plain = s.InHand(P0, Creature("Plain Hound", 2, 2));
        var veil = s.InHand(P0, Veiled("Hidden Veil", "{2}{R}"));
        s.Lands(P0, 5);
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == lens || c.Card == plain || c.Card == veil) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.True(s.Card(veil).TurnedFaceDown);
        Assert.Equal(1, s.Card(veil).CounterCount(CounterKind.Flying));
        Assert.Equal(0, s.Card(plain).CounterCount(CounterKind.Flying));
    }

    [Fact]
    public async Task ALandWithDisguiseIsOfferedFaceDownAsA2of2AndTurnedFaceUpAsTheLand()
    {
        var s = new Scenario();
        NoAttacks(s);
        var grove = s.InHand(P0, new CardDefinition
        {
            Name = "Veiled Grove", Types = CardType.Land, TapForMana = new[] { ManaType.Colorless }, Disguise = ManaCost.Parse("{3}"),
        });
        s.Lands(P0, 3);
        bool landOffered = false, castOffered = false, faceDownSeen = false;
        s.Attacker.Act = (_, legal) =>
        {
            landOffered |= legal.Contains(new PlayLand(grove));
            castOffered |= legal.OfType<CastSpell>().Any(c => c.Card == grove);
            var card = s.Card(grove);
            if (card.Zone == Zone.Battlefield && card.TurnedFaceDown) faceDownSeen |= card.Power == 2 && card.Toughness == 2;
            if (legal.Contains(new TurnFaceUp(grove))) return new TurnFaceUp(grove);
            return legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == grove) is { } cast ? cast : PassPriority.Instance;
        };
        await s.RunUntilTurn(4);
        var card = s.Card(grove);
        Assert.True(landOffered);
        Assert.True(castOffered);
        Assert.True(faceDownSeen);
        Assert.Equal(Zone.Battlefield, card.Zone);
        Assert.False(card.TurnedFaceDown);
        Assert.True(card.Definition.Is(CardType.Land));
    }
}
