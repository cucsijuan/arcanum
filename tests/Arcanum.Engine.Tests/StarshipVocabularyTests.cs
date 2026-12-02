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
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>
/// Vocabulary for counting creature types and life gain, a hand size that lasts until your next turn, the first spell of the game,
/// doubled and extra counters, targeting by opponents' abilities, chosen numbers, graveyard casts that finality exiles, casting from
/// exile, bottoming from the graveyard, extra turns, enters-attacking, exile from hand and from the top, linked exiles, copies that
/// enter as non-legendary, and abilities of opponents. The cards are invented.
/// </summary>
public class StarshipVocabularyTests
{
    private static int _next;

    private const string GainThree = """{ "spell": { "effects": [{ "gainLife": 3 }] } }""";

    private static CardDefinition Make(string name, string typeLine, string script, string cost = "", string? pt = null, string oracle = "", string[]? keywords = null)
    {
        var fields = new Dictionary<string, object?>
        {
            ["oracle_id"] = $"sva-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine,
            ["oracle_text"] = oracle, ["keywords"] = keywords ?? Array.Empty<string>(),
        };
        if (pt is not null) { fields["power"] = pt.Split('/')[0]; fields["toughness"] = pt.Split('/')[1]; }
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(fields)))).First();
        var parsed = CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    private static CardId PutInGraveyard(Scenario s, PlayerId owner, CardDefinition card)
    {
        var id = s.InHand(owner, card);
        var player = s.Game.State.GetPlayer(owner);
        player.Hand.Remove(id);
        player.Graveyard.Add(id);
        s.Card(id).Zone = Zone.Graveyard;
        return id;
    }

    private static CardId PutInExile(Scenario s, PlayerId owner, CardDefinition card)
    {
        var id = s.InHand(owner, card);
        var player = s.Game.State.GetPlayer(owner);
        player.Hand.Remove(id);
        player.Exile.Add(id);
        s.Card(id).Zone = Zone.Exile;
        return id;
    }

    private static void CastOnce(Scenario s, CardId id)
    {
        bool cast = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!cast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == id) is { } a) { cast = true; return a; }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
    }

    /// <summary>Casts the given cards one after another, each as soon as it can be cast (the first must be cast before the next).</summary>
    private static void CastInOrder(Scenario s, params CardId[] ids)
    {
        var queue = new Queue<CardId>(ids);
        s.Attacker.Act = (_, legal) =>
        {
            if (queue.Count > 0 && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == queue.Peek()) is { } a) { queue.Dequeue(); return a; }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
    }

    // ------------------------------------------------------------------ Creature types and life

    [Fact]
    public async Task LifeGainedCountsTheCreatureTypesYouControlWithoutBorgs()
    {
        var s = new Scenario();
        s.Add(P0, Make("Ferry Hound", "Creature — Hound", "{}", "{1}", "2/2"));
        s.Add(P0, Make("Ferry Hound Twin", "Creature — Hound", "{}", "{1}", "2/2"));
        s.Add(P0, Make("Brass Bear", "Creature — Bear", "{}", "{1}", "2/2"));
        s.Add(P0, Make("Lost Drone", "Creature — Borg", "{}", "{1}", "2/2"));
        s.Add(P1, Make("Foe Golem", "Creature — Golem", "{}", "{1}", "2/2"));
        var spell = s.InHand(P0, Make("Tally Rite", "Sorcery", """{ "spell": { "effects": [{ "gainLife": "creatureTypesAmongNonBorg" }] } }""", "{0}"));
        CastOnce(s, spell);
        await s.RunUntilTurn();
        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life); // Hound and Bear; the Borg and the opponent's Golem don't count
    }

    // ------------------------------------------------------------------ Hand size

    [Fact]
    public async Task NoMaximumHandSizeUntilYourNextTurnMeansNothingIsDiscardedAtCleanup()
    {
        var s = new Scenario();
        for (int i = 0; i < 3; i++) s.InHand(P0, GenericCards.Island);
        var spell = s.InHand(P0, Make("Open Hands", "Sorcery", """{ "spell": { "effects": [{ "noMaxHandSize": true, "untilYourNextTurn": true }] } }""", "{0}"));
        var discards = new List<int>();
        CastOnce(s, spell);
        s.Attacker.Discard = (view, count) => { discards.Add(count); return view.Self.Hand.Take(count).Select(c => c.Id).ToList(); };
        await s.RunUntilTurn();
        Assert.Empty(discards);
    }

    [Fact]
    public async Task WithoutTheEffectTheExtraCardsAreDiscardedAtCleanup()
    {
        var s = new Scenario();
        for (int i = 0; i < 3; i++) s.InHand(P0, GenericCards.Island);
        var discards = new List<int>();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Discard = (view, count) => { discards.Add(count); return view.Self.Hand.Take(count).Select(c => c.Id).ToList(); };
        await s.RunUntilTurn();
        Assert.Single(discards);
        Assert.True(discards[0] > 0);
    }

    [Fact]
    public async Task TheNoMaximumHandSizeEndsWhenYourNextTurnBegins()
    {
        var s = new Scenario();
        var spell = s.InHand(P0, Make("Open Hands", "Sorcery", """{ "spell": { "effects": [{ "noMaxHandSize": true, "untilYourNextTurn": true }] } }""", "{0}"));
        CastOnce(s, spell);
        await s.RunUntilTurn(2);
        Assert.True(s.Game.State.GetPlayer(P0).NoMaximumHandSizeUntilNextTurn);
        await s.RunUntilTurn(3);
        Assert.False(s.Game.State.GetPlayer(P0).NoMaximumHandSizeUntilNextTurn);
    }

    // ------------------------------------------------------------------ First spell of the game

    [Fact]
    public async Task OnlyTheFirstSpellOfTheGameGetsTheExtraLife()
    {
        var s = new Scenario();
        var gift = Make("Twice Gift", "Instant", """{ "spell": { "effects": [{ "gainLife": 1 }, { "if": "firstSpellOfGame", "then": [{ "gainLife": 3 }] }] } }""", "{0}");
        var first = s.InHand(P0, gift);
        var second = s.InHand(P0, gift);
        CastInOrder(s, first, second);
        await s.RunUntilTurn();
        Assert.Equal(25, s.Game.State.GetPlayer(P0).Life); // 4 from the first, 1 from the second
    }

    // ------------------------------------------------------------------ Doubled counters

    [Fact]
    public async Task CountersOfTheChosenKindPutOnYourCreaturesAreDoubled()
    {
        var s = new Scenario();
        s.Add(P0, Make("Mirror Doubler", "Creature — Mirror", """{ "doublesCountersYouPutOnYour": { "types": ["creature"] }, "doublesCountersYouPutKind": "+1/+1" }""", "{1}", "2/2"));
        var bear = s.Add(P0, Make("Brass Bear", "Creature — Bear", "{}", "{1}", "2/2"));
        var spell = s.InHand(P0, Make("Grow Note", "Sorcery", """{ "spell": { "targets": ["creature:you"], "effects": [{ "counters": 1, "kind": "+1/+1", "what": "target" }] } }""", "{0}"));
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == bear) };
        CastOnce(s, spell);
        await s.RunUntilTurn();
        Assert.Equal(2, s.Card(bear).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task CountersOfOtherKindsAreNotDoubledByAKindLimitedDoubler()
    {
        var s = new Scenario();
        s.Add(P0, Make("Mirror Doubler", "Creature — Mirror", """{ "doublesCountersYouPutOnYour": { "types": ["creature"] }, "doublesCountersYouPutKind": "+1/+1" }""", "{1}", "2/2"));
        var bear = s.Add(P0, Make("Brass Bear", "Creature — Bear", "{}", "{1}", "2/2"));
        var spell = s.InHand(P0, Make("Charge Note", "Sorcery", """{ "spell": { "targets": ["creature:you"], "effects": [{ "counters": 1, "kind": "charge", "what": "target" }] } }""", "{0}"));
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == bear) };
        CastOnce(s, spell);
        await s.RunUntilTurn();
        Assert.Equal(1, s.Card(bear).CounterCount(CounterKind.Charge));
    }

    // ------------------------------------------------------------------ Counters plus one this turn

    [Fact]
    public async Task CountersPutThisTurnAreOneMoreWhenTheEffectWasCast()
    {
        var s = new Scenario();
        var bear = s.Add(P0, Make("Brass Bear", "Creature — Bear", "{}", "{1}", "2/2"));
        var extra = s.InHand(P0, Make("Plus Note", "Sorcery", """{ "spell": { "effects": [{ "yourCountersPlusOneThisTurn": true }] } }""", "{0}"));
        var grow = s.InHand(P0, Make("Charge Note", "Sorcery", """{ "spell": { "targets": ["creature:you"], "effects": [{ "counters": 1, "kind": "charge", "what": "target" }] } }""", "{0}"));
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == bear) };
        CastInOrder(s, extra, grow);
        await s.RunUntilTurn();
        Assert.Equal(2, s.Card(bear).CounterCount(CounterKind.Charge));
    }

    [Fact]
    public async Task WithoutTheEffectOneCounterIsPutAsUsual()
    {
        var s = new Scenario();
        var bear = s.Add(P0, Make("Brass Bear", "Creature — Bear", "{}", "{1}", "2/2"));
        var grow = s.InHand(P0, Make("Charge Note", "Sorcery", """{ "spell": { "targets": ["creature:you"], "effects": [{ "counters": 1, "kind": "charge", "what": "target" }] } }""", "{0}"));
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == bear) };
        CastOnce(s, grow);
        await s.RunUntilTurn();
        Assert.Equal(1, s.Card(bear).CounterCount(CounterKind.Charge));
    }

    // ------------------------------------------------------------------ Targeting by opponents' abilities

    [Fact]
    public async Task AnOpponentsAbilityCannotTargetACreatureWithThisRestriction()
    {
        var s = new Scenario();
        var shield = s.Add(P0, Make("Shield Bear", "Creature — Bear", """{ "cantBeTargetedByOpponentsAbilities": {} }""", "{1}", "2/2"));
        var probe = s.Add(P1, Make("Probe Drone", "Artifact", """{ "abilities": [{ "cost": "{0}", "targets": ["creature:opponent"], "effects": [{ "counters": 1, "kind": "+1/+1", "what": "target" }] }] }""", "{1}"));
        bool offered = false;
        s.Defender.Act = (_, legal) =>
        {
            offered |= legal.OfType<ActivateAbility>().Any(a => a.Source == probe);
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.False(offered);
        Assert.Equal(0, s.Card(shield).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task YourOwnAbilityCanStillTargetTheCreature()
    {
        var s = new Scenario();
        var shield = s.Add(P0, Make("Shield Bear", "Creature — Bear", """{ "cantBeTargetedByOpponentsAbilities": {} }""", "{1}", "2/2"));
        var probe = s.Add(P0, Make("Own Probe", "Artifact", """{ "abilities": [{ "cost": "{0}", "targets": ["creature:you"], "effects": [{ "counters": 1, "kind": "+1/+1", "what": "target" }] }] }""", "{1}"));
        bool offered = false;
        s.Attacker.Act = (_, legal) =>
        {
            offered |= legal.OfType<ActivateAbility>().Any(a => a.Source == probe);
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.True(offered);
    }

    // ------------------------------------------------------------------ Chosen number

    [Fact]
    public async Task AFilterMatchesOnlyManaValuesEqualToTheChosenNumber()
    {
        var s = new Scenario();
        var tag = s.Add(P0, Make("Number Tag", "Artifact", """{ "abilities": [{ "static": { "affects": "creatures", "filter": { "manaValueIsChosenNumber": true }, "pump": [2, 0] }, "text": "invented" }] }""", "{1}"));
        s.Card(tag).ChosenNumber = 3;
        var dross = s.Add(P0, Make("Dross Hound", "Creature — Hound", "{}", "{2}{G}", "2/2")); // mana value 3
        var bear = s.Add(P0, Make("Brass Bear", "Creature — Bear", "{}", "{G}", "2/2")); // mana value 1
        await s.RunUntilTurn();
        Assert.Equal(4, s.Card(dross).Power);
        Assert.Equal(2, s.Card(bear).Power);
    }

    // ------------------------------------------------------------------ Graveyard casts with finality

    [Fact]
    public async Task ACreatureCastFromYourGraveyardIsExiledInsteadOfDyingWithFinality()
    {
        var s = new Scenario();
        s.Add(P0, Make("Crypt Warden", "Creature — Warden", """{ "graveyardCastOncePerTurn": { "filter": { "types": ["creature"] }, "finality": true } }""", "{1}", "2/2"));
        var hound = PutInGraveyard(s, P0, Make("Lost Hound", "Creature — Hound", "{}", "{0}", "2/2"));
        var smite = s.InHand(P0, Make("Smite Note", "Sorcery", """{ "spell": { "targets": ["creature:you"], "effects": [{ "destroy": "target" }] } }""", "{0}"));
        bool cast = false, smitten = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!cast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == hound) is { } h) { cast = true; return h; }
            if (cast && !smitten && s.Card(hound).Zone == Zone.Battlefield && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == smite) is { } m) { smitten = true; return m; }
            return PassPriority.Instance;
        };
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == hound) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.True(smitten);
        Assert.Equal(Zone.Exile, s.Card(hound).Zone);
    }

    // ------------------------------------------------------------------ Looking at hands and attacks

    [Fact]
    public async Task LookingAtAnOpponentsHandIsSeenByYou()
    {
        var s = new Scenario();
        var spell = s.InHand(P0, Make("Peek Note", "Sorcery", """{ "spell": { "targets": ["opponent"], "effects": [{ "lookAtHand": "target" }] } }""", "{0}"));
        CastOnce(s, spell);
        await s.RunUntilTurn();
        Assert.Contains(s.Game.Log, e => e is HandLookedAt { Looker: var looker, Player: var seen } && looker == P0 && seen == P1);
    }

    [Fact]
    public async Task APlayerWhoCantAttackThisTurnSendsNoCreatures()
    {
        var s = new Scenario();
        var bear = s.Add(P0, Make("Brass Bear", "Creature — Bear", "{}", "{1}", "2/2"));
        var spell = s.InHand(P0, Make("Hold Fast", "Sorcery", """{ "spell": { "effects": [{ "playerCantAttackThisTurn": "you" }] } }""", "{0}"));
        var offered = new List<CardId>();
        CastOnce(s, spell);
        s.Attacker.Attack = (_, attackers, _) => { offered.AddRange(attackers); return Array.Empty<AttackDeclaration>(); };
        await s.RunUntilTurn();
        Assert.DoesNotContain(bear, offered);
    }

    [Fact]
    public async Task WithoutTheEffectTheCreatureMayAttack()
    {
        var s = new Scenario();
        var bear = s.Add(P0, Make("Brass Bear", "Creature — Bear", "{}", "{1}", "2/2"));
        var offered = new List<CardId>();
        s.Attacker.Attack = (_, attackers, _) => { offered.AddRange(attackers); return Array.Empty<AttackDeclaration>(); };
        await s.RunUntilTurn();
        Assert.Contains(bear, offered);
    }

    // ------------------------------------------------------------------ Counter of the chosen kind

    [Fact]
    public async Task AddCounterOfChosenKindPutsAnotherCounterOfTheSameKind()
    {
        var s = new Scenario();
        var bear = s.Add(P0, Make("Brass Bear", "Creature — Bear", "{}", "{1}", "2/2"));
        var grow = s.InHand(P0, Make("Grow Note", "Sorcery", """{ "spell": { "targets": ["creature:you"], "effects": [{ "counters": 1, "what": "target" }] } }""", "{0}"));
        var again = s.InHand(P0, Make("Echo Note", "Sorcery", """{ "spell": { "targets": ["creature:you"], "effects": [{ "addCounterOfChosenKind": "target" }] } }""", "{0}"));
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == bear) };
        CastInOrder(s, grow, again);
        await s.RunUntilTurn();
        Assert.Equal(2, s.Card(bear).CounterCount(CounterKind.PlusOnePlusOne));
    }

    // ------------------------------------------------------------------ Casting from exile, bottoming, returns

    [Fact]
    public async Task ACardWithCastFromExileCanBeCastFromExile()
    {
        var s = new Scenario();
        var card = PutInExile(s, P0, Make("Exile Relay", "Instant", """{ "castFromExile": true, "spell": { "effects": [{ "gainLife": 3 }] } }""", "{0}"));
        bool offered = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == card) is { } a) { offered = true; return a; }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.True(offered);
        Assert.Equal(23, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task ACardInExileWithoutCastFromExileIsNotOffered()
    {
        var s = new Scenario();
        var card = PutInExile(s, P0, Make("Plain Relay", "Instant", GainThree, "{0}"));
        bool offered = false;
        s.Attacker.Act = (_, legal) =>
        {
            offered |= legal.OfType<CastSpell>().Any(c => c.Card == card);
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.False(offered);
    }

    [Fact]
    public async Task AnAbilityCostOfBottomFromGraveyardPutsTheCardOnTheBottomOfTheLibrary()
    {
        var s = new Scenario();
        var card = PutInGraveyard(s, P0, Make("Grave Spirit", "Creature — Spirit", """{ "abilities": [{ "cost": "{0}, bottomFromGraveyard", "effects": [{ "gainLife": 2 }], "text": "invented" }] }""", "{1}", "2/2"));
        bool activated = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == card && a.Index == 0) is { } a) { activated = true; return a; }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.True(activated);
        Assert.Equal(Zone.Library, s.Card(card).Zone);
        Assert.Equal(card, s.Game.State.GetPlayer(P0).Library[^1]);
        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task AfterAPermanentReturnsToYourHandThisTurnTheConditionHolds()
    {
        var s = new Scenario();
        var bear = s.Add(P0, Make("Brass Bear", "Creature — Bear", "{}", "{1}", "2/2"));
        var bounce = s.InHand(P0, Make("Return Note", "Sorcery", """{ "spell": { "targets": ["creature:you"], "effects": [{ "bounce": "target" }] } }""", "{0}"));
        var check = s.InHand(P0, Make("Check Note", "Sorcery", """{ "spell": { "effects": [{ "if": "permanentReturnedToYourHandThisTurn", "then": [{ "gainLife": 3 }] }] } }""", "{0}"));
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == bear) };
        CastInOrder(s, bounce, check);
        // The bounced creature is kept: the cleanup step's discard takes another card.
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Id != bear).Take(count).Select(c => c.Id).ToList();
        await s.RunUntilTurn();
        Assert.Equal(Zone.Hand, s.Card(bear).Zone);
        Assert.Equal(23, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task WithoutAPermanentReturnedTheConditionDoesNotHold()
    {
        var s = new Scenario();
        var check = s.InHand(P0, Make("Check Note", "Sorcery", """{ "spell": { "effects": [{ "if": "permanentReturnedToYourHandThisTurn", "then": [{ "gainLife": 3 }] }] } }""", "{0}"));
        CastOnce(s, check);
        await s.RunUntilTurn();
        Assert.Equal(20, s.Game.State.GetPlayer(P0).Life);
    }

    // ------------------------------------------------------------------ First counters of a kind, extra turns

    [Fact]
    public async Task OnlyTheFirstCountersOfEachKindOnAPermanentTriggerTheWatcher()
    {
        var s = new Scenario();
        var watcher = s.Add(P0, Make("Count Watcher", "Creature — Watcher", """{ "abilities": [{ "trigger": "countersPlaced", "counterKind": "any", "onSelf": true, "firstOfKindThisTurn": true, "effects": [{ "gainLife": 1 }] }] }""", "{1}", "2/2"));
        var plus = s.InHand(P0, Make("Grow Note", "Sorcery", """{ "spell": { "targets": ["creature:you"], "effects": [{ "counters": 1, "kind": "+1/+1", "what": "target" }] } }""", "{0}"));
        var charge = s.InHand(P0, Make("Charge Note", "Sorcery", """{ "spell": { "targets": ["creature:you"], "effects": [{ "counters": 1, "kind": "charge", "what": "target" }] } }""", "{0}"));
        var plusAgain = s.InHand(P0, Make("Grow Note", "Sorcery", """{ "spell": { "targets": ["creature:you"], "effects": [{ "counters": 1, "kind": "+1/+1", "what": "target" }] } }""", "{0}"));
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == watcher) };
        CastInOrder(s, plus, plusAgain, charge);
        await s.RunUntilTurn();
        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life); // +1/+1 (first) and charge (first of its kind); the second +1/+1 doesn't trigger
    }

    [Fact]
    public async Task ASpellCastOnAnExtraTurnSeesTheExtraTurnHasBegun()
    {
        var s = new Scenario();
        var extra = s.InHand(P0, Make("Extra Note", "Sorcery", """{ "spell": { "effects": [{ "extraTurn": true }] } }""", "{0}"));
        var check = s.InHand(P0, Make("Check Note", "Sorcery", """{ "spell": { "effects": [{ "if": "begunExtraTurnThisGame", "then": [{ "gainLife": 3 }] }] } }""", "{0}"));
        bool extraCast = false, checkCast = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!extraCast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == extra) is { } a) { extraCast = true; return a; }
            if (s.Game.State.TurnNumber == 2 && !checkCast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == check) is { } b) { checkCast = true; return b; }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn(3);
        Assert.True(checkCast);
        Assert.Equal(23, s.Game.State.GetPlayer(P0).Life);
    }

    // ------------------------------------------------------------------ Life gain triggers twice, extra triggers while tapped

    [Fact]
    public async Task ALifeGainTriggersTwiceFromYourPermanent()
    {
        var s = new Scenario();
        var watcher = s.Add(P0, Make("Echo Watcher", "Creature — Watcher", """{ "lifeGainTriggersTwice": true, "abilities": [{ "trigger": "gainLife", "effects": [{ "counters": 1, "what": "self" }] }] }""", "{1}", "2/2"));
        var gain = s.InHand(P0, Make("Gain Note", "Sorcery", """{ "spell": { "effects": [{ "gainLife": 2 }] } }""", "{0}"));
        CastOnce(s, gain);
        await s.RunUntilTurn();
        Assert.Equal(2, s.Card(watcher).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task ATappedSourceMakesItsOwnTriggersHappenAnExtraTime()
    {
        var s = new Scenario();
        var watcher = s.Add(P0, Make("Tap Watcher", "Creature — Watcher", """{ "abilities": [{ "cost": "{T}", "effects": [{ "extraTriggersWhileTapped": "self" }], "text": "invented" }, { "trigger": "gainLife", "effects": [{ "counters": 1, "what": "self" }] }] }""", "{1}", "2/2"));
        var gain = s.InHand(P0, Make("Gain Note", "Sorcery", """{ "spell": { "effects": [{ "gainLife": 2 }] } }""", "{0}"));
        bool tapped = false, cast = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!tapped && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == watcher && a.Index == 0) is { } t) { tapped = true; return t; }
            if (tapped && !cast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == gain) is { } g) { cast = true; return g; }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.True(cast);
        Assert.Equal(2, s.Card(watcher).CounterCount(CounterKind.PlusOnePlusOne));
    }

    // ------------------------------------------------------------------ Creatures entering attacking

    [Fact]
    public async Task ACreatureThatEntersWhileYouAttackEntersAttacking()
    {
        var s = new Scenario();
        s.Add(P0, Make("Rally Herald", "Creature — Herald", """{ "creaturesEnterAttackingWhileAttacking": true }""", "{1}", "2/2"));
        s.Add(P0, Make("Brass Bear", "Creature — Bear", "{}", "{1}", "2/2"));
        var flash = s.InHand(P0, Make("Ambush Drone", "Creature — Drone", "{}", "{0}", "2/2", "Flash", new[] { "Flash" }));
        bool cast = false, enteredAttacking = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Combat is { } combat && combat.FindAttack(flash) is not null) enteredAttacking = true;
            if (!cast && s.Game.State.Combat is not null && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == flash) is { } f) { cast = true; return f; }
            return PassPriority.Instance;
        };
        // Turn 3: the creatures in play since the start of the game can attack (the first turn's creatures are summoning sick).
        await s.RunUntilTurn(4);
        Assert.True(cast);
        Assert.True(enteredAttacking);
    }

    // ------------------------------------------------------------------ Replacements granted to a permanent; counters and destruction

    [Fact]
    public async Task ACreatureWithCountersIsSavedByAnotherCreatureWithThisAbility()
    {
        var s = new Scenario();
        s.Add(P0, Make("Guard Mare", "Creature — Horse", """{ "otherCreaturesWithCountersSurviveDestruction": true }""", "{1}", "2/2"));
        var bear = s.Add(P0, Make("Brass Bear", "Creature — Bear", "{}", "{1}", "2/2"));
        s.Card(bear).Counters[CounterKind.PlusOnePlusOne] = 1;
        var smite = s.InHand(P0, Make("Smite Note", "Sorcery", """{ "spell": { "targets": ["creature:you"], "effects": [{ "destroy": "target" }] } }""", "{0}"));
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == bear) };
        CastOnce(s, smite);
        await s.RunUntilTurn();
        Assert.Equal(Zone.Battlefield, s.Card(bear).Zone);
        Assert.Equal(0, s.Card(bear).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task ACreatureBecomingAGrantedDoublerDoublesCountersPutOnIt()
    {
        var s = new Scenario();
        var bear = s.Add(P0, Make("Brass Bear", "Creature — Bear", "{}", "{1}", "2/2"));
        var become = s.InHand(P0, Make("Doubling Note", "Sorcery", """{ "spell": { "targets": ["creature:you"], "effects": [{ "become": "target", "grantsReplaces": ["DoubleCounters"] }] } }""", "{0}"));
        var charge = s.InHand(P0, Make("Charge Note", "Sorcery", """{ "spell": { "targets": ["creature:you"], "effects": [{ "counters": 1, "kind": "charge", "what": "target" }] } }""", "{0}"));
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == bear) };
        CastInOrder(s, become, charge);
        await s.RunUntilTurn();
        Assert.Equal(2, s.Card(bear).CounterCount(CounterKind.Charge)); // twice that many: one counter becomes two
    }

    // ------------------------------------------------------------------ Exile from hand and from the top

    [Fact]
    public async Task ACardExiledFromAHandCanBePlayedByItsOwnerForMore()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var bat = s.InHand(P0, Make("Cave Flapper", "Creature — Bat", """{ "abilities": [{ "trigger": "enters", "targets": ["opponent"], "effects": [{ "exileFromHandUntilLeaves": { "not": ["land"] }, "ownerMayPlay": true, "playCostMore": 2 }] }] }""", "{1}", "1/1"));
        var loot = s.InHand(P1, Make("Loot Note", "Sorcery", """{ "spell": { "effects": [{ "draw": 1 }] } }""", "{U}"));
        s.Attacker.Choose = (_, request) => request.Options.Where(o => o.Id == loot).Select(o => o.Id).ToList();
        await s.RunUntilTurn();
        Assert.Equal(Zone.Exile, s.Card(loot).Zone);
        Assert.Contains(s.Game.State.PlayableFromExile, p => p.Card == loot && p.CostMore == 2);
    }

    [Fact]
    public async Task TheTopCardOfAnOpponentsLibraryIsExiledAndPlayableByYou()
    {
        var s = new Scenario();
        var spell = s.InHand(P0, Make("Dig Note", "Sorcery", """{ "spell": { "effects": [{ "exileTopPlayable": 1, "of": "opponents", "chooseOnePerOwner": { "types": ["land"] }, "player": "you", "chooseOne": false, "untilNextTurn": true }] } }""", "{0}"));
        CastOnce(s, spell);
        CardId opponentTop = default;
        var casting = s.Attacker.Act;
        s.Attacker.Act = (view, legal) =>
        {
            // The library is set up once the game runs: the top card is read before the spell is cast.
            if (opponentTop == default) opponentTop = s.Game.State.GetPlayer(P1).Library[0];
            return casting(view, legal);
        };
        await s.RunUntilTurn();
        Assert.Equal(Zone.Exile, s.Card(opponentTop).Zone);
        Assert.Contains(s.Game.State.PlayableFromExile, p => p.Card == opponentTop);
    }

    // ------------------------------------------------------------------ Linked exiles and attachments

    [Fact]
    public async Task ACardExiledWithThisOfTheSameTypeIsSharedWithAnotherOfTheSameType()
    {
        var s = new Scenario();
        var vault = s.Add(P0, Make("Linked Vault", "Artifact", """{ "abilities": [{ "cost": "{0}", "effects": [{ "if": "cardsExiledWithThisShareType", "then": [{ "gainLife": 3 }] }], "text": "invented" }] }""", "{1}"));
        var first = PutInExile(s, P1, Make("Foe Wolf", "Creature — Wolf", "{}", "{1}", "2/2"));
        var second = PutInExile(s, P1, Make("Foe Bear", "Creature — Bear", "{}", "{1}", "2/2"));
        s.Card(first).ExiledWith = (vault, s.Card(vault).Version);
        s.Card(second).ExiledWith = (vault, s.Card(vault).Version);
        bool activated = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == vault) is { } a) { activated = true; return a; }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.True(activated);
        Assert.Equal(23, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task CardsExiledWithThisOfDifferentTypesDoNotShareAType()
    {
        var s = new Scenario();
        var vault = s.Add(P0, Make("Linked Vault", "Artifact", """{ "abilities": [{ "cost": "{0}", "effects": [{ "if": "cardsExiledWithThisShareType", "then": [{ "gainLife": 3 }] }], "text": "invented" }] }""", "{1}"));
        var wolf = PutInExile(s, P1, Make("Foe Wolf", "Creature — Wolf", "{}", "{1}", "2/2"));
        var field = PutInExile(s, P1, Make("Foe Field", "Land", "{}", ""));
        s.Card(wolf).ExiledWith = (vault, s.Card(vault).Version);
        s.Card(field).ExiledWith = (vault, s.Card(vault).Version);
        s.Attacker.Act = (_, legal) =>
            legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == vault) is { } a ? a : PassPriority.Instance;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.Equal(20, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task AnAttachedEquipmentSubtypeGivesACreatureAPump()
    {
        var s = new Scenario();
        s.Add(P0, Make("Gear Lord", "Creature — Lord", """{ "abilities": [{ "static": { "affects": "creatures", "filter": { "hasAttachedSubtype": "Equipment" }, "pump": [1, 1] }, "text": "invented" }] }""", "{1}", "2/2"));
        var dressed = s.Add(P0, Make("Dressed Bear", "Creature — Bear", "{}", "{1}", "2/2"));
        var bare = s.Add(P0, Make("Bare Bear", "Creature — Bear", "{}", "{1}", "2/2"));
        s.Game.SetupPermanent(P0, Make("Old Gear", "Artifact — Equipment", "{}", "{1}"), dressed);
        await s.RunUntilTurn();
        Assert.Equal(3, s.Card(dressed).Power);
        Assert.Equal(2, s.Card(bare).Power);
    }

    // ------------------------------------------------------------------ Copies that enter as non-legendary

    [Fact]
    public async Task ACopyThatIsNotLegendaryDoesNotCopyTheLegendarySupertype()
    {
        var s = new Scenario();
        var legend = s.Add(P1, Make("Legend Bear", "Legendary Creature — Bear", "{}", "{1}{G}", "2/2"));
        var clone = s.InHand(P0, Make("Mirror Clone", "Creature — Shapeshifter", """{ "entersAsCopy": { "types": ["creature"], "controller": "any" }, "entersAsCopyNotLegendary": true }""", "{0}", "0/0"));
        s.Attacker.Choose = (_, request) => request.Options.Where(c => c.Id == legend).Select(c => c.Id).ToList();
        CastOnce(s, clone);
        await s.RunUntilTurn();
        Assert.Equal(Zone.Battlefield, s.Card(clone).Zone);
        Assert.False(s.Card(clone).Supertypes.HasFlag(Supertype.Legendary));
    }

    [Fact]
    public async Task ACopyWithItsCountersEntersWithTheCountersOfTheCopiedPermanent()
    {
        var s = new Scenario();
        var bear = s.Add(P1, Make("Brass Bear", "Creature — Bear", "{}", "{1}{G}", "2/2"));
        var grow = s.InHand(P0, Make("Grow Note", "Sorcery", """{ "spell": { "targets": ["creature:opponent"], "effects": [{ "counters": 1, "kind": "+1/+1", "what": "target" }] } }""", "{0}"));
        var clone = s.InHand(P0, Make("Mirror Clone", "Creature — Shapeshifter", """{ "entersAsCopy": { "types": ["creature"], "controller": "any" }, "entersAsCopyWithItsCounters": true }""", "{0}", "0/0"));
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == bear) };
        s.Attacker.Choose = (_, request) => request.Options.Where(c => c.Id == bear).Select(c => c.Id).ToList();
        CastInOrder(s, grow, clone);
        await s.RunUntilTurn();
        Assert.Equal(1, s.Card(clone).CounterCount(CounterKind.PlusOnePlusOne));
    }

    // ------------------------------------------------------------------ Abilities of opponents

    [Fact]
    public async Task AnOpponentsActivatedAbilityTriggersYourWatcher()
    {
        var s = new Scenario();
        var watcher = s.Add(P0, Make("Watch Keeper", "Creature — Watcher", """{ "abilities": [{ "trigger": "opponentActivatesAnyAbility", "effects": [{ "counters": 1, "what": "self" }] }] }""", "{1}", "2/2"));
        var probe = s.Add(P1, Make("Probe Relic", "Artifact", """{ "abilities": [{ "cost": "{0}", "effects": [{ "gainLife": 1 }], "text": "invented" }] }""", "{1}"));
        bool activated = false;
        s.Defender.Act = (_, legal) =>
        {
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == probe) is { } a) { activated = true; return a; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.True(activated);
        Assert.Equal(1, s.Card(watcher).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task AnOpponentsManaAbilityAlsoTriggersYourWatcher()
    {
        var s = new Scenario();
        var watcher = s.Add(P0, Make("Watch Keeper", "Creature — Watcher", """{ "abilities": [{ "trigger": "opponentActivatesAnyAbility", "effects": [{ "counters": 1, "what": "self" }] }] }""", "{1}", "2/2"));
        var mountain = s.Add(P1, GenericCards.Mountain);
        bool tapped = false;
        s.Defender.Act = (_, legal) =>
        {
            if (!tapped && legal.OfType<ActivateManaAbility>().FirstOrDefault(a => a.Source == mountain) is { } m) { tapped = true; return m; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.True(tapped);
        Assert.Equal(1, s.Card(watcher).CounterCount(CounterKind.PlusOnePlusOne));
    }
}
