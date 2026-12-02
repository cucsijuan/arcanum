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
/// Further vocabulary of a mystery commander set: an artifact's first activated ability each turn costing less, a card its owner may
/// cast from exile, voting for another player, secret choices that matter only when everyone or one player chose a way, a creature
/// copying a spell for each other creature it could target, tokens copying a chosen creature on its controller's turn, a spell's
/// target changed to another creature, a restriction on casting that lasts through the opponent's turn, unleash given to other
/// creatures of a subtype, evidence collected in place of mana, a creature that may stay tapped, a win instead of an empty-library
/// draw, hands shuffled into libraries and drawn again, and a flash enchantment sacrificed at cleanup only when cast outside its
/// controller's main phase.
/// </summary>
public class MysteryCommanderVocabularyTests2
{
    private static CardDefinition Scripted(CardDefinition card, string json)
    {
        var script = CardScriptParser.Parse(json);
        return script.ApplyTo(card with { Abilities = script.Abilities, Spell = script.Spell ?? card.Spell });
    }

    private static void NoAttacks(Scenario s) => s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();

    private static CardDefinition Sorcery(string name) => new()
    {
        Name = name, ManaCost = ManaCost.Parse("{1}"), Types = CardType.Sorcery,
    };

    private static CardDefinition Instant(string name) => new()
    {
        Name = name, ManaCost = ManaCost.Parse("{1}"), Types = CardType.Instant,
    };

    private static CardDefinition Enchantment(string name) => new()
    {
        Name = name, ManaCost = ManaCost.Parse("{1}"), Types = CardType.Enchantment,
    };

