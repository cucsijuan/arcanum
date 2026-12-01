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
/// Face-down permanents and spells (turned face up with counters, reduced turn-face-up costs, cloak from the library and hand,
/// face-down spell cost reductions, turning face down), collect evidence and the investigate, surveil and revealed pile
/// vocabulary around them.
/// </summary>
public class FaceDownAndEvidenceTests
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
    public async Task AsTurnedFaceUpCountersPutsCountersOnTheCreatureAndItsTurnedFaceUpTriggerSeesThem()
    {
        var s = new Scenario();
        NoAttacks(s);
        s.Lands(P0, 3);
        var id = s.InHand(P0, Scripted(Veiled("Growing Veil", "{2}{R}"),
            """
            { "asTurnedFaceUpCounters": 4, "abilities": [ { "trigger": "turnedFaceUp", "if": { "counters": 4 },
                "effects": [ { "gainLife": 3 } ], "text": "When this is turned face up, gain 3 life if it has four counters." } ] }
            """));
        s.Attacker.Act = (_, legal) =>
            legal.Contains(new TurnFaceUp(id)) ? new TurnFaceUp(id)
            : legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == id) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn(4);
        var card = s.Card(id);
        Assert.False(card.TurnedFaceDown);
        Assert.Equal(4, card.CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(6, card.Power);
        Assert.Equal(23, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task TurnFaceUpReductionLowersTheDisguiseCostByTheInstantsAndSorceriesInYourGraveyard()
    {
        var s = new Scenario();
        NoAttacks(s);
        s.Lands(P0, 7);
        var id = s.InHand(P0, Scripted(Veiled("Shrouded Titan", "{5}{R}"),
            """{ "turnFaceUpReduction": { "graveyard": { "types": [ "instant", "sorcery" ] } } }"""));
        PutInGraveyard(s, P0, new CardDefinition { Name = "Quiet Spell", ManaCost = ManaCost.Parse("{U}"), Types = CardType.Instant });
        PutInGraveyard(s, P0, new CardDefinition { Name = "Loud Spell", ManaCost = ManaCost.Parse("{U}"), Types = CardType.Instant });
        s.Attacker.Act = (_, legal) =>
            legal.Contains(new TurnFaceUp(id)) ? new TurnFaceUp(id)
            : legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == id) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        // Cast face down with 3 of the 7 lands; {3}{R} (the disguise cost less 2) is paid with the other 4.
        Assert.False(s.Card(id).TurnedFaceDown);
        Assert.Equal(7, s.Game.State.Battlefield.Select(b => s.Card(b)).Count(c => c.Tapped));
    }

    [Fact]
    public async Task CollectEvidenceExilesGraveyardCardsWorthFourAndTheYouCollectEvidenceTriggerGainsLife()
    {
        var s = new Scenario();
        NoAttacks(s);
        s.Add(P0, Scripted(new CardDefinition { Name = "Evidence Board", ManaCost = ManaCost.Parse("{W}"), Types = CardType.Enchantment },
            """{ "abilities": [ { "trigger": "youCollectEvidence", "effects": [ { "gainLife": 2 } ], "text": "Whenever you collect evidence, gain 2 life." } ] }"""));
        var seeker = s.InHand(P0, Scripted(Creature("Evidence Seeker", 2, 2) with { ManaCost = ManaCost.Parse("{1}") },
            """
            { "abilities": [ { "trigger": "enters", "effects": [ { "mayPay": "Collect evidence 4?", "cost": { "collectEvidence": 4 }, "effects": [] } ], "text": "When this enters, you may collect evidence 4." } ] }
            """));
        var three = PutInGraveyard(s, P0, Creature("Evidence Three", 2, 2) with { ManaCost = ManaCost.Parse("{2}{G}") });
        var one = PutInGraveyard(s, P0, Creature("Evidence One", 1, 1) with { ManaCost = ManaCost.Parse("{G}") });
        var collected = new List<EvidenceCollected>();
        s.Game.EventRaised += e => { if (e is EvidenceCollected ec) collected.Add(ec); };
        s.Lands(P0, 1);
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == seeker) is { } cast ? cast : PassPriority.Instance;
        s.Attacker.YesNo = (_, _) => true;
        s.Attacker.Choose = (_, request) => request.Options.Select(o => o.Id).ToList(); // both cards: 3 + 1 = 4
        await s.RunUntilTurn();
        Assert.Equal(Zone.Exile, s.Card(three).Zone);
        Assert.Equal(Zone.Exile, s.Card(one).Zone);
        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life);
        var evidence = Assert.Single(collected);
        Assert.Equal(P0, evidence.Player);
        Assert.Equal(4, evidence.Amount);
    }

    [Fact]
    public async Task OnlyTheFirstInvestigationOfTheTurnMakesAnExtraClue()
    {
        var s = new Scenario();
        NoAttacks(s);
        s.Add(P0, Scripted(new CardDefinition { Name = "Sleuth Board", ManaCost = ManaCost.Parse("{U}"), Types = CardType.Enchantment },
            """{ "abilities": [ { "trigger": "youInvestigate", "nth": 1, "effects": [ { "tokens": 1, "token": "Clue" } ], "text": "The first time you investigate each turn, investigate once more." } ] }"""));
        var twice = s.InHand(P0, Scripted(Sorcery("Twice Over"), """{ "spell": { "effects": [ { "tokens": 2, "token": "Clue" } ], "text": "Investigate twice." } }"""));
        var investigated = new List<Investigated>();
        s.Game.EventRaised += e => { if (e is Investigated inv) investigated.Add(inv); };
        s.Lands(P0, 1);
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == twice) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(3, s.Game.State.Battlefield.Select(b => s.Card(b)).Count(c => c.Name == "Clue"));
        Assert.Equal(3, investigated.Count);
    }

    [Fact]
    public async Task TheFirstSurveilEachTurnGainsLifeAndTheSecondDoesNot()
    {
        var s = new Scenario();
        NoAttacks(s);
        s.Add(P0, Scripted(new CardDefinition { Name = "Watch Post", ManaCost = ManaCost.Parse("{G}"), Types = CardType.Enchantment },
            """{ "abilities": [ { "trigger": "youSurveil", "nth": 1, "effects": [ { "gainLife": 1 } ], "text": "The first time you surveil each turn, gain 1 life." } ] }"""));
        var surveil = """{ "spell": { "effects": [ { "surveil": 1 } ], "text": "Surveil 1." } }""";
        var first = s.InHand(P0, Scripted(Sorcery("Peek One"), surveil));
        var second = s.InHand(P0, Scripted(Sorcery("Peek Two"), surveil));
        s.Lands(P0, 2);
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == first || c.Card == second) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(Zone.Graveyard, s.Card(first).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(second).Zone);
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task CloakFromTheLibraryPutsTwoOfTheTopFiveFaceDownWithWard()
    {
        var s = new Scenario();
        NoAttacks(s);
        var spell = s.InHand(P0, Scripted(Sorcery("Hide Two"),
            """{ "spell": { "effects": [ { "lookAtTop": 5, "take": 2, "required": true, "to": "cloak" } ], "text": "Look at the top five cards of your library. Cloak two of them." } }"""));
        s.Lands(P0, 1);
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spell) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        var cloaked = s.Game.State.Battlefield.Select(b => s.Card(b)).Where(c => c.Cloaked).ToList();
        Assert.Equal(2, cloaked.Count);
        Assert.All(cloaked, c =>
        {
            Assert.True(c.TurnedFaceDown);
            Assert.Equal(ManaCost.Parse("{2}"), c.Definition.WardMana);
        });
    }

    [Fact]
    public async Task CloakFromYourHandPutsTheChosenCardOntoTheBattlefieldFaceDown()
    {
        var s = new Scenario();
        NoAttacks(s);
        var spell = s.InHand(P0, Scripted(Sorcery("Hide One"),
            """{ "spell": { "effects": [ { "cloak": 1, "from": "hand" } ], "text": "Cloak a card from your hand." } }"""));
        var hidden = s.InHand(P0, Creature("Hidden Hound", 2, 2));
        s.Lands(P0, 1);
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spell) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        var card = s.Card(hidden);
        Assert.Equal(Zone.Battlefield, card.Zone);
        Assert.True(card.TurnedFaceDown && card.Cloaked);
        Assert.Equal(ManaCost.Parse("{2}"), card.Definition.WardMana);
    }

    [Fact]
    public async Task AFaceDownCreatureSpellCostReductionMakesTheDisguiseCreatureAffordableFaceDown()
    {
        var s = new Scenario();
        NoAttacks(s);
        s.Add(P0, Scripted(new CardDefinition { Name = "Mask Discount", ManaCost = ManaCost.Parse("{W}"), Types = CardType.Enchantment },
            """{ "abilities": [ { "spellCost": { "spells": { "types": [ "creature" ], "faceDown": true }, "amount": 1 }, "text": "Creature spells you cast face down cost {1} less." } ] }"""));
        var id = s.InHand(P0, Veiled("Masked Brute", "{2}{R}"));
        s.Lands(P0, 2);
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == id) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        var card = s.Card(id);
        Assert.Equal(Zone.Battlefield, card.Zone);
        Assert.True(card.TurnedFaceDown);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OpponentsCantTurnFaceUpDuringYourTurnOnlyWhenTheRuleIsThere(bool restricted)
    {
        var s = new Scenario();
        NoAttacks(s);
        var warden = new CardDefinition { Name = "Veil Warden", ManaCost = ManaCost.Parse("{W}"), Types = CardType.Enchantment };
        s.Add(P0, restricted ? Scripted(warden, """{ "rules": [ "OpponentsCantTurnFaceUpDuringYourTurn" ] }""") : warden);
        var veiled = s.Add(P1, Veiled("Hidden Hulk", "{2}{R}"));
        s.Card(veiled).TurnedFaceDown = true;
        s.Lands(P1, 3);
        bool offered = false;
        s.Defender.Act = (_, legal) =>
        {
            offered |= legal.Any(a => a is TurnFaceUp);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.Equal(!restricted, offered);
    }

    [Fact]
    public async Task AnEnchantedCreatureThatCantBecomeSuspectedIsNotSuspected()
    {
        var s = new Scenario();
        NoAttacks(s);
        var foe = s.Add(P1, Creature("Rival", 2, 2));
        var aura = s.Add(P0, Scripted(new CardDefinition { Name = "Ward Aura", ManaCost = ManaCost.Parse("{W}"), Types = CardType.Enchantment },
            """{ "rules": [ "EnchantedCantBecomeSuspected" ] }"""));
        s.Card(aura).AttachedTo = foe;
        var accuse = s.InHand(P0, Scripted(new CardDefinition { Name = "Accuse Softly", ManaCost = ManaCost.Parse("{R}"), Types = CardType.Sorcery },
            """{ "spell": { "targets": [ "creature" ], "effects": [ { "suspect": "target" } ], "text": "Suspect target creature." } }"""));
        s.Lands(P0, 1);
        var suspects = new List<Suspected>();
        s.Game.EventRaised += e => { if (e is Suspected su) suspects.Add(su); };
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == accuse) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.False(s.Card(foe).Suspected);
        Assert.Empty(suspects);
    }

    [Fact]
    public async Task AnActivatedAbilityTurnsTheEnchantmentFaceDownAsA2of2Creature()
    {
        var s = new Scenario();
        NoAttacks(s);
        var relic = s.Add(P0, Scripted(new CardDefinition { Name = "Shifting Relic", ManaCost = ManaCost.Parse("{G}"), Types = CardType.Enchantment },
            """{ "abilities": [ { "cost": "{1}{G}", "effects": [ { "turnFaceDown": "self" } ], "text": "Turn this face down." } ] }"""));
        s.Add(P0, Arcanum.Cards.GenericCards.Forest);
        s.Add(P0, Arcanum.Cards.GenericCards.Forest);
        s.Attacker.Act = (_, legal) => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == relic) is { } activate ? activate : PassPriority.Instance;
        await s.RunUntilTurn();
        var card = s.Card(relic);
        Assert.True(card.TurnedFaceDown);
        Assert.True(card.Definition.IsCreature());
        Assert.Equal(2, card.Power);
        Assert.Equal(2, card.Toughness);
    }

    [Fact]
    public async Task RevealedPilesPutTheUnchosenCardsIntoTheGraveyardAndTheTokenGetsOneCounterForEach()
    {
        var s = new Scenario();
        NoAttacks(s);
        var spell = s.InHand(P0, Scripted(Sorcery("Sort Five"),
            """
            { "spell": { "effects": [
                { "piles": 5, "revealed": true },
                { "tokens": 1, "token": { "name": "Gizmo", "types": "Artifact Creature — Thopter", "colors": [], "power": 0, "toughness": 0, "keywords": [ "Flying" ] } },
                { "counters": "putIntoGraveyardThisWay", "what": "created" }
              ], "text": "Reveal the top five cards of your library. Separate them into two piles." } }
            """));
        s.Lands(P0, 1);
        int libraryBefore = -1;
        s.Attacker.Act = (_, legal) =>
        {
            libraryBefore = libraryBefore < 0 ? s.Game.State.GetPlayer(P0).Library.Count : libraryBefore;
            return legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spell) is { } cast ? cast : PassPriority.Instance;
        };
        var top = new List<CardId>();
        // The face-up pile is two of the five cards; the cleanup discard takes other cards, so the piles' graveyard count is exact.
        s.Attacker.Choose = (_, request) =>
        {
            top.AddRange(request.Options.Select(o => o.Id));
            return top.Take(2).ToList();
        };
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => !top.Contains(c.Id)).Take(count).Select(c => c.Id).ToList();
        await s.RunUntilTurn();
        var player = s.Game.State.GetPlayer(P0);
        Assert.Equal(libraryBefore - 5, player.Library.Count);
        var gizmo = s.Game.State.Battlefield.Select(b => s.Card(b)).Single(c => c.Name == "Gizmo");
        int piled = top.Count(id => player.Graveyard.Contains(id));
        Assert.Equal(3, piled);
        Assert.Equal(piled, gizmo.CounterCount(CounterKind.PlusOnePlusOne));
    }
}
