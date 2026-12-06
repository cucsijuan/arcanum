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
/// Fading, annihilator, soulshift, recover and buyback, derived from their keyword lines; "attacks this turn if able"; a
/// "becomes the target" trigger that counters the targeting spell unless its controller pays; the newer counter kinds.
/// </summary>
public class UpkeepAndRecursionKeywordTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"upkeep-recursion-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords,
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

    /// <summary>The cleanup discard (eight cards in hand on the first turn) takes the oldest cards, not the one a test returned to the hand.</summary>
    private static void KeepNewCards(Scenario s) => s.Attacker.Discard = (view, count) => view.Self.Hand.Take(count).Select(c => c.Id).ToList();

    private const string SacrificeForNothing = """{ "abilities": [{ "cost": "sacrifice", "effects": [], "text": "Sacrifice this creature: Nothing happens." }] }""";

    private static Func<GameView, IReadOnlyList<PlayerAction>, PlayerAction> ActivateOnce(Scenario s, CardId source)
    {
        bool done = false;
        return (_, legal) =>
        {
            if (done || s.Game.State.Step != Step.PrecombatMain || legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == source) is not { } act) return PassPriority.Instance;
            done = true;
            return act;
        };
    }

    private static Func<GameView, IReadOnlyList<PlayerAction>, PlayerAction> CastEach(Scenario s, int times, CardId card)
    {
        int cast = 0;
        return (_, legal) =>
        {
            if (cast >= times || s.Game.State.Stack.Count > 0 || legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == card) is not { } act) return PassPriority.Instance;
            cast++;
            return act;
        };
    }

    [Fact]
    public async Task FadingRemovesAFadeCounterEachUpkeepAndSacrificesThePermanentWhenItCant()
    {
        var s = new Scenario();
        KeepNewCards(s);
        var fading = Make("Dusk Shell", "Enchantment", "{2}{W}", null, "Fading 3 (This enchantment enters with three fade counters on it. At the beginning of your upkeep, remove a fade counter from it. If you can't, sacrifice it.)", null, "Fading");
        var withCounter = s.Add(P0, fading);
        s.Card(withCounter).Counters[CounterKind.Fade] = 1;
        var empty = s.Add(P0, fading);
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(withCounter).Zone);
        Assert.Equal(0, s.Card(withCounter).CounterCount(CounterKind.Fade));
        Assert.Equal(Zone.Graveyard, s.Card(empty).Zone);
    }

    [Fact]
    public async Task FadingPermanentEntersWithItsFadeCounters()
    {
        var s = new Scenario();
        KeepNewCards(s);
        s.Lands(P0, 1);
        var shell = s.InHand(P0, Make("Dusk Shell", "Enchantment", "{1}", null, "Fading 3", null, "Fading"));
        s.Attacker.Act = CastEach(s, 1, shell);
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(shell).Zone);
        Assert.Equal(3, s.Card(shell).CounterCount(CounterKind.Fade));
    }

    [Fact]
    public async Task AnnihilatorMakesTheDefendingPlayerSacrificePermanentsWhenItAttacks()
    {
        var s = new Scenario();
        KeepNewCards(s);
        s.Add(P0, Make("Void Maw", "Creature — Eldritch", "{6}", "5/5", "Annihilator 2 (Whenever this creature attacks, defending player sacrifices two permanents of their choice.)", null, "Annihilator"));
        s.Lands(P1, 3);
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Single(s.Game.State.PermanentsControlledBy(P1));
        Assert.Equal(20 - 5, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task SoulshiftReturnsASpiritCardWithSmallEnoughManaValueToHand()
    {
        var s = new Scenario();
        KeepNewCards(s);
        var walker = s.Add(P0, Make("Root Walker", "Creature — Spirit", "{2}{G}{G}", "3/3", "Soulshift 3 (When this creature dies, you may return target Spirit card with mana value 3 or less from your graveyard to your hand.)",
            SacrificeForNothing, "Soulshift"));
        var big = InGraveyard(s, P0, Make("Tall Spirit", "Creature — Spirit", "{3}{G}", "4/4", "", null));
        var small = InGraveyard(s, P0, Make("Small Spirit", "Creature — Spirit", "{2}{G}", "2/2", "", null));
        TargetRequest? request = null;
        s.Attacker.Targets = (view, r) => { request = r; return TestController.FirstAllowed(view, r); };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = ActivateOnce(s, walker);
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(walker).Zone);
        Assert.Equal(Zone.Hand, s.Card(small).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(big).Zone);
        Assert.NotNull(request);
        Assert.DoesNotContain(request!.Legal.SelectMany(l => l), t => t.Card == big);
    }

    private static CardDefinition Harvest() => Make("Grave Reaping", "Instant", "{1}{B}", null,
        "Return target creature card from your graveyard to your hand.\nRecover {1} (When a creature is put into your graveyard from the battlefield, you may pay {1}. If you do, return this card from your graveyard to your hand. Otherwise, exile this card.)",
        """{ "spell": { "targets": [{ "kind": "graveyardCard", "controller": "you", "filter": { "types": ["creature"] } }], "effects": [{ "bounce": "target" }], "text": "Return target creature card from your graveyard to your hand." } }""",
        "Recover");

    [Fact]
    public async Task RecoverReturnsTheCardToHandWhenItsCostIsPaid()
    {
        var s = new Scenario();
        KeepNewCards(s);
        s.Lands(P0, 1);
        var bear = s.Add(P0, Make("Field Beast", "Creature — Beast", "{1}{G}", "2/2", "", SacrificeForNothing));
        var harvest = InGraveyard(s, P0, Harvest());
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = ActivateOnce(s, bear);
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(bear).Zone);
        Assert.Equal(Zone.Hand, s.Card(harvest).Zone);
    }

    [Fact]
    public async Task RecoverExilesTheCardWhenItsCostIsntPaid()
    {
        var s = new Scenario();
        KeepNewCards(s);
        var bear = s.Add(P0, Make("Field Beast", "Creature — Beast", "{1}{G}", "2/2", "", SacrificeForNothing));
        var harvest = InGraveyard(s, P0, Harvest());
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = ActivateOnce(s, bear);
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(harvest).Zone);
    }

    [Fact]
    public async Task RecoverDoesNotTriggerForAnOpponentsCreature()
    {
        var s = new Scenario();
        KeepNewCards(s);
        s.Lands(P1, 1);
        var foe = s.Add(P1, Make("Field Beast", "Creature — Beast", "{1}{G}", "2/2", "", SacrificeForNothing));
        var harvest = InGraveyard(s, P0, Harvest());
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        s.Defender.Act = ActivateOnce(s, foe);
        await s.RunUntilTurn(3);

        Assert.Equal(Zone.Graveyard, s.Card(foe).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(harvest).Zone);
    }

    private const string SaprolingSpell = """{ "spell": { "effects": [{ "tokens": 1, "token": { "name": "Sprout", "types": "Creature — Saproling", "power": 1, "toughness": 1, "colors": ["G"] } }], "text": "Create a 1/1 green Saproling creature token." } }""";

    private static int Sprouts(Scenario s) => s.Game.State.PermanentsControlledBy(P0).Count(c => c.Name == "Sprout");

    [Fact]
    public async Task BuybackPutsTheSpellBackIntoItsOwnersHandAsItResolves()
    {
        var s = new Scenario();
        KeepNewCards(s);
        s.Lands(P0, 4);
        var swarm = s.InHand(P0, Make("Seed Swarm", "Sorcery", "{1}", null, "Buyback {2} (You may pay an additional {2} as you cast this spell. If you do, put this card into your hand as it resolves.)\nCreate a 1/1 green Saproling creature token.",
            SaprolingSpell, "Buyback"));
        s.Attacker.Act = CastEach(s, 2, swarm);
        await s.RunUntilTurn();

        // The first cast paid buyback ({1} + {2}) and came back; the second couldn't afford it and stayed in the graveyard.
        Assert.Equal(2, Sprouts(s));
        Assert.Equal(Zone.Graveyard, s.Card(swarm).Zone);
    }

    [Fact]
    public async Task BuybackIsOptional()
    {
        var s = new Scenario();
        KeepNewCards(s);
        s.Lands(P0, 3);
        var swarm = s.InHand(P0, Make("Seed Swarm", "Sorcery", "{1}", null, "Buyback {2}\nCreate a 1/1 green Saproling creature token.", SaprolingSpell, "Buyback"));
        s.Attacker.YesNo = (_, r) => !r.Prompt.Contains("buyback", StringComparison.OrdinalIgnoreCase);
        s.Attacker.Act = CastEach(s, 1, swarm);
        await s.RunUntilTurn();

        Assert.Equal(1, Sprouts(s));
        Assert.Equal(Zone.Graveyard, s.Card(swarm).Zone);
    }

    [Fact]
    public async Task ABuybackCostThatIsntManaIsPaidAsTheSpellIsCast()
    {
        var s = new Scenario();
        KeepNewCards(s);
        s.Lands(P0, 3);
        var stampede = s.InHand(P0, Make("Sky Herd", "Sorcery", "{1}", null, "Buyback—Sacrifice a land. (You may sacrifice a land in addition to any other costs as you cast this spell. If you do, put this card into your hand as it resolves.)\nCreate a 1/1 green Saproling creature token.",
            """{ "buybackCost": { "sacrifice": { "types": ["land"] } }, "spell": { "effects": [{ "tokens": 1, "token": { "name": "Sprout", "types": "Creature — Saproling", "power": 1, "toughness": 1, "colors": ["G"] } }], "text": "Create a 1/1 green Saproling creature token." } }""",
            "Buyback"));
        s.Attacker.Act = CastEach(s, 1, stampede);
        await s.RunUntilTurn();

        Assert.Equal(1, Sprouts(s));
        Assert.Equal(Zone.Hand, s.Card(stampede).Zone);
        Assert.Equal(2, s.Game.State.PermanentsControlledBy(P0).Count(c => c.Is(CardType.Land)));
    }

    [Fact]
    public void ABuybackCostThatIsntManaNeedsItsScript()
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = "upkeep-recursion-unscripted", ["name"] = "Sky Herd", ["layout"] = "normal", ["mana_cost"] = "{1}", ["type_line"] = "Sorcery",
            ["oracle_text"] = "Buyback—Sacrifice a land.\nCreate a 1/1 green Saproling creature token.", ["keywords"] = new[] { "Buyback" },
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var script = CardScriptParser.Parse(SaprolingSpell);
        Assert.Equal(CardSupport.Unsupported, CardFactory.Create(record, script).Support);
    }

    [Fact]
    public async Task TargetCreatureAttacksThisTurnIfAble()
    {
        var s = new Scenario();
        KeepNewCards(s);
        s.Lands(P0, 1);
        var brute = s.Add(P0, Creature("Test Brute", 2, 2));
        var taunt = s.InHand(P0, Make("Mocking Jeer", "Instant", "{1}", null, "Target creature attacks this turn if able.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "attacksThisTurnIfAble": "target" }], "text": "Target creature attacks this turn if able." } }"""));
        IReadOnlyList<AttackRequirement>? requirements = null;
        s.Attacker.Act = CastEach(s, 1, taunt);
        s.Attacker.Attack = (view, _, _) =>
        {
            requirements = view.AttackRequest!.Requirements;
            return view.AttackRequest!.Complete(Array.Empty<AttackDeclaration>());
        };
        await s.RunUntilTurn();

        Assert.NotNull(requirements);
        Assert.Contains(requirements!, r => r.Attacker == brute && r.Kind == AttackRequirementKind.Attacks);
        Assert.Equal(20 - 2, s.Game.State.GetPlayer(P1).Life);
        Assert.Empty(s.Game.State.AttacksThisTurnIfAble); // it attacked: no requirement is left for a later combat
    }

    private const string Taxing = """{ "abilities": [{ "trigger": "becomesTarget", "effects": [{ "counterTriggeringUnlessPays": "{2}" }], "text": "Whenever this creature becomes the target of a spell or ability an opponent controls, counter that spell or ability unless its controller pays {2}." }] }""";

    private static async Task<(Scenario S, CardId Giant)> OpponentTargetsTheTaxingCreature(int opponentLands)
    {
        var s = new Scenario();
        var giant = s.Add(P0, Make("Rime Giant", "Creature — Giant", "{4}{U}{U}", "6/6",
            "Whenever this creature becomes the target of a spell or ability an opponent controls, counter that spell or ability unless its controller pays {2}.", Taxing));
        s.Lands(P1, opponentLands);
        var bolt = s.InHand(P1, Make("Spark Lance", "Instant", "{1}", null, "This spell deals 7 damage to target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "damage": 7, "to": "target" }], "text": "This spell deals 7 damage to target creature." } }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        s.Defender.Act = CastEach(s, 1, bolt);
        await s.RunUntilTurn(3);
        return (s, giant);
    }

    [Fact]
    public async Task ACreatureThatTaxesTargetingCountersTheSpellWhenItsControllerCantPay()
    {
        var (s, giant) = await OpponentTargetsTheTaxingCreature(opponentLands: 2);
        Assert.Equal(Zone.Battlefield, s.Card(giant).Zone);
    }

    [Fact]
    public async Task ACreatureThatTaxesTargetingLetsThePaidSpellResolve()
    {
        var (s, giant) = await OpponentTargetsTheTaxingCreature(opponentLands: 3);
        Assert.Equal(Zone.Graveyard, s.Card(giant).Zone);
    }

    [Theory]
    [InlineData("mining", CounterKind.Mining)]
    [InlineData("blaze", CounterKind.Blaze)]
    [InlineData("strife", CounterKind.Strife)]
    [InlineData("doom", CounterKind.Doom)]
    [InlineData("training", CounterKind.Training)]
    [InlineData("fade", CounterKind.Fade)]
    public void ScriptsNameTheNewCounterKinds(string name, CounterKind kind)
    {
        var card = Make("Counter Vessel", "Artifact", "{2}", null, "This artifact enters with three counters on it.",
            $$"""{ "entersWithCounters": 3, "entersWithCounterKind": "{{name}}" }""");
        Assert.Equal(kind, card.EntersWithCounterKind);
    }
}
