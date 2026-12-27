// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Diagnostics;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.Rules;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>What could go on (almost) forever: loops of mandatory abilities, and choices with too many combinations to try.</summary>
public class EndlessSituationsTests
{
    private static CardDefinition Enchantment(string name, TriggerEvent trigger, params Effect[] effects) => new()
    {
        Name = name, Types = CardType.Enchantment,
        Abilities = new AbilityDefinition[] { new TriggeredAbility { Trigger = trigger, Text = name, Effects = effects } },
    };

    /// <summary>Player 0 casts "you gain 1 life" with these enchantments in play.</summary>
    private static async Task<Scenario> GainLifeWith(Action<Scenario>? change, params CardDefinition[] enchantments)
    {
        var s = new Scenario();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().Cast<PlayerAction>().FirstOrDefault() ?? PassPriority.Instance;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Lands(P0, 1);
        foreach (var enchantment in enchantments) s.Add(P0, enchantment);
        s.InHand(P0, new CardDefinition
        {
            Name = "Mend", ManaCost = ManaCost.Parse("{R}"), Types = CardType.Sorcery, Spell = new SpellAbility { Effects = new Effect[] { new GainLife(1, Subject.You) } },
        });
        change?.Invoke(s);
        await s.RunUntilTurn();
        return s;
    }

    [Fact]
    public async Task AMandatoryLoopThatNothingEndsIsADraw()
    {
        var s = await GainLifeWith(null, Enchantment("Echo", TriggerEvent.YouGainLife, new GainLife(1, Subject.You)));
        Assert.True(s.Game.State.IsGameOver);
        Assert.Null(s.Game.State.Winner);
        Assert.InRange(s.Game.State.GetPlayer(P0).Life, 40, 60);
        Assert.Contains(s.Game.Log, e => e is GameEnded { Winner: null });
    }

    [Fact]
    public async Task ALoopOfSeveralAbilitiesIsADrawToo()
    {
        var two = await GainLifeWith(null,
            Enchantment("Spark", TriggerEvent.YouGainLife, new GetEnergy(1)),
            Enchantment("Return", TriggerEvent.YouGetEnergy, new GainLife(1, Subject.You)));
        Assert.True(two.Game.State.IsGameOver);
        Assert.Null(two.Game.State.Winner);

        var three = await GainLifeWith(null,
            Enchantment("Spark", TriggerEvent.YouGainLife, new GetEnergy(1)),
            Enchantment("Hatchery", TriggerEvent.YouGetEnergy, new CreateTokens(Creature("Trinket", 1, 1) with { IsToken = true }, 1, Subject.You)),
            Enchantment("Welcome", TriggerEvent.PermanentEnters, new GainLife(1, Subject.You)));
        Assert.True(three.Game.State.IsGameOver);
        Assert.Null(three.Game.State.Winner);
    }

    [Fact]
    public async Task AMandatoryLoopThatDrainsAPlayerGoesOnUntilTheyLose()
    {
        var s = await GainLifeWith(s => s.Game.State.GetPlayer(P1).Life = 90,
            Enchantment("Thirst", TriggerEvent.YouGainLife, new LoseLife(1, Subject.EachOpponent)),
            Enchantment("Feast", TriggerEvent.OpponentLosesLife, new GainLife(1, Subject.You)));
        Assert.Equal(P0, s.Game.State.Winner);
    }

