// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using System.Text.Json;
using Arcanum.Cards;
using Arcanum.Data.CardData;
using Arcanum.Data.Scripts;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>Energy counters ({E}: got, paid as a cost, paid as "one or more", paid instead of a mana cost) and speed (start your engines!, max speed).</summary>
public class EnergyAndSpeedTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string script, string cost = "", string? pt = null, string text = "", params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"drift-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords,
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    private static CardDefinition Racer(string name = "Track Racer") =>
        Make(name, "Creature — Human", "{}", "{1}{R}", "2/2", "Start your engines!", "Start your engines!");

    [Fact]
    public async Task StartYourEnginesGivesSpeedOneAndOpponentsLosingLifeRaisesItOnceEachTurn()
    {
        var s = new Scenario();
        s.Add(P0, Racer());
        s.Add(P0, Scenario.Creature("Second Runner", 2, 2));
        await s.RunUntilTurn();
        var me = s.Game.State.GetPlayer(P0);
        // Speed 1 from 704.5z, then +1 for the combat damage; the two attackers' damage is one increase (once each turn).
        Assert.Equal(2, me.Speed);
        Assert.Equal(0, s.Game.State.GetPlayer(P1).Speed);

        await s.RunUntilTurn(4);
        Assert.Equal(3, me.Speed);
    }

    [Fact]
    public async Task SpeedDoesNotRiseDuringAnOpponentsTurnAndNeverPassesFour()
    {
        var s = new Scenario();
        s.Add(P0, Racer());
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Game.State.GetPlayer(P0).Speed = 4;
        await s.RunUntilTurn(3);
        Assert.Equal(4, s.Game.State.GetPlayer(P0).Speed);
    }

    private const string MaxSpeedFlyerScript = """
        { "abilities": [{ "static": { "affects": "self", "keywords": ["Flying"] }, "maxSpeed": true, "text": "Max speed — This creature has flying." }] }
        """;

    [Fact]
    public async Task AMaxSpeedAbilityExistsOnlyAtSpeedFour()
    {
        var s = new Scenario();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        var flyer = s.Add(P0, Make("Sky Racer", "Creature — Human", MaxSpeedFlyerScript, "{1}{U}", "1/1", "Start your engines!", "Start your engines!"));
        await s.RunUntilTurn();
        Assert.Equal(1, s.Game.State.GetPlayer(P0).Speed);
        Assert.False(s.Card(flyer).Has(Keyword.Flying));

        var t = new Scenario();
        t.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        var fast = t.Add(P0, Make("Sky Racer", "Creature — Human", MaxSpeedFlyerScript, "{1}{U}", "1/1", "Start your engines!", "Start your engines!"));
        t.Game.State.GetPlayer(P0).Speed = 4;
        await t.RunUntilTurn();
        Assert.True(t.Card(fast).Has(Keyword.Flying));
    }

    private const string ChargerScript = """
        { "abilities": [{ "trigger": "enters", "effects": [{ "getEnergy": 3 },
            { "mayPayX": "Pay one or more {E}?", "energy": true, "effects": [{ "counters": "X", "what": "self" }] }] }] }
        """;

    [Fact]
    public async Task EnergyIsGotAndPaidOneOrMoreAtATime()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var charger = s.InHand(P0, Make("Coil Charger", "Creature — Construct", ChargerScript, "{2}", "1/1"));
        s.Attacker.Number = (_, req) => 2;
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == charger) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(1, s.Game.State.GetPlayer(P0).Energy);
        Assert.Equal(2, s.Card(charger).CounterCount(Abilities.CounterKind.PlusOnePlusOne));
    }

    private const string EnergyCostScript = """
        { "abilities": [{ "cost": "{T}, energy:2", "effects": [{ "draw": 1 }], "text": "{T}, Pay {E}{E}: Draw a card." }] }
        """;

    [Fact]
    public async Task AnEnergyCostNeedsEnoughEnergy()
    {
        var s = new Scenario();
        var engine = s.Add(P0, Make("Coil Engine", "Artifact", EnergyCostScript, "{2}"));
        s.Game.State.GetPlayer(P0).Energy = 1;
        bool offered = false;
        s.Attacker.Act = (_, legal) => { offered |= legal.OfType<ActivateAbility>().Any(a => a.Source == engine); return PassPriority.Instance; };
        await s.RunUntilTurn();
        Assert.False(offered);

        var t = new Scenario();
        var engine2 = t.Add(P0, Make("Coil Engine", "Artifact", EnergyCostScript, "{2}"));
        t.Game.State.GetPlayer(P0).Energy = 3;
        t.Attacker.Act = (_, legal) => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == engine2) is { } act ? act : PassPriority.Instance;
        int hand = 0;
        t.Game.EventRaised += e => { if (e is Events.CardDrawn d && d.Player == P0) hand++; };
        await t.RunUntilTurn();
        Assert.Equal(1, t.Game.State.GetPlayer(P0).Energy);
        Assert.True(t.Card(engine2).Tapped);
    }

    [Fact]
    public async Task PermanentSpellsCanBeCastForEnergyInsteadOfTheirManaCost()
    {
        var s = new Scenario();
        s.Add(P0, Make("Grove Speaker", "Creature — Elf", """{ "permanentSpellsForEnergy": 8 }""", "{3}{G}", "3/3"));
        s.Game.State.GetPlayer(P0).Energy = 9;
        var giant = s.InHand(P0, Scenario.Creature("Hill Giant", 3, 3) with { ManaCost = Mana.ManaCost.Parse("{5}{G}") });
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == giant) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(giant).Zone);
        Assert.Equal(1, s.Game.State.GetPlayer(P0).Energy);
    }

    [Fact]
    public async Task ProliferateGivesAPlayerAnotherEnergyCounter()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var spark = s.InHand(P0, Make("Spark Feed", "Instant", """{ "spell": { "effects": [{ "proliferate": true }] } }""", "{R}"));
        s.Game.State.GetPlayer(P0).Energy = 2;
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spark) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(3, s.Game.State.GetPlayer(P0).Energy);
    }
}
