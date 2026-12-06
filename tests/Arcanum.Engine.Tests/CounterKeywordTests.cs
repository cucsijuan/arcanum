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
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>Reinforce, scavenge, outlast and bushido, derived from their keyword lines.</summary>
public class CounterKeywordTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string cost, string? pt, string text, params string[] keywords) =>
        MakeScripted(name, typeLine, cost, pt, text, null, keywords);

    private static CardDefinition MakeScripted(string name, string typeLine, string cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"counter-keyword-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

    private static Func<GameView, IReadOnlyList<PlayerAction>, PlayerAction> ActivateEach(params CardId[] sources) => (_, legal) =>
        sources.Select(src => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == src)).FirstOrDefault(a => a is not null) is { } act
            ? act : PassPriority.Instance;

    private static int PlusOnes(Scenario s, CardId id) => s.Card(id).CounterCount(CounterKind.PlusOnePlusOne);

    [Fact]
    public async Task ReinforceDiscardsTheCardToPutCountersOnTargetCreature()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var bear = s.Add(P0, Creature("Field Bear", 2, 2));
        var krushok = s.InHand(P0, Make("Hide Beast", "Creature — Beast", "{3}{R}", "4/4", "Reinforce 2—{1}{R} ({1}{R}, Discard this card: Put two +1/+1 counters on target creature.)", "Reinforce"));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = ActivateEach(krushok);
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(krushok).Zone);
        Assert.Equal(2, PlusOnes(s, bear));
    }

    [Fact]
    public async Task ReinforceXPutsXCounters()
    {
        var s = new Scenario();
        s.Lands(P0, 5);
        var bear = s.Add(P0, Creature("Field Bear", 2, 2));
        var hydra = s.InHand(P0, Make("Run Hydra", "Creature — Hydra", "{X}{R}", "0/0", "Reinforce X—{X}{R}{R} ({X}{R}{R}, Discard this card: Put X +1/+1 counters on target creature.)", "Reinforce"));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = ActivateEach(hydra);
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(hydra).Zone);
        Assert.Equal(3, PlusOnes(s, bear));
    }

    [Fact]
    public async Task ScavengeExilesTheCardForCountersEqualToItsPower()
    {
        var s = new Scenario();
        s.Lands(P0, 3);
        var bear = s.Add(P0, Creature("Field Bear", 2, 2));
        var dead = InGraveyard(s, P0, Make("Grave Beast", "Creature — Beast", "{3}{R}", "4/3", "Scavenge {2}{R} ({2}{R}, Exile this card from your graveyard: Put a number of +1/+1 counters equal to this card's power on target creature. Scavenge only as a sorcery.)", "Scavenge"));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = ActivateEach(dead);
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(dead).Zone);
        Assert.Equal(4, PlusOnes(s, bear));
    }

    [Fact]
    public async Task ScavengeUsesThePowerTheCardHasInTheGraveyardNotWhatItHadOnTheBattlefield()
    {
        var s = new Scenario();
        s.Lands(P0, 3);
        var bear = s.Add(P0, Creature("Field Bear", 2, 2));
        // Its own "Sacrifice this creature" ability puts it into the graveyard with its counters remembered on the battlefield.
        var beast = s.Add(P0, MakeScripted("Grave Beast", "Creature — Beast", "{3}{R}", "4/3", "Scavenge {2}{R}",
            """{ "abilities": [{ "cost": "sacrifice", "effects": [], "text": "Sacrifice this creature: Nothing happens." }] }""", "Scavenge"));
        s.Card(beast).Counters[CounterKind.PlusOnePlusOne] = 3;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = ActivateEach(beast);
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(beast).Zone);
        Assert.Equal(4, PlusOnes(s, bear));
    }

    [Fact]
    public async Task ScavengeIsSorcerySpeedOnly()
    {
        var s = new Scenario();
        s.Lands(P0, 3);
        s.Add(P0, Creature("Field Bear", 2, 2));
        var dead = InGraveyard(s, P0, Make("Grave Beast", "Creature — Beast", "{3}{R}", "4/3", "Scavenge {2}{R}", "Scavenge"));
        bool offeredDuringCombat = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) =>
        {
            if (s.Game.State.Stack.Count > 0 && legal.OfType<ActivateAbility>().Any(a => a.Source == dead)) offeredDuringCombat = true;
            return PassPriority.Instance;
        };
        s.InHand(P0, Creature("Spare Bear", 2, 2));
        await s.RunUntilTurn();
        Assert.False(offeredDuringCombat);
        Assert.Equal(Zone.Graveyard, s.Card(dead).Zone);
    }

    [Fact]
    public async Task OutlastTapsTheCreatureForACounterAsASorcery()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var acolyte = s.Add(P0, Make("Arc Acolyte", "Creature — Human Cleric", "{1}{R}", "1/1", "Outlast {R} ({R}, {T}: Put a +1/+1 counter on this creature. Outlast only as a sorcery.)", "Outlast"));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = ActivateEach(acolyte);
        await s.RunUntilTurn();

        Assert.Equal(1, PlusOnes(s, acolyte));
        Assert.True(s.Card(acolyte).Tapped);
    }

    [Fact]
    public async Task BushidoPumpsWhenItBecomesBlocked()
    {
        var s = new Scenario();
        var samurai = s.Add(P0, Make("Jade Samurai", "Creature — Frog Samurai", "{1}{G}", "2/2", "Bushido 2 (Whenever this creature blocks or becomes blocked, it gets +2/+2 until end of turn.)", "Bushido"));
        var wall = s.Add(P1, Creature("Stone Wall", 0, 3));
        s.Defender.Block = (_, attackers, blockers) => new[] { new BlockDeclaration(wall, samurai) };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(wall).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(samurai).Zone);
    }

    [Fact]
    public async Task BushidoPumpsWhenItBlocks()
    {
        var s = new Scenario();
        var raider = s.Add(P0, Creature("Raider", 3, 3));
        var samurai = s.Add(P1, Make("Jade Samurai", "Creature — Frog Samurai", "{1}{G}", "2/2", "Bushido 2", "Bushido"));
        s.Defender.Block = (_, attackers, blockers) => new[] { new BlockDeclaration(samurai, raider) };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(samurai).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(raider).Zone);
    }

    [Fact]
    public async Task ArtifactLandcyclingFindsALandThatIsAlsoAnArtifact()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var companion = s.InHand(P0, Make("Trail Companion", "Artifact Creature — Salamander", "{7}", "4/4",
            "Artifact landcycling {2} ({2}, Discard this card: Search your library for an artifact land card, reveal it, put it into your hand, then shuffle.)",
            "Landcycling", "Typecycling", "Cycling"));
        var plainLand = s.Game.SetupInLibrary(P0, GenericCards.Forest);
        var vault = s.Game.SetupInLibrary(P0, new CardDefinition { Name = "Ore Vault", Types = CardType.Artifact | CardType.Land });
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = ActivateEach(companion);
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(companion).Zone);
        Assert.Equal(Zone.Hand, s.Card(vault).Zone);
        Assert.Equal(Zone.Library, s.Card(plainLand).Zone);
    }
}