    private static CardDefinition Artifact(string name) => new()
    {
        Name = name, ManaCost = ManaCost.Parse("{1}"), Types = CardType.Artifact,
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

    /// <summary>Moves cards from a player's hand to the bottom of their library, keeping the first <paramref name="keep"/> other than <paramref name="except"/>.</summary>
    private static void TrimHand(Scenario s, PlayerId owner, int keep, CardId except)
    {
        var player = s.Game.State.GetPlayer(owner);
        foreach (var id in player.Hand.Where(c => c != except).Skip(keep).ToList())
        {
            player.Hand.Remove(id);
            player.Library.Add(id);
            s.Card(id).Zone = Zone.Library;
        }
    }

    private static CardDefinition Tokens(string name) => Scripted(Sorcery(name),
        """{ "spell": { "effects": [ { "tokens": 1, "token": { "name": "Thrall Token", "types": "Creature — Thrall", "colors": [], "power": 1, "toughness": 1 } } ], "text": "Create a 1/1 black Thrall creature token." } }""");

    /// <summary>Casts a secret-choice spell from player 0 with the opponent choosing <paramref name="defenderPick"/>; returns both life totals.</summary>
    private static async Task<(int Life0, int Life1)> RunSecretChoice(int defenderPick, string spellJson)
    {
        var s = new Scenario();
        NoAttacks(s);
        var pact = s.InHand(P0, Scripted(Sorcery("Secret Pact"), spellJson));
        s.Lands(P0, 1);
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == pact) is { } cast ? cast : PassPriority.Instance;
        s.Defender.Option = (_, _) => defenderPick;
        await s.RunUntilTurn();
        return (s.Game.State.GetPlayer(P0).Life, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task TheFirstActivatedAbilityOfAnArtifactEachTurnCostsTwoLessAndTheSecondCostsFull()
    {
        var s = new Scenario();
        NoAttacks(s);
        var gear = s.Add(P0, Scripted(Artifact("Gear Cog"),
            """
            { "abilities": [
                { "abilityCost": { "sources": { "types": [ "artifact" ] }, "amount": 2, "firstOfArtifactEachTurn": true }, "text": "The first activated ability of an artifact you activate each turn costs {2} less to activate." },
                { "cost": "{4}", "effects": [ { "gainLife": 1 } ], "text": "{4}: You gain 1 life." },
                { "cost": "{4}", "effects": [ { "gainLife": 1 } ], "text": "{4}: You gain 1 life." }
            ] }
            """));
        s.Lands(P0, 6);
        int activations = 0;
        bool secondOffered = false;
        s.Attacker.Act = (_, legal) =>
        {
            // Six lands: the first activation costs {2}, leaving four for the second, which costs full.
            if (activations == 0 && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == gear && a.Index == 1) is { } first)
            {
                activations = 1;
                return first;
            }
            if (activations == 1 && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == gear && a.Index == 2) is { } second)
            {
                secondOffered = true;
                activations = 2;
                return second;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.True(secondOffered);
        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task AManaAbilityUsesUpTheFirstActivationDiscountSoTheNextAbilityCostsFull()
    {
        var s = new Scenario();
        NoAttacks(s);
        var gear = s.Add(P0, Scripted(Artifact("Gear Cog"),
            """
            { "abilities": [
                { "abilityCost": { "sources": { "types": [ "artifact" ] }, "amount": 2, "firstOfArtifactEachTurn": true }, "text": "The first activated ability of an artifact you activate each turn costs {2} less to activate." },
                { "cost": "{T}", "effects": [ { "addMana": "{C}" } ], "text": "{T}: Add {C}." },
                { "cost": "{4}", "effects": [ { "gainLife": 1 } ], "text": "{4}: You gain 1 life." }
            ] }
            """));
        s.Lands(P0, 2);
        bool manaUsed = false, offeredAfterMana = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!manaUsed && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == gear && a.Index == 1) is { } mana)
            {
                manaUsed = true;
                return mana;
            }
            // With the mana ability first, the {4} ability costs full: two lands and one mana are not enough for it.
            if (manaUsed) offeredAfterMana |= legal.OfType<ActivateAbility>().Any(a => a.Source == gear && a.Index == 2);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.True(manaUsed);
        Assert.False(offeredAfterMana);
        Assert.Equal(20, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task TheOwnerOfACardExiledByAnEnterTriggerMayCastItFromExileAndTheOpponentMayNot()
    {
        var s = new Scenario();
        NoAttacks(s);
        var rival = s.Add(P1, Creature("Rival Hound", 2, 2));
        var snatcher = s.InHand(P0, Scripted(Creature("Spirit Snatcher", 2, 2),
            """
            { "abilities": [ { "trigger": "enters", "targets": [ { "kind": "permanent", "controller": "any", "optional": true, "filter": { "not": [ "land" ] }, "text": "up to one target nonland permanent" } ], "effects": [ { "exile": "target" }, { "ownerMayCastWhileExiled": "exiled" } ], "text": "When this creature enters, exile up to one target nonland permanent. For as long as that card remains exiled, its owner may cast it." } ] }
            """));
        s.Lands(P0, 2);
        s.Lands(P1, 1);
        bool ownerOffered = false, opponentOffered = false;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(rival) };
        s.Attacker.Act = (_, legal) =>
        {
            opponentOffered |= legal.OfType<CastSpell>().Any(c => c.Card == rival);
            return legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == snatcher) is { } cast ? cast : PassPriority.Instance;
        };
        s.Defender.Act = (_, legal) =>
        {
            ownerOffered |= legal.OfType<CastSpell>().Any(c => c.Card == rival);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3);
        Assert.Equal(Zone.Exile, s.Card(rival).Zone);
        Assert.True(ownerOffered);
        Assert.False(opponentOffered);
    }

    [Fact]
    public async Task EachVoterIsOfferedOnlyThePlayersOtherThanThemselves()
    {
        var s = new Scenario();
        NoAttacks(s);
        var verdict = s.InHand(P0, Scripted(Sorcery("Crowd Judgment Two"),
            """{ "spell": { "effects": [ { "vote": "anotherPlayer", "secret": true } ], "text": "Each player secretly votes for another player, then those votes are revealed." } }"""));
        s.Lands(P0, 1);
        var attackerOffers = new List<string>();
        var defenderOffers = new List<string>();
        s.Attacker.Option = (_, request) =>
        {
            if (request.Prompt.Contains("vote for a player")) attackerOffers.AddRange(request.Options);
            return 0;
        };
        s.Defender.Option = (_, request) =>
        {
            if (request.Prompt.Contains("vote for a player")) defenderOffers.AddRange(request.Options);
            return 0;
        };
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == verdict) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(new[] { "Defender" }, attackerOffers);
        Assert.Equal(new[] { "Attacker" }, defenderOffers);
    }

