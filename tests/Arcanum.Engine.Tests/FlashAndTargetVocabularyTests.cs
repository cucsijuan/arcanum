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
/// Vocabulary of mana riders, experience, choosing new targets, targets chosen by an opponent, a creature that becomes a land,
/// casting a card exiled from a graveyard for free, a tap trigger granted to creatures, and looking at the top card of a library.
/// The cards are invented.
/// </summary>
public class FlashAndTargetVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string script, string cost = "", string? pt = null)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"flash-target-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = "",
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = Array.Empty<string>(),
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

    [Theory]
    [InlineData("Grove Bear", "Creature — Bear", 1)]        // a non-Human creature spell: enters with a +1/+1 counter
    [InlineData("Town Cleric", "Creature — Human Cleric", 0)] // a Human creature spell: no counter
    public async Task ManaFromTheRiderCreatureGivesANonHumanCreatureSpellACounter(string name, string typeLine, int counters)
    {
        var s = new Scenario();
        s.Add(P0, Make("Rider Elf", "Creature — Elf", """{ "tapForMana": "any", "manaRider": "NonHumanCreatureEntersWithCounter" }""", "{1}", "1/1"));
        var creature = s.InHand(P0, Make(name, typeLine, "{}", "{1}", "2/2"));
        CastOnce(s, creature);
        await s.RunUntilTurn();
        Assert.Equal(Zone.Battlefield, s.Card(creature).Zone);
        Assert.Equal(counters, s.Card(creature).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task AfterBothPlayersDiscardedThisTurnYouGetAnExperienceCounterForEach()
    {
        var s = new Scenario();
        var discard = s.InHand(P0, Make("Both Sides", "Sorcery", """{ "spell": { "effects": [{ "discard": 1, "who": "everyone" }] } }""", "{0}"));
        var tally = s.InHand(P0, Make("Tally Note", "Sorcery", """{ "spell": { "effects": [{ "getExperienceCounters": "playersWhoDiscardedThisTurn" }] } }""", "{0}"));
        // Player 0 discards a land (not the tally note) when the discard resolves.
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Id != tally).Take(count).Select(c => c.Id).ToList();
        s.Attacker.Act = (_, legal) =>
        {
            if (legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == discard) is { } first) return first;
            if (legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == tally) is { } second) return second;
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.Equal(2, s.Game.State.GetPlayer(P0).Experience);
    }

    [Fact]
    public async Task YouMayChooseNewTargetsForAnOpponentsSpell()
    {
        var s = new Scenario();
        var mine = s.Add(P0, Make("Mine Bear", "Creature — Bear", "{}", "{1}{G}", "2/2"));
        var theirs = s.Add(P1, Make("Their Wolf", "Creature — Wolf", "{}", "{1}{G}", "2/2"));
        var zap = s.InHand(P1, Make("Zap Spell", "Instant", """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }] } }""", "{R}"));
        var redirect = s.InHand(P0, Make("Glance Away", "Instant", """
            { "spell": { "targets": [{ "kind": "spellOrAbility" }], "effects": [{ "changeTarget": "target", "allTargets": true }] } }
            """, "{R}"));
        s.Lands(P0, 1);
        s.Lands(P1, 1);
        bool responded = false;
        s.Defender.Act = (_, legal) =>
        {
            if (legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == zap) is { } cast) return cast;
            return PassPriority.Instance;
        };
        s.Defender.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == mine) };
        s.Attacker.Act = (view, legal) =>
        {
            // Respond to the opponent's spell while it is the only thing on the stack.
            if (!responded && view.Stack.Count == 1 && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == redirect) is { } cast)
            {
                responded = true;
                return cast;
            }
            return PassPriority.Instance;
        };
        // The redirect's own target is the opponent's spell (listed as its card); then the spell's new target: the opponent's creature.
        s.Attacker.Targets = (_, request) => request.LegalAt(0).Any(t => t.Card == zap)
            ? new[] { request.LegalAt(0).First(t => t.Card == zap) }
            : new[] { request.LegalAt(0).First(t => t.Card == theirs) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.True(responded);
        Assert.Equal(Zone.Battlefield, s.Card(mine).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(theirs).Zone);
    }

    [Fact]
    public async Task AnOpponentChoosesTheSecondTargetOfAnActivatedAbility()
    {
        var s = new Scenario();
        var engine = s.Add(P0, Make("Hex Engine", "Enchantment", """
            { "abilities": [{ "cost": "{0}", "activateIf": "yourTurnBeforeAttackers", "targets": ["creature", { "kind": "creature", "chosenByOpponent": true }],
                "effects": [{ "destroy": "target" }, { "destroy": "target2" }], "text": "Destroy target creature and target creature an opponent chooses." }] }
            """, "{2}"));
        var bear = s.Add(P0, Make("Own Bear", "Creature — Bear", "{}", "{1}{G}", "2/2"));
        var wolf = s.Add(P1, Make("Other Wolf", "Creature — Wolf", "{}", "{1}{G}", "2/2"));
        int opponentChose = 0;
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == bear) };
        s.Defender.Targets = (_, request) =>
        {
            opponentChose++;
            return new[] { request.LegalAt(0).First(t => t.Card == wolf) };
        };
        bool activated = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == engine) is { } act) { activated = true; return act; }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.True(activated);
        Assert.Equal(1, opponentChose);
        Assert.Equal(Zone.Graveyard, s.Card(bear).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(wolf).Zone);
    }

    [Fact]
    public async Task TheAbilityWithAnOpponentsChoiceIsOfferedOnlyDuringYourTurnBeforeAttackers()
    {
        var s = new Scenario();
        var engine = s.Add(P0, Make("Hex Engine", "Enchantment", """
            { "abilities": [{ "cost": "{0}", "activateIf": "yourTurnBeforeAttackers", "targets": ["creature", { "kind": "creature", "chosenByOpponent": true }],
                "effects": [{ "destroy": "target" }, { "destroy": "target2" }], "text": "Destroy target creature and target creature an opponent chooses." }] }
            """, "{2}"));
        s.Add(P0, Make("Own Bear", "Creature — Bear", "{}", "{1}{G}", "2/2"));
        s.Add(P1, Make("Other Wolf", "Creature — Wolf", "{}", "{1}{G}", "2/2"));
        bool offeredOnYourTurn = false, offeredOnOpponentsTurn = false;
        s.Attacker.Act = (_, legal) =>
        {
            bool offered = legal.OfType<ActivateAbility>().Any(a => a.Source == engine);
            if (s.Game.State.ActivePlayer == P0) offeredOnYourTurn |= offered;
            else offeredOnOpponentsTurn |= offered;
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn(3);
        Assert.True(offeredOnYourTurn);
        Assert.False(offeredOnOpponentsTurn);
    }

    [Fact]
    public async Task ACreatureThatDiesReturnsAsATappedNoncreatureLandNamedMoon()
    {
        var s = new Scenario();
        var hound = s.Add(P0, Make("Dying Hound", "Creature — Hound", """
            { "abilities": [{ "trigger": "dies", "if": "sourceWasNonlandCreature", "effects": [{ "reanimate": "self", "tapped": true, "setTypes": ["land"], "setName": "Moon", "grantsMana": "{C}" }], "text": "When this creature dies, it returns to the battlefield as a tapped land named Moon." }] }
            """, "{1}", "2/2"));
        var blast = s.InHand(P0, Make("Quiet Blast", "Sorcery", """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }] } }""", "{0}"));
        CastOnce(s, blast);
        await s.RunUntilTurn();
        Assert.Equal("Moon", s.Card(hound).Name);
        Assert.Equal(Zone.Battlefield, s.Card(hound).Zone);
        Assert.True(s.Card(hound).Tapped);
        Assert.True(s.Card(hound).Types.HasFlag(CardType.Land));
        Assert.False(s.Card(hound).Types.HasFlag(CardType.Creature));
    }

    [Fact]
    public async Task ASorceryExiledFromYourGraveyardIsCastForFreeAndEndsInExile()
    {
        var s = new Scenario();
        var engine = s.Add(P0, Make("Salvage Engine", "Artifact", """
            { "abilities": [{ "cost": "{0}", "effects": [
                { "exileRandomFromGraveyard": 1, "filter": { "types": ["sorcery"], "maxManaValue": 3 } },
                { "castFreeNow": "exiled", "exileInstead": true }
              ], "text": "Exile a random sorcery card with mana value 3 or less from your graveyard, then you may cast it without paying its mana cost." }] }
            """, "{2}"));
        var sorcery = PutInGraveyard(s, P0, Make("Cheap Feast", "Sorcery", """{ "spell": { "effects": [{ "gainLife": 5 }] } }""", "{2}"));
        bool activated = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == engine) is { } act) { activated = true; return act; }
            return PassPriority.Instance;
        };
        s.Attacker.Choose = (_, request) => request.Options.Take(1).Select(o => o.Id).ToList();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.True(activated);
        Assert.Equal(25, s.Game.State.GetPlayer(P0).Life); // the sorcery was cast and gained 5 life
        Assert.Equal(Zone.Exile, s.Card(sorcery).Zone);
    }

    [Fact]
    public async Task AGrantedTapTriggerOnlyCountsTheFirstTapOfYourTurn()
    {
        var s = new Scenario();
        s.Add(P0, Make("Tapping Banner", "Enchantment", """
            { "abilities": [{ "static": { "affects": "creatures:you", "grants": [{ "trigger": "becomesTapped", "when": { "all": ["yourTurn", "firstTappedThisTurn"] }, "effects": [{ "counters": 1, "what": "self" }], "text": "Whenever this creature becomes tapped for the first time this turn, put a +1/+1 counter on it." }] }, "text": "Creatures you control have the granted ability." }] }
            """, "{2}"));
        var winder = s.Add(P0, Make("Tap Winder", "Enchantment", """
            { "abilities": [{ "cost": "{0}", "targets": ["creature:you"], "effects": [{ "untap": "target" }, { "tap": "target" }], "text": "Untap target creature you control, then tap it." }] }
            """, "{2}"));
        var runner = s.Add(P0, Make("Runner", "Creature — Dog", "{}", "{1}", "2/2"));
        bool retapped = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!retapped && s.Card(runner).Tapped && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == winder) is { } act) { retapped = true; return act; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.True(retapped);
        Assert.Equal(1, s.Card(runner).CounterCount(CounterKind.PlusOnePlusOne));
    }

    private const string LookScript = """
        { "abilities": [{ "cost": "{0}", "effects": [{ "lookAtTopRoutes": [{ "filter": { "subtype": "Bison" }, "to": "battlefield" }, { "filter": { "types": ["creature"] }, "to": "hand", "reveal": true }], "otherwise": "graveyard" }], "text": "Look at the top card of your library." }] }
        """;

    [Theory]
    [InlineData(false, Zone.Hand)]       // a creature that isn't a Bison: option 0 is the hand route
    [InlineData(true, Zone.Graveyard)]   // a land: option 0 is the otherwise route, the graveyard
    public async Task TheTopCardOfYourLibraryGoesToTheRouteChosen(bool land, Zone expected)
    {
        var s = new Scenario();
        var lens = s.Add(P0, Make("Scout Lens", "Enchantment", LookScript, "{2}"));
        var top = s.Game.SetupInLibrary(P0, land ? GenericCards.Forest : Make("Plain Wolf", "Creature — Wolf", "{}", "{1}{G}", "2/2"));
        bool restacked = false, activated = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!restacked) { restacked = true; s.Restack(P0, top); }
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == lens) is { } act) { activated = true; return act; }
            return PassPriority.Instance;
        };
        s.Attacker.Option = (_, _) => 0;
        // The card taken into hand is kept: the cleanup step's discard takes a land instead.
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Id != top).Take(count).Select(c => c.Id).ToList();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.True(activated);
        Assert.Equal(expected, s.Card(top).Zone);
    }
}
