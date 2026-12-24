// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>Battles (rule 310): defense, their protector, attacks on them, and defeated Sieges; cards cast transformed with disturb.</summary>
public class BattleTests
{
    private static CardDefinition Siege(int defense, CardDefinition? back = null) => new()
    {
        Name = "Border Siege", ManaCost = ManaCost.Parse("{2}"), Types = CardType.Battle, Subtypes = new[] { "Siege" }, Defense = defense,
        BackFace = back ?? new CardDefinition { Name = "Border Watch", Types = CardType.Creature, Subtypes = new[] { "Soldier" }, Power = 3, Toughness = 3 },
    };

    private static CardId SetupSiege(Scenario s, int defense, PlayerId controller, PlayerId protector)
    {
        var siege = s.Game.SetupPermanent(controller, Siege(defense));
        s.Card(siege).Counters[CounterKind.Defense] = defense;
        s.Card(siege).Protector = protector;
        return siege;
    }

    private static CardDefinition Bolt(TargetKind kind = TargetKind.Any) => new()
    {
        Name = "Spark", ManaCost = ManaCost.Zero, Types = CardType.Instant,
        Spell = new SpellAbility { Targets = new[] { new TargetSpec(kind) }, Effects = new Effect[] { new DealDamage(3, Subject.TargetAt(0)) } },
    };

