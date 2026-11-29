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

/// <summary>Story mechanics, second set: cost reductions, filters, copies, mana, exile play, choices and become effects. The cards are invented.</summary>
public class StoryMechanicsTestsB
{
    private static int _next;

    /// <summary>A card from invented oracle data and a script, built through the card factory like an import.</summary>
    private static CardDefinition Scripted(string name, string typeLine, string manaCost, string script, string oracle = "", string? power = null, string? toughness = null)
    {
        var fields = new Dictionary<string, object?>
        {
            ["oracle_id"] = $"story-b-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = manaCost,
            ["type_line"] = typeLine, ["oracle_text"] = oracle,
        };
        if (power is not null) { fields["power"] = power; fields["toughness"] = toughness; }
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(fields)))).First();
        var parsed = CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    private static Scenario Casting()
    {
        var s = new Scenario();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().Cast<PlayerAction>().FirstOrDefault() ?? PassPriority.Instance;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        return s;
    }

    /// <summary>Player 0 activates the first ability of the named permanent as soon as it can, and never attacks. The result says whether it did.</summary>
    private static Func<bool> ActivateFirst(Scenario s, string name)
    {
        bool done = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!done && legal.OfType<ActivateAbility>().FirstOrDefault(a => s.Card(a.Source).Name == name) is { } ability) { done = true; return ability; }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        return () => done;
    }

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

    [Fact]
    public async Task ASpellCostReductionReadsTheLifeLostWhenItResolves()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var toll = s.InHand(P0, Scripted("Grim Toll", "Sorcery", "{0}", """{ "spell": { "effects": [ { "loseLife": 2 } ] } }"""));
        var shade = s.InHand(P0, Scripted("Cost Shade", "Sorcery", "{0}", """{ "spell": { "effects": [ { "spellsCostLessThisTurn": { "filter": { "colors": ["R"] }, "amount": "lifeLost" } } ] } }"""));
        var late = s.InHand(P0, Scripted("Late Toll", "Sorcery", "{0}", """{ "spell": { "effects": [ { "loseLife": 1 } ] } }"""));
        var rite = s.InHand(P0, Scripted("Ember Rite", "Sorcery", "{2}{R}", """{ "spell": { "effects": [ { "gainLife": 1 } ] } }"""));
        var vow = s.InHand(P0, Scripted("Ember Vow", "Sorcery", "{3}{R}", """{ "spell": { "effects": [ { "gainLife": 1 } ] } }"""));
        bool riteCastable = false, vowCastable = false;
        s.Attacker.Act = (_, legal) =>
        {
            // Each spell is cast once the previous one has resolved (it is in the graveyard), so the amount is read on resolution.
            CastSpell? Offer(CardId card) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == card);
            if (s.Card(toll).Zone == Zone.Hand && Offer(toll) is { } first) return first;
            if (s.Card(toll).Zone == Zone.Graveyard && s.Card(shade).Zone == Zone.Hand && Offer(shade) is { } second) return second;
            if (s.Card(shade).Zone == Zone.Graveyard && s.Card(late).Zone == Zone.Hand && Offer(late) is { } third) return third;
            if (s.Card(late).Zone == Zone.Graveyard)
            {
                riteCastable |= Offer(rite) is not null; // offered on the priority windows of the main phase only
                vowCastable |= Offer(vow) is not null;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.True(riteCastable); // {2}{R} less 2 is {R}: castable with one land
        Assert.False(vowCastable); // the reduction stayed 2 after a third life loss, so {3}{R} needs two mana
    }

    private static async Task<(bool Offered, int Life)> ActivateSignalHound(int lands)
    {
        var s = new Scenario();
        s.Lands(P0, lands);
        s.Add(P0, Scripted("Iron Warden", "Creature — Giant", "{0}", """{ "abilities": [ { "abilityCost": { "sources": { "types": ["creature"] }, "amount": { "power": "self" }, "leavesOneMana": true } } ] }""", "", "5", "5"));
        s.Add(P0, Scripted("Signal Hound", "Creature — Hound", "{0}", """{ "abilities": [ { "cost": "{3}", "effects": [ { "gainLife": 1 } ] } ] }""", "", "2", "2"));
        var offered = ActivateFirst(s, "Signal Hound");
        await s.RunUntilTurn();
        return (offered(), s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task AnAbilityOfAnotherCreatureCostsOneManaWhenTheReducerHasPowerFive()
    {
        var paid = await ActivateSignalHound(1);
        Assert.True(paid.Offered); // {3} less 5 is still {1}: one land pays it
        Assert.Equal(21, paid.Life);

        var unpaid = await ActivateSignalHound(0);
        Assert.False(unpaid.Offered); // it can't go below one mana
        Assert.Equal(20, unpaid.Life);
    }

    [Fact]
    public async Task ACreatureSharingATokensNameCannotBeTargeted()
    {
        var legal = new List<string>();
        var s = Casting();
        s.Lands(P0, 1);
        s.Add(P0, Creature("Wisp", 1, 1) with { IsToken = true });
        s.Add(P1, Creature("Wisp", 2, 2));
        s.Add(P1, Creature("Bear", 2, 2));
        s.InHand(P0, Scripted("Pinprick", "Sorcery", "{1}", """{ "spell": { "targets": [{ "kind": "creature", "controller": "opponent", "filter": { "notNamedLikeYourTokens": true } }], "effects": [ { "damage": 1, "to": "target" } ] } }"""));
        s.Attacker.Targets = (view, request) =>
        {
            legal.AddRange(request.LegalAt(0).Where(t => t.Card is not null).Select(t => s.Card(t.Card!.Value).Name));
            return TestController.FirstAllowed(view, request);
        };
        await s.RunUntilTurn();
        Assert.Contains("Bear", legal);
        Assert.DoesNotContain("Wisp", legal);
    }

    private static async Task<int> LifeGainedAfterCopy(bool aura)
    {
        var s = Casting();
        s.Lands(P0, 1);
        s.Add(P0, aura
            ? new CardDefinition { Name = "Glade Charm", Types = CardType.Enchantment, Subtypes = new[] { "Aura" } }
            : Creature("Bear", 2, 2));
        var target = aura ? "enchantment" : "creature";
        s.InHand(P0, Scripted("Mirror Pulse", "Sorcery", "{1}", $$"""{ "spell": { "targets": ["{{target}}"], "effects": [ { "copy": "target" }, { "if": { "createdHas": { "subtype": "Aura" } }, "then": [ { "gainLife": 3 } ], "else": [ { "gainLife": 1 } ] } ] } }"""));
        int before = s.Game.State.GetPlayer(P0).Life;
        await s.RunUntilTurn();
        return s.Game.State.GetPlayer(P0).Life - before;
    }

    [Fact]
    public async Task ACopyCountsAsAuraOnlyWhenTheCopiedPermanentWasOne()
    {
        Assert.Equal(3, await LifeGainedAfterCopy(aura: true));
        Assert.Equal(1, await LifeGainedAfterCopy(aura: false));
    }

    /// <summary>Whether a green spell is cast (and resolves) with the single land on the battlefield and the mana lens in play.</summary>
    private static async Task<bool> GreenSpellIsCast(CardDefinition land, string cost)
    {
        var s = Casting();
        s.Add(P0, Scripted("Verdant Lens", "Enchantment", "{0}", """{ "tripleManaFromBasicLands": true }"""));
        s.Add(P0, land);
        var spell = s.InHand(P0, Scripted("Green Rite", "Sorcery", cost, """{ "spell": { "effects": [ { "gainLife": 1 } ] } }"""));
        await s.RunUntilTurn();
        return s.Card(spell).Zone == Zone.Graveyard;
    }

    [Fact]
    public async Task ABasicForestTapsForThreeButANonbasicLandForOne()
    {
        var mire = new CardDefinition { Name = "Glade Mire", Types = CardType.Land, TapForMana = new[] { ManaType.Green } };
        Assert.True(await GreenSpellIsCast(GenericCards.Forest, "{G}{G}{G}")); // three green from one Forest
        Assert.False(await GreenSpellIsCast(mire, "{G}{G}")); // one green from the nonbasic land
    }

    private static async Task<(int Drawn, Zone Creature)> DrawWhenACreatureEnters(bool fromExile)
    {
        var s = Casting();
        s.Lands(P0, 1);
        s.Add(P0, Scripted("Watch Post", "Enchantment", "{0}", """{ "abilities": [ { "trigger": "creatureEnters", "batched": true, "oncePerTurn": true, "filter": { "types": ["creature"], "controller": "any", "token": false, "enteredOrCastFromExile": true }, "effects": [ { "draw": 1 } ] } ] }"""));
        CardId creature;
        if (fromExile)
        {
            creature = s.InHand(P0, Creature("Lost Bear", 2, 2));
            var player = s.Game.State.GetPlayer(P0);
            player.Hand.Remove(creature);
            player.Exile.Add(creature);
            s.Card(creature).Zone = Zone.Exile;
            s.InHand(P0, Scripted("Call Back", "Sorcery", "{1}", """{ "spell": { "targets": ["exiledCard:you"], "effects": [ { "reanimate": "target" } ] } }"""));
        }
        else
        {
            creature = s.InHand(P0, Creature("Hand Bear", 2, 2));
        }
        int? library = null;
        var act = s.Attacker.Act;
        s.Attacker.Act = (view, legal) =>
        {
            library ??= s.Game.State.GetPlayer(P0).Library.Count;
            return act(view, legal);
        };
        await s.RunUntilTurn();
        return (library!.Value - s.Game.State.GetPlayer(P0).Library.Count, s.Card(creature).Zone);
    }

    [Fact]
    public async Task ACreatureFromExileDrawsButOneFromHandDoesNot()
    {
        var fromExile = await DrawWhenACreatureEnters(fromExile: true);
        Assert.Equal(Zone.Battlefield, fromExile.Creature);
        Assert.Equal(1, fromExile.Drawn);

        var fromHand = await DrawWhenACreatureEnters(fromExile: false);
        Assert.Equal(Zone.Battlefield, fromHand.Creature);
        Assert.Equal(0, fromHand.Drawn);
    }

    [Fact]
    public async Task ASpellOfTheChosenManaValueByAnOpponentTriggers()
    {
        var s = Casting();
        s.Lands(P0, 1);
        s.Lands(P1, 3);
        s.Attacker.Number = (_, _) => 2;
        s.InHand(P0, Scripted("Tally Stone", "Artifact", "{1}", """{ "chooseOnEnter": "number", "numberRange": [1, 10], "abilities": [ { "trigger": "opponentCastsSpell", "filter": { "manaValuePowerOrToughnessIsChosenNumber": true }, "effects": [ { "gainLife": 3 } ] } ] }"""));
        s.InHand(P1, Scripted("Tin Mote", "Sorcery", "{R}", """{ "spell": { "effects": [ { "gainLife": 1 } ] } }"""));
        s.InHand(P1, Scripted("Tin Note", "Sorcery", "{1}{R}", """{ "spell": { "effects": [ { "gainLife": 1 } ] } }"""));
        await s.RunUntilTurn(3);
        Assert.Equal(23, s.Game.State.GetPlayer(P0).Life); // only the mana value 2 spell, not the mana value 1 one
    }

    [Fact]
    public async Task PayingLifeExilesTheTopOfTheLibraryInstead()
    {
        var s = new Scenario();
        s.Add(P0, Scripted("Grave Tithe", "Creature — Spirit", "{1}", """{ "payLifeExilesLibraryInstead": true, "abilities": [ { "cost": "life:2", "effects": [ { "gainLife": 1 } ] } ] }""", "", "2", "2"));
        int life = s.Game.State.GetPlayer(P0).Life;
        int? library = null;
        var offered = ActivateFirst(s, "Grave Tithe");
        var act = s.Attacker.Act;
        s.Attacker.Act = (view, legal) =>
        {
            library ??= s.Game.State.GetPlayer(P0).Library.Count;
            return act(view, legal);
        };
        await s.RunUntilTurn();
        var player = s.Game.State.GetPlayer(P0);
        Assert.True(offered());
        Assert.Equal(life + 1, player.Life); // no life paid, the ability gains 1
        Assert.Equal(2, player.Exile.Count);
        Assert.Equal(library!.Value - 2, player.Library.Count);
    }

    [Fact]
    public async Task ACreatureGreenAbilityCanBePaidWithAMountain()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P0, Scripted("Verdant Idol", "Creature — Elemental", "{0}", """{ "anyColorForYourCreatureAbilities": true, "abilities": [ { "cost": "{G}", "effects": [ { "gainLife": 1 } ] } ] }""", "", "1", "1"));
        int life = s.Game.State.GetPlayer(P0).Life;
        var offered = ActivateFirst(s, "Verdant Idol");
        await s.RunUntilTurn();
        Assert.True(offered());
        Assert.Equal(life + 1, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task OnlyOneInstantCanBeCastFromTheTopOfTheLibraryEachTurn()
    {
        var s = Casting();
        s.Lands(P0, 2);
        s.Add(P0, Scripted("Sight Lens", "Enchantment", "{0}", """{ "playFromLibraryTop": { "anyOf": [ { "types": ["instant"] }, { "types": ["sorcery"] } ] }, "playFromLibraryTopOncePerTurn": true }"""));
        var first = s.Game.SetupInLibrary(P0, Scripted("Quick Spark", "Instant", "{1}", """{ "spell": { "effects": [ { "gainLife": 1 } ] } }"""));
        var second = s.Game.SetupInLibrary(P0, Scripted("Quick Flare", "Instant", "{1}", """{ "spell": { "effects": [ { "gainLife": 1 } ] } }"""));
        bool stacked = false, castFirst = false, offeredSecond = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!stacked) { stacked = true; s.Restack(P0, first, second); }
            if (!castFirst && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == first) is { } cast) { castFirst = true; return cast; }
            offeredSecond |= castFirst && legal.OfType<CastSpell>().Any(c => c.Card == second); // only once the first has been cast from the top
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.True(castFirst);
        Assert.False(offeredSecond);
        Assert.Equal(Zone.Graveyard, s.Card(first).Zone);
        Assert.Equal(Zone.Library, s.Card(second).Zone);
    }

    [Fact]
    public async Task TheOwnerOfAnExiledCardMayCastItLater()
    {
        var s = Casting();
        s.Lands(P0, 1);
        s.Lands(P1, 1);
        var bear = s.Add(P1, Creature("Bear", 2, 2));
        s.InHand(P0, Scripted("Seize Thread", "Instant", "{1}", """{ "spell": { "targets": ["creature"], "effects": [ { "exile": "target", "ownerMayPlay": true } ] } }"""));
        await s.RunUntilTurn(3);
        Assert.Equal(Zone.Battlefield, s.Card(bear).Zone); // cast from exile by its owner on their turn
    }

    [Fact]
    public async Task ThePlayerMayExileSeveralCreatureCardsAtOnce()
    {
        var s = Casting();
        var one = PutInGraveyard(s, P0, Creature("Old Bear", 2, 2));
        var two = PutInGraveyard(s, P0, Creature("Old Wolf", 2, 2));
        PutInGraveyard(s, P0, Creature("Old Ox", 3, 3));
        s.Attacker.Choose = (_, request) => request.Options.Take(2).Select(c => c.Id).ToList();
        s.InHand(P0, Scripted("Purge Ritual", "Sorcery", "{0}", """{ "spell": { "effects": [ { "exileFromGraveyardChosen": { "types": ["creature"] }, "anyNumber": true }, { "gainLife": { "exiled": {} } } ] } }"""));
        int life = s.Game.State.GetPlayer(P0).Life;
        await s.RunUntilTurn();
        var player = s.Game.State.GetPlayer(P0);
        Assert.Equal(2, player.Exile.Count);
        Assert.Equal(life + 2, player.Life); // one life for each card exiled
        Assert.Equal(Zone.Exile, s.Card(one).Zone);
        Assert.Equal(Zone.Exile, s.Card(two).Zone);
    }

    [Fact]
    public async Task AFoundCardGoesToHandWhenNoAdditionalCostWasPaid()
    {
        var s = Casting();
        s.Lands(P0, 1);
        var relic = s.Game.SetupInLibrary(P0, Creature("Hidden Relic", 1, 1) with { ManaCost = ManaCost.Parse("{2}") });
        s.Attacker.Choose = (_, request) => new[] { request.Options.First(c => c.Name == "Hidden Relic").Id };
        s.InHand(P0, Scripted("Seek Thread", "Sorcery", "{1}", """{ "spell": { "effects": [ { "search": {}, "count": 1, "to": "exile", "faceDown": true }, { "castFoundFreeElseToHand": { "maxManaValue": 4 }, "castIf": "additionalCostPaid" } ] } }"""));
        await s.RunUntilTurn();
        // Cleanup may discard it later (a full hand), so the move itself is checked.
        Assert.Contains(s.Game.Log, e => e is CardMoved m && m.Card == relic && m.To == Zone.Hand);
    }

    [Fact]
    public async Task ADelayedEffectAtTheNextCombatUsesTheChosenCreatures()
    {
        var s = Casting();
        s.Lands(P0, 1);
        var bear = s.Add(P0, Creature("Ember Bear", 3, 3));
        var wolf = s.Add(P1, Creature("Wolf", 2, 2));
        s.InHand(P0, Scripted("Pounce Plan", "Sorcery", "{1}", """{ "spell": { "effects": [ { "atNextCombatThisTurn": true, "targets": ["creature:you", { "kind": "creature", "controller": "opponent", "optional": true }], "effects": [ { "bite": "target", "to": "target2" } ] } ] } }"""));
        s.Attacker.Targets = (_, _) => new[] { Abilities.Target.Of(bear), Abilities.Target.Of(wolf) };
        await s.RunUntilTurn();
        Assert.Equal(Zone.Graveyard, s.Card(wolf).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(bear).Zone);
    }

    private static async Task<int> PlayerLifeLostToSparkLance(bool atCreature)
    {
        var s = Casting();
        s.Lands(P0, 1);
        s.Add(P0, Scripted("Ember Sentinel", "Enchantment", "{0}", """{ "abilities": [ { "trigger": "yourSpellDamagesItsOnlyCreatureTarget", "effects": [ { "damage": "triggerAmount", "to": "opponents" } ] } ] }"""));
        var wolf = s.Add(P1, Creature("Wolf", 2, 2));
        s.InHand(P0, Scripted("Spark Lance", "Instant", "{R}", """{ "spell": { "targets": ["any"], "effects": [ { "damage": 3, "to": "target" } ] } }"""));
        var aim = atCreature ? Abilities.Target.Of(wolf) : Abilities.Target.Of(P1);
        s.Attacker.Targets = (_, _) => new[] { aim };
        int before = s.Game.State.GetPlayer(P1).Life;
        await s.RunUntilTurn();
        return before - s.Game.State.GetPlayer(P1).Life;
    }

    [Fact]
    public async Task ASpellAimedAtOneCreatureMakesEachOpponentLoseItsDamage()
    {
        Assert.Equal(3, await PlayerLifeLostToSparkLance(atCreature: true)); // the trigger deals 3 to the opponent
        Assert.Equal(3, await PlayerLifeLostToSparkLance(atCreature: false)); // only the spell itself, aimed at the player
    }

    [Fact]
    public async Task AnActivatedAbilityBecomesAnEquipmentThatLostItsAbilities()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var idol = s.Add(P0, Scripted("Glint Idol", "Artifact", "{0}", """{ "abilities": [ { "cost": "{1}", "effects": [ { "become": "self", "permanent": true, "setName": "Bright Relic", "addSupertypes": ["legendary"], "addSubtypes": ["Equipment"], "loseAbilities": true, "abilities": [ { "static": { "affects": "equipped", "pump": [3, 3] }, "text": "Equipped creature gets +3/+3." } ] } ] } ] }"""));
        var offered = ActivateFirst(s, "Glint Idol");
        await s.RunUntilTurn();
        var card = s.Card(idol);
        Assert.True(offered());
        Assert.Equal("Bright Relic", card.Name);
        Assert.True((card.Supertypes & Supertype.Legendary) != 0);
        Assert.True(card.HasSubtype("Equipment"));
        Assert.True(card.LostAllAbilities);
    }

    [Fact]
    public async Task ACreatureBecomesACopyOfACreatureCardInYourGraveyardWithFlying()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var hound = PutInGraveyard(s, P0, Creature("Ember Hound", 3, 3));
        var frog = s.Add(P0, Scripted("Mirror Frog", "Creature — Frog", "{1}", """{ "abilities": [ { "cost": "{1}", "targets": [{ "kind": "graveyardCard", "controller": "you", "filter": { "types": ["creature"] } }], "effects": [ { "becomeCopy": "self", "target": "target", "ofGraveyardCard": true, "lasting": true, "keywords": ["Flying"], "keepThisAbility": true } ] } ] }""", "", "1", "1"));
        var offered = ActivateFirst(s, "Mirror Frog");
        await s.RunUntilTurn();
        var card = s.Card(frog);
        Assert.True(offered());
        Assert.Equal("Ember Hound", card.Name);
        Assert.Equal(3, card.Power);
        Assert.True(card.Has(Keyword.Flying));
        Assert.Equal(Zone.Graveyard, s.Card(hound).Zone);
    }
}
