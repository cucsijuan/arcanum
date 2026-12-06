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
using Arcanum.Engine.Views;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>
/// Filtered "exile it instead", extra loyalty costs, number choices and coin flips, free casting this turn, corruption counters,
/// one-spell graveyard permissions, vanishing without a number, phasing out until a permanent leaves, random retargeting,
/// imprint from any graveyard and copies of named cards.
/// </summary>
public class HorizonsMechanicsTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"horizons-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords,
            ["loyalty"] = typeLine.Contains("Planeswalker") ? "2" : null,
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = script is null ? null : CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    private static CardId InGraveyard(Scenario s, PlayerId owner, CardDefinition card)
    {
        var id = s.InHand(owner, card);
        var player = s.Game.State.GetPlayer(owner);
        player.Hand.Remove(id);
        s.Card(id).Zone = Zone.Graveyard;
        player.Graveyard.Add(id);
        return id;
    }

    /// <summary>The first of the steps that is legal now, else pass.</summary>
    private static Func<GameView, IReadOnlyList<PlayerAction>, PlayerAction> Steps(params Func<IReadOnlyList<PlayerAction>, PlayerAction?>[] steps) => (_, legal) =>
        steps.Select(step => step(legal)).FirstOrDefault(a => a is not null) ?? PassPriority.Instance;

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Activate(CardId source) => legal => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == source);

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Cast(CardId card) => legal => legal.OfType<CastSpell>().FirstOrDefault(a => a.Card == card);

    private static CardDefinition Vanilla(string name, string cost, string subtype, int power, int toughness) =>
        Make(name, $"Creature — {subtype}", cost, $"{power}/{toughness}", "", null);

    [Fact]
    public async Task OnlyMatchingCardsAreExiledInsteadOfGoingToTheGraveyard()
    {
        var s = new Scenario();
        s.Add(P0, Make("Ash Warden", "Creature — Human Cleric", "{W}{W}", "2/2",
            "If a black permanent, spell, or card not on the battlefield would be put into a graveyard, exile it instead.",
            """{ "exiledInsteadOfGraveyard": { "colors": ["B"] } }"""));
        s.Add(P0, GenericCards.Swamp);
        s.Add(P0, GenericCards.Forest);
        var dark = s.InHand(P0, Make("Dark Sip", "Instant", "{B}", null, "You gain 1 life.", """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        var green = s.InHand(P0, Make("Green Sip", "Instant", "{G}", null, "You gain 1 life.", """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(dark), Cast(green));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(dark).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(green).Zone);
    }

    [Fact]
    public async Task AnExtraLoyaltyCostCombinesWithTheAbilitysOwnCost()
    {
        var s = new Scenario();
        s.Add(P0, Make("Pride Keeper", "Legendary Creature — Human Warrior", "{2}{B}{G}", "3/5",
            "Planeswalkers' loyalty abilities you activate cost an additional [+1] to activate.", """{ "loyaltyAbilitiesCostExtra": 1 }"""));
        // Loyalty 2: a −3 ability costs −2 now, so it can be activated, and leaves no loyalty.
        var walker = s.Add(P0, Make("Ember Sage", "Legendary Planeswalker — Sage", "{3}", null, "−3: You gain 1 life.",
            """{ "abilities": [{ "cost": "-3", "effects": [{ "gainLife": 1 }], "text": "−3: You gain 1 life." }] }"""));
        s.Card(walker).Counters[CounterKind.Loyalty] = 2;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Activate(walker));
        await s.RunUntilTurn();

        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(Zone.Graveyard, s.Card(walker).Zone);
    }

    [Fact]
    public async Task APlusLoyaltyCostAddsTheExtraToo()
    {
        var s = new Scenario();
        s.Add(P0, Make("Pride Keeper", "Legendary Creature — Human Warrior", "{2}{B}{G}", "3/5",
            "Planeswalkers' loyalty abilities you activate cost an additional [+1] to activate.", """{ "loyaltyAbilitiesCostExtra": 1 }"""));
        var walker = s.Add(P0, Make("Ember Sage", "Legendary Planeswalker — Sage", "{3}", null, "+1: You gain 1 life.",
            """{ "abilities": [{ "cost": "+1", "effects": [{ "gainLife": 1 }], "text": "+1: You gain 1 life." }] }"""));
        s.Card(walker).Counters[CounterKind.Loyalty] = 2;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Activate(walker));
        await s.RunUntilTurn();

        Assert.Equal(4, s.Card(walker).CounterCount(CounterKind.Loyalty));
    }

    [Fact]
    public async Task WonAndLostFlipsOfTheChosenNumberAreCountedSeparately()
    {
        var s = new Scenario(seed: 7);
        var flipper = s.Add(P0, Make("Luck Djinn", "Artifact", "{3}", null, "{T}: Choose a number between 1 and 5. Flip that many coins. For each flip you win, draw a card. For each flip you lose, this artifact deals 2 damage to you.",
            """
            { "abilities": [{ "cost": "{T}", "effects": [{ "chooseNumber": [1, 5] }, { "repeat": "chosenNumber", "effects": [{ "flipCoin": true }] },
              { "draw": "coinFlipsWon" }, { "damage": { "quantity": "coinFlipsLost", "times": 2 }, "to": "you" }],
              "text": "{T}: Choose a number between 1 and 5. Flip that many coins. For each flip you win, draw a card. For each flip you lose, this artifact deals 2 damage to you." }] }
            """));
        int libraryBefore = -1;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == flipper) is not { } act) return PassPriority.Instance;
            libraryBefore = s.Game.State.GetPlayer(P0).Library.Count;
            return act;
        };
        await s.RunUntilTurn();

        int drawn = libraryBefore - s.Game.State.GetPlayer(P0).Library.Count;
        Assert.InRange(drawn, 0, 5);
        Assert.Equal(20 - 2 * (5 - drawn), s.Game.State.GetPlayer(P0).Life); // the test controller chooses 5
    }

    [Fact]
    public async Task SpellsFromYourHandCanBeCastWithoutPayingThisTurn()
    {
        var s = new Scenario();
        var charm = s.Add(P0, Make("Free Charm", "Artifact", "{3}", null, "{T}: You may cast spells from your hand this turn without paying their mana costs.",
            """{ "abilities": [{ "cost": "{T}", "effects": [{ "castFromHandFreeThisTurn": true }], "text": "{T}: You may cast spells from your hand this turn without paying their mana costs." }] }"""));
        var giant = s.InHand(P0, Vanilla("Costly Giant", "{7}", "Giant", 7, 7));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Activate(charm), Cast(giant));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(giant).Zone);
    }

    [Fact]
    public async Task ExilingWithSuspendExilesATokenTooButGivesOnlyTheCardTimeCounters()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var token = s.Add(P1, Creature("Spirit Token", 1, 1) with { IsToken = true });
        var bear = s.Add(P1, Creature("Field Bear", 2, 2));
        var freeze = s.InHand(P0, Make("Time Lock", "Instant", "{U}", null, "Exile target creature and put two time counters on it. If it doesn't have suspend, it gains suspend.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "exileSuspended": "target", "timeCounters": 2 }], "text": "Exile target creature and put two time counters on it. If it doesn't have suspend, it gains suspend." } }"""));
        var freeze2 = s.InHand(P0, Make("Time Lock", "Instant", "{U}", null, "Exile target creature and put two time counters on it. If it doesn't have suspend, it gains suspend.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "exileSuspended": "target", "timeCounters": 2 }], "text": "Exile target creature and put two time counters on it. If it doesn't have suspend, it gains suspend." } }"""));
        s.Add(P0, GenericCards.Island);
        s.Add(P0, GenericCards.Island);
        int cast = 0;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Targets = (_, request) => new[] { cast++ == 0 ? Target.Of(token) : Target.Of(bear) };
        s.Attacker.Act = Steps(Cast(freeze), Cast(freeze2));
        await s.RunUntilTurn();

        Assert.DoesNotContain(token, s.Game.State.Battlefield);
        Assert.DoesNotContain(token, s.Game.State.GetPlayer(P1).Exile);
        Assert.Equal(Zone.Exile, s.Card(bear).Zone);
        Assert.Equal(2, s.Card(bear).CounterCount(CounterKind.Time));
        Assert.True(s.Card(bear).Suspended);
    }

    [Fact]
    public async Task ProtectionFromCorruptedPermanentsStopsTheirAbilitiesTargetingIt()
    {
        var s = new Scenario();
        var guarded = s.Add(P1, Make("Veiled Sage", "Creature — Human Wizard", "{2}", "2/2", "Protection from permanents with corruption counters on them",
            """{ "abilities": [{ "static": { "affects": "self", "pump": [0, 0], "keywords": ["Protection from permanents with corruption counters on them"] }, "text": "Protection from permanents with corruption counters on them" }] }""",
            "Protection"));
        var plain = s.Add(P1, Creature("Field Bear", 2, 2));
        var pinger = s.Add(P0, Make("Rot Slinger", "Artifact", "{2}", null, "{T}: This artifact deals 1 damage to target creature.",
            """{ "abilities": [{ "cost": "{T}", "targets": ["creature"], "effects": [{ "damage": 1, "to": "target" }], "text": "{T}: This artifact deals 1 damage to target creature." }] }"""));
        s.Card(pinger).Counters[CounterKind.Corruption] = 1;
        IReadOnlyList<Target>? offered = null;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Targets = (_, request) => { offered = request.Legal[0]; return new[] { request.Legal[0][0] }; };
        s.Attacker.Act = Steps(Activate(pinger));
        await s.RunUntilTurn();

        Assert.NotNull(offered);
        Assert.DoesNotContain(Target.Of(guarded), offered!);
        Assert.Contains(Target.Of(plain), offered!);
    }

    [Fact]
    public async Task EachPlayersChosenTypeReturnsFromEveryGraveyard()
    {
        var s = new Scenario();
        s.Lands(P0, 5);
        var elf = InGraveyard(s, P0, Vanilla("Grove Elf", "{G}", "Elf", 1, 1));
        var goblinOfOurs = InGraveyard(s, P0, Vanilla("Cave Goblin", "{R}", "Goblin", 1, 1));
        var goblin = InGraveyard(s, P1, Vanilla("Cave Goblin", "{R}", "Goblin", 1, 1));
        var merfolk = InGraveyard(s, P1, Vanilla("Reef Merfolk", "{U}", "Merfolk", 1, 1));
        var bidding = s.InHand(P0, Make("Grave Auction", "Sorcery", "{5}", null,
            "Each player chooses a creature type. Each player returns all creature cards of a type chosen this way from their graveyard to the battlefield.",
            """{ "spell": { "effects": [{ "eachPlayerChoosesTypeReanimate": true }], "text": "Each player chooses a creature type. Each player returns all creature cards of a type chosen this way from their graveyard to the battlefield." } }"""));
        s.Attacker.Option = (_, request) => request.Options.ToList().IndexOf("Elf");
        s.Defender.Option = (_, request) => request.Options.ToList().IndexOf("Goblin");
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(bidding));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(elf).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(goblinOfOurs).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(goblin).Zone);
        Assert.Equal(P1, s.Card(goblin).Controller);
        Assert.Equal(Zone.Graveyard, s.Card(merfolk).Zone);
    }

    [Fact]
    public async Task APermissionForOneCreatureSpellFromTheGraveyardIsUsedUp()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var altar = s.Add(P0, Make("Bone Altar", "Artifact", "{2}", null, "{T}: You may cast a creature spell from your graveyard this turn.",
            """{ "abilities": [{ "cost": "{T}", "effects": [{ "mayCastFromGraveyard": { "types": ["creature"] }, "oneSpell": true }], "text": "{T}: You may cast a creature spell from your graveyard this turn." }] }"""));
        var first = InGraveyard(s, P0, Creature("Grave Bear", 2, 2));
        var second = InGraveyard(s, P0, Creature("Grave Wolf", 2, 2));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Activate(altar), Cast(first), Cast(second));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(first).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(second).Zone);
    }

    [Fact]
    public async Task VanishingWithoutANumberRemovesACounterEachUpkeepAndSacrificesAtTheLast()
    {
        var s = new Scenario();
        var fading = s.Add(P0, Make("Fading Ward", "Enchantment", "{1}{W}{W}", null,
            "Vanishing (At the beginning of your upkeep, remove a time counter from this enchantment. When the last is removed, sacrifice it.)", null, "Vanishing"));
        s.Card(fading).Counters[CounterKind.Time] = 1;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        await s.RunUntilTurn(4);

        Assert.Equal(Zone.Graveyard, s.Card(fading).Zone);
    }

    private const string TimeStop = """
        { "abilities": [
          { "trigger": "enters", "effects": [{ "untap": { "each": { "types": ["creature"], "controller": "any" } } },
            { "phaseOut": { "each": { "types": ["creature"], "controller": "any" } }, "untilLeaves": true },
            { "counters": "phasedOutThisWay", "kind": "time", "what": "self" }],
            "text": "When this enchantment enters, untap all creatures, then those creatures phase out until this enchantment leaves the battlefield. Put a time counter on this enchantment for each creature that phased out this way." },
          { "cost": "sacrifice", "effects": [], "text": "Sacrifice this enchantment: Nothing happens." }] }
        """;

    [Fact]
    public async Task CreaturesPhasedOutUntilItLeavesStayOutThroughTheirUntapStep()
    {
        var s = new Scenario();
        s.Lands(P0, 3);
        var bear = s.Add(P1, Creature("Field Bear", 2, 2));
        var wolf = s.Add(P1, Creature("Field Wolf", 2, 2));
        var stop = s.InHand(P0, Make("Moment Freeze", "Enchantment", "{3}", null, "When this enchantment enters, untap all creatures, then those creatures phase out until this enchantment leaves the battlefield.", TimeStop));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(stop));
        await s.RunUntilTurn(3);

        Assert.Equal(2, s.Card(stop).CounterCount(CounterKind.Time));
        Assert.DoesNotContain(bear, s.Game.State.Battlefield);
        Assert.DoesNotContain(wolf, s.Game.State.Battlefield);
    }

    [Fact]
    public async Task CreaturesPhasedOutUntilItLeavesPhaseInWhenItLeaves()
    {
        var s = new Scenario();
        s.Lands(P0, 3);
        var bear = s.Add(P1, Creature("Field Bear", 2, 2));
        var stop = s.InHand(P0, Make("Moment Freeze", "Enchantment", "{3}", null, "When this enchantment enters, untap all creatures, then those creatures phase out until this enchantment leaves the battlefield.", TimeStop));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
            s.Game.State.Battlefield.Contains(bear) ? Cast(stop)(legal) ?? PassPriority.Instance
            : s.Game.State.Stack.Count == 0 ? Activate(stop)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(stop).Zone);
        Assert.Contains(bear, s.Game.State.Battlefield);
    }

    [Fact]
    public async Task ShufflingYourPermanentsInRevealsThatManyAndLeavesOpponentsAlone()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        s.Add(P0, Creature("Field Bear", 2, 2));
        var theirs = s.Add(P1, Creature("Field Wolf", 2, 2));
        var glimpse = s.InHand(P0, Make("Next Glimpse", "Sorcery", "{2}", null,
            "Shuffle all permanents you own into your library, then reveal that many cards from the top of your library. Put all non-Aura permanent cards revealed this way onto the battlefield, then do the same for Aura cards, then put the rest on the bottom of your library in a random order.",
            """{ "spell": { "effects": [{ "warpWorld": true, "yoursPermanentsThenAuras": true }], "text": "Shuffle all permanents you own into your library, then reveal that many cards from the top of your library. Put all non-Aura permanent cards revealed this way onto the battlefield, then do the same for Aura cards, then put the rest on the bottom of your library in a random order." } }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(glimpse));
        await s.RunUntilTurn();

        Assert.Equal(3, s.Game.State.PermanentsControlledBy(P0).Count()); // the library holds only permanent cards (lands)
        Assert.Contains(theirs, s.Game.State.Battlefield);
    }

    [Fact]
    public async Task AStolenSpellAndItsCopyAreRetargetedAwayFromTheThiefsPermanents()
    {
        var s = new Scenario();
        var ours = s.Add(P0, Creature("Stone Bear", 2, 4));
        var theirs = s.Add(P1, Creature("Stone Wolf", 2, 4));
        s.Add(P0, GenericCards.Mountain);
        s.Add(P0, GenericCards.Mountain);
        s.Add(P1, GenericCards.Mountain);
        var kiss = s.InHand(P0, Make("Stolen Flame", "Instant", "{1}{R}", null,
            "Gain control of target spell that targets only a single permanent or player. Copy it, then reselect the targets at random for the spell and the copy. The new targets can't be you or a permanent you control.",
            """{ "spell": { "targets": [{ "kind": "spell", "controller": "any", "singlePermanentOrPlayerTarget": true }], "effects": [{ "stealCopyRetargetAtRandom": "target" }], "text": "Gain control of target spell that targets only a single permanent or player. Copy it, then reselect the targets at random for the spell and the copy." } }"""));
        var bolt = s.InHand(P1, Make("Heat Bolt", "Instant", "{R}", null, "This spell deals 3 damage to target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "damage": 3, "to": "target" }], "text": "This spell deals 3 damage to target creature." } }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => s.Game.State.Stack.OfType<SpellOnStack>().Any(sp => sp.Card == bolt && sp.Controller == P1)
            ? Cast(kiss)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        s.Defender.Targets = (_, request) => new[] { request.Legal[0].Contains(Target.Of(ours)) ? Target.Of(ours) : request.Legal[0][0] };
        s.Defender.Act = (_, legal) => Cast(bolt)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn(3);

        Assert.Equal(Zone.Battlefield, s.Card(ours).Zone);
        Assert.Equal(0, s.Card(ours).Damage);
        Assert.Equal(Zone.Graveyard, s.Card(theirs).Zone); // 3 from the spell and 3 from the copy
    }

    [Fact]
    public async Task AVehicleImprintsACreatureCardFromAnyGraveyardAndBecomesACopyOfIt()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var beast = InGraveyard(s, P1, Vanilla("Old Beast", "{4}{G}", "Beast", 5, 5));
        s.Add(P0, Creature("Crew Bear", 2, 2));
        s.Add(P0, Creature("Crew Wolf", 2, 2));
        var taxi = s.InHand(P0, Make("Grave Hauler", "Artifact — Vehicle", "{2}", "0/0",
            "Imprint — As this Vehicle enters, exile a creature card from a graveyard.\nTap two untapped creatures you control: Until end of turn, this Vehicle becomes a copy of the exiled card, except it's a Vehicle artifact in addition to its other types.",
            """
            { "asEntersExileFromGraveyard": { "filter": { "types": ["creature"] }, "oneFromAnyGraveyard": true }, "abilities": [
              { "cost": "tapPermanents:2:creature", "effects": [{ "becomeCopy": "self", "target": "exiledWithThis", "ofExiledCard": true, "addTypes": ["artifact"], "addSubtypes": ["Vehicle"] }],
                "text": "Tap two untapped creatures you control: Until end of turn, this Vehicle becomes a copy of the exiled card, except it's a Vehicle artifact in addition to its other types." }] }
            """, "Imprint"));
        bool copied = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (Cast(taxi)(legal) is { } cast) return cast;
            if (s.Card(taxi).Zone == Zone.Battlefield && s.Card(taxi).Name == "Old Beast") copied = s.Card(taxi).IsCreature && s.Card(taxi).Power == 5
                && s.Card(taxi).Is(CardType.Artifact) && s.Card(taxi).HasSubtype("Vehicle");
            return copied ? PassPriority.Instance : Activate(taxi)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(beast).Zone);
        Assert.True(copied);
    }

    [Fact]
    public async Task ANamedCardsCopyCanBeCastAndItsNameCantBeChosenAgain()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var named = Vanilla("Copy Bear", "{1}", "Bear", 2, 2);
        var garth = s.Add(P0, Make("Old Archivist", "Legendary Creature — Human Wizard", "{5}", "5/5",
            "{T}: Choose a card name that hasn't been chosen from among Copy Bear. Create a copy of the card with the chosen name. You may cast the copy. (You still pay its costs.)",
            """{ "namedCardChoices": ["Copy Bear"], "abilities": [{ "cost": "{T}", "effects": [{ "chooseUnchosenNameCreateCopy": true }], "text": "{T}: Choose a card name that hasn't been chosen from among Copy Bear. Create a copy of the card with the chosen name. You may cast the copy." }] }""")
            with { NamedCards = new[] { named } });
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Activate(garth));
        await s.RunUntilTurn();

        var copy = s.Game.State.PermanentsControlledBy(P0).Single(c => c.Name == "Copy Bear");
        Assert.True(copy.Definition.IsToken);
        Assert.Contains("Copy Bear", s.Card(garth).NamesChosen);
    }
}
