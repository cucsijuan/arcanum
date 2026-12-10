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
/// Copies of everything a player controls on the stack, sweeping the stack, copies offered to the opponents or aimed at another opponent's
/// permanent, mana that copies what it's spent on, doubled mana, every land type, colors chosen by each player, lands that become copies of a
/// creature, and playing cards put into any graveyard from a library this turn.
/// </summary>
public class HorizonsStackVocabularyTests
{
    private static readonly PlayerId P2 = new(2);
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string cost, string? pt, string text, string? script, string[]? colors = null, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"horizons-stack-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords, ["colors"] = colors ?? Array.Empty<string>(),
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = script is null ? null : CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    private static CardDefinition Spell(string name, string typeLine, string cost, string text, string spell) => Make(name, typeLine, cost, null, text, $$"""{ "spell": {{spell}} }""");

    private static CardDefinition GainOne(string cost = "{0}", string typeLine = "Instant") =>
        Spell("Test Salve", typeLine, cost, "You gain 1 life.", """{ "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." }""");

    private static CardDefinition Destroy() =>
        Spell("Test Rend", "Instant", "{0}", "Destroy target nonland permanent.",
            """{ "targets": [{ "kind": "permanent", "controller": "any", "filter": { "not": ["land"] }, "text": "target nonland permanent" }], "effects": [{ "destroy": "target" }], "text": "Destroy target nonland permanent." }""");

    private static CardId PutInGraveyard(Game game, PlayerId owner, CardDefinition card)
    {
        var id = game.SetupInHand(owner, card);
        var player = game.State.GetPlayer(owner);
        player.Hand.Remove(id);
        player.Graveyard.Add(id);
        game.State.GetCard(id).Zone = Zone.Graveyard;
        return id;
    }

    private static TestController Seat() => new() { Act = (_, _) => PassPriority.Instance, Attack = (_, _, _) => Array.Empty<AttackDeclaration>() };

    private static Game Table(params TestController[] seats)
    {
        var lands = Decks.Of((GenericCards.Forest, 20));
        return new Game(new GameConfig { Seed = 1, StartingPlayer = P0 }, seats.Select((c, i) => new PlayerSetup($"P{i}", c, lands)).ToArray());
    }

