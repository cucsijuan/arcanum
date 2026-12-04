// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using System.Text.Json;
using Arcanum.Cards;
using Arcanum.Data.CardData;
using Arcanum.Data.Scripts;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>Ward whose cost is a sacrifice (rule 702.21): paid, the spell resolves; one permanent is sacrificed.</summary>
public class WardSacrificeTests
{
    private const string LordScript = """{ "wardCost": { "sacrifice": { "types": ["artifact", "creature"], "supertype": "legendary" } }, "abilities": [] }""";

    private const string Vanilla = """{ "abilities": [] }""";
    private static int _next;

    private static CardDefinition Scripted(string name, string typeLine, string manaCost, string script, string oracle = "", string? power = null, string? toughness = null)
    {
        var fields = new Dictionary<string, object?>
        {
            ["oracle_id"] = $"wardsac-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = manaCost,
            ["type_line"] = typeLine, ["oracle_text"] = oracle,
        };
        if (power is not null) { fields["power"] = power; fields["toughness"] = toughness; }
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(fields)))).First();
        var (definition, support) = CardFactory.Create(record, CardScriptParser.Parse(script));
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, CardScriptParser.Parse(script))));
        return definition;
    }

    [Fact]
    public async Task PayingASacrificeWardLetsTheDestroySpellResolve()
    {
        var s = new Scenario();
        var lord = s.Add(P0, Scripted("Test Overlord", "Legendary Creature — Avatar", "{3}{B}{B}", LordScript, "Ward—Sacrifice a legendary artifact or legendary creature.", "7", "6"));
        var hero = s.Add(P1, Scripted("Test Hero", "Legendary Creature — Human", "{1}", Vanilla, "", "2", "2"));
        var other = s.Add(P1, Scripted("Test Hero Two", "Legendary Creature — Elf", "{1}", Vanilla, "", "2", "2"));
        s.Lands(P1, 2);
        var kill = s.InHand(P1, Scripted("Test Doom", "Instant", "{1}", """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }] } }""", "Destroy target creature."));
        int asked = 0;
        s.Defender.Targets = (_, request) => new[] { Abilities.Target.Of(lord) };
        s.Defender.Choose = (_, request) => { asked++; return request.Options.Where(c => c.Id == hero).Select(c => c.Id).ToList(); };
        s.Defender.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == kill) is { } cast ? cast : PassPriority.Instance;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.Equal(Zone.Graveyard, s.Card(hero).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(other).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(lord).Zone);
    }

    [Fact]
    public void TheWardWarningNamesTheSacrificeItAsks()
    {
        var s = new Scenario();
        var lord = s.Add(P0, Scripted("Test Overlord", "Legendary Creature — Avatar", "{3}{B}{B}", LordScript, "Ward—Sacrifice a legendary artifact or legendary creature.", "7", "6"));
        Assert.Equal(new[] { "sacrifice a legendary artifact or legendary creature" }, s.Game.ViewFor(P1).FindCard(lord)!.Wards);
    }
}
