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
/// Vocabulary of a commander set: fabricate granted to other creatures; bloodthirst for colorless creatures after damage to an opponent;
/// a chosen parity that stops creatures of that parity blocking; a token whose leaving brings back the card exiled with it; energy that
/// doubles, reduces costs, sets the size of a token and lets a card be cast from the graveyard; excess damage that gives energy; an
/// equipment that reconfigures onto a creature and back; damage that mills and puts lands onto the battlefield; a creature that gets
/// power and toughness for players who lost; a demonstrate copy; a permanent destroyed for each controller a token; doubled damage to a
/// chosen player; a cast trigger counting creatures that died; X targets from a graveyard; a card cast for life from an opponent's
/// library; a creature stolen until end of turn with annihilator; counters removed from a player for a cost reduction; a sacrifice of any
/// number of small creatures; a fate counter that marks permanents for a wrath; time counters that set the mana value returned from the
/// graveyard; a creature returned when milled; a copy of a chosen creature with combined stats; a land entering as a copy; and a copy
/// that stays until the next turn and is sacrificed unless energy is paid.
/// </summary>
public class HorizonsCommanderVocabularyTests
{
    private static readonly PlayerId P2 = new(2);
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"horizons-commander-vocab-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords,
            ["loyalty"] = typeLine.Contains("Planeswalker") ? "2" : null,
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = script is null ? null : CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Activate(CardId source) => legal => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == source);

    /// <summary>The last ability of the source that is legal now (the one listed last, e.g. the second of two activations).</summary>
    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> LastActivation(CardId source) => legal => legal.OfType<ActivateAbility>().LastOrDefault(a => a.Source == source);

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Cast(CardId card) => legal => legal.OfType<CastSpell>().FirstOrDefault(a => a.Card == card);

    private static CardDefinition Vanilla(string name, string cost, string subtype, int power, int toughness) =>
        Make(name, $"Creature — {subtype}", cost, $"{power}/{toughness}", "", null);

    /// <summary>An instant or sorcery that gains 1 life.</summary>
    private static CardDefinition GainOne(string name, string typeLine, string cost) =>
        Make(name, typeLine, cost, null, "You gain 1 life.", """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }""");

    private static CardDefinition Sweep(string name) => Make(name, "Sorcery", "{0}", null, "Destroy all creatures.",
        """{ "spell": { "effects": [{ "destroy": { "each": { "types": ["creature"] } } }], "text": "Destroy all creatures." } }""");

    private static CardDefinition Mill(string name) => Make(name, "Sorcery", "{0}", null, "Mill a card.",
        """{ "spell": { "effects": [{ "mill": 1 }], "text": "Mill a card." } }""");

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

    /// <summary>A table of any number of players, each with the given controller, for games that need more than two seats.</summary>
    private static Game Table(params TestController[] seats)
    {
        var lands = Decks.Of((GenericCards.Forest, 20));
        return new Game(new GameConfig { Seed = 1, StartingPlayer = P0 }, seats.Select((c, i) => new PlayerSetup($"P{i}", c, lands)).ToArray());
    }

    private static async Task RunUntil(Game game, int turn)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        game.EventRaised += e => { if (e is TurnBegan t && t.TurnNumber == turn) cts.Cancel(); };
        try { await game.RunAsync(cts.Token); }
        catch (OperationCanceledException) { }
    }

    private static void NoAttacks(Scenario s) => s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();

    /// <summary>Attacks with the one creature only.</summary>
    private static void AttackWith(Scenario s, CardId creature) =>
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Where(a => a == creature).Select(a => new AttackDeclaration(a, defenders[0])).ToList();

    // Cards: each is the script of one card of the set, with invented names and text.

    private static CardDefinition Armorer() => Make("Test Armorer", "Creature — Test", "{0}", "2/2", "Other nontoken creatures you control have fabricate 1.",
        """{ "abilities": [{ "static": { "affects": "creatures:you", "other": true, "filter": { "token": false }, "grants": [{ "trigger": "enters", "effects": [{ "fabricate": 1 }], "text": "Fabricate 1." }] }, "text": "Other nontoken creatures you control have fabricate 1." }] }""");

    private static CardDefinition Parity() => Make("Test Parity Keeper", "Creature — Test", "{0}", "0/4", "Other colorless creatures you control have bloodthirst 2. When you attack, choose odd or even: creatures with a mana value of that parity can't block this turn.",
        """{ "othersHaveBloodthirst": 2, "othersBloodthirstFilter": { "types": ["creature"], "colorless": true }, "abilities": [{ "trigger": "youAttack", "effects": [{ "chooseParity": true }, { "cantBlockThisTurn": { "types": ["creature"], "controller": "any", "manaValueParityChosen": true } }], "text": "When you attack, choose odd or even: creatures with a mana value of that parity can't block this turn." }] }""");

    private static CardDefinition Warden() => Make("Test Warden", "Legendary Planeswalker — Test", "{0}", null, "Colorless spells you cast cost {2} less. +1: Exile the top card of your library face down. Create a 2/2 colorless Test Spirit creature token. When that token leaves the battlefield, put the exiled card into your hand. −3: Destroy target permanent that's one or more colors.",
        """{ "abilities": [ { "spellCost": { "spells": { "colorless": true }, "amount": 2 }, "text": "Colorless spells you cast cost {2} less." }, { "cost": "+1", "effects": [ { "exileTopFaceDown": "you" }, { "tokens": 1, "token": { "name": "Test Spirit", "types": "Creature — Test Spirit", "colors": [], "power": 2, "toughness": 2 } }, { "whenLeaves": "created", "carryExiled": true, "effects": [{ "bounce": "found" }], "text": "When that token leaves the battlefield, put the exiled card into your hand." } ], "text": "+1: Exile the top card of your library face down. Create a 2/2 colorless Test Spirit creature token. When that token leaves the battlefield, put the exiled card into your hand." }, { "cost": "-3", "targets": [ { "kind": "permanent", "controller": "any", "filter": { "colors": ["W", "U", "B", "R", "G"] }, "text": "target permanent that's one or more colors" } ], "effects": [{ "destroy": "target" }], "text": "−3: Destroy target permanent that's one or more colors." } ] }""");

    private static CardDefinition Generator() => Make("Test Generator", "Artifact", "{0}", null, "{T}: You get {E}, then you may pay any amount of {E}. Create an X/X black Test Aetherborn creature token, where X is the amount paid. If you would get energy, get twice that much instead.",
        """{ "doubleEnergy": true, "abilities": [{ "cost": "{T}", "effects": [{ "getEnergy": 1 }, { "mayPayX": "Pay how much {E}?", "energy": true, "min": 1, "effects": [{ "tokens": 1, "size": "X", "token": { "name": "Test Aetherborn", "types": "Creature — Test Aetherborn", "colors": ["B"], "power": 0, "toughness": 0 } }] }], "text": "{T}: You get {E}, then you may pay one or more {E}. Create an X/X black Test Aetherborn creature token, where X is the amount paid." }] }""");

    private static CardDefinition Colossus() => Make("Test Colossus", "Creature — Test", "{4}", "4/4", "This spell costs {1} less to cast for each energy paid or lost this turn. Whenever this creature attacks, you get {E}{E}.",
        """{ "costReduction": { "amount": 0, "amountFrom": "energyPaidOrLostThisTurn" }, "abilities": [{ "trigger": "attacks", "effects": [{ "getEnergy": 2 }], "text": "Whenever this creature attacks, you get {E}{E}." }] }""");

    private static CardDefinition Spend() => Make("Test Spend", "Sorcery", "{0}", null, "Pay any amount of {E}.",
        """{ "spell": { "effects": [{ "mayPayX": "Pay how much {E}?", "energy": true, "min": 0, "effects": [] }], "text": "Pay any amount of {E}." } }""");

    private static CardDefinition Ruin() => Make("Test Scatter", "Sorcery", "{0}", null, "You get {E}, then you may pay one or more {E}. If you do, each creature you control with power equal to the amount paid gains indestructible until end of turn. Destroy all creatures.",
        """{ "spell": { "effects": [{ "getEnergy": 1 }, { "mayPayX": "Pay how much {E}?", "energy": true, "min": 1, "effects": [{ "pump": [0, 0], "what": { "each": { "types": ["creature"], "controller": "you", "minPowerFrom": "X", "maxPowerFrom": "X" } }, "keywords": ["Indestructible"] }] }, { "destroy": { "each": { "types": ["creature"] } } }], "text": "You get {E}, then you may pay one or more {E}. If you do, each creature you control with power equal to the amount paid gains indestructible until end of turn. Destroy all creatures." } }""");

    private static CardDefinition Charger() => Make("Test Charger", "Creature — Test", "{0}", "2/2", "At the beginning of combat on your turn, you may pay {E}{E}{E} to put a +1/+1 counter on this creature. Whenever this creature attacks, double its power until end of turn. Whenever this creature deals combat damage to a creature, if that creature was dealt excess damage this turn, you get {E} equal to that excess damage.",
        """{ "abilities": [{ "trigger": "beginCombat", "effects": [{ "mayPay": "Pay {E}{E}{E} to put a counter on this creature?", "energyFrom": 3, "effects": [{ "counters": 1, "what": "self" }] }], "text": "At the beginning of combat on your turn, you may pay {E}{E}{E}. If you do, put a +1/+1 counter on this creature." }, { "trigger": "attacks", "effects": [{ "doublePower": "self" }], "text": "Whenever this creature attacks, double its power until end of turn." }, { "trigger": "dealsCombatDamageToCreature", "if": { "atLeast": "triggeredExcessDamageThisTurn", "value": 1 }, "effects": [{ "getEnergy": "triggeredExcessDamageThisTurn" }], "text": "Whenever this creature deals combat damage to a creature, if that creature was dealt excess damage this turn, you get {E} equal to that excess damage." }] }""");

    private static CardDefinition Runner() => Make("Test Runner", "Creature — Test", "{0}", "3/3", "When this creature enters, you get {E}{E}{E}{E}. Whenever this creature attacks, you may pay {E}{E}. When you do, target instant or sorcery card in your graveyard gains jump-start until end of turn.",
        """{ "abilities": [{ "trigger": "enters", "effects": [{ "getEnergy": 4 }], "text": "When this creature enters, you get {E}{E}{E}{E}." }, { "trigger": "attacks", "effects": [{ "mayPay": "Pay {E}{E}?", "energyFrom": 2, "effects": [{ "whenYouDo": { "targets": [{ "kind": "graveyardCard", "controller": "you", "filter": { "types": ["instant", "sorcery"] }, "text": "target instant or sorcery card in your graveyard" }], "effects": [{ "grantJumpStart": "target" }], "text": "Target instant or sorcery card in your graveyard gains jump-start until end of turn." } }] }], "text": "Whenever this creature attacks, you may pay {E}{E}. When you do, target instant or sorcery card in your graveyard gains jump-start until end of turn." }] }""");

    private static CardDefinition Clamp() => Make("Test Clamp", "Artifact Creature — Equipment", "{0}", "2/2", "Whenever this creature attacks, you get {E}, then it gets +X/+X until end of turn, where X is the amount of {E} you have. Reconfigure: attach to another target creature you control, or unattach. Activate only as a sorcery.",
        """{ "abilities": [{ "trigger": "attacks", "effects": [{ "getEnergy": 1 }, { "pump": ["energy", "energy"], "what": "triggered" }], "text": "Whenever this creature attacks, you get {E}, then it gets +X/+X until end of turn, where X is the amount of {E} you have." }, { "trigger": "equippedAttacks", "effects": [{ "getEnergy": 1 }, { "pump": ["energy", "energy"], "what": "triggered" }], "text": "Whenever equipped creature attacks, you get {E}, then it gets +X/+X until end of turn, where X is the amount of {E} you have." }, { "cost": "{2}", "costOptions": [{ "cost": "{2}", "label": "Pay {2}" }, { "cost": "energy:3", "label": "Pay {E}{E}{E}" }], "sorcery": true, "targets": [{ "kind": "creature", "controller": "you", "filter": { "other": true }, "text": "another target creature you control" }], "effects": [{ "attach": "target", "reconfigure": true }], "text": "Reconfigure: attach to another target creature you control. Activate only as a sorcery." }, { "cost": "{2}", "costOptions": [{ "cost": "{2}", "label": "Pay {2}" }, { "cost": "energy:3", "label": "Pay {E}{E}{E}" }], "sorcery": true, "activateIf": "attachedToCreature", "effects": [{ "unattach": "self" }], "text": "Reconfigure: unattach this equipment. Activate only as a sorcery and only if it's attached to a creature." }] }""", "Reconfigure");

    private static CardDefinition Hopper() => Make("Test Hopper", "Creature — Test", "{0}", "2/2", "This creature gets +10/+10 for each player who has lost the game. Whenever this creature deals combat damage to a player, you may mill that many cards. Put any number of land cards milled this way onto the battlefield tapped.",
        """{ "abilities": [{ "static": { "affects": "self", "pump": [{ "quantity": "playersWhoLostTheGame", "times": 10 }, { "quantity": "playersWhoLostTheGame", "times": 10 }] }, "text": "This creature gets +10/+10 for each player who has lost the game." }, { "trigger": "combatDamageToPlayer", "effects": [{ "may": "Mill that many cards?", "effects": [{ "mill": "triggerAmount" }, { "takeMilled": { "types": ["land"] }, "count": 99, "to": "battlefield", "tapped": true }] }], "text": "Whenever this creature deals combat damage to a player, you may mill that many cards. Put any number of land cards milled this way onto the battlefield tapped." }] }""");

    private static CardDefinition Lecturer() => Make("Test Lecturer", "Creature — Test", "{0}", "1/1", "Creature spells you cast have demonstrate.",
        """{ "spellsHaveDemonstrate": { "types": ["creature"] }, "abilities": [] }""");

    private static CardDefinition Megabeast() => Make("Test Megabeast", "Creature — Test", "{0}", "5/5", "When this creature enters, you may destroy up to three target noncreature permanents. For each permanent put into a graveyard this way, its controller creates a 3/3 green Test Elephant creature token.",
        $$"""{ "abilities": [{ "trigger": "enters", "targetRule": "allDifferent", "targets": [{{NoncreatureTarget}}, {{NoncreatureTarget}}, {{NoncreatureTarget}}], "effects": [{ "may": "Destroy the targets?", "effects": [{ "destroy": "eachTarget" }, { "tokens": 1, "for": "eachDestroyedToGraveyardController", "token": { "name": "Test Elephant", "types": "Creature — Test Elephant", "colors": ["G"], "power": 3, "toughness": 3 } }] }], "text": "When this creature enters, you may destroy up to three target noncreature permanents. For each permanent put into a graveyard this way, its controller creates a 3/3 green Test Elephant creature token." }] }""");

    private const string NoncreatureTarget = """{ "kind": "permanent", "controller": "any", "optional": true, "filter": { "not": ["creature"] }, "text": "up to three target noncreature permanents" }""";

    private static CardDefinition Thorncrest() => Make("Test Thorncrest", "Creature — Test", "{0}", "1/1", "As this creature enters, choose an opponent. If a source you control would deal damage to the chosen opponent, it deals double that damage instead.",
        """{ "chooseOnEnter": "player", "doublesDamageToChosenPlayer": true, "abilities": [] }""");

    private static CardDefinition Wastes() => Make("Test Wastes", "Land", "{0}", null, "{T}: Add {C}.", """{ "tapForMana": "{C}" }""");

    private static CardDefinition Redeemer() => Make("Test Redeemer", "Creature — Test", "{0}", "3/3", "When you cast this spell, you may pay {C}. If you do, create a 1/1 colorless Test Scion creature token for each nontoken creature that died under your control this turn. Those tokens have \"Sacrifice this token: Add {C}.\"",
        """{ "abilities": [{ "trigger": "castThis", "effects": [{ "mayPay": "Pay {C}?", "mana": "{C}", "effects": [{ "tokens": "yourNontokenCreaturesDiedThisTurn", "token": { "name": "Test Scion", "types": "Creature — Test Scion", "power": 1, "toughness": 1, "colors": [], "abilities": [{ "cost": "sacrifice", "effects": [{ "addMana": "{C}" }], "text": "Sacrifice this token: Add {C}." }], "text": "Sacrifice this token: Add {C}." } }] }], "text": "When you cast this spell, you may pay {C}. If you do, create a 1/1 colorless Test Scion creature token for each nontoken creature that died under your control this turn." }] }""");

    private static CardDefinition Suffer() => Make("Test Suffer", "Sorcery", "{X}{B}", null, "Exile X target cards from target player's graveyard. For each card exiled this way, that player loses 1 life and you gain 1 life.",
        """{ "spell": { "targetRule": "targetPlayersGraveyard", "targets": ["player", { "kind": "graveyardCard", "controller": "any", "countOf": "X", "text": "X target cards from target player's graveyard" }], "effects": [{ "exile": "eachTarget" }, { "loseLife": { "exiled": {} }, "who": "target" }, { "gainLife": { "exiled": {} } }], "text": "Exile X target cards from target player's graveyard. For each card exiled this way, that player loses 1 life and you gain 1 life." } }""");

    private static CardDefinition Snuffer() => Make("Test Snuffer", "Creature — Test", "{0}", "2/2", "Flash. When this creature enters, you may put two cards your opponents own from exile into their owners' graveyards. If you do, counter target spell.",
        """{ "abilities": [{ "trigger": "enters", "targets": ["spell"], "effects": [{ "mayPay": "Put two cards your opponents own from exile into their graveyards?", "cost": { "process": 2 }, "effects": [{ "counter": "target" }] }], "text": "When this creature enters, you may put two cards your opponents own from exile into their owners' graveyards. If you do, counter target spell." }] }""", "Flash");

    private static CardDefinition Overseer() => Make("Test Overseer", "Creature — Test", "{0}", "3/3", "When you cast this spell, for each opponent, gain control of up to one target creature that player controls until end of turn. Untap those creatures. They gain trample, haste, and annihilator 1 until end of turn.",
        """{ "abilities": [{ "trigger": "castThis", "targetRule": "differentControllers", "targets": [{ "kind": "creature", "controller": "opponent", "optional": true, "upTo": "opponentCount", "text": "for each opponent, up to one target creature that player controls" }], "effects": [{ "gainControl": "eachTarget", "untilEndOfTurn": true }, { "untap": "eachTarget" }, { "become": "eachTarget", "keywords": ["Trample", "Haste"], "abilities": [{ "trigger": "attacks", "effects": [{ "sacrifice": 1, "filter": {}, "who": "triggeredPlayer" }], "text": "Annihilator 1." }] }], "text": "When you cast this spell, for each opponent, gain control of up to one target creature that player controls until end of turn. Untap those creatures. They gain trample, haste, and annihilator 1 until end of turn." }] }""");

    private static CardDefinition Cultist() => Make("Test Cultist", "Creature — Test", "{0}", "1/1", "When you cast this spell, remove all counters from up to one target permanent or opponent. The next spell you cast this turn costs {1} less to cast for each counter removed this way.",
        """{ "abilities": [{ "trigger": "castThis", "targets": [{ "kind": "permanentOrPlayer", "optional": true, "playerOpponent": true, "text": "up to one target permanent or opponent" }], "effects": [{ "removeAllCounters": "target" }, { "spellsCostLessThisTurn": { "filter": {}, "amount": "countersRemovedThisWay", "next": true } }], "text": "When you cast this spell, remove all counters from up to one target permanent or opponent. The next spell you cast this turn costs {1} less to cast for each counter removed this way." }] }""");

    private static CardDefinition Aberration() => Make("Test Aberration", "Creature — Test", "{0}", "3/3", "When this creature enters, sacrifice any number of creatures each with base power or toughness 1 or less. Create that many 4/4 colorless Test Angel creature tokens with flying and vigilance.",
        """{ "abilities": [{ "trigger": "enters", "effects": [{ "sacrificeAnyNumber": { "types": ["creature"], "basePowerOrToughnessAtMost": 1 } }, { "tokens": "sacrificedThisWay", "token": { "name": "Test Angel", "types": "Creature — Test Angel", "colors": [], "power": 4, "toughness": 4, "keywords": ["Flying", "Vigilance"] } }], "text": "When this creature enters, sacrifice any number of creatures each with base power or toughness 1 or less. Create that many 4/4 colorless Test Angel creature tokens with flying and vigilance." }] }""");

    private static CardDefinition Probe() => Make("Test Probe", "Creature — Test", "{0}", "2/2", "Whenever this creature deals combat damage to a player, that player exiles cards from the top of their library until a nonland card is exiled. You may cast that card by paying life equal to its mana value rather than its mana cost.",
        """{ "abilities": [{ "trigger": "combatDamageToPlayer", "effects": [{ "revealUntil": { "not": ["land"] }, "from": "triggeredPlayer", "castFree": true, "castForLife": true, "rest": "exile" }], "text": "Whenever this creature deals combat damage to a player, that player exiles cards from the top of their library until a nonland card is exiled. You may cast that card by paying life equal to its mana value rather than its mana cost." }] }""");

    private static CardDefinition Stone() => Make("Test Stone", "Artifact", "{0}", null, "{4}, {T}: Put a fate counter on target permanent. {5}, {T}, Sacrifice this artifact: Destroy each nonland permanent without a fate counter on it, then remove all fate counters from all permanents.",
        """{ "abilities": [{ "cost": "{4}, {T}", "targets": ["permanent"], "effects": [{ "counters": 1, "kind": "fate", "what": "target" }], "text": "{4}, {T}: Put a fate counter on target permanent." }, { "cost": "{5}, {T}, sacrifice", "effects": [{ "destroy": { "each": { "controller": "any", "not": ["land"], "noCounterKind": "fate" } } }, { "removeAllCounters": { "each": { "controller": "any" } }, "kind": "fate" }], "text": "{5}, {T}, Sacrifice this artifact: Destroy each nonland permanent without a fate counter on it, then remove all fate counters from all permanents." }] }""");

    private static CardDefinition Hourglass() => Make("Test Hourglass", "Artifact", "{0}", null, "{T}: Add {W}. Put a time counter on this artifact. {T}, Remove X time counters from this artifact and exile it: Return each nonland permanent card with mana value X from your graveyard to the battlefield. Activate only as a sorcery.",
        """{ "abilities": [{ "cost": "{T}", "effects": [{ "addMana": "{W}" }, { "counters": 1, "kind": "time", "what": "self" }], "text": "{T}: Add {W}. Put a time counter on this artifact." }, { "cost": "{T}, removeCounters:X:time, exile", "sorcery": true, "effects": [{ "reanimateAll": { "types": ["artifact", "creature", "enchantment", "planeswalker", "battle"], "manaValueIsX": true } }], "text": "{T}, Remove X time counters from this artifact and exile it: Return each nonland permanent card with mana value X from your graveyard to the battlefield. Activate only as a sorcery." }] }""");

    private static CardDefinition Watcher() => Make("Test Watcher", "Creature — Test", "{0}", "0/4", "Whenever a Test Shapeling permanent card is put into your graveyard from anywhere other than the battlefield, put it onto the battlefield. Whenever one or more creatures you control deal combat damage to a player, create a Test Growth token.",
        """{ "abilities": [{ "trigger": "cardPutIntoYourGraveyard", "notFromZone": "battlefield", "filter": { "subtype": "Shapeling", "types": ["artifact", "creature", "enchantment", "planeswalker", "battle", "land"] }, "effects": [{ "reanimate": "triggered" }], "text": "Whenever a Test Shapeling permanent card is put into your graveyard from anywhere other than the battlefield, put it onto the battlefield." }, { "trigger": "creatureCombatDamageToPlayer", "batchedPerPlayer": true, "effects": [{ "tokens": 1, "token": { "name": "Test Growth", "types": "Creature — Test Shapeling", "colors": ["G"], "power": 0, "toughness": 1, "powerFrom": "cardTypesInAllGraveyards", "toughnessFrom": { "sum": ["cardTypesInAllGraveyards", 1] } } }], "text": "Whenever one or more creatures you control deal combat damage to a player, create a Test Growth token." }] }""");

    private static CardDefinition Sage() => Make("Test Aether Sage", "Creature — Test", "{3}", "3/3", "Whenever this creature attacks, create a tapped and attacking token that's a copy of up to one other target nontoken creature you control. You get {E}{E}. At the beginning of the next end step, sacrifice that token unless you pay an amount of {E} equal to its mana value.",
        """{ "abilities": [{ "trigger": "attacks", "targets": [{ "kind": "creature", "controller": "you", "optional": true, "filter": { "other": true, "token": false }, "text": "up to one other target nontoken creature you control" }], "effects": [{ "copy": "target", "tapped": true, "attacking": true, "atNextEndStep": [{ "mayPay": "Pay {E} equal to the token's mana value to keep it?", "energyFrom": { "manaValue": "triggered" }, "effects": [], "else": [{ "sacrificeIt": "triggered" }] }] }, { "getEnergy": 2 }], "text": "Whenever this creature attacks, create a tapped and attacking token that's a copy of up to one other target nontoken creature you control. You get {E}{E}. At the beginning of the next end step, sacrifice that token unless you pay an amount of {E} equal to its mana value." }] }""");

    private static CardDefinition MirrorField() => Make("Test Mirror Field", "Land", "{0}", null, "This land enters as a copy of a land you control, and it's also an enchantment.",
        """{ "entersAsCopy": { "types": ["land"] }, "entersAsCopyAddTypes": ["enchantment"], "abilities": [] }""");

    private static CardDefinition Shifter() => Make("Test Shifter", "Creature — Test", "{0}", "1/1", "Whenever this creature deals combat damage to a player, you get that much {E}. At the beginning of combat on your turn, you may pay {E}{E}. When you do, this creature becomes a copy of another target creature you control, except it keeps this ability.",
        """{ "abilities": [{ "trigger": "combatDamageToPlayer", "effects": [{ "getEnergy": "triggerAmount" }], "text": "Whenever this creature deals combat damage to a player, you get that much {E}." }, { "trigger": "beginCombat", "effects": [{ "mayPay": "Pay {E}{E}?", "energyFrom": 2, "effects": [{ "whenYouDo": { "targets": [{ "kind": "creature", "controller": "you", "filter": { "other": true }, "text": "another target creature you control" }], "effects": [{ "becomeCopy": "self", "target": "target", "lasting": true, "keepPrintedAbilities": true }], "text": "This creature becomes a copy of another target creature you control, except it keeps this ability." } }] }], "text": "At the beginning of combat on your turn, you may pay {E}{E}. When you do, this creature becomes a copy of another target creature you control, except it keeps this ability." }] }""");

    private static CardDefinition Chooser() => Make("Test Chooser", "Creature — Test", "{0}", "1/1", "When you cast this spell, for each opponent, choose a creature that player controls. Create a token that's a copy of one of those creatures, except its power is equal to the total power of those creatures, its toughness is equal to their total toughness, and it's a colorless Abyssal creature.",
        """{ "abilities": [{ "trigger": "castThis", "effects": [{ "choose": { "types": ["creature"], "controller": "opponent" }, "perOpponent": true }, { "copy": "chosen", "oneOf": true, "setPowerFrom": "chosenTotalPower", "setToughnessFrom": "chosenTotalToughness", "setColors": [], "setTypes": ["creature"], "setSubtypes": ["Abyssal"] }], "text": "When you cast this spell, for each opponent, choose a creature that player controls. Create a token that's a copy of one of those creatures, except its power is equal to the total power of those creatures, its toughness is equal to their total toughness, and it's a colorless Abyssal creature." }] }""");

    // Commander choices: fabricate, bloodthirst and parity

    [Theory]
    [InlineData(true, 1, 0)] // the controller puts the counter on the creature
    [InlineData(false, 0, 1)] // the controller creates a Servo instead
    public async Task AFabricateGrantedToOtherNontokenCreaturesPutsCountersOnTheCreatureOrMakesAServo(bool counters, int counterCount, int servos)
    {
        var s = new Scenario();
        s.Add(P0, Armorer());
        var bear = s.InHand(P0, Vanilla("Test Bear", "{0}", "Bear", 2, 2));
        s.Attacker.YesNo = (_, _) => counters;
        NoAttacks(s);
        s.Attacker.Act = (_, legal) => Cast(bear)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn(2);

        Assert.Equal(counterCount, s.Card(bear).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(servos, s.Game.State.PermanentsControlledBy(P0).Count(c => c.Name == "Servo"));
    }

    [Fact]
    public async Task TheCreatureGivingTheGrantDoesNotFabricateItself()
    {
        var s = new Scenario();
        var armorer = s.InHand(P0, Armorer());
        s.Attacker.YesNo = (_, _) => true;
        NoAttacks(s);
        s.Attacker.Act = (_, legal) => Cast(armorer)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn(2);

        Assert.Equal(0, s.Card(armorer).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(0, s.Game.State.PermanentsControlledBy(P0).Count(c => c.Name == "Servo"));
    }

    [Theory]
    [InlineData(true, 2)] // an opponent was dealt damage this turn: two counters
    [InlineData(false, 0)] // no damage this turn: no counters
    public async Task AColorlessCreatureEntersWithTwoCountersWhenAnOpponentWasDealtDamageThisTurn(bool attacked, int counters)
    {
        var s = new Scenario();
        s.Add(P0, Parity());
        s.Add(P0, Vanilla("Test Raider", "{0}", "Raider", 2, 2));
        var drone = s.InHand(P0, Vanilla("Test Drone", "{0}", "Drone", 1, 1));
        s.Attacker.Attack = (_, attackers, defenders) => attacked ? attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList() : new List<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => s.Game.State.Step == Step.PostcombatMain ? Cast(drone)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        await s.RunUntilTurn(2);

        Assert.Equal(counters, s.Card(drone).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task AColoredCreatureEntersWithoutCountersEvenAfterDamageToAnOpponent()
    {
        var s = new Scenario();
        s.Add(P0, Parity());
        s.Add(P0, Vanilla("Test Raider", "{0}", "Raider", 2, 2));
        s.Add(P0, GenericCards.Forest);
        var bear = s.InHand(P0, Vanilla("Test Green Bear", "{G}", "Bear", 2, 2));
        s.Attacker.Act = (_, legal) => s.Game.State.Step == Step.PostcombatMain ? Cast(bear)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        await s.RunUntilTurn(2);

        Assert.Equal(0, s.Card(bear).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(1, true)] // even chosen: odd creatures can block, even ones can't
    [InlineData(0, false)] // odd chosen: even creatures can block, odd ones can't
    public async Task ACreatureWhoseManaValueMatchesTheChosenParityCantBlockThisTurn(int choice, bool oddMayBlock)
    {
        var s = new Scenario();
        s.Add(P0, Parity());
        s.Add(P0, Vanilla("Test Raider", "{0}", "Raider", 2, 2));
        var odd = s.Add(P1, Vanilla("Test Odd Wall", "{1}", "Wall", 1, 3));
        var even = s.Add(P1, Vanilla("Test Even Wall", "{G}{G}", "Wall", 1, 3));
        s.Attacker.Option = (_, _) => choice; // 0 odd, 1 even
        var possible = new List<CardId>();
        s.Defender.Block = (_, blockers, _) =>
        {
            possible.AddRange(blockers);
            return new List<BlockDeclaration>();
        };
        await s.RunUntilTurn(2);

        Assert.Equal(oddMayBlock, possible.Contains(odd));
        Assert.Equal(!oddMayBlock, possible.Contains(even));
    }

    [Fact]
    public async Task ATokenLeavingTheBattlefieldPutsTheCardExiledWithItIntoHand()
    {
        var s = new Scenario();
        var warden = s.Add(P0, Warden());
        s.Card(warden).Counters[CounterKind.Loyalty] = 2; // setup permanents don't get their entering counters
        var hidden = s.Game.SetupInLibrary(P0, Vanilla("Test Hidden", "{0}", "Hidden", 1, 1));
        var sweep = s.InHand(P0, Sweep("Test Sweep"));
        var restacked = false;
        var activated = false;
        // The returned card would make the hand too big at the cleanup step, so another card is discarded.
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Id != hidden).Take(count).Select(c => c.Id).ToList();
        NoAttacks(s);
        s.Attacker.Act = (_, legal) =>
        {
            if (!restacked)
            {
                restacked = true;
                s.Restack(P0, hidden); // the top card is exiled by the +1
            }
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (!activated)
            {
                if (Activate(warden)(legal) is not { } plus) return PassPriority.Instance;
                activated = true;
                return plus;
            }
            return Cast(sweep)(legal) ?? PassPriority.Instance; // the token dies once the +1 has resolved
        };
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Hand, s.Card(hidden).Zone);
        Assert.Equal(0, s.Game.State.PermanentsControlledBy(P0).Count(c => c.Name == "Test Spirit"));
    }

    // Energy, costs, equipment

    [Fact]
    public async Task ADoubledEnergyGainPaysForAnXSizedToken()
    {
        var s = new Scenario();
        var generator = s.Add(P0, Generator());
        s.Attacker.Number = (_, _) => 2; // pay two of the doubled energy
        NoAttacks(s);
        var activated = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (activated || s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (Activate(generator)(legal) is not { } act) return PassPriority.Instance;
            activated = true;
            return act;
        };
        await s.RunUntilTurn(2);

        var token = s.Game.State.PermanentsControlledBy(P0).Single(c => c.Name == "Test Aetherborn");
        Assert.Equal(2, token.Power);
        Assert.Equal(2, token.Toughness);
        Assert.Equal(0, s.Game.State.GetPlayer(P0).Energy); // the doubled two were paid
    }

    [Theory]
    [InlineData(2, true)] // two energy paid: the creature costs {2}, which the two Mountains pay
    [InlineData(0, false)] // nothing paid: the creature still costs {4}
    public async Task ACostReductionForEnergyPaidThisTurnLowersTheCreatureCost(int paid, bool cast)
    {
        var s = new Scenario();
        s.Game.State.GetPlayer(P0).Energy = 2;
        s.Lands(P0, 2);
        var spend = s.InHand(P0, Spend());
        var colossus = s.InHand(P0, Colossus());
        var spent = false;
        s.Attacker.Number = (_, _) => paid;
        NoAttacks(s);
        s.Attacker.Act = (_, legal) =>
        {
            if (!spent)
            {
                if (Cast(spend)(legal) is not { } spendAction) return PassPriority.Instance;
                spent = true;
                return spendAction;
            }
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            return Cast(colossus)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn(2);

        Assert.Equal(cast ? Zone.Battlefield : Zone.Hand, s.Card(colossus).Zone);
    }

    [Fact]
    public async Task AnXPaidRuinGivesIndestructibleOnlyToYourCreaturesWithThatPower()
    {
        var s = new Scenario();
        s.Game.State.GetPlayer(P0).Energy = 1;
        var two = s.Add(P0, Vanilla("Test Two", "{0}", "Two", 2, 2));
        var three = s.Add(P0, Vanilla("Test Three", "{0}", "Three", 3, 3));
        var foe = s.Add(P1, Vanilla("Test Foe", "{0}", "Foe", 2, 2));
        var ruin = s.InHand(P0, Ruin());
        s.Attacker.Number = (_, _) => 2; // pay two energy: the power two creatures are spared
        NoAttacks(s);
        s.Attacker.Act = (_, legal) => Cast(ruin)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Battlefield, s.Card(two).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(three).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(foe).Zone);
    }

    [Fact]
    public async Task ACreatureWithoutExcessDamageTriggersNothing()
    {
        var s = new Scenario();
        s.Add(P0, Charger());
        var wall = s.Add(P1, Vanilla("Test Wall", "{0}", "Wall", 1, 4));
        s.Defender.Block = (_, _, attackers) => new List<BlockDeclaration> { new BlockDeclaration(wall, attackers[0]) };
        int triggered = 0;
        s.Game.EventRaised += e => { if (e is AbilityTriggered t && t.Text.Contains("excess")) triggered++; };
        await s.RunUntilTurn(2);

        Assert.Equal(0, s.Game.State.GetPlayer(P0).Energy);
        Assert.Equal(0, triggered);
    }

    [Fact]
    public async Task AnExcessDamageCreatureTriggerGetsEnergyForTheExcessDamage()
    {
        var s = new Scenario();
        var electro = s.Add(P0, Charger());
        var wall = s.Add(P1, Vanilla("Test Wall", "{0}", "Wall", 1, 1));
        s.Defender.Block = (_, _, attackers) => new List<BlockDeclaration> { new BlockDeclaration(wall, attackers[0]) };
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Graveyard, s.Card(wall).Zone);
        Assert.Equal(3, s.Game.State.GetPlayer(P0).Energy); // four damage (doubled power) to a one-toughness creature: three excess
        Assert.Equal(2, s.Card(electro).Power); // the doubled power ends with the turn
    }

    [Fact]
    public async Task AJumpStartGrantedByEnergyLetsYouCastTheCardByDiscardingAndExilesItAfterwards()
    {
        var s = new Scenario();
        s.Game.State.GetPlayer(P0).Energy = 2;
        var runner = s.Add(P0, Runner());
        var zap = PutInZone(s, P0, GainOne("Test Zap", "Instant", "{0}"), Zone.Graveyard);
        var spare = s.InHand(P0, Vanilla("Test Spare", "{0}", "Spare", 1, 1));
        var cast = false;
        AttackWith(s, runner);
        s.Attacker.Act = (_, legal) =>
        {
            if (cast || s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (Cast(zap)(legal) is not { } act) return PassPriority.Instance;
            cast = true;
            return act;
        };
        await s.RunUntilTurn(2);

        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life); // the jump-start spell resolved
        Assert.Equal(Zone.Exile, s.Card(zap).Zone); // exiled instead of going to the graveyard
        Assert.Equal(Zone.Graveyard, s.Card(spare).Zone); // the discarded card
        Assert.Equal(0, s.Game.State.GetPlayer(P0).Energy);
    }

    [Theory]
    [InlineData(true)] // paid with two mana
    [InlineData(false)] // paid with three energy
    public async Task AReconfigureEquipmentAttachesToACreatureAndStopsBeingACreature(bool withMana)
    {
        var s = new Scenario();
        var clamp = s.Add(P0, Clamp());
        var carrier = s.Add(P0, Vanilla("Test Carrier", "{0}", "Carrier", 2, 2));
        if (withMana) s.Lands(P0, 2);
        else s.Game.State.GetPlayer(P0).Energy = 3;
        var attached = false;
        NoAttacks(s);
        s.Attacker.Act = (_, legal) =>
        {
            if (attached || s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (LastActivation(clamp)(legal) is not { } act) return PassPriority.Instance;
            attached = true;
            return act;
        };
        await s.RunUntilTurn(2);

        Assert.Equal(carrier, s.Card(clamp).AttachedTo);
        Assert.False(s.Card(clamp).IsCreature);
        if (withMana) Assert.Equal(2, s.Game.State.PermanentsControlledBy(P0).Count(c => c.Is(CardType.Land) && c.Tapped));
        else Assert.Equal(0, s.Game.State.GetPlayer(P0).Energy);
    }

    [Fact]
    public async Task AnAttachedEquipmentCanBeUnattachedAndIsACreatureAgain()
    {
        var s = new Scenario();
        var clamp = s.Add(P0, Clamp());
        s.Add(P0, Vanilla("Test Carrier", "{0}", "Carrier", 2, 2));
        s.Lands(P0, 4);
        var attached = false;
        var detached = false;
        NoAttacks(s);
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (!attached)
            {
                if (LastActivation(clamp)(legal) is not { } attach) return PassPriority.Instance;
                attached = true;
                return attach;
            }
            if (detached || LastActivation(clamp)(legal) is not { } detach) return PassPriority.Instance;
            detached = true;
            return detach;
        };
        await s.RunUntilTurn(2);

        Assert.Null(s.Card(clamp).AttachedTo);
        Assert.True(s.Card(clamp).IsCreature);
    }

    // Cards from graveyards and libraries, damage and milling

    [Fact]
    public async Task ACreatureDealingCombatDamageMillsThatManyAndPutsMilledLandsOntoTheBattlefieldTapped()
    {
        var s = new Scenario();
        var hopper = s.Add(P0, Hopper());
        var land = s.Game.SetupInLibrary(P0, GenericCards.Forest);
        var spell = s.Game.SetupInLibrary(P0, Vanilla("Test Ghost", "{0}", "Ghost", 1, 1));
        var restacked = false;
        s.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(o => o.Id).ToList();
        s.Attacker.Act = (_, _) =>
        {
            if (!restacked)
            {
                restacked = true;
                s.Restack(P0, land, spell); // both are milled: the land goes to the battlefield, the spell stays
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Battlefield, s.Card(land).Zone);
        Assert.True(s.Card(land).Tapped);
        Assert.Equal(Zone.Graveyard, s.Card(spell).Zone);
        Assert.Equal(2, s.Card(hopper).Power); // no player has lost the game
    }

    [Fact]
    public async Task ACreatureGetsTenPowerAndToughnessForEachPlayerWhoHasLostTheGame()
    {
        var seats = new[] { new TestController(), new TestController(), new TestController() };
        var game = Table(seats);
        var hopper = game.SetupPermanent(P0, Hopper());
        game.State.GetPlayer(P2).HasLost = true;
        seats[0].Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await RunUntil(game, 2);

        Assert.Equal(12, game.State.GetCard(hopper).Power);
        Assert.Equal(12, game.State.GetCard(hopper).Toughness);
    }

    [Fact]
    public async Task ACreatureSpellYouCastIsCopiedForYouAndTheOpponentYouChooseCopiesItToo()
    {
        var s = new Scenario();
        s.Add(P0, Lecturer());
        var ally = s.InHand(P0, Vanilla("Test Ally", "{0}", "Ally", 2, 2));
        NoAttacks(s);
        s.Attacker.Act = (_, legal) => Cast(ally)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn(2);

        Assert.Equal(2, s.Game.State.PermanentsControlledBy(P0).Count(c => c.Name == "Test Ally")); // the spell and your copy
        Assert.Equal(1, s.Game.State.PermanentsControlledBy(P1).Count(c => c.Name == "Test Ally")); // the opponent you chose copies it too
    }

    [Fact]
    public async Task EachNoncreaturePermanentDestroyedMakesAnElephantForItsController()
    {
        var s = new Scenario();
        var gadget = s.Add(P1, Make("Test Gadget", "Artifact", "{0}", null, "", null));
        var gadgetTwo = s.Add(P1, Make("Test Gadget Two", "Artifact", "{0}", null, "", null));
        var charm = s.Add(P0, Make("Test Charm", "Artifact", "{0}", null, "", null));
        var megabeast = s.InHand(P0, Megabeast());
        s.Attacker.Targets = (_, _) => new[] { Target.Of(gadget), Target.Of(gadgetTwo), Target.Of(charm) };
        NoAttacks(s);
        s.Attacker.Act = (_, legal) => Cast(megabeast)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Graveyard, s.Card(gadget).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(gadgetTwo).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(charm).Zone);
        Assert.Equal(2, s.Game.State.PermanentsControlledBy(P1).Count(c => c.Name == "Test Elephant")); // one for each permanent of theirs
        Assert.Equal(1, s.Game.State.PermanentsControlledBy(P0).Count(c => c.Name == "Test Elephant"));
    }

    [Fact]
    public async Task AnUpToThreeTargetsCanBeFewerThanThree()
    {
        var s = new Scenario();
        var gadget = s.Add(P1, Make("Test Gadget", "Artifact", "{0}", null, "", null));
        var megabeast = s.InHand(P0, Megabeast());
        s.Attacker.Targets = (_, _) => new[] { Target.Of(gadget), default, default }; // up to three: one is chosen
        NoAttacks(s);
        s.Attacker.Act = (_, legal) => Cast(megabeast)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Graveyard, s.Card(gadget).Zone);
        Assert.Equal(1, s.Game.State.PermanentsControlledBy(P1).Count(c => c.Name == "Test Elephant"));
    }

    [Fact]
    public async Task DamageFromYourSourcesToTheChosenOpponentIsDoubled()
    {
        var s = new Scenario();
        s.Add(P0, Vanilla("Test Raider", "{0}", "Raider", 2, 2));
        var thorncrest = s.InHand(P0, Thorncrest());
        s.Attacker.Option = (_, request) => request.Options.ToList().IndexOf("Defender");
        s.Attacker.Act = (_, legal) => Cast(thorncrest)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn(2);

        Assert.Equal(16, s.Game.State.GetPlayer(P1).Life); // the raider's two damage, doubled
    }

    [Fact]
    public async Task ACastTriggerMakesAScionForEachNontokenCreatureOfYoursThatDiedThisTurn()
    {
        var s = new Scenario();
        s.Add(P0, Wastes());
        var fallen = s.Add(P0, Vanilla("Test Fallen", "{0}", "Fallen", 1, 1));
        var sweep = s.InHand(P0, Sweep("Test Sweep"));
        var redeemer = s.InHand(P0, Redeemer());
        var swept = false;
        NoAttacks(s);
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (!swept)
            {
                if (Cast(sweep)(legal) is not { } sweepCast) return PassPriority.Instance;
                swept = true;
                return sweepCast;
            }
            return Cast(redeemer)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Graveyard, s.Card(fallen).Zone);
        Assert.Equal(1, s.Game.State.PermanentsControlledBy(P0).Count(c => c.Name == "Test Scion"));
    }

    [Fact]
    public async Task XTargetCardsExiledFromAGraveyardCostTheirOwnerLifeAndGainYouLife()
    {
        var s = new Scenario();
        s.Add(P0, GenericCards.Swamp);
        s.Add(P0, GenericCards.Swamp);
        s.Add(P0, GenericCards.Swamp);
        var first = PutInZone(s, P1, Vanilla("Test Ash", "{0}", "Ash", 1, 1), Zone.Graveyard);
        var second = PutInZone(s, P1, Vanilla("Test Ember", "{0}", "Ember", 1, 1), Zone.Graveyard);
        var kept = PutInZone(s, P1, Vanilla("Test Cinder", "{0}", "Cinder", 1, 1), Zone.Graveyard);
        var suffer = s.InHand(P0, Suffer());
        s.Attacker.Number = (_, _) => 2; // X is two
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1), Target.Of(first), Target.Of(second) };
        NoAttacks(s);
        s.Attacker.Act = (_, legal) => Cast(suffer)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Exile, s.Card(first).Zone);
        Assert.Equal(Zone.Exile, s.Card(second).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(kept).Zone);
        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life);
        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life);
    }

    [Theory]
    [InlineData(2, 20)] // two cards in the opponent's exile: the cost is paid and the spell is countered
    [InlineData(1, 21)] // one card: the cost can't be paid and the spell resolves
    public async Task AnOpponentsExiledCardsPayTheCostOfCounteringASpell(int exiled, int life)
    {
        var s = new Scenario();
        var zap = s.InHand(P0, GainOne("Test Zap", "Instant", "{0}"));
        var snuffer = s.InHand(P0, Snuffer());
        for (int i = 0; i < exiled; i++) PutInZone(s, P1, Vanilla($"Test Exiled {i}", "{0}", "Exiled", 1, 1), Zone.Exile);
        var zapCast = false;
        NoAttacks(s);
        s.Attacker.Act = (_, legal) =>
        {
            if (!zapCast)
            {
                if (Cast(zap)(legal) is not { } zapAction) return PassPriority.Instance;
                zapCast = true;
                return zapAction;
            }
            return Cast(snuffer)(legal) ?? PassPriority.Instance; // flash: cast in response
        };
        await s.RunUntilTurn(2);

        Assert.Equal(life, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(life == 20 ? 2 : 0, s.Game.State.GetPlayer(P1).Graveyard.Count);
    }

    [Fact]
    public async Task ACreatureStolenUntilEndOfTurnAttacksWithAnnihilatorAndReturnsAfterward()
    {
        var s = new Scenario();
        var brute = s.Add(P1, Vanilla("Test Brute", "{0}", "Brute", 2, 2));
        var relic = s.Add(P1, Make("Test Relic", "Artifact", "{0}", null, "", null));
        var overseer = s.InHand(P0, Overseer());
        s.Attacker.Targets = (_, _) => new[] { Target.Of(brute) };
        AttackWith(s, brute);
        s.Attacker.Act = (_, legal) => Cast(overseer)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn(2);

        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life); // the stolen creature's two damage
        Assert.Equal(Zone.Graveyard, s.Card(relic).Zone); // annihilator: the defending player sacrificed their only other permanent
        Assert.Equal(P1, s.Card(brute).Controller); // the control ends with the turn
    }

    [Fact]
    public async Task RemovedEnergyFromAnOpponentMakesYourNextSpellCostLessThisTurn()
    {
        var s = new Scenario();
        s.Game.State.GetPlayer(P1).Energy = 3;
        var cultist = s.InHand(P0, Cultist());
        var big = s.InHand(P0, Vanilla("Test Big", "{3}", "Big", 3, 3));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        NoAttacks(s);
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            return Cast(cultist)(legal) ?? Cast(big)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn(2);

        Assert.Equal(0, s.Game.State.GetPlayer(P1).Energy);
        Assert.Equal(Zone.Battlefield, s.Card(big).Zone); // the three removed counters make it cost nothing
    }

    // Sacrifice, fate and time counters, and milled creatures

    [Fact]
    public async Task EachSacrificedSmallCreatureMakesAFourFourAngelToken()
    {
        var s = new Scenario();
        var mite = s.Add(P0, Vanilla("Test Mite", "{0}", "Mite", 1, 1));
        var mite2 = s.Add(P0, Vanilla("Test Mite", "{0}", "Mite", 1, 1));
        var giant = s.Add(P0, Vanilla("Test Giant", "{0}", "Giant", 3, 3));
        var aberration = s.InHand(P0, Aberration());
        s.Attacker.Choose = (_, request) => request.Options.Where(o => o.Name == "Test Mite").Select(o => o.Id).ToList();
        NoAttacks(s);
        s.Attacker.Act = (_, legal) => Cast(aberration)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Graveyard, s.Card(mite).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(mite2).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(giant).Zone); // toughness three: not sacrificed
        var angels = s.Game.State.PermanentsControlledBy(P0).Where(c => c.Name == "Test Angel").ToList();
        Assert.Equal(2, angels.Count);
        Assert.All(angels, a => Assert.True(a.Power == 4 && a.Toughness == 4));
    }

    [Fact]
    public async Task ANonlandExiledFromTheOpponentsLibraryIsCastForLife()
    {
        var s = new Scenario();
        var mindrender = s.Add(P0, Probe());
        var land = s.Game.SetupInLibrary(P1, GenericCards.Forest);
        var hound = s.Game.SetupInLibrary(P1, Vanilla("Test Hound", "{2}{G}", "Hound", 3, 3));
        var restacked = false;
        s.Attacker.Act = (_, _) =>
        {
            if (!restacked)
            {
                restacked = true;
                s.Restack(P1, land, hound); // the land is exiled, then the nonland card
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Battlefield, s.Card(hound).Zone);
        Assert.Equal(P0, s.Card(hound).Controller);
        Assert.Equal(17, s.Game.State.GetPlayer(P0).Life); // paid three life
        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life); // the mindrender's two damage
    }

    [Fact]
    public async Task ADestroyEachPermanentWithoutAFateCounterAndThenRemoveTheFateCounters()
    {
        var s = new Scenario();
        var stone = s.Add(P0, Stone());
        var marked = s.Add(P0, Vanilla("Test Marked", "{0}", "Marked", 2, 2));
        s.Card(marked).Counters[CounterKind.Fate] = 1;
        var plain = s.Add(P1, Vanilla("Test Plain", "{0}", "Plain", 2, 2));
        s.Lands(P0, 5);
        var activated = false;
        NoAttacks(s);
        s.Attacker.Act = (_, legal) =>
        {
            if (activated || s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (LastActivation(stone)(legal) is not { } act) return PassPriority.Instance;
            activated = true;
            return act;
        };
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Battlefield, s.Card(marked).Zone);
        Assert.Equal(0, s.Card(marked).CounterCount(CounterKind.Fate));
        Assert.Equal(Zone.Graveyard, s.Card(plain).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(stone).Zone);
    }

    [Fact]
    public async Task AFateCounterIsPutOnTheTargetPermanent()
    {
        var s = new Scenario();
        var stone = s.Add(P0, Stone());
        var plain = s.Add(P1, Vanilla("Test Plain", "{0}", "Plain", 2, 2));
        s.Lands(P0, 4); // not enough for the second ability
        s.Attacker.Targets = (_, _) => new[] { Target.Of(plain) };
        var activated = false;
        NoAttacks(s);
        s.Attacker.Act = (_, legal) =>
        {
            if (activated || s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (Activate(stone)(legal) is not { } act) return PassPriority.Instance;
            activated = true;
            return act;
        };
        await s.RunUntilTurn(2);

        Assert.Equal(1, s.Card(plain).CounterCount(CounterKind.Fate));
        Assert.Equal(Zone.Battlefield, s.Card(plain).Zone);
    }

    [Fact]
    public async Task TheTimeCountersRemovedSetTheManaValueReturnedFromTheGraveyard()
    {
        var s = new Scenario();
        var hourglass = s.Add(P0, Hourglass());
        s.Card(hourglass).Counters[CounterKind.Time] = 2;
        var pair = PutInZone(s, P0, Vanilla("Test Pair", "{1}{G}", "Pair", 2, 2), Zone.Graveyard);
        var trio = PutInZone(s, P0, Vanilla("Test Trio", "{2}{G}", "Trio", 3, 3), Zone.Graveyard);
        s.Attacker.Number = (_, _) => 2; // remove two time counters
        var activated = false;
        NoAttacks(s);
        s.Attacker.Act = (_, legal) =>
        {
            if (activated || s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (s.Game.State.Step != Step.PrecombatMain || LastActivation(hourglass)(legal) is not { } act) return PassPriority.Instance;
            activated = true;
            return act;
        };
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Battlefield, s.Card(pair).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(trio).Zone);
        Assert.Equal(Zone.Exile, s.Card(hourglass).Zone);
    }

    [Fact]
    public async Task ACreatureOfTheSubtypeMilledIntoYourGraveyardReturnsToTheBattlefield()
    {
        var s = new Scenario();
        s.Add(P0, Watcher());
        var ghoul = s.Game.SetupInLibrary(P0, Vanilla("Test Ghoul", "{1}{B}", "Shapeling", 2, 2));
        var mill = s.InHand(P0, Mill("Test Mill"));
        var restacked = false;
        NoAttacks(s);
        s.Attacker.Act = (_, legal) =>
        {
            if (!restacked)
            {
                restacked = true;
                s.Restack(P0, ghoul);
            }
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            return Cast(mill)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Battlefield, s.Card(ghoul).Zone);
    }

    [Fact]
    public async Task ACreatureOfTheSubtypeThatDiesFromTheBattlefieldDoesNotReturn()
    {
        var s = new Scenario();
        s.Add(P0, Watcher());
        var ghoul = s.Add(P0, Vanilla("Test Ghoul", "{1}{B}", "Shapeling", 2, 2));
        var sweep = s.InHand(P0, Sweep("Test Sweep"));
        NoAttacks(s);
        s.Attacker.Act = (_, legal) => Cast(sweep)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Graveyard, s.Card(ghoul).Zone);
    }

    // Copies, becoming copies, and energy at the next end step

    [Theory]
    [InlineData("{1}{G}", true)] // the token's mana value two is paid with the two energy gained
    [InlineData("{2}{G}", false)] // a token with mana value three needs more than the two energy gained
    public async Task ACopyTokenIsSacrificedAtTheEndStepUnlessEnergyEqualToItsManaValueIsPaid(string cost, bool kept)
    {
        var s = new Scenario();
        var sage = s.Add(P0, Sage());
        var bear = s.Add(P0, Vanilla("Test Bear", cost, "Bear", 2, 2));
        AttackWith(s, sage);
        s.Attacker.Targets = (_, _) => new[] { Target.Of(bear) };
        await s.RunUntilTurn(2);

        Assert.Equal(kept ? 2 : 1, s.Game.State.PermanentsControlledBy(P0).Count(c => c.Name == "Test Bear"));
        Assert.Equal(kept ? 0 : 2, s.Game.State.GetPlayer(P0).Energy);
    }

    [Fact]
    public async Task ACopyOfALandEntersAsACopyThatIsAlsoAnEnchantment()
    {
        var s = new Scenario();
        s.Add(P0, GenericCards.Forest);
        var copy = s.InHand(P0, MirrorField());
        s.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(o => o.Id).ToList();
        NoAttacks(s);
        s.Attacker.Act = (_, legal) => legal.FirstOrDefault(a => a is PlayLand play && play.Card == copy) ?? PassPriority.Instance;
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Battlefield, s.Card(copy).Zone);
        Assert.True(s.Card(copy).Is(CardType.Land));
        Assert.True(s.Card(copy).Is(CardType.Enchantment));
    }

    [Fact]
    public async Task AShifterBecomesACopyAndKeepsItsOwnCombatTrigger()
    {
        var s = new Scenario();
        s.Game.State.GetPlayer(P0).Energy = 2;
        var shifter = s.Add(P0, Shifter());
        var giant = s.Add(P0, Vanilla("Test Giant", "{0}", "Giant", 4, 4));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(giant) };
        AttackWith(s, shifter);
        await s.RunUntilTurn(2);

        Assert.Equal(4, s.Card(shifter).Power); // the copy lasts
        Assert.Equal(4, s.Card(shifter).Toughness);
        Assert.Equal(4, s.Game.State.GetPlayer(P0).Energy); // two paid, then four gained from its own combat damage
    }

    [Fact]
    public async Task AShifterCanBecomeAnotherCopyOnALaterTurn()
    {
        var s = new Scenario();
        s.Game.State.GetPlayer(P0).Energy = 2;
        var shifter = s.Add(P0, Shifter());
        var giant = s.Add(P0, Vanilla("Test Giant", "{0}", "Giant", 4, 4));
        var cub = s.Add(P0, Vanilla("Test Cub", "{0}", "Cub", 2, 2));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(s.Game.State.TurnNumber == 1 ? giant : cub) };
        AttackWith(s, shifter);
        await s.RunUntilTurn(4);

        Assert.Equal(2, s.Card(shifter).Power); // the copy of the cub replaced the copy of the giant
    }

    [Fact]
    public async Task ACopyOfAChosenOpponentCreatureHasTheTotalPowerAndToughnessOfTheChosenCreatures()
    {
        var seats = new[] { new TestController(), new TestController(), new TestController() };
        var game = Table(seats);
        game.SetupPermanent(P1, Vanilla("Test Ogre", "{0}", "Ogre", 2, 2));
        game.SetupPermanent(P2, Vanilla("Test Imp", "{0}", "Imp", 1, 3));
        var chooser = game.SetupInHand(P0, Chooser());
        seats[0].Act = (_, legal) => legal.FirstOrDefault(a => a is CastSpell cast && cast.Card == chooser) ?? PassPriority.Instance;
        seats[0].Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await RunUntil(game, 2);

        var copies = game.State.PermanentsControlledBy(P0).Where(c => c.Power == 3 && c.Toughness == 5).ToList();
        Assert.Single(copies); // two creatures: power 2 + 1 and toughness 2 + 3
    }
}