    private static async Task RunUntil(Game game, int turn = 2)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        game.EventRaised += e => { if (e is TurnBegan t && t.TurnNumber == turn) cts.Cancel(); };
        try { await game.RunAsync(cts.Token); }
        catch (OperationCanceledException) { }
    }

    /// <summary>Does each step once, in order, each as soon as it's legal; passes otherwise.</summary>
    private static Func<Views.GameView, IReadOnlyList<PlayerAction>, PlayerAction> InOrder(params Func<PlayerAction, bool>[] steps)
    {
        int at = 0;
        return (_, legal) =>
        {
            if (at < steps.Length && legal.FirstOrDefault(steps[at]) is { } action)
            {
                at++;
                return action;
            }
            return PassPriority.Instance;
        };
    }

    private static Func<PlayerAction, bool> Cast(CardId id) => a => a is CastSpell c && c.Card == id;
    private static Func<PlayerAction, bool> Play(CardId id) => a => a is PlayLand l && l.Card == id;
    private static Func<PlayerAction, bool> Activate(CardId id) => a => a is ActivateAbility x && x.Source == id;

    // ------------------------------------------------------------------ sweeping the stack

    [Fact]
    public async Task ExilingAllOtherSpellsTakesUncounterableOnesAndCountersAbilities()
    {
        var s = new Scenario();
        var stubborn = s.InHand(P0, Make("Test Stubborn Salve", "Instant", "{0}", null, "This spell can't be countered.\nYou gain 1 life.",
            """{ "cantBeCountered": true, "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        var font = s.Add(P0, Make("Test Font", "Artifact", "{0}", null, "{0}: You gain 5 life. Activate only once each turn.",
            """{ "abilities": [{ "cost": "{0}", "oncePerTurn": true, "effects": [{ "gainLife": 5 }], "text": "{0}: You gain 5 life. Activate only once each turn." }] }"""));
        var sweep = s.InHand(P0, Spell("Test Sweep", "Instant", "{0}", "Exile all other spells and counter all abilities.",
            """{ "effects": [{ "exileOtherSpellsCounterAbilities": true }], "text": "Exile all other spells and counter all abilities." }"""));
        s.Attacker.Act = InOrder(Cast(stubborn), Activate(font), Cast(sweep));
        await s.RunUntilTurn();

        Assert.Equal(20, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(Zone.Exile, s.Card(stubborn).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(sweep).Zone);
    }

    // ------------------------------------------------------------------ copies

    [Fact]
    public async Task CopyingEverythingYouControlCopiesSpellsAndOtherAbilities()
    {
        var s = new Scenario();
        s.Add(P0, Make("Test Echoer", "Creature — Test", "{0}", "1/1", "Whenever you cast a Wizard spell, you may pay {0}. If you do, copy all spells you control, then copy all other activated and triggered abilities you control.",
            """{ "abilities": [{ "trigger": "castSpell", "filter": { "subtype": "Wizard" }, "effects": [{ "may": "Copy them?", "effects": [{ "copyAllYouControlOnStack": true }] }], "text": "Whenever you cast a Wizard spell, you may pay {0}. If you do, copy all spells you control, then copy all other activated and triggered abilities you control." }] }"""));
        var font = s.Add(P0, Make("Test Font", "Artifact", "{0}", null, "{0}: You gain 5 life. Activate only once each turn.",
            """{ "abilities": [{ "cost": "{0}", "oncePerTurn": true, "effects": [{ "gainLife": 5 }], "text": "{0}: You gain 5 life. Activate only once each turn." }] }"""));
        var salve = s.InHand(P0, GainOne());
        var mage = s.InHand(P0, Make("Test Mage", "Creature — Wizard", "{0}", "1/1", "Flash", null, null, "Flash"));
        s.Attacker.Act = InOrder(Activate(font), Cast(salve), Cast(mage));
        await s.RunUntilTurn();

        Assert.Equal(20 + 2 * 5 + 2, s.Game.State.GetPlayer(P0).Life); // the ability and the spell, each twice
        Assert.Equal(2, s.Game.State.PermanentsControlledBy(P0).Count(c => c.Definition.Name == "Test Mage")); // the copy of the creature spell is a token
    }

    [Fact]
    public async Task TemptingCopiesGiveTheCasterOneMoreForEachOpponentWhoCopies()
    {
        var (you, yes, no) = (Seat(), Seat(), Seat());
        no.YesNo = (_, _) => false;
        var game = Table(you, yes, no);
        var salve = game.SetupInHand(P0, GainOne());
        var offer = game.SetupInHand(P0, Spell("Test Offer", "Instant", "{0}", "Choose target instant or sorcery spell. Each opponent may copy that spell.",
            """{ "targets": [{ "kind": "spell", "filter": { "types": ["instant", "sorcery"] }, "text": "target instant or sorcery spell" }], "effects": [{ "temptingCopies": "target" }], "text": "Choose target instant or sorcery spell. Each opponent may copy that spell." }"""));
        you.Act = InOrder(Cast(salve), Cast(offer));
        await RunUntil(game);

        Assert.Equal(23, game.State.GetPlayer(P0).Life); // the spell, one copy, and one more for the opponent who copied it
        Assert.Equal(21, game.State.GetPlayer(P1).Life);
        Assert.Equal(20, game.State.GetPlayer(P2).Life);
    }

    private static CardDefinition Aimer() => Make("Test Aimer", "Artifact Creature — Test", "{0}", "1/1",
        "Whenever you cast an instant or sorcery spell that targets only a single nonland permanent an opponent controls, if another opponent controls one or more nonland permanents that spell could target, choose one of those permanents. Copy that spell. The copy targets the chosen permanent.",
        """
        { "abilities": [{ "trigger": "castSpell", "filter": { "types": ["instant", "sorcery"] }, "spellTargets": { "not": ["land"], "controller": "opponent" }, "spellTargetsOnlyOne": true,
          "if": "spellCouldTargetAnotherOpponentsPermanent", "effects": [{ "copyForAnotherOpponentsPermanent": true }],
          "text": "Whenever you cast an instant or sorcery spell that targets only a single nonland permanent an opponent controls, if another opponent controls one or more nonland permanents that spell could target, choose one of those permanents. Copy that spell. The copy targets the chosen permanent." }] }
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyIsAimedAtAnotherOpponentsPermanentItCouldTarget(bool hexproof)
    {
        var (you, left, right) = (Seat(), Seat(), Seat());
        var game = Table(you, left, right);
        game.SetupPermanent(P0, Aimer());
        var first = game.SetupPermanent(P1, Creature("Left Hound", 2, 2));
        var spared = game.SetupPermanent(P1, Creature("Left Bear", 2, 2));
        var second = game.SetupPermanent(P2, hexproof ? Creature("Right Hound", 2, 2, Keyword.Hexproof) : Creature("Right Hound", 2, 2));
        var rend = game.SetupInHand(P0, Destroy());
        you.Targets = (_, _) => new[] { Target.Of(first) };
        you.Act = InOrder(Cast(rend));
        await RunUntil(game);

        Assert.Equal(Zone.Graveyard, game.State.GetCard(first).Zone);
        Assert.Equal(Zone.Battlefield, game.State.GetCard(spared).Zone);
        Assert.Equal(hexproof ? Zone.Battlefield : Zone.Graveyard, game.State.GetCard(second).Zone);
    }

    [Fact]
    public async Task ManaThatCopiesWhatItIsSpentOnCopiesASpell()
    {
        var s = new Scenario();
        var palace = s.Add(P0, Palace());
        var salve = s.InHand(P0, GainOne("{U}"));
        s.Attacker.Act = InOrder(Activate(palace), Cast(salve));
        await s.RunUntilTurn();
        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task ManaThatCopiesWhatItIsSpentOnCopiesAnAbility()
    {
        var s = new Scenario();
        var palace = s.Add(P0, Palace());
        var font = s.Add(P0, Make("Test Font", "Artifact", "{0}", null, "{U}: You gain 5 life.",
            """{ "abilities": [{ "cost": "{U}", "effects": [{ "gainLife": 5 }], "text": "{U}: You gain 5 life." }] }"""));
        s.Attacker.Act = InOrder(Activate(palace), Activate(font));
        await s.RunUntilTurn();
        Assert.Equal(30, s.Game.State.GetPlayer(P0).Life);
    }

    private static CardDefinition Palace() => Make("Test Palace", "Artifact", "{0}", null,
        "{T}, Pay 0 life: Add {U}. When you spend this mana to cast a spell or activate an ability, copy that spell or ability. You may choose new targets for the copy.",
        """{ "abilities": [{ "cost": "{T}", "effects": [{ "addMana": "{U}", "rider": "copySpellOrAbility" }], "text": "{T}, Pay 0 life: Add {U}. When you spend this mana to cast a spell or activate an ability, copy that spell or ability. You may choose new targets for the copy." }] }""");

    // ------------------------------------------------------------------ mana

    private static CardDefinition Doubler() => Make("Test Doubler", "Enchantment", "{0}", null, "If you tap a permanent for mana, it produces twice as much of that mana instead.",
        """{ "doubleManaFromPermanents": true, "abilities": [] }""");

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 4)]
    public async Task DoubledManaAlsoCoversManaAbilitiesWithOtherEffectsAndKeepsTheirRestrictions(int doublers, int expected)
    {
        var s = new Scenario();
        for (int i = 0; i < doublers; i++) s.Add(P0, Doubler());
        var relic = s.Add(P0, Make("Test Relic", "Artifact", "{0}", null, "{T}: Add {W}. Spend this mana only to cast creature spells. Put a charge counter on this artifact.",
            """{ "abilities": [{ "cost": "{T}", "effects": [{ "addMana": "{W}", "onlyFor": { "types": ["creature"] } }, { "counters": 1, "kind": "charge", "what": "self" }], "text": "{T}: Add {W}. Spend this mana only to cast creature spells. Put a charge counter on this artifact." }] }"""));
        int units = -1, charges = -1;
        s.Attacker.Act = (_, legal) =>
        {
            if (legal.FirstOrDefault(a => a is ActivateAbility x && x.Source == relic) is { } tap) return tap;
            if (units < 0 && s.Card(relic).Tapped)
            {
                units = s.Game.State.GetPlayer(P0).ManaPool.Special.Count(u => u.Type == ManaType.White && u.OnlyFor is not null);
                charges = s.Card(relic).CounterCount(CounterKind.Charge);
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.Equal(expected, units);
        Assert.Equal(1, charges);
    }

    [Fact]
    public async Task DoubledManaPaysForASpellFromASingleLand()
    {
        var s = new Scenario();
        s.Add(P0, Doubler());
        s.Lands(P0, 1);
        var salve = s.InHand(P0, GainOne("{1}{R}"));
        s.Attacker.Act = InOrder(Cast(salve));
        await s.RunUntilTurn();
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life);
    }

    // ------------------------------------------------------------------ land types

    [Fact]
    public async Task ALandThatIsEveryNonbasicLandTypeHasThemInEveryZoneButNoBasicOne()
    {
        var s = new Scenario();
        var nexus = Make("Test Nexus", "Land", "", null, "This land is every nonbasic land type.\n{T}: Add {C}.", """{ "everyNonbasicLandType": true, "tapForMana": "{C}" }""");
        var field = s.Add(P0, nexus);
        var hand = s.InHand(P0, nexus);
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        await s.RunUntilTurn();
        foreach (var id in new[] { field, hand })
        {
            Assert.All(new[] { "Desert", "Gate", "Cave", "Urza's", "Tower", "Planet", "Town" }, t => Assert.True(s.Card(id).HasSubtype(t), t));
            Assert.False(s.Card(id).HasSubtype("Forest"));
        }
        Assert.Single(s.Card(field).ManaOptions);
    }

    [Fact]
    public async Task EverythingCountersGiveLandsEveryLandTypeAndCreaturesEveryCreatureType()
    {
        var s = new Scenario();
        var land = s.Add(P0, GenericCards.Mountain);
        var beast = s.Add(P0, Creature("Test Beast", 2, 2));
        s.Add(P0, Make("Test Queen", "Enchantment", "{0}", null, "Each land with an everything counter on it is every land type in addition to its other types.\nEach nonland creature with an everything counter on it is every creature type.",
            """
            { "abilities": [
              { "static": { "affects": "permanents", "filter": { "types": ["land"], "hasCounterKind": "everything" }, "everyLandType": true }, "text": "Each land with an everything counter on it is every land type in addition to its other types." },
              { "static": { "affects": "permanents", "filter": { "types": ["creature"], "not": ["land"], "hasCounterKind": "everything" }, "everyCreatureType": true }, "text": "Each nonland creature with an everything counter on it is every creature type." }] }
            """));
        var gift = s.InHand(P0, Spell("Test Gift", "Sorcery", "{0}", "Put an everything counter on each permanent you control.",
            """{ "effects": [{ "counters": 1, "kind": "everything", "what": { "each": { "controller": "you" } } }], "text": "Put an everything counter on each permanent you control." }"""));
        s.Attacker.Act = InOrder(Cast(gift));
        await s.RunUntilTurn();
        Assert.True(s.Card(land).HasSubtype("Island"));
        Assert.True(s.Card(land).HasSubtype("Cave"));
        Assert.False(s.Card(land).HasSubtype("Goblin"));
        Assert.Equal(5, s.Card(land).ManaOptions.SelectMany(o => o.Types).Distinct().Count()); // each basic land type brings its mana ability
        Assert.True(s.Card(beast).HasSubtype("Goblin"));
        Assert.False(s.Card(beast).HasSubtype("Cave"));
    }

    private static CardDefinition CaveLand() => Make("Test Cave", "Land — Cave", "", null, "{T}: Add {C}.", """{ "tapForMana": "{C}" }""");

    [Fact]
    public async Task LandsOfTheChosenTypeBecomeCopiesOfACreatureUntilEndOfTurnWithHaste()
    {
        var s = new Scenario();
        var cave = s.Add(P0, CaveLand());
        var other = s.Add(P0, GenericCards.Forest);
        s.Add(P0, Creature("Test Giant", 5, 5));
        var march = s.InHand(P0, Spell("Test March", "Sorcery", "{0}", "Choose a nonbasic land type. Each land you control of that type becomes a copy of target creature you control until end of turn and gains haste until end of turn.",
            """
            { "targets": ["creature:you"], "effects": [{ "chooseNonbasicLandType": true },
              { "become": { "each": { "types": ["land"], "controller": "you", "chosenType": true } }, "keywords": ["Haste"] },
              { "becomeCopy": { "each": { "types": ["land"], "controller": "you", "chosenType": true } }, "target": "target" }],
              "text": "Choose a nonbasic land type. Each land you control of that type becomes a copy of target creature you control until end of turn and gains haste until end of turn." }
            """));
        s.Attacker.Option = (_, request) => Math.Max(0, request.Options.ToList().IndexOf("Cave"));
        bool giant = false, haste = false, forest = false;
        s.Attacker.Attack = (_, _, _) =>
        {
            (giant, haste, forest) = (s.Card(cave).Definition.Name == "Test Giant" && s.Card(cave).Power == 5 && !s.Card(cave).Is(CardType.Land), s.Card(cave).Has(Keyword.Haste), s.Card(other).IsCreature);
            return Array.Empty<AttackDeclaration>();
        };
        s.Attacker.Act = InOrder(Cast(march));
        await s.RunUntilTurn();
        Assert.True(giant);
        Assert.True(haste);
        Assert.False(forest);
        Assert.Equal("Test Cave", s.Card(cave).Definition.Name);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task TheDiscardDependsOnTheTypeOfTheLandReturnedAsACost(bool cave, int gained)
    {
        var s = new Scenario();
        s.Add(P0, cave ? CaveLand() : GenericCards.Forest);
        var sage = s.Add(P0, Make("Test Sage", "Artifact", "{0}", null, "{T}, Return a land you control to its owner's hand: Draw a card. Then discard a card unless that land had a nonbasic land type.",
            """{ "abilities": [{ "cost": "{T}, returnPermanent:land", "effects": [{ "draw": 1 }, { "if": { "not": "returnedHadNonbasicLandType" }, "then": [{ "discard": 1 }] }], "text": "{T}, Return a land you control to its owner's hand: Draw a card. Then discard a card unless that land had a nonbasic land type." }] }"""));
        s.Attacker.Act = InOrder(Activate(sage));
        int discarded = 0;
        s.Game.EventRaised += e => { if (e is CardMoved { From: Zone.Hand, To: Zone.Graveyard } && s.Game.State.Step != Step.Cleanup) discarded++; };
        await s.RunUntilTurn();
        Assert.Equal(1 - gained, discarded);
    }

    // ------------------------------------------------------------------ a color for each player

    [Fact]
    public async Task EachPlayersColorSparesOnlyTheirOwnPermanentsOfJustThatColor()
    {
        var s = new Scenario();
        CardDefinition Colored(string name, string cost, params string[] colors) => Make(name, "Creature — Test", cost, "2/2", "", null, colors);
        var red = s.Add(P0, Colored("Test Red", "{R}", "R"));
        var both = s.Add(P0, Colored("Test Both", "{R}{G}", "G", "R"));
        var gray = s.Add(P0, Creature("Test Gray", 2, 2));
        var theirRed = s.Add(P1, Colored("Test Their Red", "{R}", "R"));
        var theirGreen = s.Add(P1, Colored("Test Their Green", "{G}", "G"));
        var sweep = s.InHand(P0, Spell("Test Obliteration", "Sorcery", "{0}", "Each player chooses a color. Then exile each permanent unless it's colorless or it's only the color its controller chose.",
            """{ "effects": [{ "eachPlayerChoosesColorExileOthers": true }], "text": "Each player chooses a color. Then exile each permanent unless it's colorless or it's only the color its controller chose." }"""));
        s.Attacker.Option = (_, request) => request.Options.ToList().IndexOf("Red");
        s.Defender.Option = (_, request) => request.Options.ToList().IndexOf("Green");
        s.Attacker.Act = InOrder(Cast(sweep));
        await s.RunUntilTurn();
        Assert.Equal(Zone.Battlefield, s.Card(red).Zone);
        Assert.Equal(Zone.Exile, s.Card(both).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(gray).Zone);
        Assert.Equal(Zone.Exile, s.Card(theirRed).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(theirGreen).Zone);
    }

    // ------------------------------------------------------------------ cards put into graveyards from libraries this turn

    private static CardDefinition Undertaker() => Make("Test Undertaker", "Creature — Test", "{0}", "0/5",
        "This creature gets +X/+0, where X is the greatest power among creature cards in all graveyards.\nDuring each of your turns, you may play a land and cast a spell from among cards in graveyards that were put there from libraries this turn.",
        """{ "playsMilledCards": true, "abilities": [{ "static": { "affects": "self", "pump": [{ "greatestPowerInAllGraveyards": { "types": ["creature"] } }, 0] }, "text": "This creature gets +X/+0, where X is the greatest power among creature cards in all graveyards." }] }""");

    private static CardDefinition Mill(int count) => Spell("Test Mill", "Sorcery", "{0}", $"Each player mills {count} cards.",
        $$"""{ "effects": [{ "mill": {{count}}, "who": "everyone" }], "text": "Each player mills {{count}} cards." }""");

    [Fact]
    public async Task MilledCardsOfAnyPlayerCanBePlayedOneLandAndOneSpellEachTurn()
    {
        var s = new Scenario();
        var undertaker = s.Add(P0, Undertaker());
        var theirs = new[] { s.Game.SetupInLibrary(P1, GainOne()), s.Game.SetupInLibrary(P1, GainOne()), s.Game.SetupInLibrary(P1, CaveLand()), s.Game.SetupInLibrary(P1, Creature("Test Ogre", 4, 1)) };
        var old = PutInGraveyard(s.Game, P1, GainOne());
        var mill = s.InHand(P0, Mill(4));
        var seen = new List<PlayerAction>();
        bool milled = false, spell = false, land = false;
        int power = -1;
        s.Attacker.Act = (_, legal) =>
        {
            if (!milled)
            {
                if (!legal.Any(Cast(mill))) return PassPriority.Instance;
                s.Restack(P1, theirs);
                milled = true;
                return legal.First(a => Cast(mill)(a));
            }
            if (s.Card(theirs[0]).Zone == Zone.Library) return PassPriority.Instance;
            if (power < 0) power = s.Card(undertaker).Power;
            if (!spell && legal.FirstOrDefault(Cast(theirs[0])) is { } cast) { spell = true; Assert.DoesNotContain(legal, a => Cast(old)(a)); return cast; }
            if (spell && !land && legal.FirstOrDefault(Play(theirs[2])) is { } play) { land = true; return play; }
            if (spell) seen.AddRange(legal);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.Equal(4, power);
        Assert.True(spell);
        Assert.True(land);
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(Zone.Graveyard, s.Card(theirs[0]).Zone);
        Assert.Contains(theirs[0], s.Game.State.GetPlayer(P1).Graveyard); // its owner's graveyard
        Assert.Equal(P0, s.Card(theirs[2]).Controller);
        Assert.DoesNotContain(seen, a => Cast(theirs[1])(a) || Cast(theirs[3])(a)); // the turn's spell is used up
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AMilledFlashbackCardCanBeCastEitherWay(bool withPermission)
    {
        var s = new Scenario();
        s.Add(P0, Undertaker());
        var echo = s.Game.SetupInLibrary(P0, Make("Test Echo", "Instant", "{0}", null, "You gain 1 life.\nFlashback {0}", """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }""", null, "Flashback"));
        var mill = s.InHand(P0, Mill(1));
        bool milled = false, cast = false;
        s.Attacker.YesNo = (_, request) => !request.Prompt.Contains("permission") || withPermission;
        s.Attacker.Act = (_, legal) =>
        {
            if (!milled)
            {
                if (!legal.Any(Cast(mill))) return PassPriority.Instance;
                s.Restack(P0, echo);
                milled = true;
                return legal.First(a => Cast(mill)(a));
            }
            if (!cast && legal.FirstOrDefault(Cast(echo)) is { } it) { cast = true; return it; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.True(cast);
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(withPermission ? Zone.Graveyard : Zone.Exile, s.Card(echo).Zone);
    }

    // ------------------------------------------------------------------ Deserts that come back

    [Fact]
    public async Task ADesertPutIntoTheGraveyardReturnsAtYourNextEndStep()
    {
        var s = new Scenario();
        const string text = "Whenever you sacrifice a Desert and whenever a Desert card is put into your graveyard from your hand or library, put that card onto the battlefield under your control at the beginning of your next end step.";
        string returns = $$""" "filter": { "subtype": "Desert" }, "effects": [{ "atNextEndStepOf": "you", "about": "triggered", "effects": [{ "reanimate": "triggered" }] }], "text": "{{text}}" """;
        s.Add(P0, Make("Test Warfare", "Enchantment", "{0}", null, text,
            $$"""{ "abilities": [{ "trigger": "youSacrifice", {{returns}} }, { "trigger": "cardPutIntoYourGraveyard", "fromZone": "hand", {{returns}} }, { "trigger": "cardPutIntoYourGraveyard", "fromZone": "library", {{returns}} }] }"""));
        var desert = Make("Test Dunes", "Land — Desert", "", null, "{T}: Add {C}.\n{0}, Sacrifice this land: You gain 1 life.",
            """{ "tapForMana": "{C}", "abilities": [{ "cost": "{0}, sacrifice", "effects": [{ "gainLife": 1 }], "text": "{0}, Sacrifice this land: You gain 1 life." }] }""");
        var sacrificed = s.Add(P0, desert);
        var milledOne = s.Game.SetupInLibrary(P0, desert);
        var mill = s.InHand(P0, Mill(1));
        bool restacked = false;
        var order = InOrder(Activate(sacrificed), Cast(mill));
        s.Attacker.Act = (view, legal) =>
        {
            if (!restacked) { s.Restack(P0, milledOne); restacked = true; }
            return order(view, legal);
        };
        var inMain = new List<Zone>();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Game.EventRaised += e => { if (e is StepBegan { Step: Step.PostcombatMain }) inMain.AddRange(new[] { s.Card(sacrificed).Zone, s.Card(milledOne).Zone }); };
        await s.RunUntilTurn();
        Assert.Equal(new[] { Zone.Graveyard, Zone.Graveyard }, inMain);
        Assert.Equal(Zone.Battlefield, s.Card(sacrificed).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(milledOne).Zone);
    }
}
