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
/// Vocabulary for a life total that can't change this turn, an opponent's hand locked for a turn (its spells and abilities forbidden, its
/// hand revealed, and a card from it castable), an artifact searched out of an opponent's library and exiled to be played this turn,
/// an opponent's mill doubled, a card in hand activated for mana, permanents that can't phase in, and copies of an exiled card cast a
/// number of times. The cards are invented.
/// </summary>
public class StardatesVocabularyTests
{
    private static int _next;

    private const string GainOne = """{ "spell": { "effects": [{ "gainLife": 1 }] } }""";

    private static CardDefinition Make(string name, string typeLine, string script, string cost = "", string? pt = null, string oracle = "", string[]? keywords = null)
    {
        var fields = new Dictionary<string, object?>
        {
            ["oracle_id"] = $"sdv-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine,
            ["oracle_text"] = oracle, ["keywords"] = keywords ?? Array.Empty<string>(),
        };
        if (pt is not null) { fields["power"] = pt.Split('/')[0]; fields["toughness"] = pt.Split('/')[1]; }
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(fields)))).First();
        var parsed = CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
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

    private static void ToGraveyard(Scenario s, PlayerId owner, CardId id)
    {
        var player = s.Game.State.GetPlayer(owner);
        player.Hand.Remove(id);
        player.Library.Remove(id);
        player.Graveyard.Add(id);
        s.Card(id).Zone = Zone.Graveyard;
    }

    // ------------------------------------------------------------------ Your life total can't change this turn

    private const string LockYourLife = """{ "spell": { "effects": [{ "lifeCantChangeThisTurn": "you" }] } }""";
    private const string LoseTwo = """{ "spell": { "effects": [{ "loseLife": 2 }] } }""";
    private const string DamageYou = """{ "spell": { "effects": [{ "damage": 2, "to": "you" }] } }""";
    private const string GainThree = """{ "spell": { "effects": [{ "gainLife": 3 }] } }""";

    [Fact]
    public async Task LifeCantChangeThisTurnStopsLifeLossDamageAndGainingLife()
    {
        var s = new Scenario();
        var hold = s.InHand(P0, Make("Still Breath", "Sorcery", LockYourLife, "{0}"));
        var lose = s.InHand(P0, Make("Quiet Loss", "Sorcery", LoseTwo, "{0}"));
        var burn = s.InHand(P0, Make("Quiet Burn", "Sorcery", DamageYou, "{0}"));
        var gain = s.InHand(P0, Make("Quiet Gain", "Sorcery", GainThree, "{0}"));
        CastInOrder(s, hold, lose, burn, gain);
        await s.RunUntilTurn();
        Assert.All(new[] { hold, lose, burn, gain }, id => Assert.Equal(Zone.Graveyard, s.Card(id).Zone)); // all four resolved
        Assert.Equal(20, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task LifeChangesAgainOnTheNextTurnAfterCleanup()
    {
        var s = new Scenario();
        var hold = s.InHand(P0, Make("Still Breath", "Sorcery", LockYourLife, "{0}"));
        var lose = s.InHand(P0, Make("Quiet Loss", "Sorcery", LoseTwo, "{0}"));
        s.Attacker.Act = (_, legal) =>
        {
            int turn = s.Game.State.TurnNumber;
            if (turn == 1 && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == hold) is { } a) return a;
            if (turn == 3 && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == lose) is { } b) return b;
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn(4);
        Assert.Equal(18, s.Game.State.GetPlayer(P0).Life); // the lock ended with turn 1, so turn 3's loss counts
    }

    // ------------------------------------------------------------------ An opponent's hand locked for a turn, a card from it castable

    private const string LockOpponentHand = """{ "spell": { "targets": ["opponent"], "effects": [{ "lockAndPlayFromHand": "target" }] } }""";
    private const string FoeIdol = """{ "abilities": [{ "cost": "{0}", "effects": [{ "gainLife": 1 }], "text": "invented" }] }""";

    [Fact]
    public async Task TheLockedOpponentCastsAndActivatesNothingThatTurnTheirHandIsRevealedAndYouCastFromIt()
    {
        var s = new Scenario();
        var hold = s.InHand(P0, Make("Hand Lock", "Sorcery", LockOpponentHand, "{0}"));
        var gift = s.InHand(P1, Make("Foe Gift", "Instant", GainOne, "{0}"));
        var charm = s.InHand(P1, Make("Foe Charm", "Instant", GainOne, "{0}"));
        var idol = s.Add(P1, Make("Foe Idol", "Artifact", FoeIdol, "{1}"));
        var castOffers = new List<int>();
        var abilityOffers = new List<int>();
        s.Defender.Act = (_, legal) =>
        {
            if (s.Card(hold).Zone == Zone.Graveyard) // the lock has resolved
            {
                if (legal.OfType<CastSpell>().Any(c => c.Card == charm)) castOffers.Add(s.Game.State.TurnNumber);
                if (legal.OfType<ActivateAbility>().Any(a => a.Source == idol)) abilityOffers.Add(s.Game.State.TurnNumber);
            }
            return PassPriority.Instance;
        };
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        CastInOrder(s, hold, gift);
        await s.RunUntilTurn();
        Assert.Equal(Zone.Graveyard, s.Card(gift).Zone); // cast by you from the opponent's hand
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life); // the spell's gain is yours
        Assert.True(s.Game.State.HandsRevealedFor.Contains((P1, 1)));
        Assert.Empty(castOffers);
        Assert.Empty(abilityOffers);
    }

    [Fact]
    public async Task TheLockEndsWithTheTurnSoTheOpponentCastsAndActivatesAgain()
    {
        var s = new Scenario();
        var hold = s.InHand(P0, Make("Hand Lock", "Sorcery", LockOpponentHand, "{0}"));
        var gift = s.InHand(P1, Make("Foe Gift", "Instant", GainOne, "{0}"));
        var charm = s.InHand(P1, Make("Foe Charm", "Instant", GainOne, "{0}"));
        var idol = s.Add(P1, Make("Foe Idol", "Artifact", FoeIdol, "{1}"));
        var castOffers = new List<int>();
        var abilityOffers = new List<int>();
        s.Defender.Act = (_, legal) =>
        {
            if (s.Card(hold).Zone == Zone.Graveyard) // the lock has resolved
            {
                if (legal.OfType<CastSpell>().Any(c => c.Card == charm)) castOffers.Add(s.Game.State.TurnNumber);
                if (legal.OfType<ActivateAbility>().Any(a => a.Source == idol)) abilityOffers.Add(s.Game.State.TurnNumber);
            }
            return PassPriority.Instance;
        };
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        CastInOrder(s, hold, gift);
        await s.RunUntilTurn(3);
        Assert.Contains(2, castOffers); // the opponent's turn 2: the lock is gone
        Assert.Contains(2, abilityOffers);
        Assert.False(s.Game.State.HandsRevealedFor.Contains((P1, 2)));
    }

    // ------------------------------------------------------------------ An artifact searched out of an opponent's library, exiled to be played this turn

    private const string SearchOpponentForArtifact = """{ "spell": { "targets": ["opponent"], "effects": [{ "searchLibraryTakeOnto": { "types": ["artifact"] }, "whose": "target", "exilePlayable": true }] } }""";

    [Fact]
    public async Task AnArtifactSearchedOutOfAnOpponentsLibraryIsExiledAndYouMayCastItThatTurn()
    {
        var s = new Scenario();
        var search = s.InHand(P0, Make("Quiet Search", "Sorcery", SearchOpponentForArtifact, "{0}"));
        var charm = s.Game.SetupInLibrary(P1, Make("Foe Charm", "Artifact", "{}", "{0}"));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Choose = (_, request) => request.Options.Take(1).Select(o => o.Id).ToList();
        bool restacked = false, searched = false;
        s.Attacker.Act = (_, legal) =>
        {
            // Libraries are shuffled as the game starts: the artifact is put back on top so it is not drawn into the opening hand.
            if (!restacked) { restacked = true; s.Restack(P1, charm); }
            if (!searched && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == search) is { } a) { searched = true; return a; }
            if (searched && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == charm) is { } b) return b;
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.Equal(Zone.Battlefield, s.Card(charm).Zone); // cast from exile on the same turn
        Assert.Equal(P0, s.Card(charm).Controller);
        Assert.False(s.Game.State.GetPlayer(P1).Library.Contains(charm));
    }

    [Fact]
    public async Task TheExiledArtifactIsNotPlayableOnALaterTurn()
    {
        var s = new Scenario();
        var search = s.InHand(P0, Make("Quiet Search", "Sorcery", SearchOpponentForArtifact, "{0}"));
        var charm = s.Game.SetupInLibrary(P1, Make("Foe Charm", "Artifact", "{}", "{0}"));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Choose = (_, request) => request.Options.Take(1).Select(o => o.Id).ToList();
        bool restacked = false, searched = false, castableLater = false;
        s.Attacker.Act = (_, legal) =>
        {
            int turn = s.Game.State.TurnNumber;
            if (!restacked) { restacked = true; s.Restack(P1, charm); }
            if (turn == 1 && !searched && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == search) is { } a) { searched = true; return a; }
            if (turn == 3 && legal.OfType<CastSpell>().Any(c => c.Card == charm)) castableLater = true;
            return PassPriority.Instance; // the artifact is left in exile on its turn
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn(4);
        Assert.False(castableLater);
        Assert.Equal(Zone.Exile, s.Card(charm).Zone);
        Assert.All(s.Game.State.PlayableFromExile.Where(p => p.Card == charm), p => Assert.Equal(1, p.UntilTurn));
    }

    // ------------------------------------------------------------------ An opponent's mill doubled

    private const string MillMirror = """{ "opponentsMillTwice": true }""";

    [Fact]
    public async Task WhenAnOpponentMillsWhileYouControlThisTheyMillTwiceThatMany()
    {
        var s = new Scenario();
        s.Add(P0, Make("Mill Mirror", "Enchantment", MillMirror, "{0}"));
        var spell = s.InHand(P0, Make("Quiet Mill", "Sorcery", """{ "spell": { "targets": ["opponent"], "effects": [{ "mill": 3, "who": "target" }] } }""", "{0}"));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        CastOnce(s, spell);
        await s.RunUntilTurn();
        Assert.Equal(6, s.Game.State.GetPlayer(P1).Graveyard.Count);
    }

    [Fact]
    public async Task YourOwnMillIsNotChanged()
    {
        var s = new Scenario();
        s.Add(P0, Make("Mill Mirror", "Enchantment", MillMirror, "{0}"));
        var spell = s.InHand(P0, Make("Own Mill", "Sorcery", """{ "spell": { "effects": [{ "mill": 3, "who": "you" }] } }""", "{0}"));
        CastOnce(s, spell);
        await s.RunUntilTurn();
        Assert.Equal(3, s.Game.State.GetPlayer(P0).Graveyard.Count(id => id != spell)); // the spell itself is in the graveyard too
        Assert.Empty(s.Game.State.GetPlayer(P1).Graveyard);
    }

    // ------------------------------------------------------------------ A card in hand activated for {4}, it puts itself onto the battlefield

    private const string ReturnFromHand = """{ "abilities": [{ "cost": "{4}, fromHand", "effects": [{ "reanimate": "self" }], "text": "invented" }] }""";

    [Fact]
    public async Task ACardInHandPaysFourAndPutsItselfOntoTheBattlefieldFromHand()
    {
        var s = new Scenario();
        s.Lands(P0, 4);
        var returner = s.InHand(P0, Make("Hand Returner", "Creature — Spirit", ReturnFromHand, "{4}", "2/2"));
        bool activated = false, offeredOnBattlefield = false;
        Zone? zoneWhileOnStack = null;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == returner) is { } a) { activated = true; return a; }
            if (activated && zoneWhileOnStack is null) zoneWhileOnStack = s.Card(returner).Zone; // the ability is on the stack
            if (s.Card(returner).Zone == Zone.Battlefield && legal.OfType<ActivateAbility>().Any(x => x.Source == returner)) offeredOnBattlefield = true;
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.Equal(Zone.Hand, zoneWhileOnStack); // not discarded as a cost: it stays in hand until the ability resolves
        Assert.Equal(Zone.Battlefield, s.Card(returner).Zone);
        Assert.Equal(4, s.Game.State.Battlefield.Select(s.Card).Count(c => c.Name == "Mountain" && c.Tapped));
        Assert.False(offeredOnBattlefield); // the ability works only from hand
    }

    [Fact]
    public async Task TheAbilityIsNotOfferedWithFewerThanFourMana()
    {
        var s = new Scenario();
        s.Lands(P0, 3);
        var returner = s.InHand(P0, Make("Hand Returner", "Creature — Spirit", ReturnFromHand, "{4}", "2/2"));
        bool offered = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (legal.OfType<ActivateAbility>().Any(a => a.Source == returner)) offered = true;
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.False(offered);
        Assert.Equal(Zone.Hand, s.Card(returner).Zone);
    }

    // ------------------------------------------------------------------ Permanents can't phase in

    private const string PhaseOutTargetWithBarrier = """
        { "spell": { "targets": ["creature:you"], "effects": [
            { "tokens": 1, "token": { "name": "Barrier Token", "types": "Creature — Wall", "colors": ["W"], "power": 0, "toughness": 4, "permanentsCantPhaseIn": true } },
            { "phaseOut": "target" }] } }
        """;

    [Fact]
    public async Task WhileATokenCantPhaseInYourPhasedOutPermanentsStayOutOnYourUntap()
    {
        var s = new Scenario();
        var bear = s.Add(P0, Make("Ash Bear", "Creature — Bear", "{}", "{1}", "2/2"));
        var spell = s.InHand(P0, Make("Barrier Note", "Sorcery", PhaseOutTargetWithBarrier, "{0}"));
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == bear) };
        CastOnce(s, spell);
        await s.RunUntilTurn(4); // your untap on turn 3 has passed
        Assert.DoesNotContain(bear, s.Game.State.Battlefield);
        Assert.Contains(s.Game.State.PhasedOut, p => p.Card == bear);
    }

    [Fact]
    public async Task OnceTheTokenLeavesThePhasedOutPermanentsPhaseInAtTheNextUntap()
    {
        var s = new Scenario();
        var bear = s.Add(P0, Make("Ash Bear", "Creature — Bear", "{}", "{1}", "2/2"));
        var spell = s.InHand(P0, Make("Barrier Note", "Sorcery", PhaseOutTargetWithBarrier, "{0}"));
        var snuff = s.InHand(P1, Make("Foe Snuff", "Instant", """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }] } }""", "{0}"));
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == bear) };
        CastOnce(s, spell);
        s.Defender.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card is { } c && s.Card(c).Name == "Barrier Token") };
        s.Defender.Act = (_, legal) =>
        {
            if (s.Game.State.TurnNumber == 2 && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == snuff) is { } a) return a;
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(4);
        Assert.Contains(bear, s.Game.State.Battlefield);
        Assert.DoesNotContain(s.Game.State.PhasedOut, p => p.Card == bear);
    }

    // ------------------------------------------------------------------ Copies of an exiled card cast a number of times

    private const string CopyExiledTwice = """
        { "spell": { "targets": [{ "kind": "graveyardCard", "controller": "you", "filter": { "types": ["instant"] } }],
          "effects": [{ "exile": "target" }, { "castCopy": "exiled", "times": 2 }] } }
        """;

    [Fact]
    public async Task AnExiledInstantIsCopiedAndTheCopiesAreCastTwiceWithoutPayingTheirCost()
    {
        var s = new Scenario();
        var old = s.InHand(P0, Make("Old Gift", "Instant", GainOne, "{0}"));
        ToGraveyard(s, P0, old);
        var spell = s.InHand(P0, Make("Copy Note", "Instant", CopyExiledTwice, "{0}"));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(old) };
        CastOnce(s, spell);
        await s.RunUntilTurn();
        Assert.Equal(Zone.Exile, s.Card(old).Zone);
        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life); // two copies, each gaining 1 for you
    }

    [Fact]
    public async Task WithNoInstantInYourGraveyardTheSpellHasNothingToExile()
    {
        var s = new Scenario();
        var old = s.InHand(P0, Make("Old Feast", "Sorcery", GainOne, "{0}"));
        ToGraveyard(s, P0, old);
        var spell = s.InHand(P0, Make("Copy Note", "Instant", CopyExiledTwice, "{0}"));
        CastOnce(s, spell);
        await s.RunUntilTurn();
        Assert.Equal(Zone.Hand, s.Card(spell).Zone); // no legal target: it can't be cast
        Assert.Equal(Zone.Graveyard, s.Card(old).Zone);
        Assert.Equal(20, s.Game.State.GetPlayer(P0).Life);
    }
}
