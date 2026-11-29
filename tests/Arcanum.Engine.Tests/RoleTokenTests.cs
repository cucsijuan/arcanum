// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Scripts;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>The Role tokens the rules define by name (rule 111.10), created from a script with just their name.</summary>
public class RoleTokenTests
{
    private static Scenario Casting()
    {
        var s = new Scenario();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().Cast<PlayerAction>().FirstOrDefault() ?? PassPriority.Instance;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        return s;
    }

    private static CardDefinition RoleSpell(string role) => new()
    {
        Name = "Fable Gift", ManaCost = ManaCost.Parse("{1}"), Types = CardType.Sorcery,
        Spell = CardScriptParser.Parse($$"""
            { "spell": { "targets": ["creature"], "effects": [ { "tokens": 1, "token": "{{role}}", "attachTo": "target" } ] } }
            """).Spell,
    };

    private static Card RoleOn(Scenario s, CardId creature) =>
        s.Game.State.Battlefield.Select(s.Card).Single(c => c.AttachedTo == creature && c.HasSubtype("Role"));

    [Theory]
    [InlineData("Monster Role", 3, 3, Keyword.Trample)]
    [InlineData("Royal Role", 3, 3, null)]
    [InlineData("Sorcerer Role", 3, 3, null)]
    [InlineData("Wicked Role", 3, 3, null)]
    [InlineData("Young Hero Role", 2, 2, null)]
    [InlineData("Cursed Role", 1, 1, null)]
    public async Task ARoleIsAColorlessAuraTokenAttachedToTheCreature(string role, int power, int toughness, Keyword? keyword)
    {
        var s = Casting();
        s.Lands(P0, 1);
        var bear = s.Add(P0, Creature("Bear", 2, 2));
        s.InHand(P0, RoleSpell(role));
        await s.RunUntilTurn();
        var token = RoleOn(s, bear);
        Assert.Equal(role, token.Name);
        Assert.True(token.Definition.IsToken);
        Assert.Empty(token.Definition.Colors);
        Assert.StartsWith("Enchant creature\n", token.Definition.OracleText);
        Assert.Equal(power, s.Card(bear).Power);
        Assert.Equal(toughness, s.Card(bear).Toughness);
        if (keyword is { } k) Assert.True(s.Card(bear).Has(k));
    }

    [Fact]
    public async Task AVirtuousRoleCountsItselfAmongTheEnchantments()
    {
        var s = Casting();
        s.Lands(P0, 1);
        var bear = s.Add(P0, Creature("Bear", 2, 2));
        s.Add(P0, new CardDefinition { Name = "Glade Shrine", Types = CardType.Enchantment });
        s.InHand(P0, RoleSpell("Virtuous Role"));
        await s.RunUntilTurn();
        Assert.Equal(4, s.Card(bear).Power); // two enchantments: the shrine and the Role
    }

    [Fact]
    public async Task AWickedRolePutIntoAGraveyardDrainsEachOpponent()
    {
        var s = Casting();
        s.Lands(P0, 2);
        var bear = s.Add(P0, Creature("Bear", 2, 2));
        s.InHand(P0, RoleSpell("Wicked Role"));
        s.InHand(P0, new CardDefinition
        {
            Name = "Kill", ManaCost = ManaCost.Parse("{1}"), Types = CardType.Sorcery,
            Spell = new SpellAbility { Targets = new[] { new TargetSpec(TargetKind.Creature) }, Effects = new Effect[] { new Destroy(Subject.TargetAt(0)) } },
        });
        int life = s.Game.State.GetPlayer(P1).Life;
        await s.RunUntilTurn();
        Assert.Equal(Zone.Graveyard, s.Card(bear).Zone);
        Assert.Equal(life - 1, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public void UnknownTokenNamesAreStillRejected()
    {
        Assert.ThrowsAny<Exception>(() => CardScriptParser.Parse("""{ "spell": { "effects": [ { "tokens": 1, "token": "Hero Role" } ] } }"""));
    }

    [Fact]
    public async Task AttachToEachMakesARoleForEveryCreature()
    {
        var s = Casting();
        s.Lands(P0, 1);
        var a = s.Add(P1, Creature("Bear", 2, 2));
        var b = s.Add(P1, Creature("Wolf", 3, 3));
        s.Add(P0, Creature("Own Bear", 2, 2));
        s.InHand(P0, new CardDefinition
        {
            Name = "Hex Rain", ManaCost = ManaCost.Parse("{1}"), Types = CardType.Sorcery,
            Spell = CardScriptParser.Parse("""
                { "spell": { "effects": [ { "tokens": 1, "token": "Cursed Role", "attachTo": { "each": { "types": ["creature"], "controller": "opponent" } }, "attachToEach": true } ] } }
                """).Spell,
        });
        await s.RunUntilTurn();
        Assert.Equal(1, s.Card(a).Power);
        Assert.Equal(1, s.Card(b).Power);
        Assert.Equal(2, s.Game.State.Battlefield.Count(id => s.Card(id).HasSubtype("Role")));
    }

    [Fact]
    public async Task ARoleWithNothingToEnchantIsNotCreated()
    {
        var s = Casting();
        s.Lands(P0, 1);
        s.InHand(P0, new CardDefinition
        {
            Name = "Empty Gift", ManaCost = ManaCost.Parse("{1}"), Types = CardType.Sorcery,
            Spell = CardScriptParser.Parse("""
                { "spell": { "effects": [ { "tokens": 1, "token": "Wicked Role", "attachTo": { "each": { "types": ["creature"] } } } ] } }
                """).Spell,
        });
        int life = s.Game.State.GetPlayer(P1).Life;
        await s.RunUntilTurn();
        Assert.Equal(life, s.Game.State.GetPlayer(P1).Life); // no token went to a graveyard
        Assert.Single(s.Game.State.Players.SelectMany(p => p.Graveyard)); // just the spell
    }
}