    [Fact]
    public async Task ALoopAPlayerKeepsGoingIsntADraw()
    {
        int asked = 0;
        var s = await GainLifeWith(s => s.Attacker.YesNo = (_, _) => ++asked < 80,
            Enchantment("Choice", TriggerEvent.YouGainLife, new MayDo("Gain 1 life?", new Effect[] { new GainLife(1, Subject.You) })));
        Assert.Equal(80, asked);
        Assert.False(s.Game.State.IsGameOver);
        Assert.Equal(20 + 80, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task ManyLikeAbilitiesTriggeredAtOnceArentALoop()
    {
        var s = new Scenario();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        for (int i = 0; i < 70; i++) s.Add(P0, Enchantment("Spring", TriggerEvent.YourUpkeep, new GainLife(1, Subject.You)));
        await s.RunUntilTurn();
        Assert.False(s.Game.State.IsGameOver);
        Assert.Equal(20 + 70, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public void TheCombinationsForACostAreTheFirstOfThoseThatLeaveTheSame()
    {
        var random = new Random(7);
        var colors = new[] { ManaType.White, ManaType.Blue, ManaType.Black, ManaType.Red, ManaType.Green };
        for (int i = 0; i < 300; i++)
        {
            var types = colors.OrderBy(_ => random.Next()).Take(random.Next(1, 6)).ToList();
            var option = new ManaOption(types, random.Next(1, 7)) { Combination = true };
            var cost = new ManaCost(random.Next(0, 5), Enumerable.Range(0, random.Next(0, 6)).Select(_ => colors[random.Next(5)]).ToList());
            string Left(IReadOnlyList<ManaType> mana) => ManaPayment.Apply(cost, mana).Remaining is var left ? $"{left.Generic}:{string.Join(',', left.Pips.OrderBy(p => p))}" : "";
            // Paying costs by symbols: what each combination leaves of them (the generic part follows).
            string Symbols(IReadOnlyList<ManaType> mana) => string.Join(',', ManaPayment.Apply(cost, mana).Remaining.Pips.OrderBy(p => p));
            var all = option.Combinations().ToList();
            Assert.Equal(option.CombinationCount, all.Count, 6);
            var expected = all.GroupBy(m => Symbols(m) + "/" + Left(m)).Select(g => string.Join(',', g.First()));
            Assert.Equal(expected, option.CombinationsFor(cost).Select(m => string.Join(',', m)));
        }
    }

    [Fact]
    public void ManyManaInAnyCombinationIsPaidQuickly()
    {
        var player = new State.Player(P0, "P", 20);
        var state = new State.GameState(new[] { player, new State.Player(P1, "Q", 20) });
        var prism = new CardDefinition
        {
            Name = "Great Prism", Types = CardType.Artifact,
            ExtraManaOptions = new[] { new ManaOption(new[] { ManaType.White, ManaType.Blue, ManaType.Black, ManaType.Red, ManaType.Green }, 40) { Combination = true } },
        };
        for (int i = 1; i <= 4; i++)
        {
            state.Cards.Add(new CardId(i), new State.Card(new CardId(i), prism, P0) { Zone = State.Zone.Battlefield });
            state.Battlefield.Add(new CardId(i));
        }
        var watch = Stopwatch.StartNew();
        Assert.NotNull(ManaPayment.FindPlan(state, P0, ManaCost.Parse("{80}{W}{U}{B}{R}{G}{G}")));
        Assert.Null(ManaPayment.FindPlan(state, P0, ManaCost.Parse("{155}{W}{U}{B}{R}{G}{G}")));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"took {watch.Elapsed}");
    }

    [Fact]
    public async Task TooManyCombinationsForAListAreChosenTypeByType()
    {
        var s = new Scenario();
        var prism = s.Add(P0, new CardDefinition
        {
            Name = "Great Prism", Types = CardType.Artifact,
            ExtraManaOptions = new[] { new ManaOption(new[] { ManaType.White, ManaType.Blue, ManaType.Green }, 12) { Combination = true } },
        });
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Number = (_, request) => request.Max == 12 ? 5 : 4;
        bool used = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (used || legal.OfType<ActivateManaAbility>().FirstOrDefault(a => a.Source == prism) is not { } tap) return PassPriority.Instance;
            used = true;
            return tap;
        };
        await s.RunUntilTurn();
        int Added(ManaType type) => s.Game.Log.Count(e => e is ManaAdded added && added.Type == type);
        Assert.Equal((5, 4, 3), (Added(ManaType.White), Added(ManaType.Blue), Added(ManaType.Green)));
    }

    [Fact]
    public async Task ACostThatKeepsSomeOfManyDifferentSourcesBackIsRefusedQuickly()
    {
        // 18 different creatures that each make one mana, three of them to tap: 15 mana can be paid, 16 can't.
        async Task<int> Activations(int mana)
        {
            var s = new Scenario();
            var shrine = s.Add(P0, new CardDefinition
            {
                Name = "Shrine", Types = CardType.Enchantment,
                Abilities = new AbilityDefinition[]
                {
                    new ActivatedAbility
                    {
                        Cost = new AbilityCost(ManaCost.Parse($"{{{mana}}}")) { Extra = new ExtraCost { TapCreatures = new ObjectFilter(CardType.Creature), TapCount = 3 } },
                        Text = "Gain", Effects = new Effect[] { new GainLife(5, Subject.You) },
                    },
                },
            });
            for (int i = 0; i < 18; i++)
                s.Add(P0, Creature($"Bear {i}", 1, 1, Keyword.Haste) with { ExtraManaOptions = new[] { new ManaOption(new[] { ManaType.Green }) } });
            int times = 0;
            s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
            s.Attacker.Act = (_, legal) =>
            {
                if (times > 0 || legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == shrine) is not { } activate) return PassPriority.Instance;
                times++;
                return activate;
            };
            await s.RunUntilTurn();
            Assert.Equal(2, s.Game.State.TurnNumber); // the turn ended in the scenario's time
            return times;
        }
        Assert.Equal(1, await Activations(15));
        Assert.Equal(0, await Activations(16));
    }
}
