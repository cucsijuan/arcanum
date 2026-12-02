// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using System.Text.Json;
using Arcanum.Cards;
using Arcanum.Data.CardData;
using Arcanum.Data.Scripts;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>
/// Vocabulary of facing a dilemma when choosing modes, beam me up from a graveyard (its own cost and a granted one in the main
/// phase), and assimilate (cards from a graveyard, an opponent's creature, a choice, a later reference, and "if you can't").
/// The cards are invented.
/// </summary>
public class DilemmaBeamAssimilateTests
{
    private static int _next;

    private const string GainThree = """{ "spell": { "effects": [{ "gainLife": 3 }] } }""";

    private const string BeamOracle = "Beam me up {2}{U}";

    private const string GranterScript = """{ "graveyardBeamMeUp": true }""";

    private static CardDefinition Make(string name, string typeLine, string script, string cost = "", string? pt = null, string oracle = "", string[]? keywords = null)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"dba-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = oracle,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords ?? Array.Empty<string>(),
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        return CardFactory.Create(record, CardScriptParser.Parse(script)).Definition;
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

    // ------------------------------------------------------------------ Facing a dilemma

    private const string Watcher = """
        { "abilities": [{ "trigger": "youFaceDilemma", "effects": [{ "counters": 1, "what": "self" }], "text": "Whenever you face a dilemma, put a +1/+1 counter on this creature." }] }
        """;

    private const string ChooseOne = """
        { "spell": { "chooseCount": 1, "modes": [
            { "text": "You gain 2 life.", "effects": [{ "gainLife": 2 }] },
            { "text": "You gain 3 life.", "effects": [{ "gainLife": 3 }] } ] } }
        """;

