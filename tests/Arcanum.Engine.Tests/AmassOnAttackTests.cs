// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using System.Text.Json;
using Arcanum.Data.CardData;
using Arcanum.Data.Scripts;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.State;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>"Whenever you attack, amass Goblins 2." (rules 508.3a, 701.47): the trigger makes or grows the Army.</summary>
public class AmassOnAttackTests
{
    private const string RaiderScript = """{ "abilities": [{ "trigger": "youAttack", "effects": [{ "amass": 2, "type": "Goblin" }], "text": "Whenever you attack, amass Goblins 2." }] }""";
    private static int _next;

    private static CardDefinition Scripted(string name, string typeLine, string manaCost, string script, string oracle, string power, string toughness)
    {
        var fields = new Dictionary<string, object?>
        {
            ["oracle_id"] = $"amass-attack-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = manaCost,
            ["type_line"] = typeLine, ["oracle_text"] = oracle, ["power"] = power, ["toughness"] = toughness, ["keywords"] = new[] { "Amass" },
        };
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(fields)))).First();
        var (definition, support) = CardFactory.Create(record, CardScriptParser.Parse(script));
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, CardScriptParser.Parse(script))));
        return definition;
    }

    private static CardDefinition Raider() => Scripted("Test Hill Raider", "Creature — Goblin Soldier", "{2}{R}", RaiderScript,
        "Whenever you attack, amass Goblins 2. (Put two +1/+1 counters on an Army you control. It's also a Goblin. If you don't control an Army, create a 0/0 black Goblin Army creature token first.)", "4", "4");

    [Fact]
    public async Task AttackingMakesAGoblinArmyWithTwoCounters()
    {
        var s = new Scenario();
        var raider = s.Add(P0, Raider());
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Where(a => a == raider).Select(a => new Players.AttackDeclaration(a, defenders[0])).ToList();
        await s.RunUntilTurn();
        var army = s.Game.State.Battlefield.Select(s.Card).SingleOrDefault(c => c.Definition.IsToken && c.Controller == P0);
        Assert.NotNull(army);
        Assert.Contains("Army", army!.Definition.Subtypes);
        Assert.Contains("Goblin", army.Definition.Subtypes);
        Assert.Equal(2, army.CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task AttackingAgainGrowsTheSameArmy()
    {
        var s = new Scenario();
        var raider = s.Add(P0, Raider());
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Where(a => a == raider).Select(a => new Players.AttackDeclaration(a, defenders[0])).ToList();
        await s.RunUntilTurn(4);
        var armies = s.Game.State.Battlefield.Select(s.Card).Where(c => c.Definition.IsToken && c.Controller == P0).ToList();
        var army = Assert.Single(armies);
        Assert.Equal(4, army.CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task AttackingWithAnotherCreatureTriggersItToo()
    {
        var s = new Scenario();
        s.Add(P0, Raider());
        var bear = s.Add(P0, Creature("Test Bear", 2, 2));
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Where(a => a == bear).Select(a => new Players.AttackDeclaration(a, defenders[0])).ToList();
        await s.RunUntilTurn();
        var army = s.Game.State.Battlefield.Select(s.Card).SingleOrDefault(c => c.Definition.IsToken && c.Controller == P0);
        Assert.NotNull(army);
        Assert.Equal(2, army!.CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task AnArmyAlreadyThereGetsTheCountersAndBecomesAGoblin()
    {
        var s = new Scenario();
        var raider = s.Add(P0, Raider());
        var orcs = s.Add(P0, Creature("Orc Army", 0, 0) with { Subtypes = new[] { "Orc", "Army" }, IsToken = true });
        s.Card(orcs).Counters[CounterKind.PlusOnePlusOne] = 1;
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Where(a => a == raider).Select(a => new Players.AttackDeclaration(a, defenders[0])).ToList();
        await s.RunUntilTurn();
        var armies = s.Game.State.Battlefield.Select(s.Card).Where(c => c.Definition.IsToken && c.Controller == P0).ToList();
        var army = Assert.Single(armies);
        Assert.Equal(3, army.CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Contains("Goblin", s.Game.ViewFor(P0).FindCard(army.Id)!.Subtypes);
    }
}
