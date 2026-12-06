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
/// Cost reduction per counters, hexproof and shroud for players, cascade conditions, colorless land filters, spell counts
/// across players, artifact landwalk, trample over planeswalkers, protection from colorless, colour-or-colorless choices,
/// creature exile triggers, one spell per turn, chosen mana value restrictions, damage prevention and forecast from hand.
/// </summary>
public class HorizonsVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"horizons-vocab-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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
    public async Task EachCounterOnYourCreaturesLowersTheAbilitysCost()
    {
        var s = new Scenario();
        s.Lands(P0, 3);
        s.Add(P0, GenericCards.Forest);
        var bear = s.Add(P0, Creature("Grow Bear", 2, 2));
        s.Card(bear).Counters[CounterKind.PlusOnePlusOne] = 2;
        var engine = s.Add(P0, Make("Draw Engine", "Artifact", "{2}", null, "{5}{G}, {T}: Draw a card. This ability costs {1} less to activate for each +1/+1 counter on creatures you control.",
            """{ "abilities": [{ "cost": "{5}{G}, {T}", "costReductionPerCountersOn": { "types": ["creature"] }, "effects": [{ "draw": 1 }], "text": "{5}{G}, {T}: Draw a card. This ability costs {1} less to activate for each +1/+1 counter on creatures you control." }] }"""));
        int libraryBefore = -1;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == engine) is not { } act) return PassPriority.Instance;
            libraryBefore = s.Game.State.GetPlayer(P0).Library.Count;
            return act;
        };
        await s.RunUntilTurn();

        // Printed {5}{G} less two counters is four mana: three Mountains and a Forest.
        Assert.Equal(libraryBefore - 1, s.Game.State.GetPlayer(P0).Library.Count);
    }

    [Fact]
    public async Task YouCantBeTargetedByOpponentsSpellsUntilYourNextTurn()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Lands(P1, 1);
        var veil = s.InHand(P0, Make("Veil Charm", "Instant", "{R}", null, "You gain hexproof until your next turn.",
            """{ "spell": { "effects": [{ "gainHexproof": "you", "untilYourNextTurn": true }], "text": "You gain hexproof until your next turn." } }"""));
        var ping = s.InHand(P1, Make("Quiet Ping", "Instant", "{R}", null, "Target player gains 1 life.",
            """{ "spell": { "targets": ["player"], "effects": [{ "gainLife": 1, "who": "target" }], "text": "Target player gains 1 life." } }"""));
        IReadOnlyList<Target>? offered = null;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(veil));
        s.Defender.Targets = (_, request) => { offered = request.Legal[0]; return new[] { Target.Of(P1) }; };
        s.Defender.Act = (view, legal) => view.TurnNumber == 2 ? Steps(Cast(ping))(view, legal) : PassPriority.Instance;
        await s.RunUntilTurn(3);

        Assert.NotNull(offered);
        Assert.DoesNotContain(Target.Of(P0), offered!);
        Assert.Contains(Target.Of(P1), offered!);
    }

    [Fact]
    public async Task CascadeHappensWhenTheConditionHolds()
    {
        var s = new Scenario();
        s.Lands(P0, 4);
        InGraveyard(s, P0, Vanilla("Grave Bear", "{1}", "Bear", 2, 2));
        InGraveyard(s, P0, Make("Dull Trinket", "Artifact", "{1}", null, "", null));
        var cub = s.Game.SetupInLibrary(P0, Vanilla("Cascaded Cub", "{2}", "Cub", 2, 2));
        var burst = s.InHand(P0, Make("Wild Burst", "Sorcery", "{3}{R}", null, "",
            """{ "cascadeIf": { "cardTypesInGraveyard": 2 }, "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        bool restacked = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) =>
        {
            if (!restacked) { restacked = true; s.Restack(P0, cub); }
            return Steps(Cast(burst))(view, legal);
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(cub).Zone);
    }

    [Fact]
    public async Task ALandThatCouldProduceColorlessIsOfferedButAForestIsNot()
    {
        var s = new Scenario();
        var quarry = s.Add(P0, Make("Quiet Quarry", "Land", "", null, "{T}: Add {C}.", """{ "tapForMana": "{C}" }"""));
        var forest = s.Add(P0, GenericCards.Forest);
        IReadOnlyList<Target>? offered = null;
        var pick = s.Add(P0, Make("Land Pick", "Artifact", "{1}", null, "{T}: Target land that could produce colorless.",
            """{ "abilities": [{ "cost": "{T}", "targets": [{ "kind": "permanent", "filter": { "types": ["land"], "couldProduceColorless": true } }], "effects": [], "text": "{T}: Target land that could produce colorless." }] }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Targets = (_, request) => { offered = request.Legal[0]; return new[] { request.Legal[0][0] }; };
        s.Attacker.Act = Steps(Activate(pick));
        await s.RunUntilTurn();

        Assert.NotNull(offered);
        Assert.Contains(Target.Of(quarry), offered!);
        Assert.DoesNotContain(Target.Of(forest), offered!);
    }

    [Fact]
    public async Task AllSpellsCastThisTurnCountsEveryPlayersSpells()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Lands(P1, 1);
        var spark = s.InHand(P1, Make("Stray Spark", "Instant", "{R}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        var wish = s.InHand(P0, Make("Count Wish", "Instant", "{1}", null, "You gain life equal to the number of spells cast this turn by all players.",
            """{ "spell": { "effects": [{ "gainLife": "allSpellsCastThisTurn" }], "text": "You gain life equal to the number of spells cast this turn by all players." } }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => s.Game.State.Stack.OfType<SpellOnStack>().Any(sp => sp.Card == spark && sp.Controller == P1)
            ? Cast(wish)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        s.Defender.Act = Steps(Cast(spark));
        await s.RunUntilTurn();

        // Their spell and ours: two spells cast this turn.
        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(Zone.Graveyard, s.Card(wish).Zone);
    }

    [Fact]
    public async Task ArtifactLandwalkCantBeBlockedWhileTheDefenderControlsAnArtifactLand()
    {
        var s = new Scenario();
        var walker = s.Add(P0, Creature("Relic Strider", 2, 2, Keyword.ArtifactLandwalk));
        s.Add(P1, new CardDefinition { Name = "Relic Quarry", Types = CardType.Artifact | CardType.Land });
        var guard = s.Add(P1, Creature("Guard", 3, 3));
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        s.Defender.Block = (_, blockers, attackers) => blockers.Select(b => new BlockDeclaration(b, attackers[0])).ToList();
        await s.RunUntilTurn();

        var canBlock = s.Defender.LastBlockRequest?.CanBlock.GetValueOrDefault(guard) ?? Array.Empty<CardId>();
        Assert.DoesNotContain(walker, canBlock);
        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life); // unblocked: the guard's block was not accepted
    }

    [Fact]
    public async Task TrampleOverPlaneswalkersSendsTheExcessToItsController()
    {
        var s = new Scenario();
        var beast = s.Add(P0, Creature("Plow Beast", 5, 5, Keyword.Trample, Keyword.TrampleOverPlaneswalkers));
        var walker = s.Add(P1, Make("Duel Walker", "Legendary Planeswalker — Sage", "{3}", null, "", null));
        s.Card(walker).Counters[CounterKind.Loyalty] = 2;
        s.Attacker.Attack = (_, attackers, _) => attackers.Select(a => new AttackDeclaration(a, P1, walker)).ToList();
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(walker).Zone);
        Assert.Equal(17, s.Game.State.GetPlayer(P1).Life); // 2 to the walker's loyalty, 3 to its controller
    }

    [Fact]
    public async Task ProtectionFromColorlessStopsAColorlessSourcesAbilitiesTargetingIt()
    {
        var s = new Scenario();
        var guarded = s.Add(P1, Make("Veiled Sage", "Creature — Human Wizard", "{2}", "2/2", "Protection from colorless",
            """{ "abilities": [{ "static": { "affects": "self", "pump": [0, 0], "keywords": ["Protection from colorless"] }, "text": "Protection from colorless" }] }""",
            "Protection"));
        var plain = s.Add(P1, Creature("Field Bear", 2, 2));
        var pinger = s.Add(P0, Make("Dust Slinger", "Artifact", "{2}", null, "{T}: This artifact deals 1 damage to target creature.",
            """{ "abilities": [{ "cost": "{T}", "targets": ["creature"], "effects": [{ "damage": 1, "to": "target" }], "text": "{T}: This artifact deals 1 damage to target creature." }] }"""));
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
    public async Task ChoosingAColorCanOfferColorlessToo()
    {
        var s = new Scenario();
        IReadOnlyList<string>? offered = null;
        var prism = s.Add(P0, Make("Hue Prism", "Artifact", "{1}", null, "{T}: Choose colorless or a color.",
            """{ "abilities": [{ "cost": "{T}", "effects": [{ "chooseColorOrColorless": true }], "text": "{T}: Choose colorless or a color." }] }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Option = (_, request) => { offered = request.Options; return 0; };
        s.Attacker.Act = Steps(Activate(prism));
        await s.RunUntilTurn();

        Assert.NotNull(offered);
        Assert.Contains("Colorless", offered!);
    }

    [Fact]
    public async Task ACreatureExiledFromTheBattlefieldTriggersButADestroyedOneDoesNot()
    {
        var s = new Scenario();
        s.Lands(P0, 4);
        var watcher = s.Add(P0, Make("Gap Watcher", "Creature — Human Cleric", "{2}", "2/2", "Whenever a creature is exiled from the battlefield, you gain 1 life.",
            """{ "abilities": [{ "trigger": "creatureExiledFromBattlefield", "effects": [{ "gainLife": 1 }], "text": "Whenever a creature is exiled from the battlefield, you gain 1 life." }] }"""));
        // Cast in, so that they enter the battlefield as the game puts cards there.
        var bear = s.InHand(P0, Creature("Field Bear", 2, 2));
        var wolf = s.InHand(P0, Creature("Field Wolf", 2, 2));
        var exile = s.InHand(P0, Make("Void Lash", "Instant", "{R}", null, "Exile target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "exile": "target" }], "text": "Exile target creature." } }"""));
        var destroy = s.InHand(P0, Make("Break Wave", "Instant", "{R}", null, "Destroy target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }], "text": "Destroy target creature." } }"""));
        int cast = 0;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Targets = (_, request) => new[] { cast++ == 0 ? Target.Of(bear) : Target.Of(wolf) };
        s.Attacker.Act = (view, legal) => s.Game.State.Stack.Count > 0 ? PassPriority.Instance
            : s.Card(bear).Zone == Zone.Hand ? Steps(Cast(bear))(view, legal)
            : s.Card(wolf).Zone == Zone.Hand ? Steps(Cast(wolf))(view, legal)
            : Steps(Cast(exile), Cast(destroy))(view, legal);
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(bear).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(wolf).Zone);
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life); // one trigger, from the exile only
    }

    [Fact]
    public async Task YouCantCastASecondSpellEachTurn()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        s.Add(P0, Make("Lone Sigil", "Enchantment", "{1}", null, "You can't cast more than one spell each turn.",
            """{ "rules": ["YouOneSpellPerTurn"] }"""));
        var first = s.InHand(P0, Make("Quick Gain", "Instant", "{R}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        var second = s.InHand(P0, Make("Quick Gain", "Instant", "{R}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(first), Cast(second));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(first).Zone);
        Assert.Equal(Zone.Hand, s.Card(second).Zone);
    }

    [Fact]
    public async Task NoncreatureSpellsWithTheChosenManaValueCantBeCast()
    {
        var s = new Scenario();
        s.Lands(P0, 4);
        s.Attacker.Number = (_, _) => 2;
        var stone = s.InHand(P0, Make("Ledger Stone", "Artifact", "{1}", null, "As this artifact enters, choose a number between 0 and 20. Noncreature spells with mana value that number can't be cast.",
            """{ "chooseOnEnter": "number", "numberRange": [0, 20], "noncreatureSpellsWithChosenManaValueCantBeCast": true }"""));
        var ember = s.InHand(P0, Make("Quick Ember", "Instant", "{1}{R}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        var bear = s.InHand(P0, Vanilla("Stone Bear", "{1}{R}", "Bear", 2, 2));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) => s.Game.State.Stack.Count > 0 ? PassPriority.Instance
            : s.Card(stone).Zone == Zone.Hand ? Steps(Cast(stone))(view, legal)
            : Steps(Cast(ember), Cast(bear))(view, legal);
        await s.RunUntilTurn();

        Assert.Equal(Zone.Hand, s.Card(ember).Zone); // mana value 2 noncreature spell
        Assert.Equal(Zone.Battlefield, s.Card(bear).Zone); // mana value 2 creature spell
    }

    [Fact]
    public async Task YouCantBeTargetedByOpponentsSpellsWhileYouHaveShroud()
    {
        var s = new Scenario();
        s.Add(P0, Make("Quiet Ward", "Enchantment", "{1}{W}", null, "You have shroud.", """{ "givesShroud": true }"""));
        s.Lands(P1, 1);
        var ping = s.InHand(P1, Make("Quiet Ping", "Instant", "{R}", null, "Target player gains 1 life.",
            """{ "spell": { "targets": ["player"], "effects": [{ "gainLife": 1, "who": "target" }], "text": "Target player gains 1 life." } }"""));
        IReadOnlyList<Target>? offered = null;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Targets = (_, request) => { offered = request.Legal[0]; return new[] { Target.Of(P1) }; };
        s.Defender.Act = (view, legal) => view.TurnNumber == 2 ? Steps(Cast(ping))(view, legal) : PassPriority.Instance;
        await s.RunUntilTurn(3);

        Assert.NotNull(offered);
        Assert.DoesNotContain(Target.Of(P0), offered!);
        Assert.Contains(Target.Of(P1), offered!);
    }

    [Fact]
    public async Task AllDamageToYouIsPreventedWhileThisIsOnTheBattlefield()
    {
        var s = new Scenario();
        s.Add(P0, Make("Iron Dome", "Enchantment", "{2}{W}", null, "Prevent all damage that would be dealt to you.",
            """{ "preventDamageToYou": { "amount": "all" } }"""));
        s.Lands(P1, 1);
        var bolt = s.InHand(P1, Make("Stray Bolt", "Instant", "{R}", null, "This spell deals 3 damage to target player.",
            """{ "spell": { "targets": ["player"], "effects": [{ "damage": 3, "to": "target" }], "text": "This spell deals 3 damage to target player." } }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Targets = (_, _) => new[] { Target.Of(P0) };
        s.Defender.Act = (view, legal) => view.TurnNumber == 2 ? Steps(Cast(bolt))(view, legal) : PassPriority.Instance;
        await s.RunUntilTurn(3);

        Assert.Equal(20, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task ForecastIsActivatedFromYourHandDuringYourUpkeepAndTheCardStaysInHand()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var scout = s.InHand(P0, Make("Dawn Scout", "Creature — Human Scout", "{1}{W}", "2/2",
            "Forecast — {1}, Reveal this card from your hand: You gain 1 life. (Activate only during your upkeep and only once each turn.)",
            """{ "abilities": [{ "cost": "{1}, revealFromHand", "activateIf": "yourUpkeep", "oncePerTurn": true, "effects": [{ "gainLife": 1 }], "text": "Forecast — {1}, Reveal this card from your hand: You gain 1 life. (Activate only during your upkeep and only once each turn.)" }] }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) => view.TurnNumber == 3 && view.Step == Step.Upkeep
            ? Activate(scout)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        await s.RunUntilTurn(4);

        Assert.Equal(Zone.Hand, s.Card(scout).Zone);
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life);
    }
}
