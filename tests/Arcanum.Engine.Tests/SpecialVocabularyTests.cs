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

/// <summary>
/// Vocabulary for spectacle, a rule that stops life gain for the turn, a counter that targets your permanents, exiling cards of
/// one name, milling while colors are shared, an Aura that redirects damage to you, destroying with X and revealing a creature
/// per permanent destroyed, conditions on searching and casting, a random choice, taking control of a spell, an alternative cost
/// that exiles cards, a copy for each other player, quantities of artifacts, creatures, card types, sacrifice look-backs, granted
/// mana, colors of monocolored creatures, restrictions on opponents during your turn, playing exiled cards until your next turn,
/// a rule that adds a Map when artifact tokens are created, a counter that puts a permanent spell onto the battlefield, a creature
/// that can't attack a player attacked this turn, and an ability that can be activated only during one step.
/// </summary>
public class SpecialVocabularyTests
{
    private static int _next;

    /// <summary>A card from invented oracle data and a script, built through the card factory like an import.</summary>
    private static CardDefinition Scripted(string name, string typeLine, string manaCost, string script, string oracle = "", string? power = null, string? toughness = null)
    {
        var fields = new Dictionary<string, object?>
        {
            ["oracle_id"] = $"special-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = manaCost,
            ["type_line"] = typeLine, ["oracle_text"] = oracle,
        };
        if (power is not null) { fields["power"] = power; fields["toughness"] = toughness; }
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(fields)))).First();
        var parsed = CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    /// <summary>A creature with a mana cost, so that it has colors.</summary>
    private static CardDefinition Colored(string name, string manaCost, int power = 1, int toughness = 1) =>
        Creature(name, power, toughness) with { ManaCost = ManaCost.Parse(manaCost) };

    /// <summary>A plain artifact without abilities.</summary>
    private static CardDefinition Artifact(string name) => new() { Name = name, Types = CardType.Artifact };

    /// <summary>A scenario in which the attacker never attacks; each test sets how it acts.</summary>
    private static Scenario Quiet()
    {
        var s = new Scenario();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        return s;
    }

    /// <summary>The number of cards the player has drawn so far in the game.</summary>
    private static int Draws(Scenario s, PlayerId player) => s.Game.Log.Count(e => e is CardDrawn d && d.Player == player);

    /// <summary>Whether the card can be cast from the legal actions.</summary>
    private static CastSpell? CastFor(IReadOnlyList<PlayerAction> legal, CardId card) =>
        legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == card);

    /// <summary>Casts the card when it is legal, otherwise passes.</summary>
    private static PlayerAction CastOr(IReadOnlyList<PlayerAction> legal, CardId card) =>
        CastFor(legal, card) as PlayerAction ?? PassPriority.Instance;

    /// <summary>Whether a spell has resolved, from the event log.</summary>
    private static bool Resolved(Scenario s, CardId card) => s.Game.Log.Any(e => e is SpellResolved r && r.Card == card);

    /// <summary>Whether an ability of the source has resolved, from the event log.</summary>
    private static bool AbilityResolvedFrom(Scenario s, CardId source) => s.Game.Log.Any(e => e is AbilityResolved r && r.Source == source);

    /// <summary>The damage dealt to the card during the game (damage wears off at cleanup, so the log is read).</summary>
    private static int DamageTo(Scenario s, CardId card) => s.Game.Log.OfType<DamageDealt>().Where(d => d.TargetCard == card).Sum(d => d.Amount);

    // ------------------------------------------------------------------ spectacle

    private static CardDefinition Spectacle() => Scripted("Test Spectacle", "Sorcery", "{5}{R}",
        """{ "spectacle": "{R}", "spell": { "effects": [{ "draw": 1 }] } }""");

    private static CardDefinition Ping() => Scripted("Test Ping", "Instant", "{R}",
        """{ "spell": { "targets": [{ "kind": "player", "controller": "opponent" }], "effects": [{ "damage": 1, "to": "target" }] } }""");

    [Fact]
    public async Task SpectacleCostCastsTheSpellAfterAnOpponentLostLifeThisTurn()
    {
        var s = new Scenario();
        var spectacle = s.InHand(P0, Spectacle());
        var ping = s.InHand(P0, Ping());
        s.Lands(P0, 2);
        bool offered = false, pinged = false;
        int drawsBefore = -1;
        s.Attacker.Act = (_, legal) =>
        {
            if (!pinged && CastFor(legal, ping) is { } pingCast)
            {
                pinged = true; // the opponent loses life, so spectacle is on
                return pingCast;
            }
            if (drawsBefore < 0 && CastFor(legal, spectacle) is { } cast)
            {
                offered = true;
                drawsBefore = Draws(s, P0);
                return cast;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);
        Assert.True(offered); // the cast options include the spectacle cost of {R}
        Assert.Equal(Zone.Graveyard, s.Card(spectacle).Zone);
        Assert.Equal(1, Draws(s, P0) - drawsBefore);
    }

    [Fact]
    public async Task SpectacleCostIsNotCastableWithOnlyRedWhenNoOpponentLostLife()
    {
        var s = new Scenario();
        var spectacle = s.InHand(P0, Spectacle());
        s.Lands(P0, 1);
        bool offered = false;
        s.Attacker.Act = (_, legal) =>
        {
            offered |= CastFor(legal, spectacle) is not null;
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);
        Assert.False(offered);
    }

    // ------------------------------------------------------------------ players can't gain life this turn

    [Fact]
    public async Task PlayersCantGainLifeThisTurnStopsLifeGainForBothPlayersUntilTheNextTurn()
    {
        var hush = Scripted("Test Hush", "Instant", "{R}", """{ "spell": { "effects": [{ "playersCantGainLifeThisTurn": true }] } }""");
        var mend = Scripted("Test Mend", "Instant", "{R}", """{ "spell": { "effects": [{ "gainLife": 3 }] } }""");
        var s = new Scenario();
        var hushId = s.InHand(P0, hush);
        var mendId = s.InHand(P0, mend);
        var laterMendId = s.InHand(P0, mend);
        var opponentMendId = s.InHand(P1, mend);
        s.Lands(P0, 2);
        s.Lands(P1, 1);
        s.Attacker.Act = (_, legal) =>
        {
            if (CastFor(legal, hushId) is { } hushCast) return hushCast;
            if (Resolved(s, hushId) && CastFor(legal, mendId) is { } mendCast) return mendCast;
            if (s.Game.State.TurnNumber == 3 && CastFor(legal, laterMendId) is { } later) return later;
            return PassPriority.Instance;
        };
        s.Defender.Act = (_, legal) =>
        {
            // the opponent gains life in response to the first gain, still during the same turn
            if (s.Game.Log.Any(e => e is SpellCast c && c.Card == mendId) && CastFor(legal, opponentMendId) is { } cast) return cast;
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);
        Assert.Equal(20, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(20, s.Game.State.GetPlayer(P1).Life);
        await s.RunUntilTurn(4);
        Assert.Equal(23, s.Game.State.GetPlayer(P0).Life); // the next turn it works again
    }

    // ------------------------------------------------------------------ counter targeting your spell or permanent

    /// <summary>Runs a counter for the opponent's Zap aimed at either the caster's creature or the opponent's own; returns whether the counter was offered and the damage the target took.</summary>
    private static async Task<(bool Offered, int Damage)> CounterAttempt(bool yourCreature)
    {
        var parry = Scripted("Test Parry", "Instant", "{R}",
            """{ "spell": { "targets": [{ "kind": "spell", "filter": { "targetsYouOrYourPermanent": true } }], "effects": [{ "counter": "target" }] } }""");
        var zap = Scripted("Test Zap", "Instant", "{R}",
            """{ "spell": { "targets": [{ "kind": "creature", "controller": "any" }], "effects": [{ "damage": 1, "to": "target" }] } }""");
        var s = Quiet();
        var mine = s.Add(P0, Creature("Test Ward", 2, 2));
        var theirs = s.Add(P1, Creature("Test Bear", 2, 2));
        var parryId = s.InHand(P0, parry);
        var zapId = s.InHand(P1, zap);
        s.Lands(P0, 1);
        s.Lands(P1, 1);
        var target = yourCreature ? mine : theirs;
        s.Defender.Targets = (_, _) => new[] { Target.Of(target) };
        bool offered = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (CastFor(legal, parryId) is { } counter)
            {
                offered = true;
                return counter;
            }
            return PassPriority.Instance;
        };
        s.Defender.Act = (_, legal) => CastOr(legal, zapId);
        await s.RunUntilTurn(3);
        return (offered, DamageTo(s, target));
    }

    [Fact]
    public async Task ACounterTargetingASpellThatTargetsYourCreatureCanCounterIt()
    {
        var (offered, damage) = await CounterAttempt(yourCreature: true);
        Assert.True(offered);
        Assert.Equal(0, damage); // the Zap was countered, so the creature took no damage
    }

    [Fact]
    public async Task ACounterTargetingASpellThatTargetsTheOpponentsOwnCreatureIsNotLegal()
    {
        var (offered, damage) = await CounterAttempt(yourCreature: false);
        Assert.False(offered);
        Assert.Equal(1, damage); // the Zap resolved
    }

    // ------------------------------------------------------------------ exile every card with the same name

    [Fact]
    public async Task ExilingATargetAlsoExilesEveryOtherPermanentWithTheSameName()
    {
        var purge = Scripted("Test Purge", "Instant", "{R}",
            """{ "spell": { "targets": [{ "kind": "creature", "controller": "opponent" }], "effects": [{ "exile": "target", "alsoSameName": true }] } }""");
        var s = Quiet();
        var ghostA = s.Add(P1, Creature("Test Ghost", 1, 1));
        var ghostB = s.Add(P1, Creature("Test Ghost", 1, 1));
        var wisp = s.Add(P1, Creature("Test Wisp", 1, 1));
        var purgeId = s.InHand(P0, purge);
        s.Lands(P0, 1);
        s.Attacker.Targets = (_, _) => new[] { Target.Of(ghostA) };
        s.Attacker.Act = (_, legal) => CastOr(legal, purgeId);
        await s.RunUntilTurn(2);
        Assert.Equal(Zone.Exile, s.Card(ghostA).Zone);
        Assert.Equal(Zone.Exile, s.Card(ghostB).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(wisp).Zone);
    }

    // ------------------------------------------------------------------ mill while sharing a color

    [Fact]
    public async Task MillTwoWhileSharingColorMillsUntilTwoMilledCardsShareNoColor()
    {
        var grind = Scripted("Test Grind", "Instant", "{R}",
            """{ "spell": { "targets": [{ "kind": "player", "controller": "opponent" }], "effects": [{ "millTwoWhileSharingColor": "target" }] } }""");
        var s = new Scenario();
        var grindId = s.InHand(P0, grind);
        s.Lands(P0, 1);
        var ids = new[]
        {
            s.Game.SetupInLibrary(P1, Colored("Test Ruby", "{R}")),
            s.Game.SetupInLibrary(P1, Colored("Test Garnet", "{R}")),
            s.Game.SetupInLibrary(P1, Colored("Test Sapphire", "{U}")),
            s.Game.SetupInLibrary(P1, Colored("Test Azure", "{U}")),
            s.Game.SetupInLibrary(P1, Colored("Test Emerald", "{G}")),
            s.Game.SetupInLibrary(P1, Colored("Test Pearl", "{W}")),
        };
        bool stacked = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!stacked)
            {
                stacked = true;
                s.Restack(P1, ids); // red, red, blue, blue, green, white from the top
            }
            return CastOr(legal, grindId);
        };
        await s.RunUntilTurn(2);
        var graveyard = s.Game.State.GetPlayer(P1).Graveyard;
        Assert.Equal(6, graveyard.Count);
        Assert.All(ids, id => Assert.Contains(id, graveyard));
    }

    // ------------------------------------------------------------------ Aura that redirects your damage to itself

    [Fact]
    public async Task DamageDealtToYouIsDealtToTheEnchantedCreatureInstead()
    {
        var aura = Scripted("Test Guard Aura", "Enchantment — Aura", "{1}{W}",
            """{ "aura": "creature", "rules": ["RedirectYourDamageToEnchanted"] }""", "Enchant creature");
        var bolt = Scripted("Test Bolt", "Instant", "{R}",
            """{ "spell": { "targets": [{ "kind": "player", "controller": "any" }], "effects": [{ "damage": 3, "to": "target" }] } }""");
        var s = Quiet();
        var bulwark = s.Add(P0, Creature("Test Bulwark", 2, 5));
        s.Game.SetupPermanent(P0, aura, bulwark);
        var boltId = s.InHand(P1, bolt);
        s.Lands(P1, 1);
        s.Defender.Targets = (_, _) => new[] { Target.Of(P0) };
        s.Defender.Act = (_, legal) => CastOr(legal, boltId);
        await s.RunUntilTurn(3);
        Assert.Equal(20, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(3, DamageTo(s, bulwark));
    }

    // ------------------------------------------------------------------ destroy with X, reveal per destroyed permanent

    [Fact]
    public async Task DestroyingPermanentsRevealsACreatureForEachOneForItsOwner()
    {
        var sweep = Scripted("Test Sweep", "Instant", "{X}{R}{R}{R}", """
            { "spell": {
                "targets": [{ "kind": "permanent", "filter": { "types": ["artifact", "creature"] }, "countOf": "X" }],
                "effects": [{ "destroy": "eachTarget" }, { "revealUntilPerDestroyed": { "types": ["artifact", "creature"] } }]
            } }
            """);
        var s = new Scenario();
        var mine = s.Add(P0, Creature("Test Scout", 1, 1));
        var theirs = s.Add(P1, Creature("Test Raider", 1, 1));
        var sweepId = s.InHand(P0, sweep);
        s.Lands(P0, 5);
        var ownLand = s.Game.SetupInLibrary(P0, GenericCards.Forest);
        var ownCreature = s.Game.SetupInLibrary(P0, Creature("Test Hunter", 2, 2));
        var opponentLand = s.Game.SetupInLibrary(P1, GenericCards.Forest);
        var opponentCreature = s.Game.SetupInLibrary(P1, Creature("Test Stalker", 2, 2));
        bool restacked = false;
        s.Attacker.Number = (_, _) => 2; // X = 2
        s.Attacker.Targets = (_, _) => new[] { Target.Of(mine), Target.Of(theirs) };
        s.Attacker.Act = (_, legal) =>
        {
            if (!restacked)
            {
                restacked = true;
                s.Restack(P0, ownLand, ownCreature); // a land on top, then a creature
                s.Restack(P1, opponentLand, opponentCreature);
            }
            return CastOr(legal, sweepId);
        };
        await s.RunUntilTurn(2);
        Assert.Equal(Zone.Battlefield, s.Card(ownCreature).Zone);
        Assert.Equal(P0, s.Card(ownCreature).Controller);
        Assert.Equal(Zone.Battlefield, s.Card(opponentCreature).Zone);
        Assert.Equal(P1, s.Card(opponentCreature).Controller);
        Assert.Equal(Zone.Library, s.Card(ownLand).Zone); // lands stay in the library
        Assert.Equal(Zone.Library, s.Card(opponentLand).Zone);
    }

    // ------------------------------------------------------------------ conditions on the opponent's search and spells

    private static CardDefinition Ledger(string condition) => Scripted("Test Ledger", "Instant", "{R}",
        $$"""{ "spell": { "effects": [{ "if": {{condition}}, "then": [{ "draw": 2 }], "else": [{ "draw": 1 }] }] } }""");

    /// <summary>The cards the controller draws from a spell that draws 2 when the opponent searched their library this turn, 1 otherwise.</summary>
    private static async Task<int> DrawsAfterOpponentSearch(bool searched)
    {
        var ledger = Scripted("Test Ledger", "Instant", "{R}",
            """{ "spell": { "effects": [{ "if": "opponentSearchedLibraryThisTurn", "then": [{ "draw": 2 }], "else": [{ "draw": 1 }] }] } }""");
        var seek = Scripted("Test Seek", "Sorcery", "{1}",
            """{ "spell": { "effects": [{ "search": { "types": ["land"] }, "count": 1, "to": "hand" }] } }""");
        var s = new Scenario();
        var seekId = s.InHand(P1, seek);
        s.Lands(P1, 1);
        var ledgerId = s.InHand(P0, ledger);
        s.Lands(P0, 1);
        s.Defender.Act = (_, legal) => searched ? CastOr(legal, seekId) : PassPriority.Instance;
        int before = -1;
        s.Attacker.Act = (_, legal) =>
        {
            bool ready = !searched || Resolved(s, seekId);
            if (before < 0 && ready && CastFor(legal, ledgerId) is { } cast)
            {
                before = Draws(s, P0);
                return cast;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3);
        return Draws(s, P0) - before;
    }

    [Fact]
    public async Task AfterAnOpponentSearchedTheirLibraryThisTurnYouDrawTwo()
    {
        Assert.Equal(2, await DrawsAfterOpponentSearch(searched: true));
    }

    [Fact]
    public async Task WithoutAnOpponentSearchYouDrawOne()
    {
        Assert.Equal(1, await DrawsAfterOpponentSearch(searched: false));
    }

    /// <summary>The cards the controller draws from a spell that draws 2 when the opponent cast two spells this turn, 1 otherwise.</summary>
    private static async Task<int> DrawsAfterOpponentCasts(int spells)
    {
        var ledger = Ledger("""{ "opponentCastSpellsThisTurn": 2 }""");
        var spark = Scripted("Test Spark", "Instant", "{R}", """{ "spell": { "effects": [{ "gainLife": 1 }] } }""");
        var s = new Scenario();
        var sparks = Enumerable.Range(0, spells).Select(_ => s.InHand(P1, spark)).ToList();
        s.Lands(P1, spells);
        var ledgerId = s.InHand(P0, ledger);
        s.Lands(P0, 1);
        s.Defender.Act = (_, legal) =>
        {
            foreach (var id in sparks)
                if (CastFor(legal, id) is { } cast) return cast;
            return PassPriority.Instance;
        };
        int before = -1;
        s.Attacker.Act = (_, legal) =>
        {
            int resolved = s.Game.Log.Count(e => e is SpellResolved r && sparks.Contains(r.Card));
            if (before < 0 && resolved == spells && CastFor(legal, ledgerId) is { } cast)
            {
                before = Draws(s, P0);
                return cast;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3);
        return Draws(s, P0) - before;
    }

    [Fact]
    public async Task AfterAnOpponentCastTwoSpellsThisTurnYouDrawTwo()
    {
        Assert.Equal(2, await DrawsAfterOpponentCasts(2));
    }

    [Fact]
    public async Task AfterAnOpponentCastOneSpellThisTurnYouDrawOne()
    {
        Assert.Equal(1, await DrawsAfterOpponentCasts(1));
    }

    // ------------------------------------------------------------------ random choice

    [Fact]
    public async Task AChooseEffectAtRandomAsksNoChoiceAndDoesExactlyOneOption()
    {
        var lottery = Scripted("Test Lottery", "Instant", "{R}", """
            { "spell": { "effects": [{ "chooseEffect": [
                { "text": "Gain 1 life", "effects": [{ "gainLife": 1 }] },
                { "text": "Gain 2 life", "effects": [{ "gainLife": 2 }] },
                { "text": "Gain 3 life", "effects": [{ "gainLife": 3 }] }
            ], "atRandom": true }] } }
            """);
        var s = new Scenario();
        var lotteryId = s.InHand(P0, lottery);
        s.Lands(P0, 1);
        bool asked = false;
        s.Attacker.Modes = (_, request) =>
        {
            asked = true;
            return request.Possible.Take(request.Min).ToList();
        };
        s.Attacker.Option = (_, _) =>
        {
            asked = true;
            return 0;
        };
        s.Attacker.Act = (_, legal) => CastOr(legal, lotteryId);
        await s.RunUntilTurn(2);
        Assert.False(asked);
        Assert.Contains(s.Game.State.GetPlayer(P0).Life - 20, new[] { 1, 2, 3 });
    }

    // ------------------------------------------------------------------ taking control of a spell

    [Fact]
    public async Task GainControlOfASpellMakesItResolveUnderYourControl()
    {
        var commandeer = Scripted("Test Commandeer", "Instant", "{R}",
            """{ "spell": { "targets": [{ "kind": "spell" }], "effects": [{ "gainControlOfSpell": "target" }] } }""");
        var tidings = Scripted("Test Tidings", "Sorcery", "{1}", """{ "spell": { "effects": [{ "draw": 2 }] } }""");
        var s = new Scenario();
        var commandeerId = s.InHand(P0, commandeer);
        s.Lands(P0, 1);
        var tidingsId = s.InHand(P1, tidings);
        s.Lands(P1, 1);
        s.Defender.Act = (_, legal) => CastOr(legal, tidingsId);
        int youBefore = -1, opponentBefore = -1;
        s.Attacker.Act = (_, legal) =>
        {
            if (youBefore < 0 && CastFor(legal, commandeerId) is { } cast)
            {
                youBefore = Draws(s, P0);
                opponentBefore = Draws(s, P1);
                return cast;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3);
        Assert.Equal(2, Draws(s, P0) - youBefore); // the sorcery's controller draws
        Assert.Equal(0, Draws(s, P1) - opponentBefore);
    }

    // ------------------------------------------------------------------ alternative cost that exiles cards from hand

    /// <summary>Casts the spell for its alternative cost with <paramref name="blueCards"/> other blue cards in hand; returns whether it was offered and how many blue cards were exiled.</summary>
    private static async Task<(bool Offered, int Exiled)> AlternativeCostWithBlueCards(int blueCards)
    {
        var surge = Scripted("Test Surge Spell", "Sorcery", "{5}{U}{U}", """
            { "alternativeCost": { "cost": "{0}", "extra": { "exileFromHand": { "colors": ["U"] }, "exileFromHandCount": 2 } },
              "spell": { "effects": [{ "gainLife": 4 }] } }
            """);
        var s = new Scenario();
        var spell = s.InHand(P0, surge);
        var blue = Colored("Test Blue Bear", "{U}");
        var blues = Enumerable.Range(0, blueCards).Select(_ => s.InHand(P0, blue)).ToList();
        bool offered = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (CastFor(legal, spell) is { } cast)
            {
                offered = true;
                return cast;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);
        return (offered, blues.Count(id => s.Card(id).Zone == Zone.Exile));
    }

    [Fact]
    public async Task AlternativeCostExilesTwoOtherBlueCardsFromHand()
    {
        var (offered, exiled) = await AlternativeCostWithBlueCards(blueCards: 2);
        Assert.True(offered);
        Assert.Equal(2, exiled);
    }

    [Fact]
    public async Task AlternativeCostIsNotOfferedWithOnlyOneOtherBlueCard()
    {
        var (offered, exiled) = await AlternativeCostWithBlueCards(blueCards: 1);
        Assert.False(offered);
        Assert.Equal(0, exiled);
    }

    // ------------------------------------------------------------------ copy for each other player in a three-player game

    [Fact]
    public async Task ACopyForEachPlayerOtherThanTheTargetControllerIsMadeOfTheExiledPermanent()
    {
        var banish = Scripted("Test Banish", "Instant", "{R}", """
            { "spell": {
                "targets": [{ "kind": "creature", "controller": "opponent" }],
                "effects": [{ "exile": "target" }, { "copy": "target", "for": "playersOtherThanTargetController" }]
            } }
            """);
        var players = new[] { new TestController(), new TestController(), new TestController() };
        foreach (var p in players) p.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        var lands = Decks.Of((GenericCards.Forest, 20));
        var game = new Game(new GameConfig { Seed = 1, StartingPlayer = P0 }, players.Select((c, i) => new PlayerSetup($"P{i}", c, lands)).ToArray());
        game.SetupPermanent(P0, GenericCards.Mountain);
        var crusher = game.SetupPermanent(P1, Creature("Test Crusher", 3, 3));
        var banishId = game.SetupInHand(P0, banish);
        players[0].Act = (_, legal) => CastOr(legal, banishId);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        game.EventRaised += e => { if (e is TurnBegan t && t.TurnNumber == 2) cts.Cancel(); };
        try { await game.RunAsync(cts.Token); }
        catch (OperationCanceledException) { }
        Assert.Equal(Zone.Exile, game.State.GetCard(crusher).Zone);
        var copies = game.State.Battlefield.Select(game.State.GetCard).Where(c => c.Definition.Name == "Test Crusher").ToList();
        Assert.Equal(2, copies.Count);
        Assert.Contains(copies, c => c.Controller == P0);
        Assert.Contains(copies, c => c.Controller == new PlayerId(2));
    }

    // ------------------------------------------------------------------ quantity of artifacts the defending player controls

    [Fact]
    public async Task AnAttackTriggerDamagesTheDefenderForEachArtifactTheyControl()
    {
        var herald = Scripted("Test Herald", "Creature — Herald", "{1}", """
            { "abilities": [{ "trigger": "attacks", "effects": [{ "damage": { "count": { "types": ["artifact"], "controller": "any" }, "controlledBy": "defendingPlayer" }, "to": "defendingPlayer" }] }] }
            """, "", "0", "1");
        var s = Quiet();
        s.Add(P0, herald);
        s.Add(P1, Artifact("Test Idol"));
        s.Add(P1, Artifact("Test Idol"));
        bool attacked = false;
        s.Attacker.Attack = (_, attackers, defenders) =>
        {
            if (attacked) return Array.Empty<AttackDeclaration>();
            attacked = true;
            return attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        };
        await s.RunUntilTurn(2);
        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life); // one attack: two artifacts, two life
    }

    // ------------------------------------------------------------------ sacrifice look-back

    private const string FodderDraws = """{ "abilities": [{ "trigger": "youSacrifice", "effects": [{ "draw": 1 }] }, { "cost": "sacrifice", "effects": [{ "gainLife": 1 }] }] }""";
    private const string FodderOthersDraw = """{ "abilities": [{ "trigger": "youSacrifice", "filter": { "other": true }, "effects": [{ "draw": 1 }] }, { "cost": "sacrifice", "effects": [{ "gainLife": 1 }] }] }""";

    /// <summary>Sacrifices the creature itself and returns how many cards its controller drew.</summary>
    private static async Task<int> DrawsFromSacrificingFodder(string script)
    {
        var fodder = Scripted("Test Fodder", "Creature — Fodder", "{0}", script, "", "1", "1");
        var s = Quiet();
        var id = s.Add(P0, fodder);
        int before = -1;
        s.Attacker.Act = (_, legal) =>
        {
            if (before < 0 && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == id) is { } activate)
            {
                before = Draws(s, P0);
                return activate;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);
        return Draws(s, P0) - before;
    }

    [Fact]
    public async Task SacrificingACreatureWithoutAFilterLooksBackAtItselfAndDraws()
    {
        Assert.Equal(1, await DrawsFromSacrificingFodder(FodderDraws));
    }

    [Fact]
    public async Task SacrificingACreatureWithAnotherFilterDoesNotLookBackAtItself()
    {
        Assert.Equal(0, await DrawsFromSacrificingFodder(FodderOthersDraw));
    }

    // ------------------------------------------------------------------ Equipment granting mana by sacrifice

    [Fact]
    public async Task AnEquipmentGrantsTheEquippedCreatureAManaAbilityOfThreeSacrificingIt()
    {
        var gauntlet = Scripted("Test Gauntlet", "Artifact — Equipment", "{2}", """
            { "abilities": [{ "static": { "affects": "equipped", "pump": [0, 0], "grantsMana": "any", "grantsManaAmount": 3, "grantsManaSacrifice": true },
                "text": "Equipped creature has a mana ability: sacrifice it to add three mana of one color." }] }
            """);
        var mend = Scripted("Test Mend Three", "Instant", "{3}", """{ "spell": { "effects": [{ "gainLife": 1 }] } }""");
        var s = Quiet();
        var bear = s.Add(P0, Creature("Test Bear", 2, 2));
        s.Game.SetupPermanent(P0, gauntlet, bear);
        var mendId = s.InHand(P0, mend);
        s.Attacker.Act = (_, legal) => CastOr(legal, mendId); // the creature's granted mana is the only mana
        await s.RunUntilTurn(2);
        var mana = s.Game.Log.OfType<ManaAdded>().Where(m => m.Player == P0 && m.Source == bear).ToList();
        Assert.Equal(3, mana.Count);
        Assert.Single(mana.Select(m => m.Type).Distinct()); // one color
        Assert.Equal(Zone.Graveyard, s.Card(bear).Zone); // the creature was sacrificed
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life); // the spell was paid for and resolved
    }

    // ------------------------------------------------------------------ colors of monocolored creatures

    [Fact]
    public async Task AddManaColorsAmongAddsOneManaOfEachMonocoloredColorYouControl()
    {
        var prism = Scripted("Test Prism", "Artifact", "{0}",
            """{ "abilities": [{ "cost": "{1}, {T}", "effects": [{ "addManaColorsAmong": { "monocolored": true } }] }] }""");
        var s = Quiet();
        var prismId = s.Add(P0, prism);
        s.Add(P0, Colored("Test Red Bear", "{R}"));
        s.Add(P0, Colored("Test Green Bear", "{G}"));
        s.Add(P0, Colored("Test Gold Bear", "{R}{G}"));
        s.Lands(P0, 1);
        bool activated = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == prismId) is { } ability)
            {
                activated = true;
                return ability;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);
        var added = s.Game.Log.OfType<ManaAdded>().Where(m => m.Player == P0 && m.Source == prismId).Select(m => m.Type).ToList();
        Assert.Equal(2, added.Count); // {R}{G}, not more
        Assert.Contains(ManaType.Red, added);
        Assert.Contains(ManaType.Green, added);
    }

    // ------------------------------------------------------------------ opponents can't cast or activate during your turn

    [Fact]
    public async Task OpponentsCantCastOrActivateDuringYourTurn()
    {
        var warden = Scripted("Test Warden", "Creature — Warden", "{1}",
            """{ "rules": ["OpponentsCantCastOrActivateDuringYourTurn"] }""", "", "2", "2");
        var snap = Scripted("Test Snap", "Instant", "{0}", """{ "spell": { "effects": [{ "gainLife": 1 }] } }""");
        var box = Scripted("Test Box", "Artifact", "{0}", """{ "abilities": [{ "cost": "{0}", "effects": [{ "gainLife": 1 }] }] }""");
        var rock = Scripted("Test Rock", "Artifact", "{0}", """{ "tapForMana": "{R}" }""");
        var s = Quiet();
        s.Add(P0, warden);
        var snapId = s.InHand(P1, snap);
        var boxId = s.Add(P1, box);
        var rockId = s.Add(P1, rock);
        bool castOnYourTurn = false, activatedOnYourTurn = false, castOnTheirTurn = false, activatedOnTheirTurn = false;
        s.Defender.Act = (_, legal) =>
        {
            bool cast = CastFor(legal, snapId) is not null;
            bool activate = legal.OfType<ActivateAbility>().Any(a => a.Source == boxId || a.Source == rockId);
            if (s.Game.State.TurnNumber == 1)
            {
                castOnYourTurn |= cast;
                activatedOnYourTurn |= activate;
            }
            else if (s.Game.State.TurnNumber == 2)
            {
                castOnTheirTurn |= cast;
                activatedOnTheirTurn |= legal.OfType<ActivateAbility>().Any(a => a.Source == boxId);
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3);
        Assert.False(castOnYourTurn);
        Assert.False(activatedOnYourTurn);
        Assert.True(castOnTheirTurn);
        Assert.True(activatedOnTheirTurn);
    }

    // ------------------------------------------------------------------ quantity of card types among other permanents

    [Fact]
    public async Task DrawsOneForEachCardTypeAmongYourOtherNonlandPermanents()
    {
        var tally = Scripted("Test Tally", "Enchantment", "{0}",
            """{ "abilities": [{ "cost": "{1}", "effects": [{ "draw": { "cardTypesAmong": { "not": ["land"], "other": true, "controller": "you" } } }] }] }""");
        var s = Quiet();
        var tallyId = s.Add(P0, tally);
        s.Add(P0, Creature("Test Golem", 1, 1) with { Types = CardType.Artifact | CardType.Creature });
        s.Add(P0, new CardDefinition { Name = "Test Pact", Types = CardType.Enchantment });
        s.Lands(P0, 1);
        int before = -1;
        s.Attacker.Act = (_, legal) =>
        {
            if (before < 0 && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == tallyId) is { } activate)
            {
                before = Draws(s, P0);
                return activate;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);
        Assert.Equal(3, Draws(s, P0) - before); // artifact, creature and enchantment; the source and lands don't count
    }

    // ------------------------------------------------------------------ quantity of distinct powers

    private static CardDefinition Chorus() => Scripted("Test Chorus", "Instant", "{R}",
        """{ "spell": { "effects": [{ "if": { "atLeast": { "distinctPowers": { "types": ["creature"] } }, "value": 3 }, "then": [{ "gainLife": 1 }] }] } }""");

    /// <summary>The life gained by a spell that gains 1 when the controller's creatures have at least three distinct powers, with creatures of the given powers.</summary>
    private static async Task<int> LifeGainedWithPowers(params int[] powers)
    {
        var s = new Scenario();
        foreach (var power in powers) s.Add(P0, Creature("Test Chorister", power, 1));
        var chorus = s.InHand(P0, Chorus());
        s.Lands(P0, 1);
        s.Attacker.Act = (_, legal) => CastOr(legal, chorus);
        await s.RunUntilTurn(2);
        return s.Game.State.GetPlayer(P0).Life - 20;
    }

    [Fact]
    public async Task TwoDistinctPowersAreNotAtLeastThree()
    {
        Assert.Equal(0, await LifeGainedWithPowers(1, 2, 2));
    }

    [Fact]
    public async Task ThreeDistinctPowersAreAtLeastThree()
    {
        Assert.Equal(1, await LifeGainedWithPowers(1, 2, 3));
    }

    // ------------------------------------------------------------------ searching for lands to exile with the source

    private static CardDefinition Cache() => Scripted("Test Cache", "Artifact", "{0}", """
        { "abilities": [
            { "cost": "{1}", "effects": [{ "searchExileWithThis": { "types": ["land"] }, "count": 5, "differentNames": true }] },
            { "cost": "{0}", "effects": [{ "putRandomExiledWithThis": { "tapped": true } }] }
        ] }
        """);

    [Fact]
    public async Task SearchingForLandsRejectsTwoWithTheSameName()
    {
        var s = Quiet();
        var cache = s.Add(P0, Cache());
        s.Lands(P0, 1);
        s.Game.SetupInLibrary(P0, GenericCards.Mountain);
        var picked = new List<CardId>();
        s.Attacker.Choose = (_, request) =>
        {
            var forests = request.Options.Where(o => o.Name == "Forest").Take(2).Select(o => o.Id).ToList();
            picked.AddRange(forests);
            return forests;
        };
        bool activated = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == cache) is { } activate)
            {
                activated = true;
                return activate;
            }
            return PassPriority.Instance;
        };
        await Assert.ThrowsAsync<InvalidDecisionException>(() => s.RunUntilTurn(2)); // the pair with the same name is rejected
        Assert.Equal(2, picked.Count);
        Assert.All(picked, id => Assert.Null(s.Card(id).ExiledWith));
    }

    [Fact]
    public async Task SearchingForLandsExilesThoseWithDifferentNamesWithTheSource()
    {
        var s = Quiet();
        var cache = s.Add(P0, Cache());
        s.Lands(P0, 1);
        var mountain = s.Game.SetupInLibrary(P0, GenericCards.Mountain);
        CardId? forest = null;
        s.Attacker.Choose = (_, request) =>
        {
            // One at a time, each among the names not chosen yet.
            if (forest is not null) return request.Options.Any(o => o.Name == "Forest") ? Array.Empty<CardId>() : new[] { mountain };
            forest = request.Options.First(o => o.Name == "Forest").Id;
            return new[] { forest.Value };
        };
        bool activated = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == cache) is { } activate)
            {
                activated = true;
                return activate;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);
        Assert.Equal(cache, s.Card(forest!.Value).ExiledWith?.Source);
        Assert.Equal(cache, s.Card(mountain).ExiledWith?.Source);
    }

    [Fact]
    public async Task ARandomCardExiledWithTheSourceEntersTappedUnderYourControl()
    {
        var s = Quiet();
        var cache = s.Add(P0, Cache());
        s.Lands(P0, 1);
        var mountain = s.Game.SetupInLibrary(P0, GenericCards.Mountain);
        CardId forest = default;
        bool searched = false, put = false;
        s.Attacker.Choose = (_, request) =>
        {
            // One at a time, each among the names not chosen yet.
            if (request.Options.FirstOrDefault(o => o.Name == "Forest") is not { } wood) return new[] { mountain };
            forest = wood.Id;
            return new[] { forest };
        };
        s.Attacker.Act = (_, legal) =>
        {
            if (!searched && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == cache && a.Index == 0) is { } search)
            {
                searched = true;
                return search;
            }
            if (searched && !put && AbilityResolvedFrom(s, cache) && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == cache && a.Index == 1) is { } putBack)
            {
                put = true;
                return putBack;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);
        var entered = new[] { forest, mountain }.Where(id => s.Card(id).Zone == Zone.Battlefield).ToList();
        Assert.Single(entered);
        Assert.True(s.Card(entered[0]).Tapped);
        Assert.Equal(P0, s.Card(entered[0]).Controller);
    }

    // ------------------------------------------------------------------ sacrifice tokens with different names

    private static CardDefinition Sack() => Scripted("Test Sack", "Artifact", "{0}", """
        { "abilities": [{ "cost": "{0}, sacrificeAny:artifact*3",
            "sacrificeFilter": { "types": ["artifact"], "token": true }, "sacrificeDifferentNames": true,
            "effects": [{ "gainLife": 1 }] }] }
        """);

    /// <summary>Whether the sack's ability can be activated with the given tokens on the battlefield.</summary>
    private static async Task<bool> SackCanActivate(params CardDefinition[] tokens)
    {
        var s = Quiet();
        var sack = s.Add(P0, Sack());
        foreach (var token in tokens) s.Add(P0, token);
        bool offered = false;
        s.Attacker.Act = (_, legal) =>
        {
            offered |= legal.OfType<ActivateAbility>().Any(a => a.Source == sack);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);
        return offered;
    }

    [Fact]
    public async Task SacrificingThreeTokensWithTwoOfTheSameNameIsNotAllowed()
    {
        Assert.False(await SackCanActivate(PredefinedTokens.Clue, PredefinedTokens.Clue, PredefinedTokens.Food));
    }

    [Fact]
    public async Task SacrificingThreeTokensWithDifferentNamesIsAllowed()
    {
        Assert.True(await SackCanActivate(PredefinedTokens.Clue, PredefinedTokens.Food, PredefinedTokens.Treasure));
    }

    // ------------------------------------------------------------------ Map with artifact tokens

    private static CardDefinition Atlas() => Scripted("Test Atlas", "Enchantment", "{0}",
        """{ "rules": ["ExtraMapWithArtifactTokens"] }""");

    /// <summary>The number of Map tokens the controller has after casting a spell that creates tokens.</summary>
    private static async Task<int> MapsFromTokens(CardDefinition maker)
    {
        var s = Quiet();
        s.Add(P0, Atlas());
        var makerId = s.InHand(P0, maker);
        s.Lands(P0, 1);
        s.Attacker.Act = (_, legal) => CastOr(legal, makerId);
        await s.RunUntilTurn(2);
        return s.Game.State.Battlefield.Select(s.Game.State.GetCard).Count(c => c.Controller == P0 && c.Definition.Name == "Map");
    }

    [Fact]
    public async Task CreatingATreasureAlsoCreatesAMap()
    {
        var treasures = Scripted("Test Hoard", "Instant", "{R}", """{ "spell": { "effects": [{ "tokens": 1, "token": "Treasure" }] } }""");
        Assert.Equal(1, await MapsFromTokens(treasures));
    }

    [Fact]
    public async Task CreatingACreatureTokenDoesNotCreateAMap()
    {
        var beasts = Scripted("Test Herd", "Instant", "{R}", """
            { "spell": { "effects": [{ "tokens": 1, "token": { "name": "Test Beast", "types": "Creature — Beast", "colors": [], "power": 1, "toughness": 1 } }] } }
            """);
        Assert.Equal(0, await MapsFromTokens(beasts));
    }

    // ------------------------------------------------------------------ exile the top cards, play them until your next turn

    [Fact]
    public async Task EachPlayerExilesTheirTopCardsAndTheOpponentMayPlayOneOnTheirTurnUntilYourNextTurn()
    {
        var dredge = Scripted("Test Dredge", "Instant", "{R}",
            """{ "spell": { "effects": [{ "eachExilesTopPlayableUntilYourNextTurn": 7 }] } }""");
        var s = new Scenario();
        var dredgeId = s.InHand(P0, dredge);
        s.Lands(P0, 1);
        s.Lands(P1, 2);
        var handBear = s.InHand(P1, Colored("Test Hand Bear", "{1}"));
        s.Attacker.Act = (_, legal) => CastOr(legal, dredgeId);
        CardId? playedFromExile = null;
        bool castFromHandOnTheirTurn = false, playableFromExileNextTurn = false, castFromHandNextTurn = false;
        s.Defender.Act = (_, legal) =>
        {
            int turn = s.Game.State.TurnNumber;
            if (turn == 2)
            {
                if (playedFromExile is null && legal.OfType<PlayLand>().FirstOrDefault(p => s.Card(p.Card).Zone == Zone.Exile) is { } play)
                {
                    playedFromExile = play.Card;
                    return play;
                }
                castFromHandOnTheirTurn |= CastFor(legal, handBear) is not null;
            }
            else if (turn == 4)
            {
                playableFromExileNextTurn |= legal.OfType<PlayLand>().Any(p => s.Card(p.Card).Zone == Zone.Exile);
                castFromHandNextTurn |= CastFor(legal, handBear) is not null;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(5);
        Assert.NotNull(playedFromExile); // the opponent played a card exiled from their top
        Assert.Equal(Zone.Battlefield, s.Card(playedFromExile!.Value).Zone);
        Assert.False(castFromHandOnTheirTurn); // no actions for cards in hand while the exile permission is in effect
        Assert.False(playableFromExileNextTurn); // gone on your next turn
        Assert.True(castFromHandNextTurn); // and so is the hand restriction
    }

    // ------------------------------------------------------------------ counter that puts a permanent spell onto the battlefield

    private static CardDefinition Snare() => Scripted("Test Snare", "Instant", "{R}", """
        { "spell": { "targets": [{ "kind": "spell" }], "effects": [{ "counter": "target", "battlefieldInsteadIf": { "types": ["artifact", "creature", "enchantment", "planeswalker"] } }] } }
        """);

    /// <summary>Counters the opponent's spell with the snare once it is on the stack; returns the scenario, the spell and whether it was countered.</summary>
    private static async Task<(Scenario S, CardId Spell, bool Countered)> SnareOpponentSpell(CardDefinition spell)
    {
        var s = new Scenario();
        var snareId = s.InHand(P0, Snare());
        s.Lands(P0, 1);
        var spellId = s.InHand(P1, spell);
        s.Lands(P1, 1);
        s.Defender.Act = (_, legal) => CastOr(legal, spellId);
        s.Attacker.Targets = (_, _) => new[] { Target.Of(spellId) };
        bool countered = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!countered && s.Card(spellId).Zone == Zone.Stack && CastFor(legal, snareId) is { } counter)
            {
                countered = true;
                return counter;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3);
        return (s, spellId, countered);
    }

    [Fact]
    public async Task CounteringAnOpponentsCreatureSpellWithTheBattlefieldOptionPutsItOntoYourBattlefield()
    {
        var (s, hound, countered) = await SnareOpponentSpell(Creature("Test Hound", 2, 2));
        Assert.True(countered);
        Assert.Equal(Zone.Battlefield, s.Card(hound).Zone);
        Assert.Equal(P0, s.Card(hound).Controller); // under your control
        Assert.Equal(P1, s.Card(hound).Owner);
    }

    [Fact]
    public async Task CounteringAnOpponentsSorceryWithTheBattlefieldOptionSendsItToItsOwnersGraveyard()
    {
        var sorcery = Scripted("Test Scroll", "Sorcery", "{1}", """{ "spell": { "effects": [{ "draw": 1 }] } }""");
        var (s, scroll, countered) = await SnareOpponentSpell(sorcery);
        Assert.True(countered);
        Assert.Equal(Zone.Graveyard, s.Card(scroll).Zone);
        Assert.Contains(scroll, s.Game.State.GetPlayer(P1).Graveyard);
    }

    // ------------------------------------------------------------------ creature that can't attack a player attacked this turn

    [Fact]
    public async Task ACreatureThatCantAttackAPlayerAttackedThisTurnStillAttacksTheOtherPlayers()
    {
        var oathbound = Scripted("Test Oathbound", "Creature — Human", "{1}", """{ "cantAttackPlayerAttackedThisTurn": true }""", power: "2", toughness: "2");
        var p2 = new PlayerId(2);
        // three players take turns in order, so player 0 has turns 1, 4 and 7
        var players = new[] { new TestController(), new TestController(), new TestController() };
        foreach (var p in players.Skip(1)) p.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        var lands = Decks.Of((GenericCards.Forest, 20));
        var game = new Game(new GameConfig { Seed = 1, StartingPlayer = P0 }, players.Select((c, i) => new PlayerSetup($"P{i}", c, lands)).ToArray());
        var creature = game.SetupPermanent(P0, oathbound);
        bool marked = false;
        var requests = new Dictionary<int, AttackRequest>();
        players[0].Act = (_, _) =>
        {
            // on the second turn of player 0 the creature has attacked P1 earlier in the turn (set here, after the turn began)
            if (!marked && game.State.TurnNumber == 4)
            {
                marked = true;
                game.State.GetCard(creature).PlayersAttackedThisTurn.Add(P1);
            }
            return PassPriority.Instance;
        };
        players[0].Attack = (view, attackers, _) =>
        {
            requests[game.State.TurnNumber] = view.AttackRequest!;
            return view.AttackRequest!.Complete(attackers.Select(a => new AttackDeclaration(a, p2)).ToList());
        };
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        game.EventRaised += e => { if (e is TurnBegan { TurnNumber: 8 }) cts.Cancel(); };
        try { await game.RunAsync(cts.Token); }
        catch (OperationCanceledException) { }
        Assert.False(requests[4].IsLegal(new[] { new AttackDeclaration(creature, P1) }, out _)); // not the player it attacked this turn
        Assert.True(requests[4].IsLegal(new[] { new AttackDeclaration(creature, p2) }, out _));
        Assert.True(requests[7].IsLegal(new[] { new AttackDeclaration(creature, P1) }, out _)); // cleared when the next turn began
        Assert.Equal(20, game.State.GetPlayer(P1).Life);
        Assert.Equal(14, game.State.GetPlayer(p2).Life); // attacked P2 on turns 1, 4 and 7
    }

    // ------------------------------------------------------------------ ability that can be activated only during one step

    [Fact]
    public async Task ALandAbilityActivatableOnlyAtTheEndOfCombatIsNotOfferedInTheMainPhase()
    {
        var spring = Scripted("Test Spring", "Land", "", """{ "abilities": [{ "cost": "{T}", "activateIf": { "step": "EndCombat" }, "effects": [{ "gainLife": 1 }] }] }""");
        var s = Quiet();
        var land = s.Add(P0, spring);
        bool offeredInMain = false, offeredAtEndOfCombat = false;
        s.Attacker.Act = (view, legal) =>
        {
            bool offered = legal.OfType<ActivateAbility>().Any(a => a.Source == land);
            if (view.Step == Step.PrecombatMain) offeredInMain |= offered;
            if (view.Step == Step.EndCombat && offered && !offeredAtEndOfCombat)
            {
                offeredAtEndOfCombat = true;
                return legal.OfType<ActivateAbility>().First(a => a.Source == land);
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);
        Assert.False(offeredInMain);
        Assert.True(offeredAtEndOfCombat);
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life); // the ability resolved
    }

    // ------------------------------------------------------------------ "X target creatures" limited by the legal targets (601.2c)

    [Fact]
    public async Task XTargetCreaturesCannotBeAnnouncedAboveTheNumberOfLegalTargets()
    {
        var purge = Scripted("Test Purge", "Sorcery", "{X}{G}",
            """{ "spell": { "targets": [{ "kind": "creature", "countOf": "X", "text": "X target creatures" }], "effects": [{ "exile": "eachTarget" }] } }""");
        var s = Quiet();
        for (int i = 0; i < 8; i++) s.Add(P0, GenericCards.Forest);
        var purgeId = s.InHand(P0, purge);
        var first = s.Add(P1, Creature("Test Wolf", 2, 2));
        var second = s.Add(P1, Creature("Test Owl", 1, 3));
        bool cast = false;
        NumberRequest? asked = null;
        s.Attacker.Act = (_, legal) =>
        {
            if (!cast && CastFor(legal, purgeId) is { } c) { cast = true; return c; }
            return PassPriority.Instance;
        };
        s.Attacker.Number = (_, request) => { asked ??= request; return 2; };
        s.Attacker.Targets = (_, _) => new[] { Target.Of(first), Target.Of(second) };
        await s.RunUntilTurn();
        Assert.True(cast);
        Assert.NotNull(asked);
        Assert.EndsWith("choose X", asked!.Prompt);
        Assert.Equal(2, asked.Max); // only two creatures can be targeted, so X stops there
        Assert.Equal(Zone.Exile, s.Card(first).Zone);
        Assert.Equal(Zone.Exile, s.Card(second).Zone);
    }
}