    [Fact]
    public async Task ASecretChoiceFollowUpHappensOnlyWhenAllChoseTheSameOption()
    {
        // Two players at the table: the one opponent chooses option 0 (gain 3 life) or option 1 (nothing).
        const string json = """{ "spell": { "effects": [ { "secretlyChoose": [ "silence", "snitch" ], "who": "opponents" }, { "if": { "allChose": 0 }, "then": [ { "gainLife": 3 } ] } ], "text": "Each opponent secretly chooses silence or snitch. If each opponent chose silence, you gain 3 life." } }""";
        Assert.Equal((23, 20), await RunSecretChoice(0, json));
        Assert.Equal((20, 20), await RunSecretChoice(1, json));
    }

    [Fact]
    public async Task ASecretChoiceFollowUpHappensOnlyForAPlayerWhoChoseTheOption()
    {
        const string json = """{ "spell": { "effects": [ { "secretlyChoose": [ "silence", "snitch" ], "who": "opponents" }, { "eachPlayer": [ { "damage": 4, "to": "you" } ], "who": "opponents", "onlyIf": { "playerChose": 0 } } ], "text": "Each opponent secretly chooses silence or snitch. Each opponent who chose silence is dealt 4 damage." } }""";
        // The opponent chose silence: dealt 4. Chose snitch: not dealt anything.
        Assert.Equal((20, 16), await RunSecretChoice(0, json));
        Assert.Equal((20, 20), await RunSecretChoice(1, json));
    }

    [Fact]
    public async Task ACreatureCopiesASpellForEachOtherCreatureItPaysForAndMakesNoCopyWhenNoneIsChosen()
    {
        async Task<Zone> HelperAfterZap(bool pick)
        {
            var s = new Scenario();
            NoAttacks(s);
            var beacon = s.Add(P0, Scripted(Creature("Beacon Hound", 2, 2),
                """
                { "abilities": [ { "trigger": "castSpell", "targetsSource": true, "filter": { "not": [ "creature" ], "singleTarget": true }, "effects": [ { "copyForEachOtherCreatureItCouldTarget": true, "payEach": 2 } ], "text": "Whenever you cast a noncreature spell that targets only this creature, you may choose any number of other creatures that spell could target and pay {2} for each of those creatures. If you do, for each of those creatures, copy that spell. The copy targets that creature." } ] }
                """));
            var helper = s.Add(P0, Creature("Helper", 1, 1));
            var zap = s.InHand(P0, Scripted(Instant("Zap"),
                """{ "spell": { "targets": [ "creature" ], "effects": [ { "damage": 1, "to": "target" } ], "text": "Zap deals 1 damage to target creature." } }"""));
            s.Lands(P0, 3);
            s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == zap) is { } cast ? cast : PassPriority.Instance;
            s.Attacker.Targets = (_, _) => new[] { Target.Of(beacon) };
            s.Attacker.Choose = (_, request) => pick
                ? request.Options.Where(c => c.Id == helper).Select(c => c.Id).ToList()
                : Array.Empty<CardId>();
            await s.RunUntilTurn();
            return s.Card(helper).Zone;
        }