    [Fact]
    public async Task ASiegeEntersWithItsDefenseProtectedByAnOpponent()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var siege = s.InHand(P0, Siege(5));
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().Cast<PlayerAction>().FirstOrDefault() ?? PassPriority.Instance;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.Equal(Zone.Battlefield, s.Card(siege).Zone);
        Assert.Equal(5, s.Card(siege).CounterCount(CounterKind.Defense));
        Assert.Equal(P1, s.Card(siege).Protector);
    }

    [Fact]
    public async Task ItsControllerAttacksItAndCastsItsBackFaceWhenDefeated()
    {
        var s = new Scenario();
        var siege = SetupSiege(s, 4, P0, P1);
        s.Add(P0, Creature("Brute", 4, 4));
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0], siege)).ToList();
        s.Attacker.YesNo = (_, _) => true;
        await s.RunUntilTurn();
        Assert.Equal(20, s.Game.State.GetPlayer(P1).Life);
        Assert.Equal(Zone.Battlefield, s.Card(siege).Zone);
        Assert.Equal("Border Watch", s.Card(siege).Name);
        Assert.Contains(s.Game.Log.OfType<SpellCast>(), c => c.Card == siege);
    }

    [Fact]
    public async Task ADefeatedSiegeStaysInExileWhenItIsNotCast()
    {
        var s = new Scenario();
        var siege = SetupSiege(s, 3, P0, P1);
        s.Add(P0, Creature("Brute", 4, 4));
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0], siege)).ToList();
        s.Attacker.YesNo = (_, _) => false;
        await s.RunUntilTurn();
        Assert.Equal(Zone.Exile, s.Card(siege).Zone);
        Assert.Equal("Border Siege", s.Card(siege).Name);
    }

    [Fact]
    public async Task TheProtectorCanBlockForItAndItKeepsTheRestOfItsDefense()
    {
        var s = new Scenario();
        var siege = SetupSiege(s, 5, P0, P1);
        s.Add(P0, Creature("Brute", 4, 4));
        s.Add(P0, Creature("Recruit", 2, 2));
        var wall = s.Add(P1, Creature("Wall", 0, 8));
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0], siege)).ToList();
        s.Defender.Block = (_, _, attackers) => new[] { new BlockDeclaration(wall, attackers.First(a => s.Card(a).Name == "Brute")) };
        await s.RunUntilTurn();
        Assert.Equal(3, s.Card(siege).CounterCount(CounterKind.Defense)); // only the 2 of the unblocked one
        Assert.Equal(Zone.Battlefield, s.Card(siege).Zone);
    }

    [Fact]
    public async Task ItsProtectorCannotAttackIt()
    {
        var s = new Scenario();
        var siege = SetupSiege(s, 5, P1, P0); // P0 protects it: only the others can attack it
        s.Add(P0, Creature("Brute", 4, 4));
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0], siege)).ToList();
        await Assert.ThrowsAnyAsync<Exception>(() => s.RunUntilTurn());
    }

    [Fact]
    public async Task DamageToAnyTargetRemovesDefenseButNotDamageToACreature()
    {
        var s = new Scenario();
        var siege = SetupSiege(s, 5, P0, P1);
        s.InHand(P0, Bolt());
        s.InHand(P0, Bolt(TargetKind.CreatureOrPlaneswalker));
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().Cast<PlayerAction>().FirstOrDefault() ?? PassPriority.Instance;
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == siege) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.Equal(2, s.Card(siege).CounterCount(CounterKind.Defense));
        Assert.Single(s.Game.Log.OfType<SpellCast>()); // the other one had no legal target
    }

    [Fact]
    public async Task ACreatureThatCannotAttackAPlayerMayAttackTheBattleTheyProtect()
    {
        var s = new Scenario();
        var siege = SetupSiege(s, 9, P0, P1);
        var brute = s.Add(P0, Creature("Brute", 4, 4));
        s.Add(P1, new CardDefinition { Name = "Toll Gate", ManaCost = ManaCost.Zero, Types = CardType.Enchantment, AttackTax = ManaCost.Parse("{2}") });
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0], siege)).ToList();
        await s.RunUntilTurn();
        Assert.True(s.Card(brute).Tapped);
        Assert.Equal(5, s.Card(siege).CounterCount(CounterKind.Defense)); // no tax: the player isn't being attacked
    }

    [Fact]
    public async Task ABattleNobodyProtectsGetsAProtector()
    {
        var s = new Scenario();
        var siege = s.Game.SetupPermanent(P0, Siege(2));
        s.Card(siege).Counters[CounterKind.Defense] = 2;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.Equal(P1, s.Card(siege).Protector);
    }

    private static CardDefinition Ghost() => Creature("Lantern Boy", 1, 1) with
    {
        ManaCost = ManaCost.Parse("{4}"),
        BackFace = Creature("Lantern Ghost", 2, 2) with { Disturb = ManaCost.Parse("{2}"), ThisExiledInsteadOfGraveyard = true },
    };

    private static CardId InGraveyard(Scenario s, CardDefinition definition)
    {
        var id = s.InHand(P0, definition);
        s.Game.State.GetPlayer(P0).Hand.Remove(id);
        s.Game.State.GetPlayer(P0).Graveyard.Add(id);
        s.Card(id).Zone = Zone.Graveyard;
        return id;
    }

    [Fact]
    public async Task DisturbCastsTheCardFromTheGraveyardTransformed()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var ghost = InGraveyard(s, Ghost());
        var offered = new List<CastSpell>();
        s.Attacker.Act = (_, legal) =>
        {
            offered.AddRange(legal.OfType<CastSpell>());
            return legal.OfType<CastSpell>().Cast<PlayerAction>().FirstOrDefault() ?? PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.All(offered, c => Assert.True(c.Back));
        Assert.Equal(Zone.Battlefield, s.Card(ghost).Zone);
        Assert.Equal("Lantern Ghost", s.Card(ghost).Name);
        Assert.Equal(4, s.Card(ghost).ManaValue); // the front face's (rule 202.3b)
    }

    [Fact]
    public async Task ItsBackFaceIsExiledInsteadOfDying()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var ghost = InGraveyard(s, Ghost());
        s.InHand(P0, Bolt());
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().Where(c => c.Card == ghost || s.Card(ghost).Zone == Zone.Battlefield).Cast<PlayerAction>().FirstOrDefault() ?? PassPriority.Instance;
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).FirstOrDefault(t => t.Card == ghost) is { Card: not null } it ? it : request.LegalAt(0).First() };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.Equal(Zone.Exile, s.Card(ghost).Zone);
    }
}
