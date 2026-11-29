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
/// Vocabulary for a Mount with saddle N: the activated ability that taps other creatures of total power N (sorcery speed only,
/// summoning-sick creatures can pay it), the "saddled" condition on an attack trigger, the "becomes saddled" trigger with a
/// first-time-each-turn limit, and a filter for the creature that saddled it this turn.
/// </summary>
public class SaddleTests
{
    private static int _next;

    /// <summary>A card from invented oracle data and a script, built through the card factory like an import.</summary>
    private static CardDefinition Scripted(string name, string typeLine, string manaCost, string script, string oracle = "", string? power = null, string? toughness = null)
    {
        var fields = new Dictionary<string, object?>
        {
            ["oracle_id"] = $"rules-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = manaCost,
            ["type_line"] = typeLine, ["oracle_text"] = oracle,
        };
        if (power is not null) { fields["power"] = power; fields["toughness"] = toughness; }
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(fields)))).First();
        var parsed = CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    /// <summary>A scenario in which the attacker never attacks; each test sets how it acts.</summary>
    private static Scenario Quiet()
    {
        var s = new Scenario();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        return s;
    }

    private const string MountOracle = "Saddle 2";

    // ------------------------------------------------------------------ saddle cost and the saddled condition

    [Fact]
    public async Task ASaddledMountGainsLifeWhenItAttacksAndTheRiderIsTapped()
    {
        var mount = Scripted("Test Mount", "Creature — Mount", "{1}",
            """{ "abilities": [{ "trigger": "attacks", "when": "saddled", "effects": [{ "gainLife": 3 }] }] }""", MountOracle, "3", "3");
        var s = new Scenario();
        var mountId = s.Add(P0, mount);
        s.Lands(P0, 1);
        var rider = s.InHand(P0, Creature("Test Rider", 2, 2));
        bool saddled = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == rider) is { } cast) return cast;
            if (!saddled && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == mountId) is { } saddle)
            {
                saddled = true;
                return saddle;
            }
            return PassPriority.Instance;
        };
        s.Attacker.Choose = (_, request) => request.Options.Select(o => o.Id).ToList();
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Where(a => a == mountId).Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        await s.RunUntilTurn(2);
        Assert.True(s.Card(rider).Tapped); // the summoning-sick rider paid the saddle cost
        Assert.Equal(23, s.Game.State.GetPlayer(P0).Life); // the attack trigger saw the Mount saddled
    }

    [Fact]
    public async Task AMountThatWasNotSaddledDoesNotGainLifeWhenItAttacks()
    {
        var mount = Scripted("Test Mount", "Creature — Mount", "{1}",
            """{ "abilities": [{ "trigger": "attacks", "when": "saddled", "effects": [{ "gainLife": 3 }] }] }""", MountOracle, "3", "3");
        var s = new Scenario();
        var mountId = s.Add(P0, mount);
        var rider = s.Add(P0, Creature("Test Rider", 2, 2));
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Where(a => a == mountId).Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        await s.RunUntilTurn(2);
        Assert.False(s.Card(rider).Tapped); // nothing was tapped to saddle it
        Assert.Equal(20, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task SaddleCannotBePaidWithTotalPowerBelowTheNumber()
    {
        var mount = Scripted("Test Mount", "Creature — Mount", "{1}", "{}", MountOracle, "3", "3");
        var s = Quiet();
        var mountId = s.Add(P0, mount);
        s.Add(P0, Creature("Test Pawn", 1, 1));
        bool checkedAbility = false, offered = false;
        s.Attacker.Act = (_, legal) =>
        {
            checkedAbility = true;
            offered |= legal.OfType<ActivateAbility>().Any(a => a.Source == mountId);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);
        Assert.True(checkedAbility);
        Assert.False(offered); // the only other creature has power 1, less than 2
    }

    [Fact]
    public async Task SaddleIsOnlyOfferedAsASorcerySpeedAbilityOnYourOwnTurn()
    {
        var mount = Scripted("Test Mount", "Creature — Mount", "{1}", "{}", MountOracle, "3", "3");
        var s = Quiet();
        var mountId = s.Add(P0, mount);
        s.Add(P0, Creature("Test Rider", 2, 2));
        bool ownTurnOffered = false, opponentsTurnChecked = false, opponentsTurnOffered = false;
        s.Attacker.Act = (_, legal) =>
        {
            bool offered = legal.OfType<ActivateAbility>().Any(a => a.Source == mountId);
            if (s.Game.State.TurnNumber == 1) ownTurnOffered |= offered;
            if (s.Game.State.TurnNumber == 2)
            {
                opponentsTurnChecked = true;
                opponentsTurnOffered |= offered;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3); // through the opponent's turn 2
        Assert.True(ownTurnOffered); // the same board offers it on the controller's own turn
        Assert.True(opponentsTurnChecked);
        Assert.False(opponentsTurnOffered); // not during the opponent's turn
    }

    [Fact]
    public async Task SaddledEndsInTheCleanupStep()
    {
        var mount = Scripted("Test Mount", "Creature — Mount", "{1}", "{}", MountOracle, "3", "3");
        var s = Quiet();
        var mountId = s.Add(P0, mount);
        s.Add(P0, Creature("Test Rider", 2, 2));
        bool activated = false, saddledAfterActivation = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Saddled.Any(x => x.Mount == mountId)) saddledAfterActivation = true;
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == mountId) is { } saddle)
            {
                activated = true;
                return saddle;
            }
            return PassPriority.Instance;
        };
        s.Attacker.Choose = (_, request) => request.Options.Select(o => o.Id).ToList();
        await s.RunUntilTurn(2);
        Assert.True(saddledAfterActivation);
        Assert.DoesNotContain(s.Game.State.Saddled, x => x.Mount == mountId); // until end of turn
    }

    // ------------------------------------------------------------------ becomes saddled, first time each turn

    [Fact]
    public async Task BecomesSaddledWithNthOneResolvesOnlyTheFirstTimeEachTurn()
    {
        var mount = Scripted("Test Mount", "Creature — Mount", "{1}",
            """{ "abilities": [{ "trigger": "becomesSaddled", "nth": 1, "effects": [{ "gainLife": 1 }] }] }""", MountOracle, "3", "3");
        var s = Quiet();
        var mountId = s.Add(P0, mount);
        s.Add(P0, Creature("Test Rider", 2, 2));
        s.Add(P0, Creature("Test Second Rider", 2, 2));
        int saddles = 0;
        s.Attacker.Act = (_, legal) =>
        {
            if (saddles < 2 && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == mountId) is { } saddle)
            {
                saddles++;
                return saddle;
            }
            return PassPriority.Instance;
        };
        s.Attacker.Choose = (_, request) => request.Options.Take(1).Select(o => o.Id).ToList(); // one rider per activation
        await s.RunUntilTurn(2);
        Assert.Equal(2, saddles); // both activations were made
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life); // the trigger resolved once
    }

    // ------------------------------------------------------------------ filter: the creature that saddled it this turn

    [Fact]
    public async Task ACounterFromASaddledTriggerGoesOnlyOnTheCreatureThatSaddledIt()
    {
        var mount = Scripted("Test Mount", "Creature — Mount", "{1}",
            """{ "abilities": [{ "trigger": "attacks", "when": "saddled", "targets": [{ "kind": "creature", "controller": "you", "filter": { "saddledSourceThisTurn": true } }], "effects": [{ "counters": 1, "kind": "+1/+1", "what": "target" }] }] }""",
            MountOracle, "3", "3");
        var s = Quiet();
        var mountId = s.Add(P0, mount);
        var bystander = s.Add(P0, Creature("Test Bystander", 2, 2));
        var rider = s.Add(P0, Creature("Test Rider", 2, 2));
        bool activated = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == mountId) is { } saddle)
            {
                activated = true;
                return saddle;
            }
            return PassPriority.Instance;
        };
        s.Attacker.Choose = (_, request) => request.Options.Where(o => o.Id == rider).Select(o => o.Id).ToList(); // only the rider pays
        List<CardId> legalTargets = new();
        s.Attacker.Targets = (view, request) =>
        {
            legalTargets = request.LegalAt(0).Where(t => t.Card is not null).Select(t => t.Card!.Value).ToList();
            return TestController.FirstAllowed(view, request);
        };
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Where(a => a == mountId).Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        await s.RunUntilTurn(2);
        Assert.Contains(rider, legalTargets);
        Assert.DoesNotContain(bystander, legalTargets); // did not saddle it this turn
        Assert.DoesNotContain(mountId, legalTargets); // the Mount is not a creature that saddled it
        Assert.Equal(1, s.Card(rider).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(0, s.Card(bystander).CounterCount(CounterKind.PlusOnePlusOne));
    }
}