        // The copy deals 1 damage to the 1/1 helper, so it dies only when the copy targets it.
        Assert.Equal(Zone.Graveyard, await HelperAfterZap(pick: true));
        Assert.Equal(Zone.Battlefield, await HelperAfterZap(pick: false));
    }

    [Fact]
    public async Task TheFirstTokensCreatedOnYourTurnAreCopiesOfAChosenCreatureAndTheSecondAreNormal()
    {
        var s = new Scenario();
        NoAttacks(s);
        s.Add(P0, Scripted(Creature("Bloom Keeper", 2, 2), """{ "firstTokensCopyChosenCreatureOnYourTurn": true }"""));
        var model = s.Add(P0, Creature("Grizzly Mass", 3, 3));
        var first = s.InHand(P0, Tokens("Thrall Call A"));
        var second = s.InHand(P0, Tokens("Thrall Call B"));
        s.Lands(P0, 2);
        s.Attacker.Act = (_, legal) =>
            legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == first) is { } a ? a
            : legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == second) is { } b ? b
            : PassPriority.Instance;
        s.Attacker.Choose = (_, request) => request.Options.Where(c => c.Id == model).Select(c => c.Id).ToList();
        await s.RunUntilTurn();
        var mine = s.Game.State.Battlefield.Select(s.Game.State.GetCard).Where(c => c.Controller == P0).ToList();
        // The first token is a copy of the chosen creature (and so is named like it); the second is the printed 1/1 Thrall.
        Assert.Equal(2, mine.Count(c => c.Name == "Grizzly Mass"));
        Assert.Equal(1, mine.Count(c => c.Name == "Thrall Token"));
    }

    [Fact]
    public async Task ASpellsSingleTargetCanBeChangedToAnotherCreatureByTheEffectsController()
    {
        var s = new Scenario();
        NoAttacks(s);
        var decoy = s.Add(P0, Creature("Decoy", 2, 2));
        var rival = s.Add(P1, Creature("Rival", 2, 2));
        s.Add(P0, Scripted(Creature("Redirector", 1, 1),
            """
            { "abilities": [ { "trigger": "anyPlayerCastsSpell", "filter": { "types": [ "instant", "sorcery" ], "singleTarget": true, "controller": "any" }, "when": { "not": "triggeredPlayerIsYou" }, "effects": [ { "chooseNewTargetsForOthers": true } ], "text": "Whenever an opponent casts an instant or sorcery spell that targets only one permanent, you may choose new targets for it." } ] }
            """));
        var smite = s.InHand(P1, Scripted(Instant("Smite Two"),
            """{ "spell": { "targets": [ "creature" ], "effects": [ { "damage": 2, "to": "target" } ], "text": "Smite Two deals 2 damage to target creature." } }"""));
        s.Lands(P1, 1);
        s.Defender.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == smite) is { } cast ? cast : PassPriority.Instance;
        s.Defender.Targets = (_, _) => new[] { Target.Of(decoy) };
        s.Attacker.Targets = (_, _) => new[] { Target.Of(rival) };
        await s.RunUntilTurn();
        // The spell was aimed at the decoy, then redirected to the rival, which it kills.
        Assert.Equal(Zone.Battlefield, s.Card(decoy).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(rival).Zone);
    }

    [Fact]
    public async Task AfterItResolvesItsControllerCantCastSpellsOnTheOpponentsTurnButCanOnTheirOwn()
    {
        var s = new Scenario();
        NoAttacks(s);
        s.Add(P0, Scripted(Creature("Quiet Sage", 1, 1),
            """{ "abilities": [ { "trigger": "endStep", "effects": [ { "youCantCastSpellsUntilYourNextTurn": true } ], "text": "At the beginning of your end step, you can't cast spells until your next turn." } ] }"""));
        var sip = s.InHand(P0, Scripted(Instant("Quick Sip"),
            """{ "spell": { "effects": [ { "gainLife": 1 } ], "text": "You gain 1 life." } }"""));
        s.Lands(P0, 2);
        bool castOnOpponentsTurn = false, castOnOwnTurn = false;
        s.Attacker.Act = (_, legal) =>
        {
            var offer = legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == sip);
            if (s.Game.State.TurnNumber == 2) castOnOpponentsTurn |= offer is not null;
            if (offer is not null && s.Game.State.TurnNumber == 3)
            {
                castOnOwnTurn = true;
                return offer;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(4);
        Assert.False(castOnOpponentsTurn);
        Assert.True(castOnOwnTurn);
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task OtherCreaturesOfTheSubtypeEnterWithUnleashAndCantBlockWithTheCounter()
    {
        var s = new Scenario();
        NoAttacks(s);
        s.Add(P0, Scripted(Creature("Tesak Hound", 3, 3), """{ "otherSubtypeHaveUnleash": "Dog" }"""));
        var pup = s.InHand(P0, Creature("Pup", 2, 2) with { Subtypes = new[] { "Dog" } });
        var cat = s.InHand(P0, Creature("Cat", 2, 2));
        s.Lands(P0, 2);
        s.Add(P1, Creature("Rival Raider", 2, 2));
        s.Attacker.Act = (_, legal) =>
        {
            if (legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == pup) is { } dog) return dog;
            if (legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == cat) is { } other) return other;
            return PassPriority.Instance;
        };
        s.Defender.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        await s.RunUntilTurn(3);
        // Unleash is a choice on entering: the Dog takes the counter, the Cat (not a Dog) gets no unleash choice and no counter.
        Assert.Equal(1, s.Card(pup).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(0, s.Card(cat).CounterCount(CounterKind.PlusOnePlusOne));
        // On the opponent's turn the Dog with the counter isn't offered as a blocker; the Cat is.
        Assert.NotNull(s.Attacker.LastBlockRequest);
        Assert.Contains(cat, s.Attacker.LastBlockRequest!.Blockers);
        Assert.DoesNotContain(pup, s.Attacker.LastBlockRequest!.Blockers);
    }

    [Fact]
    public async Task EvidenceCanBeCollectedInPlaceOfTheManaCostForSpellsWhileTheCardIsOut()
    {
        var s = new Scenario();
        NoAttacks(s);
        s.Add(P0, Scripted(Creature("Plot Watcher", 1, 1), """{ "spellsForEvidence": 10 }"""));
        var relicA = PutInGraveyard(s, P0, Creature("Old Relic", 1, 1) with { ManaCost = ManaCost.Parse("{4}{G}") });
        var relicB = PutInGraveyard(s, P0, Creature("Older Relic", 1, 1) with { ManaCost = ManaCost.Parse("{4}{G}") });
        var plan = s.InHand(P0, Scripted(new CardDefinition { Name = "Grand Plan", ManaCost = ManaCost.Parse("{3}{R}"), Types = CardType.Sorcery },
            """{ "spell": { "effects": [ { "gainLife": 2 } ], "text": "You gain 2 life." } }"""));
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == plan) is { } cast ? cast : PassPriority.Instance;
        // Collecting evidence takes every card in the graveyard: two cards of mana value 5 are 10.
        s.Attacker.Choose = (_, request) => request.Options.Select(c => c.Id).ToList();
        await s.RunUntilTurn();
        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(Zone.Exile, s.Card(relicA).Zone);
        Assert.Equal(Zone.Exile, s.Card(relicB).Zone);
    }

    [Fact]
    public async Task ACreatureThatMayNotUntapAsksAndStaysTappedWhenTheControllerSaysNo()
    {
        var s = new Scenario();
        NoAttacks(s);
        var totem = s.Add(P0, Scripted(Creature("Stubborn Totem", 1, 1), """{ "mayNotUntap": true }"""));
        s.Card(totem).Tapped = true;
        bool asked = false;
        s.Attacker.YesNo = (_, request) =>
        {
            asked |= request.Card == totem;
            return false;
        };
        await s.RunUntilTurn(3);
        Assert.True(asked);
        Assert.True(s.Card(totem).Tapped);
    }

    [Fact]
    public async Task ACreatureThatMayNotUntapUntapsWhenTheControllerSaysYes()
    {
        var s = new Scenario();
        NoAttacks(s);
        var totem = s.Add(P0, Scripted(Creature("Stubborn Totem", 1, 1), """{ "mayNotUntap": true }"""));
        s.Card(totem).Tapped = true;
        s.Attacker.YesNo = (_, _) => true;
        await s.RunUntilTurn(2);
        Assert.False(s.Card(totem).Tapped);
    }

    /// <summary>Runs until the turn after player 0's draw from an emptied library, with or without an enchantment that wins instead.</summary>
    private static async Task<Scenario> DrawFromEmptyLibrary(bool withOath)
    {
        var s = new Scenario();
        NoAttacks(s);
        if (withOath) s.Add(P0, Scripted(Enchantment("Endless Oath"), """{ "winInsteadOfEmptyLibraryDraw": true }"""));
        bool emptied = false;
        s.Attacker.Act = (_, _) =>
        {
            // Hands are drawn as the game starts, so the library is emptied from the first action.
            if (!emptied)
            {
                emptied = true;
                s.Game.State.GetPlayer(P0).Library.Clear();
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(5);
        return s;
    }

    [Fact]
    public async Task ADrawFromAnEmptyLibraryWinsForTheControllerOfTheEnchantment()
    {
        var s = await DrawFromEmptyLibrary(withOath: true);
        Assert.Equal((PlayerId?)P0, s.Game.State.Winner);
        Assert.True(s.Game.State.GetPlayer(P1).HasLost);
        Assert.False(s.Game.State.GetPlayer(P0).HasLost);
    }

    [Fact]
    public async Task WithoutTheEnchantmentADrawFromAnEmptyLibraryLoses()
    {
        var s = await DrawFromEmptyLibrary(withOath: false);
        Assert.True(s.Game.State.GetPlayer(P0).HasLost);
        Assert.Equal((PlayerId?)P1, s.Game.State.Winner);
    }

    /// <summary>Casts a spell that shuffles every hand into its library and draws as many cards; P0 keeps three cards, P1 one.</summary>
    private static async Task<(int Hand0, int Hand1, int Life0, int Life1)> RedrawEveryHand(string spellJson)
    {
        var s = new Scenario();
        NoAttacks(s);
        var swap = s.InHand(P0, Scripted(Sorcery("Redraw Hands"), spellJson));
        s.Lands(P0, 1);
        bool trimmed = false;
        (int, int, int, int)? after = null;
        s.Attacker.Act = (_, legal) =>
        {
            if (!trimmed)
            {
                trimmed = true;
                TrimHand(s, P0, 3, swap);
                TrimHand(s, P1, 1, default);
            }
            if (after is null && s.Card(swap).Zone == Zone.Graveyard)
            {
                after = (s.Game.State.GetPlayer(P0).Hand.Count, s.Game.State.GetPlayer(P1).Hand.Count,
                    s.Game.State.GetPlayer(P0).Life, s.Game.State.GetPlayer(P1).Life);
            }
            return legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == swap) is { } cast ? cast : PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.NotNull(after);
        return after!.Value;
    }

    [Fact]
    public async Task EachPlayersHandIsShuffledIntoTheLibraryAndTheyDrawThatMany()
    {
        var (hand0, hand1, _, _) = await RedrawEveryHand("""{ "spell": { "effects": [ { "shuffleHandIntoLibrary": "everyone", "drawThatMany": true } ], "text": "Each player shuffles the cards from their hand into their library, then draws that many cards." } }""");
        Assert.Equal(3, hand0);
        Assert.Equal(1, hand1);
    }

    [Fact]
    public async Task ThePlayersDamagedByAnEveryoneRedrawIsTheOneWhoDrewTheCards()
    {
        var (_, _, life0, life1) = await RedrawEveryHand(
            """{ "spell": { "effects": [ { "shuffleHandIntoLibrary": "everyone", "drawThatMany": true }, { "damage": "affectedCardsDrawnThisTurn", "to": "opponents" } ], "text": "Each player shuffles the cards from their hand into their library, then draws that many cards. Then this deals damage to each opponent equal to the number of cards that player has drawn this turn." } }""");
        // The opponent drew one card this turn (their one-card hand), so one damage; the caster drew three and is not hurt.
        Assert.Equal(19, life1);
        Assert.Equal(20, life0);
    }

    [Fact]
    public async Task AFlashEnchantmentCastInItsControllersMainPhaseIsNotSacrificedAtCleanup()
    {
        var s = new Scenario();
        NoAttacks(s);
        var oath = s.InHand(P0, Scripted(Enchantment("Dusk Oath"), """{ "flashExtraCost": "{0}", "sacrificeAtCleanupIfFlashed": true }"""));
        s.Lands(P0, 1);
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == oath) is { } cast && s.Game.State.Step == Step.PrecombatMain
            ? cast
            : PassPriority.Instance;
        await s.RunUntilTurn(2);
        Assert.Equal(Zone.Battlefield, s.Card(oath).Zone);
    }

    [Fact]
    public async Task AFlashEnchantmentCastDuringTheUpkeepIsSacrificedAtCleanup()
    {
        var s = new Scenario();
        NoAttacks(s);
        var oath = s.InHand(P0, Scripted(Enchantment("Dusk Oath"), """{ "flashExtraCost": "{0}", "sacrificeAtCleanupIfFlashed": true }"""));
        s.Lands(P0, 1);
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == oath) is { } cast && s.Game.State.Step == Step.Upkeep
            ? cast
            : PassPriority.Instance;
        await s.RunUntilTurn(2);
        Assert.Equal(Zone.Graveyard, s.Card(oath).Zone);
    }
}
