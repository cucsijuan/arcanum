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
/// Vocabulary for casting spells: a prototyped creature with the prototype's size, mana value and color; a spell exiled by an opponent's
/// card that its new caster can pay for with colorless mana; emerge by sacrificing an artifact or, while a permanent is out, a creature;
/// replicate paid with energy; an additional cost chosen from two sacrifices, one of which must be a modified creature; a card cast from a
/// graveyard only with bestow and its collect evidence cost; a creature spell cast for energy as though it had flash; a creature spell
/// with emerge from a permanent; energy paid or lost counted for a draw ability and an energy gain that gives one more; protection from
/// spells and from permanents cast this turn; a land whose mana gives haste to a creature spell; and an improvise granted to the next spell.
/// </summary>
public class HorizonsCastingVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string cost, string? pt, string text, string? script, string layout = "normal", params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"horizons-casting-vocab-{_next++}", ["name"] = name, ["layout"] = layout, ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords,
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

    /// <summary>A creature with prototype {1}{R} (2/2) and a normal cost of {4}{G} (4/4): the prototype is red, the normal form green.</summary>
    private static CardDefinition Prototyped() => Make("Test Enforcer", "Creature — Test", "{4}{G}", "4/4",
        "This spell costs {1} less to cast for each artifact you control.\nPrototype {1}{R} — 2/2",
        """{ "costReduction": { "amount": 1, "perPermanent": { "types": ["artifact"], "controller": "you" } } }""", "prototype");

    [Theory]
    [InlineData(true, 2, 2, 2, "R")] // cast prototyped: the prototype's 2/2, mana value 2 and red
    [InlineData(false, 4, 4, 5, "G")] // cast normally: the card's 4/4, mana value 5 and green
    public async Task APrototypedCreatureIsTheSmallerCreatureWithThePrototypeManaValueAndColorWhenCastPrototyped(bool prototyped, int power, int toughness, int manaValue, string color)
    {
        var s = new Scenario();
        if (prototyped) s.Lands(P0, 2); // {1}{R}
        else
        {
            s.Lands(P0, 4); // {4}{G}: four Mountains and a Forest
            s.Add(P0, GenericCards.Forest);
        }
        var card = s.InHand(P0, Prototyped());
        s.Attacker.YesNo = (_, r) => r.Prompt.Contains("prototyped") == prototyped;
        s.Attacker.Act = Steps(Cast(card));
        await s.RunUntilTurn();

        var creature = s.Card(card);
        Assert.Equal(Zone.Battlefield, creature.Zone);
        Assert.Equal(power, creature.Power);
        Assert.Equal(toughness, creature.Toughness);
        Assert.Equal(manaValue, creature.ManaValue);
        Assert.Equal(new[] { color }, creature.Colors);
    }

    /// <summary>An exile spell with a colorless-for-any-color payment: the exiled creature's cost is {1}{G}, paid here with {C}{C}.</summary>
    private static CardDefinition Appropriation() => Make("Test Appropriation", "Instant", "{0}", null,
        "Exile target nonland permanent. You may cast that card for as long as it remains exiled, and you may spend colorless mana as though it were mana of any color to cast that spell.",
        """{ "spell": { "targets": [{ "kind": "permanent", "controller": "any", "filter": { "not": ["land"] }, "text": "target nonland permanent" }], "effects": [{ "exile": "target", "youMayCastColorlessAsAnyColor": true }], "text": "Exile target nonland permanent. You may cast that card for as long as it remains exiled, and you may spend colorless mana as though it were mana of any color to cast that spell." } }""");

    [Fact]
    public async Task AnExiledCreatureCanBeCastWithOnlyColorlessManaByItsNewCaster()
    {
        var s = new Scenario();
        s.Add(P0, GenericCards.BarrenFlats);
        s.Add(P0, GenericCards.BarrenFlats);
        var ranger = s.Add(P1, Vanilla("Test Ranger", "{1}{G}", "Ranger", 2, 2));
        var appropriation = s.InHand(P0, Appropriation());
        s.Attacker.Targets = (_, _) => new[] { Target.Of(ranger) };
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            return Cast(appropriation)(legal) ?? (s.Card(ranger).Zone == Zone.Exile ? Cast(ranger)(legal) : null) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(ranger).Zone);
        Assert.Contains(s.Game.State.PermanentsControlledBy(P0), c => c.Id == ranger);
    }

    /// <summary>A creature with emerge {5}{B}{B}; emerge from an artifact, so only an artifact can be sacrificed for it.</summary>
    private static CardDefinition Emerger() => Make("Test Crab", "Creature — Test", "{5}{B}{B}", "4/4",
        "Emerge {5}{B}{B} (sacrifice an artifact)",
        """{ "emerge": "{5}{B}{B}", "emergeFrom": "artifact" }""");

    [Theory]
    [InlineData(true)] // an artifact is sacrificed: the cost is {3}{B}{B} less its mana value 2, five lands pay it
    [InlineData(false)] // only a creature is there to sacrifice: emerge from an artifact can't be paid
    public async Task EmergeFromAnArtifactIsReducedByTheArtifactsManaValueAndNeverPaidWithACreature(bool artifact)
    {
        var s = new Scenario();
        s.Lands(P0, 3); // Mountains
        s.Add(P0, GenericCards.Swamp);
        s.Add(P0, GenericCards.Swamp);
        var fodder = s.Add(P0, Creature("Test Fodder", 1, 1));
        var idol = artifact ? s.Add(P0, Make("Test Idol", "Artifact", "{2}", null, "", null)) : default;
        var crab = s.InHand(P0, Emerger());
        var offered = new List<CardId>();
        s.Attacker.Choose = (_, request) =>
        {
            offered.AddRange(request.Options.Select(o => o.Id));
            return request.Options.Where(o => o.Id == (artifact ? idol : fodder)).Select(o => o.Id).ToList();
        };
        s.Attacker.Act = Steps(Cast(crab));
        await s.RunUntilTurn();

        Assert.Equal(artifact ? Zone.Battlefield : Zone.Hand, s.Card(crab).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(fodder).Zone);
        if (artifact)
        {
            Assert.Equal(new[] { idol }, offered);
            Assert.Equal(Zone.Graveyard, s.Card(idol).Zone);
        }
        else Assert.Empty(offered);
    }

    /// <summary>A burn spell with replicate paid in energy: each copy costs three energy.</summary>
    private static CardDefinition Replicator() => Make("Test Replicator", "Instant", "{R}", null,
        "Replicate—Pay {E}{E}{E}.\nYou gain 1 life.",
        """{ "replicateEnergy": 3, "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }""", "normal", "Replicate");

    [Fact]
    public async Task ReplicatePaidWithEnergyCopiesTheSpellOncePerThreeEnergyPaid()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Game.State.GetPlayer(P0).Energy = 6;
        var spell = s.InHand(P0, Replicator());
        s.Attacker.Number = (_, _) => 2; // two copies: six energy
        s.Attacker.Act = Steps(Cast(spell));
        await s.RunUntilTurn();

        Assert.Equal(23, s.Game.State.GetPlayer(P0).Life); // the spell and its two copies
        Assert.Equal(0, s.Game.State.GetPlayer(P0).Energy);
    }

    /// <summary>An instant with two additional cost options: sacrifice a creature, or sacrifice a modified creature (one with a counter).</summary>
    private static CardDefinition Throwdown() => Make("Test Throwdown", "Instant", "{0}", null,
        "As an additional cost to cast this spell, sacrifice a creature or sacrifice a modified creature.\nDestroy target creature. If a modified creature was sacrificed, draw a card.",
        """{ "additionalCostOptions": [{ "cost": { "sacrifice": { "types": ["creature"] } } }, { "cost": { "sacrifice": { "types": ["creature"], "modified": true } } }], "spell": { "targets": [{ "kind": "permanent", "filter": { "types": ["creature"] }, "text": "target creature" }], "effects": [{ "destroy": "target" }, { "if": { "additionalCostOptionPaid": 1 }, "then": [{ "draw": 1 }] }], "text": "Destroy target creature. If a modified creature was sacrificed, draw a card." } }""");

    [Theory]
    [InlineData(true, 1)] // a modified creature (a +1/+1 counter) is sacrificed: the draw happens
    [InlineData(false, 0)] // an unmodified creature is sacrificed: no draw
    public async Task ASacrificedModifiedCreatureDrawsACardAnUnmodifiedOneDoesNot(bool modified, int draws)
    {
        var s = new Scenario();
        var fodder = s.Add(P0, Creature("Test Fodder", 1, 1));
        if (modified) s.Card(fodder).Counters[CounterKind.PlusOnePlusOne] = 1;
        var target = s.Add(P1, Creature("Test Brute", 3, 3));
        var spell = s.InHand(P0, Throwdown());
        s.Attacker.Option = (_, _) => modified ? 1 : 0;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(target) };
        int libraryBefore = -1;
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (Cast(spell)(legal) is not { } cast) return PassPriority.Instance;
            libraryBefore = s.Game.State.GetPlayer(P0).Library.Count;
            return cast;
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(target).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(fodder).Zone);
        Assert.Equal(libraryBefore - draws, s.Game.State.GetPlayer(P0).Library.Count);
    }

    /// <summary>A creature with bestow (collect evidence 6), castable from the graveyard only bestowed.</summary>
    private static CardDefinition Phoenix() => Make("Test Phoenix", "Creature — Test Bird", "{3}{R}", "2/2",
        "Bestow {2}{R}, Collect evidence 6\nEnchanted creature gets +2/+2 and has flying and haste.",
        """{ "bestowExtra": { "collectEvidence": 6 }, "bestowFromGraveyard": true, "abilities": [{ "static": { "affects": "enchanted", "pump": [2, 2], "keywords": ["Flying", "Haste"] }, "text": "Enchanted creature gets +2/+2 and has flying and haste." }] }""", "normal", "Bestow");

    [Fact]
    public async Task ACardCastFromTheGraveyardIsOnlyBestowedAndPaysItsCollectEvidenceCost()
    {
        var s = new Scenario();
        s.Lands(P0, 3); // {2}{R}
        var bear = s.Add(P0, Creature("Test Bear", 2, 2));
        var phoenix = PutInZone(s, P0, Phoenix(), Zone.Graveyard);
        var cub = PutInZone(s, P0, Vanilla("Test Cub", "{2}{G}", "Cub", 2, 2), Zone.Graveyard); // mana value 3
        var whelp = PutInZone(s, P0, Vanilla("Test Whelp", "{2}{G}", "Whelp", 2, 2), Zone.Graveyard); // mana value 3
        s.Attacker.Targets = (_, _) => new[] { Target.Of(bear) };
        s.Attacker.YesNo = (_, r) => r.Prompt.Contains("bestowed");
        s.Attacker.Choose = (_, request) => request.Options.Where(o => o.Id == cub || o.Id == whelp).Select(o => o.Id).ToList();
        s.Attacker.Act = Steps(Cast(phoenix));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(phoenix).Zone);
        Assert.Equal(bear, s.Card(phoenix).AttachedTo);
        Assert.False(s.Card(phoenix).IsCreature);
        Assert.Equal(Zone.Exile, s.Card(cub).Zone);
        Assert.Equal(Zone.Exile, s.Card(whelp).Zone);
    }

    /// <summary>An enchantment that lets creature spells of mana value 3 or less be cast for one energy with flash; it gives two energy.</summary>
    private static CardDefinition Prayers() => Make("Test Prayers", "Enchantment", "{G}", null,
        "You may pay {E} rather than pay the mana cost for creature spells with mana value 3 or less. Those spells have flash.\nWhen this enchantment enters, you get {E}{E}.",
        """{ "spellsForEnergy": { "filter": { "types": ["creature"], "maxManaValue": 3 }, "energy": 1, "flash": true }, "abilities": [{ "trigger": "enters", "effects": [{ "getEnergy": 2 }], "text": "When this enchantment enters, you get {E}{E}." }] }""");

    [Fact]
    public async Task ACreatureSpellOfManaValueThreeOrLessIsCastForOneEnergyOnAnOpponentsTurnButAFourManaOneIsNot()
    {
        var s = new Scenario();
        s.Add(P0, GenericCards.Forest);
        s.Lands(P0, 4); // untapped Mountains: they can't pay a green cost and the creature has no flash for mana
        var prayers = s.InHand(P0, Prayers());
        var small = s.InHand(P0, Vanilla("Test Hound", "{2}{G}", "Hound", 2, 2));
        var large = s.InHand(P0, Vanilla("Test Ogre", "{3}{G}", "Ogre", 3, 3));
        bool largeOffered = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.TurnNumber != 2) return Cast(prayers)(legal) ?? PassPriority.Instance;
            largeOffered |= legal.OfType<CastSpell>().Any(c => c.Card == large);
            return Cast(small)(legal) ?? PassPriority.Instance; // the opponent's turn: flash only
        };
        await s.RunUntilTurn(3);

        Assert.Equal(Zone.Battlefield, s.Card(small).Zone);
        Assert.Equal(1, s.Game.State.GetPlayer(P0).Energy); // two energy from the enchantment, one paid
        Assert.False(largeOffered);
        Assert.Equal(Zone.Hand, s.Card(large).Zone);
    }

    /// <summary>A creature with emerge equal to its mana cost, granted to creature spells you cast while this is on the battlefield.</summary>
    private static CardDefinition Herald() => Make("Test Herald", "Creature — Test", "{2}{R}", "3/3",
        "Creature spells you cast have emerge. Their emerge cost is their mana cost.",
        """{ "creatureSpellsHaveEmerge": true }""");

    [Theory]
    [InlineData(true)] // the herald is out: the spell is cast for {2}{R}{R} by sacrificing the fodder (mana value 1)
    [InlineData(false)] // without the herald the spell costs {3}{R}{R}, more than four Mountains pay
    public async Task WhileItIsOutCreatureSpellsCanBeCastWithEmergeForTheirManaCostLessTheSacrifice(bool heraldOut)
    {
        var s = new Scenario();
        s.Lands(P0, 4);
        var fodder = s.Add(P0, Creature("Test Fodder", 1, 1));
        if (heraldOut) s.Add(P0, Herald());
        var titan = s.InHand(P0, Vanilla("Test Titan", "{3}{R}{R}", "Giant", 5, 5));
        s.Attacker.Choose = (_, request) => request.Options.Where(o => o.Id == fodder).Select(o => o.Id).ToList();
        s.Attacker.Act = Steps(Cast(titan));
        await s.RunUntilTurn();

        Assert.Equal(heraldOut ? Zone.Battlefield : Zone.Hand, s.Card(titan).Zone);
        Assert.Equal(heraldOut ? Zone.Graveyard : Zone.Battlefield, s.Card(fodder).Zone);
    }

    /// <summary>An artifact that gives one more energy whenever it would get energy, and draws while four or more energy was paid this turn.</summary>
    private static CardDefinition Generatorium() => Make("Test Generatorium", "Artifact", "{2}", null,
        "If you would get one or more {E}, you get one more {E} instead.\n{T}: Draw a card. Activate only if you've paid or lost four or more {E} this turn.",
        """{ "extraEnergy": true, "abilities": [{ "cost": "{T}", "activateIf": { "atLeast": "energyPaidOrLostThisTurn", "value": 4 }, "effects": [{ "draw": 1 }], "text": "{T}: Draw a card. Activate only if you've paid or lost four or more {E} this turn." }] }""");

    /// <summary>An instant that gives energy.</summary>
    private static CardDefinition Charge(int energy) => Make($"Test Charge {energy}", "Instant", "{0}", null, $"You get {{E}} x{energy}.",
        $$"""{ "spell": { "effects": [{ "getEnergy": {{energy}} }], "text": "You get energy." } }""");

    [Fact]
    public async Task AnEnergyGainWithTheGeneratoriumGivesOneMoreEnergy()
    {
        var s = new Scenario();
        s.Add(P0, Generatorium());
        var charge = s.InHand(P0, Charge(2));
        s.Attacker.Act = Steps(Cast(charge));
        await s.RunUntilTurn();

        Assert.Equal(3, s.Game.State.GetPlayer(P0).Energy);
    }

    [Fact]
    public async Task TheDrawOfTheGeneratoriumIsActivatableOnlyAfterFourEnergyWasPaidThisTurn()
    {
        var s = new Scenario();
        var generatorium = s.Add(P0, Generatorium());
        var charge = s.InHand(P0, Charge(4));
        var engine = s.Add(P0, Make("Test Engine", "Artifact", "{0}", null, "Pay {E}{E}{E}{E}: You gain 1 life.",
            """{ "abilities": [{ "cost": "energy:4", "effects": [{ "gainLife": 1 }], "text": "Pay {E}{E}{E}{E}: You gain 1 life." }] }"""));
        bool drawOfferedBeforePaying = false;
        int libraryBefore = -1;
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (Cast(charge)(legal) is { } gain) return gain;
            if (Activate(engine)(legal) is { } pay)
            {
                drawOfferedBeforePaying = legal.OfType<ActivateAbility>().Any(a => a.Source == generatorium);
                return pay; // four energy paid this turn
            }
            if (Activate(generatorium)(legal) is { } draw)
            {
                libraryBefore = s.Game.State.GetPlayer(P0).Library.Count;
                return draw;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.False(drawOfferedBeforePaying);
        Assert.Equal(libraryBefore - 1, s.Game.State.GetPlayer(P0).Library.Count);
    }

    /// <summary>A creature with protection from spells and from permanents that were cast this turn.</summary>
    private static CardDefinition Colossus() => Make("Test Colossus", "Creature — Test", "{6}", "10/10",
        "Protection from spells and from permanents that were cast this turn",
        """{ "abilities": [{ "static": { "affects": "self", "pump": [0, 0], "keywords": ["Protection from spells and from permanents that were cast this turn"] }, "text": "Protection from spells and from permanents that were cast this turn" }] }""");

    [Fact]
    public async Task AnOpponentsSpellCannotTargetAColossus()
    {
        var s = new Scenario();
        s.Lands(P1, 1);
        s.Add(P0, Colossus());
        var bolt = s.InHand(P1, Make("Test Bolt", "Instant", "{R}", null, "This spell deals 1 damage to target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "damage": 1, "to": "target" }], "text": "This spell deals 1 damage to target creature." } }"""));
        bool offered = false;
        s.Defender.Act = (_, legal) =>
        {
            offered |= legal.OfType<CastSpell>().Any(c => c.Card == bolt);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3);

        Assert.False(offered);
    }

    [Theory]
    [InlineData(true, 10)] // a creature cast this turn can't block it: the colossus is unblocked
    [InlineData(false, 20)] // a creature not cast this turn can block it
    public async Task ACreatureCastThisTurnCannotBlockAColossusAndOtherCreaturesCan(bool castThisTurn, int life)
    {
        var s = new Scenario();
        s.Add(P0, Colossus());
        s.Lands(P1, 1);
        var wall = castThisTurn ? default : s.Add(P1, Creature("Test Wall", 0, 4));
        var ambush = castThisTurn ? s.InHand(P1, Make("Test Ambush", "Creature — Test", "{R}", "1/4", "Flash", """{ "abilities": [] }""", "normal", "Flash")) : default;
        s.Defender.Act = (view, legal) => view.Step == Step.DeclareAttackers && castThisTurn && Cast(ambush)(legal) is { } cast ? cast : PassPriority.Instance;
        s.Defender.Block = (_, blockers, attackers) => blockers.Count > 0 ? attackers.Select(a => new BlockDeclaration(blockers[0], a)).ToList() : new List<BlockDeclaration>();
        await s.RunUntilTurn();

        Assert.Equal(life, s.Game.State.GetPlayer(P1).Life);
    }

    /// <summary>A land whose exerted mana ability adds two red mana, and the creature spell it pays for gains haste.</summary>
    private static CardDefinition Colosseum() => Make("Test Colosseum", "Land", "", null,
        "{R}, {T}, Exert this land: Add {R}{R}. If any of that mana is spent on a creature spell, it gains haste until end of turn.",
        """{ "abilities": [{ "cost": "{R}, {T}, exert", "effects": [{ "addMana": "{R}{R}", "rider": "HasteForCreatureSpells" }], "text": "{R}, {T}, Exert this land: Add {R}{R}. If any of that mana is spent on a creature spell, it gains haste until end of turn." }] }""");

    [Fact]
    public async Task ManaWithTheHasteRiderGivesTheCreatureSpellHaste()
    {
        var s = new Scenario();
        s.Lands(P0, 1); // a Mountain pays the {R} of the land's ability
        var colosseum = s.Add(P0, Colosseum());
        var charger = s.InHand(P0, Vanilla("Test Charger", "{R}{R}", "Charger", 3, 3));
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (s.Game.State.Step != Step.PrecombatMain || s.Card(charger).Zone != Zone.Hand) return PassPriority.Instance;
            if (Activate(colosseum)(legal) is { } tap) return tap; // the land's mana goes to the pool first
            return Cast(charger)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(charger).Zone);
        Assert.Equal(17, s.Game.State.GetPlayer(P1).Life); // the hasty creature attacks on the turn it was cast
    }

    [Fact]
    public async Task ANextSpellThisTurnWithImproviseIsPaidForWithArtifactsTapped()
    {
        var s = new Scenario();
        s.Lands(P0, 1); // Mountain, for {R}
        var island = s.Add(P0, GenericCards.Island); // for {U} to activate the watch
        var watch = s.Add(P0, Make("Test Watch", "Artifact", "{0}", null, "{U}, {T}: The next spell you cast this turn has improvise.",
            """{ "abilities": [{ "cost": "{U}, {T}", "effects": [{ "nextSpellThisTurnHas": "improvise" }], "text": "{U}, {T}: The next spell you cast this turn has improvise." }] }"""));
        s.Add(P0, Make("Test Idol", "Artifact", "{0}", null, "", null));
        s.Add(P0, Make("Test Idol Two", "Artifact", "{0}", null, "", null));
        var ember = s.InHand(P0, Make("Test Ember", "Instant", "{2}{R}", null, "Improvise\nYou gain 2 life.",
            """{ "spell": { "effects": [{ "gainLife": 2 }], "text": "You gain 2 life." } }""", "normal", "Improvise"));
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (Activate(watch)(legal) is { } grant) return grant;
            return Cast(ember)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(ember).Zone);
        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life);
    }
}
