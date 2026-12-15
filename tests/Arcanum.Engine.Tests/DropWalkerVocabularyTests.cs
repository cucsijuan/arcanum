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
/// Vocabulary for walker-era cards: an opponent's permanent that stops its controller's opponents from searching libraries,
/// stops them from making the controller discard or sacrifice (the controller's own discards still happen), a planeswalker that
/// has the loyalty abilities of the other walkers on the battlefield, an exile of a card from hand or a permanent chosen by the
/// opponent, a loss unless the opponent controls a legendary creature or a walker, a card name chosen for the top four cards of the
/// library, a noncombat damage shield for the other permanents of its controller (combat damage still gets through), and an equip
/// cost reduction that applies only on the controller's own turn.
/// </summary>
public class DropWalkerVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"drop-walker-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

    // ------------------------------------------------------------------ an opponent's permanent that stops searches

    [Fact]
    public async Task AnOpponentsPermanentThatStopsSearchesMakesASearchFindNothingButTheShuffleStillHappens()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P1, Make("Quiet Warden", "Artifact", "{3}", null, "Spells and abilities your opponents control can't cause their controller to search their library.",
            """{ "opponentsCantMakeThemSearch": true, "abilities": [] }"""));
        var search = s.InHand(P0, Make("Seek the Grove", "Sorcery", "{1}", null, "Search your library for a land card, put it into your hand, then shuffle.",
            """{ "spell": { "effects": [{ "search": { "types": ["land"] }, "to": "hand" }, { "shuffle": "you" }], "text": "Search your library for a land card, put it into your hand, then shuffle." } }"""));
        int libraryBefore = -1, logBefore = 0;
        s.Attacker.Act = (_, legal) =>
        {
            if (libraryBefore >= 0 || Cast(search)(legal) is not { } cast) return PassPriority.Instance;
            libraryBefore = s.Game.State.GetPlayer(P0).Library.Count;
            logBefore = s.Game.Log.Count;
            return cast;
        };
        await s.RunUntilTurn();

        Assert.Equal(libraryBefore, s.Game.State.GetPlayer(P0).Library.Count); // nothing was found
        Assert.DoesNotContain(s.Game.Log.Skip(logBefore), e => e is CardMoved { From: Zone.Library, To: Zone.Hand });
        Assert.Contains(s.Game.Log.Skip(logBefore), e => e is ChoiceMade m && m.Choice.EndsWith("can't search libraries"));
        Assert.Contains(s.Game.Log.Skip(logBefore), e => e is LibraryShuffled { Player.Value: 0 }); // the "then shuffle" still happens
    }

    [Fact]
    public async Task AnOpponentsSearchBanPermanentDoesNotStopItsOwnControllersSearch()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P0, Make("Quiet Warden", "Artifact", "{3}", null, "Spells and abilities your opponents control can't cause their controller to search their library.",
            """{ "opponentsCantMakeThemSearch": true, "abilities": [] }"""));
        var search = s.InHand(P0, Make("Seek the Grove", "Sorcery", "{1}", null, "Search your library for a land card, put it into your hand, then shuffle.",
            """{ "spell": { "effects": [{ "search": { "types": ["land"] }, "to": "hand" }, { "shuffle": "you" }], "text": "Search your library for a land card, put it into your hand, then shuffle." } }"""));
        s.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(o => o.Id).ToList(); // the land found
        int libraryBefore = -1;
        s.Attacker.Act = (_, legal) =>
        {
            if (libraryBefore >= 0 || Cast(search)(legal) is not { } cast) return PassPriority.Instance;
            libraryBefore = s.Game.State.GetPlayer(P0).Library.Count;
            return cast;
        };
        await s.RunUntilTurn();

        Assert.Equal(libraryBefore - 1, s.Game.State.GetPlayer(P0).Library.Count); // the land was found
        Assert.Contains(s.Game.Log, e => e is CardMoved { From: Zone.Library, To: Zone.Hand });
    }

    // ------------------------------------------------------------------ an opponent's permanent that stops discards and sacrifices

    [Fact]
    public async Task AnOpponentsDiscardShieldStopsAnOpponentsSpellMakingThePlayerDiscard()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P1, Make("Hollow Ward", "Artifact", "{2}", null, "Spells and abilities your opponents control can't cause you to discard cards or sacrifice permanents.",
            """{ "opponentsCantMakeYouDiscardOrSacrifice": true, "abilities": [] }"""));
        var spell = s.InHand(P0, Make("Ruin Note", "Sorcery", "{R}", null, "Target player discards a card.",
            """{ "spell": { "targets": ["player"], "effects": [{ "discard": 1, "who": "target" }], "text": "Target player discards a card." } }"""));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        int handBefore = -1;
        s.Attacker.Act = (_, legal) =>
        {
            if (handBefore >= 0 || Cast(spell)(legal) is not { } cast) return PassPriority.Instance;
            handBefore = s.Game.State.GetPlayer(P1).Hand.Count;
            return cast;
        };
        await s.RunUntilTurn();

        Assert.True(handBefore > 0);
        Assert.Equal(handBefore, s.Game.State.GetPlayer(P1).Hand.Count); // nothing was discarded
    }

    [Fact]
    public async Task AnOpponentsSacrificeShieldStopsAnOpponentsSpellMakingThePlayerSacrifice()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P1, Make("Hollow Ward", "Artifact", "{2}", null, "Spells and abilities your opponents control can't cause you to discard cards or sacrifice permanents.",
            """{ "opponentsCantMakeYouDiscardOrSacrifice": true, "abilities": [] }"""));
        var bear = s.Add(P1, Creature("Test Bear", 2, 2));
        var spell = s.InHand(P0, Make("Gravity Vote", "Sorcery", "{R}", null, "Each opponent sacrifices a creature.",
            """{ "spell": { "effects": [{ "sacrifice": 1, "filter": { "types": ["creature"] }, "who": "opponents" }], "text": "Each opponent sacrifices a creature." } }"""));
        s.Attacker.Act = (_, legal) => Cast(spell)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(bear).Zone); // the creature stays
    }

    [Fact]
    public async Task AControllersOwnSpellStillMakesTheControllerDiscard()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P0, Make("Hollow Ward", "Artifact", "{2}", null, "Spells and abilities your opponents control can't cause you to discard cards or sacrifice permanents.",
            """{ "opponentsCantMakeYouDiscardOrSacrifice": true, "abilities": [] }"""));
        var spell = s.InHand(P0, Make("Mind Note", "Sorcery", "{R}", null, "Discard a card.",
            """{ "spell": { "effects": [{ "discard": 1, "who": "you" }], "text": "Discard a card." } }"""));
        int handBefore = -1;
        s.Attacker.Act = (_, legal) =>
        {
            if (handBefore >= 0 || Cast(spell)(legal) is not { } cast) return PassPriority.Instance;
            handBefore = s.Game.State.GetPlayer(P0).Hand.Count;
            return cast;
        };
        await s.RunUntilTurn();

        Assert.Equal(handBefore - 2, s.Game.State.GetPlayer(P0).Hand.Count); // the spell left the hand, then one card was discarded
    }

    // ------------------------------------------------------------------ a planeswalker with the loyalty abilities of the other walkers

    [Fact]
    public async Task APlaneswalkerUsesTheLoyaltyAbilityOfAnotherWalkerOnTheBattlefield()
    {
        var s = new Scenario();
        var borrower = s.Add(P0, Make("Lent Sage", "Legendary Planeswalker — Sage", "{2}{U}", null,
            "Lent Sage has all loyalty abilities of all other planeswalkers on the battlefield.\n+1: Draw a card.",
            """{ "abilities": [{ "static": { "affects": "self", "otherPlaneswalkersLoyaltyAbilities": true }, "text": "Has all loyalty abilities of all other planeswalkers on the battlefield." }, { "cost": "+1", "effects": [{ "draw": 1 }], "text": "+1: Draw a card." }] }"""));
        s.Card(borrower).Counters[CounterKind.Loyalty] = 4;
        var lender = s.Add(P1, Make("Far Oracle", "Legendary Planeswalker — Oracle", "{3}{W}", null, "−1: You gain 5 life.",
            """{ "abilities": [{ "cost": "-1", "effects": [{ "gainLife": 5 }], "text": "−1: You gain 5 life." }] }"""));
        s.Card(lender).Counters[CounterKind.Loyalty] = 3; // (a walker with no loyalty would die at once)
        int lenderLoyalty = s.Card(lender).CounterCount(CounterKind.Loyalty);
        int lifeBefore = -1;
        s.Attacker.Act = (_, legal) =>
        {
            if (lifeBefore >= 0) return PassPriority.Instance;
            // The borrowed ability comes after the walker's own abilities in its list, so it's the last activation offered.
            if (legal.OfType<ActivateAbility>().Where(a => a.Source == borrower).OrderByDescending(a => a.Index).FirstOrDefault() is not { } borrowed) return PassPriority.Instance;
            lifeBefore = Life(s, P0);
            return borrowed;
        };
        await s.RunUntilTurn();

        Assert.Equal(lifeBefore + 5, Life(s, P0)); // the -1 gained 5 life for its activator
        Assert.Equal(3, s.Card(borrower).CounterCount(CounterKind.Loyalty)); // 4 - 1
        Assert.Equal(lenderLoyalty, s.Card(lender).CounterCount(CounterKind.Loyalty)); // the other walker is untouched
    }

    // ------------------------------------------------------------------ exiling a card from hand or a permanent the opponent chooses

    [Fact]
    public async Task AnExileHandCardOrPermanentSpellExilesOneOfTheOpponentsChoices()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var permanent = s.Add(P1, GenericCards.Mountain);
        var handCard = s.InHand(P1, GenericCards.Forest);
        var spell = s.InHand(P0, Make("Sable Purge", "Sorcery", "{1}", null, "Each opponent exiles a card from their hand or a permanent they control.",
            """{ "spell": { "effects": [{ "exileHandCardOrPermanent": "opponents" }], "text": "Each opponent exiles a card from their hand or a permanent they control." } }"""));
        s.Defender.Choose = (_, _) => new[] { permanent }; // the opponent exiles the permanent
        s.Attacker.Act = (_, legal) => Cast(spell)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(permanent).Zone);
        Assert.Equal(Zone.Hand, s.Card(handCard).Zone); // the card in hand stayed
        Assert.Equal(1, new[] { permanent, handCard }.Count(id => s.Card(id).Zone == Zone.Exile));
    }

    // ------------------------------------------------------------------ losing unless the opponent controls a legendary creature or a walker

    [Fact]
    public async Task AnOpponentWhoControlsOnlyANonlegendaryCreatureLosesTheGame()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P1, Make("Test Bear", "Creature — Bear", "{1}", "2/2", "", null));
        var spell = s.InHand(P0, Make("Hollow Decree", "Sorcery", "{1}", null, "Each opponent loses the game unless they control a legendary creature or a planeswalker.",
            """{ "spell": { "effects": [{ "loseGame": true, "who": "opponents", "unlessControls": { "anyOf": [ { "types": ["creature"], "supertype": "legendary" }, { "types": ["planeswalker"] } ] } }], "text": "Each opponent loses the game unless they control a legendary creature or a planeswalker." } }"""));
        s.Attacker.Act = (_, legal) => Cast(spell)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.True(s.Game.State.GetPlayer(P1).HasLost);
    }

    [Fact]
    public async Task AnOpponentWhoControlsALegendaryCreatureDoesNotLoseTheGame()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P1, Make("Test Chief", "Legendary Creature — Chief", "{2}", "2/2", "", null));
        var spell = s.InHand(P0, Make("Hollow Decree", "Sorcery", "{1}", null, "Each opponent loses the game unless they control a legendary creature or a planeswalker.",
            """{ "spell": { "effects": [{ "loseGame": true, "who": "opponents", "unlessControls": { "anyOf": [ { "types": ["creature"], "supertype": "legendary" }, { "types": ["planeswalker"] } ] } }], "text": "Each opponent loses the game unless they control a legendary creature or a planeswalker." } }"""));
        s.Attacker.Act = (_, legal) => Cast(spell)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.False(s.Game.State.GetPlayer(P1).HasLost);
    }

    // ------------------------------------------------------------------ a card name for the top four cards of the library

    [Fact]
    public async Task ANameChoiceRevealsTheTopFourAndPutsTheNamedCardsInHand()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var first = s.Game.SetupInLibrary(P0, Make("Quill Sprite", "Creature — Sprite", "{1}", "1/1", "", null));
        var second = s.Game.SetupInLibrary(P0, Make("Quill Sprite", "Creature — Sprite", "{1}", "1/1", "", null));
        var third = s.Game.SetupInLibrary(P0, Make("Ember Hound", "Creature — Hound", "{1}", "2/2", "", null));
        var fourth = s.Game.SetupInLibrary(P0, Make("Mist Lark", "Creature — Bird", "{1}", "1/2", "", null));
        var spell = s.InHand(P0, Make("Name Survey", "Sorcery", "{1}", null, "Choose a nonland card name. Reveal the top four cards of your library. Put each card with that name into your hand and the rest into your graveyard.",
            """{ "spell": { "effects": [{ "nameNonlandRevealTop": 4 }], "text": "Choose a nonland card name. Reveal the top four cards of your library. Put each card with that name into your hand and the rest into your graveyard." } }"""));
        s.Attacker.Option = (_, r) => r.Kind == OptionKind.CardName ? r.Options.ToList().IndexOf("Quill Sprite") : 0;
        bool stacked = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!stacked) { stacked = true; s.Restack(P0, first, second, third, fourth); }
            return Cast(spell)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn();

        // The two named cards went to hand from the reveal (the hand is over seven at cleanup, so they're discarded afterwards).
        Assert.Contains(s.Game.Log, e => e is CardMoved { Card: var a, From: Zone.Library, To: Zone.Hand } && a == first);
        Assert.Contains(s.Game.Log, e => e is CardMoved { Card: var b, From: Zone.Library, To: Zone.Hand } && b == second);
        Assert.Contains(s.Game.Log, e => e is CardMoved { Card: var c, From: Zone.Library, To: Zone.Graveyard } && c == third);
        Assert.Contains(s.Game.Log, e => e is CardMoved { Card: var d, From: Zone.Library, To: Zone.Graveyard } && d == fourth);
    }

    // ------------------------------------------------------------------ noncombat damage prevented for the other permanents

    private static CardDefinition Warden() => Make("Ward Golem", "Artifact Creature — Golem", "{2}", "3/3",
        "Noncombat damage that would be dealt to you or to other permanents you control is prevented.",
        """{ "preventsNoncombatDamageToYouAndOtherPermanents": true, "abilities": [] }""");

    [Fact]
    public async Task ANoncombatDamageShieldPreventsDamageToItsControllerAndOtherPermanents()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P1, Warden());
        var bear = s.Add(P1, Creature("Test Bear", 2, 2));
        var spell = s.InHand(P0, Make("Ember Flick", "Instant", "{R}", null, "Ember Flick deals 2 damage to target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "damage": 2, "to": "target" }], "text": "Ember Flick deals 2 damage to target creature." } }"""));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(bear) };
        s.Attacker.Act = (_, legal) => Cast(spell)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(0, Dealt(s, bear)); // another permanent of the warden's controller
        Assert.Equal(Zone.Battlefield, s.Card(bear).Zone);
    }

    [Fact]
    public async Task ANoncombatDamageShieldPreventsDamageToItsControllerAsAPlayer()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P1, Warden());
        var spell = s.InHand(P0, Make("Ember Flick", "Instant", "{R}", null, "Ember Flick deals 2 damage to target player.",
            """{ "spell": { "targets": ["player"], "effects": [{ "damage": 2, "to": "target" }], "text": "Ember Flick deals 2 damage to target player." } }"""));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Act = (_, legal) => Cast(spell)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(20, Life(s, P1));
    }

    [Fact]
    public async Task ANoncombatDamageShieldDoesNotPreventDamageToItself()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var warden = s.Add(P1, Warden());
        var spell = s.InHand(P0, Make("Ember Flick", "Instant", "{R}", null, "Ember Flick deals 2 damage to target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "damage": 2, "to": "target" }], "text": "Ember Flick deals 2 damage to target creature." } }"""));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(warden) };
        s.Attacker.Act = (_, legal) => Cast(spell)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(2, Dealt(s, warden)); // only the other permanents are protected
        Assert.Equal(Zone.Battlefield, s.Card(warden).Zone);
    }

    [Fact]
    public async Task ANoncombatDamageShieldDoesNotPreventCombatDamageToItsController()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P1, Warden());
        s.Add(P0, Creature("Brute", 3, 3));
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        await s.RunUntilTurn();

        Assert.Equal(17, Life(s, P1));
    }

    // ------------------------------------------------------------------ an equip cost reduction on the controller's own turn

    [Fact]
    public async Task AnEquipCostReductionOnYourTurnLetsOneManaEquipAnEquipment()
    {
        var s = new Scenario();
        s.Lands(P0, 1); // one land: the equip cost of {2} is paid only with the reduction
        s.Add(P0, Make("Quarry Hall", "Artifact", "{2}", null, "Equip abilities you activate cost {1} less during your turn.",
            """{ "abilities": [{ "abilityCost": { "amount": 1, "equipOnly": true, "while": "yourTurn" }, "text": "Equip abilities you activate cost {1} less during your turn." }] }"""));
        var bear = s.Add(P0, Creature("Test Bear", 2, 2));
        var blade = s.Add(P0, Make("Test Blade", "Artifact — Equipment", "{1}", null, "Equip {2}",
            """{ "abilities": [{ "cost": "{2}", "equip": true, "sorcery": true, "targets": [{ "kind": "creature", "controller": "you" }], "effects": [{ "attach": "target" }], "text": "Equip {2}" }] }"""));
        bool equipped = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (equipped || legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == blade) is not { } equip) return PassPriority.Instance;
            equipped = true;
            return equip;
        };
        await s.RunUntilTurn();

        Assert.True(equipped);
        Assert.Equal(bear, s.Card(blade).AttachedTo);
    }
}