    [Fact]
    public async Task CastingAModalSpellFacesADilemmaAndTheWatcherGetsACounter()
    {
        var s = new Scenario();
        var watcher = s.Add(P0, Make("Quorum Watcher", "Creature — Watcher", Watcher, "{1}", "1/1"));
        var spell = s.InHand(P0, Make("Fork Choice", "Instant", ChooseOne, "{0}"));
        int dilemmasSeen = 0;
        s.Attacker.Modes = (_, request) => request.Possible.Take(request.Min).ToList();
        // The count is read while the spell is still on the stack, before the new turn resets it.
        CastOnce(s, spell);
        var casting = s.Attacker.Act;
        s.Attacker.Act = (view, legal) =>
        {
            dilemmasSeen = Math.Max(dilemmasSeen, s.Game.State.GetPlayer(P0).DilemmasThisTurn);
            return casting(view, legal);
        };
        await s.RunUntilTurn();
        Assert.Equal(1, dilemmasSeen);
        Assert.Equal(1, s.Card(watcher).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task CastingASpellWithoutModesDoesNotFaceADilemma()
    {
        var s = new Scenario();
        var watcher = s.Add(P0, Make("Quorum Watcher", "Creature — Watcher", Watcher, "{1}", "1/1"));
        var spell = s.InHand(P0, Make("Plain Gift", "Instant", GainThree, "{0}"));
        int dilemmasSeen = 0;
        CastOnce(s, spell);
        var casting = s.Attacker.Act;
        s.Attacker.Act = (view, legal) =>
        {
            dilemmasSeen = Math.Max(dilemmasSeen, s.Game.State.GetPlayer(P0).DilemmasThisTurn);
            return casting(view, legal);
        };
        await s.RunUntilTurn();
        Assert.Equal(0, dilemmasSeen);
        Assert.Equal(0, s.Card(watcher).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(23, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task CancellingTheModeChoiceLeavesTheSpellInHandWithNoDilemma()
    {
        var s = new Scenario();
        var watcher = s.Add(P0, Make("Quorum Watcher", "Creature — Watcher", Watcher, "{1}", "1/1"));
        var spell = s.InHand(P0, Make("Fork Choice", "Instant", ChooseOne, "{0}"));
        s.Attacker.Modes = (_, _) => null; // the player backs out of choosing modes
        int dilemmasSeen = 0;
        CastOnce(s, spell);
        var casting = s.Attacker.Act;
        s.Attacker.Act = (view, legal) =>
        {
            dilemmasSeen = Math.Max(dilemmasSeen, s.Game.State.GetPlayer(P0).DilemmasThisTurn);
            return casting(view, legal);
        };
        await s.RunUntilTurn();
        Assert.Equal(0, dilemmasSeen);
        Assert.Equal(0, s.Card(watcher).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(Zone.Hand, s.Card(spell).Zone);
        Assert.Equal(20, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task TheDilemmaCountStartsAgainOnTheNextTurn()
    {
        var s = new Scenario();
        var spell = s.InHand(P0, Make("Fork Choice", "Instant", ChooseOne, "{0}"));
        s.Attacker.Modes = (_, request) => request.Possible.Take(request.Min).ToList();
        int dilemmasSeen = 0;
        CastOnce(s, spell);
        var casting = s.Attacker.Act;
        s.Attacker.Act = (view, legal) =>
        {
            dilemmasSeen = Math.Max(dilemmasSeen, s.Game.State.GetPlayer(P0).DilemmasThisTurn);
            return casting(view, legal);
        };
        await s.RunUntilTurn(2);
        Assert.Equal(1, dilemmasSeen);
        Assert.Equal(0, s.Game.State.GetPlayer(P0).DilemmasThisTurn);
    }

    // ------------------------------------------------------------------ Beam me up

    [Fact]
    public void AnOracleBeamMeUpLineSetsTheCostOfTheCard()
    {
        var card = Make("Ring Relay", "Instant", GainThree, "{1}{R}", null, BeamOracle, new[] { "Beam me up" });
        Assert.Equal("{2}{U}", card.BeamMeUp?.ToString());
    }

    [Fact]
    public async Task ABeamMeUpSpellFromYourGraveyardReturnsACreatureAndIsExiledWhenItLeavesTheStack()
    {
        var s = new Scenario();
        var hound = s.Add(P0, Make("Ferry Hound", "Creature — Hound", "{}", "{1}", "2/2"));
        s.Add(P0, GenericCards.Island);
        s.Lands(P0, 2);
        var spell = PutInGraveyard(s, P0, Make("Ring Relay", "Instant", GainThree, "{1}{R}", null, BeamOracle, new[] { "Beam me up" }));
        CastOnce(s, spell);
        // The returned creature is kept: the cleanup step's discard takes a card from the hand that is not it.
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Id != hound).Take(count).Select(c => c.Id).ToList();
        await s.RunUntilTurn();
        Assert.Equal(Zone.Hand, s.Card(hound).Zone);
        Assert.Equal(Zone.Exile, s.Card(spell).Zone);
        Assert.Equal(23, s.Game.State.GetPlayer(P0).Life); // the spell resolved and gained 3
    }

    [Fact]
    public async Task WithNoCreatureOnTheBattlefieldTheBeamMeUpSpellCannotBeCastFromTheGraveyard()
    {
        var s = new Scenario();
        s.Add(P0, GenericCards.Island);
        s.Lands(P0, 2);
        var spell = PutInGraveyard(s, P0, Make("Ring Relay", "Instant", GainThree, "{1}{R}", null, BeamOracle, new[] { "Beam me up" }));
        bool offered = false;
        s.Attacker.Act = (_, legal) =>
        {
            offered |= legal.OfType<CastSpell>().Any(c => c.Card == spell);
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.False(offered);
        Assert.Equal(Zone.Graveyard, s.Card(spell).Zone);
    }

    // ------------------------------------------------------------------ Granted beam me up

    [Fact]
    public async Task DuringYourMainPhaseASorceryInYourGraveyardIsCastForItsManaCostReturningAnotherCreature()
    {
        var s = new Scenario();
        var granter = s.Add(P0, Make("Relay Beacon", "Creature — Beacon", GranterScript, "{1}", "2/2"));
        var hound = s.Add(P0, Make("Ferry Hound", "Creature — Hound", "{}", "{1}", "2/2"));
        s.Lands(P0, 2);
        var spell = PutInGraveyard(s, P0, Make("Rite Sorcery", "Sorcery", GainThree, "{1}{R}"));
        // The granting creature can't be the one returned: only the other creature is offered.
        s.Attacker.Choose = (_, request) => request.Options.Where(o => o.Id == hound).Select(o => o.Id).ToList();
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Id != hound).Take(count).Select(c => c.Id).ToList();
        CastOnce(s, spell);
        await s.RunUntilTurn();
        Assert.Equal(Zone.Hand, s.Card(hound).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(granter).Zone);
        Assert.Equal(Zone.Exile, s.Card(spell).Zone);
        Assert.Equal(23, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task WithOnlyTheGrantingCreatureTheSorceryIsNotCastFromTheGraveyard()
    {
        var s = new Scenario();
        s.Add(P0, Make("Relay Beacon", "Creature — Beacon", GranterScript, "{1}", "2/2"));
        s.Lands(P0, 2);
        var spell = PutInGraveyard(s, P0, Make("Rite Sorcery", "Sorcery", GainThree, "{1}{R}"));
        bool offered = false;
        s.Attacker.Act = (_, legal) =>
        {
            offered |= legal.OfType<CastSpell>().Any(c => c.Card == spell);
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.False(offered);
        Assert.Equal(Zone.Graveyard, s.Card(spell).Zone);
    }

    [Fact]
    public async Task TheGrantedBeamMeUpIsNotOfferedOnTheOpponentsTurn()
    {
        var s = new Scenario();
        s.Add(P0, Make("Relay Beacon", "Creature — Beacon", GranterScript, "{1}", "2/2"));
        s.Add(P0, Make("Ferry Hound", "Creature — Hound", "{}", "{1}", "2/2"));
        s.Lands(P0, 2);
        var spell = PutInGraveyard(s, P0, Make("Rite Sorcery", "Sorcery", GainThree, "{1}{R}"));
        bool offeredOnYourTurn = false, offeredOnOpponentsTurn = false;
        s.Attacker.Act = (_, legal) =>
        {
            bool offered = legal.OfType<CastSpell>().Any(c => c.Card == spell);
            if (s.Game.State.ActivePlayer == P0) offeredOnYourTurn |= offered;
            else offeredOnOpponentsTurn |= offered;
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn(3);
        Assert.True(offeredOnYourTurn);
        Assert.False(offeredOnOpponentsTurn);
    }

    // ------------------------------------------------------------------ Assimilate

    [Fact]
    public async Task AGraveyardCreatureAssimilatedEntersUnderYourControlAsABorgWithACounter()
    {
        var s = new Scenario();
        var drone = PutInGraveyard(s, P1, Make("Lost Drone", "Creature — Drone", "{}", "{1}{G}", "2/2"));
        var spell = s.InHand(P0, Make("Absorb Call", "Sorcery", """
            { "spell": { "targets": [{ "kind": "graveyardCard", "controller": "any", "filter": { "types": ["creature"] }, "text": "t" }], "effects": [{ "assimilate": "target" }] } }
            """, "{0}"));
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == drone) };
        CastOnce(s, spell);
        await s.RunUntilTurn();
        var card = s.Card(drone);
        Assert.Equal(Zone.Battlefield, card.Zone);
        Assert.Equal(P0, card.Controller);
        Assert.Equal(1, card.CounterCount(CounterKind.PlusOnePlusOne));
        Assert.True(card.Types.HasFlag(CardType.Artifact));
        Assert.True(card.Types.HasFlag(CardType.Creature));
        Assert.Equal(new[] { "Borg" }, card.CurrentSubtypes);
    }

    [Fact]
    public async Task AnOpponentsCreatureAssimilatedComesUnderYourControlAsABorgWithACounter()
    {
        var s = new Scenario();
        var wolf = s.Add(P1, Make("Foe Wolf", "Creature — Wolf", "{}", "{1}{G}", "2/2"));
        var spell = s.InHand(P0, Make("Seize Call", "Sorcery", """{ "spell": { "targets": ["creature:opponent"], "effects": [{ "assimilate": "target" }] } }""", "{0}"));
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == wolf) };
        CastOnce(s, spell);
        await s.RunUntilTurn();
        var card = s.Card(wolf);
        Assert.Equal(Zone.Battlefield, card.Zone);
        Assert.Equal(P0, card.Controller);
        Assert.Equal(1, card.CounterCount(CounterKind.PlusOnePlusOne));
        Assert.True(card.Types.HasFlag(CardType.Artifact));
        Assert.True(card.Types.HasFlag(CardType.Creature));
        Assert.Equal(new[] { "Borg" }, card.CurrentSubtypes);
    }

    [Fact]
    public async Task WithChooseOneOnlyTheCreatureYouChooseIsAssimilated()
    {
        var s = new Scenario();
        var first = s.Add(P1, Make("Foe Bear", "Creature — Bear", "{}", "{1}{G}", "2/2"));
        var second = s.Add(P1, Make("Foe Wolf", "Creature — Wolf", "{}", "{1}{G}", "2/2"));
        var spell = s.InHand(P0, Make("Pick Call", "Sorcery", """
            { "spell": { "effects": [{ "assimilate": { "each": { "types": ["creature"], "controller": "opponent" } }, "chooseOne": true }] } }
            """, "{0}"));
        s.Attacker.Choose = (_, _) => new[] { second };
        CastOnce(s, spell);
        await s.RunUntilTurn();
        Assert.Equal(P0, s.Card(second).Controller);
        Assert.Equal(1, s.Card(second).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(P1, s.Card(first).Controller);
        Assert.Equal(0, s.Card(first).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task AssimilatedWithThisFindsTheCreatureLaterAndDestroysIt()
    {
        var s = new Scenario();
        var hub = s.Add(P0, Make("Collective Hub", "Enchantment", """
            { "abilities": [
                { "cost": "{0}", "targets": [{ "kind": "graveyardCard", "controller": "any", "filter": { "types": ["creature"] }, "text": "t" }], "effects": [{ "assimilate": "target" }], "text": "Assimilate a creature card from a graveyard." },
                { "cost": "{0}", "effects": [{ "destroy": "assimilatedWithThis" }], "text": "Destroy the creatures assimilated with this." }
            ] }
            """, "{2}"));
        var drone = PutInGraveyard(s, P1, Make("Lost Drone", "Creature — Drone", "{}", "{1}{G}", "2/2"));
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == drone) };
        bool assimilated = false, destroyed = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!assimilated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == hub && a.Index == 0) is { } first)
            {
                assimilated = true;
                return first;
            }
            if (assimilated && !destroyed && s.Card(drone).Zone == Zone.Battlefield
                && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == hub && a.Index == 1) is { } second)
            {
                destroyed = true;
                return second;
            }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.True(assimilated);
        Assert.True(destroyed);
        Assert.Equal(Zone.Graveyard, s.Card(drone).Zone);
    }

    [Fact]
    public async Task IfYouCantAssimilateTheIfCantEffectsRun()
    {
        var s = new Scenario();
        var spell = s.InHand(P0, Make("Empty Hunt", "Sorcery", """
            { "spell": { "effects": [{ "assimilate": "exiledWithThis", "ifCant": [{ "gainLife": 4 }] }] } }
            """, "{0}"));
        CastOnce(s, spell);
        await s.RunUntilTurn();
        Assert.Equal(24, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task IfYouCantDoesNotRunWhenSomethingWasAssimilated()
    {
        var s = new Scenario();
        var wolf = s.Add(P1, Make("Foe Wolf", "Creature — Wolf", "{}", "{1}{G}", "2/2"));
        var spell = s.InHand(P0, Make("Seize Call", "Sorcery", """
            { "spell": { "targets": ["creature:opponent"], "effects": [{ "assimilate": "target", "ifCant": [{ "gainLife": 4 }] }] } }
            """, "{0}"));
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == wolf) };
        CastOnce(s, spell);
        await s.RunUntilTurn();
        Assert.Equal(P0, s.Card(wolf).Controller);
        Assert.Equal(20, s.Game.State.GetPlayer(P0).Life);
    }
}
