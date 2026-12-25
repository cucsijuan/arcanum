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
/// Vocabulary for effects that reveal, look at, exile, manifest and put cards: a mana ability that reveals any number of cards with
/// {X} in their cost; a reveal of a card from the hand or the top of the library; a look at the top seven cards that sacrifices for a
/// creature; a creature put onto the battlefield from a hand by a targeted player, or attacking the same player as its attacker; a
/// random card exiled from each of the opponent's zones; a copy that attaches to the copied permanent's creature; a chapter that searches
/// the graveyard and library by the number of creatures sacrificed; manifests for each target player with a draw for each manifest; an
/// exile of the hand with a draw; an energy payment that plays exiled cards until the end of the next turn; a linked face-down search
/// that is turned face up; a creature entering with counters for the greatest mana value in exile; a creature put back from exile with a
/// finality counter; copies of creature cards in a graveyard as tokens; a keep-one-of-each-type effect that spares lands; an exception for
/// the targeted creature in a control count; a cost reduction that lasts until your next turn; and a free cast from the top of the library.
/// </summary>
public class HorizonsEffectVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"horizons-effect-vocab-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords,
            ["loyalty"] = typeLine.Contains("Planeswalker") ? "2" : null,
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = script is null ? null : CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    /// <summary>The first of the steps that is legal now, else pass.</summary>
    private static Func<GameView, IReadOnlyList<PlayerAction>, PlayerAction> Steps(params Func<IReadOnlyList<PlayerAction>, PlayerAction?>[] steps) => (_, legal) =>
        steps.Select(step => step(legal)).FirstOrDefault(a => a is not null) ?? PassPriority.Instance;

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Activate(CardId source) => legal => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == source);

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Cast(CardId card) => legal => legal.OfType<CastSpell>().FirstOrDefault(a => a.Card == card);

    private static CardDefinition Vanilla(string name, string cost, string subtype, int power, int toughness) =>
        Make(name, $"Creature — {subtype}", cost, $"{power}/{toughness}", "", null);

    /// <summary>An instant or sorcery that gains 1 life.</summary>
    private static CardDefinition GainOne(string name, string typeLine, string cost) =>
        Make(name, typeLine, cost, null, "You gain 1 life.", """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }""");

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

    [Fact]
    public async Task ARevealOfAnyNumberOfXCardsAddsTwoColorlessForEachCardRevealed()
    {
        var s = new Scenario();
        var prophet = s.Add(P0, Make("Test Prophet", "Creature — Test", "{0}", "1/1", "{T}: Reveal any number of cards with {X} in their mana cost in your hand. Add {C}{C} for each card revealed this way. Spend this mana only on costs that contain {X}.",
            """{ "abilities": [{ "cost": "{T}", "effects": [{ "revealAnyNumberFromHand": { "hasX": true } }, { "addMana": "{C}{C}", "times": "foundThisWay", "xCostsOnly": true }], "text": "{T}: Reveal any number of cards with {X} in their mana cost in your hand. Add {C}{C} for each card revealed this way. Spend this mana only on costs that contain {X}." }] }"""));
        s.InHand(P0, GainOne("Test Spark", "Sorcery", "{X}{R}"));
        s.InHand(P0, GainOne("Test Spark Two", "Sorcery", "{X}{R}"));
        var activated = false;
        var pool = -1;
        s.Attacker.Choose = (_, request) => request.Options.Take(2).Select(c => c.Id).ToList(); // reveal the two cards with {X}
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (activated)
            {
                pool = Math.Max(pool, s.Game.State.GetPlayer(P0).ManaPool.Total); // the mana is in the pool once the ability resolves (spend-only-on-X units count too)
                return PassPriority.Instance;
            }
            if (s.Game.State.TurnNumber != 3 || Activate(prophet)(legal) is not { } act) return PassPriority.Instance;
            activated = true;
            return act;
        };
        await s.RunUntilTurn(4);

        Assert.True(activated);
        Assert.Equal(4, pool); // two cards revealed: {C}{C} each
    }

    [Fact]
    public async Task ARevealOfAHandOrTopCardPutsTheRevealedCreatureOntoTheBattlefield()
    {
        var s = new Scenario();
        s.Add(P0, GenericCards.Forest);
        var elder = s.Add(P0, Make("Test Elder", "Creature — Test", "{0}", "2/2", "{G}, {T}, Tap two untapped creatures you control: Reveal a card from your hand or the top card of your library. If you reveal a creature card this way, put it onto the battlefield. Activate only during your turn.",
            """{ "abilities": [{ "cost": "{G}, {T}, tapPermanents:2:creature", "tapFilter": { "types": ["creature"] }, "activateIf": "yourTurn", "effects": [{ "revealHandOrTopPut": { "types": ["creature"] } }], "text": "{G}, {T}, Tap two untapped creatures you control: Reveal a card from your hand or the top card of your library. If you reveal a creature card this way, put it onto the battlefield. Activate only during your turn." }] }"""));
        s.Add(P0, Vanilla("Test Tapper", "{0}", "Tapper", 1, 1));
        s.Add(P0, Vanilla("Test Tapper Two", "{0}", "Tapper", 1, 1));
        var top = s.Game.SetupInLibrary(P0, Vanilla("Test Hound", "{1}", "Hound", 2, 2));
        var restacked = false;
        var activated = false;
        // The revealed top card; for the cost, the two creatures to tap.
        s.Attacker.Choose = (_, request) => request.Options.Any(o => o.Id == top) ? new List<CardId> { top } : request.Options.Take(request.Min).Select(o => o.Id).ToList();
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (!restacked)
            {
                restacked = true;
                s.Restack(P0, top);
                return PassPriority.Instance;
            }
            if (activated || s.Game.State.Step != Step.PrecombatMain || Activate(elder)(legal) is not { } act) return PassPriority.Instance;
            activated = true;
            return act;
        };
        await s.RunUntilTurn(2);

        Assert.True(activated);
        Assert.Equal(Zone.Battlefield, s.Card(top).Zone);
    }

    [Fact]
    public async Task ALookAtTheTopSevenThatSacrificesForACreatureTakesOneWithManaValueOneHigher()
    {
        var s = new Scenario();
        var bear = s.Add(P0, Vanilla("Test Bear", "{1}", "Bear", 2, 2));
        s.Add(P0, Make("Test Ritual", "Enchantment", "{0}", null, "At the beginning of your end step, if you control a creature, look at the top seven cards of your library. Then you may sacrifice a creature. If you do, you may put a creature card with mana value X or less from among those cards onto the battlefield, where X is 1 plus the sacrificed creature's mana value. Put the rest on the bottom of your library in a random order.",
            """{ "abilities": [{ "trigger": "endStep", "if": { "control": { "types": ["creature"] } }, "effects": [{ "lookAtTop": 7, "take": 1, "filter": { "types": ["creature"] }, "to": "battlefield", "beforeTake": [{ "may": "Sacrifice a creature?", "effects": [{ "sacrifice": 1, "filter": { "types": ["creature"] } }] }], "takeIf": "youSacrificed", "maxManaValue": { "quantity": "sacrificedManaValue", "offset": 1 } }], "text": "At the beginning of your end step, if you control a creature, look at the top seven cards of your library. Then you may sacrifice a creature. If you do, you may put a creature card with mana value X or less from among those cards onto the battlefield, where X is 1 plus the sacrificed creature's mana value. Put the rest on the bottom of your library in a random order." }] }"""));
        var small = s.Game.SetupInLibrary(P0, Vanilla("Test Small", "{1}{G}", "Small", 2, 2)); // mana value 2: the most the sacrifice of a 1-drop allows
        var big = s.Game.SetupInLibrary(P0, Vanilla("Test Big", "{3}{G}{G}", "Big", 5, 5));
        var restacked = false;
        s.Attacker.Choose = (_, request) => request.Options.Take(1).Select(c => c.Id).ToList();
        s.Attacker.Act = (_, _) =>
        {
            if (!restacked)
            {
                restacked = true;
                s.Restack(P0, small, big); // the small creature is the top card
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Battlefield, s.Card(small).Zone);
        Assert.Equal(Zone.Library, s.Card(big).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(bear).Zone);
    }

    [Fact]
    public async Task APutFromHandWhoTargetLetsTheTargetedOpponentPutACreatureFromTheirHand()
    {
        var s = new Scenario();
        var note = s.InHand(P0, Make("Test Summon Note", "Instant", "{0}", null, "Target player may put a creature card from their hand onto the battlefield.",
            """{ "spell": { "targets": ["player"], "effects": [{ "putFromHand": { "types": ["creature"] }, "one": true, "who": "target" }], "text": "Target player may put a creature card from their hand onto the battlefield." } }"""));
        var grunt = s.InHand(P1, Vanilla("Test Grunt", "{0}", "Grunt", 1, 1));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Act = Steps(Cast(note));
        s.Defender.Choose = (_, request) => request.Options.Take(1).Select(c => c.Id).ToList();
        s.Defender.Act = (_, _) => PassPriority.Instance;
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Battlefield, s.Card(grunt).Zone);
        Assert.Equal(P1, s.Card(grunt).Controller); // the opponent's creature, not the caster's
    }

    [Fact]
    public async Task APutFromHandAttackingSameDefenderEntersAttackingThePlayerTheAttackerAttacks()
    {
        var s = new Scenario();
        var summoner = s.Add(P0, Make("Test Summoner", "Creature — Test", "{0}", "2/2", "Whenever Test Summoner attacks an opponent, you may put an Angel or Demon creature card from your hand onto the battlefield tapped and attacking that opponent.",
            """{ "abilities": [{ "trigger": "attacks", "when": "triggeredAttacksPlayer", "effects": [{ "putFromHand": { "types": ["creature"], "anyOf": [{ "subtype": "Angel" }, { "subtype": "Demon" }] }, "one": true, "tapped": true, "attackingSameDefender": true }], "text": "Whenever Test Summoner attacks an opponent, you may put an Angel or Demon creature card from your hand onto the battlefield tapped and attacking that opponent." }] }"""));
        var angel = s.InHand(P0, Vanilla("Test Seraph", "{5}", "Angel", 3, 3)); // not castable here: only the trigger puts it in
        s.Attacker.Choose = (_, request) => request.Options.Take(1).Select(c => c.Id).ToList();
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Battlefield, s.Card(angel).Zone);
        Assert.Equal(15, s.Game.State.GetPlayer(P1).Life); // the summoner (2) and the seraph attacking the same opponent (3)
    }

    [Fact]
    public async Task AnExileOfTopCardAndRandomCardsFromTheOpponentsZonesExilesOneFromEachAndOffersACastFromThem()
    {
        var s = new Scenario();
        var crab = s.InHand(P0, Make("Test Crab", "Creature — Test", "{0}", "2/2", "When this creature enters, target opponent exiles the top card of their library, a card at random from their graveyard, and a card at random from their hand. You may cast a spell from among cards exiled this way without paying its mana cost.",
            """{ "abilities": [{ "trigger": "enters", "targets": ["opponent"], "effects": [{ "exileTop": 1, "who": "target", "andAtRandomFrom": ["graveyard", "hand"] }, { "castFreeNow": "exiled", "most": 1 }], "text": "When this creature enters, target opponent exiles the top card of their library, a card at random from their graveyard, and a card at random from their hand. You may cast a spell from among cards exiled this way without paying its mana cost." }] }"""));
        var relic = PutInZone(s, P1, Vanilla("Test Relic", "{0}", "Relic", 1, 1), Zone.Graveyard);
        s.InHand(P1, GainOne("Test Hand Card", "Instant", "{0}"));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Choose = (_, _) => Array.Empty<CardId>(); // no free cast: only the exile is checked
        s.Attacker.Act = Steps(Cast(crab));
        await s.RunUntilTurn(2);

        var exile = s.Game.State.GetPlayer(P1).Exile;
        Assert.Equal(3, exile.Count); // the top card, the graveyard card and the hand card
        Assert.Contains(relic, exile);
        Assert.DoesNotContain(relic, s.Game.State.GetPlayer(P1).Graveyard);
    }

    [Fact]
    public async Task ACopyOfAnAttachedNontokenPermanentIsAttachedToTheCreatureThatAttacks()
    {
        var s = new Scenario();
        var knight = s.Add(P0, Make("Test Skyknight", "Creature — Test", "{0}", "2/2", "Whenever a modified creature you control attacks, double the number of each kind of counter on it. Then for each nontoken permanent attached to it, create a token that's a copy of that permanent attached to that creature.",
            """{ "abilities": [{ "trigger": "creatureAttacks", "filter": { "types": ["creature"], "controller": "you", "modified": true }, "effects": [{ "doubleCounters": "triggered" }, { "copy": "nontokenAttachedToTriggered", "each": true, "attachTo": "triggered" }], "text": "Whenever a modified creature you control attacks, double the number of each kind of counter on it. Then for each nontoken permanent attached to it, create a token that's a copy of that permanent attached to that creature." }] }"""));
        var veil = s.Add(P0, Make("Test Veil", "Enchantment — Aura", "{0}", null, "Enchanted creature gets +1/+0.",
            """{ "aura": "creature", "abilities": [{ "static": { "affects": "enchanted", "pump": [1, 0] }, "text": "Enchanted creature gets +1/+0." }] }"""));
        s.Card(knight).Counters[CounterKind.PlusOnePlusOne] = 1;
        s.Card(veil).AttachedTo = knight;
        await s.RunUntilTurn(2);

        Assert.Equal(2, s.Card(knight).CounterCount(CounterKind.PlusOnePlusOne)); // doubled
        var veils = s.Game.State.PermanentsControlledBy(P0).Where(c => c.Name == "Test Veil").ToList();
        Assert.Equal(2, veils.Count); // the aura and its token copy
        Assert.All(veils, v => Assert.Equal(knight, v.AttachedTo));
    }

    [Fact]
    public async Task AChapterSacrificingCreaturesFindsOnlyACreatureNoBiggerThanTheCountAndPutsItOntoTheBattlefield()
    {
        var s = new Scenario();
        var saga = s.Add(P0, Make("Test Tide Saga", "Enchantment — Saga", "{0}", null, "IV — Sacrifice any number of creatures. Search your library and/or graveyard for a creature card with mana value less than or equal to the number of creatures sacrificed this way and put it onto the battlefield. If you search your library this way, shuffle.",
            """{ "abilities": [{ "trigger": "chapter", "chapters": [4], "effects": [{ "sacrificeAnyNumber": { "types": ["creature"] } }, { "searchLibraryOrGraveyard": { "types": ["creature"] }, "to": "battlefield", "maxManaValue": "sacrificedThisWay" }], "text": "IV — Sacrifice any number of creatures. Search your library and/or graveyard for a creature card with mana value less than or equal to the number of creatures sacrificed this way and put it onto the battlefield. If you search your library this way, shuffle." }] }"""));
        s.Card(saga).Counters[CounterKind.Lore] = 3; // the next precombat main is chapter IV
        var first = s.Add(P0, Vanilla("Test Sprout", "{0}", "Sprout", 1, 1));
        var second = s.Add(P0, Vanilla("Test Sprout Two", "{0}", "Sprout", 1, 1));
        var two = PutInZone(s, P0, Vanilla("Test Two", "{1}{G}", "Two", 2, 2), Zone.Graveyard);
        var three = s.Game.SetupInLibrary(P0, Vanilla("Test Three", "{2}{G}", "Three", 3, 3));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(c => c.Id).ToList(); // sacrifice both, then find the one card
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Battlefield, s.Card(two).Zone);
        Assert.Equal(Zone.Library, s.Card(three).Zone); // mana value 3 is too big for two sacrificed creatures
        Assert.Equal(Zone.Graveyard, s.Card(first).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(second).Zone);
    }

    [Fact]
    public async Task AManifestForEachTargetPlayerAndADrawForEachManifestedCard()
    {
        var s = new Scenario();
        var kozilek = s.InHand(P0, Make("Test Colossus", "Creature — Test", "{0}", "4/4", "When you cast this spell, up to two target players each manifest two cards from their hands. For each card manifested this way, you draw a card.",
            """{ "abilities": [{ "trigger": "castThis", "targetRule": "allDifferent", "targets": [{ "kind": "player", "optional": true, "text": "up to two target players" }, { "kind": "player", "optional": true, "text": "up to two target players" }], "effects": [{ "manifestFromHand": 2, "who": "eachTarget" }, { "draw": "createdThisWay" }], "text": "When you cast this spell, up to two target players each manifest two cards from their hands. For each card manifested this way, you draw a card." }] }"""));
        var handBefore = -1;
        var cast = false;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P0), Target.Of(P1) };
        s.Attacker.Act = (_, legal) =>
        {
            if (cast || Cast(kozilek)(legal) is not { } act) return PassPriority.Instance;
            cast = true;
            handBefore = s.Game.State.GetPlayer(P0).Library.Count; // the library before the draws
            return act;
        };
        await s.RunUntilTurn(2);

        Assert.Equal(2, s.Game.State.PermanentsControlledBy(P0).Count(c => c.Manifested));
        Assert.Equal(2, s.Game.State.PermanentsControlledBy(P1).Count(c => c.Manifested));
        Assert.Equal(handBefore - 4, s.Game.State.GetPlayer(P0).Library.Count); // four cards manifested, four drawn (the hand is cut to seven at cleanup)
    }

    [Fact]
    public async Task AnExileOfTheHandAndADrawWhenTheCreatureIsCast()
    {
        var s = new Scenario();
        var herald = s.InHand(P0, Make("Test Herald", "Creature — Test", "{0}", "2/2", "When you cast this spell, you may exile your hand. If you do, draw three cards.",
            """{ "abilities": [{ "trigger": "castThis", "effects": [{ "may": "Exile your hand? If you do, draw three cards.", "effects": [{ "exileHand": "you" }, { "draw": 3 }] }], "text": "When you cast this spell, you may exile your hand. If you do, draw three cards." }] }"""));
        var handBefore = -1;
        var cast = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (cast || Cast(herald)(legal) is not { } act) return PassPriority.Instance;
            cast = true;
            handBefore = s.Game.State.GetPlayer(P0).Hand.Count; // the creature is still in hand here
            return act;
        };
        await s.RunUntilTurn(2);

        Assert.Equal(handBefore - 1, s.Game.State.GetPlayer(P0).Exile.Count); // the rest of the hand is exiled
        Assert.Equal(3, s.Game.State.GetPlayer(P0).Hand.Count);
    }

    [Theory]
    [InlineData(7, true)] // seven energy paid: the exiled card is playable until the end of the next turn
    [InlineData(3, false)] // fewer than seven: nothing is playable from exile
    public async Task AnEnergyPaymentOfSevenLetsYouPlayYourExiledCardsUntilTheEndOfYourNextTurn(int paid, bool playable)
    {
        var s = new Scenario();
        s.Game.State.GetPlayer(P0).Energy = 4; // three more from the spell make seven
        var wheel = s.InHand(P0, Make("Test Energy Spinner", "Sorcery", "{0}", null, "You get {E}{E}{E}, then you may pay any amount of {E}. Each player may exile their hand and draw a number of cards equal to the amount of {E} paid this way. If seven or more {E} was paid this way, you may play cards you own exiled this way until the end of your next turn.",
            """{ "spell": { "effects": [{ "getEnergy": 3 }, { "mayPayX": "Pay how much {E}?", "energy": true, "evenZero": true, "effects": [{ "eachPlayer": [{ "may": "Exile your hand and draw cards equal to the {E} paid?", "effects": [{ "exileHand": "you" }, { "draw": "X" }] }] }, { "if": { "atLeast": "X", "value": 7 }, "then": [{ "playableThisTurn": "exiled", "untilEndOfYourNextTurn": true, "ownedOnly": true }] }] }], "text": "You get {E}{E}{E}, then you may pay any amount of {E}. Each player may exile their hand and draw a number of cards equal to the amount of {E} paid this way. If seven or more {E} was paid this way, you may play cards you own exiled this way until the end of your next turn." } }"""));
        var flash = s.InHand(P0, GainOne("Test Flash", "Instant", "{0}"));
        var offered = new List<int>();
        s.Attacker.Number = (_, _) => paid;
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count == 0 && s.Card(flash).Zone == Zone.Exile && Cast(flash)(legal) is not null) offered.Add(s.Game.State.TurnNumber);
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            return Cast(wheel)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn(6);

        if (playable)
        {
            Assert.Contains(1, offered); // the cast turn
            Assert.Contains(3, offered); // the next turn of the same player
            Assert.DoesNotContain(5, offered); // it ends at the end of that turn
        }
        else
        {
            Assert.Empty(offered);
        }
    }

    [Fact]
    public async Task AChapterSearchExilesFaceDownAndTurnsItFaceUpForTwoChaptersThenPutsItOntoTheBattlefield()
    {
        var s = new Scenario();
        s.Add(P0, Make("Test Creation Saga", "Enchantment — Saga", "{0}", null, "I — Search your library for a card, exile it face down, then shuffle. II — Turn the exiled card face up. If it's a creature card, you lose life equal to its mana value. III — You may put the exiled card onto the battlefield if it's a creature card. If you don't put it onto the battlefield, put it into its owner's hand.",
            """{ "abilities": [{ "trigger": "chapter", "chapters": [1], "effects": [{ "search": {}, "count": 1, "to": "exile", "faceDown": true, "linked": true }], "text": "I — Search your library for a card, exile it face down, then shuffle." }, { "trigger": "chapter", "chapters": [2], "effects": [{ "turnExiledFaceUp": "exiledWithThis" }, { "if": { "foundHas": { "types": ["creature"] } }, "then": [{ "loseLife": { "manaValue": "found" } }] }], "text": "II — Turn the exiled card face up. If it's a creature card, you lose life equal to its mana value." }, { "trigger": "chapter", "chapters": [3], "effects": [{ "turnExiledFaceUp": "exiledWithThis" }, { "if": { "foundHas": { "types": ["creature"] } }, "then": [{ "may": "Put the exiled creature card onto the battlefield?", "effects": [{ "reanimate": "found" }], "else": [{ "bounce": "found" }] }], "else": [{ "bounce": "found" }] }], "text": "III — You may put the exiled card onto the battlefield if it's a creature card. If you don't put it onto the battlefield, put it into its owner's hand." }] }"""));
        var creature = s.Game.SetupInLibrary(P0, Vanilla("Test Angel Four", "{3}{W}", "Angel", 4, 4));
        s.Attacker.Choose = (_, request) => request.Options.Where(o => o.Id == creature).Select(o => o.Id).ToList();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn(6);

        Assert.Equal(16, s.Game.State.GetPlayer(P0).Life); // chapter II: four life lost
        Assert.Equal(Zone.Battlefield, s.Card(creature).Zone); // chapter III: yes is the default answer
        Assert.False(s.Card(creature).FaceDown);
    }

    [Fact]
    public async Task AFaceDownExiledCardCountsAsZeroForAnEntersWithCountersForTheGreatestManaValueInExile()
    {
        var s = new Scenario();
        var titan = s.InHand(P0, Make("Test Titan", "Creature — Test", "{0}", "6/6", "This creature enters with a +1/+1 counter on it for each card in exile with the greatest mana value among cards in exile.",
            """{ "entersWithCounters": "greatestManaValueInExile", "abilities": [] }"""));
        PutInZone(s, P1, Vanilla("Test Three Exile", "{2}{B}", "Three", 1, 1), Zone.Exile);
        var hidden = PutInZone(s, P1, Vanilla("Test Six Hidden", "{4}{B}{B}", "Six", 1, 1), Zone.Exile);
        s.Card(hidden).FaceDown = true;
        s.Attacker.Act = Steps(Cast(titan));
        await s.RunUntilTurn(2);

        Assert.Equal(3, s.Card(titan).CounterCount(CounterKind.PlusOnePlusOne)); // the face-up mana value 3; the face-down card counts as 0
    }

    [Fact]
    public async Task ACreatureCardPutBackFromExileWithAFinalityCounterAndHasteWhenCountersArePlaced()
    {
        var s = new Scenario();
        var emperor = s.Add(P0, Make("Test Bone Lord", "Creature — Test", "{1}{B}", "2/2", "Whenever one or more +1/+1 counters are put on this creature, put a creature card exiled with this creature onto the battlefield under your control with a finality counter on it. It gains haste. Sacrifice it at the beginning of the next end step.",
            """{ "abilities": [{ "trigger": "beginCombat", "targets": [{ "kind": "graveyardCard", "optional": true, "text": "up to one target card from a graveyard" }], "effects": [{ "exile": "target", "linked": true }], "text": "At the beginning of combat on your turn, exile up to one target card from a graveyard." }, { "cost": "{1}{B}", "effects": [{ "adapt": 2 }], "text": "{1}{B}: Adapt 2." }, { "trigger": "countersPlaced", "onSelf": true, "effects": [{ "chooseAmong": "exiledWithThis", "upTo": 1, "filter": { "types": ["creature"] }, "required": true }, { "reanimate": "chosen", "counters": 1, "counterKind": "finality", "keywords": ["Haste"] }, { "atNextEndStepAbout": "enteredThisWay", "effects": [{ "sacrificeIt": "triggered" }], "text": "Sacrifice it at the beginning of the next end step." }], "text": "Whenever one or more +1/+1 counters are put on this creature, put a creature card exiled with this creature onto the battlefield under your control with a finality counter on it. It gains haste. Sacrifice it at the beginning of the next end step." }] }"""));
        s.Add(P0, GenericCards.Swamp);
        s.Add(P0, GenericCards.Swamp);
        var shade = PutInZone(s, P0, Vanilla("Test Shade", "{1}{B}", "Shade", 2, 2), Zone.Graveyard);
        s.Attacker.Targets = (_, _) => new[] { Target.Of(shade) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        var adapted = false;
        var recorded = false;
        var controller = (PlayerId?)null;
        var finality = -1;
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (adapted)
            {
                if (!recorded && s.Card(shade).Zone == Zone.Battlefield)
                {
                    recorded = true;
                    controller = s.Card(shade).Controller;
                    finality = s.Card(shade).CounterCount(CounterKind.Finality);
                }
                return PassPriority.Instance;
            }
            if (s.Card(shade).Zone != Zone.Exile || Activate(emperor)(legal) is not { } act) return PassPriority.Instance;
            adapted = true;
            return act;
        };
        await s.RunUntilTurn(2);
        Assert.True(recorded);
        Assert.Equal(P0, controller);
        Assert.Equal(1, finality);
    }

    [Fact]
    public async Task AnUltimateCopiesEachCreatureCardInYourGraveyardAsAOneOneInsectToken()
    {
        var s = new Scenario();
        var grist = s.Add(P0, Make("Test Larva Walker", "Legendary Planeswalker — Test", "{0}", null, "−6: For each creature card in your graveyard, create a token that's a copy of it, except it's a 1/1 black and green Insect.",
            """{ "entersWithCounters": 6, "entersWithCounterKind": "loyalty", "abilities": [{ "cost": "-6", "effects": [{ "copy": { "inYourGraveyard": { "types": ["creature"] } }, "each": true, "setPower": 1, "setToughness": 1, "setColors": ["B", "G"], "setSubtypes": ["Insect"] }], "text": "−6: For each creature card in your graveyard, create a token that's a copy of it, except it's a 1/1 black and green Insect." }] }"""));
        s.Card(grist).Counters[CounterKind.Loyalty] = 6; // setup permanents don't get their entering counters
        PutInZone(s, P0, Vanilla("Test Bear A","{1}{G}", "Bear", 3, 3), Zone.Graveyard);
        PutInZone(s, P0, Vanilla("Test Bear B", "{1}{G}", "Bear", 3, 3), Zone.Graveyard);
        PutInZone(s, P0, GainOne("Test Rite", "Sorcery", "{0}"), Zone.Graveyard);
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Activate(grist));
        await s.RunUntilTurn(2);

        var copies = s.Game.State.PermanentsControlledBy(P0).Where(c => c.Name == "Test Bear A" || c.Name == "Test Bear B").ToList();
        Assert.Equal(2, copies.Count); // one token per creature card in the graveyard
        Assert.All(copies, c => Assert.True(c.Power == 1 && c.Toughness == 1));
    }

    [Fact]
    public async Task AKeepOneOfEachTypeForTheOpponentsSparesLandsAndIsOfferedNoArtifactLand()
    {
        var s = new Scenario();
        var ajani = s.Add(P0, Make("Test Cat Walker", "Legendary Planeswalker — Test", "{0}", null, "−4: Each opponent chooses an artifact, a creature, an enchantment, and a planeswalker from among the nonland permanents they control, then sacrifices the rest.",
            """{ "entersWithCounters": 4, "entersWithCounterKind": "loyalty", "abilities": [{ "cost": "-4", "effects": [{ "keepOneOfEachType": "opponents", "kinds": ["artifact", "creature", "enchantment", "planeswalker"], "nonlandOnly": true }], "text": "−4: Each opponent chooses an artifact, a creature, an enchantment, and a planeswalker from among the nonland permanents they control, then sacrifices the rest." }] }"""));
        s.Card(ajani).Counters[CounterKind.Loyalty] = 4; // setup permanents don't get their entering counters
        var mine = s.Add(P1, Make("Test Mine", "Artifact Land — Test", "{0}", null, "", null));
        var gadget = s.Add(P1, Make("Test Gadget", "Artifact", "{0}", null, "", null));
        var gadgetTwo = s.Add(P1, Make("Test Gadget Two", "Artifact", "{0}", null, "", null)); // two artifacts that aren't lands: a real choice
        var guard = s.Add(P1, Vanilla("Test Guard", "{0}", "Guard", 1, 3));
        var offered = new List<string>();
        s.Defender.Choose = (_, request) =>
        {
            offered.AddRange(request.Options.Select(o => o.Name));
            return request.Options.Take(1).Select(c => c.Id).ToList();
        };
        s.Defender.Act = (_, _) => PassPriority.Instance;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Activate(ajani));
        await s.RunUntilTurn(2);

        Assert.Contains("Test Gadget", offered); // the artifact choice has the artifacts that aren't lands
        Assert.Contains("Test Gadget Two", offered);
        Assert.DoesNotContain("Test Mine", offered); // the artifact land is not an artifact choice
        Assert.Equal(Zone.Battlefield, s.Card(mine).Zone); // lands are never sacrificed
        Assert.Equal(1, new[] { gadget, gadgetTwo }.Count(id => s.Card(id).Zone == Zone.Battlefield)); // one kept, the other sacrificed
        Assert.Equal(Zone.Battlefield, s.Card(guard).Zone);
    }

    [Theory]
    [InlineData(false, 0)] // no other white permanent: the targeted creature does not count, so no counter
    [InlineData(true, 1)] // another white permanent: the counter is put on
    public async Task AControlCountWithExceptTargetDoesNotCountTheTargetedWhiteCreature(bool otherWhite, int counters)
    {
        var s = new Scenario();
        var sorin = s.Add(P0, Make("Test Vampire Walker", "Legendary Planeswalker — Test", "{0}", null, "−6: Gain control of target creature. It becomes a Vampire in addition to its other types. Put a lifelink counter on it if you control a white permanent other than that creature or this planeswalker.",
            """{ "entersWithCounters": 6, "entersWithCounterKind": "loyalty", "abilities": [{ "cost": "-6", "targets": ["creature"], "effects": [{ "gainControl": "target" }, { "become": "target", "permanent": true, "addSubtypes": ["Vampire"] }, { "if": { "control": { "colors": ["W"], "other": true }, "exceptTarget": true }, "then": [{ "counters": 1, "kind": "lifelink", "what": "target" }] }], "text": "−6: Gain control of target creature. It becomes a Vampire in addition to its other types. Put a lifelink counter on it if you control a white permanent other than that creature or this planeswalker." }] }"""));
        s.Card(sorin).Counters[CounterKind.Loyalty] = 6; // setup permanents don't get their entering counters
        var target = s.Add(P1, Vanilla("Test Angel White", "{W}", "Angel", 2, 2));
        if (otherWhite) s.Add(P0, Vanilla("Test Cleric", "{W}", "Cleric", 1, 1));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(target) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Activate(sorin));
        await s.RunUntilTurn(2);

        Assert.Equal(P0, s.Card(target).Controller);
        Assert.Equal(counters, s.Card(target).CounterCount(CounterKind.Lifelink));
    }

    [Fact]
    public async Task ACostReductionUntilYourNextTurnStillAppliesOnTheOpponentsTurnAndEndsWhenYourNextTurnBegins()
    {
        var s = new Scenario();
        var ral = s.Add(P0, Make("Test Planeswalker Caster", "Legendary Planeswalker — Test", "{0}", null, "+1: Until your next turn, instant and sorcery spells you cast cost {1} less to cast.",
            """{ "entersWithCounters": 2, "entersWithCounterKind": "loyalty", "abilities": [{ "cost": "+1", "effects": [{ "spellsCostLessThisTurn": { "filter": { "types": ["instant", "sorcery"] }, "amount": 1, "untilYourNextTurn": true } }], "text": "+1: Until your next turn, instant and sorcery spells you cast cost {1} less to cast." }] }"""));
        s.Card(ral).Counters[CounterKind.Loyalty] = 2; // setup permanents don't get their entering counters
        var bolt = s.InHand(P0, GainOne("Test Bolt", "Instant", "{2}"));
        s.Lands(P0, 1);
        var raised = false;
        var offered = new List<(int Turn, bool Castable)>();
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (!raised && Activate(ral)(legal) is { } plus)
            {
                raised = true;
                return plus;
            }
            offered.Add((s.Game.State.TurnNumber, legal.OfType<CastSpell>().Any(c => c.Card == bolt)));
            return PassPriority.Instance;
        };
        s.Defender.Act = (_, _) => PassPriority.Instance;
        await s.RunUntilTurn(4);

        Assert.Contains((2, true), offered); // the opponent's turn: {2} costs {1}, the one Mountain pays it
        Assert.Contains((3, false), offered); // the next turn of the caster begins: back to {2}
        Assert.DoesNotContain((3, true), offered);
    }

    [Fact]
    public async Task AFreeCastFromTheTopEightLetsYouCastAnExiledInstantButNotAnExiledCreature()
    {
        var s = new Scenario();
        var ral = s.Add(P0, Make("Test Caster Eight", "Legendary Planeswalker — Test", "{0}", null, "−8: Exile the top eight cards of your library. You may cast instant and sorcery spells from among them this turn without paying their mana costs.",
            """{ "entersWithCounters": 8, "entersWithCounterKind": "loyalty", "abilities": [{ "cost": "-8", "effects": [{ "exileTop": 8 }, { "playableThisTurn": "exiled", "filter": { "types": ["instant", "sorcery"] }, "free": true }], "text": "−8: Exile the top eight cards of your library. You may cast instant and sorcery spells from among them this turn without paying their mana costs." }] }"""));
        s.Card(ral).Counters[CounterKind.Loyalty] = 8; // setup permanents don't get their entering counters
        var bolt = s.Game.SetupInLibrary(P0, GainOne("Test Pulse", "Instant", "{2}"));
        var bear = s.Game.SetupInLibrary(P0, Vanilla("Test Cub", "{1}{G}", "Cub", 2, 2));
        var restacked = false;
        var raised = false;
        var castBolt = false;
        var bearCastable = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (!restacked)
            {
                restacked = true;
                s.Restack(P0, bolt, bear); // both are in the top eight
                return PassPriority.Instance;
            }
            if (!raised && Activate(ral)(legal) is { } minus)
            {
                raised = true;
                return minus;
            }
            if (!raised) return PassPriority.Instance;
            bearCastable |= legal.OfType<CastSpell>().Any(c => c.Card == bear);
            if (!castBolt && Cast(bolt)(legal) is { } cast)
            {
                castBolt = true;
                return cast;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);

        Assert.True(castBolt); // the exiled instant is castable free this turn
        Assert.False(bearCastable); // the exiled creature is not
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life); // the free instant resolved
    }
}
